// Author-approved area exits: native ground projection and selected-path endpoint validation only.
using System;
using System.Collections.Generic;
using Kingmaker.View;
using Pathfinding;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    public static partial class AoeDangerAnalyzer
    {
        internal const float ExitArrivalRadius = 0.15f; // Same native UnitMoveTo stopping radius as the exit command.

        private static bool FiniteExitPoint(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) &&
            !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);

        private static bool TryProjectExit(NNInfo start, Vector3 requested, float maximum, ExitSpace space, out Vector3 point)
        {
            point = default;
            if (!FiniteExitPoint(requested)) return false;
            // No hint: native GetNearestNode's hint shortcut preserves the supplied Y instead of projecting it.
            var end = ObstacleAnalyzer.GetNearestNode(requested, null);
            if (end.node == null || end.node.Area != start.node.Area || !ReferenceEquals(end.node.Graph, start.node.Graph) ||
                !(start.node.Graph is NavmeshBase graph)) return false;
            var projected = end.position;
            var shift = projected - requested; shift.y = 0f;
            if (!FiniteExitPoint(projected) || shift.sqrMagnitude > 4f || !space.IsOutside(projected, ExitArrivalRadius)) return false;
            // Same native linecast as ObstacleAnalyzer.TraceAlongNavmesh, reusing this search's ground start node.
            NavmeshBase.Linecast(graph, start.position, projected, start.node, out var hit, null);
            point = hit.point;
            if (!FiniteExitPoint(point) || Vector3.Distance(point, projected) > 1f ||
                Vector3.Distance(start.position, point) > maximum + 0.05f) return false;
            return space.IsOutside(point, ExitArrivalRadius);
        }

        /// <summary>
        /// ★ v1.0.3 review4: <paramref name="point"/> projected onto the ground the unit can walk to: the nearest node of the
        /// same graph and connected area, at most 1 m aside. No path is searched.
        /// </summary>
        internal static bool OnSameGround(Kingmaker.EntitySystem.Entities.UnitEntityData unit, ref Vector3 point)
        {
            if (unit == null || !FiniteExitPoint(point)) return false;
            var start = ObstacleAnalyzer.GetNearestNode(unit.Position, null);
            var end = ObstacleAnalyzer.GetNearestNode(point, null);
            if (start.node == null || end.node == null || end.node.Area != start.node.Area ||
                !ReferenceEquals(end.node.Graph, start.node.Graph) || !FiniteExitPoint(end.position)) return false;
            var shift = end.position - point; shift.y = 0f;
            if (shift.sqrMagnitude > 1f) return false;
            point = end.position;
            return true;
        }

        internal static Func<IList<Vector3>, string> ExitPathCheck(Kingmaker.EntitySystem.Entities.UnitEntityData unit, AreasInside inside, float maximum)
        {
            return path =>
            {
                // Fresh at both selected preflight and issue. No snapshot survives a decision or an issued command.
                var space = ReadExitSpace(unit, inside);
                if (space == null) return "exit area geometry unavailable";
                if (space.IsOutside(unit.Position, 0f)) return "exit no longer needed; native geometry is clear";
                return ValidateExitPath(path, p => space.IsOutside(p, ExitArrivalRadius), maximum);
            };
        }

        internal static string ValidateExitPath(IList<Vector3> path, Func<Vector3, bool> outside, float maximum)
        {
            if (path == null || path.Count == 0) return "exit path unavailable";
            if (!(maximum > 0f) || float.IsInfinity(maximum)) return "exit movement budget unavailable";
            float distance = 0f;
            for (int i = 0; i < path.Count; i++)
            {
                if (!FiniteExitPoint(path[i])) return "exit path has invalid geometry";
                if (i > 0) distance += Vector3.Distance(path[i - 1], path[i]);
            }
            if (distance > maximum + 0.05f) return "exit path exceeds its priced movement distance";
            return outside(path[path.Count - 1]) ? null : "exit path endpoint remains inside a current harmful area";
        }
    }
}
