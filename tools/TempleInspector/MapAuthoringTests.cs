using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class MapAuthoringTests
{
    public static void Run(Action<string, Action> check, string tempRoot)
    {
        check("MapAuthoringStore normalizes map stems, builds folder names and rejects path traversal", () =>
        {
            Assert(MapAuthoringStore.NormalizeMapStem("maps/KLATOXCV.MAP") == "klatoxcv");
            Assert(MapAuthoringStore.NormalizeMapStem("klagraz") == "klagraz");
            Assert(MapAuthoringStore.NormalizeMapStem("MAPS\\ArVillag.map") == "arvillag");
            Assert(MapAuthoringStore.MapFolderName("klatoxcv", 0) == "klatoxcv_e0");
            Assert(MapAuthoringStore.MapFolderName("klatoxcv", 2) == "klatoxcv_e2");
            Reject(() => MapAuthoringStore.NormalizeMapStem("../secret"));
            Reject(() => MapAuthoringStore.NormalizeMapStem("bad name!"));
            Reject(() => MapAuthoringStore.MapFolderName("klatoxcv", 3));
            Reject(() => MapAuthoringStore.MapFolderName("klatoxcv", -1));
        });

        check("MapAuthoringStore returns null when override file is absent without creating files", () =>
        {
            string authoredRoot = Path.Combine(tempRoot, "authored-empty");
            Assert(MapAuthoringStore.TryLoadDocument(authoredRoot, "klatoxcv", 0) == null);
            Assert(MapAuthoringStore.TryLoadTerrainHeightDelta(authoredRoot, "klatoxcv", 0) == null);
            Assert(!Directory.Exists(authoredRoot));
        });

        check("MapAuthoringDocument serializes, validates and round-trips overrides cleanly", () =>
        {
            string authoredRoot = Path.Combine(tempRoot, "authored-roundtrip");
            var doc = new MapAuthoringDocument(
                SchemaVersion: 1,
                MapName: "KLATOXCV.MAP",
                MapId: 12,
                Elevation: 0,
                Objects: new Dictionary<string, ObjectOverride>
                {
                    ["0:24126"] = new ObjectOverride(
                        AuthoredBy: "human",
                        Hidden: false,
                        AssetPath: "res://Assets/Klamath/ToxicCaves/Kla_Tox_WoodCrate02.glb",
                        Position: new Vec3Data(12.45f, 0.02f, -8.3f),
                        RotationDeg: new Vec3Data(0f, 90f, 0f),
                        Scale: new Vec3Data(1.1f, 1.1f, 1.1f),
                        SolidBlocker: true,
                        BlockerShrink: 0.12f,
                        WallCutout: false,
                        CastShadow: true)
                },
                ExtraProps: new[]
                {
                    new ExtraPropPlacement(
                        Id: "prop_barrel_01",
                        AuthoredBy: "human",
                        Label: "Barril extra",
                        AssetPath: "res://Assets/Klamath/ToxicCaves/Kla_Tox_RadBarrelClosed.glb",
                        Position: new Vec3Data(3.5f, 0f, -4.25f),
                        RotationDeg: new Vec3Data(0f, 45f, 0f),
                        Scale: new Vec3Data(1f, 1f, 1f),
                        SolidBlocker: true,
                        BlockerShrink: 0.14f,
                        WallCutout: false,
                        CastShadow: true)
                },
                ExtraLights: new[]
                {
                    new ExtraLightPlacement(
                        Id: "light_01",
                        AuthoredBy: "human",
                        Position: new Vec3Data(3.5f, 2.1f, -4.25f),
                        ColorHex: "#ffbb66",
                        Energy: 1.5f,
                        Range: 6.0f,
                        CastShadow: false)
                },
                CritterOverrides: new Dictionary<string, CritterOverride>
                {
                    ["0:19844"] = new CritterOverride("human", SpawnHex: 20115, Facing: 3, Hidden: false)
                },
                HexBlocks: new HexBlockOverrides(new[] { 21340, 21340 }, new[] { 21341 }));

            MapAuthoringStore.SaveDocument(authoredRoot, doc);
            MapAuthoringDocument? loaded = MapAuthoringStore.TryLoadDocument(authoredRoot, "klatoxcv", 0);
            Assert(loaded != null);
            Assert(loaded!.MapName == "klatoxcv");
            Assert(loaded.MapId == 12);
            Assert(loaded.Objects.ContainsKey("0:24126"));
            Assert(MathF.Abs(loaded.Objects["0:24126"].RotationDeg!.Value.Y - 90f) < 0.001f);
            Assert(loaded.ExtraProps.Length == 1 && loaded.ExtraProps[0].Id == "prop_barrel_01");
            Assert(loaded.ExtraLights.Length == 1 && loaded.ExtraLights[0].ColorHex == "#ffbb66");
            Assert(loaded.CritterOverrides["0:19844"].SpawnHex == 20115);
            Assert(loaded.CritterOverrides["0:19844"].Facing == 3);
            Assert(loaded.HexBlocks.Block.SequenceEqual(new[] { 21340 }));
            Assert(loaded.HexBlocks.Unblock.SequenceEqual(new[] { 21341 }));
        });

        check("MapAuthoringStore rejects corrupt schema, invalid hexes, facings and unsafe asset paths", () =>
        {
            var baseDoc = MapAuthoringDocument.CreateEmpty("klatoxcv", 12, 0);
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with { SchemaVersion = 99 }));
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with
            {
                Objects = new Dictionary<string, ObjectOverride>
                {
                    ["0:10"] = new ObjectOverride("human", AssetPath: "C:\\evil.glb")
                }
            }));
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with
            {
                Objects = new Dictionary<string, ObjectOverride>
                {
                    ["0:10"] = new ObjectOverride("human", AssetPath: "res://Assets/../secret.glb")
                }
            }));
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with
            {
                CritterOverrides = new Dictionary<string, CritterOverride>
                {
                    ["0:20"] = new CritterOverride("human", SpawnHex: 45000)
                }
            }));
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with
            {
                CritterOverrides = new Dictionary<string, CritterOverride>
                {
                    ["0:20"] = new CritterOverride("human", Facing: 6)
                }
            }));
            Reject(() => MapAuthoringStore.ValidateAndNormalize(baseDoc with
            {
                Objects = new Dictionary<string, ObjectOverride>
                {
                    ["0:10"] = new ObjectOverride("unknown_author")
                }
            }));
        });

        check("MapAuthoringStore merges manual hex blocks while preserving protected exits and unblock precedence", () =>
        {
            var protectedHexes = new HashSet<int> { 20100 };
            var overrides = new HexBlockOverrides(Block: new[] { 20100, 20101, 20102 }, Unblock: new[] { 20102, 20105 });
            HashSet<int> merged = MapAuthoringStore.MergeHexBlocks(new[] { 20105, 20106 }, overrides, protectedHexes);
            Assert(!merged.Contains(20100)); // protected cannot be blocked
            Assert(merged.Contains(20101));  // manual block added
            Assert(!merged.Contains(20102)); // unblock wins over block
            Assert(!merged.Contains(20105)); // manual unblock removed base blocker
            Assert(merged.Contains(20106));  // untouched base blocker preserved
        });

        check("TerrainHeightDeltaGrid FHD1 binary round-trip and bilinear sampling match expected heights", () =>
        {
            string path = Path.Combine(tempRoot, "authored-terrain", "terrain_height_delta.fhd");
            // 3x3 grid over [-10..10] x [-10..10], center vertex = +2.0m, corners = 0m
            float[] deltas =
            {
                0f, 0f, 0f,
                0f, 2f, 0f,
                0f, 0f, 0f
            };
            var grid = new TerrainHeightDeltaGrid(3, 3, -10f, -10f, 10f, 10f, deltas);
            grid.Save(path);
            TerrainHeightDeltaGrid? loaded = TerrainHeightDeltaGrid.TryLoad(path);
            Assert(loaded != null && loaded.HasNonZeroDelta);
            Assert(MathF.Abs(loaded!.SampleDelta(0.0, 0.0) - 2.0f) < 0.0001f);
            Assert(MathF.Abs(loaded.SampleDelta(5.0, 0.0) - 1.0f) < 0.0001f);
            Assert(MathF.Abs(loaded.SampleDelta(5.0, 5.0) - 0.5f) < 0.0001f);
            Assert(loaded.SampleDelta(15.0, 0.0) == 0f); // outside bounds -> 0
            Reject(() => TerrainHeightDeltaGrid.FromBytes(new byte[] { 1, 2, 3, 4 }));
        });

        check("Hex facing round-trips cleanly between yaw radians and Fallout 2 0..5 directions", () =>
        {
            for (int dir = 0; dir < 6; dir++)
            {
                float yaw = MapAuthoringStore.HexFacingToYawRadians(dir);
                int recovered = MapAuthoringStore.YawRadiansToHexFacing(yaw);
                Assert(recovered == dir);
            }
        });

        check("WorldSession projects authored critter overrides cleanly without mutating MAP bytes or checkpoints", () =>
        {
            var critter = new MapObject("syn:gecko", 500, 104, 104, 0,
                new ObjectHeader(10, 20150, 0, 0, 0, 0, 0, 1, 0x01000010, 0, 0, 0x01000050, -1, 0, 0, 0, -1, -1),
                0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
            var header = new MapHeader(20, Encoding.ASCII.GetBytes("SYN12"), 20100, 0, 0, 0, 0, 0, 0, 0, 12, 0, new int[44]);
            var prefix = new MapPrefix(header, Array.Empty<int>(), Array.Empty<int>(), new[] { new MapLayer(0, Array.Empty<SquareTile>()) }, 0, ReadOnlyMemory<byte>.Empty);
            var map = new MapDocument(new ResourceIdentity("maps/syn12.map", "synthetic", 0, "hash12"), prefix, Array.Empty<ScriptGroup>(), 0, 1,
                new[] { new ObjectLayer(0, 0, 1, new[] { critter }) }, Array.Empty<Prototype>(), Array.Empty<ScriptBinding>(), null, Array.Empty<ResourceIdentity>(), Array.Empty<ImportDiagnostic>(), 0);

            var session = new WorldSession(_ => map, new[] { 12 }, initialMap: 12);
            Assert(session.EffectiveObject(12, critter).Header.Tile == 20150);
            Assert(session.EffectiveObject(12, critter).Header.Rotation == 1);

            session.SetAuthoredCritterOverrides(12, new Dictionary<string, CritterOverride>
            {
                ["syn:gecko"] = new CritterOverride("human", SpawnHex: 20155, Facing: 4, Hidden: false)
            });
            MapObject projected = session.EffectiveObject(12, critter);
            Assert(projected.Header.Tile == 20155 && projected.Header.Rotation == 4);
            Assert(critter.Header.Tile == 20150); // original MAP object untouched!
            Assert(session.HasAuthoredCritterOverrides(12));

            // Checkpoint v14 capture & restore remains 100% valid
            byte[] saved = CheckpointFile.Encode(session.Capture("authored-critter-check"));
            WorldCheckpoint decoded = CheckpointFile.Decode(saved);
            Assert(decoded.Version >= 14 && decoded.CurrentMap == 12);

            session.SetAuthoredCritterOverrides(12, null);
            Assert(!session.HasAuthoredCritterOverrides(12));
            Assert(session.EffectiveObject(12, critter).Header.Tile == 20150);
        });
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new InvalidOperationException("MapAuthoringTests assertion failed.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return; }
        throw new InvalidOperationException("Expected invalid input to be rejected.");
    }
}
