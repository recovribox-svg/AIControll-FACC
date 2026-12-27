// ★ v1.0.3 review4 (review3 log and players' feedback): the party's own pit holds the last enemies. Nobody can target them
// (UnitCommand.CommandTargetUntargetable), and every companion ended its turns "no reachable enemies" until the pit ran out: Orvath
// put the last enemy of a turn-based fight in a Spiked Pit, and the party waited two rounds. Its caster now ends the pit with the
// game's own Dismiss (AbilityTargetIsAreaEffectFromCaster: only the caster's own areas) once the party is fit; and a pit cast on
// the last enemies is no control (ScoreAbility, PitHoldFactor).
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
        private static int s_PitWaitFight = -1, s_PitWaitRound;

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
        /// The share of a pit's hold on <paramref name="enemy"/> that helps: the chance another enemy stays out of it to be fought
        /// meanwhile. All of it while the party is not fit: then the pause is what it needs.
        /// </summary>
        private static float PitHoldFactor(TacticalContext ctx, Kingmaker.UnitLogic.Abilities.AbilityData ability, AbilityProfile profile,
                                           UnitEntityData enemy, IReadOnlyCollection<UnitEntityData> recipients)
        {
            if (profile?.Pit == null || s_ActiveEnemies == null) return 1f;
            float caught = 1f;
            foreach (var other in s_ActiveEnemies)
            {
                if (other == enemy || ctx.TurnedAllies.Contains(other)) continue;
                bool inside = false;
                foreach (var r in recipients) if (r == other) { inside = true; break; }
                if (!inside || !profile.PitHolds(other)) return 1f;
                caught *= CombatMath.EffectChance(ctx.Unit, other, ability, profile, damage: false);
            }
            float left = PitRules.SomebodyLeft(caught);
            return left >= 1f || !PartyFit(ctx) ? 1f : left;
        }

        /// <summary>No enemy can be targeted and at least one is held in this unit's own pit: Dismiss it, or null.</summary>
        private static Candidate ReleasePit(TacticalContext ctx)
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
            if (s_PitWaitFight != CombatMemory.Fight) { s_PitWaitFight = CombatMemory.Fight; s_PitWaitRound = ctx.Round; }
            if (pits == null) return null;
            bool fit = PartyFit(ctx);
            if (!PitRules.ShouldRelease(trapped, 0, fit, hurts, ctx.Round - s_PitWaitRound))
            {
                ReportOnce($"pit-wait|{CombatMemory.Fight}|{unit.UniqueId}|{fit}",
                    () => $"[Pit] {unit.CharacterName}: the last enemies are in its pit - it stays for now " +
                          $"({(fit ? "it still hurts them" : "the party is badly hurt")})");
                return null;
            }
            foreach (var ability in UserAbilityPolicy.Allowed(ctx.Blocks, unit, AbilityDiscovery.Gather(unit, includePotionHandoffs: false)))
            {
                if (ability == null || !ability.IsAvailable) continue;
                var profile = AbilityProfile.Get(ability);
                if (profile == null || !profile.IsAreaDismiss) continue;
                var slot = SlotOf(ability);
                if (!(slot == ActionSlot.Free || slot == ActionSlot.Swift && ctx.HasSwift || slot == ActionSlot.Move && ctx.HasMove ||
                      slot == ActionSlot.Standard && ctx.HasStandard || slot == ActionSlot.FullRound && ctx.HasFullRound)) continue;
                float range = ability.GetApproachDistance();
                foreach (var point in CollectDismissPoints(unit, ability))
                {
                    AreaEffectEntityData pit = null;
                    foreach (var p in pits) if (AnalysisCovers(p, point)) { pit = p; break; }
                    if (pit == null) continue;
                    bool here = InRangeNow(unit, point, range, true);
                    if (!here && (!ctx.HasMove || ctx.NoMovementLeft)) continue;
                    return new Candidate
                    {
                        Kind = CandidateKind.Ability, Slot = slot, Ability = ability, Point = point, NeedsMove = !here, NeedLoS = true,
                        ApproachRadius = range, Value = MinMainValue + 1f, Key = $"pit-release|{CombatMemory.AbilityKey(ability)}",
                        Label = $"{ability.Name}->own {pit.Blueprint?.name} (the last {trapped} enem{(trapped == 1 ? "y is" : "ies are")} trapped)"
                    };
                }
            }
            ReportOnce($"pit-none|{CombatMemory.Fight}|{unit.UniqueId}",
                () => $"[Pit] {unit.CharacterName}: the last enemies are in its pit and it has no dismissal to end it with now");
            return null;
        }

        private static bool AnalysisCovers(AreaEffectEntityData area, Vector3 point)
        {
            try { return CompanionAI_Pathfinder.Analysis.AoeDangerAnalyzer.DispelCoversPoint(area, point); }
            catch { return false; }
        }
    }
}
