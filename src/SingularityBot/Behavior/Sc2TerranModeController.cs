#nullable enable annotations

using SC2APIProtocol;
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Switches Terran mode-capable units according to nearby visible threats:
/// Siege Tanks deploy against ground contacts, Hellions convert for close
/// ground engagements, Vikings choose air/ground mode, and Liberators deploy
/// their anti-ground zone only when it has a valid target context.
/// </summary>
public sealed class Sc2TerranModeController
{
    private sealed record PendingMode(uint AbilityId, uint GameLoop, string TargetKind);
    private readonly Dictionary<ulong, PendingMode> _pending = new();

    public string LastDecision { get; private set; } = "idle";

    public void Reset()
    {
        _pending.Clear();
        LastDecision = "reset";
    }

    public IReadOnlyList<SC2APIProtocol.Action> TryCreateActions(
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        LastDecision = "no-mode-change-needed";

        var friendly = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var enemies = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Enemy && unit.IsLiveVisible && unit.HasPosition &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();
        var actions = new List<SC2APIProtocol.Action>();
        var decisions = new List<string>();

        foreach (var unit in friendly.Where(unit => IsModeCapable(unit.UnitKind)).OrderBy(unit => unit.Tag))
        {
            if (_pending.TryGetValue(unit.Tag, out var pending))
            {
                if (unit.UnitKind.Equals(pending.TargetKind, StringComparison.OrdinalIgnoreCase))
                {
                    _pending.Remove(unit.Tag);
                }
                else if (unit.Orders.Any(order => order.AbilityId == pending.AbilityId) ||
                         observation.GameLoop <= pending.GameLoop + 22)
                {
                    continue;
                }
                else
                {
                    _pending.Remove(unit.Tag);
                }
            }
            if (unit.HasOrders)
                continue;

            var nearbyGround = enemies.Where(enemy => !enemy.IsFlying)
                .Select(enemy => DistanceSquared(unit, enemy)).ToArray();
            var nearbyAir = enemies.Where(enemy => enemy.IsFlying)
                .Select(enemy => DistanceSquared(unit, enemy)).ToArray();
            var healthFraction = unit.HealthMax > 0 ? unit.Health / unit.HealthMax : 1f;
            var desired = DecideMode(unit.UnitKind, nearbyGround, nearbyAir, healthFraction);
            if (desired is null)
                continue;

            var abilityId = FindUniqueAbilityId(gameData, desired.Value.Ability);
            if (abilityId is not uint resolved ||
                !gameData.TryGetAbility(resolved, out var ability) ||
                !ability.Available || ability.Target != AbilityData.Types.Target.None)
            {
                decisions.Add($"{unit.Tag}:{desired.Value.Ability}-unavailable");
                continue;
            }

            _pending[unit.Tag] = new PendingMode(resolved, observation.GameLoop, desired.Value.TargetKind);
            actions.Add(UnitCommand(unit.Tag, resolved));
            decisions.Add($"{unit.Tag}:{unit.UnitKind}->{desired.Value.TargetKind};ability={resolved}");
        }

        LastDecision = decisions.Count == 0 ? "no-mode-change-needed" : string.Join(" | ", decisions);
        return actions;
    }

    public void OnActionResult(SC2APIProtocol.Action action, ActionResult? result)
    {
        var command = action?.ActionRaw?.UnitCommand;
        if (command is null || command.UnitTags.Count == 0)
            return;
        var tag = command.UnitTags[0];
        if (result != ActionResult.Success)
            _pending.Remove(tag);
        Console.WriteLine($"[TerranMode] ACTION {(result == ActionResult.Success ? "ACCEPTED" : "REJECTED")}: unit={tag};ability={command.AbilityId};result={result}.");
    }

    private static bool IsModeCapable(string kind) =>
        kind.Equals("SiegeTank", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("SiegeTankSieged", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hellion", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Hellbat", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("VikingFighter", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("VikingAssault", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("Liberator", StringComparison.OrdinalIgnoreCase) ||
        kind.Equals("LiberatorAG", StringComparison.OrdinalIgnoreCase);

    private static (string Ability, string TargetKind)? DecideMode(
        string kind,
        IReadOnlyList<float> groundDistances,
        IReadOnlyList<float> airDistances,
        float healthFraction)
    {
        var nearestGround = groundDistances.Count == 0 ? float.PositiveInfinity : groundDistances.Min();
        var nearestAir = airDistances.Count == 0 ? float.PositiveInfinity : airDistances.Min();

        if (kind.Equals("SiegeTank", StringComparison.OrdinalIgnoreCase) &&
            healthFraction > 0.25f && nearestGround <= 169f && nearestGround >= 25f)
            return ("Morph_SiegeMode", "SiegeTankSieged");
        if (kind.Equals("SiegeTankSieged", StringComparison.OrdinalIgnoreCase) &&
            (nearestGround > 256f || nearestGround < 16f ||
             healthFraction <= 0.25f && nearestGround <= 144f))
            return ("Morph_Unsiege", "SiegeTank");

        if (kind.Equals("Hellion", StringComparison.OrdinalIgnoreCase) && nearestGround <= 36f)
            return ("Morph_Hellbat", "Hellbat");
        if (kind.Equals("Hellbat", StringComparison.OrdinalIgnoreCase) && nearestGround > 100f)
            return ("Morph_Hellion", "Hellion");

        if (kind.Equals("VikingFighter", StringComparison.OrdinalIgnoreCase) &&
            float.IsFinite(nearestGround) && nearestGround <= 81f && nearestAir > 144f)
            return ("Morph_VikingAssaultMode", "VikingAssault");
        if (kind.Equals("VikingAssault", StringComparison.OrdinalIgnoreCase) &&
            (nearestGround > 144f || nearestAir <= 196f))
            return ("Morph_VikingFighterMode", "VikingFighter");

        if (kind.Equals("Liberator", StringComparison.OrdinalIgnoreCase) &&
            nearestGround <= 144f && nearestAir > 100f)
            return ("Morph_LiberatorAGMode", "LiberatorAG");
        if (kind.Equals("LiberatorAG", StringComparison.OrdinalIgnoreCase) &&
            (nearestGround > 324f || nearestAir <= 100f))
            return ("Morph_LiberatorAAMode", "Liberator");

        return null;
    }

    private static uint? FindUniqueAbilityId(Sc2GameDataCatalog gameData, string linkName)
    {
        var matches = gameData.FindAbilities(linkName)
            .Where(ability => string.Equals(ability.LinkName, linkName, StringComparison.OrdinalIgnoreCase))
            .Select(ability => ability.AbilityId)
            .Distinct()
            .ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static float DistanceSquared(UnitObservationFacts left, UnitObservationFacts right)
    {
        var dx = left.PositionX - right.PositionX;
        var dy = left.PositionY - right.PositionY;
        return dx * dx + dy * dy;
    }

    private static SC2APIProtocol.Action UnitCommand(ulong unitTag, uint abilityId) =>
        new()
        {
            ActionRaw = new ActionRaw
            {
                UnitCommand = new ActionRawUnitCommand
                {
                    AbilityId = checked((int)abilityId),
                    UnitTags = { unitTag },
                    QueueCommand = false
                }
            }
        };
}
