using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>
    /// ★ v0.5.50 review: the rules of a summon cap that dismisses the caster's oldest creatures once a new one stands (pure,
    /// unit-tested; TacticalEngine.SummonCaps reads the game side). The inspected component is Isekai's
    /// ContextActionEnforceShadowExtractionCap (Create High Tier Undead: Death Knight, FixedCap 2; Shadow Extraction, by
    /// level); its own ResolveCap and CountToDismiss are mirrored here.
    /// </summary>
    public static class SummonCapRules
    {
        /// <summary>The cap: the fixed one when set, else 1 below level 10, 2 below level 20, 3 from level 20.</summary>
        public static int ResolveCap(int fixedCap, int characterLevel)
        {
            if (fixedCap > 0) return fixedCap;
            if (characterLevel >= 20) return 3;
            return characterLevel >= 10 ? 2 : 1;
        }

        /// <summary>How many of <paramref name="active"/> creatures are dismissed (oldest first). Run after the spawn, the
        /// new ones are already among them; run before it, room is made for one.</summary>
        public static int CountToDismiss(int active, int cap, bool afterSpawn)
        {
            int dismiss = active - cap + (afterSpawn ? 0 : 1);
            if (dismiss < 0) return 0;
            return Math.Min(dismiss, active);
        }

        /// <summary>
        /// What a dismissed creature takes away, in shares of a new one of the same kind: its hit points left
        /// (<paramref name="hpShare"/>, 0..1) for the rounds it still had (<paramref name="roundsLeft"/>) of the new one's
        /// <paramref name="roundsNew"/>. A fresh creature replacing one at full health with as long to go adds nothing.
        /// </summary>
        public static float DismissedShare(float hpShare, float roundsLeft, float roundsNew)
        {
            if (!(roundsNew > 0f) || float.IsNaN(hpShare) || float.IsNaN(roundsLeft)) return 0f;
            float hp = Math.Max(0f, Math.Min(1f, hpShare));
            float time = Math.Max(0f, Math.Min(1f, roundsLeft / roundsNew));
            return hp * time;
        }
    }
}
