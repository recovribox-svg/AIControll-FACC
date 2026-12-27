using System;
using Kingmaker.Blueprints;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Abilities.Components.TargetCheckers;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.3 (user report 14): Breath of Life was read as a heal and nothing else. It was cast on hurt allies and never on
    // one that had just died, the thing only it can do: for a round or two after a companion's death the game lets it heal the
    // body, and if that brings the hit points back above -Constitution the companion lives (ContextActionBreathOfLife,
    // AbilityTargetBreathOfLife's RecentlyDeadBuff). It needs no diamond, so it does not wait for the "combat resurrection"
    // switch. On the living it is held back a little while it is the caster's last way to do that.
    public static partial class TacticalEngine
    {
        /// <summary>The dead ally can still be brought back by this ability (its own target check, body and time window).</summary>
        private static bool CanTakeLastBreath(AbilityData ability, UnitEntityData caster, UnitEntityData dead)
        {
            if (dead?.Descriptor?.State == null || !dead.Descriptor.State.IsDead) return false;
            var check = ability?.Blueprint?.GetComponent<AbilityTargetBreathOfLife>();
            try { return check != null && check.IsTargetRestrictionPassed(caster, dead); } catch { return false; }
        }

        private static float ScoreLastBreath(TacticalContext ctx, AbilityData ability, AbilityProfile profile, UnitEntityData dead, out string why)
        {
            why = "too late or too far gone";
            if (!MayHeal(ctx.Settings, ctx.Unit, dead)) { why = "does not heal allies"; return 0f; }
            var action = profile.LastBreath;
            if (action?.Value == null || !CanTakeLastBreath(ability, ctx.Unit, dead) ||
                profile.AppliesTo(action, ability, dead) == EffectApplies.No) return 0f;
            float mean = CombatMath.RolledValue(ability, dead, action.Value, out float spread);
            if (!(mean > 0f)) return 0f;
            float left = dead.HPLeft;
            float chance = ResurrectionRules.LastBreathChance(left, dead.Stats.Constitution.ModifiedValue, mean, spread);
            if (!(chance > 0.05f)) { why = $"{left:0} HP, heals about {mean:0}"; return 0f; }
            // Alive again it needs no raising after the fight; on its feet it also fights on, if it stays up.
            float standing = ResurrectionRules.LastBreathChance(left, 0f, mean, spread);
            float worth = AllyWorth(ctx, dead) * 0.6f * chance;
            if (standing > 0f)
                worth += standing * ReviveStaysUp(ctx, dead, Math.Max(1f, left + mean)) *
                         ValueModel.ReviveWorth(Level(dead), RoundsInFight(ctx, dead), IsSummon(dead));
            why = $"brings back, {chance:P0}";
            return worth * RoleWeight(ctx, RoleCategory.Heal);
        }

        /// <summary>The last castable copy of the spell is worth a little more than its hit points to the living.</summary>
        private static float LastBreathReserve(TacticalContext ctx, AbilityData ability, AbilityProfile profile)
        {
            if (profile.LastBreath == null || ctx.Difficulty < 0.3f || ctx.Settings.NoAllyHealing) return 1f;
            try { return ability.GetAvailableForCastCount() == 1 ? ResurrectionRules.LastBreathReserve : 1f; } catch { return 1f; }
        }
    }
}
