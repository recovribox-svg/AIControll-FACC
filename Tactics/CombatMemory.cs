// ★ v0.3.0: Facts that must survive re-decisions: what was cast on whom this combat, and what failed this turn.
//
// Lesson from CompanionAI v3 (LESSONS_LEARNED #20): turn facts live in state that re-planning does not throw away.
// Buff detection (target already has the buff) is the primary anti-spam rule; this memory is the backstop for effects
// the detector cannot see (enchantments, utility abilities, buffs applied through custom components).
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class CombatMemory
    {
        /// <summary>What was cast on whom this combat, and how often (★ v0.3.20 audit LIF-001: casts the game performed).</summary>
        private static readonly CastLedger Casts = new CastLedger();
        /// <summary>★ v0.3.20 (audit LIF-001): caster → the command of its open cast record.</summary>
        private static readonly Dictionary<string, UnitCommand> CastCommands = new Dictionary<string, UnitCommand>();
        private static readonly Dictionary<string, TurnMemory> Turns = new Dictionary<string, TurnMemory>();

        /// <summary>★ v0.3.7: Progressive log bookkeeping for this combat (what was already reported, so transitions log once).</summary>
        public static readonly HashSet<string> ProgressiveLogged = new HashSet<string>();
        /// <summary>★ v0.3.23 (bombs task): explanations logged once per fight (Fast Bombs, archer blasts).</summary>
        private static readonly HashSet<string> FightNotes = new HashSet<string>();
        /// <summary>True the first time <paramref name="key"/> is asked for in this combat.</summary>
        public static bool FirstThisFight(string key) => FightNotes.Count < 256 && FightNotes.Add(key);
        /// <summary>Boss unit id → name, while the boss bypass is active.</summary>
        public static readonly Dictionary<string, string> ActiveBosses = new Dictionary<string, string>();
        private static int _lastRound = int.MaxValue;
        /// <summary>★ v0.3.18 (AA-2): "unit|toggle" → round the AI last switched it (on or off), this combat.</summary>
        private static readonly Dictionary<string, int> ToggleSwitches = new Dictionary<string, int>();

        private static string ToggleKey(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle) =>
            $"{unit.UniqueId}|{toggle.Blueprint.AssetGuid}";

        /// <summary>★ v0.3.18: the AI switched this toggle this round already (no second switch in a round: no thrashing).</summary>
        public static bool ToggleSwitchedThisRound(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle) =>
            ToggleSwitches.TryGetValue(ToggleKey(unit, toggle), out int r) && r == Round;

        /// <param name="wasOn">★ v0.3.19 (review): IsOn just before the AI's switch (an "off" also runs on a toggle that
        /// is started but no longer on).</param>
        public static void RecordToggle(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle, bool on, bool wasOn)
        {
            string key = ToggleKey(unit, toggle);
            ToggleSwitches[key] = Round;
            // ★ v0.3.19: the state before the AI's first switch this fight, put back when the fight ends.
            if (!ToggleBeforeAi.ContainsKey(key)) ToggleBeforeAi[key] = wasOn;
        }

        /// <summary>★ v0.3.25: the toggle was on before the AI first switched it this fight.</summary>
        public static bool WasOnBeforeAi(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle) =>
            ToggleBeforeAi.TryGetValue(ToggleKey(unit, toggle), out bool on) && on;

        /// <summary>★ v0.9.0 M4.1: the toggle is on because the AI switched it on this fight (it was off before, and the
        /// player has not switched it since): the AI may switch it off again.</summary>
        public static bool AiSwitchedOn(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle)
        {
            string key = ToggleKey(unit, toggle);
            return ToggleBeforeAi.TryGetValue(key, out bool on) && !on && !PlayerToggled.Contains(key);
        }

        /// <summary>★ v0.9.0 M4.1: the player switched the toggle this fight, whatever the "leave it alone" setting says.</summary>
        public static bool PlayerTouchedToggle(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle) =>
            PlayerToggled.Count > 0 && PlayerToggled.Contains(ToggleKey(unit, toggle));

        /// <summary>★ v0.3.19: "unit|toggle" → whether it was on before the AI first switched it this fight.</summary>
        private static readonly Dictionary<string, bool> ToggleBeforeAi = new Dictionary<string, bool>();
        /// <summary>★ v0.3.19: toggles the player switched during this fight (action bar clicks, PlayerTogglePatch).</summary>
        private static readonly HashSet<string> PlayerToggled = new HashSet<string>();

        public static void NotePlayerToggle(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle)
        {
            string key = ToggleKey(unit, toggle);
            if (!PlayerToggled.Add(key)) return;
            bool respected = Settings.ModSettings.Instance?.RespectPlayerToggles ?? true;
            Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} switched {(toggle.IsOn ? "on" : "off")} by the player" +
                     (respected ? " - left as set until the fight ends" : ""));
        }

        /// <summary>
        /// ★ v0.3.19: the AI may not switch this toggle: the player switched it during this fight and the setting "Leave a
        /// toggle alone for the rest of the fight once you switch it yourself" is on.
        /// </summary>
        /// <remarks>★ v0.3.19: only a click on the action bar counts; a mod setting IsOn itself (Buff It 2 The Limit) is not
        /// seen here - the "AI manages activatable abilities" setting is the switch for that.</remarks>
        public static bool PlayerOwnsToggle(UnitEntityData unit, Kingmaker.UnitLogic.ActivatableAbilities.ActivatableAbility toggle) =>
            PlayerToggled.Count > 0 && (Settings.ModSettings.Instance?.RespectPlayerToggles ?? true) &&
            PlayerToggled.Contains(ToggleKey(unit, toggle)) ||
            // ★ v1.0.8 review2: one the player has Buff It 2 The Limit run for a number of rounds is that mod's.
            GameInterface.ModInterop.BuffItCountsRounds(unit, toggle);

        /// <summary>
        /// The combat round. Turn-based: the game's round number. ★ v0.3.14: real time has no rounds, so it is six seconds
        /// of game time since this combat's first decision (the game's own real-time round length), counting from 1.
        /// </summary>
        public static int Round
        {
            get
            {
                if (TurnBased.Controllers.CombatController.IsInTurnBasedCombat())
                    return Game.Instance?.TurnBasedCombatController?.RoundNumber ?? 0;
                double now = Game.Instance?.TimeController?.GameTime.TotalSeconds ?? 0d;
                if (_realTimeStart < 0d) _realTimeStart = now;
                return 1 + (int)((now - _realTimeStart) / 6d);
            }
        }

        /// <summary>Game time (seconds) of this combat's first real-time decision; negative until then.</summary>
        private static double _realTimeStart = -1d;

        /// <summary>★ v0.3.14: the decision runs in real-time combat.</summary>
        public static bool IsRealTime => !TurnBased.Controllers.CombatController.IsInTurnBasedCombat();

        /// <summary>Called on every decision; a round number going backwards means a new combat started.</summary>
        /// <remarks>★ v0.3.18 (review): not when the fight switched between turn-based and real time - the two count
        /// rounds differently (the game's round number, 6-second windows), so the count went back and the toggle locks,
        /// casts and uses of the fight were wiped mid-fight. New fights are also reset by the party-combat events.</remarks>
        public static void Sync()
        {
            int round = Round;
            bool turnBased = !IsRealTime;
            if (_lastRound != int.MaxValue && turnBased != _lastTurnBased)
            {
                // Into real time: its 6-second rounds go on from the turn-based round reached.
                if (!turnBased)
                {
                    double now = Game.Instance?.TimeController?.GameTime.TotalSeconds ?? 0d;
                    _realTimeStart = now - Math.Max(0, _lastRound) * 6d;
                    round = Round;
                }
                _lastTurnBased = turnBased;
                _lastRound = round;
                return;
            }
            _lastTurnBased = turnBased;
            // ★ v0.3.19 (review): not again right after a reset (_lastRound is int.MaxValue then): the end-of-fight reset
            // was followed by a second one at the next fight's first decision, wiping what had been noted in between - a
            // toggle the player clicked as the fight began.
            if (round < _lastRound && _lastRound != int.MaxValue)
                ResetCombat();
            _lastRound = round;
        }

        private static bool _lastTurnBased;

        /// <summary>
        /// ★ v0.3.18 (review): when the fight ends, the toggles the AI switched on that the game keeps on out of combat
        /// (DeactivateIfCombatEnded false - Mobility halves speed until switched off) go off again; the player had them
        /// off. Called before the combat memory is reset (after it, they would no longer be known as the AI's).
        /// ★ v0.3.19: every toggle the AI switched this fight goes back to the state it had before (the AI may now also
        /// switch the player's own pre-fight choices, Power Attack left on for instance), except one the player switched
        /// during the fight: their last click stands. A toggle that ends with combat is only ever switched off here.
        /// </summary>
        public static void SwitchOffAiToggles()
        {
            // ★ v0.3.19: the AI does not own toggles: it puts nothing back either (what it switched before the setting
            // went off stays as it is - another mod or the player may have taken it over since).
            if (!(Settings.ModSettings.Instance?.AiManagesToggles ?? true)) return;
            // Stop AI-enabled alternatives before restoring an original exclusive-group choice.
            foreach (var entry in ToggleBeforeAi.OrderBy(e => e.Value).ToList())
            {
                string key = entry.Key;
                if (PlayerToggled.Contains(key)) continue;
                try
                {
                    int bar = key.IndexOf('|');
                    if (bar < 0) continue;
                    string unitId = key.Substring(0, bar), guid = key.Substring(bar + 1);
                    UnitEntityData unit = null;
                    foreach (var u in Game.Instance.State.Units)
                        if (u.UniqueId == unitId) { unit = u; break; }
                    if (unit?.ActivatableAbilities == null) continue;
                    foreach (var toggle in unit.ActivatableAbilities.Enumerable)
                    {
                        if (toggle?.Blueprint == null || toggle.Blueprint.AssetGuid.ToString() != guid) continue;
                        bool wasOn = entry.Value;
                        if (toggle.IsOn == wasOn) continue;
                        // ★ v1.0.6 review2 (player request): one that costs nothing (an unlimited song or rage) stays on.
                        if (!wasOn && TacticalEngine.KeepsAfterFight(toggle, fightOver: true))
                        {
                            // The game's own stop is answered (and logged) by UnlimitedToggleRoundPatch.
                            if (!toggle.Blueprint.DeactivateIfCombatEnded) Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} costs nothing - left on after the fight");
                            continue;
                        }
                        // ★ v0.3.19 (test2): a toggle "ending with the fight" is not always switched off by the game:
                        // Fighting Defensively the AI switched on was still on at the next fight's start for Seelah and
                        // Aeiluvetar (0.3.19-test1 log). Such a toggle is switched off here when the player had it off,
                        // but never switched back on out of combat (a performance or Rage would start outside a fight) -
                        // except one that only starts with an attack (Fighting Defensively: ActivateOnUnitAction).
                        // ★ v0.3.19 (review): and never one that would act or spend now: switched on by a command
                        // (UnitActivateAbility runs at once) or with a resource. One that starts with combat or with an
                        // attack is safe to put back (it does nothing until then).
                        if (wasOn)
                        {
                            // ★ user-ability-blacklist: never switched back on by the AI once on a list (off stays possible).
                            if (UserAbilityPolicy.Blocks(unit, toggle))
                            {
                                Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} not switched on again after the fight (on a list)");
                                continue;
                            }
                            // ★ v1.0.8 review2: the player has Buff It 2 The Limit switch it off after fights.
                            if (GameInterface.ModInterop.BuffItEndsAfterFight(unit, toggle))
                            {
                                Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} not switched on again after the fight (Buff It 2 The Limit ends it)");
                                continue;
                            }
                            var bp = toggle.Blueprint;
                            if (TacticalEngine.IsBlastModifier(bp) && unit.ActivatableAbilities.Enumerable.Any(t =>
                                t?.Blueprint?.Group == bp.Group && PlayerToggled.Contains(ToggleKey(unit, t)))) continue;
                            int? resource = null;
                            try { resource = toggle.ResourceCount; } catch { }
                            bool startsNothingNow = bp.ActivateOnUnitAction || bp.ActivateOnCombatStarts ||
                                                    (!bp.DeactivateIfCombatEnded && !bp.ActivateWithUnitCommand);
                            // ★ v0.3.19 (test6): an infusion the AI switched off because its burn blocked every blast is
                            // put back: it changes the next blast and nothing else (no command acts, no resource).
                            bool blastModifier = TacticalEngine.IsBlastModifier(bp) && !resource.HasValue;
                            if (!blastModifier && (!startsNothingNow || bp.ActivateWithUnitCommand || resource.HasValue)) continue;
                        }
                        // ★ v0.5.0 audit (MOD-02): honor CodexLib manual-lock sentinels on post-combat toggle restoration.
                        if (!ToggleLockRules.CanSwitch(toggle.Blueprint.WeightInGroup, wasOn)) continue;
                        if (!wasOn || toggle.IsAvailable)
                        {
                            toggle.IsOn = wasOn;
                            Main.Log($"[Toggle] {unit.CharacterName}: {toggle.Name} {(wasOn ? "on" : "off")} again - the fight is over (as before it)");
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    Main.Verbose($"[Toggle] after combat {key}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// ★ v0.3.18 (test10): real time - an ally's cast of an ability on a target whose command is still running. Real
        /// time decides for every unit at once: three party members demoralized the same Cultist Champion within a second
        /// (19 such duplicates in the 0.3.18-test9 real-time log) and two of them tried to Coup de Grace the same Cambion.
        /// Turn-based never has one running when another unit decides.
        /// </summary>
        private sealed class PendingCast
        {
            public UnitEntityData Caster;
            public UnitEntityData Target;
            public string Ability;
            public float Radius;
            public UnitCommand Command;
            public double Until;
        }

        private static readonly List<PendingCast> PendingCasts = new List<PendingCast>();

        private static double GameSeconds => Game.Instance?.TimeController?.GameTime.TotalSeconds ?? 0d;

        public static void NotePendingCast(UnitEntityData caster, AbilityData ability, UnitEntityData target, UnitCommand command, float radius = 0f)
        {
            if (!IsRealTime || caster == null || target == null || ability?.Blueprint == null || command == null) return;
            PendingCasts.RemoveAll(p => p.Command.IsFinished || p.Command == command || GameSeconds > p.Until);
            PendingCasts.Add(new PendingCast { Caster = caster, Target = target, Ability = AbilityKey(ability), Radius = radius, Command = command, Until = GameSeconds + 8d });
        }

        /// <summary>
        /// ★ v1.0.3 review5 (review4 log): as CastPendingByOther, for one enemy an area takes in - the pending cast's own area
        /// counts too. Orvath was putting a Nabasu to sleep; Camellia aimed her Deep Slumber at the Fallen beside it, which is
        /// immune, for the same Nabasu (25.3), and nobody was left to sleep.
        /// </summary>
        public static bool EffectPendingByOther(UnitEntityData self, AbilityData ability, UnitEntityData recipient)
        {
            if (!IsRealTime || PendingCasts.Count == 0 || recipient == null || ability?.Blueprint == null) return false;
            string key = AbilityKey(ability);
            double now = GameSeconds;
            foreach (var p in PendingCasts)
            {
                if (p.Caster == self || p.Ability != key || p.Command.IsFinished || now > p.Until) continue;
                if (p.Target == recipient) return true;
                if (p.Radius > 0f && UnityEngine.Vector3.Distance(p.Target.Position, recipient.Position) <= p.Radius) return true;
            }
            return false;
        }

        /// <summary>Another unit's cast of this ability on <paramref name="target"/> is still running (real time).</summary>
        public static bool CastPendingByOther(UnitEntityData self, AbilityData ability, UnitEntityData target)
        {
            if (!IsRealTime || PendingCasts.Count == 0 || target == null || ability?.Blueprint == null) return false;
            string key = AbilityKey(ability);
            double now = GameSeconds;
            foreach (var p in PendingCasts)
                if (p.Caster != self && p.Target == target && p.Ability == key && !p.Command.IsFinished && now <= p.Until)
                    return true;
            return false;
        }

        /// <summary>
        /// ★ v0.5.50 review (real time): a heal another unit has ordered on an ally and not yet delivered, with its expected
        /// amount. Real time decides for every unit at once: Camellia, the Cambion Bard and Lann each handed Wenduag a
        /// Cure Critical Wounds within the same second (v0.5.50 log), and Orvath drank his own while an ally handed him one
        /// (three times). The heal valuation counts the HP already on its way (TacticalEngine heal loop, HealGain).
        /// Turn-based never has one running when another unit decides.
        /// </summary>
        private sealed class PendingHeal
        {
            public UnitEntityData Caster;
            public UnitEntityData Target;
            public float Amount;
            public UnitCommand Command;
            public double Until;
        }

        private static readonly List<PendingHeal> PendingHeals = new List<PendingHeal>();

        public static void NotePendingHeal(UnitEntityData caster, UnitEntityData target, float amount, UnitCommand command)
        {
            if (target == null || !(amount > 0f)) return;
            NotePendingHeals(caster, new[] { new KeyValuePair<UnitEntityData, float>(target, amount) }, command);
        }

        /// <summary>
        /// ★ v0.5.80 review2 (author request): one order that heals several allies at once (an area heal: Channel Positive
        /// Energy, Mass Cure), each with its expected amount. Before, area heals were not noted: two healers could both
        /// channel, or one hand a potion to an ally a channel was about to heal. The caster's earlier notes go, as for one.
        /// </summary>
        public static void NotePendingHeals(UnitEntityData caster, IEnumerable<KeyValuePair<UnitEntityData, float>> heals,
                                            UnitCommand command)
        {
            if (!IsRealTime || caster == null || command == null || heals == null) return;
            List<KeyValuePair<UnitEntityData, float>> valid = null;
            foreach (var heal in heals)
                if (heal.Key != null && heal.Value > 0f)
                    (valid ?? (valid = new List<KeyValuePair<UnitEntityData, float>>())).Add(heal);
            if (valid == null) return;
            double now = GameSeconds;
            PendingHeals.RemoveAll(p => p.Command.IsFinished || now > p.Until || p.Caster == caster);
            foreach (var heal in valid)
                PendingHeals.Add(new PendingHeal { Caster = caster, Target = heal.Key, Amount = heal.Value, Command = command, Until = now + 8d });
        }

        /// <summary>The HP other units' running heal commands are expected to restore to <paramref name="target"/> (real time).</summary>
        public static float HealPendingByOthers(UnitEntityData self, UnitEntityData target)
        {
            if (!IsRealTime || PendingHeals.Count == 0 || target == null) return 0f;
            double now = GameSeconds;
            float total = 0f;
            foreach (var p in PendingHeals)
                if (p.Caster != self && p.Target == target && !p.Command.IsFinished && now <= p.Until)
                    total += p.Amount;
            return total;
        }

        /// <summary>★ v0.3.18 (test11): "unit|option" → where the unit stood when the real-time path check refused that
        /// option's walk, and until when it counts.</summary>
        private static readonly Dictionary<string, KeyValuePair<Vector3, double>> RefusedWalks = new Dictionary<string, KeyValuePair<Vector3, double>>();

        /// <summary>
        /// ★ v0.3.18 (test11): the dispatcher refused an option's walk because the real path enters a harmful area. The
        /// round's failed-option list forgets it after 6 s, and Lann's same approaches were refused 18 times over three
        /// rounds, each a full decision and a path search. Remembered for two rounds while the unit stays where it was.
        /// </summary>
        public static void NoteRefusedWalk(UnitEntityData unit, string optionKey)
        {
            if (!IsRealTime || unit == null || optionKey == null) return;
            RefusedWalks[$"{unit.UniqueId}|{optionKey}"] = new KeyValuePair<Vector3, double>(unit.Position, GameSeconds + 12d);
        }

        /// <summary>
        /// ★ coverage7 follow-ups (author-approved movement): unit|target → where the game's path to an advance on that
        /// target enters a harmful area, the unit's position then and until when it counts (12 s, as a refused walk, while
        /// the unit stays within 1 m). The next advance on the target is also offered priced as passing through it.
        /// </summary>
        private static readonly Dictionary<string, AreaCrossingNote> AreaCrossings = new Dictionary<string, AreaCrossingNote>();

        public struct AreaCrossingNote
        {
            public Vector3 Origin, From, To;
            public double Until;
        }

        public static void NoteAreaCrossing(UnitEntityData unit, UnitEntityData target, Vector3 from, Vector3 to)
        {
            if (!IsRealTime || unit == null || target == null) return;
            if (AreaCrossings.Count > 128) AreaCrossings.Clear();
            AreaCrossings[$"{unit.UniqueId}|{target.UniqueId}"] =
                new AreaCrossingNote { Origin = unit.Position, From = from, To = to, Until = GameSeconds + 12d };
        }

        public static bool AreaCrossing(UnitEntityData unit, UnitEntityData target, out AreaCrossingNote note)
        {
            note = default;
            if (!IsRealTime || AreaCrossings.Count == 0 || unit == null || target == null) return false;
            if (!AreaCrossings.TryGetValue($"{unit.UniqueId}|{target.UniqueId}", out note)) return false;
            return GameSeconds <= note.Until && Vector3.Distance(unit.Position, note.Origin) <= 1f;
        }

        /// <summary>★ v0.8.0: unit|areaId → active blocked-lane record in both TB and RT combat.</summary>
        private static readonly Dictionary<string, AreaLaneBlockNote> AreaLaneBlocks = new Dictionary<string, AreaLaneBlockNote>();

        private struct AreaLaneBlockNote
        {
            public Vector3 Origin;
            public int Round;
            public double Until;
        }

        public static void NoteAreaLaneBlock(UnitEntityData unit, Kingmaker.EntitySystem.Entities.AreaEffectEntityData aoe)
        {
            if (unit == null || aoe == null || string.IsNullOrEmpty(aoe.UniqueId)) return;
            if (AreaLaneBlocks.Count > 128) AreaLaneBlocks.Clear();
            AreaLaneBlocks[$"{unit.UniqueId}|{aoe.UniqueId}"] = new AreaLaneBlockNote
            {
                Origin = unit.Position,
                Round = Round,
                Until = GameSeconds + 12d
            };
        }

        public static bool IsBlockedByArea(UnitEntityData unit, Kingmaker.EntitySystem.Entities.AreaEffectEntityData aoe)
        {
            if (AreaLaneBlocks.Count == 0 || unit == null || aoe == null || string.IsNullOrEmpty(aoe.UniqueId)) return false;
            if (!AreaLaneBlocks.TryGetValue($"{unit.UniqueId}|{aoe.UniqueId}", out var note)) return false;
            return AreaDismissRules.IsLaneBlockActive(
                IsRealTime, GameSeconds, note.Until, Round, note.Round, Vector3.Distance(unit.Position, note.Origin));
        }

        /// <summary>★ v1.0.7 review3: unit|area → the rounds the unit lost by keeping out of an aura that travels with an enemy, and
        /// the last one counted (turn-based the round, real time six seconds).</summary>
        private static readonly Dictionary<string, KeyValuePair<int, int>> KeptOut = new Dictionary<string, KeyValuePair<int, int>>();

        internal static void NoteKeptOut(UnitEntityData unit, Kingmaker.EntitySystem.Entities.AreaEffectEntityData aoe)
        {
            if (unit == null || string.IsNullOrEmpty(aoe?.UniqueId)) return;
            int now = IsRealTime ? (int)(GameSeconds / 6d) : Round;
            string key = $"{unit.UniqueId}|{aoe.UniqueId}";
            if (!KeptOut.TryGetValue(key, out var known)) known = new KeyValuePair<int, int>(0, int.MinValue);
            if (known.Value != now) KeptOut[key] = new KeyValuePair<int, int>(known.Key + 1, now);
        }

        /// <summary>Counted from the next round on: within the round the unit decided to keep out, its decision stands.</summary>
        internal static int RoundsKeptOut(UnitEntityData unit, Kingmaker.EntitySystem.Entities.AreaEffectEntityData aoe)
        {
            if (KeptOut.Count == 0 || unit == null || aoe == null || !KeptOut.TryGetValue($"{unit.UniqueId}|{aoe.UniqueId}", out var known)) return 0;
            return known.Value == (IsRealTime ? (int)(GameSeconds / 6d) : Round) ? known.Key - 1 : known.Key;
        }

        public static bool WalkRefused(UnitEntityData unit, string optionKey)
        {
            if (!IsRealTime || RefusedWalks.Count == 0 || unit == null || optionKey == null) return false;
            if (!RefusedWalks.TryGetValue($"{unit.UniqueId}|{optionKey}", out var refused)) return false;
            return GameSeconds <= refused.Value && Vector3.Distance(unit.Position, refused.Key) <= 1f;
        }

        /// <summary>★ v0.3.29 test 6: unit → the spot its last walks got nowhere from, how many in a row, the last one's time,
        /// and until when it counts as boxed in there.</summary>
        private static readonly Dictionary<string, StuckSpot> StuckSpots = new Dictionary<string, StuckSpot>();

        private struct StuckSpot
        {
            public Vector3 At;
            public int Count;
            public double Last;
            public double BoxedUntil;
        }

        /// <summary>Seconds (one round) the unit offers no walk from that spot.</summary>
        public const double BoxedInSeconds = 6d;

        /// <summary>
        /// ★ v0.3.29 test 6 (author-approved): a walk of the unit's got nowhere - stuck, under 1 m from where it began. The
        /// second in a row from within 1 m of one spot (at most 20 s apart) boxes the unit in there for a round: true then.
        /// Orvath tried six walks in about 25 s from one spot at the start of a fight (v0.3.29 test 4, second real-time log),
        /// each ended as stuck; one stuck walk only ruled out its own option.
        /// </summary>
        public static bool NoteStuckWalk(UnitEntityData unit)
        {
            if (!IsRealTime || unit == null) return false;
            double now = GameSeconds;
            bool known = StuckSpots.TryGetValue(unit.UniqueId, out var last);
            int count = known ? SpotRules.StuckInARow(last.Count, Vector3.Distance(unit.Position, last.At), now - last.Last) : 1;
            var spot = new StuckSpot { At = count > 1 ? last.At : unit.Position, Count = count, Last = now };
            if (count >= SpotRules.BoxedInWalks) spot.BoxedUntil = now + BoxedInSeconds;
            StuckSpots[unit.UniqueId] = spot;
            return count >= SpotRules.BoxedInWalks;
        }

        /// <summary>★ v1.0.3 review4: unit → where the last crowd that kept it out stood, how often in a row, and until when no
        /// walk into reach of an enemy there is offered (SpotRules.CrowdedWait).</summary>
        private static readonly Dictionary<string, Crowd> Crowds = new Dictionary<string, Crowd>();

        private struct Crowd
        {
            public Vector3 At;
            public int Count;
            public double Last, Until;
        }

        /// <summary>
        /// ★ v1.0.3 review4: a walk of <paramref name="unit"/>'s to <paramref name="enemy"/> got stuck. From the second in a row
        /// at one place on, no option that has to walk into reach there is offered for a growing time (true then): another
        /// enemy, a spell from where it stands or a wait takes its place until the bodies have moved.
        /// </summary>
        public static bool NoteCrowdedOut(UnitEntityData unit, UnitEntityData enemy, out double wait)
        {
            wait = 0d;
            if (!IsRealTime || unit == null || enemy == null) return false;
            double now = GameSeconds;
            int count = Crowds.TryGetValue(unit.UniqueId, out var last)
                ? SpotRules.CrowdedInARow(last.Count, Vector3.Distance(enemy.Position, last.At), now - last.Last) : 1;
            wait = SpotRules.CrowdedWait(count);
            Crowds[unit.UniqueId] = new Crowd { At = enemy.Position, Count = count, Last = now, Until = now + wait };
            return wait > 0d;
        }

        public static bool CrowdKeepsOut(UnitEntityData unit, UnitEntityData enemy)
        {
            if (!IsRealTime || Crowds.Count == 0 || unit == null || enemy == null) return false;
            return Crowds.TryGetValue(unit.UniqueId, out var crowd) && GameSeconds < crowd.Until &&
                   Vector3.Distance(enemy.Position, crowd.At) <= SpotRules.CrowdRadius;
        }

        /// <summary>★ v0.3.29 test 6: the unit is boxed in where it stands (NoteStuckWalk), and until when.</summary>
        public static bool BoxedIn(UnitEntityData unit, out double until)
        {
            until = 0d;
            if (!IsRealTime || StuckSpots.Count == 0 || unit == null || !StuckSpots.TryGetValue(unit.UniqueId, out var spot)) return false;
            until = spot.BoxedUntil;
            return GameSeconds <= spot.BoxedUntil && Vector3.Distance(unit.Position, spot.At) <= SpotRules.BoxedInRadius;
        }

        /// <summary>
        /// ★ coverage2 review (docs/COVERAGE2_REVIEW.md, finding 2): unit → the touch it walked to deliver, the recipient and
        /// until when. A real-time walk to touch range ends as soon as the game's reach test reaches the recipient
        /// (RealTimeTactics.ShouldEndArrivedWalk); a moving recipient (a fighting summon) was out of that reach again at the
        /// next decision, which walked again: ten such walks ended "in reach" in the coverage2 log, and Seelah went round three
        /// times for one Cure Light Wounds on her Schir without ever casting it.
        /// </summary>
        private static readonly Dictionary<string, (Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility Touch, string Recipient, double Until)> TouchArrivals =
            new Dictionary<string, (Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, string, double)>();

        /// <summary>How long the arrival counts for the next decision (the recipient keeps moving).</summary>
        public const double TouchArrivalSeconds = 1.5d;

        /// <summary>The slack beyond the touch's reach in which the cast is made from where it stands: one 5-foot step that the
        /// game's own touch delivery walks (UnitUseAbility queues it after the cast).</summary>
        public const float TouchArrivalSlackMeters = 1.5f;

        public static void NoteTouchArrived(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility touch, UnitEntityData recipient)
        {
            if (!IsRealTime || unit == null || touch == null || recipient == null) return;
            TouchArrivals[unit.UniqueId] = (touch, recipient.UniqueId, GameSeconds + TouchArrivalSeconds);
        }

        /// <summary>Whether <paramref name="unit"/>'s walk to deliver <paramref name="touch"/> to <paramref name="recipient"/>
        /// has just ended in reach.</summary>
        public static bool TouchJustArrived(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility touch, UnitEntityData recipient)
        {
            if (!IsRealTime || TouchArrivals.Count == 0 || unit == null || touch == null || recipient == null) return false;
            return TouchArrivals.TryGetValue(unit.UniqueId, out var noted) && GameSeconds <= noted.Until &&
                   ReferenceEquals(noted.Touch, touch) && noted.Recipient == recipient.UniqueId;
        }

        /// <summary>★ v0.3.24 (build1 logs): target → where it stood when a party member's walk to it got stuck because the
        /// game's own path ends short of it (a ledge), and until when that counts.</summary>
        private static readonly Dictionary<string, KeyValuePair<Vector3, double>> OutOfWalkingReachTargets =
            new Dictionary<string, KeyValuePair<Vector3, double>>();

        /// <summary>
        /// ★ v0.3.24 (build1 logs, author-approved): shared by the whole party. Camellia, Seelah and Orvath in turn walked
        /// at a Cultist Archer on a ledge 4.4 m above them, each cancelled as stuck after 6 s (real-time fight 6); each
        /// learnt only from its own walk. Kept up to three rounds while the target stays within 1.5 m of where it was.
        /// </summary>
        public static void NoteOutOfWalkingReach(UnitEntityData target)
        {
            if (!IsRealTime || target == null) return;
            OutOfWalkingReachTargets[target.UniqueId] = new KeyValuePair<Vector3, double>(target.Position, GameSeconds + 18d);
        }

        public static bool OutOfWalkingReach(UnitEntityData target)
        {
            if (!IsRealTime || OutOfWalkingReachTargets.Count == 0 || target == null) return false;
            if (!OutOfWalkingReachTargets.TryGetValue(target.UniqueId, out var noted)) return false;
            return GameSeconds <= noted.Value && Vector3.Distance(target.Position, noted.Key) <= 1.5f;
        }

        /// <summary>★ v0.3.19 (test9): "unit|target" → where both stood when the unit's walk to see the target got stuck, and
        /// until when it counts.</summary>
        private static readonly Dictionary<string, NoSight> NoSights = new Dictionary<string, NoSight>();

        private sealed class NoSight
        {
            public Vector3 UnitAt;
            public Vector3 TargetAt;
            public double Until;
            public int CheckedFrame = -1;
            public bool Holds;
        }

        /// <summary>
        /// ★ v0.3.19 (test9): real time - the unit's walk to get sight of <paramref name="target"/> got stuck (in range, no
        /// line of sight: an enemy in another room behind a doorway someone stands in). The refused-walk memory holds only
        /// while the unit stays within 1 m, for 12 s; Aeiluvetar drifted a metre or waited it out and walked at the same
        /// unseen archer three times, 6-10 s each (0.3.19-test8 real-time log). Kept up to three rounds while neither has
        /// moved 2 m and the unit still cannot see it.
        /// </summary>
        public static void NoteNoSight(UnitEntityData unit, UnitEntityData target)
        {
            if (!IsRealTime || unit == null || target == null) return;
            NoSights[$"{unit.UniqueId}|{target.UniqueId}"] = new NoSight { UnitAt = unit.Position, TargetAt = target.Position, Until = GameSeconds + 18d };
        }

        public static bool StillNoSight(UnitEntityData unit, UnitEntityData target)
        {
            if (!IsRealTime || NoSights.Count == 0 || unit == null || target == null) return false;
            string key = $"{unit.UniqueId}|{target.UniqueId}";
            if (!NoSights.TryGetValue(key, out var seen)) return false;
            // Asked for every option on the target: once a frame. The sight test is the one the game's walk used
            // (UnitCommand.SightIsClear: LineOfSightGeometry.HasObstacle from the eyes to the target), not
            // LineOfSightChecker (another test, and a log line on every call).
            int frame = Time.frameCount;
            if (seen.CheckedFrame == frame) return seen.Holds;
            bool holds = GameSeconds <= seen.Until && Vector3.Distance(unit.Position, seen.UnitAt) <= 2f &&
                         Vector3.Distance(target.Position, seen.TargetAt) <= 2f;
            if (holds)
            {
                try { holds = Owlcat.Runtime.Visual.RenderPipeline.RendererFeatures.FogOfWar.LineOfSightGeometry.Instance.HasObstacle(unit.EyePosition, target.Position, 0f); }
                catch { holds = false; }
            }
            if (!holds) { NoSights.Remove(key); return false; }
            seen.CheckedFrame = frame;
            seen.Holds = true;
            return true;
        }

        /// <summary>★ v0.3.18 (test10): "unit|ability" → the caster's burn and the dead around it when it last used a burn
        /// relief (Soul Power).</summary>
        private static readonly Dictionary<string, KeyValuePair<int, int>> BurnReliefs = new Dictionary<string, KeyValuePair<int, int>>();

        public static void NoteBurnRelief(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility ability, int burn, int deadAround) =>
            BurnReliefs[$"{unit.UniqueId}|{ability?.AssetGuid}"] = new KeyValuePair<int, int>(burn, deadAround);

        /// <summary>
        /// The burn relief was used, no one has died around since, and the burn has not grown (a relief that took no
        /// burn off, or that only some other source lowered, has nothing new to work with).
        /// </summary>
        public static bool BurnReliefUnchanged(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility ability, int burn, int deadAround) =>
            BurnReliefs.TryGetValue($"{unit.UniqueId}|{ability?.AssetGuid}", out var last) && burn <= last.Key && last.Value == deadAround;

        /// <summary>★ v0.3.18 (test10): unit → the round it chose to stay prone (TacticalEngine.ShouldStandUp).</summary>
        private static readonly Dictionary<string, int> ProneStays = new Dictionary<string, int>();

        /// <summary>
        /// The unit may stay prone this round: it did not already stay down last round. Staying down does not avoid the
        /// attacks of opportunity of standing, it puts them off; waiting one turn lets the party change the situation (kill
        /// or draw off the enemies next to it, heal it), waiting longer only loses turns - Aeiluvetar lay prone for seven
        /// turns in a row (0.3.18-test9 turn-based log).
        /// </summary>
        public static bool MayStayProne(UnitEntityData unit)
        {
            int round = Round;
            if (ProneStays.TryGetValue(unit.UniqueId, out int stayed))
            {
                if (stayed == round) return true;             // already decided this turn
                if (stayed == round - 1) return false;        // stayed down last turn: stand now
            }
            ProneStays[unit.UniqueId] = round;
            return true;
        }

        /// <summary>★ v0.3.28 test 6: counts combats (ResetCombat), so a per-round cache cannot outlive its fight.</summary>
        public static int Fight { get; private set; }

        public static void ResetCombat()
        {
            Fight++;
            TacticalEngine.ResetFactionObservations();
            TacticalEngine.ResetHeldStates();   // ★ v0.3.24
            TacticalEngine.ClearCombatCaches(); // ★ v0.5.0 audit (HYG-01): drop retained entity/context caches at combat end
            AreaEntry.ClearFrame();
            CombatMath.ClearCombatCaches();     // ★ v0.5.0 audit (HYG-01): drop routines, DamageContexts, ImmunityComponents, DeliveryWeapons
            CombatMath.ResetAfflictionSources(); // The fact-bearing on-hit readers cannot retain actors across fights.
            ForgedEffects.Forget();              // ★ mod compatibility: forged spells can be edited between fights
            CombatMath.ResetMissSources();       // ★ v0.9.0 M4.2: the on-miss readers too.
            PendingCasts.Clear();
            PendingHeals.Clear();
            RefusedWalks.Clear();
            AreaCrossings.Clear();
            AreaLaneBlocks.Clear();
            KeptOut.Clear();
            GameInterface.CommandDispatcher.LastAreaCrossing = null;
            StuckSpots.Clear();   // ★ v0.3.29 test 6
            Crowds.Clear();       // ★ v1.0.3 review4
            OutOfWalkingReachTargets.Clear();
            TouchArrivals.Clear();   // ★ coverage2 review
            NoSights.Clear();
            HiddenEnemies.Reset();   // ★ v0.3.30 competence3
            CombatMath.OnlyDisabledEnemiesLeft = false;
            ProneStays.Clear();
            BurnReliefs.Clear();
            ToggleSwitches.Clear();
            ToggleBeforeAi.Clear();
            PlayerToggled.Clear();
            Casts.Clear();
            CastCommands.Clear();
            Turns.Clear();
            ProgressiveLogged.Clear();
            FightNotes.Clear();
            ActiveBosses.Clear();
            ProgressiveGate.ResetCombat();
            _lastRound = int.MaxValue;
            _realTimeStart = -1d;
            AbilityProfile.ClearConditionCache();
        }

        public static string AbilityKey(AbilityData ability)
        {
            var bp = ability?.Blueprint;
            if (bp == null) return "none";
            // ★ v0.3.25 (test2 logs): the GUID's text once per blueprint, not a new string for every lookup.
            if (!GuidTexts.TryGetValue(bp, out var text)) GuidTexts[bp] = text = bp.AssetGuid.ToString();
            // ★ v1.0.8 review2: a shadow Fireball is not the Fireball: another slot, another save, another failure.
            if (ability.ConvertedFrom != null && ability.ShadowSpellSettings != null)
            {
                var from = (bp, ability.ConvertedFrom.Blueprint);
                if (!ShadowKeys.TryGetValue(from, out var shadow)) ShadowKeys[from] = shadow = text + "|shadow:" + from.Item2.AssetGuid;
                text = shadow;
            }
            return ability.MagicHackData == null ? text : text + AbilityProfile.FusionIdentityOf(ability);
        }

        private static readonly Dictionary<(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility), string> ShadowKeys =
            new Dictionary<(Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility), string>();

        private static readonly Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, string> GuidTexts =
            new Dictionary<Kingmaker.UnitLogic.Abilities.Blueprints.BlueprintAbility, string>();

        /// <summary>
        /// A cast was issued with <paramref name="command"/>. ★ v0.3.20 (audit LIF-001): it counts once the command acted
        /// (<see cref="SettleCast"/>); one that ends without acting is taken back.
        /// </summary>
        public static void RecordCast(UnitEntityData caster, AbilityData ability, UnitEntityData target, UnitCommand command)
        {
            SettleCast(caster);
            Casts.Record(caster.UniqueId, AbilityKey(ability), target?.UniqueId, Round);
            if (command != null) CastCommands[caster.UniqueId] = command;
            else
            {
                Casts.Confirm(caster.UniqueId);
                CastCommands.Remove(caster.UniqueId);
            }
        }

        /// <summary>
        /// ★ v0.3.20 (audit LIF-001): once the caster's last cast command has ended, confirm its record (the game performed
        /// it) or take it back (interrupted before it acted, or force-finished before it started). Called before each of
        /// the caster's decisions, in both modes.
        /// </summary>
        public static void SettleCast(UnitEntityData caster)
        {
            if (caster == null || !CastCommands.TryGetValue(caster.UniqueId, out var command)) return;
            if (command != null && !command.IsFinished) return;
            CastCommands.Remove(caster.UniqueId);
            if (command == null || CastLedger.Performed(command.IsStarted, command.IsActed))
            {
                Casts.Confirm(caster.UniqueId);
                return;
            }
            if (Casts.TakeBack(caster.UniqueId))
                Main.Verbose($"[Tactics] {caster.CharacterName}: its last cast ended without acting ({command.Result}) - not counted as cast");
        }

        /// <summary>Round the ability was last cast on that target this combat, or null.</summary>
        public static int? LastCastRound(UnitEntityData caster, AbilityData ability, UnitEntityData target) =>
            Casts.LastRound(caster.UniqueId, AbilityKey(ability), target?.UniqueId);

        /// <summary>★ v0.3.19 (test2): the targets (unique ids) the caster aimed this ability at this combat, with the round.</summary>
        public static List<KeyValuePair<string, int>> CastTargets(UnitEntityData caster, AbilityData ability) =>
            Casts.Targets(caster.UniqueId, AbilityKey(ability));

        public static int TimesUsed(UnitEntityData caster, AbilityData ability) =>
            Casts.TimesUsed(caster.UniqueId, AbilityKey(ability));

        public static TurnMemory ForTurn(UnitEntityData unit)
        {
            int round = Round;
            if (!Turns.TryGetValue(unit.UniqueId, out var memory) || memory.Round != round)
            {
                memory = new TurnMemory(round);
                Turns[unit.UniqueId] = memory;
            }
            return memory;
        }
    }

    public sealed class TurnMemory
    {
        public int Round { get; }
        public int Decisions { get; set; }
        /// <summary>★ v0.3.1: wait bookkeeping in seconds of ticked time (frame counts depend on FPS).</summary>
        public bool Waiting { get; set; }
        public float WaitSeconds { get; set; }
        public float IdleSeconds { get; set; }
        public float LastTick { get; set; }
        public UnityEngine.Vector3 LastPosition { get; set; }
        public bool Finished { get; set; }
        /// <summary>★ v0.3.14: orders given this turn to stand the unit up (TurnBasedController.StandUp).</summary>
        public int StandUpAttempts { get; set; }
        /// <summary>★ v0.3.14 (test5): "cannot act but can walk" was reported this turn.</summary>
        public bool MovementOnlyLogged { get; set; }
        /// <summary>★ m4b review: the decision waits for this many of the unit's own deliveries this turn (logged once each).</summary>
        public int DeliveryWaits { get; set; }
        internal bool DeliveryWaiting;
        public readonly HashSet<string> Failed = new HashSet<string>();
        /// <summary>★ v0.3.11: enemies (unique ids) a path could not reach this turn - not worth advancing towards.</summary>
        public readonly HashSet<string> Unreachable = new HashSet<string>();
        /// <summary>★ v0.3.20 (test3): enemies (unique ids) a walk-then-act could not reach in one move action this turn,
        /// with the value of the best option refused for it (what the unit wanted to do there).</summary>
        public readonly Dictionary<string, float> TooFar = new Dictionary<string, float>();

        /// <summary>★ v0.3.29 test 1: <paramref name="targetId"/> is farther than this turn's walk-then-act allows; keeps the
        /// best value refused for it (TacticalDriver: the dispatcher's refusal; the engine's pre-issue path check).</summary>
        public void NoteTooFar(string targetId, float value, UnityEngine.Vector3? end = null)
        {
            if (string.IsNullOrEmpty(targetId)) return;
            TooFar[targetId] = TooFar.TryGetValue(targetId, out float before) ? Math.Max(before, value) : value;
            if (end.HasValue && (!TooFarSpots.TryGetValue(targetId, out var spot) || value > spot.Value))
                TooFarSpots[targetId] = (value, end.Value);
        }

        /// <summary>★ v1.0.3 review5: for those targets, where the best refused option's own path would have let it act, with that
        /// option's value.</summary>
        public readonly Dictionary<string, (float Value, UnityEngine.Vector3 Point)> TooFarSpots =
            new Dictionary<string, (float, UnityEngine.Vector3)>();
        /// <summary>★ v0.3.18 (test11): 5-foot-step spots refused this turn (the real path was longer than a step).</summary>
        public readonly List<UnityEngine.Vector3> RefusedSteps = new List<UnityEngine.Vector3>();
        /// <summary>★ v0.3.20 (test8): options (keys) whose real walk provoked more attacks of opportunity than they were
        /// priced for (CommandDispatcher counted them on the game's path): where the unit stood and those attackers. The
        /// engine prices the option again with them (TacticalEngine.RepriceRealPaths).</summary>
        public readonly Dictionary<string, (UnityEngine.Vector3 From, List<UnitEntityData> Attackers)> PathAttackers =
            new Dictionary<string, (UnityEngine.Vector3 From, List<UnitEntityData> Attackers)>();

        /// <summary>The last command we issued and the candidate it came from (to learn from no-op results).</summary>
        public UnitCommand LastCommand { get; set; }
        public string LastCandidateKey { get; set; }
        public ActionSlot LastSlot { get; set; }
        public CandidateKind LastKind { get; set; }
        public UnityEngine.Vector3 LastIssuePosition { get; set; }

        public TurnMemory(int round)
        {
            Round = round;
        }
    }
}
