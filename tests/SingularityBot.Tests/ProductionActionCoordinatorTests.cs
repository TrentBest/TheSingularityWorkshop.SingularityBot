using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionActionCoordinatorTests
{
    [Fact]
    public void Prepare_AcceptsDeclaredAlternativeProducerSelectedByDemandProfile()
    {
        var profile = new Sc2RaceProductionProfile(
            "zerg.zergling.alternative.v1",
            Race.Zerg,
            "Zergling",
            "UnavailablePrimaryLarva",
            new[] { "SpawningPool" },
            false,
            "Alternative producer regression profile.")
        {
            UnitsPerOrder = 2,
            AdditionalProducerUnits = new[] { "Larva" }
        };
        using var coordinator = new ProductionActionCoordinator(
            new Sc2RaceProductionProfileCatalog(new[] { profile }),
            new ProductionProducerReservationLedger());

        var prepared = coordinator.TryPrepare(
            new ProductionIntent("alternative-larva", "Zergling", "Larva", 80, 2),
            profile.ModeId,
            Race.Zerg,
            GameData(),
            Observation(50, 10, 20, 71),
            new HashSet<ulong>(),
            ProductionActionOwnership.CoordinatorExclusive,
            null,
            out var translation,
            out var reason);

        Assert.True(prepared, reason);
        Assert.Single(translation.Actions);
        Assert.Equal(new ulong[] { 71 }, translation.ProducerTags);
        Assert.Equal(50u, coordinator.ReservedMinerals);
    }

    [Fact]
    public void Prepare_ReservesWholeMultiProducerBatchAndAggregatesPartialResults()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var intent = new ProductionIntent(
            "zerglings", "Zergling", "Larva", 80, 4);
        var prepared = coordinator.TryPrepare(
            intent,
            "zerg.zergling.v1",
            Race.Zerg,
            GameData(),
            Observation(100, 10, 20, 1, 2, 3),
            new HashSet<ulong>(),
            ownership: ProductionActionOwnership.CoordinatorExclusive,
            hasPositivePowerEvidence: null,
            out var translation,
            out var reason);

        Assert.True(prepared, reason);
        Assert.Empty(reason);
        Assert.Equal(2, translation.Actions.Count);
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.Equal(2f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(1));
        Assert.True(ledger.IsReserved(2));
        Assert.False(ResolveActionResultAndTick(coordinator, 
            "zerglings", 1, ProductionActionResultDisposition.Accepted));
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(MarkSubmittedAndTick(coordinator, "zerglings"));

        Assert.False(ResolveActionResultAndTick(coordinator, 
            "zerglings", 1, ProductionActionResultDisposition.Unknown));
        Assert.Equal(100u, coordinator.ReservedMinerals);

        Assert.True(ResolveActionResultAndTick(coordinator, 
            "zerglings", 1, ProductionActionResultDisposition.Accepted));
        Assert.True(ResolveActionResultAndTick(coordinator, 
            "zerglings", 2, ProductionActionResultDisposition.Rejected));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(1));
        Assert.False(ledger.IsReserved(2));
        Assert.Equal(
            ProductionActionBatchStatus.PartiallyResolved,
            Assert.Single(coordinator.Diagnostics).Status);

        Assert.True(ReconcileObservedProducerOrderAndTick(coordinator, "zerglings", 1));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(1));
        Assert.Equal(
            ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
    }

    [Fact]
    public void ResolveActionResult_ReleasesEveryShareInThreeProducerBatch()
    {
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("three-lings", "Zergling", "Larva", 80, 6),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(150, 10, 20, 1, 2, 3),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);

        Assert.Equal(3, translation.Actions.Count);
        Assert.Equal(150u, coordinator.ReservedMinerals);
        Assert.Equal(3f, coordinator.ReservedFood);
        Assert.True(MarkSubmittedAndTick(coordinator, "three-lings"));

        Assert.True(ResolveActionResultAndTick(coordinator, 
            "three-lings", 1, ProductionActionResultDisposition.Rejected));
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.Equal(2f, coordinator.ReservedFood);

        Assert.True(ResolveActionResultAndTick(coordinator, 
            "three-lings", 2, ProductionActionResultDisposition.Rejected));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);

        Assert.True(ResolveActionResultAndTick(coordinator, 
            "three-lings", 3, ProductionActionResultDisposition.Rejected));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0u, coordinator.ReservedVespene);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.Equal(
            ProductionActionBatchStatus.Rejected,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
    }

    [Fact]
    public void Prepare_SubtractsEarlierBatchReservationsFromSameFrameBudget()
    {
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());
        var observation = Observation(150, 10, 20, 1, 2, 3, 4);
        var first = new ProductionIntent("first", "Zergling", "Larva", 80, 4);
        var second = new ProductionIntent("second", "Zergling", "Larva", 70, 2);

        Assert.True(coordinator.TryPrepare(
            first, "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out var firstTranslation, out var firstReason), firstReason);
        Assert.Equal(2, firstTranslation.Actions.Count);
        Assert.True(coordinator.TryPrepare(
            second, "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out var secondTranslation, out var secondReason), secondReason);

        Assert.Single(secondTranslation.Actions);
        Assert.Equal(new ulong[] { 3 }, secondTranslation.ProducerTags);
        Assert.Equal(150u, coordinator.ReservedMinerals);
        Assert.Equal(3f, coordinator.ReservedFood);
    }

    [Fact]
    public void Prepare_FailsClosedForActiveOpenerWrongRaceAndBuildingLane()
    {
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());
        var observation = Observation(100, 10, 20, 1, 2, 3);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("opener", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.ActiveOpener, null, out _, out var openerReason));
        Assert.Contains("active opener", openerReason);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("wrong-race", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Terran, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out _, out var raceReason));
        Assert.Contains("requires race", raceReason);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("building", "Zergling", "Larva", 80, 2, Lane: ProductionLane.Buildings),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out _, out var buildingReason));
        Assert.Contains("Building-lane", buildingReason);
        Assert.Equal(ProductionActionBatchStatus.Blocked, coordinator.Diagnostics.Last().Status);
        Assert.Contains("Building-lane", coordinator.Diagnostics.Last().Diagnostic);
        Assert.Equal(0u, coordinator.ReservedMinerals);
    }


    [Fact]
    public void Prepare_RejectsWhileLegacyControllersStillOwnTheProductionLane()
    {
        var ledger = new ProductionProducerReservationLedger();
        var groupId = BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var baselineHandles = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId);

        var prepared = coordinator.TryPrepare(
            new ProductionIntent("legacy-owned", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 71),
            new HashSet<ulong>(), ProductionActionOwnership.LegacyControllers, null,
            out _, out var reason);

        Assert.False(prepared);
        Assert.Contains("Legacy production controllers", reason);
        Assert.False(ledger.IsReserved(71));
        Assert.Equal(baselineHandles, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
    }

    [Fact]
    public void ReconcileObservedOrder_ResolvesUnknownAcceptanceWithoutReleasingEarly()
    {
        var ledger = new ProductionProducerReservationLedger();
        var groupId = BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var baselineHandles = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("observed-ling", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 7),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);
        Assert.Equal(baselineHandles + 1, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.True(MarkSubmittedAndTick(coordinator, "observed-ling"));

        Assert.False(ResolveActionResultAndTick(coordinator, 
            "observed-ling", 7, ProductionActionResultDisposition.Unknown));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(7));

        Assert.False(coordinator.ReconcileObservedProducerOrder("observed-ling", 7, 9999));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(7));

        Assert.True(ReconcileObservedProducerOrderAndTick(coordinator, "observed-ling", 7));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(7));
        Assert.False(ReconcileObservedProducerOrderAndTick(coordinator, "observed-ling", 7));
        Assert.False(ResolveActionResultAndTick(coordinator, 
            "observed-ling", 7, ProductionActionResultDisposition.Accepted));
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
        Assert.Equal(baselineHandles, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
    }

    [Fact]
    public void ResultMayArriveAfterSubmissionBeforeTheNextProcessingGroupTick()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("early-result", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 61),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        // The host can receive an action result after OnFrame returns but before
        // the next frame advances ProductionProcessingGroup.
        Assert.True(coordinator.MarkSubmitted("early-result"));
        Assert.True(coordinator.ResolveActionResult(
            "early-result", 61, ProductionActionResultDisposition.Accepted));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(61));

        AdvanceProductionGroup(coordinator);
        AdvanceProductionGroup(coordinator);
        Assert.Equal(ProductionActionBatchStatus.AwaitingObservation,
            Assert.Single(coordinator.Diagnostics).Status);

        Assert.True(coordinator.ReconcileObservedProducerOrder("early-result", 61, 1343));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(61));
        AdvanceProductionGroup(coordinator);
        AdvanceProductionGroup(coordinator);
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void AcceptedAction_RejectsWrongObservedAbilityAndRetainsReservationUntilMatch()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("ability-match", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 63),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        Assert.True(coordinator.MarkSubmitted("ability-match"));
        Assert.True(coordinator.ResolveActionResult(
            "ability-match", 63, ProductionActionResultDisposition.Accepted));
        AdvanceProductionGroup(coordinator);
        AdvanceProductionGroup(coordinator);

        // An accepted command is not proof that the intended order was observed.
        // An unrelated order on the same producer must not release its reservation.
        Assert.False(coordinator.ReconcileObservedProducerOrder("ability-match", 63, 9999));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(63));
        Assert.Equal(ProductionActionBatchStatus.AwaitingObservation,
            Assert.Single(coordinator.Diagnostics).Status);

        Assert.True(coordinator.ReconcileObservedProducerOrder("ability-match", 63, 1343));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(63));
        AdvanceProductionGroup(coordinator);
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void ObservationMayArriveAfterSubmissionBeforeTheNextProcessingGroupTick()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("early-observation", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 62),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        Assert.True(coordinator.MarkSubmitted("early-observation"));
        Assert.True(coordinator.ReconcileObservedProducerOrder("early-observation", 62, 1343));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(62));

        AdvanceProductionGroup(coordinator);
        AdvanceProductionGroup(coordinator);
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void Diagnostics_AndNestedActionSnapshotsAreReadOnly()
    {
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("snapshot-ling", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 9),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        var diagnostics = coordinator.Diagnostics;
        var snapshot = Assert.Single(diagnostics);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ProductionActionBatchSnapshot>)diagnostics).Add(snapshot));
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ProductionActionItemSnapshot>)snapshot.Actions).Add(
                new ProductionActionItemSnapshot(99,
                    ProductionActionResultDisposition.Unknown, false)));

        Assert.Equal(1, coordinator.Diagnostics.Count);
        Assert.Single(coordinator.Diagnostics[0].Actions);
    }

    [Fact]
    public void ClearAndDisposeReleaseBatchHandlesAndBlockedPreflightCreatesNone()
    {
        var groupId = BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());
        var baselineHandles = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId);
        var observation = Observation(50, 10, 20, 31);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("blocked", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.ActiveOpener, null, out _, out _));
        Assert.Equal(baselineHandles, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("clear-me", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out _, out var reason), reason);
        Assert.Equal(baselineHandles + 1, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        coordinator.Clear();
        Assert.Equal(baselineHandles, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Empty(coordinator.Diagnostics);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("dispose-me", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out _, out reason), reason);
        Assert.Equal(baselineHandles + 1, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        coordinator.Dispose();
        Assert.Equal(baselineHandles, TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.Throws<ObjectDisposedException>(() => coordinator.TryPrepare(
            new ProductionIntent("after-dispose", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null, out _, out _));
    }

    private static bool MarkSubmittedAndTick(ProductionActionCoordinator coordinator, string stepId)
    {
        var result = coordinator.MarkSubmitted(stepId);
        if (result) AdvanceProductionGroup(coordinator);
        return result;
    }

    private static bool ResolveActionResultAndTick(
        ProductionActionCoordinator coordinator, string stepId, ulong producerTag,
        ProductionActionResultDisposition disposition)
    {
        var result = coordinator.ResolveActionResult(stepId, producerTag, disposition);
        if (result) AdvanceProductionGroup(coordinator);
        return result;
    }

    private static bool ReconcileObservedProducerOrderAndTick(
        ProductionActionCoordinator coordinator, string stepId, ulong producerTag)
    {
        var result = coordinator.ReconcileObservedProducerOrder(stepId, producerTag, 1343);
        if (result) AdvanceProductionGroup(coordinator);
        return result;
    }

    private static void AdvanceProductionGroup(ProductionActionCoordinator coordinator) =>
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);

    private static Sc2GameDataCatalog CoordinatorMarineGameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 21, Name = "Barracks"
        });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 48, Name = "Marine", AbilityId = 560,
            MineralCost = 50, FoodRequired = 1
        });
        data.Abilities.Add(new AbilityData { AbilityId = 560, LinkName = "TrainMarine" });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation CoordinatorMarineObservation(
        uint minerals, uint foodUsed, uint foodCap, params ulong[] barracksTags)
    {
        var units = barracksTags.Select(tag => new UnitObservationFacts(
            tag, 21, "Barracks", 1, UnitAlliance.Self, UnitVisibility.Visible,
            1000, 1000, 0, 0, 1f, 20, 20, true, false, false,
            false, false, false, 100)).ToArray();
        return new NormalizedObservation(100, 1, units, new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodUsed = foodUsed,
            FoodCap = foodCap
        };
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 151, Name = "Larva"
        });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 105, Name = "Zergling", AbilityId = 1343,
            MineralCost = 25, FoodRequired = 0.5f
        });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 89, Name = "SpawningPool", AbilityId = 1344,
            MineralCost = 200
        });
        data.Abilities.Add(new AbilityData
        {
            AbilityId = 1343,
            LinkName = "TrainZergling"
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Observation(
        uint minerals, uint foodUsed, uint foodCap, params ulong[] larvaTags)
    {
        var units = larvaTags.Select(tag => new UnitObservationFacts(
            tag, 151, "Larva", 1, UnitAlliance.Self, UnitVisibility.Visible,
            25, 25, 0, 0, 1f, 10, 10, true, false, false,
            false, false, false, 100)).ToList();
        units.Add(new UnitObservationFacts(
            100, 89, "SpawningPool", 1, UnitAlliance.Self, UnitVisibility.Visible,
            200, 200, 0, 0, 1f, 11, 10, true, false, false,
            false, false, false, 100));
        return new NormalizedObservation(100, 1, units, new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodUsed = foodUsed,
            FoodCap = foodCap
        };
    }

    [Fact]
    public void AcceptedBatchRetainsEveryReservationUntilEachProducerIsObserved()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("accepted-pair", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 11, 12),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.Equal(2, translation.Actions.Count);
        Assert.True(MarkSubmittedAndTick(coordinator, "accepted-pair"));

        Assert.True(ResolveActionResultAndTick(coordinator, 
            "accepted-pair", 11, ProductionActionResultDisposition.Accepted));
        Assert.True(ResolveActionResultAndTick(coordinator, 
            "accepted-pair", 12, ProductionActionResultDisposition.Accepted));
        var awaitingObservation = Assert.Single(coordinator.Diagnostics);
        Assert.Equal(ProductionActionBatchStatus.AwaitingObservation, awaitingObservation.Status);
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.Equal(2f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(11));
        Assert.True(ledger.IsReserved(12));

        Assert.True(ReconcileObservedProducerOrderAndTick(coordinator, "accepted-pair", 11));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(11));
        Assert.True(ledger.IsReserved(12));

        Assert.True(ReconcileObservedProducerOrderAndTick(coordinator, "accepted-pair", 12));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(12));
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
    }

    [Fact]
    public void ActionResultsRequireSubmissionAndAreIdempotentPerProducer()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("result-order", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 21),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        Assert.False(ResolveActionResultAndTick(coordinator, 
            "result-order", 21, ProductionActionResultDisposition.Accepted));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(21));

        Assert.True(MarkSubmittedAndTick(coordinator, "result-order"));
        Assert.True(ResolveActionResultAndTick(coordinator, 
            "result-order", 21, ProductionActionResultDisposition.Rejected));
        Assert.False(ResolveActionResultAndTick(coordinator, 
            "result-order", 21, ProductionActionResultDisposition.Rejected));
        Assert.False(ResolveActionResultAndTick(coordinator, 
            "result-order", 21, ProductionActionResultDisposition.Accepted));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(21));
        Assert.Equal(ProductionActionBatchStatus.Rejected,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
    }

    [Fact]
    public void RejectedAction_IgnoresLateObservationAndRetiresTerminalHandle()
    {
        var ledger = new ProductionProducerReservationLedger();
        var groupId = BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var baselineHandles = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("reject-late", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 41),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);
        Assert.Equal(baselineHandles + 1,
            TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.True(MarkSubmittedAndTick(coordinator, "reject-late"));

        Assert.True(ResolveActionResultAndTick(
            coordinator, "reject-late", 41, ProductionActionResultDisposition.Rejected));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(41));
        Assert.Equal(ProductionActionBatchStatus.Rejected,
            Assert.Single(coordinator.Diagnostics).Status);
        // FSM_API defers structural handle removal until the active update
        // boundary has completed; a subsequent group update drains that removal.
        AdvanceProductionGroup(coordinator);
        Assert.Equal(baselineHandles,
            TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));

        // A later order observation or duplicate callback cannot resurrect a
        // rejected producer or recreate the retired batch lifecycle.
        Assert.False(ReconcileObservedProducerOrderAndTick(coordinator, "reject-late", 41));
        Assert.False(ResolveActionResultAndTick(
            coordinator, "reject-late", 41, ProductionActionResultDisposition.Accepted));
        Assert.False(ResolveActionResultAndTick(
            coordinator, "reject-late", 41, ProductionActionResultDisposition.Rejected));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(baselineHandles,
            TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
    }

    [Fact]
    public void PartialBatch_RejectThenAcceptRetainsOnlyUnresolvedReservation()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("reverse-order", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 51, 52),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.Equal(2, translation.Actions.Count);
        Assert.True(MarkSubmittedAndTick(coordinator, "reverse-order"));

        Assert.True(ResolveActionResultAndTick(
            coordinator, "reverse-order", 52, ProductionActionResultDisposition.Rejected));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(52));
        Assert.True(ledger.IsReserved(51));

        Assert.True(ResolveActionResultAndTick(
            coordinator, "reverse-order", 51, ProductionActionResultDisposition.Accepted));
        Assert.Equal(ProductionActionBatchStatus.PartiallyResolved,
            Assert.Single(coordinator.Diagnostics).Status);
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(51));

        Assert.True(ReconcileObservedProducerOrderAndTick(coordinator, "reverse-order", 51));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(51));
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
        AdvanceProductionGroup(coordinator);
    }

    [Fact]
    public void CancelPreparedBatch_ReleasesOnlyItsReservationsAndAllowsStepIdReuse()
    {
        var ledger = new ProductionProducerReservationLedger();
        var groupId = BotFsmApi.Create.CreateProcessingGroup(UnitBehaviorCatalog.ProductionProcessingGroup);
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var baselineHandles = TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("cancel-one", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 71),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);
        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("keep-two", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 72),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out reason), reason);

        Assert.Equal(baselineHandles + 2,
            TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.True(coordinator.CancelPreparedBatch("cancel-one"));
        Assert.False(ledger.IsReserved(71));
        Assert.True(ledger.IsReserved(72));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(baselineHandles + 1,
            TheSingularityWorkshop.FSM_API.IntegerBacked.FsmApi.Runtime.GetHandleCount(groupId));
        Assert.Contains(coordinator.Diagnostics,
            snapshot => snapshot.StepId == "cancel-one" &&
                        snapshot.Status == ProductionActionBatchStatus.Cancelled);

        Assert.False(coordinator.CancelPreparedBatch("cancel-one"));
        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("cancel-one", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 73),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out reason), reason);
        Assert.True(ledger.IsReserved(73));
    }

    [Fact]
    public void CancelPreparedBatch_RefusesSubmittedBatch()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("already-submitted", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 74),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out _, out var reason), reason);

        Assert.True(coordinator.MarkSubmitted("already-submitted"));
        Assert.False(coordinator.CancelPreparedBatch("already-submitted"));
        Assert.True(ledger.IsReserved(74));
        Assert.Equal(50u, coordinator.ReservedMinerals);
    }

    [Fact]
    public void SubmissionRouter_UnregistersOnlyUnsubmittedStepRoutes()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("route-one", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 75),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var first, out var reason), reason);
        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("route-two", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 76),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var second, out reason), reason);

        Assert.True(router.RegisterPreparedBatch("route-one", first));
        Assert.True(router.RegisterPreparedBatch("route-two", second));
        Assert.Equal(2, router.PendingRouteCount);
        Assert.True(router.UnregisterPreparedBatch("route-one"));
        Assert.Equal(1, router.PendingRouteCount);
        Assert.False(router.UnregisterPreparedBatch("route-one"));
        Assert.True(router.UnregisterPreparedBatch("route-two"));
        Assert.Equal(0, router.PendingRouteCount);
    }

    [Fact]
    public void SubmissionRouter_CorrelatesPartialResultsAndRetainsMissingProducerReservations()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("partial-route", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 78, 79),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.Equal(2, translation.Actions.Count);
        Assert.True(router.RegisterPreparedBatch("partial-route", translation));
        Assert.True(router.MarkSubmitted("partial-route", coordinator));
        AdvanceProductionGroup(coordinator);

        var partialResponse = new ResponseAction();
        partialResponse.Result.Add(ActionResult.Success);
        Assert.Equal(1, router.ResolveActionResults(
            translation.Actions, partialResponse, coordinator));
        AdvanceProductionGroup(coordinator);

        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(78));
        Assert.True(ledger.IsReserved(79));
        // Both routes remain retained: the first is accepted but awaits
        // authoritative order observation; the second has no result yet.
        Assert.Equal(2, router.PendingRouteCount);

        // Replaying the same partial callback cannot resolve the first producer
        // twice, and the missing second result remains unresolved.
        Assert.Equal(0, router.ResolveActionResults(
            translation.Actions, partialResponse, coordinator));
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(79));

        var completeResponse = new ResponseAction();
        completeResponse.Result.Add(ActionResult.Success);
        completeResponse.Result.Add(ActionResult.Success);
        Assert.Equal(1, router.ResolveActionResults(
            translation.Actions, completeResponse, coordinator));
        AdvanceProductionGroup(coordinator);

        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(78));
        Assert.True(ledger.IsReserved(79));
        Assert.Equal(2, router.PendingRouteCount);
    }

    [Fact]
    public void CoordinatorMarineHandoff_PreparedBatchIsOnlyNewMarineSubmission()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();
        var legacyController = new Sc2BarracksProductionController();
        var jobs = new BuildJobRuntime();
        var gameData = CoordinatorMarineGameData();
        var observation = CoordinatorMarineObservation(
            200, 10, 20, 100, 200, 300, 400);
        var intent = new ProductionIntent("marine-exclusive", "Marine", "Barracks", 80, 2);

        Assert.True(coordinator.TryPrepare(
            intent, "terran.marine.v1", Race.Terran, gameData, observation,
            new HashSet<ulong> { 100 },
            ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.Equal(new ulong[] { 200, 300 }, translation.ProducerTags);
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(router.RegisterPreparedBatch(intent.StepId, translation));

        // Without lane ownership, a fourth secondary Barracks would still be
        // affordable after accounting for the coordinator's reservation.
        var legacyControlJobs = new BuildJobRuntime();
        var legacyControl = new Sc2BarracksProductionController();
        var wouldHaveSubmitted = legacyControl.TryCreateMarineTrainingAction(
            observation, gameData, legacyControlJobs, coordinator.ReservedMinerals,
            excludedProducerTags: translation.ProducerTags.ToHashSet());
        Assert.NotNull(wouldHaveSubmitted);
        Assert.Equal(new ulong[] { 400 }, wouldHaveSubmitted.ActionRaw.UnitCommand.UnitTags);
        legacyControlJobs.Clear();

        // The actual frame path suppresses all new legacy Marine submissions
        // while the coordinator owns this intent lane.
        var legacyAction = legacyController.TryCreateMarineTrainingAction(
            observation, gameData, jobs, coordinator.ReservedMinerals,
            excludedProducerTags: translation.ProducerTags.ToHashSet(),
            suppressNewMarineSubmission: true);
        Assert.Null(legacyAction);
        Assert.Empty(jobs.Jobs);
        Assert.True(router.MarkSubmitted(intent.StepId, coordinator));

        var outgoingMarineActions = translation.Actions.ToArray();
        Assert.Equal(2, outgoingMarineActions.Length);
        Assert.Equal(
            new ulong[] { 200, 300 },
            outgoingMarineActions.SelectMany(action => action.ActionRaw.UnitCommand.UnitTags));
        Assert.True(ledger.IsReserved(200));
        Assert.True(ledger.IsReserved(300));
        Assert.False(ledger.IsReserved(400));
        jobs.Clear();
    }

    [Fact]
    public void SubmissionRouter_RefusesToUnregisterSubmittedRoutes()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("submitted-route", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 77),
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(router.RegisterPreparedBatch("submitted-route", translation));
        Assert.True(router.MarkSubmitted("submitted-route", coordinator));
        Assert.False(router.UnregisterPreparedBatch("submitted-route"));
        Assert.Equal(1, router.PendingRouteCount);
        Assert.True(ledger.IsReserved(77));
    }

}
