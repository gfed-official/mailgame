using System;
using PerformativeMail.Client;
using PerformativeMail.Sim.Content;
using PerformativeMail.Sim.Core;
using PerformativeMail.Sim.World;
using Xunit;

namespace PerformativeMail.Net.Tests
{
    /// <summary>
    /// Pure C# unit tests for V-05 building pad seating, foundation plinth depth, porch/entrance
    /// step generation on uphill and downhill slopes, mailboxes, Business Docks, Post Office,
    /// floating label elevations, harbour quay profiles, and flat-map backward compatibility.
    /// </summary>
    public class BuildingSeatingTests
    {
        private const float Tile = SimConstants.TileSize;

        private static WorldMap MakeMap(
            int cols, int rows, TileType[] tiles, short[]? corners = null,
            DestinationDef[]? destinations = null, PostOfficeDef? postOffice = null)
        {
            var map = new WorldMap
            {
                Id = $"bldg_seat_{cols}x{rows}",
                Name = "Building Seating Test",
                Cols = cols,
                Rows = rows,
                Tiles = tiles,
                TileDistrict = new byte[cols * rows],
                Destinations = destinations ?? Array.Empty<DestinationDef>(),
                PostOffice = postOffice ?? new PostOfficeDef(),
                Bare = true,
            };
            if (corners != null) map.SetCornerHeightsCm(corners);
            return map;
        }

        private static DestinationDef MakeDest(
            string typeId, TileRect lot, TileRect building, float mailboxX, float mailboxZ,
            int variant = 1, int units = 0)
        {
            var street = new StreetDef { Id = 1, Name = "Hill Lane", District = 1, Rect = new TileRect(0, 8, 12, 2) };
            return new DestinationDef
            {
                Id = 0,
                Type = Shared.Content.DestinationType(typeId),
                Address = new AddressId(1, 1, 7),
                Street = street,
                Lot = lot,
                Building = building,
                MailboxX = mailboxX,
                MailboxZ = mailboxZ,
                Variant = variant,
                Units = units,
            };
        }

