using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionActionSubmissionRouterTests
{
    [Fact]
    public void RegisterPreparedBatch_RejectsProducerActionMismatchWithoutPartialRegistration()
    {
        var action = UnitCommand(1343, 99);
        var translation = new Sc2RaceProductionTranslation(
            new[] { action },
            new ulong[] { 42 },
            50, 0, 1, 2, string.Empty);
        var router = new ProductionActionSubmissionRouter();

        Assert.False(router.RegisterPreparedBatch("zerglings", translation));
        Assert.Equal(0, router.PendingRouteCount);
    }

    [Fact]
    public void ResultRoutingUsesExactSubmittedActionIdentityAndObservationReleasesAcceptedReservation()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();
        var observation = CreateObservation(100, 10, 20, 1, 2);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("routed-pair", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(router.RegisterPreparedBatch("routed-pair", translation));
        Assert.True(router.MarkSubmitted("routed-pair", coordinator));

        // The host can reorder the final outgoing list. Correlation must follow
        // the action identity, not assume the translator's original index.
        var submitted = new[] { translation.Actions[1], translation.Actions[0] };
        var response = new ResponseAction();
        response.Result.Add(ActionResult.Success); // producer 2
        response.Result.Add(ActionResult.Error);    // producer 1

        Assert.Equal(2, router.ResolveActionResults(submitted, response, coordinator));
        Assert.False(ledger.IsReserved(1));
        Assert.True(ledger.IsReserved(2));
        Assert.Equal(50u, coordinator.ReservedMinerals);

        var withObservedOrder = AddObservedOrder(observation, 2, 1343);
        Assert.True(router.ReconcileObservedProducerOrder(
            "routed-pair", 2, withObservedOrder, coordinator));
        Assert.False(ledger.IsReserved(2));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0, router.PendingRouteCount);

        // A late duplicate callback after authoritative observation cannot
        // recreate a route or alter the already-terminal producer reservation.
        Assert.Equal(0, router.ResolveActionResults(submitted, response, coordinator));
        Assert.False(router.ReconcileObservedProducerOrder(
            "routed-pair", 2, withObservedOrder, coordinator));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.Equal(0, router.PendingRouteCount);
    }

    [Fact]
    public void MissingPerActionResultRemainsUnresolvedUntilMatchingFriendlyProducerOrderAppears()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();
        var observation = CreateObservation(100, 10, 20, 11, 12);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("missing-result", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(router.RegisterPreparedBatch("missing-result", translation));
        Assert.True(router.MarkSubmitted("missing-result", coordinator));

        var shortResponse = new ResponseAction();
        shortResponse.Result.Add(ActionResult.Success);
        Assert.Equal(1, router.ResolveActionResults(translation.Actions, shortResponse, coordinator));
        // One accepted result and one missing result both retain their producer
        // reservations until authoritative observation proves execution.
        Assert.Equal(100u, coordinator.ReservedMinerals);
        Assert.True(ledger.IsReserved(11));
        Assert.True(ledger.IsReserved(12));
        Assert.Equal(2, router.PendingRouteCount);

        Assert.True(router.ReconcileObservedProducerOrder(
            "missing-result", 12, AddObservedOrder(observation, 12, 1343), coordinator));
        Assert.True(router.ReconcileObservedProducerOrder(
            "missing-result", 11, AddObservedOrder(observation, 11, 1343), coordinator));
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(11));
        Assert.False(ledger.IsReserved(12));
        Assert.Equal(0, router.PendingRouteCount);
    }

    [Fact]
    public void FrameObservationEntryPointReconcilesEveryMatchingSubmittedProducer()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();
        var observation = CreateObservation(100, 10, 20, 31, 32);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("frame-reconcile", "Zergling", "Larva", 80, 4),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(router.RegisterPreparedBatch("frame-reconcile", translation));
        Assert.True(router.MarkSubmitted("frame-reconcile", coordinator));

        var observed = AddObservedOrder(
            AddObservedOrder(observation, 31, 1343), 32, 1343);
        Assert.Equal(2, router.ReconcileObservedOrders(observed, coordinator));
        Assert.Equal(0, router.PendingRouteCount);
        Assert.Equal(0u, coordinator.ReservedMinerals);
        Assert.False(ledger.IsReserved(31));
        Assert.False(ledger.IsReserved(32));
    }

    [Fact]
    public void ObservationDoesNotResolveWrongAbilityEnemyHiddenOrDeadProducer()
    {
        var ledger = new ProductionProducerReservationLedger();
        using var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var router = new ProductionActionSubmissionRouter();
        var observation = CreateObservation(50, 10, 20, 21);

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("observation-gate", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, GameData(), observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(router.RegisterPreparedBatch("observation-gate", translation));
        Assert.True(router.MarkSubmitted("observation-gate", coordinator));

        Assert.False(router.ReconcileObservedProducerOrder(
            "observation-gate", 21, AddObservedOrder(observation, 21, 9999), coordinator));

        var enemyOrder = AddObservedOrder(observation, 21, 1343, UnitAlliance.Enemy);
        Assert.False(router.ReconcileObservedProducerOrder(
            "observation-gate", 21, enemyOrder, coordinator));

        var deadOrder = AddObservedOrder(observation, 21, 1343, dead: true);
        Assert.False(router.ReconcileObservedProducerOrder(
            "observation-gate", 21, deadOrder, coordinator));
        Assert.True(ledger.IsReserved(21));
        Assert.Equal(50u, coordinator.ReservedMinerals);
    }

    private static SC2APIProtocol.Action UnitCommand(int abilityId, ulong producerTag) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = abilityId,
                    UnitTags = { producerTag },
                    QueueCommand = false
                }
            }
        };

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 151, Name = "Larva" });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 105, Name = "Zergling", AbilityId = 1343,
            MineralCost = 25, FoodRequired = 0.5f
        });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 89, Name = "SpawningPool", AbilityId = 1344, MineralCost = 200
        });
        data.Abilities.Add(new AbilityData { AbilityId = 1343, LinkName = "TrainZergling" });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation CreateObservation(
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

    private static NormalizedObservation AddObservedOrder(
        NormalizedObservation source,
        ulong producerTag,
        uint abilityId,
        UnitAlliance alliance = UnitAlliance.Self,
        bool dead = false)
    {
        var units = source.Units.Select(unit => unit.Tag == producerTag
            ? unit with
            {
                Alliance = alliance,
                Orders = new[] { new UnitOrderObservationFacts(abilityId, null, null, null) },
                HasOrders = true
            }
            : unit).ToArray();
        var deadTags = dead
            ? source.DeadUnitTags.Append(producerTag).ToHashSet()
            : source.DeadUnitTags;
        return new NormalizedObservation(
            source.GameLoop, source.PlayerId, units, deadTags)
        {
            Minerals = source.Minerals,
            Vespene = source.Vespene,
            FoodUsed = source.FoodUsed,
            FoodCap = source.FoodCap
        };
    }
}
