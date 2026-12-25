using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2RaceProductionActionTranslatorTests
{
    [Fact]
    public void ZerglingTranslation_AccountsForPairCostAndEmitsOneCommandPerLarva()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            minerals: 100, vespene: 0, foodUsed: 10, foodCap: 20,
            Unit(1, "Larva"),
            Unit(2, "Larva"),
            Unit(3, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            desiredRemainingUnits: 4,
            new HashSet<ulong>());

        Assert.False(result.IsBlocked);
        Assert.Equal(2, result.Actions.Count);
        Assert.Equal(new ulong[] { 1, 2 }, result.ProducerTags);
        Assert.Equal(100u, result.ReservedMinerals);
        Assert.Equal(0u, result.ReservedVespene);
        Assert.Equal(2f, result.ReservedFood);
        Assert.Equal(4, result.ExpectedOutputUnits);
        Assert.All(result.Actions, action =>
        {
            Assert.Equal(1343, action.ActionRaw.UnitCommand.AbilityId);
            Assert.False(action.ActionRaw.UnitCommand.QueueCommand);
        });
    }

    [Fact]
    public void ZerglingTranslation_DoesNotIssueWhenSpawningPoolIsIncomplete()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            100, 0, 10, 20,
            Unit(1, "Larva"),
            Unit(3, "SpawningPool", buildProgress: 0.99f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>());

        Assert.True(result.IsBlocked);
        Assert.Contains("completed", result.BlockReason);
    }

    [Fact]
    public void ZealotTranslation_FailsClosedWithoutPositiveGatewayPowerEvidence()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.zealot.v1");
        var observation = Observation(
            100, 0, 10, 20,
            Unit(10, "Gateway"),
            Unit(11, "Pylon", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(73, "Zealot", 916, 100, 0, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            observation,
            1,
            new HashSet<ulong>());

        Assert.True(result.IsBlocked);
        Assert.Contains("power", result.BlockReason.ToLowerInvariant());
    }

    [Fact]
    public void Translation_ExcludesBusyDeadAndReservedProducers()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            100, 0, 10, 20,
            new[]
            {
                Unit(1, "Larva"),
                Unit(2, "Larva", hasOrders: true),
                Unit(3, "Larva"),
                Unit(4, "SpawningPool", buildProgress: 1f)
            },
            new HashSet<ulong> { 3 });

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            4,
            new HashSet<ulong> { 1 });

        Assert.True(result.IsBlocked);
        Assert.Empty(result.ProducerTags);
    }


    [Fact]
    public void ZealotTranslation_OnlyUsesGatewaysWithPositivePowerEvidence()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.zealot.v1");
        var observation = Observation(
            200, 0, 10, 20,
            Unit(10, "Gateway"),
            Unit(11, "Gateway") with { HasPowerEvidence = true, IsPowered = true },
            Unit(12, "Pylon", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(73, "Zealot", 916, 100, 0, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>(),
            gateway => gateway.HasPowerEvidence && gateway.IsPowered);

        Assert.False(result.IsBlocked);
        Assert.Single(result.Actions);
        Assert.Equal(new ulong[] { 11 }, result.ProducerTags);
        Assert.Equal(916, result.Actions[0].ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(100u, result.ReservedMinerals);
    }

    [Fact]
    public void ZealotTranslation_DoesNotTrustCallerPredicateWithoutCapturedPowerFacts()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.zealot.v1");
        var observation = Observation(
            200, 0, 10, 20,
            Unit(10, "Gateway"),
            Unit(11, "Pylon", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(73, "Zealot", 916, 100, 0, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            observation,
            1,
            new HashSet<ulong>(),
            _ => true);

        Assert.True(result.IsBlocked);
        Assert.Contains("power", result.BlockReason.ToLowerInvariant());
        Assert.Empty(result.ProducerTags);
    }

    [Fact]
    public void ZealotTranslation_RejectsExplicitlyUnpoweredGatewayEvenWhenPylonIsCompleted()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.zealot.v1");
        var observation = Observation(
            200, 0, 10, 20,
            Unit(10, "Gateway") with { HasPowerEvidence = true, IsPowered = false },
            Unit(11, "Pylon", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(73, "Zealot", 916, 100, 0, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            observation,
            1,
            new HashSet<ulong>(),
            gateway => gateway.HasPowerEvidence && gateway.IsPowered);

        Assert.True(result.IsBlocked);
        Assert.Contains("power", result.BlockReason.ToLowerInvariant());
        Assert.Empty(result.ProducerTags);
    }

    [Fact]
    public void ZerglingTranslation_DoesNotOverspendWhenResourcesCannotCoverOnePair()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            49, 0, 10, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>());

        Assert.True(result.IsBlocked);
        Assert.Contains("resources or supply", result.BlockReason);
        Assert.Empty(result.ProducerTags);
    }

    [Fact]
    public void ZerglingTranslation_BlocksAtSupplyCapEvenWhenResourcesAndLarvaAreAvailable()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            500, 100, 20, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>());

        Assert.True(result.IsBlocked);
        Assert.Contains("resources or supply", result.BlockReason);
        Assert.Empty(result.ProducerTags);
    }

    [Fact]
    public void ZerglingTranslation_AllowsExactlyOnePairWhenExactlyOneSupplyIsFree()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            50, 0, 19, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>());

        Assert.False(result.IsBlocked);
        Assert.Single(result.Actions);
        Assert.Equal(1f, result.ReservedFood);
        Assert.Equal(2, result.ExpectedOutputUnits);
    }

    [Fact]
    public void QueenTranslation_UsesHatcheryDirectlyAndNeverRequiresLarva()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.queen.v1");
        var observation = Observation(
            175, 0, 10, 20,
            Unit(10, "Hatchery"),
            Unit(11, "Larva"),
            Unit(12, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(126, "Queen", 1632, 175, 0, 2, 0),
            new Sc2UnitFacts(86, "Hatchery", 1152, 300, 0, 0, 0),
            observation,
            1);

        Assert.False(result.IsBlocked);
        Assert.Equal(new ulong[] { 10 }, result.ProducerTags);
        Assert.Equal(1632, result.Actions[0].ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(10ul, Assert.Single(result.Actions[0].ActionRaw.UnitCommand.UnitTags));
        Assert.Equal(175u, result.ReservedMinerals);
        Assert.DoesNotContain(11ul, result.ProducerTags);
    }

    [Fact]
    public void QueenTranslation_UsesLairOrHiveAsEquivalentTownHallProducer()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.queen.v1");
        var observation = Observation(
            150, 0, 10, 20,
            Unit(10, "Lair"),
            Unit(11, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(126, "Queen", 1632, 150, 0, 2, 0),
            new Sc2UnitFacts(86, "Hatchery", 1152, 300, 0, 0, 0),
            observation,
            1);

        Assert.False(result.IsBlocked);
        Assert.Equal(new ulong[] { 10 }, result.ProducerTags);
        Assert.Equal(1632, result.Actions[0].ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(150u, result.ReservedMinerals);
        Assert.Equal(2f, result.ReservedFood);
    }

    [Fact]
    public void QueenTranslation_RejectsIncompleteLairEvenWhenPoolIsComplete()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.queen.v1");
        var observation = Observation(
            150, 0, 10, 20,
            Unit(10, "Lair", buildProgress: 0.99f),
            Unit(11, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(126, "Queen", 1632, 150, 0, 2, 0),
            new Sc2UnitFacts(86, "Hatchery", 1152, 300, 0, 0, 0),
            observation,
            1);

        Assert.True(result.IsBlocked);
        Assert.Empty(result.ProducerTags);
    }

    [Fact]
    public void Translation_UsesEconomyInventoryForCombinedMineralGasAndSupplyBudget()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.stalker.v1");
        var observation = Observation(
            250, 100, 10, 14,
            Unit(10, "Gateway") with { HasPowerEvidence = true, IsPowered = true },
            Unit(11, "Gateway") with { HasPowerEvidence = true, IsPowered = true },
            Unit(12, "Pylon", buildProgress: 1f),
            Unit(13, "CyberneticsCore", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(74, "Stalker", 919, 125, 50, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>(),
            gateway => gateway.HasPowerEvidence && gateway.IsPowered);

        Assert.False(result.IsBlocked);
        Assert.Equal(2, result.Actions.Count);
        Assert.Equal(250u, result.ReservedMinerals);
        Assert.Equal(100u, result.ReservedVespene);
        Assert.Equal(4f, result.ReservedFood);
        Assert.Equal(2, result.ExpectedOutputUnits);
    }

    [Fact]
    public void Translation_RespectsStrategicMineralAndGasReservations()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            100, 100, 10, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var blocked = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>(),
            reservedMinerals: 51);

        Assert.True(blocked.IsBlocked);
        Assert.Contains("resources or supply", blocked.BlockReason);

        var stalkerProfile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "protoss.stalker.v1");
        var protossObservation = Observation(
            200, 100, 10, 20,
            Unit(10, "Gateway") with { HasPowerEvidence = true, IsPowered = true },
            Unit(11, "Pylon", buildProgress: 1f),
            Unit(12, "CyberneticsCore", buildProgress: 1f));
        var gasReserved = Sc2RaceProductionActionTranslator.Translate(
            stalkerProfile,
            new Sc2UnitFacts(74, "Stalker", 919, 125, 50, 2, 0),
            new Sc2UnitFacts(62, "Gateway", 0, 0, 0, 0, 0),
            protossObservation,
            1,
            new HashSet<ulong>(),
            gateway => gateway.HasPowerEvidence && gateway.IsPowered,
            reservedVespene: 51);

        Assert.True(gasReserved.IsBlocked);
        Assert.Contains("resources or supply", gasReserved.BlockReason);
    }

    [Fact]
    public void Translation_RespectsStrategicFoodReservation()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            100, 0, 19, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>(),
            reservedFood: 1f);

        Assert.True(result.IsBlocked);
        Assert.Contains("resources or supply", result.BlockReason);
    }

    [Fact]
    public void Translation_FailsClosedForInvalidStrategicFoodReservation()
    {
        var profile = Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .Single(item => item.ModeId == "zerg.zergling.v1");
        var observation = Observation(
            100, 0, 10, 20,
            Unit(1, "Larva"),
            Unit(2, "SpawningPool", buildProgress: 1f));

        var result = Sc2RaceProductionActionTranslator.Translate(
            profile,
            new Sc2UnitFacts(105, "Zergling", 1343, 25, 0, 0.5f, 0),
            new Sc2UnitFacts(151, "Larva", 0, 0, 0, 0, 0),
            observation,
            2,
            new HashSet<ulong>(),
            reservedFood: float.NaN);

        Assert.True(result.IsBlocked);
        Assert.Contains("reservation is invalid", result.BlockReason);
    }

    private static NormalizedObservation Observation(
        uint minerals,
        uint vespene,
        uint foodUsed,
        uint foodCap,
        params UnitObservationFacts[] units) =>
        Observation(minerals, vespene, foodUsed, foodCap, units, new HashSet<ulong>());

    private static NormalizedObservation Observation(
        uint minerals,
        uint vespene,
        uint foodUsed,
        uint foodCap,
        UnitObservationFacts[] units,
        IReadOnlySet<ulong> dead) =>
        new(100, 1, units, dead)
        {
            Minerals = minerals,
            Vespene = vespene,
            FoodUsed = foodUsed,
            FoodCap = foodCap
        };

    private static UnitObservationFacts Unit(
        ulong tag,
        string kind,
        float buildProgress = 1f,
        bool hasOrders = false) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, buildProgress, 10, 10, true,
            false, hasOrders, false, false, false, 100);
}
