using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class ValueModel
    {
        /// <summary>Real time: the seconds of one round (the game's action cooldowns and the engine's horizon).</summary>
        public const float RealTimeRoundSeconds = 6f;

        /// <summary>
        /// ★ v0.3.23 (build3 logs): real time, an action that walks first comes that much later. Walking during the action's
        /// own cooldown is free; the rest of the walk delays it. The same action later is worth it at the rate it is made:
        /// round / (round + delay) - nothing lost with no delay, half after a whole round of walking. Seelah walked 13.6 m
        /// (about 4.4 s) past the enemy front line to a Cultist Archer and was shot and clawed on the way.
        /// </summary>
        public static float RealTimeWalkFactor(float walkSeconds, float cooldownLeftSeconds)
        {
            float delay = Math.Max(0f, walkSeconds - Math.Max(0f, cooldownLeftSeconds));
            if (float.IsNaN(delay) || float.IsInfinity(delay)) return 1f;
            return RealTimeRoundSeconds / (RealTimeRoundSeconds + delay);
        }

        /// <summary>
        /// ★ v0.3.23 (build3 logs), shared since v0.3.27: a melee enemy <paramref name="distanceToWay"/> metres from the walk
        /// steps into it before the unit has passed when it can close the gap beyond its reach in half the walk's time.
        /// </summary>
        /// <summary>
        /// ★ v0.3.27 (the author's request after the test 3 log): the chance an enemy goes for one party member before its
        /// next turn. A melee enemy with party members in its reach fights one of those (moving away provokes); with none in
        /// reach - or a ranged enemy or caster - one of those it can reach this round. Each candidate is picked by how easily
        /// the enemy hits it (<paramref name="weight"/> of <paramref name="weightSum"/>, see <see cref="HitWeight"/>).
        /// </summary>
        public static float TargetChance(bool whoInReach, float reachWeightSum, bool whoInZone, float zoneWeightSum, float weight)
        {
            if (!(weight > 0f)) return 0f;
            if (reachWeightSum > 0f) return whoInReach ? Math.Min(1f, weight / reachWeightSum) : 0f;
            return whoInZone && zoneWeightSum > 0f ? Math.Min(1f, weight / zoneWeightSum) : 0f;
        }

        /// <summary>
        /// ★ v0.3.27: how easily an attack bonus hits an Armor Class - d20 + attack ≥ AC, a natural 1 always misses and a
        /// natural 20 always hits. Used relatively (a front-liner in heavy armour is attacked less often and hit less
        /// hard than a squishy companion), not as the exact roll.
        /// </summary>
        public static float HitWeight(int attackBonus, int armorClass) =>
            Math.Min(0.95f, Math.Max(0.05f, (21 + attackBonus - armorClass) / 20f));

        /// <summary>
        /// ★ v0.3.70 release review: what a melee attacker gains against the target's state, by the game's RuleCalculateAC:
        /// -4 AC against melee while prone, -4 more while helpless (held, asleep, paralysed). Nothing for a ranged attacker
        /// (prone's +4 against ranged is left out, as before).
        /// </summary>
        public static int MeleeDefenceLoss(bool melee, bool prone, bool helpless) =>
            melee ? (prone ? 4 : 0) + (helpless ? 4 : 0) : 0;

        /// <summary>
        /// ★ v0.3.27: the chance a party member goes down before its next turn when each enemy comes for it with chance
        /// <c>Item1</c> and then drops it with chance <c>Item2</c>: 1 - Π(1 - chance × drop).
        /// </summary>
        public static float CombinedDrop(System.Collections.Generic.IEnumerable<(float chance, float drop)> threats)
        {
            double stays = 1d;
            foreach (var t in threats)
            {
                if (!(t.chance > 0f) || !(t.drop > 0f)) continue;
                stays *= 1d - Math.Min(1f, t.chance) * Math.Min(1f, t.drop);
            }
            return (float)(1d - stays);
        }

        /// <summary>★ features5 review: the same over a list, without an enumerator per call (the drop model asks it at
        /// every spot a walk is priced at).</summary>
        public static float CombinedDrop(System.Collections.Generic.List<(float chance, float drop)> threats)
        {
            double stays = 1d;
            for (int i = 0; i < threats.Count; i++)
            {
                var t = threats[i];
                if (!(t.chance > 0f) || !(t.drop > 0f)) continue;
                stays *= 1d - Math.Min(1f, t.chance) * Math.Min(1f, t.drop);
            }
            return (float)(1d - stays);
        }

        /// <summary>
        /// ★ v0.3.27 (author-approved): what a healthy unit's walk costs for where it ends - its higher chance to drop before
        /// its next turn there (above 2 %, as ExposureCost), times its worth and its role's tolerance - less what the allies
        /// it takes enemies off gain (<paramref name="shielding"/>). Never below 0: shielding cancels the price, it does not
        /// pay the unit to walk in. Camellia (Skald 2, full HP) walked up to a Large Water Elemental (25 a slam) and went down
        /// to it and a wolf; a front-liner stepping in front of a heavy hitter that is on a squishier ally pays little or nothing.
        /// </summary>
        public static float HealthyWalkExposure(float dropHere, float dropThere, float worth, float tolerance, float shielding)
        {
            float rise = dropThere - dropHere;
            if (!(rise > 0.02f) || !(worth > 0f) || float.IsInfinity(rise)) return 0f;
            float cost = rise * worth * Math.Max(0f, tolerance) - (shielding > 0f && !float.IsInfinity(shielding) ? shielding : 0f);
            return cost > 0f ? cost : 0f;
        }

        /// <summary>
        /// ★ v0.3.28 (v0.3.27 turn-based log, fight 3): an advance is worth a share of attacking its target next turn, less
        /// what it gives up - the attack the unit could make next turn from where it stands (<paramref name="lostValue"/>,
        /// 0 when the advance keeps that enemy in reach). Seelah, beside a Cultist Champion she could hit (5.2), advanced
        /// on a Cultist Archer for the whole of that attack's worth (3.8), took the Champion's attack of opportunity and
        /// dropped from 82 % to 18 %.
        /// </summary>
        public static float AdvanceWorth(float targetValue, float lostValue, float share)
        {
            if (!(targetValue > 0f) || !(share > 0f)) return 0f;
            float gain = targetValue - (lostValue > 0f && !float.IsInfinity(lostValue) ? lostValue : 0f);
            return gain > 0f ? gain * share : 0f;
        }

        /// <summary>Share of its own risk a summoned creature with nothing else to do still counts (its body holds enemies).</summary>
        public const float IdleSummonRiskShare = 0.3f;

        /// <summary>
        /// ★ v1.0.3 (v1.0.2 log, session 2): the part of a walk's cost an idle summoned creature does not count. The price of
        /// its own danger is the fighting it would lose (its AllyWorth); with no useful action it fights for nothing where it
        /// stands, and it vanishes with the fight anyway. What the walk costs the rest of the party stays in full.
        /// </summary>
        public static float IdleSummonRelief(float cost, float leavesAllies)
        {
            if (float.IsNaN(cost) || float.IsInfinity(cost)) return 0f;
            float own = cost - (leavesAllies > 0f ? leavesAllies : 0f);
            return own > 0f ? own * (1f - IdleSummonRiskShare) : 0f;
        }

        /// <summary>
        /// ★ v0.3.28 (v0.3.27 turn-based log, fight 3): what a move costs the rest of the party - the rise in their chances to
        /// go down, times their worth (<paramref name="partyShift"/> = Σ(before − after) × worth, negative when the move
        /// leaves them more exposed). The Champion Seelah walked away from swung at Camellia next. Below half a point it is
        /// noise; a move that shields them (a positive shift) pays nothing here.
        /// </summary>
        public static float LeavesAlliesCost(float partyShift) => LeavesAlliesCost(partyShift, 0f);

        /// <summary>
        /// ★ v0.3.28 test 2 (the author's point: a caster or archer stepping away from a melee enemy should not be held back
        /// by the front-liner taking its blows): the rise in the rest of the party's danger, less how much less likely the
        /// mover itself is to go down (<paramref name="ownFall"/>, × its worth) - the whole party's change. The mover's
        /// relief only offsets the cost, it never pays the move. A squishy companion stepping out of a melee a front-liner
        /// shares makes the party safer (the enemy turns to the harder target) and pays nothing; a front-liner walking off
        /// the enemy it holds, with the squishy left in its reach, still pays.
        /// </summary>
        public static float LeavesAlliesCost(float partyShift, float ownFall)
        {
            if (float.IsNaN(partyShift) || float.IsInfinity(partyShift)) return 0f;
            float net = partyShift + (ownFall > 0f && !float.IsInfinity(ownFall) ? ownFall : 0f);
            return net < -0.5f ? -net : 0f;
        }

        /// <summary>
        /// ★ v0.3.28 (v0.3.27 turn-based log, fight 4): the share of a unit an ability-damage hit takes - the points lost of
        /// its score (<paramref name="points"/> of <paramref name="score"/>), at most all of it (at 0 the unit is helpless).
        /// A Shadow's 1d6 Strength on Seelah's 16: about a fifth of what she is worth in the fight.
        /// </summary>
        public static float AbilityDamageShare(float points, int score)
        {
            if (!(points > 0f) || score <= 0) return 0f;
            return Math.Min(1f, points / score);
        }

        /// <summary>
        /// ★ v0.3.28 test 12 (author's enquiry: Shadows, Nabasu, Mandragora swarms): what an enemy's weapon hits are worth in
        /// ability damage over a round, in the hit points the threat model counts - the expected hits times what each is worth
        /// (<see cref="AbilityDamageEquivalent"/>: the share of the victim's score of its hit points left; ★ test 13: in hit
        /// points, as its spells' drain now is, instead of the victim's worth). A Shadow's touch deals no hit points, so its
        /// threat was its HP damage alone: "Shadow x0.5 (attacks 0.8 on Seelah)", the lowest share in every fight it was in,
        /// though each hit takes 1d6 Strength.
        /// </summary>
        public static float OnHitAbilityOffence(float expectedHits, float points, int score, float victimHpLeft)
        {
            if (!(expectedHits > 0f)) return 0f;
            return expectedHits * AbilityDamageEquivalent(points, score, victimHpLeft);
        }

        /// <summary>
        /// ★ v0.3.28 test 3: the share of hits that reach the target itself after its miss chance
        /// (<paramref name="missPercent"/>: concealment 20 or 50) and its mirror images (<paramref name="images"/>: the
        /// target is picked 1 in images + 1, the game's UnitPartMirrorImage.TryAbsorbHit).
        /// </summary>
        public static float LandsPastDefences(int missPercent, int images)
        {
            float pass = 1f - Math.Min(100, Math.Max(0, missPercent)) / 100f;
            return pass / (Math.Max(0, images) + 1f);
        }

        public static bool CanIntercept(float distanceToWay, float reach, float enemySpeedMps, float walkSeconds)
        {
            if (float.IsNaN(distanceToWay) || float.IsNaN(walkSeconds) || walkSeconds <= 0f) return false;
            return distanceToWay - Math.Max(0f, reach) <= Math.Max(0f, enemySpeedMps) * walkSeconds * 0.5f;
        }

        /// <summary>
        /// ★ v0.6.0 review2: an ordinary area swarm row's drop chances change for other allies only when the mover enters
        /// or leaves the swarm's zone (changing sharedBy) or, for a centre-waiting swarm, enters or leaves its inner circle
        /// (changing whether its strike fires).
        /// </summary>
        public static bool SwarmRowChanged(bool inZoneBefore, bool inZoneAfter, bool waitsForCentre,
                                           bool inCentreBefore, bool inCentreAfter) =>
            inZoneBefore != inZoneAfter || (waitsForCentre && inCentreBefore != inCentreAfter);

        /// <summary>
        /// ★ v0.6.0 review2: an ally is affected by a changed ordinary area swarm row only if it stands inside the swarm's
        /// zone (sharedBy) or, for a centre-waiting swarm, inside the swarm's area.
        /// </summary>
        public static bool SwarmRowTouchesAlly(bool allyInZone, bool waitsForCentre, bool allyCovered) =>
            allyInZone || (waitsForCentre && allyCovered);
    }
}
