using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2MobileFsmActionTranslatorTests
{
    [Theory]
    [InlineData(BehaviorCommand.FollowTarget)]
    [InlineData(BehaviorCommand.MoveTowardsTarget)]
    public void TranslatesSupportedMovementIntentsForVisibleMobileUnits(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, command == BehaviorCommand.FollowTarget ? 20UL : null,
            command == BehaviorCommand.MoveTowardsTarget ? 20UL : null);
        var target = Fact(20, "Marine", UnitAlliance.Self);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self), target);

        var action = Assert.Single(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, command) },
            new[] { mover }, observation, GameData()));

        Assert.Equal(16, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(10UL, Assert.Single(action.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(20UL, action.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Fact]
    public void UsesTargetCapturedByTheDetailedWinningIntent()
    {
        var mover = Context(10, "Medivac", false, 20, null);
        var observation = Snapshot(
            Fact(10, "Medivac", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Self),
            Fact(21, "Marine", UnitAlliance.Self));

        var action = Assert.Single(Sc2MobileFsmActionTranslator.Translate(
            new[]
            {
                new BehaviorIntent(10, BehaviorCommand.FollowTarget, TargetUnitTag: 21,
                    DestinationX: 42, DestinationY: 24)
            },
            new[] { mover }, observation, GameData()));

        Assert.Equal(21UL, action.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Theory]
    [InlineData(BehaviorCommand.ScoutSector)]
    [InlineData(BehaviorCommand.ContainSector)]
    public void TranslatesSectorMovementUsingTheCapturedPlannerDestination(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, null, null);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        var action = Assert.Single(Sc2MobileFsmActionTranslator.Translate(
            new[]
            {
                new BehaviorIntent(10, command, DestinationX: 31.5f, DestinationY: 42.25f)
            },
            new[] { mover }, observation, GameData()));

        Assert.Equal(16, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(10UL, Assert.Single(action.ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(31.5f, action.ActionRaw.UnitCommand.TargetWorldSpacePos.X);
        Assert.Equal(42.25f, action.ActionRaw.UnitCommand.TargetWorldSpacePos.Y);
    }

    [Theory]
    [InlineData(BehaviorCommand.ScoutSector)]
    [InlineData(BehaviorCommand.ContainSector)]
    public void RejectsSectorMovementWithoutACompleteFiniteDestination(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, null, null);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(10, command, DestinationX: 31.5f) },
            new[] { mover }, observation, GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(10, command, DestinationX: float.NaN, DestinationY: 42f) },
            new[] { mover }, observation, GameData()));
    }

    [Theory]
    [InlineData(BehaviorCommand.ScoutSector)]
    [InlineData(BehaviorCommand.ContainSector)]
    public void DoesNotOverrideControllerOwnedSectorMovement(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, null, null);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[]
            {
                new BehaviorIntent(10, command, DestinationX: 31.5f, DestinationY: 42.25f)
            },
            new[] { mover }, observation, GameData(), new HashSet<ulong> { 10 }));
    }

    [Theory]
    [InlineData(BehaviorCommand.ScoutSector)]
    [InlineData(BehaviorCommand.ContainSector)]
    public void RejectsSectorMovementForInvalidOrHiddenMovers(BehaviorCommand command)
    {
        var invalid = Context(10, "Medivac", false, null, null);
        invalid.IsValid = false;
        var hidden = Context(11, "Medivac", false, null, null);
        hidden.Apply(Fact(11, "Medivac", UnitAlliance.Self) with
        {
            Visibility = UnitVisibility.Snapshot
        });
        var observation = Snapshot(
            Fact(10, "Medivac", UnitAlliance.Self),
            Fact(11, "Medivac", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(10, command, DestinationX: 31.5f, DestinationY: 42.25f) },
            new[] { invalid }, observation, GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(11, command, DestinationX: 31.5f, DestinationY: 42.25f) },
            new[] { hidden }, observation, GameData()));
    }

    [Theory]
    [InlineData(BehaviorCommand.MoveAwayFromTarget)]
    [InlineData(BehaviorCommand.RetreatToSafety)]
    [InlineData(BehaviorCommand.FlankLeftOfTarget)]
    [InlineData(BehaviorCommand.FlankRightOfTarget)]
    public void TranslatesTacticalMovementOnlyToItsExplicitDestination(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, null, null);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        var action = Assert.Single(Sc2MobileFsmActionTranslator.Translate(
            new[]
            {
                new BehaviorIntent(10, command, DestinationX: 18.75f, DestinationY: 27.5f)
            },
            new[] { mover }, observation, GameData()));

        Assert.Equal(16, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(18.75f, action.ActionRaw.UnitCommand.TargetWorldSpacePos.X);
        Assert.Equal(27.5f, action.ActionRaw.UnitCommand.TargetWorldSpacePos.Y);
    }

    [Theory]
    [InlineData(BehaviorCommand.MoveAwayFromTarget)]
    [InlineData(BehaviorCommand.RetreatToSafety)]
    [InlineData(BehaviorCommand.FlankLeftOfTarget)]
    [InlineData(BehaviorCommand.FlankRightOfTarget)]
    public void RejectsTacticalMovementWithoutAnExplicitFiniteDestination(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, null, null);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(10, command) },
            new[] { mover }, observation, GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new BehaviorIntent(10, command, DestinationX: 18.75f, DestinationY: float.PositiveInfinity) },
            new[] { mover }, observation, GameData()));
    }

    [Fact]
    public void RejectsHiddenOrMissingTargetsAndMissingMoveAbility()
    {
        var mover = Context(10, "Medivac", false, 20, null);
        var hiddenTarget = Fact(20, "Marine", UnitAlliance.Self) with
        {
            Visibility = UnitVisibility.Snapshot
        };
        var intent = new[] { new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.FollowTarget) };

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            intent, new[] { mover }, Snapshot(Fact(10, "Medivac", UnitAlliance.Self), hiddenTarget), GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            intent, new[] { mover }, Snapshot(Fact(10, "Medivac", UnitAlliance.Self)), GameData()));

        var noMove = new ResponseData();
        noMove.Abilities.Add(new AbilityData { AbilityId = 23, LinkName = "Attack" });
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            intent, new[] { mover },
            Snapshot(Fact(10, "Medivac", UnitAlliance.Self), Fact(20, "Marine", UnitAlliance.Self)),
            Sc2GameDataCatalog.Create(noMove)));
    }

    [Fact]
    public void RejectsMovementTargetsThatResolveToTheIssuingUnit()
    {
        var mover = Context(10, "Medivac", false, 10, 10);
        var observation = Snapshot(Fact(10, "Medivac", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.FollowTarget) },
            new[] { mover }, observation, GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.MoveTowardsTarget) },
            new[] { mover }, observation, GameData()));
    }

    [Fact]
    public void PreservesWorkerAndMarineOwnershipAndIgnoresUnsupportedTactics()
    {
        var worker = Context(10, "SCV", true, 20, 20);
        var marine = Context(11, "Marine", false, 20, 20);
        var medivac = Context(12, "Medivac", false, 20, 20);
        var contexts = new[] { worker, marine, medivac };
        var observation = Snapshot(
            Fact(10, "SCV", UnitAlliance.Self),
            Fact(11, "Marine", UnitAlliance.Self),
            Fact(12, "Medivac", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Self));
        var intents = new[]
        {
            new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.FollowTarget),
            new KeyValuePair<ulong, BehaviorCommand>(11, BehaviorCommand.MoveTowardsTarget),
            new KeyValuePair<ulong, BehaviorCommand>(12, BehaviorCommand.MoveAwayFromTarget)
        };

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(intents, contexts, observation, GameData()));
    }

    [Theory]
    [InlineData(BehaviorCommand.MoveAwayFromTarget)]
    [InlineData(BehaviorCommand.PatrolRoute)]
    [InlineData(BehaviorCommand.FlankLeftOfTarget)]
    [InlineData(BehaviorCommand.FlankRightOfTarget)]
    [InlineData(BehaviorCommand.AttackTarget)]
    [InlineData(BehaviorCommand.DefendWorkerLine)]
    [InlineData(BehaviorCommand.AdvanceToObjective)]
    [InlineData(BehaviorCommand.AttackVisibleThreat)]
    [InlineData(BehaviorCommand.RetreatToSafety)]
    [InlineData(BehaviorCommand.RegroupWithArmy)]
    [InlineData(BehaviorCommand.HoldRallyPoint)]
    [InlineData(BehaviorCommand.EngageObjective)]
    [InlineData(BehaviorCommand.FallbackToRally)]
    [InlineData(BehaviorCommand.StutterStepMove)]
    public void DoesNotTranslateUnsupportedTacticalIntents(BehaviorCommand command)
    {
        var mover = Context(10, "Medivac", false, 20, 20);
        var observation = Snapshot(
            Fact(10, "Medivac", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, command) },
            new[] { mover }, observation, GameData()));
    }

    [Fact]
    public void RejectsInvalidOrNonVisibleMoverContexts()
    {
        var invalid = Context(10, "Medivac", false, 20, null);
        invalid.IsValid = false;
        var hidden = Context(11, "Medivac", false, 20, null);
        hidden.Apply(Fact(11, "Medivac", UnitAlliance.Self) with
        {
            Visibility = UnitVisibility.Snapshot
        });
        var observation = Snapshot(
            Fact(10, "Medivac", UnitAlliance.Self),
            Fact(11, "Medivac", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.FollowTarget) },
            new[] { invalid }, observation, GameData()));
        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(11, BehaviorCommand.FollowTarget) },
            new[] { hidden }, observation, GameData()));
    }

    [Fact]
    public void DoesNotOverrideUnitsAlreadyCommandedByControllers()
    {
        var mover = Context(10, "Medivac", false, 20, null);
        var observation = Snapshot(
            Fact(10, "Medivac", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Self));

        Assert.Empty(Sc2MobileFsmActionTranslator.Translate(
            new[] { new KeyValuePair<ulong, BehaviorCommand>(10, BehaviorCommand.FollowTarget) },
            new[] { mover }, observation, GameData(), new HashSet<ulong> { 10 }));
    }

    private static UnitBehaviorContext Context(
        ulong tag, string kind, bool worker, ulong? followTarget, ulong? moveTarget)
    {
        var context = new UnitBehaviorContext(tag, $"{kind}:{tag}", kind, worker, _ => { })
        {
            FollowTargetTag = followTarget,
            MoveTowardsTargetTag = moveTarget
        };
        context.Apply(Fact(tag, kind, UnitAlliance.Self));
        return context;
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Abilities.Add(new AbilityData { AbilityId = 16, LinkName = "Move" });
        data.Abilities.Add(new AbilityData { AbilityId = 23, LinkName = "Attack" });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(ulong tag, string kind, UnitAlliance alliance) =>
        new(tag, 1, kind, alliance == UnitAlliance.Self ? 1 : 2,
            alliance, UnitVisibility.Visible, 45, 45, 0, 0, 1, 10, 10, true,
            false, false, false, false, false, 100);
}
