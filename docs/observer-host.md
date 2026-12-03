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
  --output-directory="C:\ServerSC2\evidence\<opaque-session-id>"
```

Optional bounds are `--timeout-seconds=900` (maximum 3600) and `--max-replay-bytes=268435456` (maximum 1 GiB). The worker refuses to overwrite existing replay or manifest files.

The worker does not create a game, join as a participant, issue player actions, or decide whether ServerApp may complete a match.

## CI package

The Build workflow publishes a self-contained `win-x64` executable as the `singularitybot-observer-host-win-x64` Actions artifact. The selected host package candidate is from the last code-changing commit `cdf8e87a6de70389348caf8d31a50923dddfd534`:

- [Build #2508](https://github.com/TrentBest/TheSingularityWorkshop.SingularityBot/actions/runs/47067162889)
- Artifact ID: `15699928024` (temporary Actions artifact)
- Archive SHA-256: `eac2aa4a4313222c715e4d166686ebddd8dd04900a3fcd06941cc6ef33f7bee5`
- Executable SHA-256: `014c9c5f183fd22d0ed5ad9e84ea29026053667d1dc4aba0a53713e1ef510873`

The embedded `observer-host-package.json` records schema, source commit, runtime, executable name, byte size, and executable SHA-256. The executable digest was independently recomputed from the downloaded artifact and matched the manifest. This is a build artifact for controlled host registration, not a release or deployment.

A ServerSC2 host must copy the executable and manifest into its own protected, immutable tool store and pin the executable digest through trusted configuration. Do not load the observer executable from a participant bot package, match request, repository checkout supplied by a participant, or a mutable working directory.

## Capture output and trust boundary

The worker writes:

- `observer-capture.SC2Replay`: replay bytes returned by SC2.
- `observer-capture.json`: schema `singularitybot.observer-capture.v1`, containing the observer and observed player IDs, terminal status, terminal-observation player results, ReplayInfo player results, replay byte count and SHA-256, map name, game version, data version, data build, base build, capture-start timestamp, and terminal-observed timestamp. The worker rejects disagreement between terminal-observation and ReplayInfo result sets.

The manifest is candidate capture data, not self-authenticating match evidence. ServerSC2 must independently bind the worker process to the active match/session and host-pinned executable digest; correlate the observer target with host-recorded participant JoinGame acknowledgements; reopen and hash the replay under its own evidence workspace; compare player results, map and build metadata against the immutable assignment; and pass the result through `Sc2MatchEvidenceValidator`. Runner stdout and the worker manifest alone must never authorize a Completed state.

No live observer session or end-to-end match completion is claimed by the worker build.
