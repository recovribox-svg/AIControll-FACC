// ★ M4 follow-up (author request): pure rules for a soul bond (Kalavakus' Enslave Soul; linked into CompanionAI.Tests).
//
// The ability makes its target save. On a failed save the target is bound for good (one bond per caster: UniqueBuff): its
// weapon attacks on the caster take a penalty (AttackBonusAgainstFactOwner, the caster's own fact) and so do its saves
// against the caster's effects (SavingThrowBonusAgainstFact); when the bond ends - the bound creature dies, or the caster
// binds another - the caster heals (the caster buff's Deactivated ContextActionHealTarget) and is cleansed. On a passed
// save the target is staggered for a round and cannot be bound by that caster for a day.
//
// ★ m4b review (played): the penalty is against every creature with the caster's fact (both summoned Kalavakus), so the
// guard counts each of them by the share of the bound enemy's attacks it draws; binding another enemy ends the caster's
// current bond (its guard is lost); a bond another caster already holds is not replaced (Stacking Ignore).
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class SoulBondRules
    {
        /// <summary>The share of the release (heal and cleanse) counted for a bond that ends later in the fight (the bound enemy dies).</summary>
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
        /// penalty adds to the caster's own save effects, what the release gives now (another bond of the caster ends: its
        /// heal and cleanse, <paramref name="releaseNow"/>) and a share of the release later (<paramref name="releaseLater"/>),
        /// less what the caster's current bond on another enemy still gives (<paramref name="lostBond"/>: one bond per caster,
        /// so it ends); on a passed save (<paramref name="passChance"/>) the stagger. ★ m4b review: the re-bind loss and the
        /// release cleanse.
        /// </summary>
        public static float Value(float failChance, float passChance, float guardPerRound, float rounds, float saveSetup,
                                  float releaseNow, float releaseLater, float passControl, float lostBond = 0f)
        {
            float Safe(float v) => float.IsNaN(v) || v < 0f ? 0f : v;
            float fail = Math.Min(1f, Safe(failChance)), pass = Math.Min(1f, Safe(passChance));
            return fail * (Safe(guardPerRound) * Safe(rounds) + Safe(saveSetup) + Safe(releaseNow) + LaterReleaseShare * Safe(releaseLater) -
                           Safe(lostBond)) +
                   pass * Safe(passControl);
        }

        /// <summary>
        /// ★ m4b review: what a bond still gives the caster - its guard for the rounds left and
        /// the save setup - the worth a new bond takes away when it ends this one.
        /// </summary>
        public static float HoldWorth(float guardPerRound, float rounds, float saveSetup)
        {
            float Safe(float v) => float.IsNaN(v) || v < 0f ? 0f : v;
            return Safe(guardPerRound) * Safe(rounds) + Safe(saveSetup);
        }

        /// <summary>
        /// ★ m4b review: a second bond from another caster on an enemy that already bears one takes hold only when the bond
        /// buff stacks or replaces (BuffCollection.PrepareFactForAttach: Ignore, Prolong, Summ, Rank and Poison return the buff
        /// already there; Kalavakus_Buff_EnslaveSoul is Ignore), and the penalties are against the fact both casters bear:
        /// nothing to gain.
        /// </summary>
        public static bool AlreadyBound(bool boundByThisCaster, bool boundByAnother, bool newBondTakesHold) =>
            boundByThisCaster || boundByAnother && !newBondTakesHold;
    }
}
