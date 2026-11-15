using System.Text.Json;
using FalloutRemake.Import;
using Core = FalloutRemake.HrpInterfacePack.Program;

namespace FalloutRemake.CharacterCardsPack;

/// <summary>Reuses the verified FRM/PNG exporter with a separate explicitly selected illustration pack.</summary>
internal static class CardProgram
{
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 6 || args[0] != "--plan" || args[2] != "--archive" || args[4] != "--output")
                throw new ArgumentException("Expected --plan FILE --archive master.dat --output PROJECT/ui/classic-cards");
            string planPath = Path.GetFullPath(args[1]), archivePath = Path.GetFullPath(args[3]), output = Path.GetFullPath(args[5]);
            if (!Path.GetFileName(archivePath).Equals("master.dat", StringComparison.OrdinalIgnoreCase)
                || Core.Within(output, Path.GetDirectoryName(archivePath)!)) throw new ArgumentException("Only read-only master.dat sources and separate project output are supported.");
            using var document = JsonDocument.Parse(File.ReadAllText(planPath));
            string archiveHash = Core.HashFile(archivePath);
            Core.RequireHash(archiveHash, document.RootElement.GetProperty("archiveSha256").GetString()!, "Selected card archive");
            var archive = new DatArchive(archivePath); byte[] palette = archive.Read("color.pal");
            var assets = new List<object>(); var ids = new HashSet<string>();
            foreach (var selected in document.RootElement.GetProperty("assets").EnumerateArray())
            {
                string resource = selected.GetProperty("resource").GetString()!;
                if (!resource.StartsWith("art/skilldex/") || !resource.EndsWith(".frm") || !ids.Add(resource))
                    throw new InvalidDataException("Ambiguous or non-card resource selection: " + resource);
                Core.RequireHash(Core.Hash(archive.Read(resource)), selected.GetProperty("sourceResourceSha256").GetString()!, "Card FRM");
                var asset = Core.ExportAsset(archive, archive.Entries[resource], output, "res://ui/classic-cards/", "Fallout2Vanilla", "vanilla", archiveHash, palette);
                asset["category"] = "character-sheet-illustration";
                foreach (string field in new[] { "originalFid", "originalFidIndex", "originalFidAliases", "aliases", "categories", "references", "logicalBindings", "sourceResourceSha256" })
                    if (selected.TryGetProperty(field, out var value)) asset[field] = value.Clone();
                asset["selectionReason"] = "Explicitly authorized vanilla illustration; the verified HRP has no character cards. No replacement of modernized USE_THIS assets.";
                assets.Add(asset);
            }
            var manifest = new
            {
                SchemaVersion = 1, Package = "Fallout 2 character-sheet illustrations", SourcePack = "Fallout2Vanilla",
                GeneratedBy = "tools/CharacterCardsPack", Plan = new { Path = planPath, Sha256 = Core.HashFile(planPath) },
                Sources = new[] { new { Archive = archivePath, ArchiveSha256 = archiveHash } },
                PaletteDependency = new { Archive = archivePath, ArchiveSha256 = archiveHash, Resource = "color.pal", ResourceSha256 = Core.Hash(palette), Size = palette.Length },
                ListDependency = document.RootElement.GetProperty("listDependency").Clone(), Assets = assets,
                IntegrationPolicy = "USE_THIS > verified HRP > explicitly selected vanilla character illustrations. Availability is distinct from active usage."
            };
            Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, Core.Json));
            Console.WriteLine($"CHARACTER_CARDS_PACK_OK: {assets.Count} explicit, hash-checked FRMs; reused FRM and PNG encoder; original archive opened read-only.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("CHARACTER_CARDS_REFUSED: " + error.Message); return 1; }
    }
}
