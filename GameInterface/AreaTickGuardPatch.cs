// ★ v1.0.4 choices2 (choices1 playtest): one lasting area that fails no longer stops all the others.
//
// Evidence (decompiled Assembly-CSharp.dll, the playtest's GameLogFull.txt): AreaEffectsController.Tick runs AreaEffectEntityData.Tick
// for every lasting area in one loop (MixedTickProlongationEntityPool.Tick), without a guard. An exception in one of them ends the
// loop, so every area behind it is not updated that frame - nor in the next, when the same area fails again.
// The culprit is the game's own CorrosionBombArea (thrown by Bandit Alchemists): its blueprint has no valid shape ("invalid shape,
// cannot create view", 34 times), so AreaEffectView.Contains fails for every unit. Ending it asks the same question first
// (HandleEnd: UpdateViewAndUnits), so it never ends: 87,890 exceptions in one session, each written to the game's log. In ten of
// the eleven fights Grease, Entangle, Inspire Courage and every aura behind it took nobody in, for the party and for its enemies.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Kingmaker.EntitySystem.Entities;

namespace CompanionAI_Pathfinder.GameInterface
{
    [HarmonyPatch(typeof(AreaEffectEntityData), nameof(AreaEffectEntityData.Tick))]
    public static class AreaTickGuardPatch
    {
        private const int MaxReported = 32;
        private static readonly HashSet<string> Reported = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// An area without a shape can hold nobody and only fails: it is removed at its first update, before it can throw (its
        /// enter, round and exit actions have no unit to run on).
        /// </summary>
        [HarmonyPrefix]
        public static bool Prefix(AreaEffectEntityData __instance)
        {
            if (!Main.Enabled || !WithoutShape(__instance)) return true;
            if (!__instance.DestroyMark)
            {
                __instance.MarkForDestroy();
                string name = __instance.Blueprint.name;
                if (Reported.Count < MaxReported && Reported.Add(name))
                    Main.Log($"[Area] {name} of {__instance.Context?.MaybeCaster?.CharacterName ?? "nobody"} has no shape in the game's data: " +
                             "it can hold nobody and would stop every lasting area behind it - removed");
            }
            return false;
        }

        /// <summary>The game built the area's view but no shape for it (AreaEffectView.InitShape, "invalid shape").</summary>
        internal static bool WithoutShape(AreaEffectEntityData area)
        {
            try
            {
                var blueprint = area?.Blueprint;
                if (blueprint == null || CompanionAI_Pathfinder.Tactics.AreaEntry.CanHoldUnits(blueprint)) return false;
                var view = area.View;
                return view != null && view.Shape == null;
            }
            catch { return false; }
        }

        /// <summary>
        /// Any other failing area keeps what it did before the failure, as without this patch; the areas behind it are updated. An area past
        /// its time that cannot even end (AreaEffectEntityData.HandleEnd marks it for removal last) is removed. The error is logged
        /// once a session per area and error, with where it came from.
        /// </summary>
        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, AreaEffectEntityData __instance)
        {
            if (__exception == null || !Main.Enabled) return __exception;
            bool removed = false;
            try
            {
                if (__instance != null && __instance.IsEnded)
                {
                    __instance.MarkForDestroy();
                    removed = true;
                }
                var cause = __exception.GetBaseException();
                string name = __instance?.Blueprint?.name ?? "an area";
                if (Reported.Count < MaxReported && Reported.Add($"{name}|{cause.GetType().Name}|{cause.Message}"))
                    Main.Log($"[Area] {name} of {__instance?.Context?.MaybeCaster?.CharacterName ?? "nobody"} fails in the game's update" +
                             $"{(removed ? " after its end: removed" : "")}; the other lasting areas go on. {cause.GetType().Name}: {cause.Message} {TopFrames(cause.StackTrace)}");
            }
            catch { }
            return null;
        }

        /// <summary>The first lines of a stack trace on one line: enough to name the component or the mod.</summary>
        public static string TopFrames(string trace, int frames = 6)
        {
            if (string.IsNullOrEmpty(trace)) return "(no stack trace)";
            var lines = trace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var kept = new List<string>(frames);
            for (int i = 0; i < lines.Length && kept.Count < frames; i++) kept.Add(lines[i].Trim());
            return string.Join(" < ", kept);
        }
    }
}
