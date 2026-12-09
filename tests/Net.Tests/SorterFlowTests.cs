using System.Collections.Generic;
using System.Linq;
using PerformativeMail.Client;
using PerformativeMail.Server;
using PerformativeMail.Server.Transport;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Automation;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Run;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// The Address Sorter and its filters over the loopback transport (doc 04 §2.4, doc 06 §3
    /// ConfigureConstruct, doc 09 §2.7): built on four tiles on every end, its filters put up by the
    /// interact key, stepped by a number key, seen by everybody and by whoever joins late, and the
    /// panel told what each output would take of the Intake's mail.
    /// </summary>
    public class SorterFlowTests
    {
        private const double Dt = 1.0 / 30.0;

        private sealed class Session
        {
            public readonly LoopbackHub Hub = new LoopbackHub();
            public readonly ServerRuntime Server;
            public readonly List<ClientRuntime> Clients = new List<ClientRuntime>();
            public readonly ContentDb Content = Shared.Content;

            public Session() => Server = new ServerRuntime(Content, new SimSettings { Seed = 3, Raids = false }, Hub);

            public SimWorld Sim => Server.World;

            public ClientRuntime Join(string name)
            {
                var client = new ClientRuntime(Content, Hub.CreateClient(), name, PlaytestFlags.None, 0);
                Clients.Add(client);
                Run(10);
                return client;
            }

            public void Run(int ticks)
            {
                for (int i = 0; i < ticks; i++)
                {
                    foreach (var c in Clients) c.Tick();
                    Server.Tick();
                }
            }

            public Player Truth(ClientRuntime client) => Sim.GetPlayer(client.World!.LocalId)!;
        }

        private static (Session, ClientRuntime, ClientRuntime, Construct) Built()
        {
            var s = new Session();
            var host = s.Join("host");
            var guest = s.Join("guest");
            Assert.NotEqual(0u, host.PressGo());
            s.Run(10);
            Assert.Equal(RunPhase.Prep, s.Sim.Run.Phase);
            var truth = s.Truth(host);
            s.Sim.Economy.AddLoot(1000);
            Assert.True(s.Sim.Give(truth.Inventory, ItemStack.OfItem(s.Content.Item("iron_ingot"), 10)));
            Assert.True(s.Sim.Give(truth.Inventory, ItemStack.OfItem(s.Content.Item("stone"), 10)));
            var po = s.Sim.Map.PostOffice;
            truth.Move.X = po.ShopX + 1f;
            truth.Move.Z = po.ShopZ;
            s.Run(10);
            Assert.True(host.OpenShop());
            Assert.NotEqual(0u, host.Buy(s.Content.ShopItem("bp_sorting")));
            s.Run(10);
            host.CloseShop();
            Assert.Contains(s.Content.ShopItem("bp_sorting"), guest.World!.ShopOwned);
            truth.Move.X = 31.2f;
            truth.Move.Z = 44f;
            s.Run(10);
            var sorter = s.Content.Recipes.Single(r => r.Building.Id == "address_sorter_mk1");
            Assert.Equal(OpResult.Ok, host.World!.PlaceState(sorter, 16, 21, 0));
            Assert.NotEqual(0u, host.PlaceConstruct(sorter, 16, 21, 0));
            s.Run(10);
            var built = host.World.Constructs.At(17, 22)!;
            Assert.Equal((16, 21), (built.Tx, built.Tz));
            Assert.Same(guest.World.Constructs.At(16, 21), guest.World.Constructs.At(17, 22));
            return (s, host, guest, built);
        }

        [Fact]
        public void TheInteractKey_PutsTheFiltersUp_ANumberKeyStepsThem_AndEverybodySeesIt()
        {
            var (s, host, guest, built) = Built();
            var interaction = new InteractionController(host);
            var box = AimBox.Built(host.World!.Map, built);
            ViewRay.Aim(host.World.Local, box.X, box.Y, box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);
            interaction.Update(Dt, false, false);
            Assert.Equal(InteractKind.Configure, interaction.Prompt.Kind);
            Assert.Equal("ADDRESS SORTER\n[E] Set the filters", HudText.Prompt(host.World, interaction.Prompt, out _));
            interaction.Update(Dt, true, false);
            interaction.Update(Dt, false, false);
            Assert.Same(built, host.World.FilterTarget);
            Assert.Equal(InteractKind.CloseFilters, interaction.Prompt.Kind);
            s.Run(10);
            Assert.NotNull(host.World.FilterStatus);
            Assert.Equal(s.Sim.GetPlayer(host.World.LocalId)!.ViewingFilters, 21 * s.Sim.Map.Cols + 16 + 1);

            // The panel: the title, the buffer, a card for each way out and the overflow.
            string text = HudText.FilterText(host.World);
            Assert.StartsWith("ADDRESS SORTER   ·   filters\nIn its buffer 0/8   ·   sorted 0   ·   to overflow 0\n[1]  Front\nnothing (no filter)\n", text);
            Assert.Contains("\nOverflow\nwhatever no filter catches\n", text);
            Assert.EndsWith(HudText.FilterHint, text);

            // Key 1 steps the front on to the first street there is; the panel shows it at once.
            var choices = host.World.FilterChoices(built);
            var first = choices[1];
            Assert.Equal(FilterKind.Street, first.Kind);
            Assert.True(host.PressFilterKey(0));
            Assert.Equal(first, host.World.ShownFilter(built, 0, 0));
            Assert.Equal(MailFilter.Empty, built.Filter(0, 0));
            s.Run(10);
            Assert.Equal(first, built.Filter(0, 0));
            Assert.Equal(first, guest.World!.Constructs.At(16, 21)!.Filter(0, 0));
            Assert.Equal(first, s.Sim.Constructs.At(16, 21)!.Filter(0, 0));
            string street = s.Sim.Map.GetStreet(first.Value)!.Name;
            Assert.Equal(new[] { "[1]  Front", street }, HudText.FilterRow(host.World, built, 0).Take(2));
            // A right click (step −1) back to nothing; key 3 is the right output; key 4 is nothing's.
            Assert.NotEqual(0u, host.StepFilter(0, -1));
            Assert.True(host.PressFilterKey(2));
            Assert.True(host.PressFilterKey(3));
            s.Run(10);
            Assert.Equal((MailFilter.Empty, first), (built.Filter(0, 0), built.Filter(2, 0)));
            // The kinds come after the streets and districts.
            Assert.Equal(FilterKind.Kind, choices.Last().Kind);
            Assert.Equal(s.Content.MailKinds.Count, choices.Count(c => c.Kind == FilterKind.Kind));

            // Whoever joins late finds the filters as they stand.
            var late = s.Join("late");
            Assert.Equal(first, late.World!.Constructs.At(17, 21)!.Filter(2, 0));

            // The key takes it down; walking off does too.
            interaction.Update(Dt, true, false);
            interaction.Update(Dt, false, false);
            Assert.Null(host.World.FilterTarget);
            s.Run(5);
            Assert.Equal(0, s.Sim.GetPlayer(host.World.LocalId)!.ViewingFilters);
            Assert.NotEqual(0u, host.OpenFilters(built));
            s.Run(5);
            var truth = s.Truth(host);
            truth.Move.X = 10f;
            truth.Move.Z = 47f;
            s.Run(10);
            Assert.Null(host.World.FilterTarget);
            Assert.Equal(0, truth.ViewingFilters);
        }

        [Fact]
        public void InBuildMode_ASplittersFiltersComeUpByTheInteractKey_ByKindOnly()
        {
            var (s, host, _, _) = Built();
            var truth = s.Truth(host);
            Assert.True(s.Sim.Give(truth.Inventory, ItemStack.OfItem(s.Content.Item("plank"), 4)));
            s.Run(5);
            var splitter = s.Content.Recipes.Single(r => r.Building.Id == "splitter");
            Assert.NotEqual(0u, host.PlaceConstruct(splitter, 14, 22, 0));
            s.Run(10);
            var built = host.World!.Constructs.At(14, 22)!;
            var build = new BuildController(host);
            var interaction = new InteractionController(host) { Building = () => build.Active };
            var box = AimBox.Built(host.World.Map, built);
            ViewRay.Aim(host.World.Local, box.X, box.Y, box.Z, out host.Input.YawRadians, out host.Input.PitchRadians);
            interaction.Update(Dt, false, false);
            Assert.Equal(InteractKind.PushBelt, interaction.Prompt.Kind);
            Assert.Contains("\n[hold E] Push  ·  ", HudText.Prompt(host.World, interaction.Prompt, out _));
            Assert.True(build.Toggle());
            build.Update(Dt, false, false);
            Assert.EndsWith("   ·   [E] filters", HudText.BuildPrompt(host.World, build.Ghost, out _));
            interaction.Update(Dt, false, false);
            Assert.Equal(InteractKind.Configure, interaction.Prompt.Kind);
            interaction.Update(Dt, true, false);
            Assert.Same(built, host.World.FilterTarget);
            var choices = host.World.FilterChoices(built);
            Assert.Equal(1 + s.Content.MailKinds.Count, choices.Count);
            Assert.StartsWith("SPLITTER   ·   filters by kind\n[1]  Front\nanything the others do not take\n", HudText.FilterText(host.World));
            Assert.True(host.PressFilterKey(1));
            s.Run(10);
            Assert.Equal(new MailFilter(FilterKind.Kind, s.Content.MailKinds[0].Index), s.Sim.Constructs.At(14, 22)!.Filter(1, 0));
            Assert.Equal(HudText.FilterName(host.World, built, choices[1]), HudText.FilterRow(host.World, built, 1)[1]);
        }

        [Fact]
        public void HouseFilterConfiguredViaPicker_SyncsToAllClientsAndLateJoiners()
        {
            var (s, host, guest, built) = Built();
            Assert.NotEqual(0u, host.OpenFilters(built));
            s.Run(8);
            var world = host.World!;
            Assert.Same(built, world.FilterTarget);

            // test_street has one unlocked street: opening the house picker jumps straight into its unlocked houses.
            Assert.True(host.OpenHousePicker(0));
            Assert.True(world.HousePicker.Active);
            Assert.True(world.HousePicker.ShowingHouses);
            Assert.True(world.HousePicker.SkippedStreetList);
            var page0 = world.HousePicker.VisibleEntries(world);
            Assert.Equal(FilterHousePicker.PageSize, page0.Count);
            Assert.All(page0, e => Assert.False(e.IsStreet));
            // Shift 1 Business Dock (unlockShift 3) is NOT listed.
            Assert.DoesNotContain(world.UnlockedAddresses(), d => d.IsDock);

            // Step to page 2 and pick the first house on page 2 (7 Larch Lane).
            Assert.True(host.StepHousePickerPage(1));
            Assert.Equal(1, world.HousePicker.Page);
            var page1 = world.HousePicker.VisibleEntries(world);
            var chosen = page1[0].Destination!;
            Assert.True(host.SelectHousePickerEntry(0, out uint reqId));
            Assert.NotEqual(0u, reqId);
            Assert.False(world.HousePicker.Active);

            var expected = new MailFilter(FilterKind.Address, chosen.Id);
            Assert.Equal(expected, world.ShownFilter(built, 0, 0));
            s.Run(10);

            Assert.Equal(expected, s.Sim.Constructs.At(16, 21)!.Filter(0, 0));
            Assert.Equal(expected, built.Filter(0, 0));
            Assert.Equal(expected, guest.World!.Constructs.At(16, 21)!.Filter(0, 0));
            Assert.Equal(HudText.AddressFilterLabel(chosen), HudText.FilterName(world, built, expected));
            Assert.Equal(new[] { "[1]  Front", HudText.AddressFilterLabel(chosen) }, HudText.FilterRow(world, built, 0).Take(2));

            // Late joiner sees the exact house filter too.
            var late = s.Join("late");
            Assert.Equal(expected, late.World!.Constructs.At(16, 21)!.Filter(0, 0));
        }

        [Fact]
        public void HousePicker_MultiStreetAndApartmentLabels_AreUnlockedOnlyAndStepCleanly()
        {
            uint seed = Enumerable.Range(1, 30).Select(i => (uint)i)
                .First(i => WorldGenerator.Generate(Shared.Content, i).Destinations.Any(d => d.IsApartment && d.Address.District == 4));
            var hub = new LoopbackHub();
            var server = new ServerRuntime(Shared.Content, new SimSettings { Seed = seed, MapId = WorldGenerator.SmallIsland, Raids = false }, hub);
            var host = new ClientRuntime(Shared.Content, hub.CreateClient(), "host", PlaytestFlags.None, 4);
            void Run(int ticks) { for (int i = 0; i < ticks; i++) { host.Tick(); server.Tick(); } }
            Run(10);
            Assert.NotEqual(0u, host.PressGo());
            Run(10);
            var sim = server.World;
            var truth = sim.GetPlayer(host.World!.LocalId)!;
            Assert.True(sim.Grant(Shared.Content.ShopItem("bp_sorting"), truth.Id));
            var sorterDef = Shared.Content.Building("address_sorter_mk1");
            var builtSim = sim.Constructs.Add(sorterDef, 16, 21, 0, sorterDef.Hp, 0);
            var builtClient = host.World.Constructs.Add(sorterDef, 16, 21, 0, sorterDef.Hp, 0);
            truth.Move.X = builtSim.CentreX;
            truth.Move.Z = builtSim.CentreZ;
            Run(6);

            Assert.NotEqual(0u, host.OpenFilters(builtClient));
            Run(6);
            var world = host.World;
            var apt = world.Map.Destinations.First(d => d.IsApartment);
            var lockedDest = world.Map.Destinations.FirstOrDefault(d => world.Map.OpensAt(d, world.DistrictsEarly) > 4);
            if (lockedDest != null) Assert.DoesNotContain(lockedDest, world.UnlockedAddresses());

            // Multi-street map opens on the street list first.
            Assert.True(host.OpenHousePicker(1));
            Assert.True(world.HousePicker.Active);
            Assert.False(world.HousePicker.ShowingHouses);
            Assert.False(world.HousePicker.SkippedStreetList);
            Assert.Contains("pick a street", HudText.HousePickerTitle(builtClient, world.HousePicker));

            // Find the street containing the apartment complex and step into it.
            var allStreets = FilterHousePicker.Streets(world, builtClient, 1, 0);
            int aptStreetIdx = allStreets.FindIndex(st => st.Name == apt.Street.Name);
            Assert.True(aptStreetIdx >= 0 && allStreets[aptStreetIdx].HasApartment);
            while (aptStreetIdx >= (world.HousePicker.Page + 1) * FilterHousePicker.PageSize)
                Assert.True(host.StepHousePickerPage(1));
            int localStreetIdx = aptStreetIdx - world.HousePicker.Page * FilterHousePicker.PageSize;
            Assert.True(host.SelectHousePickerEntry(localStreetIdx, out uint streetReq));
            Assert.Equal(0u, streetReq);
            Assert.True(world.HousePicker.ShowingHouses);
            Assert.Equal(apt.Street.Name, world.HousePicker.SelectedStreet);

            // Apartment label says "(all units)" and picker row details its unit range.
            string aptLabel = HudText.AddressFilterLabel(apt);
            Assert.Equal($"{apt.Label} (all units)", aptLabel);
            var houses = FilterHousePicker.HousesOnStreet(world, apt.Street.Name);
            int aptHouseIdx = houses.FindIndex(d => d.Id == apt.Id);
            Assert.True(aptHouseIdx >= 0);
            while (aptHouseIdx >= (world.HousePicker.Page + 1) * FilterHousePicker.PageSize)
                Assert.True(host.StepHousePickerPage(1));
            int localHouseIdx = aptHouseIdx - world.HousePicker.Page * FilterHousePicker.PageSize;
            var entry = world.HousePicker.VisibleEntries(world)[localHouseIdx];
            var row = HudText.HousePickerRow(entry, localHouseIdx);
            Assert.Contains("(all units)", row[0]);
            Assert.Contains($"Units 1-{apt.Units}", row[1]);

            // Back returns to street list, second Back returns to overview.
            Assert.True(host.CloseHousePicker());
            Assert.True(world.HousePicker.Active);
            Assert.False(world.HousePicker.ShowingHouses);
            Assert.True(host.CloseHousePicker());
            Assert.False(world.HousePicker.Active);

            // PO Box Bank & Business Dock labels format clearly too.
            var pobox = world.Map.Destinations.FirstOrDefault(d => d.IsPoBoxBank);
            if (pobox != null) Assert.Equal($"{pobox.Label} (all PO boxes)", HudText.AddressFilterLabel(pobox));
            var dock = world.Map.Destinations.FirstOrDefault(d => d.IsDock);
            if (dock != null) Assert.Equal($"{dock.Label} (Dock)", HudText.AddressFilterLabel(dock));
        }
    }
}
