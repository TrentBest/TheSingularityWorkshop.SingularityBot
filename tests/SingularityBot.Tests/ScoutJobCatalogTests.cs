using SingularityBot.Behavior;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ScoutJobCatalogTests
{
    [Fact]
    public void Open_PreservesOriginalOpeningFrameAndIdentity()
    {
        var catalog = new ScoutJobCatalog();
        var opened = catalog.Open("sector:bot:nw", "SectorSweep", new MapPoint(10, 20),
            ScoutJobSide.Bot, "NW", 100);
        var reopened = catalog.Open("sector:bot:nw", "SectorSweep", new MapPoint(10, 20),
            ScoutJobSide.Bot, "NW", 150);

        Assert.Equal(100u, reopened.OpenedAtGameLoop);
        Assert.Equal(opened.QueueOrder, reopened.QueueOrder);
        Assert.Single(catalog.Jobs);
    }

    [Fact]
    public void Open_UsesCatalogOwnedPriorityPolicyForJobKind()
    {
        var catalog = new ScoutJobCatalog();

        var search = catalog.Open("natural:1", "NaturalSearch",
            new MapPoint(20, 20), ScoutJobSide.Bot, "NW", 10,
            ScoutUnitCapability.Flyer);
        var expansion = catalog.Open("expansion:1", "ObservedExpansion",
            new MapPoint(30, 30), ScoutJobSide.Bot, "NW", 11,
            ScoutUnitCapability.Flyer);
        var opponent = catalog.Open("opponent:1", "OpponentStart",
            new MapPoint(90, 90), ScoutJobSide.Opponent, "SE", 12,
            ScoutUnitCapability.Flyer | ScoutUnitCapability.Overseer);

        Assert.Equal(90, search.Priority);
        Assert.Equal(110, expansion.Priority);
        Assert.Equal(130, opponent.Priority);
    }

    [Fact]
    public void CachedIndexesRefreshAfterScoutJobLifecycleChanges()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("low", "SectorSweep", new MapPoint(10, 10),
            ScoutJobSide.Bot, "NW", 10);
        catalog.Open("high", "ObservedExpansion", new MapPoint(20, 20),
            ScoutJobSide.Bot, "NW", 11);
        var scout = new ScoutUnitProfile(7, new MapPoint(0, 0),
            ScoutUnitCapability.Flyer, "NW");

        Assert.Equal("high", Assert.Single(
            catalog.HighestPriority(ScoutJobScope.BotSide, scout)).Id);

        Assert.True(catalog.Reserve("high", 7));
        Assert.Equal(ScoutJobState.Reserved,
            Assert.Single(catalog.Jobs.Where(job => job.Id == "high")).State);
        Assert.Equal("low", Assert.Single(
            catalog.HighestPriority(ScoutJobScope.BotSide, scout)).Id);

        Assert.True(catalog.Begin("high", 7));
        Assert.Equal(ScoutJobState.InProgress,
            Assert.Single(catalog.Jobs.Where(job => job.Id == "high")).State);

        Assert.True(catalog.Complete("high", 20));
        Assert.Equal("low", Assert.Single(
            catalog.HighestPriority(ScoutJobScope.BotSide, scout)).Id);

        Assert.True(catalog.ReopenForVerification("high", 30));
        Assert.Equal("high", Assert.Single(
            catalog.HighestPriority(ScoutJobScope.BotSide, scout)).Id);
    }

    [Fact]
    public void Defer_KeepsJobAndMovesItBehindEqualPriorityWork()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("a", "SectorSweep", new MapPoint(10, 10), ScoutJobSide.Bot, "NW", 10);
        catalog.Open("b", "SectorSweep", new MapPoint(20, 20), ScoutJobSide.Bot, "NW", 11);
        var scout = new ScoutUnitProfile(1, new MapPoint(0, 0),
            ScoutUnitCapability.Flyer, "NW");

        Assert.True(catalog.Defer("a"));

        var first = Assert.Single(catalog.HighestPriority(ScoutJobScope.BotSide, scout));
        Assert.Equal("b", first.Id);
        Assert.Contains(catalog.Jobs, job => job.Id == "a" && job.OpenedAtGameLoop == 10);
    }

    [Fact]
    public void OpponentStartJobs_RequireExplicitOverseerCapability()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("enemy:start", "OpponentStart", new MapPoint(90, 90),
            ScoutJobSide.Opponent, "SE", 5,
            ScoutUnitCapability.Flyer | ScoutUnitCapability.Overseer);
        var overlord = new ScoutUnitProfile(1, new MapPoint(10, 10),
            ScoutUnitCapability.Flyer, "NW");
        var overseer = new ScoutUnitProfile(2, new MapPoint(10, 10),
            ScoutUnitCapability.Flyer | ScoutUnitCapability.Overseer, "NW");

        Assert.Empty(catalog.HighestPriority(ScoutJobScope.OpponentsSide, overlord));
        Assert.Equal("enemy:start",
            Assert.Single(catalog.HighestPriority(ScoutJobScope.OpponentsSide, overseer)).Id);
    }

    [Fact]
    public void ScopeAndUnitCapabilities_FilterTheSamePersistentCatalog()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("bot:nw:perch", "OverlordPerch", new MapPoint(20, 20),
            ScoutJobSide.Bot, "NW", 5, ScoutUnitCapability.Flyer);
        catalog.Open("bot:se:choke", "Chokepoint", new MapPoint(80, 20),
            ScoutJobSide.Bot, "SE", 5, ScoutUnitCapability.Ground);
        var flyer = new ScoutUnitProfile(1, new MapPoint(10, 10),
            ScoutUnitCapability.Flyer, "NW");

        Assert.Equal("bot:nw:perch",
            Assert.Single(catalog.HighestPriority(ScoutJobScope.StartQuadrant, flyer)).Id);
        Assert.Equal("bot:nw:perch",
            Assert.Single(catalog.HighestPriority(ScoutJobScope.BotSide, flyer)).Id);
        Assert.Equal(2, catalog.Jobs.Count);
    }

    [Fact]
    public void CompletionRetainsJobAndReverificationKeepsItsOpeningFrame()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("tower:1", "TowerObservation", new MapPoint(40, 40),
            ScoutJobSide.Neutral, "Center", 25);

        Assert.True(catalog.Complete("tower:1", 90));
        Assert.True(catalog.ReopenForVerification("tower:1", 120));

        var job = Assert.Single(catalog.Jobs);
        Assert.Equal(25u, job.OpenedAtGameLoop);
        Assert.Equal(120u, job.LastVerifiedGameLoop);
        Assert.Equal(ScoutJobState.Available, job.State);
    }
    [Fact]
    public void Reserve_IsExclusiveAndCannotBeStolenOrReopenedAfterDispatch()
    {
        var catalog = new ScoutJobCatalog();
        catalog.Open("sector:1", "SectorSweep", new MapPoint(10, 20),
            ScoutJobSide.Bot, "NW", 1);

        Assert.True(catalog.Reserve("sector:1", 7));
        Assert.True(catalog.Reserve("sector:1", 7)); // idempotent for owner
        Assert.False(catalog.Reserve("sector:1", 8));

        var reserved = Assert.Single(catalog.Jobs);
        Assert.Equal(ScoutJobState.Reserved, reserved.State);
        Assert.Equal(7ul, reserved.AssignedUnitTag);

        Assert.True(catalog.Begin("sector:1", 7));
        Assert.False(catalog.Reserve("sector:1", 7));
        Assert.False(catalog.Reserve("sector:1", 8));

        var inProgress = Assert.Single(catalog.Jobs);
        Assert.Equal(ScoutJobState.InProgress, inProgress.State);
        Assert.Equal(7ul, inProgress.AssignedUnitTag);
    }

}
