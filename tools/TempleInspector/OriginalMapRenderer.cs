using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// Renders pixel-accurate 2D isometric reference PNGs of ANY original Fallout 2 MAP directly from
/// <c>master.dat</c> / <c>critter.dat</c> / <c>patch000.dat</c> (plus optional geometry inspection:
/// Scroll Blockers, walkable/blocked hexes, wall/tent clusters and exact doorway gaps).
/// Never modifies original game data.
/// </summary>
internal static class OriginalMapRenderer
{
    public const int ScrollBlockerPid = 0x0500000C; // 83886092

    private sealed record DecodedFrm(int Width, int Height, int ShiftX, int ShiftY, byte[] Rgba);

    public static int Run(string dataDir, string[] extraArgs)
    {
        string mapArg = "maps/arvillag.map";
        string? outPath = null;
        int elevation = 0;
        int? centerHex = null;
        int viewW = 0, viewH = 0;
        int downsample = 1;
        bool drawRoofs = true, overlayScroll = false, overlayBlockers = false, overlayExits = false, inspect = false;
        DataProfile profile = DataProfile.AutoDetect;

        for (int i = 0; i < extraArgs.Length; i++)
        {
            string a = extraArgs[i];
            if (a == "--map" && i + 1 < extraArgs.Length) mapArg = extraArgs[++i];
            else if (a == "--out" && i + 1 < extraArgs.Length) outPath = extraArgs[++i];
            else if (a == "--elevation" && i + 1 < extraArgs.Length) elevation = int.Parse(extraArgs[++i]);
            else if (a == "--center-hex" && i + 1 < extraArgs.Length) centerHex = int.Parse(extraArgs[++i]);
            else if (a == "--viewport" && i + 1 < extraArgs.Length)
            {
                string[] parts = extraArgs[++i].ToLowerInvariant().Split('x');
                if (parts.Length != 2) throw new ArgumentException("Expected --viewport WxH (e.g. 1366x697).");
                viewW = int.Parse(parts[0]);
                viewH = int.Parse(parts[1]);
            }
            else if (a == "--downsample" && i + 1 < extraArgs.Length) downsample = Math.Max(1, int.Parse(extraArgs[++i]));
            else if (a == "--no-roofs") drawRoofs = false;
            else if (a == "--overlay-scroll") overlayScroll = true;
            else if (a == "--overlay-blockers") overlayBlockers = true;
            else if (a == "--overlay-exits") overlayExits = true;
            else if (a == "--inspect") inspect = true;
            else if (a == "--profile" && i + 1 < extraArgs.Length) profile = Enum.Parse<DataProfile>(extraArgs[++i], true);
            else if (!a.StartsWith("--") && mapArg == "maps/arvillag.map") mapArg = a;
            else throw new ArgumentException($"Unknown/incomplete --render-map argument: {a}");
        }

        string mapPath = mapArg.Contains('/') || mapArg.Contains('\\')
            ? DatArchive.NormalizePath(mapArg)
            : $"maps/{mapArg.TrimEnd().ToLowerInvariant()}{(mapArg.EndsWith(".map", StringComparison.OrdinalIgnoreCase) ? "" : ".map")}";

        var data = new GameData(dataDir, profile);
        MapDocument map = MapDocument.Read(data.Read(mapPath), data.Read);
        var resources = new ResourceCatalog(data.Read);
        byte[] palette = resources.Read("color.pal").Bytes;
        MapLayer? layer = map.Prefix.Layers.FirstOrDefault(l => l.Elevation == elevation);
        if (layer == null) throw new InvalidDataException($"Map {mapPath} has no elevation {elevation}.");
        MapObject[] objects = map.ObjectLayers.Single(l => l.Elevation == elevation).Objects.Where(o => o.Header.Tile >= 0).ToArray();
        var nav = new HexNavigation(objects, elevation);

        if (inspect)
            PrintInspection(map, mapPath, elevation, objects, nav, resources);

        if (string.IsNullOrWhiteSpace(outPath))
            return 0;

        // Compute screen-space bounding box.
        double minSX, maxSX, minSY, maxSY;
        if (centerHex.HasValue && viewW > 0 && viewH > 0)
        {
            var (cx, cy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(centerHex.Value));
            minSX = cx - viewW * 0.5;
            maxSX = cx + viewW * 0.5;
            minSY = cy - viewH * 0.5;
            maxSY = cy + viewH * 0.5;
        }
        else
        {
            var scrollHexes = objects.Where(o => o.Header.Pid == ScrollBlockerPid).Select(o => o.Header.Tile).ToArray();
            var anchorPoints = new List<(double X, double Y)>();
            if (scrollHexes.Length >= 4)
            {
                foreach (int t in scrollHexes)
                    anchorPoints.Add(FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(t)));
            }
            else
            {
                for (int sq = 0; sq < layer.Tiles.Length; sq++)
                {
                    int fid = layer.Tiles[sq].FloorId;
                    if (fid <= 1) continue;
                    string name = SafeList(resources, "art/tiles/tiles.lst", fid);
                    if (name.StartsWith("grid", StringComparison.OrdinalIgnoreCase)) continue;
                    anchorPoints.Add(FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(sq)));
                }
            }
            if (anchorPoints.Count == 0)
            {
                var (cx, cy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(map.Prefix.Header.EnteringTile));
                anchorPoints.Add((cx - 400, cy - 300));
                anchorPoints.Add((cx + 400, cy + 300));
            }
            double padX = scrollHexes.Length >= 4 ? 220 : 120;
            double padY = scrollHexes.Length >= 4 ? 180 : 120;
            minSX = anchorPoints.Min(p => p.X) - padX;
            maxSX = anchorPoints.Max(p => p.X) + padX;
            minSY = anchorPoints.Min(p => p.Y) - padY;
            maxSY = anchorPoints.Max(p => p.Y) + padY;
            if (centerHex.HasValue)
            {
                var (cx, cy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(centerHex.Value));
                double w = viewW > 0 ? viewW : 1366;
                double h = viewH > 0 ? viewH : 768;
                minSX = cx - w * 0.5; maxSX = cx + w * 0.5;
                minSY = cy - h * 0.5; maxSY = cy + h * 0.5;
            }
        }

        int fullW = Math.Clamp((int)Math.Ceiling(maxSX - minSX), 64, 10000);
        int fullH = Math.Clamp((int)Math.Ceiling(maxSY - minSY), 64, 10000);
        int originX = (int)Math.Floor(minSX);
        int originY = (int)Math.Floor(minSY);

        byte[] fb = new byte[fullW * fullH * 4];
        // Fill opaque black background (matches original Fallout 2 void).
        for (int i = 3; i < fb.Length; i += 4) fb[i] = 255;

        var tileCache = new Dictionary<int, DecodedFrm?>();
        var objCache = new Dictionary<(int Fid, int Rot), DecodedFrm?>();

        DecodedFrm? GetTile(int tileId)
        {
            if (tileId <= 1) return null;
            if (tileCache.TryGetValue(tileId, out DecodedFrm? cached)) return cached;
            string name = SafeList(resources, "art/tiles/tiles.lst", tileId);
            if (string.IsNullOrEmpty(name) || name.StartsWith("grid", StringComparison.OrdinalIgnoreCase))
            {
                tileCache[tileId] = null;
                return null;
            }
            DecodedFrm? frm = TryDecodeFrm(resources, "art/tiles/" + name, 0, palette);
            tileCache[tileId] = frm;
            return frm;
        }

        DecodedFrm? GetObjectFrm(MapObject obj)
        {
            ObjectHeader h = obj.Header;
            int fidType = (h.Fid >> 24) & 0xF;
            int idx = h.Fid & 0xFFF;
            if (fidType == 5) return null; // Misc technical markers (scroll blockers, exits, light sources)
            if (objCache.TryGetValue((h.Fid, h.Rotation), out DecodedFrm? cached)) return cached;

            DecodedFrm? decoded = null;
            if (fidType == 1)
            {
                // Critter FRM: art/critters/<base><weapon><anim>.frm or .fr0..fr5
                string entry = SafeListRaw(resources, "art/critters/critters.lst", idx);
                string baseName = entry.Split(',')[0].Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(baseName))
                {
                    string stem = $"art/critters/{baseName}aa";
                    decoded = TryDecodeFrm(resources, $"{stem}.frm", h.Rotation, palette)
                           ?? TryDecodeFrm(resources, $"{stem}.fr{h.Rotation}", 0, palette)
                           ?? TryDecodeFrm(resources, $"{stem}.fr0", 0, palette);
                }
            }
            else
            {
                (string list, string dir) = fidType switch
                {
                    0 => ("art/items/items.lst", "art/items/"),
                    2 => ("art/scenery/scenery.lst", "art/scenery/"),
                    3 => ("art/walls/walls.lst", "art/walls/"),
                    _ => ("", "")
                };
                if (list.Length > 0)
                {
                    string name = SafeList(resources, list, idx);
                    if (!string.IsNullOrEmpty(name) && !name.StartsWith("block", StringComparison.OrdinalIgnoreCase)
                        && !name.StartsWith("grid", StringComparison.OrdinalIgnoreCase))
                        decoded = TryDecodeFrm(resources, dir + name, h.Rotation, palette);
                }
            }
            objCache[(h.Fid, h.Rotation)] = decoded;
            return decoded;
        }

        // 1) Draw floor tiles (order: row 0..99, col 0..99 => square = row*100 + (99-col)).
        for (int row = 0; row < 100; row++)
        {
            for (int col = 99; col >= 0; col--)
            {
                int sq = row * 100 + col;
                int floorId = layer.Tiles[sq].FloorId;
                DecodedFrm? frm = GetTile(floorId);
                if (frm == null) continue;
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(sq));
                int px = (int)Math.Round(sx) - 40 - originX;
                int py = (int)Math.Round(sy) - 18 - originY;
                Blit(fb, fullW, fullH, frm, px, py);
            }
        }

        // 2) Draw objects (flat first, then depth-sorted back-to-front by screen Y).
        const int FlatFlag = 0x8;
        const int HiddenFlag = 0x1;
        var visibleObjects = objects
            .Where(o => (o.Header.Flags & HiddenFlag) == 0)
            .Select(o =>
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(o.Header.Tile));
                bool flat = (o.Header.Flags & FlatFlag) != 0;
                int fidType = (o.Header.Fid >> 24) & 0xF;
                int tie = fidType == 3 ? 0 : fidType == 2 ? 1 : fidType == 0 ? 2 : 3;
                return (Obj: o, SX: sx, SY: sy, Flat: flat, Tie: tie);
            })
            .OrderBy(e => e.Flat ? 0 : 1)
            .ThenBy(e => Math.Round(e.SY))
            .ThenBy(e => e.SX)
            .ThenBy(e => e.Tie)
            .ToArray();

        foreach (var e in visibleObjects)
        {
            DecodedFrm? frm = GetObjectFrm(e.Obj);
            if (frm == null) continue;
            int left = (int)Math.Round(e.SX) + e.Obj.Header.X + frm.ShiftX - frm.Width / 2 - originX;
            int top = (int)Math.Round(e.SY) + e.Obj.Header.Y + frm.ShiftY - frm.Height + 1 - originY;
            Blit(fb, fullW, fullH, frm, left, top);
        }

        // 3) Draw roofs (96 pixels above floor tiles, matching CE tile_draw_roof).
        if (drawRoofs)
        {
            for (int row = 0; row < 100; row++)
            {
                for (int col = 99; col >= 0; col--)
                {
                    int sq = row * 100 + col;
                    int roofId = layer.Tiles[sq].RoofId;
                    DecodedFrm? frm = GetTile(roofId);
                    if (frm == null) continue;
                    var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.SquareCenter(sq));
                    int px = (int)Math.Round(sx) - 40 - originX;
                    int py = (int)Math.Round(sy) - 18 - 96 - originY;
                    Blit(fb, fullW, fullH, frm, px, py);
                }
            }
        }

        // 4) Optional diagnostic overlays.
        if (overlayBlockers)
        {
            for (int hex = 0; hex < 40000; hex++)
            {
                if (nav.Walkable(hex)) continue;
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(hex));
                int cx = (int)Math.Round(sx) - originX;
                int cy = (int)Math.Round(sy) - originY;
                if (cx < -16 || cx >= fullW + 16 || cy < -16 || cy >= fullH + 16) continue;
                DrawDiamond(fb, fullW, fullH, cx, cy, 12, 6, 235, 55, 45, 130);
            }
        }
        if (overlayExits)
        {
            foreach (MapObject o in objects.Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017))
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(o.Header.Tile));
                DrawFilledRect(fb, fullW, fullH, (int)Math.Round(sx) - originX - 4, (int)Math.Round(sy) - originY - 4, 9, 9, 255, 225, 40, 210);
            }
        }
        if (overlayScroll)
        {
            foreach (MapObject o in objects.Where(o => o.Header.Pid == ScrollBlockerPid))
            {
                var (sx, sy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(o.Header.Tile));
                DrawFilledRect(fb, fullW, fullH, (int)Math.Round(sx) - originX - 4, (int)Math.Round(sy) - originY - 4, 9, 9, 40, 240, 255, 230);
            }
        }

        // Mark map entering hex with a bright magenta cross for orientation reference.
        if (overlayScroll || overlayBlockers)
        {
            var (esx, esy) = FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(map.Prefix.Header.EnteringTile));
            DrawFilledRect(fb, fullW, fullH, (int)Math.Round(esx) - originX - 6, (int)Math.Round(esy) - originY - 2, 13, 5, 255, 60, 240, 255);
            DrawFilledRect(fb, fullW, fullH, (int)Math.Round(esx) - originX - 2, (int)Math.Round(esy) - originY - 6, 5, 13, 255, 60, 240, 255);
        }

        int outW = fullW, outH = fullH;
        byte[] outRgba = fb;
        if (downsample > 1)
        {
            outW = Math.Max(1, fullW / downsample);
            outH = Math.Max(1, fullH / downsample);
            outRgba = DownsampleRgba(fb, fullW, fullH, outW, outH, downsample);
        }

        string fullOut = Path.GetFullPath(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOut)!);
        WritePng(fullOut, outW, outH, outRgba);
        Console.WriteLine($"ORIGINAL_MAP_RENDER_OK: {mapPath} (elev {elevation}) -> {fullOut} ({outW}x{outH}, screen=[{originX}..{originX + fullW}, {originY}..{originY + fullH}])");
        return 0;
    }

    private static void PrintInspection(MapDocument map, string mapPath, int elevation, MapObject[] objects, HexNavigation nav, ResourceCatalog resources)
    {
        GroundPoint origin = FalloutGrid.HexCenter(map.Prefix.Header.EnteringTile);
        var scrolls = objects.Where(o => o.Header.Pid == ScrollBlockerPid).ToArray();
        var scrollPts = scrolls.Select(o => (Tile: o.Header.Tile, Pos: FalloutGrid.HexCenter(o.Header.Tile) - origin,
            Scr: FalloutGrid.OriginalScreen(FalloutGrid.HexCenter(o.Header.Tile)))).ToArray();

        // Cluster Arroyo yurt walls (if any) and analyze exact blocked wall hexes + open doorway gaps.
        var yurtWalls = objects.Where(o => ArroyoSceneryCatalog.IsYurtWall(o)).ToArray();
        var tentReports = new List<object>();
        if (yurtWalls.Length > 0)
        {
            var previewWalls = yurtWalls.Select(o => new PreviewObject(o, PreviewKind.Wall, FalloutGrid.HexCenter(o.Header.Tile) - origin, (o.Header.Flags & 1) != 0)).ToArray();
            var clusters = ClusterByDist(previewWalls, 5.8);
            for (int i = 0; i < clusters.Count; i++)
            {
                var g = clusters[i];
                if (g.Count < 4) continue;
                double minX = g.Min(o => o.Position.X), maxX = g.Max(o => o.Position.X);
                double minZ = g.Min(o => o.Position.Z), maxZ = g.Max(o => o.Position.Z);
                double cx = (minX + maxX) * 0.5, cz = (minZ + maxZ) * 0.5;
                int noBlockCount = g.Count(o => (o.Source.Header.Flags & HexNavigation.NoBlock) != 0);
                int blockedWallCount = g.Count(o => !nav.Walkable(o.Source.Header.Tile));
                // Check all hexes inside and along the bounding box (+1 hex margin).
                var blockedInBox = new List<object>();
                var walkableBorderGaps = new List<object>();
                var wallNames = g.Select(o => SafeList(resources, "art/walls/walls.lst", o.Source.Header.Fid & 0xFFF)).Distinct().OrderBy(s => s).ToArray();
                for (int h = 0; h < 40000; h++)
                {
                    GroundPoint p = FalloutGrid.HexCenter(h) - origin;
                    if (p.X < minX - 1.2 || p.X > maxX + 1.2 || p.Z < minZ - 1.2 || p.Z > maxZ + 1.2) continue;
                    bool blk = !nav.Walkable(h);
                    if (blk)
                    {
                        blockedInBox.Add(new { Hex = h, X = Math.Round(p.X, 2), Z = Math.Round(p.Z, 2), Types = nav.BlockersAt(h).Select(b => b.FidType).Distinct().ToArray() });
                    }
                    else
                    {
                        // Check if this walkable hex sits right on the tent's perimeter edge (doorway candidate!)
                        bool nearEdge = Math.Abs(p.X - minX) < 0.9 || Math.Abs(p.X - maxX) < 0.9 || Math.Abs(p.Z - minZ) < 0.9 || Math.Abs(p.Z - maxZ) < 0.9;
                        if (nearEdge)
                        {
                            // Count blocked neighbors
                            int blkNeighbors = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(h, d)).Count(n => n.HasValue && !nav.Walkable(n.Value));
                            if (blkNeighbors >= 2)
                                walkableBorderGaps.Add(new { Hex = h, X = Math.Round(p.X, 2), Z = Math.Round(p.Z, 2), DX = Math.Round(p.X - cx, 2), DZ = Math.Round(p.Z - cz, 2), BlkNeighbors = blkNeighbors });
                        }
                    }
                }
                tentReports.Add(new
                {
                    Index = i + 1,
                    WallObjectCount = g.Count,
                    WallsWithNoBlockFlag = noBlockCount,
                    WallHexesActuallyBlocked = blockedWallCount,
                    BlockedHexCountInBox = blockedInBox.Count,
                    Center = new { X = Math.Round(cx, 2), Z = Math.Round(cz, 2) },
                    Bounds = new { MinX = Math.Round(minX, 2), MaxX = Math.Round(maxX, 2), MinZ = Math.Round(minZ, 2), MaxZ = Math.Round(maxZ, 2), SpanX = Math.Round(maxX - minX, 2), SpanZ = Math.Round(maxZ - minZ, 2) },
                    WallArt = wallNames,
                    DoorwayGapCandidates = walkableBorderGaps
                });
            }
        }

        // Mountain / cave / waterfall / cart / shovel landmarks
        var landmarks = objects.Where(o =>
        {
            int t = (o.Header.Pid >> 24) & 0xFF;
            if (t == 0 && o.Header.Pid == 289) return true; // Shovel
            if (t != 2) return false;
            string art = SafeList(resources, "art/scenery/scenery.lst", o.Header.Fid & 0xFFF).ToLowerInvariant();
            return art.StartsWith("mount") || art.StartsWith("cav") || art.StartsWith("cart") || art.StartsWith("well") || art.StartsWith("head") || art.StartsWith("torch") || art.StartsWith("cac");
        }).Select(o =>
        {
            GroundPoint p = FalloutGrid.HexCenter(o.Header.Tile) - origin;
            string list = ((o.Header.Fid >> 24) & 0xF) switch { 0 => "art/items/items.lst", 2 => "art/scenery/scenery.lst", 3 => "art/walls/walls.lst", _ => "" };
            string art = list.Length > 0 ? SafeList(resources, list, o.Header.Fid & 0xFFF) : "";
            return new { o.Header.Id, o.Header.Pid, o.Header.Tile, Art = art, X = Math.Round(p.X, 2), Z = Math.Round(p.Z, 2), Flags = $"0x{o.Header.Flags:X}", Walkable = nav.Walkable(o.Header.Tile) };
        }).ToArray();

        var summary = new
        {
            Map = mapPath,
            Elevation = elevation,
            EnteringTile = map.Prefix.Header.EnteringTile,
            Origin = new { X = Math.Round(origin.X, 2), Z = Math.Round(origin.Z, 2) },
            ScrollBlockerCount = scrolls.Length,
            ScrollWorldBounds = scrollPts.Length == 0 ? null : new
            {
                MinX = Math.Round(scrollPts.Min(p => p.Pos.X), 2),
                MaxX = Math.Round(scrollPts.Max(p => p.Pos.X), 2),
                MinZ = Math.Round(scrollPts.Min(p => p.Pos.Z), 2),
                MaxZ = Math.Round(scrollPts.Max(p => p.Pos.Z), 2),
                ScrMinX = Math.Round(scrollPts.Min(p => p.Scr.X), 1),
                ScrMaxX = Math.Round(scrollPts.Max(p => p.Scr.X), 1),
                ScrMinY = Math.Round(scrollPts.Min(p => p.Scr.Y), 1),
                ScrMaxY = Math.Round(scrollPts.Max(p => p.Scr.Y), 1),
            },
            Tents = tentReports,
            Landmarks = landmarks
        };
        Console.WriteLine(JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static List<List<PreviewObject>> ClusterByDist(PreviewObject[] items, double maxDistance)
    {
        var clusters = new List<List<PreviewObject>>();
        bool[] visited = new bool[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            if (visited[i]) continue;
            var group = new List<PreviewObject>();
            var q = new Queue<int>();
            visited[i] = true; q.Enqueue(i);
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                group.Add(items[cur]);
                for (int j = 0; j < items.Length; j++)
                {
                    if (visited[j]) continue;
                    double dx = items[cur].Position.X - items[j].Position.X;
                    double dz = items[cur].Position.Z - items[j].Position.Z;
                    if (Math.Sqrt(dx * dx + dz * dz) <= maxDistance) { visited[j] = true; q.Enqueue(j); }
                }
            }
            clusters.Add(group);
        }
        return clusters;
    }

    private static string SafeList(ResourceCatalog resources, string list, int idx)
    {
        try { return resources.ListEntry(list, idx, ".frm"); }
        catch { return ""; }
    }

    private static string SafeListRaw(ResourceCatalog resources, string list, int idx)
    {
        try
        {
            string text = Encoding.Latin1.GetString(resources.Read(list).Bytes);
            string[] lines = text.Split('\n');
            return idx >= 0 && idx < lines.Length ? lines[idx].Trim() : "";
        }
        catch { return ""; }
    }

    private static DecodedFrm? TryDecodeFrm(ResourceCatalog resources, string path, int rotation, byte[] palette)
    {
        byte[] b;
        try { b = resources.Read(path).Bytes; }
        catch { return null; }
        const int HeaderBytes = 62, FrameHeader = 12;
        if (b.Length < HeaderBytes + FrameHeader) return null;
        int Word(int o) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(o, 4));
        short Half(int o) => BinaryPrimitives.ReadInt16BigEndian(b.AsSpan(o, 2));
        int rot = rotation is >= 0 and <= 5 ? rotation : 0;
        if (rot > 0 && Word(34 + rot * 4) == 0) rot = 0;
        int frame = HeaderBytes + Word(34 + rot * 4);
        if (frame < HeaderBytes || frame + FrameHeader > b.Length) return null;
        int w = Half(frame), h = Half(frame + 2);
        if (w <= 0 || h <= 0 || frame + FrameHeader + w * h > b.Length) return null;
        int shiftX = Half(10 + rot * 2) + Half(frame + 8);
        int shiftY = Half(22 + rot * 2) + Half(frame + 10);
        byte[] rgba = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            byte idx = b[frame + FrameHeader + i];
            if (idx == 0) continue;
            int p = idx * 3;
            int t = i * 4;
            if (palette[p] <= 63 && palette[p + 1] <= 63 && palette[p + 2] <= 63)
            {
                rgba[t] = (byte)(palette[p] << 2);
                rgba[t + 1] = (byte)(palette[p + 1] << 2);
                rgba[t + 2] = (byte)(palette[p + 2] << 2);
            }
            rgba[t + 3] = 255;
        }
        return new DecodedFrm(w, h, shiftX, shiftY, rgba);
    }

    private static void Blit(byte[] dst, int dstW, int dstH, DecodedFrm src, int dx, int dy)
    {
        int x0 = Math.Max(0, -dx), y0 = Math.Max(0, -dy);
        int x1 = Math.Min(src.Width, dstW - dx), y1 = Math.Min(src.Height, dstH - dy);
        for (int y = y0; y < y1; y++)
        {
            int sRow = y * src.Width * 4;
            int dRow = (dy + y) * dstW * 4;
            for (int x = x0; x < x1; x++)
            {
                int si = sRow + x * 4;
                if (src.Rgba[si + 3] == 0) continue;
                int di = dRow + (dx + x) * 4;
                dst[di] = src.Rgba[si];
                dst[di + 1] = src.Rgba[si + 1];
                dst[di + 2] = src.Rgba[si + 2];
                dst[di + 3] = 255;
            }
        }
    }

    private static void BlendPixel(byte[] dst, int dstW, int dstH, int x, int y, byte r, byte g, byte b, byte a)
    {
        if (x < 0 || x >= dstW || y < 0 || y >= dstH) return;
        int di = (y * dstW + x) * 4;
        int inv = 255 - a;
        dst[di] = (byte)((r * a + dst[di] * inv) / 255);
        dst[di + 1] = (byte)((g * a + dst[di + 1] * inv) / 255);
        dst[di + 2] = (byte)((b * a + dst[di + 2] * inv) / 255);
        dst[di + 3] = 255;
    }

    private static void DrawFilledRect(byte[] dst, int dstW, int dstH, int rx, int ry, int rw, int rh, byte r, byte g, byte b, byte a)
    {
        for (int y = ry; y < ry + rh; y++)
            for (int x = rx; x < rx + rw; x++)
                BlendPixel(dst, dstW, dstH, x, y, r, g, b, a);
    }

    private static void DrawDiamond(byte[] dst, int dstW, int dstH, int cx, int cy, int rx, int ry, byte r, byte g, byte b, byte a)
    {
        for (int dy = -ry; dy <= ry; dy++)
        {
            int span = (int)Math.Round(rx * (1.0 - Math.Abs(dy) / (double)ry));
            for (int dx = -span; dx <= span; dx++)
                BlendPixel(dst, dstW, dstH, cx + dx, cy + dy, r, g, b, a);
        }
    }

    private static byte[] DownsampleRgba(byte[] src, int sw, int sh, int dw, int dh, int factor)
    {
        byte[] dst = new byte[dw * dh * 4];
        int area = factor * factor;
        for (int y = 0; y < dh; y++)
        {
            for (int x = 0; x < dw; x++)
            {
                int r = 0, g = 0, b = 0;
                for (int fy = 0; fy < factor; fy++)
                {
                    int sy = Math.Min(sh - 1, y * factor + fy);
                    for (int fx = 0; fx < factor; fx++)
                    {
                        int sx = Math.Min(sw - 1, x * factor + fx);
                        int si = (sy * sw + sx) * 4;
                        r += src[si]; g += src[si + 1]; b += src[si + 2];
                    }
                }
                int di = (y * dw + x) * 4;
                dst[di] = (byte)(r / area);
                dst[di + 1] = (byte)(g / area);
                dst[di + 2] = (byte)(b / area);
                dst[di + 3] = 255;
            }
        }
        return dst;
    }

    private static void WritePng(string path, int width, int height, byte[] rgba)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 2; // RGB (24-bit, smaller & faster than RGBA since opaque)
        WriteChunk(fs, "IHDR", ihdr);

        byte[] raw = new byte[height * (1 + width * 3)];
        for (int y = 0; y < height; y++)
        {
            int dstRow = y * (1 + width * 3);
            raw[dstRow] = 0; // filter None
            int srcRow = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                raw[dstRow + 1 + x * 3] = rgba[srcRow + x * 4];
                raw[dstRow + 1 + x * 3 + 1] = rgba[srcRow + x * 4 + 1];
                raw[dstRow + 1 + x * 3 + 2] = rgba[srcRow + x * 4 + 2];
            }
        }
        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var zs = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                zs.Write(raw, 0, raw.Length);
            compressed = ms.ToArray();
        }
        WriteChunk(fs, "IDAT", compressed);
        WriteChunk(fs, "IEND", Array.Empty<byte>());
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        byte[] len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(len);
        s.Write(typeBytes);
        if (data.Length > 0) s.Write(data);
        uint crc = Crc32(typeBytes, data);
        byte[] crcBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        s.Write(crcBytes);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();
    private static uint[] BuildCrcTable()
    {
        uint[] t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
    private static uint Crc32(byte[] a, byte[] b)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte x in a) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        foreach (byte x in b) c = CrcTable[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
