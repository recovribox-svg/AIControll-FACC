// ★ v1.0.3 review4 (review3 log and players' feedback): the party's own pit holds the last enemies. Nobody can target them
// (UnitCommand.CommandTargetUntargetable), and every companion ended its turns "no reachable enemies" until the pit ran out: Orvath
// put the last enemy of a turn-based fight in a Spiked Pit, and the party waited two rounds. Its caster now ends the pit with the
// game's own Dismiss (AbilityTargetIsAreaEffectFromCaster: only the caster's own areas) once the party is fit; and a pit cast on
// the last enemies is worth little (ScoreAbility, ReadPitTake).
using System;
using System.Collections.Generic;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The round this fight's party first had only trapped enemies left, by fight.</summary>
        private static int s_PitWaitFight = -1, s_PitWaitRound, s_PitWaitSeen;

        /// <summary>The party's hit points and its weakest member, summons apart (they end by themselves).</summary>
        private static bool PartyFit(TacticalContext ctx)
        {
            float hp = 0f, max = 0f, weakest = 1f;
            int downed = 0;
            foreach (var ally in ctx.Allies)
            {
                if (ally == null || IsSummon(ally)) continue;
                float full = Math.Max(1, ally.MaxHP);
                if (ally.HPLeft <= 0 || ally.Descriptor?.State?.IsConscious != true) { downed++; continue; }
                hp += ally.HPLeft;
                max += full;
                weakest = Math.Min(weakest, ally.HPLeft / full);
            }
            return max > 0f && PitRules.PartyFit(hp / max, weakest, downed);
        }

        /// <summary>
        /// ★ v1.0.3 review5: what a pit cast takes, read once for a scoring: the active enemies it leaves out, and for each it may
        /// take the chance it falls in.
        /// </summary>
        private sealed class PitTake
        {
            internal readonly Dictionary<UnitEntityData, float> Chances = new Dictionary<UnitEntityData, float>();
            internal bool SomeoneLeftOut;

            /// <summary>The share of the pit's worth on <paramref name="enemy"/> that helps: the chance another enemy stays out of
            /// it to be fought meanwhile.</summary>
            internal float Share(UnitEntityData enemy)
            {
                if (SomeoneLeftOut) return 1f;
                float caught = 1f;
                foreach (var pair in Chances) if (pair.Key != enemy) caught *= pair.Value;
                return PitRules.SomebodyLeft(caught);
            }
        }

        /// <summary>
        /// The pit's take, or null when its worth counts in full: not a pit, or the party is not fit and the pause is what it needs.
        /// ★ v1.0.3 review5: its fall damage counts by the same share as its hold. Nobody can fight a creature in a pit, so one
        /// that takes the last enemies costs the party its turns and the caster a second cast to end it (Orvath put all five
        /// enemies of a fight in a Spiked Pit, dismissed it in the same turn and cast the next one a round later).
        /// </summary>
        private static PitTake ReadPitTake(TacticalContext ctx, Kingmaker.UnitLogic.Abilities.AbilityData ability, AbilityProfile profile,
                                           List<UnitEntityData> recipients)
        {
            if (profile?.Pit == null || s_ActiveEnemies == null || !PartyFit(ctx)) return null;
            var take = new PitTake();
            foreach (var other in s_ActiveEnemies)
            {
                if (ctx.TurnedAllies.Contains(other)) continue;
                if (!recipients.Contains(other) || !profile.PitHolds(other)) { take.SomeoneLeftOut = true; return take; }
                take.Chances[other] = CombatMath.EffectChance(ctx.Unit, other, ability, profile, damage: false);
            }
            return take;
        }

        /// <summary>No enemy can be targeted and at least one is held in this unit's own pit: Dismiss it, or null.</summary>
        private static Candidate ReleasePit(TacticalContext ctx, TurnMemory memory)
        {
            var unit = ctx.Unit;
            if (!(ctx.Global?.DismissPartyHazardsInCombat ?? false)) return null;
            var units = Kingmaker.Game.Instance?.State?.Units;
            if (units == null) return null;
            List<AreaEffectEntityData> pits = null;
            int trapped = 0;
            bool hurts = false;
            foreach (var other in units)
            {
                if (other == null || !other.IsInCombat || !unit.IsEnemy(other) || other.Descriptor?.State?.IsDead != false) continue;
                var held = other.Get<UnitPartInPit>();
                if (held == null || !held.IsCaptured || held.AreaEffect == null) continue;
                trapped++;
                if (AreaExecutionContext(held.AreaEffect)?.MaybeCaster != unit) continue;
                if (held.Settings?.EveryRoundAction?.HasActions ?? false) hurts = true;
                if (pits == null) pits = new List<AreaEffectEntityData>(2);
                if (!pits.Contains(held.AreaEffect)) pits.Add(held.AreaEffect);
            }
            if (trapped == 0) return null;
            // ★ v1.0.6 (audit 14): a wait that was over (somebody to fight for a round) starts again with the next pit.
            if (s_PitWaitFight != CombatMemory.Fight) { s_PitWaitFight = CombatMemory.Fight; s_PitWaitRound = ctx.Round; }
            else s_PitWaitRound = PitRules.WaitStart(s_PitWaitRound, s_PitWaitSeen, ctx.Round);
            s_PitWaitSeen = ctx.Round;
            if (pits == null) return null;
            bool fit = PartyFit(ctx);
            int waited = ctx.Round - s_PitWaitRound;
            if (!PitRules.ShouldRelease(trapped, 0, fit, hurts, waited))
            {
                ReportOnce($"pit-wait|{CombatMemory.Fight}|{unit.UniqueId}|{fit}",
                    () => $"[Pit] {unit.CharacterName}: the last enemies are in its pit - it stays for now " +
                          $"({(fit ? "it still hurts them" : "the party is badly hurt")})");
                return null;
            }
            string miss = "it has no ability to dismiss its areas";
            foreach (var ability in UserAbilityPolicy.Allowed(ctx.Blocks, unit, AbilityDiscovery.Gather(unit, includePotionHandoffs: false)))
            {
                if (ability == null) continue;
                var profile = AbilityProfile.Get(ability);
                if (profile == null || !profile.IsAreaDismiss) continue;
                if (!ability.IsAvailable) { miss = $"{ability.Name} is not available"; continue; }
                var slot = SlotOf(ability);
                if (!(slot == ActionSlot.Free || slot == ActionSlot.Swift && ctx.HasSwift || slot == ActionSlot.Move && ctx.HasMove ||
                      slot == ActionSlot.Standard && ctx.HasStandard || slot == ActionSlot.FullRound && ctx.HasFullRound))
                { miss = $"no {slot} action left for {ability.Name}"; continue; }
                float range = ability.GetApproachDistance();
                foreach (var pit in pits)
                {
                    if (!DismissPointFor(unit, ability, pit, out var point, out var ends)) { miss = $"{ability.Name} cannot be aimed at {pit.Blueprint?.name}"; continue; }
                    bool here = InRangeNow(unit, point, range, true);
                    if (!here && (!ctx.HasMove || ctx.NoMovementLeft)) { miss = $"{pit.Blueprint?.name} is out of reach and it cannot walk"; continue; }
                    string key = $"pit-release|{CombatMemory.AbilityKey(ability)}|{ends.UniqueId}";
                    if (memory.Failed.Contains(key)) { miss = $"{ability.Name} was refused this turn"; continue; }
                    string trappedNote = $"the last {trapped} enem{(trapped == 1 ? "y is" : "ies are")} trapped";
                    return new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Point = point, NeedsMove = !here, NeedLoS = true,
                        ApproachRadius = range, Value = MinMainValue + 1f, Key = key,
                        Label = ends == pit
                            ? $"{ability.Name}->own {pit.Blueprint?.name} ({trappedNote})"
                            : $"{ability.Name}->own {ends.Blueprint?.name} (it lies over {pit.Blueprint?.name}; {trappedNote})"
                    };
                }
            }
            // ★ v1.0.3 review5: with its reason, again when the reason changes (review4 said it once and stayed silent for seven rounds).
            ReportOnce($"pit-none|{CombatMemory.Fight}|{unit.UniqueId}|{miss}",
                () => $"[Pit] {unit.CharacterName}: the last enemies are in its pit and it stays: {miss}");
            return null;
        }

        /// <summary>
        /// ★ v1.0.3 review5: where to aim <paramref name="ability"/> to end <paramref name="pit"/>, and the area that ends. The
        /// game's Dismiss takes the caster's OLDEST area at the point (AbilityTargetIsAreaEffectFromCaster.GetSuitableAreaEffect).
        /// Orvath's Spiked Pit lay wholly inside his older Entangle: no point of it was the pit's own, so review4 found nothing to
        /// aim at and the party ended its turns for seven rounds. Then the area over it goes first and the pit is next: each cast
        /// removes one area, so it ends.
        /// </summary>
        private static bool DismissPointFor(UnitEntityData unit, Kingmaker.UnitLogic.Abilities.AbilityData ability, AreaEffectEntityData pit,
                                            out Vector3 point, out AreaEffectEntityData ends)
        {
            point = pit.Position;
            ends = null;
            var found = new List<AreaEffectEntityData>(2);
            float radius = pit.Blueprint?.Size.Meters ?? 0f;
            for (int i = 0; i < PitRules.DismissProbes; i++)
            {
                PitRules.DismissProbe(i, radius, out float x, out float z);
                var at = new Vector3(pit.Position.x + x, pit.Position.y, pit.Position.z + z);
                if (!AnalysisCovers(pit, at) || !TryResolveDismissedAreas(unit, at, found)) continue;
                bool own = found.Contains(pit);
                if (!own && ends != null) continue;
                bool aimed;
                try { aimed = ability.CanTarget(new TargetWrapper(at)); } catch { aimed = false; }
                if (!aimed) continue;
                point = at;
                ends = own ? pit : found[0];
                if (own) return true;
            }
            return ends != null;
        }

        /// <summary>
        /// ★ v1.0.3 review5: the last enemies are in a pit and it stays for now: the turn goes to healing the party. Without an
        /// enemy to target the decision ended before its heals were weighed, so the pause a hurt party was given did it no good.
        /// </summary>
        private static Candidate HealDuringPause(TacticalContext ctx, TurnMemory memory)
        {
            if (!AnyTrappedEnemy(ctx.Unit)) return null;
            bool hurt = false;
            foreach (var ally in ctx.Allies)
                if (ally != null && !IsSummon(ally) && ally.HPLeft < ally.MaxHP * PitRules.PauseHealBelow) { hurt = true; break; }
            if (!hurt && ctx.DownedAllies.Count == 0) return null;
            var candidates = new List<Candidate>();
            AddAbilityCandidates(ctx, candidates, captureControlAims: false, memory: memory);
            Candidate best = null;
            foreach (var c in candidates)
            {
                if (c.Kind != CandidateKind.Ability || c.Ability == null || c.Target == null || ctx.Unit.IsEnemy(c.Target)) continue;
                var profile = AbilityProfile.Get(c.Ability);
                if (profile == null || profile.Heals.Count == 0 || profile.DealsDamage && !HealsRecipient(c.Ability, profile, c.Target)) continue;
                if (c.Value < MinMainValue || !PureMageAllows(ctx, c) || !Affordable(ctx, c) || memory.Failed.Contains(c.Key) || PolicyBlocks(ctx, c)) continue;
                if (best == null || c.Value > best.Value) best = c;
            }
            return best;
        }

        private static bool AnyTrappedEnemy(UnitEntityData unit)
        {
            var units = Kingmaker.Game.Instance?.State?.Units;
            if (units == null) return false;
            foreach (var other in units)
                if (other != null && other.IsInCombat && unit.IsEnemy(other) && other.Descriptor?.State?.IsDead == false &&
                    (other.Get<UnitPartInPit>()?.IsCaptured ?? false)) return true;
            return false;
        }

        private static bool AnalysisCovers(AreaEffectEntityData area, Vector3 point)
        {
            try { return CompanionAI_Pathfinder.Analysis.AoeDangerAnalyzer.DispelCoversPoint(area, point); }
            catch { return false; }
        }
    }
}
