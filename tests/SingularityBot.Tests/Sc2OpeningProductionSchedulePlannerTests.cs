using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2OpeningProductionSchedulePlannerTests
{
    [Fact]
    public void AllowsScvOnlyWhenBuildAndHandoffFinishStrictlyBeforeBarracksDeadline()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: 100,
            barracksCommitted: true,
            barracksCompletionGameLoop: 382,
            scvBuildGameLoops: 269,
            handoffBufferGameLoops: 12);

        Assert.True(decision.IsEligible);
        Assert.Equal("scv-finishes-before-barracks-deadline", decision.Reason);
        Assert.Equal(100u, decision.LatestSafeStartGameLoop);
    }

    [Fact]
    public void RejectsTrainingWhenCompletionWouldLandExactlyOnHandoffBoundary()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: 100,
            barracksCommitted: true,
            barracksCompletionGameLoop: 381,
            scvBuildGameLoops: 269,
            handoffBufferGameLoops: 12);

        Assert.False(decision.IsEligible);
        Assert.Contains("deadline-conflict", decision.Reason);
    }

    [Fact]
    public void FailsClosedWhenCommittedBarracksHasNoCompletionEstimate()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: 100,
            barracksCommitted: true,
            barracksCompletionGameLoop: null,
            scvBuildGameLoops: 269,
            handoffBufferGameLoops: 12);

        Assert.False(decision.IsEligible);
        Assert.Equal("barracks-completion-loop-unavailable", decision.Reason);
    }

    [Fact]
    public void DoesNotApplyBarracksDeadlineBeforeBuildIsCommitted()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: 100,
            barracksCommitted: false,
            barracksCompletionGameLoop: null,
            scvBuildGameLoops: 0,
            handoffBufferGameLoops: 12);

        Assert.True(decision.IsEligible);
        Assert.Equal("barracks-not-committed", decision.Reason);
    }


    [Fact]
    public void ReturnsNoLatestStartWhenTheDeadlineCannotFitTheRequiredDuration()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: 100,
            barracksCommitted: true,
            barracksCompletionGameLoop: 200,
            scvBuildGameLoops: 269,
            handoffBufferGameLoops: 12);

        Assert.False(decision.IsEligible);
        Assert.Null(decision.LatestSafeStartGameLoop);
    }

    [Fact]
    public void UsesWideArithmeticForExtremeGameLoopDurations()
    {
        var decision = Sc2OpeningProductionSchedulePlanner.Evaluate(
            currentGameLoop: uint.MaxValue,
            barracksCommitted: true,
            barracksCompletionGameLoop: uint.MaxValue,
            scvBuildGameLoops: uint.MaxValue,
            handoffBufferGameLoops: uint.MaxValue);

        Assert.False(decision.IsEligible);
        Assert.Null(decision.LatestSafeStartGameLoop);
        Assert.Contains("deadline-conflict", decision.Reason);
    }

    [Fact]
    public void RepeatedInputsProduceIdenticalDecision()
    {
        var first = Sc2OpeningProductionSchedulePlanner.Evaluate(100, true, 500, 269, 12);
        var second = Sc2OpeningProductionSchedulePlanner.Evaluate(100, true, 500, 269, 12);

        Assert.Equal(first, second);
    }
}
