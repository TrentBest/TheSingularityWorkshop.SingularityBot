using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2MuleLifetimeManagerTests
{
    [Fact]
    public void RedirectsCargoBearingMuleWhenRemainingLifeCannotCoverReturnTravel()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 90);
        var townHall = Fact(1, "CommandCenter", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        var action = manager.TryCreateAction(Snapshot(100, mule, townHall, mineral), data);

        Assert.NotNull(action);
        Assert.Equal(1, action.ActionRaw.UnitCommand.AbilityId);
        Assert.Equal(new[] { 10UL }, action.ActionRaw.UnitCommand.UnitTags);
        Assert.Equal(1UL, action.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Fact]
    public void PeelsEmptyMuleOffMineralOrderBeforeItCanCommitToUnreturnableHarvest()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: false, remainingLoops: 150,
            targetTag: 90);
        var townHall = Fact(1, "OrbitalCommand", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        var action = manager.TryCreateAction(Snapshot(100, mule, townHall, mineral), data);

        Assert.NotNull(action);
        Assert.Equal(1UL, action.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Fact]
    public void ReturnsCargoBearingMuleEvenWhenNoMineralFieldsAreCurrentlyVisible()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 90);
        var townHall = Fact(1, "CommandCenter", 10, 10);

        var action = manager.TryCreateAction(Snapshot(100, mule, townHall), data);

        Assert.NotNull(action);
        Assert.Equal(1UL, action.ActionRaw.UnitCommand.TargetUnitTag);
    }

    [Fact]
    public void LeavesMuleMiningWhileThereIsEnoughTimeForAnotherTrip()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: false, remainingLoops: 1000,
            targetTag: 90);
        var townHall = Fact(1, "CommandCenter", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        Assert.Null(manager.TryCreateAction(Snapshot(100, mule, townHall, mineral), data));
    }

    [Fact]
    public void DoesNotOverwriteMuleAlreadyReturningToTownHall()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 1);
        var townHall = Fact(1, "CommandCenter", 10, 10);

        Assert.Null(manager.TryCreateAction(Snapshot(100, mule, townHall), data));
    }

    [Fact]
    public void RequiresAuthoritativeTimedLifeCapture()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 90) with
        {
            CapturedFields = ObservationFields.Position |
                ObservationFields.Cargo | ObservationFields.OrderDetails
        };
        var townHall = Fact(1, "CommandCenter", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        var observation = new NormalizedObservation(
            100, 1, new[] { mule, townHall, mineral }, new HashSet<ulong>())
        {
            CapturedFields = ObservationFields.Position |
                ObservationFields.Cargo | ObservationFields.OrderDetails
        };

        Assert.Null(manager.TryCreateAction(observation, data));
    }

    [Fact]
    public void RequiresAuthoritativeMaximumDurationBeforeManagingMuleLife()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 90) with
        {
            TimedLifeMaximumGameLoops = 0
        };
        var townHall = Fact(1, "CommandCenter", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        var observation = new NormalizedObservation(
            100, 1, new[] { mule, townHall, mineral }, new HashSet<ulong>())
        {
            CapturedFields = ObservationFields.MuleSupport
        };

        Assert.Null(manager.TryCreateAction(observation, data));
    }

    [Fact]
    public void SuppressesRepeatedReturnCommandsUntilTheObservationCanCatchUp()
    {
        var manager = new Sc2MuleLifetimeManager();
        var data = GameData();
        var mule = Mule(10, 20, 10, hasCargo: true, remainingLoops: 50,
            targetTag: 90);
        var townHall = Fact(1, "CommandCenter", 10, 10);
        var mineral = Fact(90, "MineralField750", 21, 10) with
        {
            Alliance = UnitAlliance.Neutral
        };

        Assert.NotNull(manager.TryCreateAction(Snapshot(100, mule, townHall, mineral), data));
        Assert.Null(manager.TryCreateAction(Snapshot(101, mule, townHall, mineral), data));
        Assert.NotNull(manager.TryCreateAction(Snapshot(109, mule, townHall, mineral), data));
    }

    private static Sc2GameDataCatalog GameData()
    {
        var data = new ResponseData();
        data.Units.Add(new UnitTypeData
        {
            UnitId = 18,
            Name = "CommandCenter"
        });
        data.Units.Add(new UnitTypeData
        {
            UnitId = 268,
            Name = "MULE",
            MovementSpeed = 3.94f
        });
        data.Abilities.Add(new AbilityData
        {
            AbilityId = 1,
            LinkName = "Smart"
        });
        return Sc2GameDataCatalog.Create(data);
    }

    private static NormalizedObservation Snapshot(uint loop, params UnitObservationFacts[] units) =>
        new(loop, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Mule(
        ulong tag,
        float x,
        float y,
        bool hasCargo,
        int remainingLoops,
        ulong targetTag) =>
        Fact(tag, "MULE", x, y) with
        {
            HasCargo = hasCargo,
            Orders = new[]
            {
                new UnitOrderObservationFacts(3666, targetTag, null, null)
            },
            TimedLifeRemainingGameLoops = remainingLoops,
            TimedLifeMaximumGameLoops = 1433,
            CapturedFields = ObservationFields.MuleSupport
        };

    private static UnitObservationFacts Fact(
        ulong tag,
        string kind,
        float x = 10,
        float y = 10) =>
        new(tag, 1, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            1500, 1500, 0, 0, 1, x, y, true, false, false,
            false, false, false, 100);
}
