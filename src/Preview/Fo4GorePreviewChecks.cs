using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _fo4GoreTest;

    /// <summary>
    /// FO4 gore in Klamath Downtown: the slaughterhouse's dead brahmin and pig rats are FO4 remains, the butcher's table,
    /// blood barrels, brahmin gibs and bones are FO4 sets, every set lays FO4 blood decals, and no modelled blood pool
    /// (Kla_Gore_*) is left. With --capture, the slaughterhouse and close views of the table, a barrel and the gibs.
    /// </summary>
    private async Task CheckFo4Gore()
    {
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        if (_campaign?.CurrentMap != PrologueWorldMap.Downtown) throw new InvalidDataException($"FO4 gore: started on map {_campaign?.CurrentMap}, not Klamath Downtown.");
        if (_klamathMissingCount != 0) throw new InvalidDataException($"FO4 gore: {_klamathMissingCount} Klamath assets missing.");
        Decal[] blood = FindChildren("Fo4Blood_*", "Decal", true, false).OfType<Decal>().ToArray();
        if (blood.Length < 6 || blood.Any(d => d.TextureAlbedo == null))
            throw new InvalidDataException($"FO4 gore: {blood.Length} blood decals, {blood.Count(d => d.TextureAlbedo == null)} without their FO4 texture.");
        string[] sets = blood.Select(d => d.Name.ToString().Split('_')[1]).Distinct().OrderBy(n => n).ToArray();
        foreach (string expected in new[] { Fo4GoreCatalog.ButcherTable.Name, Fo4GoreCatalog.BloodBarrel.Name })
            if (!sets.Contains(expected)) throw new InvalidDataException($"FO4 gore: no {expected} in Klamath Downtown (sets: {string.Join(", ", sets)}).");
        if (_fo4GorePieces == 0) throw new InvalidDataException("FO4 gore: no FO4 gore model placed.");
        string[] oldGore = FindChildren("*", "MultiMeshInstance3D", true, false).Select(n => n.Name.ToString()).Where(n => n.Contains("Kla_Gore_", StringComparison.Ordinal)).ToArray();
        if (oldGore.Length > 0) throw new InvalidDataException($"FO4 gore: modelled gore still drawn ({string.Join(", ", oldGore)}).");

        foreach (PreviewObject b in _layout!.Objects.Where(o => o.Kind == PreviewKind.Critter && (o.Source.Header.Pid == BrahminPid || o.Source.Header.Pid == KlamathSceneryCatalog.PigRatPid)))
            GD.Print($"FO4_GORE_CRITTER: pid 0x{b.Source.Header.Pid:X8} tile {b.Source.Header.Tile} corpse {FriendlyIsCorpse(b)} anim {(b.Source.Header.Fid >> 16) & 0xFF} hidden {b.Hidden} "
                + $"visible {(_bodies.TryGetValue(b.Source.Key, out StaticBody3D? bb) ? bb.FindChildren("*", "GeometryInstance3D", true, false).OfType<GeometryInstance3D>().Count(g => g.IsVisibleInTree()) : -1)}");
        if (_capture != null)
        {
            Vector3 TilePos(int hex) => Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, 0f);
            _hud.Filters["roof"] = false;
            ApplyFilters();
            async Task Shot(int walkerHex, Vector3 focus, float size, string name)
            {
                _walkerNode.Position = TilePos(walkerHex);
                _occlusionDirty = true;
                UpdateWallOcclusion();
                _camera.Size = size;
                _focus = focus;
                UpdateCamera();
                await Frames(8);
                await Capture(Path.ChangeExtension(_capture, name));
            }
            await Shot(15100, new Vector3(-19.5f, 0f, -48.8f), 10.5f, "fo4-gore-slaughterhouse.png");
            _hud.Filters["wall"] = false;
            ApplyFilters();
            await Shot(15100, new Vector3(-19.5f, 0f, -48.8f), 11.0f, "fo4-gore-slaughterhouse-nowalls.png");
            await Shot(14703, new Vector3(TilePos(14703).X, 0f, TilePos(14703).Z), 3.8f, "fo4-gore-skeleton-nowalls.png");
            await Shot(15696, new Vector3(TilePos(15696).X, 0f, TilePos(15696).Z), 4.4f, "fo4-gore-brahmin-standard-nowalls.png");
            await Shot(15300, new Vector3(TilePos(15300).X, 0f, TilePos(15300).Z), 5.6f, "fo4-gore-leftroom-nowalls.png");
            _hud.Filters["wall"] = true;
            ApplyFilters();
            foreach ((int hex, string name, float size, int walkHex) in new[]
            {
                (14289, "fo4-gore-table.png", 4.2f, 14293),
                (14287, "fo4-gore-barrel.png", 4.2f, 14291),
                (15298, "fo4-gore-gibs.png", 4.4f, 15098),
                (14695, "fo4-gore-deadbrahmin1.png", 4.4f, 14699),
                (14703, "fo4-gore-skeleton.png", 3.8f, 14702),
                (14892, "fo4-gore-brahmin-rhead-missing.png", 4.4f, 14692),
                (15300, "fo4-gore-brahmin-lhead-cut.png", 4.8f, 15100),
                (15099, "fo4-gore-brahmin-torn-head-far.png", 5.0f, 14899),
                (15696, "fo4-gore-brahmin-standard.png", 4.4f, 15496),
            })
            {
                Vector3 at = TilePos(hex);
                await Shot(walkHex, new Vector3(at.X, 0f, at.Z), size, name);
            }
            int shot = 0;
            foreach (PreviewObject corpse in _layout!.Objects.Where(FriendlyIsCorpse).Take(6))
                await Shot(corpse.Source.Header.Tile + 3, new Vector3(Point(corpse.Position, 0f).X, 0f, Point(corpse.Position, 0f).Z), 2.6f, $"fo4-gore-corpse{shot++}.png");
            if (_layout.Objects.FirstOrDefault(o => FriendlyIsCorpse(o) && o.Source.Header.Pid == BrahminPid && ((o.Source.Header.Fid >> 16) & 0xFF) != 59) is { } carcass)
                await Shot(carcass.Source.Header.Tile, new Vector3(Point(carcass.Position, 0f).X, 0f, Point(carcass.Position, 0f).Z), 1.7f, "fo4-gore-carcass-close.png");
            _hud.Filters["roof"] = true;
            ApplyFilters();
        }
        GD.Print($"FO4_GORE_OK: {_fo4GorePieces} FO4 gore models and {blood.Length} FO4 blood decals in Klamath Downtown ({string.Join(", ", sets)}); no modelled gore left.");
    }
}
