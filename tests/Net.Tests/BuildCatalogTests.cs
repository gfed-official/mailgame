using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Perks;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Godot-free tests for the Build catalog screen model (doc 09 §2.7): category coverage &
    /// ordering, card state text for every <see cref="ClientWorld.RecipeState"/> verdict,
    /// material have/need counts (hotbar + inventory + active backpack + Shared Build depot),
    /// footprint / quick-key / description formatting, pick-selects-and-closes behaviour, and
    /// Esc/mouse-capture policy while the catalog is open.
    /// </summary>
    public class BuildCatalogTests
    {
        private sealed class Harness
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ServerRuntime Server;
            public readonly ClientRuntime Client;
            public readonly ContentDb Content = Shared.Content;

            public Harness(uint seed = 7)
            {
                Server = new ServerRuntime(Content, new SimSettings { Seed = seed, Raids = false }, Hub);
                Client = new ClientRuntime(Content, Hub.CreateClient(), "Ada");
                Run(10);
            }

            public SimWorld Sim => Server.World;
            public ClientWorld World => Client.World!;
            public Player Truth => Sim.GetPlayer(World.LocalId)!;

            public void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    Client.Tick();
                    Server.Tick();
                }
            }

            public void ToPrep()
            {
                Assert.NotEqual(0u, Client.PressGo());
                Run(10);
                Assert.Equal(RunPhase.Prep, World.Global.Phase);
            }

            public void Give(GridContainer container, string itemId, int count)
            {
                Assert.True(Sim.Give(container, ItemStack.OfItem(Content.Item(itemId), count)));
                Run(5);
            }
        }

        [Fact]
        public void Groups_ListsEveryContentRecipeOnce_InIntendedOrder_WithNoOther_AndIncludesVehicleDepot()
        {
            var content = Shared.Content;
            var groups = BuildCatalog.Groups(content);

            var expectedCategories = new[]
            {
                BuildCatalog.BeltsAndLogistics,
                BuildCatalog.Sorting,
                BuildCatalog.Storage,
                BuildCatalog.VehiclesAndBoats,
                BuildCatalog.Industry,
                BuildCatalog.Defense,
            };
            Assert.Equal(expectedCategories, groups.Select(g => g.Category).ToArray());
            Assert.DoesNotContain(groups, g => g.Category == BuildCatalog.Other);

            var seen = new HashSet<string>();
            foreach (var (_, recipes) in groups)
            {
                foreach (var r in recipes)
                {
                    Assert.True(seen.Add(r.Id), $"duplicate recipe '{r.Id}' in catalog");
                    Assert.NotEqual(BuildCatalog.Other, BuildCatalog.CategoryOf(r.Building));
                }
            }
            Assert.Equal(content.Recipes.Count, seen.Count);
            foreach (var r in content.Recipes)
                Assert.Contains(r.Id, seen);

            var vehicles = groups.Single(g => g.Category == BuildCatalog.VehiclesAndBoats).Recipes;
            Assert.Contains(vehicles, r => r.Id == "recipe_vehicle_depot");

            // Any unknown behaviour still appears in "Other" so no recipe can ever be dropped.
            var mysteryBuilding = new BuildingDef
            {
                Id = "mystery_contraption",
                Name = "Mystery Contraption",
                Behaviour = (BuildingBehaviour)255,
            };
            var mysteryRecipe = new RecipeDef { Id = "recipe_mystery", Building = mysteryBuilding };
            var withMystery = BuildCatalog.Groups(content.Recipes.Append(mysteryRecipe).ToList());
            Assert.Equal(BuildCatalog.Other, withMystery[^1].Category);
            Assert.Contains(withMystery[^1].Recipes, r => r.Id == "recipe_mystery");
        }

        [Fact]
        public void CatalogState_FormatsEveryVerdict_AndMatchesClientWorldRecipeState()
        {
            var content = Shared.Content;
            var depot = content.Recipes.Single(r => r.Id == "recipe_vehicle_depot");
            var chest = content.Recipes.Single(r => r.Id == "recipe_chest");
            var shifted = new RecipeDef { Id = "recipe_shifted", Building = chest.Building, UnlockShift = 4 };

            Assert.Equal("Ready", HudText.CatalogState(chest, OpResult.Ok));
            Assert.Equal(CatalogStateTone.Ready, BuildCatalog.StateTone(OpResult.Ok));

            Assert.Equal("Missing materials", HudText.CatalogState(chest, OpResult.MissingMaterials));
            Assert.Equal(CatalogStateTone.Missing, BuildCatalog.StateTone(OpResult.MissingMaterials));

            Assert.NotNull(depot.Blueprint);
            Assert.Equal($"Needs blueprint: {HudText.BlueprintShortName(depot.Blueprint!.Name)}", HudText.CatalogState(depot, OpResult.NeedsBlueprint));
            Assert.Equal(CatalogStateTone.Locked, BuildCatalog.StateTone(OpResult.NeedsBlueprint));

            Assert.Equal("Unlocks at shift 4", HudText.CatalogState(shifted, OpResult.RecipeLocked));
            Assert.Equal(CatalogStateTone.Locked, BuildCatalog.StateTone(OpResult.RecipeLocked));

            Assert.Equal("Build in Prep or Delivery", HudText.CatalogState(chest, OpResult.WrongPhase));
            Assert.Equal(CatalogStateTone.Locked, BuildCatalog.StateTone(OpResult.WrongPhase));

            Assert.NotEmpty(HudText.CatalogState(chest, OpResult.Dead));
            Assert.NotEmpty(HudText.CatalogState(chest, OpResult.BadRequest));

            // End-to-end against a real ClientWorld across Lobby -> Prep -> blueprint -> materials.
            var h = new Harness();
            Assert.Equal("Build in Prep or Delivery", HudText.CatalogState(chest, h.World.RecipeState(chest)));

            h.ToPrep();
            Assert.Equal("Missing materials", HudText.CatalogState(chest, h.World.RecipeState(chest)));
            Assert.Equal($"Needs blueprint: {HudText.BlueprintShortName(depot.Blueprint.Name)}", HudText.CatalogState(depot, h.World.RecipeState(depot)));
            Assert.Equal("Motor Pool", HudText.BlueprintShortName(depot.Blueprint.Name));

            h.Sim.Grant(depot.Blueprint, h.Truth.Id);
            h.Run(5);
            Assert.Equal("Missing materials", HudText.CatalogState(depot, h.World.RecipeState(depot)));

            h.Give(h.Truth.Inventory, "plank", 8);
            h.Give(h.Truth.Inventory, "stone", 5);
            h.Give(h.Truth.Inventory, "iron_ingot", 3);
            Assert.Equal("Ready", HudText.CatalogState(depot, h.World.RecipeState(depot)));
        }

        [Fact]
        public void CardCost_CountsHotbarInventoryActiveBackpackAndSharedDepot_AndFormatsFootprintKeyAndDescription()
        {
            var h = new Harness();
            h.ToPrep();
            var content = h.Content;
            var chest = content.Recipes.Single(r => r.Id == "recipe_chest");
            var depot = content.Recipes.Single(r => r.Id == "recipe_vehicle_depot");
            var wall = content.Recipes.Single(r => r.Id == "recipe_wall_wood");

            Assert.Equal("Log 0/3", BuildCatalog.CardCost(h.World, chest));

            // 1 Log in hotbar + 1 in inventory -> 2/3.
            h.Give(h.Truth.Hotbar, "log", 1);
            h.Give(h.Truth.Inventory, "log", 1);
            Assert.Equal("Log 2/3", BuildCatalog.CardCost(h.World, chest));

            // 1 more Log in an equipped backpack -> 3/3 (counts hotbar + inventory + active backpack).
            h.Sim.Economy.AddLoot(500);
            h.Truth.Move.X = h.Sim.Map.PostOffice.ShopX;
            h.Truth.Move.Z = h.Sim.Map.PostOffice.ShopZ;
            h.Run(8);
            Assert.True(h.Client.OpenShop());
            Assert.NotEqual(0u, h.Client.Buy(content.ShopItem("backpack")));
            h.Run(8);
            h.Client.CloseShop();
            Assert.True(h.World.HasBackpack);
            h.Give(h.Truth.Backpack, "log", 1);
            Assert.Equal("Log 3/3", BuildCatalog.CardCost(h.World, chest));
            Assert.Equal(OpResult.Ok, h.World.RecipeState(chest));

            // Multi-input cost formatting + Shared Build depot counting when open/mirrored.
            Assert.Equal("Plank 0/8, Stone 0/5, Iron Ingot 0/3", BuildCatalog.CardCost(h.World, depot));
            var sharedBuild = content.Perks.First(p => p.Rules.Contains(RuleFlag.SharedBuild));
            Assert.Equal(OpResult.Ok, h.Sim.GrantPerk(h.Truth, sharedBuild));
            h.Run(5);
            uint poChestId = h.World.ChestContainerIds[0];
            var poChest = h.Sim.GetContainer(poChestId)!;
            h.Give(poChest, "plank", 8);
            // Stand near the PO chest and open it so ClientWorld mirrors BuildDepot.
            var mapChest = h.Sim.Map.Chests[0];
            h.Truth.Move.X = mapChest.X;
            h.Truth.Move.Z = mapChest.Z;
            h.Run(8);
            Assert.NotEqual(0u, h.Client.OpenContainer(poChestId));
            h.Run(8);
            Assert.NotNull(h.World.BuildDepot);
            Assert.Equal("Plank 8/8, Stone 0/5, Iron Ingot 0/3", BuildCatalog.CardCost(h.World, depot));

            // Footprints and quick key hints.
            Assert.Equal("1×1", BuildCatalog.Footprint(wall.Building));
            Assert.Equal("3×3", BuildCatalog.Footprint(depot.Building));
            Assert.Equal("3×4", BuildCatalog.Footprint(content.Building("small_port")));
            Assert.Equal("1", BuildCatalog.QuickKeyHint(content, wall));
            Assert.Equal("2 + wheel", BuildCatalog.QuickKeyHint(content, depot));

            // Every building in content gets a short non-empty description.
            foreach (var b in content.Buildings)
            {
                string desc = HudText.BuildingDescription(b);
                Assert.False(string.IsNullOrWhiteSpace(desc), $"empty description for {b.Id}");
                Assert.Contains(BuildCatalog.Footprint(b), desc);
            }
            Assert.Contains("4 m/s", HudText.BuildingDescription(content.Building("belt_mk2")));
            Assert.Contains("8×4", HudText.BuildingDescription(content.Building("chest")));
            Assert.Contains("16×10", HudText.BuildingDescription(content.Building("depot")));
        }

        [Fact]
        public void Pick_SelectsRecipeUpdatesGroupChoice_AndKeepsBuildModeActive()
        {
            var h = new Harness();
            h.ToPrep();
            var build = new BuildController(h.Client);
            Assert.True(build.Toggle());
            Assert.True(build.Active);

            var depot = h.Content.Recipes.Single(r => r.Id == "recipe_vehicle_depot");
            var chest = h.Content.Recipes.Single(r => r.Id == "recipe_chest");
            Assert.Equal(chest.Key, depot.Key);
            Assert.Equal("recipe_wall_wood", build.Recipe!.Id);
            Assert.Equal(chest, build.Chosen(depot.Key));

            // Picking Vehicle Depot updates build.Recipe, updates the storage group's Chosen(key),
            // keeps Build mode Active, and returns true to signal closing the catalog.
            Assert.True(BuildCatalog.Pick(build, depot));
            Assert.True(build.Active);
            Assert.Equal(depot, build.Recipe);
            Assert.Equal(depot, build.Chosen(depot.Key));

            // Pressing another key and returning to depot's key keeps Vehicle Depot as that group's choice.
            Assert.True(build.PressKey(0));
            Assert.Equal("recipe_wall_wood", build.Recipe!.Id);
            Assert.True(build.PressKey(depot.Key));
            Assert.Equal(depot, build.Recipe);
        }

        [Fact]
        public void EscapeAndMousePolicy_CatalogClosesBeforeLeavingBuild_AndReleasesMouse()
        {
            var h = new Harness();
            h.ToPrep();

            // Esc while catalog is open closes only the catalog (stays in Build mode, does not open Pause).
            Assert.Equal(
                EscapeAction.CloseBuildCatalog,
                SummaryDismissPolicy.ResolveEscape(
                    h.World,
                    pauseMenuOpen: false,
                    inventoryOrShopOpen: false,
                    mapOpen: false,
                    buildActive: true,
                    buildCatalogOpen: true));

            // Pause menu still takes precedence over catalog if open.
            Assert.Equal(
                EscapeAction.PauseMenuBack,
                SummaryDismissPolicy.ResolveEscape(
                    h.World,
                    pauseMenuOpen: true,
                    inventoryOrShopOpen: false,
                    mapOpen: false,
                    buildActive: true,
                    buildCatalogOpen: true));

            // Once the catalog is closed, Esc leaves Build mode as before.
            Assert.Equal(
                EscapeAction.LeaveBuild,
                SummaryDismissPolicy.ResolveEscape(
                    h.World,
                    pauseMenuOpen: false,
                    inventoryOrShopOpen: false,
                    mapOpen: false,
                    buildActive: true,
                    buildCatalogOpen: false));

            // While the catalog is open, mouse is released (PanelOpen = true, Wanted = false) and recaptured on close.
            var mouse = new MouseCapture();
            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(h.World, false, false, buildCatalogOpen: true));
            Assert.True(mouse.PanelOpen);
            Assert.False(mouse.Wanted);

            mouse.SetPanelOpen(SummaryDismissPolicy.ShouldPanelHoldMouse(h.World, false, false, buildCatalogOpen: false));
            Assert.False(mouse.PanelOpen);
            Assert.True(mouse.Wanted);
        }
    }
}
