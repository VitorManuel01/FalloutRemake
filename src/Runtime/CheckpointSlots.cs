using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FalloutRemake.Runtime;

/// <summary>What a save slot shows before it is loaded: the player's name for it and where the game stood.</summary>
public sealed record CheckpointSlotInfo(
    [property: JsonRequired] string Name,
    [property: JsonRequired] DateTime SavedUtc,
    [property: JsonRequired] int Map,
    [property: JsonRequired] string Character,
    [property: JsonRequired] int Experience);

/// <summary>One save slot: its index (0 = quick save), checkpoint path and, when it holds a save, its info.</summary>
public sealed record CheckpointSlot(int Index, string Path, CheckpointSlotInfo? Info)
{
    public bool Quick => Index == CheckpointSlots.QuickIndex;
    public bool Occupied => Info != null && File.Exists(Path);
}

/// <summary>
/// Backlog #9: several save slots plus a quick-save slot. Each slot is an ordinary checkpoint file (the v14 contract is
/// unchanged) with a sidecar <c>.meta.json</c> holding the name the player typed and a summary for the slot list. The quick
/// slot keeps the historic single-checkpoint path, so earlier checkpoints load as the quick save.
/// </summary>
public sealed class CheckpointSlots
{
    public const int QuickIndex = 0, ManualSlots = 10, MaxNameLength = 40;
    private const int MaxMetaBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    { WriteIndented = true, MaxDepth = 4, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private readonly string _quickPath, _directory;

    /// <param name="quickPath">The quick-save checkpoint (the former single checkpoint).</param>
    /// <param name="directory">Where the manual slots live.</param>
    public CheckpointSlots(string quickPath, string directory)
    {
        _quickPath = System.IO.Path.GetFullPath(quickPath ?? throw new ArgumentNullException(nameof(quickPath)));
        _directory = System.IO.Path.GetFullPath(directory ?? throw new ArgumentNullException(nameof(directory)));
    }

    public string PathOf(int index)
    {
        if (index < QuickIndex || index > ManualSlots) throw new ArgumentOutOfRangeException(nameof(index));
        return index == QuickIndex ? _quickPath : System.IO.Path.Combine(_directory, $"slot-{index:00}.json");
    }
    private static string MetaPath(string checkpointPath) => System.IO.Path.ChangeExtension(checkpointPath, ".meta.json");

    public CheckpointSlot Get(int index)
    {
        string path = PathOf(index);
        CheckpointSlotInfo? info = null;
        if (File.Exists(path))
        {
            try { info = ReadInfo(MetaPath(path)); }
            catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { info = null; }
            // A checkpoint without readable info (the historic quick save, or a damaged sidecar) still lists as a save.
            info ??= new CheckpointSlotInfo(index == QuickIndex ? "Quick Save" : $"Slot {index:00}", File.GetLastWriteTimeUtc(path), 0, "", 0);
        }
        return new CheckpointSlot(index, path, info);
    }
    public IReadOnlyList<CheckpointSlot> All() => Enumerable.Range(QuickIndex, ManualSlots + 1).Select(Get).ToArray();
    public bool AnyOccupied => All().Any(s => s.Occupied);

    /// <summary>The name offered in the save field: the slot's own name when it holds a save, otherwise a summary of the game.</summary>
    public string SuggestedName(int index, WorldCheckpoint checkpoint, string character, DateTime nowUtc)
    {
        CheckpointSlot slot = Get(index);
        if (slot.Occupied && !slot.Quick && !string.IsNullOrWhiteSpace(slot.Info!.Name)) return slot.Info.Name;
        return Clean($"{character} · mapa {checkpoint.CurrentMap} · XP {checkpoint.Combat?.Experience ?? 0} · {nowUtc.ToLocalTime():dd/MM HH:mm}");
    }

    /// <summary>Writes the checkpoint and then its info; a blank name falls back to the slot's label.</summary>
    public CheckpointSlot Save(int index, WorldCheckpoint checkpoint, string? name, string character, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        string path = PathOf(index);
        string label = Clean(name);
        if (label.Length == 0) label = index == QuickIndex ? "Quick Save" : $"Slot {index:00}";
        CheckpointFile.Write(path, checkpoint);
        var info = new CheckpointSlotInfo(label, nowUtc, checkpoint.CurrentMap, Clean(character), checkpoint.Combat?.Experience ?? 0);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(info, Options);
        string meta = MetaPath(path), temporary = meta + $".{Guid.NewGuid():N}.tmp";
        try { File.WriteAllBytes(temporary, bytes); AtomicFileReplacement.Replace(temporary, meta); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return Get(index);
    }

    public WorldCheckpoint Read(int index) => CheckpointFile.Read(PathOf(index));

    private static CheckpointSlotInfo? ReadInfo(string meta)
    {
        if (!File.Exists(meta)) return null;
        byte[] bytes = File.ReadAllBytes(meta);
        if (bytes.Length == 0 || bytes.Length > MaxMetaBytes) throw new InvalidDataException("Invalid slot info size.");
        CheckpointSlotInfo info = JsonSerializer.Deserialize<CheckpointSlotInfo>(bytes, Options) ?? throw new InvalidDataException("Empty slot info.");
        return info with { Name = Clean(info.Name), Character = Clean(info.Character) };
    }

    /// <summary>One line, no control characters, at most <see cref="MaxNameLength"/> characters.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string line = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return line.Length <= MaxNameLength ? line : line[..MaxNameLength].TrimEnd();
    }
}
