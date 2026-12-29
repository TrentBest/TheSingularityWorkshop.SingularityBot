using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionDemandLedgerTests
{
    private static readonly Sc2UnitFacts Marine = new(48, "Marine", 560, 50, 0, 1, 0);
    private static readonly Sc2UnitFacts Barracks = new(21, "Barracks", 321, 150, 0, 0, 0);

    [Fact]
    public void Set_StoresAbsoluteDesiredCountByAuthoritativeUnitTypeId()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.Set(Barracks, 2));
        production[Marine] = 10;
        production[Marine] += 10;

        Assert.Equal(2, production.Snapshot()[Barracks.UnitId].DesiredCount);
        Assert.Equal(20, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void Add_IncreasesOrDecreasesDesiredTotalWithoutIssuingCommands()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.Set(Marine, 10));
        Assert.True(production.Add(Marine, 10));
        Assert.True(production.Add(Marine, -3));

        Assert.Equal(17, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void AddOnce_IsIdempotentForReplayedEventCorrelation()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.AddOnce("enemy-force:loop-900", Marine, 10));
        Assert.False(production.AddOnce("enemy-force:loop-900", Marine, 10));

        Assert.Equal(10, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void SourceOwnedContributionsAggregateWithoutOverwritingEachOther()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.SetSource("composition:main", Marine, 20, priority: 60));
        Assert.True(production.AddSourceOnce("doctrine:enemy-force", "contact-2", Marine, 10, priority: 85));
        Assert.True(production.SetSource("infrastructure:macro", Barracks, 2, priority: 40));

        var snapshot = production.Snapshot();
        Assert.Equal(30, snapshot[Marine.UnitId].DesiredCount);
        Assert.Equal(85, snapshot[Marine.UnitId].Priority);
        Assert.Equal(2, snapshot[Barracks.UnitId].DesiredCount);
    }

    [Fact]
    public void RemovingOneSourcePreservesOtherOwnersAndClearsRemovedReplayMarkers()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.SetSource("composition:main", Marine, 20));
        Assert.True(production.AddSourceOnce("doctrine:enemy-force", "contact-2", Marine, 10));
        Assert.True(production.RemoveSource("doctrine:enemy-force"));
        Assert.True(production.AddSourceOnce("doctrine:enemy-force", "contact-2", Marine, 10));

        Assert.Equal(30, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void SourceScopedReplayIdsDoNotCollideAcrossOwners()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.AddSourceOnce("doctrine:a", "event-1", Marine, 3));
        Assert.True(production.AddSourceOnce("doctrine:b", "event-1", Marine, 4));
        Assert.False(production.AddSourceOnce("doctrine:a", "event-1", Marine, 3));

        Assert.Equal(7, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void ReplaceSourceAtomicallyReplacesOnlyItsOwnContributions()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.SetSource("doctrine:enemy-force", Marine, 10, priority: 85));
        Assert.True(production.SetSource("composition:active", Marine, 20, priority: 60));
        Assert.True(production.SetSource("composition:active", Barracks, 2, priority: 60));

        Assert.True(production.ReplaceSource("composition:active", new[]
        {
            (Marine, 12, 70)
        }));

        var snapshot = production.Snapshot();
        Assert.Equal(22, snapshot[Marine.UnitId].DesiredCount);
        Assert.Equal(85, snapshot[Marine.UnitId].Priority);
        Assert.False(snapshot.ContainsKey(Barracks.UnitId));
    }

    [Fact]
    public void RejectedSourceReplacementLeavesPreviousContributionAndOtherOwnersIntact()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.SetSource("composition:active", Marine, 20));
        Assert.True(production.SetSource("doctrine:enemy-force", Marine, 10));

        Assert.False(production.ReplaceSource("composition:active", new[]
        {
            (Marine, ProductionDemandLedger.MaximumDesiredCount, 70)
        }));

        Assert.Equal(30, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void ReplaceSourceRejectsDuplicateUnitTypesAndClearsSourceReplayMarkers()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.AddSourceOnce("composition:active", "event-1", Marine, 5));
        Assert.False(production.ReplaceSource("composition:active", new[]
        {
            (Marine, 2, 50),
            (Marine, 3, 50)
        }));
        Assert.Equal(5, production.Snapshot()[Marine.UnitId].DesiredCount);

        Assert.True(production.ReplaceSource("composition:active", new[]
        {
            (Marine, 8, 60)
        }));
        Assert.True(production.AddSourceOnce("composition:active", "event-1", Marine, 1));
        Assert.Equal(9, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void SourceContributionCannotPushAggregatePastMaximum()
    {
        var production = new ProductionDemandLedger();

        Assert.True(production.SetSource("composition:main", Marine, 9000));
        Assert.False(production.SetSource("doctrine:response", Marine, 1001));
        Assert.Equal(9000, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void InvalidOrAmbiguousUnitIdentityAndOutOfRangeDemandFailClosed()
    {
        var production = new ProductionDemandLedger();

        Assert.False(production.Set(new Sc2UnitFacts(0, "Marine", 1, 50, 0, 1, 0), 10));
        Assert.False(production.Set(Marine, ProductionDemandLedger.MaximumDesiredCount + 1));
        Assert.True(production.Set(Marine, 10));
        Assert.False(production.Set(Marine with { Name = "Marauder" }, 10));
        Assert.False(production.Add(Marine, -11));
        Assert.Equal(10, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    [Fact]
    public void LargeEnemyForceMethodAddsTenMarinesOnlyAboveThresholdAndOnlyOnce()
    {
        var production = new ProductionDemandLedger();
        var catalog = new BotDoctrineRuntimeCatalog();
        var responseData = new SC2APIProtocol.ResponseData();
        responseData.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = Marine.UnitId,
            Name = Marine.Name,
            AbilityId = Marine.AbilityId,
            MineralCost = Marine.MineralCost,
            FoodRequired = Marine.FoodRequired
        });
        var gameData = Sc2GameDataCatalog.Create(responseData);
        BotProductionMethods.RegisterLargeEnemyForceMarineResponse(catalog, production, () => gameData);
        var method = Assert.IsType<BotDoctrineMethodRegistration>(GetMethod(catalog));
        var belowThreshold = new BotDoctrineEvent(
            "observation.enemy-force-concern", "contact-1", 100,
            new Dictionary<string, string> { ["enemy.count"] = "4" });
        var aboveThreshold = belowThreshold with
        {
            CorrelationId = "contact-2",
            Data = new Dictionary<string, string> { ["enemy.count"] = "5" }
        };

        method.Handler(belowThreshold, CancellationToken.None).GetAwaiter().GetResult();
        method.Handler(aboveThreshold, CancellationToken.None).GetAwaiter().GetResult();
        method.Handler(aboveThreshold, CancellationToken.None).GetAwaiter().GetResult();

        Assert.Equal(10, production.Snapshot()[Marine.UnitId].DesiredCount);
    }

    private static BotDoctrineMethodRegistration GetMethod(BotDoctrineRuntimeCatalog catalog)
    {
        Assert.True(catalog.TryGetMethod(BotProductionMethods.LargeEnemyForceMarineResponse, out var method));
        return method;
    }
}
