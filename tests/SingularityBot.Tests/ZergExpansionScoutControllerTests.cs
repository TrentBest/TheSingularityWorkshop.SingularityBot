using SingularityBot.Behavior;
using SingularityBot.Observation;
using SingularityBot.Spatial;
using Xunit;
namespace SingularityBot.Tests;
public sealed class ZergExpansionScoutControllerTests
{
    [Fact]
    public void Advance_MovesOneOverlordToTheNearestUnoccupiedZergMineralLine()
    {
        var controller=new ZergExpansionScoutController(16);
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),
            Mineral(100,16,8),Mineral(101,17,8),Mineral(102,18,8),Mineral(103,19,8),
            Mineral(200,34,19),Mineral(201,35,19),Mineral(202,36,19),Mineral(203,37,19),
            Unit(3,"Overlord",12,12,200,200));
        var action=Assert.Single(controller.Advance(observation,Map())).ActionRaw.UnitCommand;
        Assert.Equal(16,action.AbilityId); Assert.Equal(3ul,Assert.Single(action.UnitTags));
        Assert.InRange(action.TargetWorldSpacePos.X,25,35);
        Assert.InRange(action.TargetWorldSpacePos.Y,10,22);
    }
    [Fact]
    public void Advance_DoesNotMoveAnotherOverlordWhenTheFirstAlreadyHasTheScoutOrder()
    {
        var controller=new ZergExpansionScoutController(16);
        var overlord=Unit(3,"Overlord",12,12,200,200) with { HasOrders=true,
            Orders=new[]{new UnitOrderObservationFacts(16,null,29,17)} };
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),
            Mineral(200,34,19),Mineral(201,35,19),Mineral(202,36,19),Mineral(203,37,19),
            overlord,Unit(4,"Overlord",13,13,200,200));
        Assert.Empty(controller.Advance(observation,Map()));
    }
    [Fact]
    public void Advance_RetreatsDamagedOverlordToNearestCompletedBase()
    {
        var controller=new ZergExpansionScoutController(16);
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),
            Mineral(200,34,19),Mineral(201,35,19),Mineral(202,36,19),Mineral(203,37,19),
            Unit(3,"Overlord",40,40,40,200));
        var action=Assert.Single(controller.Advance(observation,Map())).ActionRaw.UnitCommand;
        Assert.Equal(16,action.AbilityId); Assert.Equal(3ul,Assert.Single(action.UnitTags));
        Assert.Equal(10,action.TargetWorldSpacePos.X); Assert.Equal(10,action.TargetWorldSpacePos.Y);
    }
    [Fact]
    public void Advance_FailsClosedWhenMapOrMineralLineEvidenceIsMissing()
    {
        var controller=new ZergExpansionScoutController(16);
        var observation=Observation(Unit(1,"Hatchery",10,10,1500,1500),Unit(3,"Overlord",12,12,200,200));
        Assert.Empty(controller.Advance(observation,null));
        Assert.Empty(controller.Advance(observation,Map()));
    }
    private static SpatialMap Map()=>new(new MapBounds(0,0,100,100),new MapPoint(10,10),new MapPoint(90,90));
    private static NormalizedObservation Observation(params UnitObservationFacts[] units)=>new(100,1,units,new HashSet<ulong>());
    private static UnitObservationFacts Mineral(ulong tag,float x,float y)=>Unit(tag,"MineralField750",x,y,0,0,UnitAlliance.Neutral);
    private static UnitObservationFacts Unit(ulong tag,string kind,float x,float y,float health,float healthMax,
        UnitAlliance alliance=UnitAlliance.Self)=>new(tag,1,kind,1,alliance,UnitVisibility.Visible,
        health,healthMax,0,0,1,x,y,true,false,false,false,false,false,100);
}
