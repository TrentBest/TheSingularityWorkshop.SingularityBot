using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class SpatialTopologyTests
{
    [Fact]
    public void DiagonalContactDoesNotJoinWalkableRegions()
    {
        var pathing = new SpatialGridSnapshot(2, 2, 2, 2, new byte[] { 1, 0, 0, 1 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        Assert.Equal(2, topology.Regions.Count);
        Assert.All(topology.Regions, region => Assert.Equal(1, region.CellCount));
    }

    [Fact]
    public void ReportsConnectivityForPointsWithinTheSameWalkableRegion()
    {
        var pathing = new SpatialGridSnapshot(3, 1, 30, 10, new byte[] { 1, 1, 0 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        Assert.True(topology.TryGetRegionId(new MapPoint(5, 5), out var west));
        Assert.True(topology.TryGetRegionId(new MapPoint(15, 5), out var east));
        Assert.Equal(west, east);
        Assert.True(topology.AreConnected(new MapPoint(5, 5), new MapPoint(15, 5)));
        Assert.False(topology.TryGetRegionId(new MapPoint(25, 5), out _));
        Assert.False(topology.AreConnected(new MapPoint(5, 5), new MapPoint(25, 5)));
    }

    [Fact]
    public void RegionCellCentersReturnOnlyFourConnectedPathingCells()
    {
        var pathing = new SpatialGridSnapshot(4, 1, 40, 10, new byte[] { 1, 1, 0, 1 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        Assert.Equal(2, topology.Regions.Count);
        Assert.Equal(
            new[] { new MapPoint(5, 5), new MapPoint(15, 5) },
            topology.GetRegionCellCenters(0));
        Assert.Equal(
            new[] { new MapPoint(35, 5) },
            topology.GetRegionCellCenters(1));
    }

    [Fact]
    public void FootprintClearanceRejectsBlockedCellsIntersectingTheObservedRadius()
    {
        var cells = new byte[]
        {
            1, 1, 1,
            0, 1, 1,
            1, 1, 1
        };
        var pathing = new SpatialGridSnapshot(3, 3, 3, 3, cells);
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var center = new MapPoint(1.5f, 1.5f);

        Assert.True(topology.IsFootprintPathable(center, 0.4f));
        Assert.False(topology.IsFootprintPathable(center, 0.6f));
    }

    [Fact]
    public void FootprintClearanceRejectsUnknownInvalidAndOutOfGridFootprints()
    {
        var pathing = new SpatialGridSnapshot(2, 2, 2, 2, new byte[] { 1, 1, 1, 1 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        Assert.False(topology.IsFootprintPathable(new MapPoint(0.5f, 0.5f), -1));
        Assert.False(topology.IsFootprintPathable(new MapPoint(0.5f, 0.5f), float.NaN));
        Assert.False(topology.IsFootprintPathable(new MapPoint(0.5f, 0.5f), 0.6f));
    }

    [Fact]
    public void FootprintReachabilityUsesDetoursAroundBlockedCellsAndReportsRouteCost()
    {
        var cells = new byte[]
        {
            1, 1, 1, 1, 1,
            1, 1, 1, 1, 1,
            1, 1, 0, 1, 1,
            1, 1, 1, 1, 1,
            1, 1, 1, 1, 1
        };
        var pathing = new SpatialGridSnapshot(5, 5, 5, 5, cells);
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        var reachable = topology.GetFootprintReachableCells(new MapPoint(1.5f, 2.5f), 0.1f);
        var destination = Assert.Single(reachable.Where(cell =>
            cell.Center == new MapPoint(3.5f, 2.5f)));

        Assert.Equal(4f, destination.TravelDistance, 5);
    }

    [Fact]
    public void FootprintReachabilityRejectsInvalidRadiusAndBlockedStart()
    {
        var pathing = new SpatialGridSnapshot(2, 1, 2, 1, new byte[] { 1, 0 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));

        Assert.Empty(topology.GetFootprintReachableCells(new MapPoint(0.5f, 0.5f), float.NaN));
        Assert.Empty(topology.GetFootprintReachableCells(new MapPoint(1.5f, 0.5f), 0.1f));
    }

    [Fact]
    public void ThreatAwareFootprintRoutingChoosesLongerPathAroundObservedWeaponEnvelope()
    {
        var pathing = new SpatialGridSnapshot(5, 5, 5, 5, Enumerable.Repeat((byte)1, 25).ToArray());
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var threat = new SpatialRouteThreat(new MapPoint(2.5f, 2.5f), 0.6f, 10f, 0.05f);
        var routes = topology.GetFootprintReachableCells(new MapPoint(0.5f, 2.5f), 0.05f, new[] { threat });
        var destination = Assert.Single(routes.Where(route => route.Center == new MapPoint(4.5f, 2.5f)));
        Assert.Equal(0f, destination.ThreatExposureDpsDistance);
        Assert.True(destination.TravelDistance > 4f);
    }

    [Fact]
    public void ThreatAwareFootprintRoutingPreservesShortestPathWithoutThreatEvidence()
    {
        var pathing = new SpatialGridSnapshot(5, 5, 5, 5, Enumerable.Repeat((byte)1, 25).ToArray());
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var routes = topology.GetFootprintReachableCells(new MapPoint(0.5f, 2.5f), 0.05f, Array.Empty<SpatialRouteThreat>());
        var destination = Assert.Single(routes.Where(route => route.Center == new MapPoint(4.5f, 2.5f)));
        Assert.Equal(4f, destination.TravelDistance, 5);
        Assert.Equal(0f, destination.ThreatExposureDpsDistance);
    }

    [Fact]
    public void ThreatExposureMeasuresNarrowWeaponEnvelopeBetweenFormerSamplePoints()
    {
        var pathing = new SpatialGridSnapshot(5, 1, 5, 1, Enumerable.Repeat((byte)1, 5).ToArray());
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var threat = new SpatialRouteThreat(new MapPoint(1.25f, 0.5f), 0.05f, 10f, 0f);

        var routes = topology.GetFootprintReachableCells(new MapPoint(0.5f, 0.5f), 0.05f, new[] { threat });
        var destination = Assert.Single(routes.Where(route => route.Center == new MapPoint(4.5f, 0.5f)));

        Assert.Equal(2f, destination.ThreatExposureDpsDistance, 5);
    }
    [Fact]
    public void ThreatExposureAddsOverlappingWeaponDpsAndTreatsTangencyAsZeroLength()
    {
        var pathing = new SpatialGridSnapshot(5, 1, 5, 1, Enumerable.Repeat((byte)1, 5).ToArray());
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var start = new MapPoint(0.5f, 0.5f);
        var destination = new MapPoint(4.5f, 0.5f);

        var overlappingThreats = new[]
        {
            new SpatialRouteThreat(new MapPoint(2.5f, 0.5f), 0.45f, 3f, 0f),
            new SpatialRouteThreat(new MapPoint(2.5f, 0.5f), 0.45f, 7f, 0f)
        };
        var overlappingRoutes = topology.GetFootprintReachableCells(start, 0.05f, overlappingThreats);
        var overlappingDestination = Assert.Single(overlappingRoutes.Where(route => route.Center == destination));
        Assert.Equal(10f, overlappingDestination.ThreatExposureDpsDistance, 5);

        var tangentThreat = new SpatialRouteThreat(new MapPoint(2.5f, 1f), 0.45f, 10f, 0f);
        var tangentRoutes = topology.GetFootprintReachableCells(start, 0.05f, new[] { tangentThreat });
        var tangentDestination = Assert.Single(tangentRoutes.Where(route => route.Center == destination));
        Assert.Equal(0f, tangentDestination.ThreatExposureDpsDistance);
    }

    [Fact]
    public void SolidWalkableBlockProducesOneClosedBoundary()
    {
        var pathing = new SpatialGridSnapshot(2, 2, 20, 10, new byte[] { 1, 1, 1, 1 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var region = Assert.Single(topology.Regions);
        var contour = Assert.Single(region.Contours);

        Assert.Equal(4, region.CellCount);
        Assert.True(contour.IsClosed);
        Assert.Equal(9, contour.Points.Count);
        Assert.Equal(new MapPoint(0, 0), contour.Points[0]);
        Assert.Equal(new MapPoint(0, 0), contour.Points[^1]);
    }

    [Fact]
    public void EnclosedBlockedCellProducesAnInnerContour()
    {
        var cells = new byte[]
        {
            1, 1, 1,
            1, 0, 1,
            1, 1, 1
        };
        var pathing = new SpatialGridSnapshot(3, 3, 3, 3, cells);
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var region = Assert.Single(topology.Regions);

        Assert.Equal(8, region.CellCount);
        Assert.Equal(2, region.Contours.Count);
        Assert.All(region.Contours, contour =>
        {
            Assert.True(contour.IsClosed);
            Assert.Equal(contour.Points[0], contour.Points[^1]);
            AssertNoDegenerateGridEdges(contour);
        });

        // With the SC2 bottom-left origin, the walkable exterior is counter-clockwise
        // and the boundary around the blocked hole is clockwise.
        var signedAreas = region.Contours.Select(SignedArea).OrderBy(area => area).ToArray();
        Assert.Equal(-1, signedAreas[0], 5);
        Assert.Equal(9, signedAreas[1], 5);
    }

    [Fact]
    public void HeightTransitionsRequireAdjacentWalkableCellsAndAreOrderedByDelta()
    {
        var pathing = new SpatialGridSnapshot(3, 2, 3, 2, new byte[]
        {
            1, 1, 0,
            1, 1, 1
        });
        var heights = new SpatialGridSnapshot(3, 2, 3, 2, new byte[]
        {
            1, 5, 9,
            1, 3, 9
        });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, heights));

        var transitions = topology.GetHeightTransitions(minimumHeightDelta: 2);

        Assert.NotEmpty(transitions);
        Assert.Equal(transitions.OrderByDescending(item => item.HeightDelta)
            .ThenBy(item => item.Midpoint.X)
            .ThenBy(item => item.Midpoint.Y), transitions);
        Assert.All(transitions, transition => Assert.True(transition.HeightDelta >= 2));
        Assert.DoesNotContain(transitions, transition =>
            transition.First == new MapPoint(1.5f, 0.5f) &&
            transition.Second == new MapPoint(2.5f, 0.5f));
        Assert.Empty(SpatialTopology.Build(new SpatialTerrain(pathing, null, null)).GetHeightTransitions());
    }

    [Fact]
    public void TerrainHeightRangeIsMeasuredAcrossRegionCells()
    {
        var pathing = new SpatialGridSnapshot(2, 1, 2, 1, new byte[] { 1, 1 });
        var heights = new SpatialGridSnapshot(2, 1, 2, 1, new byte[] { 4, 9 });
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, heights));
        var region = Assert.Single(topology.Regions);

        Assert.Equal((byte)4, region.MinimumTerrainHeight);
        Assert.Equal((byte)9, region.MaximumTerrainHeight);
    }
    [Fact]
    public void DiagonalPinchWithinOneConnectedRegionKeepsContoursClosedAndAreaConserved()
    {
        // The perimeter connects two interior cells that touch only at one vertex.
        // This creates a diagonal pinch without making the pathing region disconnected.
        var cells = new byte[]
        {
            1, 1, 1, 1,
            1, 1, 0, 1,
            1, 0, 1, 1,
            1, 1, 1, 1
        };
        var pathing = new SpatialGridSnapshot(4, 4, 4, 4, cells);
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var region = Assert.Single(topology.Regions);

        Assert.Equal(14, region.CellCount);
        Assert.NotEmpty(region.Contours);
        Assert.All(region.Contours, contour =>
        {
            Assert.True(contour.IsClosed);
            Assert.Equal(contour.Points[0], contour.Points[^1]);
            AssertNoDegenerateGridEdges(contour);
        });

        Assert.Equal(14, region.Contours.Sum(SignedArea), 5);
    }

    [Fact]
    public void TopologyContoursAndQueriesPreserveTranslatedGridOrigin()
    {
        var pathing = new SpatialGridSnapshot(
            2, 1, 20, 10, new byte[] { 1, 1 },
            worldOriginX: 100, worldOriginY: 50);
        var topology = SpatialTopology.Build(new SpatialTerrain(pathing, null, null));
        var region = Assert.Single(topology.Regions);
        var contour = Assert.Single(region.Contours);

        Assert.True(topology.AreConnected(new MapPoint(105, 55), new MapPoint(115, 55)));
        Assert.False(topology.TryGetRegionId(new MapPoint(5, 5), out _));
        Assert.Equal(new MapPoint(100, 50), contour.Points[0]);
        Assert.Equal(new MapPoint(100, 50), contour.Points[^1]);
        Assert.Equal(new MapPoint(120, 60), contour.Points.MaxBy(point => point.X + point.Y));
    }

    private static double SignedArea(SpatialBoundaryContour contour)
    {
        double twiceArea = 0;
        for (var i = 0; i < contour.Points.Count - 1; i++)
        {
            var a = contour.Points[i];
            var b = contour.Points[i + 1];
            twiceArea += (double)a.X * b.Y - (double)b.X * a.Y;
        }

        return twiceArea / 2;
    }

    private static void AssertNoDegenerateGridEdges(SpatialBoundaryContour contour)
    {
        for (var i = 0; i < contour.Points.Count - 1; i++)
        {
            var a = contour.Points[i];
            var b = contour.Points[i + 1];
            Assert.NotEqual(a, b);
            Assert.True(a.X == b.X || a.Y == b.Y);
        }
    }
}
