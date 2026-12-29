using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionActionCoordinatorContentionTests
{
    [Fact]
    public void Prepare_CompetingIntentsCannotReserveTheSameProducer()
    {
        var ledger = new ProductionProducerReservationLedger();
        var coordinator = new ProductionActionCoordinator(
            Sc2RaceProductionProfileCatalog.CreateDefault(), ledger);
        var observation = CreateObservation();
        var gameData = CreateGameData();

        Assert.True(coordinator.TryPrepare(
            new ProductionIntent("first", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, gameData, observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var firstTranslation, out var firstReason), firstReason);
        Assert.Equal(new ulong[] { 7 }, firstTranslation.ProducerTags);
        Assert.True(ledger.IsReserved(7));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);

        Assert.False(coordinator.TryPrepare(
            new ProductionIntent("second", "Zergling", "Larva", 80, 2),
            "zerg.zergling.v1", Race.Zerg, gameData, observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var secondTranslation, out var secondReason));

        Assert.True(secondTranslation.IsBlocked);
        Assert.Contains("No idle producer", secondReason);
        Assert.True(ledger.IsReserved(7));
        Assert.Equal(50u, coordinator.ReservedMinerals);
        Assert.Equal(1f, coordinator.ReservedFood);
        Assert.Collection(
            coordinator.Diagnostics,
            first => Assert.Equal(ProductionActionBatchStatus.Reserved, first.Status),
            second =>
            {
                Assert.Equal(ProductionActionBatchStatus.Blocked, second.Status);
                Assert.Contains("No idle producer", second.Diagnostic);
            });
    }

    private static Sc2GameDataCatalog CreateGameData()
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
            UnitId = 89, Name = "SpawningPool", AbilityId = 1344,
            MineralCost = 200
        });
        data.Abilities.Add(new AbilityData
        {
            AbilityId = 1343, LinkName = "TrainZergling"
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation CreateObservation()
    {
        var units = new List<UnitObservationFacts>
        {
            new(7, 151, "Larva", 1, UnitAlliance.Self, UnitVisibility.Visible,
                25, 25, 0, 0, 1f, 10, 10, true, false, false,
                false, false, false, 100),
            new(100, 89, "SpawningPool", 1, UnitAlliance.Self, UnitVisibility.Visible,
                200, 200, 0, 0, 1f, 11, 10, true, false, false,
                false, false, false, 100)
        };
        return new NormalizedObservation(100, 1, units, new HashSet<ulong>())
        {
            Minerals = 100,
            FoodUsed = 10,
            FoodCap = 20
        };
    }
}
