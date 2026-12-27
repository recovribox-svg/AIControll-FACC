// ★ v0.3.29 test 4 (author-approved, body blocking fix 1): spot claims in real time. The game plans a real-time walk on an
// empty map and steers round other bodies only as it goes (UnitMovementAgent avoidance; turn-based marks the cells units
// stand on, TurnBased.Controllers.CombatController, and that walk cannot stop on them). A walk whose end spot a companion
// already stands on, or is walking to, pushes against that body until a stuck rule ends it. One walk to an enemy in five
// in the v0.3.27-v0.3.29 real-time logs started while another companion walked to the same enemy, 1-2 m away, so both
// headed for one spot. The approach now counts where the other companions stand - or, walking, where their walk ends -
// and takes a free side of the target when its straight spot is taken (PlanApproach). With no free side a weapon walk or
// an advance to that enemy is not offered (another enemy or action instead).
using CompanionAI_Pathfinder.Analysis;
using System;
using System.Collections.Generic;
using System.Linq;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Commands;
using Kingmaker.UnitLogic.Commands.Base;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>A unit's body where a walk ends against it: where it stands, or the end of its own walk not yet made.</summary>
        internal struct Body
        {
            public UnitEntityData Unit;
            public Vector3 At;
            public float Radius;
            /// <summary><see cref="At"/> is where this ally's walk ends, not where it stands.</summary>
            public bool Walking;
        }

        /// <summary>Crowded approaches searched for a free side this decision, and how many found none (the slow-decision line).</summary>
        private static int s_FreeSideSearches, s_NoFreeSide;

        /// <summary>The other units' bodies for this decision's approaches, read once (allies first, then enemies).</summary>
        private static List<Body> BodiesFor(TacticalContext ctx)
        {
            if (ctx.Bodies != null) return ctx.Bodies;
            var bodies = new List<Body>(ctx.Allies.Count + ctx.Enemies.Count);
            foreach (var ally in ctx.Allies)
            {
                // ★ v1.0.3: nor its own mount, which moves with it ("Horse stands where it would" sent riders round their target).
                if (ally == null || ally == ctx.Unit || ally == ctx.Mount) continue;
                var claim = CombatMemory.IsRealTime ? WalkClaim(ally) : null;
                bodies.Add(new Body { Unit = ally, At = claim ?? ally.Position, Radius = ally.Corpulence, Walking = claim.HasValue });
            }
            foreach (var enemy in ctx.Enemies)
                if (enemy != null) bodies.Add(new Body { Unit = enemy, At = enemy.Position, Radius = enemy.Corpulence });
            ctx.Bodies = bodies;
            return bodies;
        }

        /// <summary>
        /// Where <paramref name="ally"/>'s walk ends: a command of its own that has not started and is not yet close enough to
        /// its target by the game's own test (UnitCommand.IsUnitCloseEnough) - a walk to a spot, or to a target it stops
        /// short of by the command's approach radius, on the straight line (SpotRules.WalkEnd). Null when it is not walking.
        /// </summary>
        internal static Vector3? WalkClaim(UnitEntityData ally)
        {
            try
            {
                var command = WalkingCommand(ally);
                if (command == null) return null;
                var to = command.ApproachPoint;
                var from = ally.Position;
                SpotRules.WalkEnd(from.x, from.z, to.x, to.z, command.ApproachRadius, out float x, out float z);
                return new Vector3(x, to.y, z);
            }
            catch { }
            return null;
        }

        /// <summary>
        /// The command <paramref name="unit"/> walks for: its own walk, attack or cast that has not started and is not yet
        /// close enough to its target by the game's own test (UnitCommand.IsUnitCloseEnough). Null when it is not walking.
        /// </summary>
        internal static UnitCommand WalkingCommand(UnitEntityData unit)
        {
            try
            {
                var raw = unit?.Commands?.Raw;
                if (raw == null) return null;
                int seen = 0;
                foreach (var command in raw)
                {
                    if (++seen > 8) break;   // the game's command slots are few; no unbounded custom queue is scanned
                    if (command == null || command.IsFinished || command.IsStarted || command.Executor != unit) continue;
                    if (!(command is UnitMoveTo) && !(command is UnitAttack) && !(command is UnitUseAbility)) continue;
                    if (command.IsUnitCloseEnough()) continue;   // there already: it stands where it is
                    return command;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// The body that takes <paramref name="spot"/> for this unit (SpotRules.Takes), other than <paramref name="target"/>
        /// itself; null when it is free.
        /// </summary>
        private static Body? TakenAt(TacticalContext ctx, Vector3 spot, UnitEntityData target)
        {
            float own = (ctx.Mount ?? ctx.Unit).Corpulence;
            foreach (var body in BodiesFor(ctx))
            {
                if (body.Unit == target || Math.Abs(body.At.y - spot.y) > SpotRules.SameFloor) continue;
                if (SpotRules.Takes(body.At.x, body.At.z, body.Radius, spot.x, spot.z, own)) return body;
            }
            return null;
        }

        /// <summary>
        /// The 16 spots on a ring of <paramref name="radius"/> round <paramref name="center"/> (PlanApproach's search), in
        /// ring order, or the nearest to <paramref name="from"/> first when only a few of them are priced.
        /// </summary>
        private static Vector3[] RingSpots(Vector3 center, float radius, Vector3 from, bool nearestFirst)
        {
            var spots = new Vector3[16];
            for (int i = 0; i < 16; i++)
            {
                float angle = i * 22.5f * Mathf.Deg2Rad;
                spots[i] = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
            }
            if (nearestFirst)
            {
                var keys = new float[16];
                for (int i = 0; i < 16; i++) keys[i] = (spots[i] - from).sqrMagnitude;
                Array.Sort(keys, spots);
            }
            return spots;
        }

        /// <summary>
        /// ★ S2 (turn-based): a walk may end on the grid cell at <paramref name="point"/> by the game's own rule - the cell
        /// is walkable and no ally holds it (GraphNode.AllyBlocked, which the game's path search and its AI read:
        /// LosPathConditionForGrid, AiAction.ScorePath). Unknown (no grid): free, as before.
        /// </summary>
        private static bool CellFreeAt(Vector3 point)
        {
            try
            {
                var cell = Analysis.BattlefieldGrid.CellAt(point);
                return cell == null || SpotRules.CellFree(cell.Walkable, cell.AllyBlocked);
            }
            catch (Exception ex)
            {
                // ★ v0.5.0 audit (HYG-01): match CellSpot's fail-closed default and report once per fight so systematic
                // grid lookup failures are visible in playtest logs.
                if (CombatMemory.FirstThisFight("cell-free-err|" + ex.GetType().Name))
                    Main.Log($"[Approach] grid cell check unavailable ({ex.GetType().Name}: {ex.Message}); treating cell as blocked");
                return false;
            }
        }

        /// <summary>
        /// ★ S2 (turn-based): the free side at <paramref name="point"/> as a place a walk can end - the centre of its grid
        /// cell, when that cell is free by the game's rule and <paramref name="target"/> is in reach and in sight from the
        /// centre by the game's test (UnitCommand.IsUnitCloseEnough, with SpotRules.CellReachMargin to spare: the walk
        /// stops up to SpotRules.CellArrival short of the centre).
        /// </summary>
        private static bool CellSpot(UnitEntityData target, float range, Vector3 eye, ref Vector3 point)
        {
            try
            {
                var cell = Analysis.BattlefieldGrid.CellAt(point);
                if (cell == null || !SpotRules.CellFree(cell.Walkable, cell.AllyBlocked)) return false;
                var centre = (Vector3)cell.position;
                float reach = range - SpotRules.CellReachMargin;
                if (!(reach > 0f) || !Kingmaker.UnitLogic.Commands.Base.UnitCommand.IsUnitCloseEnough(target.Position, centre, centre + eye, reach, true, 0f)) return false;
                point = centre;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// ★ S2: the walk to a free side must fit one move action in turn-based combat - the action it was priced for
        /// follows on the next decision of the same turn (CommandDispatcher: the one-move rule of a walk-then-act command).
        /// </summary>
        private static bool OneMoveWalk(Candidate c) =>
            SpotRules.OneMoveWalk(c.MoveFirst, c.FreeSideWalk, CombatMemory.IsRealTime,
                                  c.Slot == ActionSlot.Standard || c.FullAttack && c.NeedsMove);   // ★ v1.0.3: a rider's full attack follows too

        /// <summary>For the decision log: who takes the straight approach's spot.</summary>
        private static string TakerNote(Body body) =>
            body.Walking ? $"{body.Unit.CharacterName} walks to where it would stand" : $"{body.Unit.CharacterName} stands where it would";

        /// <summary>
        /// A weapon walk or an advance to <paramref name="enemy"/> with no free side left (the approach's
        /// <see cref="Approach.NoFreeSide"/>) is not offered; said once a fight per unit and enemy.
        /// </summary>
        private static bool SkipNoFreeSide(TacticalContext ctx, UnitEntityData enemy, Approach approach)
        {
            if (approach?.NoFreeSide == null) return false;
            // ★ v0.3.70 features review (log size): 269 such rows, 61 KB of a 1.1 MB real-time log - one row per enemy, with
            // the spot counts. Now one row a decision names the enemies new this fight and who takes their side; the counts
            // go to the debug log. Marked as said only when the decision is logged (a preview's are dropped).
            string key = $"{CombatMemory.Fight}|{ctx.Unit.UniqueId}|{enemy.UniqueId}";
            if (s_NoFreeSideSaid.Contains(key)) return true;
            var notes = ctx.NoFreeSideNotes ?? (ctx.NoFreeSideNotes = new List<KeyValuePair<string, string>>(4));
            if (notes.Count >= 16 || notes.Exists(n => n.Key == key)) return true;
            string detail = approach.NoFreeSide;
            int cut = detail.IndexOf(';');
            notes.Add(new KeyValuePair<string, string>(key, $"{enemy.CharacterName} ({(cut > 0 ? detail.Substring(0, cut) : detail)})"));
            if (Main.VerboseOn) Main.Verbose($"[Walk] {ctx.Unit.CharacterName}: no free side beside {enemy.CharacterName} ({detail})");
            return true;
        }

        private static readonly HashSet<string> s_NoFreeSideSaid = new HashSet<string>(StringComparer.Ordinal);
        private static int s_NoFreeSideFight = -1;

        private static void FlushNoFreeSide(TacticalContext ctx)
        {
            var notes = ctx.NoFreeSideNotes;
            if (notes == null || notes.Count == 0) return;
            if (s_NoFreeSideFight != CombatMemory.Fight) { s_NoFreeSideFight = CombatMemory.Fight; s_NoFreeSideSaid.Clear(); }
            if (s_NoFreeSideSaid.Count > 2048) s_NoFreeSideSaid.Clear();
            foreach (var n in notes) s_NoFreeSideSaid.Add(n.Key);
            Main.Log($"[Walk] {ctx.Unit.CharacterName}: no free side beside {string.Join(", ", notes.Select(n => n.Value))} - " +
                     "no walk to them while that holds");
            notes.Clear();
        }

        /// <summary>
        /// ★ v0.3.29 test 5 (v0.3.29 test 4 real-time log): the allies not in <paramref name="counted"/> whose walk, in the
        /// time a cast takes (SpotRules.WalkInSeconds), passes a point where <paramref name="inside"/> says the area would
        /// catch them. Orvath's Fan of Flames was aimed past Seelah and Camellia where they stood; both were walking to the
        /// Cultist Archer and took 9 each when it landed 1.5 s later (Seelah 13 -> 4 HP). Real time only (turn-based, nobody
        /// else moves during a turn); a walking ally is where its own command not yet started takes it (BodiesFor).
        /// </summary>
        private static List<UnitEntityData> AlliesWalkingInto(TacticalContext ctx, ICollection<UnitEntityData> counted,
                                                              Func<UnitEntityData, Vector3, bool> inside)
        {
            if (!CombatMemory.IsRealTime) return null;
            List<UnitEntityData> found = null;
            try
            {
                foreach (var body in BodiesFor(ctx))
                {
                    var ally = body.Unit;
                    if (!body.Walking || ally == ctx.Unit || counted.Contains(ally) || !ctx.Allies.Contains(ally)) continue;
                    Vector3 from = ally.Position;
                    float distance = HorizontalDistance(from, body.At);
                    int steps = SpotRules.WalkSteps(distance, Math.Max(1.5f, ally.CurrentSpeedMps), SpotRules.WalkInSeconds,
                                                    SpotRules.WalkInStep, out float covered);
                    for (int k = 1; k <= steps; k++)
                    {
                        var point = Vector3.Lerp(from, body.At, covered * k / steps / distance);
                        if (!inside(ally, point)) continue;
                        (found ?? (found = new List<UnitEntityData>())).Add(ally);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Tactics] walking-in allies for {ctx.Unit.CharacterName}: {ex.Message}");
            }
            return found;
        }

        /// <summary>
        /// ★ v0.3.29 test 6 (author-approved): the option walks first and the unit is boxed in where it stands - two walks in a
        /// row got nowhere from this spot (CombatMemory.NoteStuckWalk) - so it is not offered for a round. Getting out of a
        /// harmful area or a swarm stays open (its walk is the way out, and staying costs). The unit acts from where it stands
        /// or waits for the bodies round it to move. Said once per boxed-in spell.
        /// </summary>
        private static bool BoxedInWalk(TacticalContext ctx, Candidate c)
        {
            if (!CombatMemory.IsRealTime || !(c.NeedsMove || c.MoveFirst || c.Kind == CandidateKind.Move)) return false;
            if (c.Key == "move:leave-area" || c.Key == "move:outofswarm") return false;
            if (!CombatMemory.BoxedIn(ctx.Unit, out double until)) return false;
            ReportOnce($"boxed-in|{ctx.Unit.UniqueId}|{until:F1}",
                () => $"[Walk] {ctx.Unit.CharacterName}: boxed in - no walk offered for now (e.g. {c.Label})");
            return true;
        }

        /// <summary>
        /// ★ v1.0.3 review4: the option has to walk into melee or touch reach of an enemy in a crowd that has kept this unit out
        /// (CombatMemory.NoteCrowdedOut). Shots, spells and options in place stay open.
        /// </summary>
        private static bool CrowdedOut(TacticalContext ctx, Candidate c)
        {
            if (c.Target == null || !(c.NeedsMove || c.MoveFirst || c.Kind == CandidateKind.Move) || c.SightWalk) return false;
            if (!CombatMemory.CrowdKeepsOut(ctx.Unit, c.Target)) return false;
            bool intoReach = c.Kind == CandidateKind.WeaponAttack ? !ctx.HasRangedWeapon
                : c.ApproachRadius > 0f && c.ApproachRadius <= 3.5f;
            if (!intoReach) return false;
            ReportOnce($"crowded-out|{ctx.Unit.UniqueId}|{c.Target.UniqueId}|{CombatMemory.Round}",
                () => $"[Walk] {ctx.Unit.CharacterName}: no walk into the crowd round {c.Target.CharacterName} for now (e.g. {c.Label})");
            return true;
        }

        /// <summary>Far sight searches one decision may make (each up to about a hundred sight tests).</summary>
        private const int MaxFarSightSearches = 4;

        /// <summary>
        /// ★ v1.0.3 review4 (review3 real-time log): real time, no spot in a straight line of the unit sees
        /// <paramref name="enemy"/> (FindSightSpot): Orvath and Aeiluvetar stood behind a corner for about 20 rounds while
        /// Lann and three others shot and struck the last two shadows from the other side of it. Spots beside allies that see
        /// it now, then round the enemy at the reach's distance: free, outside harmful areas, on the same connected ground,
        /// no farther than this move in a straight line; the nearest one. The walk's own path is checked when it is issued.
        /// </summary>
        private static Vector3? FindFarSightSpot(TacticalContext ctx, UnitEntityData enemy, float reach)
        {
            var unit = ctx.Unit;
            if (!CombatMemory.IsRealTime || !ctx.HasMove || !(ctx.MoveRange > 0f) || !(reach > 0f)) return null;
            if (ctx.FarSightSearches >= MaxFarSightSearches) return null;
            ctx.FarSightSearches++;
            try
            {
                Vector3 eye = unit.EyePosition - unit.Position;
                float body = unit.Corpulence;
                Vector3? best = null;
                float bestDistance = ctx.MoveRange;
                void Try(Vector3 point)
                {
                    float distance = HorizontalDistance(unit.Position, point);
                    if (distance >= bestDistance || distance < 1.5f) return;
                    if (!AoeDangerAnalyzer.OnSameGround(unit, ref point)) return;
                    if (!UnitCommand.IsUnitCloseEnough(enemy.Position, point, point + eye, reach, true, 0f)) return;
                    if (BodyBlocksSpot(ctx, unit, body, point)) return;
                    if (AoeDangerAnalyzer.EnteringDanger(unit, point, point, out _) > 0f) return;
                    best = point;
                    bestDistance = distance;
                }
                foreach (var ally in ctx.Allies)
                {
                    if (ally == null || ally == unit || HorizontalDistance(unit.Position, ally.Position) > ctx.MoveRange + 2f) continue;
                    if (!UnitCommand.IsUnitCloseEnough(enemy.Position, ally.Position, ally.EyePosition, reach, true, 0f)) continue;
                    float side = (ally.Corpulence + body) * 1.1f;
                    for (int i = 0; i < 8; i++) Try(ally.Position + Side(i * 45f) * side);
                }
                if (!best.HasValue)
                    foreach (float share in s_FarSightRings)
                        for (int i = 0; i < 12; i++) Try(enemy.Position + Side(i * 30f) * Math.Max(3f, reach * share));
                if (best.HasValue)
                    ReportOnce($"far-sight|{unit.UniqueId}|{enemy.UniqueId}|{CombatMemory.Fight}",
                        () => $"[Sight] {unit.CharacterName}: no spot near it sees {enemy.CharacterName} - one {bestDistance:F0} m away does");
                return best;
            }
            catch (Exception ex)
            {
                Main.Verbose($"[Sight] {unit.CharacterName}->{enemy.CharacterName}: {ex.Message}");
                return null;
            }
        }

        private static readonly float[] s_FarSightRings = { 0.85f, 0.5f };

        private static Vector3 Side(float degrees)
        {
            float angle = degrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }

        /// <summary>
        /// ★ v1.0.3 review4 (review3 log): the game's approach distance for one target. Potions handed to an ally failed inside
        /// that method (another mod's patched copy of it) and the whole option was lost for every ally; now only the target it
        /// failed for is passed over, and the log says which and what was missing.
        /// </summary>
        private static bool TryApproachRange(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.AbilityData ability, UnitEntityData target, out float range)
        {
            range = 0f;
            try
            {
                if (target != null && target.View == null) return false;   // no body in the scene: nothing can be aimed at it
                range = ability.GetApproachDistance(target);
                return true;
            }
            catch (Exception ex)
            {
                ReportOnce($"approach-range|{ability.Blueprint?.AssetGuid}|{target?.UniqueId}",
                    () => $"[Tactics] {unit.CharacterName}: {ability.Name} on {target?.CharacterName}: no approach distance - {ex.GetType().Name} at {CombatMath.ThrownAt(ex)} " +
                          $"(caster {ability.Caster?.CharacterName ?? "none"}, fact {(ability.Fact == null ? "none" : ability.Fact.Active ? "on" : "off")}, " +
                          $"item {(ability.SourceItem == null ? "none" : $"{ability.SourceItem.Count}x{ability.SourceItem.Charges}, worn by {ability.SourceItem.Wielder?.CharacterName ?? "nobody"}")}, view {target?.View != null})");
                return false;
            }
        }

        /// <summary>For the decision log: an ally counted because it walks into the area.</summary>
        private static string WalkingInTag(List<UnitEntityData> walkingIn, UnitEntityData ally) =>
            walkingIn != null && walkingIn.Contains(ally) ? " (walking in)" : "";

        /// <summary>The slow-decision line's note on crowded approaches.</summary>
        private static string FreeSideNote() =>
            s_FreeSideSearches > 0 ? $"; crowded approaches searched for a free side {s_FreeSideSearches}" +
                                     (s_NoFreeSide > 0 ? $" ({s_NoFreeSide} with none)" : "") : "";
    }
}
