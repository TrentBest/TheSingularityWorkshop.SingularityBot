using System;
using System.Collections.Generic;
using SC2APIProtocol;

namespace SC2API_CSharp
{
    public interface Bot
    {
        IEnumerable<SC2APIProtocol.Action> OnFrame(ResponseObservation observation);
        void OnEnd(ResponseObservation observation, Result result);
        void OnStart(ResponseGameInfo gameInfo, ResponseData data, ResponsePing pingResponse, ResponseObservation observation, uint playerId, String opponentId);
    }

/// <summary>
/// Optional extension for bots that reconcile SC2's per-action response with
/// the commands submitted in the preceding frame. The original Bot lifecycle
/// remains unchanged for existing ladder and third-party implementations.
/// </summary>
public interface IActionResultBot
{
    bool UseHostActionResultTransport { get; set; }
    void OnActionResult(IReadOnlyList<SC2APIProtocol.Action> submittedActions, ResponseAction response);
}

/// <summary>
/// Optional extension for bots that issue observation-dependent SC2 queries.
/// Hosts set UseHostQueryTransport only when they can send real protocol queries.
/// </summary>
public interface IQueryTransportBot
{
    bool UseHostQueryTransport { get; set; }
    RequestQuery TakeQueryRequest();
    void OnQueryResult(ResponseQuery response);
}

}
