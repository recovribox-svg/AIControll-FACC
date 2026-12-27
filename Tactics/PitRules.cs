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

        /// <summary>End the party's own pit now: every enemy left is in it, the party is fit, and it has done its harm.</summary>
        public static bool ShouldRelease(int trapped, int targetable, bool partyFit, bool hurtsEachRound, int roundsWaited) =>
            trapped > 0 && targetable == 0 && partyFit && (!hurtsEachRound || roundsWaited >= HurtingRounds);
    }
}
