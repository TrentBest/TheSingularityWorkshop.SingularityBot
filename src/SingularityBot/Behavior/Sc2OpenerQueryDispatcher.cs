using SC2APIProtocol;

namespace SingularityBot.Behavior;

/// <summary>
/// Dispatches opener-owned SC2 queries through the bot-owned fallback when the
/// immutable host lifecycle does not expose query transport. The opener branch
/// returns early from OnFrame, so it must explicitly pump its own pending query.
/// </summary>
public static class Sc2OpenerQueryDispatcher
{
    public static bool TryDispatch(
        IOpener opener,
        bool hostQueryTransportEnabled,
        Func<RequestQuery, ResponseQuery> resolve,
        System.Action<RequestQuery, ResponseQuery>? onResolved = null)
    {
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentNullException.ThrowIfNull(resolve);

        if (hostQueryTransportEnabled)
            return false;

        var request = opener.TakeQueryRequest();
        if (request is null)
            return false;

        var response = resolve(request);
        opener.OnQueryResult(response);
        onResolved?.Invoke(request, response);
        return true;
    }
}
