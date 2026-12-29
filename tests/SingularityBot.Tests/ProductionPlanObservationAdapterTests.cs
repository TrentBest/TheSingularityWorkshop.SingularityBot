using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionPlanObservationAdapterTests
{
    [Fact]
    public void ObservationRulesProvideEligibilityWithoutProductionRecipeDurations()
    {
        var emitted = new List<ProductionIntent>();
        using var runtime = new ProductionPlanRuntime(emitted.Add);
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var observation = CreateObservation(
            minerals: 100,
            foodCap: 10,
            foodUsed: 1,
            barracksProgress: 1f,
            marineCount: 1);
        var gameData = CreateGameData();
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new(
                "Marine", "Barracks", new[] { "Barracks" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            observation,
            gameData,
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.Equal(1, step.CurrentCount);
        Assert.True(step.ProducerAvailable);
        Assert.True(step.PrerequisitesSatisfied);
        Assert.True(step.ResourceRequirementsSatisfied);
        Assert.True(step.CanIssue);
    }

    [Fact]
    public void ExplicitRaceScopedUnitsPerOrderOverridesTheCompatibilityDefault()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new("Marine", "Barracks", new[] { "Barracks" })
        };
        var raceScopedOrderCounts = new Dictionary<string, int>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = 2
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            CreateObservation(100, 10, 1, 1f, 0, marineTrainingOrder: true),
            CreateGameData(),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules,
            unitsPerOrderByTarget: raceScopedOrderCounts);

        Assert.Equal(2, step.InProgressCount);
    }

    [Fact]
    public void ProducerTrainingOrderCountsAsInProgressBeforeTargetUnitIsVisible()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new("Marine", "Barracks", new[] { "Barracks" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            CreateObservation(100, 10, 1, 1f, 0, marineTrainingOrder: true),
            CreateGameData(),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.Equal(1, step.InProgressCount);
    }

    [Fact]
    public void ProducerTrainingOrderAndVisibleIncompleteTargetAreNotDoubleCounted()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new("Marine", "Barracks", new[] { "Barracks" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            CreateObservation(100, 10, 1, 1f, 1,
                marineTrainingOrder: true, marineBuildProgress: 0.2f),
            CreateGameData(),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.Equal(1, step.InProgressCount);
    }

    [Fact]
    public void ZergEggOutputIsAddedToOtherVisibleIncompleteZerglings()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "zergling-core", "Zergling", "Larva", 8, 0, 80));
        var data = new SC2APIProtocol.ResponseData();
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 100, Name = "Larva", AbilityId = 1343
        });
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 105, Name = "Zergling", AbilityId = 1343,
            MineralCost = 25, FoodRequired = 0.5f
        });
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 89, Name = "SpawningPool", AbilityId = 1344, MineralCost = 200
        });
        var observation = new NormalizedObservation(
            100,
            1,
            new[]
            {
                new UnitObservationFacts(
                    1, 1, "Egg", 1, UnitAlliance.Self, UnitVisibility.Visible,
                    200, 200, 0, 0, 1f, 10, 10, true, false, true,
                    false, false, false, 100)
                {
                    Orders = new[] { new UnitOrderObservationFacts(1343, null, null, null) }
                },
                new UnitObservationFacts(
                    2, 105, "Zergling", 1, UnitAlliance.Self, UnitVisibility.Visible,
                    10, 35, 0, 0, 0.25f, 11, 10, true, false, false,
                    false, false, false, 100)
            },
            new HashSet<ulong>())
        {
            Minerals = 100,
            FoodCap = 20,
            FoodUsed = 1
        };
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Zergling"] = new("Zergling", "Larva", new[] { "SpawningPool" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            observation,
            Sc2GameDataCatalog.Create(data),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.Equal(3, step.InProgressCount);
    }

    [Theory]
    [InlineData(49u, 20u, 1u, false)]
    [InlineData(50u, 20u, 1u, true)]
    [InlineData(50u, 0u, 0u, false)]
    [InlineData(50u, 1u, 0u, true)]
    public void ZerglingResourceReadinessUsesTheFullPairedOrderCost(
        uint minerals,
        uint foodCap,
        uint foodUsed,
        bool expectedReady)
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "zergling-core", "Zergling", "Larva", 4, 0, 80));
        var data = new SC2APIProtocol.ResponseData();
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 100, Name = "Larva", AbilityId = 1343
        });
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 105, Name = "Zergling", AbilityId = 1343,
            MineralCost = 25, FoodRequired = 0.5f
        });
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 89, Name = "SpawningPool", AbilityId = 1344, MineralCost = 200
        });
        var observation = new NormalizedObservation(
            100,
            1,
            new[]
            {
                new UnitObservationFacts(
                    1, 100, "Larva", 1, UnitAlliance.Self, UnitVisibility.Visible,
                    25, 25, 0, 0, 1f, 10, 10, true, false, false,
                    false, false, false, 100),
                new UnitObservationFacts(
                    2, 89, "SpawningPool", 1, UnitAlliance.Self, UnitVisibility.Visible,
                    200, 200, 0, 0, 1f, 11, 10, true, false, false,
                    false, false, false, 100)
            },
            new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodCap = foodCap,
            FoodUsed = foodUsed
        };
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Zergling"] = new("Zergling", "Larva", new[] { "SpawningPool" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            observation,
            Sc2GameDataCatalog.Create(data),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.Equal(expectedReady, step.ResourceRequirementsSatisfied);
    }

    [Fact]
    public void ObservationRulesFailClosedWhenPrerequisiteIsNotComplete()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var observation = CreateObservation(
            minerals: 100,
            foodCap: 10,
            foodUsed: 1,
            barracksProgress: 0.5f,
            marineCount: 0);
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new(
                "Marine", "Barracks", new[] { "Barracks" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime,
            observation,
            CreateGameData(),
            new BuildJobRuntime(),
            new HashSet<ulong>(),
            rules);

        Assert.False(step.ProducerAvailable);
        Assert.False(step.PrerequisitesSatisfied);
        Assert.False(step.CanIssue);
    }

    [Fact]
    public void AdditionalEquivalentProducerCanSatisfyProducerAvailability()
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var observation = new NormalizedObservation(10, 1, new[]
        {
            new UnitObservationFacts(
                101, 22, "Factory", 1, UnitAlliance.Self, UnitVisibility.Visible,
                1000, 1000, 0, 0, 1f, 10, 10, true, false, false,
                false, false, false, 10)
        }, new HashSet<ulong>())
        {
            Minerals = 100,
            FoodCap = 10,
            FoodUsed = 1
        };
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new("Marine", "Barracks", Array.Empty<string>(),
                new[] { "Factory" })
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime, observation, CreateGameData(), new BuildJobRuntime(),
            new HashSet<ulong>(), rules);

        Assert.True(step.ProducerAvailable);
        Assert.True(step.PrerequisitesSatisfied);
        Assert.True(step.CanIssue);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void PoweredProducerRequirementFailsClosedWithoutPositivePowerEvidence(
        bool hasPowerEvidence,
        bool isPowered,
        bool expectedAvailable)
    {
        using var runtime = new ProductionPlanRuntime(_ => { });
        var step = runtime.AddStep(new ProductionStepDefinition(
            "marine-core", "Marine", "Barracks", 6, 0, 80));
        var observation = new NormalizedObservation(10, 1, new[]
        {
            new UnitObservationFacts(
                101, 22, "Gateway", 1, UnitAlliance.Self, UnitVisibility.Visible,
                1000, 1000, 0, 0, 1f, 10, 10, true, false, false,
                false, false, false, 10)
            {
                HasPowerEvidence = hasPowerEvidence,
                IsPowered = isPowered
            }
        }, new HashSet<ulong>())
        {
            Minerals = 100,
            FoodCap = 10,
            FoodUsed = 1
        };
        var rules = new Dictionary<string, ProductionObservationRule>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Marine"] = new("Marine", "Gateway", Array.Empty<string>(),
                RequiresPoweredProducer: true)
        };

        new ProductionPlanObservationAdapter().Apply(
            runtime, observation, CreateGameData(), new BuildJobRuntime(),
            new HashSet<ulong>(), rules);

        Assert.Equal(expectedAvailable, step.ProducerAvailable);
        Assert.True(step.PrerequisitesSatisfied);
        Assert.Equal(expectedAvailable, step.CanIssue);
    }

    private static NormalizedObservation CreateObservation(
        uint minerals,
        uint foodCap,
        uint foodUsed,
        float barracksProgress,
        int marineCount,
        bool marineTrainingOrder = false,
        float marineBuildProgress = 1f)
    {
        var units = new List<UnitObservationFacts>
        {
            new(
                100, 21, "Barracks", 1, UnitAlliance.Self, UnitVisibility.Visible,
                100, 100, 0, 0, barracksProgress, 10, 10, true, false, false,
                false, false, false, 10)
            {
                HasOrders = marineTrainingOrder,
                Orders = marineTrainingOrder
                    ? new[] { new UnitOrderObservationFacts(560, null, null, null) }
                    : Array.Empty<UnitOrderObservationFacts>()
            }
        };
        for (var index = 0; index < marineCount; index++)
        {
            units.Add(new UnitObservationFacts(
                (ulong)(200 + index), 48, "Marine", 1, UnitAlliance.Self,
                UnitVisibility.Visible, 45, 45, 0, 0, marineBuildProgress, 11 + index, 10,
                true, false, false, false, false, false, 10));
        }

        return new NormalizedObservation(10, 1, units, new HashSet<ulong>())
        {
            Minerals = minerals,
            FoodCap = foodCap,
            FoodUsed = foodUsed
        };
    }

    private static Sc2GameDataCatalog CreateGameData()
    {
        var data = new SC2APIProtocol.ResponseData();
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150
        });
        data.Units.Add(new SC2APIProtocol.UnitTypeData
        {
            UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1
        });
        return Sc2GameDataCatalog.Create(data);
    }
}
