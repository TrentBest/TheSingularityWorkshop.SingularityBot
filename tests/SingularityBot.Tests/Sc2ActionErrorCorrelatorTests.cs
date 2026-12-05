using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2ActionErrorCorrelatorTests
{
    [Fact]
    public void DispatchesMatchingErrorAndRemovesTheConsumedRoute()
    {
        ActionResult? received = null;
        var routes = new List<(SC2APIProtocol.Action Action, System.Action<ActionResult?> Resolve)>
        {
            (BuildAction(319, 7), result => received = result)
        };

        var matched = Sc2ActionErrorCorrelator.TryResolve(
            routes, 7, 319, ActionResult.CantBuildLocationInvalid);

        Assert.True(matched);
        Assert.Equal(ActionResult.CantBuildLocationInvalid, received);
        Assert.Empty(routes);
    }

    [Fact]
    public void LeavesUnrelatedRoutesAvailable()
    {
        ActionResult? received = null;
        var routes = new List<(SC2APIProtocol.Action Action, System.Action<ActionResult?> Resolve)>
        {
            (BuildAction(319, 7), result => received = result)
        };

        var matched = Sc2ActionErrorCorrelator.TryResolve(
            routes, 8, 319, ActionResult.CantBuildLocationInvalid);

        Assert.False(matched);
        Assert.Null(received);
        Assert.Single(routes);
    }

    private static SC2APIProtocol.Action BuildAction(int abilityId, ulong unitTag) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = abilityId,
                    UnitTags = { unitTag }
                }
            }
        };
}
