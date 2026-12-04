using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ScoutingAdvisorTests
{
    [Fact]
    public void AssignsDistinctStrategicScoutJobsToEveryEligibleMarineAndNeverScvs()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var observation = Snapshot(
            Fact(1, "SCV", 10, 10, 1),
            Fact(2, "Marine", 12, 10, 1),
            Fact(3, "Marine", 13, 10, 1),
            Fact(4, "Marine", 14, 10, 1));

        var assignments = advisor.Plan(observation, map,
            new Dictionary<uint, CombatWeaponProfile>
            {
                [1] = new CombatWeaponProfile(5, 6)
            });

        Assert.Equal(new ulong[] { 2, 3, 4 }, assignments.Keys.OrderBy(tag => tag));
        Assert.Equal(3, assignments.Values.Distinct().Count());
        Assert.DoesNotContain(1UL, assignments.Keys);
    }

    [Fact]
    public void KeepsAnAssignmentUntilTheUnitReachesItsObjective()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var first = advisor.Plan(Snapshot(Fact(2, "Marine", 12, 10, 1)), map, weapons)[2];
        var repeated = advisor.Plan(Snapshot(Fact(2, "Marine", 12, 10, 1)), map, weapons)[2];
        Assert.Equal(first, repeated);

        var next = advisor.Plan(Snapshot(Fact(2, "Marine", first.X, first.Y, 1)), map, weapons)[2];
        Assert.NotEqual(first, next);
    }

    [Fact]
    public void PublishesAssignmentsAsOwnedScoutJobsAndWithdrawsStaleAssignments()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var board = new AdvisorJobBoard();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };

        var published = advisor.PublishJobs(
            Snapshot(Fact(2, "Marine", 12, 10, 1)), map, weapons, board);

        var posting = Assert.Single(published);
        Assert.Equal(StrategicJobKind.Scout, posting.Kind);
        Assert.Equal(StrategicJobSource.Advisor, posting.Source);
        Assert.Equal(nameof(AdvisorDomain.Intelligence), posting.Owner);
        Assert.Equal("2", posting.Constraints!["unitTag"]);
        Assert.Single(new StrategicPlanner().GetPlan(board, 100));

        var withdrawn = advisor.PublishJobs(Snapshot(), map, weapons, board);
        Assert.Empty(withdrawn);
        Assert.Empty(new StrategicPlanner().GetPlan(board, 101));
    }

    [Fact]
    public void DemotesAnAssignedObjectiveWhenAnyFriendlyVisionRevealsIt()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var scout = Snapshot(Fact(2, "Marine", 12, 10, 1));
        var first = advisor.Plan(scout, map, weapons)[2];

        // The scout has not travelled to the objective; another friendly unit
        // has revealed it, so it must leave the front of the scouting queue.
        var revealed = advisor.Plan(scout, map, weapons, VisibilityGrid(90, 90, 2))[2];

        Assert.NotEqual(first, revealed);
    }

    [Fact]
    public void DoesNotCompleteAnArrivedSampleUntilVisibilityConfirmsIt()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var hidden = VisibilityGrid(90, 90, 1);
        var visible = VisibilityGrid(90, 90, 2);

        var first = advisor.Plan(Snapshot(Fact(2, "Marine", 12, 10, 1)),
            map, weapons, hidden)[2];
        var stillAssigned = advisor.Plan(Snapshot(Fact(2, "Marine", first.X, first.Y, 1)),
            map, weapons, hidden)[2];
        Assert.Equal(first, stillAssigned);

        var next = advisor.Plan(Snapshot(Fact(2, "Marine", first.X, first.Y, 1)),
            map, weapons, visible)[2];
        Assert.NotEqual(first, next);
    }

    [Fact]
    public void SweepsNineObservationSamplesInOneSectorBeforeAdvancingToTheNext()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var visible = VisibilityGrid(90, 90, 2);
        var position = new MapPoint(12, 10);
        var firstSector = map.GetSector(map.Side.FriendlyStart).Id;

        for (var sample = 0; sample < 9; sample++)
        {
            var target = advisor.Plan(Snapshot(Fact(2, "Marine", position.X, position.Y, 1)),
                map, weapons, visible)[2];
            Assert.Equal(firstSector, map.GetSector(target).Id);
            position = target;
        }

        var nextSectorTarget = advisor.Plan(
            Snapshot(Fact(2, "Marine", position.X, position.Y, 1)),
            map, weapons, visible)[2];
        Assert.NotEqual(firstSector, map.GetSector(nextSectorTarget).Id);
    }

    [Fact]
    public void PrioritizesRemoteVisibleEnemyStructuresAsInvestigationJobs()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var board = new AdvisorJobBoard();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var observation = new NormalizedObservation(100, 1, new[]
        {
            Fact(2, "Marine", 12, 10, 1),
            new UnitObservationFacts(90, 900, "Bunker", 2, UnitAlliance.Enemy,
                UnitVisibility.Visible, 400, 400, 0, 0, 1, 45, 45, true,
                false, false, false, false, false, 100)
        }, new HashSet<ulong>());

        var postings = advisor.PublishJobs(observation, map, weapons, board,
            structureUnitTypeIds: new HashSet<uint> { 900 });

        var posting = Assert.Single(postings);
        Assert.Equal(100, posting.Priority);
        Assert.Equal("remote-enemy-structure-investigation", posting.Constraints!["objectiveType"]);
        Assert.Equal("2", posting.Constraints["unitTag"]);
        Assert.Equal("45,45", posting.Target);
    }

    [Fact]
    public void DoesNotTreatEnemyMainBaseStructuresAsRemoteInvestigationLeads()
    {
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90),
            new MapPoint(10, 10), new MapPoint(80, 80));
        var advisor = new ScoutingAdvisor();
        var weapons = new Dictionary<uint, CombatWeaponProfile>
        {
            [1] = new CombatWeaponProfile(5, 6)
        };
        var observation = new NormalizedObservation(100, 1, new[]
        {
            Fact(2, "Marine", 12, 10, 1),
            new UnitObservationFacts(90, 900, "Barracks", 2, UnitAlliance.Enemy,
                UnitVisibility.Visible, 1000, 1000, 0, 0, 1, 82, 80, true,
                false, false, false, false, false, 100)
        }, new HashSet<ulong>());

        var assignments = advisor.Plan(observation, map, weapons,
            structureUnitTypeIds: new HashSet<uint> { 900 });

        Assert.DoesNotContain(new MapPoint(82, 80), assignments.Values);
    }

    private static SpatialGridSnapshot VisibilityGrid(int width, int height, byte value) =>
        new(width, height, width, height,
            Enumerable.Repeat(value, width * height).ToArray());

    private static NormalizedObservation Snapshot(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(ulong tag, string kind, float x, float y, uint type) =>
        new(tag, type, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, x, y, true, false, false,
            false, false, false, 100);
}
