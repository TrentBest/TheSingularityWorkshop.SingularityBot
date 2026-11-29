using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2AtomicActionTranslatorTests
{
    private static readonly Sc2AtomicAbilitySet Abilities = new(
        Move: 16, Attack: 23, Patrol: 17, Stop: 4, HoldPosition: 18, Smart: 1, Repair: 316,
        KnownAbilityIds: new HashSet<uint> { 999, 1000, 1001 });

    [Theory]
    [InlineData(Sc2AtomicActionKind.Move, 16)]
    [InlineData(Sc2AtomicActionKind.AttackMove, 23)]
    [InlineData(Sc2AtomicActionKind.Patrol, 17)]
    [InlineData(Sc2AtomicActionKind.Stop, 4)]
    [InlineData(Sc2AtomicActionKind.HoldPosition, 18)]
    public void TranslatesCoreMovementAndControlAtoms(Sc2AtomicActionKind kind, uint abilityId)
    {
        var intent = kind is Sc2AtomicActionKind.Move or Sc2AtomicActionKind.AttackMove or Sc2AtomicActionKind.Patrol
            ? new Sc2AtomicActionIntent(10, kind, TargetX: 20, TargetY: 30)
            : new Sc2AtomicActionIntent(10, kind);
        var action = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { intent }, Snapshot(Fact(10, "Marine", UnitAlliance.Self)), Abilities));
        var command = action.ActionRaw.UnitCommand;

        Assert.Equal((int)abilityId, command.AbilityId);
        Assert.Equal(new[] { 10UL }, command.UnitTags);
        if (intent.TargetX.HasValue)
        {
            Assert.Equal(20, command.TargetWorldSpacePos.X);
            Assert.Equal(30, command.TargetWorldSpacePos.Y);
        }
    }

    [Fact]
    public void AttackUnitRequiresVisibleEnemyTarget()
    {
        var own = Fact(10, "Marine", UnitAlliance.Self);
        var enemy = Fact(20, "Marine", UnitAlliance.Enemy);
        var action = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.AttackUnit, TargetUnitTag: 20) },
            Snapshot(own, enemy), Abilities));

        Assert.Equal(20UL, action.ActionRaw.UnitCommand.TargetUnitTag);
        Assert.Equal(23, action.ActionRaw.UnitCommand.AbilityId);

        var friendlyTarget = Fact(20, "Marine", UnitAlliance.Self);
        Assert.Empty(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.AttackUnit, TargetUnitTag: 20) },
            Snapshot(own, friendlyTarget), Abilities));
    }

    [Fact]
    public void RepairRequiresVisibleFriendlyDamagedTarget()
    {
        var worker = Fact(10, "SCV", UnitAlliance.Self);
        var damagedBuilding = Fact(20, "Barracks", UnitAlliance.Self) with
        {
            Health = 400,
            HealthMax = 1000,
            BuildProgress = 1
        };
        var action = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.RepairTarget, TargetUnitTag: 20) },
            Snapshot(worker, damagedBuilding), Abilities));

        Assert.Equal(316, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(20UL, action.ActionRaw.UnitCommand.TargetUnitTag);

        var fullHealth = damagedBuilding with { Health = 1000 };
        Assert.Empty(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.RepairTarget, TargetUnitTag: 20) },
            Snapshot(worker, fullHealth), Abilities));
    }

    [Fact]
    public void CastActionsRequireExplicitAbilityAndValidTarget()
    {
        var own = Fact(10, "Ghost", UnitAlliance.Self);
        var snapshot = Snapshot(own, Fact(20, "Marine", UnitAlliance.Enemy));

        var positionCast = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastAtPosition,
                AbilityId: 999, TargetX: 15, TargetY: 16) }, snapshot, Abilities));
        Assert.Equal(999, positionCast.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(15, positionCast.ActionRaw.UnitCommand.TargetWorldSpacePos.X);

        var unitCast = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastOnUnit,
                AbilityId: 1000, TargetUnitTag: 20) }, snapshot, Abilities));
        Assert.Equal(1000, unitCast.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(20UL, unitCast.ActionRaw.UnitCommand.TargetUnitTag);

        Assert.Empty(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastAtPosition,
                AbilityId: 0, TargetX: float.NaN, TargetY: 0) }, snapshot, Abilities));
    }

    [Fact]
    public void MoveToUnitAndSelfCastSupportFollowAndCloakStyleAtoms()
    {
        var ghost = Fact(10, "Ghost", UnitAlliance.Self);
        var medivac = Fact(20, "Medivac", UnitAlliance.Self);
        var observation = Snapshot(ghost, medivac);

        var follow = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.MoveToUnit,
                TargetUnitTag: 20) }, observation, Abilities));
        Assert.Equal(16, follow.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(20UL, follow.ActionRaw.UnitCommand.TargetUnitTag);

        var cloak = Assert.Single(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastOnSelf,
                AbilityId: 1001) }, observation, Abilities));
        Assert.Equal(1001, cloak.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(0UL, cloak.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Fact]
    public void CastActionsRejectAbilityIdsNotPresentInMatchGameData()
    {
        var observation = Snapshot(Fact(10, "Ghost", UnitAlliance.Self),
            Fact(20, "Marine", UnitAlliance.Enemy));

        Assert.Empty(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastAtPosition,
                AbilityId: 777, TargetX: 1, TargetY: 2) }, observation, Abilities));
        Assert.Empty(Sc2AtomicActionTranslator.Translate(
            new[] { new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.CastOnUnit,
                AbilityId: 777, TargetUnitTag: 20) }, observation, Abilities));
    }

    [Fact]
    public void NeverCommandsHiddenDeadOrDuplicateIssuers()
    {
        var visible = Fact(10, "Marine", UnitAlliance.Self);
        var hidden = Fact(11, "Marine", UnitAlliance.Self) with { Visibility = UnitVisibility.Snapshot };
        var observation = new NormalizedObservation(100, 1,
            new[] { visible, hidden }, new HashSet<ulong> { 12 });

        var actions = Sc2AtomicActionTranslator.Translate(new[]
        {
            new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.Stop),
            new Sc2AtomicActionIntent(10, Sc2AtomicActionKind.HoldPosition),
            new Sc2AtomicActionIntent(11, Sc2AtomicActionKind.Stop),
            new Sc2AtomicActionIntent(12, Sc2AtomicActionKind.Stop)
        }, observation, Abilities);

        Assert.Single(actions);
        Assert.Equal(4, actions[0].ActionRaw.UnitCommand.AbilityId);
    }

    private static NormalizedObservation Snapshot(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Fact(ulong tag, string kind, UnitAlliance alliance) =>
        new(tag, 1, kind, alliance == UnitAlliance.Self ? 1 : 2,
            alliance, UnitVisibility.Visible, 45, 45, 0, 0, 1, 10, 10, true,
            false, false, false, false, false, 100);
}
