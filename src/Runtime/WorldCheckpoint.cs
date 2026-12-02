using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FalloutRemake.Runtime;

/// <summary>Ground (optional, inside v13): thrown units of the area's collected items lying on a hex; absent when there are none.</summary>
public sealed record SavedArea(int Map, string SourceHash, string DependenciesHash, ActorLocation Location, SavedDoorSession Session, TakenItem[]? Taken = null, ItemUseAllocation[]? Uses = null, SceneryReplacement[]? Replacements = null,
    ConsumedItem[]? Consumed = null, GroundItem[]? Ground = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StoredItem[]? Stored = null);
public sealed record WorldCheckpoint(int Version, string Profile, string CatalogHash, int InitialMap, int CurrentMap, SavedArea[] Areas, SavedTempleProgress? Temple = null, SavedWorldEntries? Entries = null,
    SavedCombat? Combat = null, SavedCharacter? Character = null, SavedTempleDuel? Duel = null, SavedSkills? Skills = null, SavedFirearms? Firearms = null, SavedElderState? Elder = null,
    SavedElderInventory? ElderInventory = null, SavedTrap[]? Traps = null, SavedSneak? Sneak = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCameronDialogue? Cameron = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedWander? Wander = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedDrugs? Drugs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedArroyoQuests? Quests = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedScriptWorld? Script = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedWorldMap? WorldMap = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCompanionEquipment[]? Companions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedToxicElevator? ToxicElevator = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedLyingCritter[]? Lying = null);
/// <summary>
/// Drug state (optional, inside v14): the SPECIAL bonus stats drugs hold and the drug events still queued (CE DRUG queue
/// events), so a load neither drops a penalty nor replays one. Absent when no drug is acting.
/// </summary>
public sealed record SavedDrugs([property: JsonRequired] int[] Bonus, [property: JsonRequired] SavedDrugEvent[] Events,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RadAwayAddicted = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedWithdrawal? Withdrawal = null);
/// <summary>At <see cref="DueTick"/> (game ticks) the SPECIAL stat <see cref="Stat"/> changes by <see cref="Amount"/>, from drug <see cref="Pid"/>.</summary>
public sealed record SavedDrugEvent([property: JsonRequired] int Pid, [property: JsonRequired] int Stat, [property: JsonRequired] int Amount, [property: JsonRequired] long DueTick);
/// <summary>
/// Backlog #30 (optional, inside v14): the current map's queued wander events (zclrat/zclscorp timed_event_p_proc), ticks
/// until each critter's next one; absent before time first runs on the map. Without it a load re-rolled the first timers.
/// </summary>
public sealed record SavedWander([property: JsonRequired] int Map, [property: JsonRequired] SavedWanderTimer[] Timers);
public sealed record SavedWanderTimer([property: JsonRequired] string Key, [property: JsonRequired] int Ticks);
/// <summary>v11 adds <see cref="SavedArea.Consumed"/> (drugs taken from collected items). v10: outcome of won fights. Experience must equal the PRO experience of the defeated critters.</summary>
/// <summary>Survivors (optional, inside v13): critters left standing when the player ended a fight, where they stand.</summary>
/// <summary>
/// GameTime (optional, inside v13): the game clock in CE ticks, absent at the start time; criticals wait for day 1.
/// PlayerCrippled (optional, inside v13): the dude's crippled limbs (CE damage flags), which outlast fights.
/// Hands (optional, inside v13): the items the player holds and the active hand (<see cref="SavedHands"/>); absent at the defaults.
/// </summary>
public sealed record SavedCombat([property: JsonRequired] DefeatedCritter[] Defeated, [property: JsonRequired] int Experience, int? PlayerHitPoints,
    SurvivingCritter[]? Survivors = null, SavedPoison? Poison = null, long? GameTime = null, int? PlayerCrippled = null, SavedHands? Hands = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Radiation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedKlamathGeckoPelt[]? GeckoPelts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedToxicGoo? ToxicGoo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedRadiationSickness? RadiationSickness = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCritterItems[]? CritterUsed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCritterHand[]? CritterHands = null);
