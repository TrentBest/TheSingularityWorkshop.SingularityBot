# Host-only SC2 Observer Worker

`SingularityBot.ObserverHost` is a separate executable from the participant bot Runner. It joins an already-created SC2 match as an observer, waits for the SC2 terminal observation, and captures a replay plus replay metadata.

## Launch contract

The trusted ServerSC2 process supervisor must:

1. Start a third SC2 client with a dedicated listener port.
2. Wait until the game-host participant Runner reports its actual `JoinGame` acknowledgement.
3. Pass that acknowledged SC2 player ID as `--observed-player-id`.
4. Supply the observer client's listener port, a non-overlapping multiplayer `--start-port` block, and a new host-owned output directory.

Example:

```powershell
SingularityBot.ObserverHost.exe `
  --game-port=5003 `
  --start-port=5100 `
  --observed-player-id=1 `
  --output-directory="C:\\ServerSC2\\evidence\\<opaque-session-id>"
```

Optional bounds are `--timeout-seconds=900` (maximum 3600) and `--max-replay-bytes=268435456` (maximum 1 GiB). The worker refuses to overwrite existing replay or manifest files.

The worker does not create a game, join as a participant, issue player actions, or decide whether ServerApp may complete a match.

## CI package

The Build workflow publishes a self-contained `win-x64` executable as the `singularitybot-observer-host-win-x64` Actions artifact. The artifact includes `observer-host-package.json`, which records the source commit, executable size, and SHA-256 digest. This is a build artifact for controlled host registration, not a release or deployment.

A ServerSC2 host must copy the executable into its own protected, immutable tool store and pin its digest through trusted configuration. Do not load the observer executable from a participant bot package, match request, repository checkout supplied by a participant, or a mutable working directory.

## Capture output and trust boundary

The worker writes:

- `observer-capture.SC2Replay`: replay bytes returned by SC2.
- `observer-capture.json`: schema `singularitybot.observer-capture.v1`, containing the observer and observed player IDs, terminal status, player results, replay byte count and SHA-256, and ReplayInfo map/build metadata.

The manifest is candidate capture data, not self-authenticating match evidence. ServerSC2 must independently bind the worker process to the active match/session and host-pinned executable digest; correlate the observer target with host-recorded participant JoinGame acknowledgements; reopen and hash the replay under its own evidence workspace; compare player results, map and build metadata against the immutable assignment; and pass the result through `Sc2MatchEvidenceValidator`. Runner stdout and the worker manifest alone must never authorize a Completed state.

No live observer session or end-to-end match completion is claimed by the worker build.