        [Fact]
        public void FlatMap_BackwardCompatibility_ZeroPadsStandardStepsAndClassicLabels()
        {
            const int cols = 12, rows = 12;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            for (int x = 0; x < cols; x++) tiles[8 * cols + x] = TileType.Street;
            for (int x = 0; x < cols; x++) tiles[11 * cols + x] = TileType.Water;

            var house = MakeDest("house", new TileRect(2, 3, 3, 4), new TileRect(2, 3, 3, 2), 7f, 15f, variant: 1);
            var apt = MakeDest("apartment", new TileRect(5, 2, 6, 4), new TileRect(5, 2, 5, 3), 16f, 15f, variant: 2, units: 8);
            var pobox = MakeDest("pobox", new TileRect(1, 7, 1, 1), new TileRect(1, 1, 4, 6), 3f, 15f, variant: 0, units: 12);
            var dock = MakeDest("business_dock", new TileRect(4, 7, 4, 4), new TileRect(5, 7, 3, 3), 9f, 21f, variant: 0);
            var po = new PostOfficeDef
            {
                Rect = new TileRect(0, 0, 6, 6),
                Solid = new[] { new TileRect(0, 0, 4, 6) },
                IntakeX = 8f,
                IntakeZ = 6f,
                HasShop = true,
                ShopX = 8f,
                ShopZ = 10f,
                SpawnPadX = 10f,
                SpawnPadZ = 9f,
            };
            var flat = MakeMap(cols, rows, tiles, corners: null, destinations: new[] { house, apt, pobox, dock }, postOffice: po);

            // House on flat map: PadY = 0, single step with rise <= 0.22 m, classic label height.
            var housePad = BuildingSeating.ComputeHousePad(flat, house, out float hw, out float hd);
            Assert.Equal(0f, housePad.PadY);
            Assert.Equal(BuildingSeating.HouseFoundation, housePad.FoundationTopY, 5);
            Assert.True(housePad.PlinthBottomY <= -0.60f);
            var houseSteps = BuildingSeating.PlanHousePorchSteps(flat, house, housePad, hw, hd);
            Assert.Single(houseSteps);
            Assert.Equal(0.12f, houseSteps[0].TopY, 4);
            Assert.True(houseSteps[0].PlinthBottomY <= -0.45f);
            Assert.Equal(BuildingSeating.HouseRidgeHeight(hw) + BuildingSeating.HouseNumberAboveRidge,
                BuildingSeating.HouseNumberWorldY(flat, house), 5);

            // Apartment on flat map: PadY = 0, 0 extra steps (0.20 m slab already <= 0.22 m), classic sign height.
            var aptPad = BuildingSeating.ComputeApartmentPad(flat, apt, out float aw, out float ad);
            Assert.Equal(0f, aptPad.PadY);
            Assert.Empty(BuildingSeating.PlanApartmentEntranceSteps(flat, apt, aptPad, aw, ad));
            Assert.Equal(BuildingSeating.ApartmentHeight + BuildingSeating.ApartmentSignAboveRoof,
                BuildingSeating.ApartmentSignWorldY(flat, apt), 5);

            // Mailboxes on flat map: GroundY = 0, post sunk <= -0.35 m, classic label Y.
            var houseMb = BuildingSeating.ComputeMailboxSeating(flat, house);
            Assert.Equal(0f, houseMb.GroundY);
            Assert.True(houseMb.PostBottomY <= -0.35f);
            Assert.Equal(1.75f, houseMb.LabelY, 5);

            var poBoxMb = BuildingSeating.ComputeMailboxSeating(flat, pobox);
            Assert.Equal(0f, poBoxMb.GroundY);
            Assert.True(poBoxMb.PostBottomY <= -0.35f);
            Assert.True(poBoxMb.PlinthBottomY <= -0.40f);
            Assert.Equal(2.0f, poBoxMb.LabelY, 5);

            // Business Dock on flat map: PadY = YardY = ZoneY = 0, classic labels.
            var dockPad = BuildingSeating.ComputeDockPad(flat, dock, out _, out _);
            Assert.Equal(0f, dockPad.PadY);
            Assert.Equal(0f, dockPad.YardY);
            Assert.Equal(0f, dockPad.ZoneY);
            Assert.True(dockPad.PlinthBottomY < BuildingSeating.DockBasinLevel);
            Assert.Equal(5.9f, BuildingSeating.DockSignWorldY(flat, dock), 5);
            Assert.Equal(1.6f, BuildingSeating.DockCargoLabelWorldY(flat, dock), 5);

            // Post Office on flat map: hall, counters, spawn pad at y = 0.
            var poPad = BuildingSeating.ComputeBuildingPad(flat, po.Solid[0], BuildingSeating.PostOfficeFoundation);
            Assert.Equal(0f, poPad.PadY);
            var intake = BuildingSeating.ComputeCounterSeating(flat, po.IntakeX, po.IntakeZ, MathF.PI * 0.5f, 2.9f, 1.6f);
            Assert.Equal(0f, intake.BaseY);
            Assert.Equal(1.7f, intake.LabelY, 5);
            var spawn = BuildingSeating.ComputeSpawnPadSeating(flat, po.SpawnPadX, po.SpawnPadZ, 1.4f);
            Assert.Equal(0f, spawn.BaseY);
            Assert.False(spawn.NeedsSkirt);

            // Quay on flat map: wall -3.25..-0.05, coping -0.06..+0.06.
            var q = BuildingSeating.ComputeQuayProfile(0f, 0f);
            Assert.Equal(-0.05f, q.WallTop0, 5);
            Assert.Equal(-3.25f, q.WallBottom, 5);
            Assert.Equal(0.06f, q.CopingTop0, 5);
            Assert.Equal(-0.06f, q.CopingBottom0, 5);
        }

