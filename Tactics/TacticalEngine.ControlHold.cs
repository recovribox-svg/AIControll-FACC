// ★ v1.0.3 (user feedback, issues 1 and 2): the rounds a control really holds an enemy, read from the buff's own re-save, and unique
// marks that stay where they are (ControlHoldRules).
using System;
using System.Collections.Generic;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.EntitySystem.Stats;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Buffs.Blueprints;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Mechanics.Actions;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The saving throw that ends a buff at each of its bearer's rounds.</summary>
        private sealed class RoundSave
        {
            /// <summary>A NewRound saving throw whose pass removes the buff; null when the condition itself re-saves.</summary>
            internal ContextActionSavingThrow Action;
            internal SavingThrowType Type;
        }

        private static readonly Dictionary<BlueprintBuff, RoundSave> RoundSaves = new Dictionary<BlueprintBuff, RoundSave>();

        /// <summary>
        /// The re-save of <paramref name="blueprint"/>, or null: AddFactContextActions / AddBuffActions NewRound with
        /// ContextActionRemoveSelf on a pass (Dominate Person, Command Undead, Hideous Laughter), or a condition that re-saves
        /// itself (BuffStatusCondition.SaveEachRound: Hold Person). Cached per blueprint.
        /// </summary>
        private static RoundSave RoundSaveOf(BlueprintBuff blueprint)
        {
            if (blueprint == null) return null;
            if (RoundSaves.TryGetValue(blueprint, out var save)) return save;
            try
            {
                foreach (var component in blueprint.ComponentsArray ?? Array.Empty<BlueprintComponent>())
                {
                    if (component is Kingmaker.Designers.Mechanics.Buffs.BuffStatusCondition status)
                    {
                        if (status.SaveEachRound && status.SaveType != SavingThrowType.Unknown)
                            save = save ?? new RoundSave { Type = status.SaveType };
                    }
                    else if (component is Kingmaker.UnitLogic.Mechanics.Components.AddFactContextActions facts)
                        foreach (var action in facts.NewRound?.Actions ?? Array.Empty<Kingmaker.ElementsSystem.GameAction>())
                            if (action is ContextActionSavingThrow throwing && throwing.Type != SavingThrowType.Unknown && EndsOnPass(throwing))
                                save = new RoundSave { Action = throwing, Type = throwing.Type };
                }
            }
            catch { save = null; }
            if (RoundSaves.Count > 1024) RoundSaves.Clear();
            RoundSaves[blueprint] = save;
            return save;
        }

        /// <summary>The chance <paramref name="target"/> ends <paramref name="buff"/> itself at a round start (0 without a re-save).</summary>
        private static float RoundSavePass(AbilityData ability, BlueprintBuff buff, UnitEntityData target)
        {
            var save = RoundSaveOf(buff);
            if (save == null) return 0f;
            int dcBonus = 0;
            if (save.Action != null && save.Action.HasCustomDC)
            {
                if (save.Action.CustomDC?.ValueType != Kingmaker.UnitLogic.Mechanics.ContextValueType.Simple) return 0f;   // unread: as before
                dcBonus = save.Action.CustomDC.Value - (CombatMath.ParamsOf(ability)?.DC ?? 10);
            }
            // Persistent is the cast's own save only; the buff's later saves are ordinary ones.
            return 1f - CombatMath.SaveFailChance(ability, save.Type, target, dcBonus, allowPersistent: false);
        }

        /// <summary>
        /// The rounds <paramref name="buff"/> is expected to hold <paramref name="enemy"/> within <paramref name="rounds"/>: its
        /// re-save each round, and for a take-over (ChangeFaction) only while the party still has other enemies.
        /// </summary>
        private static float ExpectedHold(TacticalContext ctx, AbilityData ability, BlueprintBuff buff, UnitEntityData enemy, float rounds)
        {
            if (buff == null || !(rounds > 0f)) return Math.Max(0f, rounds);
            if (TakesOver(buff) && !ctx.TurnedAllies.Contains(enemy))
            {
                float all = 0f, own = 0f;
                foreach (var e in ctx.Enemies)
                {
                    if (e == null || ctx.TurnedAllies.Contains(e)) continue;
                    float hp = Math.Max(0, e.HPLeft);
                    all += hp;
                    if (e == enemy) own = hp;
                }
                rounds = ControlHoldRules.TurnedRounds(rounds, ctx.ExpectedRounds, own, all);
            }
            float ends = RoundSavePass(ability, buff, enemy), wakes = WakesPerRound(buff, enemy);
            return ControlHoldRules.Held(rounds, wakes > 0f ? 1f - (1f - ends) * (1f - wakes) : ends);
        }

        /// <summary>
        /// ★ v1.0.3 (mods): the chance a round that the game's plain sleep ends by itself: a Perception check against its low DC
        /// (BuffSleeping.OnNewRound), so it seldom holds more than a round.
        /// </summary>
        private static float WakesPerRound(BlueprintBuff buff, UnitEntityData enemy)
        {
            if (!s_WakeDC.TryGetValue(buff, out int dc))
            {
                if (s_WakeDC.Count > 1024) s_WakeDC.Clear();
                try { dc = buff.GetComponent<Kingmaker.Designers.Mechanics.Buffs.BuffSleeping>()?.WakeupPerceptionDC ?? 0; } catch { dc = 0; }
                s_WakeDC[buff] = dc;
            }
            return dc > 0 ? ValueModel.SkillCheckChance(enemy?.Stats?.SkillPerception?.ModifiedValue ?? 0, dc) : 0f;
        }

        private static readonly Dictionary<BlueprintBuff, int> s_WakeDC = new Dictionary<BlueprintBuff, int>();

        /// <summary>The rounds the longest-holding of a cast's <paramref name="buffs"/> is expected to last.</summary>
        private static float ExpectedHold(TacticalContext ctx, AbilityData ability, List<BlueprintBuff> buffs, UnitEntityData enemy, float rounds)
        {
            if (buffs == null || buffs.Count == 0) return rounds;
            float best = 0f;
            foreach (var buff in buffs) best = Math.Max(best, ExpectedHold(ctx, ability, buff, enemy, rounds));
            return best;
        }

        private static readonly Dictionary<BlueprintBuff, bool> s_TakesOver = new Dictionary<BlueprintBuff, bool>();

        /// <summary>A buff that puts its bearer on its caster's side (ChangeFaction).</summary>
        internal static bool TakesOver(BlueprintBuff buff)
        {
            if (s_TakesOver.TryGetValue(buff, out bool takes)) return takes;
            try { takes = buff.GetComponent<ChangeFaction>() != null; } catch { takes = false; }
            if (s_TakesOver.Count > 1024) s_TakesOver.Clear();
            s_TakesOver[buff] = takes;
            return takes;
        }

        /// <summary>
        /// The rounds since this caster put its unique mark on <paramref name="holder"/> with this ability (null: not in this fight).
        /// </summary>
        private static int? RoundsSinceMarked(TacticalContext ctx, AbilityData ability, UnitEntityData holder)
        {
            int? last = CombatMemory.LastCastRound(ctx.Unit, ability, holder);
            return last.HasValue ? Math.Max(0, ctx.Round - last.Value) : (int?)null;
        }

        /// <summary>
        /// ★ v1.0.3 (issue 2): a unique mark whose effect the AI cannot price (Cavalier's Challenge, Know Your Enemy) and that this
        /// caster still has on another enemy able to fight. False with <paramref name="note"/> when it should stay there. Each
        /// enemy without a copy looked unmarked, so a free mark hopped to the next enemy at every decision.
        /// </summary>
        private static bool UnreadMarkMayMove(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData target, out string note)
        {
            note = null;
            foreach (var buff in profile.TargetBuffs)
            {
                if (!IsUniqueBuff(buff)) continue;
                var holder = OwnMarkHolder(ctx, buff);
                if (holder == null) continue;
                if (holder == target) { note = "already marked"; return false; }
                float gain = ControlHoldRules.MarkMoveGain(CostsNothing(ability), CombatMath.ControlWorth(target), CombatMath.ControlWorth(holder),
                                                           RoundsSinceMarked(ctx, ability, holder));
                if (gain > 0f) continue;
                note = $"{holder.CharacterName} is still marked";
                return false;
            }
            return true;
        }
    }
}
