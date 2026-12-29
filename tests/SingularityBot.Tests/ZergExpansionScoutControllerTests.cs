using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;
namespace SingularityBot.Tests;
public sealed class ZergExpansionScoutControllerTests
{
    [Fact]
    public void Advance_MaterializesMapScoutJobsIncrementallyAcrossFrames()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(Unit(1, "Hatchery", 10, 10, 1500, 1500));

        controller.Advance(observation, Map());
        var afterFirstFrame = controller.Catalog.Jobs.Count;
        controller.Advance(observation, Map());
        var afterSecondFrame = controller.Catalog.Jobs.Count;

        // The two opening checkpoints are created immediately; the static
        // map queue contributes only one additional job on each frame.
        Assert.Equal(3, afterFirstFrame);
        Assert.Equal(4, afterSecondFrame);
    }

    [Fact]
    public void Advance_MovesFirstOverlordImmediatelyToStartCorridorSectorCenter()
    {
        var controller=new ZergExpansionScoutController(16);
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),
            Mineral(100,16,8),Mineral(101,17,8),Mineral(102,18,8),Mineral(103,19,8),
            Mineral(200,34,19),Mineral(201,35,19),Mineral(202,36,19),Mineral(203,37,19),
            Unit(3,"Overlord",12,12,200,200));
        var action=Assert.Single(controller.Advance(observation,Map())).ActionRaw.UnitCommand;
        Assert.Equal(16,action.AbilityId); Assert.Equal(3ul,Assert.Single(action.UnitTags));
        Assert.Equal(50f, action.TargetWorldSpacePos.X);
        Assert.Equal(50f, action.TargetWorldSpacePos.Y);
    }


    [Fact]
    public void Advance_CompletesOpeningSectorCheckpointWhenFirstOverlordArrives()
    {
        var controller = new ZergExpansionScoutController(16);
        var initial = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));
        var firstMove = Assert.Single(controller.Advance(initial, Map())).ActionRaw.UnitCommand;

        var arrival = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 50, 50, 200, 200));
        var nextMove = Assert.Single(controller.Advance(arrival, Map())).ActionRaw.UnitCommand;

        var transit = Assert.Single(controller.Catalog.Jobs.Where(job => job.Kind == "OpeningTransit"));
        var sector = Assert.Single(controller.Catalog.Jobs.Where(job => job.Kind == "OpeningSectorSweep"));
        Assert.Equal(ScoutJobState.Completed, transit.State);
        Assert.Equal(ScoutJobState.Completed, sector.State);
        Assert.NotEqual(firstMove.TargetWorldSpacePos.X, nextMove.TargetWorldSpacePos.X);
        Assert.NotEqual(firstMove.TargetWorldSpacePos.Y, nextMove.TargetWorldSpacePos.Y);
    }

    [Fact]
    public void Advance_UsesNearestNaturalEvenWhenEnemyStartIsUnresolved()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(3, "Overlord", 12, 12, 200, 200));
        var unresolvedMap = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(new MapPoint(10, 10),
                new[] { new StartLocationCandidate("start-b", new MapPoint(90, 90)) }));

        var action = Assert.Single(controller.Advance(observation, unresolvedMap)).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(3ul, Assert.Single(action.UnitTags));
        Assert.True(action.TargetWorldSpacePos.X > 10);
    }

    [Fact]
    public void Advance_AssignsTwoOverlordsToDistinctMineralLineSites()
    {
        var controller = new ZergExpansionScoutController(16);
        var firstObservation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19), Mineral(102, 36, 19), Mineral(103, 37, 19),
            Mineral(200, 54, 39), Mineral(201, 55, 39), Mineral(202, 56, 39), Mineral(203, 57, 39),
            Unit(3, "Overlord", 12, 12, 200, 200),
            Unit(4, "Overlord", 13, 13, 200, 200));

        var firstAction = Assert.Single(controller.Advance(firstObservation, Map())).ActionRaw.UnitCommand;
        Assert.Equal(3ul, Assert.Single(firstAction.UnitTags));

        var firstTargetX = firstAction.TargetWorldSpacePos.X;
        var firstTargetY = firstAction.TargetWorldSpacePos.Y;
        var firstOverlordWithOrder = Unit(3, "Overlord", 12, 12, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, firstTargetX, firstTargetY) }
        };
        var secondObservation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19), Mineral(102, 36, 19), Mineral(103, 37, 19),
            Mineral(200, 54, 39), Mineral(201, 55, 39), Mineral(202, 56, 39), Mineral(203, 57, 39),
            firstOverlordWithOrder,
            Unit(4, "Overlord", 13, 13, 200, 200));

        var secondAction = Assert.Single(controller.Advance(secondObservation, Map())).ActionRaw.UnitCommand;
        Assert.Equal(4ul, Assert.Single(secondAction.UnitTags));
        var separation = MathF.Sqrt(
            MathF.Pow(secondAction.TargetWorldSpacePos.X - firstTargetX, 2) +
            MathF.Pow(secondAction.TargetWorldSpacePos.Y - firstTargetY, 2));
        Assert.True(separation > 10f, $"Expected scouts to target distinct mineral-line sites, got {separation:F1} units apart.");
    }

    [Fact]
    public void Advance_DoesNotUseOverlordCountAsAScoutingGate()
    {
        var controller = new ZergExpansionScoutController(16);
        var firstOverlord = Unit(3, "Overlord", 12, 12, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 29, 17) }
        };
        var secondOverlord = Unit(4, "Overlord", 13, 13, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 28, 16) }
        };
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19),
            firstOverlord,
            secondOverlord,
            Unit(5, "Overlord", 14, 14, 200, 200));

        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(5ul, Assert.Single(action.UnitTags));
    }

    [Fact]
    public void Advance_FirstOverlordUsesTheCentralStartCorridorBeforeOpponentSide()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));

        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;
        var target = new MapPoint(action.TargetWorldSpacePos.X, action.TargetWorldSpacePos.Y);

        Assert.NotEqual(MapSide.Enemy, Map().Side!.Assess(target));
    }

    [Fact]
    public void Advance_ThirdOverlordScoutsOpponentSideWithoutEnemyExpansionOwnership()
    {
        var controller = new ZergExpansionScoutController(16);
        var first = Unit(3, "Overlord", 12, 12, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 20, 20) }
        };
        var second = Unit(4, "Overlord", 13, 13, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 30, 30) }
        };
        var firstTwo = Observation(Unit(1, "Hatchery", 10, 10, 1500, 1500), first, second);
        for (var frame = 0; frame < 20; frame++)
            controller.Advance(firstTwo, Map());

        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            first, second, Unit(5, "Overlord", 75, 75, 200, 200));
        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;
        var target = new MapPoint(action.TargetWorldSpacePos.X, action.TargetWorldSpacePos.Y);

        Assert.Equal(5ul, Assert.Single(action.UnitTags));
        Assert.Equal(MapSide.Enemy, Map().Side!.Assess(target));
    }
    [Fact]
    public void Advance_ThirdOverlordUsesOpponentCandidateAxisBeforeEnemyStartIsResolved()
    {
        var controller = new ZergExpansionScoutController(16);
        var unresolvedMap = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(new MapPoint(10, 10),
                new[] { new StartLocationCandidate("possible-enemy", new MapPoint(90, 90)) }));
        var first = Unit(3, "Overlord", 12, 12, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 20, 20) }
        };
        var second = Unit(4, "Overlord", 13, 13, 200, 200) with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(16, null, 30, 30) }
        };
        var firstTwo = Observation(Unit(1, "Hatchery", 10, 10, 1500, 1500), first, second);
        for (var frame = 0; frame < 20; frame++)
            controller.Advance(firstTwo, unresolvedMap);

        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            first, second, Unit(5, "Overlord", 75, 75, 200, 200));
        var action = Assert.Single(controller.Advance(observation, unresolvedMap)).ActionRaw.UnitCommand;
        var target = new MapPoint(action.TargetWorldSpacePos.X, action.TargetWorldSpacePos.Y);
        var candidateAxis = (new MapPoint(90, 90) - new MapPoint(10, 10)).Normalize();
        var midpoint = new MapPoint(50, 50);

        Assert.Equal(5ul, Assert.Single(action.UnitTags));
        Assert.True(MapPoint.Dot(target - midpoint, candidateAxis) > 0,
            "The third Overlord should scout beyond the midpoint toward the unresolved opponent candidate.");
    }

    [Fact]
    public void Advance_RetreatsDamagedOverlordToNearestCompletedBase()
    {
        var controller=new ZergExpansionScoutController(16);
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),
            Mineral(200,34,19),Mineral(201,35,19),Mineral(202,36,19),Mineral(203,37,19),
            Unit(3,"Overlord",40,40,40,200));
        var action=Assert.Single(controller.Advance(observation,Map())).ActionRaw.UnitCommand;
        Assert.Equal(16,action.AbilityId); Assert.Equal(3ul,Assert.Single(action.UnitTags));
        Assert.Equal(10,action.TargetWorldSpacePos.X); Assert.Equal(10,action.TargetWorldSpacePos.Y);
    }
    [Fact]
    public void Advance_UsesMapDerivedFirstNaturalSearchBeforeMineralLineIsVisible()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));

        Assert.Empty(controller.Advance(observation, null));
        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(3ul, Assert.Single(action.UnitTags));
        var target = new MapPoint(action.TargetWorldSpacePos.X, action.TargetWorldSpacePos.Y);
        Assert.True(target.DistanceTo(new MapPoint(10, 10)) > 8f);
        Assert.True(target.DistanceTo(Map().Center) < new MapPoint(10, 10).DistanceTo(Map().Center));
        Assert.NotEqual(MapSide.Enemy, Map().Side!.Assess(target));
    }

    [Fact]
    public void FindNaturalSearchCandidates_ScalesWithMapBoundsAndSpawnOrientation()
    {
        var map = new SpatialMap(
            new MapBounds(-20, -10, 180, 90),
            new MapSpawnState(new MapPoint(150, 70),
                new[] { new StartLocationCandidate("enemy", new MapPoint(-10, 0)) },
                resolvedEnemyStart: new MapPoint(-10, 0)));

        var candidates = ExpansionSitePlanner.FindNaturalSearchCandidates(map);

        Assert.Equal(4, candidates.Count);
        Assert.All(candidates, point => Assert.Equal(MapSide.Friendly, map.Side!.Assess(point)));
        Assert.True(candidates.Zip(candidates.Skip(1),
            (left, right) => right.DistanceTo(left) > 0).All(value => value));
        Assert.True(candidates[0].X < 150);
        Assert.True(candidates[0].Y < 70);
    }
    [Fact]
    public void Advance_UsesNearestNaturalWhenEnemyStartCannotBeResolved()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(200, 34, 19), Mineral(201, 35, 19),
            Mineral(202, 36, 19), Mineral(203, 37, 19),
            Unit(3, "Overlord", 12, 12, 200, 200));
        var unresolvedMap = new SpatialMap(
            new MapBounds(0, 0, 100, 100),
            new MapSpawnState(new MapPoint(10, 10),
                new[] { new StartLocationCandidate("start-a", new MapPoint(10, 10)),
                        new StartLocationCandidate("start-b", new MapPoint(90, 90)),
                        new StartLocationCandidate("start-c", new MapPoint(90, 10)) }));

        var command = Assert.Single(controller.Advance(observation, unresolvedMap)).ActionRaw.UnitCommand;
        Assert.Equal(16, command.AbilityId);
        Assert.Equal(3ul, Assert.Single(command.UnitTags));
        Assert.True(command.TargetWorldSpacePos.X > 10);
    }

    [Fact]
    public void Advance_KeepsMapJobsAndTheirOriginalOpeningFrameWhenResourcesBecomeVisible()
    {
        var controller = new ZergExpansionScoutController(16);
        var map = Map();
        var initial = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));

        Assert.Single(controller.Advance(initial, map));
        for (var frame = 0; frame < 20; frame++)
            controller.Advance(initial, map);
        var originalJobs = controller.Catalog.Jobs
            .Where(job => job.Kind == "NaturalSearch").ToArray();
        Assert.Equal(4, originalJobs.Length);
        Assert.All(originalJobs, job => Assert.Equal(100u, job.OpenedAtGameLoop));

        var later = new NormalizedObservation(200, 1, new[]
        {
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(3, "Overlord", 12, 12, 200, 200)
        }, new HashSet<ulong>());

        controller.Advance(later, map);

        foreach (var original in originalJobs)
        {
            var retained = Assert.Single(controller.Catalog.Jobs.Where(job => job.Id == original.Id));
            Assert.Equal(100u, retained.OpenedAtGameLoop);
        }
    }

    [Fact]
    public void MilitaryPreemption_SuspendsScoutJobsAndResumesThemAtQueueTail()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));

        Assert.Single(controller.Advance(observation, Map()));
        controller.OnActionResult(new ResponseAction { Result = { ActionResult.Success } });
        var assigned = Assert.Single(controller.Catalog.Jobs.Where(job =>
            job.State == ScoutJobState.InProgress));
        var originalQueueOrder = assigned.QueueOrder;

        controller.SuspendForPreemption();

        var suspended = Assert.Single(controller.Catalog.Jobs.Where(job => job.Id == assigned.Id));
        Assert.Equal(ScoutJobState.Suspended, suspended.State);
        Assert.Empty(controller.Advance(observation, Map()));

        controller.ResumeAfterPreemption();

        var resumed = Assert.Single(controller.Catalog.Jobs.Where(job => job.Id == assigned.Id));
        Assert.Equal(ScoutJobState.Available, resumed.State);
        Assert.True(resumed.QueueOrder > originalQueueOrder);
    }

    [Fact]
    public void Advance_SeedsSectorCheckpointsAndNaturalSearchAlongsideVisibleExpansionSites()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34, 19), Mineral(101, 35, 19),
            Mineral(102, 36, 19), Mineral(103, 37, 19),
            Unit(3, "Overlord", 12, 12, 200, 200));

        for (var frame = 0; frame < 20; frame++)
            controller.Advance(observation, Map());

        Assert.Equal(4, controller.Catalog.Jobs.Count(job => job.Kind == "NaturalSearch"));
        Assert.Equal(9, controller.Catalog.Jobs.Count(job => job.Kind == "SectorSweep"));
        Assert.NotEmpty(controller.Catalog.Jobs.Where(job => job.Kind == "ObservedExpansion"));
        Assert.All(controller.Catalog.Jobs.Where(job => job.Kind == "SectorSweep"),
            job => Assert.Equal(100u, job.OpenedAtGameLoop));
    }

    [Fact]
    public void Advance_LeavesOpponentStartJobsUnassignedToOverlords()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(3, "Overlord", 12, 12, 200, 200));

        for (var frame = 0; frame < 20; frame++)
            controller.Advance(observation, Map());

        var opponentJob = Assert.Single(controller.Catalog.Jobs.Where(job =>
            job.Kind == "OpponentStart"));
        Assert.Equal(ScoutJobSide.Opponent, opponentJob.Side);
        Assert.Equal(ScoutJobState.Available, opponentJob.State);
        Assert.Null(opponentJob.AssignedUnitTag);
        Assert.True(opponentJob.RequiredCapabilities.HasFlag(ScoutUnitCapability.Overseer));
    }

    [Fact]
    public void Advance_QuantizesObservedExpansionGeometryToItsStableJobIdentity()
    {
        var controller = new ZergExpansionScoutController(16);
        var map = Map();
        var first = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34.0f, 19), Mineral(101, 35.0f, 19),
            Mineral(102, 36.0f, 19), Mineral(103, 37.0f, 19),
            Unit(3, "Overlord", 12, 12, 200, 200));
        var slightlyShifted = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Mineral(100, 34.1f, 19), Mineral(101, 35.1f, 19),
            Mineral(102, 36.1f, 19), Mineral(103, 37.1f, 19),
            Unit(3, "Overlord", 12, 12, 200, 200));

        for (var frame = 0; frame < 20; frame++)
            controller.Advance(first, map);
        var original = Assert.Single(controller.Catalog.Jobs.Where(job =>
            job.Kind == "ObservedExpansion"));

        var shiftedAtLaterLoop = new NormalizedObservation(200, 1, slightlyShifted.Units, new HashSet<ulong>());
        var exception = Record.Exception(() => controller.Advance(shiftedAtLaterLoop, map));

        Assert.Null(exception);
        var retained = Assert.Single(controller.Catalog.Jobs.Where(job =>
            job.Kind == "ObservedExpansion"));
        Assert.Equal(original.Id, retained.Id);
        Assert.Equal(original.Target, retained.Target);
    }


    [Fact]
    public void Advance_AssignsZerglingOnlyToFriendlyGroundScoutJobs()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Zergling", 12, 12, 35, 35));

        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(7ul, Assert.Single(action.UnitTags));
        var assigned = Assert.Single(controller.Catalog.Jobs.Where(job =>
            job.AssignedUnitTag == 7));
        Assert.Contains(assigned.Kind, new[] { "NaturalSearch", "SectorSweep" });
        Assert.Contains(assigned.Side, new[] { ScoutJobSide.Bot, ScoutJobSide.Neutral });
        Assert.True(assigned.RequiredCapabilities.HasFlag(ScoutUnitCapability.Ground));
        Assert.DoesNotContain(assigned.Kind, new[] { "OpeningTransit", "OpeningSectorSweep", "OpponentStart" });
    }

    [Fact]
    public void Advance_RetreatsZerglingAtOrBelowHalfHealthAndRequeuesItsScoutJob()
    {
        var controller = new ZergExpansionScoutController(16);
        var observation = Observation(
            Unit(1, "Hatchery", 10, 10, 1500, 1500),
            Unit(7, "Zergling", 40, 40, 17, 35));

        var action = Assert.Single(controller.Advance(observation, Map())).ActionRaw.UnitCommand;

        Assert.Equal(16, action.AbilityId);
        Assert.Equal(7ul, Assert.Single(action.UnitTags));
        Assert.Equal(10f, action.TargetWorldSpacePos.X);
        Assert.Equal(10f, action.TargetWorldSpacePos.Y);
        Assert.DoesNotContain(controller.Catalog.Jobs, job =>
            job.AssignedUnitTag == 7 && job.State is ScoutJobState.Reserved or ScoutJobState.InProgress);
    }

    private static SpatialMap Map()=>new(new MapBounds(0,0,100,100),new MapPoint(10,10),new MapPoint(90,90));
    private static NormalizedObservation Observation(params UnitObservationFacts[] units)=>new(100,1,units,new HashSet<ulong>());
    private static UnitObservationFacts Mineral(ulong tag,float x,float y)=>Unit(tag,"MineralField750",x,y,0,0,UnitAlliance.Neutral);
    private static UnitObservationFacts Unit(ulong tag,string kind,float x,float y,float health,float healthMax,
        UnitAlliance alliance=UnitAlliance.Self)=>new(tag,1,kind,1,alliance,UnitVisibility.Visible,
        health,healthMax,0,0,1,x,y,true,false,false,false,false,false,100);
}
