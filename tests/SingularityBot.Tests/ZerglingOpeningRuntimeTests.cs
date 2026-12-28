using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZerglingOpeningRuntimeTests
{
    [Fact]
    public void Runtime_QueriesPoolPlacementBuildsWithDroneThenTrainsZergling()
    {
        using using var runtime = CreateRuntime();
        var opening = Observation(
            300, 0, 12, 14,
            Unit(1, "Hatchery"),
            Unit(2, "Drone"),
            Unit(3, "Drone"),
            Unit(4, "Larva"));

        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        Assert.NotNull(query);
        Assert.Equal(48, query.Placements.Count);
        Assert.All(query.Placements, placement =>
        {
            Assert.Equal(1344, placement.AbilityId);
            Assert.Equal(2ul, placement.PlacingUnitTag);
        });

        var queryResult = new ResponseQuery();
        queryResult.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            queryResult.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Error });
        runtime.OnQueryResult(queryResult);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes the placement evidence on this frame.

        var buildActions = AdvanceFrame(runtime, opening);
        var build = Assert.Single(buildActions);
        Assert.Equal(1344, build.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(2ul, Assert.Single(build.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("BuildSubmitted", runtime.State);

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(accepted);
        Assert.Equal("BuildSubmitted", runtime.State);

        var poolReady = Observation(
            100, 0, 12, 14,
            Unit(1, "Hatchery"),
            Unit(5, "SpawningPool"),
            Unit(6, "Larva"),
            Unit(7, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, poolReady));
        Assert.Equal("AwaitingPool", runtime.State);
        var production = AdvanceFrame(runtime, poolReady);
        Assert.Single(production);
        Assert.Equal(1343, production[0].ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(6ul, Assert.Single(production[0].ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("Producing", runtime.State);

        runtime.OnActionResult(null);
        // The other Larva must not be used while the first order is accepted
        // but not yet represented by authoritative Egg evidence.
        Assert.Empty(AdvanceFrame(runtime, poolReady));

        var eggObserved = Observation(
            50, 0, 13, 14,
            Unit(1, "Hatchery"),
            Unit(5, "SpawningPool"),
            Unit(8, "Egg") with
            {
                HasOrders = true,
                Orders = new[] { new UnitOrderObservationFacts(1343, null, null, null) }
            });
        Assert.Empty(AdvanceFrame(runtime, eggObserved));
        Assert.Equal("Complete", runtime.State);
    }

    [Fact]
    public void Runtime_PrefersPoolPlacementBesideMineralLineGeyser()
    {
        using var runtime = CreateRuntime();
        var hatchery = Unit(1, "Hatchery") with { PositionX = 20, PositionY = 20 };
        var drone = Unit(2, "Drone") with { PositionX = 20, PositionY = 20 };
        var minerals = Enumerable.Range(10, 8)
            .Select(tag => Unit((ulong)tag, "MineralField") with
            {
                Alliance = UnitAlliance.Neutral,
                PositionX = 21 + (tag % 2),
                PositionY = 22 + (tag % 3)
            })
            .ToArray();
        var geyser = Unit(30, "VespeneGeyser") with
        {
            Alliance = UnitAlliance.Neutral,
            PositionX = 25,
            PositionY = 20,
            VespeneContents = 2250
        };
        var opening = Observation(300, 0, 12, 14, new[] { hatchery, drone, geyser }.Concat(minerals).ToArray());

        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();

        Assert.NotNull(query);
        Assert.Equal(48, query.Placements.Count);
        Assert.True(query.Placements[0].TargetPos.X > hatchery.PositionX + 5f);
        Assert.InRange(Math.Abs(query.Placements[0].TargetPos.Y - hatchery.PositionY), 0f, 1.5f);
    }

    [Fact]
    public void Runtime_DoesNotBuildUntilPlacementQueryApprovesASite()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        Assert.NotNull(query);

        var rejected = new ResponseQuery();
        foreach (var _ in query.Placements)
            rejected.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(rejected);

        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("NeedPlacement", runtime.State);
        Assert.NotNull(runtime.TakeQueryRequest());
    }

    [Fact]
    public void Runtime_KeepsBuildSubmissionLatchedWhenActionResultIsMissing()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Empty(AdvanceFrame(runtime, opening)); // Advance the existing production group exactly once.
        Assert.Single(AdvanceFrame(runtime, opening));

        runtime.OnActionResult(null);

        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("BuildSubmitted", runtime.State);
        Assert.Null(runtime.TakeQueryRequest());
    }

    [Fact]
    public void Runtime_ReplacesConsumedDroneExactlyOnceAfterDeadTagAndEggEvidence()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"), Unit(4, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        var buildAccepted = new ResponseAction();
        buildAccepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(buildAccepted);

        var consumed = ObservationWithDeadTags(
            100, 0, 12, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(6, "Larva"));
        var replacement = Assert.Single(AdvanceFrame(runtime, consumed));
        Assert.Equal(1345, replacement.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(6ul, Assert.Single(replacement.ActionRaw.UnitCommand.UnitTags));

        var replacementAccepted = new ResponseAction();
        replacementAccepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(replacementAccepted);

        var replacementEgg = Unit(8, "Egg") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1345, null, null, null) }
        };
        var eggObserved = ObservationWithDeadTags(
            50, 0, 13, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), replacementEgg, Unit(7, "Larva"));

        Assert.Empty(AdvanceFrame(runtime, eggObserved));
        Assert.Empty(AdvanceFrame(runtime, eggObserved));
        Assert.Equal("AwaitingPool", runtime.State);
        Assert.True(runtime.CanProduceWorkersWhilePoolConstructs);
    }

    [Fact]
    public void Runtime_RecognizesConsumedDroneWhenItsTagMorphsIntoTheStructure()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"), Unit(4, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        var buildAccepted = new ResponseAction();
        buildAccepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(buildAccepted);

        var morphedPool = Unit(2, "SpawningPool") with { BuildProgress = 0.5f };
        var morphObserved = Observation(
            100, 0, 12, 14,
            Unit(1, "Hatchery"), morphedPool, Unit(6, "Larva"));
        var replacement = Assert.Single(AdvanceFrame(runtime, morphObserved));

        Assert.Equal(1345, replacement.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(6ul, Assert.Single(replacement.ActionRaw.UnitCommand.UnitTags));
    }

    [Fact]
    public void Runtime_ReconcilesCompletedPoolBeforeReplacementWhenBuildCallbackIsMissing()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"), Unit(4, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        // Deliberately omit OnActionResult: completed structure evidence must
        // supersede the missing callback before replacement processing.
        var completedPool = ObservationWithDeadTags(
            100, 0, 12, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(5, "SpawningPool"), Unit(6, "Larva"));

        var replacement = Assert.Single(AdvanceFrame(runtime, completedPool));

        Assert.Equal(1345, replacement.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(6ul, Assert.Single(replacement.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal("Producing", runtime.State);
    }

    [Fact]
    public void Runtime_ReconcilesReplacementEggWhenActionCallbackIsMissing()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"), Unit(4, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        // No build callback: SC2's completed Pool and consumed-Drone evidence
        // must still allow one replacement order.
        var consumed = ObservationWithDeadTags(
            100, 0, 12, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(5, "SpawningPool"), Unit(6, "Larva"));
        var replacement = Assert.Single(AdvanceFrame(runtime, consumed));
        Assert.Equal(1345, replacement.ActionRaw.UnitCommand.AbilityId);

        // Deliberately omit the replacement action callback too. The Egg is
        // authoritative evidence that the order was consumed; it clears the
        // latch without issuing another replacement.
        var replacementEgg = Unit(8, "Egg") with
        {
            HasOrders = true,
            Orders = new[] { new UnitOrderObservationFacts(1345, null, null, null) }
        };
        var eggObserved = ObservationWithDeadTags(
            50, 0, 13, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(5, "SpawningPool"), replacementEgg, Unit(7, "Larva"));

        var resumedProduction = Assert.Single(AdvanceFrame(runtime, eggObserved));
        Assert.Equal(1343, resumedProduction.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(7ul, Assert.Single(resumedProduction.ActionRaw.UnitCommand.UnitTags));
        Assert.Empty(AdvanceFrame(runtime, eggObserved));
        Assert.Equal("Producing", runtime.State);
    }

    [Fact]
    public void Runtime_KeepsReplacementReservationWhenCallbackAndEggEvidenceAreMissing()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"), Unit(4, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        var consumed = ObservationWithDeadTags(
            100, 0, 12, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(5, "SpawningPool"), Unit(6, "Larva"));
        var replacement = Assert.Single(AdvanceFrame(runtime, consumed));
        Assert.Equal(1345, replacement.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(6ul, Assert.Single(replacement.ActionRaw.UnitCommand.UnitTags));

        // Neither an action callback nor an authoritative Drone Egg is observed.
        // A new Larva appearing is not sufficient evidence to retry the order.
        var unresolved = ObservationWithDeadTags(
            50, 0, 13, 14, new HashSet<ulong> { 2 },
            Unit(1, "Hatchery"), Unit(5, "SpawningPool"), Unit(7, "Larva"));
        Assert.Empty(AdvanceFrame(runtime, unresolved));
        Assert.Empty(AdvanceFrame(runtime, unresolved));
        Assert.Equal("Producing", runtime.State);
    }

    [Fact]
    public void Runtime_DoesNotRetryAcceptedPoolBuildBeforeStructureEvidence()
    {
        using var runtime = CreateRuntime();
        var opening = Observation(300, 0, 12, 14,
            Unit(1, "Hatchery"), Unit(2, "Drone"));
        Assert.Empty(AdvanceFrame(runtime, opening));
        var query = runtime.TakeQueryRequest();
        var approved = new ResponseQuery();
        approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        for (var i = 1; i < query.Placements.Count; i++)
            approved.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.CantBuildLocationInvalid });
        runtime.OnQueryResult(approved);
        Assert.Empty(AdvanceFrame(runtime, opening)); // FSM_API consumes placement evidence in the existing production-group tick.
        Assert.Single(AdvanceFrame(runtime, opening));

        var accepted = new ResponseAction();
        accepted.Result.Add(ActionResult.Success);
        runtime.OnActionResult(accepted);

        Assert.Empty(AdvanceFrame(runtime, opening));
        Assert.Equal("AwaitingPool", runtime.State);
        Assert.Null(runtime.TakeQueryRequest());
    }

    private static IReadOnlyList<SC2APIProtocol.Action> AdvanceFrame(
        ZerglingOpeningRuntime runtime, NormalizedObservation observation)
    {
        var actions = runtime.OnFrame(observation);
        BotFsmApi.Interaction.Update(UnitBehaviorCatalog.ProductionProcessingGroup);
        return actions;
    }

    private static ZerglingOpeningRuntime CreateRuntime()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        return new ZerglingOpeningRuntime(
            new Sc2UnitFacts(104, "Drone", 1345, 50, 0, 1, 0),
            new Sc2UnitFacts(200, "SpawningPool", 1344, 200, 0, 0, 0),
            Ability(1344),
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            new HashSet<uint>());
    }

    private static Sc2AbilityFacts Ability(uint id) =>
        new(id, "Build_SpawningPool", 0, "BuildSpawningPool", "Build Spawning Pool",
            0, true, default, true, false, 1.5f, 0);

    private static NormalizedObservation Observation(
        uint minerals, uint vespene, uint foodUsed, uint foodCap,
        params UnitObservationFacts[] units) =>
        ObservationWithDeadTags(minerals, vespene, foodUsed, foodCap, new HashSet<ulong>(), units);

    private static NormalizedObservation ObservationWithDeadTags(
        uint minerals, uint vespene, uint foodUsed, uint foodCap,
        IReadOnlySet<ulong> deadUnitTags,
        params UnitObservationFacts[] units) =>
        new(100, 1, units, deadUnitTags)
        {
            Minerals = minerals, Vespene = vespene, FoodUsed = foodUsed, FoodCap = foodCap
        };

    private static UnitObservationFacts Unit(ulong tag, string kind) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, 1, 20, 20, true,
            false, false, false, false, false, 100);

}
