using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class MimicObservationRecorderTests
{
    [Fact]
    public void Observe_CapturesNewStructurePlacementAndProgress()
    {
        var recorder = new MimicObservationRecorder();
        var observation = Observation(
            Unit(10, 86, "Hatchery", 120.5f, 44.25f, 0.25f));

        var events = recorder.Observe(observation, new HashSet<uint> { 86 });

        Assert.Contains(events, item =>
            item.Name == "ObservedStructurePlacement" &&
            item.UnitTag == 10 &&
            item.Details.Contains("x=120.50;y=44.25", StringComparison.Ordinal));
        Assert.Contains(events, item =>
            item.Name == "ObservedStructureProgress" &&
            item.Details.Contains("progressBucket=1", StringComparison.Ordinal));
    }

    [Fact]
    public void Observe_RecordsChangedObservedOrdersOnlyOnce()
    {
        var recorder = new MimicObservationRecorder();
        var worker = Unit(20, 104, "Drone", 10, 10, 1f) with
        {
            Orders = new[]
            {
                new UnitOrderObservationFacts(16, null, 40.5f, 55.25f)
            }
        };

        var first = recorder.Observe(Observation(worker), new HashSet<uint>());
        var unchanged = recorder.Observe(Observation(worker), new HashSet<uint>());
        var changed = recorder.Observe(Observation(worker with
        {
            Orders = new[] { new UnitOrderObservationFacts(1152, null, 40.5f, 55.25f) }
        }), new HashSet<uint>());

        var orderEvent = Assert.Single(first.Where(item => item.Name == "ObservedUnitOrder"));
        Assert.Contains("16::40.5:55.3", orderEvent.Details, StringComparison.Ordinal);
        Assert.Empty(unchanged);
        Assert.Single(changed.Where(item => item.Name == "ObservedUnitOrder"));
    }

    private static NormalizedObservation Observation(params UnitObservationFacts[] units) =>
        new(100, 1, units, new HashSet<ulong>());

    private static UnitObservationFacts Unit(
        ulong tag, uint typeId, string kind, float x, float y, float progress) =>
        new(tag, typeId, kind, 1, UnitAlliance.Self, UnitVisibility.Visible,
            100, 100, 0, 0, progress, x, y, true,
            false, false, false, false, false, 100);
}
