using SC2APIProtocol;
using SingularityBot.Behavior;
using FsmApi = SingularityBot.Behavior.BotFsmApi;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProductionPlanSessionTests
{
    [Fact]
    public void Session_ComposesDemandPlanIntentBufferAndCoordinatorWithoutTakingCommandOwnership()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        var gameData = Sc2GameDataCatalog.Create(data);
        var demands = new ProductionDemandLedger();
        Assert.True(demands.Set(new Sc2UnitFacts(48, "Marine", 560, 50, 0, 1, 0), 3, 85));

        using var session = new ProductionPlanSession(Sc2RaceProductionProfileCatalog.CreateDefault());

        var sync = session.SyncDemands(demands, gameData, Race.Terran);

        Assert.Equal(1, sync.CreatedObjectives);
        Assert.Empty(sync.Rejections);
        var stepId = ProductionDemandPlanAdapter.GetStepId(48);
        Assert.True(session.PlanRuntime.TryGetStep(stepId, out var step));
        Assert.Equal(3, step.EffectiveDesiredCount);
        Assert.Equal(0, session.IntentBuffer.Count);
        Assert.Equal(0u, session.ActionCoordinator.ReservedMinerals);

        // Reconciliation derives producer, prerequisite, count and resource
        // eligibility from the normalized SC2 observation and race profile.
        var observation = new SingularityBot.Observation.NormalizedObservation(
            10, 1,
            new[]
            {
                new SingularityBot.Observation.UnitObservationFacts(
                    1, 21, "Barracks", 1,
                    SingularityBot.Observation.UnitAlliance.Self,
                    SingularityBot.Observation.UnitVisibility.Visible,
                    1000, 1000, 0, 0, 1f, 10, 10, true, false, false,
                    false, false, false, 10)
            },
            new HashSet<ulong>())
        {
            Minerals = 100,
            FoodCap = 10,
            FoodUsed = 1
        };
        session.ApplyObservation(
            observation, gameData, Race.Terran, new BuildJobRuntime(), new HashSet<ulong>());
        Assert.True(step.ProducerAvailable);
        Assert.True(step.PrerequisitesSatisfied);
        Assert.True(step.ResourceRequirementsSatisfied);
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);

        Assert.Equal(1, session.IntentBuffer.Count);
        Assert.True(session.IntentBuffer.TryPeek(out var intent));
        Assert.Equal(stepId, intent.StepId);
        Assert.Equal(0u, session.ActionCoordinator.ReservedMinerals);
    }

    [Fact]
    public void Session_DisposeRetiresPlanContextsAndClearsBufferedIntents()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        var gameData = Sc2GameDataCatalog.Create(data);
        var demands = new ProductionDemandLedger();
        Assert.True(demands.Set(new Sc2UnitFacts(48, "Marine", 560, 50, 0, 1, 0), 3, 85));
        var session = new ProductionPlanSession(Sc2RaceProductionProfileCatalog.CreateDefault());
        session.SyncDemands(demands, gameData, Race.Terran);
        Assert.True(session.PlanRuntime.TryGetStep(ProductionDemandPlanAdapter.GetStepId(48), out var step));
        var observation = new SingularityBot.Observation.NormalizedObservation(
            10, 1,
            new[]
            {
                new SingularityBot.Observation.UnitObservationFacts(
                    1, 21, "Barracks", 1,
                    SingularityBot.Observation.UnitAlliance.Self,
                    SingularityBot.Observation.UnitVisibility.Visible,
                    1000, 1000, 0, 0, 1f, 10, 10, true, false, false,
                    false, false, false, 10)
            },
            new HashSet<ulong>())
        {
            Minerals = 100,
            FoodCap = 10,
            FoodUsed = 1
        };
        session.ApplyObservation(
            observation, gameData, Race.Terran, new BuildJobRuntime(), new HashSet<ulong>());
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        Assert.Equal(1, session.IntentBuffer.Count);

        session.Dispose();

        Assert.False(step.IsValid);
        Assert.Equal(0, session.IntentBuffer.Count);
        Assert.Throws<ObjectDisposedException>(() => session.SyncDemands(
            demands, gameData, Race.Terran));
    }
}
