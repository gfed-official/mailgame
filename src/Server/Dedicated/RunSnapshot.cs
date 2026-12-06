using System.Collections.Generic;
using System.Text;
using PerformativeMail.Sim;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>
    /// Doc 07 §7.2: the small rolling picture of a run the dedicated server keeps, refreshed at each
    /// Payday, so a crash can be looked into. For reading only: there is no load path (the Free Play
    /// SaveGame of §7.3, which serialises the whole SimWorld, is another thing and not built).
    /// </summary>
    public sealed class RunSnapshot
    {
        public sealed class PlayerLine
        {
            public string Name { get; init; } = "";
            public string Id { get; init; } = "";
            public string Carried { get; init; } = "";
            public float X { get; init; }
            public float Z { get; init; }
            public int Hp { get; init; }
            public bool Away { get; init; }
            public bool Dead { get; init; }
        }

        /// <summary>Why it was taken: "boot", "payday", "crash".</summary>
        public string Taken { get; init; } = "";
        public uint Tick { get; init; }
        public uint Seed { get; init; }
        public string World { get; init; } = "";
        public string WorldName { get; init; } = "";
        public string Mode { get; init; } = "";
        public bool QuickStart { get; init; }
        public int MaxPlayers { get; init; }
        public string Phase { get; init; } = "";
        public int Shift { get; init; }
        public int RunNumber { get; init; }
        public int Wallet { get; init; }
        public int Quota { get; init; }
        public int ShiftEarnings { get; init; }
        public int Enemies { get; init; }
        public int Constructs { get; init; }
        public List<PlayerLine> Players { get; init; } = new List<PlayerLine>();

        public static RunSnapshot Capture(SimWorld world, string taken, int maxPlayers)
        {
            var global = world.GetGlobalState();
            var snap = new RunSnapshot
            {
                Taken = taken,
                Tick = world.Tick,
                Seed = world.Settings.Seed,
                World = world.Map.Id,
                WorldName = world.Map.Name,
                Mode = world.Run.Mode.ToString(),
                QuickStart = world.Settings.QuickStart,
                MaxPlayers = maxPlayers,
                Phase = world.Run.Phase.ToString(),
                Shift = world.Run.Shift,
                RunNumber = world.Run.RunNumber,
                Wallet = global.Wallet,
                Quota = world.Run.Quota,
                ShiftEarnings = global.ShiftEarnings,
                Enemies = world.Enemies.Count,
                Constructs = world.Constructs.All.Count,
            };
            foreach (var p in world.Players)
            {
                snap.Players.Add(new PlayerLine
                {
                    Name = p.Name, Id = p.Id.ToString(), Carried = Carried(world, p), X = p.Move.X, Z = p.Move.Z,
                    Hp = (int)p.Hp, Away = p.Away, Dead = p.Dead,
                });
            }
            return snap;
        }

        /// <summary>"7 mail in 2 stacks; log ×5, stone ×12" — what the pockets hold, as a person reads it.</summary>
        private static string Carried(SimWorld world, Player p)
        {
            int mail = 0, mailStacks = 0;
            var items = new SortedDictionary<string, int>();
            foreach (var c in new[] { p.Hotbar, p.Inventory, p.ActiveBackpack })
                if (c != null)
                foreach (var e in c.Entries)
                {
                    if (e.Stack.Kind == StackKind.Mail) { mail += e.Stack.Count; mailStacks++; continue; }
                    string id = e.Stack.DefIndex < world.Content.Items.Count ? world.Content.Items[e.Stack.DefIndex].Id : $"item {e.Stack.DefIndex}";
                    items[id] = items.GetValueOrDefault(id) + e.Stack.Count;
                }
            var sb = new StringBuilder();
            sb.Append(mail == 0 ? "no mail" : $"{mail} mail in {mailStacks} stack{(mailStacks == 1 ? "" : "s")}");
            if (items.Count > 0)
            {
                sb.Append("; ");
                bool first = true;
                foreach (var kv in items)
                {
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append(kv.Key).Append(" ×").Append(kv.Value);
                }
            }
            return sb.ToString();
        }
    }
}
