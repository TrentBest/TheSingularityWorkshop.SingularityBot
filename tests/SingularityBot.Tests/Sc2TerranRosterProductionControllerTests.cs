using System.Collections;
using System.Reflection;
using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2TerranRosterProductionControllerTests
{
    [Fact]
    public void OnActionResult_DelayedRejectionDoesNotClearDifferentPendingAbility()
    {
        var controller = new Sc2TerranRosterProductionController();
        var pendingField = typeof(Sc2TerranRosterProductionController).GetField("_pending",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(pendingField);
        var pending = Assert.IsAssignableFrom<IDictionary>(pendingField.GetValue(controller));
        const ulong producerTag = 1234;
        pending.Add(producerTag, (560u, 100u, "Marine", 0));

        controller.OnActionResult(CreateAction(producerTag, abilityId: 561), ActionResult.Error);

        Assert.True(pending.Contains(producerTag));

        controller.OnActionResult(CreateAction(producerTag, abilityId: 560), ActionResult.Error);

        Assert.False(pending.Contains(producerTag));
    }

    private static SC2APIProtocol.Action CreateAction(ulong producerTag, int abilityId) => new()
    {
        ActionRaw = new ActionRaw
        {
            UnitCommand = new ActionRawUnitCommand
            {
                AbilityId = abilityId,
                UnitTags = { producerTag },
                QueueCommand = false
            }
        }
    };
}