/// <summary>
/// A critter's right hand as a fight left it (optional, inside v14): <paramref name="Item"/> is its own inventory item's key
/// or a stored item's key (stored:&lt;map&gt;:&lt;critter&gt;:&lt;item&gt;), null for an empty hand. Absent, the MAP's hand holds.
/// </summary>
public sealed record SavedCritterHand([property: JsonRequired] int Map, [property: JsonRequired] string Critter, string? Item);
/// <summary>The dude's poison (optional, inside v13): level and game ticks until the next poison event.</summary>
public sealed record SavedPoison([property: JsonRequired] int Level, [property: JsonRequired] int TicksLeft);
/// <summary>v10: committed Arroyo elder dialogue state (choices, reaction, audited local/global variables, and optional repeat choices).</summary>
public sealed record SavedElderState(
    [property: JsonRequired] string Profile,
    [property: JsonRequired] int[] Choices,
    [property: JsonRequired] string Procedure,
    [property: JsonRequired] bool Complete,
    [property: JsonRequired] int Reaction,
    [property: JsonRequired] ScriptStateSnapshot Scripts,
    int[]? RepeatChoices = null)
{
    public int Local(int index)
    {
        var block = Scripts?.Blocks?.SingleOrDefault(b => b.Scope == ScriptVariableScope.ScriptLocal)
            ?? throw new InvalidDataException("Missing elder local variable block.");
        int slot = block.Indices != null ? Array.IndexOf(block.Indices, index) : -1;
        return slot >= 0 && block.Values != null && slot < block.Values.Length
            ? block.Values[slot]
            : throw new InvalidDataException($"Elder local {index} is outside the bounded schema.");
    }
    public int Global(int index)
    {
        var block = Scripts?.Blocks?.SingleOrDefault(b => b.Scope == ScriptVariableScope.GameGlobal)
            ?? throw new InvalidDataException("Missing elder global variable block.");
        int slot = block.Indices != null ? Array.IndexOf(block.Indices, index) : -1;
        return slot >= 0 && block.Values != null && slot < block.Values.Length
            ? block.Values[slot]
            : throw new InvalidDataException($"Elder global {index} is outside the bounded schema.");
    }
    public ElderDetachedProjection ToProjection() => new(Profile, (RepeatChoices ?? Choices)?.ToArray()!, Procedure, Complete, Reaction, Scripts);
    public ElderDetachedProjection ToFirstProjection() => new(Profile, Choices?.ToArray()!, Procedure, Complete, Reaction, Scripts);
    public ElderQuestProjection ToQuestProjection()
    {
        int l7 = Local(ArroyoElderQuestProfile.QuestLocal);
        int g452 = Global(ArroyoElderQuestProfile.VicKnownGlobal);
        int? closing = Procedure == "Node016" ? ArroyoElderQuestProfile.ClosingReplyMessage : null;
        return new(Profile, (RepeatChoices ?? Choices)?.ToArray()!, Procedure, Complete, Reaction,
            g452, l7 == 1, l7 == 1 ? ArroyoElderQuestProfile.ElderCapsAmount : 0,
            l7 == 1 ? ArroyoElderQuestProfile.FlaskQuantity : 0, closing, Scripts);
    }
    public ElderQuestProjection ToQuestFirstProjection()
    {
        int l7 = Local(ArroyoElderQuestProfile.QuestLocal);
        int g452 = Global(ArroyoElderQuestProfile.VicKnownGlobal);
        int? closing = Procedure == "Node016" ? ArroyoElderQuestProfile.ClosingReplyMessage : null;
        return new(Profile, Choices?.ToArray()!, Procedure, Complete, Reaction,
            g452, l7 == 1, l7 == 1 ? ArroyoElderQuestProfile.ElderCapsAmount : 0,
            l7 == 1 ? ArroyoElderQuestProfile.FlaskQuantity : 0, closing, Scripts);
    }
    public static SavedElderState FromProjection(ElderDetachedProjection first, ElderDetachedProjection? repeat = null)
    {
        var profile = new ArroyoElderStateProfile();
        var clonedFirst = profile.Validate(first);
        if (repeat == null)
            return new(clonedFirst.Profile, clonedFirst.Choices, clonedFirst.Procedure, clonedFirst.Complete, clonedFirst.Reaction, clonedFirst.Scripts);
        var clonedRepeat = profile.ValidateRepeat(clonedFirst, repeat);
        return new(clonedRepeat.Profile, clonedFirst.Choices, clonedRepeat.Procedure, clonedRepeat.Complete, clonedRepeat.Reaction, clonedRepeat.Scripts, clonedRepeat.Choices);
    }
    public static SavedElderState FromQuestProjection(ElderQuestProjection first, ElderQuestProjection? repeat = null)
    {
        var profile = new ArroyoElderQuestProfile(first.Profile == new ArroyoElderQuestProfile(true).Fingerprint);
        var clonedFirst = profile.ValidateFirst(first);
        if (repeat == null)
            return new(clonedFirst.Profile, clonedFirst.Choices, clonedFirst.Procedure, clonedFirst.Complete, clonedFirst.Reaction, clonedFirst.Scripts);
        var clonedRepeat = profile.ValidateRepeat(clonedFirst, repeat);
        return new(clonedRepeat.Profile, clonedFirst.Choices, clonedRepeat.Procedure, clonedRepeat.Complete, clonedRepeat.Reaction, clonedRepeat.Scripts, clonedRepeat.Choices);
    }
}

