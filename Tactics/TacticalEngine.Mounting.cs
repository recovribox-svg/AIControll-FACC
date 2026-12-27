// ★ v1.0.3 review4 (feedback brief 2, items 3 and 4): getting on the unit's own mount. The worth of doing it in a fight is
// MountRules; out of combat it is the character setting "Mount up outside fights" (GameInterface/MountKeeper.cs).
//
// The order is the game's own: the hidden ability behind the Saddle Up toggle (ActivatableAbility.SelectTargetAbility), a move
// action by touch. Its restrictions decide who may ride what: the unit's own companion, larger than the rider, neither
// polymorphed, conscious and not helpless; UnitPartRider adds the area's own ban (DisableMountRiding).
using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>Rider → the round it last tried to mount, this fight.</summary>
        private static readonly Dictionary<string, int> s_MountTries = new Dictionary<string, int>(StringComparer.Ordinal);
        private static int s_MountFight = -1;

        /// <summary>The unit's Saddle Up toggle; null when it has none.</summary>
        internal static ActivatableAbility MountToggle(UnitEntityData unit)
        {
            var blueprint = Game.Instance?.BlueprintRoot?.SystemMechanics?.MountAbility;
            if (blueprint == null || unit?.ActivatableAbilities == null) return null;
            foreach (var toggle in unit.ActivatableAbilities.RawFacts)
                if (toggle?.Blueprint == blueprint) return toggle;
            return null;
        }

        /// <summary>
        /// The order that puts <paramref name="unit"/> on its own mount and the mount it would ride, both null unless the game
        /// allows it now. No distance test.
        /// </summary>
        internal static AbilityData MountOrder(UnitEntityData unit, ActivatableAbility toggle, out UnitEntityData mount)
        {
            mount = null;
            var state = unit?.Descriptor?.State;
            if (state == null || toggle?.SelectTargetAbility == null || unit.RiderPart != null || toggle.IsOn || !toggle.IsAvailable ||
                !state.CanAct || state.HasCondition(UnitCondition.DisableMountRiding) || state.Prone.Active) return null;
            var order = toggle.SelectTargetAbility.Data;
            if (order == null || !order.IsAvailableForCast) return null;
            foreach (var entry in unit.Pets)
            {
                var pet = entry.Entity;
                if (pet?.View == null || !pet.IsInGame || pet.SaddledPart != null || pet.Descriptor.State.Prone.Active ||
                    unit.IsEnemy(pet) || !order.CanTarget(new TargetWrapper(pet))) continue;
                mount = pet;
                return order;
            }
            return null;
        }

        /// <summary>Getting on the mount beside the unit, when <see cref="MountRules"/> says the move action is worth it.</summary>
        private static void AddMountCandidate(TacticalContext ctx, List<Candidate> list)
        {
            var unit = ctx.Unit;
            if (ctx.Mount != null || !ctx.HasMove || ctx.Permissions.MovementOnly || ctx.SurpriseRound || ctx.Enemies.Count == 0) return;
            var toggle = MountToggle(unit);
            if (toggle == null || CombatMemory.PlayerTouchedToggle(unit, toggle) || GameInterface.MountKeeper.PlayerGotOff(unit) ||
                UserAbilityPolicy.Blocks(unit, toggle)) return;
            if (s_MountFight != CombatMemory.Fight) { s_MountFight = CombatMemory.Fight; s_MountTries.Clear(); }
            if (s_MountTries.TryGetValue(unit.UniqueId, out int tried) && ctx.Round - tried < MountRules.RetryRounds) return;
            var order = MountOrder(unit, toggle, out var mount);
            if (order == null || !InRangeNow(unit, mount.Position, order.GetApproachDistance(mount), false)) return;

            var facts = new MountFacts
            {
                RiderHp = ctx.HpPct / 100f, MountHp = HpShare(mount),
                WasRiding = ctx.Settings.MountUpOutsideFights || GameInterface.MountKeeper.FellOffThisFight(unit),
                Engagers = ctx.Engagers.Count, ExpectedRounds = ctx.ExpectedRounds, RealTime = CombatMemory.IsRealTime,
                AllyWorth = AllyWorth(ctx, unit), PerRound = ValueModel.PerRound(Level(unit)),
                RiderPace = unit.CurrentSpeedMps * 6f, MountPace = mount.CurrentSpeedMps * 6f
            };
            var hand = unit.GetThreatHandMelee();
            facts.Melee = hand != null && !ctx.HasRangedWeapon && !PrefersBackline(ctx);
            float reach = hand?.Weapon == null ? 0f : hand.Weapon.AttackRange.Meters + unit.Corpulence;
            float nearest = float.MaxValue;
            foreach (var enemy in ctx.Enemies)
            {
                if (ctx.TurnedAllies.Contains(enemy) || CombatMath.IsDisabled(enemy)) continue;
                float gap = HorizontalDistance(unit.Position, enemy.Position) - enemy.Corpulence - reach;
                if (gap < nearest) nearest = gap;
                if (gap > 0.1f && mount.CombatState.IsEngage(enemy)) facts.MountFights = true;
            }
            if (nearest == float.MaxValue) return;
            facts.InReach = hand != null && nearest <= 0.1f;
            facts.Gap = Math.Max(0f, nearest);

            float worth = MountRules.Worth(facts, out var reason);
            if (reason == MountReason.None || worth < MinQuickValue) return;
            list.Add(new Candidate
            {
                // Like the weapon-set switch: it touches no enemy, and nothing is watched for an effect on a target.
                Kind = CandidateKind.WeaponSet, Slot = ActionSlot.Move, MountUp = mount, Value = worth, Key = "mount",
                Label = $"Mount {mount.CharacterName} " +
                        (reason == MountReason.BackInTheSaddle ? "(back in the saddle)"
                         : reason == MountReason.LongWay ? $"(the enemy is {facts.Gap:F0} m away)"
                         : $"(hurt or surrounded: {ctx.HpPct:F0}% on a mount at {facts.MountHp * 100f:F0}%)")
            });
        }

        private static float HpShare(UnitEntityData unit)
        {
            int max = unit.MaxHP;
            return max > 0 ? Math.Max(0f, unit.HPLeft / (float)max) : 0f;
        }

        /// <summary>The mounting command for a chosen option, or null with the reason; the ride is still allowed and in reach.</summary>
        private static UnitCommand MountCommand(UnitEntityData unit, Candidate c, out string failure)
        {
            failure = null;
            var order = MountOrder(unit, MountToggle(unit), out var mount);
            if (order == null || mount != c.MountUp) failure = "the mount can no longer be ridden";
            else if (!InRangeNow(unit, mount.Position, order.GetApproachDistance(mount), false)) failure = "the mount is out of reach";
            if (failure != null) return null;
            if (s_MountTries.Count < 64) s_MountTries[unit.UniqueId] = CombatMemory.Round;
            return new UnitUseAbility(order, new TargetWrapper(mount));
        }
    }
}
