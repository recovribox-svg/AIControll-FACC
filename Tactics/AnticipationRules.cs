// ★ v1.0.8 (author request: anticipatory teleports): how hard the melee enemies closing in will hit a unit before it can act again,
// whoever they stand beside now. In the v1.0.7 log, real-time fight 18, four Smilodons, a Mastodon and a swarm ran at Orvath
// (197 HP) while his Grease waited out the surprise round: the decision saw nobody in reach, so no danger, and 129 HP were gone
// 2.2 s later. The danger model next to it could not say so either: an enemy's threat is shared among everybody it could reach,
// and a melee enemy that has to walk counts one attack. Here each enemy counts by whom it is going for, how soon it arrives
// and its whole routine from then on. Pure arithmetic, no game types and no allocation (unit-tested).
using System;

namespace CompanionAI_Pathfinder.Tactics
{
    /// <summary>Whom an enemy is going for, as its own commands and last target show it.</summary>
    internal enum EnemyAim : byte { Unknown, ThisUnit, AnotherAlly }

    internal static class AnticipationRules
    {
        /// <summary>Seconds of a round: how far ahead the forecast looks (the unit's next main action).</summary>
        public const float RoundSeconds = 6f;
        /// <summary>The chance a melee enemy a round away covers the distance with a charge, turn-based.</summary>
        public const float ChargeChance = 0.5f;
        /// <summary>The share left for an enemy already fighting somebody else to turn on this unit.</summary>
        public const float TurnsAway = 0.15f;
        /// <summary>Expected damage of this share of the HP left, or this chance to go down, is a lethal burst coming.</summary>
        public const float LethalDamageShare = 0.5f, LethalDrop = 0.2f;
        /// <summary>The most a unit's round counts for, against its level's (a large area's first cast is no measure of the next ones).</summary>
        public const float RoundWorthCap = 4f;

        /// <summary>
        /// The chance an enemy's round goes to the unit at a spot. <paramref name="nearerAllies"/>: party members standing as near to
        /// that enemy or nearer. One already after the unit stays on it where it stands; once it has moved off behind others, they
        /// share the enemy's attention. One fighting somebody else mostly goes on with that.
        /// </summary>
        public static float PursuitChance(EnemyAim aim, int nearerAllies, bool movedAway)
        {
            int others = Math.Max(0, nearerAllies);
            switch (aim)
            {
                case EnemyAim.ThisUnit: return !movedAway || others == 0 ? 1f : 1f / (1f + Math.Min(others, 2));
                case EnemyAim.AnotherAlly: return TurnsAway;
                default: return 1f / (1f + others);
            }
        }

        /// <summary>
        /// The share of an enemy's full attack that lands within <paramref name="horizon"/> seconds in real time: the walk to
        /// its reach first, then its routine at its own pace, at least one attack once it is there.
        /// </summary>
        public static float RealTimeShare(float beyondReach, float speed, float horizon, float singleShare)
        {
            float arrives = beyondReach <= 0f ? 0f : speed > 0.1f ? beyondReach / speed : float.PositiveInfinity;
            if (!(arrives < horizon)) return 0f;
            float share = (horizon - arrives) / RoundSeconds;
            return Math.Min(1f, Math.Max(share, Math.Min(Clamp01(singleShare), horizon / RoundSeconds)));
        }

        /// <summary>
        /// The same for one enemy turn: its full attack in reach or a 5-foot step of it, one attack after a move, a charge beyond
        /// that (its whole routine with Pounce).
        /// </summary>
        public static float TurnShare(float beyondReach, float step, float moveRange, float singleShare, bool pounce)
        {
            if (beyondReach <= step) return 1f;
            if (!(moveRange > 0f)) return 0f;
            float single = Clamp01(singleShare);
            float charge = ChargeChance * (pounce ? 1f : single);
            if (beyondReach <= moveRange) return Math.Max(single, charge);
            return beyondReach <= 2f * moveRange ? charge : 0f;
        }

