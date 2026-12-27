using System;
using System.Collections.Generic;
using System.Linq;

namespace SingularityBot.Spatial;

/// <summary>A directed grid-edge contour. The walkable region is on the left of each edge.</summary>
public sealed class SpatialBoundaryContour
{
    internal SpatialBoundaryContour(IReadOnlyList<MapPoint> points, bool isClosed)
    {
        Points = points;
        IsClosed = isClosed;
    }

    public IReadOnlyList<MapPoint> Points { get; }
    public bool IsClosed { get; }
}

/// <summary>A four-connected component of walkable pathing cells.</summary>
public sealed class SpatialPathingRegion
{
    internal SpatialPathingRegion(
        int id,
        int cellCount,
        byte? minimumHeight,
        byte? maximumHeight,
        IReadOnlyList<SpatialBoundaryContour> contours)
    {
        Id = id;
        CellCount = cellCount;
        MinimumTerrainHeight = minimumHeight;
        MaximumTerrainHeight = maximumHeight;
        Contours = contours;
    }

    public int Id { get; }
    public int CellCount { get; }
    public byte? MinimumTerrainHeight { get; }
    public byte? MaximumTerrainHeight { get; }
    public IReadOnlyList<SpatialBoundaryContour> Contours { get; }
}

/// <summary>A footprint-clear route-reachable pathing cell and its accumulated travel cost.</summary>
public readonly record struct SpatialRouteThreat(MapPoint Position, float WeaponRange, float DamagePerSecond, float CollisionRadius);

public readonly record struct SpatialRouteCell(MapPoint Center, float TravelDistance)
{
    public float ThreatExposureDpsDistance { get; init; }
}

/// <summary>An adjacent pair of walkable cells with an observed terrain-height step.</summary>
public readonly record struct SpatialHeightTransition(
    MapPoint First, MapPoint Second, byte FirstHeight, byte SecondHeight)
{
    public int HeightDelta => Math.Abs((int)FirstHeight - SecondHeight);
    public MapPoint Midpoint => new((First.X + Second.X) * 0.5f, (First.Y + Second.Y) * 0.5f);
}

/// <summary>
/// Extracts deterministic four-connected walkable regions and their actual cell-edge boundaries.
/// Diagonal contact alone never creates a traversable connection.
/// </summary>
public sealed class SpatialTopology
{
    private readonly SpatialPathingRegion[] _regions;
    private readonly int[] _regionLabels;
    private readonly SpatialGridSnapshot _pathingGrid;
    private readonly SpatialGridSnapshot _terrainHeightGrid;

    private SpatialTopology(
        SpatialPathingRegion[] regions,
        int[] regionLabels,
        SpatialGridSnapshot pathingGrid,
        SpatialGridSnapshot terrainHeightGrid)
    {
        _regions = regions;
        _regionLabels = regionLabels;
        _pathingGrid = pathingGrid;
        _terrainHeightGrid = terrainHeightGrid;
    }

    public IReadOnlyList<SpatialPathingRegion> Regions => _regions;

    /// <summary>
    /// Enumerates height changes across directly adjacent walkable pathing cells.
    /// These are traversable elevation transitions, not merely cliff edges;
    /// a map-specific ramp classifier can cluster them and measure corridor width.
    /// </summary>
    public IReadOnlyList<SpatialHeightTransition> GetHeightTransitions(byte minimumHeightDelta = 2)
    {
        if (_pathingGrid is null || _terrainHeightGrid is null)
            return Array.Empty<SpatialHeightTransition>();

        var transitions = new List<SpatialHeightTransition>();
        for (var y = 0; y < _pathingGrid.Height; y++)
        for (var x = 0; x < _pathingGrid.Width; x++)
        {
            var index = y * _pathingGrid.Width + x;
            if (_regionLabels[index] < 0)
                continue;

            var first = CellCenter(_pathingGrid, x, y);
            if (!_terrainHeightGrid.TryGetValue(first, out var firstHeight))
                continue;

            AddNeighbor(x + 1, y);
            AddNeighbor(x, y + 1);

            void AddNeighbor(int nextX, int nextY)
            {
                if (nextX >= _pathingGrid.Width || nextY >= _pathingGrid.Height)
                    return;
                var nextIndex = nextY * _pathingGrid.Width + nextX;
                if (_regionLabels[nextIndex] < 0)
                    return;
                var second = CellCenter(_pathingGrid, nextX, nextY);
                if (!_terrainHeightGrid.TryGetValue(second, out var secondHeight))
                    return;
                var delta = Math.Abs((int)firstHeight - secondHeight);
                if (delta < minimumHeightDelta)
                    return;
                transitions.Add(new SpatialHeightTransition(first, second, firstHeight, secondHeight));
            }
        }

        return transitions
            .OrderByDescending(transition => transition.HeightDelta)
            .ThenBy(transition => transition.Midpoint.X)
            .ThenBy(transition => transition.Midpoint.Y)
            .ToArray();
    }

