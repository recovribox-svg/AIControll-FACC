// ★ v1.0.7: the arithmetic of the measured cast times (CastClock). No game types (unit-tested).
namespace CompanionAI_Pathfinder.Tactics
{
    public static class CastClockRules
    {
        /// <summary>A cast that went off this much after its native time was held up by something else (a defensive check, a stall).</summary>
        public const float LateSlackSeconds = 1f;

        /// <summary>The share of a new measurement in the remembered time: clips differ a little by weapon and mount.</summary>
        public const float NewShare = 0.5f;

        /// <summary>A measurement that can be the cast's own time.</summary>
        public static bool Plausible(float seconds, float native) =>
            native >= 0f && seconds >= 0f && seconds <= native + LateSlackSeconds;

        public static float Blend(float remembered, float seconds) => remembered + (seconds - remembered) * NewShare;

        /// <summary>The native time in tenths of a second, as part of a key.</summary>
        public static int NativeKey(float native) => native > 0f ? (int)(native * 10f + 0.5f) : 0;
    }
}