        /// <summary>One enemy's routine: the mean and the variance of the damage of <paramref name="attacks"/> attacks.</summary>
        public static void Routine(int attacks, float hit, float crit, float perHit, float critMultiplier, out float mean, out float variance)
        {
            mean = variance = 0f;
            if (attacks <= 0 || !(perHit > 0f) || !(hit > 0f)) return;
            hit = Clamp01(hit);
            crit = Math.Min(Clamp01(crit), hit);
            float m = Math.Max(1f, critMultiplier);
            float one = perHit * (hit - crit + m * crit);
            // The dice of a hit spread it by about a third of its average.
            float square = perHit * perHit * 1.1f * (hit - crit + m * m * crit);
            mean = attacks * one;
            variance = attacks * Math.Max(0f, square - one * one);
        }

        /// <summary>Adds an enemy that lands <paramref name="share"/> of its routine with <paramref name="chance"/> to the damage coming.</summary>
        public static void Add(ref float total, ref float spread, float mean, float variance, float share, float chance)
        {
            if (!(mean > 0f) || !(share > 0f) || !(chance > 0f)) return;
            float s = Math.Min(1f, share), c = Math.Min(1f, chance), part = mean * s;
            total += c * part;
            spread += c * s * Math.Max(0f, variance) + c * (1f - c) * part * part;
        }

        /// <summary>
        /// The chance damage of this mean and variance takes <paramref name="hp"/> hit points: many blows add up to a bell curve. The
        /// engine's exp(-HP / danger) gives 37 % for a mean as high as the HP left, and leaves 15 % for twice the HP.
        /// </summary>
        public static float DropChance(float hp, float mean, float variance)
        {
            if (!(mean > 0f)) return 0f;
            if (!(hp > 0f)) return 1f;
            double sigma = Math.Sqrt(Math.Max(variance, 0.01f * mean * mean));
            double z = (hp - mean) / sigma;
            // Logistic fit of the normal distribution (within 0.01).
            return Clamp01((float)(1d / (1d + Math.Exp(1.702d * z))));
        }

        /// <summary>Whether this is the burst a back-line unit should be gone from.</summary>
        public static bool Lethal(float hp, float mean, float drop) =>
            drop >= LethalDrop || mean > 0f && mean >= LethalDamageShare * Math.Max(1f, hp);

        /// <summary>
        /// What a round of the unit is worth when staying alive is what is at stake: its level's worth, or half of the best main
        /// action it has now, within a cap. A caster whose areas are worth hundreds of points has more to lose than its level says.
        /// </summary>
        public static float RoundWorth(float levelWorth, float bestMain) =>
            Math.Max(levelWorth, Math.Min(0.5f * Math.Max(0f, bestMain), RoundWorthCap * levelWorth));

        /// <summary>The worth of being somewhere safer: the lower chance to go down times the rounds, up to three, still to fight.</summary>
        public static float EscapeWorth(float dropHere, float dropThere, float roundWorth, float rounds) =>
            Math.Max(0f, dropHere - dropThere) * Math.Max(0f, roundWorth) * Math.Min(3f, Math.Max(1f, rounds));

        /// <summary>
        /// Real time, a teleport that leaves the main action: whether it goes first. The main action goes off before it otherwise,
        /// and is lost with the unit when the unit goes down meanwhile; going first loses it only when the landing is out of
        /// its range.
        /// </summary>
        public static bool EscapeGoesFirst(float escape, float main, float downMeanwhile, bool mainFromLanding) =>
            escape > 0f && Clamp01(downMeanwhile) * (Math.Max(0f, main) + escape) > Math.Max(0f, main) * (mainFromLanding ? 0.05f : 0.5f);

        /// <summary>
        /// Real time, while an action has not started: melee enemies that turned on the unit since it was chosen are enough to
        /// decide again - two of them, or one whose full attack takes a third of the HP left.
        /// </summary>
        public static bool DecideAgain(int onItThen, int onItNow, float strongest, float hp) =>
            onItNow > onItThen && (onItNow >= 2 || strongest >= 0.35f * Math.Max(1f, hp));

        private static float Clamp01(float v) => float.IsNaN(v) || v <= 0f ? 0f : v >= 1f ? 1f : v;
    }
}
