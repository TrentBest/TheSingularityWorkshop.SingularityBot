using SingularityBot.Spatial;
using SingularityBot.Spatial.Reasoning;
using ReasoningMapBounds = global::SingularityBot.Spatial.Reasoning.MapBounds;
using ReasoningMapQuadrant = global::SingularityBot.Spatial.Reasoning.MapQuadrant;
using Xunit;
namespace SingularityBot.Tests;
public sealed class SpatialReasoningTests
{
 [Fact] public void BattlefieldSideUsesSpawnOrientation() {
  var f=BattlefieldFrame.FromStartLocations(new(90,20),new(10,80));
  Assert.Equal(BattlefieldSide.OwnSide,f.ClassifySide(new(100,10)));
  Assert.Equal(BattlefieldSide.OpponentSide,f.ClassifySide(new(20,70)));
 }
 [Fact] public void RelativeBearingUsesUnitFacing() {
  var f=BattlefieldFrame.FromStartLocations(new(0,0),new(100,100));
  Assert.Equal(RelativeBearing.Front,f.ClassifyRelative(new(10,10),new(12,12),new(1,1)));
  Assert.Equal(RelativeBearing.Back,f.ClassifyRelative(new(10,10),new(8,8),new(1,1)));
  Assert.Equal(RelativeBearing.Right,f.ClassifyRelative(new(10,10),new(12,8),new(1,1)));
  Assert.Equal(RelativeBearing.Left,f.ClassifyRelative(new(10,10),new(8,12),new(1,1)));
 }
 [Fact] public void BoundsProduceQuadrantsAndThreeByThreeCells() {
  var b=new ReasoningMapBounds(0,0,90,90);
  Assert.Equal(ReasoningMapQuadrant.NorthEast,b.ToQuadrant(new(89,89)));
  Assert.Equal(ReasoningMapQuadrant.SouthWest,b.ToQuadrant(new(1,1)));
  Assert.Equal(new GridCell(1,2),b.ToGrid3x3(new(45,80)));
  Assert.Equal(GridRegion.MiddleRight,b.ToGrid3x3(new(80,45)).Region);
 }
 [Fact] public void CandidateScoringMaximizesEnemiesBehind() {
  var result=SpatialReasoning.FindPositionWithMostEnemiesBehind(new(0,0),new[]{new SpatialPoint(11,0),new SpatialPoint(0,5)},new[]{new SpatialPoint(8,0),new SpatialPoint(9,1),new SpatialPoint(10,-1)});
  Assert.NotNull(result); Assert.Equal(new SpatialPoint(11,0),result.Value.Destination); Assert.Equal(3,result.Value.EnemiesBehind);
 }
 [Fact] public void ZeroDirectionHasNoInventedRearHemisphere() =>
  Assert.Equal(0,SpatialReasoning.CountEnemiesBehind(new(0,0),new(0,0),new[]{new SpatialPoint(1,1)}));
 [Fact] public void RetreatPlannerPrioritizesEnemySeparationThenFriendlySupport() {
  var result=RetreatDestinationPlanner.Select(
   new SpatialPoint(10,10),
   new[]{new SpatialPoint(12,10),new SpatialPoint(2,10),new SpatialPoint(10,18)},
   new[]{new SpatialPoint(1,10),new SpatialPoint(3,10)},
   new[]{new SpatialPoint(11,10),new SpatialPoint(13,10)},
   new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  Assert.Equal(new SpatialPoint(2,10),result.Value.Destination);
 }
 [Fact] public void RetreatPlannerPrefersKnownWeaponSafeDestinationOverGreaterRawSeparation() {
  var current=new SpatialPoint(10,10);
  var candidates=new[]{new SpatialPoint(2,10),new SpatialPoint(10,18)};
  var enemies=new[]{new SpatialPoint(10,15),new SpatialPoint(2,17)};
  var threats=new[]{
   new RetreatThreatEnvelope(new SpatialPoint(10,15),1,2,0.5f),
   new RetreatThreatEnvelope(new SpatialPoint(2,17),6.5f,12,0.5f)};
  var result=RetreatDestinationPlanner.Select(current,candidates,
   Array.Empty<SpatialPoint>(),enemies,threats,0.375f,
   new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  // The first point is farther from its nearest enemy, but is inside the
  // second enemy's known weapon envelope. The second point is outside both.
  Assert.Equal(new SpatialPoint(10,18),result.Value.Destination);
  Assert.Equal(0f,result.Value.ThreatExposureDps);
  Assert.True(result.Value.NearestThreatClearance>0);
 }
 [Fact] public void RetreatPlannerDoesNotInventThreatRangeWhenWeaponEvidenceIsMissing() {
  var current=new SpatialPoint(10,10);
  var candidates=new[]{new SpatialPoint(2,10),new SpatialPoint(10,18)};
  var result=RetreatDestinationPlanner.Select(current,candidates,
   Array.Empty<SpatialPoint>(),new[]{new SpatialPoint(11,10)},
   Array.Empty<RetreatThreatEnvelope>(),0.375f,
   new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  Assert.Equal(float.PositiveInfinity,result.Value.NearestThreatClearance);
  Assert.Equal(0f,result.Value.ThreatExposureDps);
 }
 [Fact] public void RetreatPlannerRejectsMissingEvidenceAndNonPathableOrInvalidCandidates() {
  var bounds=new ReasoningMapBounds(0,0,20,20);
  Assert.Null(RetreatDestinationPlanner.Select(new(10,10),new[]{new SpatialPoint(2,2)},new[]{new SpatialPoint(3,3)},Array.Empty<SpatialPoint>(),bounds));
  Assert.Null(RetreatDestinationPlanner.Select(new(10,10),Array.Empty<SpatialPoint>(),new[]{new SpatialPoint(3,3)},new[]{new SpatialPoint(18,18)},bounds));
  var result=RetreatDestinationPlanner.Select(new(10,10),
   new[]{new SpatialPoint(30,30),new SpatialPoint(float.NaN,2),new SpatialPoint(10,10)},
   new[]{new SpatialPoint(3,3)},new[]{new SpatialPoint(18,18)},bounds);
  Assert.Null(result);
 }
 [Fact] public void RetreatPlannerDoesNotCountTheIssuingUnitAsFriendlySupport() {
  var result=RetreatDestinationPlanner.Select(new SpatialPoint(10,10),
   new[]{new SpatialPoint(11,10),new SpatialPoint(2,10)},
   Array.Empty<SpatialPoint>(),
   new[]{new SpatialPoint(18,18)},
   new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  Assert.Equal(new SpatialPoint(2,10),result.Value.Destination);
  Assert.True(float.IsPositiveInfinity(result.Value.NearestFriendlyDistance));
 }
 [Fact] public void RetreatPlannerPreservesDistinctFriendlyAtIssuingUnitsPosition() {
  var result=RetreatDestinationPlanner.Select(new SpatialPoint(10,10),
   new[]{new SpatialPoint(11,10),new SpatialPoint(2,10)},
   new[]{new SpatialPoint(10,10)},
   new[]{new SpatialPoint(18,18)},
   new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  Assert.Equal(8f,result.Value.NearestFriendlyDistance);
 }
 [Fact] public void RetreatPlannerUsesFriendlySupportOnlyAfterEnemySafetyTies() {
  var result=RetreatDestinationPlanner.Select(new(10,10),
   new[]{new SpatialPoint(2,10),new SpatialPoint(10,2)},
   new[]{new SpatialPoint(2,9),new SpatialPoint(9,3)},
   new[]{new SpatialPoint(19,19)},new ReasoningMapBounds(0,0,20,20));
  Assert.NotNull(result);
  Assert.Equal(new SpatialPoint(2,10),result.Value.Destination);
 }
 [Fact] public void RetreatPlannerUsesOnlyTheCurrentConnectedPathingRegion() {
  var pathing=new SpatialGridSnapshot(4,1,40,10,new byte[]{1,1,0,1});
  var topology=SpatialTopology.Build(new SpatialTerrain(pathing,null,null));
  var result=RetreatDestinationPlanner.Select(new SpatialPoint(5,5),topology,
   new[]{new SpatialPoint(5,5)},new[]{new SpatialPoint(35,5)},
   new ReasoningMapBounds(0,0,40,10));
  Assert.NotNull(result);
  Assert.Equal(new SpatialPoint(15,5),result.Value.Destination);
 }
 [Fact] public void RetreatPlannerFiltersCandidatesByObservedUnitFootprint() {
  var cells=Enumerable.Repeat((byte)1,25).ToArray();
  cells[2*5+1]=0;
  var pathing=new SpatialGridSnapshot(5,5,5,5,cells);
  var topology=SpatialTopology.Build(new SpatialTerrain(pathing,null,null));
  var result=RetreatDestinationPlanner.Select(new SpatialPoint(3.5f,2.5f),0.6f,topology,
   Array.Empty<SpatialPoint>(),new[]{new SpatialPoint(4.5f,2.5f)},
   new ReasoningMapBounds(0,0,5,5));
  Assert.NotNull(result);
  Assert.True(topology.IsFootprintPathable(
   new MapPoint(result.Value.Destination.X,result.Value.Destination.Y),0.6f));
 }
 [Fact] public void RetreatPlannerRequiresFiniteObservedFootprintRadius() {
  var pathing=new SpatialGridSnapshot(2,2,2,2,new byte[]{1,1,1,1});
  var topology=SpatialTopology.Build(new SpatialTerrain(pathing,null,null));
  Assert.Null(RetreatDestinationPlanner.Select(new SpatialPoint(0.5f,0.5f),float.NaN,topology,
   Array.Empty<SpatialPoint>(),new[]{new SpatialPoint(1.5f,1.5f)},
   new ReasoningMapBounds(0,0,2,2)));
 }
 [Fact] public void RetreatPlannerRejectsCurrentPositionOutsidePathingTopology() {
  var pathing=new SpatialGridSnapshot(3,1,30,10,new byte[]{1,0,1});
  var topology=SpatialTopology.Build(new SpatialTerrain(pathing,null,null));
  Assert.Null(RetreatDestinationPlanner.Select(new SpatialPoint(15,5),topology,
   new[]{new SpatialPoint(5,5)},new[]{new SpatialPoint(25,5)},
   new ReasoningMapBounds(0,0,30,10)));
 }


 [Fact] public void RetreatPlannerCarriesRouteExposureAndDetourCostIntoDestinationAssessment() {
  var pathing=new SpatialGridSnapshot(5,5,5,5,Enumerable.Repeat((byte)1,25).ToArray());
  var topology=SpatialTopology.Build(new SpatialTerrain(pathing,null,null));
  var current=new SpatialPoint(0.5f,2.5f);
  var enemy=new SpatialPoint(0.5f,2.5f);
  var threats=new[]{
   new RetreatThreatEnvelope(new SpatialPoint(2.5f,2.5f),0.6f,10f,0.05f)
  };

  var result=RetreatDestinationPlanner.Select(current,0.05f,topology,
   Array.Empty<SpatialPoint>(),new[]{enemy},threats,
   new ReasoningMapBounds(0,0,5,5));

  Assert.NotNull(result);
  Assert.Equal(0f,result.Value.RouteThreatExposureDpsDistance);
  Assert.True(result.Value.TravelDistance >
   result.Value.Destination.DistanceTo(current));
 }

}
