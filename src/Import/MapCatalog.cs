using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FalloutRemake.Import;

/// <summary>Weighted ambient sound entry from <c>data/maps.txt</c> (<c>ambient_sfx=name:weight, ...</c>).</summary>
public sealed record MapAmbientSfx(string Name, int Weight);

/// <param name="CanRestHere">can_rest_here per elevation (CE wmMapSlotInit sets every flag; "No" clears it).</param>
public sealed record MapCatalogEntry(int Id, string Name, string ResourcePath, IReadOnlyList<bool>? CanRestHere = null,
    string? Music = null, IReadOnlyList<MapAmbientSfx>? AmbientSfx = null)
{
    public bool CanRest(int elevation) => elevation is >= 0 and < 3 && (CanRestHere?[elevation] ?? true);
}

/// <summary>Bounded data/maps.txt subset. Section numbers are map IDs; never renumbered.</summary>
public sealed class MapCatalog
{
    private readonly Dictionary<int, MapCatalogEntry> _entries = new();
    public ResourceIdentity Source { get; }
    public IReadOnlyList<MapCatalogEntry> Entries => _entries.Values.OrderBy(e => e.Id).ToArray();
    public MapCatalogEntry Get(int id) => _entries.TryGetValue(id, out MapCatalogEntry? entry)
        ? entry : throw new InvalidDataException($"Map {id} is absent from the map catalog.");
    public MapCatalog(GameResource resource)
    {
        if (resource.Bytes.Length > 2 * 1024 * 1024) throw new InvalidDataException("Map catalog exceeds 2 MiB.");
        Source = ResourceIdentity.From(resource);
        using var reader = new StringReader(Encoding.Latin1.GetString(resource.Bytes));
        int? id = null; string? file = null, name = null, music = null; bool[]? rest = null; MapAmbientSfx[]? ambient = null;
        void Finish()
        {
            if (!id.HasValue) return;
            if (file == null || !Regex.IsMatch(file, @"^[A-Za-z0-9_]{1,32}$"))
                throw new InvalidDataException("Map catalog contains an invalid or missing map_name.");
            if (!_entries.TryAdd(id.Value, new MapCatalogEntry(id.Value, name ?? file, $"maps/{file.ToLowerInvariant()}.map", rest, music, ambient)))
                throw new InvalidDataException("Duplicate map catalog ID.");
        }
        while (reader.ReadLine() is { } raw)
        {
            if (raw.Length > 4096) throw new InvalidDataException("Map catalog line exceeds supported bounds.");
            string line = raw.Split(';')[0].Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                Finish();
                Match section = Regex.Match(line, @"^\[Map ([0-9]{3,4})\]$", RegexOptions.IgnoreCase);
                if (!section.Success || !int.TryParse(section.Groups[1].Value, out int number) || number > 1023)
                    throw new InvalidDataException("Unsupported map catalog section.");
                id = number; file = null; name = null; rest = null; music = null; ambient = null;
            }
            else if (id.HasValue && line.IndexOf('=') is int split && split > 0)
            {
                string key = line[..split].Trim(), value = line[(split + 1)..].Trim();
                if (key.Equals("map_name", StringComparison.OrdinalIgnoreCase))
                { if (file != null) throw new InvalidDataException("Repeated map_name."); file = value; }
                else if (key.Equals("lookup_name", StringComparison.OrdinalIgnoreCase)) name = value;
                else if (key.Equals("can_rest_here", StringComparison.OrdinalIgnoreCase))
                {
                    // wmMapInit: three Yes/No values, one per elevation.
                    string[] parts = value.Split(',').Select(v => v.Trim()).ToArray();
                    if (rest != null || parts.Length != 3 || parts.Any(v => !v.Equals("yes", StringComparison.OrdinalIgnoreCase) && !v.Equals("no", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Unsupported can_rest_here value.");
                    rest = parts.Select(v => v.Equals("yes", StringComparison.OrdinalIgnoreCase)).ToArray();
                }
                else if (key.Equals("music", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(value, @"^[A-Za-z0-9_]{1,32}$"))
                {
                    music = value.ToLowerInvariant();
                }
                else if (key.Equals("ambient_sfx", StringComparison.OrdinalIgnoreCase))
                {
                    ambient = ParseAmbientSfx(value);
                }
            }
        }
        Finish();
        if (_entries.Count == 0 || !_entries.Keys.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, _entries.Count)))
            throw new InvalidDataException("Map catalog IDs must be contiguous from zero.");
    }

    private static MapAmbientSfx[]? ParseAmbientSfx(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var list = new List<MapAmbientSfx>();
        // Fallout 2's stock maps.txt omits a comma in [Map 003] ("animal:15 animal:10"), so split on both commas and whitespace.
        foreach (string token in value.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = token.IndexOf(':');
            if (colon <= 0 || colon >= token.Length - 1) continue;
            string sfxName = token[..colon].Trim().ToLowerInvariant();
            if (!Regex.IsMatch(sfxName, @"^[a-z0-9_]{1,32}$")) continue;
            if (!int.TryParse(token[(colon + 1)..].Trim(), out int weight) || weight <= 0) continue;
            list.Add(new MapAmbientSfx(sfxName, weight));
        }
        return list.Count > 0 ? list.ToArray() : null;
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Root, DataProfile Profile, string CatalogSha256, int Id, string MapSha256), MapDocument> CachedMaps = new();

    public MapDocument Load(GameData data, int id)
    {
        GameResource resource = data.Read(Get(id).ResourcePath);
        if (data.IsCachedInstallation)
        {
            string mapSha256 = ResourceIdentity.From(resource).Sha256;
            var key = (data.Root, data.ResolvedProfile, Source.Sha256, id, mapSha256);
            if (CachedMaps.TryGetValue(key, out MapDocument? cached))
                return cached;
            MapDocument loaded = MapDocument.Read(resource, data.Read);
            if (loaded.Prefix.Header.MapIndex != id) throw new InvalidDataException("MAP header ID differs from its catalog entry.");
            MapLayoutWriter.Verify(loaded);
            CachedMaps[key] = loaded;
            return loaded;
        }
        MapDocument map = MapDocument.Read(resource, data.Read);
        if (map.Prefix.Header.MapIndex != id) throw new InvalidDataException("MAP header ID differs from its catalog entry.");
        MapLayoutWriter.Verify(map); return map;
    }
}
