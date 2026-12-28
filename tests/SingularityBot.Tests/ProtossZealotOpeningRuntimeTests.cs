using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ProtossZealotOpeningRuntimeTests
{
    private const uint GatherAbilityId = 777;

    [Fact]
    public void Runtime_AllowsCargoBearingProbeToStartConstructionAndInterruptGatherOrder()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(
            300, 0,
            Unit(1, "Nexus"),
            Unit(7, "Probe") with
            {
                HasCargo = true,
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(GatherAbilityId, null, null, null) }
            });

        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        Assert.NotNull(query);
        Assert.Equal(48, query.Placements.Count);
        Assert.All(query.Placements, placement => Assert.Equal(7ul, placement.PlacingUnitTag));

        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.

        var build = Assert.Single(AdvanceFrame(runtime, opening));
        Assert.Equal(882, build.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(7ul, Assert.Single(build.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("PylonSubmitted", runtime.State);
    }

    [Fact]
    public void Runtime_RejectsProbeWithNonGatherOrderBeforePlacementQuery()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(
            300, 0,
            Unit(1, "Nexus"),
            Unit(7, "Probe") with
            {
                HasCargo = true,
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(GatherAbilityId + 1, null, null, null) }
            });

        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Null(runtime.TakeQueryRequest());
    }

    [Fact]
    public void Runtime_UsesFsmApiForPylonGatewayAndPoweredZealotLifecycle()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(500, 0, Unit(1, "Nexus"), Unit(7, "Probe"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var pylonQuery = Assert.IsType<RequestQuery>(runtime.TakeQueryRequest());
        Assert.Equal(882, pylonQuery.Placements[0].AbilityId);
        var pylonApproval = new ResponseQuery();
        pylonApproval.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        runtime.OnQueryResult(pylonApproval);
        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("PylonPlacementReady", runtime.State);
        var pylonBuild = Assert.Single(AdvanceFrame(runtime, opening));
        Assert.Equal(882, pylonBuild.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal("PylonSubmitted", runtime.State);

        // The completed Pylon observation is authoritative even without a build callback.
        var pylonReady = Observation(400, 0, Unit(1, "Nexus"), Unit(7, "Probe"), Unit(8, "Pylon"));
        Assert.Empty(AdvanceFrame(runtime, pylonReady));
        Assert.Equal("NeedGatewayPlacement", runtime.State);
        Assert.Empty(AdvanceFrame(runtime, pylonReady));
        var gatewayQuery = Assert.IsType<RequestQuery>(runtime.TakeQueryRequest());
        Assert.Equal(883, gatewayQuery.Placements[0].AbilityId);
        var gatewayApproval = new ResponseQuery();
        gatewayApproval.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        runtime.OnQueryResult(gatewayApproval);
        Assert.Empty(AdvanceFrame(runtime, pylonReady));
        Assert.Equal("GatewayPlacementReady", runtime.State);
        var gatewayBuild = Assert.Single(AdvanceFrame(runtime, pylonReady));
        Assert.Equal(883, gatewayBuild.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal("GatewaySubmitted", runtime.State);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(accepted);
        Assert.Empty(AdvanceFrame(runtime, pylonReady));
        Assert.Equal("AwaitingGateway", runtime.State);

        var unpoweredGateway = Unit(9, "Gateway");
        var gatewayReady = Observation(300, 0, Unit(1, "Nexus"), Unit(7, "Probe"),
            Unit(8, "Pylon"), unpoweredGateway);
        Assert.Empty(AdvanceFrame(runtime, gatewayReady));
        Assert.Equal("Producing", runtime.State);
        Assert.Empty(AdvanceFrame(runtime, gatewayReady)); // No positive power evidence: fail closed.

        var poweredGateway = unpoweredGateway with { HasPowerEvidence = true, IsPowered = true };
        var powered = Observation(300, 0, Unit(1, "Nexus"), Unit(7, "Probe"),
            Unit(8, "Pylon"), poweredGateway);
        var zealotOrder = Assert.Single(AdvanceFrame(runtime, powered));
        Assert.Equal(916, zealotOrder.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(9ul, Assert.Single(zealotOrder.ActionRaw.UnitCommand.UnitTags));

        var zealotObserved = Observation(200, 0, Unit(1, "Nexus"), Unit(8, "Pylon"),
            poweredGateway, Unit(10, "Zealot"));
        Assert.Empty(AdvanceFrame(runtime, zealotObserved));
        Assert.Equal("Complete", runtime.State);
        Assert.True(runtime.IsComplete);
    }

    [Fact]
    public void Runtime_RejectsPlacementAndBuildWithoutLeavingTheFsmInAnUnsafeStage()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, Unit(1, "Nexus"), Unit(7, "Probe"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = Assert.IsType<RequestQuery>(runtime.TakeQueryRequest());
        var rejectedPlacement = new ResponseQuery();
        foreach (var _ in query.Placements)
            rejectedPlacement.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(rejectedPlacement);
        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("NeedPylonPlacement", runtime.State);
        Assert.NotNull(runtime.TakeQueryRequest()); // A fresh query is requested; no build is emitted.

        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening));
        var build = Assert.Single(AdvanceFrame(runtime, opening));
        Assert.Equal("PylonSubmitted", runtime.State);
        var rejectedBuild = new ResponseAction();
        rejectedBuild.Result.Add(ActionResult.NotEnoughMinerals);
        runtime.OnActionResult(rejectedBuild);
        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("NeedPylonPlacement", runtime.State);
        Assert.Null(runtime.TakeQueryRequest());
        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.NotNull(runtime.TakeQueryRequest());
    }

    private static IReadOnlyList<SC2APIProtocol.Action> AdvanceFrame(
        ProtossZealotOpeningRuntime runtime, NormalizedObservation observation)
    {
        var actions = runtime.OnFrame(observation);
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        return actions;
    }

    private static ProtossZealotOpeningRuntime CreateRuntime()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == ProtossZealotOpener.Id);
        return new ProtossZealotOpeningRuntime(
            new Sc2UnitFacts(84, "Probe", 0, 50, 0, 1, 0),
            new Sc2UnitFacts(60, "Pylon", 882, 100, 0, 0, 0),
            new Sc2UnitFacts(62, "Gateway", 883, 150, 0, 0, 0),
            new Sc2UnitFacts(73, "Zealot", 916, 100, 0, 1, 0),
            Ability(882), Ability(883), profile,
            new HashSet<uint> { GatherAbilityId });
    }

    private static Sc2AbilityFacts Ability(uint id) =>
        new(id, $"Build_{id}", 0, $"Build{id}", $"Build {id}",
            0, true, default, true, false, 1.5f, 0);

    private static NormalizedObservation Observation(uint minerals, uint vespene, params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>())
        {
            Minerals = minerals,
            Vespene = vespene,
            FoodUsed = 10,
            FoodCap = 20
        };

    private static UnitObservationFacts Unit(ulong tag, string kind) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, 1, 20, 20, true,
            false, false, false, false, false, 100);
}
