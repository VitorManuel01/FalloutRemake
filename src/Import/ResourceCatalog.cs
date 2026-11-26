using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace FalloutRemake.Import;

public sealed record ResourceIdentity(string Path, string Source, int Size, string Sha256)
{
    public static ResourceIdentity From(GameResource resource) => new(resource.Path, resource.Source,
        resource.Bytes.Length, Convert.ToHexString(SHA256.HashData(resource.Bytes)));
}

/// <summary>A per-import snapshot of every resolved dependency.</summary>
public sealed class ResourceCatalog
{
    private static readonly char[] ListSeparators = { ' ', '\t', ';', ',' };
    private static readonly char[] InvalidTokenChars = { '/', '\\', ':' };
    private readonly Func<string, GameResource> _read;
    private readonly Dictionary<string, GameResource> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ResourceIdentity> _identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> _lists = new(StringComparer.OrdinalIgnoreCase);
    private ResourceIdentity[]? _sortedIdentities;
    public ResourceCatalog(Func<string, GameResource> read) => _read = read;
    public GameResource Read(string path)
    {
        path = DatArchive.NormalizePath(path);
        if (!_cache.TryGetValue(path, out GameResource? resource))
        {
            GameResource input = _read(path);
            resource = new GameResource(path, input.Source, (byte[])input.Bytes.Clone());
            _cache.Add(path, resource);
            _identities[path] = ResourceIdentity.From(resource);
            _sortedIdentities = null;
        }
        return resource;
    }
    public ResourceIdentity[] Identities => _sortedIdentities ??= _identities.Values.OrderBy(r => r.Path, StringComparer.Ordinal).ToArray();

    public string ListEntry(string listPath, int zeroBasedIndex, string extension)
    {
        // ReadLine keeps internal blank/comment lines: skipping them would change IDs.
        GameResource res = Read(listPath);
        if (zeroBasedIndex < 0) throw new InvalidDataException($"Negative index into {listPath}.");
        if (!_lists.TryGetValue(res.Path, out string[]? lines))
        {
            using var reader = new StringReader(Encoding.Latin1.GetString(res.Bytes));
            var list = new List<string>(256);
            while (reader.ReadLine() is { } rawLine) list.Add(rawLine);
            _lists[res.Path] = lines = list.ToArray();
        }
        if (zeroBasedIndex >= lines.Length) throw new InvalidDataException($"Index {zeroBasedIndex} outside {listPath}.");
        string line = lines[zeroBasedIndex];
        string token = line.TrimStart().Split(ListSeparators, StringSplitOptions.None)[0];
        if (!token.EndsWith(extension, StringComparison.OrdinalIgnoreCase) || token.IndexOfAny(InvalidTokenChars) >= 0)
            throw new InvalidDataException($"Invalid resource name at index {zeroBasedIndex} in {listPath}.");
        return DatArchive.NormalizePath(token);
    }

    public ResourceIdentity Script(int index)
    {
        string name = ListEntry("scripts/scripts.lst", index, ".int");
        return ResourceIdentity.From(Read("scripts/" + name));
    }
}