/// <summary>Small project-local checkpoint, not an original Fallout SAV and never an asset archive.</summary>
public static class CheckpointFile
{
    public const int MaxBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    { WriteIndented = true, MaxDepth = 16, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static byte[] Encode(WorldCheckpoint checkpoint)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(checkpoint, Options);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Checkpoint exceeds its size limit.");
        return bytes;
    }
    public static WorldCheckpoint Decode(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("Invalid checkpoint size.");
        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            RejectDuplicateNames(document.RootElement);
            var checkpoint = document.Deserialize<WorldCheckpoint>(Options) ?? throw new InvalidDataException("Empty checkpoint.");
            if (checkpoint.Version >= 6 && !document.RootElement.TryGetProperty("Temple", out _))
                throw new InvalidDataException("Checkpoint v6 requires an explicit Temple field.");
            if (checkpoint.Version >= 8 && !document.RootElement.TryGetProperty("Entries",out _))
                throw new InvalidDataException("Checkpoint v8 requires an explicit Entries field.");
            if (checkpoint.Version >= 9 && (!document.RootElement.TryGetProperty("Entries",out var entries)
                || entries.ValueKind != JsonValueKind.Object || !entries.TryGetProperty("ArroyoGlobals",out _)))
                throw new InvalidDataException("Checkpoint v9 requires explicit ArroyoGlobals entry state.");
            if (checkpoint.Version >= 10 && (!document.RootElement.TryGetProperty("Combat", out var combat) || combat.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Checkpoint v10 requires an explicit Combat object.");
            if (checkpoint.Version >= 10 && !document.RootElement.TryGetProperty("Elder", out _))
                throw new InvalidDataException("Checkpoint v10 requires an explicit Elder field.");
            if (checkpoint.Version >= 12 && (!document.RootElement.TryGetProperty("Character", out var character) || character.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Checkpoint v12 requires an explicit Character object.");
            if (checkpoint.Version >= 12 && (!document.RootElement.TryGetProperty("Duel", out var duel) || duel.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Checkpoint v12 requires an explicit Duel object.");
            if (checkpoint.Version >= 13 && (!document.RootElement.TryGetProperty("Skills", out var skills) || skills.ValueKind != JsonValueKind.Object))
                throw new InvalidDataException("Checkpoint v13 requires an explicit Skills object.");
            if (checkpoint.Version >= 14 && !document.RootElement.TryGetProperty("ElderInventory", out _))
                throw new InvalidDataException("Checkpoint v14 requires an explicit ElderInventory field.");
            return checkpoint;
        }
        catch (JsonException error) { throw new InvalidDataException("Malformed checkpoint JSON.", error); }
    }
    private static void RejectDuplicateNames(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate checkpoint JSON property.");
                RejectDuplicateNames(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateNames(item);
    }
    public static void Write(string path, WorldCheckpoint checkpoint)
    {
        byte[] bytes = Encode(checkpoint);
        string full = Path.GetFullPath(path), directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $"checkpoint-{Guid.NewGuid():N}.tmp");
        try { File.WriteAllBytes(temporary, bytes); AtomicFileReplacement.Replace(temporary, full); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static WorldCheckpoint Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length == 0 || file.Length > MaxBytes) throw new InvalidDataException("Invalid checkpoint size.");
        var bytes = new byte[(int)file.Length]; file.ReadExactly(bytes);
        if (file.ReadByte() != -1) throw new InvalidDataException("Checkpoint changed during read.");
        return Decode(bytes);
    }
}
