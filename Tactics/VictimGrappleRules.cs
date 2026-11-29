// ★ v0.5.0 roadmap Batch 7A: pure rules for victim grapple concentration checks (ShifterGrabTargetBuff ->
// RuleCastSpell -> RuleCheckConcentration DC = 10 + initiator CMB + spell level), rescuing swallowed/grappled
// allies on enemy death (UnitPartSwallowWhole.SpitOut / UnitGrappleController), and Bull Rush grapple breaks.
// Linked into CompanionAI.Tests so all math is unit-tested without game assemblies.
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static class VictimGrappleRules
    {
        /// <summary>
        /// Native ShifterGrabTargetBuff.OnEventAboutToTrigger(RuleCastSpell) concentration DC:
        /// 10 + RuleCalculateCMB(initiator, owner, Grapple).Result + ParamsOf(spell).SpellLevel.
        /// </summary>
        public static int GrappleConcentrationDc(int initiatorCmb, int spellLevel) =>
            10 + initiatorCmb + Math.Max(0, spellLevel);

        /// <summary>
        /// Exact success probability for RuleCheckConcentration (d20 + Concentration >= DC; no nat-1/nat-20 auto result).
        /// </summary>
        public static float GrappleConcentrationChance(int casterConcentration, int initiatorCmb, int spellLevel)
        {
            int dc = GrappleConcentrationDc(initiatorCmb, spellLevel);
            int need = dc - casterConcentration; // d20 roll needed (1..20)
            float raw = (21f - need) / 20f;
            return raw <= 0f ? 0f : raw >= 1f ? 1f : raw;
        }

        /// <summary>
        /// Fraction of a held or swallowed ally's per-round worth earned by immediately freeing them.
        /// Swallowed: total lockout (CantAct + CantMove + IsUntargetable) + ongoing swallow damage, freed only on death.
        /// Pinned: CantUseStandardActions + CantMove + -4 AC + flat-footed.
        /// Grappled: CantMove + flat-footed + concentration checks on casts.
        /// Summons carry ValueModel.SummonFactor (0.5x).
        /// </summary>
        public static float RescueWeight(bool swallowed, bool pinned, bool isSummon)
        {
            float baseWeight = swallowed ? 1.0f : pinned ? 0.75f : 0.40f;
            return isSummon ? baseWeight * ValueModel.SummonFactor : baseWeight;
        }

        /// <summary>
        /// Target-worth bonus on an enemy holding or swallowing a conscious party ally, on the same ValueModel.PerRound scale.
        /// </summary>
        public static float HeldAllyRescueBonus(float allyPerRoundWorth, bool swallowed, bool pinned, bool isSummon)
        {
            if (!(allyPerRoundWorth > 0f) || float.IsNaN(allyPerRoundWorth) || float.IsInfinity(allyPerRoundWorth))
                return 0f;
            return allyPerRoundWorth * RescueWeight(swallowed, pinned, isSummon);
        }

        /// <summary>Bounds aggregate rescue bonus when a single monster swallows multiple summons or allies.</summary>
        public static float CapRescueBonus(float totalBonus, float maxPerEnemy)
        {
            if (!(totalBonus > 0f) || float.IsNaN(totalBonus) || !(maxPerEnemy > 0f) || float.IsNaN(maxPerEnemy))
                return 0f;
            return Math.Min(totalBonus, maxPerEnemy);
        }

        /// <summary>
        /// Bull Rush maneuver strength when targeting an enemy holding a party ally: UnitGrappleController.TickForInitiator
        /// releases the grapple as soon as HasMoved becomes true (in both turn-based and real-time combat).
        /// </summary>
        public static float BullRushReleaseStrength(bool holdsPartyAlly, bool victimPinned, bool victimIsSummon, float fallbackStrength)
        {
            float fb = fallbackStrength > 0f && !float.IsNaN(fallbackStrength) ? fallbackStrength : 0f;
            if (!holdsPartyAlly) return fb;
            return Math.Max(fb, RescueWeight(swallowed: false, pinned: victimPinned, isSummon: victimIsSummon));
        }
    }
}
