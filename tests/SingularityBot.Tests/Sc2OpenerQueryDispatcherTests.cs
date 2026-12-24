using SC2APIProtocol;
using SingularityBot.Behavior;
using SingularityBot.Observation;
using Xunit;

namespace SingularityBot.Tests;

public sealed class Sc2OpenerQueryDispatcherTests
{
    [Fact]
    public void Dispatch_ResolvesAndReturnsPendingOpenerQuery()
    {
        var opener = new QueryOpener();
        var request = new RequestQuery();
        request.Placements.Add(new RequestQueryBuildingPlacement { AbilityId = 1344 });
        opener.Pending = request;
        var response = new ResponseQuery();
        response.Placements.Add(new ResponseQueryBuildingPlacement { Result = ActionResult.Success });
        RequestQuery resolvedRequest = null;
        ResponseQuery resolvedResponse = null;

        var dispatched = Sc2OpenerQueryDispatcher.TryDispatch(
            opener,
            hostQueryTransportEnabled: false,
            query =>
            {
                Assert.Same(request, query);
                return response;
            },
            (query, result) =>
            {
                resolvedRequest = query;
                resolvedResponse = result;
            });

        Assert.True(dispatched);
        Assert.Same(request, resolvedRequest);
        Assert.Same(response, resolvedResponse);
        Assert.Same(response, opener.LastResponse);
        Assert.Equal(1, opener.TakeCount);
    }

    [Fact]
    public void Dispatch_DoesNotConsumeQueryWhenHostOwnsQueryTransport()
    {
        var opener = new QueryOpener
        {
            Pending = new RequestQuery()
        };

        var dispatched = Sc2OpenerQueryDispatcher.TryDispatch(
            opener,
            hostQueryTransportEnabled: true,
            _ => throw new InvalidOperationException("Fallback must not run when host transport owns queries."));

        Assert.False(dispatched);
        Assert.Equal(0, opener.TakeCount);
        Assert.Null(opener.LastResponse);
    }

    [Fact]
    public void Dispatch_DoesNothingWhenOpenerHasNoPendingQuery()
    {
        var opener = new QueryOpener();

        var dispatched = Sc2OpenerQueryDispatcher.TryDispatch(
            opener,
            hostQueryTransportEnabled: false,
            _ => throw new InvalidOperationException("Resolver must not run without a pending query."));

        Assert.False(dispatched);
        Assert.Equal(1, opener.TakeCount);
        Assert.Null(opener.LastResponse);
    }

    private sealed class QueryOpener : IOpener
    {
        public string ModeId => "test.query.v1";
        public string State => "Test";
        public bool IsComplete => false;
        public RequestQuery Pending { get; set; }
        public ResponseQuery LastResponse { get; private set; }
        public int TakeCount { get; private set; }

        public bool Initialize(OpeningContext context, out string error)
        {
            error = string.Empty;
            return true;
        }

        public IReadOnlyList<SC2APIProtocol.Action> Advance(NormalizedObservation observation) =>
            Array.Empty<SC2APIProtocol.Action>();

        public RequestQuery TakeQueryRequest()
        {
            TakeCount++;
            var request = Pending;
            Pending = null;
            return request;
        }

        public void OnQueryResult(ResponseQuery response) => LastResponse = response;
        public void OnActionResult(ResponseAction response) { }
    }
}
