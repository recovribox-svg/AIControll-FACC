using System;

namespace CompanionAI_Pathfinder.Tactics
{
    public static partial class ValueModel
    {
        // With one independent extra die and the lower kept, both dice must pass.
        internal static float WorstOfTwoLostShare(float pass) => pass > 0f ? 1f - Clamp(pass, 0f, 1f) : 0f;

        internal static float RedirectedAttackWorth(float chance, float threatened, bool beneficiaryCertain) =>
            beneficiaryCertain ? Clamp(chance, 0f, 1f) * Math.Max(0f, threatened) : 0f;

        internal static float TeleportApproachWorth(float followUp, float alternative, bool retainsAttack, float advanceShare)
        {
            if (!(followUp > 0f)) return 0f;
            return retainsAttack ? Math.Max(0f, followUp - Math.Max(0f, alternative))
                : AdvanceWorth(followUp, Math.Max(0f, alternative), advanceShare);
        }

        /// <summary>★ v1.0.4 choices2: the share of what a teleport makes possible from the next round on that is counted: its
        /// enemy may fall, walk off or be held by then.</summary>
        public const float TeleportNextShare = 0.5f;

        /// <summary>
        /// ★ v1.0.4 choices2 (author report: no teleport ever closed a distance): the rounds of attacks a walk loses against a
        /// teleport that lands beside the enemy this turn and attacks from the next one. <paramref name="beyondReach"/> is the way
        /// left to the weapon's reach, <paramref name="moveRange"/> one move action, <paramref name="singleShare"/> a single
        /// attack's share of the full attack. Turn-based, a walker spends both moves this turn too; what is left next turn
        /// costs it the full attack (one move left) or the whole turn. Real time, the teleport's action cooldown is a round,
        /// during which the walker walks.
        /// </summary>
        public static float WalkAttackLoss(float beyondReach, float moveRange, float singleShare, bool realTime)
        {
            if (!(beyondReach > 0f)) return 0f;
            if (!(moveRange > 0f)) return float.PositiveInfinity;
            // Two move actions a round in both modes (real time: a move action is three seconds of walking).
            float left = beyondReach - 2f * moveRange;
            if (left <= 0f) return 0f;
            if (realTime) return left / (2f * moveRange);
            int whole = (int)(left / (2f * moveRange));
            float rest = left - whole * 2f * moveRange;
            return whole + (rest <= 0f ? 0f : rest <= moveRange ? 1f - Clamp(singleShare, 0f, 1f) : 1f);
        }

        /// <summary>
        /// ★ v1.0.4 choices2: a teleport beside an enemy that takes this turn's main action, by the attacks of the rounds after
        /// it: the teleporter's full attacks there, less what the unit does without it in those rounds - its best action where it
        /// stands, or a walk to the same enemy with the attacks it loses on the way and its own risk. The main action itself
        /// competes in the decision. <paramref name="rounds"/>: what the unit still fights, this round included.
        /// </summary>
        public static float TeleportArrivalWorth(float fullAttack, float bestHere, float walkLoss, float walkRisk, float rounds)
        {
            float after = Math.Min(Math.Max(0f, rounds - 1f), 2f);
            if (!(fullAttack > 0f) || !(after > 0f)) return 0f;
            float walked = Math.Max(0f, after - Math.Max(0f, walkLoss)) * fullAttack - Math.Max(0f, walkRisk);
            float without = Math.Max(after * Math.Max(0f, bestHere), walked);
            return Math.Max(0f, after * fullAttack - without) * TeleportNextShare;
        }

        /// <summary>The chance an enemy the unit teleports away from is on it again the round after (it walks over, or another does).</summary>
        public const float PressureReturns = 0.5f;

        /// <summary>
        /// ★ v1.0.4 choices2: what standing under <paramref name="now"/> damage this round and <paramref name="later"/> in each of the
        /// next two costs a unit worth <paramref name="worthPerRound"/> a round: the chance it is down after each round
        /// (RiskMath.RoundDropChance on the damage taken so far) times the rounds, up to three, it then no longer fights.
        /// </summary>
        public static float PressureLoss(float hp, float now, float later, float worthPerRound, float rounds)
        {
            if (!(worthPerRound > 0f) || !(rounds > 0f)) return 0f;
            float loss = 0f, down = 0f, taken = 0f;
            int horizon = (int)Math.Ceiling(Math.Min(3f, rounds));
            for (int r = 0; r < horizon; r++)
            {
                taken += Math.Max(0f, r == 0 ? now : later);
                float by = Math.Max(down, RiskMath.RoundDropChance(hp, taken));
                loss += (by - down) * Math.Min(3f, Math.Max(0f, rounds - r));
                down = by;
            }
            return loss * worthPerRound;
        }

