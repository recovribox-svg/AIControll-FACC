// ★ v1.0.3 review4 (feedback brief 2, item 5): what a shove is worth when it moves the enemy into a harmful area, or out of one.
//
// The game's shoves (RuleCombatManeuver.OnTrigger, UnitPartForceMove): Bull Rush moves the target straight away from the
// initiator, 5 feet and 5 more for each point the roll beats the CMD by; Awesome Blow 10 feet; Pull straight to the initiator. The
// target slides along the navmesh and stops at a wall, and an area works on it as if it had walked in. Every maneuver of the
// engine asks ManeuverStrength, so Hydraulic Push, Battering Blast, Pushing Infusion and Piledriver are covered with Bull Rush.
//
// Only areas that already lie on the ground count, at the danger the engine reads for that enemy (AoeDangerAnalyzer.AreaDangerOn),
// for one round: it walks out on its own turn. A shove out of an area the party holds it in costs the same.
using System;
using Kingmaker;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.RuleSystem.Rules;
using Kingmaker.View;
using UnityEngine;
using CompanionAI_Pathfinder.Analysis;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class TacticalEngine
    {
        /// <summary>The share of <paramref name="enemy"/>'s worth per round a successful shove adds (negative: takes off).</summary>
        private static float PushShare(UnitEntityData initiator, UnitEntityData enemy, CombatManeuver type)
        {
            var areas = Game.Instance?.State?.AreaEffects;
            if (areas == null || initiator == null || enemy?.View == null) return 0f;
            Vector3 from = enemy.Position, toward = from - initiator.Position;
            toward.y = 0f;
            float gap = toward.magnitude;
            if (gap < 0.01f) return 0f;
            toward /= gap;
            float sure, reach;
            if (type == CombatManeuver.AwesomeBlow) sure = reach = 3.05f;
            else if (type == CombatManeuver.BullRush) { sure = 1.52f; reach = 3.05f; }   // 5 feet, and one more for each point over
            else if (type == CombatManeuver.Pull) { toward = -toward; sure = reach = gap - initiator.Corpulence - enemy.Corpulence; }
            else return 0f;
            if (sure < 0.3f) return 0f;

            float share = 0f;
            Vector3? near = null, far = null;
            int scanned = 0;
            foreach (var area in areas)
            {
                if (++scanned > AreaQuoteRules.MaxAreas) break;
                // Nowhere near: no ground trace, no danger reading.
                if (area?.Blueprint == null || area.Blueprint.Shape == Kingmaker.UnitLogic.Abilities.Blueprints.AreaEffectShape.AllArea ||
                    area.View?.Shape == null || area.View.OnUnit) continue;
                bool inside = AoeDangerAnalyzer.CoversPoint(area, from, enemy.Corpulence);
                if (!inside && !AoeDangerAnalyzer.CoversPoint(area, from + toward * (reach * 0.5f), enemy.Corpulence + reach * 0.5f)) continue;
                if (near == null)
                {
                    near = ObstacleAnalyzer.TraceAlongNavmesh(from, from + toward * sure);
                    far = reach > sure ? ObstacleAnalyzer.TraceAlongNavmesh(from, from + toward * reach) : near;
                }
                bool nearIn = AoeDangerAnalyzer.CoversPoint(area, near.Value, enemy.Corpulence);
                bool farIn = far == near ? nearIn : AoeDangerAnalyzer.CoversPoint(area, far.Value, enemy.Corpulence);
                float change = PushRules.Change(inside, nearIn, farIn);
                if (change != 0f) share += change * AoeDangerAnalyzer.AreaDangerOn(enemy, area);
            }
            return PushRules.Bound(share);
        }
    }
}
