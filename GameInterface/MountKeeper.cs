// ★ v1.0.3 review4 (feedback brief 2, item 4): who fell off a mount, who got off on the player's order, and the character setting
// "Mount up outside fights".
//
// The game takes a rider off whenever it or its mount goes down, falls prone, is swallowed, drops into a pit or changes size, and
// at a rest, and never puts it back. With the setting on, the character mounts again once the party has stood still and idle for a
// moment outside combat. It asks the game's own rules (TacticalEngine.MountOrder), so where mounts are not allowed nothing is
// ordered, and it never replaces an order. A character the player dismounts stays on foot until the player mounts it again or the
// party enters another area.
using System;
using System.Collections.Generic;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.ActivatableAbilities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using Kingmaker.Utility;
using CompanionAI_Pathfinder.Tactics;
using UnityEngine;

namespace CompanionAI_Pathfinder.GameInterface
{
    public sealed class MountKeeper : IUnitMountHandler
    {
        private sealed class Attempt
        {
            public UnitCommand Command;
            public int Failures;
            public float RetryAt;
        }

        /// <summary>The farthest a mount is fetched from, in metres: beside the party, not across the map.</summary>
        private const float MaxWalk = 10f;
        private const float IdleSeconds = 1.5f;

        private static MountKeeper _instance;
        private static readonly Dictionary<string, int> FellOff = new Dictionary<string, int>(StringComparer.Ordinal);
        private static readonly HashSet<string> OnFootByPlayer = new HashSet<string>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Attempt> Attempts = new Dictionary<string, Attempt>(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> IdleSince = new Dictionary<string, float>(StringComparer.Ordinal);
        private static Kingmaker.Blueprints.Area.BlueprintArea _area;

        public static void Subscribe()
        {
            if (_instance != null) return;
            _instance = new MountKeeper();
            EventBus.Subscribe(_instance);
        }

        public static void Unsubscribe()
        {
            if (_instance == null) return;
            EventBus.Unsubscribe(_instance);
            _instance = null;
        }

        public void HandleUnitMount(UnitEntityData unit, UnitEntityData mount)
        {
            if (unit == null) return;
            OnFootByPlayer.Remove(unit.UniqueId);
            FellOff.Remove(unit.UniqueId);
            Attempts.Remove(unit.UniqueId);
        }

        public void HandleUnitDismount(UnitEntityData unit, UnitEntityData mount)
        {
            if (unit == null || !unit.IsPlayerFaction || !(Game.Instance?.Player?.IsInCombat ?? false)) return;
            if (FellOff.Count < 64) FellOff[unit.UniqueId] = CombatMemory.Fight;
        }

        /// <summary>The unit rode in this fight and came off without the player's order.</summary>
        internal static bool FellOffThisFight(UnitEntityData unit) =>
            unit != null && FellOff.TryGetValue(unit.UniqueId, out int fight) && fight == CombatMemory.Fight && !PlayerGotOff(unit);

        internal static bool PlayerGotOff(UnitEntityData unit) => unit != null && OnFootByPlayer.Contains(unit.UniqueId);

        /// <summary>The player clicked a toggle (PlayerTogglePatch): Saddle Up going off is the player's dismount.</summary>
        internal static void NotePlayerToggle(UnitEntityData unit, ActivatableAbility toggle)
        {
            if (unit == null || toggle?.Blueprint == null || toggle.Blueprint != Game.Instance?.BlueprintRoot?.SystemMechanics?.MountAbility) return;
            if (toggle.IsOn) OnFootByPlayer.Remove(unit.UniqueId);
            else OnFootByPlayer.Add(unit.UniqueId);
        }

        /// <summary>Called every half second outside the engine's own ticks. Costs a settings lookup per character when nobody
        /// uses the setting.</summary>
        internal static void MountUpOutOfCombat()
        {
            var party = Game.Instance?.Player?.Party;
            if (party == null) return;
            bool open = false;
            foreach (var unit in party)
            {
                if (unit == null || PureMagePolicy.SettingsFor(unit)?.MountUpOutsideFights != true) continue;
                if (!open)
                {
                    if (!Ready()) return;
                    open = true;
                }
                try { MountUp(unit); }
                catch (Exception ex) { Main.Verbose($"[Mounted] {unit.CharacterName}: not mounted: {ex.Message}"); }
            }
        }

        private static bool Ready()
        {
            if (RealTimeController.OutOfCombatModeBlock() != null || TurnBased.Controllers.CombatController.IsInTurnBasedCombat() ||
                Kingmaker.Armies.TacticalCombat.TacticalCombatHelper.IsActive) return false;
            var area = Game.Instance.CurrentlyLoadedArea;
            if (area != _area)
            {
                _area = area;
                OnFootByPlayer.Clear();
                Attempts.Clear();
                IdleSince.Clear();
            }
            return !RealTimeController.PartyOnTheMove();
        }

        private static void MountUp(UnitEntityData unit)
        {
            string id = unit.UniqueId;
            float now = Time.time;
            if (unit.RiderPart != null || unit.IsInCombat || GameAPI.HasPendingCommands(unit)) { IdleSince.Remove(id); return; }
            if (!IdleSince.TryGetValue(id, out float since)) { IdleSince[id] = now; return; }
            if (now - since < IdleSeconds || OnFootByPlayer.Contains(id)) return;

            Attempts.TryGetValue(id, out var attempt);
            if (attempt?.Command != null)
            {
                // The order ended and the unit is still on foot (HandleUnitMount forgets the attempt otherwise).
                attempt.Command = null;
                attempt.Failures++;
                attempt.RetryAt = now + MountRules.Backoff(attempt.Failures);
                if (attempt.Failures >= MountRules.MaxFailures)
                    Main.Log($"[Mounted] {unit.CharacterName}: could not mount {attempt.Failures} times - left on foot until the next area");
            }
            if (attempt != null && (attempt.Failures >= MountRules.MaxFailures || now < attempt.RetryAt)) return;

            var toggle = TacticalEngine.MountToggle(unit);
            // ★ v1.0.8 review2: with Buff It 2 The Limit told to end Saddle Up after fights, the player wants them on foot.
            if (toggle == null || UserAbilityPolicy.Blocks(unit, toggle) || ModInterop.BuffItEndsAfterFight(unit, toggle)) return;
            var order = TacticalEngine.MountOrder(unit, toggle, out var mount);
            if (order == null || GameAPI.HasPendingCommands(mount) ||
                TacticalEngine.HorizontalDistance(unit.Position, mount.Position) > MaxWalk) return;
            var command = new UnitUseAbility(order, new TargetWrapper(mount));
            unit.Commands.Run(command);
            if (attempt == null) Attempts[id] = attempt = new Attempt();
            attempt.Command = command;
            IdleSince.Remove(id);
            Main.Log($"[Mounted] {unit.CharacterName}: mounts {mount.CharacterName} (character setting)");
        }
    }
}
