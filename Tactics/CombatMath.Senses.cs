using System.Collections.Generic;
using HarmonyLib;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.UnitLogic.FactLogic;
using Kingmaker.UnitLogic.Parts;
using Kingmaker.Utility;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class CombatMath
    {
        private static readonly AccessTools.FieldRef<UnitPartConcealment, List<(Feet Range, UnitConditionExceptions Exceptions)>> Blindsights = BlindsightField();

        private static AccessTools.FieldRef<UnitPartConcealment, List<(Feet Range, UnitConditionExceptions Exceptions)>> BlindsightField()
        {
            try { return AccessTools.FieldRefAccess<UnitPartConcealment, List<(Feet, UnitConditionExceptions)>>("m_BlindsightRanges"); }
            catch { return null; }
        }

        /// <summary>
        /// ★ v1.0.6 (audit 15): <paramref name="enemy"/> perceives <paramref name="unit"/> without seeing it once it is
        /// <paramref name="gap"/> metres from it, body to body (blindsight, echolocation: UnitPartConcealment.Calculate). The game's
        /// answer is for where the unit stands: an invisible one far away read as free to walk past a dragon.
        /// </summary>
        internal static bool SensesWithin(UnitEntityData enemy, UnitEntityData unit, float gap)
        {
            var part = enemy?.Get<UnitPartConcealment>();
            var ranges = part == null || Blindsights == null ? null : Blindsights(part);
            if (ranges == null) return false;
            for (int i = 0; i < ranges.Count; i++)
                if (ranges[i].Range.Meters >= gap && (ranges[i].Exceptions == null || !ranges[i].Exceptions.IsExceptional(unit))) return true;
            return false;
        }
    }
}
