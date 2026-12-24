using System;
using System.Collections.Generic;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.Inventory;
using PerformativeMail.Sim.Players;
using PerformativeMail.Sim.Vehicles;
using PerformativeMail.Sim.World;

namespace PerformativeMail.Sim
{
    /// <summary>
    /// The vehicles of the run (doc 04 §3.1, doc 06 §3 "vehicle movement: S with driver
    /// prediction"). A bought vehicle stands parked by the counter; who is beside it gets into the
    /// saddle with a request, and from then on it is part of the rider's movement state, stepped
    /// by <see cref="PlayerMovement.Step"/> on the server and in the rider's prediction alike.
    /// The jump key gets off; so does going down or losing the connection. The cargo grid rides
    /// with it and is the rider's to open. What is bought is the team's until the run ends.
    /// </summary>
    public sealed partial class SimWorld
    {
        private readonly List<Vehicle> _vehicles = new List<Vehicle>();

        public IReadOnlyList<Vehicle> Vehicles => _vehicles;

        public Vehicle? GetVehicle(EntityId id)
        {
            foreach (var v in _vehicles) if (v.Id == id) return v;
            return null;
        }

        /// <summary>The vehicle the player sits on, null on foot.</summary>
        public Vehicle? RiddenBy(EntityId player)
        {
            if (player.IsNone) return null;
            foreach (var v in _vehicles) if (v.Rider == player) return v;
            return null;
        }

        /// <summary>
        /// Puts a vehicle down parked (tests, kits; the shop's purchase goes through here). Null if
        /// there is no free spot by the counter.
        /// </summary>
        public Vehicle? AddVehicle(VehicleDef def, EntityId buyer)
        {
            if (def.OnWater)
            {
                // A boat is moored on the water nearest the counter (doc 04 §3.3); a map without water has no room for one.
                if (!FindMooring(out float bx, out float bz)) return null;
                return AddVehicleAt(def, bx, bz, 0f, buyer);
            }
            if (!FindParking(out float x, out float z)) return null;
            return AddVehicleAt(def, x, z, Map.PostOffice.SpawnYaw, buyer);
        }

        /// <summary>The middle of the free tile of water nearest the counter (the pad without one): none built over it, no boat near.</summary>
        private bool FindMooring(out float x, out float z)
        {
            var po = Map.PostOffice;
            float ox = po.HasShop ? po.ShopX : po.SpawnPadX, oz = po.HasShop ? po.ShopZ : po.SpawnPadZ;
            const float tile = SimConstants.TileSize;
            float best = float.MaxValue;
            x = z = 0f;
            for (int tz = 0; tz < Map.Rows; tz++)
                for (int tx = 0; tx < Map.Cols; tx++)
                {
                    if (!PlayerMovement.BoatGoes(Map, Constructs, tx, tz)) continue;
                    // All round it water too, so it floats clear of the quay.
                    bool open = true;
                    for (int dz = -1; dz <= 1 && open; dz++)
                        for (int dx = -1; dx <= 1 && open; dx++)
                            if (!PlayerMovement.BoatGoes(Map, Constructs, tx + dx, tz + dz)) open = false;
                    if (!open) continue;
                    float cx = (tx + 0.5f) * tile, cz = (tz + 0.5f) * tile;
                    bool taken = false;
                    foreach (var v in _vehicles) if (Near(cx, cz, v.X, v.Z, 2.5f)) taken = true;
                    if (taken) continue;
                    float d = (cx - ox) * (cx - ox) + (cz - oz) * (cz - oz);
                    if (d < best) { best = d; x = cx; z = cz; }
                }
            return best < float.MaxValue;
        }

