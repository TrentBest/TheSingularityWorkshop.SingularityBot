#nullable enable annotations
using SingularityBot.Observation;

namespace SingularityBot.Behavior;

/// <summary>
/// Observation-only production facts. Unlike ProductionRecipe, this contract
/// deliberately contains no production duration and is not consumed by the
/// strategic composition compiler.
/// </summary>
public sealed record ProductionObservationRule(
    string Target,
    string Producer,
    IReadOnlyList<string>? PrerequisiteStructures = null,
    IReadOnlyList<string>? AdditionalProducerUnits = null,
    bool RequiresPoweredProducer = false)
{
    public IReadOnlyList<string> ProducerUnitNames =>
        new[] { Producer }.Concat(AdditionalProducerUnits ?? Array.Empty<string>()).ToArray();
}

/// <summary>
/// Reconciles named production objectives against the current observation,
/// shared build-job evidence, authoritative unit costs and explicit observation
/// rules. It supplies facts to ProductionPlanRuntime; it does not schedule or
/// issue actions independently of the existing bot pipeline.
/// </summary>
public sealed class ProductionPlanObservationAdapter
{
    private static readonly IReadOnlyDictionary<string, int> UnitsPerOrderByTarget =
        Sc2RaceProductionProfileCatalog.CreateDefault().Profiles
            .GroupBy(profile => profile.TargetUnit, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(profile => profile.UnitsPerOrder).DefaultIfEmpty(1).Max(),
                StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Compatibility overload for callers that already have complete strategic
    /// recipes. Runtime eligibility only consumes the recipe's producer and
    /// prerequisite fields; production duration remains owned by composition.
    /// </summary>
    public void Apply(
        ProductionPlanRuntime runtime,
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        BuildJobRuntime buildJobs,
        IReadOnlySet<ulong> unavailableProducerTags,
        IReadOnlyDictionary<string, ProductionRecipe> recipes,
        uint reservedMinerals = 0,
        uint reservedVespene = 0,
        float reservedFood = 0)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        var rules = recipes.Values
            .Where(recipe => !string.IsNullOrWhiteSpace(recipe.UnitKind))
            .GroupBy(recipe => recipe.UnitKind, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var recipe = group.First();
                    return new ProductionObservationRule(
                        recipe.UnitKind, recipe.ProducerKind, recipe.PrerequisiteStructures);
                },
                StringComparer.OrdinalIgnoreCase);
        Apply(runtime, observation, gameData, buildJobs, unavailableProducerTags,
            rules, reservedMinerals, reservedVespene, reservedFood);
    }

    /// <summary>
    /// Applies match-observation facts using rules that do not require invented
    /// production-time metadata.
    /// </summary>
    public void Apply(
        ProductionPlanRuntime runtime,
        NormalizedObservation observation,
        Sc2GameDataCatalog gameData,
        BuildJobRuntime buildJobs,
        IReadOnlySet<ulong> unavailableProducerTags,
        IReadOnlyDictionary<string, ProductionObservationRule> rules,
        uint reservedMinerals = 0,
        uint reservedVespene = 0,
        float reservedFood = 0,
        IReadOnlyDictionary<string, int>? unitsPerOrderByTarget = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(buildJobs);
        ArgumentNullException.ThrowIfNull(unavailableProducerTags);
        ArgumentNullException.ThrowIfNull(rules);
        if (!float.IsFinite(reservedFood) || reservedFood < 0)
            throw new ArgumentOutOfRangeException(nameof(reservedFood));
        if (unitsPerOrderByTarget is not null &&
            unitsPerOrderByTarget.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || entry.Value <= 0))
            throw new ArgumentException("Per-target units-per-order values must have a nonblank target and a positive count.", nameof(unitsPerOrderByTarget));

        var liveSelf = observation.Units.Where(unit =>
            unit.Alliance == UnitAlliance.Self && unit.IsLiveVisible &&
            !observation.DeadUnitTags.Contains(unit.Tag)).ToArray();

        foreach (var step in runtime.Steps)
        {
            var definition = step.Definition;
            if (!gameData.TryGetUniqueUnit(definition.Target, out var target))
            {
                step.ApplyObservation(
                    observation.GameLoop, 0, 0, false, false, false);
                continue;
            }

            var targetUnits = liveSelf.Where(unit =>
                unit.UnitKind.Equals(target.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            var completedCount = targetUnits.Count(unit => unit.BuildProgress >= 1f);
            var activeJobs = buildJobs.Jobs.Where(job =>
                job.BuildableKind.Equals(target.Name, StringComparison.OrdinalIgnoreCase) &&
                !job.IsCompleted && !job.IsFailed).ToArray();
            var associatedResultTags = activeJobs
                .Where(job => job.ResultUnitTag.HasValue)
                .Select(job => job.ResultUnitTag!.Value)
                .ToHashSet();
            var observedInProgressCount = targetUnits.Count(unit =>
                unit.BuildProgress < 1f && !associatedResultTags.Contains(unit.Tag));
            var observedAndJobProgress = observedInProgressCount + activeJobs.Length;

            // Training/morph orders are commitments even before an incomplete
            // target unit or BuildJobRuntime entry appears. Count only orders
            // whose ability is the target's authoritative ResponseData ability.
            // Zerg morph output is reported on Egg containers, not Larva.
            var unitsPerOrder = unitsPerOrderByTarget is not null
                ? unitsPerOrderByTarget.TryGetValue(target.Name, out var scopedUnitsPerOrder)
                    ? scopedUnitsPerOrder
                    : 1
                : UnitsPerOrderByTarget.TryGetValue(target.Name, out var configuredUnitsPerOrder)
                    ? configuredUnitsPerOrder
                    : 1;

            var producerOrders = liveSelf
                .Where(unit => unit.UnitKind.Equals(definition.Producer, StringComparison.OrdinalIgnoreCase))
                .Sum(unit => unit.Orders.Count(order => order.AbilityId == target.AbilityId));
            var eggOrders = string.Equals(definition.Producer, "Egg", StringComparison.OrdinalIgnoreCase)
                ? 0
                : liveSelf
                    .Where(unit => unit.UnitKind.Equals("Egg", StringComparison.OrdinalIgnoreCase))
                    .Sum(unit => unit.Orders.Count(order => order.AbilityId == target.AbilityId));

            // Producer orders and visible target units describe the same output
            // lane, so take their maximum. Each Egg, however, is a separate Zerg
            // morph container: add its paired output to that lane rather than
            // allowing one Egg to hide another already-visible incomplete unit.
            var producerOrderOutput = checked(producerOrders * unitsPerOrder);
            var eggOrderOutput = checked(eggOrders * unitsPerOrder);
            var inProgressCount = checked(
                eggOrderOutput + Math.Max(observedAndJobProgress, producerOrderOutput));

            // An unfinished structure is not an executable production facility.
            // Keep producer readiness distinct from prerequisite evidence so a
            // plan cannot train from a partially constructed producer even if
            // its author omits that producer from the prerequisite list.
            var hasRule = rules.TryGetValue(target.Name, out var rule);
            var producerNames = hasRule
                ? rule!.ProducerUnitNames
                : Array.Empty<string>();
            var producerMatchesRule = producerNames.Contains(
                definition.Producer, StringComparer.OrdinalIgnoreCase);
            var producers = producerMatchesRule
                ? liveSelf.Where(unit =>
                    unit.BuildProgress >= 1f &&
                    producerNames.Contains(unit.UnitKind, StringComparer.OrdinalIgnoreCase) &&
                    (!rule!.RequiresPoweredProducer ||
                     (unit.HasPowerEvidence && unit.IsPowered))).ToArray()
                : Array.Empty<UnitObservationFacts>();
            var producerAvailable = definition.Lane == ProductionLane.Buildings
                ? producers.Any(unit => !unit.HasCargo && !unavailableProducerTags.Contains(unit.Tag))
                : producers.Any(unit => !unit.HasOrders && !unavailableProducerTags.Contains(unit.Tag));

            // A power-gated profile requires positive per-producer power evidence.
            // Missing capture, unknown power, or an unpowered producer is not eligible.
            var prerequisitesSatisfied = hasRule && producerMatchesRule &&
                (rule!.PrerequisiteStructures ?? Array.Empty<string>()).All(prerequisite =>
                    liveSelf.Any(unit =>
                        unit.UnitKind.Equals(prerequisite, StringComparison.OrdinalIgnoreCase) &&
                        unit.BuildProgress >= 1f));

            // Resource readiness must use the cost of one complete production
            // order. Zergling game data reports per-unit cost, while one Larva
            // order creates two units and therefore consumes the paired cost.
            var mineralCostPerOrder = checked((ulong)target.MineralCost * (uint)unitsPerOrder);
            var vespeneCostPerOrder = checked((ulong)target.VespeneCost * (uint)unitsPerOrder);
            var foodRequiredPerOrder = target.FoodRequired * unitsPerOrder;
            var availableMinerals = observation.Minerals >= mineralCostPerOrder + reservedMinerals;
            var availableVespene = observation.Vespene >= vespeneCostPerOrder + reservedVespene;
            var availableFood = float.IsFinite(foodRequiredPerOrder) &&
                observation.FoodCap >= observation.FoodUsed &&
                observation.FoodCap - observation.FoodUsed + 0.0001f >= foodRequiredPerOrder + reservedFood;

            step.ApplyObservation(
                observation.GameLoop,
                completedCount,
                inProgressCount,
                producerAvailable,
                prerequisitesSatisfied,
                availableMinerals && availableVespene && availableFood);
        }
    }
}
