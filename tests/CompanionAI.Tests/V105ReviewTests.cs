using CompanionAI_Pathfinder.Tactics;
using Xunit;

/// <summary>v1.0.5 review1 (choices2 playtest): hits a bonus counts on, and a teleport against a free walk.</summary>
public class V105ReviewTests
{
    [Fact]
    public void AnAttackCountsForAtMostItsOwnHitAndCritical()
    {
        Assert.Equal(0.5f, ValueModel.LineHits(0.5f, 1f, 0f, 2, 1f), 3);
        float crit = ValueModel.LineHits(0.5f, 1f, 0.1f, 2, 1f);
        Assert.True(crit > 0.5f && crit <= 0.6f);
        Assert.Equal(0.5f, ValueModel.LineHits(0.5f, 1f, 0.1f, 2, 0f), 3);   // fortification lets no critical through
    }

    [Fact]
    public void AnAttackThatMayNotComeCountsLess()
    {
        Assert.Equal(ValueModel.LineHits(0.5f, 1f, 0.1f, 2, 1f) * 0.4f, ValueModel.LineHits(0.5f, 0.4f, 0.1f, 2, 1f), 3);
        Assert.Equal(0f, ValueModel.LineHits(0f, 1f, 0.1f, 2, 1f));
        Assert.Equal(0f, ValueModel.LineHits(0.5f, 0f, 0.1f, 2, 1f));
    }

    [Fact]
    public void AFreeWalkServesACastThatHasToWait()
    {
        Assert.True(ValueModel.WalkServesCast(true, 3.4f, 9f, 0f));
        Assert.False(ValueModel.WalkServesCast(true, 17f, 9f, 0f));      // out of one move
        Assert.False(ValueModel.WalkServesCast(true, 3.4f, 9f, 2f));     // the walk provokes or crosses an area
        Assert.False(ValueModel.WalkServesCast(false, 3.4f, 9f, 0f));    // held
        Assert.False(ValueModel.WalkServesCast(true, 0f, 0f, 0f));
    }
}