        /// <summary>
        /// ★ v1.0.4 choices2 (author report: no teleport ever escaped pressure): what getting away from the enemies on the unit is
        /// worth, over the rounds a defence is counted for too. A withdrawal counted one round's drop chance: Orvath, at 38 %
        /// of his HP in a Babau Eliminator's reach, was in 3 % danger every round and lost his HP over eight of them. Away, half
        /// of the danger is back each round (<see cref="PressureReturns"/>).
        /// </summary>
        public static float PressureRelief(float hp, float here, float there, float worthPerRound, float rounds)
        {
            if (!(here > there)) return 0f;
            float back = Math.Max(0f, there) + PressureReturns * (here - Math.Max(0f, there));
            return Math.Max(0f, PressureLoss(hp, here, here, worthPerRound, rounds) - PressureLoss(hp, there, back, worthPerRound, rounds));
        }

        /// <summary>
        /// ★ v0.3.70 F1 (author request): what moving a ranged unit with its move action left, after its main action, to a
        /// safer spot is worth: the lower chance to go down before its next turn times its worth, and the HP-reserve price of
        /// the expected damage kept off (negative when the spot takes more), by the role's tolerance.
        /// </summary>
        internal static float RepositionGain(float dropHere, float dropThere, float worth, float incomingHere, float incomingThere,
                                             float tolerance)
        {
            if (float.IsNaN(dropHere) || float.IsNaN(dropThere) || float.IsNaN(incomingHere) || float.IsNaN(incomingThere) ||
                !(worth >= 0f) || !(tolerance >= 0f)) return 0f;
            return ((dropHere - dropThere) * worth + (Math.Max(0f, incomingHere) - Math.Max(0f, incomingThere)) * HpReservePerPoint) *
                   tolerance;
        }

        /// <summary>
        /// ★ v0.3.70 P1 (author-approved movement): a teleport to an escape walk's spot, before its landing and the cast's own
        /// risks: what reaching the spot is worth (<paramref name="gross"/>) less what the teleport gives up, with the
        /// easy-fight restraint on what it spends (<paramref name="reserve"/>).
        /// ★ v0.5.50 review (author report: Dimension Door never used to escape): a main-action teleport competes with the best
        /// main action (<paramref name="bestMain"/>) in the decision itself, so taking that action off its worth as well
        /// counted it twice - Orvath's escape at 31 % HP had to be worth more than twice his 140.8 Fan of Flames. The
        /// alternative to the teleport is the main action and the best escape walk after it (<paramref name="bestEscapeWalk"/>,
        /// its value after its own risks), both kept: the teleport is taken when its gross beats their sum, which the
        /// one-action decision reproduces exactly when the smaller of the two is taken off (the larger competes with it).
        /// A teleport that keeps the main action gives up only the walk's own losses.
        /// </summary>
        internal static float TeleportEscapeWorth(float gross, float walkGivenUp, float bestMain, float bestEscapeWalk, bool spendsMain,
                                                  float reserve)
        {
            float givenUp = Math.Max(0f, walkGivenUp);
            if (spendsMain) givenUp = Math.Max(givenUp, Math.Min(Math.Max(0f, bestMain), Math.Max(0f, bestEscapeWalk)));
            return Math.Max(0f, gross - givenUp) * Clamp(reserve, 0f, 1f);
        }

        /// <summary>
        /// ★ v0.3.70 P2 (author-approved): a summon AI Control drives declines an ally's area effect it has accepted (Inspired
        /// Rage's acceptance toggle) when what the effect stops - its spells' measured edge per round - beats what the effect
        /// gives it per round, by at least <see cref="AcceptSwitchMargin"/> points. Unmeasured: nothing is declined.
        /// </summary>
        internal static bool DeclinesGrant(float stoppedPerRound, float givenPerRound) =>
            stoppedPerRound > Math.Max(0f, givenPerRound) + AcceptSwitchMargin;

