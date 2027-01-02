// ★ v0.3.19 (test11): helpful buffs valued by what they do for the one who gets them, in damage-equivalent points
// (docs/SHORT_BUFFS_AUDIT.md). The old value was spell level x rounds x a 0..1 "quality" (the best component's class, its
// size ignored): Light of the Angels' 1 temporary hit point scored 10-23 at 96 % HP, Enlarge Person 10.1 in round 1 of
// nearly every fight whoever got it, Guidance's +1 on one roll as much as a +4 for a minute.
//
// Now each part of the buff (Analysis/BuffParts) is evaluated with the caster's real context - the buff's MechanicsContext
// under the ability's execution context, as the game builds it when the spell lands (caster level, ranks) - and valued:
//  - attack, damage, extra attacks (and Strength / Dexterity / size through them): what they add to the recipient's own
//    weapon attacks against the enemy it would attack (CombatMath.EstimateWeaponAttack), half for a recipient that also
//    casts spells;
//  - AC, concealment, miss chance, mirror images, temporary HP, damage reduction, saves: the damage they keep off it, from
//    what comes at it (IncomingDamage: the enemies' threat, or what really hit it lately) and the strongest enemy's hit
//    chance against it, priced as HP kept and a lower chance to drop (ValueModel.PreventionValue);
//  - over the useful rounds: the real duration (DurationValue with the ability's context, Extend included), the rounds the
//    fight is expected to go on, one attack or one roll for buffs spent by it.
// Bonus types follow the game's stacking rule: a non-stacking bonus counts only what it adds over the recipient's best
// bonus of that type. A buff none of whose parts can be read keeps the old formula at 60 % (it is not understood).
using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.Blueprints.Classes.Spells;
using Kingmaker.Blueprints.Items.Weapons;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Enums;
using Kingmaker.Enums.Damage;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Components;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The value of a buff for one recipient, and why.</summary>
        internal sealed class BuffAppraisal
        {
            public float Value;
            /// <summary>At least one part was valued (false: nothing readable, the old formula applies).</summary>
            public bool Modelled;
            public float Rounds;
            public string Detail = "";
        }

        /// <summary>What the recipient's weapon attacks do now (per frame).</summary>
        private sealed class Offence
        {
            // Keep the native quote's target even when its damage is zero. The profitable-offence fields below
            // intentionally remain unset in that case; a new-form comparison still needs the exact reference pair.
            internal UnitEntityData WeaponTarget;
            internal WeaponAttackEstimate WeaponQuote;
            internal bool WeaponFull;
            public float DamagePerRound, HitChance, PerHit, HitsPerRound, FirstAttack;
            /// <summary>★ v0.3.28 test 3: the share of its hits past the enemy's concealment (in the estimate already).</summary>
            public float SeenPass = 1f;
            public bool Ranged, TwoHanded, Caster;
            /// <summary>★ v0.3.30 test 2: the weapon's attack and damage stat by the game's rules (TacticalEngine.StatLinks.cs);
            /// Unknown / null when it was not read.</summary>
            public StatType AttackStat = StatType.Unknown;
            public StatType? DamageStat;
            public float DamageStatMultiplier = 1f;
            /// <summary>What one size step up adds to a hit: the weapon's dice scaled by the game's table.</summary>
            public float SizeUpDice = 1f;
            /// <summary>★ v0.3.20 (test3): what the enemy keeps of extra weapon damage (a Tiny swarm half of piercing and
            /// slashing: WeaponAttackEstimate.FirstPhysicalFactor).</summary>
            public float PhysicalFactor = 1f;
            /// <summary>★ v0.3.21: the weapon it attacks with and the enemy it would attack (weapon-limited parts, invisibility).</summary>
            public ItemEntityWeapon Weapon;
            public UnitEntityData Enemy;
            public int SneakDice;
            /// <summary>★ v0.3.21: the weapon's enhancement now, whether its threat range is doubled already (keen, Improved
            /// Critical), its base threat chance and critical multiplier (RuleCalculateWeaponStats), and whether the enemy
            /// can be critically hit.</summary>
            public int Enhancement;
            public bool DoubleEdge, CanCrit;
            public float BaseThreat, CritMultiplier = 2f;
        }

        /// <summary>What comes at the recipient now (per frame).</summary>
        private sealed class Defence
        {
            public float Incoming, EnemyHitChance = 0.6f, PerHit, Hp, Worth;
            /// <summary>Incoming without recognised automatic swarm harm; ordinary-enemy approximation retained.</summary>
            public float AttackIncoming, AttackPerHit, AttackHitChance = 0.6f;
            /// <summary>Melee-weapon subset of AttackIncoming and its representative melee attacker (for melee-only retaliation).</summary>
            public float MeleeAttackIncoming, MeleeAttackPerHit;
            public UnitEntityData TopAttacker, MeleeAttacker;
            /// <summary>★ v1.0.3 review4: the enemies' casts as they threaten it (CastsAgainst), and the share of its danger that hits
            /// carry behind a save.</summary>
            public List<CastExposure> Casts;
            public bool CastsRead;
            public float RiderShare;
            // Retain the already-read ordinary enemy's uncapped attack/AC pair. A capped hit chance alone cannot
            // distinguish a bonus that changes hits from one still beyond the natural d20 limits.
            public WeaponAttackEstimate AttackQuote;
            /// <summary>Nothing reaches it yet: <see cref="Incoming"/> is its expected share.</summary>
            public bool Expected;
            public readonly Dictionary<DamageEnergyType, float> EnergyShares = new Dictionary<DamageEnergyType, float>();
            public readonly Dictionary<DamageEnergyType, float> EnergyPacketSizes = new Dictionary<DamageEnergyType, float>();
            public readonly Dictionary<DamageEnergyType, CurrentEnergyProtection> CurrentEnergy = new Dictionary<DamageEnergyType, CurrentEnergyProtection>();
        }

        private sealed class EnergyLayer
        {
            public float Resistance;
            public float? Pool;
            public bool Immunity;
        }

        private sealed class CurrentEnergyProtection
        {
            public float Resistance;
            public bool Immune, Pooled, Covered;
        }

        private static int s_AppraisalFrame = -1;
        private static readonly Dictionary<string, Offence> s_Offence = new Dictionary<string, Offence>();
        private static readonly Dictionary<string, Defence> s_Defence = new Dictionary<string, Defence>();
        /// <summary>The last appraisal per "caster|ability|recipient", for the decision log.</summary>
        private static readonly Dictionary<string, string> s_LastAppraisal = new Dictionary<string, string>();

        private static void AppraisalFrame()
        {
            int frame = Time.frameCount;
            if (frame == s_AppraisalFrame) return;
            s_AppraisalFrame = frame;
            s_Offence.Clear();
            s_Defence.Clear();
            s_AlignmentCover.Clear();
            if (s_LastAppraisal.Count > 512) s_LastAppraisal.Clear();
        }

        /// <summary>★ v0.3.20 (test5): the share of the enemies in the fight of this alignment (the game's own test,
        /// Alignment.HasComponent); half when there are none to ask.</summary>
        private static float EnemyAlignmentShare(TacticalContext ctx, Kingmaker.Enums.AlignmentComponent alignment)
        {
            try
            {
                if (ctx.Enemies == null || ctx.Enemies.Count == 0) return 0.5f;
                return ctx.Enemies.Count(e => Kingmaker.Enums.AlignmentExtension.HasComponent(e.Descriptor.Alignment.ValueRaw, alignment)) /
                       (float)ctx.Enemies.Count;
            }
            catch
            {
                return 0.5f;
            }
        }

        /// <summary>
        /// ★ v0.3.30 test 1: while set, the buff whose own bonuses the appraisal leaves out (<see cref="Increment"/>): what a holder
        /// would lose if it went (AppraiseHeldBuff). Read on the game's main thread only.
        /// </summary>
        private static Kingmaker.EntitySystem.EntityFact s_AppraiseWithout;
        /// <summary>★ v1.0.6: the same for several facts: an armour bond's enchantments and the features they give.</summary>
        private static HashSet<Kingmaker.EntitySystem.EntityFact> s_AppraiseWithoutAll;

        private static bool AppraisedAsAbsent(Kingmaker.EntitySystem.EntityFact fact) =>
            fact != null && (ReferenceEquals(fact, s_AppraiseWithout) || s_AppraiseWithoutAll != null && s_AppraiseWithoutAll.Contains(fact));

        /// <summary>
        /// ★ v0.3.30 test 1 (bug report, Profane Ascension): what <paramref name="buffs"/> are worth to <paramref name="holder"/>,
        /// which has them now (<paramref name="held"/>, put there by this caster): their value as if it did not, so the bonus
        /// they give is not counted as "already there". Modelled = false when none of their parts can be read.
        /// </summary>
        internal static BuffAppraisal AppraiseHeldBuff(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                       List<BlueprintBuff> buffs, UnitEntityData holder,
                                                       Kingmaker.EntitySystem.EntityFact held)
        {
            var previous = s_AppraiseWithout;
            // ★ v0.3.50 review1: a counterfactual must not replace the incoming candidate's explanation with the
            // removed sibling's stats (the same ability/recipient key when switching invocation variants).
            string key = AppraisalKey(ctx.Unit, ability, holder);
            bool hadNote = s_LastAppraisal.TryGetValue(key, out string note);
            s_AppraiseWithout = held;
            try { return AppraiseBuff(ctx, ability, profile, buffs, holder); }
            finally
            {
                s_AppraiseWithout = previous;
                if (hadNote) s_LastAppraisal[key] = note;
                else s_LastAppraisal.Remove(key);
            }
        }

        private static readonly Dictionary<BlueprintBuff, bool> s_UniqueBuffs = new Dictionary<BlueprintBuff, bool>();

        /// <summary>★ v0.3.30 test 1: the buff has the game's UniqueBuff component: its caster keeps it on one unit at a time.</summary>
        internal static bool IsUniqueBuff(BlueprintBuff buff)
        {
            if (buff == null) return false;
            if (s_UniqueBuffs.TryGetValue(buff, out bool unique)) return unique;
            try { unique = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.FactLogic.UniqueBuff>(buff) != null; }
            catch { unique = false; }
            s_UniqueBuffs[buff] = unique;
            return unique;
        }

        /// <summary>
        /// ★ v0.3.30 test 1 (bug report, Profane Ascension): the ally other than <paramref name="recipient"/> that holds one of
        /// <paramref name="buffs"/> from <paramref name="caster"/>, when that buff is unique (UniqueBuff): putting it on the
        /// recipient takes it off that ally (UnitPartUniqueBuffs.NewBuff). Null when no such buff is held elsewhere.
        /// </summary>
        internal static Kingmaker.UnitLogic.Buffs.Buff UniqueBuffHeldElsewhere(TacticalContext ctx, UnitEntityData caster,
                                                                               List<BlueprintBuff> buffs, UnitEntityData recipient,
                                                                               out UnitEntityData holder)
        {
            holder = null;
            try
            {
                foreach (var b in buffs)
                {
                    if (!IsUniqueBuff(b)) continue;
                    foreach (var ally in ctx.Allies)
                    {
                        if (ally == null || ally == recipient) continue;
                        foreach (var buff in ally.Buffs.Enumerable)
                        {
                            if (buff.Blueprint != b || buff.Context?.MaybeCaster != caster) continue;
                            holder = ally;
                            return buff;
                        }
                    }
                }
            }
            catch { }
            holder = null;
            return null;
        }

        /// <summary>★ v0.3.30 test 2: the parts can be appraised - anything but a spell prohibition alone.</summary>
        private static bool HasReadableParts(List<BuffPart> parts)
        {
            foreach (var p in parts) if (p.Kind != BuffPartKind.ForbidsSpells) return true;
            return false;
        }

        private static string AppraisalKey(UnitEntityData caster, AbilityData ability, UnitEntityData recipient) =>
            $"{caster.UniqueId}|{CombatMemory.AbilityKey(ability)}|{recipient?.UniqueId}";

        /// <summary>
        /// The value of <paramref name="buffs"/> (what <paramref name="ability"/> puts on <paramref name="ally"/>) for that
        /// ally, or an appraisal with Modelled = false when none of their parts can be read.
        /// </summary>
        internal static BuffAppraisal AppraiseBuff(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                   List<BlueprintBuff> buffs, UnitEntityData ally)
        {
            var result = new BuffAppraisal();
            AppraisalFrame();
            if (buffs.Any(b => PolymorphFacts.Form(b) != null))
                return AppraiseShifterForm(ctx, ability, profile, buffs, ally);
            // ★ v1.0.8 review2: a spell that puts a weapon it makes in the hand (Dark Codex: Flame Blade, Divine Trident, Produce
            // Flame) takes the unit's own weapon away. What the made weapon does is not estimated, so the trade is the player's.
            if (buffs.Any(AbilityProfile.MakesWeapon)) return new BuffAppraisal { Modelled = true, Detail = "replaces the weapon in hand, left to the player" };
            var parts = new List<BuffPart>();
            var unread = new HashSet<string>();
            var giver = ability.Caster?.Unit ?? ctx.Unit;
            foreach (var b in buffs)
            {
                var read = BuffPartsReader.Read(b);
                parts.AddRange(read.Parts);
                foreach (var u in read.UnreadFor(giver)) unread.Add(u);
            }
            // ★ v0.3.28 test 6: a cast that only adds a rank to a feature another fact reads (Enveloping Winds, Shroud of
            // Water's upgrade): what that rank adds (TacticalEngine.RankTalents).
            AddRankIncrementParts(ctx, buffs, ally, parts);
            // No source context can turn an empty/unread list into numerical parts. Equipment carriers are the two
            // exceptions below: they can add parts from their enchantments, so retain their complete appraisal path.
            if (!HasReadableParts(parts) && !BuffContextAddsEquipmentParts(profile, buffs)) return result;
            // Permanent constant stat parts use neither the context nor caster level. Keep the same appraisal kernel,
            // stacking, held/sibling losses and recipient rules; skip only the unused native context construction.
            var abilityCtx = CanSkipBuffContext(profile, buffs, parts, unread) ? null :
                CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(ally));
            // ★ v0.3.21: the weapon enchantments it puts on the recipient's weapon (Magic Weapon, Keen Edge, oils, Holy
            // Sword): their parts, for the weapon each one goes on. A buff that only carries one (Keen Edge's is empty) is
            // valued by the enchantment.
            float enchantRounds = EnchantParts(ctx, ability, profile, abilityCtx, buffs.FirstOrDefault(), ally, parts, unread);
            // ★ v0.3.25 (potions): Magical Vestment - the enhancement it adds to the recipient's own armor or shield.
            ArmorEnchantParts(abilityCtx, buffs, ally, parts);
            // A buff of only a spell prohibition keeps the old reading.
            // ★ v0.3.30 test 2: mental stats are read for every recipient (StatUseOf): what they feed on it, or nothing.
            if (!HasReadableParts(parts)) return result;
            result.Modelled = true;

            int casterLevel = 1;
            try { casterLevel = Math.Max(1, abilityCtx?.Params?.CasterLevel ?? 1); } catch { }

            // --- useful rounds ---
            bool oneAttack = profile.BuffsSpentByAttack || profile.BuffsSpentByRoll;
            float duration = buffs.Count > 0 ? buffs.Max(b => EffectiveRounds(ability, profile, b, abilityCtx)) : -1f;
            if (duration <= 0f && enchantRounds > 0f) duration = enchantRounds;
            float unknown = profile.HasLongBuff ? ctx.ExpectedRounds : Math.Min(ctx.ExpectedRounds, 3f);
            float rounds = oneAttack || profile.BuffsLastOneRound ? 1f : ValueModel.UsefulRounds(duration, ctx.ExpectedRounds, unknown);
            return AppraiseParts(ctx, giver, abilityCtx, casterLevel, buffs, parts, unread, ally, rounds,
                                 oneAttack, duration, AppraisalKey(ctx.Unit, ability, ally), false, result, ability);
        }

        /// <summary>
        /// ★ v0.3.19 (class audit B1): what the read parts of <paramref name="buffs"/> are worth to <paramref name="ally"/>
        /// over <paramref name="rounds"/>, with <paramref name="caster"/>'s numbers (<paramref name="sourceCtx"/>: the
        /// ability's context, or a toggle's). Shared by spells (AppraiseBuff) and toggles (AppraiseToggleBuffs).
        /// <paramref name="ignoreForbid"/>: the caller prices a spell prohibition itself (a toggle's own rule).
        /// </summary>
        private static BuffAppraisal AppraiseParts(TacticalContext ctx, UnitEntityData caster, MechanicsContext sourceCtx, int casterLevel,
                                                   List<BlueprintBuff> buffs, List<BuffPart> parts, HashSet<string> unread,
                                                   UnitEntityData ally, float rounds, bool oneAttack, float duration, string key,
                                                   bool ignoreForbid, BuffAppraisal result, AbilityData ability = null)
        {
            var abilityCtx = sourceCtx;
            result.Modelled = true;
            result.Rounds = rounds;

            var off = OffenceOf(ctx, ally);
            var def = DefenceOf(ctx, ally);
            var notes = new List<string>();

            // --- what each part adds, with this caster's numbers ---
            float attack = 0f, damage = 0f, extraAttacks = 0f, armor = 0f, concealment = 0f, miss = 0f, saves = 0f;
            float tempHp = 0f, images = 0f, physicalDr = 0f, conHp = 0f, blastDamage = 0f, speedBonus = 0f;
            float clawGain = 0f;   // ★ v1.0.3: a round's gain of the claw routine
            float energyDamage = 0f, diceUp = 0f, critExtra = 0f, damagePercent = 0f, fastHealing = 0f, sight = 0f;
            int flatCritEdge = 0, maxCritMult = 0;
            float through = 0f;   // ★ v1.0.6: what an enhancement gets past the enemy's defences, a hit
            float retalDamage = 0f, retalMeleeDamage = 0f, nimbusShare = 0f, nextAttackPenalty = 0f;
            bool critImmunity = false, critImmunityOneAttack = false;
            bool cumulativeHit = false, guaranteedDispel = false, armorSpeedImmunity = false, aooImmunity = false, summonInfusion = false;
            bool metaEmpower = false, metaMaximize = false;
            float sneakDice = 0f, deathSaveHeal = 0f, missStackBonus = 0f, bombIntBonus = 0f, trapGranted = 0f;
            var energyProtection = new Dictionary<DamageEnergyType, List<EnergyLayer>>();
            float spellDc = 0f, spellLevel = 0f, spellPenetration = 0f;
            var onHit = new List<BuffPart>();
            List<(BuffPart Part, float Amount)> protections = null;
            var castingStat = CastingStat(ally);
            bool sizeUp = false, forbidsSpells = false, completeDamageImmunity = false;
            BuffPart invisible = null;
            List<BuffPart> extras = null;   // ★ v1.0.3: TacticalEngine.BuffExtras.cs
            List<SaveGain> saveGains = null;   // ★ v1.0.3 review4: TacticalEngine.CounterBuffs.cs
            List<BuffPart> spellBlocks = null;
            foreach (var p in parts)
            {
                // ★ v0.3.21: a part for some weapons only counts when the recipient's weapon in hand is one of them.
                var wielded = off.Weapon ?? off.WeaponQuote?.Weapon;
                if (p.Weapon != null && (wielded?.Blueprint == null || !p.Weapon(wielded.Blueprint))) continue;
                // ★ v0.3.21: a granted feature the recipient has already adds nothing (a Tactician's teamwork feat).
                if (p.Granted != null && ally.Descriptor.HasFact(p.Granted)) continue;
                // ★ v0.3.21 (log review): nor one of the caster's own that this caster does not have.
                if (p.CasterFact != null && !(caster?.Descriptor?.HasFact(p.CasterFact) ?? false)) continue;
                if (p.RequiresMasterShapeshifter && !(ally?.Descriptor?.State?.Features?.MasterShapeshifter ?? false)) continue;
                if (p.Bearer != null && !p.Bearer(ally)) continue;
                if (IsBuffExtra(p)) { (extras ?? (extras = new List<BuffPart>())).Add(p); continue; }
                float factShare = (p.FactConditions != null || p.FactAlignment != AlignmentComponent.None)
                    ? EnemyFactShare(ctx, p) : 1f;
                if (factShare <= 0f) continue;
                float amount = PartAmount(p, caster, abilityCtx, ally, casterLevel, out float? amountPool);
                float whole = amount;   // before the share of the enemies it works against
                // ★ v0.3.20 (test5): a bonus against one kind of effect or creature counts for the share of the enemies it
                // works against; any other condition (a weapon kind) at half. Remove Fear's +4 against fear counted as +2
                // to every save for each ally in its burst - up to 8.6 in a fight with no fear (0.3.20-test4 log).
                if (p.Against != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None &&
                    p.Kind != BuffPartKind.MovementDescriptorImmunity) amount *= EnemyThreat.ShareUsing(p.Against);
                else if (p.AgainstAlignment.HasValue) amount *= EnemyAlignmentShare(ctx, p.AgainstAlignment.Value);
                else if (p.EnemyCheck != null)   // ★ v1.0.3: a bane counts for the enemies of its creature type
                {
                    amount *= EnemyCheckShare(ctx, p.EnemyCheck);
                    if (amount <= 0f) continue;
                }
                else if (p.Conditional) amount *= 0.5f;
                // ★ v0.3.21 (gaps): an on-hit effect counts on the share of hits it fires on.
                amount *= p.Chance;
                if (p.CritOnly) amount *= Mathf.Clamp01(off.BaseThreat) * off.HitChance;
                if (p.FirstOnly && !oneAttack) amount /= Math.Max(1f, off.HitsPerRound);   // one hit, not each
                switch (p.Kind)
                {
                    case BuffPartKind.SpellResistance:
                    case BuffPartKind.SavesAgainstAbility:
                    case BuffPartKind.ConditionImmunity:
                    case BuffPartKind.GrappleImmunity:
                    case BuffPartKind.MovementDescriptorImmunity:
                    case BuffPartKind.EnergyDrainImmunity:
                        if (amount > 0f) (protections ?? (protections = new List<(BuffPart, float)>())).Add((p, amount));
                        break;
                    case BuffPartKind.OnHitBuff:
                    case BuffPartKind.OnHitKill:
                        onHit.Add(p);
                        break;
                    case BuffPartKind.Attack:
                        if (p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged) break;
                        attack += Increment(ally, StatType.AdditionalAttackBonus, p, amount);
                        break;
                    case BuffPartKind.Damage:
                        if (p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged) break;
                        // ★ v0.7.0 review: on-hit damage gated on a fact of the target counts for the share of the enemies it
                        // hits, as the fact-gated armour and saves below do.
                        if (p.Energy) energyDamage += amount * factShare;
                        else
                        {
                            damage += Increment(ally, StatType.AdditionalDamage, p, amount) * factShare;
                            if (p.Enhances) through += EnhancementThroughOf(ally, off, p, whole, 1) * (whole > 0f ? amount / whole : 1f);
                        }
                        break;
                    case BuffPartKind.ArmorClass: armor += Increment(ally, StatType.AC, p, amount) * factShare; break;
                    case BuffPartKind.ConditionalAC: armor += ConditionalGain(ctx, ally, StatType.AC, p, whole, amount); break;
                    case BuffPartKind.Saves:
                    {
                        float more = (p.SaveShare < 1f ? Increment(ally, p.Stat, p, amount) : Increment(ally, StatType.SaveWill, p, amount)) * factShare;
                        saves += p.SaveShare * more;
                        if (more != 0f) (saveGains ?? (saveGains = new List<SaveGain>())).Add(SaveGainOf(p.Stat, p.SaveShare, more));
                        break;
                    }
                    case BuffPartKind.ConditionalSaves:
                    {
                        float counted = ConditionalGain(ctx, ally, StatType.SaveWill, p, whole, amount);
                        saves += counted;
                        // Against the casts it works on, in full.
                        if (counted != 0f && amount != 0f)
                        {
                            float full = Mathf.Clamp(counted * whole / amount, -Math.Abs(whole), Math.Abs(whole));
                            if (p.Against == Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None && !p.AgainstAlignment.HasValue) full = counted;
                            (saveGains ?? (saveGains = new List<SaveGain>())).Add(new SaveGain
                            {
                                Fortitude = full, Reflex = full, Will = full, Against = p.Against, Alignment = p.AgainstAlignment, Immunity = p.Immunity
                            });
                        }
                        break;
                    }
                    case BuffPartKind.SpellBlock: (spellBlocks ?? (spellBlocks = new List<BuffPart>())).Add(p); break;
                    // ★ v0.3.30 test 2: every ability score by what it feeds on this recipient, from the game's own links
                    // (TacticalEngine.StatLinks.cs): its weapon's attack and damage stat, the saves', armour class's and hit
                    // points' base stats, facts that follow the score (Divine Grace, a monk's Wisdom to AC), its casting
                    // stat; and a kineticist's main stat. Strength and Dexterity were read by melee or ranged alone
                    // (Weapon Finesse and Zen Archery missed, Reflex and Fortitude never), mental stats not at all.
                    case BuffPartKind.Strength:
                    case BuffPartKind.Dexterity:
                    case BuffPartKind.Constitution:
                    case BuffPartKind.MentalStat:
                    {
                        var stat = AttributeOfPart(p);
                        if (stat == StatType.Unknown) break;
                        float inc = Increment(ally, stat, p, amount);
                        float mod = ValueModel.ModifierGain(inc);
                        var use = StatUseOf(ally, stat, off, castingStat);
                        attack += use.Attack * mod;
                        damage += use.Damage * mod;
                        armor += use.Armor * mod;
                        saves += use.Saves * mod;
                        if (use.Saves > 0f && mod != 0f)
                            (saveGains ?? (saveGains = new List<SaveGain>())).Add(use.Saves < 0.5f && SaveOfStat(stat) != StatType.Unknown
                                ? SaveGainOf(SaveOfStat(stat), 1f / 3f, mod) : SaveGainOf(StatType.Unknown, use.Saves, mod));
                        conHp += use.HitPoints * mod;
                        spellDc += use.SpellDc * mod;
                        blastDamage += KineticMainStatBlastGain(ally, stat, inc);   // ★ v0.3.28 test 10
                        break;
                    }
                    case BuffPartKind.TempHp: tempHp = Math.Max(tempHp, Increment(ally, StatType.TemporaryHitPoints, p, amount)); break;
                    case BuffPartKind.Concealment: concealment = Math.Max(concealment, amount / 100f); break;
                    case BuffPartKind.MissChance: miss = Math.Max(miss, amount / 100f); break;
                    case BuffPartKind.MirrorImages: images = Math.Max(images, amount); break;
                    case BuffPartKind.PhysicalDR: physicalDr = Math.Max(physicalDr, amount); break;
                    case BuffPartKind.EnergyResist:
                        if (!p.EnergyType.HasValue) break;
                        // An immunity has no numeric amount to attenuate. Unknown/occasional applicability must not
                        // turn into certain immunity merely because the ordinary amount above was multiplied by zero.
                        if (p.EnergyImmunity && (p.Conditional || p.Against != Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None ||
                            p.AgainstAlignment.HasValue || p.Chance < 1f || p.CritOnly || p.FirstOnly))
                        {
                            notes.Add($"{p.EnergyType.Value} immunity: uncertain applicability, credit withheld");
                            break;
                        }
                        if (p.EnergyImmunity
                            ? p.EnergyImmunityRespectsSuppression && ally.State.HasCondition(UnitCondition.SuppressedEnergyImmunity)
                            : ally.State.HasCondition(UnitCondition.SuppressedEnergyResistance)) break;
                        if (!energyProtection.TryGetValue(p.EnergyType.Value, out var layers))
                            energyProtection[p.EnergyType.Value] = layers = new List<EnergyLayer>();
                        layers.Add(new EnergyLayer { Resistance = amount, Pool = amountPool, Immunity = p.EnergyImmunity });
                        break;
                    case BuffPartKind.Invisibility:
                        if (invisible == null || invisible.EndsOnAttack) invisible = p;
                        break;
                    case BuffPartKind.WeaponEnhancement:
                    {
                        // Enhancement bonuses do not stack: only what it adds over the weapon's own (EnhancementValue).
                        // ★ v1.0.3: a conditional enhancement (bane) is added to the weapon's own by the game
                        // (WeaponConditionalEnhancementBonus: EnhancementTotal += bonus), so nothing of it is lost to a +3 weapon.
                        float gain = p.AddsToWeapon || ModifierDescriptorHelper.IsStackable(p.Descriptor)
                            ? amount : Math.Max(0f, amount - off.Enhancement);
                        attack += gain;
                        damage += gain;
                        through += EnhancementThroughOf(ally, off, p, whole, 2) * (whole > 0f ? amount / whole : 1f);
                        break;
                    }
                    case BuffPartKind.CritRangeDouble:
                        // The base threat range again (RuleCalculateWeaponStats.CriticalRange), confirmed at about the hit
                        // chance, the multiplier's extra damage: per hit.
                        if (!off.DoubleEdge && off.CanCrit)
                            critExtra = Math.Max(critExtra, off.BaseThreat * off.HitChance * Math.Max(0f, off.CritMultiplier - 1f) * off.PerHit *
                                                            (p.Conditional ? 0.5f : 1f));
                        break;
                    // ★ v0.3.25 (potions): the damage reduction an aligned weapon gets through, per hit (not a damage
                    // bonus the enemy's other reductions apply to).
                    // ★ v0.3.25 (potions): Bless Weapon - a threat on an evil enemy is a critical without the confirmation
                    // roll: the share of threats the roll would have lost, at the multiplier's extra damage, per hit.
                    case BuffPartKind.CritAutoconfirm:
                    {
                        bool against = false;
                        try { against = off.Enemy != null && off.Enemy.Descriptor.Alignment.ValueRaw.HasComponent(p.CritAgainst); } catch { }
                        if (against && off.CanCrit && !off.DoubleEdge)
                        {
                            float gain = Mathf.Clamp01(off.BaseThreat) * (1f - Mathf.Clamp01(off.HitChance)) * Math.Max(0f, off.CritMultiplier - 1f) * off.PerHit;
                            if (gain > 0f) { energyDamage += gain; notes.Add($"criticals confirm on {off.Enemy.CharacterName}"); }
                        }
                        break;
                    }
                    case BuffPartKind.WeaponAlignment:
                    {
                        float aligned = AlignmentBypass(ally, off, p.DamageAlignment);
                        if (aligned > 0f) { energyDamage += aligned; notes.Add($"gets through DR {aligned:0.#}"); }
                        else notes.Add("no damage reduction it gets through");
                        break;
                    }
                    case BuffPartKind.FastHealing: fastHealing = Math.Max(fastHealing, amount); break;
                    case BuffPartKind.Sight: sight = Math.Max(sight, p.Fixed); break;
                    // ★ v0.3.21 (gaps): spellcasting boosts, and the stat its spells' DCs come from (Fox's Cunning on a wizard).
                    case BuffPartKind.SpellDC: spellDc += amount; break;
                    case BuffPartKind.CasterLevel: spellLevel += amount; break;
                    case BuffPartKind.SpellPenetration: spellPenetration += amount; break;
                    case BuffPartKind.NaturalWeapon:
                        // ★ v0.3.21: claws for empty hands - the dice they add over the empty-hand attack it makes now; nothing
                        // while the hands hold a weapon (the game only arms empty hands with them).
                        if (off.Weapon != null && !off.Weapon.Blueprint.IsUnarmed && !off.Weapon.Blueprint.IsNatural)
                            notes.Add("hands hold a weapon");
                        else if (p.Natural != null)
                        {
                            float claw = DiceAverage(p.Natural.BaseDamage);
                            float now = off.Weapon != null ? DiceAverage(off.Weapon.Blueprint.BaseDamage) : 1.5f;
                            // ★ v1.0.3 (user report 9): with an enemy to measure on, the whole routine: two claws at full
                            // bonus for one unarmed strike. The die alone (+1 or +2) never passed the bar for a swift action,
                            // so Shifters fought bare-handed.
                            float? routine = off.WeaponTarget != null && off.WeaponFull && !p.OneAttack
                                ? CombatMath.EmptyHandWeaponGain(ally, off.WeaponTarget, off.Weapon ?? ally.Body?.PrimaryHand?.MaybeWeapon, p.Natural)
                                : null;
                            if (routine.HasValue)
                            {
                                if (routine.Value > 0f) { clawGain = Math.Max(clawGain, routine.Value); notes.Add($"{p.Natural.name}: full attack {routine.Value:+0.#}"); }
                            }
                            else if (claw > now) { damage += claw - now; notes.Add($"{p.Natural.name}"); }
                        }
                        break;
                    case BuffPartKind.DamagePercent:
                        if (p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged) break;
                        damagePercent = Math.Max(damagePercent, amount / 100f);
                        break;
                    case BuffPartKind.WeaponDiceUp:
                        if (off.Weapon != null && amount > 0f) diceUp = Math.Max(diceUp, SizeUpDiceGain(off.Weapon, Mathf.RoundToInt(amount)));
                        break;
                    case BuffPartKind.ExtraAttack: extraAttacks = Math.Max(extraAttacks, amount); break;
                    case BuffPartKind.SizeUp: sizeUp = CombatMath.GrownCorpulence(ally, buffs) > 0f; break;
                    case BuffPartKind.ForbidsSpells: forbidsSpells |= !ignoreForbid && BanReaches(p, abilityCtx, ally); break;
                    case BuffPartKind.CompleteDamageImmunity: completeDamageImmunity = true; break;
                    case BuffPartKind.MovementSpeed: speedBonus += Increment(ally, StatType.Speed, p, amount); break;
                    case BuffPartKind.DerivativeSaves:
                    {
                        int baseBonus = 0;
                        try { baseBonus = (ally.Stats.GetStat(p.DerivativeBaseStat) as ModifiableValueAttributeStat)?.Bonus ?? 0; } catch { }
                        if (baseBonus > 0)
                        {
                            float more = Increment(ally, p.Stat, p, baseBonus);
                            saves += p.SaveShare * more;
                            if (more != 0f) (saveGains ?? (saveGains = new List<SaveGain>())).Add(SaveGainOf(p.Stat, p.SaveShare, more));
                        }
                        break;
                    }
                    case BuffPartKind.CritEdgeFlat:
                        if (!(p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged))
                            flatCritEdge += Math.Max(0, Mathf.RoundToInt(amount));
                        break;
                    case BuffPartKind.CritMultiplier:
                        if (!(p.RangedOnly && !off.Ranged || p.MeleeOnly && off.Ranged))
                            maxCritMult = Math.Max(maxCritMult, Math.Max(0, Mathf.RoundToInt(amount)));
                        break;
                    case BuffPartKind.Retaliation:
                        // ★ v0.7.0 review: a melee-only retaliation does nothing while the hits come from ranged attacks.
                        if (p.RetaliationOnlyMelee)
                        {
                            if (def.MeleeAttackIncoming > 0f)
                                retalMeleeDamage += EstimateRetaliationDamage(ability, abilityCtx, casterLevel, p, def.MeleeAttacker) * factShare;
                        }
                        else
                            retalDamage += EstimateRetaliationDamage(ability, abilityCtx, casterLevel, p, def.TopAttacker ?? def.MeleeAttacker) * factShare;
                        break;
                    case BuffPartKind.NimbusDivisor:
                        nimbusShare = Math.Max(nimbusShare, EnemyAlignmentShare(ctx, p.NimbusEvil ? AlignmentComponent.Evil : AlignmentComponent.Good));
                        break;
                    case BuffPartKind.NextAttackPenalty:
                        nextAttackPenalty = Math.Max(nextAttackPenalty, amount);
                        break;
                    case BuffPartKind.CritImmunity:
                        critImmunity = true;
                        critImmunityOneAttack |= p.OneAttack;
                        break;
                    case BuffPartKind.CumulativeHitDamage:
                        cumulativeHit = true;
                        break;
                    case BuffPartKind.SneakAttack:
                        sneakDice += Math.Max(0f, amount);
                        break;
                    case BuffPartKind.MissStackAttack:
                        missStackBonus = Math.Max(missStackBonus, Math.Max(1f, amount));
                        break;
                    case BuffPartKind.AoOImmunity:
                        aooImmunity = true;
                        break;
                    case BuffPartKind.ArmorSpeedImmunity:
                        armorSpeedImmunity = true;
                        break;
                    case BuffPartKind.DeathSaveNet:
                        deathSaveHeal = Math.Max(deathSaveHeal, Math.Min(Math.Max(0f, amount), ally.MaxHP));   // Phoenix Gift heals 9999
                        break;
                    case BuffPartKind.GuaranteedDispel:
                        guaranteedDispel = true;
                        break;
                    case BuffPartKind.ConsumableMetamagic:
                        metaEmpower |= p.MetamagicEmpower;
                        metaMaximize |= p.MetamagicMaximize;
                        break;
                    case BuffPartKind.SummonInfusion:
                        summonInfusion = true;
                        break;
                    case BuffPartKind.BombIntDamage:
                        bombIntBonus = Math.Max(bombIntBonus, amount > 0f ? amount : 1f);
                        break;
                    case BuffPartKind.GrantedTrapAbility:
                        trapGranted = Math.Max(trapGranted, 1f);
                        break;
                }
            }
            if (sizeUp)
            {
                // A size bigger: -1 attack and AC (the game's size modifier); the weapon is the wielder's size
                // (ItemEntityWeapon.Size), so its dice go one step up - bows too (WeaponDamageScaleTable).
                attack -= 1f;
                armor -= 1f;
                damage += off.SizeUpDice;
            }
            damage += diceUp;
            var extra = default(BuffExtras);
            if (extras != null)
            {
                extra = ReadBuffExtras(ctx, caster, abilityCtx, casterLevel, ally, rounds, off, def, extras);
                attack += extra.Attack;
                damage += extra.Damage;
                energyDamage += extra.PureDamage;
                armor += extra.Armor;
                extraAttacks = Math.Max(extraAttacks, extra.Attacks);
                damagePercent += extra.DamageShare;
                if (extra.Notes != null) notes.AddRange(extra.Notes);
            }
            if (critExtra > 0f) { energyDamage += critExtra; notes.Add("keen"); }   // not a damage bonus: no swarm halving twice
            // ★ v0.3.21: invisible (BuffInvisibility; UnitPartConcealment.Calculate, RuleCalculateAttackBonus,
            // RuleCheckTargetFlatFooted): enemies that cannot see invisible miss it half the time, and it attacks them at +2
            // while they lose their Dexterity to AC (sneak attack included). The kind an attack ends counts once: its
            // first attack and one round of cover. Nothing when it is invisible that way already.
            float invisibleShare = 0f, invisibleOnce = 0f;
            if (invisible != null && !AlreadyInvisible(ally, invisible))
            {
                invisibleShare = UnseenShare(ctx);
                if (invisible.Conditional) invisibleShare *= 0.5f;
                if (invisibleShare > 0f)
                {
                    int dex = 0;
                    try { dex = off.Enemy != null ? Mathf.Clamp(off.Enemy.Stats.Dexterity.Bonus, 0, 6) : 0; } catch { }
                    float bonus = 2f + dex;
                    float sneak = off.SneakDice > 0 && off.Enemy != null && !(off.Enemy.CombatState?.IsFlanked ?? false) ? 3.5f * off.SneakDice : 0f;
                    if (invisible.EndsOnAttack)
                        invisibleOnce = invisibleShare * (ValueModel.AttackBonusGain(off.FirstAttack, off.HitChance, bonus) + off.HitChance * sneak);
                    else
                    {
                        attack += bonus * invisibleShare;
                        damage += sneak * invisibleShare;
                    }
                    notes.Add($"unseen by {invisibleShare:P0}{(invisible.EndsOnAttack ? " until it attacks" : "")}");
                }
            }
            // ★ v0.3.70 playtest: a prohibition costs what the recipient's own spells and spell-like abilities were worth
            // over its best other main action in its own decisions (SpellEdgeMemory). A summon whose attacks are spell-like
            // (a Shadow Demon's breath, a Nabasu's Enervation) has no spellbook and used to count as a pure gainer; a
            // spellbook caster used to count 0 whatever its spells were worth. ★ v0.3.70 features review: unmeasured, a
            // spellbook caster is priced by an estimate from its spellbook (it counted 0, and lost its turn to the ban).
            float spellEdge = 0f;
            if (forbidsSpells)
            {
                if (TrySpellEdge(ally, out spellEdge, out _))
                    notes.Add(spellEdge > 0f ? $"stops its spells (-{spellEdge:0.#}/rd, measured)" : "stops spells it does not need now");
                else if (off.Caster)
                {
                    // ★ v0.3.70 features review: not measured yet - estimated from its spellbook (ValueModel.UnmeasuredSpellEdge).
                    spellEdge = UnmeasuredSpellEdgeOf(ally, off);
                    if (!(spellEdge > 0f))
                    {
                        result.Value = 0f;
                        result.Detail = "stops its spells";
                        return result;
                    }
                    notes.Add($"stops its spells (-{spellEdge:0.#}/rd, estimated before its first decision)");
                }
            }

            // --- offence: the recipient's own attacks ---
            float offencePerRound = 0f;
            if (off.DamagePerRound > 0f)
            {
                float d = oneAttack ? off.FirstAttack : off.DamagePerRound;
                float hits = oneAttack ? off.HitChance : off.HitsPerRound;
                if (through > 0f) { energyDamage += through; notes.Add($"gets {through:0.#} more past the enemy's defences"); }
                float weaponGain = ValueModel.AttackBonusGain(d, off.HitChance, attack) +
                                   CombatMath.PhysicalDamageGain(off.WeaponQuote, damage, oneAttack);   // ★ v1.0.5
                if (!oneAttack && TryAppraiseHeldWeaponLoss(ally, off, buffs, parts, out float heldWeaponLoss))
                    weaponGain = heldWeaponLoss;
                offencePerRound = weaponGain +
                                  ValueModel.DamageBonusGain(hits, energyDamage) + (oneAttack ? 0f : extraAttacks * off.FirstAttack) +
                                  d * damagePercent;   // ★ v0.3.21: a share more of what its attacks deal (Dragon Might)
                if (damagePercent > 0f) notes.Add($"damage +{damagePercent:P0}");
                // A recipient that also casts spells uses its weapon only part of the time.
                if (off.Caster) offencePerRound *= 0.5f;
                if (flatCritEdge > 0 || maxCritMult > 0)
                {
                    float critGain = ItemReadingRules.CritUpgradeValue(
                        off.DamagePerRound * (off.Caster ? 0.5f : 1f),
                        off.HitChance, off.BaseThreat, off.DoubleEdge, off.CritMultiplier,
                        flatCritEdge, maxCritMult, off.CanCrit);
                    if (critGain > 0f)
                    {
                        offencePerRound += critGain;
                        notes.Add($"crit {(flatCritEdge > 0 ? $"+{flatCritEdge} edge" : "")}{(maxCritMult > 0 ? $" +{maxCritMult}x" : "")}");
                    }
                }
                if (attack != 0f) notes.Add($"attack {attack:+0.#;-0.#}");
                if (damage != 0f || energyDamage != 0f) notes.Add($"damage {damage + energyDamage:+0.#;-0.#} x{hits:0.#} hits");
                if (extraAttacks > 0f && !oneAttack) notes.Add($"+{extraAttacks:0} attack");
                if (offencePerRound != 0f) notes.Add($"({off.DamagePerRound:0.#} dmg/rd at {off.HitChance:P0}{(off.Caster ? ", half: casts" : "")})");
            }
            else if (through > 0f)
            {
                // Its hits do nothing now: with the enhancement they do.
                float hits = off.WeaponQuote == null ? 0f : oneAttack ? off.WeaponQuote.FirstHitChance : CombatMath.HitsPerRound(off.WeaponQuote);
                offencePerRound = ValueModel.DamageBonusGain(hits, through) * (off.Caster ? 0.5f : 1f);
                notes.Add($"its weapon does nothing to {off.WeaponTarget?.CharacterName} without it: {through:0.#} a hit x{hits:0.#}");
            }
            else if (attack > 0f || damage > 0f || extraAttacks > 0f || energyDamage > 0f || damagePercent > 0f)
                notes.Add("no weapon attack to improve");
            offencePerRound += clawGain * (off.Caster ? 0.5f : 1f);   // ★ v1.0.3: also when bare hands do nothing (damage reduction)
            // ★ v0.3.28 test 10: a kineticist's blast damage bonus from its main stat: one blast a round at its weapon's hit
            // chance (or an even chance with no weapon estimate), at half while it also has a weapon attack it often uses.
            if (blastDamage > 0f)
            {
                float land = off.HitChance > 0f ? off.HitChance : 0.5f;
                float share = off.DamagePerRound > 0f ? 0.5f : 1f;
                offencePerRound += blastDamage * land * share;
                notes.Add($"blasts {blastDamage:+0.#} damage");
            }
            // ★ v0.3.21 (gaps): spellcasting boosts - for a recipient that casts, by how much better its spells land
            // (ValueModel.SpellcastingGain), its casting worth per round by its caster level.
            if ((spellDc > 0f || spellLevel > 0f || spellPenetration > 0f) && castingStat.HasValue)
            {
                int level = 1;
                try { level = Math.Max(1, ally.Descriptor.Spellbooks.Max(b => b.CasterLevel)); } catch { }
                float resistant = 0f;
                try
                {
                    var fighting = ctx.Enemies.Where(e => !CombatMath.IsDisabled(e)).ToList();
                    if (fighting.Count > 0) resistant = fighting.Count(e => (e.Get<Kingmaker.UnitLogic.Parts.UnitPartSpellResistance>()?.GetValue((Kingmaker.UnitLogic.Mechanics.MechanicsContext)null) ?? 0) > 0) / (float)fighting.Count;
                }
                catch { }
                float gain = ValueModel.SpellcastingGain(ValueModel.PerRound(level), spellDc, spellLevel, spellPenetration, resistant);
                if (gain > 0f)
                {
                    offencePerRound += gain;
                    notes.Add($"spells{(spellDc > 0f ? $" DC +{spellDc:0.#}" : "")}{(spellLevel > 0f ? $" CL +{spellLevel:0.#}" : "")}" +
                              $"{(spellPenetration > 0f ? $" pen +{spellPenetration:0.#}" : "")}");
                }
            }
            else if (spellDc > 0f || spellLevel > 0f || spellPenetration > 0f) notes.Add("casts no spells");
            // ★ v0.3.21: See Invisibility / True Seeing - the miss chance it takes away from its attacks on the enemies now:
            // invisible ones (50 %), and Blur / Displacement for True Seeing (UnitPartConcealment.Calculate).
            if (sight > 0f)
            {
                float removable = RemovableMiss(ctx, ally, sight >= 2f);
                if (removable > 0f && off.DamagePerRound > 0f)
                {
                    // ★ v0.3.28 test 3: of the damage before the miss chance - the estimate has the target's taken off already.
                    offencePerRound += (oneAttack ? off.FirstAttack : off.DamagePerRound) / Math.Max(0.05f, off.SeenPass) * removable *
                                       (off.Caster ? 0.5f : 1f);
                    notes.Add($"sees through {removable:P0} miss");
                }
                else notes.Add("nothing hidden to see");
            }
            if (off.Caster) invisibleOnce *= 0.5f;

            // --- defence: what comes at it ---
            float keptPerRound = 0f;
            float total = rounds;
            // ★ v1.0.3 review4: what it answers of the enemies' own casts (TacticalEngine.CounterBuffs.cs).
            float heldWorth = 0f;
            string answers = null;
            float? castsKept = saveGains == null && spellBlocks == null ? 0f
                : CastProtection(ctx, ally, def, saveGains, spellBlocks, total, out heldWorth, out answers);
            if (answers != null) notes.Add($"answers {answers} ({castsKept:0.#}/rd{(heldWorth != 0f ? $", losing it {heldWorth:+0.#;-0.#}" : "")})");
            if (def.Incoming > 0f)
            {
                float armorProtection = ValueModel.ArmorGain(def.AttackIncoming, def.AttackHitChance, armor);
                if (TryArmorProtectionFromQuote(def, armor, s_AppraiseWithout != null, out float fromRolls))
                    armorProtection = fromRolls;
                keptPerRound += armorProtection;
                // ★ v0.3.21: invisibility's cover - one round for the kind its first attack ends.
                float unseen = invisibleShare * 0.5f * (invisible != null && invisible.EndsOnAttack ? 1f / Math.Max(1f, total) : 1f);
                keptPerRound += def.AttackIncoming * Math.Max(Math.Max(concealment, miss), unseen);
                // ★ v0.3.21: immunities read as large save bonuses; together at most half of what comes at it.
                // ★ v1.0.3 review4: the enemies' casts one by one and what their hits carry; the flat price stays for a quarter, for
                // what the assessment does not see, and in full before there is one.
                float flatSaves = def.Incoming * CounterBuffRules.FlatPerPoint * Math.Min(saves, 20f);
                keptPerRound += castsKept.HasValue
                    ? CounterBuffRules.SavesKept(castsKept.Value + def.Incoming * def.RiderShare *
                                                 Mathf.Clamp(CounterBuffRules.RiderPerPoint * saves, -1f, 1f), flatSaves)
                    : flatSaves;
                float hitsOnIt = def.PerHit > 0f ? def.Incoming / def.PerHit : 1f;
                float imageHits = def.AttackPerHit > 0f ? def.AttackIncoming / def.AttackPerHit : (def.AttackIncoming > 0f ? 1f : 0f);
                // ★ v0.3.21: fast healing gives back what it loses, up to its rate, each round.
                if (fastHealing > 0f) keptPerRound += Math.Min(def.Incoming, fastHealing);
                keptPerRound += extra.Kept;
                if (physicalDr > 0f) keptPerRound += Math.Min(def.Incoming * 0.8f, physicalDr * hitsOnIt);
                // ★ test1 fixes: compare each native energy separately against matching offence evidence. Same-type
                // layers are alternatives, not added pools/rates; this conservatively avoids double-crediting overlap.
                foreach (var entry in energyProtection)
                {
                    def.EnergyShares.TryGetValue(entry.Key, out float share);
                    float matching = def.Incoming * Mathf.Clamp01(share);
                    if (!(matching > 0f))
                    {
                        notes.Add($"{entry.Key} protection: no matching incoming damage");
                        continue;
                    }
                    var current = EnergyProtectionOf(def, ally, entry.Key);
                    def.EnergyPacketSizes.TryGetValue(entry.Key, out float packetSize);
                    float energyHits = ValueModel.EnergyHitsPerRound(matching, packetSize);
                    float kept = current.Immune || current.Covered ? 0f : entry.Value.Max(layer =>
                        ValueModel.EnergyProtectionPerRound(matching, energyHits, total, layer.Resistance, layer.Pool,
                            layer.Immunity, current.Resistance, current.Pooled));
                    keptPerRound += kept;
                    notes.Add($"{entry.Key} protection keeps {kept:0.#}/rd (matching {matching:0.#}/rd)");
                }
                if (protections != null)
                {
                    float kept = TypedProtectionPerRound(ctx, ally, def, protections);
                    keptPerRound += kept;
                    notes.Add($"matching spell/control protection keeps {kept:0.#}/rd");
                }
                float absorbed = ValueModel.TempHpAbsorbed(tempHp + conHp * 0.5f, def.Incoming, total) +
                                 ValueModel.MirrorImagesAbsorbed(images, imageHits, def.AttackPerHit > 0f ? def.AttackPerHit : def.AttackIncoming, total);
                keptPerRound += absorbed / Math.Max(1f, total);
                if (armor != 0f) notes.Add($"AC {armor:+0.#;-0.#}");
                if (concealment > 0f || miss > 0f) notes.Add($"miss {Math.Max(concealment, miss):P0}");
                if (saves != 0f) notes.Add($"saves {saves:+0.#;-0.#}");
                if (tempHp > 0f) notes.Add($"{tempHp:0} temp HP");
                if (images > 0f) notes.Add($"{images:0.#} images");
                if ((armor != 0f || concealment > 0f || miss > 0f || unseen > 0f || images > 0f) &&
                    def.AttackIncoming < def.Incoming)
                    notes.Add($"attack defences use {def.AttackIncoming:0.#}/rd at {def.AttackHitChance:P0} (automatic swarm harm excluded)");
                if (physicalDr > 0f) notes.Add(physicalDr >= 999f ? "immune to physical damage" : $"DR {physicalDr:0}");
                if (keptPerRound != 0f) notes.Add($"({(def.Expected ? "expects" : "takes")} {def.Incoming:0.#}/rd, hit at {def.EnemyHitChance:P0})");
            }
            else if (armor > 0f || concealment > 0f || tempHp > 0f || images > 0f || physicalDr > 0f || energyProtection.Count > 0)
                notes.Add("nothing attacks it now");

            keptPerRound -= extra.Suffered;   // ★ v1.0.6 review2: what it does to itself needs no attacker

            // ★ v0.3.21 (gaps): what its hits do to the enemy it would attack - a debuff (as the control section values one)
            // for the rounds it lasts, a kill once - by the chance that at least one hit lands each round.
            float onHitOnce = 0f;
            if (onHit.Count > 0 && off.DamagePerRound > 0f && off.Enemy != null)
            {
                float perHitChance = Mathf.Clamp01(off.HitChance);
                int attacks = Math.Max(1, Mathf.RoundToInt(off.HitsPerRound / Math.Max(0.05f, perHitChance)));
                float onHitRound = 0f, onHitKill = 0f;
                bool hinders = false;
                foreach (var p in onHit)
                {
                    float h = perHitChance * p.Chance * (p.CritOnly ? Mathf.Clamp01(off.BaseThreat) * perHitChance : 1f);
                    float landed = p.FirstOnly ? h : 1f - Mathf.Pow(1f - h, attacks);
                    float condWeight = (p.Conditional ? 0.5f : 1f) * (off.Caster ? 0.5f : 1f);
                    if (p.Kind == BuffPartKind.OnHitKill)
                    {
                        float fShare = p.FactConditions != null || p.FactAlignment != AlignmentComponent.None
                            ? EnemyFactShare(ctx, p) : 1f;
                        var killTarget = (p.FactConditions != null || p.FactAlignment != AlignmentComponent.None)
                            ? BestFactEnemy(ctx, p)
                            : off.Enemy;
                        if (fShare <= 0f || killTarget == null) continue;
                        float fail = OnHitFail(p, ability, abilityCtx, killTarget);
                        float killGain = ItemReadingRules.OnHitKillValue(landed * condWeight, fShare, fail, CombatMath.TargetWorth(killTarget));
                        onHitKill = Math.Max(onHitKill, killGain);
                    }
                    else
                    {
                        // ★ v1.0.3 review4: the save's real difficulty and the target's immunities, no longer a flat half and none.
                        float w = landed * OnHitFail(p, ability, abilityCtx, off.Enemy) * condWeight;
                        if (w <= 0f) continue;
                        if (p.HitBuff != null && AbilityProfile.IsHarmfulBuff(p.HitBuff, carriers: false) && !off.Enemy.Buffs.HasFact(p.HitBuff) &&
                            !CombatMath.BuffImmune(off.Enemy, p.HitBuff, caster, (ability?.SpellDescriptor ?? SpellDescriptor.None) | p.HitGuard))
                        {
                            float perRound = w * CombatMath.ControlWorth(off.Enemy) *
                                             HarmShareIn(ctx, abilityCtx, off.Enemy, new List<BlueprintBuff> { p.HitBuff });
                            // A coating spent by one hit still leaves its effect for as long as that lasts (Drow Poison: a minute), within
                            // the horizon a control has.
                            if (oneAttack && ability != null && p.HitRounds > 1f)
                                onHitOnce = Math.Max(onHitOnce, perRound * ExpectedHold(ctx, ability, p.HitBuff, off.Enemy,
                                                                                         Math.Min(p.HitRounds, Math.Min(ctx.ExpectedRounds, 3f))));
                            else onHitRound = Math.Max(onHitRound, perRound);
                            hinders |= perRound > 0f;
                        }
                    }
                }
                offencePerRound += onHitRound;
                if (hinders) notes.Add($"hits hinder {off.Enemy.CharacterName}{(onHitOnce > 0f ? $" {onHitOnce:0.#}" : "")}");
                if (onHitKill > 0f) notes.Add($"hits may kill {off.Enemy.CharacterName}");
                onHitOnce = Math.Max(onHitOnce, onHitKill);
            }

            float retalGain = 0f;
            if (retalMeleeDamage > 0f && def.MeleeAttackIncoming > 0f &&
                !(def.MeleeAttacker == null && (def.AttackQuote?.IsRanged ?? false)))
            {
                float meleeGain = Math.Min(RetaliationFrom(ctx, ally, retalMeleeDamage, rounds, meleeOnly: true),
                    ItemReadingRules.RetaliationValue(def.MeleeAttackIncoming, def.MeleeAttackPerHit, retalMeleeDamage, rounds));
                if (meleeGain > 0f) { retalGain += meleeGain; notes.Add($"retaliation ~{retalMeleeDamage:0.#}/hit"); }
            }
            if (retalDamage > 0f && def.AttackIncoming > 0f)
            {
                float anyGain = Math.Min(RetaliationFrom(ctx, ally, retalDamage, rounds, meleeOnly: false),
                    ItemReadingRules.RetaliationValue(def.AttackIncoming, def.AttackPerHit, retalDamage, rounds));
                if (anyGain > 0f) { retalGain += anyGain; notes.Add($"retaliation ~{retalDamage:0.#}/hit"); }
            }

            float speedGain = 0f;
            if (speedBonus > 0f)
            {
                if (!off.Ranged && off.Enemy != null && off.DamagePerRound > 0f && CanWalkOn(ally) && CanAttackWith(ally))
                {
                    float dist = Vector3.Distance(ally.Position, off.Enemy.Position);
                    float meleeReach = Math.Max(1.8f, off.Weapon?.AttackRange.Meters ?? 1.8f);
                    float moveRange = MoveMetersOf(ctx, ally);
                    speedGain = ItemReadingRules.MovementSpeedValue(speedBonus, true, dist, meleeReach, moveRange,
                        off.DamagePerRound * (off.Caster ? 0.5f : 1f), rounds);
                    if (speedGain > 0f) notes.Add($"speed +{speedBonus:0} ft");
                    else notes.Add("already in melee reach");
                }
                else notes.Add("no melee speed gain");
            }

            float offenceValue = offencePerRound * rounds + invisibleOnce + onHitOnce + retalGain + speedGain + extra.Once - SpellEdgeMemory.Loss(spellEdge, rounds);
            float currentIncoming = def.Incoming + CombatMath.AttachedDamageOf(ctx, ally).NextRisk;
            if (completeDamageImmunity)
            {
                if (HasCompleteDamageImmunity(ally))
                    notes.Add("already immune to all HP damage");
                else if (currentIncoming > 0f)
                {
                    keptPerRound = currentIncoming;
                    notes.Add($"immune to all HP damage ({currentIncoming:0.#}/rd)");
                }
                else
                    notes.Add("immune to all HP damage (no incoming damage)");
            }
            // ★ v0.3.50 review2: the holder already has this protection. Its removal raises current danger; do not
            // value another reduction below the already-protected baseline, especially at a d20/HP floor.
            float defenceValue = s_AppraiseWithout == null
                ? ValueModel.PreventionValue(keptPerRound, rounds, def.Hp, currentIncoming, def.Worth)
                : ValueModel.HeldPreventionLoss(keptPerRound, rounds, def.Hp, currentIncoming, def.Worth);
            defenceValue += heldWorth;
            if (cumulativeHit && off.DamagePerRound > 0f)
            {
                float cumGain = ItemReadingRules.CumulativeHitDamageBonus(off.HitsPerRound, off.HitChance, rounds) *
                                (off.Caster ? 0.5f : 1f);
                if (cumGain > 0f) { offenceValue += cumGain; notes.Add("cumulative hit dmg"); }
            }
            if (sneakDice > 0f && off.DamagePerRound > 0f && off.CanCrit)
            {
                float flankShare = off.Enemy?.CombatState?.IsFlanked == true ? 0.7f
                    : ctx.Allies.Any(a => a != ally && !UsesRangedWeapon(a)) ? 0.4f : 0.2f;
                float sneakGain = ItemReadingRules.SneakDiceDamage(sneakDice, off.HitChance, off.HitsPerRound, flankShare, rounds) *
                                  (off.Caster ? 0.5f : 1f);
                if (sneakGain > 0f) { offenceValue += sneakGain; notes.Add($"+{sneakDice:0}d6 sneak"); }
            }
            if (missStackBonus > 0f && off.DamagePerRound > 0f)
            {
                float missGain = ItemReadingRules.MissEscalationAttackBonus(
                    missStackBonus, off.HitChance, off.DamagePerRound * (off.Caster ? 0.5f : 1f), rounds);
                if (missGain > 0f) { offenceValue += missGain; notes.Add("miss escalation"); }
            }
            if (armorSpeedImmunity && off.Enemy != null && !off.Ranged && off.DamagePerRound > 0f &&
                !(ally.Descriptor?.State?.Features?.ImmuneToArmorSpeedPenalty ?? true))
            {
                var armorGroup = ally.Body?.Armor?.MaybeArmor?.Blueprint?.ProficiencyGroup
                    ?? Kingmaker.Blueprints.Items.Armors.ArmorProficiencyGroup.None;
                if (armorGroup == Kingmaker.Blueprints.Items.Armors.ArmorProficiencyGroup.Medium ||
                    armorGroup == Kingmaker.Blueprints.Items.Armors.ArmorProficiencyGroup.Heavy)
                {
                    float dist = Vector3.Distance(ally.Position, off.Enemy.Position);
                    float meleeReach = Math.Max(1.8f, off.Weapon?.AttackRange.Meters ?? 1.8f);
                    float moveRange = MoveMetersOf(ctx, ally);
                    float armorSpeedGain = ItemReadingRules.MovementSpeedValue(10f, true, dist, meleeReach, moveRange,
                        off.DamagePerRound * (off.Caster ? 0.5f : 1f), rounds);
                    if (armorSpeedGain > 0f) { offenceValue += armorSpeedGain; notes.Add("armor speed penalty removed"); }
                }
            }
            if (guaranteedDispel && HasCombatDispelAbility(ally))
            {
                float enemyBuffWorth = EstimateEnemyBuffsForDispel(ctx);
                float dispelGain = ItemReadingRules.GuaranteedDispelValue(enemyBuffWorth, 0.5f);
                if (dispelGain > 0f) { offenceValue += dispelGain; notes.Add("guaranteed 20 on dispel"); }
            }
            if ((metaEmpower || metaMaximize) && HasEmpowerableConsumable(ally))
            {
                float metaGain = ItemReadingRules.ConsumableMetamagicValue(
                    metaEmpower, metaMaximize, ValueModel.PerRound(Math.Max(1, casterLevel)) * 1.5f);
                if (metaGain > 0f) { offenceValue += metaGain; notes.Add("consumable metamagic"); }
            }
            if (summonInfusion && HasSummonAbility(ally))
            {
                float infGain = ItemReadingRules.SummonInfusionValue(
                    0.75f, ValueModel.PerRound(Math.Max(1, casterLevel)) * 0.6f, Math.Max(1, Mathf.RoundToInt(rounds)));
                if (infGain > 0f) { offenceValue += infGain; notes.Add("summon infusion"); }
            }
            if (bombIntBonus > 0f && HasBombAbility(ally))
            {
                float intMod = Math.Max(0, ally.Stats?.Intelligence?.Bonus ?? 0);
                float bombGain = ItemReadingRules.BombIntDamageValue(
                    intMod > 0f ? intMod : bombIntBonus, Math.Min(3f, rounds), off.HitChance > 0f ? off.HitChance : 0.7f);
                if (bombGain > 0f) { offenceValue += bombGain; notes.Add($"+{intMod:0} bomb INT dmg"); }
            }
            if (trapGranted > 0f)
            {
                int nearEnemies = 0;
                for (int i = 0; i < ctx.Enemies.Count; i++)
                {
                    var en = ctx.Enemies[i];
                    if (en != null && !CombatMath.IsDisabled(en) && Vector3.Distance(ally.Position, en.Position) <= 15f)
                        nearEnemies++;
                }
                float trapGain = ItemReadingRules.TrapGrantValue(nearEnemies, 10.5f, 1f);
                if (trapGain > 0f) { offenceValue += trapGain; notes.Add("grants area traps"); }
            }

            if (nimbusShare > 0f)
            {
                float spellIncoming = Math.Max(0f, def.Incoming - def.AttackIncoming);
                float nimbusGain = ItemReadingRules.NimbusDamageValue(spellIncoming, nimbusShare, rounds);
                if (nimbusGain > 0f) { defenceValue += nimbusGain; notes.Add($"nimbus -{nimbusShare:P0} spell dmg"); }
            }
            if (aooImmunity && def.AttackPerHit > 0f)
            {
                int engagers = ally.CombatState?.EngagedBy?.Count ?? 0;
                if (engagers > 0)
                {
                    float aooGain = ItemReadingRules.AoOImmunityValue(Math.Min(3f, engagers), def.AttackPerHit);
                    if (aooGain > 0f) { defenceValue += aooGain; notes.Add("immune to AoO"); }
                }
            }
            if (deathSaveHeal > 0f)
            {
                float deathRisk = RiskMath.RoundDropChance(def.Hp, def.Incoming);
                float deathGain = ItemReadingRules.DeathSaveNetValue(deathRisk, deathSaveHeal, def.Worth);
                if (deathGain > 0f) { defenceValue += deathGain; notes.Add($"death-save heal {deathSaveHeal:0}"); }
            }
            if (nextAttackPenalty > 0f)
            {
                float hitPer = def.AttackPerHit > 0f ? def.AttackPerHit : def.PerHit;
                float nextGain = ItemReadingRules.NextAttackDefenseValue(hitPer, def.AttackHitChance,
                    Mathf.RoundToInt(nextAttackPenalty), def.Hp, def.Worth);
                if (nextGain > 0f) { defenceValue += nextGain; notes.Add($"next attacker -{nextAttackPenalty:0}"); }
            }
            if (critImmunity && def.AttackIncoming > 0f)
            {
                float avgHits = def.AttackPerHit > 0f ? def.AttackIncoming / def.AttackPerHit : 2f;
                float critImmGain = ItemReadingRules.CritImmunityValue(def.AttackIncoming, 0.10f, rounds, critImmunityOneAttack, avgHits);
                if (critImmGain > 0f) { defenceValue += critImmGain; notes.Add(critImmunityOneAttack ? "crit immune (1 attack)" : "crit immune"); }
            }
            if (extra.Fortified > 0f && !critImmunity && def.AttackIncoming > 0f)
                defenceValue += extra.Fortified * ItemReadingRules.CritImmunityValue(def.AttackIncoming, 0.10f, rounds, false,
                    def.AttackPerHit > 0f ? def.AttackIncoming / def.AttackPerHit : 2f);
            // A summon is temporary and replaceable: half (as everywhere, ValueModel.SummonFactor).
            string endNote = null;
            float endDrawback = s_AppraiseWithout == null
                ? DeactivatedDrawbackCost(ctx, caster, ability, abilityCtx, casterLevel, buffs, ally, def,
                    completeDamageImmunity, currentIncoming, keptPerRound, rounds, duration, out endNote)
                : 0f;
            if (!string.IsNullOrEmpty(endNote)) notes.Add(endNote);
            result.Value = (offenceValue + defenceValue) * RoleWeight(ctx, ally == ctx.Unit ? RoleCategory.SelfBuff : RoleCategory.AllyBuff) * (IsSummon(ally) ? ValueModel.SummonFactor : 1f) - endDrawback;
            result.Detail = $"{string.Join(", ", notes)} over {rounds:0.#} rd" +
                            (duration > 0f && !oneAttack ? $" (lasts {duration:0.#})" : oneAttack ? " (one attack/roll)" : "") +
                            (unread.Count > 0 ? $"; not read: {string.Join(",", unread.Take(3))}" : "");
            s_LastAppraisal[key] = $"{result.Value:0.#}: {result.Detail}";
            return result;
        }

        /// <summary>★ v0.7.50 item reading 4a (v0.7.0 review: FactsAll): whether <paramref name="enemy"/> is one the part works against, by the game's
        /// test: the fact(s) (any one; all of them for the Multiple components, <see cref="BuffPart.FactsAll"/>), the
        /// alignment, or the absence of the fact (ACBonusAgainstFactOwner.NoFact).</summary>
        private static bool EnemyMatchesFact(UnitEntityData enemy, BuffPart p)
        {
            if (enemy?.Descriptor == null || CombatMath.IsDisabled(enemy)) return false;
            try
            {
                if (p.FactAlignment != AlignmentComponent.None &&
                    !Kingmaker.Enums.AlignmentExtension.HasComponent(enemy.Descriptor.Alignment.ValueRaw, p.FactAlignment))
                    return false;
                var facts = p.FactConditions;
                if (facts == null || facts.Length == 0) return true;
                bool any = false, all = true;
                for (int i = 0; i < facts.Length; i++)
                {
                    var f = facts[i];
                    if (f == null) continue;
                    if (enemy.Descriptor.HasFact(f)) any = true;
                    else all = false;
                }
                bool has = p.FactsAll ? any && all : any;
                return p.FactInverted ? !has : has;
            }
            catch { return false; }
        }

        private static float EnemyFactShare(TacticalContext ctx, BuffPart p)
        {
            if (ctx?.Enemies == null || ctx.Enemies.Count == 0) return 0f;
            int total = 0, matched = 0;
            for (int i = 0; i < ctx.Enemies.Count; i++)
            {
                var enemy = ctx.Enemies[i];
                if (enemy == null || CombatMath.IsDisabled(enemy)) continue;
                total++;
                if (EnemyMatchesFact(enemy, p)) matched++;
            }
            return total == 0 ? 0f : matched / (float)total;
        }

        private static UnitEntityData BestFactEnemy(TacticalContext ctx, BuffPart p)
        {
            if (ctx?.Enemies == null) return null;
            UnitEntityData best = null;
            float bestWorth = -1f;
            for (int i = 0; i < ctx.Enemies.Count; i++)
            {
                var enemy = ctx.Enemies[i];
                if (!EnemyMatchesFact(enemy, p)) continue;
                float w = CombatMath.TargetWorth(enemy);
                if (w > bestWorth) { bestWorth = w; best = enemy; }
            }
            return best;
        }

        private static float EstimateRetaliationDamage(AbilityData ability, MechanicsContext abilityCtx,
                                                       int casterLevel, BuffPart p, UnitEntityData attacker)
        {
            try
            {
                var deal = p.RetaliationDamage;
                if (deal == null && p.RetaliationSpell != null)
                {
                    var run = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityEffectRunAction>(p.RetaliationSpell);
                    var actions = run?.Actions?.Actions;
                    if (actions != null)
                        for (int i = 0; i < actions.Length; i++)
                            if (actions[i] is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage dd && dd.Value != null)
                            { deal = dd; break; }
                }
                if (deal?.Value == null) return 0f;
                int cl = casterLevel;
                var srcBp = (Kingmaker.Blueprints.BlueprintScriptableObject)p.RetaliationSpell ?? p.Owner;
                var rankCfg = srcBp != null ? Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<ContextRankConfig>(srcBp) : null;
                if (rankCfg != null && RankUseMax != null && RankMax != null && Equals(RankUseMax.GetValue(rankCfg), true))
                    cl = Math.Min(cl, Convert.ToInt32(RankMax.GetValue(rankCfg)));
                float mean = CombatMath.EvaluateDice(deal.Value, abilityCtx, cl);
                if (deal.Value.BonusValue?.ValueType == ContextValueType.Rank && mean <= CombatMath.EvaluateDice(new ContextDiceValue { DiceType = deal.Value.DiceType, DiceCountValue = deal.Value.DiceCountValue }, abilityCtx, cl))
                    mean = CombatMath.EvaluateDice(new ContextDiceValue { DiceType = deal.Value.DiceType, DiceCountValue = deal.Value.DiceCountValue }, abilityCtx, cl) + Math.Max(1, cl);
                mean = Math.Max(0f, mean);
                if (mean > 0f && attacker != null)
                    mean = CombatMath.AfterTargetReduction(attacker, deal, mean, ability);
                if (mean > 0f)
                    mean *= CombatMath.ShadowShare(ability, attacker);
                return Math.Max(0f, mean);
            }
            catch { return 0f; }
        }

        internal static bool BuffContextAddsEquipmentParts(AbilityProfile profile, List<BlueprintBuff> buffs)
        {
            if (profile.WeaponEnchants.Count > 0) return true;
            // List's concrete enumerator avoids the boxed LINQ enumeration in this now-hot metadata predicate.
            foreach (var buff in buffs)
                if (Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor>(buff) != null ||
                    BuffPartsReader.VestmentOf(buff) != null)
                    return true;
            return false;
        }

        /// <summary>
        /// The real duration in rounds the ability gives <paramref name="buff"/>: its DurationValue worked out with the
        /// ability's context (caster level, ranks), doubled by Extend; -1 when it cannot be known (copies a parent).
        /// </summary>
        private static float EffectiveRounds(AbilityData ability, AbilityProfile profile, BlueprintBuff buff,
                                             Kingmaker.UnitLogic.Abilities.AbilityExecutionContext abilityCtx)
        {
            try
            {
                var apply = profile.ApplicationOf(buff);
                if (apply == null) return -1f;
                if (apply.Permanent) return 100f;
                if (apply.SameDuration) return -1f;
                if (apply.UseDurationSeconds) return Math.Max(1f, apply.DurationSeconds / 6f);
                return DurationRounds(apply.DurationValue, ability, abilityCtx);
            }
            catch
            {
                return -1f;
            }
        }

        /// <summary>A ContextDurationValue in rounds with the ability's context, doubled by Extend; -1 when unknown.</summary>
        private static float DurationRounds(ContextDurationValue d, AbilityData ability, MechanicsContext abilityCtx)
        {
            if (d == null) return -1f;
            try
            {
                float rate = d.Rate == DurationRate.Rounds ? 1f : d.Rate == DurationRate.Minutes ? 10f :
                             d.Rate == DurationRate.TenMinutes ? 100f : d.Rate == DurationRate.Hours ? 600f : 14400f;
                int sides = d.DiceType.Sides();
                float dice = sides <= 0 ? 0f : CombatMath.EvaluateValue(d.DiceCountValue, abilityCtx, 0) * (sides + 1) / 2f;
                float rounds = (dice + CombatMath.EvaluateValue(d.BonusValue, abilityCtx, 0)) * rate;
                bool extended = false;
                try { extended = d.IsExtendable && ability.HasMetamagic(Kingmaker.UnitLogic.Abilities.Metamagic.Extend); } catch { }
                if (extended) rounds *= 2f;
                return rounds > 0f ? rounds : -1f;
            }
            catch
            {
                return -1f;
            }
        }

        private static readonly System.Reflection.FieldInfo ArmorEnchantmentsField =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor), "m_Enchantments");
        private static readonly System.Reflection.FieldInfo ArmorScalingField =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor), "m_Scaling");
        private static readonly System.Reflection.FieldInfo ArmorItemTypeField =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor), "m_ItemType");

        /// <summary>★ v1.0.3 review6: Tabletop Tweaks' Magical Vestment (MagicalVestmentComponent): the bonus of the caster's level on
        /// the armor worn or the shield, over its own enhancement; without armor, an armor bonus to AC (cloth counts as armor).</summary>
        private static void VestmentPart(MechanicsContext abilityCtx, BlueprintBuff buff, Kingmaker.Blueprints.BlueprintComponent vestment, UnitEntityData ally, List<BuffPart> parts)
        {
            var part = new BuffPart { Kind = BuffPartKind.ArmorClass, Owner = buff };
            try
            {
                int most = Analysis.StockComponents.Field<Kingmaker.Blueprints.BlueprintItemEnchantmentReference[]>(vestment, "m_EnchantmentBlueprints")?.Length ?? 0;
                int bonus = Math.Min(most, CombatMath.EvaluateValue(Analysis.StockComponents.Field<ContextValue>(vestment, "EnchantLevel"), abilityCtx, 1));
                bool shield = Analysis.StockComponents.Field<bool>(vestment, "Shield");
                Kingmaker.Items.ItemEntity worn = shield ? ally.Body.SecondaryHand.MaybeShield?.ArmorComponent : ally.Body.Armor.MaybeArmor;
                if (worn != null) part.Fixed = Math.Max(0, bonus - Kingmaker.Designers.GameHelper.GetItemEnhancementBonus(worn));
                else if (!shield)
                {
                    part.Fixed = Math.Max(0, bonus);
                    part.Descriptor = Kingmaker.Enums.ModifierDescriptor.Armor;
                }
            }
            catch { part.Fixed = 0; }
            parts.Add(part);
        }

        /// <summary>
        /// ★ v0.3.25 (potions): Magical Vestment (BuffEnchantArmor) puts an armor enhancement on the recipient's body armor
        /// or on its shields (BuffEnchantArmor.OnActivate). An item's enhancement is the highest of its ArmorEnhancementBonus
        /// enchantments (GameHelper.GetItemEnhancementBonus): the AC it adds is what it has over the item's own, and nothing
        /// without the item. The enchantment is picked by the buff's scaling (BuffScaling.ScaleBuff), worked out here with the
        /// ability's caster level or the recipient's level. A part is always added, so a vestment that adds nothing is read as
        /// worth nothing rather than guessed.
        /// </summary>
        private static void ArmorEnchantParts(MechanicsContext abilityCtx, List<BlueprintBuff> buffs, UnitEntityData ally, List<BuffPart> parts)
        {
            foreach (var buff in buffs)
            {
                var vestment = BuffPartsReader.VestmentOf(buff);
                if (vestment != null) VestmentPart(abilityCtx, buff, vestment, ally, parts);
            }
            if (ArmorEnchantmentsField == null || ArmorScalingField == null || ArmorItemTypeField == null) return;
            foreach (var buff in buffs)
                foreach (var component in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor>(buff))
                {
                    int gain = 0;
                    try
                    {
                        var refs = ArmorEnchantmentsField.GetValue(component) as Kingmaker.Blueprints.BlueprintItemEnchantmentReference[];
                        var scaling = ArmorScalingField.GetValue(component) as Kingmaker.Designers.Mechanics.Buffs.BuffScaling;
                        bool armor = Convert.ToInt32(ArmorItemTypeField.GetValue(component)) == (int)Kingmaker.UnitLogic.FactLogic.BuffEnchantArmor.ItemType.Armor;
                        if (refs == null || refs.Length == 0 || scaling == null) continue;
                        int scale = 1;
                        int modifier = Math.Max(1, scaling.Modifier);
                        switch (scaling.TypeOfScaling)
                        {
                            case Kingmaker.Designers.Mechanics.Buffs.BuffScaling.ScalingType.ByCasterLevel:
                                scale = Math.Max(scaling.StartingMod + Math.Max(1, abilityCtx?.Params?.CasterLevel ?? 1) / modifier, scaling.Minimum); break;
                            case Kingmaker.Designers.Mechanics.Buffs.BuffScaling.ScalingType.ByBasicAttackBonus:
                                scale = Math.Max(scaling.StartingMod + ally.Stats.BaseAttackBonus.ModifiedValue / modifier, scaling.Minimum); break;
                            case Kingmaker.Designers.Mechanics.Buffs.BuffScaling.ScalingType.ByClassLevel:
                                scale = Math.Max(scaling.StartingMod + ally.Progression.GetClassLevel(scaling.ChosenClass) / modifier, scaling.Minimum); break;
                            case Kingmaker.Designers.Mechanics.Buffs.BuffScaling.ScalingType.ByLevel:
                                scale = Math.Max(scaling.StartingMod + ally.Progression.CharacterLevel / modifier, scaling.Minimum); break;
                        }
                        var enchantment = refs[Mathf.Clamp(scale - 1, 0, refs.Length - 1)]?.Get();
                        int bonus = enchantment == null ? 0 : Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.Blueprints.Items.Ecnchantments.ArmorEnhancementBonus>(enchantment)?.EnhancementValue ?? 0;
                        var items = armor
                            ? new List<Kingmaker.Items.ItemEntity> { ally.Body.Armor.MaybeArmor }
                            : ally.Body.Items.OfType<Kingmaker.Items.ItemEntityShield>().Cast<Kingmaker.Items.ItemEntity>().ToList();
                        foreach (var item in items.Where(i => i != null))
                            gain = Math.Max(gain, bonus - Kingmaker.Designers.GameHelper.GetItemEnhancementBonus(item));
                    }
                    catch { gain = 0; }
                    parts.Add(new BuffPart { Kind = BuffPartKind.ArmorClass, Owner = buff, Fixed = Math.Max(0, gain) });
                }
        }

        /// <summary>
        /// ★ v0.3.25 (potions): what an alignment on the recipient's weapon damage (Align Weapon, Bless Weapon) gets through on
        /// each hit on the enemy it would attack: its highest physical damage reduction bypassed by that alignment alone
        /// (AddDamageResistancePhysical: "or" bypasses, or alignment its only one; one that also needs a material is left out),
        /// up to the hit's damage. Nothing when the weapon has that alignment already, or the enemy's "or" reduction falls to
        /// the weapon's enhancement anyway.
        /// </summary>
        private static float AlignmentBypass(UnitEntityData ally, Offence off, Kingmaker.Enums.Damage.DamageAlignment alignment)
        {
            var enemy = off.Enemy;
            var weapon = off.Weapon;
            if (enemy == null || weapon == null || alignment == 0) return 0f;
            try
            {
                foreach (var enchantment in weapon.Enchantments)
                    if (enchantment.SelectComponents<Kingmaker.Designers.Mechanics.Facts.WeaponAlignment>().Any(a => (a.Alignment & alignment) != 0)) return 0f;
                var reduction = enemy.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>();
                // ★ v1.0.3 review6: with Tabletop Tweaks the reduction is in its own part: two readings of the damage rule.
                if (reduction == null)
                    return CombatMath.DamagePropertyGain(ally, enemy, weapon, new Kingmaker.UnitLogic.FactLogic.AddOutgoingPhysicalDamageProperty
                    {
                        AddAlignment = true, Alignment = alignment
                    });
                int enhancement = Kingmaker.Designers.GameHelper.GetItemEnhancementBonus(weapon);
                float best = 0f;
                foreach (var source in reduction.AllSources)
                {
                    if (!(source?.Settings is Kingmaker.UnitLogic.FactLogic.AddDamageResistancePhysical dr) || !dr.BypassedByAlignment ||
                        (dr.Alignment & alignment) == 0) continue;
                    bool alone = dr.Or || !(dr.BypassedByMaterial || dr.BypassedByForm || dr.BypassedByMagic || dr.BypassedByReality ||
                                            dr.BypassedByWeaponType || dr.BypassedByMeleeWeapon || dr.BypassedByEpic);
                    if (!alone) continue;
                    if (dr.Or && dr.BypassedByMagic && enhancement >= dr.MinEnhancementBonus) continue;
                    best = Math.Max(best, source.GetCurrentValue());
                }
                return Math.Min(best, Math.Max(0f, off.PerHit));
            }
            catch { return 0f; }
        }

        /// <summary>
        /// ★ v0.3.21: adds the parts of the weapon enchantments <paramref name="profile"/> puts on <paramref name="ally"/>'s
        /// weapon (AbilityProfile.WeaponEnchants), each limited to the weapons it goes on (EnhanceWeapon.ApplyMagicFang /
        /// ApplyMagicWeapon, the main hand slot), and returns their longest duration in rounds (-1: none or unknown).
        /// </summary>
        private static float EnchantParts(TacticalContext ctx, AbilityData ability, AbilityProfile profile, MechanicsContext abilityCtx,
                                          BlueprintBuff owner, UnitEntityData ally, List<BuffPart> parts, HashSet<string> unread)
        {
            float rounds = -1f;
            if (profile.WeaponEnchants.Count == 0) return rounds;
            var caster = ability.Caster?.Unit ?? ctx.Unit;
            foreach (var effect in profile.WeaponEnchants)
            {
                if (effect.OnCaster && ally != caster) continue;
                var enchantment = effect.Enchantments[0];
                if (effect.Greater)
                {
                    int level = CombatMath.EvaluateValue(effect.EnchantLevel, abilityCtx, 1);
                    enchantment = effect.Enchantments[Mathf.Clamp(level, 1, effect.Enchantments.Length) - 1];
                }
                var read = BuffPartsReader.ReadEnchantment(enchantment);
                Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool> on =
                    effect.Natural ? (w => w.IsNatural || w.IsUnarmed)
                    : effect.OffHand ? (w => w.IsTwoHanded && !w.IsNatural)
                    : (Func<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, bool>)(w => !w.IsNatural);
                foreach (var part in read.Parts) parts.Add(part.ForWeapons(on, owner));
                foreach (var u in read.Unread) unread.Add(u);
                float r = effect.Permanent ? 100f : DurationRounds(effect.Duration, ability, abilityCtx);
                rounds = Math.Max(rounds, r);
            }
            return rounds;
        }

        /// <summary>
        /// ★ v0.3.21 (verification audit): the share of <paramref name="enemy"/>'s worth per round that
        /// <paramref name="buffs"/> take away by their penalties (ValueModel.DebuffShare), with the caster's numbers; -1 when
        /// none of their parts can be read (the flat "plain debuff" share applies then). <paramref name="partial"/>: they also
        /// carry effects the reader does not value (★ audit review: the share read is then a floor, not the whole worth).
        /// </summary>
        private static float DebuffShareOf(TacticalContext ctx, AbilityData ability, UnitEntityData enemy, List<BlueprintBuff> buffs,
                                           out bool partial) =>
            DebuffShareOfWithPenalties(ctx, ability, enemy, buffs, out partial, out _, out _, out _, out _);

        /// <summary>★ v0.5.80 review4: <see cref="DebuffShareOf"/> with the penalties it read (attack, damage, armour,
        /// saves), for the dominated-ally debuff rule (TurnedAllyRules.SkipEnemyBuffOnTurnedAlly).</summary>
        private static float DebuffShareOfWithPenalties(TacticalContext ctx, AbilityData ability, UnitEntityData enemy, List<BlueprintBuff> buffs,
                                                        out bool partial, out float attackPenalty, out float damagePenalty,
                                                        out float armorPenalty, out float savesPenalty)
        {
            attackPenalty = 0f;
            damagePenalty = 0f;
            armorPenalty = 0f;
            savesPenalty = 0f;
            // An immutable empty parts list cannot gain numbers from a source context. Preserve the old unknown
            // result without constructing a native context for each recipient (e.g. unread marks/debuff carriers).
            bool anyParts = false, needsContext = false;
            foreach (var buff in buffs)
                foreach (var part in BuffPartsReader.Read(buff).Parts)
                {
                    anyParts = true;
                    if (BuffAmountNeedsContext(part)) needsContext = true;
                }
            if (!anyParts) { partial = false; return -1f; }
            MechanicsContext abilityCtx = null;
            // Fixed/simple parts never read source ranks/parameters. Keep recipient stats and conditional weights
            // live, and retain a source context when it is needed or the source caster differs from this decision.
            try
            {
                if (needsContext || !ReferenceEquals(ability.Caster?.Unit, ctx.Unit))
                    abilityCtx = CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(enemy));
            }
            catch { }
            return DebuffShareInWithPenalties(ctx, abilityCtx, enemy, buffs, out partial,
                out attackPenalty, out damagePenalty, out armorPenalty, out savesPenalty);
        }

        private static bool BuffAmountNeedsContext(BuffPart part) =>
            part.Value != null && part.Value.ValueType != ContextValueType.Simple || part.Dice != null ||
            part.Pool != null || part.FormulaBonusByCasterLevel;

        /// <summary>★ v0.3.21: the same with a given source context (a buff's on-hit debuff: the buff's context).</summary>
        private static float DebuffShareIn(TacticalContext ctx, MechanicsContext abilityCtx, UnitEntityData enemy, List<BlueprintBuff> buffs,
                                           out bool partial) =>
            DebuffShareInWithPenalties(ctx, abilityCtx, enemy, buffs, out partial, out _, out _, out _, out _);

        private static float DebuffShareInWithPenalties(TacticalContext ctx, MechanicsContext abilityCtx, UnitEntityData enemy, List<BlueprintBuff> buffs,
                                                        out bool partial, out float attackPenalty, out float damagePenalty,
                                                        out float armorPenalty, out float savesPenalty)
        {
            partial = false;
            attackPenalty = 0f;
            damagePenalty = 0f;
            armorPenalty = 0f;
            savesPenalty = 0f;
            try
            {
                var lists = buffs.Select(BuffPartsReader.Read).ToList();
                // ★ v0.3.21 (log review): parts of the caster's own facts only for a caster that has them.
                UnitEntityData giver = null;
                try { giver = abilityCtx?.MaybeCaster; } catch { }
                giver = giver ?? ctx.Unit;
                partial = lists.Any(l => l.UnreadFor(giver).Any());
                var parts = lists.SelectMany(l => l.Parts)
                                 .Where(p => p.CasterFact == null || (giver.Descriptor?.HasFact(p.CasterFact) ?? false)).ToList();
                if (parts.Count == 0) return -1f;
                int casterLevel = 1;
                try { casterLevel = Math.Max(1, abilityCtx?.Params?.CasterLevel ?? 1); } catch { }
                float attack = 0f, damage = 0f, armor = 0f, saves = 0f, strength = 0f, dexterity = 0f;
                // ★ v1.0.3 review5: the shares of its own attacks that still land, and whether it can still cast.
                float landing = 1f, exposed = 0f;
                bool any = false, silenced = false;
                foreach (var p in parts)
                {
                    float amount = PartAmount(p, ctx.Unit, abilityCtx, enemy, casterLevel);
                    if (p.Kind == BuffPartKind.OwnMissChance || p.Kind == BuffPartKind.WorseAttacks)
                    {
                        float lost = p.Kind == BuffPartKind.OwnMissChance ? Mathf.Clamp01(amount / 100f)
                                                                          : WorseRollsLost(enemy);
                        landing *= 1f - lost * (p.Conditional ? 0.5f : 1f);
                        any = true;
                        continue;
                    }
                    if (p.Kind == BuffPartKind.ForbidsSpells) { silenced |= BanReaches(p, abilityCtx, enemy); any = true; continue; }
                    if (TakesMore(p)) { exposed += MoreTakenShare(ctx, enemy, p, amount); any = true; continue; }
                    if (p.Conditional) amount *= 0.5f;
                    float taken = -amount;   // a penalty is a negative bonus
                    switch (p.Kind)
                    {
                        case BuffPartKind.Attack: attack += taken; any = true; break;
                        case BuffPartKind.Damage: damage += taken; any = true; break;
                        case BuffPartKind.ArmorClass: armor += taken; any = true; break;
                        case BuffPartKind.Saves: saves += taken * p.SaveShare; any = true; break;
                        // ★ audit review: an immunity a debuff carries (a petrified or paralysed body's) is not a penalty and
                        // must not cancel the real ones.
                        case BuffPartKind.ConditionalSaves: if (taken > 0f) { saves += taken * 0.5f; any = true; } break;
                        case BuffPartKind.Strength: strength += taken; any = true; break;
                        case BuffPartKind.Dexterity: dexterity += taken; any = true; break;
                        case BuffPartKind.Constitution: saves += taken * 0.5f; any = true; break;
                        case BuffPartKind.MentalStat: saves += taken * 0.25f; any = true; break;
                    }
                }
                if (!any) return -1f;
                attackPenalty = attack + Math.Max(0f, strength) * 0.5f;
                damagePenalty = damage + Math.Max(0f, strength) * 0.5f;
                armorPenalty = armor + Math.Max(0f, dexterity) * 0.5f;
                savesPenalty = saves + Math.Max(0f, dexterity) * 0.16f;
                // ★ v1.0.3 (issue 3): a penalty to attack and damage takes only what the enemy does with a weapon: Demoralize on a
                // wizard who casts every round was worth as much as on a fighter.
                float armed = EnemyThreat.AttackThreatShare(enemy);
                // ★ v1.0.3 review4: its armour class by how much more often the party's weapon users would hit it.
                float ac = Math.Max(0f, armor) + Math.Max(0f, dexterity) / 2f;
                float acShare = ac > 0f && ctx.Unit.IsEnemy(enemy) ? ArmorPenaltyShare(ctx, enemy, ac) : 0.04f * ac;
                acShare += CounterBuffRules.ArmorPenaltyShare(exposed);
                return CounterBuffRules.CurseShare(ValueModel.DebuffShare(attack * armed, damage * armed, saves, strength * armed, acShare),
                    1f - landing, armed, silenced);
            }
            catch
            {
                return -1f;
            }
        }

        /// <summary>★ v1.0.3 review5: the share of its hits an enemy loses when it keeps the worse of two attack rolls.</summary>
        private static float WorseRollsLost(UnitEntityData enemy)
        {
            EnemyThreat.WeaponThreatOnParty(enemy, out float pass);
            return ValueModel.WorstOfTwoLostShare(pass);
        }

        /// <summary>
        /// ★ v0.3.28 test 10: what raising <paramref name="stat"/> by <paramref name="increment"/> adds to one hit of the
        /// kineticist's first blast, when that stat is its main stat: the blast's own DamageBonus rank (ContextRankConfig on
        /// KineticistMainStatProperty: the modifier as is for physical blasts, halved for energy) before and after.
        /// </summary>
        private static float KineticMainStatBlastGain(UnitEntityData ally, StatType stat, float increment)
        {
            try
            {
                var part = ally?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
                if (part == null || part.MainStatType != stat || !(increment > 0f)) return 0f;
                int value = ally.Stats.GetStat(stat)?.ModifiedValue ?? 10;
                int now = (value - 10) / 2, after = (value + (int)increment - 10) / 2;
                if (after <= now) return 0f;
                var blast = part.Blasts?.FirstOrDefault();
                var config = blast == null ? null : Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<ContextRankConfig>(blast)
                    .FirstOrDefault(c => c.Type == AbilityRankType.DamageBonus);
                if (config == null || RankApplyProgression == null) return after - now;
                int a = (int)RankApplyProgression.Invoke(config, new object[] { after });
                int b = (int)RankApplyProgression.Invoke(config, new object[] { now });
                return Math.Max(0, a - b);
            }
            catch { return 0f; }
        }

        /// <summary>★ v0.3.21: the stat the recipient's spell DCs come from (its spellbook with the highest caster level), or
        /// null when it casts no spells.</summary>
        private static StatType? CastingStat(UnitEntityData ally)
        {
            try
            {
                var book = ally.Descriptor.Spellbooks.Where(b => b.CasterLevel > 0 && b.MaxSpellLevel >= 1)
                               .OrderByDescending(b => b.CasterLevel).FirstOrDefault();
                return book?.Blueprint != null ? book.Blueprint.CastingAttribute : (StatType?)null;
            }
            catch
            {
                return null;
            }
        }

        private static float DiceAverage(DiceFormula dice) => dice.Rolls * (dice.Dice.Sides() + 1) / 2f;

        private static readonly System.Reflection.FieldInfo ConcealmentEntries =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.Parts.UnitPartConcealment), "m_Concealments");

        /// <summary>
        /// ★ v0.3.21: the miss chance <paramref name="ally"/> would stop suffering, on average over the enemies still fighting,
        /// by seeing invisible (an invisible enemy: total concealment, 50 %) or, with <paramref name="trueSeeing"/>, also
        /// through Blur and Displacement - the game's own exceptions (UnitPartConcealment.Calculate). Nothing for what it
        /// sees already, or while blind.
        /// </summary>
        private static float RemovableMiss(TacticalContext ctx, UnitEntityData ally, bool trueSeeing, UnitEntityData onlyEnemy = null)
        {
            try
            {
                var state = ally.Descriptor.State;
                if (state.HasCondition(UnitCondition.Blindness)) return 0f;
                var fighting = ctx.Enemies.Where(e => (onlyEnemy == null || e == onlyEnemy) && !CombatMath.IsDisabled(e)).ToList();
                if (fighting.Count == 0) return 0f;
                bool seesInvisible = ally.Descriptor.IsSeeInvisibility || ally.Get<Kingmaker.UnitLogic.Parts.UnitPartBlindsense>() != null;
                bool seesTrue = state.HasCondition(UnitCondition.TrueSeeing);
                float sum = 0f;
                foreach (var enemy in fighting)
                {
                    float miss = 0f;
                    if (!seesInvisible && enemy.Descriptor.State.HasCondition(UnitCondition.Invisible)) miss = 0.5f;
                    if (trueSeeing && !seesTrue &&
                        ConcealmentEntries?.GetValue(enemy.Get<Kingmaker.UnitLogic.Parts.UnitPartConcealment>()) is
                            List<Kingmaker.UnitLogic.Parts.UnitPartConcealment.ConcealmentEntry> entries)
                        foreach (var entry in entries)
                            if (entry.Descriptor == ConcealmentDescriptor.Blur || entry.Descriptor == ConcealmentDescriptor.Displacement)
                                miss = Math.Max(miss, entry.Concealment == Concealment.Total ? 0.5f : entry.Concealment == Concealment.Partial ? 0.2f : 0f);
                    sum += miss;
                }
                return sum / fighting.Count;
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>★ v0.3.21: the share of the enemies still fighting that cannot see an invisible unit (no See Invisibility or
        /// True Seeing - UnitDescriptor.IsSeeInvisibility - and no blindsense, as UnitMemoryController judges it).</summary>
        private static float UnseenShare(TacticalContext ctx)
        {
            try
            {
                var fighting = ctx.Enemies.Where(e => !CombatMath.IsDisabled(e)).ToList();
                if (fighting.Count == 0) return 0f;
                return fighting.Count(e => !e.Descriptor.IsSeeInvisibility && e.Get<Kingmaker.UnitLogic.Parts.UnitPartBlindsense>() == null) /
                       (float)fighting.Count;
            }
            catch
            {
                return 0.5f;
            }
        }

        /// <summary>★ v0.3.21: <paramref name="ally"/> is invisible already in a way at least as good as this part.</summary>
        private static bool AlreadyInvisible(UnitEntityData ally, BuffPart p)
        {
            try
            {
                var state = ally.Descriptor.State;
                return state.HasCondition(Kingmaker.UnitLogic.UnitCondition.GreaterInvisibility) ||
                       p.EndsOnAttack && state.HasCondition(Kingmaker.UnitLogic.UnitCondition.Invisible);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>The size of one part with the caster's numbers (the buff's ranks under the ability's context).</summary>
        private static float PartAmount(BuffPart p, UnitEntityData caster, MechanicsContext abilityCtx, UnitEntityData ally, int casterLevel) =>
            PartAmount(p, caster, abilityCtx, ally, casterLevel, out _);

        private static float PartAmount(BuffPart p, UnitEntityData caster, MechanicsContext abilityCtx, UnitEntityData ally, int casterLevel,
            out float? poolAmount)
        {
            poolAmount = null;
            float amount = p.Fixed;
            if (p.BearerAmount != null) amount += p.BearerAmount(ally);
            if (p.ScaleByBaseAttack) amount *= 1 + (ally.Stats.BaseAttackBonus.ModifiedValue / 4);
            MechanicsContext buffCtx = null;
            if (p.Value != null && p.Value.ValueType != ContextValueType.Simple || p.Dice != null || p.Pool != null)
            {
                try
                {
                    buffCtx = new MechanicsContext(caster, ally.Descriptor, p.Owner, abilityCtx);
                    buffCtx.RecalculateRanks();
                }
                catch { buffCtx = abilityCtx; }
            }
            if (p.Value != null)
            {
                int v = p.Value.ValueType == ContextValueType.Simple ? p.Value.Value
                      : p.Value.ValueType == ContextValueType.Shared ? SharedAverage(p.Owner, buffCtx, p.Value.ValueShared, casterLevel, ally)
                      : CombatMath.EvaluateValue(p.Value, buffCtx, 0);
                amount += v * p.Multiplier;
            }
            if (p.Dice != null) amount += CombatMath.EvaluateDice(p.Dice, buffCtx, casterLevel);
            if (p.Formula.Rolls > 0)
            {
                amount += p.Formula.Rolls * (p.Formula.Dice.Sides() + 1) / 2f;
                if (p.Kind == BuffPartKind.TempHp && p.FormulaBonusByCasterLevel && p.Value == null) amount += casterLevel;
            }
            if (p.PerRecipientLevel) amount *= Math.Max(1, ally.Descriptor?.Progression?.CharacterLevel ?? 1);
            if (p.Kind == BuffPartKind.MirrorImages && p.Cap > 0) amount = Math.Min(amount, p.Cap);
            if (p.Pool != null)
            {
                int pool = CombatMath.EvaluateValue(p.Pool, buffCtx, 0);
                poolAmount = Math.Max(0, pool);
                if (pool > 0) amount = Math.Min(amount, pool);
            }
            return amount;
        }

        /// <summary>The average of the buff's own shared value (ContextCalculateSharedValue: dice + bonus, x modifier).</summary>
        /// <remarks>★ v1.0.3 review5 (audit): then changed as its own start changes it (ContextActionChangeSharedValue): the rage
        /// powers' stances work out their bonus that way and had read as 0.</remarks>
        private static int SharedAverage(BlueprintBuff owner, MechanicsContext ctx, AbilitySharedValue type, int casterLevel, UnitEntityData bearer)
        {
            try
            {
                int value = 0;
                foreach (var shared in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<ContextCalculateSharedValue>(owner))
                    if (shared.ValueType == type)
                    {
                        value = (int)Math.Round(CombatMath.EvaluateDice(shared.Value, ctx, casterLevel) * shared.Modifier);
                        break;
                    }
                foreach (var actions in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<AddFactContextActions>(owner))
                    ChangeShared(actions.Activated?.Actions, ctx, type, bearer, ref value);
                return value;
            }
            catch { }
            return 0;
        }

        /// <summary>The unconditional changes, and those for a buff on its own caster; any other condition is left out.</summary>
        private static void ChangeShared(Kingmaker.ElementsSystem.GameAction[] actions, MechanicsContext ctx, AbilitySharedValue type,
                                         UnitEntityData bearer, ref int value)
        {
            if (actions == null) return;
            foreach (var action in actions)
            {
                if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.Conditional branch)
                {
                    var conditions = branch.ConditionsChecker?.Conditions;
                    if (conditions?.Length == 1 && conditions[0] is Kingmaker.UnitLogic.Mechanics.Conditions.ContextConditionTargetIsYourself own)
                        ChangeShared((bearer == ctx?.MaybeCaster) != own.Not ? branch.IfTrue?.Actions : branch.IfFalse?.Actions, ctx, type, bearer, ref value);
                    continue;
                }
                if (!(action is Kingmaker.UnitLogic.Mechanics.Actions.ContextActionChangeSharedValue change) || change.SharedValue != type) continue;
                int Read(ContextValue v) => v?.ValueType == ContextValueType.TargetCustomProperty && bearer != null && v.CustomProperty != null
                    ? v.CustomProperty.GetInt(bearer) : CombatMath.EvaluateValue(v, ctx, 0);
                switch (change.Type)
                {
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.Set: value = Read(change.SetValue); break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.Add: value += Read(change.AddValue); break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.Multiply: value *= Read(change.MultiplyValue); break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.Div2: value /= 2; break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.Div4: value /= 4; break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.SharedValueChangeType.SubHD: value -= bearer?.Descriptor?.Progression?.CharacterLevel ?? 0; break;
                }
            }
        }

        /// <summary>
        /// What <paramref name="amount"/> of a bonus adds on <paramref name="ally"/>: a bonus type that does not stack
        /// (ModifierDescriptorHelper.IsStackable, the game's rule, as patched by mods) counts only above the best bonus of
        /// that type it already has. Penalties count in full.
        /// </summary>
        private static float Increment(UnitEntityData ally, StatType stat, BuffPart p, float amount)
        {
            if (amount <= 0f) return amount;
            try
            {
                if (ModifierDescriptorHelper.IsStackable(p.Descriptor)) return amount;
                var modifiable = ally.Stats.GetStat(stat);
                if (modifiable == null) return amount;
                int existing = 0;
                foreach (var m in modifiable.Modifiers)
                    // ★ v0.3.30 test 1: not the bonus of the buff being appraised on its own holder (AppraiseHeldBuff).
                    if (m.ModDescriptor == p.Descriptor && !AppraisedAsAbsent(m.Source))
                        existing = Math.Max(existing, m.ModValue);
                return Math.Max(0f, amount - existing);
            }
            catch
            {
                return amount;
            }
        }

        /// <summary>
        /// The average damage a hit gains when <paramref name="weapon"/>'s wielder grows one size: the game's
        /// <c>WeaponDamageScaleTable</c> from the weapon's current size to the next. 1 when it cannot be read.
        /// </summary>
        private static float SizeUpDiceGain(ItemEntityWeapon weapon, int steps = 1)
        {
            try
            {
                if (weapon == null) return 1f;
                var baseDice = weapon.Blueprint.BaseDamage;
                var now = weapon.Size;
                var bigger = WeaponDamageScaleTable.Scale(baseDice, now.Shift(Math.Max(1, steps)), Size.Medium, weapon.Blueprint);
                var current = WeaponDamageScaleTable.Scale(baseDice, now, Size.Medium, weapon.Blueprint);
                float Avg(DiceFormula f) => f.Rolls * (f.Dice.Sides() + 1) / 2f;
                return Mathf.Clamp(Avg(bigger) - Avg(current), 0f, 6f * Math.Max(1, steps));
            }
            catch { return 1f; }
        }

        /// <summary>★ v0.3.70 features review: an unmeasured caster's spell edge, from its best spellbook.</summary>
        private static float UnmeasuredSpellEdgeOf(UnitEntityData ally, Offence off)
        {
            int casterLevel = 0, maxSpellLevel = 0;
            try
            {
                foreach (var book in ally.Descriptor.Spellbooks)
                {
                    if (book == null || book.CasterLevel <= 0) continue;
                    casterLevel = Math.Max(casterLevel, book.CasterLevel);
                    maxSpellLevel = Math.Max(maxSpellLevel, book.MaxSpellLevel);
                }
            }
            catch { return 0f; }
            return ValueModel.UnmeasuredSpellEdge(casterLevel, maxSpellLevel, off.DamagePerRound > 0f);
        }

        private static float EnhancementThroughOf(UnitEntityData ally, Offence off, BuffPart p, float bonus, int magicPerPoint)
        {
            var weapon = off.WeaponQuote?.Weapon;
            if (weapon == null || off.WeaponTarget == null || !(bonus >= 1f)) return 0f;
            int gain = Mathf.RoundToInt(p.AddsToWeapon || ModifierDescriptorHelper.IsStackable(p.Descriptor) ? bonus : Math.Max(0f, bonus - off.Enhancement));
            var change = CombatMath.EnhancedHitChange(ally, off.WeaponTarget, weapon, gain, Mathf.RoundToInt(bonus) * magicPerPoint);
            // The plain damage bonus is counted with the other damage; a weapon that did nothing has only this.
            return change.HasValue ? Math.Max(0f, change.Value - (off.DamagePerRound > 0f ? gain * off.PhysicalFactor : 0f)) : 0f;
        }

        /// <summary>
        /// ★ v1.0.8 release (review3 playtest): the enemy <paramref name="ally"/> is known to attack: the deciding unit's best weapon
        /// option, another ally's last target. Lann's bonuses were weighed against the enemy nearest to him, where one point of
        /// attack changed nothing: he gave his Dexterity away as worth 0, and his full attack on the enemy he then shot fell from 49
        /// to 46.
        /// </summary>
        private static UnitEntityData AttackedEnemy(TacticalContext ctx, UnitEntityData ally)
        {
            var enemy = ally == ctx.Unit ? ctx.WeaponTarget : ally.CombatState?.LastTarget;
            return enemy != null && ctx.Enemies.Contains(enemy) && !ctx.TurnedAllies.Contains(enemy) && !CombatMath.IsDisabled(enemy) ? enemy : null;
        }

        private static void NoteWeaponTarget(TacticalContext ctx, List<Candidate> candidates)
        {
            Candidate best = null;
            foreach (var c in candidates)
                if (c.Kind == CandidateKind.WeaponAttack && c.Target != null && c.Value > (best?.Value ?? 0f)) best = c;
            if (best == null || best.Target == ctx.WeaponTarget) return;
            ctx.WeaponTarget = best.Target;
            s_Offence.Remove(ctx.Unit.UniqueId);   // read before the weapon options were known
        }

        private static Offence OffenceOf(TacticalContext ctx, UnitEntityData ally)
        {
            if (s_Offence.TryGetValue(ally.UniqueId, out var cached)) return cached;
            var off = new Offence();
            try
            {
                off.Caster = ally.Descriptor.Spellbooks.Any(b => b.CasterLevel > 0 && b.MaxSpellLevel >= 1);
                // The enemy it would attack: the nearest one still fighting. ★ v1.0.8 release: unless it is known (AttackedEnemy).
                // ★ v0.5.0 audit (LOGIC-02): never benchmark weapon offence or Shifter's Fury against a dominated companion.
                var enemy = AttackedEnemy(ctx, ally) ??
                            ctx.Enemies.Where(e => !CombatMath.IsDisabled(e) && !ctx.TurnedAllies.Contains(e))
                                       .OrderBy(e => Vector3.Distance(e.Position, ally.Position)).FirstOrDefault()
                            ?? ctx.Enemies.FirstOrDefault(e => !ctx.TurnedAllies.Contains(e));
                var recipientSettings = PureMagePolicy.SettingsFor(ally);
                bool pureMage = PureMagePolicy.IsActive(recipientSettings);
                bool weaponAllowed = !pureMage || (ally == ctx.Unit ? ctx.PureMageWeapon : PureMagePolicy.HasEnergyShot(ally));
                if (enemy != null && weaponAllowed)
                {
                    off.WeaponFull = !pureMage;
                    var est = CombatMath.EstimateWeaponAttack(ally, enemy, full: !pureMage);
                    off.WeaponTarget = enemy;
                    off.WeaponQuote = est;
                    if (est != null && est.ExpectedDamage > 0f)
                    {
                        // ★ v0.3.28 test 3: the estimate is past the enemy's concealment; what is left of it (SeenPass).
                        CombatMath.LandsPastDefences(ally, enemy, out off.SeenPass);
                        off.DamagePerRound = est.ExpectedDamage;
                        off.HitChance = Mathf.Clamp(est.FirstHitChance, 0.05f, 0.95f);
                        off.PerHit = est.FirstPerHit;
                        off.FirstAttack = est.FirstHitChance * est.FirstPerHit;
                        off.HitsPerRound = CombatMath.HitsPerRound(est);   // ★ v1.0.5: from its attack lines
                        off.Ranged = est.IsRanged;
                        off.TwoHanded = est.Weapon?.HoldInTwoHands ?? false;
                        off.SizeUpDice = SizeUpDiceGain(est.Weapon);
                        off.PhysicalFactor = est.FirstPhysicalFactor;
                        off.Weapon = est.Weapon;
                        off.Enemy = enemy;
                        off.CanCrit = est.FirstCritChance > 0f;
                        off.CritMultiplier = est.CritMultiplier;
                        if (est.Weapon != null)
                        {
                            var stats = Kingmaker.RuleSystem.Rulebook.Trigger(new Kingmaker.RuleSystem.Rules.RuleCalculateWeaponStats(ally, est.Weapon));
                            off.Enhancement = stats.Enhancement.TotalValue;
                            off.DoubleEdge = stats.DoubleCriticalEdge;
                            off.BaseThreat = Mathf.Clamp01((21 - est.Weapon.Blueprint.CriticalRollEdge) / 20f);
                            // ★ v0.3.30 test 2: the stats its attacks and damage come from, by the game's rules.
                            ReadWeaponStats(ally, est.Weapon, off, stats);
                        }
                    }
                }
                // ★ v0.3.30 test 2: with no enemy to estimate against, for the weapon in its hand. Replaces the
                // Strength-to-damage flag.
                if (off.AttackStat == StatType.Unknown) ReadWeaponStats(ally, ally.Body?.PrimaryHand?.MaybeWeapon, off);
                try { off.SneakDice = Math.Max(0, ally.Stats.SneakAttack.ModifiedValue); } catch { }
                // ★ v1.0.7 review3: an ally that loses its coming rounds (confused: it acts normally one time in four; held,
                // stunned) gets that much less from attacking better. Lann offered a confused Vrock Bull's Strength.
                if (ally != ctx.Unit)
                {
                    float acts = UnitStatus.ActsShare(ally, ctx.ExpectedRounds);
                    off.DamagePerRound *= acts;
                    off.HitsPerRound *= acts;
                    off.FirstAttack *= acts;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Buff] offence of {ally.CharacterName}: {ex.Message}");
            }
            s_Offence[ally.UniqueId] = off;
            return off;
        }

        /// <summary>The chance <paramref name="target"/> fails the save against what a hit carries, at that save's own difficulty.</summary>
        private static float OnHitFail(BuffPart p, AbilityData ability, MechanicsContext source, UnitEntityData target) =>
            p.HitSave == SavingThrowType.Unknown ? 1f
            : p.HitDC > 0 ? CombatMath.SaveFailChance((AbilityData)null, p.HitSave, target, p.HitDC - 10)
            : ability != null ? CombatMath.SaveFailChance(ability, p.HitSave, target)
            : source?.Params != null ? CombatMath.SaveFailChance(source, p.HitSave, target, null) : 0.5f;

        /// <summary>
        /// ★ v1.0.3 review4: what the enemies who may strike <paramref name="ally"/> would take from a retaliation: each one's
        /// hits on it (the game's attack rules), shared with the other party members in its reach, up to the hit points it has.
        /// </summary>
        private static float RetaliationFrom(TacticalContext ctx, UnitEntityData ally, float perHit, float rounds, bool meleeOnly)
        {
            float sum = 0f;
            foreach (var enemy in ctx.Enemies)
            {
                if (CombatMath.IsDisabled(enemy) || CombatMath.SwarmSpaceOf(enemy) != null) continue;
                bool ranged = enemy.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false;
                if (ranged && meleeOnly) continue;
                float hits;
                if (ranged)
                {
                    var est = CombatMath.EstimateWeaponAttack(enemy, ally, full: true);
                    if (est == null) continue;
                    hits = est.Attacks * est.FirstHitChance;
                }
                else
                {
                    var strike = StrikeOf(enemy, ally);
                    if (strike == null) continue;
                    hits = strike.Attacks * strike.Hit;
                }
                bool here = ranged || Threatens(enemy, ally, ally.Position);
                int sharedBy = 1;
                foreach (var other in ctx.Allies)
                    if (other != ally && (!here || ranged || Threatens(enemy, other, other.Position))) sharedBy++;
                sum += ItemReadingRules.RetaliationOn(hits / sharedBy, perHit, rounds, Math.Max(0f, enemy.HPLeft));
            }
            return sum;
        }

        private static Defence DefenceOf(TacticalContext ctx, UnitEntityData ally)
        {
            if (s_Defence.TryGetValue(ally.UniqueId, out var cached)) return cached;
            var def = new Defence();
            try
            {
                // Attached harm raises urgency, but is not an attack that armour, images or an enemy mark prevents.
                // No new protection credit is guessed here; supported heals/cleanses use the complete danger stream.
                def.Incoming = IncomingEnemyDamage(ctx, ally, ally.Position);
                // Nothing reaches it this instant (the fight has not closed in yet): its share of what the enemies still
                // fighting can deal, more for one that fights in melee - a buff cast now lasts into the rounds they meet.
                if (def.Incoming <= 0f && ctx.Allies.Count > 0)
                {
                    float threat = 0f, attackThreat = 0f, meleeThreat = 0f, topMeleePart = 0f;
                    UnitEntityData topMeleeEnemy = null;
                    foreach (var enemy in ctx.Enemies)
                    {
                        if (CombatMath.IsDisabled(enemy)) continue;
                        float part = Math.Max(0f, CombatMath.Threat(enemy));
                        threat += part;
                        if (CombatMath.SwarmSpaceOf(enemy) == null)
                        {
                            float ap = part * EnemyThreat.AttackThreatShare(enemy);
                            attackThreat += ap;
                            if (ap > 0f && !(enemy.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false))
                            {
                                meleeThreat += ap;
                                if (ap > topMeleePart) { topMeleePart = ap; topMeleeEnemy = enemy; }
                            }
                        }
                    }
                    bool melee = !(ally.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false);
                    def.Incoming = threat * ctx.DangerScale / ctx.Allies.Count * (melee ? 0.6f : 0.3f);
                    def.AttackIncoming = ValueModel.AttackMitigationIncoming(def.Incoming, attackThreat, threat);
                    def.Expected = true;
                    if (melee && !PureMagePolicy.IsActive(ally) && meleeThreat > 0f && topMeleeEnemy != null)
                    {
                        def.MeleeAttackIncoming = ValueModel.AttackMitigationIncoming(def.Incoming, meleeThreat, threat);
                        def.MeleeAttacker = topMeleeEnemy;
                        var meleeEst = CombatMath.EstimateWeaponAttack(topMeleeEnemy, ally, full: false);
                        def.MeleeAttackPerHit = meleeEst != null && meleeEst.FirstPerHit > 0f
                            ? meleeEst.FirstPerHit
                            : Math.Max(10f, CombatMath.Threat(topMeleeEnemy) * 0.5f);
                    }
                }
                def.Hp = Math.Max(1f, CombatMath.HpBeforeDown(ally));
                def.Worth = AllyWorth(ctx, ally);
                // Known swarm casts/round actions deal damage directly, with no RuleAttackRoll. They cannot spend an
                // image or be stopped by AC/concealment. Preserve their HP/DR/energy/save danger and split only attack
                // defences, by the existing exposure weights and each enemy's weapon-attack share; no extra scan.
                var incoming = IncomingParts(ctx, ally, ally.Position);
                float riders = 0f;
                float totalWeight = 0f, attackWeight = 0f, attackTopWeight = 0f, meleeAttackWeight = 0f, meleeTopWeight = 0f;
                KeyValuePair<UnitEntityData, float> top = default, attackTop = default, meleeTop = default;
                foreach (var part in incoming)
                {
                    float partWeight = Math.Max(0f, part.Value);
                    totalWeight += partWeight;
                    riders += partWeight * EnemyThreat.RiderShare(part.Key);
                    if (partWeight > top.Value) top = part;
                    if (CombatMath.SwarmSpaceOf(part.Key) != null) continue;
                    float attackPart = partWeight * EnemyThreat.AttackThreatShare(part.Key);
                    if (!(attackPart > 0f)) continue;
                    attackWeight += attackPart;
                    if (attackPart > attackTopWeight) { attackTop = part; attackTopWeight = attackPart; }
                    if (!(part.Key.Body?.PrimaryHand?.MaybeWeapon?.Blueprint?.IsRanged ?? false))
                    {
                        meleeAttackWeight += attackPart;
                        if (attackPart > meleeTopWeight) { meleeTop = part; meleeTopWeight = attackPart; }
                    }
                }
                if (totalWeight > 0f) def.RiderShare = riders / totalWeight;
                if (!def.Expected)
                    def.AttackIncoming = ValueModel.AttackMitigationIncoming(def.Incoming, attackWeight, totalWeight);
                def.TopAttacker = attackTop.Key ?? top.Key;
                // Preserve the strongest total source's old packet approximation for physical DR and diagnostics.
                WeaponAttackEstimate topQuote = null;
                if (top.Key != null)
                {
                    var est = CombatMath.EstimateWeaponAttack(top.Key, ally, full: false);
                    if (est != null && est.FirstHitChance > 0f)
                    {
                        topQuote = est;
                        def.EnemyHitChance = Mathf.Clamp(est.FirstHitChance, 0.05f, 0.95f);
                        def.PerHit = est.FirstPerHit;
                    }
                }
                // Only the strongest remaining ordinary enemy supplies the attack-defence approximation. The weapon
                // estimate is already cached per attacker/target; with no excluded source this is the same quote.
                if (attackTop.Key == top.Key)
                {
                    def.AttackQuote = topQuote;
                    def.AttackHitChance = def.EnemyHitChance;
                    def.AttackPerHit = def.PerHit;
                }
                else if (attackTop.Key != null)
                {
                    var est = CombatMath.EstimateWeaponAttack(attackTop.Key, ally, full: false);
                    if (est != null && est.FirstHitChance > 0f)
                    {
                        def.AttackQuote = est;
                        def.AttackHitChance = Mathf.Clamp(est.FirstHitChance, 0.05f, 0.95f);
                        def.AttackPerHit = est.FirstPerHit;
                    }
                }
                if (!def.Expected && meleeAttackWeight > 0f && meleeTop.Key != null)
                {
                    var meleeEst = meleeTop.Key == top.Key ? topQuote
                        : meleeTop.Key == attackTop.Key ? def.AttackQuote
                        : CombatMath.EstimateWeaponAttack(meleeTop.Key, ally, full: false);
                    if (meleeEst == null || !meleeEst.IsRanged)
                    {
                        def.MeleeAttackIncoming = ValueModel.AttackMitigationIncoming(def.Incoming, meleeAttackWeight, totalWeight);
                        def.MeleeAttacker = meleeTop.Key;
                        def.MeleeAttackPerHit = meleeEst != null && meleeEst.FirstPerHit > 0f ? meleeEst.FirstPerHit : def.AttackPerHit;
                    }
                }
                // Reuse the already gathered threat parts. Before contact, the existing defensive fallback uses
                // the living enemy set instead. Only known energy evidence gets a share; no new ability scan occurs.
                var exposure = incoming.Count > 0 ? incoming : ctx.Enemies.Where(e => !CombatMath.IsDisabled(e))
                    .Select(e => new KeyValuePair<UnitEntityData, float>(e, CombatMath.Threat(e))).ToList();
                float weight = exposure.Sum(e => Math.Max(0f, e.Value));
                if (weight > 0f)
                {
                    foreach (var enemy in exposure)
                        EnemyThreat.AddEnergyExposure(enemy.Key, enemy.Value / weight, def.EnergyShares, def.EnergyPacketSizes);
                    // Weight packet size by each enemy's contribution to this energy, rather than by physical danger.
                    foreach (var energy in def.EnergyPacketSizes.Keys.ToArray())
                        def.EnergyPacketSizes[energy] = def.EnergyShares.TryGetValue(energy, out float share) && share > 0f
                            ? def.EnergyPacketSizes[energy] / share : 0f;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Buff] defence of {ally.CharacterName}: {ex.Message}");
            }
            s_Defence[ally.UniqueId] = def;
            return def;
        }

        /// <summary>Native current protection, read once per energy in the existing frame-local defence appraisal.</summary>
        private static bool GivesEnergy(Kingmaker.UnitLogic.FactLogic.AddDamageResistanceBase.ComponentRuntime source, DamageEnergyType energy) =>
            source.Settings is Kingmaker.UnitLogic.FactLogic.AddDamageResistanceEnergy e && e.Type == energy;

        private static CurrentEnergyProtection EnergyProtectionOf(Defence defence, UnitEntityData unit, DamageEnergyType energy)
        {
            // ★ v1.0.6 (audit 1): without an armour bond's own resistance: the best of the others, not remembered.
            if (s_AppraiseWithoutAll != null && unit.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>() is Kingmaker.UnitLogic.Parts.UnitPartDamageReduction held &&
                held.AllSources.Any(s => GivesEnergy(s, energy) && AppraisedAsAbsent(s.Fact)))
            {
                float others = held.AllSources.Where(s => GivesEnergy(s, energy) && !AppraisedAsAbsent(s.Fact)).Select(s => (float)s.GetCurrentValue()).DefaultIfEmpty(0f).Max();
                return new CurrentEnergyProtection { Immune = held.IsImmune(energy), Resistance = others };
            }
            if (defence.CurrentEnergy.TryGetValue(energy, out var cached)) return cached;
            var result = new CurrentEnergyProtection();
            try
            {
                var part = unit.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>();
                result.Immune = part?.IsImmune(energy) ?? false;
                Kingmaker.Utility.UnitDescription.UnitDescriptionHelper.VisitComponents<Kingmaker.UnitLogic.FactLogic.AddEnergyDamageImmunity>(
                    unit, (component, fact) => { if (component.EnergyType == energy) result.Immune = true; });
                if (part != null)
                {
                    // Use the game's reduction estimate for a packet at least as large as the appraisal's per-hit
                    // incoming amount. This retains installed stacking/bypass behavior without duplicating its rules.
                    float probe = Math.Max(1f, Math.Max(defence.PerHit, defence.Incoming));
                    var type = new Kingmaker.RuleSystem.Rules.Damage.DamageTypeDescription
                    {
                        Type = Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy,
                        Energy = energy
                    };
                    var damage = type.CreateDamage(new DiceFormula(0, DiceType.Zero), 0);
                    foreach (var source in part.AllSources)
                        if (source.Settings is Kingmaker.UnitLogic.FactLogic.AddDamageResistanceEnergy resistance &&
                            resistance.Type == energy && source.Settings.UsePool && source.GetCurrentValue() > 0 &&
                            !source.Bypassed(damage, null)) result.Pooled = true;
                    float remaining = part.EstimateDamage(probe, damage, null);
                    result.Resistance = Math.Max(0f, probe - remaining);
                    result.Covered = remaining <= 0f;
                }
                // ★ v1.0.3 review6: the same question to Tabletop Tweaks' own part, which then stands in for the game's.
                else
                {
                    float probe = Math.Max(1f, Math.Max(defence.PerHit, defence.Incoming));
                    var type = new Kingmaker.RuleSystem.Rules.Damage.DamageTypeDescription { Type = Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy, Energy = energy };
                    if (ModdedDamageReduction.TryEstimate(unit, type, probe, out float remaining, out bool immune))
                    {
                        result.Immune |= immune;
                        result.Resistance = Math.Max(0f, probe - remaining);
                        result.Covered = remaining <= 0f;
                    }
                }
            }
            catch (Exception ex)
            {
                // Unknown existing protection is not evidence that a second copy adds value.
                result.Pooled = true;
                Main.Verbose($"[Buff] {unit.CharacterName}'s {energy} protection could not be read: {ex.Message}");
            }
            defence.CurrentEnergy[energy] = result;
            return result;
        }

        /// <summary>
        /// ★ v0.3.19 (class audit B1, docs/CLASS_COMPETENCE_AUDIT.md F2): the same appraisal for what a toggle (a performance,
        /// a rage, a spirit) gives <paramref name="ally"/>, over <paramref name="rounds"/> (its resource and the fight). Its
        /// ranks come from <paramref name="toggleCtx"/> (the performer's context); a spell prohibition is priced by the toggle's
        /// own rule (ForbidSpellCasting with its ignore feature) for the performer; for another recipient it counts.
        /// </summary>
        internal static BuffAppraisal AppraiseToggleBuffs(TacticalContext ctx, MechanicsContext toggleCtx, string toggleKey,
                                                          List<BlueprintBuff> buffs, UnitEntityData ally, float rounds)
        {
            var result = new BuffAppraisal();
            AppraisalFrame();
            var parts = new List<BuffPart>();
            var unread = new HashSet<string>();
            foreach (var b in buffs)
            {
                var read = BuffPartsReader.Read(b);
                parts.AddRange(read.Parts);
                foreach (var u in read.UnreadFor(ctx.Unit)) unread.Add(u);
            }
            // ★ v0.3.70 playtest: a prohibition this toggle was seen to apply at run time (ToggleBansSpells) counts too.
            // ★ v0.3.70 rage review: the stock Inspired Rage prohibition is now read from the effect buff's start actions
            // (BuffParts.ReadGuardedBans); this stays for a prohibition another mod applies some other way.
            if (ally != ctx.Unit && ToggleBansSpells(toggleCtx) && !parts.Exists(x => x.Kind == BuffPartKind.ForbidsSpells))
                parts.Add(new BuffPart { Kind = BuffPartKind.ForbidsSpells, Owner = toggleCtx.AssociatedBlueprint as BlueprintBuff });
            // ★ v0.3.30 test 2: mental stats are read for every recipient (StatUseOf), as for spells.
            if (!HasReadableParts(parts)) return result;
            int level = Math.Max(1, ctx.Unit.Descriptor?.Progression?.CharacterLevel ?? 1);
            // The performer's own prohibition is priced by the toggle's rule (with its ignore feature); an ally in the area
            // who accepted it (Inspired Rage on a caster) loses its spells: that counts here.
            return AppraiseParts(ctx, ctx.Unit, toggleCtx, level, buffs, parts, unread, ally, rounds, false, -1f,
                                 $"{ctx.Unit.UniqueId}|{toggleKey}|{ally.UniqueId}", ally == ctx.Unit, result);
        }

        /// <summary>
        /// ★ v0.3.70 rage review: the game would forbid <paramref name="ally"/>'s spells by this part: not when it has the
        /// prohibition's ignore feature (ForbidSpellCasting.OnTurnOn), nor when a branch on the way to the child buff that
        /// forbids is not taken under <paramref name="context"/> (Inspired Rage from a skald with Master Skald). A condition
        /// that cannot be read keeps the prohibition: its cost is not assumed away.
        /// </summary>
        internal static bool BanReaches(BuffPart part, MechanicsContext context, UnitEntityData ally)
        {
            try
            {
                if (part.ForbidIgnore != null && ally?.Descriptor != null && ally.Descriptor.HasFact(part.ForbidIgnore)) return false;
                if (part.Guards == null) return true;
                foreach (var (checker, branch) in part.Guards)
                {
                    bool? result = AbilityProfile.CheckSafe(checker, context, ally);
                    if (result.HasValue && result.Value != branch) return false;
                }
            }
            catch { }
            return true;
        }

        /// <summary>The note of a toggle's last valuation (all recipients), for the "[Buff]" line.</summary>
        internal static string LastToggleAppraisal(UnitEntityData caster, string toggleKey) =>
            s_LastAppraisal.TryGetValue($"{caster.UniqueId}|{toggleKey}|", out var s) ? s : null;

        internal static void NoteToggleAppraisal(UnitEntityData caster, string toggleKey, string note)
        {
            AppraisalFrame();
            s_LastAppraisal[$"{caster.UniqueId}|{toggleKey}|"] = note;
        }

        /// <summary>The last appraisal of this cast on this recipient, for the decision log; null if none.</summary>
        internal static string LastAppraisal(UnitEntityData caster, AbilityData ability, UnitEntityData recipient) =>
            s_LastAppraisal.TryGetValue(AppraisalKey(caster, ability, recipient), out var s) ? s : null;

        internal struct DamageDrawback
        {
            internal Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage Deal;
            internal SavingThrowType Save;
            internal int CustomDc;
            internal bool HasCustomDc;
            internal bool OnlyOnFailedSave;
        }

        internal struct ConditionDrawback
        {
            internal BlueprintBuff Buff;
            internal bool Permanent;
            internal bool OnlyOnFailedSave;
            internal SavingThrowType Save;
            internal int CustomDc;
            internal bool HasCustomDc;
        }

        internal sealed class BuffDrawbackPlan
        {
            internal readonly List<DamageDrawback> ActivatedDamage = new List<DamageDrawback>();
            internal readonly List<DamageDrawback> DeactivatedDamage = new List<DamageDrawback>();
            internal readonly List<ConditionDrawback> ActivatedConditions = new List<ConditionDrawback>();
            internal readonly List<ConditionDrawback> DeactivatedConditions = new List<ConditionDrawback>();
            internal bool HasActivated => ActivatedDamage.Count > 0 || ActivatedConditions.Count > 0;
            internal bool HasDeactivated => DeactivatedDamage.Count > 0 || DeactivatedConditions.Count > 0;
            internal bool Any => HasActivated || HasDeactivated;
        }

        private static readonly Dictionary<BlueprintBuff, BuffDrawbackPlan> s_BuffDrawbacks = new Dictionary<BlueprintBuff, BuffDrawbackPlan>();
        private static readonly BuffDrawbackPlan EmptyDrawbackPlan = new BuffDrawbackPlan();

        internal static void ClearDrawbackCache() => s_BuffDrawbacks.Clear();

        /// <summary>
        /// ★ Item reading Slice 1 (1d–1e): reads unconditional damage and Fatigue/Exhaustion drawbacks carried in a buff's
        /// AddFactContextActions Activated and Deactivated lists (without descending into Conditional branches, so Rage's
        /// guarded post-rage penalties stay on Rage's own rule). Cached once per BlueprintBuff.
        /// </summary>
        internal static BuffDrawbackPlan DrawbackPlanOf(BlueprintBuff buff)
        {
            if (buff == null) return EmptyDrawbackPlan;
            if (s_BuffDrawbacks.TryGetValue(buff, out var cached)) return cached;
            var plan = new BuffDrawbackPlan();
            try
            {
                foreach (var comp in buff.ComponentsArray ?? Array.Empty<Kingmaker.Blueprints.BlueprintComponent>())
                {
                    if (!(comp is AddFactContextActions facts)) continue;
                    WalkDrawbacks(facts.Activated?.Actions, plan.ActivatedDamage, plan.ActivatedConditions,
                        SavingThrowType.Unknown, 0, false, false, 0);
                    WalkDrawbacks(facts.Deactivated?.Actions, plan.DeactivatedDamage, plan.DeactivatedConditions,
                        SavingThrowType.Unknown, 0, false, false, 0);
                }
            }
            catch { }
            if (s_BuffDrawbacks.Count > 4096) s_BuffDrawbacks.Clear();
            s_BuffDrawbacks[buff] = plan;
            return plan;
        }

        private static void WalkDrawbacks(Kingmaker.ElementsSystem.GameAction[] actions,
            List<DamageDrawback> damages, List<ConditionDrawback> conditions,
            SavingThrowType save, int customDc, bool hasCustomDc, bool onlyOnFailedSave, int depth)
        {
            if (actions == null || depth > 8) return;
            foreach (var action in actions)
            {
                if (action == null) continue;
                switch (action)
                {
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionDealDamage deal
                        when deal.Value != null && !deal.IsAoE && !deal.Drain:
                        damages.Add(new DamageDrawback
                        {
                            Deal = deal,
                            Save = save,
                            CustomDc = customDc,
                            HasCustomDc = hasCustomDc,
                            OnlyOnFailedSave = onlyOnFailedSave
                        });
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionApplyBuff apply
                        when apply.Buff != null && IsFatigueOrExhaustedBuff(apply.Buff):
                        conditions.Add(new ConditionDrawback
                        {
                            Buff = apply.Buff,
                            Permanent = apply.Permanent,
                            OnlyOnFailedSave = onlyOnFailedSave,
                            Save = save,
                            CustomDc = customDc,
                            HasCustomDc = hasCustomDc
                        });
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionSavingThrow st:
                    {
                        var nextSave = st.Type != SavingThrowType.Unknown ? st.Type : save;
                        int nextDc = customDc;
                        bool nextHasDc = hasCustomDc;
                        if (st.HasCustomDC && st.CustomDC != null &&
                            st.CustomDC.ValueType == ContextValueType.Simple && st.CustomDC.Value > 0)
                        {
                            nextDc = st.CustomDC.Value;
                            nextHasDc = true;
                        }
                        WalkDrawbacks(st.Actions?.Actions, damages, conditions, nextSave, nextDc, nextHasDc, onlyOnFailedSave, depth + 1);
                        break;
                    }
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionConditionalSaved saved:
                        WalkDrawbacks(saved.Failed?.Actions, damages, conditions, save, customDc, hasCustomDc, true, depth + 1);
                        break;
                    case Kingmaker.UnitLogic.Mechanics.Actions.ContextActionOnContextCaster onCaster:
                        WalkDrawbacks(onCaster.Actions?.Actions, damages, conditions, save, customDc, hasCustomDc, onlyOnFailedSave, depth + 1);
                        break;
                }
            }
        }

        private static bool IsFatigueOrExhaustedBuff(BlueprintBuff buff)
        {
            try
            {
                foreach (var cond in AbilityProfile.ConditionsOf(buff))
                    if (cond == UnitCondition.Fatigued || cond == UnitCondition.Exhausted) return true;
            }
            catch { }
            return false;
        }

        private static bool HasAllBuffConditions(UnitEntityData unit, BlueprintBuff buff)
        {
            try
            {
                var state = unit?.Descriptor?.State;
                if (state == null || buff == null) return false;
                bool any = false;
                foreach (var cond in AbilityProfile.ConditionsOf(buff))
                {
                    any = true;
                    if (!state.HasCondition(cond)) return false;
                }
                return any;
            }
            catch { return false; }
        }

        private static bool HasCompleteDamageImmunity(UnitEntityData unit)
        {
            try
            {
                if (unit?.Facts?.List == null) return false;
                foreach (var fact in unit.Facts.List)
                {
                    if (fact == null || !fact.Active || ReferenceEquals(fact, s_AppraiseWithout)) continue;
                    if (fact.Blueprint != null &&
                        Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.FactLogic.CompleteDamageImmunity>(fact.Blueprint) != null)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static float DrawbackSaveFailChance(UnitEntityData victim, AbilityData ability, MechanicsContext abilityCtx,
            SavingThrowType save, int customDc, bool hasCustomDc)
        {
            if (save == SavingThrowType.Unknown || victim == null) return 1f;
            if (ability != null)
            {
                int dcBonus = hasCustomDc ? customDc - (CombatMath.ParamsOf(ability)?.DC ?? 10) : 0;
                return CombatMath.SaveFailChance(ability, save, victim, dcBonus);
            }
            if (hasCustomDc)
                return CombatMath.SaveFailChance((AbilityData)null, save, victim, customDc - 10);
            return abilityCtx?.Params != null
                ? CombatMath.SaveFailChance(abilityCtx, save, victim, null)
                : 0.5f;
        }

        private static float EvaluateDrawbackDamage(UnitEntityData caster, UnitEntityData victim, AbilityData ability,
            MechanicsContext abilityCtx, int casterLevel, DamageDrawback entry, float hpAtBlast, float victimWorth)
        {
            if (victim == null || entry.Deal?.Value == null) return 0f;
            var diceCountVal = entry.Deal.Value.DiceCountValue;
            int count;
            if (diceCountVal != null && diceCountVal.ValueType == ContextValueType.CasterProperty &&
                diceCountVal.Property == Kingmaker.UnitLogic.Mechanics.Properties.UnitProperty.Level)
            {
                int charLevel = 0;
                try { charLevel = caster?.Descriptor?.Progression?.CharacterLevel ?? 0; } catch { }
                count = Math.Max(1, charLevel > 0 ? charLevel : casterLevel);
            }
            else
            {
                count = CombatMath.EvaluateValue(diceCountVal, abilityCtx, casterLevel);
            }
            int bonus = CombatMath.EvaluateValue(entry.Deal.Value.BonusValue, abilityCtx, 0);
            int sides = entry.Deal.Value.DiceType.Sides();
            float mean = Math.Max(0f, (sides > 0 ? count * (sides + 1) / 2f : 0f) + bonus);
            if (mean <= 0f) return 0f;

            float failDmg = CombatMath.AfterTargetReduction(victim, entry.Deal, mean, ability);
            if (failDmg <= 0f) return 0f;

            float fail = DrawbackSaveFailChance(victim, ability, abilityCtx, entry.Save, entry.CustomDc, entry.HasCustomDc);
            float passDmg = entry.OnlyOnFailedSave ? 0f : (entry.Deal.HalfIfSaved ? failDmg * 0.5f : failDmg);
            float con = 10f;
            try { con = victim.Stats?.Constitution?.ModifiedValue ?? 10f; } catch { }
            return DrawbackItemRules.SelfDamageCost(fail, failDmg, passDmg, hpAtBlast, Math.Max(10f, con), victimWorth);
        }

        private static float EvaluateDrawbackConditions(TacticalContext ctx, UnitEntityData victim, AbilityData ability,
            MechanicsContext abilityCtx, List<ConditionDrawback> conds, float victimWorth,
            bool skipNonPermanentAfterFight, float buffDuration)
        {
            float total = 0f;
            for (int k = 0; k < conds.Count; k++)
            {
                var cond = conds[k];
                // Temporary post-buff Fatigue (e.g. RageshaperDevastatingFormBuff) expires before the next encounter if the buff outlasts this fight.
                if (skipNonPermanentAfterFight && !cond.Permanent && buffDuration > ctx.ExpectedRounds)
                    continue;
                if (victim.Buffs.HasFact(cond.Buff) || CombatMath.BuffImmune(victim, cond.Buff, ability) ||
                    HasAllBuffConditions(victim, cond.Buff))
                    continue;
                float chance = cond.OnlyOnFailedSave
                    ? DrawbackSaveFailChance(victim, ability, abilityCtx, cond.Save, cond.CustomDc, cond.HasCustomDc)
                    : 1f;
                var off = OffenceOf(ctx, victim);
                bool usesStrOrDex = !off.Caster || off.DamagePerRound > 0f;
                total += chance * DrawbackItemRules.FatigueCost(victimWorth, ctx.ExpectedRounds, usesStrOrDex, cond.Permanent);
            }
            return total;
        }

        private static float DeactivatedDrawbackCost(TacticalContext ctx, UnitEntityData caster, AbilityData ability,
            MechanicsContext abilityCtx, int casterLevel, List<BlueprintBuff> buffs, UnitEntityData ally, Defence def,
            bool completeDamageImmunity, float currentIncoming, float keptPerRound, float rounds, float duration, out string note)
        {
            note = null;
            if (buffs == null || buffs.Count == 0) return 0f;
            bool anyPlan = false;
            for (int i = 0; i < buffs.Count; i++)
                if (DrawbackPlanOf(buffs[i]).HasDeactivated) { anyPlan = true; break; }
            if (!anyPlan) return 0f;

            float hpAtEnd = completeDamageImmunity
                ? Math.Max(1f, def.Hp)
                : Math.Max(1f, def.Hp - Math.Max(0f, currentIncoming - keptPerRound) * Math.Max(0f, rounds));
            float total = 0f;
            for (int i = 0; i < buffs.Count; i++)
            {
                var buff = buffs[i];
                if (buff == null) continue;
                bool dup = false;
                for (int j = 0; j < i; j++) if (buffs[j] == buff) { dup = true; break; }
                if (dup) continue;
                var plan = DrawbackPlanOf(buff);
                if (!plan.HasDeactivated) continue;
                for (int k = 0; k < plan.DeactivatedDamage.Count; k++)
                    total += EvaluateDrawbackDamage(caster, ally, ability, abilityCtx, casterLevel,
                        plan.DeactivatedDamage[k], hpAtEnd, def.Worth);
                if (plan.DeactivatedConditions.Count > 0)
                    total += EvaluateDrawbackConditions(ctx, ally, ability, abilityCtx, plan.DeactivatedConditions,
                        def.Worth, skipNonPermanentAfterFight: true, buffDuration: duration);
            }
            if (total > 0f) note = $"end drawback -{total:0.#}";
            return total;
        }

        /// <summary>
        /// ★ Item reading Slice 1 (1e): cost on the caster when an ability places a self-damage or Fatigue drawback buff
        /// on the caster (e.g. Scroll of Instant Recovery's InstanRecoveryDamageBuff).
        /// </summary>
        internal static float CasterDrawbackCost(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
            out string note, bool skipDeactivated = false)
        {
            note = null;
            var buffs = profile?.CasterBuffs;
            if (ctx?.Unit == null || buffs == null || buffs.Count == 0) return 0f;
            bool anyPlan = false;
            for (int i = 0; i < buffs.Count; i++)
            {
                var p = DrawbackPlanOf(buffs[i]);
                if (p.HasActivated || (!skipDeactivated && p.HasDeactivated)) { anyPlan = true; break; }
            }
            if (!anyPlan) return 0f;

            var unit = ctx.Unit;
            var giver = ability?.Caster?.Unit ?? unit;
            MechanicsContext abilityCtx = null;
            try { abilityCtx = CombatMath.CreateContext(ability, new Kingmaker.Utility.TargetWrapper(unit)); } catch { }
            int casterLevel = 1;
            try { casterLevel = Math.Max(1, abilityCtx?.Params?.CasterLevel ?? unit.Descriptor?.Progression?.CharacterLevel ?? 1); } catch { }
            // AbilityTargetsAround may process another ally before the caster, so current HP is the safe baseline for Activated self-damage.
            float unitHp = Math.Max(1f, unit.HPLeft);
            float unitWorth = AllyWorth(ctx, unit);
            float total = 0f;

            for (int i = 0; i < buffs.Count; i++)
            {
                var buff = buffs[i];
                if (buff == null) continue;
                bool dup = false;
                for (int j = 0; j < i; j++) if (buffs[j] == buff) { dup = true; break; }
                if (dup) continue;
                if (profile.BuffAppliesTo(buff, ability, unit) == EffectApplies.No ||
                    unit.Buffs.HasFact(buff) || CombatMath.BuffImmune(unit, buff, ability))
                    continue;
                var plan = DrawbackPlanOf(buff);
                if (!plan.Any) continue;

                for (int k = 0; k < plan.ActivatedDamage.Count; k++)
                    total += EvaluateDrawbackDamage(giver, unit, ability, abilityCtx, casterLevel,
                        plan.ActivatedDamage[k], unitHp, unitWorth);
                if (plan.ActivatedConditions.Count > 0)
                    total += EvaluateDrawbackConditions(ctx, unit, ability, abilityCtx, plan.ActivatedConditions,
                        unitWorth, skipNonPermanentAfterFight: false, buffDuration: 0f);

                if (!skipDeactivated)
                {
                    for (int k = 0; k < plan.DeactivatedDamage.Count; k++)
                        total += EvaluateDrawbackDamage(giver, unit, ability, abilityCtx, casterLevel,
                            plan.DeactivatedDamage[k], unitHp, unitWorth);
                    if (plan.DeactivatedConditions.Count > 0)
                        total += EvaluateDrawbackConditions(ctx, unit, ability, abilityCtx, plan.DeactivatedConditions,
                            unitWorth, skipNonPermanentAfterFight: false, buffDuration: 0f);
                }
            }
            if (total > 0f) note = $"caster drawback -{total:0.#}";
            return total;
        }

        private static bool HasCombatDispelAbility(UnitEntityData unit)
        {
            try
            {
                if (unit?.Abilities?.Enumerable != null)
                {
                    foreach (var ab in unit.Abilities.Enumerable)
                        if (ab?.Data?.Blueprint != null && ab.Data.IsAvailable && AbilityProfile.Get(ab.Data)?.Dispels == true)
                            return true;
                }
                var slots = unit?.Body?.QuickSlots;
                if (slots != null)
                {
                    foreach (var slot in slots)
                        if (slot?.MaybeItem is ItemEntityUsable item && item.Count > 0 && item.Ability?.Data != null &&
                            ConsumablePolicy.IsAllowed(item.Ability.Data) && AbilityProfile.Get(item.Ability.Data)?.Dispels == true)
                            return true;
                }
            }
            catch { }
            return false;
        }

        private static float EstimateEnemyBuffsForDispel(TacticalContext ctx)
        {
            if (ctx?.Enemies == null) return 0f;
            float total = 0f;
            int counted = 0;
            try
            {
                for (int i = 0; i < ctx.Enemies.Count && counted < 3; i++)
                {
                    var enemy = ctx.Enemies[i];
                    if (enemy == null || CombatMath.IsDisabled(enemy) || enemy.Buffs?.Enumerable == null) continue;
                    bool hasDispellable = false;
                    foreach (var buff in enemy.Buffs.Enumerable)
                    {
                        if (buff?.Blueprint == null || buff.Context?.MaybeCaster == null) continue;
                        if (!buff.IsNotDispelable && !buff.HiddenInInspector)
                        { hasDispellable = true; break; }
                    }
                    if (hasDispellable)
                    {
                        total += ValueModel.PerRound(Level(enemy)) * 1.5f;
                        counted++;
                    }
                }
            }
            catch { }
            return total;
        }

        private static bool HasEmpowerableConsumable(UnitEntityData ally)
        {
            try
            {
                var party = Kingmaker.Game.Instance?.Player?.Party;
                if (party != null)
                {
                    foreach (var member in party)
                        if (UnitHasEmpowerableQuickItem(member)) return true;
                    return false;
                }
                return UnitHasEmpowerableQuickItem(ally);
            }
            catch { return false; }
        }

        private static bool UnitHasEmpowerableQuickItem(UnitEntityData unit)
        {
            var slots = unit?.Body?.QuickSlots;
            if (slots == null) return false;
            foreach (var slot in slots)
            {
                if (!(slot?.MaybeItem is ItemEntityUsable item) || item.Count <= 0) continue;
                var type = item.Blueprint?.Type;
                if (type != Kingmaker.Blueprints.Items.Equipment.UsableItemType.Potion &&
                    type != Kingmaker.Blueprints.Items.Equipment.UsableItemType.Scroll) continue;
                var data = item.Ability?.Data;
                if (data == null || !ConsumablePolicy.IsAllowed(data)) continue;
                var prof = AbilityProfile.Get(data);
                if (prof != null && (prof.DealsDamage || prof.Heals.Count > 0)) return true;
            }
            return false;
        }

        private static bool HasSummonAbility(UnitEntityData unit)
        {
            try
            {
                if (unit?.Abilities?.Enumerable != null)
                {
                    foreach (var ab in unit.Abilities.Enumerable)
                        if (ab?.Data?.Blueprint != null && ab.Data.IsAvailable && AbilityProfile.Get(ab.Data)?.Summons == true)
                            return true;
                }
                var slots = unit?.Body?.QuickSlots;
                if (slots != null)
                {
                    foreach (var slot in slots)
                        if (slot?.MaybeItem is ItemEntityUsable item && item.Count > 0 && item.Ability?.Data != null &&
                            ConsumablePolicy.IsAllowed(item.Ability.Data) && AbilityProfile.Get(item.Ability.Data)?.Summons == true)
                            return true;
                }
            }
            catch { }
            return false;
        }

        private static bool HasBombAbility(UnitEntityData unit)
        {
            try
            {
                if (unit?.Abilities?.Enumerable == null) return false;
                foreach (var ab in unit.Abilities.Enumerable)
                {
                    if (ab?.Data?.Blueprint == null || !ab.Data.IsAvailable) continue;
                    if (Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityIsBomb>(ab.Blueprint) != null ||
                        AbilityProfile.Get(ab.Data)?.ThrowsDailyBomb == true)
                        return true;
                }
            }
            catch { }
            return false;
        }
    }
}
