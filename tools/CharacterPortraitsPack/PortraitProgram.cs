using System.Text.Json;
using FalloutRemake.Import;
using Core = FalloutRemake.HrpInterfacePack.Program;

namespace FalloutRemake.CharacterPortraitsPack;

/// <summary>Explicit, hash-checked original portraits for premades without a finished FO4 counterpart.</summary>
internal static class PortraitProgram
{
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length != 6 || args[0] != "--plan" || args[2] != "--archive" || args[4] != "--output")
                throw new ArgumentException("Expected --plan FILE --archive master.dat --output PROJECT/ui/classic-portraits");
            string planPath = Path.GetFullPath(args[1]), archivePath = Path.GetFullPath(args[3]), output = Path.GetFullPath(args[5]);
            if (!Path.GetFileName(archivePath).Equals("master.dat", StringComparison.OrdinalIgnoreCase)
                || Core.Within(output, Path.GetDirectoryName(archivePath)!)) throw new ArgumentException("Read-only explicit vanilla archive and separate project output required.");
            using var plan = JsonDocument.Parse(File.ReadAllText(planPath));
            string archiveHash = Core.HashFile(archivePath);
            Core.RequireHash(archiveHash, plan.RootElement.GetProperty("archiveSha256").GetString()!, "Selected portrait archive");
            var archive = new DatArchive(archivePath); byte[] palette = archive.Read("color.pal");
            var assets = new List<object>(); var ids = new HashSet<string>();
            foreach (var selected in plan.RootElement.GetProperty("assets").EnumerateArray())
            {
                string resource = selected.GetProperty("resource").GetString()!;
                if (resource is not ("art/intrface/stealth.frm" or "art/intrface/diplomat.frm") || !ids.Add(resource))
                    throw new InvalidDataException("Only the explicitly selected Mingan/Chitsa portraits are supported; Narg keeps the approved FO4 face.");
                Core.RequireHash(Core.Hash(archive.Read(resource)), selected.GetProperty("sourceResourceSha256").GetString()!, "Portrait FRM");
                string gcd = selected.GetProperty("characterSource").GetString()!;
                Core.RequireHash(Core.Hash(archive.Read(gcd)), selected.GetProperty("characterSourceSha256").GetString()!, "Portrait GCD identity");
                var asset = Core.ExportAsset(archive, archive.Entries[resource], output, "res://ui/classic-portraits/", "Fallout2Vanilla", "vanilla", archiveHash, palette);
                var native = selected.GetProperty("nativeRect");
                if (Convert.ToInt32(asset["width"]) != native[2].GetInt32() || Convert.ToInt32(asset["height"]) != native[3].GetInt32())
                    throw new InvalidDataException("Portrait dimensions differ from the observed original CRT rectangle.");
                asset["category"] = "premade-selection-portrait";
                foreach (string field in new[] { "characterName", "characterSource", "characterSourceSha256", "originalFid", "originalFidIndex", "references", "nativeRect", "selectionReason" })
                    asset[field] = selected.GetProperty(field).Clone();
                assets.Add(asset);
            }
            var manifest = new
            {
                SchemaVersion = 1, Package = "Fallout 2 original premade portraits", SourcePack = "Fallout2Vanilla",
                GeneratedBy = "tools/CharacterPortraitsPack", Plan = new { Path = planPath, Sha256 = Core.HashFile(planPath) },
                Sources = new[] { new { Archive = archivePath, ArchiveSha256 = archiveHash } },
                PaletteDependency = new { Archive = archivePath, ArchiveSha256 = archiveHash, Resource = "color.pal", ResourceSha256 = Core.Hash(palette), Size = palette.Length },
                Assets = assets, SelectionPriority = "Verified FO4 Narg face first; original portraits only for Mingan/Chitsa until their own approved FO4 faces exist. No automatic cross-character substitution."
            };
            Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "manifest.json"), JsonSerializer.Serialize(manifest, Core.Json));
            Console.WriteLine($"CHARACTER_PORTRAITS_PACK_OK: {assets.Count} original, explicit portraits; reused FRM/PNG exporter; source opened read-only.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("CHARACTER_PORTRAITS_REFUSED: " + error.Message); return 1; }
    }
}
