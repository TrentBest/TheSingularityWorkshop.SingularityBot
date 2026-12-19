using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionActionCoordinatorTests
{
    [Fact]
    public void Prepare_ReservesWholeMultiProducerBatchAndAggregatesPartialResults()
    {
        var ledger = new ProductionProducerReservationLedger();
        var coordinator = new ProductionActionCoordinator(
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
            activeOpener: false,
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
        Assert.False(coordinator.ResolveActionResult(
            "zerglings", 1, ProductionActionResultDisposition.Accepted));
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(coordinator.MarkSubmitted("zerglings"));

        Assert.False(coordinator.ResolveActionResult(
            "zerglings", 1, ProductionActionResultDisposition.Unknown));
        Assert.Equal(100u, coordinator.ReservedMinerals);

        Assert.True(coordinator.ResolveActionResult(
            "zerglings", 1, ProductionActionResultDisposition.Accepted));
        Assert.True(coordinator.ResolveActionResult(
            "zerglings", 2, ProductionActionResultDisposition.Rejected));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(1));
        Assert.False(ledger.IsReserved(2));
        Assert.Equal(
            ProductionActionBatchStatus.PartiallyResolved,
            Assert.Single(coordinator.Diagnostics).Status);

        Assert.True(coordinator.ReconcileObservedProducerOrder("zerglings", 1));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(1));
        Assert.Equal(
            ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void ResolveActionResult_ReleasesEveryShareInThreeProducerBatch()
    {
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("three-lings", "Zergling", "Larva", 80, 6),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(150, 10, 20, 1, 2, 3),
            new HashSet<ulong>(), false, null,
            out var translation, out var reason), reason);

        Assert.Equal(3, translation.Actions.Count);
        Assert.Equal(150u, coordinator.ReservedMinerals);
        Assert.Equal(3f, coordinator.ReservedFood);
        Assert.True(coordinator.MarkSubmitted("three-lings"));

        Assert.True(coordinator.ResolveActionResult(
            "three-lings", 1, ProductionActionResultDisposition.Rejected));
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.Equal(2f, coordinator.ReservedFood);

        Assert.True(coordinator.ResolveActionResult(
            "three-lings", 2, ProductionActionResultDisposition.Rejected));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);

        Assert.True(coordinator.ResolveActionResult(
            "three-lings", 3, ProductionActionResultDisposition.Rejected));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0u, coordinator.ReservedVespene);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.Equal(
            ProductionActionBatchStatus.Rejected,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void Prepare_SubtractsEarlierBatchReservationsFromSameFrameBudget()
    {
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());
        var observation = Observation(150, 10, 20, 1, 2, 3, 4);
        var first = new ProductionIntent("first", "Zergling", "Larva", 80, 4);
        var second = new ProductionIntent("second", "Zergling", "Larva", 70, 2);

        Assert.True(coordinator.TryPrepare(
            first, "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), false, null, out var firstTranslation, out var firstReason), firstReason);
        Assert.Equal(2, firstTranslation.Actions.Count);
        Assert.True(coordinator.TryPrepare(
            second, "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), false, null, out var secondTranslation, out var secondReason), secondReason);

        Assert.Single(secondTranslation.Actions);
        Assert.Equal(new ulong[] { 3 }, secondTranslation.ProducerTags);
        Assert.Equal(150u, coordinator.ReservedMinerals);
        Assert.Equal(3f, coordinator.ReservedFood);
    }

    [Fact]
    public void Prepare_FailsClosedForActiveOpenerWrongRaceAndBuildingLane()
    {
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());
        var observation = Observation(100, 10, 20, 1, 2, 3);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("opener", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), true, null, out _, out var openerReason));
        Assert.Contains("active opener", openerReason);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("wrong-race", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Terran, GameData(), observation,
            new HashSet<ulong>(), false, null, out _, out var raceReason));
        Assert.Contains("requires race", raceReason);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("building", "Zergling", "Larva", 80, 2, Lane: ProductionLane.Buildings),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), false, null, out _, out var buildingReason));
        Assert.Contains("Building-lane", buildingReason);
        Assert.Equal(ProductionActionBatchStatus.Blocked, coordinator.Diagnostics.Last().Status);
        Assert.Contains("Building-lane", coordinator.Diagnostics.Last().Diagnostic);
        Assert.Equal(0u, coordinator.ReservedMinerals);
    }


    [Fact]
    public void ReconcileObservedOrder_ResolvesUnknownAcceptanceWithoutReleasingEarly()
    {
        var ledger = new ProductionProducerReservationLedger();
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("observed-ling", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 7),
            new HashSet<ulong>(), false, null,
            out _, out var reason), reason);
        Assert.True(coordinator.MarkSubmitted("observed-ling"));

        Assert.False(coordinator.ResolveActionResult(
            "observed-ling", 7, ProductionActionResultDisposition.Unknown));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(7));

        Assert.True(coordinator.ReconcileObservedProducerOrder("observed-ling", 7));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(7));
        Assert.False(coordinator.ReconcileObservedProducerOrder("observed-ling", 7));
        Assert.False(coordinator.ResolveActionResult(
            "observed-ling", 7, ProductionActionResultDisposition.Accepted));
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void Diagnostics_AndNestedActionSnapshotsAreReadOnly()
    {
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(),
            new ProductionProducerReservationLedger());

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("snapshot-ling", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 9),
            new HashSet<ulong>(), false, null,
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
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("accepted-pair", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(100, 10, 20, 11, 12),
            new HashSet<ulong>(), false, null,
            out var translation, out var reason), reason);
        Assert.Equal(2, translation.Actions.Count);
        Assert.True(coordinator.MarkSubmitted("accepted-pair"));

        Assert.True(coordinator.ResolveActionResult(
            "accepted-pair", 11, ProductionActionResultDisposition.Accepted));
        Assert.True(coordinator.ResolveActionResult(
            "accepted-pair", 12, ProductionActionResultDisposition.Accepted));
        var awaitingObservation = Assert.Single(coordinator.Diagnostics);
        Assert.Equal(ProductionActionBatchStatus.AwaitingObservation, awaitingObservation.Status);
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.Equal(2f, coordinator.ReservedFood);
        Assert.True(ledger.IsReserved(11));
        Assert.True(ledger.IsReserved(12));

        Assert.True(coordinator.ReconcileObservedProducerOrder("accepted-pair", 11));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(11));
        Assert.True(ledger.IsReserved(12));

        Assert.True(coordinator.ReconcileObservedProducerOrder("accepted-pair", 12));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0f, coordinator.ReservedFood);
        Assert.False(ledger.IsReserved(12));
        Assert.Equal(ProductionActionBatchStatus.Observed,
            Assert.Single(coordinator.Diagnostics).Status);
    }

    [Fact]
    public void ActionResultsRequireSubmissionAndAreIdempotentPerProducer()
    {
        var ledger = new ProductionProducerReservationLedger();
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("result-order", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(),
            Observation(50, 10, 20, 21),
            new HashSet<ulong>(), false, null,
            out _, out var reason), reason);

        Assert.False(coordinator.ResolveActionResult(
            "result-order", 21, ProductionActionResultDisposition.Accepted));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(21));

        Assert.True(coordinator.MarkSubmitted("result-order"));
        Assert.True(coordinator.ResolveActionResult(
            "result-order", 21, ProductionActionResultDisposition.Rejected));
        Assert.False(coordinator.ResolveActionResult(
            "result-order", 21, ProductionActionResultDisposition.Rejected));
        Assert.False(coordinator.ResolveActionResult(
            "result-order", 21, ProductionActionResultDisposition.Accepted));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(21));
        Assert.Equal(ProductionActionBatchStatus.Rejected,
            Assert.Single(coordinator.Diagnostics).Status);
    }
}
