using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Mail;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Sim.Tests
{
    /// <summary>The repo's real content/, loaded once for the whole test run.</summary>
    public static class TestContent
    {
        private static readonly Lazy<ContentDb> Lazy =
            new Lazy<ContentDb>(() => ContentDb.LoadFromDirectoryTree(AppContext.BaseDirectory));

        public static ContentDb Db => Lazy.Value;

        public static MailItem Mail(string kindId, AddressId address, uint id = 1, int shift = 1)
        {
            var kind = Db.MailKind(kindId);
            return new MailItem
            {
                Id = id,
                Kind = kind.Index,
                Address = address,
                Value = (ushort)kind.BaseValue,
                SpawnShift = (byte)shift,
                DeadlineShift = (byte)(shift + kind.DeadlineOffsetShifts),
            };
        }
    }

    public static class SimDriver
    {
        /// <summary>Method names no file under the given repo-relative path prefix may declare for itself, with what to call instead (SharedHelperTests).</summary>
        public static readonly IReadOnlyDictionary<string, (string Use, string Under)> NoLocalCopies = new Dictionary<string, (string, string)>
        {
            [nameof(RunUntil)] = ("SimDriver.RunUntil", "tests/Sim.Tests/"),
            [nameof(MailIn)] = ("SimDriver.MailIn", "tests/Sim.Tests/"),
            [nameof(Request)] = ("SimDriver.Request", "tests/Sim.Tests/"),
            ["Centre"] = ("BuildRules.TileCentre", "tests/"),
            ["Check"] = ("ShotDriverBase.Check", "src/App/"),
            ["SaveShot"] = ("ShotDriverBase.SaveShot", "src/App/"),
            ["Shot"] = ("ShotDriverBase.SaveShot", "src/App/"),
            ["SignalPath"] = ("ShotDriverBase.SignalPath", "src/App/"),
            ["WriteSignal"] = ("ShotDriverBase.WriteSignal", "src/App/"),
            ["HasSignal"] = ("ShotDriverBase.HasSignal", "src/App/"),
            ["TryDelete"] = ("ShotDriverBase.ClearSignals", "src/App/"),
            ["Sig"] = ("ShotDriverBase.SignalPath", "src/App/"),
            ["Signal"] = ("ShotDriverBase.WriteSignal", "src/App/"),
            ["Finish"] = ("ShotDriverBase.Finish", "src/App/"),
        };

        /// <summary>Puts a player somewhere without walking (tests only).</summary>
        public static void Teleport(Player p, float x, float z)
        {
            p.Move.X = x;
            p.Move.Z = z;
        }

        /// <summary>Puts a player on the terrain ground at (<paramref name="x"/>, <paramref name="z"/>) without walking (tests only).</summary>
        public static void Teleport(WorldMap map, Player p, float x, float z)
        {
            p.Move.X = x;
            p.Move.Z = z;
            p.Move.Y = map.HeightAt(x, z);
            p.Move.VelY = 0f;
            p.Move.Grounded = true;
        }

        /// <summary>
        /// Queues one input per tick steering at a point until within <paramref name="stopDistance"/>:
        /// straight at it when it is close, along a tile path around houses and props otherwise.
        /// </summary>
        public static bool WalkTo(SimWorld world, Player p, float x, float z, float stopDistance = 0.3f, int maxTicks = 3000, bool sprint = false)
        {
            var path = new List<(float X, float Z)>();
            float far = x - p.Move.X, farZ = z - p.Move.Z;
            if (far * far + farZ * farZ > 3f * 3f) TilePathfinder.Find(world.Map, p.Move.X, p.Move.Z, x, z, path);
            int waypoint = 0;
            for (int i = 0; i < maxTicks; i++)
            {
                float dx = x - p.Move.X, dz = z - p.Move.Z;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist <= stopDistance) return true;
                while (waypoint < path.Count - 1)
                {
                    float wx = path[waypoint].X - p.Move.X, wz = path[waypoint].Z - p.Move.Z;
                    if (wx * wx + wz * wz > 0.6f * 0.6f) break;
                    waypoint++;
                }
                if (waypoint < path.Count - 1)
                {
                    dx = path[waypoint].X - p.Move.X; dz = path[waypoint].Z - p.Move.Z;
                    dist = MathF.Sqrt(dx * dx + dz * dz);
                }
                var input = new PlayerInput
                {
                    Seq = p.LastQueuedSeq + 1,
                    MoveX = PlayerInput.QuantizeAxis(dx / dist),
                    MoveZ = PlayerInput.QuantizeAxis(dz / dist),
                    Buttons = sprint ? InputButtons.Sprint : InputButtons.None,
                };
                world.QueueInput(p.Id, input);
                world.Step();
            }
            return false;
        }

        public static void StepTicks(SimWorld world, int ticks)
        {
            for (int i = 0; i < ticks; i++) world.Step();
        }

        /// <summary>Steps until <paramref name="done"/>, calling <paramref name="each"/> after every tick; fails if that takes longer than <paramref name="maxSeconds"/>.</summary>
        public static void RunUntil(SimWorld world, Func<bool> done, int maxSeconds, Action? each = null)
        {
            for (int i = 0; i < maxSeconds * SimConstants.TickRate && !done(); i++)
            {
                world.Step();
                each?.Invoke();
            }
            Assert.True(done(), $"still in {world.Run.Phase} of shift {world.Run.Shift} after {maxSeconds} s");
        }

        private static uint _nextRequest;

        /// <summary>Submits a request and steps once; returns the server's answer to it. world.Events is cleared first unless <paramref name="keepEvents"/>.</summary>
        public static OpResult Request(SimWorld world, Player p, SimRequest request, bool keepEvents = false)
        {
            if (!keepEvents) world.Events.Clear();
            request.RequestId = Interlocked.Increment(ref _nextRequest);
            world.Submit(p.Id, request);
            world.Step();
            return world.Events.OfType<RequestResultEvent>().Last(e => e.RequestId == request.RequestId).Result;
        }

        public static int MailIn(GridContainer c) => c.Entries.Where(e => e.Stack.Kind == StackKind.Mail).Sum(e => e.Stack.Mail.Count);
    }
}
