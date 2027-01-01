// ★ v1.0.6 (review3 playtest): whom a burst reaches past walls. The game takes the units around a burst's centre within its
// radius AND in a clear line from it (GameHelper.GetTargetsAround with checkLOS, which AbilityTargetsAround.Select and lasting
// areas use: LineOfSightGeometry.HasObstacle). The engine counted the radius alone: Seelah's Channel Positive Energy was worth
// 129 points against skeletons behind a corner, was cast, and reached none of them.
using System;
using System.Collections.Generic;
using Kingmaker.Designers;
using Kingmaker.EntitySystem.Entities;
using Owlcat.Runtime.Visual.RenderPipeline.RendererFeatures.FogOfWar;
using UnityEngine;

namespace CompanionAI_Pathfinder.Tactics
{
    internal static class BurstSight
    {
        private static readonly Dictionary<(Vector3, Vector3), bool> Lines = new Dictionary<(Vector3, Vector3), bool>();
        private static int s_Frame = -1;

        /// <summary>
        /// The burst centred at <paramref name="centre"/> has a clear line to <paramref name="at"/>. The game draws it from the eyes
        /// of a unit the burst is centred on, or from the point it is aimed at; a line clear either way counts. Each line is asked
        /// once a frame; an unread answer counts as clear.
        /// </summary>
        internal static bool Clear(Vector3 centre, Vector3 at)
        {
            if ((centre - at).sqrMagnitude < 0.01f) return true;
            return Line(centre + LineOfSightGeometry.EyeShift, at) || Line(centre, at);
        }

        internal static bool Reaches(Vector3 centre, UnitEntityData unit) => unit == null || Clear(centre, unit.Position);

        private static bool Line(Vector3 from, Vector3 to)
        {
            if (s_Frame != Time.frameCount) { s_Frame = Time.frameCount; Lines.Clear(); }
            var key = (from, to);
            if (Lines.TryGetValue(key, out bool known)) return known;
            bool clear;
            try { clear = GameHelper.CheckLOS(from, to); }
            catch { clear = true; }
            return Lines[key] = clear;
        }
    }
}
