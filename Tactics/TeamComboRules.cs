// ★ v0.9.0 M4.4: pure rules for two party plays that only pay off together (linked into CompanionAI.Tests).
//
// Save setup: a debuff that lowers an enemy's saves is worth more when another party caster has save spells that will
// land more often against it. The debuff reader prices a save point at a flat 2 % of the enemy's worth; with a partner
// whose DC reaches the enemy's save + MinDcMargin, the setup adds the partner's extra fail chance, at most
// MaxSetupShare of the debuff's own share. Nothing without such a partner, so a lone caster gains nothing and no
// decision is ever re-run (the partner is read from its spellbook, not from its next decision).
//
// Ground control overlap: a second ground-control area (Grease, Web, Entangle, a pit) on an enemy already held by
// another of the party's control areas of the same kind (a control condition they share, or both pits) adds little - the
// hold is there already - so the enemy counts GroundOverlapFactor of its worth. Different holds still layer in full: a
// shared save type alone is not the same hold (Web entangles on Reflex, Stinking Cloud nauseates on Fortitude, Grease and
// Web both ask for Reflex but one knocks down, the other sticks).
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class TeamComboRules
    {
        /// <summary>At most this share of the debuff's own share comes from the setup.</summary>
        public const float MaxSetupShare = 0.25f;
        /// <summary>The partner's DC must reach the enemy's save + this before the penalty: its spells can land.</summary>
        public const int MinDcMargin = 4;
        /// <summary>An enemy another of the party's control areas of the same kind already holds counts this much.</summary>
        public const float GroundOverlapFactor = 0.4f;

        /// <summary>
        /// What a save penalty of <paramref name="savePenalty"/> points adds for a partner whose save spells have DC
        /// <paramref name="partnerDc"/> against an enemy with save bonus <paramref name="enemySave"/>: the partner's extra
        /// chance the enemy fails (the game's d20 limits; two saves for a <paramref name="persistent"/> copy), at most
        /// <see cref="MaxSetupShare"/> of the debuff's own <paramref name="debuffShare"/>.
        /// </summary>
        public static float SaveSetupBonus(float debuffShare, float savePenalty, int partnerDc, int enemySave, bool persistent = false)
        {
            if (float.IsNaN(debuffShare) || float.IsNaN(savePenalty) || debuffShare <= 0f || savePenalty < 1f || partnerDc <= 0) return 0f;
            if (partnerDc < enemySave + MinDcMargin) return 0f;
            int points = (int)Math.Floor(savePenalty);
            float before = ValueModel.SaveFailChance(partnerDc, enemySave);
            float after = ValueModel.SaveFailChance(partnerDc, enemySave - points);
            // ★ m4b review (limit): a Persistent copy makes the enemy pass two saves at the DC (ValueModel.PersistentFail).
            if (persistent)
            {
                before = ValueModel.PersistentFail(before);
                after = ValueModel.PersistentFail(after);
            }
            return Math.Min(MaxSetupShare * debuffShare, Math.Max(0f, after - before));
        }

        /// <summary>
        /// Two control areas hold the same way: they share a control condition among <paramref name="holdMask"/> (both
        /// entangle, both nauseate; a descriptor such as mind-affecting is not a hold), or both are pits.
        /// </summary>
        public static bool SameHold(int controlA, int controlB, bool pitA, bool pitB, int holdMask) =>
            (controlA & controlB & holdMask) != 0 || (pitA && pitB);

        /// <summary>The share of an enemy's worth a ground-control area earns on it.</summary>
        public static float GroundOverlap(bool alreadyHeldTheSameWay) => alreadyHeldTheSameWay ? GroundOverlapFactor : 1f;
    }
}
