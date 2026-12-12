using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2MarineRallyUnresolvedSpawnTests
{
    [Fact]
    public void UnresolvedEnemySpawnDisablesRallyActionsWithoutThrowing()
    {
        var friendlyStart = new MapPoint(10, 10);
        var spawnState = new MapSpawnState(
            friendlyStart,
            new[]
            {
                new StartLocationCandidate("friendly", friendlyStart),
                new StartLocationCandidate("candidate-1", new MapPoint(90, 90)),
                new StartLocationCandidate("candidate-2", new MapPoint(10, 90)),
                new StartLocationCandidate("candidate-3", new MapPoint(90, 10))
            },
            resolvedEnemyStart: null,
            friendlyCandidateId: "friendly");
        var map = new SpatialMap(new MapBounds(0, 0, 100, 100), spawnState);
        Assert.Null(map.Side);

        var responseData = new ResponseData();
        responseData.Abilities.Add(new AbilityData
        {
            AbilityId = 16,
            LinkName = "move",
            LinkIndex = 0
        });
        var gameData = Sc2GameDataCatalog.Create(responseData);
        Assert.Equal((uint)16, gameData.MoveAbilityId);

        var marine = new UnitObservationFacts(
            1, 1, "Marine", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, 10, 10, true, false, false,
            false, false, false, 1);
        var observation = new NormalizedObservation(
            2815, 1, new[] { marine }, new HashSet<ulong>());
        var decisions = new[]
        {
            new MarineTacticalDecision(
                1, null, MarineTacticalAction.Hold, 0, 0,
                "No visible attackable target")
        };

        var controller = new Sc2MarineRallyController();

        Assert.Empty(controller.TryCreateActions(observation, map, decisions, gameData));
        Assert.True(controller.TryTakeScoutStatusChange(out var status, out var details));
        Assert.Equal("SpawnUnresolved", status);
        Assert.Contains("enemy start is resolved", details, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Sc2MarineRallyController.GetFriendlyPatrolWaypoints(map));
    }
}