        [Fact]
        public void SlopedHousePad_HighHillsideAndNearDatumAndNegative_NeverBuriesAndPlinthExceeds60Cm()
        {
            const int cols = 10, rows = 10;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            var house = MakeDest("house", new TileRect(3, 2, 3, 4), new TileRect(3, 2, 3, 2), 9f, 13f, variant: 1);

            // 1. High hillside house (8.00 m .. 8.96 m, spread 96 cm): must NOT clamp to PlayableRelief's +1.00 m BuildingPadCm!
            int cc = cols + 1;
            var highCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    highCorners[cz * cc + cx] = (short)(896 - cz * 24 + (cx - 3) * 8);
            var highMap = MakeMap(cols, rows, tiles, highCorners, new[] { house });

            var highPad = BuildingSeating.ComputeHousePad(highMap, house, out _, out _);
            BuildingSeating.SampleFootprintRange(highMap, house.Building, 0.12f, out float minB, out float maxB);
            Assert.True(highPad.PadY >= maxB - 1e-4f, $"High hillside PadY {highPad.PadY} buried below uphill corner {maxB}");
            Assert.True(highPad.PadY > 8.0f, $"PadY {highPad.PadY} was clamped to ±1 m instead of real hillside elevation");
            Assert.True(highPad.PlinthBottomY <= highPad.MinGroundY - 0.60f,
                $"PlinthBottomY {highPad.PlinthBottomY} did not extend >= 0.60 m below lowest corner {highPad.MinGroundY}");
            Assert.True(highPad.PlinthBottomY <= minB - 0.60f);

            // Deterministic repeat check.
            var highPad2 = BuildingSeating.ComputeHousePad(highMap, house, out _, out _);
            Assert.Equal(highPad.PadY, highPad2.PadY);
            Assert.Equal(highPad.PlinthBottomY, highPad2.PlinthBottomY);

            // 2. Near-datum flat pad (+0.60 m): matches WorldMap.BuildingPadCm identically.
            var flatMidCorners = new short[cc * (rows + 1)];
            for (int i = 0; i < flatMidCorners.Length; i++) flatMidCorners[i] = 60;
            var midMap = MakeMap(cols, rows, tiles, flatMidCorners, new[] { house });
            var midPad = BuildingSeating.ComputeHousePad(midMap, house, out _, out _);
            Assert.Equal(midMap.BuildingPadCm(house.Building) * 0.01f, midPad.PadY, 5);
            Assert.Equal(0.60f, midPad.PadY, 5);
            Assert.True(midPad.PlinthBottomY <= 0.60f - 0.60f);

            // 3. Deep negative elevation (-2.80 m .. -2.20 m): must NOT float up to -1.00 m clamp!
            var negCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    negCorners[cz * cc + cx] = (short)(-220 - cz * 15);
            var negMap = MakeMap(cols, rows, tiles, negCorners, new[] { house });
            var negPad = BuildingSeating.ComputeHousePad(negMap, house, out _, out _);
            Assert.True(negPad.PadY < -2.0f, $"Negative-elevation PadY {negPad.PadY} floated to BuildingPadCm clamp");
            Assert.True(negPad.PlinthBottomY <= negPad.MinGroundY - 0.60f);
        }

