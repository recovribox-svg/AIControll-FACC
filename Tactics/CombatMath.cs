// ★ v0.3.0: Expected-value math from the game's own rules.
//
// Weapon attacks: RuleCalculateAttackBonus + RuleCalculateAC + RuleCalculateWeaponStats, triggered exactly the way the
// game itself does for read-only purposes (PowerAttackWatcher, UnitDescriptionHelper, UIUtilityItem). These are pure
// calculation rules; a fake RuleAttackRoll is deliberately NOT used because its fortification branch rolls Dice.D100.
// The list of attacks in a full attack comes from UnitAttack { ForceFullAttack, OnlyForInspect }.Init, which is how the
// game's unit description UI enumerates them (hands, iterative penalties, natural limbs, haste...).
//
// Spells: dice are evaluated with the ability's own execution context after RecalculateRanks() (ContextRankConfig is
// deterministic); Recalculate() is avoided because shared values can roll dice. Save DC comes from
// AbilityData.CalculateParams().DC; spell resistance from the existing UnitPartSpellResistance-based helper.
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.Blueprints;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.Items;
using Kingmaker.RuleSystem;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.Utility;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public sealed class WeaponAttackEstimate
    {
        public float ExpectedDamage;
        public int Attacks;
        public float Reach;
        public bool IsRanged;
        public ItemEntityWeapon Weapon;
        public float FirstHitChance;
        /// <summary>★ cast disruption: the routine's second attack - its hit chance and a hit's damage (0 without one).</summary>
        public float SecondHitChance, SecondPerHit;
        internal ItemEntityWeapon SecondWeapon;
        /// <summary>★ v0.3.14 (test5): average damage of one hit of the first attack (after damage reduction).</summary>
        public float FirstPerHit;
        /// <summary>★ test5: chance the first attack is a critical hit (threat range × hit chance).</summary>
        public float FirstCritChance;
        /// <summary>★ v0.3.28 test 6: the first attack's critical range as a share of the d20 (0 against an immune target).</summary>
        public float FirstThreatChance;
        public float CritMultiplier = 2f;
        /// <summary>★ v0.3.18: chance at least one of the attacks hits (the kill chance, ValueModel.KillChance).</summary>
        public float AnyHitChance;
        /// <summary>C07: first successful eligible melee hit discharges one held charge, once per routine.</summary>
        public float TouchHitChance, TouchCritChance;
        /// <summary>★ v0.3.18 (review): the first attack's attack bonus and the target's AC against it (the rules' values).</summary>
        public int FirstAttackBonus, FirstArmorClass;
        /// <summary>★ v0.3.20 (playtest 1): what the target keeps of extra physical damage on the first weapon (0.5 for a
        /// Tiny swarm against piercing and slashing weapons, 0 when immune, 1 normally).</summary>
        public float FirstPhysicalFactor = 1f;
        /// <summary>★ v0.3.21 (gaps): a hit stops the target's regeneration (its fire dice, alignment, material or magic is
        /// one the regeneration names: AddEffectRegeneration).</summary>
        public bool EndsRegeneration;
        /// <summary>★ v0.3.28 test 14: who attacks (its hits' afflictions: CombatMath.OnHitHp).</summary>
        public UnitEntityData Attacker;
        // A held-buff comparison may reuse only this exact, still-cached native routine. These are transient quote
        // identities, not another cache and not a request to read or simulate the actor again.
        internal object RoutineIdentity;
        internal float RoutineLands;
        /// <summary>Each attack line's marginal hit chance, including its chance of being reached, for on-hit riders that
        /// fire only for some weapons or attacks (CombatMath.OnHitHp reads the line's weapon from the routine).</summary>
        internal float[] LineHits;
        /// <summary>★ v0.9.0 M4.2: each attack line's chance to be made and to miss, for on-miss triggers (CombatMath.OnMissHp).</summary>
        internal float[] LineMisses;
        /// <summary>★ sneak attack (slice D2): this attack makes the target flanked, as its second engager, with
        /// <see cref="FlankPartner"/> (the one other unit that counts as engaging it).</summary>
        public bool FlankedBySecond;
        public UnitEntityData FlankPartner;
        /// <summary>★ sneak attack (slice D1): the share of critical and sneak extra the target's fortification lets
        /// through (1 without fortification).</summary>
        public float CritKeep = 1f;
        /// <summary>★ G1: chance a hit of this routine starts a grapple (Grabber and its kin: the rest of the routine is
        /// then lost), 0 without a recognised grab. <see cref="Grapple"/> holds what that grapple would do.</summary>
        public float GrappleChance;
        internal GrappleOpening Grapple;
        /// <summary>★ G1: the free damage-only natural attack each maintained round (UnitGrappleInitiatorAttack).</summary>
        public float GrappleFreeDamage;
        /// <summary>★ G1: attacks the routine is expected to make, when a grapple can cut it short.</summary>
        public float ExpectedAttacks;
        /// <summary>★ v1.0.4: each attack line's chance of a confirmed critical (quotes repriced for weapon effects only).</summary>
        internal float[] LineCrits;
        /// <summary>★ v1.0.4: weapon effects this quote prices itself: their on-hit parts are not read again (OnHitHp).</summary>
        internal HashSet<Kingmaker.Blueprints.BlueprintScriptableObject> WithoutSources;

        internal WeaponAttackEstimate Copy() => (WeaponAttackEstimate)MemberwiseClone();
    }

    public static partial class CombatMath
    {
        #region Primitives

        /// <summary>d20 hit probability with natural 1 / natural 20.</summary>
        public static float HitProbability(int attackBonus, int armorClass)
        {
            return Mathf.Clamp((21f + attackBonus - armorClass) / 20f, 0.05f, 0.95f);
        }

        public static float Average(DiceFormula dice)
        {
            int sides = dice.Dice.Sides();
            return sides <= 0 ? 0f : dice.Rolls * (sides + 1) / 2f;
        }

        public static float HpPercent(UnitEntityData unit)
        {
            int max = Math.Max(1, unit.MaxHP);
            return Mathf.Clamp01(RealHpBeforeDown(unit) / (float)max);
        }

        /// <summary>
        /// ★ v0.3.19 (test6): the hit points before the unit goes down: the game knocks it out when damage + nonlethal
        /// damage reach its hit points (UnitLifeController), so nonlethal damage - a kineticist's burn is burn x
        /// character level of it until rest - comes off what is left. A kineticist with 3 burn at level 10 and no
        /// wound read as 100 % and was 30 HP closer to dropping.
        /// </summary>
        /// <remarks>★ v0.3.28 test 3: plus temporary hit points - the game's damage takes them first
        /// (RuleDealDamage: TemporaryHitPoints.HandleDamage, then Damage); HPLeft leaves them out, so a unit under False
        /// Life or Aid read as nearer to dropping than it was. The HP share (HpPercent: heals, caution) and kineticist burn
        /// keep the real hit points (<see cref="RealHpBeforeDown"/>).</remarks>
        public static float HpBeforeDown(UnitEntityData unit)
        {
            if (unit == null) return 0f;
            int temporary = 0;
            try { temporary = Math.Max(0, unit.TemporaryHP); } catch { }
            return RealHpBeforeDown(unit) + temporary;
        }

        /// <summary>The hit points before the unit goes down, without temporary hit points.</summary>
        public static float RealHpBeforeDown(UnitEntityData unit)
        {
            if (unit == null) return 0f;
            int nonLethal = 0;
            try { nonLethal = Math.Max(0, unit.DamageNonLethal); } catch { }
            return Math.Max(0f, unit.HPLeft - nonLethal);
        }

        private static readonly System.Reflection.FieldInfo SizeChangeType =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.Designers.Mechanics.Buffs.ChangeUnitSize), "m_Type");

        /// <summary>
        /// ★ v0.3.19 (test9): the body size (Corpulence) <paramref name="unit"/> would have with <paramref name="buffs"/>
        /// on it, when one of them makes it bigger (ChangeUnitSize: Enlarge Person, Animal Growth, Righteous Might...), the
        /// way the game scales it (UnitEntityView.Corpulence = base x GetSizeScale(size), at least 0.5); 0 when none grows
        /// it. Read from the buff, so any size-raising buff of any mod counts.
        /// </summary>
        public static float GrownCorpulence(UnitEntityData unit, IEnumerable<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> buffs)
        {
            if (unit?.View == null || buffs == null) return 0f;
            try
            {
                var current = unit.Descriptor.State.Size;
                var biggest = current;
                foreach (var buff in buffs)
                {
                    if (buff == null) continue;
                    foreach (var change in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.Designers.Mechanics.Buffs.ChangeUnitSize>(buff))
                    {
                        bool delta = SizeChangeType == null || SizeChangeType.GetValue(change)?.ToString() == "Delta";
                        int size = delta ? (int)unit.Descriptor.OriginalSize + change.SizeDelta : (int)change.Size;
                        size = Mathf.Clamp(size, (int)Kingmaker.Enums.Size.Fine, (int)Kingmaker.Enums.Size.Colossal);
                        if (size > (int)biggest) biggest = (Kingmaker.Enums.Size)size;
                    }
                }
                if (biggest == current) return 0f;
                float now = unit.View.GetSizeScale();
                if (now <= 0.01f) return 0f;
                return Math.Max(0.5f, unit.Corpulence * unit.View.GetSizeScale(biggest) / now);
            }
            catch
            {
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.14: the HP fraction below which a heal is worth casting: the character's
        /// "Heal at HP %" plus a margin (a heal lands after the next hits), or the global potion threshold for drinking
        /// one's own potion. One rule for both engines; real time never read the setting.
        /// </summary>
        public static float HealThreshold(AbilityData ability,
                                          CompanionAI_Pathfinder.Settings.CharacterSettings settings)
        {
            // ★ v0.5.0 audit (SUM-01): apply PotionHealThresholdPercent to healing potions whether drunk on self or
            // handed to an adjacent ally (PotionForOther), while spells/scrolls/wands use HealAtHPPercent + 20% (min 35%).
            bool isPotion = (ability?.SourceItem as Kingmaker.Items.ItemEntityUsable)?.Blueprint?.Type ==
                            Kingmaker.Blueprints.Items.Equipment.UsableItemType.Potion;
            int potionPct = CompanionAI_Pathfinder.Settings.ModSettings.Instance?.PotionHealThresholdPercent ?? CompanionAI_Pathfinder.Settings.SettingsSanitizer.DefaultPotionHealPercent;
            int healPct = settings?.HealAtHPPercent ?? 30;
            return BookCopyRules.HealThresholdFraction(isPotion, potionPct, healPct);
        }

        #endregion

        /// <summary>
        /// ★ v0.3.25 (audit A5): the weapon's first physical damage as the game builds it (DamageTypeDescription.CreateDamage
        /// from RuleCalculateWeaponStats: form, the blueprint's material, enhancement), with the materials and alignments its
        /// enchantments, the wielder's facts and the target's add when the damage is prepared (PrepareWeaponDamage; read, not
        /// triggered). Null when there is none.
        /// </summary>
        internal static Kingmaker.RuleSystem.Rules.Damage.PhysicalDamage WeaponDamageProbe(RuleCalculateWeaponStats stats, ItemEntityWeapon weapon,
            UnitEntityData unit = null, UnitEntityData target = null)
        {
            try
            {
                if (stats?.DamageDescription == null || weapon == null) return null;
                foreach (var d in stats.DamageDescription)
                {
                    if (d?.TypeDescription == null || d.TypeDescription.Type != Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical) continue;
                    if (!(d.TypeDescription.CreateDamage(d.Dice, d.Bonus) is Kingmaker.RuleSystem.Rules.Damage.PhysicalDamage damage)) return null;
                    PrepareWeaponDamage(damage, unit, target, weapon);
                    return damage;
                }
            }
            catch { }
            return null;
        }

        #region Weapon attacks

        /// <summary>
        /// Attack list the game would execute (full = iterative + off-hand + natural limbs, else the single attack).
        /// Empty when the unit cannot make weapon attacks at all.
        /// </summary>
        public static IList<AttackHandInfo> EnumerateAttacks(UnitEntityData unit, UnitEntityData target, bool full)
        {
            try
            {
                var probe = new UnitAttack(target) { ForceFullAttack = full, IsSingleAttack = !full, OnlyForInspect = true };
                probe.Init(unit);
                return probe.AllAttacks;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] EnumerateAttacks {unit.CharacterName}: {ex.Message}");
                return Array.Empty<AttackHandInfo>();
            }
        }

        public static WeaponAttackEstimate EstimateWeaponAttack(UnitEntityData unit, UnitEntityData target, bool full) =>
            EstimateWeaponAttack(unit, target, full, null);

        /// <summary>
        /// ★ v0.3.18 (AA-3): one attack of an attack routine as the game's rules give it now: attack bonus, the target's AC
        /// for it, the damage of a hit before damage reduction, critical range and multiplier, sneak attack, the DR it meets.
        /// </summary>
        private sealed class AttackLine
        {
            public ItemEntityWeapon Weapon;
            public int Index;
            public int AttackBonus, ArmorClass, AttackBonusPenalty;
            public float RawPerHit, Sneak;
            /// <summary>★ v0.3.20 (playtest 1): one hit as the game's damage rule gives it against the target (see
            /// ReadHitOnTarget), and what the target keeps of extra physical damage.</summary>
            public float GameHit, PhysicalFactor = 1f;
            /// <summary>★ v0.3.19 (test5): the blast a kinetic blade casts on each hit (after the target's resistances).</summary>
            public float BladeBlast;
            public int DamageReduction;
            public float ThreatChance;
            /// <summary>★ v1.0.4: the critical range is doubled already (keen, Improved Critical).</summary>
            public bool DoubledRange;
            public int CritMultiplier;
            public bool EndsRegeneration;
            /// <summary>★ sneak attack (slice D1): the share of sneak and critical extra damage the target's fortification
            /// lets through (SneakRules.FortificationKeep).</summary>
            public float Keep = 1f;
            /// <summary>★ v1.0.6 review3: what a gun's misfire range leaves of the d20 (Kitchen Sink), 1 for any other weapon.</summary>
            public float MaxHit = 1f;
        }

        private sealed class AttackRoutine
        {
            public int Frame;
            public int Attacks;
            public ItemEntityWeapon FirstWeapon;
            public float Reach;
            public readonly List<AttackLine> Lines = new List<AttackLine>();
            /// <summary>★ sneak attack (slice D2): the target is flanked when the routine lands; newly, by this attacker
            /// becoming the second engager, with the one other engager.</summary>
            public bool Flanked, FlankedBySecond;
            public UnitEntityData FlankPartner;
            /// <summary>Native counterfactual partner quote, shared only by this frame/decision's routine.</summary>
            public float? PartnerFlankGain;
            public UnitEntityData PartnerFlankBy;
        }

        /// <summary>Attack routines read this frame: the attack-mode variants of one attack reuse the rules' results.</summary>
        private static readonly Dictionary<string, AttackRoutine> Routines = new Dictionary<string, AttackRoutine>();

        /// <summary>
        /// ★ v0.3.18 (AA-3): <paramref name="delta"/> gives, per attack (weapon, index in the routine), the attack and damage
        /// change of an attack mode switched on or off from its current state (TacticalEngine.Modes.cs). The rules' results
        /// are read once per frame and reused for every variant.
        /// </summary>
        public static WeaponAttackEstimate EstimateWeaponAttack(UnitEntityData unit, UnitEntityData target, bool full,
                                                                Func<ItemEntityWeapon, int, KeyValuePair<int, float>> delta)
            => EstimateWeaponAttackCore(unit, target, full, delta, 0);

        private static WeaponAttackEstimate EstimateWeaponAttackCore(UnitEntityData unit, UnitEntityData target, bool full,
            Func<ItemEntityWeapon, int, KeyValuePair<int, float>> delta, int magusExtra)
        {
            var routine = ReadRoutineCore(unit, target, full, magusExtra);
            if (routine == null) return null;

            var result = new WeaponAttackEstimate { Attacks = routine.Attacks, Attacker = unit };
            result.Weapon = routine.FirstWeapon;
            result.IsRanged = routine.FirstWeapon?.Blueprint?.IsRanged ?? false;
            result.Reach = routine.Reach;
            // ★ v0.3.28 test 3: what reaches the target past its concealment and mirror images (LandsPastDefences).
            float lands = LandsPastDefences(unit, target);
            result.RoutineIdentity = routine;
            result.RoutineLands = lands;
            result.FlankedBySecond = routine.FlankedBySecond;   // ★ slice D2
            result.FlankPartner = routine.FlankPartner;
            float noHit = 1f;
            var touch = new MagusChargeChance();
            bool trackTouch = unit.Get<Kingmaker.UnitLogic.Parts.UnitPartMagus>()?.Spellstrike.Active == true;
            // ★ G1: a hit that starts a grapple forbids the holder standard actions, and UnitAttack starts no further attack
            // (TryStartNextAttack): each attack counts by the chance the routine is still running when it comes.
            var grapple = GrappleOpeningOn(unit, target);
            var run = ValueModel.GrappleRun.Begin();
            float freeDamage = 0f;
            int natural = 0;
            result.LineHits = new float[routine.Lines.Count];
            result.LineMisses = new float[routine.Lines.Count];
            int lineAt = 0;
            foreach (var line in routine.Lines)
            {
                var d = delta?.Invoke(line.Weapon, line.Index) ?? new KeyValuePair<int, float>(0, 0f);
                float lineDamage = ExpectedWeaponLine(line, d.Key, d.Value, lands, out float p, out float perHit);
                float lineReach = grapple != null ? run.Reach : 1f;
                result.LineMisses[lineAt] = (1f - p) * lineReach;
                result.LineHits[lineAt++] = p * lineReach;
                if (grapple != null) lineDamage = PriceGrabLine(line, grapple, lineDamage, p, ref run, ref freeDamage, ref natural);
                if (MagusMechanics.WeaponDeliversTouch(line.Weapon?.Blueprint, trackTouch, line.Weapon == unit.Body.EmptyHandWeapon))
                {
                    touch.Add(p, Math.Min(line.ThreatChance, p) * p * line.Keep);   // ★ slice D1: fortification
                }
                if (line.Index == 0) result.FirstHitChance = p;
                else if (line.Index == 1)
                {
                    result.SecondHitChance = p; result.SecondPerHit = perHit;
                    result.SecondWeapon = line.Weapon;   // native delivery/animation can differ from the first hand
                }
                noHit *= 1f - p;
                if (line.Index == 0)
                {
                    result.FirstAttackBonus = line.AttackBonus + d.Key;
                    result.FirstArmorClass = line.ArmorClass;
                    result.FirstPerHit = perHit;
                    // a threat that hits, then the confirmation roll; ★ slice D1: and past the target's fortification
                    result.FirstCritChance = Math.Min(line.ThreatChance, p) * p * line.Keep;
                    result.FirstThreatChance = line.ThreatChance;
                    result.CritMultiplier = Math.Max(1, line.CritMultiplier);
                    result.FirstPhysicalFactor = line.PhysicalFactor;
                    result.CritKeep = line.Keep;   // ★ slice D1
                }
                if (line.EndsRegeneration) result.EndsRegeneration = true;
                result.ExpectedDamage += lineDamage;
            }
            result.AnyHitChance = 1f - noHit;   // a grapple follows a hit: the chance of at least one hit is unchanged
            result.TouchHitChance = touch.Hit;
            result.TouchCritChance = touch.Critical;
            if (grapple != null) FinishGrabQuote(result, grapple, run, freeDamage, natural);
            return result;
        }

        /// <summary>★ v0.3.18: forget the attack routines read (a new decision, or a state changed for a preview).</summary>
        public static void ClearAttackCache()
        {
            InvalidateResistanceMemo(); // State previews, including same-frame prone/infusion changes, invalidate open scopes.
            NewSwarmDecision(); // Dynamic source/availability snapshots must also expire between same-frame decisions.
            ClearOffensiveRiderReads(); // Target facts and source state may change between decisions in the same frame.
            Routines.Clear();
            ClearWeaponEffectReads();   // ★ v1.0.4
            ClearSpellElements();
            // ★ v1.0.6 (audit 17): reads of the units' state too: not older than a preview of it, nor held past the fight.
            s_Hasted.Clear();
            ClearPacketReads();
            ClearSpellDamageReads();
            BuffSuppression.ClearReads();   // ★ v1.0.6 review2
            ModdedFirearms.ClearReads();
            ClearGrappleReads();    // ★ G1: the grab and its odds are read with the routines, forgotten with them
            HitsOnTarget.Clear();   // ★ v0.3.20 (test3): read with the routines, forgotten with them
            ParamsCache.Clear();    // ★ v0.3.25 (test2 logs)
            ClearPeriodicRankContexts(); // C6a's child ranks cannot outlive their parent's parameter cache.
            // ★ v0.3.28 test 6: the attack rolls and critical factors read with them (a preview changes prone in-frame).
            Rolls.Clear();
            CritStats.Clear();
            CritFactors.Clear();
            TacticalEngine.ClearThreatReads();                   // ★ v1.0.5
            Analysis.AoeDangerAnalyzer.ClearDangerReads();       // ★ v1.0.5
            ClearEstimateMemo();    // ★ v0.3.70 features review: damage and effect chances read in the state before
        }

        /// <summary>★ v0.5.0 audit (HYG-01): drop all static entity/context/weapon caches at combat boundaries so unloaded scenes are not retained.</summary>
        internal static void ClearCombatCaches()
        {
            ClearAttackCache();
            DamageContexts.Clear();
            s_DamageContextFrame = -1;
            SrContexts.Clear();
            s_SrContextFrame = -1;
            ImmunityComponents.Clear();
            DamageProperties.Clear();
            DeliveryWeapons.Clear();
        }

        // ★ v0.3.25 (test2 logs, performance): an ability's parameters (caster level, DC, spell level, metamagic) for the
        // decision. AbilityData.CalculateParams runs the game's RuleCalculateAbilityParams; every damage estimate, buff
        // appraisal, save and context asked for it again, per target - thousands of rule triggers and several MB of garbage
        // per decision for Orvath (v0.3.25-test2 logs: +4-10 MB a decision, collections inside the slowest ones). The
        // parameters depend on the caster and the ability only (AbilityData's own equality); the game's contexts clone what
        // they are given (AbilityExecutionContext: @params.Clone()), so sharing the object is exact. Forgotten at every
        // decision and every frame. ★ v0.6.0 review4: keyed by SameCast - the game's equality took two same-level fusions
        // for one ability, and Spell Focus gives them different DCs by school.
        private static readonly Dictionary<AbilityData, Kingmaker.UnitLogic.Abilities.AbilityParams> ParamsCache =
            new Dictionary<AbilityData, Kingmaker.UnitLogic.Abilities.AbilityParams>(SameCast.Instance);
        private static int s_ParamsFrame = -1;

        internal static Kingmaker.UnitLogic.Abilities.AbilityParams ParamsOf(AbilityData ability)
        {
            if (ability == null) return null;
            int frame = Time.frameCount;
            if (frame != s_ParamsFrame) { ParamsCache.Clear(); s_ParamsFrame = frame; }
            if (!ParamsCache.TryGetValue(ability, out var p))
            {
                p = ability.CalculateParams();
                if (ParamsCache.Count > 512) ParamsCache.Clear();
                ParamsCache[ability] = p;
            }
            return p;
        }

        internal static void InfusionStateChanged()
        {
            ClearAttackCache();
            FrameValues.Clear();
            DamageContexts.Clear();
            SrContexts.Clear();
            s_SrContextFrame = -1;
            AbilityProfile.ClearConditionCache();
        }

        private static AttackRoutine ReadRoutine(UnitEntityData unit, UnitEntityData target, bool full)
            => ReadRoutineCore(unit, target, full, 0);

        private static AttackRoutine ReadRoutineCore(UnitEntityData unit, UnitEntityData target, bool full, int magusExtra)
        {
            // C06 playtest: reinforcement entities can reach the decision before their view exists. The native
            // GetApproachRadius dereferences both views; leave this pair unpriced until it has its native geometry.
            if (unit?.View is null || target?.View is null) return null;
            int frame = Time.frameCount;
            string key = $"{unit.UniqueId}|{target.UniqueId}|{full}";
            if (magusExtra > 0) key += $"|magus:{magusExtra}";
            if (Routines.TryGetValue(key, out var cached) && cached.Frame == frame) return cached;
            var attacks = magusExtra > 0 && full ? MagusProjectedAttacks(unit, magusExtra) : EnumerateAttacks(unit, target, full);
            if (attacks.Count == 0) return null;
            if (Routines.Count > 512) Routines.Clear();

            var routine = new AttackRoutine { Frame = frame, Attacks = attacks.Count, FirstWeapon = attacks[0].Weapon };
            routine.Reach = UnitAttack.GetApproachRadius(routine.FirstWeapon, unit, target);

            // ★ sneak attack (slice D2): prospective flank under AttackerEngages' documented reach/sight assumption.
            // This shared routine is also used by threat/defence quotes; see REVIEW_81_84.md D-R1 before widening it.
            bool flanked = PredictFlank(unit, target, routine.FirstWeapon, out bool bySecond, out var partner);
            routine.Flanked = flanked;
            routine.FlankedBySecond = bySecond;
            routine.FlankPartner = partner;
            int sneakDice = SafeStat(unit.Stats.SneakAttack);
            // ★ sneak attack (slice D1): one fortification read per routine (per target and frame).
            float keep = SneakRules.FortificationKeep(FortificationChance(target));
            // ★ v1.0.3: teamwork feats on the flank this attack makes (Outflank, Pack Tactics) or finds (Precise Strike).
            var team = flanked ? TeamFlankOf(unit, target, null, native: !bySecond) : default(TeamFlank);

            for (int i = 0; i < attacks.Count; i++)
            {
                var weapon = attacks[i].Weapon;
                if (weapon == null) continue;
                try
                {
                    int ab = Rulebook.Trigger(new RuleCalculateAttackBonus(unit, target, weapon, attacks[i].AttackBonusPenalty)
                    {
                        TargetIsFlanked = flanked
                    }).Result;
                    var acRule = Rulebook.Trigger(new RuleCalculateAC(unit, target, ModdedFirearms.AttackTypeOf(unit, target, weapon)));

                    var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                    float perHit = 0f;
                    foreach (var d in stats.DamageDescription)
                        perHit += Average(d.Dice) + d.Bonus;

                    var dr = HitChanceCalculator.CalculateDamageReduction(unit, target, weapon, perHit, WeaponDamageProbe(stats, weapon, unit, target));
                    int reduction = dr != null && !dr.CanBypass && dr.DRValue > 0 ? dr.DRValue : 0;
                    // ★ v0.3.20 (playtest 1): the target's side of the damage by the game's own rule. Bows against a
                    // Rat Swarm were valued at twice what they deal (SwarmDamageResistance halves piercing and slashing
                    // weapon damage, kinetic blasts excepted), so a full attack beat Ember's Fire Blast and Camellia's
                    // Eldritch Blast; critical hits and sneak attacks were counted on targets immune to them.
                    var hit = ReadHitOnTarget(unit, target, weapon, stats);
                    bool teamHits = team.Any && weapon.Blueprint.IsMelee;
                    if (teamHits) { ab += team.Attack; perHit += team.Damage; }
                    float precision = (sneakDice > 0 && (flanked || acRule.IsTargetFlatFooted) ? 3.5f * sneakDice : 0f) +
                                      (teamHits ? team.Precision : 0f);
                    routine.Lines.Add(new AttackLine
                    {
                        Weapon = weapon,
                        Index = i,
                        AttackBonus = ab,
                        AttackBonusPenalty = attacks[i].AttackBonusPenalty,
                        ArmorClass = acRule.Result,
                        RawPerHit = perHit,
                        GameHit = hit.Read ? hit.Damage + (teamHits ? team.Damage * hit.PhysicalFactor : 0f) : Math.Max(0f, perHit - reduction),
                        PhysicalFactor = hit.Read ? hit.PhysicalFactor : 1f,
                        BladeBlast = BladeBlastPerHit(unit, target, weapon),
                        DamageReduction = reduction,
                        ThreatChance = hit.CritImmune ? 0f : Mathf.Clamp01(stats.CriticalRange / 20f),
                        CritMultiplier = stats.CriticalMultiplier,
                        DoubledRange = stats.DoubleCriticalEdge,
                        EndsRegeneration = Regenerates(target) &&
                                           EndsRegenerationOf(target, stats.DamageDescription.Select(x => x.TypeDescription),
                                                              stats.EnhancementTotal > 0 || weapon.EnchantmentValue > 0, WeaponAlignments(weapon)),
                        Sneak = precision > 0f && !ImmuneToPrecision(target, weapon)
                            ? precision * (hit.Read ? hit.PhysicalFactor : 1f) : 0f,
                        Keep = keep,
                        MaxHit = FirearmRules.HitChance(1f, ModdedFirearms.GunOf(unit, weapon)?.Misfire ?? 0)
                    });
                }
                catch (Exception ex)
                {
                    Main.Verbose($"[Math] attack estimate {unit.CharacterName}->{target.CharacterName}: {ex.Message}");
                }
            }
            Routines[key] = routine;
            return routine;
        }

        /// <summary>★ v0.3.20 (playtest 1): one weapon hit on a target as the game's damage rule gives it.</summary>
        private sealed class HitOnTarget
        {
            public int Frame;
            public bool Read;
            public float Damage;
            public float PhysicalFactor = 1f;
            public bool CritImmune;
        }

        private static readonly Dictionary<string, HitOnTarget> HitsOnTarget = new Dictionary<string, HitOnTarget>();

        /// <summary>
        /// ★ v0.3.20 (playtest 1): the damage of one hit of <paramref name="weapon"/> on <paramref name="target"/>, before a
        /// critical, by the game's own damage calculation - the way the game estimates a weapon's damage itself
        /// (UnitHelper.EstimateAttackDamage / CalculateAbilityDamage: a fake RuleCalculateDamage of the weapon's damage,
        /// nothing dealt, no log). It runs every handler on the target: damage reduction, energy resistance on a weapon's
        /// energy dice, a swarm's resistance to weapons (SwarmDamageResistance), vulnerabilities, the difficulty setting's
        /// decline. Also read from it: critical-hit immunity (CritImmunity unless IgnoreCritImmunity, as the damage rule
        /// applies it) and what the target keeps of physical damage. Mean of the least and the most. Once a frame.
        /// </summary>
        /// <summary>★ v0.3.28 test 6: the target takes no critical hits from this weapon (the hit read, once a frame).</summary>
        private static bool CritImmune(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            if (HitsOnTarget.TryGetValue($"{unit.UniqueId}|{target.UniqueId}|{weapon.UniqueId}", out var cached) && cached.Frame == Time.frameCount)
                return cached.CritImmune;
            var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
            return ReadHitOnTarget(unit, target, weapon, stats).CritImmune;
        }

        private static HitOnTarget ReadHitOnTarget(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, RuleCalculateWeaponStats stats, bool cache = true,
            Kingmaker.UnitLogic.FactLogic.AddOutgoingPhysicalDamageProperty extra = null)
        {
            int frame = Time.frameCount;
            string key = $"{unit.UniqueId}|{target.UniqueId}|{weapon.UniqueId}";
            if (cache && HitsOnTarget.TryGetValue(key, out var cached) && cached.Frame == frame) return cached;
            if (cache && HitsOnTarget.Count > 512) HitsOnTarget.Clear();
            var hit = new HitOnTarget { Frame = frame };
            try
            {
                var reality = WeaponRealityOf(weapon);
                int? least = FakeWeaponDamage(unit, target, weapon, stats, reality, Kingmaker.RuleSystem.Rules.Damage.DamageCalculationType.Minimized, out _, extra);
                int? most = FakeWeaponDamage(unit, target, weapon, stats, reality, Kingmaker.RuleSystem.Rules.Damage.DamageCalculationType.Maximized, out var rule, extra);
                if (least.HasValue && most.HasValue && rule != null)
                {
                    hit.Damage = (least.Value + most.Value) / 2f;
                    // ★ v0.8.0 review: an incorporeal target (GhostCriticalAndPrecisionImmunity) takes no critical from a
                    // weapon that is not ghost touch: the component clears each damage's CriticalModifier and never sets
                    // the rule's CritImmunity flag, so the flag alone gave Shadow Demons full critical value.
                    hit.CritImmune = (rule.CritImmunity && !rule.IgnoreCritImmunity) || GhostStripsCriticals(target, reality);
                    var physical = rule.CalculatedDamage.Select(v => v.Source)
                        .FirstOrDefault(d => d is Kingmaker.RuleSystem.Rules.Damage.PhysicalDamage);
                    if (physical != null)
                        hit.PhysicalFactor = physical.Immune ? 0f : DeclineFactor(physical.Decline.Value) * physical.Vulnerability;
                    hit.Read = true;
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] hit on target {unit.CharacterName}->{target.CharacterName}: {ex.Message}");
            }
            if (cache) HitsOnTarget[key] = hit;
            return hit;
        }

        /// <summary>★ v0.3.20: the weapon's damage bundle (as UnitHelper.ApplyDamage builds it) through a fake damage rule.</summary>
        private static int? FakeWeaponDamage(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon, RuleCalculateWeaponStats stats,
                                             Kingmaker.Enums.Damage.DamageRealityType reality,
                                             Kingmaker.RuleSystem.Rules.Damage.DamageCalculationType calculation,
                                             out Kingmaker.RuleSystem.Rules.Damage.RuleCalculateDamage rule,
                                             Kingmaker.UnitLogic.FactLogic.AddOutgoingPhysicalDamageProperty extra = null)
        {
            rule = null;
            Kingmaker.RuleSystem.Rules.Damage.DamageBundle bundle = null;
            foreach (var description in stats.DamageDescription)
            {
                var damage = description.CreateDamage();
                damage.CalculationType.Set(calculation, null);
                if (bundle == null) bundle = new Kingmaker.RuleSystem.Rules.Damage.DamageBundle(weapon, damage);
                else bundle.Add(damage);
            }
            if (bundle == null) return null;
            // ★ v0.8.0 review: the weapon's own reality (a ghost touch enchantment's WeaponReality), which the game adds to
            // the weapon damage in RulePrepareDamage, a rule this fake damage skips. Without it an incorporeal target halved
            // a ghost touch weapon too.
            if (reality != 0 && bundle.WeaponDamage != null) bundle.WeaponDamage.Reality |= reality;
            // ★ v1.0.3 review5: and its materials and alignments, with those of the wielder's own facts (PrepareWeaponDamage).
            PrepareWeaponDamage(bundle.WeaponDamage as Kingmaker.RuleSystem.Rules.Damage.PhysicalDamage, unit, target, weapon, extra);
            rule = DamagePreview.Calculate(unit, target, bundle);   // ★ v1.0.3 review6: takes nothing from the target's protections
            return rule.CalculatedDamage.Sum(v => v.FinalValue);
        }

        /// <summary>★ v0.3.20: share of a damage roll a decline leaves (RuleCalculateDamage.CalculateDamageValue).</summary>
        public static float DeclineFactor(Kingmaker.RuleSystem.Rules.Damage.DamageDeclineType decline)
        {
            switch (decline)
            {
                case Kingmaker.RuleSystem.Rules.Damage.DamageDeclineType.None: return 1f;
                case Kingmaker.RuleSystem.Rules.Damage.DamageDeclineType.ByQuarter: return 0.75f;
                case Kingmaker.RuleSystem.Rules.Damage.DamageDeclineType.ByHalf: return 0.5f;
                default: return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.19 (test5): the damage of the blast a kinetic blade casts on a hit (KineticistController
        /// .TryHandleKineticBladeAttack: RuleCastSpell of WeaponKineticBlade.GetBlastAbility with the hit's attack roll).
        /// The blade itself deals little: without it a Kinetic Knight's attacks were worth a fraction of what they do.
        /// </summary>
        private static float BladeBlastPerHit(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon)
        {
            try
            {
                var blade = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Class.Kineticist.WeaponKineticBlade>(weapon.Blueprint);
                var blast = blade?.GetBlastAbility(unit.Descriptor);
                if (blast == null) return 0f;
                // ★ v0.3.19 (test6): the game activates the blade before the attack (a free action, its infusion's burn:
                // KineticBlade<Element>BurnAbility); with less burn left this round the blade cannot activate
                // (RestrictionCanUseKineticBlade) and the hit casts nothing.
                var part = unit.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
                if (part != null && !part.IsBladeActivated &&
                    (Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.CalculateAbilityBurnCost(blade.GetActivationAbility(unit.Descriptor))?.Total ?? 0) > part.LeftBurnThisRound)
                    return 0f;
                var profile = AbilityProfile.Get(blast);
                if (profile == null) return 0f;
                return EstimateAbilityDamage(blast, profile, target, weapon) * SpellResistancePass(unit, target, blast);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] kinetic blade blast {unit.CharacterName}->{target.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.9: expected effect of a coup de grace (Pathfinder rules): the attack hits automatically and is a critical
        /// hit with the wielded weapon; a target that survives must make a Fortitude save (DC 10 + damage dealt) or die.
        /// Creatures immune to critical hits and death effects (undead, constructs) only take the normal damage.
        /// Returns (damage, chance the target dies). Derived from the rules, not from a mod's component, so it works with
        /// and without Tabletop Tweaks (which replaces the vanilla implementation).
        /// </summary>
        public static bool EstimateCoupDeGrace(UnitEntityData unit, UnitEntityData target, out float damage, out float killChance)
            => EstimateCoupDeGrace(unit, target, unit?.GetThreatHandMelee()?.MaybeWeapon, out damage, out killChance);

        internal static bool EstimateCoupDeGrace(UnitEntityData unit, UnitEntityData target, ItemEntityWeapon weapon,
                                                out float damage, out float killChance)
        {
            damage = 0f;
            killChance = 0f;
            if (unit == null || weapon?.Blueprint?.IsMelee != true || target == null) return false;
            try
            {
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                float rawPerHit = 0f;
                float physicalPerHit = 0f;
                foreach (var d in stats.DamageDescription)
                {
                    float hitPart = Average(d.Dice) + d.Bonus;
                    rawPerHit += hitPart;
                    if (d.TypeDescription?.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical)
                        physicalPerHit += hitPart;
                }
                var hit = ReadHitOnTarget(unit, target, weapon, stats);
                // ★ v0.8.0 review: in this game undead and constructs take criticals and precision damage (UndeadImmunities and
                // ConstructImmunities grant neither immunity). ★ v1.0.3 review5: nor do they escape the Fortitude kill (ContextActionKill
                // asks no creature type). Crit immunity comes from the
                // read hit (AddImmunityToCriticalHits, an incorporeal target against a weapon that is not ghost touch); sneak
                // attack is precision damage and counts on a crit-immune target unless it is immune to precision too.
                bool critImmune = hit.Read ? hit.CritImmune : CritImmuneByFacts(target, weapon);
                bool precisionImmune = ImmuneToPrecision(target, weapon);
                int sneakDice = SafeStat(unit.Stats.SneakAttack);       // a helpless target is denied its Dex bonus
                float drVal = 0f;
                if (!hit.Read || !critImmune || (sneakDice > 0 && !precisionImmune))
                {
                    float probeDamage = rawPerHit * Math.Max(2, stats.CriticalMultiplier) + 3.5f * sneakDice;
                    var dr = HitChanceCalculator.CalculateDamageReduction(unit, target, weapon, probeDamage, WeaponDamageProbe(stats, weapon, unit, target));
                    if (dr != null && !dr.CanBypass && dr.DRValue > 0)
                        drVal = dr.DRValue;
                }
                ValueModel.CoupDeGraceEstimate(
                    hit.Damage, physicalPerHit, hit.PhysicalFactor, hit.Read,
                    rawPerHit, stats.CriticalMultiplier, sneakDice, drVal,
                    critImmune, precisionImmune,
                    target.HPLeft, SafeStat(target.Stats.SaveFortitude),
                    out damage, out killChance);
                return true;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] coup de grace {unit.CharacterName}->{target.CharacterName}: {ex.Message}");
                return false;
            }
        }

        private static int SafeStat(ModifiableValue value)
        {
            try { return value?.ModifiedValue ?? 0; } catch { return 0; }
        }

        #endregion

        #region Spells and abilities

        /// <summary>★ v0.3.28 test 6: execution contexts and damage estimates made so far (slow-decision diagnostics only).</summary>
        internal static int ContextsMade, DamageEstimates;

        /// <summary>For the log: the two innermost methods an exception came through.</summary>
        internal static string ThrownAt(Exception ex)
        {
            var frames = (ex?.StackTrace ?? "").Split('\n');
            string text = "";
            for (int i = 0; i < frames.Length && i < 2; i++)
            {
                string line = frames[i].Trim();
                // ★ v1.0.3 review6: a patched method's frame starts "at (wrapper dynamic-method) ": its name comes after that.
                int wrapper = line.StartsWith("at (wrapper", StringComparison.Ordinal) ? line.IndexOf(')') : -1;
                if (wrapper > 0) line = line.Substring(wrapper + 1).Trim();
                int end = line.IndexOf('(');
                if (line.Length == 0) continue;
                text += (text.Length > 0 ? " < " : "") + (end > 0 ? line.Substring(0, end) : line).Replace("at ", "").Trim();
            }
            return text.Length > 0 ? text : "unknown";
        }

        public static AbilityExecutionContext CreateContext(AbilityData ability, TargetWrapper target)
        {
            // ★ v1.0.3 review6: an ability whose owner has left the game (a potion's holder) has no parameters to read.
            if (ability?.Caster == null) return null;
            ContextsMade++;
            try
            {
                var ctx = ability.CreateExecutionContext(target, ParamsOf(ability));
                ctx.RecalculateRanks();
                DescribeAsCast(ctx, ability);
                return ctx;
            }
            catch (Exception ex)
            {
                // ★ v1.0.3 review5: once a fight and ability, with the place - a used-up potion's fact filled the log every decision.
                AbilityDiscovery.ReportOnce($"no-context|{ability.Blueprint?.AssetGuid}|{ability.SourceItem?.UniqueId}|{CombatMemory.Fight}",
                    () => $"[Math] no cast context for {ability.Name}{(ability.SourceItem != null ? " (item)" : "")}: {ex.GetType().Name} at {ThrownAt(ex)}");
                return null;
            }
        }

        public static float EvaluateDice(ContextDiceValue value, MechanicsContext ctx, int casterLevel,
                                         bool maximize = false, bool empower = false)
        {
            if (value == null) return 0f;
            if (value is ForgedDice forged) return forged.Average(ctx?.MaybeCaster);   // ★ mod compatibility
            int count = EvaluateValue(value.DiceCountValue, ctx, casterLevel);
            int bonus = EvaluateValue(value.BonusValue, ctx, 0);
            int sides = value.DiceType.Sides();
            // ★ v0.3.13: the game's metamagic rule (RuleCalculateDamage, RuleHealDamage, ContextValueHelper): Maximize
            // takes the highest roll of every die, Empower multiplies dice + bonus by 1.5.
            // ★ v0.3.18 (review): no dice (DiceType.Zero: 0 sides) adds nothing; it added count / 2.
            float dice = sides <= 0 ? 0f : maximize ? count * sides : count * (sides + 1) / 2f;
            float total = dice + bonus;
            return empower ? total * 1.5f : total;
        }

        /// <summary>
        /// ★ v0.3.13: Maximize / Empower on this cast, including the caster's automatic metamagic
        /// (AbilityData.HasMetamagic reads UnitPartSpecialMetamagic: AutoMetamagic toggles such as IsekaiMod's
        /// "Overpowered Ability - Auto Empower/Maximize", metamagic rods).
        /// </summary>
        private static void DamageMetamagic(AbilityData ability, out bool maximize, out bool empower)
        {
            maximize = empower = false;
            try
            {
                maximize = ability.HasMetamagic(Metamagic.Maximize);
                empower = ability.HasMetamagic(Metamagic.Empower);
            }
            catch { }
        }

        /// <summary>★ M4 follow-up: this cast is Bolstered (spellbook metamagic, a rod that is on, or a rod probe's copy).</summary>
        internal static bool HasBolstered(AbilityData ability)
        {
            try { return ability != null && ability.HasMetamagic(Metamagic.Bolstered); }
            catch { return false; }
        }

        /// <summary>
        /// ★ M4 follow-up: the bonus Bolstered adds to one damage action of <paramref name="ability"/>: 2 per die of the action's
        /// dice as the cast rolls them (MetamagicHelper.GetBolsteredDamageBonus on DamageInfo.Dices, a fused cast's cap included).
        /// </summary>
        internal static float BolsteredDamageBonus(AbilityData ability, ContextActionDealDamage dmg, MechanicsContext ctx, int casterLevel)
        {
            if (dmg?.Value?.DiceCountValue == null || dmg.ReadPreRolledFromSharedValue) return 0f;
            int count = FusedDiceCount(ability, EvaluateValue(dmg.Value.DiceCountValue, ctx, Math.Min(casterLevel, 10)));
            return MetamagicRodRules.BolsteredBonus(count);
        }

        /// <summary>
        /// ★ M4 follow-up: what a Bolstered cast that damages <paramref name="hit"/> deals to <paramref name="neighbour"/>, another
        /// enemy within 5 feet of it (UnitPartBolsteredAoE): the bonus of the first hit-point damage action that runs for
        /// <paramref name="hit"/>, as one packet of its damage type through <paramref name="neighbour"/>'s resistances.
        /// </summary>
        internal static float BolsteredSplashDamage(AbilityData ability, AbilityProfile profile, UnitEntityData hit, UnitEntityData neighbour)
        {
            if (ability == null || profile == null || hit == null || neighbour == null) return 0f;
            try
            {
                foreach (var action in profile.Damage)
                {
                    if (!(action is ContextActionDealDamage dmg) || !IsHitPointDamage(dmg)) continue;
                    if (profile.AppliesTo(dmg, ability, hit) == EffectApplies.No) continue;
                    var ctx = DamageContext(ability, profile, hit);
                    int cl = Math.Max(1, ParamsOf(ability)?.CasterLevel ?? 1);
                    float bonus = BolsteredDamageBonus(ability, dmg, ctx, cl);
                    return bonus > 0f ? AfterTargetReduction(neighbour, dmg, bonus, ability) : 0f;
                }
            }
            catch { }
            return 0f;
        }

        internal static int EvaluateValue(ContextValue value, MechanicsContext ctx, int fallback)
        {
            if (value == null) return 0;
            if (value.ValueType == ContextValueType.Simple) return value.Value;
            // ★ v0.3.18 (review): a shared value is 0 in a context nobody cast (it is calculated during the cast): its
            // average from the ability's own ContextCalculateSharedValue.
            if (value.ValueType == ContextValueType.Shared && ctx is Kingmaker.UnitLogic.Abilities.AbilityExecutionContext shared)
            {
                AbilityProfile.SharedValueRange(shared.Ability, ctx, value.ValueShared, out _, out int avg, out _);
                if (avg > 0) return avg;
            }
            try
            {
                if (ctx != null)
                {
                    int v = value.Calculate(ctx);
                    if (v > 0) return v;
                }
            }
            catch { }
            return fallback;
        }

        public static float EstimateAbilityDamage(AbilityData ability, AbilityProfile profile, UnitEntityData target) =>
            EstimateAbilityDamage(ability, profile, target, null);

        /// <param name="bladeWeapon">★ v0.3.19 (test5): the kinetic blade whose hit casts this blast (its attack roll is the
        /// blade's: the blast's weapon damage modifiers are the blade's).</param>
        public static float EstimateAbilityDamage(AbilityData ability, AbilityProfile profile, UnitEntityData target, ItemEntityWeapon bladeWeapon)
        {
            // ★ v0.3.70 features review: the same pair asked again in this frame (CombatMath.EstimateMemo.cs).
            int aimFlag = AbilityProfile.DamageAimFlag(profile, target);
            bool memo = aimFlag >= 0 && ability != null && target != null && EstimateMemoUsable();
            var key = memo ? new EstimateKey(ability, profile, target, bladeWeapon, aimFlag) : default;
            if (memo && DamageMemo.TryGetValue(key, out float known)) { DamageMemoHits++; return known; }
            long heap = HeapMark();
            try
            {
                float raw = EstimateAbilityDamageRaw(ability, profile, target, bladeWeapon);
                // ★ v0.3.20 (0.3.19 feedback): a kinetic blast's estimate times what its hits really dealt so far.
                // ★ v0.3.28 test 6: and its critical hits (AbilityDamageScale). A blade's blast rides the blade's own attack,
                // whose criticals the weapon routine counts.
                float value = raw > 0f ? raw * AbilityDamageScale(ability, profile, target, bladeWeapon == null) : raw;
                if (memo) Remember(DamageMemo, key, value);
                return value;
            }
            finally { HeapSince(heap, ref EstimateBytes); }
        }

        // ★ v0.3.28 test 12: where an ability's heap growth comes from (slow-decision diagnostics only). Test 11 still showed
        // +4-7 MB per Orvath decision after the damage contexts were shared (one context per blast instead of five), so the
        // contexts were not the main source. Measured only while a decision is timed; nested calls are counted once.
        internal static bool MeasureHeap;
        internal static long EstimateBytes, ChanceBytes;
        private static int s_HeapDepth;

        private static long HeapMark()
        {
            if (!MeasureHeap || s_HeapDepth++ > 0) return -1;
            return GC.GetTotalMemory(false);
        }

        private static void HeapSince(long mark, ref long total)
        {
            if (!MeasureHeap) { s_HeapDepth = 0; return; }
            if (--s_HeapDepth < 0) s_HeapDepth = 0;
            if (mark < 0) return;
            long grown = GC.GetTotalMemory(false) - mark;   // negative when a collection ran meanwhile
            if (grown > 0) total += grown;
        }

        /// <summary>
        /// ★ v0.3.28 test 6: what multiplies an ability's raw damage estimate: the share of a kinetic blast's estimate its
        /// hits really dealt (DamageObserver.BlastFactor, measured on hits that were not criticals) and, for an attack roll,
        /// its critical hits (AbilityCritFactor). One place, so the infusion planner's before and after agree.
        /// </summary>
        internal static float AbilityDamageScale(AbilityData ability, AbilityProfile profile, UnitEntityData target, bool criticals = true) =>
            DamageObserver.BlastFactor(ability?.Caster?.Unit, ability?.Blueprint) *
            (criticals ? AbilityCritFactor(ability, profile, target) : 1f);

        private struct CritKey : IEquatable<CritKey>
        {
            public AbilityData Ability;
            public UnitEntityData Target;
            public bool Equals(CritKey o) => ReferenceEquals(Ability, o.Ability) && ReferenceEquals(Target, o.Target);
            public override bool Equals(object o) => o is CritKey k && Equals(k);
            public override int GetHashCode() => ((Ability?.GetHashCode() ?? 0) * 397) ^ (Target?.GetHashCode() ?? 0);
        }

        private static readonly Dictionary<CritKey, float> CritFactors = new Dictionary<CritKey, float>();
        private static int s_CritFrame = -1;

        /// <summary>★ v0.3.28 test 6: an attack-roll ability's threat chance (0 against an immune target) and multiplier.</summary>
        internal static bool CritParts(UnitEntityData caster, AbilityData ability, UnitEntityData target, out float threat, out int multiplier)
        {
            threat = 0f;
            multiplier = 1;
            if (!DeliveryWeapon(caster, ability, out var weapon, out _, out _)) return false;
            CriticalOf(caster, weapon, out int range, out int weaponMultiplier);
            ability.IsMagusSpell(out bool magus, out bool eldritchArcher);
            multiplier = magus || eldritchArcher || TacticalEngine.NativeRangedStrike(caster, ability) ? 2 : weaponMultiplier;
            threat = Mathf.Clamp01(range / 20f);
            if (threat > 0f && CritImmune(caster, target, weapon)) threat = 0f;
            return true;
        }

        /// <summary>
        /// ★ v0.3.28 test 6: what critical hits add to a landed hit of an ability that rolls to hit (ValueModel.CritFactor).
        /// The game multiplies the damage of a confirmed critical by the attack roll's weapon multiplier - a kinetic archer's
        /// bow (x3 for a longbow), a ray's x2 - or x2 for a magus or eldritch archer spell
        /// (ContextActionDealDamage.GetDamageInfo, unless the action ignores criticals). The threat range is the delivery
        /// weapon's (RuleCalculateWeaponStats: keen, Improved Critical), a target immune to criticals takes none
        /// (RuleCalculateDamage.CritImmunity unless the attacker ignores it), and the hit chance is the spell attack roll's.
        /// Once a frame per ability and target. 1 for anything without an attack roll.
        /// </summary>
        internal static float AbilityCritFactor(AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            if (s_MagusRoll?.Matches(ability, target) == true) return s_MagusRoll.CriticalFactor;
            if (ability == null || profile == null || target == null || !profile.NeedsAttackRoll) return 1f;
            var caster = ability.Caster?.Unit;
            if (caster == null) return 1f;
            if (Time.frameCount != s_CritFrame) { CritFactors.Clear(); s_CritFrame = Time.frameCount; }
            var key = new CritKey { Ability = ability, Target = target };
            if (CritFactors.TryGetValue(key, out float cached)) return cached;
            float factor = 1f;
            try
            {
                bool any = false;
                foreach (var action in profile.Damage)
                    if (action is ContextActionDealDamage dmg && !dmg.IgnoreCritical) { any = true; break; }
                if (any && CritParts(caster, ability, target, out float threat, out int multiplier))
                    factor = ValueModel.CritFactor(threat, SpellAttackHitChance(caster, target, ability), multiplier);
                factor = FortifiedCritFactor(factor, target);   // ★ sneak attack (slice D1)
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] critical hits of {ability.Name}: {ex.Message}");
                factor = 1f;
            }
            CritFactors[key] = factor;
            return factor;
        }

        /// <summary>★ v0.3.28 (codex review): a ricochet's native layer selects its own damage actions. Reuse the same
        /// per-action half, modifiers, mitigation and learned share; halving a finished primary estimate is not equivalent.</summary>
        internal static float EstimateAbilityDamageAtDeliveryLayer(AbilityData ability, AbilityProfile profile,
                                                                   UnitEntityData target, int layer)
        {
            float raw = EstimateAbilityDamageRaw(ability, profile, target, null,
                action => profile.AppliesAtDeliveryLayer(action, ability, target, layer), oneProjectile: true);
            // ★ v0.3.28 test 6: a jump reuses the first attack roll (RuleAttackRoll.CopyWithNewTarget), its critical too.
            return raw > 0f ? raw * AbilityDamageScale(ability, profile, target) : raw;
        }

        /// <summary>★ v0.3.20: the estimate before the learned share of a blast (DamageObserver checks against it).</summary>
        internal static float EstimateAbilityDamageRaw(AbilityData ability, AbilityProfile profile, UnitEntityData target, ItemEntityWeapon bladeWeapon,
            Func<GameAction, EffectApplies> branch = null, bool? ignorePhysicalReduction = null, float extraWeaponDamage = 0f,
            bool oneProjectile = false, FusionDamageRead fusionRead = null)
        {
            if (profile.Damage.Count == 0) { if (fusionRead != null) fusionRead.Known = false; return 0f; }
            DamageEstimates++;
            EffectApplies Applies(GameAction action) => branch?.Invoke(action) ?? profile.AppliesTo(action, ability, target);
            if (target != null && profile.Damage.All(d => Applies(d) == EffectApplies.No))
            { if (fusionRead != null) fusionRead.Known = false; return 0f; }
            var ctx = DamageContext(ability, profile, target);
            int cl = Math.Max(1, ParamsOf(ability)?.CasterLevel ?? 1);
            DamageMetamagic(ability, out bool maximize, out bool empower);
            bool bolstered = HasBolstered(ability);
            var parts = new List<KeyValuePair<GameAction, float>>();
            bool physicalBypass = ignorePhysicalReduction ??
                (profile.Damage.OfType<ContextActionDealDamage>().Any(d => d.DamageType?.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical) &&
                 IgnoresPhysicalReduction(ability.Caster?.Unit, target));
            // ★ v0.3.20 (playtest 1): a swarm takes half again from area damage (SwarmAoeVulnerability).
            float swarmArea = SwarmAreaFactor(ability, target, false);
            float fusionFail = profile.Fusion != null && target != null && profile.Save != SavingThrowType.Unknown
                ? SaveFailChance(ability, profile.Save, target) : 1f;
            bool fusionEvasion = false, fusionImproved = false;
            int deliveries = oneProjectile ? 1 : ProjectileDeliveries(profile, ctx);
            if (profile.Fusion != null && target != null && profile.Damage.OfType<ContextActionDealDamage>().Any(d => d.HalfIfSaved))
                EvasionOf(target, profile.Save, out fusionEvasion, out fusionImproved);
            foreach (var action in profile.Damage)
            {
                // ★ v0.3.1: only the branch that runs for this target (Inflict Wounds heals undead, Cure harms them).
                var applies = target != null ? Applies(action) : EffectApplies.Unconditional;
                if (applies == EffectApplies.No) continue;
                // ★ Fusion coverage C5: ability damage and negative levels join the shared-save outcomes as their HP equivalent
                // (DrainEquivalent, the same rule the ordinary estimate uses); a provider or an unread branch stays unknown.
                // ★ Fusion coverage C8: a kill joins them as the target's HP on its outcome (only a pooled kill is admitted to the joint
                // value: TacticalEngine.FusionOutcomeModel).
                if (fusionRead != null && (applies == EffectApplies.Unknown ||
                                           !(action is ContextActionDealDamage || action is ContextActionKill))) fusionRead.Known = false;
                switch (action)
                {
                    // ★ v0.3.28 test 13: ability damage and negative levels are worth what they take of the target's two other
                    // life bars (CombatMath.Drain.cs), not hit-point damage of their dice through its resistances.
                    case ContextActionDealDamage drain when KindOf(drain) != DealKind.HitPoints:
                    {
                        float amount = KindOf(drain) == DealKind.EnergyDrain
                            ? EvaluateDice(drain.Value, ctx, Math.Min(cl, 10), maximize, empower)
                            : EvaluateDamageDice(ability, drain.Value, ctx, Math.Min(cl, 10), maximize, empower);
                        parts.Add(new KeyValuePair<GameAction, float>(drain,
                            (target != null ? DrainEquivalent(drain, KindOf(drain), amount, target) : amount) *
                            FusionDamageFactor(profile, drain, fusionFail, fusionEvasion, fusionImproved) *
                            NestedSaveFactor(ability, profile, drain, target)));
                        break;
                    }
                    case ContextActionDealDamage dmg:
                        float avg;
                        // ★ v0.3.18 (review): damage rolled earlier into a shared value (ContextActionDealDamage
                        // ReadPreRolledFromSharedValue) is that value's average, not the action's own (unused) dice.
                        if (dmg.ReadPreRolledFromSharedValue && ctx is Kingmaker.UnitLogic.Abilities.AbilityExecutionContext rolled)
                        {
                            AbilityProfile.SharedValueRange(rolled.Ability, ctx, dmg.PreRolledSharedValue, out _, out int pre, out _);
                            avg = pre;
                        }
                        else avg = EvaluateDamageDice(ability, dmg.Value, ctx, Math.Min(cl, 10), maximize, empower);
                        // ★ M4 follow-up: Bolstered adds 2 per die to the damage's bonus (ContextActionDealDamage.GetDamageRule:
                        // MetamagicHelper.GetBolsteredDamageBonus), which Empower multiplies with the rest.
                        if (bolstered) avg += BolsteredDamageBonus(ability, dmg, ctx, cl) * (empower ? 1.5f : 1f);
                        avg += KineticDamageBonus(ability, dmg, profile.NeedsAttackRoll || bladeWeapon != null, bladeWeapon);
                        // ★ v0.3.30 competence3: what the game adds at the roll (Throw Anything's cast-time buff, Point-Blank Shot).
                        avg += CastDamageBonus(ability, target);
                        // ★ v1.0.3 (review6 playtest): and what the caster's own feats, items and buffs add (Signature Ability's +4,
                        // the draconic bloodline, Intense Spells), by the game's damage rule (CombatMath.SpellBonus.cs).
                        avg = WithSpellBonuses(avg, ability, ctx, dmg, target, Math.Min(cl, 10), maximize, empower, profile.IsAoE, deliveries);
                        // ★ v0.3.28 test 6: an attack mode's weapon damage (Deadly Aim) on a kinetic archer's blast - the game
                        // adds the bow's damage modifiers to each of its damage actions (ContextActionDealDamage.GetDamageInfo).
                        if (extraWeaponDamage != 0f) avg += extraWeaponDamage;
                        if (dmg.Half) avg *= 0.5f;
                        // ★ v1.0.3 review6: ignoring damage reduction does not make an incorporeal target take it (PacketFactor).
                        parts.Add(new KeyValuePair<GameAction, float>(dmg,
                            (physicalBypass && dmg.DamageType?.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical
                                ? avg * PacketFactor(ability, dmg, target) : AfterTargetReduction(target, dmg, avg, ability)) * swarmArea *
                            FusionDamageFactor(profile, dmg, fusionFail, fusionEvasion, fusionImproved) *
                            NestedSaveFactor(ability, profile, dmg, target)));
                        break;
                    // A kill is valued apart (KillApplies): it lands on a failed save, not half on a passed one.
                    // ★ Fusion coverage C8: in a fused cast's outcome read it is the HP it takes, on its own outcome.
                    case ContextActionKill kill when fusionRead != null && target != null:
                        parts.Add(new KeyValuePair<GameAction, float>(kill, Math.Max(1, target.HPLeft) *
                            FusionDamageFactor(profile, kill, fusionFail, fusionEvasion, fusionImproved) *
                            NestedSaveFactor(ability, profile, kill, target)));
                        break;
                    case ContextActionKill _:
                        break;
                    case IDealDamageProvider provider:
                        if (target != null) parts.Add(new KeyValuePair<GameAction, float>(action, PreviewDamage(ability, ctx, provider, target) *
                            FusionDamageFactor(profile, action, fusionFail, fusionEvasion, fusionImproved) *
                            NestedSaveFactor(ability, profile, action, target)));
                        break;
                }
            }
            for (int i = 0; i < parts.Count; i++)
            {
                float share = profile.RandomShare(parts[i].Key);
                if (share < 1f) parts[i] = new KeyValuePair<GameAction, float>(parts[i].Key, parts[i].Value * share);
            }
            RememberFusionDamageChance(ability, target, profile, parts, fusionFail, fusionEvasion, fusionImproved);
            // Mitigation and per-roll bonuses above apply to every delivery separately, before their sum.
            ReadFusionDamageOutcomes(profile, parts, fusionFail, fusionEvasion, fusionImproved, deliveries, fusionRead,
                target != null ? Math.Max(1, target.HPLeft) : 0f);
            return SumAlternatives(profile, parts) * deliveries;
        }

        // ★ v0.3.28 test 11: one execution context per ability and frame for damage whose numbers the target cannot change.
        // Each damage estimate made a context of its own (a blast appraised on five enemies made five), and Orvath's
        // decisions grew the heap by 4-6 MB (test 10: Fire Blast +232 KB, 5 contexts) - the garbage collections behind
        // the 0.7-1 s decisions. Only the dice and shared values read it here, so sharing it is exact when nothing they
        // read depends on the target (ContextIsTargetFree); otherwise every estimate still makes its own.
        // ★ v0.6.0 review4: keyed by SameCast (a shared context carries the fusion's school, descriptor and parameters).
        private static readonly Dictionary<AbilityData, MechanicsContext> DamageContexts =
            new Dictionary<AbilityData, MechanicsContext>(SameCast.Instance);
        private static int s_DamageContextFrame = -1;
        private static readonly Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, bool> TargetFreeDamage =
            new Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, bool>();
        private static readonly System.Reflection.FieldInfo RankBaseType =
            HarmonyLib.AccessTools.Field(typeof(Kingmaker.UnitLogic.Mechanics.Components.ContextRankConfig), "m_BaseValueType");

        /// <summary>★ mod compatibility: what is remembered of an ability whose mod lets the player edit it.</summary>
        internal static void ForgetAbility(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility blueprint)
        {
            TargetFreeDamage.Remove(blueprint);
            DeathScans.Remove(blueprint);
        }

        private static MechanicsContext DamageContext(AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            if (target == null) return CreateContext(ability, null);
            if (!ContextIsTargetFree(ability.Blueprint, profile)) return CreateContext(ability, new TargetWrapper(target));
            int frame = Time.frameCount;
            if (frame != s_DamageContextFrame) { DamageContexts.Clear(); s_DamageContextFrame = frame; }
            if (!DamageContexts.TryGetValue(ability, out var ctx))
            {
                ctx = CreateContext(ability, new TargetWrapper(target));
                if (DamageContexts.Count > 256) DamageContexts.Clear();
                DamageContexts[ability] = ctx;
            }
            return ctx;
        }

        // ★ v0.6.0 review4: keyed by SameCast - spell resistance and immunity read the context's school and descriptor,
        // which come from the fusion.
        private static readonly Dictionary<AbilityData, Kingmaker.UnitLogic.Abilities.AbilityExecutionContext> SrContexts =
            new Dictionary<AbilityData, Kingmaker.UnitLogic.Abilities.AbilityExecutionContext>(SameCast.Instance);
        private static int s_SrContextFrame = -1;

        internal static Kingmaker.UnitLogic.Abilities.AbilityExecutionContext SrContext(AbilityData ability)
        {
            if (ability == null) return null;
            int frame = Time.frameCount;
            if (frame != s_SrContextFrame) { SrContexts.Clear(); s_SrContextFrame = frame; }
            if (!SrContexts.TryGetValue(ability, out var ctx))
            {
                ctx = CreateContext(ability, new TargetWrapper(UnityEngine.Vector3.zero));
                if (SrContexts.Count > 256) SrContexts.Clear();
                SrContexts[ability] = ctx;
            }
            return ctx;
        }

        /// <summary>
        /// ★ v0.3.28 test 11: the damage numbers of <paramref name="blueprint"/> read nothing of the target: no damage the
        /// game previews per target (an IDealDamageProvider other than ContextActionDealDamage), no rank config on a
        /// target's buff (ContextRankBaseValueType.TargetBuffRank), and no damage or shared-value dice reading a target
        /// property or buff rank (ContextValueType.Target*).
        /// </summary>
        internal static bool ContextIsTargetFree(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility blueprint, AbilityProfile profile)
        {
            if (blueprint == null || profile == null) return false;
            bool fusion = profile.Fusion != null;
            if (fusion && profile.FusionTargetFreeContext.HasValue) return profile.FusionTargetFreeContext.Value;
            if (!fusion && TargetFreeDamage.TryGetValue(blueprint, out bool cached)) return cached;
            bool free;
            free = RankBaseType != null;
            try
            {
                foreach (var action in profile.Damage)
                {
                    if (action is ContextActionDealDamage dmg) { free &= DiceTargetFree(dmg.Value); continue; }
                    if (!(action is ContextActionKill)) free = false;
                }
                foreach (var config in blueprint.GetComponents<Kingmaker.UnitLogic.Mechanics.Components.ContextRankConfig>())
                    if (RankBaseType?.GetValue(config) is Kingmaker.UnitLogic.Mechanics.Components.ContextRankBaseValueType type &&
                        type == Kingmaker.UnitLogic.Mechanics.Components.ContextRankBaseValueType.TargetBuffRank) free = false;
                foreach (var shared in blueprint.GetComponents<Kingmaker.UnitLogic.Mechanics.Components.ContextCalculateSharedValue>())
                    free &= DiceTargetFree(shared.Value);
            }
            catch { free = false; }
            if (fusion) profile.FusionTargetFreeContext = free;
            else TargetFreeDamage[blueprint] = free;
            return free;
        }

        private static bool DiceTargetFree(ContextDiceValue dice) =>
            dice == null || ValueTargetFree(dice.DiceCountValue) && ValueTargetFree(dice.BonusValue);

        private static bool ValueTargetFree(ContextValue value) =>
            value == null || value.ValueType != ContextValueType.TargetProperty && value.ValueType != ContextValueType.TargetCustomProperty &&
                             value.ValueType != ContextValueType.TargetNamedProperty && value.ValueType != ContextValueType.TargetBuffRank;

        internal static bool IgnoresPhysicalReduction(UnitEntityData caster, UnitEntityData target,
            ICollection<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> excludedSources = null)
        {
            if (caster == null || target == null) return false;
            if (excludedSources == null)
                return FrameCached($"physical-bypass|{caster.UniqueId}|{target.UniqueId}", () => ReadPhysicalBypass(caster, target, null) ? 1 : 0) != 0;
            return ReadPhysicalBypass(caster, target, excludedSources);
        }

        private static bool ReadPhysicalBypass(UnitEntityData caster, UnitEntityData target,
            ICollection<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> excludedSources)
        {
            foreach (var fact in caster.Facts.List)
            {
                if (fact?.Blueprint == null || !fact.Active || fact is Kingmaker.UnitLogic.Buffs.Buff actualBuff && !actualBuff.IsTurnedOn ||
                    fact.Blueprint is Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff &&
                    excludedSources?.Contains(buff) == true) continue;
                foreach (var component in fact.Blueprint.GetComponents<Kingmaker.Designers.Mechanics.Facts.IgnoreDamageReductionOnTarget>())
                    if (component.GetType() == typeof(Kingmaker.Designers.Mechanics.Facts.IgnoreDamageReductionOnTarget) &&
                        (!component.CheckTargetAlignment || Kingmaker.Enums.AlignmentExtension.HasComponent(
                        target.Descriptor.Alignment.ValueRaw, component.Alignment))) return true;
            }
            return false;
        }

        /// <summary>
        /// ★ v0.3.14 (test5): effects in opposite branches of one condition are alternatives: count the larger, not both
        /// (AbilityProfile.Exclusive).
        /// </summary>
        private static float SumAlternatives(AbilityProfile profile, List<KeyValuePair<GameAction, float>> parts)
        {
            float total = 0f;
            var taken = new List<GameAction>();
            foreach (var part in parts.OrderByDescending(p => p.Value))
            {
                if (taken.Any(t => profile.Exclusive(t, part.Key))) continue;
                taken.Add(part.Key);
                total += part.Value;
            }
            return total;
        }

        /// <summary>
        /// ★ v0.3.19 (test5): what the game adds to a kinetic blast's damage that its dice do not show. Kinetic blasts were
        /// valued below a plain weapon attack ("kinetic shooter just does standard attack instead of a blast"):
        /// <list type="bullet">
        /// <item>Elemental Overflow (AddKineticistElementalOverflow, on RuleDealDamage of the kineticist's own blasts,
        /// UnitPartKineticist.Blasts): min(Bonus, class level / 3), limited by the burn accepted unless IgnoreBurn, times
        /// 2 (3 for a fire blast with Fire's Fury, +2 with Elemental Engine at full burn). Read from the component's own
        /// fields: the game adds it inside a damage rule the estimate does not run.</item>
        /// <item>The weapon's damage modifiers (ContextActionDealDamage.GetDamageInfo): a kinetic archer's blast shot
        /// through the bow adds the bow's (RuleCalculateWeaponStats.DamageModifiers) and its enhancement; a blast with
        /// UseWeaponDamageModifiers cast by a kinetic blade's hit adds the blade's. Only with an attack roll, as in the
        /// game (the modifiers come from the roll's weapon stats).</item>
        /// </list>
        /// 0 for everything that is not a kineticist's.
        /// </summary>
        private static float KineticDamageBonus(AbilityData ability, ContextActionDealDamage dmg, bool attackRoll, ItemEntityWeapon bladeWeapon)
        {
            var caster = ability?.Caster?.Unit;
            var part = caster?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (part == null) return 0f;
            float bonus = 0f;
            try
            {
                bool archer = Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.IsArcherBlast(ability);
                var weapon = archer ? caster.Body?.PrimaryHand?.MaybeWeapon : bladeWeapon;
                if (attackRoll && weapon != null && (archer || dmg.UseWeaponDamageModifiers))
                    bonus += FrameCached($"wpn|{caster.UniqueId}|{weapon.UniqueId}|{archer}", () =>
                    {
                        var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(caster, weapon));
                        return stats.DamageModifiers.TotalValue + (archer ? stats.Enhancement.TotalValue : 0);
                    });

                bonus += ElementalOverflowDamage(caster, ability.Blueprint);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] kinetic damage bonus of {ability.Name}: {ex.Message}");
            }
            return bonus;
        }

        private static readonly Dictionary<string, KeyValuePair<int, int>> FrameValues = new Dictionary<string, KeyValuePair<int, int>>();

        /// <summary>★ v0.3.19 (test5): a value read once per frame (a decision asks for every ability and enemy).</summary>
        private static int FrameCached(string key, Func<int> read)
        {
            int frame = Time.frameCount;
            if (FrameValues.TryGetValue(key, out var cached) && cached.Key == frame) return cached.Value;
            if (FrameValues.Count > 256) FrameValues.Clear();
            int value = read();
            FrameValues[key] = new KeyValuePair<int, int>(frame, value);
            return value;
        }

        private static System.Reflection.MethodInfo _willGatherPower;
        private static bool _willGatherPowerSought;

        /// <summary>
        /// ★ v0.3.19 (test5): how many times the game gathers power before <paramref name="ability"/> - the Gather Power
        /// it puts in front of the blast (KineticistController.TryRunGatherPowerAction: ExecuteBefore) when the gather
        /// mode is set and the blast costs burn the gathered power would lower. The game's own rule
        /// (KineticistController.WillGatherPower, private: called by reflection); in turn-based combat each gather
        /// takes the Move action, then the Standard (TurnController.CalculateKineticistPrediction). 0 when it cannot say.
        /// </summary>
        public static int GatherPowerCount(UnitEntityData unit, AbilityData ability)
        {
            var part = unit?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            if (part == null || ability == null || part.GatherPowerAbility == null) return 0;
            try
            {
                if (!_willGatherPowerSought)
                {
                    _willGatherPowerSought = true;
                    _willGatherPower = HarmonyLib.AccessTools.Method(typeof(Kingmaker.UnitLogic.Class.Kineticist.KineticistController), "WillGatherPower",
                        new[] { typeof(Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist), typeof(AbilityData),
                                typeof(int).MakeByRefType(), typeof(int).MakeByRefType() });
                    if (_willGatherPower == null) Main.Log("[Math] KineticistController.WillGatherPower not found: Gather Power not foreseen");
                }
                if (_willGatherPower == null) return 0;
                var args = new object[] { part, ability, 0, 0 };
                return (bool)_willGatherPower.Invoke(null, args) ? (int)args[3] : 0;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] gather power of {ability.Name}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>★ v0.3.19 (test5): Elemental Overflow's damage on one damage roll of <paramref name="ability"/> (see
        /// KineticDamageBonus); 0 when it is not one of the caster's own blasts.</summary>
        /// <param name="extraBurn">★ v0.3.19 (test6): with this much more burn accepted (what accepting it would add).</param>
        public static int ElementalOverflowDamage(UnitEntityData caster, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility ability,
                                                  int extraBurn = 0)
        {
            var part = caster?.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>();
            var blast = ability?.Parent ?? ability;
            if (part?.Blasts == null || blast == null || !part.Blasts.Contains(blast)) return 0;
            return FrameCached($"ovf|{caster.UniqueId}|{blast.AssetGuid}|{extraBurn}", () => OverflowNow(caster, part, blast, extraBurn));
        }

        /// <summary>
        /// ★ v0.3.28 test 10: the damage one Overflow rank adds to a hit of <paramref name="blast"/> (AddKineticistElementalOverflow:
        /// 2, 3 for a fire blast with Fire's Fury, +2 more with Elemental Engine at the burn limit). Shared by the Overflow
        /// reader and Soul Power's rank gain.
        /// </summary>
        internal static int OverflowDamagePerRank(UnitEntityData caster, Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist part,
                                                  Kingmaker.UnitLogic.Class.Kineticist.AddKineticistElementalOverflow overflow,
                                                  Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility blast, int accepted)
        {
            int per = blast != null && (blast.SpellDescriptor & Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.Fire) != 0 &&
                      overflow.FiresFury != null && caster.Descriptor.HasFact(overflow.FiresFury) ? 3 : 2;
            if (overflow.ElementalEngine && part.MaxBurn == accepted) per += 2;
            return per;
        }

        private static int OverflowNow(UnitEntityData caster, Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist part,
                                       Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility blast, int extraBurn)
        {
            int accepted = Math.Min(part.MaxBurn, part.AcceptedBurn + Math.Max(0, extraBurn));
            int bonus = 0;
            foreach (var fact in caster.Facts.List)
            {
                if (fact?.Blueprint?.ComponentsArray == null || !fact.Active) continue;
                foreach (var component in fact.Blueprint.ComponentsArray)
                {
                    if (!(component is Kingmaker.UnitLogic.Class.Kineticist.AddKineticistElementalOverflow overflow)) continue;
                    int ranks = Math.Min(overflow.Bonus?.Calculate(fact.MaybeContext) ?? 0, part.ClassLevel / 3);
                    if (!overflow.IgnoreBurn) ranks = Math.Min(ranks, accepted);
                    bonus += Math.Max(0, ranks) * OverflowDamagePerRank(caster, part, overflow, blast, accepted);
                }
            }
            return bonus;
        }

        /// <summary>
        /// ★ v0.3.14: the damage left after the target's energy resistance, damage reduction and immunities, by the game's
        /// own estimate (UnitPartDamageReduction.EstimateDamage / IsImmune, with its bypass rules). Spell damage ignored
        /// them: Orvath's Fire Blast was valued at 25 against a Dretch (demons resist fire 10) for five rounds running.
        /// Weapon attacks already use the DR helper (HitChanceCalculator.CalculateDamageReduction).
        /// </summary>
        internal static float AfterTargetReduction(UnitEntityData target, ContextActionDealDamage dmg, float value,
            AbilityData sourceAbility = null, bool infusion = false)
        {
            if (target == null || value <= 0f || dmg?.DamageType == null) return value;
            if (sourceAbility != null) dmg = AsDealt(sourceAbility, dmg);   // ★ v1.0.4: with the element the caster gives its spells
            var seen = DamageObserver.Lookup(target, DamageObserver.KeyOf(dmg.DamageType));
            // ★ v1.0.3 review6: the share the target's facts take of it (incorporeal, vulnerable): an observed hit has it already.
            if (seen == null)
            {
                float share = PacketFactor(sourceAbility, dmg, target);
                if (share <= 0f) return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, 0f, null, "damage rule", 0f);
                value *= share;
            }
            float observed = seen?.Apply(value) ?? value;
            // A successful observed hit can prove a caster-specific bypass of visible resistance/immunity.
            // Preserve that evidence; only a fully absorbed packet leaves its reduction as a lower bound.
            if (seen != null && !seen.ReductionCapped)
                return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, observed, seen, "observed", null);
            if (seen?.Immune == true)
                return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, 0f, seen, "observed immunity", null);
            try
            {
                var type = dmg.DamageType;
                // ★ v0.3.14 (test5): what this target actually took from this damage type earlier in the fight (immune,
                // resistance, vulnerability), whatever the reason - a component the model does not know, another mod.
                // Test[3]: observed Reduction is capped by the rolled packet (6 absorbed by Fire Resistance 10).
                // It cannot replace a stronger known native defence. Preserve its multiplier/custom reduction,
                // then also bound by native current resistance; do not subtract the two reductions in sequence.
                bool energy = type.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy;
                // ★ test5: the game has two energy-immunity components; only AddEnergyImmunity registers with
                // UnitPartDamageReduction. AddEnergyDamageImmunity is read the way the game's own character sheet reads it
                // (UnitDescriptionHelper.VisitComponents). Orvath cast Fire Blast on Quasits 31 times.
                if (energy && HasEnergyDamageImmunity(target, type.Energy))
                    return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, 0f, seen, "native component immunity", 0f);
                var part = target.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>();
                if (part == null)
                {
                    // Released v0.3.22 logs: TTT's DR rework registers a replacement part, leaving this one absent.
                    // Query that installed provider's own preview only; retain the same observed/native bound.
                    if (ModdedDamageReduction.TryEstimate(target, type, value * (seen?.Factor ?? 1f),
                        out float modded, out bool immune))
                        return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, Math.Min(observed, modded),
                            seen, immune ? "TTT immunity" : "TTT estimate", modded);
                    return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, observed, seen, "no reduction part", null);
                }
                if (energy && part.IsImmune(type.Energy))
                    return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, 0f, seen, "native part immunity", 0f);
                _ = part.AllSources.Count();                       // initialises the part's resistance chunks
                var damage = PreparedPacket(sourceAbility?.Caster?.Unit, target, null, type, new DiceFormula(0, DiceType.Zero));
                float native = part.EstimateDamage(value * (seen?.Factor ?? 1f), damage, null);
                return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, Math.Min(observed, native), seen, "native estimate", native);
            }
            catch (Exception ex)
            {
                AbilityDiscovery.ReportOnce($"reduction-read|{target.UniqueId}|{dmg.DamageType.Type}|{ex.GetType().Name}",
                    $"[Math] {target.CharacterName}: native damage-reduction estimate unavailable ({ex.GetType().Name}: {ex.Message}); " +
                    "using existing observed/raw fallback");
                return TraceEnergyRead(target, dmg, sourceAbility, infusion, value, observed, seen, "native exception", null);
            }
        }

        // Test[5]: bounded evidence for optimistic energy forecasts. Keys retain IDs only, not actors/contexts/rules.
        // No new defence query is made; log the inputs and whichever return route the existing calculation used.
        private readonly struct EnergyReadKey : IEquatable<EnergyReadKey>
        {
            private readonly string caster, target, route;
            private readonly BlueprintGuid ability;
            private readonly Kingmaker.Enums.Damage.DamageEnergyType energy;
            private readonly bool infusion;

            internal EnergyReadKey(string caster, string target, BlueprintGuid ability,
                Kingmaker.Enums.Damage.DamageEnergyType energy, string route, bool infusion)
            {
                this.caster = caster; this.target = target; this.ability = ability;
                this.energy = energy; this.route = route; this.infusion = infusion;
            }

            public bool Equals(EnergyReadKey other) => caster == other.caster && target == other.target &&
                ability.Equals(other.ability) && energy == other.energy && route == other.route && infusion == other.infusion;
            public override bool Equals(object other) => other is EnergyReadKey key && Equals(key);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = caster?.GetHashCode() ?? 0;
                    hash = hash * 397 ^ (target?.GetHashCode() ?? 0);
                    hash = hash * 397 ^ ability.GetHashCode();
                    hash = hash * 397 ^ (int)energy;
                    hash = hash * 397 ^ route.GetHashCode();
                    return hash * 397 ^ infusion.GetHashCode();
                }
            }
        }

        private const int MaxEnergyReadTraces = 24;
        // ★ v0.3.28 test 11: rows once a session per creature kind (and the same numbers), counted per fight. Keyed by the
        // target unit and cleared every fight, the same read came back with every new fight's creatures (test 10: 159 rows,
        // 36 KB; Orvath's Fan of Flames on a Vermlek six times).
        private static readonly HashSet<EnergyReadKey> EnergyReadsTraced = new HashSet<EnergyReadKey>();
        private static int EnergyRowsThisFight;
        internal static void ClearEnergyReadTrace()
        {
            EnergyRowsThisFight = 0;
            if (EnergyReadsTraced.Count > 4096) EnergyReadsTraced.Clear();
        }

        private static bool s_EnergyNoteShown;
        private static float TraceEnergyRead(UnitEntityData target, ContextActionDealDamage dmg, AbilityData ability,
            bool infusion, float raw, float remaining, DamageObserver.Seen seen, string route, float? native)
        {
            if (ability?.Blueprint == null || dmg.DamageType.Type != Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy ||
                EnergyRowsThisFight >= MaxEnergyReadTraces) return remaining;
            // ★ v0.3.25 (log review): only reads that change the estimate - a resistance, an immunity, observed damage. 117 of
            // 144 rows of a six-fight log said raw = remaining (no resistance) and filled the 24-row cap every fight.
            if (seen == null && Math.Abs(raw - remaining) < 0.01f && route.IndexOf("exception", StringComparison.Ordinal) < 0) return remaining;
            try
            {
                var caster = ability.Caster?.Unit;
                var key = new EnergyReadKey(caster?.UniqueId, $"{target.Blueprint?.AssetGuid}|{raw:F0}|{remaining:F0}",
                    ability.Blueprint.AssetGuid, dmg.DamageType.Energy, route, infusion);
                if (!EnergyReadsTraced.Add(key)) return remaining;
                EnergyRowsThisFight++;
                Main.Log($"[Math] energy estimate {caster?.CharacterName}'s {ability.Name} " +
                        $"{(infusion ? "infusion" : "direct")} -> {target.CharacterName}: {dmg.DamageType.Energy}, raw={raw:F2}, " +
                        $"route={route}, native remaining={(native.HasValue ? native.Value.ToString("F2") : "not queried")}, " +
                        $"observed={(seen == null ? "none" : $"factor {seen.Factor:F2}, flat {seen.Flat}, immune {seen.Immune}, capped {seen.ReductionCapped}")}, " +
                        $"remaining={remaining:F2}" +
                        // ★ v0.3.70 features review (log size): the rule, once a session (it closed all 288 such rows).
                        (s_EnergyNoteShown ? "" : $" (first per creature kind and route this session; at most {MaxEnergyReadTraces} rows/fight)"));
                s_EnergyNoteShown = true;
            }
            catch { } // Diagnostic identity/formatting must never change the estimate or its fallback.
            return remaining;
        }

        /// <summary>
        /// ★ v0.3.20 (playtest 1): 1.5 when <paramref name="target"/> is a swarm (SwarmAoeVulnerability in its facts) and the
        /// damage comes from an area the way the game tests it - a projectile that is not a single one (line, cone...),
        /// an ability that targets around a point (AbilityTargetsAround), or the map itself (<paramref name="fromArea"/>: the
        /// damage's context belongs to a BlueprintArea, a location hazard; a spell's own area effect does not count);
        /// 1 otherwise.
        /// </summary>
        public static float SwarmAreaFactor(AbilityData ability, UnitEntityData target, bool fromArea)
        {
            if (target == null) return 1f;
            try
            {
                bool swarm = FrameCached($"swarmaoe|{target.UniqueId}", () =>
                {
                    bool found = false;
                    Kingmaker.Utility.UnitDescription.UnitDescriptionHelper.VisitComponents<Kingmaker.UnitLogic.FactLogic.SwarmAoeVulnerability>(
                        target, (c, f) => found = true);
                    return found ? 1 : 0;
                }) == 1;
                if (!swarm) return 1f;
                if (fromArea) return 1.5f;
                if (ability == null) return 1f;
                var projectile = ability.GetDeliverProjectileFromDeliverBlueprint(Kingmaker.Armies.TacticalCombat.TacticalCombatHelper.IsActive);
                bool area = (projectile != null && projectile.Type != Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Simple) ||
                            Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityTargetsAround>(ability.Blueprint) != null;
                return area ? 1.5f : 1f;
            }
            catch
            {
                return 1f;
            }
        }

        /// <summary>
        /// ★ v1.0.2: the target takes nothing from this hit-point damage packet by the game's own energy immunities: the
        /// AddEnergyDamageImmunity component, the damage-reduction part's immunity (AddEnergyImmunity), or TTT's replacement
        /// part. Physical, untyped and direct damage, ability damage and drain never count as immune; nor does a reduction
        /// only seen in the fight (it may be one caster's or one shield's).
        /// </summary>
        internal static bool ImmuneToDamagePacket(UnitEntityData target, ContextActionDealDamage dmg)
        {
            if (target == null || dmg == null) return false;
            // ★ v1.0.7 review3: negative levels and ability damage by their own immunities.
            var kind = KindOf(dmg);
            if (kind == DealKind.EnergyDrain) return EnergyDrainImmune(target);
            if (kind == DealKind.AbilityDamage) return AbilityDamageImmune(target, dmg.AbilityType, dmg.Drain);
            if (dmg.DamageType == null) return false;
            try
            {
                var type = dmg.DamageType;
                if (type.Type != Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy) return false;
                if (HasEnergyDamageImmunity(target, type.Energy)) return true;
                var part = target.Get<Kingmaker.UnitLogic.Parts.UnitPartDamageReduction>();
                if (part != null) return part.IsImmune(type.Energy);
                return ModdedDamageReduction.TryEstimate(target, type, 1f, out _, out bool immune) && immune;
            }
            catch
            {
                return false;
            }
        }

        private static bool HasEnergyDamageImmunity(UnitEntityData target, Kingmaker.Enums.Damage.DamageEnergyType energy)
        {
            bool immune = false;
            try
            {
                Kingmaker.Utility.UnitDescription.UnitDescriptionHelper.VisitComponents<Kingmaker.UnitLogic.FactLogic.AddEnergyDamageImmunity>(
                    target, (c, f) => { if (c.EnergyType == energy) immune = true; });
            }
            catch { }
            return immune;
        }

        public static float EstimateAbilityHeal(AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            if (profile.Heals.Count == 0) return 0f;
            if (target != null && profile.Heals.All(h => profile.AppliesTo(h, ability, target) == EffectApplies.No)) return 0f;
            var ctx = CreateContext(ability, target != null ? new TargetWrapper(target) : null);
            int cl = Math.Max(1, ParamsOf(ability)?.CasterLevel ?? 1);
            DamageMetamagic(ability, out bool maximize, out bool empower);
            var parts = new List<KeyValuePair<GameAction, float>>();
            foreach (var action in profile.Heals)
            {
                if (target != null && profile.AppliesTo(action, ability, target) == EffectApplies.No) continue;
                if (action is ContextActionHealTarget heal)
                    parts.Add(new KeyValuePair<GameAction, float>(heal, EvaluateDice(heal.Value, ctx, Math.Min(cl, 5), maximize, empower)));
                else if (action is IHealDamageProvider provider && target != null)
                    parts.Add(new KeyValuePair<GameAction, float>(action, PreviewHeal(ability, ctx, provider, target)));
                else if (action is Kingmaker.Designers.EventConditionActionSystem.Actions.HealUnit healUnit &&
                         healUnit.ToFullHP && target != null)
                    parts.Add(new KeyValuePair<GameAction, float>(action, Math.Max(0f, target.MaxHP - target.HPLeft)));
            }
            return SumAlternatives(profile, parts);
        }

        /// <summary>★ v1.0.3: what one of <paramref name="ability"/>'s own dice values rolls, and how far it strays.</summary>
        internal static float RolledValue(AbilityData ability, UnitEntityData target, ContextDiceValue value, out float spread)
        {
            spread = 0f;
            var ctx = CreateContext(ability, new TargetWrapper(target));
            if (ctx == null || value == null) return 0f;
            int cl = Math.Max(1, ParamsOf(ability)?.CasterLevel ?? 1);
            DamageMetamagic(ability, out bool maximize, out bool empower);
            if (!maximize)
            {
                int sides = value.DiceType.Sides(), count = EvaluateValue(value.DiceCountValue, ctx, Math.Min(cl, 5));
                spread = Mathf.Sqrt(Math.Max(0, count) * Math.Max(0, sides * sides - 1) / 12f) * (empower ? 1.5f : 1f);
            }
            return EvaluateDice(value, ctx, Math.Min(cl, 5), maximize, empower);
        }

        private static float SaveFactorFor(AbilityData ability, ContextActionSavingThrow save,
            AbilityProfile.FusionSavePath path, UnitEntityData target)
        {
            if (save == null || target == null || path == AbilityProfile.FusionSavePath.Both) return 1f;
            int dcBonus = 0;
            if (save.HasCustomDC)
            {
                if (save.CustomDC == null || save.CustomDC.ValueType != ContextValueType.Simple || save.CustomDC.Value <= 0)
                    return 1f;
                dcBonus = save.CustomDC.Value - (ParamsOf(ability)?.DC ?? 10);
            }
            float fail = SaveFailChance(ability, save.Type, target, dcBonus);
            return path == AbilityProfile.FusionSavePath.Failed ? fail : 1f - fail;
        }

        /// <summary>
        /// ★ Fusion coverage C9: the share of an action's outcome its nested save leaves (AbilityProfile.NestedSaves): the target's
        /// fail chance on the nested save's failed branch, its pass chance on the passed one, 1 elsewhere. The nested save is
        /// rolled at the cast's DC (or a simple CustomDC when non-fusion), with Persistent as the root's.
        /// </summary>
        internal static float NestedSaveFactor(AbilityData ability, AbilityProfile profile, GameAction action, UnitEntityData target)
        {
            if (profile == null || target == null || !profile.TryNestedSave(action, out var save, out var path) ||
                path == AbilityProfile.FusionSavePath.Both) return 1f;
            return SaveFactorFor(ability, save, path, target);
        }

        /// <summary>
        /// ★ Item reading S1b: the share of an action's outcome its action-level ContextActionSavingThrow leaves when
        /// no root SavingThrowType was declared (NaturesAgonyAbility, DecayingDaggerAbility, CausticEruption).
        /// </summary>
        internal static float ActionSaveFactor(AbilityData ability, AbilityProfile profile, GameAction action, UnitEntityData target)
        {
            if (profile == null || target == null || !profile.TryActionSave(action, out var save, out var path) ||
                path == AbilityProfile.FusionSavePath.Both) return 1f;
            return SaveFactorFor(ability, save, path, target);
        }

        /// <summary>★ C9: the nested share of the control these buffs bring: 1 when one of them is applied outside a nested save.</summary>
        internal static float NestedBuffFactor(AbilityData ability, AbilityProfile profile, ICollection<Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff> buffs,
                                               UnitEntityData target)
        {
            if (profile?.NestedSaves == null || buffs == null || buffs.Count == 0) return 1f;
            float best = 0f;
            bool any = false;
            foreach (var application in profile.BuffApplications)
            {
                if (!buffs.Contains(application.Buff)) continue;
                any = true;
                best = Math.Max(best, NestedSaveFactor(ability, profile, application.Action, target));
                if (best >= 1f) break;
            }
            return any ? best : 1f;
        }

        /// <summary>★ C9: the nested share of the ability's kill on this target (Phantasmal Killer: its Fortitude save failed too).</summary>
        internal static float KillNestedFactor(AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            float best = 0f;
            bool any = false;
            foreach (var action in profile.Damage)
            {
                if (!(action is ContextActionKill) || profile.AppliesTo(action, ability, target) == EffectApplies.No) continue;
                any = true;
                best = Math.Max(best, NestedSaveFactor(ability, profile, action, target));
            }
            return any ? best : 1f;
        }

        /// <summary>★ v0.3.18 (AA-1): one of the ability's kill actions (ContextActionKill) applies to this target.</summary>
        public static bool KillApplies(AbilityData ability, AbilityProfile profile, UnitEntityData target) =>
            target != null && profile.Damage.Any(a => a is ContextActionKill && profile.AppliesTo(a, ability, target) != EffectApplies.No);

        /// <summary>
        /// ★ v0.3.18 (AA-1): the damage of an action the profile cannot read, as the game previews it for its attack
        /// tooltip (TacticalCombatAttackTooltipVM.CalculateAbilityNumbers): the action builds its damage rule in the
        /// ability's context (IDealDamageProvider.GetDamageRule, not triggered), and the game's damage calculation
        /// (UnitHelper.CalculateAbilityDamage, a fake rule) gives its least and most, after the target's reductions.
        /// The mean of the two. 0 when the action cannot say.
        /// </summary>
        private static float PreviewDamage(AbilityData ability, MechanicsContext ctx, IDealDamageProvider provider, UnitEntityData target)
        {
            if (ctx == null || target == null) return 0f;
            try
            {
                var caster = ability.Caster?.Unit;
                using (ContextData<Kingmaker.UI.Models.Log.GameLogDisabled>.Request())
                using (ctx.GetDataScope(new TargetWrapper(target)))
                {
                    using var preview = DamagePreview.Begin();   // ★ v1.0.3 review6: takes nothing from the target's protections
                    var low = provider.GetDamageRule(caster, target);
                    var high = provider.GetDamageRule(caster, target);
                    if (low == null || high == null) return 0f;
                    int min = UnitHelper.CalculateAbilityDamage(low, Kingmaker.RuleSystem.Rules.Damage.DamageCalculationType.Minimized);
                    int max = UnitHelper.CalculateAbilityDamage(high, Kingmaker.RuleSystem.Rules.Damage.DamageCalculationType.Maximized);
                    return Math.Max(0f, (min + max) / 2f);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] damage preview of {ability?.Name} on {target.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>★ v0.3.18 (AA-1): the heal of an action the profile cannot read, as the game previews it (IHealDamageProvider).</summary>
        private static float PreviewHeal(AbilityData ability, MechanicsContext ctx, IHealDamageProvider provider, UnitEntityData target)
        {
            if (ctx == null || target == null) return 0f;
            try
            {
                var caster = ability.Caster?.Unit;
                using (ContextData<Kingmaker.UI.Models.Log.GameLogDisabled>.Request())
                using (ctx.GetDataScope(new TargetWrapper(target)))
                {
                    // ★ v0.3.18 (review): read from the rule the action builds, not triggered - a fake RuleHealDamage still
                    // runs handlers that ignore IsFake (RemovedByHeal removes its buff, SufferFromHealing deals real
                    // damage, heal triggers run actions). Its average dice and bonus, before the target's modifiers.
                    var rule = provider.GetHealRule(caster, target);
                    if (rule == null) return 0f;
                    return Math.Max(0f, Average(rule.HealFormula.ModifiedValue) + rule.Bonus);
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] heal preview of {ability?.Name} on {target.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.14: chance <paramref name="caster"/> gets the spell off at all while entangled or under a "casting is
        /// difficult" condition. The game then makes a concentration check before every spell, potions and scrolls
        /// included, wands excepted (UnitUseAbility.MakeConcentrationCheckIfCastingIsDifficult, RuleCheckConcentration:
        /// d20 + concentration against 15 + spell level, twice the level when very difficult). Camellia's Daze (twice) and
        /// Cure Light Wounds and Seelah's potion failed inside Orvath's Entangle. 1 when no check applies.
        /// </summary>
        public static float CastingConcentrationChance(UnitEntityData caster, AbilityData ability)
        {
            try
            {
                if (caster == null || ability?.Blueprint == null) return 1f;
                // ★ v0.5.0 roadmap (Batch 7A): ShifterGrabTargetBuff.OnEventAboutToTrigger(RuleCastSpell) enforces a
                // concentration check (DC = 10 + initiator CMB + spell level) on EVERY ability cast while grappled,
                // independent of UnitUseAbility's difficult-casting spell check below.
                float grappleChance = GrappleConcentrationChance(caster, ability);
                if (grappleChance <= 0f) return 0f;
                if (!ability.Blueprint.IsSpell) return grappleChance;
                if (ability.SourceItem != null && ability.SourceItemUsableBlueprint == null) return grappleChance;
                if (ability.SourceItemUsableBlueprint != null &&
                    ability.SourceItemUsableBlueprint.Type == Kingmaker.Blueprints.Items.Equipment.UsableItemType.Wand) return grappleChance;
                var state = caster.Descriptor.State;
                bool veryDifficult = state.HasCondition(UnitCondition.SpellCastingIsVeryDifficult);
                if (!veryDifficult && !state.HasCondition(UnitCondition.Entangled) && !state.HasCondition(UnitCondition.SpellCastingIsDifficult))
                    return grappleChance;
                var p = ParamsOf(ability);
                int dc = 15 + p.SpellLevel + (veryDifficult ? p.SpellLevel : 0);
                int need = dc - p.Concentration;                       // d20 result needed
                return grappleChance * Mathf.Clamp01((21f - need) / 20f);
            }
            catch
            {
                return 1f;
            }
        }

        /// <summary>
        /// v0.3.22 fixes review: the caster's native armor-failure calculation, also used by the spellbook UI.
        /// Only queries the temporary calculation rule; RuleCastSpell would roll dice/spend resources and is never previewed.
        /// Eligibility belongs to the actual AbilityData; callers must check it before querying or reusing this caster result.
        /// </summary>
        internal static float ArcaneCastingChance(UnitEntityData caster)
        {
            if (caster == null) return 1f;
            try
            {
                var rule = Rulebook.Trigger(new Kingmaker.RuleSystem.Rules.Abilities.RuleCalculateArcaneSpellFailureChance(caster));
                return ValueModel.ArcaneCastingChance(rule.Result);
            }
            catch (Exception ex)
            {
                try
                {
                    AbilityDiscovery.ReportOnce("arcane-chance|" + ex.GetType().Name,
                        $"[CastChance] native arcane failure calculation unavailable ({ex.GetType().Name}); retaining existing valuation");
                }
                catch { } // Logging must not make a failed optional appraisal remove an ability.
                return 1f;
            }
        }

        /// <summary>
        /// ★ v0.3.7: chance an ability's effect lands on <paramref name="enemy"/>: spell-resistance pass × attack-roll hit
        /// chance × failed save (for damage, a successful save still counts half when the spell does half on a save).
        /// One formula for damage/control scoring and Progressive's viability test, in both combat modes.
        /// </summary>
        public static float EffectChance(UnitEntityData caster, UnitEntityData enemy, AbilityData ability, AbilityProfile profile, bool damage)
            => EffectChance(caster, enemy, ability, profile, damage, null);

        internal static float EffectChance(UnitEntityData caster, UnitEntityData enemy, AbilityData ability,
            AbilityProfile profile, bool damage, float? resistancePass)
        {
            // ★ v0.3.70 features review: the same pair asked again in this frame (CombatMath.EstimateMemo.cs); a supplied
            // resistance pass is a what-if and is not remembered.
            bool memo = !resistancePass.HasValue && caster != null && enemy != null && ability != null && EstimateMemoUsable();
            var key = memo ? new EstimateKey(caster, enemy, ability, profile, damage ? 1 : 0) : default;
            if (memo && ChanceMemo.TryGetValue(key, out float known)) { ChanceMemoHits++; return known; }
            long heap = HeapMark();
            try
            {
                float p = EffectChanceCore(caster, enemy, ability, profile, damage, resistancePass);
                if (memo) Remember(ChanceMemo, key, p);
                return p;
            }
            finally { HeapSince(heap, ref ChanceBytes); }
        }

        private static float EffectChanceCore(UnitEntityData caster, UnitEntityData enemy, AbilityData ability,
            AbilityProfile profile, bool damage, float? resistancePass)
        {
            float p = DeliveryChance(caster, enemy, ability, profile, resistancePass) * ShadowShare(ability, enemy);
            if (profile.Save != SavingThrowType.Unknown && !(damage && profile.Fusion != null))
                p *= SaveEffectFactor(ability, profile, enemy, damage);
            return p;
        }

        /// <summary>Resistance and attack delivery only. A caller that prices save outcomes itself must not apply the
        /// ordinary effect's save factor again. Shadow reality is separate from delivery.</summary>
        internal static float DeliveryChance(UnitEntityData caster, UnitEntityData target, AbilityData ability,
                                             AbilityProfile profile, float? resistancePass = null)
        {
            float p = resistancePass ?? SpellResistancePass(caster, target, ability);
            if (profile.NeedsAttackRoll) p *= SpellAttackHitChance(caster, target, ability);
            if (profile.GunShot != GunShotKind.None) p *= GunShotDelivery(caster, target, profile);   // ★ v1.0.6 review3
            if (profile.RollCondition != null) p *= RollConditionChance(caster, target, profile);   // ★ v1.0.8 review2
            return p;
        }

        /// <summary>
        /// ★ Item reading S1c: for a projectile-with-attack-roll burst with no AbilityEffectMiss (ParalyzingBombAbility),
        /// the game rolls ONE ranged touch attack against the aimed target; on hit, AbilityTargetsAround applies the
        /// effect to every recipient in radius (each making its own SR/save check, with no separate attack roll).
        /// </summary>
        internal static float SplashGatedEffectChance(UnitEntityData caster, UnitEntityData aimedTarget, UnitEntityData recipient,
            AbilityData ability, AbilityProfile profile, bool damage)
        {
            if (aimedTarget == null || recipient == aimedTarget || !profile.NeedsAttackRoll || !profile.SelectsAround || profile.HasMissEffect)
                return EffectChance(caster, recipient, ability, profile, damage);
            float p = SpellResistancePass(caster, recipient, ability) *
                      SpellAttackHitChance(caster, aimedTarget, ability) *
                      ShadowShare(ability, recipient);
            if (profile.Save != SavingThrowType.Unknown && !(damage && profile.Fusion != null))
                p *= SaveEffectFactor(ability, profile, recipient, damage);
            return p;
        }

        /// <summary>The save-dependent part only; shared by ordinary effect forecasting and next-spell DC boosts.</summary>
        private static float SaveEffectFactor(AbilityData ability, AbilityProfile profile, UnitEntityData target, bool damage,
                                             int dcBonus = 0)
        {
            float fail = SaveFailChance(ability, profile.Save, target, dcBonus);
            bool half = damage && profile.HalfOnSave;
            bool evasion = false, improved = false;
            if (half) EvasionOf(target, profile.Save, out evasion, out improved);
            return ValueModel.SaveEffectFactor(fail, half, evasion, improved);
        }

        /// <summary>
        /// ★ v0.3.30 competence programme: the marginal save contribution of a DC boost. Read the same actual save
        /// bonuses, observed automatic success, d20 limits, Persistent and Evasion as the ordinary forecast, including
        /// a shadow spell's separate disbelief Will save. SR/hit remain independent of DC.
        /// </summary>
        internal static float DcBoostShare(AbilityData ability, AbilityProfile profile, UnitEntityData target, int dcBonus,
                                           bool damage, out float before, out float after)
        {
            bool hasSave = profile.Save != SavingThrowType.Unknown;
            bool half = hasSave && damage && profile.HalfOnSave;
            bool evasion = false, improved = false;
            if (half) EvasionOf(target, profile.Save, out evasion, out improved);
            float failBefore = hasSave ? SaveFailChance(ability, profile.Save, target) : 1f;
            float failAfter = dcBonus > 0 && hasSave ? SaveFailChance(ability, profile.Save, target, dcBonus) : failBefore;
            before = ValueModel.SaveEffectFactor(failBefore, half, evasion, improved);
            after = ValueModel.SaveEffectFactor(failAfter, half, evasion, improved);
            // Factor.GetInt is an existing native settings query: evaluate it once, then reuse that value for both DCs.
            float reality = ShadowRealityFactor(ability);
            // ★ v0.3.30 competence2 (PR #20 review): disbelief is its own Will save at the spell's DC
            // (MechanicsContext.TryAffectByShadow), never re-rolled for Persistent, so it is not the ordinary save's
            // number even for a Will spell. ShadowShare answers 1 at once for a spell that is not a shadow copy.
            before *= ShadowShare(ability, target, 0, reality);
            after *= ShadowShare(ability, target, Math.Max(0, dcBonus), reality);
            return ValueModel.SaveBoostShare(before, after);
        }

        /// <summary>
        /// ★ v0.3.30 competence2 (PR #20 review): the marginal save contribution of free Persistent on the next spell -
        /// a passed save is rolled again at the same DC (ContextActionSavingThrow) - through the same save-effect factor
        /// as a DC boost: half damage and the target's Evasion / Improved Evasion change what a failed save is worth.
        /// Disbelief is not re-rolled, so a shadow copy's reality cancels out of the relative gain.
        /// </summary>
        internal static float PersistentBoostShare(AbilityData ability, AbilityProfile profile, UnitEntityData target,
                                                   bool damage, out float before, out float after)
        {
            before = after = 0f;
            if (profile.Save == SavingThrowType.Unknown || target == null) return 0f;
            bool half = damage && profile.HalfOnSave;
            bool evasion = false, improved = false;
            if (half) EvasionOf(target, profile.Save, out evasion, out improved);
            float fail = SaveFailChance(ability, profile.Save, target);
            before = ValueModel.SaveEffectFactor(fail, half, evasion, improved);
            after = ValueModel.SaveEffectFactor(ValueModel.PersistentFail(fail), half, evasion, improved);
            return ValueModel.PersistentBoostShare(fail, half, evasion, improved);
        }

        /// <summary>
        /// ★ v0.3.18 (AA-4): Demoralize by the game's rule (Demoralize.RunAction): d20 + Intimidate + the action's bonus
        /// against 10 + the target's character level + its Wisdom bonus, the DC adjusted by difficulty like every skill
        /// check (RuleSkillCheck.AdjustDCByDifficulty). On a success the buff lasts 1 + (result - DC) / 5 rounds, one more
        /// with Frightening Thug: <paramref name="rounds"/> is that average over the successful rolls.
        /// </summary>
        public static void IntimidateOdds(UnitEntityData caster, UnitEntityData target, Demoralize action, out float chance, out float rounds) =>
            IntimidateOdds(caster, target, action, out chance, out rounds, out _);

        /// <remarks>★ v0.3.18 (test10): <paramref name="fourPlus"/> - the share of the successful rolls whose duration is 4
        /// rounds or more (Frightening Thug then adds the greater buff for a round). Swordlord's Dazzling Display adds +1
        /// per Dueling Sword feature to the check, as the game does for that action.</remarks>
        public static void IntimidateOdds(UnitEntityData caster, UnitEntityData target, Demoralize action, out float chance, out float rounds,
                                          out float fourPlus)
        {
            chance = 0.5f;
            rounds = 1f;
            fourPlus = 0f;
            if (caster == null || target == null || action == null) return;
            try
            {
                // ★ v0.3.18 (review): success against the difficulty-adjusted DC, duration from the DC before it.
                int rawDc = 10 + target.Descriptor.Progression.CharacterLevel + target.Stats.Wisdom.Bonus;
                int dc = RuleSkillCheck.AdjustDCByDifficulty(rawDc, out _);
                int bonus = caster.Stats.CheckIntimidate.ModifiedValue + action.Bonus;
                if (action.DazzlingDisplay && caster.Descriptor.State.Features.SwordlordWeaponProwess)
                    bonus += caster.Descriptor.Progression.Features.Enumerable
                                   .Count(f => f.Param?.WeaponCategory == Kingmaker.Enums.WeaponCategory.DuelingSword);
                int thug = caster.Descriptor.State.Features.FrighteningThug ? 1 : 0;
                int successes = 0, long4 = 0;
                float sum = 0f;
                for (int d20 = 1; d20 <= 20; d20++)
                {
                    int result = d20 + bonus;
                    if (result < dc) continue;
                    successes++;
                    int duration = 1 + (result - rawDc) / 5 + thug;
                    sum += duration;
                    if (duration >= 4) long4++;
                }
                chance = successes / 20f;
                rounds = successes > 0 ? sum / successes : 1f;
                fourPlus = successes > 0 ? (float)long4 / successes : 0f;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] intimidate {caster.CharacterName}->{target.CharacterName}: {ex.Message}");
            }
        }

        /// <summary>
        /// ★ v0.3.18 (AA-4): a combat maneuver by the game's rule (RuleCombatManeuver): d20 + CMB against the target's CMD
        /// for that maneuver, a natural 1 fails (unless the caster always has a chance), a natural 20 succeeds, a target
        /// immune to maneuvers is never affected. The CMB with the action's stat replacement (casting stat, kineticist main
        /// stat, caster level as base attack: Hydraulic Push). <paramref name="rounds"/>: the effect's average duration over
        /// the successful rolls, (margin / 5 + 1) rounds as ApplyManeuver gives it.
        /// </summary>
        public static void ManeuverOdds(UnitEntityData caster, UnitEntityData target, AbilityData ability, AbilityProfile.ManeuverEffect maneuver,
                                        out float chance, out float rounds)
        {
            chance = 0.5f;
            rounds = 1f;
            if (caster == null || target == null || maneuver == null) return;
            try
            {
                // ★ fusion2g1b review: the condition and the type's ManeuverImmunity (swarms), as RuleCombatManeuver.
                if (ImmuneToManeuver(target, maneuver.Type)) { chance = 0f; return; }
                ManeuverValues(caster, target, ability, maneuver, out int cmb, out int cmd);
                bool alwaysChance = caster.Descriptor.State.Features.AlwaysChance;
                int successes = 0;
                float sum = 0f;
                for (int d20 = 1; d20 <= 20; d20++)
                {
                    bool success = d20 == 20 || ((d20 != 1 || alwaysChance) && d20 + cmb >= cmd);
                    // An overrun by less than 5 is a partial success: the target is not knocked down.
                    if (maneuver.Type == CombatManeuver.Overrun && d20 + cmb - cmd < 5) success = false;
                    if (!success) continue;
                    successes++;
                    sum += Math.Max(0, (d20 + cmb - cmd) / 5 + 1);
                }
                chance = successes / 20f;
                rounds = successes > 0 ? sum / successes : 1f;
                // ★ v0.3.18 (review): concealment is checked first unless the action ignores it (RuleCombatManeuver).
                if (!(maneuver.Action is ContextActionCombatManeuver cm && cm.IgnoreConcealment))
                    chance *= ManeuverConcealmentShare(caster, target);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] maneuver {caster.CharacterName}->{target.CharacterName}: {ex.Message}");
            }
        }

        /// <summary>
        /// ★ G1: the CMB and CMD of a maneuver as <see cref="ManeuverOdds"/> reads them (moved here unchanged, shared with
        /// the grapple a hit starts: CombatMath.Grapple.cs). Throws what the rules throw; callers catch.
        /// </summary>
        internal static void ManeuverValues(UnitEntityData caster, UnitEntityData target, AbilityData ability,
                                            AbilityProfile.ManeuverEffect maneuver, out int cmb, out int cmd)
        {
            var cmbRule = new RuleCalculateCMB(caster, target, maneuver.Type);
            if (maneuver.Action is ContextActionCombatManeuver action && action.ReplaceStat)
            {
                var stat = action.NewStat;
                if (action.UseKineticistMainStat)
                    stat = caster.Get<Kingmaker.UnitLogic.Class.Kineticist.UnitPartKineticist>()?.MainStatType ?? stat;
                if (action.UseCastingStat) stat = ability?.Spellbook?.Blueprint.CastingAttribute ?? StatType.Charisma;
                if (action.UseCasterLevelAsBaseAttack && ability != null) cmbRule.ReplaceBAB = ParamsOf(ability).CasterLevel;
                if (action.UseBestMentalStat)
                {
                    var st = caster.Stats;
                    stat = st.Charisma.ModifiedValue >= st.Intelligence.ModifiedValue && st.Charisma.ModifiedValue >= st.Wisdom.ModifiedValue
                        ? StatType.Charisma
                        : st.Wisdom.ModifiedValue > st.Intelligence.ModifiedValue ? StatType.Wisdom : StatType.Intelligence;
                }
                cmbRule.ReplaceStrength = stat;
            }
            // ★ v0.3.18 (review): as RuleCombatManeuver does, the attack bonuses that are not a stat (flanking, the
            // difficulty bonus, what handlers add to the attack rule) of an empty-hand attack go into the CMB.
            var hand = caster.Body?.EmptyHandWeapon;
            if (hand != null)
            {
                var attackRule = Rulebook.Trigger(new RuleCalculateAttackBonus(caster, target, hand, 0));
                foreach (var bonus in attackRule.AllBonuses)
                    if (bonus.Stat == StatType.Unknown) cmbRule.AddModifierCopy(bonus);
            }
            cmb = Rulebook.Trigger(cmbRule).Result;
            // ★ v0.3.18 (review): an enemy that strikes back at this maneuver does so from inside the CMD rule
            // (CounterAttackOfOpportunityOnCombatManeuver forces a real attack of opportunity): its CMD is asked for no
            // particular maneuver then, losing only its bonuses against this one.
            var cmdType = CountersManeuver(target, maneuver.Type) ? CombatManeuver.None : maneuver.Type;
            cmd = Rulebook.Trigger(new RuleCalculateCMD(caster, target, cmdType)).Result;
        }

        /// <summary>★ G1: what of a maneuver gets past the target's concealment (RuleCombatManeuver checks it first),
        /// moved here unchanged from <see cref="ManeuverOdds"/>.</summary>
        internal static float ManeuverConcealmentShare(UnitEntityData caster, UnitEntityData target)
        {
            var concealment = Kingmaker.UnitLogic.Parts.UnitPartConcealment.Calculate(caster, target);
            return concealment == Kingmaker.Enums.Concealment.Total ? 0.5f :
                   concealment == Kingmaker.Enums.Concealment.Partial ? 0.8f : 1f;
        }

        private static readonly Dictionary<string, bool> TripTriggers = new Dictionary<string, bool>();

        /// <summary>
        /// ★ v0.3.20 (test5): the chance an attack of opportunity by <paramref name="enemy"/> that hits also knocks
        /// <paramref name="unit"/> down: a weapon trigger on a hit (its facts or its weapon's enchantments, as wolves'
        /// bites) that trips (ContextActionCombatManeuver Trip by CMB against the unit's CMD) or knocks down. Only then
        /// does a hit stop a walk: the game lets a moving unit walk on after an attack of opportunity (UnitAttackOfOpportunity
        /// does nothing to its target's move; UnitMoveController interrupts a walk only when the unit can no longer move).
        /// 0 when it has no such trigger or the unit cannot be knocked down.
        /// </summary>
        public static float TripOnHitChance(UnitEntityData enemy, UnitEntityData unit)
        {
            if (enemy == null || unit == null) return 0f;
            try
            {
                if (!unit.CanBeKnockedOff()) return 0f;
                var weapon = enemy.GetThreatHand()?.Weapon;
                string key = $"{enemy.UniqueId}|{enemy.Facts.List.Count}|{weapon?.UniqueId}";
                if (!TripTriggers.TryGetValue(key, out bool trips))
                {
                    var components = enemy.Facts.List.Where(f => f != null && f.Active && f.Blueprint?.ComponentsArray != null)
                                          .SelectMany(f => f.Blueprint.ComponentsArray);
                    if (weapon != null)
                        components = components.Concat(weapon.Enchantments.Where(e => e?.Blueprint?.ComponentsArray != null)
                                                             .SelectMany(e => e.Blueprint.ComponentsArray));
                    trips = components.OfType<Kingmaker.UnitLogic.Mechanics.Components.AbstractWeaponTrigger>().Any(t =>
                        !t.ActionsOnInitiator && !t.OnMiss && !t.OnlyOnFullAttack && !t.OnlyNatural20 && !t.CriticalHit && !t.OnCharge &&
                        AbilityProfile.ContainsAction(t.Action?.Actions, a =>
                            (a is ContextActionCombatManeuver m && m.Type == CombatManeuver.Trip) || a is ContextActionKnockdownTarget));
                    if (TripTriggers.Count > 256) TripTriggers.Clear();
                    TripTriggers[key] = trips;
                }
                if (!trips) return 0f;
                if (ImmuneToManeuver(unit, CombatManeuver.Trip)) return 0f;   // ★ fusion2g1b review: ManeuverImmunity too
                int margin = FrameCached($"trip|{enemy.UniqueId}|{unit.UniqueId}", () =>
                    Rulebook.Trigger(new RuleCalculateCMB(enemy, unit, CombatManeuver.Trip)).Result -
                    Rulebook.Trigger(new RuleCalculateCMD(enemy, unit, CombatManeuver.Trip)).Result);
                // d20 + CMB >= CMD; a natural 20 always succeeds, a natural 1 always fails.
                return Mathf.Clamp((21 + margin) / 20f, 0.05f, 0.95f);
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] trip on hit {enemy.CharacterName}->{unit.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>★ v0.3.18 (review): <paramref name="target"/> has a fact that answers this maneuver with an attack of
        /// opportunity (read from its components; the type is a private field).</summary>
        private static bool CountersManeuver(UnitEntityData target, CombatManeuver type)
        {
            try
            {
                foreach (var fact in target.Facts.List)
                {
                    var components = fact?.Blueprint?.ComponentsArray;
                    if (components == null) continue;
                    foreach (var c in components)
                        if (c is Kingmaker.Designers.Mechanics.Facts.CounterAttackOfOpportunityOnCombatManeuver counter &&
                            HarmonyLib.Traverse.Create(counter).Field("m_ManeuverType").GetValue<CombatManeuver>() == type)
                            return true;
                }
            }
            catch
            {
                return true;   // unreadable: ask without the type, never risk the real attack
            }
            return false;
        }

        /// <summary>
        /// ★ v0.3.18 (AA-4): the expected damage Vital Strike adds to one attack (AbilityCustomVitalStrike.VitalStrikePart):
        /// (VitalStrikeMod - 1) more rolls of the weapon's damage dice, and with the mythic feat as many more times the
        /// weapon damage's bonus, added after the critical multiplier - so only the hit chance counts.
        /// </summary>
        public static float VitalStrikeExtra(UnitEntityData unit, UnitEntityData target, WeaponAttackEstimate est,
                                             Kingmaker.UnitLogic.Abilities.Components.AbilityCustomVitalStrike vitalStrike)
        {
            return VitalStrikeExtra(unit, target, est, vitalStrike?.VitalStrikeMod ?? 0, vitalStrike?.MythicBlueprint, vitalStrike?.RowdyFeature);
        }

        internal static float VitalStrikeExtra(UnitEntityData unit, UnitEntityData target, WeaponAttackEstimate est, int multiplier,
                                               Kingmaker.Blueprints.Facts.BlueprintUnitFact mythic, Kingmaker.Blueprints.Facts.BlueprintUnitFact rowdy)
        {
            int times = Math.Max(0, multiplier - 1);
            if (times == 0 || est?.Weapon == null) return 0f;
            try
            {
                // ★ v0.3.18 (review): the game's Vital Strike attacks with the first weapon and adds dice to physical
                // weapon damage only.
                var weapon = unit.GetFirstWeapon() ?? est.Weapon;
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                var weaponDamage = stats.DamageDescription.FirstOrDefault();
                if (weaponDamage == null || weaponDamage.TypeDescription.Type != Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical) return 0f;
                float extra = times * Average(weaponDamage.Dice);
                if (mythic != null && unit.Descriptor.HasFact(mythic))
                    extra += times * Math.Max(0, weaponDamage.Bonus);
                // ★ v0.3.18 (test10): Rowdy - (2 x sneak attack dice)d6 precision damage on the Vital Strike
                // (VitalStrikePart.OnEventDidTrigger(RuleCalculateWeaponStats), physical weapon damage only), nothing
                // against a target immune to precision damage (AddImmunityToPrecisionDamage declines it).
                int sneak = SafeStat(unit.Stats.SneakAttack);
                if (sneak > 0 && rowdy != null && unit.Descriptor.HasFact(rowdy) && !ImmuneToPrecision(target))
                    extra += 2 * sneak * 3.5f;
                // ★ v0.3.20 (playtest 1): physical weapon damage, so what the target keeps of it (a swarm halves it).
                return est.FirstHitChance * extra * est.FirstPhysicalFactor;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] vital strike {unit.CharacterName}: {ex.Message}");
                return 0f;
            }
        }

        /// <summary>
        /// ★ v0.3.18 (test10 review): the unit's weapon attacks add its Strength bonus to damage, by the game's own weapon
        /// rule (melee and unarmed always; a ranged weapon only through a stat-replacement enchantment such as a composite
        /// bow's). True when unsure.
        /// </summary>
        public static bool StrengthAddsWeaponDamage(UnitEntityData unit)
        {
            try
            {
                var weapon = unit?.Body?.PrimaryHand?.MaybeWeapon;
                if (weapon == null || !weapon.Blueprint.IsRanged) return true;
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(unit, weapon));
                return stats.DamageBonusStat == StatType.Strength;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>★ v0.3.18 (test10): the target declines precision damage (AddImmunityToPrecisionDamage in its facts).</summary>
        /// <summary>
        /// ★ v0.8.0 review: the realities the weapon's own enchantments add to its damage (WeaponReality, applied by the game
        /// in RulePrepareDamage to the weapon damage of a bundle carrying this weapon): Ghost for ghost touch. Facts of the
        /// wielder that add a reality (AddOutgoingPhysicalDamageProperty) are not read.
        /// </summary>
        internal static Kingmaker.Enums.Damage.DamageRealityType WeaponRealityOf(ItemEntityWeapon weapon)
        {
            Kingmaker.Enums.Damage.DamageRealityType reality = 0;
            try
            {
                var enchantments = weapon?.Enchantments;
                if (enchantments == null) return 0;
                foreach (var enchantment in enchantments)
                {
                    var components = enchantment?.Blueprint?.ComponentsArray;
                    if (components == null || s_LeftOut?.Contains(enchantment.Blueprint) == true) continue;
                    foreach (var c in components)
                        if (c is Kingmaker.Designers.Mechanics.Facts.WeaponReality wr) reality |= wr.Reality;
                }
            }
            catch { }
            return reality;
        }

        /// <summary>
        /// ★ v0.8.0 review: GhostCriticalAndPrecisionImmunity (the incorporeal subtype) clears the critical of every weapon
        /// damage unless the weapon damage is ghost (ghost touch): the rule's CritImmunity flag is not set by it.
        /// </summary>
        internal static bool GhostStripsCriticals(UnitEntityData target, Kingmaker.Enums.Damage.DamageRealityType weaponReality)
        {
            if (target == null || (weaponReality & Kingmaker.Enums.Damage.DamageRealityType.Ghost) != 0) return false;
            return HasFactComponent<Kingmaker.UnitLogic.FactLogic.GhostCriticalAndPrecisionImmunity>(target);
        }

        /// <summary>★ v0.8.0 review: critical-hit immunity read from the target's facts, when the hit itself could not be read.</summary>
        internal static bool CritImmuneByFacts(UnitEntityData target, ItemEntityWeapon weapon) =>
            HasFactComponent<Kingmaker.UnitLogic.FactLogic.AddImmunityToCriticalHits>(target) ||
            GhostStripsCriticals(target, WeaponRealityOf(weapon));

        internal static bool HasFactComponent<T>(UnitEntityData unit) where T : class
        {
            if (unit == null) return false;
            try
            {
                foreach (var fact in unit.Facts.List)
                {
                    var components = fact?.Blueprint?.ComponentsArray;
                    if (components == null) continue;
                    foreach (var c in components)
                        if (c is T) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>★ v0.8.0 review: precision damage of <paramref name="weapon"/> on <paramref name="target"/>: a ghost touch
        /// weapon keeps it against an incorporeal target (GhostCriticalAndPrecisionImmunity returns early for ghost damage).</summary>
        public static bool ImmuneToPrecision(UnitEntityData target, ItemEntityWeapon weapon)
        {
            if ((WeaponRealityOf(weapon) & Kingmaker.Enums.Damage.DamageRealityType.Ghost) == 0) return ImmuneToPrecision(target);
            return HasFactComponent<Kingmaker.UnitLogic.FactLogic.AddImmunityToPrecisionDamage>(target);
        }

        public static bool ImmuneToPrecision(UnitEntityData target)
        {
            if (target == null) return false;
            try
            {
                foreach (var fact in target.Facts.List)
                {
                    var components = fact?.Blueprint?.ComponentsArray;
                    if (components == null) continue;
                    foreach (var c in components)
                        // Incorporeal creatures too (the rule drops precision damage of non-ghost-touch weapons; a
                        // ghost-touch weapon is rare enough to count them as immune).
                        if (c is Kingmaker.UnitLogic.FactLogic.AddImmunityToPrecisionDamage ||
                            c is Kingmaker.UnitLogic.FactLogic.GhostCriticalAndPrecisionImmunity) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>★ v0.3.18 (AA-4): how many targets a chain reaches in all (its TargetsCount for this cast).</summary>
        public static int ChainCount(AbilityData ability, AbilityProfile profile, UnitEntityData target)
        {
            if (profile?.Chain?.TargetsCount == null) return 1;
            try
            {
                if (profile.Chain.TargetsCount.ValueType == ContextValueType.Simple) return Math.Max(1, profile.Chain.TargetsCount.Value);
                var ctx = CreateContext(ability, new TargetWrapper(target));
                return ctx == null ? 1 : Math.Max(1, profile.Chain.TargetsCount.Calculate(ctx));
            }
            catch
            {
                return 1;
            }
        }

        /// <summary>★ v0.3.18 (review): the target's Evasion / Improved Evasion for this save (Evasion, ImprovedEvasion facts).</summary>
        internal static void EvasionOf(UnitEntityData target, SavingThrowType save, out bool evasion, out bool improved)
        {
            evasion = improved = false;
            if (target == null || save == SavingThrowType.Unknown) return;
            try
            {
                foreach (var fact in target.Facts.List)
                {
                    var components = fact?.Blueprint?.ComponentsArray;
                    if (components == null) continue;
                    foreach (var c in components)
                    {
                        if (c is Kingmaker.Designers.Mechanics.Facts.Evasion e && e.SavingThrow == save) evasion = true;
                        if (c is Kingmaker.Designers.Mechanics.Facts.ImprovedEvasion ie && ie.SavingThrow == save) improved = true;
                    }
                }
            }
            catch { }
        }

        /// <summary>Probability the target fails its save (1 when the ability has no save).</summary>
        public static float SaveFailChance(AbilityData ability, AbilityProfile profile, UnitEntityData target) =>
            SaveFailChance(ability, profile.Save, target);

        /// <summary>Triggered effects use their own native buff parameters, not the blast's spell DC/metamagic.</summary>
        internal static float SaveFailChance(MechanicsContext source, SavingThrowType save, UnitEntityData target, int? inheritedDC = null)
        {
            if (save == SavingThrowType.Unknown) return 1f;
            if (source?.Params == null || target == null) return 0f;
            int bonus = save == SavingThrowType.Fortitude ? target.Stats.SaveFortitude.ModifiedValue :
                save == SavingThrowType.Reflex ? target.Stats.SaveReflex.ModifiedValue : target.Stats.SaveWill.ModifiedValue;
            return SaveRollFailChance(inheritedDC ?? source.Params.DC, bonus);
        }

        private static float SaveRollFailChance(int dc, int bonus) =>
            ValueModel.SaveFailChance(dc, bonus);

        /// <summary>★ v0.3.21: the same for a save the ability's own profile does not carry (an aura's: Archon's Aura).</summary>
        public static float SaveFailChance(AbilityData ability, SavingThrowType save, UnitEntityData target) =>
            SaveFailChance(ability, save, target, 0);

        /// <summary>A read-only DC forecast: add to the actual DC before natural-roll limits and Persistent.</summary>
        internal static float SaveFailChance(AbilityData ability, SavingThrowType save, UnitEntityData target, int dcBonus,
                                             bool allowPersistent = true)
        {
            if (save == SavingThrowType.Unknown || target == null) return 1f;
            try
            {
                int dc = (ParamsOf(ability)?.DC ?? 10) + dcBonus;
                int bonus;
                switch (save)
                {
                    case SavingThrowType.Fortitude: bonus = target.Stats.SaveFortitude.ModifiedValue; break;
                    case SavingThrowType.Reflex: bonus = target.Stats.SaveReflex.ModifiedValue; break;
                    case SavingThrowType.Will: bonus = target.Stats.SaveWill.ModifiedValue; break;
                    default: return 1f;
                }
                // ★ v0.3.15: contextual save bonuses the game applied the last time (SaveObserver).
                var seen = SaveObserver.Lookup(target, save, ability);
                if (seen != null)
                {
                    if (seen.AutoPass) return 0f;
                    bonus += seen.Delta;
                }
                // ★ v0.3.18 (AA-4): Persistent - a passed save is rolled again (AbilityEffectRunAction,
                // ContextActionSavingThrow): the target resists only by passing both.
                bool persistent = false;
                try { persistent = allowPersistent && ability.HasMetamagic(Metamagic.Persistent); }
                catch { }
                return ValueModel.SpellSaveFailChance(dc, bonus, persistent);
            }
            catch
            {
                return 0.5f;
            }
        }

        /// <summary>
        /// ★ v0.3.21: the hit points <paramref name="buff"/>'s poison (BuffPoisonStatDamage) is expected to take from
        /// <paramref name="target"/> within <paramref name="maxRounds"/>: the dice once when it lands (OnActivate), then each
        /// round a save against the ability's DC, damage on a failure, until it was saved SuccesfullSaves times or Ticks rounds
        /// passed (ITickEachRound.OnNewRound). Constitution: two points are one hit point per Hit Die.
        /// ★ v0.3.28 test 13: every score, as the share of it the doses take of the hit points left (a score taken below 1
        /// kills: ValueModel.AbilityDamageEquivalent) - for Constitution the larger of the two readings; nothing for a score the
        /// target is immune to (AddImmunityToAbilityScoreDamage). Other scores counted as a plain debuff before.
        /// </summary>
        public static bool HasPoisonStatDamage(Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff) =>
            buff != null && buff.GetComponent<Kingmaker.Designers.Mechanics.Buffs.BuffPoisonStatDamage>() != null;

        public static float PoisonHpLoss(AbilityData ability, Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff, UnitEntityData target,
                                         float maxRounds)
        {
            if (target == null || !HasPoisonStatDamage(buff)) return 0f;
            try
            {
                int dc = ParamsOf(ability)?.DC ?? 10;
                var byStat = new Dictionary<StatType, float>();
                foreach (var poison in Kingmaker.Blueprints.BlueprintExtenstions.GetComponents<Kingmaker.Designers.Mechanics.Buffs.BuffPoisonStatDamage>(buff))
                {
                    float each = Average(poison.Value) + poison.Bonus;
                    if (each <= 0f || AbilityDamageImmune(target, poison.Stat, false)) continue;
                    float fail = 1f;
                    switch (poison.SaveType)
                    {
                        case SavingThrowType.Fortitude: fail = Mathf.Clamp((dc - target.Stats.SaveFortitude.ModifiedValue - 1) / 20f, 0.05f, 0.95f); break;
                        case SavingThrowType.Reflex: fail = Mathf.Clamp((dc - target.Stats.SaveReflex.ModifiedValue - 1) / 20f, 0.05f, 0.95f); break;
                        case SavingThrowType.Will: fail = Mathf.Clamp((dc - target.Stats.SaveWill.ModifiedValue - 1) / 20f, 0.05f, 0.95f); break;
                    }
                    // A disease activates once on application and ticks at the blueprint's own interval.
                    int later = Math.Min(poison.Ticks - 1, ValueModel.PeriodicTicks(
                        buff.TickTime.TotalSeconds, buff.TickTime.TotalSeconds, double.PositiveInfinity,
                        Math.Max(0f, maxRounds - 1f) * ValueModel.RealTimeRoundSeconds));
                    float points = each * ValueModel.PoisonDoses(fail, Math.Max(0, later), poison.SuccesfullSaves);
                    byStat[poison.Stat] = (byStat.TryGetValue(poison.Stat, out float had) ? had : 0f) + points;
                }
                float hpLeft = Math.Max(0f, target.HPLeft), loss = 0f;
                foreach (var entry in byStat)
                {
                    float share = ValueModel.AbilityDamageEquivalent(entry.Value, AbilityScore(target, entry.Key), hpLeft);
                    if (entry.Key == StatType.Constitution)
                        share = Math.Max(share, entry.Value / 2f * Math.Max(1, target.Descriptor.Progression.CharacterLevel));
                    loss += share;
                }
                return Math.Min(loss, hpLeft);
            }
            catch
            {
                return 0f;
            }
        }

        public static float SpellResistancePass(UnitEntityData caster, UnitEntityData target, AbilityData ability)
        {
            if (target == null) return 1f;
            if (TryResistanceMemo(caster, target, ability, out float value)) return value;
            ResistanceReads++;
            try
            {
                var sr = HitChanceCalculator.CalculateSpellResistance(caster, target, ability);
                value = sr.IsImmune ? 0f : Mathf.Clamp01(sr.PenetrationChance);
            }
            catch
            {
                value = 1f;
            }
            StoreResistanceMemo(caster, target, ability, value);
            return value;
        }

        private struct RollKey : IEquatable<RollKey>
        {
            public UnitEntityData Caster, Target;
            public ItemEntityWeapon Weapon;
            public StatType? Stat;
            public Kingmaker.RuleSystem.AttackType? Against;
            public bool Equals(RollKey o) => ReferenceEquals(Caster, o.Caster) && ReferenceEquals(Target, o.Target) &&
                                             ReferenceEquals(Weapon, o.Weapon) && Stat == o.Stat && Against == o.Against;
            public override bool Equals(object o) => o is RollKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Caster?.GetHashCode() ?? 0;
                    h = h * 397 ^ (Target?.GetHashCode() ?? 0);
                    h = h * 397 ^ (Weapon?.GetHashCode() ?? 0);
                    h = h * 397 ^ (Stat.HasValue ? (int)Stat.Value + 1 : 0);
                    return h * 397 ^ (Against.HasValue ? (int)Against.Value + 1 : 0);
                }
            }
        }

        private static readonly Dictionary<RollKey, KeyValuePair<int, int>> Rolls = new Dictionary<RollKey, KeyValuePair<int, int>>();
        private static int s_RollFrame = -1;

        /// <summary>
        /// ★ v0.3.28 test 6: the attack bonus and AC of an ability's attack roll (the delivery weapon, its stat replacement and
        /// the AC it is made against: DeliveryWeapon), and the share that lands past concealment and mirror images. Read by
        /// the game's rules once a frame per caster, target and delivery: an archer's 50 blast variants share the bow's roll.
        /// </summary>
        internal static bool SpellAttackRoll(UnitEntityData caster, UnitEntityData target, AbilityData ability,
                                             out int attackBonus, out int armorClass, out float lands)
        {
            attackBonus = armorClass = 0;
            lands = 1f;
            if (caster == null || target == null || !DeliveryWeapon(caster, ability, out var weapon, out var stat, out var against)) return false;
            if (Time.frameCount != s_RollFrame) { Rolls.Clear(); s_RollFrame = Time.frameCount; }
            var key = new RollKey { Caster = caster, Target = target, Weapon = weapon, Stat = stat, Against = against };
            if (!Rolls.TryGetValue(key, out var roll))
            {
                int ab;
                using (stat.HasValue ? ContextData<AttackBonusStatReplacement>.Request().Setup(stat.Value) : null)
                    ab = Rulebook.Trigger(new RuleCalculateAttackBonus(caster, target, weapon, 0)).Result;
                int ac = Rulebook.Trigger(new RuleCalculateAC(caster, target, against ?? ModdedFirearms.AttackTypeOf(caster, target, weapon))).Result;
                Rolls[key] = roll = new KeyValuePair<int, int>(ab, ac);
            }
            attackBonus = roll.Key;
            armorClass = roll.Value;
            lands = LandsPastDefences(caster, target);
            return true;
        }

        // ★ v1.0.7: by wielder too. The "weapon" of a ray or a touch is made once and shared, and the range is the wielder's (Improved Critical).
        private static readonly Dictionary<(UnitEntityData Caster, ItemEntityWeapon Weapon), KeyValuePair<int, int>> CritStats =
            new Dictionary<(UnitEntityData, ItemEntityWeapon), KeyValuePair<int, int>>();
        private static int s_CritStatsFrame = -1;

        /// <summary>★ v0.3.28 test 6: a weapon's critical range and multiplier (RuleCalculateWeaponStats), once a frame.</summary>
        internal static void CriticalOf(UnitEntityData caster, ItemEntityWeapon weapon, out int range, out int multiplier)
        {
            if (Time.frameCount != s_CritStatsFrame) { CritStats.Clear(); s_CritStatsFrame = Time.frameCount; }
            if (!CritStats.TryGetValue((caster, weapon), out var crit))
            {
                var stats = Rulebook.Trigger(new RuleCalculateWeaponStats(caster, weapon));
                CritStats[(caster, weapon)] = crit = new KeyValuePair<int, int>(stats.CriticalRange, stats.CriticalMultiplier);
            }
            range = crit.Key;
            multiplier = crit.Value;
        }

        /// <summary>
        /// Chance an attack-roll spell (touch / ranged touch / weapon-delivered) hits.
        /// ★ v0.3.18 (C2): by the game's rules, as weapons are: the attack bonus with the delivery's own weapon (the ray or
        /// touch "weapon" of AbilityDeliverProjectile / AbilityDeliverTouch, the bow of an archer's blast) and its stat
        /// replacement (kinetic blasts by Dexterity, Intelligence domains), against the AC for that attack type
        /// (touch, ranged touch). The old estimate was base attack + Strength or Dexterity against a hand-made touch AC,
        /// without the bonuses the game's rule adds (Weapon Focus: Ray, buffs, flanking). It is kept as the fallback.
        /// </summary>
        public static float SpellAttackHitChance(UnitEntityData caster, UnitEntityData target, AbilityData ability)
        {
            if (s_MagusRoll?.Matches(ability, target) == true) return s_MagusRoll.Hit;
            try
            {
                if (SpellAttackRoll(caster, target, ability, out int ab, out int ac, out float lands))
                    // ★ v0.3.28 test 3: a ray or touch attack meets concealment and mirror images like a weapon's.
                    return Mathf.Clamp(HitProbability(ab, ac), 0.05f, 0.95f) * lands;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] spell attack roll {ability?.Name}: {ex.Message}");
            }
            try
            {
                return Mathf.Clamp(HitChanceCalculator.CalculateAbilityHitChance(caster, target, ability).HitChance, 0.05f, 0.95f) *
                       LandsPastDefences(caster, target);
            }
            catch
            {
                return 0.6f;
            }
        }

        /// <summary>
        /// ★ v0.3.18 (C2): the target cannot receive <paramref name="buff"/> from <paramref name="ability"/>: the game's
        /// buff immunities (RuleCanApplyBuff) - BuffDescriptorImmunity for the ability's descriptors (unless the caster
        /// has the feature that ignores it, or Mythic's reduce-resistances), and SpecificBuffImmunity for that buff. Read
        /// from the components the way the game decides, without triggering the rule (one of its handlers,
        /// BuffSubstitutionOnApply, applies other buffs). Spell immunity is the spell-resistance check
        /// (HitChanceCalculator.CalculateSpellResistance), condition immunity AbilityClassifier.HasCCImmunity.
        /// </summary>
        public static bool BuffImmune(UnitEntityData target, Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff, AbilityData ability)
        {
            if (target == null || buff == null || ability == null) return false;
            Kingmaker.Blueprints.Classes.Spells.SpellDescriptor parent;
            try { parent = ability.SpellDescriptor; }
            catch { return false; }
            if (BuffImmune(target, buff, ability.Caster?.Unit, parent)) return true;
            // ★ v1.0.6 review2: suppressed by the spell's school (the overload asks about the descriptors).
            try { return ability.SpellSchool != Kingmaker.Blueprints.Classes.Spells.SpellSchool.None && BuffSuppression.Blocks(target, buff, parent, ability.SpellSchool); }
            catch { return false; }
        }

        /// <summary>
        /// ★ v1.0.2 (v1.0.1 playtest): the same game rule (RuleCanApplyBuff: BuffDescriptorImmunity, SpecificBuffImmunity) for a
        /// buff applied under a context whose descriptor is <paramref name="parentDescriptor"/> - a live area's context for the
        /// buff it gives those inside (AbilityAreaEffectBuff.TryApplyBuff: the buff's context is a child of the area's).
        /// </summary>
        public static bool BuffImmune(UnitEntityData target, Kingmaker.UnitLogic.Buffs.Blueprints.BlueprintBuff buff, UnitEntityData caster,
                                      Kingmaker.Blueprints.Classes.Spells.SpellDescriptor parentDescriptor)
        {
            if (target == null || buff == null) return false;
            try
            {
                // ★ v1.0.2: Mythic "reduce resistances" bypasses the descriptor immunities only (BuffDescriptorImmunity.IsImmune),
                // not SpecificBuffImmunity.
                bool pierces = caster != null && (bool)caster.State.Features.MythicReduceResistances;
                // ★ v0.3.18 (review): the buff's own descriptor too - the game asks with the buff's context, whose
                // descriptor is its parent's (the ability's) and the buff's SpellDescriptorComponent (MechanicsContext):
                // Demoralize's Shaken carries Fear only on the buff.
                var descriptor = parentDescriptor |
                                 (Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.Blueprints.Classes.Spells.SpellDescriptorComponent>(buff)?.Descriptor.Value
                                  ?? Kingmaker.Blueprints.Classes.Spells.SpellDescriptor.None);
                // ★ v1.0.2: TTT's patch of BuffDescriptorImmunity.IsImmune leaves out the descriptors its ignore part lists.
                var ignored = ModdedBuffImmunity.IgnoredDescriptors(target);
                foreach (var component in BuffImmunities(target))
                {
                    int modded = ModdedBuffImmunity.KindOf(component);
                    if (modded != 0)
                    {
                        if (ModdedBuffImmunity.Refuses(component, modded, target, caster, descriptor, ignored)) return true;
                        continue;
                    }
                    if (component is Kingmaker.UnitLogic.FactLogic.BuffDescriptorImmunity byDescriptor)
                    {
                        if (pierces) continue;
                        if (((byDescriptor.Descriptor.Value & ~ignored) & descriptor) == 0) continue;
                        if (byDescriptor.IgnoreFeature != null && caster != null && caster.Descriptor.HasFact(byDescriptor.IgnoreFeature)) continue;
                        if (byDescriptor.CheckFact && (caster == null || !caster.Descriptor.HasFact(byDescriptor.FactToCheck))) continue;
                        return true;
                    }
                    if (component is Kingmaker.UnitLogic.FactLogic.SpecificBuffImmunity specific && specific.Buff == buff)
                    {
                        bool alignment = caster == null ? specific.Alignment == Kingmaker.Enums.AlignmentComponent.None
                                                        : Kingmaker.Enums.AlignmentExtension.HasComponent(caster.Descriptor.Alignment.ValueRaw, specific.Alignment);
                        bool casterFact = !(HarmonyLib.Traverse.Create(specific).Field("m_CheckCasterFact").GetValue<bool>()) ||
                                          (caster != null && caster.Descriptor.HasFact(
                                              HarmonyLib.Traverse.Create(specific).Field("m_FactToCheck").GetValue<Kingmaker.Blueprints.BlueprintUnitFactReference>()?.Get()));
                        if (alignment && casterFact) return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Math] buff immunity {buff.name} on {target.CharacterName}: {ex.Message}");
            }
            // ★ v1.0.6 review2 (player report): or it would arrive suppressed and do nothing (Delay Poison against Corruptor).
            return BuffSuppression.Blocks(target, buff, parentDescriptor, Kingmaker.Blueprints.Classes.Spells.SpellSchool.None);
        }

        private static readonly Dictionary<string, KeyValuePair<int, List<Kingmaker.Blueprints.BlueprintComponent>>> ImmunityComponents =
            new Dictionary<string, KeyValuePair<int, List<Kingmaker.Blueprints.BlueprintComponent>>>();

        /// <summary>The unit's active buff-immunity components, gathered once per frame (a decision asks for every ability and buff).</summary>
        private static List<Kingmaker.Blueprints.BlueprintComponent> BuffImmunities(UnitEntityData unit)
        {
            int frame = Time.frameCount;
            if (ImmunityComponents.TryGetValue(unit.UniqueId, out var cached) && cached.Key == frame) return cached.Value;
            var list = new List<Kingmaker.Blueprints.BlueprintComponent>();
            foreach (var fact in unit.Facts.List)
            {
                var components = fact?.Blueprint?.ComponentsArray;
                if (components == null || !fact.Active) continue;
                foreach (var component in components)
                    if (component is Kingmaker.UnitLogic.FactLogic.BuffDescriptorImmunity ||
                        component is Kingmaker.UnitLogic.FactLogic.SpecificBuffImmunity ||
                        ModdedBuffImmunity.KindOf(component) != 0)
                        list.Add(component);
            }
            if (ImmunityComponents.Count > 256) ImmunityComponents.Clear();
            ImmunityComponents[unit.UniqueId] = new KeyValuePair<int, List<Kingmaker.Blueprints.BlueprintComponent>>(frame, list);
            return list;
        }

        /// <summary>One item of each delivery weapon blueprint, made the way the game makes it for each cast.</summary>
        private static readonly Dictionary<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, ItemEntityWeapon> DeliveryWeapons =
            new Dictionary<Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon, ItemEntityWeapon>();

        /// <summary>
        /// ★ v0.3.18: the weapon the game makes the spell's attack roll with (AbilityDeliverProjectile.Deliver /
        /// AbilityDeliverTouch.Deliver), and the attack stat it uses instead of the weapon's own when it says so.
        /// </summary>
        /// <remarks>★ v0.3.18 (review): <paramref name="attackType"/> - the AC the roll is made against: a kinetic archer's
        /// blast shoots the bow but against touch AC when the blast's own weapon is a ranged touch one
        /// (AbilityDeliverProjectile: AttackTypeReplacement = Touch).</remarks>
        private static bool DeliveryWeapon(UnitEntityData caster, AbilityData ability, out ItemEntityWeapon weapon, out StatType? stat,
                                           out Kingmaker.RuleSystem.AttackType? attackType)
        {
            weapon = null;
            stat = null;
            attackType = null;
            if (TacticalEngine.NativeRangedStrike(caster, ability))
            {
                weapon = caster.GetFirstWeapon();
                return weapon?.Blueprint.IsRanged == true;
            }
            var bp = SpellDelivery.AttackBlueprint(ability);
            if (bp == null) return false;
            var projectile = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityDeliverProjectile>(bp);
            if (projectile != null && projectile.NeedAttackRoll && !projectile.IsHandOfTheApprentice &&
                projectile.Type != Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Line &&
                projectile.Type != Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Cone)
            {
                if (Kingmaker.UnitLogic.Class.Kineticist.AbilityKineticist.IsArcherBlast(ability) &&
                    projectile.Type == Kingmaker.UnitLogic.Abilities.Components.AbilityProjectileType.Simple)
                {
                    weapon = caster.Body?.PrimaryHand?.MaybeWeapon;
                    if (projectile.Weapon?.Type?.AttackType == Kingmaker.RuleSystem.AttackType.RangedTouch)
                        attackType = Kingmaker.RuleSystem.AttackType.Touch;
                }
                else weapon = Made(projectile.Weapon);
                if (projectile.ReplaceAttackRollBonusStat)
                    stat = (bool)caster.State.Features.DomainsByIntelligenceFeature ? StatType.Intelligence : projectile.AttackRollBonusStat;
                return weapon != null;
            }
            var touch = Kingmaker.Blueprints.BlueprintExtenstions.GetComponent<Kingmaker.UnitLogic.Abilities.Components.AbilityDeliverTouch>(bp);
            if (touch?.TouchWeapon != null)
            {
                // AbilityDeliverTouch.Deliver uses the native ray weapon for an actually active Reach cast.
                weapon = Made(SpellDelivery.IsReachTouch(ability)
                    ? Kingmaker.Blueprints.Root.BlueprintRoot.Instance.SystemMechanics.RayWeapon : touch.TouchWeapon);
                return weapon != null;
            }
            return false;
        }

        internal static ItemEntityWeapon Made(Kingmaker.Blueprints.Items.Weapons.BlueprintItemWeapon blueprint)
        {
            if (blueprint == null) return null;
            if (!DeliveryWeapons.TryGetValue(blueprint, out var item))
                DeliveryWeapons[blueprint] = item = blueprint.CreateEntity<ItemEntityWeapon>();
            return item;
        }

        /// <summary>Use Magic Device success chance for items that need it (1 otherwise).</summary>
        public static float UseMagicDeviceChance(AbilityData ability, UnitEntityData unit)
        {
            try
            {
                int? dc = ability.UseMagicDeviceDC;
                if (!dc.HasValue) return 1f;
                if (!unit.Descriptor.HasUMDSkill) return 0f;
                int effectiveDc = RuleSkillCheck.AdjustDCByDifficulty(dc.Value, out _);
                int skill = (bool)unit.State.Features.FoolMagicFeature
                    ? SafeStat(unit.Stats.SkillPersuasion)
                    : SafeStat(unit.Stats.ActualSkillUseMagicDevice);
                return ValueModel.SkillCheckChance(skill, effectiveDc);
            }
            catch
            {
                return 1f;
            }
        }

        #endregion

        #region Threat

        /// <summary>
        /// ★ v0.3.21 (gaps): how much of a shadow spell (a Shadow Evocation / Conjuration copy: AbilityData.ShadowSpellSettings)
        /// is real for <paramref name="target"/>. It disbelieves on a passed Will save against the spell's DC; then damage is cut
        /// to the shadow factor and any other effect lands with that chance (MechanicsContext.TryAffectByShadow,
        /// ShadowSpellLogicExtension). 1 for any other ability; with no target (a shadow summon's worth) an even save:
        /// half real, half at the factor.
        /// </summary>
        public static float ShadowShare(AbilityData ability, UnitEntityData target) => ShadowShare(ability, target, 0);

        /// <summary>A shadow copy's disbelief save uses the same actual boosted DC as its ordinary save.</summary>
        internal static float ShadowShare(AbilityData ability, UnitEntityData target, int dcBonus) =>
            ShadowShare(ability, target, dcBonus, ShadowRealityFactor(ability));

        private static float ShadowRealityFactor(AbilityData ability)
        {
            try
            {
                var shadow = ability?.ShadowSpellSettings;
                if (shadow?.Factor == null) return 1f;
                return Mathf.Clamp01(shadow.Factor.GetInt(ability.Caster?.Unit) / 100f);
            }
            catch
            {
                return 1f;
            }
        }

        private static float ShadowShare(AbilityData ability, UnitEntityData target, int dcBonus, float reality)
        {
            if (reality <= 0f || reality >= 1f) return 1f;
            // ★ v0.3.30 competence2: the disbelief save is never re-rolled for Persistent (TryAffectByShadow).
            float fail = target != null ? SaveFailChance(ability, SavingThrowType.Will, target, dcBonus, allowPersistent: false) : 0.5f;
            return ValueModel.ShadowEffectFactor(fail, reality);
        }

        /// <summary>★ v0.3.21 (gaps): the unit regenerates (AddEffectRegeneration: UnitPartRegeneration) - at 0 HP it only
        /// falls unconscious while its regeneration runs, and gets up again (UnitLifeController).</summary>
        public static bool Regenerates(UnitEntityData unit)
        {
            try { return (unit?.Get<Kingmaker.UnitLogic.Parts.UnitPartRegeneration>()?.Items.Count ?? 0) > 0; }
            catch { return false; }
        }

        /// <summary>
        /// ★ v0.3.21 (gaps): damage of these kinds stops <paramref name="target"/>'s regeneration for a round - the game's
        /// test (AddEffectRegeneration.OnEventDidTrigger): an energy, alignment or material it names, or a magic weapon when it
        /// says so; never an unremovable one. Then 0 HP is death.
        /// </summary>
        public static bool EndsRegenerationOf(UnitEntityData target, IEnumerable<Kingmaker.RuleSystem.Rules.Damage.DamageTypeDescription> types,
                                              bool magicWeapon, IEnumerable<Kingmaker.Enums.Damage.DamageAlignment> alignments)
        {
            try
            {
                var part = target?.Get<Kingmaker.UnitLogic.Parts.UnitPartRegeneration>();
                if (part == null || part.Items.Count == 0) return false;
                var list = types?.Where(t => t != null).ToList() ?? new List<Kingmaker.RuleSystem.Rules.Damage.DamageTypeDescription>();
                var aligned = (alignments ?? Enumerable.Empty<Kingmaker.Enums.Damage.DamageAlignment>()).ToList();
                foreach (var item in part.Items)
                {
                    var c = item.Component;
                    if (c == null || c.Unremovable) continue;
                    if (c.CancelByMagicWeapon && magicWeapon) return true;
                    foreach (var t in list)
                    {
                        if (t.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Energy && c.CancelDamageEnergyTypes.Contains(t.Energy)) return true;
                        // Materials and alignments are flags (cold iron and silver at once): any one of them counts.
                        if (t.Type == Kingmaker.RuleSystem.Rules.Damage.DamageType.Physical &&
                            c.CancelDamageMaterials.Any(m => (t.Physical.Material & m) != 0)) return true;
                        if (c.CancelDamageAlignmentTypes.Any(a => (t.Common.Alignment & a) != 0)) return true;
                    }
                    if (aligned.Any(a => c.CancelDamageAlignmentTypes.Any(x => (a & x) != 0))) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>★ v0.3.21: the alignments a weapon's enchantments add to its damage (WeaponAlignment: holy, unholy...).</summary>
        private static IEnumerable<Kingmaker.Enums.Damage.DamageAlignment> WeaponAlignments(ItemEntityWeapon weapon)
        {
            var result = new List<Kingmaker.Enums.Damage.DamageAlignment>();
            try
            {
                foreach (var e in weapon.Enchantments)
                    foreach (var c in e.Blueprint.ComponentsArray ?? new Kingmaker.Blueprints.BlueprintComponent[0])
                        if (c is Kingmaker.Designers.Mechanics.Facts.WeaponAlignment wa) result.Add(wa.Alignment);
            }
            catch { }
            return result;
        }

        /// <summary>★ v0.3.21 (gaps): <paramref name="profile"/>'s damage stops <paramref name="target"/>'s regeneration
        /// (Fire Ball or Acid Arrow on a troll).</summary>
        public static bool AbilityEndsRegeneration(AbilityProfile profile, UnitEntityData target) =>
            profile != null && Regenerates(target) &&
            EndsRegenerationOf(target, profile.Damage.OfType<ContextActionDealDamage>().Select(d => d.DamageType), false, null);

        /// <summary>★ v0.3.9: cannot act right now (asleep, paralysed, stunned, helpless...).</summary>
        public static bool IsDisabled(UnitEntityData unit)
        {
            var state = unit?.Descriptor?.State;
            if (state == null) return false;
            return state.HasCondition(UnitCondition.Sleeping) || state.HasCondition(UnitCondition.Paralyzed) ||
                   state.HasCondition(UnitCondition.Stunned) || state.HasCondition(UnitCondition.Helpless) ||
                   state.HasCondition(UnitCondition.CantAct) || state.IsUnconscious;
        }

        /// <summary>★ v0.3.19 (test2): no enemy in the decision being made can act (set by TacticalEngine.BuildContext).</summary>
        internal static bool OnlyDisabledEnemiesLeft;

        /// <summary>
        /// Rough damage-per-round an enemy is worth removing. CR-based so it is stable and cheap; adjusted for enemies
        /// that are already disabled and for enemies currently attacking the party.
        /// </summary>
        public static float Threat(UnitEntityData enemy)
        {
            if (enemy == null) return 0f;
            float cr = 1f;
            try { cr = Math.Max(1, enemy.Blueprint?.CR ?? 1); } catch { }
            float threat = ValueModel.PerRound(cr);   // ★ v0.3.18: the shared worth per round (ValueModel)
            // ★ v0.3.20 (test4): the enemy's share of the fight by what it can do and did (EnemyThreat), 0.5..2.
            threat *= EnemyThreat.Share(enemy);

            if (IsDisabled(enemy)) threat *= 0.25f;

            try { if (enemy.CombatState.EngagedUnits.Count > 0) threat *= 1.2f; } catch { }
            return threat;
        }

        /// <summary>
        /// ★ v0.3.19 (test2): what taking this enemy down is worth: its <see cref="Threat"/>, but in full while every enemy
        /// left is disabled - the fight cannot end without them. A sleeping, entangled Dretch was the last enemy for four
        /// rounds while Camellia and Seelah found nothing worth doing. Only for the worth of damage and kills: the danger an
        /// enemy poses (incoming damage, attacks of opportunity) keeps the disabled discount.
        /// </summary>
        public static float TargetWorth(UnitEntityData enemy)
        {
            float threat = ControlWorth(enemy);
            if (OnlyDisabledEnemiesLeft && IsDisabled(enemy)) threat *= 4f;
            // ★ v0.5.0 roadmap (Batch 7A): killing an enemy that has swallowed (UnitPartSwallowWhole.HandleUnitDeath
            // -> SpitOut) or is grappling/pinning a conscious party ally immediately frees that ally. Added only to
            // TargetWorth (damage/kills), not ControlWorth (disabling a monster does not spit out swallowed allies).
            return threat + HeldAllyRescueBonus(enemy);
        }

        /// <summary>
        /// ★ v0.3.20 (test4): what holding this enemy (control, a debuff, a maneuver) or taking it down is worth: its
        /// <see cref="Threat"/>, more while the ally it attacks may drop to it this round (EnemyThreat.Urgency, 1..1.5). Not
        /// for the danger it poses (incoming damage): the drop chance is already that danger's consequence.
        /// </summary>
        public static float ControlWorth(UnitEntityData enemy) =>
            ValueModel.NonHitPointRemovalWorth(Threat(enemy), EnemyThreat.NonHitPointHarm(enemy), enemy != null && IsDisabled(enemy)) * EnemyThreat.Urgency(enemy);

        #endregion
    }
}
