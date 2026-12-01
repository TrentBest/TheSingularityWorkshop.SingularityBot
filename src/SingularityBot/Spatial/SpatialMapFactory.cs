using System.Linq;
using SC2APIProtocol;

namespace SingularityBot.Spatial;

public static class SpatialMapFactory
{
    private const float FriendlySpawnMatchTolerance = 3f;

    public static bool TryCreate(ResponseGameInfo gameInfo, ResponseObservation response, out SpatialMap spatialMap)
    {
        spatialMap = null;
        var startRaw = gameInfo?.StartRaw;
        var playableArea = startRaw?.PlayableArea;
        var mapSize = startRaw?.MapSize;
        if (startRaw == null || mapSize == null || startRaw.StartLocations.Count == 0)
            return false;

        var minX = playableArea?.P0?.X ?? 0;
        var minY = playableArea?.P0?.Y ?? 0;
        var maxX = playableArea?.P1?.X ?? mapSize.X;
        var maxY = playableArea?.P1?.Y ?? mapSize.Y;
        if (maxX <= minX || maxY <= minY)
            return false;
        var bounds = new MapBounds(minX, minY, maxX, maxY);

        var ownUnits = response?.Observation?.RawData?.Units
            .Where(unit => unit.Alliance == Alliance.Self && unit.Pos != null)
            .ToArray();
        if (ownUnits == null || ownUnits.Length == 0)
            return false;

        var townHall = ownUnits
            .Where(unit => unit.BuildProgress >= 1f && !unit.IsFlying)
            .OrderByDescending(unit => unit.Radius)
            .ThenBy(unit => unit.Tag)
            .FirstOrDefault();
        var friendlyAnchorUnit = townHall ?? ownUnits
            .OrderBy(unit => unit.Pos.X)
            .ThenBy(unit => unit.Pos.Y)
            .First();
        var friendlyStart = new MapPoint(friendlyAnchorUnit.Pos.X, friendlyAnchorUnit.Pos.Y);
        if (!bounds.Contains(friendlyStart))
            return false;

        var positions = startRaw.StartLocations
            .Select(point => new MapPoint(point.X, point.Y))
            .Where(bounds.Contains)
            .Distinct()
            .OrderBy(point => point.X)
            .ThenBy(point => point.Y)
            .ToArray();
        if (positions.Length == 0)
            return false;

        var candidates = positions
            .Select((point, index) => new StartLocationCandidate($"start-{index:D3}", point))
            .ToArray();
        var ranked = candidates
            .Select(candidate => new
            {
                Candidate = candidate,
                DistanceSquared = candidate.Position.DistanceSquaredTo(friendlyStart)
            })
            .OrderBy(item => item.DistanceSquared)
            .ToArray();
        var matchedFriendly = ranked[0].DistanceSquared <= FriendlySpawnMatchTolerance * FriendlySpawnMatchTolerance &&
            (ranked.Length == 1 || ranked[1].DistanceSquared - ranked[0].DistanceSquared > 0.01f);
        var opponentCandidates = matchedFriendly
            ? candidates.Where(candidate => candidate.Id != ranked[0].Candidate.Id).ToArray()
            : candidates;
        var resolvedEnemyStart = matchedFriendly && opponentCandidates.Length == 1
            ? opponentCandidates[0].Position
            : (MapPoint?)null;

        spatialMap = new SpatialMap(bounds, new MapSpawnState(
            friendlyStart, candidates, resolvedEnemyStart,
            matchedFriendly ? ranked[0].Candidate.Id : null));
        return true;
    }
}