        [Fact]
        public void PorchSteps_DownhillAndUphillSlopes_StayWithinMaxRiseAndNeverFloatOrBury()
        {
            const int cols = 10, rows = 10;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            for (int x = 0; x < cols; x++) tiles[8 * cols + x] = TileType.Street;

            // House at (3, 2, 3, 2) facing South (+Z) toward mailbox at z = 15 m.
            var house = MakeDest("house", new TileRect(3, 2, 3, 4), new TileRect(3, 2, 3, 2), 9f, 15f, variant: 1);
            int cc = cols + 1;

            // A. Downhill slope: drops 30 cm per tile southward (back z=4m -> 9.40m, front wall z=8m -> 8.80m, yard z=10m -> 8.50m).
            var downCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    downCorners[cz * cc + cx] = (short)(1000 - cz * 30);
            var downMap = MakeMap(cols, rows, tiles, downCorners, new[] { house });

            var downPad = BuildingSeating.ComputeHousePad(downMap, house, out float w, out float d);
            var downSteps = BuildingSeating.PlanHousePorchSteps(downMap, house, downPad, w, d);
            float deckTopY = downPad.PadY + BuildingSeating.HousePorchDeckTop;

            Assert.True(downSteps.Length >= 3, $"Expected multi-step flight on downhill slope, got {downSteps.Length}");
            float prevY = deckTopY;
            for (int i = 0; i < downSteps.Length; i++)
            {
                var st = downSteps[i];
                float rise = prevY - st.TopY;
                Assert.True(rise > 0f && rise <= BuildingSeating.MaxStepRise + 0.01f,
                    $"Step {i} rise {rise:F3} m exceeded {BuildingSeating.MaxStepRise} m");
                float stepWorldZ = house.Building.CenterZ + st.LocalZ;
                float g = downMap.HeightAt(house.Building.CenterX, stepWorldZ);
                Assert.True(st.TopY > g, $"Downhill step {i} buried below ground {g}");
                Assert.True(st.PlinthBottomY <= g - 0.45f, $"Downhill step {i} plinth {st.PlinthBottomY} did not sink into ground {g}");
                prevY = st.TopY;
            }
            var last = downSteps[^1];
            float landingZ = house.Building.CenterZ + last.LocalZ + last.Depth * 0.5f;
            float landingGround = downMap.HeightAt(house.Building.CenterX, landingZ);
            Assert.True(last.TopY - landingGround <= BuildingSeating.MaxStepRise + 0.01f,
                $"Bottom step drop {last.TopY - landingGround:F3} m to ground {landingGround:F3} m exceeded {BuildingSeating.MaxStepRise} m");

            // B. Uphill slope: rises 25 cm per tile southward (back z=4m -> 4.50m, front wall z=8m -> 5.00m, porch edge z=9.3m -> 5.16m, yard z=10m -> 5.25m).
            var upCorners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    upCorners[cz * cc + cx] = (short)(400 + cz * 25);
            var upMap = MakeMap(cols, rows, tiles, upCorners, new[] { house });

            var upPad = BuildingSeating.ComputeHousePad(upMap, house, out float uw, out float ud);
            float upDeckTop = upPad.PadY + BuildingSeating.HousePorchDeckTop;
            float porchEdgeGround = upMap.HeightAt(house.Building.CenterX, house.Building.CenterZ + ud * 0.5f + BuildingSeating.HousePorchDepth);
            Assert.True(upDeckTop >= porchEdgeGround + 0.05f,
                $"Uphill porch deck {upDeckTop:F3} m buried under rising front yard {porchEdgeGround:F3} m");
            Assert.True(upPad.PlinthBottomY <= upPad.MinGroundY - 0.60f);

            var upSteps = BuildingSeating.PlanHousePorchSteps(upMap, house, upPad, uw, ud);
            Assert.NotEmpty(upSteps);
            foreach (var st in upSteps)
            {
                float stepWorldZ = house.Building.CenterZ + st.LocalZ;
                float g = upMap.HeightAt(house.Building.CenterX, stepWorldZ);
                Assert.True(st.TopY >= g + 0.02f, $"Uphill step top {st.TopY:F3} m buried under ground {g:F3} m");
                Assert.True(st.PlinthBottomY <= g - 0.45f);
            }
        }