    /// <summary>Returns the four-connected pathing region containing a world point.</summary>
    public bool TryGetRegionId(MapPoint point, out int regionId)
    {
        regionId = -1;
        if (_pathingGrid == null || !_pathingGrid.TryGetCellIndex(point, out var index))
            return false;

        regionId = _regionLabels[index];
        return regionId >= 0;
    }

    /// <summary>True only when both points belong to the same four-connected walkable region.</summary>
    public bool AreConnected(MapPoint first, MapPoint second) =>
        TryGetRegionId(first, out var firstRegion) &&
        TryGetRegionId(second, out var secondRegion) &&
        firstRegion == secondRegion;

    /// <summary>
    /// Conservatively checks that every pathing cell intersected by a unit's
    /// circular footprint belongs to the center's walkable region. A footprint
    /// extending beyond the pathing image is rejected.
    /// </summary>
    public bool IsFootprintPathable(MapPoint center, float radius)
    {
        if (!float.IsFinite(radius) || radius < 0 ||
            !TryGetRegionId(center, out var regionId))
            return false;

        var cellWidth = _pathingGrid.WorldWidth / _pathingGrid.Width;
        var cellHeight = _pathingGrid.WorldHeight / _pathingGrid.Height;
        var minWorldX = center.X - radius;
        var maxWorldX = center.X + radius;
        var minWorldY = center.Y - radius;
        var maxWorldY = center.Y + radius;
        var gridMinX = _pathingGrid.WorldOriginX;
        var gridMinY = _pathingGrid.WorldOriginY;
        var gridMaxX = gridMinX + _pathingGrid.WorldWidth;
        var gridMaxY = gridMinY + _pathingGrid.WorldHeight;

        if (minWorldX < gridMinX || minWorldY < gridMinY ||
            maxWorldX > gridMaxX || maxWorldY > gridMaxY)
            return false;

        var minX = Math.Clamp((int)MathF.Floor((minWorldX - gridMinX) / cellWidth), 0, _pathingGrid.Width - 1);
        var maxX = Math.Clamp((int)MathF.Floor((maxWorldX - gridMinX) / cellWidth), 0, _pathingGrid.Width - 1);
        var minY = Math.Clamp((int)MathF.Floor((minWorldY - gridMinY) / cellHeight), 0, _pathingGrid.Height - 1);
        var maxY = Math.Clamp((int)MathF.Floor((maxWorldY - gridMinY) / cellHeight), 0, _pathingGrid.Height - 1);
        var radiusSquared = radius * radius;

        for (var y = minY; y <= maxY; y++)
        for (var x = minX; x <= maxX; x++)
        {
            var left = gridMinX + x * cellWidth;
            var right = left + cellWidth;
            var bottom = gridMinY + y * cellHeight;
            var top = bottom + cellHeight;
            var closestX = Math.Clamp(center.X, left, right);
            var closestY = Math.Clamp(center.Y, bottom, top);
            var dx = center.X - closestX;
            var dy = center.Y - closestY;
            if (dx * dx + dy * dy > radiusSquared)
                continue;

            if (_regionLabels[y * _pathingGrid.Width + x] != regionId)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Returns the centers of pathable cells in a region. This is a raster
    /// candidate set, not a unit-footprint or terrain-cost path guarantee.
    /// </summary>
    public IReadOnlyList<MapPoint> GetRegionCellCenters(int regionId)
    {
        if (regionId < 0 || regionId >= _regions.Length)
            throw new ArgumentOutOfRangeException(nameof(regionId));

        var points = new List<MapPoint>(_regions[regionId].CellCount);
        for (var index = 0; index < _regionLabels.Length; index++)
        {
            if (_regionLabels[index] != regionId) continue;
            var x = index % _pathingGrid.Width;
            var y = index / _pathingGrid.Width;
            points.Add(CellCenter(_pathingGrid, x, y));
        }

        return points.AsReadOnly();
    }

    /// <summary>
    /// Finds pathing-cell centers reachable from a unit while conservatively
    /// sweeping its observed circular footprint across every four-connected edge.
    /// Segment checks inflate the footprint by half the sampling interval, so
    /// the sampled checks cover the continuous centerline between samples.
    /// </summary>
    public IReadOnlyList<SpatialRouteCell> GetFootprintReachableCells(MapPoint start, float radius) =>
        GetFootprintReachableCells(start, radius, Array.Empty<SpatialRouteThreat>());

    /// <summary>Finds footprint-clear routes, minimizing accumulated known weapon exposure before travel distance.</summary>
    public IReadOnlyList<SpatialRouteCell> GetFootprintReachableCells(
        MapPoint start, float radius, IReadOnlyList<SpatialRouteThreat> threats)
    {
        ArgumentNullException.ThrowIfNull(threats);
        if (!float.IsFinite(radius) || radius < 0 ||
            !_pathingGrid.TryGetCellIndex(start, out var startIndex) ||
            !IsFootprintPathable(start, radius))
            return Array.Empty<SpatialRouteCell>();

        var cellWidth = _pathingGrid.WorldWidth / _pathingGrid.Width;
        var cellHeight = _pathingGrid.WorldHeight / _pathingGrid.Height;
        var step = MathF.Min(cellWidth, cellHeight) * 0.5f;
        var exposures = new float[_regionLabels.Length];
        var distances = new float[_regionLabels.Length];
        Array.Fill(exposures, float.PositiveInfinity);
        Array.Fill(distances, float.PositiveInfinity);
        var queue = new PriorityQueue<int, (float Exposure, float Distance)>();
        var startCenter = CellCenter(_pathingGrid, startIndex % _pathingGrid.Width, startIndex / _pathingGrid.Width);
        if (!IsFootprintSegmentPathable(start, startCenter, radius, step))
            return Array.Empty<SpatialRouteCell>();
        var initialDistance = Distance(start, startCenter);
        var initialExposure = SegmentThreatExposure(start, startCenter, radius, threats);
        exposures[startIndex] = initialExposure;
        distances[startIndex] = initialDistance;
        queue.Enqueue(startIndex, (initialExposure, initialDistance));

        while (queue.TryDequeue(out var index, out var priority))
        {
            if (priority.Exposure > exposures[index] + 1e-5f ||
                MathF.Abs(priority.Exposure - exposures[index]) <= 1e-5f && priority.Distance > distances[index] + 1e-5f)
                continue;
            var x = index % _pathingGrid.Width;
            var y = index / _pathingGrid.Width;
            Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);

            void Visit(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= _pathingGrid.Width || ny >= _pathingGrid.Height) return;
                var next = ny * _pathingGrid.Width + nx;
                if (_regionLabels[next] != _regionLabels[startIndex]) return;
                var from = CellCenter(_pathingGrid, x, y);
                var to = CellCenter(_pathingGrid, nx, ny);
                if (!IsFootprintSegmentPathable(from, to, radius, step)) return;
                var candidateExposure = priority.Exposure + SegmentThreatExposure(from, to, radius, threats);
                var candidateDistance = priority.Distance + Distance(from, to);
                var improves = candidateExposure < exposures[next] - 1e-5f ||
                    MathF.Abs(candidateExposure - exposures[next]) <= 1e-5f && candidateDistance < distances[next] - 1e-5f;
                if (!improves) return;
                exposures[next] = candidateExposure;
                distances[next] = candidateDistance;
                queue.Enqueue(next, (candidateExposure, candidateDistance));
            }
        }

        var reachable = new List<SpatialRouteCell>();
        for (var index = 0; index < distances.Length; index++)
        {
            if (!float.IsFinite(distances[index])) continue;
            var center = CellCenter(_pathingGrid, index % _pathingGrid.Width, index / _pathingGrid.Width);
            if (IsFootprintPathable(center, radius))
                reachable.Add(new SpatialRouteCell(center, distances[index]) { ThreatExposureDpsDistance = exposures[index] });
        }
        return reachable.AsReadOnly();
    }

