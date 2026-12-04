// ★ v0.5.0 audit (MOD-02): pure rules for CodexLib manual-toggle sentinel locks and Int64 group-weight summation.
// Linked into CompanionAI.Tests so toggle lock and overflow safety are unit-tested without game assemblies.
namespace CompanionAI_Pathfinder.Tactics
{
    public static class ToggleLockRules
    {
        /// <summary>CodexLib sentinel WeightInGroup values blocking manual activation/deactivation.</summary>
        public const int NoManualOn = 788704819;
        public const int NoManualOff = 788704820;
        public const int NoManualAny = 788704821;

        public static bool CanSwitchOn(int weightInGroup) =>
            weightInGroup != NoManualOn && weightInGroup != NoManualAny;

        public static bool CanSwitchOff(int weightInGroup) =>
            weightInGroup != NoManualOff && weightInGroup != NoManualAny;

        public static bool CanSwitch(int weightInGroup, bool turnOn) =>
            turnOn ? CanSwitchOn(weightInGroup) : CanSwitchOff(weightInGroup);

        /// <summary>
        /// Checks whether enabling a toggle of <paramref name="candidateWeight"/> fits within <paramref name="groupSize"/>
        /// alongside already-active toggles totaling <paramref name="activeWeightSum"/>, using Int64 addition so multiple
        /// large CodexLib sentinel weights (~7.88e8) cannot overflow Int32 negative and falsely pass.
        /// </summary>
        public static bool FitsGroupWeight(long activeWeightSum, int candidateWeight, int groupSize)
        {
            if (!CanSwitchOn(candidateWeight)) return false;
            return activeWeightSum + (long)candidateWeight <= (long)groupSize;
        }

        /// <summary>
        /// ★ v0.5.80 review: effective movement range when Mobility is toggled on (<c>toggle.IsOn</c>) yet not yet
        /// activated on the descriptor (<c>!toggle.IsStarted</c>), e.g. via a pending WithUnitCommand switch: the game
        /// applies <paramref name="mobilitySpeedFactor"/> as soon as the toggle starts, so budget checks must use the
        /// same factor beforehand.
        /// </summary>
        public static float EffectiveMoveRange(float rawMoveRange, bool mobilityArmedNotStarted, float mobilitySpeedFactor)
        {
            if (!(rawMoveRange > 0f) || float.IsNaN(rawMoveRange) || float.IsInfinity(rawMoveRange)) return 0f;
            if (!mobilityArmedNotStarted) return rawMoveRange;
            if (float.IsNaN(mobilitySpeedFactor) || float.IsInfinity(mobilitySpeedFactor)) return rawMoveRange;
            float scale = mobilitySpeedFactor > 0f && mobilitySpeedFactor < 1f ? mobilitySpeedFactor : 1f;
            return rawMoveRange * scale;
        }
    }
}
