// ★ v0.9.0 M4.1: pure rules for Lingering Performance (linked into CompanionAI.Tests).
//
// With the feat, a bardic performance that stops keeps its buff - the aura that gives the song to the allies around the
// performer - for two more rounds (ActivatableAbility.Stop: RemoveAfterDelay(2 rounds)); a performance paid each round
// spends nothing while it is stopped (ActivatableAbilityResourceLogic.OnNewRound runs only while started, and a toggle
// switched off stops at its next new round instead of paying). Switched off right after it starts and on again as the
// two rounds run out, one round of the resource covers three rounds of the song, at the price of the action that starts it
// again every third round.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class LingeringPerformanceRules
    {
        /// <summary>The song is started again once its lingering buff has at most this long left (game seconds).</summary>
        public const float RestartWindowSeconds = 1.5f;
        /// <summary>Rounds one paid round of the song covers when switched off at once: the paid round and the two it lingers.</summary>
        public const int RoundsPerPaidRound = 3;

        /// <summary>
        /// The song is switched off to linger when starting it again is cheap - a free or swift action - or, when it takes
        /// a move action, only when its resource would not last the rest of the fight played without pause
        /// (<paramref name="roundsLeft"/> &lt; <paramref name="expectedRounds"/>). A standard action every third round is
        /// worth more than the rounds it saves: never.
        /// </summary>
        public static bool PulseAllowed(bool cheapRestart, bool moveRestart, float roundsLeft, float expectedRounds)
        {
            if (cheapRestart) return true;
            if (!moveRestart || float.IsNaN(roundsLeft) || float.IsNaN(expectedRounds)) return false;
            return roundsLeft < expectedRounds;
        }

        /// <summary>The lingering song is due to be started again: its buff has at most <see cref="RestartWindowSeconds"/> left.</summary>
        public static bool RestartDue(float lingerSecondsLeft) =>
            !float.IsNaN(lingerSecondsLeft) && lingerSecondsLeft >= 0f && lingerSecondsLeft <= RestartWindowSeconds;

        /// <summary>Rounds of song the resource left pays for, played without pause or lingering.</summary>
        public static float RoundsCovered(int unitsLeft, int costPerRound, bool lingering)
        {
            if (unitsLeft <= 0 || costPerRound <= 0) return 0f;
            float paid = unitsLeft / costPerRound;
            return lingering ? paid * RoundsPerPaidRound : paid;
        }
    }
}
