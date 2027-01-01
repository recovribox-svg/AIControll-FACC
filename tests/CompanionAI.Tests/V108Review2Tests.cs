using System.Collections.Generic;
using System.Linq;
using CompanionAI_Pathfinder.Tactics;
using Xunit;

namespace CompanionAI.Tests
{
    /// <summary>v1.0.8 review2: the copies of a shadow spell worth pricing, and tests with some answers known beforehand.</summary>
    public class V108Review2Tests
    {
        private static ShadowCopy Copy(int level, ShadowCopyUse use, bool area, int kind) =>
            new ShadowCopy { Level = level, Use = use, Area = area, Kind = kind };

        private static bool[] Choose(params ShadowCopy[] copies)
        {
            var kept = new bool[copies.Length];
            ShadowLineUpRules.Choose(copies, kept);
            return kept;
        }

        [Fact]
        public void TheHigherSpellStandsForTheLowerOfItsKind()
        {
            // Burning Hands, Fireball and three more bursts of higher levels and other kinds.
            var kept = Choose(Copy(1, ShadowCopyUse.Damage, true, 1), Copy(3, ShadowCopyUse.Damage, true, 1), Copy(4, ShadowCopyUse.Damage, true, 2),
                              Copy(4, ShadowCopyUse.Damage, true, 3), Copy(3, ShadowCopyUse.Damage, true, 4));
            Assert.Equal(new[] { false, true, true, true, true }, kept);
        }

        [Fact]
        public void AnotherKindGoesBeforeASecondOfTheSame()
        {
            var kept = Choose(Copy(5, ShadowCopyUse.Damage, false, 1), Copy(5, ShadowCopyUse.Damage, false, 1), Copy(4, ShadowCopyUse.Damage, false, 1),
                              Copy(2, ShadowCopyUse.Damage, false, 2), Copy(1, ShadowCopyUse.Damage, false, 3));
            Assert.Equal(new[] { true, false, false, true, true }, kept);
        }

        [Fact]
        public void EveryUseKeepsItsPlacesAndCantripsNone()
        {
            var copies = new List<ShadowCopy>();
            foreach (var use in new[] { ShadowCopyUse.Damage, ShadowCopyUse.Control, ShadowCopyUse.Other })
                foreach (bool area in new[] { false, true })
                    for (int i = 0; i < 12; i++) copies.Add(Copy(i % 6, use, area, i));
            var kept = Choose(copies.ToArray());
            int Count(ShadowCopyUse use, bool area) => copies.Where((c, i) => kept[i] && c.Use == use && c.Area == area).Count();
            Assert.Equal(ShadowLineUpRules.AreaDamage, Count(ShadowCopyUse.Damage, true));
            Assert.Equal(ShadowLineUpRules.SingleDamage, Count(ShadowCopyUse.Damage, false));
            Assert.Equal(ShadowLineUpRules.AreaControl, Count(ShadowCopyUse.Control, true));
            Assert.Equal(ShadowLineUpRules.SingleControl, Count(ShadowCopyUse.Control, false));
            Assert.Equal(ShadowLineUpRules.Others, Count(ShadowCopyUse.Other, true) + Count(ShadowCopyUse.Other, false));
            Assert.DoesNotContain(true, copies.Where((c, i) => kept[i] && c.Level == 0).Select(_ => true));
        }

        [Fact]
        public void AFewCopiesAreAllKept() =>
            Assert.Equal(new[] { true, true }, Choose(Copy(3, ShadowCopyUse.Damage, true, 1), Copy(3, ShadowCopyUse.Damage, true, 1)));

        [Theory]
        // all needed: one "no" decides, a "yes" leaves the rest
        [InlineData(false, false, 0, false)]
        [InlineData(false, false, 2, false)]
        [InlineData(false, true, 0, true)]
        [InlineData(false, true, 2, null)]
        // one needed: a "yes" decides, a "no" leaves the rest
        [InlineData(true, true, 2, true)]
        [InlineData(true, false, 0, false)]
        [InlineData(true, false, 1, null)]
        public void AKnownAnswerDecidesOnlyWhatItCan(bool any, bool known, int rest, bool? expected) =>
            Assert.Equal(expected, AssumedConditionRules.Decide(any, new[] { known }, rest));
    }
}
