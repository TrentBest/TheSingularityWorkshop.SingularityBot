# SingularityBot Observer Host

`SingularityBot.ObserverHost` is a separate SC2 process entry point for capturing
observer-side terminal match evidence. It is deliberately not a participant bot
mode and does not load or execute a participant bot package.

## Invocation

The ServerSC2 host launches this executable as a supervised child process:

```text
SingularityBot.ObserverHost \
  --game-port <observer-game-port> \
  --start-port <observer-start-port> \
  --observed-player-id <host-acknowledged-participant-player-id> \
  --output-directory <host-owned-session-directory> \
  [--timeout-seconds <1..3600>] \
  [--max-replay-bytes <1..1073741824>]
```

The default timeout is 900 seconds. The default replay size limit is 256 MiB.
The output directory must be provisioned by the supervising host. The worker
refuses to overwrite either output file.

## Outputs

- `observer-capture.SC2Replay`: replay bytes returned by the SC2 observer API.
- `observer-capture.json`: capture manifest with schema
  `singularitybot.observer-capture.v1`, terminal observation/results, replay
  length and SHA-256, map name, game version, data build, and capture time.

The worker joins with the participant player ID supplied by its supervisor,
waits for `Status.Ended`, requires at least two resolved player results, saves
the replay, checks the configured byte limit, and requests ReplayInfo metadata.

## Trust boundary

The manifest and worker logs are **candidate capture data, not authoritative
match completion evidence**. A consuming host must independently:

1. Pin and verify the worker executable digest before launch.
2. Bind the child process to its own session, assignment, and observer identity.
3. Verify the replay bytes and digest from its trusted evidence workspace.
4. Compare the complete result set, map, and build metadata with the assigned match.
5. Reject missing, conflicting, malformed, or unverifiable evidence.

Never treat `SC2_OBSERVER_CAPTURED`, `SC2_JOINED`, or participant-runner
`SC2_RESULT` stdout as proof of a completed match. No live-match validation is
implied by building or testing this executable.

The supervisor owns timeout enforcement and process termination. The worker
uses a bounded polling loop; process-level supervision remains the cancellation
boundary for a stuck SC2 API connection.
