using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class WorkerRouteTraceRecorderTests
{
    [Fact]
    public void RecordsWhyWorkerIsUnassignedAndWhetherItIsReserved()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SingularityBotTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var planner = new WorkerResourceAssignmentPlanner();
        planner.Reserve(2);
        var contexts = new[]
        {
            Context(1),
            Context(2)
        };
        var observation = new NormalizedObservation(100, 1,
            new[] { Worker(1), Worker(2) }, new HashSet<ulong>());

        try
        {
            using (var recorder = new WorkerRouteTraceRecorder())
            {
                recorder.Start(directory, "test-map", "test-definition", "test-mode");
                recorder.RecordFrame(observation, contexts, planner);
            }

            var rows = File.ReadAllLines(Path.Combine(directory, "worker-route-latest.csv"));
            Assert.Equal(3, rows.Length);
            Assert.Contains("\"no-resource-assignment\"", rows[1]);
            Assert.Contains(",0,0,0,", rows[1]);
            Assert.Contains("\"reserved-for-non-mining-work\"", rows[2]);
            Assert.Contains(",0,1,0,", rows[2]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static UnitBehaviorContext Context(ulong tag)
    {
        var context = new UnitBehaviorContext(tag, $"SCV:{tag}", "SCV", true, _ => { });
        context.ApplyWorkerAssignment(null, 100);
        return context;
    }

    private static UnitObservationFacts Worker(ulong tag) =>
        new(tag, 45, "SCV", 1, UnitAlliance.Self, UnitVisibility.Visible,
            45, 45, 0, 0, 1, (float)tag, 1, true,
            false, false, false, false, false, 100);
}
