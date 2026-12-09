using System;
using System.Collections.Generic;
using System.Globalization;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;

namespace PerformativeMail.Client
{
    /// <summary>Tone of a recipe's availability in the Build catalog (doc 09 §2.7).</summary>
    public enum CatalogStateTone : byte
    {
        /// <summary>Unlocked and materials in hand: ready to build.</summary>
        Ready,
        /// <summary>Unlocked, but missing one or more input materials.</summary>
        Missing,
        /// <summary>Locked behind a blueprint, shift unlock, wrong phase, or down.</summary>
        Locked,
    }

    /// <summary>One input line on a Build catalog card: item name, units available, units required.</summary>
    public readonly struct CatalogCostPart
    {
        public readonly ItemDef Item;
        public readonly int Have;
        public readonly int Need;

        public CatalogCostPart(ItemDef item, int have, int need)
        {
            Item = item;
            Have = have;
            Need = need;
        }

        public bool Enough => Have >= Need;

        public string Format() =>
            $"{Item.Name} {Have.ToString(CultureInfo.InvariantCulture)}/{Need.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Godot-free model for the Build catalog screen (doc 09 §2.7): groups every recipe in content
    /// by category, formats footprint / quick-key / material have-need strings, and applies the
    /// card pick action to <see cref="BuildController"/>.
    /// </summary>
    public static class BuildCatalog
    {
        public const string BeltsAndLogistics = "Belts & Logistics";
        public const string Sorting = "Sorting";
        public const string Storage = "Storage";
        public const string VehiclesAndBoats = "Vehicles & Boats";
        public const string Industry = "Industry";
        public const string Defense = "Defense";
        public const string Other = "Other";

        /// <summary>Display order of catalog categories; <see cref="Other"/> is appended only if non-empty.</summary>
        public static readonly IReadOnlyList<string> CategoryOrder = new[]
        {
            BeltsAndLogistics,
            Sorting,
            Storage,
            VehiclesAndBoats,
            Industry,
            Defense,
            Other,
        };

        /// <summary>Client-side category derived from the building's behaviour, with <see cref="Other"/> as catch-all.</summary>
        public static string CategoryOf(BuildingDef def) => def.Behaviour switch
        {
            BuildingBehaviour.Belt or BuildingBehaviour.Splitter or BuildingBehaviour.Merger
                or BuildingBehaviour.Pipe or BuildingBehaviour.Inserter => BeltsAndLogistics,
            BuildingBehaviour.Sorter => Sorting,
            BuildingBehaviour.Container => Storage,
            BuildingBehaviour.VehicleDepot or BuildingBehaviour.Pier
                or BuildingBehaviour.Boat or BuildingBehaviour.Port => VehiclesAndBoats,
            BuildingBehaviour.Pump => Industry,
            BuildingBehaviour.Wall or BuildingBehaviour.Gate or BuildingBehaviour.Spikes
                or BuildingBehaviour.Alarm or BuildingBehaviour.Turret => Defense,
            _ => Other,
        };

        /// <summary>
        /// Every recipe in <paramref name="content"/> grouped by category in <see cref="CategoryOrder"/>
        /// order, preserving content order within each category. Empty categories are omitted; any
        /// unrecognised building falls into <see cref="Other"/> so no recipe is ever hidden.
        /// </summary>
        public static List<(string Category, List<RecipeDef> Recipes)> Groups(ContentDb content) =>
            Groups(content.Recipes);

        /// <summary>Groups an arbitrary recipe list in <see cref="CategoryOrder"/> order.</summary>
        public static List<(string Category, List<RecipeDef> Recipes)> Groups(IReadOnlyList<RecipeDef> recipes)
        {
            var buckets = new Dictionary<string, List<RecipeDef>>(CategoryOrder.Count);
            for (int i = 0; i < CategoryOrder.Count; i++)
                buckets[CategoryOrder[i]] = new List<RecipeDef>();

            for (int i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                string cat = CategoryOf(recipe.Building);
                if (!buckets.TryGetValue(cat, out var list)) list = buckets[Other];
                list.Add(recipe);
            }

            var result = new List<(string Category, List<RecipeDef> Recipes)>();
            for (int i = 0; i < CategoryOrder.Count; i++)
            {
                string cat = CategoryOrder[i];
                var list = buckets[cat];
                if (list.Count > 0) result.Add((cat, list));
            }
            return result;
        }

        /// <summary>Footprint of a building as "W×L" (e.g. "2×2", "3×4").</summary>
        public static string Footprint(BuildingDef def) =>
            $"{def.Width.ToString(CultureInfo.InvariantCulture)}×{def.Length.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>Quick-pick hint for a recipe: "3" when alone on its key, "3 + wheel" when sharing a group.</summary>
        public static string QuickKeyHint(ContentDb content, RecipeDef recipe)
        {
            string key = HudText.KeyName(recipe.Key);
            bool grouped = recipe.Key >= 0 && recipe.Key < content.RecipeKeys.Count
                && content.RecipeKeys[recipe.Key].Count > 1;
            return grouped ? $"{key} + wheel" : key;
        }

        /// <summary>Per-input material availability counted the same way <see cref="ClientWorld.RecipeState"/> counts it.</summary>
        public static List<CatalogCostPart> CardCosts(ClientWorld world, RecipeDef recipe)
        {
            var parts = new List<CatalogCostPart>(recipe.Inputs.Count);
            for (int i = 0; i < recipe.Inputs.Count; i++)
            {
                var input = recipe.Inputs[i];
                parts.Add(new CatalogCostPart(input.Item, world.BuildHave(input.Item), input.Count));
            }
            return parts;
        }

        /// <summary>Material cost line for a catalog card: "Log 2/3" or "Plank 8/8, Stone 5/5, Iron Ingot 3/3".</summary>
        public static string CardCost(ClientWorld world, RecipeDef recipe)
        {
            if (recipe.Inputs.Count == 0) return "Free";
            var parts = CardCosts(world, recipe);
            var text = new string[parts.Count];
            for (int i = 0; i < parts.Count; i++) text[i] = parts[i].Format();
            return string.Join(", ", text);
        }

        /// <summary>Classifies a <see cref="ClientWorld.RecipeState"/> verdict into Ready / Missing / Locked.</summary>
        public static CatalogStateTone StateTone(OpResult state) => state switch
        {
            OpResult.Ok => CatalogStateTone.Ready,
            OpResult.MissingMaterials => CatalogStateTone.Missing,
            _ => CatalogStateTone.Locked,
        };

        /// <summary>
        /// Picks <paramref name="recipe"/> from the Build catalog: ensures Build mode is active,
        /// selects the recipe (updating its key group's chosen item), and returns true so the
        /// caller closes the catalog screen.
        /// </summary>
        public static bool Pick(BuildController build, RecipeDef recipe)
        {
            if (build == null || recipe == null) return false;
            if (!build.Active && !build.Toggle()) return false;
            build.Select(recipe);
            return true;
        }
    }
}
