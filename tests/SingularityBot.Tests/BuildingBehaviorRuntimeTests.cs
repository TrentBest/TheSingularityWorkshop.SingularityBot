using SingularityBot.Behavior;
using SingularityBot.Observation;
using TheSingularityWorkshop.FSM_API;
using Xunit;

namespace SingularityBot.Tests;

public sealed class BuildingBehaviorRuntimeTests
{
    [Fact]
    public void EveryBuildingGetsStableMatchLocalIdentityAndLifecycleFsm()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var first = Depot(1001, "SupplyDepot", 0.5f);
        var second = Depot(1002, "SupplyDepot", 1f);

        runtime.Reconcile(Observation(10, first, second), Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();

        Assert.Equal("SupplyDepot 1", runtime.Buildings.Single(item => item.UnitTag == 1001).BuildingId);
        Assert.Equal("SupplyDepot 2", runtime.Buildings.Single(item => item.UnitTag == 1002).BuildingId);
        Assert.Equal("UnderConstruction", runtime.Buildings.Single(item => item.UnitTag == 1001).LifecycleState);
        Assert.Equal("Operational", runtime.Buildings.Single(item => item.UnitTag == 1002).LifecycleState);

        var events = runtime.DrainEvents();
        var completed = Assert.Single(events.Where(item => item.Kind == BuildingEventKind.Operational));
        Assert.Equal(1002UL, completed.BuildingTag);
        Assert.Contains(events, item =>
            item.Kind == BuildingEventKind.LowerSupplyDepot && item.BuildingTag == 1002);

        runtime.Clear();
    }

    [Fact]
    public void BuildingLifecycleReturnsItsBuilderOnlyWhenOperational()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var jobs = new BuildJobRuntime();
        var job = jobs.Create("SupplyDepot", 10, workerTag: 77);
        job.ObserveResult(2001, 0.5f, 11);
        var runtime = new BuildingBehaviorRuntime();
        var observedEvents = new List<BuildingEvent>();
        runtime.EventRaised += observedEvents.Add;

        runtime.Reconcile(Observation(11, Depot(2001, "SupplyDepot", 0.5f)),
            jobs.Jobs, _ => false);
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        Assert.Empty(runtime.DrainEvents());

        runtime.Reconcile(Observation(12, Depot(2001, "SupplyDepot", 1f)),
            jobs.Jobs, _ => false);
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();

        var events = runtime.DrainEvents();
        var completed = Assert.Single(events.Where(item => item.Kind == BuildingEventKind.Operational));
        Assert.Equal(77UL, completed.BuilderWorkerTag);
        Assert.Contains(events, item =>
            item.Kind == BuildingEventKind.LowerSupplyDepot && item.BuildingTag == 2001);
        Assert.Equal("Operational", Assert.Single(runtime.Buildings).LifecycleState);
        Assert.Contains(observedEvents, item => item.Kind == BuildingEventKind.Operational &&
            item.BuildingTag == 2001);

