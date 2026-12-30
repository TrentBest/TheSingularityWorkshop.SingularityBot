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


    [Fact]
    public void TryCreateAction_AcceptsUnavailableProducerOwnershipSet()
    {
        var controller = new Sc2TerranRosterProductionController();
        var observation = new SingularityBot.Observation.NormalizedObservation(
            100, 1,
            new[]
            {
                new SingularityBot.Observation.UnitObservationFacts(
                    44, 21, "Barracks", 1, SingularityBot.Observation.UnitAlliance.Self,
                    SingularityBot.Observation.UnitVisibility.Visible,
                    150, 150, 0, 0, 1f, 10, 10, true, false, false,
                    false, false, false, 100)
            },
            new HashSet<ulong>())
        {
            Minerals = 500,
            FoodUsed = 1,
            FoodCap = 10
        };

        var action = controller.TryCreateAction(
            observation,
            rawObservation: null!,
            Sc2GameDataCatalog.Create(new ResponseData()),
            unavailableProducerTags: new HashSet<ulong> { 44 });

        Assert.Null(action);
        Assert.Equal("no-specialist-production-needed", controller.LastDecision);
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
