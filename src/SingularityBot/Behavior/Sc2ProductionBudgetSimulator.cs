using System.Globalization;
using EconomyInventory = TheSingularityWorkshop.Economy.ProductionInventory;
using EconomyRecipe = TheSingularityWorkshop.Economy.ProductionRecipe;
using EconomyResourceId = TheSingularityWorkshop.Economy.ProductionResourceId;
using EconomyResourceQuantity = TheSingularityWorkshop.Economy.ProductionResourceQuantity;

namespace SingularityBot.Behavior;

/// <summary>
/// Uses Economy's production inventory contract to preview a bounded SC2
/// production budget from one authoritative observation. The inventory is
/// ephemeral: it is not game state, a reservation, or command authority.
/// </summary>
internal static class Sc2ProductionBudgetSimulator
{
    private static readonly EconomyResourceId Minerals = new("sc2.minerals");
    private static readonly EconomyResourceId Vespene = new("sc2.vespene");
    private static readonly EconomyResourceId FreeFood = new("sc2.free-food");

    public static int GetAffordableOrderCount(
        Sc2UnitFacts target,
        Sc2RaceProductionProfile profile,
        uint availableMinerals,
        uint availableVespene,
        float availableFood,
        int desiredOrders)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(profile);

        if (desiredOrders <= 0 ||
            profile.UnitsPerOrder <= 0 ||
            target.MineralCost == 0 ||
            !float.IsFinite(target.FoodRequired) ||
            target.FoodRequired < 0 ||
            !float.IsFinite(availableFood) ||
            availableFood < 0)
            return 0;

        decimal mineralCost;
        decimal vespeneCost;
        decimal foodCost;
        decimal foodStock;
        try
        {
            mineralCost = checked((decimal)target.MineralCost * profile.UnitsPerOrder);
            vespeneCost = checked((decimal)target.VespeneCost * profile.UnitsPerOrder);
            foodCost = checked((decimal)target.FoodRequired * profile.UnitsPerOrder);
            foodStock = (decimal)availableFood;
        }
        catch (OverflowException)
        {
            return 0;
        }

        var inputs = new List<EconomyResourceQuantity>
        {
            new(Minerals, mineralCost)
        };
        if (vespeneCost > 0)
            inputs.Add(new EconomyResourceQuantity(Vespene, vespeneCost));

        var capacity = foodCost > 0
            ? new[] { new ProductionResourceQuantity(FreeFood, foodCost) }
            : Array.Empty<ProductionResourceQuantity>();

        var recipe = new EconomyRecipe(
            $"sc2.training.{target.UnitId.ToString(CultureInfo.InvariantCulture)}",
            "1",
            inputs,
            capacity,
            new[]
            {
                new ProductionResourceQuantity(
                    new EconomyResourceId($"sc2.unit.{target.UnitId.ToString(CultureInfo.InvariantCulture)}"),
                    profile.UnitsPerOrder)
            });

        var openingStock = new List<ProductionResourceQuantity>();
        if (availableMinerals > 0)
            openingStock.Add(new ProductionResourceQuantity(Minerals, availableMinerals));
        if (availableVespene > 0)
            openingStock.Add(new ProductionResourceQuantity(Vespene, availableVespene));
        if (foodStock > 0)
            openingStock.Add(new ProductionResourceQuantity(FreeFood, foodStock));

        // Binary-search the largest batch that fits. Each candidate gets a
        // fresh process-local inventory, so a failed preview cannot affect the next.
        var low = 0;
        var high = desiredOrders;
        while (low < high)
        {
            var candidate = low + (int)(((long)high - low + 1L) / 2L);
            var inventory = new EconomyInventory(openingStock);
            try
            {
                inventory.Execute(Guid.NewGuid(), recipe, candidate, DateTimeOffset.UnixEpoch);
                low = candidate;
            }
            catch (InvalidOperationException)
            {
                high = candidate - 1;
            }
            catch (OverflowException)
            {
                high = candidate - 1;
            }
        }

        return low;
    }
}