        [Fact]
        public void ApartmentPostOfficeDockMailboxAndQuay_SeatCleanlyOnSlopedTerrain()
        {
            const int cols = 14, rows = 14;
            var tiles = new TileType[cols * rows];
            for (int i = 0; i < tiles.Length; i++) tiles[i] = TileType.Grass;
            for (int x = 0; x < cols; x++) tiles[12 * cols + x] = TileType.Water;
            for (int x = 0; x < cols; x++) tiles[13 * cols + x] = TileType.DeepWater;

            int cc = cols + 1;
            var corners = new short[cc * (rows + 1)];
            for (int cz = 0; cz <= rows; cz++)
                for (int cx = 0; cx < cc; cx++)
                    corners[cz * cc + cx] = (short)(Math.Max(0, (12 - cz) * 20 + cx * 5));

            var apt = MakeDest("apartment", new TileRect(2, 2, 6, 4), new TileRect(2, 2, 5, 3), 10f, 13f, variant: 0, units: 10);
            var dock = MakeDest("business_dock", new TileRect(6, 8, 4, 4), new TileRect(7, 8, 3, 3), 13f, 23f, variant: 0);
            var house = MakeDest("house", new TileRect(8, 2, 3, 4), new TileRect(8, 2, 3, 2), 19f, 13f, variant: 2);
            var po = new PostOfficeDef
            {
                Rect = new TileRect(0, 6, 6, 6),
                Solid = new[] { new TileRect(0, 6, 4, 6) },
                IntakeX = 8f,
                IntakeZ = 18f,
                HasShop = true,
                ShopX = 8f,
                ShopZ = 22f,
                SpawnPadX = 10f,
                SpawnPadZ = 20f,
            };
            var map = MakeMap(cols, rows, tiles, corners, new[] { apt, dock, house }, po);

            // Apartment + entrance steps + MailRoomBoxes bank + lifted sign.
            var aptPad = BuildingSeating.ComputeApartmentPad(map, apt, out float aw, out float ad);
            Assert.True(aptPad.PadY >= aptPad.MaxGroundY - 1e-4f || aptPad.PadY + BuildingSeating.ApartmentEntranceTop >= aptPad.MaxGroundY);
            Assert.True(aptPad.PlinthBottomY <= aptPad.MinGroundY - 0.60f);
            var aptSteps = BuildingSeating.PlanApartmentEntranceSteps(map, apt, aptPad, aw, ad);
            Assert.NotEmpty(aptSteps);
            var bankSeat = BuildingSeating.ComputeMailboxSeating(map, apt);
            Assert.Equal(map.HeightAt(apt.MailboxX, apt.MailboxZ), bankSeat.GroundY, 5);
            Assert.True(bankSeat.PostBottomY <= bankSeat.MinGroundY - 0.35f);
            Assert.True(bankSeat.PlinthTopY >= bankSeat.MaxGroundY + 0.03f);
            Assert.True(bankSeat.PlinthBottomY <= bankSeat.MinGroundY - 0.40f);
            Assert.Equal(bankSeat.GroundY + BuildingSeating.MailRoomLabelOffset, bankSeat.LabelY, 5);
            Assert.Equal(aptPad.PadY + BuildingSeating.ApartmentHeight + BuildingSeating.ApartmentSignAboveRoof,
                BuildingSeating.ApartmentSignWorldY(map, apt), 5);

            // House mailbox on sloped verge + lifted house number.
            var mbSeat = BuildingSeating.ComputeMailboxSeating(map, house);
            Assert.Equal(map.HeightAt(house.MailboxX, house.MailboxZ), mbSeat.GroundY, 5);
            Assert.True(mbSeat.PostBottomY <= mbSeat.MinGroundY - 0.35f);
            Assert.Equal(mbSeat.GroundY + BuildingSeating.MailboxLabelOffset, mbSeat.LabelY, 5);
            var hPad = BuildingSeating.ComputeHousePad(map, house, out float hw, out _);
            Assert.Equal(hPad.PadY + BuildingSeating.HouseRidgeHeight(hw) + BuildingSeating.HouseNumberAboveRidge,
                BuildingSeating.HouseNumberWorldY(map, house), 5);

            // Post Office hall, Intake, Shop, and SpawnPad on sloped terrain.
            var poPad = BuildingSeating.ComputeBuildingPad(map, po.Solid[0], BuildingSeating.PostOfficeFoundation);
            Assert.True(poPad.PadY >= poPad.MaxGroundY - 1e-4f);
            Assert.True(poPad.PlinthBottomY <= poPad.MinGroundY - 0.60f);
            var intake = BuildingSeating.ComputeCounterSeating(map, po.IntakeX, po.IntakeZ, MathF.PI * 0.5f, 2.9f, 1.6f);
            Assert.True(intake.BaseY >= map.HeightAt(po.IntakeX, po.IntakeZ));
            Assert.True(intake.PlinthBottomY <= intake.MinGroundY - 0.60f);
            Assert.Equal(intake.BaseY + BuildingSeating.CounterLabelOffset, intake.LabelY, 5);
            var shop = BuildingSeating.ComputeCounterSeating(map, po.ShopX, po.ShopZ, MathF.PI * 0.5f, 1.7f, 1.5f);
            Assert.True(shop.BaseY >= map.HeightAt(po.ShopX, po.ShopZ));
            Assert.True(shop.PlinthBottomY <= shop.MinGroundY - 0.60f);
            var spawn = BuildingSeating.ComputeSpawnPadSeating(map, po.SpawnPadX, po.SpawnPadZ, 1.4f);
            Assert.True(spawn.NeedsSkirt);
            Assert.True(spawn.BaseY >= map.HeightAt(po.SpawnPadX, po.SpawnPadZ));
            Assert.True(spawn.PlinthBottomY <= spawn.MinGroundY - 0.60f);

            // Business Dock on sloped shore: deck, warehouse, plinth below terrain AND BasinLevel, fixtures, labels.
            var dockPad = BuildingSeating.ComputeDockPad(map, dock, out _, out _);
            Assert.Equal(dockPad.PadY, dockPad.YardY);
            Assert.True(dockPad.PadY >= dockPad.MaxGroundY - 1e-4f);
            Assert.True(dockPad.ZoneY >= map.HeightAt(dock.MailboxX, dock.MailboxZ));
            Assert.True(dockPad.PlinthBottomY <= dockPad.MinGroundY - 0.60f);
            Assert.True(dockPad.PlinthBottomY < BuildingSeating.DockBasinLevel);
            Assert.Equal(dockPad.PadY + BuildingSeating.DockSignHeight, BuildingSeating.DockSignWorldY(map, dock), 5);
            Assert.Equal(dockPad.ZoneY + BuildingSeating.DockCargoLabelOffset, BuildingSeating.DockCargoLabelWorldY(map, dock), 5);

            // Dock fixture over water drops below BasinLevel - 1.2 m; fixture on land outside lot grounds below terrain.
            float waterFixY = BuildingSeating.ComputeDockFixtureBaseY(map, dockPad, dock, 13f, 25f, out float waterFixBot);
            Assert.Equal(dockPad.YardY, waterFixY);
            Assert.True(waterFixBot <= BuildingSeating.DockBasinLevel - 1.2f + 1e-4f);
            float landFixY = BuildingSeating.ComputeDockFixtureBaseY(map, dockPad, dock, 10.5f, 23.4f, out float landFixBot);
            Assert.True(landFixY >= map.HeightAt(10.5f, 23.4f) - 1e-4f);
            Assert.True(landFixBot <= RoadGeometry.SurfaceMinY(map, 10.5f, 23.4f) - 0.45f);

            // Quay profiles on sloped shore and elevated bluff: coping flush with land, wall below BasinLevel, Z-bias avoids z-fighting.
            var slopedQ = BuildingSeating.ComputeQuayProfile(0.0f, 0.8f);
            Assert.Equal(0.06f, slopedQ.CopingTop0, 5);
            Assert.Equal(0.86f, slopedQ.CopingTop1, 5);
            Assert.True(slopedQ.CopingBottom0 <= slopedQ.WallTop0);
            Assert.True(slopedQ.CopingBottom1 <= slopedQ.WallTop1);
            Assert.True(slopedQ.WallBottom < BuildingSeating.DockBasinLevel);

            var bluffQX = BuildingSeating.ComputeQuayProfile(3.5f, 4.0f, zAxisOffset: false);
            var bluffQZ = BuildingSeating.ComputeQuayProfile(3.5f, 4.0f, zAxisOffset: true);
            Assert.Equal(3.56f, bluffQX.CopingTop0, 5);
            Assert.Equal(4.06f, bluffQX.CopingTop1, 5);
            Assert.True(bluffQZ.CopingTop0 > bluffQX.CopingTop0);
            Assert.True(bluffQX.WallBottom < BuildingSeating.DockBasinLevel);
        }

