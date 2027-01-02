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
    public void TerranCoreRosterProfiles_ResolveThroughAuthoritativeProducerAndPrerequisiteData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 27, Name = "Factory", AbilityId = 328, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 28, Name = "Starport", AbilityId = 329, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        data.Units.Add(new UnitTypeData { UnitId = 49, Name = "Reaper", AbilityId = 561, MineralCost = 50, VespeneCost = 50, FoodRequired = 1 });
        data.Units.Add(new UnitTypeData { UnitId = 53, Name = "Hellion", AbilityId = 562, MineralCost = 100, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 498, Name = "WidowMine", AbilityId = 562, MineralCost = 75, VespeneCost = 25, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 54, Name = "Medivac", AbilityId = 563, MineralCost = 100, VespeneCost = 100, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 55, Name = "VikingFighter", AbilityId = 564, MineralCost = 150, VespeneCost = 75, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 689, Name = "Liberator", AbilityId = 565, MineralCost = 150, VespeneCost = 150, FoodRequired = 3 });
        var catalog = Sc2GameDataCatalog.Create(data);
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        var expected = new[]
        {
            ("terran.marine.v1", "Marine", "Barracks"),
            ("terran.reaper.v1", "Reaper", "Barracks"),
            ("terran.hellion.v1", "Hellion", "Factory"),
            ("terran.widow-mine.v1", "WidowMine", "Factory"),
            ("terran.medivac.v1", "Medivac", "Starport"),
            ("terran.viking-fighter.v1", "VikingFighter", "Starport"),
            ("terran.liberator.v1", "Liberator", "Starport")
        };

        foreach (var (mode, targetName, producerName) in expected)
        {
            Assert.True(profiles.TryResolveGameData(
                mode, Race.Terran, catalog,
                out var profile, out var target, out var producer, out var error), error);
            Assert.Equal(targetName, target.Name);
            Assert.Equal(producerName, producer.Name);
            Assert.Contains(producerName, profile.RequiredCompletedUnits);
        }

        Assert.Equal(expected.Length, profiles.Profiles.Count(profile => profile.Race == Race.Terran));
    }

    [Fact]
    public void Catalog_ResolvesDeclaredAlternativeWhenPrimaryProducerIsAbsent()
    {
        var profile = new Sc2RaceProductionProfile(
            "terran.marine.alt.v1", Race.Terran, "Marine", "Barracks",
            Array.Empty<string>(), false, "Alternative producer test.")
        {
            AdditionalProducerUnits = new[] { "Factory" }
        };
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 48, Name = "Marine", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        data.Units.Add(new UnitTypeData { UnitId = 27, Name = "Factory", AbilityId = 328, MineralCost = 150 });

        Assert.True(new Sc2RaceProductionProfileCatalog(new[] { profile }).TryResolveGameData(
            profile.ModeId, Race.Terran, Sc2GameDataCatalog.Create(data),
            out _, out var target, out var producer, out var error), error);
        Assert.Equal("Marine", target.Name);
        Assert.Equal("Factory", producer.Name);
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
    public void QueenProductionProfile_UsesHatcheryFamilyAndCompletedPool()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 59, Name = "Queen", AbilityId = 1632, MineralCost = 150, FoodRequired = 2 });
        data.Units.Add(new UnitTypeData { UnitId = 86, Name = "Hatchery", AbilityId = 1152, MineralCost = 300 });
        data.Units.Add(new UnitTypeData { UnitId = 100, Name = "Lair", AbilityId =  upgradeAbilityId(), MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 101, Name = "Hive", AbilityId =  upgradeAbilityId(), MineralCost = 200 });
        data.Units.Add(new UnitTypeData { UnitId = 89, Name = "SpawningPool", AbilityId = 1162, MineralCost = 200 });

        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();
        var catalog = Sc2GameDataCatalog.Create(data);

        Assert.True(profiles.TryResolveGameData(
            "zerg.queen.v1", Race.Zerg, catalog,
            out var profile, out var target, out var producer, out var error), error);
        Assert.Equal("Queen", target.Name);
        Assert.Equal((uint)1632, target.AbilityId);
        Assert.Equal((uint)150, target.MineralCost);
        Assert.Equal(2f, target.FoodRequired);
        Assert.Equal("Hatchery", producer.Name);
        Assert.Equal(new[] { "Hatchery", "Lair", "Hive" }, profile.ProducerUnitNames);
        Assert.Equal("SpawningPool", Assert.Single(profile.RequiredCompletedUnits));

        Assert.False(OpeningCatalog.CreateDefault().TryCreate("zerg.queen.v1", out _));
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

    [Fact]
    public void Catalog_ProducesRaceScopedUnitsPerOrderForSelectedMode()
    {
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        Assert.True(profiles.TryGetUnitsPerOrderByTarget(
            "zerg.zergling.v1", Race.Zerg, out var zergCounts, out var zergError), zergError);
        Assert.Equal(2, zergCounts["Zergling"]);
        Assert.Single(zergCounts);

        Assert.True(profiles.TryGetUnitsPerOrderByTarget(
            "terran.marine.v1", Race.Terran, out var terranCounts, out var terranError), terranError);
        Assert.Equal(1, terranCounts["Marine"]);
        Assert.Single(terranCounts);
    }

    [Fact]
    public void Catalog_RejectsRaceScopedUnitsPerOrderForUnknownModeOrWrongRace()
    {
        var profiles = Sc2RaceProductionProfileCatalog.CreateDefault();

        Assert.False(profiles.TryGetUnitsPerOrderByTarget(
            "zerg.queen.v1", Race.Zerg, out var unknownCounts, out var unknownError));
        Assert.Empty(unknownCounts);
        Assert.Contains("No production profile", unknownError);

        Assert.False(profiles.TryGetUnitsPerOrderByTarget(
            "zerg.zergling.v1", Race.Terran, out var wrongRaceCounts, out var wrongRaceError));
        Assert.Empty(wrongRaceCounts);
        Assert.Contains("requires race Zerg", wrongRaceError);
    }

    private static uint TrainAbilityId() => 1343;
    private static uint gatewayUnitId() => 62;
    private static uint upgradeAbilityId() => 1216;
}
