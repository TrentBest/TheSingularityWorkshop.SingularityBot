using System.Text.Json;
using SC2API_CSharp;
using SC2APIProtocol;

static string Required(string[] args, string name)
{
    var prefix = name + "=";
    var value = args.SingleOrDefault(argument => argument.StartsWith(prefix, StringComparison.Ordinal));
    if (value is null || string.IsNullOrWhiteSpace(value[prefix.Length..]))
        throw new ArgumentException($"Required argument: {prefix}<value>");
    return value[prefix.Length..];
}

static int PositiveInt(string[] args, string name, int maximum)
{
    var raw = Required(args, name);
    if (!int.TryParse(raw, out var value) || value < 1 || value > maximum)
        throw new ArgumentOutOfRangeException(name, $"Expected an integer from 1 through {maximum}.");
    return value;
}

if (args.Length == 1 && args[0] is "--help" or "-h")
{
    Console.WriteLine("Host-owned SC2 observer capture worker");
    Console.WriteLine("--game-port=<port> --start-port=<port> --observed-player-id=<id> --output-directory=<path>");
    Console.WriteLine("Optional: --timeout-seconds=<1..3600> --max-replay-bytes=<1..1073741824>");
    return;
}

var gamePort = PositiveInt(args, "--game-port", 65535);
var startPort = PositiveInt(args, "--start-port", 65530);
var observedPlayerId = (uint)PositiveInt(args, "--observed-player-id", int.MaxValue);
var outputDirectory = Path.GetFullPath(Required(args, "--output-directory"));
var captureStartedAtUtc = DateTimeOffset.UtcNow;
var timeoutSeconds = args.Any(argument => argument.StartsWith("--timeout-seconds=", StringComparison.Ordinal))
    ? PositiveInt(args, "--timeout-seconds", 3600) : 900;
var maxReplayBytes = args.Any(argument => argument.StartsWith("--max-replay-bytes=", StringComparison.Ordinal))
    ? PositiveInt(args, "--max-replay-bytes", 1_073_741_824) : 268_435_456;

Directory.CreateDirectory(outputDirectory);
var replayPath = Path.Combine(outputDirectory, "observer-capture.SC2Replay");
var manifestPath = Path.Combine(outputDirectory, "observer-capture.json");
if (File.Exists(replayPath) || File.Exists(manifestPath))
    throw new IOException("Observer output files already exist; refusing to overwrite prior evidence.");

var connection = new GameConnection();
await connection.Connect(gamePort);
var joined = await connection.JoinObserver(observedPlayerId, startPort);
if (joined.Error != ResponseJoinGame.Types.Error.Unset || joined.PlayerId == 0)
    throw new InvalidOperationException($"Observer JoinGame failed: {joined.Error} {joined.ErrorDetails}".Trim());

Console.WriteLine($"SC2_OBSERVER_JOINED observerPlayerId={joined.PlayerId} observedPlayerId={observedPlayerId}");
var deadline = DateTimeOffset.UtcNow.AddSeconds(timeoutSeconds);
Response terminalResponse;
DateTimeOffset terminalObservedAtUtc;
while (true)
{
    if (DateTimeOffset.UtcNow >= deadline)
        throw new TimeoutException($"SC2 match did not end within {timeoutSeconds} seconds.");

    terminalResponse = await connection.Observe();
    if (terminalResponse.Status == Status.Ended)
    {
        terminalObservedAtUtc = DateTimeOffset.UtcNow;
        break;
    }
    if (terminalResponse.Status is Status.Quit or Status.Unknown)
        throw new InvalidOperationException($"SC2 observer session entered terminal failure status {terminalResponse.Status}.");

    await Task.Delay(TimeSpan.FromMilliseconds(250));
}

var observation = terminalResponse.Observation;
if (observation is null || observation.PlayerResult.Count < 2)
    throw new InvalidDataException("SC2 terminal observation did not contain at least two player results.");

var results = observation.PlayerResult
    .Select(result => new ObserverPlayerResult(result.PlayerId, result.Result.ToString()))
    .OrderBy(result => result.PlayerId)
    .ToArray();
if (results.Any(result => result.PlayerId == 0 || result.Result is nameof(SC2APIProtocol.Result.Unset) or nameof(SC2APIProtocol.Result.Undecided)))
    throw new InvalidDataException("SC2 terminal observation contains an unresolved player result.");

var replay = await connection.SaveReplay();
if (replay.Length == 0 || replay.Length > maxReplayBytes)
    throw new InvalidDataException($"Replay size {replay.Length} is outside the configured limit of {maxReplayBytes} bytes.");
var replayBytes = replay.ToByteArray();
var replayInfo = await connection.GetReplayInfo(replay);
if (string.IsNullOrWhiteSpace(replayInfo.MapName) ||
    string.IsNullOrWhiteSpace(replayInfo.GameVersion) ||
    string.IsNullOrWhiteSpace(replayInfo.DataVersion) ||
    replayInfo.DataBuild == 0 ||
    replayInfo.BaseBuild == 0)
    throw new InvalidDataException("SC2 replay metadata is missing map or build identity.");

var replayResults = replayInfo.PlayerInfo
    .Select(player => new ObserverReplayPlayerResult(
        player.PlayerInfo?.PlayerId ?? 0,
        player.PlayerResult?.Result.ToString() ?? nameof(SC2APIProtocol.Result.Unset)))
    .OrderBy(result => result.PlayerId)
    .ToArray();
if (replayResults.Length != results.Length ||
    replayResults.Any(result => result.PlayerId == 0 ||
        result.Result is nameof(SC2APIProtocol.Result.Unset) or nameof(SC2APIProtocol.Result.Undecided)) ||
    replayResults.Any(replayResult =>
        !results.Any(terminalResult =>
            terminalResult.PlayerId == replayResult.PlayerId &&
            string.Equals(terminalResult.Result, replayResult.Result, StringComparison.Ordinal))))
    throw new InvalidDataException("SC2 replay metadata results do not match the terminal observation results.");

await File.WriteAllBytesAsync(replayPath, replayBytes);
var manifest = new ObserverCaptureManifest(
    "singularitybot.observer-capture.v1",
    joined.PlayerId,
    observedPlayerId,
    terminalResponse.Status.ToString(),
    results,
    replayResults,
    Path.GetFileName(replayPath),
    replayBytes.LongLength,
    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(replayBytes)).ToLowerInvariant(),
    replayInfo.MapName,
    replayInfo.GameVersion,
    replayInfo.DataVersion,
    replayInfo.DataBuild,
    replayInfo.BaseBuild,
    captureStartedAtUtc,
    terminalObservedAtUtc);
await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"SC2_OBSERVER_CAPTURED replayBytes={replayBytes.LongLength} sha256={manifest.ReplaySha256} manifest={manifestPath}");

internal sealed record ObserverPlayerResult(uint PlayerId, string Result);
internal sealed record ObserverReplayPlayerResult(uint PlayerId, string Result);
internal sealed record ObserverCaptureManifest(
    string Schema,
    uint ObserverPlayerId,
    uint ObservedPlayerId,
    string TerminalStatus,
    IReadOnlyList<ObserverPlayerResult> PlayerResults,
    IReadOnlyList<ObserverReplayPlayerResult> ReplayPlayerResults,
    string ReplayPath,
    long ReplayBytes,
    string ReplaySha256,
    string MapName,
    string GameVersion,
    string DataVersion,
    uint DataBuild,
    uint BaseBuild,
    DateTimeOffset CapturedAtUtc,
    DateTimeOffset TerminalObservedAtUtc);
