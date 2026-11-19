using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.Geometry;

public enum ArroyoSceneryCategory
{
    Yurt,
    Bridge,
    Well,
    Campfire,
    Fence,
    FenceGate,
    Tree,
    Crop,
    Plant,
    Cactus,
    Rock,
    Cliff,
    TribalProp
}

/// <summary>Single-object 3D presentation mapping for Arroyo exterior maps (Maps 4, 5 and 35).</summary>
public sealed record ArroyoPropSpec(
    string AssetPath,
    float TargetWidth,
    ArroyoSceneryCategory Category,
    string DisplayLabel,
    float ExtraYawRadians = 0f,
    bool AlignToNeighbors = false,
    bool EmitWarmLight = false);

/// <summary>Multi-hex architectural assembly (tribal yurt or suspension bridge span) grouped from original MAP walls/scenery.</summary>
public sealed record ArroyoStructureCluster(
    string Id,
    ArroyoSceneryCategory Category,
    string AssetPath,
    string DisplayLabel,
    GroundPoint Center,
    float Width,
    float Length,
    float YawRadians,
    int RepeatSegments,
    string[] MemberKeys);

/// <summary>
/// Pure .NET catalog mapping verified Fallout 2 PIDs/FIDs in Arroyo exterior maps (<c>maps/arvillag.map</c> Map 4,
/// <c>maps/arbridge.map</c> Map 5 and <c>maps/argarden.map</c> Map 35) to 3D GLB assets without touching
/// <see cref="NaturePresentation"/> (Maps 4/126 rocks &amp; Temple exterior burnt trees) or original MAP records.
/// </summary>
public static class ArroyoSceneryCatalog
{
    public const int VillageMapId = 4;
    public const int BridgeMapId = 5;
    public const int GardenMapId = 35;

    private const string ArroyoDir = "res://Assets/Arroyo/";
    private const string NatureDir = "res://Assets/Nature/";
    private const string MojaveDir = "res://Assets/ProjectMojave/Environment/";
    private const string ContainersDir = "res://Assets/Containers/";

    public static bool IsArroyoExteriorMap(int mapId) => mapId is VillageMapId or BridgeMapId or GardenMapId;

    private static int ObjectTypeOf(MapObject obj) => (obj.Header.Pid >> 24) & 0xFF;
    private static double Hypot(double dx, double dz) => Math.Sqrt(dx * dx + dz * dz);

    /// <summary>True for the Fallout 2 wall FIDs that compose Arroyo's circular tribal yurts (<c>ybk1*</c>, <c>yar1*</c>, <c>yar2*</c>).</summary>
    public static bool IsYurtWall(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false; // Wall
        int idx = obj.Header.Fid & 0xFFF;
        return idx is (>= 965 and <= 997) or (>= 1219 and <= 1242);
    }

    /// <summary>True for Arroyo yurt support poles/ropes/symbols that belong visually to the tent structure.</summary>
    public static bool IsYurtAccessory(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return false; // Scenery
        int idx = obj.Header.Fid & 0xFFF;
        return idx is (>= 920 and <= 933) or 387 or 388; // arwlsc01..14, ypole2..3
    }

    /// <summary>True for wooden fence wall segments (<c>fen1000..fen9001</c>) around Arroyo's Brahmin pen and gardens.</summary>
    public static bool IsWoodenFenceWall(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 319 and <= 332;
    }

