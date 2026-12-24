using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2RaceProductionProfileCatalogTests
{
    [Fact]
    public void TerranMarineProfile_ResolvesAgainstAuthoritativeMatchData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        var catalog = Sc2GameDataCatalog.Create(data);
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        Assert.True(profiles.TryResolveGameData(
            "terran.marine.v1", Race.Terran, catalog,
            out var profile, out var target, out var producer, out var error));
        Assert.Equal("Marine", target.Name);
        Assert.Equal((uint)560, target.AbilityId);
        Assert.Equal("Barracks", producer.Name);
        Assert.Equal("Barracks", Assert.Single(profile.RequiredCompletedUnits));
        Assert.Empty(error);
    }

    [Fact]
    public void TerranMarineProfile_RejectsWrongRaceAndAmbiguousMatchData()
    {
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50 });

        Assert.False(profiles.TryResolveGameData(
            "terran.marine.v1", Race.Zerg, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var raceError));
        Assert.Contains("requires race Terran", raceError);

        data.Units.Add(new UnitTypeData { UnitId = 49, Name = "Marine", AbilityId = 561, MineralCost = 50 });
        Assert.False(profiles.TryResolveGameData(
            "terran.marine.v1", Race.Terran, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var ambiguityError));
        Assert.Contains("missing or ambiguous", ambiguityError);
    }

    [Fact]
    public void TerranMarineProfile_FailsClosedWhenBarracksIsMissing()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50 });

        Assert.False(Sc2RaceProductionProfileCatalog.CreateDefault().TryResolveGameData(
            "terran.marine.v1", Race.Terran, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var error));
        Assert.Contains("Barracks", error);
    }

    [Fact]
    public void ZerglingProfile_ResolvesTargetProducerAndPrerequisiteFromAuthoritativeData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 105, Name = "Zergling", AbilityId = TrainAbilityId(), MineralCost = 25, FoodRequired = 0.5f });
        data.Units.Add(new UnitTypeData { UnitId = 151, Name = "Larva" });
        data.Units.Add(new UnitTypeData { UnitId = 89, Name = "SpawningPool", AbilityId = 1162, MineralCost = 200 });
        var catalog = Sc2GameDataCatalog.Create(data);
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        Assert.True(profiles.TryResolveGameData(
            "zerg.zergling.v1", Race.Zerg, catalog,
            out var profile, out var target, out var producer, out var error));
        Assert.Equal("Zergling", target.Name);
        Assert.Equal("Larva", producer.Name);
        Assert.Equal("SpawningPool", Assert.Single(profile.RequiredCompletedUnits));
        Assert.Empty(error);
    }

    [Fact]
    public void ZergQueenProfile_RequiresSpawningPoolAndResolvesHatcheryProduction()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 126, Name = "Queen", AbilityId = 1632, MineralCost = 150, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 86, Name = "Hatchery", AbilityId = 1152, MineralCost = 300 });
        data.Units.Add(new UnitTypeData { UnitId = 89, Name = "SpawningPool", AbilityId = 1162, MineralCost = 200 });
        data.Units.Add(new UnitTypeData { UnitId = 150, Name = "Lair", AbilityId = 1216, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = HiveUnitId(), Name = "Hive", AbilityId = 1218, MineralCost = 200 });
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        Assert.True(profiles.TryResolveGameData(
            "zerg.queen.v1", Race.Zerg, Sc2GameDataCatalog.Create(data),
            out var profile, out var target, out var producer, out var error));
        Assert.Equal("Queen", target.Name);
        Assert.Equal("Hatchery", producer.Name);
        Assert.Equal("SpawningPool", Assert.Single(profile.RequiredCompletedUnits));
        Assert.Equal(new[] { "Lair", "Hive" }, profile.AdditionalProducerUnits);
        Assert.Empty(error);
    }

    [Fact]
    public void OpeningCatalog_RegistersExecutableZergQueenProgression()
    {
        Assert.True(OpeningCatalog.CreateDefault().TryCreate("zerg.queen.v1", out var opener));
        Assert.IsType<ZergQueenOpener>(opener);
        Assert.Equal("zerg.queen.v1", opener.ModeId);
    }

    [Fact]
    public void ZergQueenProfile_FailsClosedWhenSpawningPoolIsMissing()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 126, Name = "Queen", AbilityId = 1632, MineralCost = 150, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 86, Name = "Hatchery", AbilityId = 1152, MineralCost = 300 });

        Assert.False(Sc2RaceProductionProfileCatalog.CreateDefault().TryResolveGameData(
            "zerg.queen.v1", Race.Zerg, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var error));
        Assert.Contains("SpawningPool", error);
    }

    [Fact]
    public void ZealotProfile_RequiresPowerEvidenceAndRejectsWrongRace()
    {
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();
        Assert.True(profiles.TryResolve("protoss.zealot.v1", out var profile));
        Assert.True(profile.RequiresPoweredProducer);

        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 73, Name = "Zealot", AbilityId = 916, MineralCost = 100, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId =  gatewayUnitId(), Name = "Gateway" });
        data.Units.Add(new UnitTypeData { UnitId = 60, Name = "Pylon", AbilityId = 881, MineralCost = 100, FoodProvided = 8 });
        Assert.False(profiles.TryResolveGameData(
            "protoss.zealot.v1", Race.Zerg, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var error));
        Assert.Contains("requires race Protoss", error);
    }

    [Fact]
    public void ZerglingProfile_FailsClosedWhenPrerequisiteIsAbsent()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 105, Name = "Zergling", AbilityId = 1343, MineralCost = 25 });
        data.Units.Add(new UnitTypeData { UnitId = 151, Name = "Larva" });

        Assert.False(Sc2RaceProductionProfileCatalog.CreateDefault().TryResolveGameData(
            "zerg.zergling.v1", Race.Zerg, Sc2GameDataCatalog.Create(data),
            out _, out _, out _, out var error));
        Assert.Contains("SpawningPool", error);
    }


    [Fact]
    public void Catalog_RejectsNonPositiveUnitsPerOrder()
    {
        var invalid = new Sc2RaceProductionProfile(
            "test.invalid.v1", Race.Zerg, "Zergling", "Larva",
            Array.Empty<string>(), false, "Invalid test profile.")
        {
            UnitsPerOrder = 0
        };

        Assert.Throws<ArgumentException>(() =>
            new Sc2RaceProductionProfileCatalog(new[] { invalid }));
    }

    private static uint TrainAbilityId() => 1343;
    private static uint HiveUnitId() => 101;
    private static uint gatewayUnitId() => 62;
}
