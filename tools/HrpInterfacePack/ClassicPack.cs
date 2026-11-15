using System.Text.Json;
using System.Text.RegularExpressions;
using FalloutRemake.Import;

namespace FalloutRemake.HrpInterfacePack;

/// <summary>Explicit post-inventory vanilla selections; never supplies a fallback inside the HRP pack.</summary>
internal static class ClassicPack
{
    public static int Export(Dictionary<string, string> options)
    {
        string output = Path.GetFullPath(options["--output"]), palettePath = Path.GetFullPath(options["--palette-archive"]);
        string paletteResource = DatArchive.NormalizePath(options.GetValueOrDefault("--palette-resource", "color.pal"));
        if (paletteResource != "color.pal") throw new ArgumentException("The decoding dependency is limited to color.pal.");
        if (Program.Within(output, Path.GetDirectoryName(palettePath)!)) throw new ArgumentException("Output cannot be inside an original installation.");
        var paletteArchive = new DatArchive(palettePath); byte[] palette = paletteArchive.Read(paletteResource);
        var archives = new Dictionary<string, (DatArchive Data, string Hash)>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.Ordinal); var resources = new HashSet<string>(StringComparer.Ordinal);
        var assets = new List<object>();
        using JsonDocument plan = JsonDocument.Parse(File.ReadAllText(options["--plan"]));
        foreach (JsonElement item in plan.RootElement.GetProperty("assets").EnumerateArray())
        {
            string path = Path.GetFullPath(item.GetProperty("archive").GetString() ?? throw new InvalidDataException("Missing explicit archive."));
            string resource = DatArchive.NormalizePath(item.GetProperty("resource").GetString() ?? throw new InvalidDataException("Missing explicit resource."));
            ValidateSelection(path, resource);
            if (Program.Within(output, Path.GetDirectoryName(path)!)) throw new ArgumentException("Output cannot be inside an original installation.");
            if (!resources.Add(resource)) throw new InvalidDataException("Ambiguous duplicate vanilla resource selection: " + resource);
            if (!archives.TryGetValue(path, out var source)) { source = (new DatArchive(path), Program.HashFile(path)); archives.Add(path, source); }
            if (item.TryGetProperty("expectedArchiveSha256", out JsonElement expected) && expected.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(expected.GetString())) Program.RequireHash(source.Hash, expected.GetString()!, "Explicit vanilla archive");
            if (!source.Data.Entries.TryGetValue(resource, out DatEntry? entry)) throw new InvalidDataException("Selected resource is absent from the explicit archive: " + resource);
            var asset = Program.ExportAsset(source.Data, entry, output, "res://ui/classic/", "Fallout2Vanilla", "vanilla", source.Hash, palette);
            if (item.TryGetProperty("sourceResourceSha256", out JsonElement resourceHash))
                Program.RequireHash((string)asset["frmSha256"]!, resourceHash.GetString()!, "Selected vanilla FRM");
            if (item.TryGetProperty("id", out JsonElement alias)) asset["id"] = alias.GetString();
            string id = asset["id"] as string ?? throw new InvalidDataException("Missing selected resource ID.");
            if (!ids.Add(id)) throw new InvalidDataException("Duplicate selected resource ID: " + id);
            asset["role"] = item.TryGetProperty("role", out JsonElement role) ? role.GetString() : "explicit-ui-fallback";
            asset["selectionMetadata"] = item.Clone();
            foreach (string field in new[] { "originalFid", "originalFidIndex", "originalFidAliases", "aliases", "sourceResourceSha256", "categories", "roles", "references", "nativeRect", "visualState", "visualStateEvidence" })
                if (item.TryGetProperty(field, out JsonElement value)) asset[field] = value.Clone();
            asset["selectionReason"] = "Vanilla fallback explicitly authorized after the verified HRP inventory; modernized/HRP resources retain precedence.";
            assets.Add(asset);
        }
        if (assets.Count == 0) throw new InvalidDataException("The explicit vanilla selection plan is empty.");
        var manifest = new
        {
            SchemaVersion = 1, Package = "Fallout 2 vanilla UI selections", SourcePack = "Fallout2Vanilla",
            Plan = new { Path = Path.GetFullPath(options["--plan"]), Sha256 = Program.HashFile(options["--plan"]) },
            Sources = archives.Select(a => new { Archive = a.Key, ArchiveSha256 = a.Value.Hash }).ToArray(),
            PaletteDependency = new { Archive = palettePath, ArchiveSha256 = Program.HashFile(palettePath), Resource = paletteResource,
                ResourceSha256 = Program.Hash(palette), Size = palette.Length, Role = "Canonical decoding palette; not an HRP sprite." },
            Assets = assets, IntegrationPolicy = "USE_THIS modernized HUD > verified HRP > these explicitly selected vanilla resources. No implicit archive lookup or silent fallback."
        };
        Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, Program.Json));
        Console.WriteLine($"CLASSIC_PACK_OK: {assets.Count} explicit resources from {archives.Count} named vanilla archives; separate provenance preserved.");
        return 0;
    }
    internal static void ValidateSelection(string archivePath, string resource)
    {
        string name = Path.GetFileName(archivePath);
        if (!name.Equals("master.dat", StringComparison.OrdinalIgnoreCase) && !Regex.IsMatch(name, "^patch[0-9]{3}\\.dat$", RegexOptions.IgnoreCase))
            throw new InvalidDataException("Vanilla source must be explicitly master.dat or patchNNN.dat; HRP/mod archives are not vanilla fallbacks.");
        if (!resource.StartsWith("art/", StringComparison.Ordinal) || !resource.EndsWith(".frm", StringComparison.Ordinal))
            throw new InvalidDataException("Vanilla sprite selections must name an art/*.frm resource explicitly.");
    }
}
