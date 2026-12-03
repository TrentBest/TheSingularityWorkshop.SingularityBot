# Orbital and MULE lifetime economics

## Decision boundary

An Orbital's 50-energy MULE call-down is an economic action, not a reflex. The controller should spend that energy only when it has an eligible mineral target and should manage the temporary worker's final trip so that a load is not abandoned at expiration.

The standard multiplayer MULE lifetime is approximately 64 seconds. The runtime does **not** assume that duration as a timer: it reads the raw SC2 observation's `buff_duration_remain` and `buff_duration_max` fields, documented by the [Blizzard s2client-proto raw schema](https://github.com/Blizzard/s2client-proto/blob/master/s2clientprotocol/raw.proto). This keeps the decision tied to the match's authoritative observation.

## Call-down target selection

The controller:

1. Requires an observed Orbital with at least 50 energy after any configured scan reserve.
2. Requires mineral contents to have been captured.
3. Considers only currently visible mineral fields with remaining minerals.
4. Prefers the eligible field with the greatest remaining mineral contents, then uses distance and unit tag as deterministic tie-breakers.
5. Does not exclude a field merely because another MULE already targets it; SC2 permits multiple MULEs to harvest the same patch, and the controller spends available energy rather than enforcing artificial target exclusivity.
6. Reports why it declined when no Orbital, energy, visible field or eligible field exists.

The default `Immediate` policy spends available 50-energy increments on MULEs. `PreserveScan` is an explicit alternative: it reserves an Orbital for scan use and/or preserves 50 energy for that purpose. A skipped call-down is therefore distinguishable from an unavailable ability.

## Return-before-expiry rule

For each live MULE, the manager compares the observed remaining lifetime with an estimate of the time needed to return to the nearest friendly Command Center, Orbital or Planetary Fortress.

Let:

- \(L\) be remaining timed life in SC2 game loops;
- \(G\) be game loops per second;
- \(d\) be straight-line distance to the nearest friendly town hall;
- \(v\) be the MULE movement speed from match game data;
- \(s\) be a 1.5-second return safety margin;
- \(h\) be a 5-second harvest-commitment allowance when the MULE is empty.

The first-pass return threshold is:

\[
\frac{L}{G} \leq \frac{d}{v} + s +
\begin{cases}
0, & \text{carrying cargo} \\
h, & \text{empty and still assigned to a mineral field}
\end{cases}
\]

When the threshold is reached, the manager issues a Smart command to the nearest town hall. It does not overwrite a cargo-bearing MULE that is already returning. Empty MULEs are peeled away from a mineral order before committing to a harvest that is unlikely to make it back. Only one return command is issued per frame, and a short retry window prevents repeated commands while the next observation catches up.

## What this does not claim

The current travel estimate is Euclidean, not a path-length solution. It is a lower bound; the safety margin reduces risk but does not prove a return is possible around every obstruction. The 5-second harvest allowance is a conservative initial policy, not a measured universal mining-cycle duration. Both should be tuned from recorded match observations and then upgraded to pathing-aware travel estimates.

A successful unit test proves the timer, decision threshold and action construction. It does not prove that the live game accepted every return command or that every MULE delivered its final load. Those claims require a match trace and replay review.

## Runtime evidence

The diagnostic stream distinguishes:

- `[Orbital] MORPH SUBMIT` — Command Center upgrade command;
- `[MULE] CALLDOWN SUBMIT` — Orbital call-down and selected mineral target;
- `[MULE] RETURN` — MULE tag, town-hall target, remaining game loops, estimated travel time, required return window and cargo state.

The controller also records distinct block reasons for missing prerequisites, an active SCV order, insufficient unreserved minerals, missing Orbital energy, scan reservations, unavailable mineral contents and depleted fields.

## Verification checklist

- [x] Read the raw timed-life fields from SC2 observations.
- [x] Preserve the timer through the protocol adapter's parse/serialize path.
- [x] Require both remaining and maximum duration before managing a MULE.
- [x] Avoid depleted fields while allowing multiple MULEs to harvest the same eligible patch.
- [x] Keep MULE return management active while another Command Center is morphing.
- [ ] Verify automatic Orbital morph in a live match.
- [ ] Verify automatic MULE call-down in a live match.
- [ ] Verify the final MULE return decision against observed cargo and replay timing.
- [ ] Replace the straight-line travel estimate with pathing-aware travel time.
