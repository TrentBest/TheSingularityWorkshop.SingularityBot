using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class MapSpawnStateTests
{
    [Fact]
    public void RetainsEveryProtocolCandidateWithoutInventingAnEnemyAnchor()
    {
        var candidates = new[]
        {
            new StartLocationCandidate("start-000", new MapPoint(10, 10)),
            new StartLocationCandidate("start-001", new MapPoint(80, 80)),
            new StartLocationCandidate("start-002", new MapPoint(80, 10))
        };
        var state = new MapSpawnState(
            new MapPoint(10.5f, 10.25f), candidates, friendlyCandidateId: "start-000");
        var map = new SpatialMap(new MapBounds(0, 0, 90, 90), state);

        Assert.Equal(3, map.SpawnState.Candidates.Count);
        Assert.Equal(2, map.SpawnState.OpponentCandidates.Count);
        Assert.Equal(new MapPoint(10.5f, 10.25f), map.SpawnState.FriendlyStart);
        Assert.Null(map.SpawnState.ResolvedEnemyStart);
        Assert.Null(map.Side);
    }

    [Fact]
    public void UnresolvedGeometryDoesNotClassifyContactsAsFriendlyOrEnemyByGuess()
    {
        var map = new SpatialMap(
            new MapBounds(0, 0, 90, 90),
            new MapSpawnState(
                new MapPoint(10, 10),
                new[]
                {
                    new StartLocationCandidate("start-000", new MapPoint(10, 10)),
                    new StartLocationCandidate("start-001", new MapPoint(80, 80)),
                    new StartLocationCandidate("start-002", new MapPoint(80, 10))
                },
                friendlyCandidateId: "start-000"));
        var intelligence = new SpatialIntelligence(map);

        intelligence.Update(1, new[]
        {
            new SpatialContact(
                42, 1, new MapPoint(45, 45), SpatialAlliance.Enemy,
                ContactVisibility.Visible, 1)
        });

        Assert.Single(intelligence.GetSide(MapSide.Unknown));
        Assert.Empty(intelligence.GetSide(MapSide.Friendly));
        Assert.Empty(intelligence.GetSide(MapSide.Enemy));
    }
}
