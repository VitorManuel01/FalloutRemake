using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace FalloutRemake.Import;

public sealed record GameResource(string Path, string Source, byte[] Bytes);

public enum DataProfile
{
    Vanilla,
    RestorationProject,
    AutoDetect
}

/// <summary>Game data source manager supporting standard Vanilla CE and Restoration Project (RPU) mod profiles.</summary>
public sealed class GameData
{
    private sealed record Source(string Path, DatArchive? Archive, IReadOnlyDictionary<string, string>? LooseFiles);
    private readonly List<Source> _sources = new();
    private readonly List<string> _activeMods = new();
    private readonly Dictionary<string, IReadOnlyList<string>> _findPathsCache = new(StringComparer.OrdinalIgnoreCase);

    public string Root { get; }
    public DataProfile RequestedProfile { get; }
    public DataProfile ResolvedProfile { get; }
    public bool IsCachedInstallation => _sources.Any(s => s.Archive is { IsLargeArchive: true });
    public IReadOnlyList<string> SourcePriority => _sources.Select(s => s.Path).ToArray();
    public IReadOnlyList<string> ActiveMods => _activeMods;
    /// <summary>Installed mods left out of the load order: presentation the remake does not use (see <see cref="Unused"/>).</summary>
    public IReadOnlyList<string> SkippedMods => _skippedMods;
    private readonly List<string> _skippedMods = new();

    // Talking heads mods replace the dialogue scripts and texts of their characters (Cameron's actemvil.int/.msg among
    // them) with versions that drive the animated heads. The remake has its own dialogue window and its Temple profiles
    // are verified against the RPU programs, so these stay out until talking heads are part of the remake.
    private static bool Unused(string modPath) => Path.GetFileName(modPath).StartsWith("talking_heads", StringComparison.OrdinalIgnoreCase);

