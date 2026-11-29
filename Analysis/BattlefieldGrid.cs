// ★ v0.2.30 / v0.3.16 / v0.5.0 audit (LEG-01 Stage 3): unfiltered navigation-grid cell lookup used by
// TacticalEngine.Spots and CommandDispatcher. Legacy walkability/occupation instance methods removed.
using Pathfinding;
using UnityEngine;

namespace CompanionAI_Pathfinder.Analysis
{
    /// <summary>
    /// Navigation grid cell lookup via the game's active AstarPath graph.
    /// </summary>
    public class BattlefieldGrid
    {
        /// <summary>
        /// ★ v0.3.16: the navigation grid cell containing <paramref name="worldPos"/>, unfiltered - as the game's own AI
        /// reads it (AiAction.ScorePath: gridGraph.GetNearest(position).node). AstarPath.GetNearest with any
        /// NNConstraint swaps in the nearest node that suits the constraint (walkable, not ally-blocked), which hides
        /// exactly what the caller wants to know.
        /// </summary>
        public static GraphNode CellAt(Vector3 worldPos)
        {
            var astar = AstarPath.active;
            if (astar == null) return null;
            var grid = astar.data?.gridGraph;
            if (grid != null) return ((NavGraph)grid).GetNearest(worldPos).node;
            return astar.GetNearest(worldPos, new NNConstraint
            {
                constrainWalkability = false, constrainArea = false, constrainTags = false,
                constrainDistance = false, constrainAllyBlocked = false
            }).node;
        }
    }
}
