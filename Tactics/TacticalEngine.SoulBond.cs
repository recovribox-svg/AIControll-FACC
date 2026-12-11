// ★ M4 follow-up (author request): a soul bond (Kalavakus' Enslave Soul), read by its mechanism (rules in SoulBondRules).
//
// Kalavakus_Ability_EnslaveSoul (a swift supernatural ability of the Kalavakus summons) was read as soft control plus a
// guessed buff: its stagger runs on a PASSED Will save (with a day's immunity to the bond), and its real payoff, on a failed
// save, is a permanent bond the generic reader cannot price - the bound enemy's weapon attacks on the caster take -6
// (AttackBonusAgainstFactOwner: only against a creature with the caster's own fact), so do its saves against the caster
// (SavingThrowBonusAgainstFact), and when the bond ends the caster heals 120 and is cleansed (the caster buff's Deactivated
// actions; the target buff's Deactivated removes it). One bond per caster (UniqueBuff): binding another enemy ends the old
// bond at once (UnitPartUniqueBuffs.NewBuff), so the heal comes now.
//
// The reader finds that shape in the ability's actions - a save whose failed branch binds the target (a target buff with a
// penalty against the caster's fact, and a caster buff whose end heals) and whose passed branch applies timed buffs - and
// nothing else. The value: on a failed save the attacks the bound enemy loses on the caster, what the save penalty adds to
// the caster's own save abilities, and the release heal (now when another bond ends, half of it for the bound enemy dying
// later); on a passed save the stagger. An enemy already bound or immune to it by this caster is worth nothing.
//
// ★ m4b review (played): the guard counts every creature with the caster's fact by the share of the bound enemy's attacks the
// drop model gives it; the release's cleanse (its removed effects and the stat damage it heals) is valued with its heal; a
// bond another caster already holds is not replaced (Stacking Ignore); binding another enemy costs the current bond.
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Designers.Mechanics.Facts;
using Kingmaker.Designers.EventConditionActionSystem.Actions;
using Kingmaker.ElementsSystem;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Blueprints;
using Kingmaker.UnitLogic.Abilities.Components;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics;
using Kingmaker.UnitLogic.Mechanics.Actions;
using Kingmaker.UnitLogic.Mechanics.Components;
using Kingmaker.UnitLogic.Mechanics.Conditions;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Blueprints.Classes.Spells;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>What a soul-bond ability does, read from its blueprint.</summary>
        internal sealed class SoulBond
        {
            internal SavingThrowType Save;
            /// <summary>The bond on the target, and the caster's fact its penalties are against.</summary>
            internal BlueprintBuff Bond;
            internal BlueprintUnitFact AgainstFact;
            internal int AttackPenalty, SavePenalty;
            /// <summary>The caster's buff whose end heals it, and that heal (simple dice).</summary>
            internal BlueprintBuff Release;
            internal float ReleaseHeal;
            /// <summary>
            /// ★ m4b review: what the release cleanses from the caster (the Release buff's Deactivated actions): named buffs
            /// (ContextActionRemoveBuff), buffs by spell descriptor (ContextActionRemoveBuffsByDescriptor) and stat damage
            /// (ContextActionHealStatDamage).
            /// </summary>
            internal readonly List<BlueprintBuff> CleanseBuffs = new List<BlueprintBuff>();
            internal SpellDescriptor CleanseDescriptors;
            internal readonly List<ContextActionHealStatDamage> CleanseStats = new List<ContextActionHealStatDamage>();
            /// <summary>On a passed save: the timed buffs and their rounds; the day-long immunity to the bond, if any.</summary>
            internal readonly List<KeyValuePair<BlueprintBuff, float>> PassBuffs = new List<KeyValuePair<BlueprintBuff, float>>();
            internal BlueprintBuff Immunity;
        }

        private static readonly Dictionary<BlueprintAbility, SoulBond> s_SoulBonds = new Dictionary<BlueprintAbility, SoulBond>();

        /// <summary>The soul bond <paramref name="blueprint"/> makes; null when it is not one.</summary>
        internal static SoulBond SoulBondOf(BlueprintAbility blueprint)
        {
            if (blueprint == null) return null;
            if (s_SoulBonds.TryGetValue(blueprint, out var known)) return known;
            SoulBond bond = null;
            try { bond = ReadSoulBond(blueprint); }
            catch (Exception ex) { Main.Verbose($"[SoulBond] {blueprint.name}: {ex.Message}"); }
            s_SoulBonds[blueprint] = bond;
            return bond;
        }

        private static SoulBond ReadSoulBond(BlueprintAbility blueprint)
        {
            var run = blueprint.GetComponent<AbilityEffectRunAction>();
            if (run?.Actions?.Actions == null) return null;
            BlueprintBuff immunity = null;
            ContextActionSavingThrow save = null;
            // The save is the whole effect, or the whole of a guard's true branch (enemy, not immune to this caster's bond).
            var actions = run.Actions.Actions;
            if (actions.Length == 1 && actions[0] is Conditional guard && (guard.IfFalse?.Actions?.Length ?? 0) == 0 &&
                guard.IfTrue?.Actions?.Length == 1)
            {
                foreach (var condition in guard.ConditionsChecker?.Conditions ?? Array.Empty<Condition>())
                    if (condition is ContextConditionHasBuffFromCaster from && from.Not) immunity = from.Buff;
                    else if (!(condition is ContextConditionIsEnemy enemyOnly) || enemyOnly.Not) return null;
                actions = guard.IfTrue.Actions;
            }
            if (actions.Length != 1 || (save = actions[0] as ContextActionSavingThrow) == null || save.Type == SavingThrowType.Unknown ||
                save.Actions?.Actions?.Length != 1 || !(save.Actions.Actions[0] is ContextActionConditionalSaved branches)) return null;
            var bond = new SoulBond { Save = save.Type, Immunity = immunity };
            foreach (var action in branches.Failed?.Actions ?? Array.Empty<GameAction>())
            {
                if (!(action is ContextActionApplyBuff apply) || apply.Buff == null) return null;
                if (apply.ToCaster)
                {
                    if (bond.Release != null) return null;
                    bond.Release = apply.Buff;
                    bond.ReleaseHeal = ReleaseHealOf(apply.Buff);
                    ReadReleaseCleanse(apply.Buff, bond);
                    continue;
                }
                if (bond.Bond != null) return null;
                bond.Bond = apply.Buff;
                foreach (var component in apply.Buff.ComponentsArray ?? Array.Empty<BlueprintComponent>())
                {
                    switch (component)
                    {
                        // The game adds AttackBonus x rank + Bonus; a buff has rank 1, and a Bonus other than a plain 0 is not read.
                        case AttackBonusAgainstFactOwner attack when !attack.Not && attack.AttackBonus < 0 &&
                                (attack.Bonus == null || attack.Bonus.ValueType == ContextValueType.Simple && attack.Bonus.Value == 0):
                            bond.AttackPenalty = attack.AttackBonus;
                            bond.AgainstFact ??= attack.CheckedFact;
                            break;
                        // Against any alignment of the caster only (Alignment None); x rank, 1 on a buff.
                        case SavingThrowBonusAgainstFact saves when saves.Value < 0 && saves.Alignment == Kingmaker.Enums.AlignmentComponent.None:
                            bond.SavePenalty = saves.Value;
                            bond.AgainstFact ??= saves.CheckedFact;
                            break;
                    }
                }
            }
            if (bond.Bond == null || bond.Release == null || bond.AgainstFact == null || bond.AttackPenalty == 0 && bond.SavePenalty == 0 ||
                !BondEndRemoves(bond.Bond, bond.Release)) return null;
            foreach (var action in branches.Succeed?.Actions ?? Array.Empty<GameAction>())
            {
                if (!(action is ContextActionApplyBuff apply) || apply.Buff == null || apply.ToCaster) return null;
                if (apply.Buff == immunity) continue;
                var duration = apply.DurationValue;
                if (apply.Permanent || duration == null || duration.Rate != DurationRate.Rounds ||
                    duration.DiceCountValue?.ValueType != ContextValueType.Simple || duration.BonusValue?.ValueType != ContextValueType.Simple) return null;
                float rounds = CombatMath.DiceAverage(new ContextDiceValue
                    { DiceType = duration.DiceType, DiceCountValue = duration.DiceCountValue, BonusValue = duration.BonusValue });
                bond.PassBuffs.Add(new KeyValuePair<BlueprintBuff, float>(apply.Buff, rounds));
            }
            return bond;
        }

        /// <summary>The bond's own end removes the caster buff (AddFactContextActions.Deactivated, ContextActionRemoveBuff to the caster).</summary>
        private static bool BondEndRemoves(BlueprintBuff bond, BlueprintBuff release)
        {
            foreach (var facts in bond.GetComponents<AddFactContextActions>())
                foreach (var action in facts.Deactivated?.Actions ?? Array.Empty<GameAction>())
                    if (action is ContextActionRemoveBuff remove && remove.ToCaster && remove.Buff == release) return true;
            return false;
        }

        /// <summary>The heal the caster buff's end gives (its Deactivated ContextActionHealTarget, simple dice).</summary>
        private static float ReleaseHealOf(BlueprintBuff release)
        {
            float heal = 0f;
            foreach (var facts in release.GetComponents<AddFactContextActions>())
                foreach (var action in facts.Deactivated?.Actions ?? Array.Empty<GameAction>())
                    if (action is ContextActionHealTarget target && target.Value?.DiceCountValue?.ValueType == ContextValueType.Simple &&
                        target.Value.BonusValue?.ValueType == ContextValueType.Simple)
                        heal += CombatMath.DiceAverage(target.Value);
            return heal;
        }

        /// <summary>
        /// ★ m4b review: what the caster buff's end cleanses. Its Deactivated actions run on the caster (the buff's owner and its
        /// context's caster alike); a removal limited to the caster's own buffs (OnlyFromCaster) removes nothing harmful.
        /// </summary>
        private static void ReadReleaseCleanse(BlueprintBuff release, SoulBond bond)
        {
            foreach (var facts in release.GetComponents<AddFactContextActions>())
                foreach (var action in facts.Deactivated?.Actions ?? Array.Empty<GameAction>())
                    switch (action)
                    {
                        case ContextActionRemoveBuff remove when remove.Buff != null && !remove.OnlyFromCaster:
                            bond.CleanseBuffs.Add(remove.Buff);
                            break;
                        case ContextActionRemoveBuffsByDescriptor byDescriptor:
                            bond.CleanseDescriptors |= byDescriptor.SpellDescriptor.Value;
                            break;
                        case ContextActionHealStatDamage stats:
                            bond.CleanseStats.Add(stats);
                            break;
                    }
        }

        /// <summary>
        /// ★ m4b review: what the release cleanses from <paramref name="caster"/> now - the harm of each effect it removes
        /// (Relief's HarmWorth, at most the caster's output over the horizon) and the stat damage it heals (Restoration's
        /// reading, the best of its actions).
        /// </summary>
        private static float ReleaseCleanseWorth(TacticalContext ctx, AbilityData ability, SoulBond bond, UnitEntityData caster)
        {
            if (caster?.Buffs == null || bond.CleanseBuffs.Count == 0 && bond.CleanseDescriptors == SpellDescriptor.None &&
                bond.CleanseStats.Count == 0) return 0f;
            float horizon = ReliefHorizon(ctx), harm = 0f;
            foreach (var buff in caster.Buffs.RawFacts)
            {
                if (buff?.Blueprint == null || buff.Blueprint == bond.Release) continue;
                bool removed = bond.CleanseBuffs.Contains(buff.Blueprint);
                if (!removed && bond.CleanseDescriptors != SpellDescriptor.None)
                {
                    try { removed = ((buff.MaybeContext?.SpellDescriptor ?? SpellDescriptor.None) & bond.CleanseDescriptors) != 0; }
                    catch { removed = false; }
                }
                if (removed) harm += HarmWorth(ctx, caster, buff, horizon);
            }
            float total = Math.Min(harm, AllyPerRound(caster) * horizon);
            if (bond.CleanseStats.Count > 0 && caster.Stats != null)
            {
                float worth = AllyWorth(ctx, caster), best = 0f;
                if (worth > 0f)
                    foreach (var stats in bond.CleanseStats)
                        best = Math.Max(best, ScoreStatDamageHeal(ability, stats, caster, worth));
                total += best;
            }
            return total;
        }

        /// <summary>
        /// What casting the soul bond on <paramref name="target"/> is worth now (SoulBondRules.Value); 0 with the reason when the
        /// target cannot be bound by this caster (not an enemy, already bound by it or by another caster whose bond the game
        /// keeps, immune for the day, under an enemy's control).
        /// </summary>
        private static float ScoreSoulBond(TacticalContext ctx, AbilityData ability, AbilityProfile profile, SoulBond bond,
                                           UnitEntityData target, out string why)
        {
            var unit = ctx.Unit;
            why = null;
            if (target == null || !unit.IsEnemy(target) || ctx.TurnedAllies.Contains(target)) { why = "binds enemies only"; return 0f; }
            // ★ m4b review (played): the second summoned Kalavakus bound a Babau the first one held; the game kept the first bond
            // (Stacking Ignore) and the cast did nothing.
            bool mine = HasBuffFrom(target, bond.Bond, unit);
            bool another = !mine && target.Buffs.GetBuff(bond.Bond) != null;
            if (SoulBondRules.AlreadyBound(mine, another, bond.Bond.Stacking == StackingType.Stack || bond.Bond.Stacking == StackingType.Replace))
            {
                why = mine ? "already bound" : "already bound by another caster: the game keeps that bond";
                return 0f;
            }
            if (bond.Immunity != null && HasBuffFrom(target, bond.Immunity, unit)) { why = "resisted it: immune for a day"; return 0f; }
            float saveFail = CombatMath.SaveFailChance(ability, bond.Save, target);
            float effect = CombatMath.EffectChance(unit, target, ability, profile, damage: false);
            float landed = saveFail > 0.01f ? Math.Min(1f, effect / saveFail) : 0f;
            float fail = landed * saveFail, pass = landed * (1f - saveFail);
            float rounds = Math.Min(Math.Max(1f, ctx.ExpectedRounds), 3f);
            float guard = BondGuard(ctx, bond, target, out int drawn);
            float saveSetup = BondSaveSetup(ctx, ability, bond, target);
            // The release: now when another bond of this caster ends with this one, later (a share) when the bound enemy dies.
            float release = ReleaseCleanseWorth(ctx, ability, bond, unit), cleanse = release;
            float missing = Math.Max(0f, unit.MaxHP - unit.HPLeft);
            float heal = Math.Min(bond.ReleaseHeal, missing);
            if (heal > 0f)
            {
                float gain = HealGain(ctx, ability, unit, heal, out _);
                if (gain > 0f) release += gain;
            }
            bool releasesNow = unit.Buffs.GetBuff(bond.Release) != null;
            float releaseNow = releasesNow ? release : 0f, releaseLater = releasesNow ? 0f : release;
            // ★ m4b review: one bond per caster (UniqueBuff) - binding this enemy ends the bond on the other one, and its guard.
            float lostBond = 0f;
            var held = CurrentBondTarget(unit, bond, target);
            if (held != null)
                lostBond = SoulBondRules.HoldWorth(BondGuard(ctx, bond, held, out _), rounds, BondSaveSetup(ctx, ability, bond, held));
            // On a passed save: the stagger (and any other timed control), unless the target is immune to it.
            float passControl = 0f;
            foreach (var pair in bond.PassBuffs)
            {
                if (CombatMath.BuffImmune(target, pair.Key, ability)) continue;
                passControl += CombatMath.ControlWorth(target) * AbilityProfile.ControlShareOf(pair.Key) * Math.Min(pair.Value, rounds);
            }
            float value = SoulBondRules.Value(fail, pass, guard, rounds, saveSetup, releaseNow, releaseLater, passControl, lostBond);
            why = $"soul bond: {fail:P0} bound (guard {guard:F1}/round from {drawn} of the bound side, save setup {saveSetup:F1}, " +
                  $"release {(releasesNow ? "now" : "later")} {release:F1} incl. cleanse {cleanse:F1}" +
                  (held != null ? $", ends the bond on {held.CharacterName} -{lostBond:F1}" : "") +
                  $"), {pass:P0} resisted (control {passControl:F1})";
            return value;
        }

        /// <summary>
        /// ★ m4b review: what the bond's attack penalty saves the bound side a round. The penalty is against every creature with
        /// the caster's fact (both summoned Kalavakus bear it), so each one counts for the share of the bound enemy's attacks it
        /// draws, by the drop model's choice of target (ValueModel.TargetChance: its reach first, else its wider zone).
        /// <paramref name="drawn"/>: how many of them. Without that reading - a swarm or unread enemy, or no one in its reach or
        /// zone - the caster's own share as before: all of it when engaged, one ally's share otherwise.
        /// </summary>
        private static float BondGuard(TacticalContext ctx, SoulBond bond, UnitEntityData enemy, out int drawn)
        {
            drawn = 0;
            if (bond.AttackPenalty >= 0 || enemy == null) return 0f;
            DropTable table = null;
            DropRow row = null;
            try
            {
                table = DropTableOf(ctx);
                foreach (var r in table.Rows)
                    if (r?.Enemy == enemy) { row = r; break; }
            }
            catch { row = null; }
            if (row != null && !row.Skip && row.Swarm == null && row.Weight != null && row.InReach != null && row.InZone != null &&
                (Settled(row.ReachSum) > 0f || Settled(row.ZoneSum) > 0f))
            {
                float guard = 0f;
                for (int i = 0; i < table.AllyCount; i++)
                {
                    var bearer = table.Allies[i];
                    if (bearer == null || !bearer.Descriptor.HasFact(bond.AgainstFact)) continue;
                    float share = ValueModel.TargetChance(row.InReach[i], Settled(row.ReachSum), row.InZone[i], Settled(row.ZoneSum),
                                                          row.Weight[i]);
                    if (!(share > 0f)) continue;
                    var est = CombatMath.EstimateWeaponAttack(enemy, bearer, full: true);
                    if (est == null || !(est.ExpectedDamage > 0f)) continue;
                    guard += SoulBondRules.GuardPerRound(est.ExpectedDamage, est.FirstHitChance, bond.AttackPenalty, share);
                    drawn++;
                }
                return guard;
            }
            var unit = ctx.Unit;
            if (!unit.Descriptor.HasFact(bond.AgainstFact)) return 0f;
            var own = CombatMath.EstimateWeaponAttack(enemy, unit, full: true);
            if (own == null || !(own.ExpectedDamage > 0f)) return 0f;
            bool engaged = HorizontalDistance(enemy.Position, unit.Position) <= own.Reach + enemy.Corpulence + unit.Corpulence + 0.5f;
            float aimed = engaged ? 1f : 1f / Math.Max(1, ctx.Allies.Count);
            drawn = 1;
            return SoulBondRules.GuardPerRound(own.ExpectedDamage, own.FirstHitChance, bond.AttackPenalty, aimed);
        }

        /// <summary>
        /// What the bond's save penalty adds to the caster's own save abilities against <paramref name="enemy"/> (the best this
        /// decision can use, by the game's DC).
        /// </summary>
        private static float BondSaveSetup(TacticalContext ctx, AbilityData ability, SoulBond bond, UnitEntityData enemy)
        {
            var unit = ctx.Unit;
            float saveSetup = 0f;
            if (bond.SavePenalty >= 0 || enemy == null || !unit.Descriptor.HasFact(bond.AgainstFact)) return 0f;
            foreach (var own in ctx.AllowedAbilities ?? (IEnumerable<AbilityData>)Array.Empty<AbilityData>())
            {
                if (own == null || own.Blueprint == ability.Blueprint || !own.IsAvailable) continue;
                var ownProfile = AbilityProfile.Get(own);
                if (ownProfile == null || ownProfile.Save == SavingThrowType.Unknown || ownProfile.ControlStrength == ControlStrength.None) continue;
                int dc = CombatMath.ParamsOf(own)?.DC ?? 0;
                int saveBonus = SaveOf(enemy, ownProfile.Save);
                if (dc <= 0 || saveBonus == int.MaxValue) continue;
                float gain = ValueModel.SaveFailChance(dc, saveBonus + bond.SavePenalty) - ValueModel.SaveFailChance(dc, saveBonus);
                saveSetup = Math.Max(saveSetup, gain * CombatMath.ControlWorth(enemy) * ControlShare(ownProfile.ControlStrength, false, false));
            }
            return saveSetup;
        }

        /// <summary>
        /// ★ m4b review: the living enemy the caster's bond holds now (UnitPartUniqueBuffs keeps one bond per caster and ends it
        /// when the caster binds another: NewBuff), other than <paramref name="target"/>.
        /// </summary>
        private static UnitEntityData CurrentBondTarget(UnitEntityData caster, SoulBond bond, UnitEntityData target)
        {
            try
            {
                var part = caster?.Get<UnitPartUniqueBuffs>();
                if (part?.Buffs == null) return null;
                foreach (var buff in part.Buffs)
                {
                    if (buff?.Blueprint != bond.Bond) continue;
                    var holder = buff.Owner?.Unit;
                    return holder != null && holder != target && !holder.Descriptor.State.IsDead ? holder : null;
                }
            }
            catch { }
            return null;
        }

        private static bool HasBuffFrom(UnitEntityData unit, BlueprintBuff buff, UnitEntityData caster)
        {
            if (unit?.Buffs == null || buff == null) return false;
            foreach (var active in unit.Buffs.RawFacts)
                if (active?.Blueprint == buff && active.MaybeContext?.MaybeCaster == caster) return true;
            return false;
        }
    }
}
