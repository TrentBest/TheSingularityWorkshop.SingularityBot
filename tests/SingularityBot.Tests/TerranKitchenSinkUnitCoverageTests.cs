using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class TerranKitchenSinkUnitCoverageTests
{
    public static IEnumerable<object[]> TerranRoster =>
    [
        ["Marine"], ["Marauder"], ["Reaper"], ["Ghost"],
        ["Hellion"], ["Hellbat"], ["WidowMine"], ["SiegeTank"],
        ["SiegeTankSieged"], ["Cyclone"], ["Thor"],
        ["VikingFighter"], ["VikingAssault"], ["Medivac"],
        ["Liberator"], ["LiberatorAG"], ["Raven"], ["Banshee"],
        ["Battlecruiser"]
    ];

    [Theory]
    [MemberData(nameof(TerranRoster))]
    public void Terran_combat_roster_has_unit_definition_and_expertise(string unitKind)
    {
        Assert.True(UnitDefinitions.TryGet(unitKind, out var definition), $"Missing UnitDefinition for {unitKind}.");
        Assert.NotNull(definition);
        Assert.True(UnitExpertiseProfiles.TryGet(unitKind, out var profile), $"Missing expertise profile for {unitKind}.");
        Assert.NotNull(profile);
    }

    [Fact]
    public void Raven_uses_support_air_composition_without_weapon_combat_capabilities()
    {
        Assert.True(UnitDefinitions.TryGet("Raven", out var raven));

        Assert.Contains(raven.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.FollowFsm);
        Assert.Contains(raven.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.GoalActionFsm);
        Assert.DoesNotContain(raven.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.AttackTargetFsm);
        Assert.DoesNotContain(raven.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.StutterStepFsm);
        Assert.DoesNotContain(raven.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.CombatFsm);
    }

    [Fact]
    public void Tech_progression_covers_the_Terran_kitchen_sink_structures()
    {
        var kinds = Sc2TerranTechStructureController.PlannedStructureKinds;

        Assert.Contains("Factory", kinds);
        Assert.Contains("EngineeringBay", kinds);
        Assert.Contains("Starport", kinds);
        Assert.Contains("Armory", kinds);
        Assert.Contains("GhostAcademy", kinds);
        Assert.Contains("FusionCore", kinds);
        Assert.Contains("Bunker", kinds);
        Assert.Contains("MissileTurret", kinds);
        Assert.Contains("SensorTower", kinds);
        Assert.Equal(3, Sc2TerranTechStructureController.DesiredCountFor("Barracks"));
    }

    [Fact]
    public void Medivac_is_composed_for_support_mobility_without_weapon_combat_capabilities()
    {
        Assert.True(UnitDefinitions.TryGet("Medivac", out var medivac));

        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.MoveTowardsFsm);
        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.FollowFsm);
        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.GoalActionFsm);
        Assert.DoesNotContain(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.AttackTargetFsm);
        Assert.DoesNotContain(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.StutterStepFsm);
        Assert.DoesNotContain(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.CombatFsm);
    }
}
