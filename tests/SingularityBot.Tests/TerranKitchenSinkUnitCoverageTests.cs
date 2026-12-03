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
    public void Medivac_is_composed_with_mobile_combat_and_follow_capabilities()
    {
        Assert.True(UnitDefinitions.TryGet("Medivac", out var medivac));

        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.MoveTowardsFsm);
        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.FollowFsm);
        Assert.Contains(medivac.Capabilities, capability =>
            capability.FsmName == UnitBehaviorCatalog.CombatFsm);
    }
}
