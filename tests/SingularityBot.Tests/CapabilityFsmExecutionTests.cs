using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class CapabilityFsmExecutionTests
{
    [Fact]
    public void FrameProcessingGroups_AreNonEmptyAndUnique()
    {
        var groups = UnitBehaviorCatalog.ProcessGroupsThisFrame;

        Assert.NotEmpty(groups);
        Assert.All(groups, group => Assert.False(string.IsNullOrWhiteSpace(group)));
        Assert.Equal(groups.Count, groups.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Marine_ComposesIndependentMovementAndAttackHandles_AndExecutesThemThroughFsmApi()
    {
        UnitBehaviorCatalog.Register();
        var runtime = new UnitBehaviorRuntime();
        var emitted = new List<BehaviorCommand>();
        var context = runtime.Attach(7001, UnitExpertiseProfiles.Marine, emitted.Add);

        Assert.Contains(UnitBehaviorCatalog.MoveTowardsFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.MoveAwayFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.FollowFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.PatrolFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.FlankLeftFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.FlankRightFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.AttackTargetFsm, context.Capabilities);
        Assert.Contains(UnitBehaviorCatalog.CombatFsm, context.Capabilities);

        context.Apply(new UnitObservationFacts(
            7001, 1, "Marine", 1, UnitAlliance.Self,
            UnitVisibility.Visible,
            45, 45, 0, 0, 1, 10, 10, true, false, false,
            false, false, false, 1));

        context.FollowTargetTag = 8001;
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        Assert.Contains(BehaviorCommand.FollowTarget, emitted);

        emitted.Clear();
        context.FollowTargetTag = null;
        context.AttackTargetTag = 8002;
        runtime.UpdateGroup(UnitBehaviorCatalog.HighDpsProcessingGroup);
        runtime.UpdateGroup(UnitBehaviorCatalog.HighDpsProcessingGroup);
        Assert.Contains(BehaviorCommand.AttackTarget, emitted);

        runtime.RemoveAll();
    }

    [Fact]
    public void WorkerFsmStateIsInspectableAndCargoConditionDrivesReturnBehavior()
    {
        UnitBehaviorCatalog.Register();
        var runtime = new UnitBehaviorRuntime();
        var emitted = new List<BehaviorCommand>();
        var context = runtime.Attach(9001, UnitExpertiseProfiles.SCV, emitted.Add);

        context.Apply(new UnitObservationFacts(
            9001, 45, "SCV", 1, UnitAlliance.Self,
            UnitVisibility.Visible,
            45, 45, 0, 0, 1, 10, 10, true, true, false,
            false, false, false, 1));

        runtime.UpdateGroup(UnitBehaviorCatalog.MiningProcessingGroup);
        runtime.UpdateGroup(UnitBehaviorCatalog.MiningProcessingGroup);

        Assert.Contains(BehaviorCommand.ReturnCarriedResources, emitted);
        Assert.True(runtime.TryGetState(9001, UnitBehaviorCatalog.WorkerFsm, out var state));
        Assert.Equal("ReturningResources", state);
        Assert.Equal("ReturningResources", runtime.GetStates(9001)[UnitBehaviorCatalog.WorkerFsm]);

        runtime.RemoveAll();
    }

    [Fact]
    public void FlankCapability_RequiresTargetAndExpressesStrategicSideIntent()
    {
        UnitBehaviorCatalog.Register();
        var runtime = new UnitBehaviorRuntime();
        var emitted = new List<BehaviorCommand>();
        var context = runtime.Attach(7002, UnitExpertiseProfiles.Marine, emitted.Add);
        context.Apply(new UnitObservationFacts(
            7002, 1, "Marine", 1, UnitAlliance.Self,
            UnitVisibility.Visible,
            45, 45, 0, 0, 1, 10, 10, true, false, false,
            false, false, false, 1));

        context.FlankLeftRequested = true;
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        Assert.DoesNotContain(BehaviorCommand.FlankLeftOfTarget, emitted);

        context.FlankTargetTag = 9001;
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        runtime.UpdateGroup(UnitBehaviorCatalog.LowDpsProcessingGroup);
        Assert.Contains(BehaviorCommand.FlankLeftOfTarget, emitted);

        runtime.RemoveAll();
    }

    [Fact]
    public void ManualProcessingGroupTickHooks_AreNotPublicRuntimeSurface()
    {
        // The live host owns the only production frame schedule. These helpers
        // remain available to the friend test assembly for deterministic probes,
        // but downstream consumers cannot accidentally double-tick shared groups.
        Assert.Null(typeof(UnitBehaviorRuntime).GetMethod(nameof(UnitBehaviorRuntime.UpdateGroup)));
        Assert.Null(typeof(UnitBehaviorRuntime).GetMethod(nameof(UnitBehaviorRuntime.Update)));
        Assert.Null(typeof(UnitBehaviorRuntime).GetMethod(nameof(UnitBehaviorRuntime.UpdateRepair)));

        Assert.Null(typeof(BuildingBehaviorRuntime).GetMethod(nameof(BuildingBehaviorRuntime.UpdateLifecycle)));
        Assert.Null(typeof(BuildingBehaviorRuntime).GetMethod(nameof(BuildingBehaviorRuntime.UpdateActivityAndAccess)));
        Assert.Null(typeof(BuildingBehaviorRuntime).GetMethod(nameof(BuildingBehaviorRuntime.Update)));

        Assert.Null(typeof(BotFsmApi.Interaction).GetMethod(nameof(BotFsmApi.Interaction.UpdateAll)));
    }


    [Fact]
    public void ScoutJobCapability_IsAvailableToMobileMilitaryUnits_ButNotSiegeTanks()
    {
        Assert.Contains(
            UnitDefinitions.Zergling.Capabilities,
            capability => capability.FsmName == UnitBehaviorCatalog.ScoutSectorFsm);
        Assert.Contains(
            UnitDefinitions.Marine.Capabilities,
            capability => capability.FsmName == UnitBehaviorCatalog.ScoutSectorFsm);
        Assert.Contains(
            UnitDefinitions.Reaper.Capabilities,
            capability => capability.FsmName == UnitBehaviorCatalog.ScoutSectorFsm);

        Assert.DoesNotContain(
            UnitDefinitions.SiegeTank.Capabilities,
            capability => capability.FsmName == UnitBehaviorCatalog.ScoutSectorFsm);
        Assert.DoesNotContain(
            UnitDefinitions.SiegeTankSieged.Capabilities,
            capability => capability.FsmName == UnitBehaviorCatalog.ScoutSectorFsm);
    }

}
