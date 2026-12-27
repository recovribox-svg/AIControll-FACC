// ★ v0.3.50 review2: Native Death from Above: one custom leap, a fixed native landing, then the game's own queued charge attack.
using System;
using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Analysis;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic;
using Kingmaker.UnitLogic.Abilities;
using Kingmaker.UnitLogic.Commands;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        private enum GriffonRefusal { None, NativeTarget, RangeOrSight, Endpoint, Hazard, TargetBody, OtherBody, Swarm, Weapon, WeaponReach }

        internal sealed class GriffonPlan
        {
            internal Vector3 From, TargetAt, Landing;
            internal AbilityProfile.GriffonChargeEffect Charge;
            internal float Reach;
            internal bool Full, RealTime;
            internal List<Body> Bodies;
            internal List<UnitEntityData> Enemies, SwarmRecipients;
            /// <summary>★ v1.0.3 review5: the harmful area the landing is in, priced as a walk that ends there pays for it.</summary>
            internal LandingArea Area;
        }

        internal struct LandingArea
        {
            internal string Name;
            internal float Danger, Stop, RoundsLeft, Affect, Linger;
            internal bool MovementOnly, EndsInside;
        }

        private static IEnumerable<Candidate> EvaluateGriffonAttack(TacticalContext ctx, AbilityData ability, AbilityProfile profile,
                                                                    UnitEntityData onlyTarget)
        {
            var unit = ctx.Unit;
            var none = Enumerable.Empty<Candidate>();
            if (profile.GriffonAttack == null || ability.Spellbook != null || ability.SourceItem != null ||
                ability.MagicHackData != null || ability.ShadowSpellSettings != null || ConsumablePolicy.SpentMaterial(ability) != null ||
                CastOutcome.HeldChargeOf(unit) != null || ArmedRangedSpell(unit) != null ||
                !ctx.Permissions.CanWalk || ctx.Permissions.MovementOnly || unit.RiderPart != null || unit.SaddledPart != null ||
                !unit.IsInCombat || !ability.IsAvailable) return none;
            var slot = SlotOf(ability);
            // The native component makes this full-round in TB, standard in RT. Uninspected action overrides do not
            // turn the dedicated leap into a free preparation or an ordinary walking attack.
            if (slot != (CombatMemory.IsRealTime ? ActionSlot.Standard : ActionSlot.FullRound) ||
                slot == ActionSlot.FullRound && !ctx.HasFullRound || slot == ActionSlot.Standard && !ctx.HasStandard) return none;
            if (!CombatMath.TryGriffonCharge(ability, out var charge))
            {
                ReportOnce($"griffon-charge|{CombatMemory.Fight}|{unit.UniqueId}|{CombatMemory.AbilityKey(ability)}",
                    () => $"[Griffon] {unit.CharacterName}: {ability.Name} withheld: native charge effect, current stealth/charge, mount or immunity state not supported");
                return none;
            }
            bool full = CombatMath.GriffonCanPounce(unit);
            var candidates = new List<Candidate>();
            bool needLos = new UnitUseAbility(ability, new Kingmaker.Utility.TargetWrapper(unit)).NeedLoS;
            var budget = new GriffonQueryBudget();
            var landings = new List<GriffonLanding>();
            int nativeRefused = 0, rangeRefused = 0;
            var firstRefusal = GriffonRefusal.None;
            GriffonPlan witness = null;
            UnitEntityData witnessTarget = null, witnessBlocker = null;
            void Refused(GriffonRefusal reason, UnitEntityData enemy, GriffonPlan plan, UnitEntityData blocker = null)
            {
                if (firstRefusal != GriffonRefusal.None) return;
                firstRefusal = reason; witnessTarget = enemy; witness = plan; witnessBlocker = blocker;
            }
            var targets = onlyTarget == null ? ctx.Enemies.OrderBy(ctx.Distance) : Enumerable.Repeat(onlyTarget, 1);
            foreach (var enemy in targets)
            {
                if (enemy?.View == null || !unit.IsEnemy(enemy) || !enemy.State.IsConscious) continue;
                if (ctx.TurnedAllies.Contains(enemy)) continue;
                if (!ability.CanTarget(new Kingmaker.Utility.TargetWrapper(enemy))) { nativeRefused++; continue; }
                float radius = ability.GetApproachDistance(enemy);
                if (!InRangeNow(unit, enemy.Position, radius, needLos)) { rangeRefused++; continue; }
                if (!budget.TryLanding()) break;
                if (!CombatMath.TryGriffonLanding(unit, enemy, out var landing))
                { Refused(GriffonRefusal.Endpoint, enemy, null); continue; }
                var plan = new GriffonPlan { From = unit.Position, TargetAt = enemy.Position, Landing = landing, Charge = charge,
                    Full = full, RealTime = CombatMemory.IsRealTime, Bodies = BodiesFor(ctx), Enemies = ctx.Enemies,
                    SwarmRecipients = SwarmTargets(ctx) };
                if (!GriffonLandingClear(unit, enemy, plan, freshBodies: false, out var refusal, out var blocker))
                { Refused(refusal, enemy, plan, blocker); continue; }
                // ★ v1.0.3 review5: every landing first; the quotes then go to the targets worth most, not to the nearest.
                float credit = GriffonBackline(unit, enemy);
                landings.Add(new GriffonLanding { Enemy = enemy, Plan = plan, Radius = radius, Credit = credit,
                    Rank = DamageValue(enemy, CombatMath.EstimateWeaponAttack(unit, enemy, full: false)) * credit * (1f - plan.Area.Stop) });
            }
            foreach (var found in landings.OrderByDescending(l => l.Rank))
            {
                var enemy = found.Enemy;
                var plan = found.Plan;
                var landing = plan.Landing;
                float radius = found.Radius;
                if (!budget.TryWeaponQuote()) break;
                var attack = CombatMath.EstimateGriffonAttack(unit, enemy, full, charge);
                if (attack == null || !(attack.ExpectedDamage > 0f)) { Refused(GriffonRefusal.Weapon, enemy, plan); continue; }
                if (!CombatMath.GriffonLandingReaches(unit, enemy, landing, attack.Reach))
                { Refused(GriffonRefusal.WeaponReach, enemy, plan); continue; }
                plan.Reach = attack.Reach;
                // ★ v1.0.3 (user report 7): the leap is a charge (its +2 to hit, the game's ChargeBuff) and is credited as one,
                // as EvaluateCharge does. Without it a leap always lost to "Charge" on the same enemy, and to a walk and
                // attack of the same worth because only the leap paid for where it lands.
                float factor = AttackWeight(ctx, enemy, false) * WakeFactor(enemy, attack.ExpectedDamage) * ChargeCredit;
                float value = DamageValue(enemy, attack) * factor * found.Credit;
                // ★ v1.0.3 review5: the flank it makes for an ally, as any melee attack.
                value += FlankPartnerBonus(enemy, attack, out string flankTag) * AttackWeight(ctx, enemy, false);
                // ★ v1.0.3 review5: landing in an area (Grease, a fog) costs what a walk that ends there costs, and may end the attack
                // before it starts. It used to refuse the leap, while walks into the same Grease stayed on offer.
                var area = plan.Area;
                float stay = 0f;
                if (area.Danger > 0f)
                {
                    value *= 1f - area.Stop;
                    stay = AreaStayCost(ctx, unit, area.Danger, area.RoundsLeft, area.EndsInside, area.MovementOnly, area.Affect, area.Linger,
                        () => ProvokeRisk(ctx, landing, 1f, spoiledByHit: 0f)?.Cost ?? 0f);
                }
                // The native flight suppresses traversal AoOs. Its landing still risks the same exposure and loss
                // of cover for allies as other relocations; the real charge child's temporary AC penalty is a cost.
                // ★ v1.0.3: by the rule of every other walk into melee (MoveRisk): in full when badly hurt, else less what the
                // leap takes off the allies.
                float leaves, exposure;
                if (BadlyHurt(ctx))
                {
                    exposure = ExposureCost(ctx, landing);
                    leaves = ValueModel.LeavesAlliesCost(PartyShift(ctx, landing), OwnFall(ctx, landing));
                }
                else exposure = HealthyExposure(ctx, landing, false, out _, out leaves);
                float armor = Math.Min(0f, DefenseValue(ctx, landing, charge.Armor));
                value = value - exposure - leaves - stay + armor;
                var candidate = new Candidate { Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Target = enemy,
                    Offensive = true, Value = value, Griffon = plan, ApproachRadius = radius, NeedLoS = needLos,
                    ModeAt = landing, ModeFactor = factor * found.Credit * (1f - area.Stop),
                    Key = $"griffon:{CombatMemory.AbilityKey(ability)}:{enemy.UniqueId}",
                    Label = $"{ability.Name}->{enemy.CharacterName} (native leap, {(full ? attack.Attacks + " pounce attacks" : "one attack")}" +
                        (exposure + leaves - armor > 0f ? $", landing cost {exposure + leaves - armor:0.#}" : "") +
                        (found.Credit > 1f ? $", backline x{found.Credit:0.##}" : "") + ")" + flankTag +
                        (area.Danger > 0f ? $" [into {area.Name} -{stay:0.#}{(area.Stop > 0f ? $", {area.Stop:P0} stopped" : "")}]" : "") };
                // ★ v0.3.52: compare the same owned/allowed attack modes as an ordinary attack, while its exact
                // routine is still cached. Mode sets reprice lines only; no extra node/path/own-weapon quote.
                float originalValue = candidate.Value;
                string originalLabel = candidate.Label;
                try { ChooseAttackModes(ctx, candidate, attack); }
                catch (Exception ex)
                {
                    candidate.Value = originalValue; candidate.Label = originalLabel; candidate.Modes = null;
                    ReportOnce($"griffon-modes|{CombatMemory.Fight}|{unit.UniqueId}|{ex.GetType().Name}",
                        () => $"[Griffon] {unit.CharacterName}: mode appraisal unavailable ({ex.GetType().Name}); retains current native attack estimate");
                }
                candidates.Add(candidate);
            }
            if (candidates.Count == 0)
            {
                if (firstRefusal == GriffonRefusal.None)
                    firstRefusal = rangeRefused > 0 ? GriffonRefusal.RangeOrSight : GriffonRefusal.NativeTarget;
                // Bounded shared ReportOnce memo; distinguish changed refusal stages within the fight. Build the
                // witness text lazily from results already read. Never re-query a node, path, target or weapon for logs.
                ReportOnce($"griffon-no-landing|{CombatMemory.Fight}|{unit.UniqueId}|{CombatMemory.AbilityKey(ability)}|{firstRefusal}",
                    () => $"[Griffon] {unit.CharacterName}: {ability.Name} found no safe attack within budget; first refusal={firstRefusal}; " +
                        $"native target refusals={nativeRefused}, range/sight refusals={rangeRefused}; " +
                        $"({budget.LandingAttempts}/{GriffonQueryBudget.MaxLandingAttempts} landings, " +
                        $"{budget.WeaponQuotes}/{GriffonQueryBudget.MaxWeaponQuotes} native weapon quotes); " +
                        $"ability={CombatMemory.AbilityKey(ability)}, target={witnessTarget?.UniqueId ?? "none"}" +
                        (witness == null ? "" : $", from={witness.From}, targetAt={witness.TargetAt}, landing={witness.Landing}") +
                        (witnessBlocker == null ? "" : $", blocker={witnessBlocker.UniqueId}"));
            }
            else
                ReportOnce($"griffon-admitted|{CombatMemory.Fight}|{unit.UniqueId}|{CombatMemory.AbilityKey(ability)}",
                    () => $"[Griffon] {unit.CharacterName}: {ability.Name} admitted {candidates.Count} safe attack(s); " +
                        $"sample={candidates[0].Label}, value={candidates[0].Value:0.#}; ability={CombatMemory.AbilityKey(ability)}");
            return candidates;
        }

        private struct GriffonLanding
        {
            internal UnitEntityData Enemy;
            internal GriffonPlan Plan;
            internal float Radius, Credit, Rank;
        }

        /// <summary>★ v1.0.3 review5: reaching an archer or caster no party member holds in melee (GriffonAttackRules.BacklineFactor).</summary>
        private static float GriffonBackline(UnitEntityData unit, UnitEntityData enemy)
        {
            try
            {
                bool held = false;
                foreach (var engager in enemy.CombatState.EngagedBy)
                    if (engager != null && !engager.IsEnemy(unit)) { held = true; break; }
                return GriffonAttackRules.BacklineFactor(EnemyThreat.AttackThreatShare(enemy), enemy.GetFirstWeapon()?.Blueprint.IsRanged ?? false, held);
            }
            catch { return 1f; }
        }

        /// <summary>
        /// ★ v1.0.3 review5 (author's brief): the leap stands in for a charge on the same enemy whenever it has a landing there - no
        /// run, no attacks of opportunity, no body in the way.
        /// </summary>
        private static void PreferLeapToCharge(List<Candidate> list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var charge = list[i];
                if (charge.Griffon != null || charge.Ability == null || charge.Key == null || !charge.Key.StartsWith("charge:", StringComparison.Ordinal)) continue;
                var leap = list.FirstOrDefault(c => c.Griffon != null && c.Target == charge.Target && c.Value > 0f);
                if (leap == null) continue;
                leap.Value = GriffonAttackRules.OverCharge(leap.Value, charge.Value);
                list.RemoveAt(i);
            }
        }

        /// <summary>★ v1.0.3 review5: no walk up to an enemy while a pouncing leap is the next action (GriffonAttackRules.WaitsForLeap).</summary>
        private static bool WaitsForLeap(TacticalContext ctx)
        {
            if (ctx.LeapAbility == null) return false;
            if (ctx.LeapHeld.HasValue) return ctx.LeapHeld.Value;
            bool held = false;
            try
            {
                var unit = ctx.Unit;
                var ability = ctx.LeapAbility;
                var slot = SlotOf(ability);
                bool now = slot == ActionSlot.FullRound ? ctx.HasFullRound : ctx.HasStandard;
                bool pounce = unit.State.Features.Pounce && !unit.State.HasCondition(UnitCondition.Staggered);
                if (GriffonAttackRules.WaitsForLeap(pounce, now, BadlyHurt(ctx), true) && ability.IsAvailable && unit.RiderPart == null && unit.SaddledPart == null)
                {
                    int looked = 0;
                    foreach (var enemy in ctx.Enemies.OrderBy(ctx.Distance))
                    {
                        if (ctx.TurnedAllies.Contains(enemy) || enemy?.View == null || !enemy.State.IsConscious ||
                            !ability.CanTarget(new Kingmaker.Utility.TargetWrapper(enemy))) continue;
                        if (++looked > 8) break;
                        if (!CombatMath.TryGriffonLanding(unit, enemy, out var landing)) continue;
                        var plan = new GriffonPlan { From = unit.Position, TargetAt = enemy.Position, Landing = landing, RealTime = CombatMemory.IsRealTime,
                            Bodies = BodiesFor(ctx), Enemies = ctx.Enemies, SwarmRecipients = SwarmTargets(ctx) };
                        if (!GriffonLandingClear(unit, enemy, plan, freshBodies: false, out _, out _) || plan.Area.Danger > 0f) continue;
                        held = true;
                        ReportOnce($"griffon-waits|{CombatMemory.Fight}|{unit.UniqueId}",
                            () => $"[Griffon] {unit.CharacterName}: keeps its place for {ability.Name} on {enemy.CharacterName} (a full attack from here; a walk up would spoil it)");
                        break;
                    }
                }
            }
            catch (Exception ex) { Main.Verbose($"[Griffon] {ctx.Unit.CharacterName}: waiting for the leap not judged - {ex.Message}"); }
            ctx.LeapHeld = held;
            return held;
        }

        private static bool GriffonLandingClear(UnitEntityData unit, UnitEntityData target, GriffonPlan plan, bool freshBodies,
                                                out GriffonRefusal refusal, out UnitEntityData blocker)
        {
            refusal = GriffonRefusal.None; blocker = null;
            var at = plan.Landing;
            // Check the endpoint only: neither a line across Grease nor a normal navmesh route is the custom flight.
            // ★ v1.0.3 review5: a pit is refused, as is an area worse at issue than when it was priced; any other is a price.
            var area = new LandingArea();
            area.Danger = AoeDangerAnalyzer.EnteringDanger(unit, at, at, out area.Name, out area.RoundsLeft, out area.EndsInside, out area.Stop,
                out area.MovementOnly, out area.Affect, out area.Linger, out var worst);
            if (area.Danger > 0f && (worst != null && AreaEntry.PitOf(worst.Blueprint) != null || freshBodies && area.Danger > plan.Area.Danger + 0.05f))
            { refusal = GriffonRefusal.Hazard; return false; }
            if (!freshBodies) plan.Area = area;
            const float room = GriffonAttackRules.LandingOverlap / SpotRules.Overlap;
            // The native nearest-node snap can move its ideal body-touch landing inward. Weapon reach alone is
            // an upper distance bound; apply the same existing body-overlap rule to the actual target too.
            if (Math.Abs(target.Position.y - at.y) <= SpotRules.SameFloor &&
                SpotRules.Takes(target.Position.x, target.Position.z, target.Corpulence * room, at.x, at.z, unit.Corpulence * room))
            { refusal = GriffonRefusal.TargetBody; blocker = target; return false; }
            foreach (var body in plan.Bodies)
            {
                var other = body.Unit;
                if (other == null || other == target || other == unit || other.State.IsDead) continue;
                Vector3 position = freshBodies ? (CombatMemory.IsRealTime ? WalkClaim(other) : null) ?? other.Position : body.At;
                float radius = freshBodies ? other.Corpulence : body.Radius;
                if (Math.Abs(position.y - at.y) <= SpotRules.SameFloor &&
                    SpotRules.Takes(position.x, position.z, radius * room, at.x, at.z, unit.Corpulence * room))
                { refusal = GriffonRefusal.OtherBody; blocker = other; return false; }
            }
            foreach (var enemy in plan.Enemies)
            {
                if (enemy == null || CombatMath.IsDisabled(enemy)) continue;
                var swarm = CombatMath.SwarmSpaceOf(enemy);
                if (swarm != null && CombatMath.SwarmStrikes(enemy, swarm, unit, at, null, plan.SwarmRecipients))
                { refusal = GriffonRefusal.Swarm; blocker = enemy; return false; }
            }
            return true;
        }

        private static bool ValidateGriffonIssue(UnitEntityData unit, Candidate candidate, out string failure)
        {
            failure = null;
            var plan = candidate.Griffon;
            if (plan == null) return true;
            var ability = candidate.Ability;
            var target = candidate.Target;
            if (candidate.Kind != CandidateKind.Ability || candidate.NeedsMove || candidate.MoveFirst || ability == null || target == null ||
                ability.Caster?.Unit != unit || AbilityProfile.Get(ability)?.GriffonAttack == null ||
                CastOutcome.HeldChargeOf(unit) != null || ArmedRangedSpell(unit) != null ||
                CombatMemory.IsRealTime != plan.RealTime || SlotOf(ability) != candidate.Slot ||
                !unit.IsInCombat || !ability.IsAvailable || !unit.State.CanMove || !target.State.IsConscious ||
                !unit.IsEnemy(target) || !ability.CanTarget(new Kingmaker.Utility.TargetWrapper(target)) ||
                candidate.Slot == ActionSlot.FullRound && !unit.HasFullRoundAction() ||
                candidate.Slot == ActionSlot.Standard && !unit.HasStandardAction()) failure = "native leap ability, target, mode or action state changed";
            else if (unit.Position != plan.From || target.Position != plan.TargetAt ||
                !InRangeNow(unit, target.Position, ability.GetApproachDistance(target), candidate.NeedLoS) ||
                !CombatMath.TryGriffonLanding(unit, target, out var landing) || landing != plan.Landing ||
                !CombatMath.GriffonLandingReaches(unit, target, landing, plan.Reach) || !GriffonLandingClear(unit, target, plan, freshBodies: true, out _, out _))
                failure = "native leap landing changed, blocked, dangerous or outside the queued attack's reach";
            else if (!CombatMath.TryGriffonCharge(ability, out var charge) || charge.Buff != plan.Charge.Buff ||
                charge.Attack != plan.Charge.Attack || charge.Armor != plan.Charge.Armor ||
                plan.Full && !CombatMath.GriffonCanPounce(unit))
                failure = "native charge effect or pounce state changed";
            return failure == null;
        }
    }
}
