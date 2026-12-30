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
    public void TryCreateAction_SkipsProducerOwnedByAnotherCommandLane()
    {
        var observation = new global::SingularityBot.Observation.NormalizedObservation(
            100, 1,
            new[]
            {
                new global::SingularityBot.Observation.UnitObservationFacts(
                    44, 21, "Barracks", 1, global::SingularityBot.Observation.UnitAlliance.Self,
                    global::SingularityBot.Observation.UnitVisibility.Visible,
                    150, 150, 0, 0, 1f, 10, 10, true, false, false,
                    false, false, false, 100)
            },
            new HashSet<ulong>())
        {
            Minerals = 500,
            FoodUsed = 1,
            FoodCap = 10
        };
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks", AbilityId = 321, MineralCost = 150 });
        data.Units.Add(new UnitTypeData { UnitId = 49, Name = "Reaper", AbilityId = 560, MineralCost = 50, FoodRequired = 1 });
        data.Abilities.Add(new AbilityData { AbilityId = 560, LinkName = "TrainReaper" });
        var gameData = Sc2GameDataCatalog.Create(data);
        var rawObservation = new ResponseObservation
        {
            Observation = new SC2APIProtocol.Observation
            {
                RawData = new ObservationRaw
                {
                    Units = { new SC2APIProtocol.Unit { Tag = 44, UnitType = 21 } }
                }
            }
        };

        var availableController = new Sc2TerranRosterProductionController();
        var availableAction = availableController.TryCreateAction(
            observation, rawObservation, gameData);
        Assert.NotNull(availableAction);
        Assert.Contains("submit-Reaper", availableController.LastDecision);

        var excludedController = new Sc2TerranRosterProductionController();
        var excludedAction = excludedController.TryCreateAction(
            observation, rawObservation, gameData,
            unavailableProducerTags: new HashSet<ulong> { 44 });

        Assert.Null(excludedAction);
        Assert.Equal("no-specialist-production-needed", excludedController.LastDecision);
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