    /// <summary>True for the Arroyo Great Bridge railing wall pieces (<c>arail00..25.frm</c>).</summary>
    public static bool IsBridgeRailing(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 3) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 1243 and <= 1268;
    }

    /// <summary>True for the Arroyo Great Bridge canyon scenery frames (<c>aybridg1..8.frm</c>).</summary>
    public static bool IsBridgeCanyon(MapObject obj)
    {
        if (ObjectTypeOf(obj) != 2) return false;
        int idx = obj.Header.Fid & 0xFFF;
        return idx is >= 934 and <= 941;
    }

    /// <summary>True for the three carved Vault Dweller Stone Head pieces (<c>head1..3.frm</c>) in Arroyo Village.</summary>
    public static bool IsVaultDwellerMonument(MapObject obj) =>
        ObjectTypeOf(obj) == 2 && obj.Header.Pid is 33555369 or 33555370 or 33555371;

    /// <summary>
    /// Resolves a single-object Arroyo 3D model for <paramref name="obj"/> on Maps 4, 5 or 35.
    /// Returns <see langword="null"/> for objects owned by <see cref="NaturePresentation"/> or by multi-hex clusters.
    /// </summary>
    public static ArroyoPropSpec? ResolveSingle(int mapId, MapObject obj)
    {
        if (!IsArroyoExteriorMap(mapId)) return null;
        if (NaturePresentation.Resolve(mapId, obj) != null) return null;
        if (IsYurtWall(obj) || IsYurtAccessory(obj) || IsBridgeRailing(obj) || IsBridgeCanyon(obj) || IsVaultDwellerMonument(obj)) return null;

        int type = ObjectTypeOf(obj);
        int pid = obj.Header.Pid;
        int idx = obj.Header.Fid & 0xFFF;

        // Wooden fence walls (arvillag.map Brahmin pen & perimeter)
        if (type == 3 && IsWoodenFenceWall(obj))
        {
            bool isPost = idx is 319 or 324 or 327 or 330; // fen1000, fen4000, fen6000, fen8000 corner/end posts
            return isPost
                ? new(ArroyoDir + "ArroyoWoodFencePost.glb", 0.11f, ArroyoSceneryCategory.Fence, "Poste de cerca")
                : new(ArroyoDir + "ArroyoWoodFence.glb", 1.05f, ArroyoSceneryCategory.Fence, "Cerca de madeira", AlignToNeighbors: true);
        }

        if (type != 2) return null; // Scenery only below

        // Gate door (wooden gate on the Brahmin pen)
        if (pid == 33554519 && idx == 125)
            return new(ArroyoDir + "ArroyoCorralFence.glb", 1.75f, ArroyoSceneryCategory.FenceGate, "Portão de madeira", AlignToNeighbors: true);

        // Village Well (arvillag.map)
        if (pid == 33554815 && idx == 385)
            return new(ArroyoDir + "ArroyoWell.glb", 2.45f, ArroyoSceneryCategory.Well, "Poço da aldeia");

        // Fire pits (arvillag / argarden / arbridge)
        if (pid == 33555044 && idx == 622)
            return new(ArroyoDir + "ArroyoCampfire.glb", 1.45f, ArroyoSceneryCategory.Campfire, "Fogueira tribal", EmitWarmLight: true);

        // Agricultural cart
        if (pid == 33554800 && idx == 369)
            return new(ArroyoDir + "ArroyoCart.glb", 2.20f, ArroyoSceneryCategory.TribalProp, "Carroça agrícola");

        // Skull poles (tribal totems)
        if (pid is 33555372 or 33555373 or 33555374)
            return new(ArroyoDir + "ArroyoSkullPole.glb", 1.35f, ArroyoSceneryCategory.TribalProp, "Poste tribal de crânios");

        // Tribal rugs & bedrolls
        if (pid is 33554808 or 33554809 or 33554810)
            return new(ArroyoDir + "ArroyoRug.glb", 1.85f, ArroyoSceneryCategory.TribalProp, "Tapete tribal");
        if (pid is 33555380 or 33555381 or 33554640 or 33554641)
            return new(ArroyoDir + "ArroyoBedroll.glb", 1.35f, ArroyoSceneryCategory.TribalProp, "Esteira / cama tribal");

        // Wood plank bridge in Arroyo Garden (argarden.map)
        if (pid == 33554977 && idx == 555)
            return new(ArroyoDir + "ArroyoWoodBridge.glb", 2.85f, ArroyoSceneryCategory.Bridge, "Passarela de tábuas");

        // Clay pots, bowls, vases, bones
        if (pid is 33554814 or 33554795 or 33554796 or 33554804)
            return new(ContainersDir + "MS09AncientPot.glb", 0.55f, ArroyoSceneryCategory.TribalProp, "Vaso / tigela artesanal");
        if (pid == 33554517 && idx == 35)
            return new(ContainersDir + "BonesRibCagePelvis.glb", 0.95f, ArroyoSceneryCategory.TribalProp, "Ossos do deserto");

        // Mutated cornstalks, cabbages, tribal flora
        if (pid is 33554801 or 33554802 or 33554803 or 33555397)
            return new(ArroyoDir + "ArroyoCorn.glb", 1.05f, ArroyoSceneryCategory.Crop, "Milho mutante");
        if (pid is 33554798 or 33554799)
            return new(ArroyoDir + "ArroyoCabbage.glb", 0.95f, ArroyoSceneryCategory.Crop, "Repolho mutante");
        if (pid is 33555375 or 33555376)
            return new(ArroyoDir + "ArroyoPlant.glb", 0.85f, ArroyoSceneryCategory.Plant, "Planta de Arroyo");

        // Desert cacti
        if (pid == 33554496 && idx == 49)
            return new(ArroyoDir + "ArroyoCactusBarrel.glb", 0.85f, ArroyoSceneryCategory.Cactus, "Cacto-barril");
        if (pid == 33554497 && idx == 50)
            return new(ArroyoDir + "ArroyoCactusPear.glb", 0.95f, ArroyoSceneryCategory.Cactus, "Cacto do deserto");

        // Desert scrub & weeds (including weed06.frm PID 33554539 on arbridge.map)
        if (pid is 33554534 or 33554535 or 33554536 or 33554537 or 33554539 or 33554557 or 33554558 or 33554559)
            return new(MojaveDir + "Plants/Shrubs/CreosoteBushSM.glb", 0.88f, ArroyoSceneryCategory.Plant, "Arbusto do deserto");

        // Trees (Arroyo Village, Garden and Bridge; NaturePresentation covers TREE7..9 only on Map 126)
        if (pid == 33554749) // tree2.frm stump
            return new(NatureDir + "BlastedForestBurntTreeStump01.glb", 1.10f, ArroyoSceneryCategory.Tree, "Toco de árvore");
        if (pid is 33555377 or 33555378 or 33555379 or 33554748 or 33554750 or 33554751 or 33554752 or 33554753 or 33554498)
            return new(MojaveDir + "Plants/Trees/JoshuaTreeANV.glb", 2.15f, ArroyoSceneryCategory.Tree, "Árvore seca de Arroyo");

        // Rocks & canyon cliffs (for Map 5 / Map 35 and non-NaturePresentation rock PIDs on Map 4)
        if (pid is 33554506 or 33554507 or 33554511 or 33554512 or 33554524 or 33554525 or 33554862 or 33554863 or 33554864 or 33554866 or 33554867)
            return new(NatureDir + "RiverRock1.glb", 0.85f, ArroyoSceneryCategory.Rock, "Pedra do deserto");
        if (pid is 33554510 or 33554522 or 33554523 or 33554710 or 33554711 or 33554712 or 33554860 or 33554861 or 33554893 or 33554894 or 33554896 or 33555120)
            return new(MojaveDir + "Rocks/RockCanyon01.glb", 1.35f, ArroyoSceneryCategory.Rock, "Formação rochosa");
        if (pid is 33555123 or 33555124 or 33555125 or 33555126 or 33555127 or 33555128 or 33555802 or 33555803)
            return new(MojaveDir + "Rocks/RockCanyon01.glb", 4.60f, ArroyoSceneryCategory.Cliff, "Parede de desfiladeiro");

        return null;
    }

    /// <summary>
    /// Groups multi-hex Arroyo structures (tribal yurts and the Great Bridge suspension span) from the live
    /// <see cref="PreviewLayout"/> objects so each tent or bridge spawns coherent 3D geometry instead of stacked cubes.
    /// </summary>
    public static ArroyoStructureCluster[] BuildStructures(int mapId, IReadOnlyList<PreviewObject> objects)
    {
        if (!IsArroyoExteriorMap(mapId) || objects.Count == 0) return Array.Empty<ArroyoStructureCluster>();
        var result = new List<ArroyoStructureCluster>();

        // 1) Tribal Yurts: cluster contiguous yurt walls (ybk1* + yar1* + yar2*) into one tent per cluster.
        var yurtWalls = objects.Where(o => !o.Hidden && IsYurtWall(o.Source)).ToArray();
        var yurtClusters = ClusterByDistance(yurtWalls, maxDistance: 5.8);
        var accessories = objects.Where(o => !o.Hidden && IsYurtAccessory(o.Source)).ToArray();
        var claimedAccessories = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < yurtClusters.Count; i++)
        {
            List<PreviewObject> group = yurtClusters[i];
            if (group.Count < 4) continue; // ignore stray wall pieces
            double minX = group.Min(o => o.Position.X), maxX = group.Max(o => o.Position.X);
            double minZ = group.Min(o => o.Position.Z), maxZ = group.Max(o => o.Position.Z);
            var center = new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5);
            float spanX = (float)Math.Max(2.5, maxX - minX + 1.1);
            float spanZ = (float)Math.Max(2.5, maxZ - minZ + 1.1);

            // Attach interior yurt poles/ropes/symbols belonging to this tent footprint so their provisional shapes hide cleanly.
            var memberKeys = group.Select(o => o.Source.Key).ToList();
            double radius = Math.Max(spanX, spanZ) * 0.65 + 1.2;
            foreach (PreviewObject acc in accessories)
            {
                if (claimedAccessories.Contains(acc.Source.Key)) continue;
                double d = Hypot(acc.Position.X - center.X, acc.Position.Z - center.Z);
                if (d <= radius)
                {
                    claimedAccessories.Add(acc.Source.Key);
                    memberKeys.Add(acc.Source.Key);
                }
            }

            // Pick yurt visual variant deterministically (Elder/Hakunin/village variety)
            bool hasLargeWall = group.Any(o => (o.Source.Header.Fid & 0xFFF) is >= 1219 and <= 1230);
            string asset = hasLargeWall ? ArroyoDir + "ArroyoYurtLarge.glb"
                : (i % 2 == 0 ? ArroyoDir + "ArroyoYurtMed.glb" : ArroyoDir + "ArroyoYurtSmall.glb");

            result.Add(new ArroyoStructureCluster(
                Id: $"ArroyoYurt_{mapId}_{i + 1}",
                Category: ArroyoSceneryCategory.Yurt,
                AssetPath: asset,
                DisplayLabel: "Tenda tribal de Arroyo",
                Center: center,
                Width: spanX,
                Length: spanZ,
                YawRadians: MathF.PI * 0.25f, // face doorway toward isometric south-east plaza
                RepeatSegments: 1,
                MemberKeys: memberKeys.ToArray()));
        }

        // 1b) Arroyo Village central Vault Dweller carved stone head monument (head1..3.frm)
        if (mapId == VillageMapId)
        {
            var heads = objects.Where(o => !o.Hidden && IsVaultDwellerMonument(o.Source)).ToArray();
            if (heads.Length > 0)
            {
                var center = new GroundPoint(heads.Average(o => o.Position.X), heads.Average(o => o.Position.Z));
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoVaultDwellerMonument",
                    Category: ArroyoSceneryCategory.TribalProp,
                    AssetPath: ArroyoDir + "ArroyoMonumentHead.glb",
                    DisplayLabel: "Monumento do Vault Dweller",
                    Center: center,
                    Width: 2.85f,
                    Length: 2.85f,
                    YawRadians: -0.52f,
                    RepeatSegments: 1,
                    MemberKeys: heads.Select(o => o.Source.Key).ToArray()));
            }
        }

        // 2) Great Suspension Bridge (arbridge.map): span from railing start to end across the chasm + flank cliffs.
        if (mapId == BridgeMapId)
        {
            var rails = objects.Where(o => !o.Hidden && IsBridgeRailing(o.Source)).ToArray();
            var canyons = objects.Where(o => !o.Hidden && IsBridgeCanyon(o.Source)).ToArray();
            if (rails.Length > 0)
            {
                double minX = rails.Min(o => o.Position.X), maxX = rails.Max(o => o.Position.X);
                double minZ = rails.Min(o => o.Position.Z), maxZ = rails.Max(o => o.Position.Z);
                var center = new GroundPoint((minX + maxX) * 0.5, (minZ + maxZ) * 0.5);
                double dx = maxX - minX, dz = maxZ - minZ;
                float length = (float)Math.Max(6.0, Hypot(dx, dz) + 1.5);
                float yaw = MathF.Atan2((float)dx, (float)dz);
                int segments = Math.Clamp((int)MathF.Round(length / 5.5f), 2, 6);

                var members = rails.Concat(canyons).Select(o => o.Source.Key).Distinct().ToArray();
                result.Add(new ArroyoStructureCluster(
                    Id: "ArroyoGreatBridge_Span",
                    Category: ArroyoSceneryCategory.Bridge,
                    AssetPath: ArroyoDir + "ArroyoRopeBridge01.glb",
                    DisplayLabel: "Grande Ponte de Arroyo",
                    Center: center,
                    Width: 4.2f,
                    Length: length,
                    YawRadians: yaw,
                    RepeatSegments: segments,
                    MemberKeys: members));

                // Place rugged solid 360-degree canyon rock walls on the canyon scenery anchors so the gorge reads cleanly in 3D.
                var canyonClusters = ClusterByDistance(canyons, maxDistance: 6.5);
                for (int c = 0; c < canyonClusters.Count; c++)
                {
                    var cg = canyonClusters[c];
                    var cc = new GroundPoint(cg.Average(o => o.Position.X), cg.Average(o => o.Position.Z));
                    result.Add(new ArroyoStructureCluster(
                        Id: $"ArroyoBridgeCliff_{c + 1}",
                        Category: ArroyoSceneryCategory.Cliff,
                        AssetPath: MojaveDir + "Rocks/RockCanyon01.glb",
                        DisplayLabel: "Penhasco da Grande Ponte",
                        Center: cc,
                        Width: 5.5f,
                        Length: 5.5f,
                        YawRadians: (c % 2 == 0 ? 0.3f : MathF.PI + 0.3f),
                        RepeatSegments: 1,
                        MemberKeys: Array.Empty<string>()));
                }
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// Computes an exact orthogonal yaw (along world +Z or world +X) for Fallout 2 wooden fence segments, avoiding
    /// 30-degree hex-row sawtooth artifacts on North/South fences (<c>fen3*</c>, <c>fen7*</c>, <c>fen9*</c>).
    /// Returns a direction angle compatible with <c>Atan2(dx, dz)</c> (0 = along world +Z, pi/2 = along world +X).
    /// </summary>
    public static float ComputeFenceYaw(PreviewObject fence, IReadOnlyList<PreviewObject> allFences)
    {
        int type = ObjectTypeOf(fence.Source);
        int idx = fence.Source.Header.Fid & 0xFFF;
        if (type == 3)
        {
            // Verified against arvillag.map: fen2* (320-321) and fen5* (325-326) run along world Z;
            // fen3* (322-323), fen7* (328-329) and fen9* (331-332) run along world X.
            if (idx is 320 or 321 or 325 or 326) return 0f;
            if (idx is 322 or 323 or 328 or 329 or 331 or 332) return MathF.PI * 0.5f;
        }
        // Wooden pen gate (PID 33554519) sits on the South X-axis corral fence line.
        if (fence.Source.Header.Pid == 33554519) return MathF.PI * 0.5f;

        PreviewObject? closest = null;
        double bestDist = 3.2;
        foreach (PreviewObject other in allFences)
        {
            if (other.Source.Key == fence.Source.Key) continue;
            double d = Hypot(other.Position.X - fence.Position.X, other.Position.Z - fence.Position.Z);
            if (d > 0.1 && d < bestDist) { bestDist = d; closest = other; }
        }
        if (closest != null)
            return MathF.Atan2((float)(closest.Position.X - fence.Position.X), (float)(closest.Position.Z - fence.Position.Z));
        return MathF.PI * 0.5f;
    }

    /// <summary>
    /// Small visual-only Z offset (±0.25 hex) that aligns odd/even hex-staggered North/South fence sprites onto a
    /// seamless straight corral rail without moving any original <c>StaticBody3D</c> collider.
    /// </summary>
    public static float FenceVisualZOffset(MapObject obj)
    {
        if (ObjectTypeOf(obj) == 3)
        {
            int idx = obj.Header.Fid & 0xFFF;
            if (idx is 323 or 329) return 0.25f;                         // fen3001, fen7001 (staggered -0.50 in Z)
            if (idx is 319 or 322 or 324 or 327 or 328 or 330 or 331 or 332) return -0.25f;
        }
        if (obj.Header.Pid == 33554519) return -0.25f;                   // wooden gate on South rail
        return 0f;
    }

    private static List<List<PreviewObject>> ClusterByDistance(PreviewObject[] items, double maxDistance)
    {
        var clusters = new List<List<PreviewObject>>();
        bool[] visited = new bool[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            if (visited[i]) continue;
            var group = new List<PreviewObject>();
            var queue = new Queue<int>();
            visited[i] = true;
            queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                group.Add(items[cur]);
                for (int j = 0; j < items.Length; j++)
                {
                    if (visited[j]) continue;
                    double d = Hypot(items[cur].Position.X - items[j].Position.X, items[cur].Position.Z - items[j].Position.Z);
                    if (d <= maxDistance)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }
            clusters.Add(group);
        }
        return clusters;
    }
}
