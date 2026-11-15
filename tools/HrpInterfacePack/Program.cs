using System.Security.Cryptography;
using System.Text.Json;
using FalloutRemake.Import;

namespace FalloutRemake.HrpInterfacePack;

internal static class Program
{
    internal const string ArchiveHash = "3d5b06e34876c85ab658f0a9f45add39091420f2db670794154ce8a2f51cb87d";
    internal const string InstallerHash = "5b3157ffde32a1c5ed2716eec1f2f903a70b04737954c8a4c58252c19db8a242";
    private static readonly string[] Absent = { "inventory", "pip-boy", "character-sheet", "local-map", "world-map", "skilldex", "cursors", "general-item-icons", "fonts", "palettes" };
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--self-test") { PackSelfTests.Run(); return 0; }
            var options = Options(args);
            string pack = options.GetValueOrDefault("--source-pack", "hrp");
            if (pack == "vanilla") return ClassicPack.Export(options);
            if (pack != "hrp") throw new ArgumentException("Unknown source pack. Use explicit hrp or vanilla.");
            string archivePath = Path.GetFullPath(options["--archive"]), installerPath = Path.GetFullPath(options["--installer"]),
                paletteArchivePath = Path.GetFullPath(options["--palette-archive"]), output = Path.GetFullPath(options["--output"]);
            string paletteResource = DatArchive.NormalizePath(options.GetValueOrDefault("--palette-resource", "color.pal"));
            if (paletteResource != "color.pal") throw new ArgumentException("Only color.pal may be read from the external palette archive; sprite fallback is prohibited.");
            foreach (string input in new[] { archivePath, installerPath, paletteArchivePath })
                if (Within(output, Path.GetDirectoryName(input)!)) throw new ArgumentException("Output must be outside every original installation/input directory.");
            string archiveHash = HashFile(archivePath), installerHash = HashFile(installerPath);
            RequireHash(archiveHash, ArchiveHash, "HRP archive"); RequireHash(installerHash, InstallerHash, "HRP 4.1.8 installer");
            var archive = new DatArchive(archivePath);
            // Deliberately bypass GameData and all priority/fallback logic. The only vanilla read is this decoding dependency.
            var paletteArchive = new DatArchive(paletteArchivePath);
            byte[] palette = paletteArchive.Read(paletteResource);
            if (palette.Length < 768 + 32768) throw new InvalidDataException("Palette dependency is truncated.");
            var assets = new List<object>();
            Directory.CreateDirectory(output);
            foreach (DatEntry entry in archive.Entries.Values.Where(e => e.Path.EndsWith(".frm", StringComparison.Ordinal)).OrderBy(e => e.Path, StringComparer.Ordinal))
                assets.Add(ExportAsset(archive, entry, output, "res://ui/hrp/", "Fallout2HighResolutionPatch", "hrp", archiveHash, palette));
            var manifest = new
            {
                SchemaVersion = 1, Package = "Fallout 2 High Resolution Patch", PackageVersion = "4.1.8",
                Source = new { Archive = archivePath, ArchiveSha256 = archiveHash, Installer = installerPath, InstallerSha256 = installerHash,
                    Provenance = "Archive byte-for-byte equals f2_res.dat streamed from this installer during inventory; both enforced hashes identify that verified pair.",
                    ArchiveEntryCount = archive.Entries.Count },
                PaletteDependency = new { Archive = paletteArchivePath, ArchiveSha256 = HashFile(paletteArchivePath), Resource = paletteResource,
                    ResourceSha256 = Hash(palette), Size = palette.Length, Role = "External canonical decoding palette only; not an HRP-provided sprite or a sprite fallback.",
                    Decode = "Existing IndexedPalette.Decode: mapped RGB channels expanded from 6-bit by <<2; index0 transparent." },
                Assets = assets,
                NonSpriteEntries = archive.Entries.Values.Where(e => !e.Path.EndsWith(".frm", StringComparison.Ordinal)).OrderBy(e => e.Path, StringComparer.Ordinal)
                    .Select(e => new { e.Path, e.Size, Category = e.Path.EndsWith(".edg", StringComparison.Ordinal) ? "map-edge-data-not-interface" : "text-message-resource", Sha256 = Hash(archive.Read(e.Path)) }).ToArray(),
                AbsentHrpSpriteFamilies = Absent,
                IntegrationPolicy = "USE_THIS modernized HUD > verified HRP > explicitly authorized vanilla fallback in separate ui/classic library. HRP library itself never falls back to vanilla sprites."
            };
            File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, Json));
            Console.WriteLine($"HRP_PACK_OK: {assets.Count} FRM resources, {archive.Entries.Count} catalog entries; verified HRP archive and installer; external palette dependency recorded.");
            return 0;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or KeyNotFoundException or OverflowException or JsonException)
        { Console.Error.WriteLine("INTERFACE_PACK_REFUSED: " + error.Message); return 1; }
    }
    internal static Dictionary<string, object?> ExportAsset(DatArchive archive, DatEntry entry, string output, string virtualRoot,
        string sourcePack, string stablePrefix, string archiveHash, byte[] palette)
    {
        byte[] raw = archive.Read(entry.Path); HrpFrm frm = HrpFrm.Read(raw);
        string stableId = stablePrefix + ":" + Path.ChangeExtension(entry.Path, null);
        var unique = new Dictionary<int, object>(); var directions = new List<object>(); int outputCount = 0;
        foreach (HrpDirection direction in frm.Directions)
        {
            var frames = new List<object>();
            for (int index = 0; index < direction.Frames.Length; index++)
            {
                HrpFrame frame = direction.Frames[index];
                if (!unique.TryGetValue(frame.DataOffset, out object? exported))
                {
                    string relative = outputCount++ == 0 ? Path.ChangeExtension(entry.Path, ".png")
                        : Path.ChangeExtension(entry.Path, null) + $"/d{direction.Index}_f{index}.png";
                    byte[] rgba = IndexedPalette.Decode(frame.Indices.Span, palette), png = RgbaPng.Encode(frame.Width, frame.Height, rgba);
                    string path = Path.Combine(output, relative.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, png);
                    exported = new { StableId = stableId + $"@offset{frame.DataOffset}", frame.Width, frame.Height, frame.OffsetX, frame.OffsetY, frame.DataOffset,
                        LogicalWidth = frame.Width, LogicalHeight = frame.Height, Png = virtualRoot + relative, PngSha256 = Hash(png),
                        TransparentPixels = CountTransparent(rgba), AlphaRule = "palette index 0 -> alpha 0; every other index -> alpha 255" };
                    unique.Add(frame.DataOffset, exported);
                }
                frames.Add(new { Index = index, Image = exported });
            }
            directions.Add(new { direction.Index, direction.Offset, direction.XShift, direction.YShift, Frames = frames });
        }
        return new()
        {
            ["id"] = Path.GetFileNameWithoutExtension(entry.Path), ["stableId"] = stableId, ["sourcePack"] = sourcePack,
            ["sourceResource"] = entry.Path, ["sourceArchive"] = Path.GetFileName(archive.FilePath), ["sourceArchivePath"] = archive.FilePath,
            ["sourceArchiveSha256"] = archiveHash, ["frmSha256"] = Hash(raw), ["paletteSha256"] = Hash(palette),
            ["width"] = frm.Directions[0].Frames[0].Width, ["height"] = frm.Directions[0].Frames[0].Height,
            ["version"] = frm.Version, ["fps"] = frm.Fps, ["actionFrame"] = frm.ActionFrame, ["framesPerDirection"] = frm.FramesPerDirection,
            ["uniquePngCount"] = unique.Count, ["category"] = stablePrefix == "hrp" ? Category(entry.Path) : "explicit-vanilla-ui-fallback",
            ["directions"] = directions
        };
    }
    private static string Category(string path) => path switch
    {
        "art/intrface/hr_alltlk.frm" => "dialog-border",
        "art/intrface/hr_mainmenu.frm" => "main-menu-background",
        "art/intrface/hr_scrn_bg.frm" => "resolution-settings-background",
        "art/intrface/hr_iface_select.frm" => "hud-selection-preview",
        _ when path.Contains("hr_ifacelft", StringComparison.Ordinal) || path.Contains("hr_ifacerht", StringComparison.Ordinal) => "hud-side-extension",
        _ when path.Contains("hr_iface", StringComparison.Ordinal) => "wide-hud-background-superseded-by-modernized-hud",
        _ when path.Contains("hr_menu_bg", StringComparison.Ordinal) => "menu-background",
        _ when path.Contains("hr_options", StringComparison.Ordinal) => "resolution-options-control",
        _ => "debug-map-grid-not-interface"
    };
    private static Dictionary<string, string> Options(string[] args)
    {
        var allowed = new HashSet<string> { "--archive", "--installer", "--palette-archive", "--palette-resource", "--output", "--source-pack", "--plan" };
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
            if (i + 1 >= args.Length || !allowed.Contains(args[i]) || !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Expected unique named source/output arguments.");
        foreach (string required in options.GetValueOrDefault("--source-pack", "hrp") == "vanilla"
            ? new[] { "--plan", "--palette-archive", "--output" } : new[] { "--archive", "--installer", "--palette-archive", "--output" })
            if (!options.ContainsKey(required)) throw new ArgumentException("Required argument missing: " + required);
        return options;
    }
    internal static bool Within(string child, string parent) => child.Equals(parent, StringComparison.OrdinalIgnoreCase)
        || child.StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    internal static void RequireHash(string actual, string expected, string source)
    { if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(source + " does not match the required provenance hash."); }
    private static int CountTransparent(byte[] rgba) { int count = 0; for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] == 0) count++; return count; }
    internal static string HashFile(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant(); }
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
