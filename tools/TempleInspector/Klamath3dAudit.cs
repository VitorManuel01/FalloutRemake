using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// Exact 3D architectural geometry inspector for Klamath Downtown (<c>maps/kladwtwn.map</c>, Map 9):
/// dumps every wall object's FRM + WallFootprint, every chained KlamathWallRun, KlamathCornerJoint,
/// KlamathRuinRun, KlamathDoorPlacement, and KlamathRoofCluster so wall/roof/corner alignment can be audited to the millimeter.
/// </summary>
public static class Klamath3dAudit
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        MapDocument map = catalog.Load(data, 9);
        PreviewLayout layout = PreviewLayout.Create(map, 0);
        var lstCache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        string ArtName(string list, int index)
        {
            if (!lstCache.TryGetValue(list, out string[]? names))
            {
                names = System.Text.Encoding.Latin1.GetString(data.Read(list).Bytes)
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => s.Length > 0)
                    .ToArray();
                lstCache[list] = names;
            }
            return (uint)index < (uint)names.Length ? names[index] : "";
        }

        var spriteCache = new Dictionary<(string List, int Fid, int Rot), SpriteSilhouette?>();
        WallSegment[] ResolveFootprint(PreviewObject obj)
        {
            string list = obj.Kind == PreviewKind.Wall ? "art/walls/walls.lst" : "art/scenery/scenery.lst";
            string folder = obj.Kind == PreviewKind.Wall ? "art/walls/" : "art/scenery/";
            ObjectHeader h = obj.Source.Header;
            string art = ArtName(list, h.Fid & 0xFFF);
            var key = (list, h.Fid, h.Rotation);
            if (!spriteCache.TryGetValue(key, out SpriteSilhouette? sprite))
            {
                try { sprite = art.Length == 0 ? null : SpriteSilhouette.Decode(data.Read(folder + art), h.Rotation); }
                catch { sprite = null; }
                spriteCache[key] = sprite;
            }
            int band = (obj.Kind == PreviewKind.Wall && KlamathWallBuilder.IsDoorJambArchArt(art)) ? 14 : 0;
            return sprite == null ? Array.Empty<WallSegment>() : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, layout.Origin, baseBand: band);
        }

        MapLayer? layer = map.Prefix.Layers.FirstOrDefault(l => l.Elevation == 0);
        KlamathTerrainPlan terrain = KlamathTerrainBuilder.Build(
            9, layer, layout.Floors, layout.Origin, id => ArtName("art/tiles/tiles.lst", id));

        KlamathWallPlan walls = KlamathWallBuilder.Build(
            layout.Objects,
            o => ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF),
            o => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF),
            ResolveFootprint,
            terrain.RoofClusters,
            layout.Origin);

        var objByKey = layout.Objects.ToDictionary(o => o.Source.Key);
        string ObjSummary(string key)
        {
            if (!objByKey.TryGetValue(key, out var o)) return key;
            string list = o.Kind == PreviewKind.Wall ? "art/walls/walls.lst" : "art/scenery/scenery.lst";
            string art = ArtName(list, o.Source.Header.Fid & 0xFFF);
            return $"{art}@hex{o.Source.Header.Tile}({o.Position.X:F2},{o.Position.Z:F2})";
        }

        // Also dump all explicit corner-like or special wall FRMs on the map
        var specialWalls = layout.Objects
            .Where(o => !o.Hidden && (o.Kind == PreviewKind.Wall || o.Kind == PreviewKind.Door))
            .Select(o =>
            {
                string list = o.Kind == PreviewKind.Wall ? "art/walls/walls.lst" : "art/scenery/scenery.lst";
                string art = ArtName(list, o.Source.Header.Fid & 0xFFF);
                var segs = ResolveFootprint(o);
                return new
                {
                    Kind = o.Kind.ToString(),
                    Art = art,
                    Tile = o.Source.Header.Tile,
                    X = Math.Round(o.Position.X, 2),
                    Z = Math.Round(o.Position.Z, 2),
                    OffsetX = o.Source.Header.X,
                    OffsetY = o.Source.Header.Y,
                    Segs = segs.Select(s => $"{s.Axis}:perp={s.Perp:F2}[{s.From:F2}..{s.To:F2}]").ToArray()
                };
            })
            .ToArray();

        return new
        {
            Origin = new { X = Math.Round(layout.Origin.X, 3), Z = Math.Round(layout.Origin.Z, 3) },
            RoofClusters = terrain.RoofClusters.Select(rc => new
            {
                rc.Id,
                Style = rc.Style.ToString(),
                Tiles = rc.Squares.Length,
                MinX = Math.Round(rc.MinX, 2),
                MaxX = Math.Round(rc.MaxX, 2),
                MinZ = Math.Round(rc.MinZ, 2),
                MaxZ = Math.Round(rc.MaxZ, 2),
                SampleArts = layer == null ? Array.Empty<string>() : rc.Squares
                    .Select(sq => ArtName("art/tiles/tiles.lst", layer.Tiles[sq].RoofId))
                    .GroupBy(a => a).OrderByDescending(g => g.Count()).Take(8)
                    .Select(g => $"{g.Key}({g.Count()})").ToArray()
            }).ToArray(),
            Runs = walls.Runs.Select((r, idx) => new
            {
                Idx = idx,
                Axis = r.Axis.ToString(),
                Perp = Math.Round(r.Perp, 2),
                From = Math.Round(r.From, 2),
                To = Math.Round(r.To, 2),
                Len = Math.Round(r.Length, 2),
                Neg = r.NegFaceStyle.ToString(),
                Pos = r.PosFaceStyle.ToString(),
                r.IsInteriorDivider,
                Openings = r.Openings.Select(o => $"{o.Kind}@{o.CenterAlong:F2}(w={o.Width:F2})").ToArray(),
                Sources = r.SourceKeys.Take(12).Select(ObjSummary).ToArray()
            }).ToArray(),
            Corners = walls.Corners.Select(c => new
            {
                X = Math.Round(c.Center.X, 2),
                Z = Math.Round(c.Center.Z, 2),
                Style = c.Style.ToString(),
                Kind = c.Kind.ToString(),
                YawDeg = Math.Round(c.YawRadians * 180.0 / Math.PI, 1),
                c.IsExteriorArtDecoCorner,
                c.IsShackCorner
            }).ToArray(),
            Ruins = walls.Ruins.Select(r => new
            {
                Axis = r.Axis.ToString(),
                Perp = Math.Round(r.Perp, 2),
                From = Math.Round(r.From, 2),
                To = Math.Round(r.To, 2),
                r.ConnectsAtFrom,
                r.ConnectsAtTo,
                Sources = r.SourceKeys.Select(ObjSummary).ToArray()
            }).ToArray(),
            Doors = walls.Doors.Select(d => new
            {
                d.ArtName,
                d.Tile,
                Axis = d.Axis.ToString(),
                X = Math.Round(d.Center.X, 2),
                Z = Math.Round(d.Center.Z, 2),
                d.IsFenceGate
            }).ToArray(),
            AllWallAndDoorObjects = specialWalls
        };
    }
}
