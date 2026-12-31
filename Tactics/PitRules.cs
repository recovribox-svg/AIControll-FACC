// ★ v1.0.3 review4: pure rules for enemies held in a pit (Create Pit, Spiked Pit, Acid Pit, Hungry Pit). A creature in one cannot be
// targeted by anybody (UnitPartInPit.CaptureUnit: untargetable, cannot move or act), so a pit that takes the party's last enemy only
// postpones the fight.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class PitRules
    {
        /// <summary>The party's hit points together, as a share of its full ones, from which it can take the fight up again.</summary>
        public const float FitShare = 0.5f;
        /// <summary>A member below this share is not fit to fight, whatever the others have.</summary>
        public const float WeakestShare = 0.25f;
        /// <summary>Rounds a pit that hurts its captives each round is left to do so with nobody else to fight.</summary>
        public const int HurtingRounds = 2;

        /// <summary>
        /// The chance somebody is still there to fight when the pit takes an enemy: 1 less the chance every other active enemy
        /// falls in too. <paramref name="othersAllCaught"/> is that chance's product (1 with no other enemy).
        /// </summary>
        public static float SomebodyLeft(float othersAllCaught) =>
            float.IsNaN(othersAllCaught) ? 1f : Math.Max(0f, Math.Min(1f, 1f - othersAllCaught));

        public static bool PartyFit(float hitPointShare, float weakestShare, int downed) =>
            downed <= 0 && hitPointShare >= FitShare && weakestShare >= WeakestShare;

        /// <summary>Rounds a hurt party is given to heal while its last enemies sit in a pit. ★ review5: without an end, a party that
        /// could not heal waited until the pit ran out.</summary>
        public const int RecoveryRounds = 3;
        /// <summary>During that pause a party member below this share is worth healing.</summary>
        public const float PauseHealBelow = 0.8f;

        /// <summary>The round a wait counts from: the first one, or this one when the last look (<paramref name="seen"/>) is more
        /// than a round old - meanwhile there was somebody to fight.</summary>
        public static int WaitStart(int start, int seen, int round) => round - seen > 1 || round < start ? round : start;

        /// <summary>End the party's own pit now: every enemy left is in it, and it has done its harm (a fit party) or its pause was
        /// long enough (a hurt one).</summary>
        public static bool ShouldRelease(int trapped, int targetable, bool partyFit, bool hurtsEachRound, int roundsWaited) =>
            trapped > 0 && targetable == 0 &&
            (partyFit ? !hurtsEachRound || roundsWaited >= HurtingRounds : roundsWaited >= RecoveryRounds);

        /// <summary>Points of a pit tried for its dismissal: its centre, then eight at 60 % and eight at 90 % of its radius.</summary>
        public const int DismissProbes = 17;

        public static void DismissProbe(int index, float radius, out float x, out float z)
        {
            if (index <= 0) { x = z = 0f; return; }
            double angle = (index - 1) % 8 * Math.PI / 4d;
            double at = radius * (index <= 8 ? 0.6d : 0.9d);
            x = (float)(Math.Cos(angle) * at);
            z = (float)(Math.Sin(angle) * at);
        }
    }
}