        [Fact]
        public void RealGeneratedIslandsAndFlatMaps_AllTownStructuresSeatWithoutBurialOrFloating()
        {
            var maps = new[]
            {
                WorldGenerator.Resolve(Shared.Content, "test_street", 1),
                WorldGenerator.Generate(Shared.Content, 1),
                WorldGenerator.Generate(Shared.Content, 7),
                WorldGenerator.Generate(Shared.Content, 42),
                LargeIslandGenerator.Generate(Shared.Content, 1),
            };

            bool sawElevatedHouse = false;

            foreach (var map in maps)
            {
                Assert.NotEmpty(map.Destinations);

                foreach (var dest in map.Destinations)
                {
                    if (dest.IsDock)
                    {
                        var dock = BuildingSeating.ComputeDockPad(map, dest, out _, out _);
                        BuildingSeating.SampleFootprintRange(map, dest.Building, 0.14f, out float minB, out float maxB);
                        Assert.True(dock.PadY >= maxB - 1e-4f, $"{map.Id}: dock PadY {dock.PadY} < maxB {maxB}");
                        Assert.True(dock.PlinthBottomY <= MathF.Min(minB - 0.60f, BuildingSeating.DockBasinLevel));
                        Assert.True(BuildingSeating.DockSignWorldY(map, dest) > dock.PadY + 5f);
                        Assert.True(BuildingSeating.DockCargoLabelWorldY(map, dest) >= map.HeightAt(dest.MailboxX, dest.MailboxZ) + 1.5f);
                        continue;
                    }

                    var mb = BuildingSeating.ComputeMailboxSeating(map, dest);
                    Assert.Equal(map.HeightAt(dest.MailboxX, dest.MailboxZ), mb.GroundY, 5);
                    Assert.True(mb.PostBottomY <= mb.MinGroundY - 0.35f + 1e-4f);
                    Assert.True(mb.LabelY > mb.GroundY + 1.5f);

                    if (dest.IsPoBoxBank)
                    {
                        Assert.True(mb.PlinthTopY >= mb.MaxGroundY + 0.03f);
                        Assert.True(mb.PlinthBottomY <= mb.MinGroundY - 0.40f + 1e-4f);
                        continue;
                    }

                    if (dest.IsApartment)
                    {
                        var apt = BuildingSeating.ComputeApartmentPad(map, dest, out float aw, out float ad);
                        BuildingSeating.SampleFootprintRange(map, dest.Building, 0.14f, out float minB, out float maxB);
                        Assert.True(apt.PadY >= maxB - 1e-4f);
                        Assert.True(apt.PlinthBottomY <= MathF.Min(minB, apt.MinGroundY) - 0.60f);
                        Assert.True(BuildingSeating.ApartmentSignWorldY(map, dest) > apt.PadY + BuildingSeating.ApartmentHeight);
                        foreach (var st in BuildingSeating.PlanApartmentEntranceSteps(map, dest, apt, aw, ad))
                            Assert.True(st.PlinthBottomY < st.TopY);
                        continue;
                    }

                    var house = BuildingSeating.ComputeHousePad(map, dest, out float hw, out float hd);
                    BuildingSeating.SampleFootprintRange(map, dest.Building, 0.12f, out float hMinB, out float hMaxB);
                    Assert.True(house.PadY >= hMaxB - 1e-4f, $"{map.Id} house {dest.Label}: PadY {house.PadY} < maxB {hMaxB}");
                    Assert.True(house.PlinthBottomY <= MathF.Min(hMinB, house.MinGroundY) - 0.60f,
                        $"{map.Id} house {dest.Label}: PlinthBottomY {house.PlinthBottomY} too shallow");
                    Assert.True(BuildingSeating.HouseNumberWorldY(map, dest) > house.PadY + BuildingSeating.HouseRidgeHeight(hw));

                    if (house.PadY > 2.5f) sawElevatedHouse = true;

                    var steps = BuildingSeating.PlanHousePorchSteps(map, dest, house, hw, hd);
                    Assert.NotEmpty(steps);
                    foreach (var st in steps)
                    {
                        Assert.True(float.IsFinite(st.TopY) && float.IsFinite(st.PlinthBottomY));
                        Assert.True(st.PlinthBottomY <= st.TopY - 0.45f);
                    }
                }

                // Post Office hall, counters, spawn pad.
                var po = map.PostOffice;
                foreach (var solid in po.Solid)
                {
                    var poPad = BuildingSeating.ComputeBuildingPad(map, solid, BuildingSeating.PostOfficeFoundation);
                    Assert.True(poPad.PadY >= poPad.MaxGroundY - 1e-4f);
                    Assert.True(poPad.PlinthBottomY <= poPad.MinGroundY - 0.60f);
                }
                var intakeSeat = BuildingSeating.ComputeCounterSeating(map, po.IntakeX, po.IntakeZ, 0f, 2.9f, 1.6f);
                Assert.True(intakeSeat.BaseY >= map.HeightAt(po.IntakeX, po.IntakeZ) - 1e-4f);
                Assert.True(intakeSeat.PlinthBottomY <= intakeSeat.MinGroundY - 0.60f);
                if (po.HasShop)
                {
                    var shopSeat = BuildingSeating.ComputeCounterSeating(map, po.ShopX, po.ShopZ, 0f, 1.7f, 1.5f);
                    Assert.True(shopSeat.BaseY >= map.HeightAt(po.ShopX, po.ShopZ) - 1e-4f);
                    Assert.True(shopSeat.PlinthBottomY <= shopSeat.MinGroundY - 0.60f);
                }
                var spawnSeat = BuildingSeating.ComputeSpawnPadSeating(map, po.SpawnPadX, po.SpawnPadZ, 1.4f);
                Assert.True(spawnSeat.BaseY >= map.HeightAt(po.SpawnPadX, po.SpawnPadZ) - 1e-4f);
            }

            Assert.True(sawElevatedHouse, "Expected generated islands to contain hillside houses above 2.5 m");
        }
    }
}
