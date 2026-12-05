using System.Net.WebSockets;
using Google.Protobuf;
using SC2APIProtocol;

namespace SingularityBot.ObserverHost;

/// <summary>
/// Observer-only SC2API transport. Kept in the auxiliary worker so the ladder-facing
/// SC2API_CSharp GameConnection surface remains unchanged.
/// </summary>
internal sealed class Sc2ObserverProtocolClient(long maximumResponseBytes) : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();

    public async Task ConnectAsync(int gamePort, CancellationToken cancellationToken)
    {
        if (gamePort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(gamePort));

        // The built-in SC2 WebSocket server does not reliably answer protocol PING frames.
        _socket.Options.KeepAliveInterval = TimeSpan.FromDays(30);
        await _socket.ConnectAsync(
            new Uri($"ws://127.0.0.1:{gamePort}/sc2api"), cancellationToken).ConfigureAwait(false);

        var ping = await SendRequestAsync(
            new Request { Ping = new RequestPing() }, cancellationToken).ConfigureAwait(false);
        if (ping.Ping is null)
            throw new InvalidDataException("SC2 did not return a structured observer Ping response.");
    }

    public async Task<Response> SendRequestAsync(Request request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_socket.State != WebSocketState.Open)
            throw new InvalidOperationException($"SC2 observer WebSocket is not open (state={_socket.State}).");

        var requestBytes = request.ToByteArray();
        await _socket.SendAsync(
            requestBytes.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);

        using var response = new MemoryStream();
        var buffer = new byte[64 * 1024];
        WebSocketMessageType? messageType = null;
        while (true)
        {
            var received = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (received.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException(
                    $"SC2 closed the observer WebSocket; status={_socket.CloseStatus}; description={_socket.CloseStatusDescription}.");

            messageType ??= received.MessageType;
            if (messageType != received.MessageType)
                throw new InvalidDataException("SC2 changed WebSocket message type during a protobuf response.");
            if (response.Length + received.Count > maximumResponseBytes)
                throw new InvalidDataException(
                    $"SC2 observer response exceeded the configured {maximumResponseBytes}-byte limit.");

            response.Write(buffer, 0, received.Count);
            if (received.EndOfMessage)
                break;
        }

        if (messageType != WebSocketMessageType.Binary)
            throw new InvalidDataException("SC2 returned a non-binary observer protocol response.");

        return Response.Parser.ParseFrom(response.ToArray());
    }

    public async Task SendWithoutResponseAsync(Request request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_socket.State != WebSocketState.Open)
            return;

        var requestBytes = request.ToByteArray();
        await _socket.SendAsync(
            requestBytes.AsMemory(), WebSocketMessageType.Binary, endOfMessage: true, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await _socket.CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure, "observer capture complete", timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (WebSocketException) { }
        }

        _socket.Dispose();
    }
}
