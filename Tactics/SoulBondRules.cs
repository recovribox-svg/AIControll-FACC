// ★ M4 follow-up (author request): pure rules for a soul bond (Kalavakus' Enslave Soul; linked into CompanionAI.Tests).
//
// The ability makes its target save. On a failed save the target is bound for good (one bond per caster: UniqueBuff): its
// weapon attacks on the caster take a penalty (AttackBonusAgainstFactOwner, the caster's own fact) and so do its saves
// against the caster's effects (SavingThrowBonusAgainstFact); when the bond ends - the bound creature dies, or the caster
// binds another - the caster heals (the caster buff's Deactivated ContextActionHealTarget) and is cleansed. On a passed
// save the target is staggered for a round and cannot be bound by that caster for a day.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class SoulBondRules
    {
        /// <summary>The share of the release heal counted for a bond that ends later in the fight (the bound enemy dies).</summary>
        public const float LaterReleaseShare = 0.5f;

        /// <summary>
        /// The share of an attacker's hits a penalty of <paramref name="penalty"/> (negative) removes, for an attack that hits
        /// with <paramref name="hitChance"/>: each point is a d20 face, a natural 20 always hits.
        /// </summary>
        public static float PreventedShare(float hitChance, int penalty)
        {
            if (float.IsNaN(hitChance) || hitChance <= 0f || penalty >= 0) return 0f;
            float after = Math.Max(0.05f, hitChance + 0.05f * penalty);
            return after >= hitChance ? 0f : (hitChance - after) / hitChance;
        }

        /// <summary>
        /// What the bound enemy's attacks on the caster lose per round: its expected damage on the caster, the share of it the
        /// penalty prevents, and the share of its attacks the caster draws (all of them when they are engaged).
        /// </summary>
        public static float GuardPerRound(float expectedDamageOnCaster, float hitChance, int penalty, float aimedShare)
        {
            if (float.IsNaN(expectedDamageOnCaster) || expectedDamageOnCaster <= 0f || float.IsNaN(aimedShare) || aimedShare <= 0f) return 0f;
            return expectedDamageOnCaster * PreventedShare(hitChance, penalty) * Math.Min(1f, aimedShare);
        }

        /// <summary>
        /// The whole: on a failed save (<paramref name="failChance"/>) the guard for <paramref name="rounds"/>, what the save
        /// penalty adds to the caster's own save effects, the release heal now (another bond ends) and later; on a passed save
        /// (<paramref name="passChance"/>) the stagger.
        /// </summary>
        public static float Value(float failChance, float passChance, float guardPerRound, float rounds, float saveSetup,
                                  float healNow, float healLater, float passControl)
        {
            float Safe(float v) => float.IsNaN(v) || v < 0f ? 0f : v;
            float fail = Math.Min(1f, Safe(failChance)), pass = Math.Min(1f, Safe(passChance));
            return fail * (Safe(guardPerRound) * Safe(rounds) + Safe(saveSetup) + Safe(healNow) + LaterReleaseShare * Safe(healLater)) +
                   pass * Safe(passControl);
        }
    }
}