    public GameData(string directory, DataProfile profile = DataProfile.AutoDetect)
    {
        Root = Path.GetFullPath(directory);
        if (!Directory.Exists(Root)) throw new DirectoryNotFoundException(Root);
        var files = Directory.GetFiles(Root).ToDictionary(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
        if (!files.ContainsKey("master.dat") || !files.ContainsKey("critter.dat"))
            throw new InvalidDataException("Select the language folder containing master.dat and critter.dat.");

        RequestedProfile = profile;
        ResolvedProfile = profile switch
        {
            DataProfile.AutoDetect => DetectProfile(Root),
            _ => profile
        };

        if (ResolvedProfile == DataProfile.RestorationProject)
        {
            InitRestorationProject(files);
        }
        else
        {
            InitVanilla(files);
        }
    }

    // sfall installs ship mods/ with an empty mods_order.txt on Vanilla too: only the RPU archive marks the profile.
    private static DataProfile DetectProfile(string root) =>
        File.Exists(Path.Combine(root, "mods", "rpu.dat")) ? DataProfile.RestorationProject : DataProfile.Vanilla;

    private void InitVanilla(Dictionary<string, string> files)
    {
        // CE game.cc/db.cc/xfile.cc: last registered source wins. Standard profile only.
        if (files.TryGetValue("f2_res.dat", out string? hiRes)) AddArchive(hiRes);
        foreach (string patch in files.Values.Where(p => Regex.IsMatch(Path.GetFileName(p), @"^patch[0-9]{3}\.dat$", RegexOptions.IgnoreCase))
                     .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            AddArchive(patch);
        string? loose = Directory.GetDirectories(Root).FirstOrDefault(p => Path.GetFileName(p).Equals("data", StringComparison.OrdinalIgnoreCase));
        if (loose != null) AddLooseDirectory(loose);
        AddArchive(files["critter.dat"]);
        AddArchive(files["master.dat"]);
    }

    private void InitRestorationProject(Dictionary<string, string> files)
    {
        // Sfall load order: master_patches > critter_patches > mods_order.txt > PatchFileXX > patchXXX.dat > sfall.dat > critter_dat > f2_res_patches > f2_res_dat > master_dat
        // 1. Loose data/ (master_patches & critter_patches)
        string? loose = Directory.GetDirectories(Root).FirstOrDefault(p => Path.GetFileName(p).Equals("data", StringComparison.OrdinalIgnoreCase));
        if (loose != null) AddLooseDirectory(loose);

        // 2. mods_order.txt or mods/ directory
        string modsDir = Path.Combine(Root, "mods");
        string modsOrderFile = Path.Combine(modsDir, "mods_order.txt");

        var modPaths = new List<string>();
        if (File.Exists(modsOrderFile))
        {
            foreach (string rawLine in File.ReadAllLines(modsOrderFile))
            {
                string line = rawLine.Trim();
                int commentIdx = line.IndexOfAny([';', '#']);
                if (commentIdx >= 0) line = line[..commentIdx].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                string candidate = Path.Combine(modsDir, line);
                if (!File.Exists(candidate) && !Directory.Exists(candidate))
                    candidate = Path.Combine(Root, line);

                if (File.Exists(candidate) || Directory.Exists(candidate))
                {
                    modPaths.Add(candidate);
                }
            }
        }
        else if (Directory.Exists(modsDir))
        {
            // Fallback: all .dat files in mods/, with rpu.dat as base
            var allDats = Directory.GetFiles(modsDir, "*.dat", SearchOption.TopDirectoryOnly)
                .OrderBy(p => Path.GetFileName(p).Equals("rpu.dat", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
            modPaths.AddRange(allDats);
        }

        _skippedMods.AddRange(modPaths.Where(Unused));
        modPaths.RemoveAll(Unused);
        // Record active mods in load order
        foreach (string modPath in modPaths)
        {
            _activeMods.Add(modPath);
        }

        // Later mods in mods_order override earlier mods (search from highest priority to lowest)
        for (int i = modPaths.Count - 1; i >= 0; i--)
        {
            string modPath = modPaths[i];
            if (Directory.Exists(modPath))
            {
                AddLooseDirectory(modPath);
            }
            else if (File.Exists(modPath))
            {
                AddArchive(modPath);
            }
        }

        // 3. Numbered patches
        foreach (string patch in files.Values.Where(p => Regex.IsMatch(Path.GetFileName(p), @"^patch[0-9]{3}\.dat$", RegexOptions.IgnoreCase))
                     .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            AddArchive(patch);

        // 4. sfall.dat
        if (files.TryGetValue("sfall.dat", out string? sfall)) AddArchive(sfall);

        // 5. f2_res.dat
        if (files.TryGetValue("f2_res.dat", out string? hiRes)) AddArchive(hiRes);

        // 6. critter.dat & master.dat
        AddArchive(files["critter.dat"]);
        AddArchive(files["master.dat"]);
    }

    public GameResource Read(string path)
    {
        string normalized = DatArchive.NormalizePath(path);
        foreach (Source source in _sources)
        {
            if (source.Archive != null)
            {
                if (source.Archive.Entries.ContainsKey(normalized))
                    return new GameResource(normalized, source.Path, source.Archive.Read(normalized));
            }
            else
            {
                string? loose = null;
                if (source.LooseFiles != null)
                    source.LooseFiles.TryGetValue(normalized, out loose);
                else
                    loose = FindLoose(source.Path, normalized);
                if (loose == null) continue;
                using var stream = File.OpenRead(loose);
                if (stream.Length > DatArchive.MaxResourceBytes) throw new InvalidDataException("Loose resource exceeds 64 MiB.");
                byte[] bytes = new byte[(int)stream.Length];
                stream.ReadExactly(bytes);
                return new GameResource(normalized, loose, bytes);
            }
        }
        throw new FileNotFoundException($"Game resource not found: {normalized}");
    }

    /// <summary>
    /// Reads a classic Fallout 2 music ACM track (<c>sound/music/&lt;track&gt;.acm</c>), checking the root
    /// installation's <c>sound/music/</c> directory (where vanilla/RPU installs place music outside <c>data/</c>)
    /// before falling back to <see cref="Read(string)"/> across <c>data/</c> and DAT archives.
    /// </summary>
    public GameResource ReadMusic(string trackNameOrPath)
    {
        string normalized = NormalizeMusicPath(trackNameOrPath);
        string? loose = FindLoose(Root, normalized);
        if (loose != null)
        {
            using var stream = File.OpenRead(loose);
            if (stream.Length > DatArchive.MaxResourceBytes) throw new InvalidDataException("Music resource exceeds 64 MiB.");
            byte[] bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return new GameResource(normalized, loose, bytes);
        }
        return Read(normalized);
    }

    /// <summary>True when <paramref name="trackNameOrPath"/> exists either under <c>&lt;Root&gt;/sound/music/</c> or in DAT/data sources.</summary>
    public bool HasMusic(string? trackNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(trackNameOrPath)) return false;
        string normalized;
        try { normalized = NormalizeMusicPath(trackNameOrPath); }
        catch (InvalidDataException) { return false; }
        if (FindLoose(Root, normalized) != null) return true;
        foreach (Source source in _sources)
        {
            if (source.Archive != null)
            {
                if (source.Archive.Entries.ContainsKey(normalized)) return true;
            }
            else if (source.LooseFiles != null)
            {
                if (source.LooseFiles.ContainsKey(normalized)) return true;
            }
            else if (FindLoose(source.Path, normalized) != null) return true;
        }
        return false;
    }

    public static string NormalizeMusicPath(string trackNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(trackNameOrPath)) throw new InvalidDataException("Music track name is empty.");
        string trimmed = trackNameOrPath.Trim().Replace('\\', '/');
        if (!trimmed.Contains('/'))
        {
            if (!trimmed.EndsWith(".acm", StringComparison.OrdinalIgnoreCase)) trimmed += ".acm";
            trimmed = "sound/music/" + trimmed;
        }
        else if (!trimmed.EndsWith(".acm", StringComparison.OrdinalIgnoreCase))
        {
            trimmed += ".acm";
        }
        return DatArchive.NormalizePath(trimmed);
    }

    public IReadOnlyList<string> FindPaths(string fragment)
    {
        if (_findPathsCache.TryGetValue(fragment, out IReadOnlyList<string>? cached))
            return cached;
        string[] found = _sources
            .SelectMany(s => s.Archive != null ? s.Archive.Entries.Keys.AsEnumerable() :
                (s.LooseFiles != null ? s.LooseFiles.Keys :
                    Directory.EnumerateFiles(s.Path, "*", SearchOption.AllDirectories).Select(p => DatArchive.NormalizePath(Path.GetRelativePath(s.Path, p)))))
            .Where(p => p.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        _findPathsCache[fragment] = found;
        return found;
    }

    private void AddArchive(string path) => _sources.Add(new Source(path, new DatArchive(path), null));

    private void AddLooseDirectory(string path)
    {
        var looseFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(path))
        {
            foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                string rel = DatArchive.NormalizePath(Path.GetRelativePath(path, file));
                looseFiles.TryAdd(rel, file);
            }
        }
        _sources.Add(new Source(path, null, looseFiles));
    }

    private static string? FindLoose(string root, string path)
    {
        string current = root;
        foreach (string part in path.Split('/'))
        {
            if (!Directory.Exists(current)) return null;
            string? match = Directory.EnumerateFileSystemEntries(current)
                .FirstOrDefault(p => Path.GetFileName(p).Equals(part, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            current = match;
        }
        return File.Exists(current) ? current : null;
    }
}
