# Terran Opening Production Scheduling

## Purpose

The opening production scheduler arbitrates one narrow conflict: whether another SCV should begin training at a Command Center while the first Barracks is approaching completion and the Command Center may soon need to start an Orbital Command upgrade.

This is a deadline decision, not a build-order script. The live mineral bank, food supply, available Command Center, action acceptance, and later observations remain authoritative.

## Time domain

All decisions are made in integer StarCraft II game loops. The runtime conversion constant is 22.4 game loops per second.

Duration estimates are rounded upward: loops = ceil(seconds * 22.4). The half-second handoff allowance is therefore 12 game loops. Rounding upward prevents a fractional game-loop estimate from being treated as spare time.

## Admission rule

For a committed Barracks, define:
- now: current observation game loop
- barracksDeadline: estimated Barracks completion game loop
- scvDuration: SCV training duration in game loops
- handoffBuffer: reserved gap before the Barracks deadline

An SCV order is eligible only when:

```
now + scvDuration + handoffBuffer < barracksDeadline
```

The strict inequality intentionally rejects a training completion that lands exactly on the boundary. Calculations use ulong intermediates so adding two uint durations cannot wrap around and accidentally admit an order.

The latest safe start is:

```
barracksDeadline - scvDuration - handoffBuffer - 1
```

When the Barracks has not yet been committed, this particular deadline gate does not apply. Once committed, missing completion or SCV-duration estimates fail closed.

## Deadline evidence

The current integration estimates the Barracks completion loop in this order:

1. If the Barracks is observed, use its observed build progress and the catalogued build duration.
2. Before the structure appears, if a build request was accepted by the opening controller, estimate from that request's game loop and full build duration.
3. If neither estimate can be formed, hold SCV production during the committed handoff.

These are estimates, not authoritative completion events. Worker travel, pathing, placement delay, builder interruption, construction speed modifiers, and action rejection can move the actual completion. Observations and SC2 action results must continue to correct the plan.

## Execution gates

Passing the deadline planner is necessary but not sufficient. The production controller separately requires:
- enough minerals after other reserved production costs;
- enough available food;
- an idle, eligible Command Center;
- a valid SCV train ability and catalogued cost.

The controller submits one action and waits for observed order evidence or rejection through its FSM lifecycle. The scheduler does not claim an SCV was trained merely because an action was constructed.

## Diagnostics

The opening diagnostic records the current loop, predicted Barracks deadline, SCV duration, handoff buffer, planner reason, and latest safe start. This is intended to make timing decisions inspectable in a replay or match log rather than inferred from a build-order label.

## Verification boundary

The planner is pure and deterministic. Its tests cover:
- an order that finishes before the deadline;
- exact-boundary rejection;
- unavailable Barracks completion evidence;
- no deadline gate before a Barracks is committed;
- identical decisions for identical inputs.

Passing these tests proves the scheduling rule, not that the live Terran opening reaches an Orbital on time. Match/replay evidence must still verify the actual Barracks completion, SCV order, Orbital action availability and acceptance, and resulting game state.