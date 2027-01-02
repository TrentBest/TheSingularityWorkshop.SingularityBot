using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class ZergTownHallFootprintReservationsTests
{
    [Fact]
    public void CanPlaceOwnCreepTumor_BlocksObservedHatcheryPlacementCells()
    {
        var authority = new ZergTownHallFootprintReservations();
        var gameData = GameData();
        authority.RefreshObservedTownHalls(Observation(
            Unit(1, 86, "Hatchery", 20, 20)), gameData, Grid());
        var tumor = new Sc2AbilityFacts(
            254, "Build_CreepTumor_Queen", 0, "CreepTumor",
            "Build Creep Tumor", 0, true, AbilityData.Types.Target.Point,
            true, false, 0.5f, 0);

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(22.9f, 20), tumor, Grid(), out var blocked));
        Assert.Equal("OwnTownHallFootprint", blocked);

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(22.9f, 22.9f), tumor, Grid(), out var diagonalBlocked));
        Assert.Equal("OwnTownHallFootprint", diagonalBlocked);

        Assert.True(authority.CanPlaceOwnCreepTumor(
            new MapPoint(23.1f, 20), tumor, Grid(), out var allowed));
        Assert.Equal(string.Empty, allowed);
        Assert.Contains(1ul, authority.ObservedTownHallTags);
    }

    [Fact]
    public void RefreshObservedTownHalls_TracksHatcheryLairAndHive()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 86, Name = "Hatchery", AbilityId = 1152 });
        data.Units.Add(new UnitTypeData { UnitId = 100, Name = "Lair", AbilityId = 1216 });
        data.Units.Add(new UnitTypeData { UnitId = 101, Name = "Hive", AbilityId = 1220 });
        data.Abilities.Add(new AbilityData { AbilityId = 1152, FootprintRadius = 2.5f });
        data.Abilities.Add(new AbilityData { AbilityId = 1216, FootprintRadius = 2.5f });
        data.Abilities.Add(new AbilityData { AbilityId = 1220, FootprintRadius = 2.5f });
        var authority = new ZergTownHallFootprintReservations();

        authority.RefreshObservedTownHalls(Observation(
            Unit(1, 86, "Hatchery", 10, 10),
            Unit(2, 100, "Lair", 30, 30),
            Unit(3, 101, "Hive", 50, 50)), Sc2GameDataCatalog.Create(data), Grid());

        Assert.Equal(new ulong[] { 1, 2, 3 }, authority.ObservedTownHallTags);
        Assert.True(authority.HasAuthoritativeObservedFootprints);
    }

    [Fact]
    public void CanPlaceOwnCreepTumor_BlocksPendingExpansionReservation()
    {
        var authority = new ZergTownHallFootprintReservations();
        var hatchery = new Sc2AbilityFacts(
            1152, "Build_Hatchery", 0, "BuildHatchery",
            "Build Hatchery", 0, true, AbilityData.Types.Target.Point,
            true, false, 2.5f, 0);
        var tumor = new Sc2AbilityFacts(
            254, "Build_CreepTumor_Queen", 0, "CreepTumor",
            "Build Creep Tumor", 0, true, AbilityData.Types.Target.Point,
            true, false, 0.5f, 0);

        authority.SetPendingExpansion(new MapPoint(40, 40), hatchery, Grid());

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(42.9f, 40), tumor, Grid(), out var blocked));
        Assert.Equal("OwnExpansionReservation", blocked);

        authority.SetPendingExpansion(null, null, Grid());
        Assert.True(authority.CanPlaceOwnCreepTumor(
            new MapPoint(42.9f, 40), tumor, Grid(), out _));
    }

    [Fact]
    public void ExpansionReservationTransfersToObservedHatcheryWithoutPlacementGap()
    {
        var authority = new ZergTownHallFootprintReservations();
        var gameData = GameData();
        var hatchery = gameData.AbilitiesById[1152];
        var tumor = new Sc2AbilityFacts(
            254, "Build_CreepTumor_Queen", 0, "CreepTumor",
            "Build Creep Tumor", 0, true, AbilityData.Types.Target.Point,
            true, false, 0.5f, 0);
        var center = new MapPoint(40, 40);

        authority.SetPendingExpansion(center, hatchery, Grid());
        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(42.9f, 40), tumor, Grid(), out var pendingReason));
        Assert.Equal("OwnExpansionReservation", pendingReason);

        authority.RefreshObservedTownHalls(
            Observation(Unit(7, 86, "Hatchery", center.X, center.Y)), gameData, Grid());
        authority.SetPendingExpansion(null, null, Grid());

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(42.9f, 40), tumor, Grid(), out var observedReason));
        Assert.Equal("OwnTownHallFootprint", observedReason);
    }

    [Fact]
    public void CanPlaceOwnCreepTumor_FailsClosedWhenPendingExpansionFootprintIsUnknown()
    {
        var authority = new ZergTownHallFootprintReservations();
        var tumor = new Sc2AbilityFacts(
            254, "Build_CreepTumor_Queen", 0, "CreepTumor",
            "Build Creep Tumor", 0, true, AbilityData.Types.Target.Point,
            true, false, 0.5f, 0);

        authority.SetPendingExpansion(new MapPoint(40, 40), null, Grid());

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(80, 80), tumor, Grid(), out var blocked));
        Assert.Equal("OwnExpansionReservationUnresolved", blocked);

        authority.SetPendingExpansion(null, null, Grid());
        Assert.True(authority.CanPlaceOwnCreepTumor(
            new MapPoint(80, 80), tumor, Grid(), out _));
    }

    [Fact]
    public void CanPlaceOwnCreepTumor_FailsClosedWhenObservedTownHallFootprintIsUnknown()
    {
        var authority = new ZergTownHallFootprintReservations();
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 86,
            Name = "Hatchery",
            AbilityId = 1152,
            Attributes = { SC2APIProtocol.Attribute.Structure }
        });
        var catalog = Sc2GameDataCatalog.Create(data);
        authority.RefreshObservedTownHalls(
            Observation(Unit(1, 86, "Hatchery", 20, 20)), catalog, Grid());
        var tumor = new Sc2AbilityFacts(
            254, "Build_CreepTumor_Queen", 0, "CreepTumor",
            "Build Creep Tumor", 0, true, AbilityData.Types.Target.Point,
            true, false, 0.5f, 0);

        Assert.False(authority.CanPlaceOwnCreepTumor(
            new MapPoint(80, 80), tumor, Grid(), out var blocked));
        Assert.Equal("OwnTownHallFootprintUnresolved", blocked);
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 86,
            Name = "Hatchery",
            AbilityId = 1152,
            Attributes = { SC2APIProtocol.Attribute.Structure }
        });
        data.Abilities.Add(new AbilityData
        {
            AbilityId = 1152,
            LinkName = "Build_Hatchery",
            IsBuilding = true,
            FootprintRadius = 2.5f
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static SpatialGridSnapshot Grid() =>
        new(100, 100, 100, 100, Enumerable.Repeat((byte)1, 10_000).ToArray());

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(
        ulong tag, uint typeId, string kind, float x, float y) =>
        new(tag, typeId, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1500, 1500, 0, 0, 1, x, y, true,
            false, false, false, false, false, 100);
}