        /// <summary>
        /// ★ v0.3.70 features review (turn-based log): a spellbook caster whose spells no decision of its own has measured yet
        /// (its first turn of the session has not come) still loses them to a prohibition. Camellia's Inspired Rage counted the
        /// Knight Commander, a Pure Mage, as 0 - "stops its spells" - and the Knight Commander then ended its turn having cast
        /// nothing. Until its own decisions measure it (SpellEdgeMemory), its spells are taken as a round of a unit of its caster
        /// level (<see cref="PerRound"/>) by the share of full casting its highest spell level gives (a ninth-level caster's 5th
        /// circle is a little over half), halved when it also has a weapon attack it uses. Measured edges replace it.
        /// </summary>
        internal static float UnmeasuredSpellEdge(int casterLevel, int maxSpellLevel, bool usesWeapon)
        {
            if (casterLevel <= 0 || maxSpellLevel <= 0) return 0f;
            float full = Math.Max(1f, (casterLevel + 1) / 2f);
            float share = Math.Min(1f, maxSpellLevel / full);
            return PerRound(casterLevel) * share * (usesWeapon ? 0.5f : 1f);
        }

        /// <summary>
        /// ★ v0.3.70 P2: a declined effect is accepted again when what it gives clearly beats what it stops (a quarter more and
        /// the margin), so the switch does not flip back and forth between two close values.
        /// </summary>
        internal static bool ReacceptsGrant(float stoppedPerRound, float givenPerRound) =>
            givenPerRound > Math.Max(0f, stoppedPerRound) * 1.25f + AcceptSwitchMargin;

        internal const float AcceptSwitchMargin = 0.5f;

        /// <summary>
        /// ★ v0.3.70 F2 (author request): what switching to the other weapon set is worth. <paramref name="altNow"/>: the
        /// attack it allows after the switch this turn (turn-based: one attack, the move action is spent; real time: 0, the
        /// attacks go on); then, for <paramref name="rounds"/> more rounds, what its full attack gains over the best the
        /// current weapon can do (<paramref name="currentPerRound"/>, walking included), counted only past a margin: the
        /// other set is estimated without its special abilities and off hand.
        /// </summary>
        internal static float WeaponSetSwitchWorth(float altNow, float altPerRound, float currentPerRound, float rounds)
        {
            float margin = Math.Max(0f, currentPerRound) * 1.2f + 1f;
            float later = altPerRound > margin ? (altPerRound - Math.Max(0f, currentPerRound)) * Math.Max(0f, rounds) : 0f;
            return Math.Max(0f, altNow) + later;
        }

        /// <summary>
        /// ★ v0.3.70 F3 (author request): a summoned creature's worth per round before it has been seen fighting: an ally of
        /// its CR (<see cref="PerRound"/>), half for a summon, by how it measures up to the enemies (its CR against theirs,
        /// within half and one and a half).
        /// </summary>
        internal static float SummonPrior(float creatureCr, float enemyLevel)
        {
            float cr = Math.Max(0.5f, creatureCr), enemy = Math.Max(1f, enemyLevel);
            return PerRound(cr) * SummonFactor * Clamp((cr + 3f) / (enemy + 3f), 0.5f, 1.5f);
        }

        /// <summary>
        /// ★ v0.3.70 F3: the prior and what the kind has dealt per round so far, weighted by the rounds seen (at most 60 %
        /// measured: a creature also holds enemies off, which its damage does not show).
        /// </summary>
        internal static float SummonPerRound(float prior, float measuredPerRound, int roundsSeen)
        {
            if (roundsSeen <= 0 || float.IsNaN(measuredPerRound)) return Math.Max(0f, prior);
            float weight = Math.Min(0.6f, roundsSeen / (roundsSeen + 6f));
            return Math.Max(0f, prior) * (1f - weight) + Math.Max(0f, measuredPerRound) * weight;
        }

        /// <summary>
        /// ★ v0.3.70 F3: the share of <paramref name="newBodies"/> new creatures that have an enemy to fight: about two bodies
        /// an enemy, less the party's summons already fighting; at least a quarter.
        /// </summary>
        internal static float SummonBodyShare(float newBodies, int fightingSummons, int enemies)
        {
            if (!(newBodies > 0f)) return 0f;
            float room = 2f * Math.Max(1, enemies) - Math.Max(0, fightingSummons);
            return Clamp(room / newBodies, 0.25f, 1f);
        }

        /// <summary>
        /// ★ v0.3.23 (build5 review): the share of a new summon's worth left while <paramref name="ownSummons"/> creatures
        /// the same caster summoned still fight: 1 / (1 + n) - a second creature is worth half, a fourth a quarter. An AI
        /// policy, not a game rule: each further creature has fewer enemies left to itself, and a day's summons are not
        /// spent at once on a fight already covered. A negative count is treated as none.
        /// </summary>
        public static float SummonCrowdShare(int ownSummons) => 1f / (1f + Math.Max(0, ownSummons));
    }
}
