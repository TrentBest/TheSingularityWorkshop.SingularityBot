using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2QueryFallbackTests
{
    [Fact]
    public void ResolvesPointPlacementFromTheAuthoritativePlacementGrid()
    {
        var response = Resolve(PlacementRequest(319, 4, 4), BuildData(319, "SupplyDepot", 1),
            Terrain(Enumerable.Repeat((byte)1, 64).ToArray()), Observation());

        Assert.Single(response.Placements);
        Assert.Equal(ActionResult.Success, response.Placements[0].Result);
    }

    [Fact]
    public void RejectsPlacementWhenAnyFootprintCellIsBlocked()
    {
        var cells = Enumerable.Repeat((byte)1, 64).ToArray();
        cells[(3 * 8) + 3] = 0;

        var response = Resolve(PlacementRequest(319, 4, 4), BuildData(319, "SupplyDepot", 1),
            Terrain(cells), Observation());

        Assert.Equal(ActionResult.CantBuildLocationInvalid, Assert.Single(response.Placements).Result);
    }

    [Fact]
    public void RejectsPlacementWhenAnotherVisibleUnitOccupiesTheFootprint()
    {
        var blocker = Unit(2, "SCV", UnitAlliance.Self, 4, 4, 0.5f);
        var response = Resolve(PlacementRequest(319, 4, 4), BuildData(319, "SupplyDepot", 1),
            Terrain(Enumerable.Repeat((byte)1, 64).ToArray()), Observation(blocker));

        Assert.Equal(ActionResult.CantBuildLocationInvalid, Assert.Single(response.Placements).Result);
    }

    [Fact]
    public void AcceptsRefineryPlacementOnAnAvailableNeutralGeyser()
    {
        var geyser = Unit(10, "VespeneGeyser", UnitAlliance.Neutral, 4, 4, 1.5f);
        var response = Resolve(PlacementRequest(320, 4, 4), BuildData(320, "Refinery", 1.5f,
                AbilityData.Types.Target.Unit),
            Terrain(new byte[64]), Observation(geyser));

        Assert.Equal(ActionResult.Success, Assert.Single(response.Placements).Result);
    }

    [Fact]
    public void ReturnsShapePreservingEmptyAbilityAndUnknownPathingResults()
    {
        var request = new RequestQuery();
        request.Pathing.Add(new RequestQueryPathing
        {
            StartPos = new Point2D { X = 1, Y = 1 },
            EndPos = new Point2D { X = 2, Y = 2 }
        });
        request.Abilities.Add(new RequestQueryAvailableAbilities { UnitTag = 7 });

        var response = Sc2QueryFallback.Resolve(request, BuildData(319, "SupplyDepot", 1),
            Terrain(Enumerable.Repeat((byte)1, 64).ToArray()), Observation());

        Assert.Single(response.Pathing);
        Assert.Equal(0, response.Pathing[0].Distance);
        Assert.Single(response.Abilities);
        Assert.Equal(7UL, response.Abilities[0].UnitTag);
        Assert.Empty(response.Abilities[0].Abilities);
    }

    private static RequestQuery PlacementRequest(int abilityId, float x, float y)
    {
        var request = new RequestQuery();
        request.Placements.Add(new RequestQueryBuildingPlacement
        {
            AbilityId = abilityId,
            TargetPos = new Point2D { X = x, Y = y },
            PlacingUnitTag = 1
        });
        return request;
    }

    private static Sc2GameDataCatalog BuildData(
        uint abilityId,
        string buttonName,
        float footprintRadius,
        AbilityData.Types.Target target = AbilityData.Types.Target.Point)
    {
        var data = new ResponseData();
        data.Abilities.Add(new AbilityData
        {
            AbilityId = abilityId,
            LinkName = "TerranBuild",
            ButtonName = buttonName,
            FriendlyName = $"Build {buttonName}",
            Available = true,
            IsBuilding = true,
            FootprintRadius = footprintRadius,
            Target = target
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static SpatialTerrain Terrain(byte[] placement)
    {
        var grid = new SpatialGridSnapshot(8, 8, 8, 8, placement);
        return new SpatialTerrain(null, grid, null);
    }

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(
        ulong tag,
        string kind,
        UnitAlliance alliance,
        float x,
        float y,
        float radius) =>
        new(tag, 1, kind, alliance == UnitAlliance.Self ? 1 : 2, alliance,
            UnitVisibility.Visible, 100, 100, 0, 0, 1, x, y,
            true, false, false, false, false, false, 100)
        {
            CollisionRadius = radius
        };

    private static ResponseQuery Resolve(
        RequestQuery request,
        Sc2GameDataCatalog gameData,
        SpatialTerrain terrain,
        NormalizedObservation observation) =>
        Sc2QueryFallback.Resolve(request, gameData, terrain, observation);
}