    private static float SegmentThreatExposure(
        MapPoint start, MapPoint end, float unitRadius, IReadOnlyList<SpatialRouteThreat> threats)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 1e-12f || threats.Count == 0) return 0;

        var length = MathF.Sqrt(lengthSquared);
        var exposure = 0f;
        foreach (var threat in threats)
        {
            if (!float.IsFinite(threat.Position.X) || !float.IsFinite(threat.Position.Y) ||
                !float.IsFinite(threat.WeaponRange) || threat.WeaponRange <= 0 ||
                !float.IsFinite(threat.DamagePerSecond) || threat.DamagePerSecond <= 0 ||
                !float.IsFinite(threat.CollisionRadius) || threat.CollisionRadius < 0)
                continue;

            var radius = threat.WeaponRange + unitRadius + threat.CollisionRadius;
            var offsetX = threat.Position.X - start.X;
            var offsetY = threat.Position.Y - start.Y;
            var projection = (offsetX * dx + offsetY * dy) / lengthSquared;
            var closestX = start.X + projection * dx;
            var closestY = start.Y + projection * dy;
            var distanceX = threat.Position.X - closestX;
            var distanceY = threat.Position.Y - closestY;
            var perpendicularDistanceSquared = distanceX * distanceX + distanceY * distanceY;
            var radiusSquared = radius * radius;
            if (perpendicularDistanceSquared >= radiusSquared)
                continue;

            var halfInterval = MathF.Sqrt((radiusSquared - perpendicularDistanceSquared) / lengthSquared);
            var entry = MathF.Max(0, projection - halfInterval);
            var exit = MathF.Min(1, projection + halfInterval);
            if (exit <= entry)
                continue;

            var exposedDistance = (exit - entry) * length;
            exposure += threat.DamagePerSecond * exposedDistance;
        }

        return exposure;
    }
    private bool IsFootprintSegmentPathable(MapPoint start, MapPoint end, float radius, float step)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        var intervals = Math.Max(1, (int)MathF.Ceiling(length / step));
        var conservativeRadius = radius + (length / intervals) * 0.5f;
        for (var sample = 0; sample <= intervals; sample++)
        {
            var amount = sample / (float)intervals;
            var point = new MapPoint(start.X + dx * amount, start.Y + dy * amount);
            if (!IsFootprintPathable(point, conservativeRadius))
                return false;
        }

        return true;
    }

    private static float Distance(MapPoint first, MapPoint second)
    {
        var dx = first.X - second.X;
        var dy = first.Y - second.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    public static SpatialTopology Build(SpatialTerrain terrain, byte pathableThreshold = 1)
    {
        if (terrain == null) throw new ArgumentNullException(nameof(terrain));
        var grid = terrain.Pathing ?? throw new ArgumentException("A pathing grid is required to extract topology.", nameof(terrain));
        var width = grid.Width;
        var height = grid.Height;
        var walkable = new bool[checked(width * height)];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var center = CellCenter(grid, x, y);
            walkable[y * width + x] =
                grid.TryGetValue(center, out var value) && value >= pathableThreshold;
        }

        var labels = new int[walkable.Length];
        Array.Fill(labels, -1);
        var regions = new List<SpatialPathingRegion>();
        var queue = new Queue<int>();

        for (var start = 0; start < walkable.Length; start++)
        {
            if (!walkable[start] || labels[start] >= 0) continue;
            var id = regions.Count;
            var cells = new List<int>();
            byte? minHeight = null;
            byte? maxHeight = null;
            labels[start] = id;
            queue.Enqueue(start);

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                cells.Add(index);
                var x = index % width;
                var y = index / width;
                if (terrain.TryGetTerrainHeight(CellCenter(grid, x, y), out var sample))
                {
                    minHeight = minHeight.HasValue ? Math.Min(minHeight.Value, sample) : sample;
                    maxHeight = maxHeight.HasValue ? Math.Max(maxHeight.Value, sample) : sample;
                }

                Visit(x - 1, y);
                Visit(x + 1, y);
                Visit(x, y - 1);
                Visit(x, y + 1);

                void Visit(int nx, int ny)
                {
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) return;
                    var next = ny * width + nx;
                    if (!walkable[next] || labels[next] >= 0) return;
                    labels[next] = id;
                    queue.Enqueue(next);
                }
            }

            regions.Add(new SpatialPathingRegion(
                id, cells.Count, minHeight, maxHeight,
                TraceContours(cells, labels, id, width, height, grid)));
        }

        return new SpatialTopology(regions.ToArray(), labels, grid, terrain.TerrainHeight);
    }

    private static IReadOnlyList<SpatialBoundaryContour> TraceContours(
        List<int> cells, int[] labels, int regionId, int width, int height, SpatialGridSnapshot grid)
    {
        var edges = new List<GridEdge>();
        foreach (var index in cells)
        {
            var x = index % width;
            var y = index / width;
            if (!IsRegion(x, y - 1)) edges.Add(new GridEdge(x, y, x + 1, y));
            if (!IsRegion(x + 1, y)) edges.Add(new GridEdge(x + 1, y, x + 1, y + 1));
            if (!IsRegion(x, y + 1)) edges.Add(new GridEdge(x + 1, y + 1, x, y + 1));
            if (!IsRegion(x - 1, y)) edges.Add(new GridEdge(x, y + 1, x, y));

            bool IsRegion(int nx, int ny) =>
                nx >= 0 && ny >= 0 && nx < width && ny < height &&
                labels[ny * width + nx] == regionId;
        }

        var outgoing = new Dictionary<GridVertex, List<int>>();
        for (var i = 0; i < edges.Count; i++)
        {
            if (!outgoing.TryGetValue(edges[i].Start, out var list))
                outgoing.Add(edges[i].Start, list = new List<int>());
            list.Add(i);
        }

        var used = new bool[edges.Count];
        var contours = new List<SpatialBoundaryContour>();
        for (var seed = 0; seed < edges.Count; seed++)
        {
            if (used[seed]) continue;
            var points = new List<MapPoint>();
            var current = seed;
            var start = edges[seed].Start;
            var closed = false;
            points.Add(GridPoint(grid, start));

            for (var guard = 0; guard <= edges.Count; guard++)
            {
                if (used[current]) break;
                used[current] = true;
                var edge = edges[current];
                points.Add(GridPoint(grid, edge.End));
                if (edge.End.Equals(start))
                {
                    closed = true;
                    break;
                }

                if (!outgoing.TryGetValue(edge.End, out var candidates)) break;
                var next = ChooseNext(edges, used, candidates, edge.Direction);
                if (next < 0) break;
                current = next;
            }

            contours.Add(new SpatialBoundaryContour(points.AsReadOnly(), closed));
        }

        return contours.AsReadOnly();
    }

    private static int ChooseNext(List<GridEdge> edges, bool[] used, List<int> candidates, int direction)
    {
        // Prefer a left turn, then straight, right, and finally a reversal.
        var best = -1;
        var bestRank = int.MaxValue;
        foreach (var candidate in candidates)
        {
            if (used[candidate]) continue;
            var turn = (edges[candidate].Direction - direction + 4) % 4;
            var rank = turn switch { 1 => 0, 0 => 1, 3 => 2, _ => 3 };
            if (rank < bestRank) { best = candidate; bestRank = rank; }
        }
        return best;
    }

    private static MapPoint CellCenter(SpatialGridSnapshot grid, int x, int y) =>
        new(grid.WorldOriginX + (x + 0.5f) * grid.WorldWidth / grid.Width,
            grid.WorldOriginY + (y + 0.5f) * grid.WorldHeight / grid.Height);

    private static MapPoint GridPoint(SpatialGridSnapshot grid, GridVertex point) =>
        new(grid.WorldOriginX + point.X * grid.WorldWidth / grid.Width,
            grid.WorldOriginY + point.Y * grid.WorldHeight / grid.Height);

    private readonly record struct GridVertex(int X, int Y);
    private readonly record struct GridEdge(int X1, int Y1, int X2, int Y2)
    {
        public GridVertex Start => new(X1, Y1);
        public GridVertex End => new(X2, Y2);
        public int Direction => X2 > X1 ? 0 : Y2 > Y1 ? 1 : X2 < X1 ? 2 : 3;
    }
}
