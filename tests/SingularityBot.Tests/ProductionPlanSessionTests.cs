using SC2APIProtocol;
using SingularityBot.Behavior;
using FsmApi = SingularityBot.Behavior.BotFsmApi;
using Observation = global::SingularityBot.Observation;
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
        var observation = new Observation.NormalizedObservation(
            10, 1,
            new[]
            {
                new Observation.UnitObservationFacts(
                    1, 21, "Barracks", 1,
                    Observation.UnitAlliance.Self,
                    Observation.UnitVisibility.Visible,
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
    public void Session_ReleasesIntentLatchOnlyAfterRejectedCoordinatorBatchRetires()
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
        var gameData = Sc2GameDataCatalog.Create(data);
        using var session = new ProductionPlanSession(Sc2RaceProductionProfileCatalog.CreateDefault());
        var plan = new ProductionPlanDefinition
        {
            Id = "zerg-coordinator-lifecycle",
            Name = "Zerg coordinator lifecycle",
            Race = "Zerg",
            Steps = new[]
            {
                new ProductionStepDefinition(
                    "zerg.zergling.v1", "Zergling", "Larva", 4, 0, 85)
            }
        };
        Assert.Empty(session.PlanRuntime.AddPlan(plan));

        var units = new[]
        {
            new Observation.UnitObservationFacts(
                11, 151, "Larva", 1, Observation.UnitAlliance.Self,
                Observation.UnitVisibility.Visible, 25, 25, 0, 0, 1f, 10, 10,
                true, false, false, false, false, false, 100),
            new Observation.UnitObservationFacts(
                12, 151, "Larva", 1, Observation.UnitAlliance.Self,
                Observation.UnitVisibility.Visible, 25, 25, 0, 0, 1f, 10, 10,
                true, false, false, false, false, false, 100),
            new Observation.UnitObservationFacts(
                100, 89, "SpawningPool", 1, Observation.UnitAlliance.Self,
                Observation.UnitVisibility.Visible, 200, 200, 0, 0, 1f, 11, 10,
                true, false, false, false, false, false, 100)
        };
        var observation = new Observation.NormalizedObservation(
            100, 1, units, new HashSet<ulong>())
        {
            Minerals = 100,
            FoodUsed = 1,
            FoodCap = 20
        };
        session.ApplyObservation(
            observation, gameData, Race.Zerg, new BuildJobRuntime(), new HashSet<ulong>());
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);

        Assert.True(session.IntentBuffer.TryPeek(out var intent));
        Assert.True(intent is not null);
        Assert.True(session.PlanRuntime.TryGetStep(intent.StepId, out var step));
        Assert.True(step.RequestPending);

        Assert.True(session.ActionCoordinator.TryPrepare(
            intent, "zerg.zergling.v1", Race.Zerg, gameData, observation,
            new HashSet<ulong>(), ProductionActionOwnership.CoordinatorExclusive, null,
            out var translation, out var reason), reason);
        Assert.True(session.SubmissionRouter.RegisterPreparedBatch(intent.StepId, translation));
        Assert.True(session.IntentBuffer.MarkSubmitted(intent.StepId));
        Assert.True(session.SubmissionRouter.MarkSubmitted(intent.StepId, session.ActionCoordinator));

        var rejected = new ResponseAction();
        for (var index = 0; index < translation.Actions.Count; index++)
            rejected.Result.Add(ActionResult.Error);
        Assert.Equal(
            translation.Actions.Count,
            session.SubmissionRouter.ResolveActionResults(
                translation.Actions, rejected, session.ActionCoordinator));

        // The result callback records evidence; FSM_API remains the lifecycle
        // authority. The shared group first advances the submitted state, then
        // evaluates and enters the terminal state on the subsequent pass.
        Assert.Equal(0, session.ReconcileTerminalCoordinatorIntents());
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        Assert.Equal(0, session.ReconcileTerminalCoordinatorIntents());
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        Assert.Equal(0, session.ReconcileTerminalCoordinatorIntents());
        FsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        Assert.Equal(1, session.ReconcileTerminalCoordinatorIntents());
        Assert.False(step.RequestPending);
        Assert.Equal(0, session.IntentBuffer.Count);
        Assert.Equal(0, session.SubmissionRouter.PendingRouteCount);
        Assert.Equal(ProductionActionBatchStatus.Rejected,
            Assert.Single(session.ActionCoordinator.Diagnostics).Status);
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
        var observation = new Observation.NormalizedObservation(
            10, 1,
            new[]
            {
                new Observation.UnitObservationFacts(
                    1, 21, "Barracks", 1,
                    Observation.UnitAlliance.Self,
                    Observation.UnitVisibility.Visible,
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