        runtime.Clear();
        jobs.Clear();
    }

    [Fact]
    public void OperationalBuilderReleaseEventIsEmittedExactlyOnceAcrossRepeatedObservations()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var jobs = new BuildJobRuntime();
        var job = jobs.Create("SupplyDepot", 10, workerTag: 77);
        job.ObserveResult(2002, 1f, 11);
        var runtime = new BuildingBehaviorRuntime();

        runtime.Reconcile(Observation(12, Depot(2002, "SupplyDepot", 1f)), jobs.Jobs, _ => false);
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();

        var firstDrain = runtime.DrainEvents();
        var operational = Assert.Single(firstDrain.Where(item => item.Kind == BuildingEventKind.Operational));
        Assert.Equal(77UL, operational.BuilderWorkerTag);

        runtime.Reconcile(Observation(13, Depot(2002, "SupplyDepot", 1f)), jobs.Jobs, _ => false);
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();
        runtime.UpdateLifecycle();

        Assert.DoesNotContain(runtime.DrainEvents(),
            item => item.Kind == BuildingEventKind.Operational);

        runtime.Clear();
        jobs.Clear();
    }

    [Fact]
    public void BuildingActivityDistinguishesProductionFromResearch()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var techLab = Depot(3001, "BarracksTechLab", 1f) with
        {
            Orders = new[] { new UnitOrderObservationFacts(501, null, null, null) }
        };
        var barracks = Depot(3002, "Barracks", 1f) with
        {
            Orders = new[] { new UnitOrderObservationFacts(502, null, null, null) }
        };
        runtime.Reconcile(Observation(20, techLab, barracks), Array.Empty<BuildJobContext>(),
            id => id == 501);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        var researchBuilding = runtime.Buildings.Single(item => item.UnitTag == 3001);
        Assert.Equal("Researching", researchBuilding.ActivityState);
        Assert.Equal("NotProductionCapable", researchBuilding.ProductionState);
        Assert.Equal("Researching", researchBuilding.ResearchState);

        var productionBuilding = runtime.Buildings.Single(item => item.UnitTag == 3002);
        Assert.Equal("Producing", productionBuilding.ActivityState);
        Assert.Equal("Producing", productionBuilding.ProductionState);
        Assert.Equal("NotResearchCapable", productionBuilding.ResearchState);

        runtime.Clear();
    }

    [Fact]
    public void SupplyDepotConstructionTimingFsmDispatchesWorkerAtEstimatedWindow()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        runtime.Reconcile(Observation(10, Depot(7001, "SupplyDepot", 0.5f)),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        var estimate = new WorkerArrivalEstimate(77, 10, 1, 22, 32, false);
        Assert.True(runtime.ScheduleNextConstructionFromDepot(
            7001, estimate, targetX: 20, targetY: 30,
            targetCompletionGameLoop: 52));

        runtime.Reconcile(Observation(29, Depot(7001, "SupplyDepot", 0.5f) with { GameLoop = 29 }),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.DoesNotContain(runtime.DrainEvents(),
            item => item.Kind == BuildingEventKind.ConstructionDispatchReady);
        Assert.Equal("WaitingForDispatchWindow", Assert.Single(runtime.Buildings).ConstructionTimingState);

        runtime.Reconcile(Observation(30, Depot(7001, "SupplyDepot", 0.5f) with { GameLoop = 30 }),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        var dispatch = Assert.Single(runtime.DrainEvents()
            .Where(item => item.Kind == BuildingEventKind.ConstructionDispatchReady));
        Assert.Equal(77UL, dispatch.BuilderWorkerTag);
        Assert.Equal(20f, dispatch.TargetX);
        Assert.Equal(30f, dispatch.TargetY);
        Assert.True(runtime.MarkConstructionWorkerDispatched(7001));

        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("WorkerEnRoute", Assert.Single(runtime.Buildings).ConstructionTimingState);
        Assert.True(runtime.MarkConstructionTargetCompleted(7001));
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Complete", Assert.Single(runtime.Buildings).ConstructionTimingState);
        runtime.Clear();
    }

    [Fact]
    public void BuildingLifecycleEmitsDamageAndDestroyedEvents()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        runtime.Reconcile(Observation(10, Depot(7101, "SupplyDepot", 1f)),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateLifecycle();
        runtime.DrainEvents();

        var damaged = Depot(7101, "SupplyDepot", 1f) with { GameLoop = 11, Health = 350 };
        runtime.Reconcile(Observation(11, damaged), Array.Empty<BuildJobContext>(), _ => false);
        var damageEvent = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.Damaged, damageEvent.Kind);
        Assert.Equal(400f, damageEvent.PreviousHealth);
        Assert.Equal(350f, damageEvent.CurrentHealth);

        Assert.True(runtime.Remove(7101));
        var destroyed = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.Destroyed, destroyed.Kind);
        Assert.Equal(0f, destroyed.CurrentHealth);
        runtime.Clear();
    }

    [Fact]
    public void TownHallOrbitalUpgradeIsAnFsmDecisionAndHonorsTheConstructionArea()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var commandCenter = Depot(5001, "CommandCenter", 1f);
        var barracks = Depot(5002, "Barracks", 1f);
        var depot = Depot(5003, "SupplyDepot", 1f);

        runtime.Reconcile(Observation(40, commandCenter, barracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("UpgradeReady", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);

        runtime.ConfigureDesignatedCommandCenterConstructionArea(10, 10, 3);
        runtime.Reconcile(Observation(41, commandCenter, barracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("WaitingForPrerequisites", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);
        Assert.Equal("StreamingCommandCenters", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallExpansionState);

        runtime.ClearDesignatedCommandCenterConstructionArea();
        var scvProducing = commandCenter with
        {
            GameLoop = 42,
            Orders = new[] { new UnitOrderObservationFacts(100, null, null, null) }
        };
        runtime.Reconcile(Observation(42, scvProducing, barracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("WaitingForPrerequisites", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);
        Assert.Equal("Waiting", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallExpansionState);

        runtime.Reconcile(Observation(43, commandCenter with { GameLoop = 43 }, barracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("UpgradeReady", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);

        // A second completed Barracks must not invalidate Orbital tech.
        // The SC2 prerequisite is at least one completed Barracks, not exactly one.
        var secondBarracks = Depot(5004, "Barracks", 1f);
        runtime.Reconcile(Observation(431, commandCenter with { GameLoop = 431 }, barracks, secondBarracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("UpgradeReady", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);

        var upgradeOrder = commandCenter with
        {
            GameLoop = 44,
            Orders = new[] { new UnitOrderObservationFacts(5600, null, null, null) }
        };
        runtime.Reconcile(Observation(44, upgradeOrder, barracks, secondBarracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Upgrading", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);

        var orbital = Depot(5001, "OrbitalCommand", 1f) with { GameLoop = 45 };
        runtime.Reconcile(Observation(45, orbital, barracks, depot),
            Array.Empty<BuildJobContext>(), _ => false, scvTrainAbilityId: 100, orbitalUpgradeAbilityId: 5600);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Orbital", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).TownHallUpgradeState);
        Assert.Equal("CommandCenter 1", Assert.Single(runtime.Buildings.Where(item => item.UnitTag == 5001)).BuildingId);

        runtime.Clear();
    }

    [Fact]
    public void OrbitalScanIsRequestedByItsFsmAndCompletesOnEnergyEvidence()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var orbital = Depot(6001, "OrbitalCommand", 1f) with { Energy = 100 };

        runtime.Reconcile(Observation(50, orbital), Array.Empty<BuildJobContext>(), _ => false);
        Assert.True(runtime.RequestOrbitalScan(6001, 15, 16));
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        var scan = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.ScanRequested, scan.Kind);
        Assert.Equal(15f, scan.TargetX);
        Assert.Equal(16f, scan.TargetY);
        Assert.Contains(6001UL, runtime.ScanReservedOrbitalTags);

        Assert.True(runtime.MarkScanSubmitted(6001, 50));
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Empty(runtime.DrainEvents());

        var afterScan = orbital with { GameLoop = 51, Energy = 50 };
        runtime.Reconcile(Observation(51, afterScan), Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        Assert.DoesNotContain(6001UL, runtime.ScanReservedOrbitalTags);
        Assert.Equal("Idle", Assert.Single(runtime.Buildings).OrbitalScanState);
        runtime.Clear();
    }

    [Fact]
    public void BuildingThreatFsmTracksIndependentFiveAndTenUnitBands()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var depot = Depot(4050, "SupplyDepot", 1f);
        var enemy = new UnitObservationFacts(
            9050, 1, "Marine", 2, UnitAlliance.Enemy, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 18, 10, true, false, false,
            false, false, false, 30);

        runtime.Reconcile(Observation(30, depot, enemy), Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        var building = Assert.Single(runtime.Buildings);
        Assert.Equal("EnemyWithin10", building.ThreatState);

        enemy = enemy with { GameLoop = 31, PositionX = 14 };
        runtime.Reconcile(Observation(31, depot with { GameLoop = 31 }, enemy),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("EnemyWithin5", building.ThreatState);

        // Losing vision is not evidence that the threat has disappeared.
        runtime.Reconcile(Observation(32, depot with { GameLoop = 32 }),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Unobserved", building.ThreatState);
        Assert.Equal("Raised", building.AccessState);

        enemy = enemy with { GameLoop = 33, PositionX = 30 };
        runtime.Reconcile(Observation(33, depot with { GameLoop = 33 }, enemy),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Clear", building.ThreatState);
        Assert.Equal("Lowered", building.AccessState);

        runtime.Clear();
    }

    [Fact]
    public void FlyingEnemiesDoNotRaiseSupplyDepots()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var loweredDepot = Depot(4101, "SupplyDepotLowered", 1f);
        var flyingEnemy = new UnitObservationFacts(
            9101, 1, "Viking", 2, UnitAlliance.Enemy, UnitVisibility.Visible,
            125, 125, 0, 0, 1, 14, 10, true, false, false,
            true, false, false, 30);

        runtime.Reconcile(Observation(30, loweredDepot, flyingEnemy),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        Assert.Equal("Lowered", Assert.Single(runtime.Buildings).AccessState);
        Assert.Empty(runtime.DrainEvents());
        runtime.Clear();
    }

    [Fact]
    public void ExplicitDepotPassageOverridesEnemyThreatAndLowersTheDepot()
    {
        UnitBehaviorCatalog.Register();
        BuildingBehaviorRuntime.RegisterDefinitions();
        var runtime = new BuildingBehaviorRuntime();
        var raisedDepot = Depot(4001, "SupplyDepot", 1f);
        var enemy = new UnitObservationFacts(
            9001, 1, "Marine", 2, UnitAlliance.Enemy, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 14, 10, true, false, false,
            false, false, false, 30);
        runtime.Reconcile(Observation(30, raisedDepot, enemy), Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Raised", Assert.Single(runtime.Buildings).AccessState);
        var threatEvent = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.Threatened, threatEvent.Kind);

        Assert.True(runtime.RequestDepotPassage(4001));
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Lowered", Assert.Single(runtime.Buildings).AccessState);
        Assert.Equal("SupplyDepot 1", Assert.Single(runtime.Buildings).BuildingId);
        var lower = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.LowerSupplyDepot, lower.Kind);

        // The next SC2 observation confirms that the lower command took effect.
        runtime.Reconcile(Observation(31, Depot(4001, "SupplyDepotLowered", 1f), enemy),
            Array.Empty<BuildJobContext>(), _ => false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();

        runtime.RequestDepotPassage(4001, false);
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        runtime.UpdateActivityAndAccess();
        Assert.Equal("Raised", Assert.Single(runtime.Buildings).AccessState);
        var raise = Assert.Single(runtime.DrainEvents());
        Assert.Equal(BuildingEventKind.RaiseSupplyDepot, raise.Kind);

        runtime.Clear();
    }

    private static NormalizedObservation Observation(uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Depot(ulong tag, string kind, float progress) =>
        new(tag, 19, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            400, 400, 0, 0, progress, 10, 10, true, false, false,
            false, false, false, 10);
}
