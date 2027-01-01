using System;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    // v1.0.8 (v1.0.7 playtest, author request): teleporting away before the burst lands.
    public class V108ReviewTests
    {
        private static (float mean, float variance, float drop) Burst(float hp, params (int attacks, float hit, float perHit, float share, float chance)[] enemies)
        {
            float mean = 0f, variance = 0f;
            foreach (var e in enemies)
            {
                AnticipationRules.Routine(e.attacks, e.hit, 0.05f, e.perHit, 2f, out float m, out float v);
                AnticipationRules.Add(ref mean, ref variance, m, v, e.share, e.chance);
            }
            return (mean, variance, AnticipationRules.DropChance(hp, mean, variance));
        }

        [Fact]
        public void PursuitFollowsWhomAnEnemyGoesFor()
        {
            Assert.Equal(1f, AnticipationRules.PursuitChance(EnemyAim.ThisUnit, 3, false));
            Assert.Equal(1f, AnticipationRules.PursuitChance(EnemyAim.ThisUnit, 0, true));
            Assert.True(AnticipationRules.PursuitChance(EnemyAim.ThisUnit, 3, true) < 0.5f);    // behind the front line
            Assert.Equal(AnticipationRules.TurnsAway, AnticipationRules.PursuitChance(EnemyAim.AnotherAlly, 0, false));
            Assert.Equal(1f, AnticipationRules.PursuitChance(EnemyAim.Unknown, 0, false));
            Assert.Equal(0.25f, AnticipationRules.PursuitChance(EnemyAim.Unknown, 3, false));
        }

        [Fact]
        public void RealTimeCountsTheWalkFirst()
        {
            Assert.Equal(1f, AnticipationRules.RealTimeShare(-1f, 5f, 6f, 0.3f));
            Assert.Equal(0.5f, AnticipationRules.RealTimeShare(15f, 5f, 6f, 0.3f), 3);     // there in 3 s
            Assert.Equal(0.3f, AnticipationRules.RealTimeShare(27.5f, 5f, 6f, 0.3f), 3);   // one attack at least
            Assert.Equal(0f, AnticipationRules.RealTimeShare(40f, 5f, 6f, 0.3f));
            Assert.Equal(0f, AnticipationRules.RealTimeShare(1f, 0f, 6f, 0.3f));           // held in place
            Assert.Equal(1f, AnticipationRules.RealTimeShare(0f, 0f, 6f, 0.3f));
            Assert.True(AnticipationRules.RealTimeShare(0f, 5f, 2f, 0.9f) <= 0.34f);       // two seconds are a third of a round
        }

        [Fact]
        public void TurnBasedCountsMovesAndCharges()
        {
            Assert.Equal(1f, AnticipationRules.TurnShare(1.4f, 1.5f, 9f, 0.4f, false));
            Assert.Equal(0.4f, AnticipationRules.TurnShare(8f, 1.5f, 9f, 0.4f, false));
            Assert.Equal(0.5f, AnticipationRules.TurnShare(8f, 1.5f, 9f, 0.4f, true));
            Assert.Equal(0.2f, AnticipationRules.TurnShare(15f, 1.5f, 9f, 0.4f, false), 3);
            Assert.Equal(0f, AnticipationRules.TurnShare(19f, 1.5f, 9f, 0.4f, true));
            Assert.Equal(0f, AnticipationRules.TurnShare(8f, 1.5f, 0f, 0.4f, true));
        }

        [Fact]
        public void TheBurstOfFight18IsLethalAndAQuietFightIsNot()
        {
            // Four Smilodons (five attacks each) running at a caster of 197 HP, there in one to two seconds.
            var burst = Burst(197f, (5, 0.7f, 14f, 0.8f, 1f), (5, 0.7f, 14f, 0.8f, 1f), (5, 0.7f, 14f, 0.7f, 1f), (5, 0.7f, 14f, 0.7f, 0.33f));
            Assert.True(AnticipationRules.Lethal(197f, burst.mean, burst.drop));
            // One wolf on the same caster; and the same pack, each fighting somebody else.
            var wolf = Burst(197f, (1, 0.5f, 8f, 1f, 1f));
            Assert.False(AnticipationRules.Lethal(197f, wolf.mean, wolf.drop));
            var busy = Burst(197f, (5, 0.7f, 14f, 1f, 0.15f), (5, 0.7f, 14f, 1f, 0.15f), (5, 0.7f, 14f, 1f, 0.15f));
            Assert.False(AnticipationRules.Lethal(197f, busy.mean, busy.drop));
            // A single heavy hitter closing in on a hurt or small one.
            var giant = Burst(60f, (3, 0.75f, 28f, 0.6f, 1f));
            Assert.True(AnticipationRules.Lethal(60f, giant.mean, giant.drop));
        }

        [Fact]
        public void DropChanceIsMonotoneAndBounded()
        {
            Assert.Equal(0f, AnticipationRules.DropChance(50f, 0f, 0f));
            Assert.Equal(1f, AnticipationRules.DropChance(0f, 10f, 0f));
            Assert.Equal(0.5f, AnticipationRules.DropChance(50f, 50f, 100f), 2);
            Assert.True(AnticipationRules.DropChance(100f, 50f, 200f) < 0.01f);
            Assert.True(AnticipationRules.DropChance(50f, 100f, 200f) > 0.99f);
            float last = 0f;
            for (int mean = 5; mean < 200; mean += 5)
            {
                float drop = AnticipationRules.DropChance(80f, mean, mean * 10f);
                Assert.InRange(drop, last, 1f);
                last = drop;
            }
        }

        [Fact]
        public void AnEscapeIsWorthTheRoundsItSaves()
        {
            // Level 13: 43 a round; a Grease worth 376 raises it, within four times the level's.
            Assert.Equal(43f, AnticipationRules.RoundWorth(43f, 20f));
            Assert.Equal(172f, AnticipationRules.RoundWorth(43f, 376f));
            Assert.Equal(0f, AnticipationRules.EscapeWorth(0.2f, 0.4f, 100f, 3f));
            Assert.Equal(180f, AnticipationRules.EscapeWorth(0.8f, 0.2f, 100f, 6f), 2);
        }

        [Fact]
        public void TheSlideGoesFirstOnlyWhenTheBurstDoes()
        {
            Assert.True(AnticipationRules.EscapeGoesFirst(200f, 376f, 0.3f, true));
            Assert.False(AnticipationRules.EscapeGoesFirst(200f, 376f, 0.01f, true));
            Assert.False(AnticipationRules.EscapeGoesFirst(50f, 376f, 0.3f, false));
            Assert.True(AnticipationRules.EscapeGoesFirst(200f, 376f, 0.6f, false));
            Assert.False(AnticipationRules.EscapeGoesFirst(0f, 376f, 1f, true));
        }

        [Fact]
        public void ACommandIsLookedAtAgainForNewAttackersOnly()
        {
            Assert.True(AnticipationRules.DecideAgain(0, 2, 10f, 200f));
            Assert.True(AnticipationRules.DecideAgain(0, 1, 80f, 200f));
            Assert.False(AnticipationRules.DecideAgain(0, 1, 20f, 200f));
            Assert.False(AnticipationRules.DecideAgain(3, 3, 80f, 200f));
            Assert.False(AnticipationRules.DecideAgain(3, 2, 80f, 200f));
        }

        [Fact]
        public void TheForecastAllocatesNothing()
        {
            float total = 0f, spread = 0f, sink = 0f;
            void Run()
            {
                for (int i = 0; i < 10000; i++)
                {
                    AnticipationRules.Routine(4, 0.6f, 0.05f, 12f, 2f, out float m, out float v);
                    float share = AnticipationRules.RealTimeShare(i % 20, 5f, 6f, 0.3f) + AnticipationRules.TurnShare(i % 20, 1.5f, 9f, 0.3f, false);
                    AnticipationRules.Add(ref total, ref spread, m, v, share, AnticipationRules.PursuitChance(EnemyAim.Unknown, i % 5, true));
                    sink += AnticipationRules.DropChance(100f, total, spread);
                }
            }
            Run();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) sink += AnticipationRules.DropChance(100f, i, 2f * i) + AnticipationRules.PursuitChance(EnemyAim.ThisUnit, 2, true);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.True(sink > 0f);
        }
    }
}