        public Vehicle AddVehicleAt(VehicleDef def, float x, float z, float heading, EntityId buyer = default)
        {
            float y = VehicleSlopePhysics.GroundY(Map, Constructs, def, x, z);
            var cargo = CreateContainer(def.Cargo.Id, EntityId.None, x, z);
            cargo.Y = y;
            var v = new Vehicle(_entityIds.Allocate(EntityClass.Vehicle), def, cargo.Container, x, z, heading, y);
            cargo.Vehicle = v;
            _vehicles.Add(v);
            ApplyContainerRows();
            Events.Add(new VehicleAddedEvent
            {
                Vehicle = v.Id, Def = def.Index, X = x, Z = z, Heading = heading, CargoContainer = cargo.Container.Id, Buyer = buyer,
            });
            if (def.Fuelled) Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = v.Fuel });
            return v;
        }

        /// <summary>
        /// The free tile nearest the counter (the spawn pad if the map has no shop) to park a new
        /// vehicle on: open walkable ground with nothing on it — no prop, nothing built, no other
        /// vehicle — and clear of the counter, the Intake and the pad's seats.
        /// </summary>
        private bool FindParking(out float x, out float z)
        {
            var po = Map.PostOffice;
            float ox = po.HasShop ? po.ShopX : po.SpawnPadX, oz = po.HasShop ? po.ShopZ : po.SpawnPadZ;
            const float tile = SimConstants.TileSize;
            int otx = (int)MathF.Floor(ox / tile), otz = (int)MathF.Floor(oz / tile);
            float best = float.MaxValue;
            x = z = 0f;
            for (int ring = 0; ring <= 6; ring++)
            {
                for (int tz = otz - ring; tz <= otz + ring; tz++)
                {
                    for (int tx = otx - ring; tx <= otx + ring; tx++)
                    {
                        if (Math.Max(Math.Abs(tx - otx), Math.Abs(tz - otz)) != ring) continue;
                        if (!ParkingFree(tx, tz)) continue;
                        float cx = (tx + 0.5f) * tile, cz = (tz + 0.5f) * tile;
                        float d = (cx - ox) * (cx - ox) + (cz - oz) * (cz - oz);
                        if (d < best) { best = d; x = cx; z = cz; }
                    }
                }
                if (best < float.MaxValue) return true;
            }
            return false;
        }

        private bool ParkingFree(int tx, int tz)
        {
            if (!Map.InBounds(tx, tz) || Map.IsSolid(tx, tz) || Constructs.NavBlocked(tx, tz)) return false;
            if (Constructs.HasSolidProp(tx, tz)) return false;
            if (Constructs.At(tx, tz) != null) return false;
            const float tile = SimConstants.TileSize;
            float cx = (tx + 0.5f) * tile, cz = (tz + 0.5f) * tile;
            var po = Map.PostOffice;
            if (Near(cx, cz, po.IntakeX, po.IntakeZ, 1.6f)) return false;
            if (po.HasShop && Near(cx, cz, po.ShopX, po.ShopZ, 1.6f)) return false;
            for (int seat = 0; seat < PostOfficeDef.Seats; seat++)
            {
                po.Seat(seat, out float sx, out float sz);
                if (Near(cx, cz, sx, sz, 1.2f)) return false;
            }
            foreach (var v in _vehicles)
                if (Near(cx, cz, v.X, v.Z, 1.0f)) return false;
            return true;
        }

        private static bool Near(float ax, float az, float bx, float bz, float r) => (ax - bx) * (ax - bx) + (az - bz) * (az - bz) < r * r;

        private OpResult MountOp(Player player, in SimRequest r)
        {
            if (player.Dead) return OpResult.Dead;
            if (player.Move.Riding || RiddenBy(player.Id) != null) return OpResult.AlreadyRiding;
            var v = GetVehicle(new EntityId(r.EntryId));
            if (v == null) return OpResult.BadRequest;
            if (v.Ridden) return OpResult.Ridden;
            if (!player.WasWithin(v.X, v.Z, _serverInteractRange + v.Def.BodyOffset, _rewindTicks)) return OpResult.OutOfRange;
            if (v.Def.Fuelled && v.Fuel <= 0f) return OpResult.NoFuel;

            CloseExternal(player, notify: true);
            v.Rider = player.Id;
            Vehicle.Forward(v.Heading, out float hx, out float hz);
            player.Move.X = v.X;
            player.Move.Z = v.Z;
            player.Move.Y = VehicleSlopePhysics.GroundY(Map, Constructs, v.Def, v.X, v.Z);
            v.Y = player.Move.Y;
            player.Move.VelY = 0f;
            player.Move.Grounded = true;
            player.Move.Ride = (byte)(v.Def.Index + 1);
            player.Move.RideSpeed = 0f;
            player.Move.HeadX = hx;
            player.Move.HeadZ = hz;
            Events.Add(new VehicleMountedEvent { Vehicle = v.Id, Player = player.Id });
            TakeOver(v, player);
            return OpResult.Ok;
        }

        /// <summary>
        /// After the players have moved: a ridden vehicle is where its rider is. Whoever is off —
        /// by the jump key in their step, gone down, away, put somewhere by the server, or gone —
        /// leaves it parked where it last was.
        /// </summary>
        private void StepVehicles()
        {
            foreach (var v in _vehicles)
            {
                if (!v.Ridden) continue;
                var rider = GetPlayer(v.Rider);
                if (rider != null && rider.Move.Ride == v.Def.Index + 1 && !rider.Dead && !rider.Away)
                {
                    v.X = rider.Move.X;
                    v.Y = rider.Move.Y;
                    v.Z = rider.Move.Z;
                    v.Heading = Vehicle.YawOf(rider.Move.HeadX, rider.Move.HeadZ, v.Heading);
                    MoveCargo(v);
                    if (!v.Def.Fuelled) continue;
                    // Doc 04 §3.1: it burns while it rolls; dry, it stops and its driver gets down.
                    // A boat dry on the water drifts to a stop with its skipper aboard, who may fill it from the seat (design choice 113).
                    bool wasDry = v.Fuel <= 0f;
                    if (rider.Move.RideSpeed > 0.1f) v.Fuel = MathF.Max(0f, v.Fuel - SimConstants.TickDt);
                    if (v.Def.OnWater)
                    {
                        rider.Move.Becalmed = v.Fuel <= 0f;
                        if (v.Fuel <= 0f && !wasDry) Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = 0f });
                        else if (v.Fuel > 0f && Tick % SimConstants.TickRate == 0) Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = v.Fuel });
                        continue;
                    }
                    if (v.Fuel <= 0f)
                    {
                        Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = 0f });
                        Park(v, rider);
                    }
                    else if (Tick % SimConstants.TickRate == 0) Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = v.Fuel });
                    continue;
                }
                Park(v, rider);
            }
        }

        /// <summary>Who joins hears how much fuel each vehicle that burns it has.</summary>
        public void SendVehicleFuel(EntityId player)
        {
            foreach (var v in _vehicles)
                if (v.Def.Fuelled) Events.Add(new VehicleFuelEvent { Audience = player, Vehicle = v.Id, Seconds = v.Fuel });
        }

        /// <summary>Doc 04 §3.1: an Oil Can out of the pockets (the hand's first) into the tank of a vehicle beside the carrier.</summary>
        private OpResult RefuelOp(Player player, in SimRequest r)
        {
            if (player.Dead) return OpResult.Dead;
            var v = GetVehicle(new EntityId(r.EntryId));
            if (v == null || !v.Def.Fuelled) return OpResult.BadRequest;
            if (!player.WasWithin(v.X, v.Z, _serverInteractRange + v.Def.BodyOffset, _rewindTicks)) return OpResult.OutOfRange;
            if (v.Fuel + v.Def.FuelSecondsPerCan > v.Def.TankSeconds + 0.5f) return OpResult.TankFull;
            var can = Content.Item("oil_can");
            foreach (var pocket in new[] { player.Hotbar, player.Inventory, player.ActiveBackpack })
            {
                if (pocket == null || !TakeOne(pocket, can.Index)) continue;
                CommitContainer(pocket.Id);
                v.Fuel = MathF.Min(v.Def.TankSeconds, v.Fuel + v.Def.FuelSecondsPerCan);
                if (GetPlayer(v.Rider) is { } skipper) skipper.Move.Becalmed = false;
                Events.Add(new VehicleFuelEvent { Vehicle = v.Id, Seconds = v.Fuel });
                return OpResult.Ok;
            }
            return OpResult.NoOilCan;
        }

        /// <summary>A vehicle standing parked whose rear (its loading face) is on the tile; null for none.</summary>
        public Vehicle? LoadingFaceOn(int tx, int tz)
        {
            // A Small Port's loading face is on its quay, and loads the boat in its bay (doc 04 §3.3).
            if (Constructs.At(tx, tz) is { Def.IsPort: true } port && PortLoadingTile(port) == (tx, tz))
                return InBay(port) is { Def.LoadingFace: true } boat ? boat : null;
            foreach (var v in _vehicles)
            {
                if (!v.Def.LoadingFace || v.Ridden || v.NpcDriving) continue;
                Vehicle.Rear(v.Def, v.X, v.Z, v.Heading, out float rx, out float rz);
                if ((int)MathF.Floor(rx / SimConstants.TileSize) == tx && (int)MathF.Floor(rz / SimConstants.TileSize) == tz) return v;
            }
            return null;
        }

        private void Park(Vehicle v, Player? rider)
        {
            if (rider != null && rider.Move.Ride != 0)
            {
                rider.Move.Ride = 0;
                rider.Move.RideSpeed = 0f;
                rider.Move.Becalmed = false;
            }
            var by = v.Rider;
            v.Rider = EntityId.None;
            SnapIntoBay(v);
            MoveCargo(v);
            Events.Add(new VehicleParkedEvent { Vehicle = v.Id, X = v.X, Z = v.Z, Heading = v.Heading, Player = by });
            HandBack(v);
        }

        private void MoveCargo(Vehicle v)
        {
            v.Y = VehicleSlopePhysics.GroundY(Map, Constructs, v.Def, v.X, v.Z);
            if (!_containers.TryGetValue(v.Cargo.Id, out var info)) return;
            info.X = v.X;
            info.Y = v.Y;
            info.Z = v.Z;
        }

        /// <summary>Takes a vehicle away (the smoke, tests): its rider set down, the mail in its cargo back to the Intake.</summary>
        public bool RemoveVehicle(Vehicle v)
        {
            if (!_vehicles.Contains(v)) return false;
            var rider = GetPlayer(v.Rider);
            if (rider != null) { rider.Move.Ride = 0; rider.Move.RideSpeed = 0f; rider.Move.Becalmed = false; rider.Move.HeadX = 0f; rider.Move.HeadZ = 0f; }
            foreach (var p in _players)
                if (p.OpenContainer == v.Cargo.Id) CloseExternal(p, notify: true);
            ReturnMailToIntake(v.Cargo);
            CommitContainer(Intake.Id);
            _containers.Remove(v.Cargo.Id);
            _vehicles.Remove(v);
            Events.Add(new VehicleRemovedEvent { Vehicle = v.Id });
            return true;
        }

        /// <summary>A run ends or begins: no vehicle is left, nor what was in its cargo (the run's mail is gone with the run).</summary>
        private void ClearVehicles()
        {
            if (_vehicles.Count == 0) return;
            foreach (var v in _vehicles)
            {
                var rider = GetPlayer(v.Rider);
                if (rider != null) { rider.Move.Ride = 0; rider.Move.RideSpeed = 0f; rider.Move.Becalmed = false; rider.Move.HeadX = 0f; rider.Move.HeadZ = 0f; }
                foreach (var p in _players)
                    if (p.OpenContainer == v.Cargo.Id) CloseExternal(p, notify: true);
                _containers.Remove(v.Cargo.Id);
            }
            _vehicles.Clear();
            Events.Add(new VehiclesClearedEvent());
        }
    }
}
