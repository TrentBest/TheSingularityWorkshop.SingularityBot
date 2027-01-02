#nullable enable

using SC2APIProtocol;
using SingularityBot.Behavior;
using Xunit;

namespace SingularityBot.Tests;

/// <summary>
/// Exercises the actual match host boundary for the coordinator-owned Marine
/// lane. The fixture deliberately has no opening controller and supplies
/// authoritative producer observations through the SC2 protocol surface.
/// </summary>
public sealed class SingularityBotProductionCoordinatorHostTests
{
    [Fact]
    public void NonOpeningTerranHost_SubmitsCoordinatorOnlyAndReconcilesObservedOrders()
    {
        var data = CreateGameData();
        var gameInfo = new ResponseGameInfo();
        gameInfo.PlayerInfo.Add(new PlayerInfo
        {
            PlayerId = 1,
            RaceRequested = Race.Terran,
            RaceActual = Race.Terran
        });

        var bot = new global::SingularityBot.SingularityBot(
            botDefinition: BotDefinitionCatalog.CreateDefault());
        bot.OnStart(gameInfo, data, new ResponsePing(), Observation(0), 1, "opponent");
        Assert.True(bot.Production.Set(
            new Sc2UnitFacts(48, "Marine", 560, 50, 0, 1, 0),
            2,
            priority: 85));

        // FSM_API first creates the demand objective, then advances it through
        // its observation gates. The host consumes the resulting intent on the
        // next frame boundary.
        Assert.Empty(bot.OnFrame(Observation(1)));
        Assert.Empty(bot.OnFrame(Observation(2)));
        var submitted = bot.OnFrame(Observation(3)).ToArray();

        Assert.Equal(2, submitted.Length);
        Assert.All(submitted, action =>
        {
            Assert.NotNull(action.ActionRaw?.UnitCommand);
            Assert.Equal(560, action.ActionRaw.UnitCommand.AbilityId);
        });
        Assert.Equal(
            new ulong[] { 200, 300 },
            submitted.SelectMany(action => action.ActionRaw.UnitCommand.UnitTags).OrderBy(tag => tag));
        Assert.DoesNotContain(
            submitted.SelectMany(action => action.ActionRaw.UnitCommand.UnitTags),
            tag => tag == 100);

        var results = new ResponseAction();
        results.Result.Add(ActionResult.Success);
        results.Result.Add(ActionResult.Success);
        bot.OnActionResult(submitted, results);

        // An accepted result alone must not release the producer reservations.
        // The same producers' authoritative observed orders retire the batch.
        var observedOrders = bot.OnFrame(Observation(
            4,
            producerOrders: new HashSet<ulong> { 200, 300 })).ToArray();
        Assert.DoesNotContain(
            observedOrders,
            action => action.ActionRaw?.UnitCommand?.UnitTags.Contains(200) == true ||
                action.ActionRaw?.UnitCommand?.UnitTags.Contains(300) == true);
    }

    private static ResponseData CreateGameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData { UnitId = 21, Name = "Barracks" });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 48,
            Name = "Marine",
            AbilityId = 560,
            MineralCost = 50,
            FoodRequired = 1
        });
        data.Abilities.Add(new AbilityData { AbilityId = 560, LinkName = "TrainMarine" });
        return data;
    }

    private static ResponseObservation Observation(
        uint gameLoop,
        IReadOnlySet<ulong>? producerOrders = null)
    {
        var raw = new ObservationRaw();
        foreach (var tag in new ulong[] { 100, 200, 300 })
        {
            var unit = new Unit
            {
                Tag = tag,
                UnitType = 21,
                Owner = 1,
                Alliance = Alliance.Self,
                DisplayType = DisplayType.Visible,
                BuildProgress = 1,
                Health = 1000,
                HealthMax = 1000,
                Pos = new Point { X = 20 + (float)(tag % 10), Y = 20, Z = 0 }
            };
            if (producerOrders?.Contains(tag) == true)
                unit.Orders.Add(new UnitOrder { AbilityId = 560 });
            raw.Units.Add(unit);
        }

        return new ResponseObservation
        {
            Observation = new SC2APIProtocol.Observation
            {
                GameLoop = gameLoop,
                PlayerCommon = new PlayerCommon
                {
                    PlayerId = 1,
                    Minerals = 200,
                    FoodUsed = 1,
                    FoodCap = 20
                },
                RawData = raw
            }
        };
    }
}
