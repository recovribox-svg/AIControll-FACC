using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.View;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    // ★ v1.0.8 (author request: anticipatory teleports, both modes): a caster or archer with a teleport leaves before the burst lands.
    // Everything that offered an escape looked at the enemies that already reach the unit, so a healthy unit stayed for the blows
    // it did not survive. Here the melee enemies coming are forecast (AnticipationRules: whom each goes for, when it arrives, its
    // whole routine), and when that is a lethal burst, spots the teleport reaches are priced by the same forecast - behind the
    // front-liners, far from the next enemy, or both. Read only for a unit that holds such a teleport.
    public static partial class TacticalEngine
    {
        /// <summary>One melee enemy as the forecast needs it, read once a decision.</summary>
        private struct Threatener
        {
            public UnitEntityData Enemy;
            public Vector3 At;
            public float Reach, Speed, Mean, Variance, Single, Held, DrainKill;
            public EnemyAim Aim;
            public bool Pounce;
        }

        private struct MeleeForecast
        {
            public float Damage, Variance, Drop;
            /// <summary>Enemies with a part in it, and those that have to walk first.</summary>
            public int Count, Coming;
            public UnitEntityData Worst;
        }

        private const string ForeseenKey = "teleport:foreseen";
        /// <summary>Spots priced with the whole danger model; the forecast alone ranks the others.</summary>
        private const int ForeseenSpots = 5;
        private static readonly float[] ForeseenShares = { 0.95f, 0.7f, 0.45f };

        /// <summary>The unit an enemy is going for: its running attack or approach, else the one it last went for and still fights.</summary>
        internal static EnemyAim AimOf(UnitEntityData enemy, UnitEntityData unit)
        {
            try
            {
                var raw = enemy.Commands?.Raw;
                if (raw != null)
                    for (int i = 0; i < raw.Length; i++)
                    {
                        var command = raw[i];
                        if (command == null || command.IsFinished) continue;
                        var target = command.TargetUnit;
                        if (target == null || target == enemy || !enemy.IsEnemy(target)) continue;
                        return target == unit ? EnemyAim.ThisUnit : EnemyAim.AnotherAlly;
                    }
                var combat = enemy.CombatState;
                var last = combat?.LastTarget;
                if (last == null || last.Descriptor?.State?.IsConscious != true || !combat.IsEngage(last)) return EnemyAim.Unknown;
                return last == unit ? EnemyAim.ThisUnit : EnemyAim.AnotherAlly;
            }
            catch { return EnemyAim.Unknown; }
        }

        private static List<Threatener> ThreatenersOf(TacticalContext ctx)
        {
            var unit = ctx.Unit;
            int levels = CombatMath.LevelsBeforeDrainDeath(unit);
            var found = new List<Threatener>(8);
            foreach (var enemy in ctx.Enemies)
            {
                if (enemy?.View == null || CombatMath.IsDisabled(enemy) || CombatMath.SwarmSpaceOf(enemy) != null) continue;
                float reach = ThreatReach(enemy, unit);
                if (!(reach > 0f)) continue;
                var strike = StrikeOf(enemy, unit);   // once a round and pair
                if (strike == null) continue;
                AnticipationRules.Routine(strike.Attacks, strike.Hit, strike.Crit, strike.PerHit, strike.CritMultiplier,
                                          out float mean, out float variance);
                if (!(mean > 0f)) continue;
                found.Add(new Threatener
                {
                    Enemy = enemy, At = enemy.Position, Reach = reach, Speed = enemy.Descriptor.State.CanMove ? enemy.CurrentSpeedMps : 0f,
                    Mean = mean, Variance = variance, Single = SingleAttackShare(enemy, unit), Held = HeldThisRound(enemy),
                    DrainKill = strike.DrainPerHit > 0f ? RiskMath.DrainDeathChance(strike.Attacks, strike.Hit, strike.DrainPerHit, levels) : 0f,
                    Aim = AimOf(enemy, unit), Pounce = enemy.Descriptor.State.Features.Pounce
                });
            }
            return found;
        }

        /// <summary>
        /// The melee damage coming at the unit at <paramref name="at"/>: real time within <paramref name="horizon"/> seconds, turn-based
        /// until its next turn.
        /// </summary>
        private static MeleeForecast Forecast(TacticalContext ctx, List<Threatener> threats, Vector3 at, float horizon)
        {
            var result = new MeleeForecast();
            var unit = ctx.Unit;
            bool realTime = CombatMemory.IsRealTime;
            bool away = HorizontalDistance(unit.Position, at) > 1f;
            float worst = 0f, drained = 1f;
            for (int i = 0; i < threats.Count; i++)
            {
                var threat = threats[i];
                float distance = HorizontalDistance(threat.At, at);
                float beyond = distance - threat.Reach;
                float share = realTime
                    ? AnticipationRules.RealTimeShare(beyond, threat.Speed, horizon, threat.Single)
                    : AnticipationRules.TurnShare(beyond, TurnBased.Controllers.TurnController.MetersOfFiveFootStep, threat.Speed * 3f,
                                                  threat.Single, threat.Pounce);
                if (beyond > 0f) share *= 1f - threat.Held;
                if (!(share > 0f)) continue;
                int nearer = 0;
                foreach (var ally in ctx.Allies)
                    if (ally != unit && HorizontalDistance(threat.At, ally.Position) <= distance + 0.5f) nearer++;
                float chance = AnticipationRules.PursuitChance(threat.Aim, nearer, away);
                AnticipationRules.Add(ref result.Damage, ref result.Variance, threat.Mean, threat.Variance, share, chance);
                drained *= 1f - threat.DrainKill * share * chance;
                float part = threat.Mean * share * chance;
                if (part < 1f) continue;
                result.Count++;
                if (beyond > 0f) result.Coming++;
                if (part > worst) { worst = part; result.Worst = threat.Enemy; }
            }
            result.Drop = AnticipationRules.DropChance(Math.Max(1f, CombatMath.HpBeforeDown(unit)), result.Damage, result.Variance);
            // Negative levels kill whatever the hit points say (Lann, 6 of 8 levels drained, in fight 13 of the same log).
            result.Drop = 1f - (1f - result.Drop) * drained;
            return result;
        }

        /// <summary>
        /// The spots a teleport can take the unit to before a lethal burst lands, as escape quotes for <see cref="AddTeleportEscape"/>.
        /// For a back-line unit (its role, range and weapons: PrefersBackline) at any HP, or one badly hurt or held in place.
        /// </summary>
        private static bool AddForeseenEscapes(TacticalContext ctx, List<Candidate> candidates, TurnMemory memory)
        {
            var unit = ctx.Unit;
            if (!PrefersBackline(ctx) && !BadlyHurt(ctx) && ctx.Permissions.CanWalk) return false;
            if (JustEscaped(unit)) return false;
            float range = 0f;
            foreach (var teleport in ctx.TeleportAbilities)
                if (teleport.CanTargetPoint) range = Math.Max(range, teleport.GetApproachDistance(null));
            if (!(range > 0f)) return false;
            var threats = ThreatenersOf(ctx);
            if (threats.Count == 0) return false;
            float hp = Math.Max(1f, CombatMath.HpBeforeDown(unit));
            var here = Forecast(ctx, threats, unit.Position, AnticipationRules.RoundSeconds);
            if (!AnticipationRules.Lethal(hp, here.Damage, here.Drop)) return false;

            float farthest = 0f, bestMain = 0f;
            foreach (var enemy in ctx.Enemies)
                if (!CombatMath.IsDisabled(enemy)) farthest = Math.Max(farthest, HorizontalDistance(unit.Position, enemy.Position));
            Candidate main = null;
            foreach (var c in candidates)
                if (c.Value > bestMain && (c.Slot == ActionSlot.Standard || c.Slot == ActionSlot.FullRound) && c.Teleport == null &&
                    !memory.Failed.Contains(c.Key) && Affordable(ctx, c))
                {
                    bestMain = c.Value;
                    main = c;
                }
            float rejoin = FightReach(ctx);
            range = Math.Min(range, farthest + rejoin);
            float rounds = RoundsInFight(ctx, unit);
            float levelWorth = AllyWorth(ctx, unit) / ValueModel.Horizon(rounds, 3f);
            float roundWorth = AnticipationRules.RoundWorth(levelWorth, bestMain);
            float dropHere = Math.Max(here.Drop, SpotDrop(ctx, unit, unit.Position));
            // Real time: what of the burst lands before the main action would go off. Turn-based it goes off first.
            float meanwhile = 0f;
            if (CombatMemory.IsRealTime)
            {
                float cast = main?.Ability != null ? ReadySeconds(unit, main.Ability) + CastSecondsOf(main.Ability, true) : 1f;
                meanwhile = Forecast(ctx, threats, unit.Position, Math.Min(AnticipationRules.RoundSeconds, cast)).Drop;
            }

            var spots = new List<(Vector3 point, float score)>(ForeseenSpots + 1);
            var center = Vector3.zero;
            int others = 0;
            foreach (var ally in ctx.Allies)
                if (ally != unit) { center += ally.Position; others++; }
            if (others > 0) center /= others;
            foreach (float share in ForeseenShares)
            {
                float distance = range * share;
                if (distance < 5f) continue;
                for (int i = 0; i < 16; i++)
                {
                    float angle = i * 22.5f * Mathf.Deg2Rad;
                    var point = unit.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                    var there = Forecast(ctx, threats, point, AnticipationRules.RoundSeconds);
                    // Somewhere clearly better; the damage breaks ties between safe spots, and so does staying near the party.
                    float score = (here.Drop - there.Drop) + 0.5f * (here.Damage - there.Damage) / hp -
                                  (others > 0 ? 0.004f * HorizontalDistance(point, center) : 0f);
                    if (!(score > 0.1f) || spots.Count >= ForeseenSpots && score <= spots[spots.Count - 1].score) continue;
                    if (!Rejoins(ctx, point, rejoin) || !LandingSpot(ref point) || AoeDangerAnalyzer.IsPositionDangerous(unit, point)) continue;
                    int at = spots.Count;
                    while (at > 0 && spots[at - 1].score < score) at--;
                    spots.Insert(at, (point, score));
                    if (spots.Count > ForeseenSpots) spots.RemoveAt(ForeseenSpots);
                }
            }
            bool any = false;
            string who = $"{here.Count} melee {(here.Count == 1 ? "enemy" : "enemies")}" + (here.Coming > 0 ? $", {here.Coming} still coming" : "");
            foreach (var spot in spots)
            {
                var there = Forecast(ctx, threats, spot.point, AnticipationRules.RoundSeconds);
                float dropThere = Math.Max(there.Drop, SpotDrop(ctx, unit, spot.point));
                float gross = AnticipationRules.EscapeWorth(dropHere, dropThere, roundWorth, rounds);
                if (!(gross > 0f)) continue;
                int before = ctx.EscapeQuotes?.Count ?? 0;
                NoteEscape(ctx, ForeseenKey, $"before {who} hit it: {here.Damage:0} damage on {hp:0} HP, down {here.Drop:P0}->{dropThere:P0}",
                           spot.point, gross, 0f, null);
                if ((ctx.EscapeQuotes?.Count ?? 0) == before) break;
                var quote = ctx.EscapeQuotes[before];
                quote.Foreseen = true;
                quote.MainLost = meanwhile * bestMain;
                quote.DownMeanwhile = meanwhile;
                any = true;
            }
            ReportOnce($"foreseen|{CombatMemory.Fight}|{CombatMemory.Round}|{unit.UniqueId}|{any}",
                $"[Escape] {unit.CharacterName}: {who} (worst {here.Worst?.CharacterName}) expected to deal {here.Damage:0} within a round, " +
                $"{hp:0} HP left, down {here.Drop:P0}" + (meanwhile > 0.01f ? $" ({meanwhile:P0} before its main action goes off)" : "") +
                (any ? $"; {spots.Count} safer spots for a teleport, best worth {ctx.EscapeQuotes.Where(q => q.Foreseen).Max(q => q.Gross):0.#}"
                     : "; no safer spot in the teleport's range"));
            return any;
        }

        private static bool Rejoins(TacticalContext ctx, Vector3 point, float rejoin)
        {
            foreach (var enemy in ctx.Enemies)
                if (!CombatMath.IsDisabled(enemy) && HorizontalDistance(point, enemy.Position) <= rejoin) return true;
            return false;
        }

        /// <summary>
        /// A spot a teleport can land on: on the walkable surface (snapped to it within a metre). Nothing between here and there
        /// matters, unlike for a walk.
        /// </summary>
        private static bool LandingSpot(ref Vector3 point)
        {
            try
            {
                var nearest = ObstacleAnalyzer.GetNearestNode(point, null);
                if (nearest.node == null || HorizontalDistance(nearest.position, point) > 1f) return false;
                point = nearest.position;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Real time: a foreseen escape that leaves the main action goes before it when the burst lands first, and no quick buff goes
        /// before an escape that is this turn's choice.
        /// </summary>
        private static void OrderForeseenEscape(TacticalContext ctx, List<Candidate> usable, ref Candidate quick, ref Candidate main)
        {
            if (!CombatMemory.IsRealTime) return;
            Candidate escape = null;
            foreach (var c in usable)
                if (c.ForeseenEscape) { escape = c; break; }
            if (escape == null || escape == quick) return;
            if (escape == main) { quick = null; return; }
            if (escape.Slot != ActionSlot.Move || main == null || main.Slot != ActionSlot.Standard) return;
            bool fromLanding = false;
            try
            {
                var aim = main.Target?.Position ?? main.Point;
                fromLanding = main.Ability != null && aim.HasValue && escape.Teleport != null &&
                              HorizontalDistance(escape.Teleport.Landings[0], aim.Value) <= main.Ability.GetApproachDistance(main.Target);
            }
            catch { }
            if (!AnticipationRules.EscapeGoesFirst(escape.Value, main.Value, escape.DownMeanwhile, fromLanding)) return;
            quick = null;
            main = escape;
        }

        private static readonly Dictionary<string, (int fight, int round, Vector3 from)> s_Escaped =
            new Dictionary<string, (int, int, Vector3)>(StringComparer.Ordinal);
        /// <summary>Units whose last decision could have teleported away: only they are watched between decisions.</summary>
        private static readonly Dictionary<string, int> s_CanEscape = new Dictionary<string, int>(StringComparer.Ordinal);

        internal static void NoteEscapeIssued(UnitEntityData unit) =>
            s_Escaped[unit.UniqueId] = (CombatMemory.Fight, CombatMemory.Round, unit.Position);

        /// <summary>It teleported away this round or the last: the next one only for enemies that are on it again (AddPressureEscapes).</summary>
        private static bool JustEscaped(UnitEntityData unit) =>
            s_Escaped.TryGetValue(unit.UniqueId, out var last) && last.fight == CombatMemory.Fight && CombatMemory.Round - last.round <= 1 &&
            HorizontalDistance(unit.Position, last.from) > 3f;

        private static void NoteCanEscape(TacticalContext ctx)
        {
            bool can = ctx.TeleportAbilities != null && PrefersBackline(ctx) && ctx.TeleportAbilities.Exists(a => a.CanTargetPoint);
            if (can) s_CanEscape[ctx.Unit.UniqueId] = CombatMemory.Fight;
            else s_CanEscape.Remove(ctx.Unit.UniqueId);
        }

        internal static bool CanEscape(UnitEntityData unit) =>
            s_CanEscape.Count > 0 && s_CanEscape.TryGetValue(unit.UniqueId, out int fight) && fight == CombatMemory.Fight && !JustEscaped(unit);

        /// <summary>
        /// Melee enemies going for the unit that are on it or there within three seconds, and the strongest full attack among them
        /// (0 unless <paramref name="withStrength"/>). Only for a unit that can teleport away.
        /// </summary>
        internal static int Converging(UnitEntityData unit, bool withStrength, out float strongest)
        {
            strongest = 0f;
            int count = 0;
            foreach (var enemy in Kingmaker.Game.Instance.State.Units)
            {
                if (enemy?.Descriptor?.State == null || !enemy.Descriptor.State.IsConscious || enemy.View == null ||
                    !(enemy.CombatState?.IsInCombat ?? false) || !unit.IsEnemy(enemy) || AimOf(enemy, unit) != EnemyAim.ThisUnit) continue;
                var weapon = enemy.GetThreatHandMelee()?.Weapon;
                if (weapon == null || CombatMath.IsDisabled(enemy)) continue;
                float beyond = HorizontalDistance(enemy.Position, unit.Position) - weapon.AttackRange.Meters - enemy.Corpulence - unit.Corpulence;
                if (beyond > 3f * enemy.CurrentSpeedMps) continue;
                count++;
                if (withStrength) strongest = Math.Max(strongest, StrikeOf(enemy, unit)?.Expected ?? 0f);
            }
            return count;
        }

        internal static void ClearAnticipation()
        {
            s_Escaped.Clear();
            s_CanEscape.Clear();
        }
    }
}
