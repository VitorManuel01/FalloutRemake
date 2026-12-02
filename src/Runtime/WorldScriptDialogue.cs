using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public sealed record SavedScriptVar([property: JsonRequired] int Index, [property: JsonRequired] int Value);
public sealed record SavedScriptMapVar([property: JsonRequired] int Map, [property: JsonRequired] int Index, [property: JsonRequired] int Value);
public sealed record SavedScriptLocals([property: JsonRequired] int Map, [property: JsonRequired] int Sid, [property: JsonRequired] int[] Values);
/// <summary>A script grant the dude holds: from an NPC's own inventory, or created by the script (<see cref="Created"/>).</summary>
public sealed record SavedScriptItem([property: JsonRequired] int Map, [property: JsonRequired] string Npc, [property: JsonRequired] int Pid,
    [property: JsonRequired] int Quantity, [property: JsonRequired] bool Created,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Key = null);
/// <summary>Items the dude handed to an NPC (they only answer that NPC's later obj_is_carrying_obj_pid).</summary>
public sealed record SavedNpcReceived([property: JsonRequired] int Map, [property: JsonRequired] string Npc, [property: JsonRequired] int Pid, [property: JsonRequired] int Quantity);
public sealed record SavedScriptTaken([property: JsonRequired] int Map, [property: JsonRequired] ConsumedItem[] Rows);
/// <summary>
/// PRL-02 (optional, inside v14): what dialogue scripts changed. Variables are the values written over the MAP / vault13.gam
/// sources; items are re-granted or re-taken on load; XP and script skill points are derived sources, never replayed.
/// </summary>
public sealed record SavedScriptWorld([property: JsonRequired] string Profile, [property: JsonRequired] SavedScriptVar[] Globals,
    [property: JsonRequired] SavedScriptMapVar[] MapVariables, [property: JsonRequired] SavedScriptLocals[] Locals,
    [property: JsonRequired] SavedScriptItem[] Granted, [property: JsonRequired] SavedScriptTaken[] Taken, [property: JsonRequired] SavedNpcReceived[] Received,
    [property: JsonRequired] int Experience, [property: JsonRequired] int[] SkillPoints, [property: JsonRequired] int[] KnownAreas)
{
    /// <summary>Critters a MAP script created (argarden's geckos), in creation order; absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedSpawnedCritter[]? Critters { get; init; }
    /// <summary>Objects verified scripts hid or destroyed (Smoke, Nagor gone); absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedHiddenObject[]? Hidden { get; init; }
    /// <summary>KLA-001 4b: units the Klamath boxes' own restock created in them; absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedBoxStock[]? Stock { get; init; }
    /// <summary>KLA-001: "map:npc" of the Klamath merchants whose own goods a talk moved to their box; absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string[]? MovedInventories { get; init; }
    /// <summary>KLA-001: merchants' own goods their box's restock destroyed as surplus; absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedDestroyedGoods[]? Destroyed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedMerchant[]? MerchantWeapons { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedMerchant[]? MerchantBoxRecipients { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedTorrTimer? TorrTimer { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ActorLocation? SmileyPosition { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SmileySkinning { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedRatCollapse? RatCollapse { get; init; }
    /// <summary>The piles the Klamath brahmins dropped on the current map (<see cref="KlamathBrahmins"/>); absent when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SavedBrahminDung[]? Dung { get; init; }
}

public sealed record ScriptTalkView(IntDialogueStop Stop, string Speaker, string Reply, string[] Options, string[] Lines, string? Problem = null, int ReplyMessage = -1)
{
    /// <summary>Each option's giq_option reaction (CE GameDialogReaction: 49 good, 50 neutral, 51 bad).</summary>
    public int[] OptionReactions { get; init; } = Array.Empty<int>();
    /// <summary>The speaker's reaction value (LVAR 0) when start_gdialog opened a Talking Head; null without one.</summary>
    public int? HeadReaction { get; init; }
    /// <summary>The procedure each option calls (its giq_option / gsay_option argument), in option order.</summary>
    public int[] OptionProcedures { get; init; } = Array.Empty<int>();
    /// <summary>The names of those procedures (Node007, maida_barter...).</summary>
    public string[] OptionProcedureNames { get; init; } = Array.Empty<string>();
    /// <summary>gdialog_barter's modifier when the node that just settled asked for the barter screen (KLA-001); null otherwise.</summary>
    public int? BarterRequest { get; init; }
    /// <summary>Map object key of the speaking NPC (for world-space overhead float_msg captions).</summary>
    public string? SpeakerKey { get; init; }
    /// <summary>Structured float_msg events emitted during this talk step (speaker, text, Fallout 2 color code).</summary>
    public IntFloatEvent[] Floats { get; init; } = Array.Empty<IntFloatEvent>();
    /// <summary>The map transition a load_map in this talk ran once the talk ended (KLA-001); null without one.</summary>
    public ExitStatus? MapLoad { get; init; }
    public bool Open => Stop is IntDialogueStop.AwaitingChoice or IntDialogueStop.AwaitingMessage;
}
public enum ScriptTalkStatus { Ready, NoScript, UnverifiedSource, Busy, InCombat, Dead, AlreadyTalking }

/// <summary>
/// The audited dialogue programs PRL-02 runs through <see cref="IntDialogueMachine"/> (vanilla hashes only), their MSG
/// lists, the vault13.gam defaults and the object names. Read once; never executed outside a WorldSession talk.
/// </summary>
public sealed class ScriptDialogueProfile
{
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> Programs = new Dictionary<string, (int, string)>
    {
        ["scripts/acmorlis.int"] = (12660, "692C5ACF945E40107EB33AAD17D647335C0A0B39EFA87BE83DE0274EE1D11706"),
        ["scripts/acnagor.int"] = (15738, "5602A6733AFBAADF3B2318BAC5C9B9A6A84D2E8BE70DF6464E3ECC47A1C65415"),
        ["scripts/acmynoc.int"] = (15788, "BFD42AAE1871F60D938195EA8D97FFBBA80536239630539E0C149F8549C4B4E0"),
        ["scripts/ahhakun.int"] = (23272, "36A9FB79A2E73AA0A80198815FA2824356F834A30B799476B32ACE8DB94D32A9"),
        ["scripts/acfist.int"] = (11822, "29CA40A691A23C82E9B26E717C2210E27E56C7ED7B7C9CA8457BD4437B6B025C"),
    };
    /// <summary>
    /// Dialogue programs read only when the installed copy is the audited one (the Elder's ahelder.int): another copy (RPU)
    /// leaves that NPC on its detached consultation instead of refusing every village dialogue.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> OptionalPrograms = new Dictionary<string, (int, string)>
    {
        [ElderProgram] = (20658, "7B33E32FF41BC24504658C300D3ED8C068D6F1621CAC02F697321EE204A8D27F"),
    };
    public const string ElderProgram = "scripts/ahelder.int";
    /// <summary>
    /// AI audit (02/12/2026): Jordan, Feargus, the villagers and the warriors talk on their own INT (talk_p_proc and its nodes) when the
    /// installed copy is the one their skill entry pins (<see cref="SkillPrograms"/> / <see cref="RpuSkillPrograms"/>);
    /// another copy leaves them on the ported talk.
    /// </summary>
    public const string JordanProgram = "scripts/acjordan.int", FeargusProgram = "scripts/aceric.int", VillagerProgram = "scripts/acvillgr.int",
        WarriorProgram = "scripts/acwarior.int";
    internal static readonly IReadOnlySet<string> ArroyoSpeakers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { JordanProgram, FeargusProgram, VillagerProgram, WarriorProgram };
    /// <summary>Klint, the Temple's guard at artemple (talk, damage and death on his own INT).</summary>
    public const string KlintProgram = "scripts/acklint.int";
    public const string ArdinProgram = "scripts/kcardin.int";
    private static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuKlamathOptionalPrograms =
        new Dictionary<string, (int, string)>
        {
            [ArdinProgram] = (21240, "65AD38CC927AC08617992D65E50C9066B22D25097ACB9F8C6BB49C7837441668"),
            [KlamathSmiley.Program] = (KlamathSmiley.ProgramSize, KlamathSmiley.ProgramHash),
            // KLA-001 slice 21: Downtown's townsfolk (Whiskey Bob, Jenny, Aldo, Sally), RPU rpu.dat copies.
            [KlamathTownsfolk.Bob] = (14010, "F13E4E3F1F0C5975719B1DAE79C6CA9D7F0BF61B016F988C36AB0A3938BFA224"),
            [KlamathTownsfolk.Jenny] = (10326, "F71E72742DF7F51EE729336DE9853C68C16774C599B95F49CC884C85E611797B"),
            [KlamathTownsfolk.Aldo] = (10194, "EAC808A23F544E78658FCE3E24260332F0007A53A1A4851C44F677414A64C47C"),
            [KlamathTownsfolk.Sally] = (13102, "F97E24B28743C3D49333CDC621DA86D8EA2A1081DA17776AB6FC88F5C0C32323"),
            // KLA-001 slice 22: the rest of Downtown's townsfolk and the Mall's trappers.
            [KlamathTownsfolk.Citizen] = (4208, "C41945707A4B31E92AF2E580C2850F9D976A3BFE598C596DD5412C8A723FC823"),
            [KlamathTownsfolk.Child] = (5362, "189D9BB70672F8D932F8D9633BC4279F72E77271741CD8B781ECD219748EEE6B"),
            [KlamathTownsfolk.BarGirl] = (4370, "4242469D3B40E6BC78F93F8C77EC64BD99430276A608C029575CF6BE00F26BA8"),
            [KlamathTownsfolk.BuckhornCustomer] = (4480, "DB2578CE1C05FD6B901B4715888BEF927B926E661FAFC724A75E046E25D69652"),
            [KlamathTownsfolk.GoldenGeckoCustomer] = (4400, "3FAD194895A71CD45948B7BD3AEB66FD7BDCA2F611DC3A6AE34FB99D4A4F4DF1"),
            [KlamathTownsfolk.Yellow] = (7896, "51A98E68CE04A7797FFE38EE8985262370DCA54B9432A68965E2A06C7B37639C"),
            [KlamathTownsfolk.Sulvan] = (12524, "838A9BB69191F6255BE5C8001EC13580D83B34B5C98DE141460D560FF4E14D9B"),
            [KlamathTownsfolk.Trapper] = (6298, "35F96525162ECC9F94954076601E1635BE6B8E6A009C95DE317242A99E8EC90C"),
        };
    /// <summary>
    /// The Restoration Project's copies (rpu.dat), the content's source of truth (AGENTS.md section 10): each path runs
    /// when it matches its Vanilla or its RPU entry. RPU recompiled them (new bytecode, sfall opcodes) and changed content
    /// (Mynoc's Node038–042, Morlis's Node005a–c, Hakunin's reputation, the Elder's 12 declared locals).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuPrograms = new Dictionary<string, (int, string)>
    {
        ["scripts/acmorlis.int"] = (13632, "368813DC7853468A3BD974F808F14D1262D0CDB71EDD3C29B51C841229A51BBB"),
        ["scripts/acnagor.int"] = (14394, "D6B78C9D5DEF5E474C105A7720A35A068216B7C5B174630BBDE27CAFAAB3D909"),
        ["scripts/acmynoc.int"] = (15254, "45B3F0DE17697D9DD0FE0FFAACADAA12173A0535D849A1D387A865725655F864"),
        ["scripts/ahhakun.int"] = (23508, "0711AD28B70C2B3430C4543AACE08C7510C919B8099FAB97DB61580FE2A61459"),
        ["scripts/acfist.int"] = (9978, "1408E6F4141EE402EF029DF58CBC3E29B68AE134C2E88EBA9E4552DCF5A01A89"),
    };
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuOptionalPrograms = new Dictionary<string, (int, string)>
    {
        [ElderProgram] = (19156, "D2018BBDA091F36D9EC9433771AFF32C8A85D5E299C0D7824FAE639B5527EA9B"),
    };
    /// <summary>
    /// Klint joins only as the audited RPU copy: Vanilla's acklint.int reads a local past the count its scripts.lst
    /// declares, which the bounded interpreter refuses, so on Vanilla he keeps the Preview's own lines.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuOnlyPrograms = new Dictionary<string, (int, string)>
    {
        [KlintProgram] = (9106, "115F73FF77226BCFECFE947F645715E0BA6B8B7A0E9F4F8FF14ED4971D9D9ACC"),
    };
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> RpuSkillPrograms = new Dictionary<string, (int, string)>
    {
        ["scripts/acvillgr.int"] = (8950, "04ED9BBF0895E948F9972871C8A7BF53F049AB17EA8C366428A9873BB5FB996D"),
        ["scripts/acwarior.int"] = (7462, "2DCFEFF9CB80C7EB17D911C6265CF86CFD0D442D92FA7DBBA80F36B42FF5D8C5"),
        ["scripts/aceric.int"] = (3440, "A3B64E7588B4E6ADF4E9E31D2552221DB98925427B4FD977170F71DC04A15C5D"),
        ["scripts/acjordan.int"] = (8352, "0328AD0B730A523B7C0377B2D11CDF91F720E06AE4BEB8F603089E4F8EEF88A3"),
        ["scripts/acbrahmn.int"] = (1708, "E082CB148866AE860CA50A1F5FD56DEDA23E7305835C335C01A63A87F20BD79B"),
        ["scripts/acsporpl.int"] = (2872, "99B5AB75AD8DC8FBB3C535EF0330EF0D11875EB4A2473362EC7FE3BA64684333"),
        ["scripts/aswell.int"] = (808, "4FCB4F900D1FCFE4D7B53EEDA197784EFA0B7D671CF8C9677CD0EAE92134DAA6"),
        ["scripts/actemvil.int"] = (14326, "90BB2DEDB030FF518B4897C729A4EE30642B76962E3286607BC37843B948C7F9"),
    };
    private static bool Audited(IntProgram program, string path, params IReadOnlyDictionary<string, (int Size, string Sha256)>[] sets) =>
        sets.Any(set => set.TryGetValue(path, out var known) && known.Size == program.Source.Size && known.Sha256 == program.Source.Sha256);
    /// <summary>
    /// Programs (by hash) whose locals run past the scripts.lst count: Vanilla's ahelder.int reads LVAR 10 and 11 with 10
    /// declared (RPU declares 12, so its copy needs none of this). CE keeps no
    /// per-script bound (scriptGetLocalVar reads the MAP pool at offset + index); its block is allocated at her first
    /// critter_p_proc and, for 18 of the 21 places the never-reset round-robin (_script_chk_critters) can start at in
    /// arvillag, it is the last one, so those reads fall outside the pool (-1) and the writes are dropped (mapSetLocalVar).
    /// </summary>
    public static readonly IReadOnlySet<string> TrailingLocals = new HashSet<string>(StringComparer.Ordinal)
        { "7B33E32FF41BC24504658C300D3ED8C068D6F1621CAC02F697321EE204A8D27F" };
    /// <summary>NPC scripts the Skilldex may run (use_skill_on_p_proc / pickup_p_proc) without making them speakers.</summary>
    public static readonly IReadOnlyDictionary<string, (int Size, string Sha256)> SkillPrograms = new Dictionary<string, (int, string)>
    {
        ["scripts/acvillgr.int"] = (12064, "760DA688E4E04C1A9C436735A6AD690AAB8633BA28F7D15276F3C7C38B3A93A4"),
        ["scripts/acwarior.int"] = (11060, "09A4C2714B5EA17E1473BE31C61953F4933650A94BC4FDEEDFD6F519D8C30048"),
        ["scripts/aceric.int"] = (5382, "90537E8B211497C88E618AFB0801846B602FB68F37AFFCB09F50B06EBE16F72B"),
        ["scripts/acjordan.int"] = (9684, "DDAAB445E2CC45217661108F61DA311342A5E34D452941E4AEA6B5BB40B5B209"),
        ["scripts/acbrahmn.int"] = (3550, "EE98BCAEB451024738C6DB73C1EB5DFD4F6CB09E00C932343B57244DD1CEB7A1"),
        ["scripts/acsporpl.int"] = (3850, "4771F60791A0F246BCAEDBBEB5B63EC3135EDF00776456D0A476C0F16F211D76"),
        ["scripts/aswell.int"] = (2682, "86F1BFCB26082A5B8B4BAEBDE2451C86529730DA2043B46CFF3AD9A194FDBDA2"),
        // Cameron (arcaves, arvillag): his pickup_p_proc and critter_p_proc's theft branch; his talk stays the Temple's own.
        ["scripts/actemvil.int"] = (15276, "D865DF15AA53995F69D9A211034622E34A5D9D9AC10E406AEBBCE6E3B19D61F5"),
    };
    private readonly Dictionary<string, IntProgram> _programs;
    private readonly Dictionary<string, IntProgram> _skillPrograms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<int, string>? _skillMessage;
    private readonly Func<int, string?> _listPath;
    private readonly Func<string, MessageTextFile?> _messages;
    private readonly Dictionary<int, MessageTextFile?> _lists = new();
    public IReadOnlyDictionary<int, int> GlobalDefaults { get; }
    public Func<int, int?> DeclaredLocals { get; }
    /// <summary>acdog.int passed <see cref="ArroyoSmokeProfile.Verify"/> (or a synthetic test says so): Smoke may join.</summary>
    public bool SmokeVerified { get; init; }
    /// <summary>
    /// scrname.msg (CE critterGetName): a scripted critter is named by line 101 + its 0-based scripts.lst index; an empty or
    /// missing line falls back to the PRO name (<see cref="NameOf"/>). Null in synthetic profiles.
    /// </summary>
    public Func<int, string?>? ScriptName { get; init; }
    /// <summary>The name CE shows for <paramref name="critter"/> on <paramref name="map"/> (scrname.msg first, then the PRO).</summary>
    public string CritterName(MapDocument map, MapObject critter) =>
        critter.Header.Sid != -1 && map.ScriptBindings.FirstOrDefault(b => b.Sid == critter.Header.Sid) is { } binding
            && ScriptName?.Invoke(101 + binding.Index) is { Length: > 0 } name ? name : NameOf(critter);
    private readonly Dictionary<string, BoxRestockScript?> _restocks = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The verified restock of a box script (KlamathBoxRestock), read once; null without one.</summary>
    public BoxRestockScript? BoxRestock(string path)
    {
        if (ReadProgram == null || !KlamathBoxRestock.RpuPrograms.ContainsKey(path)) return null;
        if (!_restocks.TryGetValue(path, out var script))
        {
            try { script = KlamathBoxRestock.Match(ReadProgram(path)); }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { script = null; }
            _restocks[path] = script;
        }
        return script;
    }
    /// <summary>KLA-001: where load_map(14, 13) puts the dude (the verified klagraz.int override_map_start); null otherwise.</summary>
    public ActorLocation? GrazingStart { get; init; }
    /// <summary>Reads an installed INT program on demand (door templates, KLA-001); null in synthetic profiles.</summary>
    public Func<string, IntProgram>? ReadProgram { get; init; }
    private readonly Dictionary<string, TemplateDoorScript?> _doorTemplates = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The template doors of a MAP (TemplateDoorProfile) with the state their map_enter_p_proc leaves, by door key.</summary>
    public IReadOnlyDictionary<string, TemplateDoorInstance> TemplateDoors(MapDocument map)
    {
        var result = new Dictionary<string, TemplateDoorInstance>();
        if (ReadProgram == null) return result;
        var bindings = map.ScriptBindings.ToDictionary(b => b.Sid);
        foreach (MapObject door in map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid >> 24 == 2 && o.Subtype == 0 && o.Header.Sid != -1))
        {
            if (!bindings.TryGetValue(door.Header.Sid, out ScriptBinding? binding)) continue;
            if (!_doorTemplates.TryGetValue(binding.Program.Path, out TemplateDoorScript? script))
            {
                try { script = TemplateDoorProfile.Match(ReadProgram(binding.Program.Path)); }
                catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { script = null; }
                _doorTemplates[binding.Program.Path] = script;
            }
            if (script != null) result[door.Key] = TemplateDoorProfile.Enter(script, map, door.Header.Sid);
        }
        return result;
    }
    /// <summary>acsporpl.int passed <see cref="ArroyoSporePlantProfile.Verify"/>: plant deaths run its destroy_p_proc.</summary>
    public bool SporePlantsVerified { get; init; }
    /// <summary>argarden.int passed <see cref="ArgardenHerbProfile.Verify"/>: entering argarden places its herbs.</summary>
    public bool ArgardenVerified { get; init; }
    /// <summary>argarden's Make_Geckos and acgecko.int passed <see cref="ArroyoGeckoProfile.Verify"/>: entering argarden creates its geckos.</summary>
    public bool GeckosVerified { get; init; }
    /// <summary>argarden's Kill_Brat, acdog's destroy_p_proc and acnagor's departure passed <see cref="ArroyoBratProfile.Verify"/>.</summary>
    public bool BratVerified { get; init; }
    /// <summary>acklint.int's map_enter_p_proc passed <see cref="KlintTotemProfile.Verify"/>: the Skull Pole moves after the trial.</summary>
    public bool KlintTotemVerified { get; init; }
    internal IntProgram? KeengDeathProgram { get; init; }
    internal IntProgram? CanyonRobotProgram { get; init; }
    // KLA-001 slice 28: kept apart from the dialogue programs so the profile fingerprint (and older saves) stay as they were.
    internal IntProgram? BoardProgram { get; init; }
    // KLA-001 slice 34: Whiskey Bob's still (kstill.int), kept apart like the board.
    internal IntProgram? StillProgram { get; init; }
    internal IntProgram? CorvegaProgram { get; init; }
    public Func<MapObject, string> NameOf { get; }
    public string Fingerprint { get; }
    /// <summary>The fingerprint without the optional programs: saves made before they joined restore unchanged.</summary>
    public string BaseFingerprint { get; }
    private string BeforeSulikFingerprint { get; }
    private string BeforeArdinFingerprint { get; }
    private string BeforeSmileyFingerprint { get; }
    private string BeforeTownsfolkFingerprint { get; }
    private string FirstTownsfolkFingerprint { get; }
    private string BeforeKlintFingerprint { get; }
    private string BeforeArroyoSpeakersFingerprint { get; }
    /// <summary>The profile with Jordan, Feargus and the villagers but not yet the warriors (saves of 02/12/2026).</summary>
    private string BeforeWarriorFingerprint { get; }
    internal bool MatchesCheckpoint(string fingerprint) => fingerprint == Fingerprint || fingerprint == BeforeWarriorFingerprint || fingerprint == BeforeArroyoSpeakersFingerprint || fingerprint == BaseFingerprint
        || fingerprint == BeforeSulikFingerprint || fingerprint == BeforeArdinFingerprint || fingerprint == BeforeSmileyFingerprint
        || fingerprint == BeforeTownsfolkFingerprint || fingerprint == FirstTownsfolkFingerprint || fingerprint == BeforeKlintFingerprint;
    public ScriptDialogueProfile(IReadOnlyDictionary<string, IntProgram> programs, IReadOnlyDictionary<int, int> globals,
        Func<int, string?> listPath, Func<string, MessageTextFile?> messages, Func<MapObject, string> nameOf, Func<int, int?> declaredLocals,
        Func<int, string>? skillMessage = null)
    {
        DeclaredLocals = declaredLocals; _skillMessage = skillMessage;
        _programs = new(programs, StringComparer.OrdinalIgnoreCase); GlobalDefaults = globals; _listPath = listPath; _messages = messages; NameOf = nameOf;
        static string Print(IEnumerable<KeyValuePair<string, IntProgram>> set) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",
            set.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + ":" + p.Value.Source.Sha256)) + "|script-dialogue-v1")));
        Fingerprint = Print(_programs);
        // Checkpoints saved before Jordan, Feargus and the villagers talked on their INT carry the fingerprints below, all
        // without those programs; before Klint ran on his, without his as well.
        BeforeWarriorFingerprint = Print(_programs.Where(p => !p.Key.Equals(WarriorProgram, StringComparison.OrdinalIgnoreCase)));
        var beforeSpeakers = _programs.Where(p => !ArroyoSpeakers.Contains(p.Key)).ToArray();
        BeforeArroyoSpeakersFingerprint = Print(beforeSpeakers);
        var beforeKlint = beforeSpeakers.Where(p => p.Key != KlintProgram).ToArray();
        BeforeKlintFingerprint = Print(beforeKlint);
        var beforeArdin = beforeKlint.Where(p => !RpuKlamathOptionalPrograms.ContainsKey(p.Key));
        var beforeTownsfolk = beforeKlint.Where(p => !KlamathTownsfolk.Programs.Contains(p.Key)).ToArray();
        BaseFingerprint = Print(beforeArdin.Where(p => !OptionalPrograms.ContainsKey(p.Key) && !KlamathMerchants.RpuPrograms.ContainsKey(p.Key) && p.Key != KlamathSulik.Program));
        BeforeSulikFingerprint = Print(beforeArdin.Where(p => p.Key != KlamathSulik.Program));
        BeforeArdinFingerprint = Print(beforeArdin);
        BeforeSmileyFingerprint = Print(beforeTownsfolk.Where(p => p.Key != KlamathSmiley.Program));
        BeforeTownsfolkFingerprint = Print(beforeTownsfolk);
        FirstTownsfolkFingerprint = Print(beforeKlint.Where(p => !KlamathTownsfolk.Programs.Contains(p.Key) || KlamathTownsfolk.FirstPrograms.Contains(p.Key)));
    }
    public IntProgram? Program(string path) => _programs.GetValueOrDefault(path);
    /// <summary>A verified program whose use_skill_on_p_proc / pickup_p_proc the Skilldex runs (dialogue programs included).</summary>
    public IntProgram? SkillProgram(string path) => _programs.GetValueOrDefault(path) ?? _skillPrograms.GetValueOrDefault(path);
    /// <summary>skill.msg (CE skillUse defaults: 552 Science, 553 Repair; 570–573 stealing; 29 steal XP).</summary>
    public string SkillMessage(int id) => _skillMessage?.Invoke(id) ?? $"[skill {id}]";
    /// <summary>inventry.msg (CE gInventoryMessageList: 50 nothing to steal, 29 the steal XP line).</summary>
    public string InventoryMessage(int id) => _inventoryMessage?.Invoke(id) ?? $"[inventory {id}]";
    private Func<int, string>? _inventoryMessage;
    /// <summary>KLA-001 slice 29: a line of text/&lt;language&gt;/game/&lt;file&gt;.msg (misc, item, stat), or null when it is missing.</summary>
    public string? GameMessage(string file, int id) => GameText?.Invoke(file, id);
    internal Func<string, int, string?>? GameText { get; init; }
    /// <summary>critters.lst and the critter art files, for the AI's art checks; null when the data lacks them.</summary>
    public CritterArtIndex? CritterArt { get; init; }
    /// <summary>vault13.gam's global names and their indices (e.g. GVAR_NUKA_COLA_ADDICT).</summary>
    public IReadOnlyDictionary<string, int> GlobalNames { get; init; } = new Dictionary<string, int>();
    public ScriptDialogueProfile WithSkillPrograms(IReadOnlyDictionary<string, IntProgram> programs, Func<int, string>? skillMessage = null,
        Func<int, string>? inventoryMessage = null)
    {
        var profile = new ScriptDialogueProfile(_programs, GlobalDefaults, _listPath, _messages, NameOf, DeclaredLocals, skillMessage)
            { SmokeVerified = SmokeVerified, SporePlantsVerified = SporePlantsVerified, ArgardenVerified = ArgardenVerified, GeckosVerified = GeckosVerified,
              BratVerified = BratVerified, KlintTotemVerified = KlintTotemVerified, ReadProgram = ReadProgram, GrazingStart = GrazingStart, ScriptName = ScriptName,
              KeengDeathProgram = KeengDeathProgram, CanyonRobotProgram = CanyonRobotProgram, BoardProgram = BoardProgram, StillProgram = StillProgram, CorvegaProgram = CorvegaProgram, GameText = GameText,
              CritterArt = CritterArt, GlobalNames = GlobalNames, _inventoryMessage = inventoryMessage };
        foreach (var (path, program) in programs) profile._skillPrograms[path] = program;
        return profile;
    }
    public string Message(int list, int id)
    {
        if (!_lists.TryGetValue(list, out var file)) _lists[list] = file = _listPath(list) is { } path ? _messages(path) : null;
        return file?.Entries.TryGetValue(id, out var line) == true ? line.Text : $"[msg {list}:{id}]";
    }
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Root, DataProfile Profile), ScriptDialogueProfile> CachedProfiles = new();

    /// <summary>Reads and hash-checks the audited programs; message list N is scripts.lst line N - 1 (CE scriptsGetMessageList).</summary>
    public static ScriptDialogueProfile Create(GameData data)
    {
        if (data.IsCachedInstallation && CachedProfiles.TryGetValue((data.Root, data.ResolvedProfile), out ScriptDialogueProfile? cachedProfile))
            return cachedProfile;
        var programs = new Dictionary<string, IntProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in Programs.Keys)
        {
            IntProgram program = IntProgram.Read(data.Read(path));
            if (!Audited(program, path, Programs, RpuPrograms)) throw new InvalidDataException($"Unknown dialogue script profile {path}.");
            programs[path] = program;
        }
        foreach (string path in OptionalPrograms.Keys)
        {
            try
            {
                IntProgram program = IntProgram.Read(data.Read(path));
                if (Audited(program, path, OptionalPrograms, RpuOptionalPrograms)) programs[path] = program;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        }
        foreach (string path in ArroyoSpeakers)
        {
            try
            {
                IntProgram program = IntProgram.Read(data.Read(path));
                if (Audited(program, path, SkillPrograms, RpuSkillPrograms)) programs[path] = program;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        }
        // KLA-001: the Klamath conversations join only as the audited RPU copies (other copies keep those NPCs silent).
        foreach (string path in KlamathMerchants.RpuPrograms.Keys.Concat(RpuKlamathOptionalPrograms.Keys).Concat(RpuOnlyPrograms.Keys))
        {
            try
            {
                IntProgram program = IntProgram.Read(data.Read(path));
                if (Audited(program, path, KlamathMerchants.RpuPrograms, RpuKlamathOptionalPrograms, RpuOnlyPrograms)) programs[path] = program;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        }
        try
        {
            IntProgram sulik = IntProgram.Read(data.Read(KlamathSulik.Program));
            if (KlamathSulik.Verified(sulik)) programs[KlamathSulik.Program] = sulik;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        ActorLocation? grazing = null;
        try { grazing = KlamathMerchants.GrazingStart(IntProgram.Read(data.Read(KlamathMerchants.GrazingProgram))); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        var globalFile = GameGlobalFile.Read(data.Read("data/vault13.gam"));
        var globals = globalFile.Entries.ToDictionary(e => e.Index, e => e.Value);
        var globalNames = globalFile.Entries.Where(e => e.Name != null).GroupBy(e => e.Name!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Index, StringComparer.OrdinalIgnoreCase);
        var list = data.Read("scripts/scripts.lst");
        var listCache = new Dictionary<int, ScriptListEntry?>();
        ScriptListEntry? GetListEntry(int idx)
        {
            if (listCache.TryGetValue(idx, out ScriptListEntry? cachedEntry)) return cachedEntry;
            try { cachedEntry = ScriptListMetadata.Read(list, idx); }
            catch (InvalidDataException) { cachedEntry = null; }
            listCache[idx] = cachedEntry;
            return cachedEntry;
        }
        var text = new PrototypeTextCatalog(data.Read, data.FindPaths("pro_"));
        string? ListPath(int number) => GetListEntry(number - 1)?.ProgramPath;
        MessageTextFile? Messages(string program)
        {
            try { return MessageTextFile.Read(data.Read($"text/{text.Language}/dialog/{Path.GetFileNameWithoutExtension(program)}.msg")); }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { return null; }
        }
        var catalog = new PrototypeCatalog(new ResourceCatalog(data.Read));
        string Name(MapObject obj)
        {
            try { return text.Resolve(catalog.Get(obj.Header.Pid))?.Name ?? "?"; }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { return "?"; }
        }
        int? Locals(int index) => GetListEntry(index)?.DeclaredLocals;
        MessageTextFile? scriptNames = null;
        try { scriptNames = MessageTextFile.Read(data.Read($"text/{text.Language}/game/scrname.msg")); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        string? ScriptNameLine(int id) => scriptNames?.Entries.TryGetValue(id, out var line) == true ? line.Text.Trim() : null;
        bool smoke = false;
        try { ArroyoSmokeProfile.Verify(IntProgram.Read(data.Read(ArroyoSmokeProfile.Program))); smoke = true; }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        bool plants = false;
        try { ArroyoSporePlantProfile.Verify(IntProgram.Read(data.Read(ArroyoSporePlantProfile.Program))); plants = true; }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        var skillPrograms = new Dictionary<string, IntProgram>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in SkillPrograms.Keys)
        {
            IntProgram program = IntProgram.Read(data.Read(path));
            if (!Audited(program, path, SkillPrograms, RpuSkillPrograms)) throw new InvalidDataException($"Unknown skill script profile {path}.");
            skillPrograms[path] = program;
        }
        MessageTextFile? skillText = null;
        try { skillText = MessageTextFile.Read(data.Read($"text/{text.Language}/game/skill.msg")); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        string SkillLine(int id) => skillText?.Entries.TryGetValue(id, out var line) == true ? line.Text : $"[skill {id}]";
        MessageTextFile? inventoryText = null;
        try { inventoryText = MessageTextFile.Read(data.Read($"text/{text.Language}/game/inventry.msg")); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        string InventoryLine(int id) => inventoryText?.Entries.TryGetValue(id, out var line) == true ? line.Text : $"[inventory {id}]";
        var gameTexts = new System.Collections.Concurrent.ConcurrentDictionary<string, MessageTextFile?>(StringComparer.OrdinalIgnoreCase);
        string? GameLine(string file, int id)
        {
            MessageTextFile? messages = gameTexts.GetOrAdd(file, name =>
            {
                try { return MessageTextFile.Read(data.Read($"text/{text.Language}/game/{name}.msg")); }
                catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { return null; }
            });
            return messages?.Entries.TryGetValue(id, out var line) == true ? line.Text : null;
        }
        bool garden = false;
        try { ArgardenHerbProfile.Verify(IntProgram.Read(data.Read(ArgardenHerbProfile.Program))); garden = true; }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        bool geckos = false;
        try
        {
            ArroyoGeckoProfile.Verify(IntProgram.Read(data.Read(ArgardenHerbProfile.Program)), IntProgram.Read(data.Read(ArroyoGeckoProfile.Program)));
            // create_object_sid(…, 200): CE runs scripts.lst entry 200 - 1.
            geckos = string.Equals(ScriptListMetadata.Read(list, ArroyoGeckoProfile.Sid - 1).ProgramPath, ArroyoGeckoProfile.Program, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        bool brat = false;
        try
        {
            if (programs.GetValueOrDefault(ArroyoBratProfile.NagorProgram) is { } nagor)
            {
                ArroyoBratProfile.Verify(IntProgram.Read(data.Read(ArgardenHerbProfile.Program)), IntProgram.Read(data.Read(ArroyoSmokeProfile.Program)), nagor);
                brat = smoke && garden;
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
        CritterArtIndex? CritterArtOf()
        {
            try
            {
                string[] lines = Encoding.ASCII.GetString(data.Read("art/critters/critters.lst").Bytes).Split((char)10);
                return new CritterArtIndex(lines, () => data.FindPaths("art/critters/"));
            }
            catch (Exception error) when (error is IOException or InvalidDataException) { return null; }
        }
        IntProgram? VerifiedStandaloneProgram(string path, int size, string hash)
        {
            try
            {
                var program = IntProgram.Read(data.Read(path));
                if (program.Source.Size == size && program.Source.Sha256 == hash) return program;
            }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
            return null;
        }
        var createdProfile = new ScriptDialogueProfile(programs, globals, ListPath, Messages, Name, Locals)
            { SmokeVerified = smoke, SporePlantsVerified = plants, ArgardenVerified = garden, GeckosVerified = geckos, BratVerified = brat,
              KlintTotemVerified = programs.GetValueOrDefault(KlintProgram) is { } klint && KlintTotemProfile.Verify(klint),
              ReadProgram = path => IntProgram.Read(data.Read(path)), GrazingStart = grazing, ScriptName = ScriptNameLine,
              KeengDeathProgram = VerifiedStandaloneProgram(KlamathRats.KeengProgram, 2108, KlamathRats.KeengHash),
              CanyonRobotProgram = VerifiedStandaloneProgram(KlamathCanyon.RobotProgram, 2836, KlamathCanyon.RobotHash),
              BoardProgram = VerifiedStandaloneProgram(KlamathBoard.Program, KlamathBoard.Size, KlamathBoard.Hash),
              StillProgram = VerifiedStandaloneProgram(KlamathStill.Program, KlamathStill.Size, KlamathStill.Hash),
              CorvegaProgram = VerifiedStandaloneProgram(KlamathCorvega.Program, KlamathCorvega.Size, KlamathCorvega.Hash), GameText = GameLine,
              CritterArt = CritterArtOf(), GlobalNames = globalNames }
            .WithSkillPrograms(skillPrograms, SkillLine, InventoryLine);
        if (data.IsCachedInstallation)
            CachedProfiles[(data.Root, data.ResolvedProfile)] = createdProfile;
        return createdProfile;
    }
}

public sealed partial class WorldSession
{
    private Func<ScriptDialogueProfile>? _scriptProfileSource;
    private ScriptDialogueProfile? _scriptProfile;
    private bool _scriptProfileFailed;
    private readonly Dictionary<int, int> _scriptGlobals = new();
    private readonly Dictionary<(int Map, int Index), int> _scriptMapVars = new();
    private readonly Dictionary<(int Map, int Sid), int[]> _scriptLocals = new();
    private readonly Dictionary<(int Map, string Npc, int Pid), int> _npcReceived = new();
    private readonly HashSet<int> _knownAreas = new();
    private int _scriptExperience;
    private int[] _scriptSkillPoints = new int[CharacterSkill.Count];
    private ScriptTalk? _talk;
    /// <summary>Percentile source for roll_vs_skill and random() in dialogue (tests inject one).</summary>
    public Func<int, int, int> ScriptRandom { get; set; } = (min, max) => Random.Shared.Next(min, max + 1);
    public IReadOnlyCollection<int> KnownAreas => _knownAreas;
    public int ScriptExperience => _scriptExperience;

    /// <summary>Installs the dialogue-script profile (read lazily on the first talk); without it scripted NPCs are mute.</summary>
    public void UseScriptDialogue(Func<ScriptDialogueProfile> profile) { _scriptProfileSource = profile; _scriptProfile = null; _scriptProfileFailed = false; }
    private ScriptDialogueProfile? ScriptProfile()
    {
        if (_scriptProfile != null || _scriptProfileFailed || _scriptProfileSource == null) return _scriptProfile;
        try { _scriptProfile = _scriptProfileSource(); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException or ArgumentException) { _scriptProfileFailed = true; }
        return _scriptProfile;
    }

    public int ScriptVariable(IntVariableScope scope, int index, int map = -1, int sid = -1) => scope switch
    {
        IntVariableScope.GameGlobal => GlobalValue(index),
        // The ported well repair (aswell use_skill_on_p_proc) is saved as SavedArroyoQuests.WellRepaired; its MVAR 4 = 1 reads from it.
        IntVariableScope.Map => _scriptMapVars.TryGetValue((map, index), out int m) ? m
            : map == ArroyoQuestProfile.VillageMap && index == ArroyoQuestProfile.WellMapVariable && WellRepaired ? 1
            : _areas[map].Map.Prefix.GlobalVariables.ElementAtOrDefault(index),
        _ => ToxicElevatorLocal(map, sid, index) ?? LocalBlock(map, sid)?.ElementAtOrDefault(index) ?? 0,
    };
    private int GlobalValue(int index)
    {
        if (index == KlamathElevatorProfile.PowerGlobal) return ToxicElevatorPowered ? 1 : 0;
        if (ToxicGooGlobal(index) is int goo) return goo;
        if (RadAwayAddictionGlobal(index) is int addicted) return addicted;
        if (_scriptGlobals.TryGetValue(index, out int v)) return v;
        if (_arroyoGlobals is { } g)
        {
            if (index == 0) return g.Karma;
            if (index == 47) return g.ArroyoReputation;
            if (index is >= 37 and <= 45) return index == g.KarmaTierGlobal ? 1 : 0;
        }
        return ScriptProfile()?.GlobalDefaults.GetValueOrDefault(index) ?? 0;
    }
    private int[]? LocalBlock(int map, int sid)
    {
        if (_scriptLocals.TryGetValue((map, sid), out var saved)) return saved;
        if (sid == KlamathSmiley.TownSid && SmileyTownActor(map) != null) return new int[KlamathSmiley.LocalCount];
        if (!_areas.TryGetValue(map, out var area)) return null;
        MapScript? script = area.Map.FindScript(sid);
        // A MAP never visited stores no block (offset -1, count 0): CE allocates scripts.lst's declared locals, all zero.
        if (script is { LocalVariablesOffset: -1, LocalVariablesCount: 0 })
            return area.Map.FindScriptBinding(sid) is { } binding && ScriptProfile()?.DeclaredLocals(binding.Index) is int count and >= 0 and <= 64
                ? new int[count] : null;
        if (script == null || script.LocalVariablesCount < 0 || script.LocalVariablesOffset < 0
            || script.LocalVariablesOffset + script.LocalVariablesCount > area.Map.Prefix.LocalVariables.Length) return null;
        return area.Map.Prefix.LocalVariables.Skip(script.LocalVariablesOffset).Take(script.LocalVariablesCount).ToArray();
    }

    private (MapObject Npc, IntProgram Program)? ScriptedNpc(string key)
    {
        if (ScriptProfile() is not { } profile) return null;
        if (SulikAwayFromHome(CurrentMap, key)) return null;
        if (CurrentMap == PrologueWorldMap.Mall && CompanionActor(CurrentMap, key) is { } follower
            && SulikDialogueActor(CurrentMap, follower) && profile.Program(KlamathSulik.Program) is { } sulik)
            return (follower, sulik);
        if (key == KlamathSmiley.TownKey && SmileyTownActor(CurrentMap) is { } townSmiley
            && profile.Program(KlamathSmiley.Program) is { } smiley) return (townSmiley, smiley);
        MapObject? npc = Current.Map.FindObject(key);
        if (npc == null || npc.Header.Pid >> 24 != 1 || npc.Header.Sid == -1) return null;
        if (IsCaveSmiley(CurrentMap, npc) && SmileyRescued && _smileyPosition == null) return null;
        if (CanyonTorrHidden(CurrentMap, npc)) return null;
        var binding = Current.Map.FindScriptBinding(npc.Header.Sid);
        return binding != null && profile.Program(binding.Program.Path) is { } program && binding.Program.Sha256 == program.Source.Sha256 ? (npc, program) : null;
    }
    /// <summary>The NPC's dialogue runs on its audited INT (Morlis, Nagor, Mynoc in this profile).</summary>
    public bool HasScriptedDialogue(string npcKey) => ScriptedNpc(npcKey) != null;
    public ScriptTalkView? ActiveScriptTalk => _talk?.View();

    public ScriptTalkStatus CanBeginScriptTalk(string npcKey, bool moving)
    {
        if (_talk != null) return ScriptTalkStatus.AlreadyTalking;
        if (moving) return ScriptTalkStatus.Busy;
        if (InCombat) return ScriptTalkStatus.InCombat;
        if (_scriptProfileSource == null) return ScriptTalkStatus.NoScript;
        if (ScriptProfile() == null) return ScriptTalkStatus.UnverifiedSource;
        if (ScriptedNpc(npcKey) == null) return ScriptTalkStatus.NoScript;
        return _defeated.ContainsKey((CurrentMap, npcKey)) ? ScriptTalkStatus.Dead : ScriptTalkStatus.Ready;
    }

    /// <summary>Runs talk_p_proc. Effects stay staged until the script halts; an unsupported opcode discards them all.</summary>
    public ScriptTalkView? BeginScriptTalk(string npcKey, bool moving)
    {
        if (CanBeginScriptTalk(npcKey, moving) != ScriptTalkStatus.Ready) return null;
        var (npc, program) = ScriptedNpc(npcKey)!.Value;
        if (program.Source.Path == ScriptDialogueProfile.ElderProgram) SeedElderFromLegacy(npc);
        if (program.Source.Path == ScriptDialogueProfile.JordanProgram) SeedJordanFromLegacy(npc);
        UpdateMorlisFlintWatch();
        var talk = new ScriptTalk(this, ScriptProfile()!, npc, program);
        _talk = talk;
        talk.Machine.Start("talk_p_proc");
        return Settle(talk);
    }

    /// <summary>
    /// The Elder's detached consultation (saves v10–v14) recorded her ahelder.int locals 0–9 and the globals it wrote
    /// (531, 452): the first talk through her own script starts from them, so nothing said there is said again. Items its
    /// receipt delivered or left pending stay on that ledger (LVAR 7 = 1 keeps Node015 from running twice).
    /// </summary>
    private void SeedElderFromLegacy(MapObject elder)
    {
        if (_scriptLocals.ContainsKey((CurrentMap, elder.Header.Sid))) return;
        ScriptStateSnapshot? legacy = (ElderQuestState?.Scripts) ?? ElderState?.Scripts;
        if (legacy == null) return;
        foreach (var block in legacy.Blocks)
        {
            if (block.Indices == null || block.Values == null || block.Indices.Length != block.Values.Length) throw new InvalidDataException("Legacy Elder state is malformed.");
            if (block.Scope == ScriptVariableScope.ScriptLocal)
            {
                int[] locals = LocalBlock(CurrentMap, elder.Header.Sid)?.ToArray() ?? throw new InvalidDataException("Elder locals unavailable.");
                for (int i = 0; i < block.Indices.Length; i++)
                    if (block.Indices[i] >= 0 && block.Indices[i] < locals.Length) locals[block.Indices[i]] = block.Values[i];
                _scriptLocals[(CurrentMap, elder.Header.Sid)] = locals;
            }
            else if (block.Scope == ScriptVariableScope.GameGlobal)
                for (int i = 0; i < block.Indices.Length; i++) _scriptGlobals.TryAdd(block.Indices[i], block.Values[i]);
        }
        TempleRevision++;
    }
    /// <summary>
    /// Jordan's training through the ported talk (<see cref="TrainWithJordan"/>, saved as SavedArroyoQuests.JordanTrained,
    /// which keeps its +10 Melee) set no script local: his own talk_p_proc starts from LVAR 7 = 1, so Node003 never runs twice.
    /// </summary>
    private void SeedJordanFromLegacy(MapObject jordan)
    {
        if (!LegacyJordanTrained) return;
        int[] locals = LocalBlock(CurrentMap, jordan.Header.Sid)?.ToArray() ?? throw new InvalidDataException("Jordan's locals unavailable.");
        if (locals.Length <= ArroyoQuestProfile.JordanTrainedLocal || locals[ArroyoQuestProfile.JordanTrainedLocal] != 0) return;
        locals[ArroyoQuestProfile.JordanTrainedLocal] = 1;
        _scriptLocals[(CurrentMap, jordan.Header.Sid)] = locals;
        TempleRevision++;
    }
    /// <summary>A script's dialogue_system_enter: the NPC's talk opens as a click would open it (null when it cannot).</summary>
    internal ScriptTalkView? BeginDialogueRequest(string npcKey) => BeginScriptTalk(npcKey, false);
    public ScriptTalkView? ChooseScriptTalk(int index)
    {
        if (_talk is not { } talk) return null;
        talk.ClearBarterRequest();
        talk.Machine.Choose(index);
        return Settle(talk);
    }
    /// <summary>Leaving mid-conversation (Esc) discards everything the conversation staged.</summary>
    public void AbandonScriptTalk() => _talk = null;

    private ScriptTalkView Settle(ScriptTalk talk)
    {
        var view = talk.View();
        if (talk.Machine.Stop == IntDialogueStop.Halted)
        {
            _talk = null;
            string? problem = talk.Commit();
            if (problem != null) return view with { Stop = IntDialogueStop.Unsupported, Problem = problem };
            // load_map (CE mapSetTransition): the transition waits for the script; it runs once the talk has ended.
            if (talk.MapLoad is { } load)
            {
                ActorLocation? start = load.Map == KlamathMerchants.GrazingMap && load.Param == KlamathMerchants.GrazingStartParam
                    ? ScriptProfile()?.GrazingStart : null;
                return view with { MapLoad = LoadMapFromScript(load.Map, start).Status };
            }
        }
        else if (talk.Machine.Stop == IntDialogueStop.Unsupported) _talk = null;
        return view;
    }

    // Each script instance's own globals (store_global): CE keeps them while the map's scripts stay loaded — not in the
    // save, reset when the map is left or a game is loaded, as CE reloads the scripts then.
    private readonly Dictionary<(int Map, int Sid), IReadOnlyList<IntValue>> _programGlobals = new();
    private void ResetScriptWorld()
    {
        _programGlobals.Clear();
        _talk = null; _cameronGreetingRequest = null; _scriptGlobals.Clear(); _scriptMapVars.Clear(); _scriptLocals.Clear(); _npcReceived.Clear(); _knownAreas.Clear();
        _scriptExperience = 0; _scriptSkillPoints = new int[CharacterSkill.Count];
        ResetSpawnedCritters(); _scriptHidden.Clear(); _signShown.Clear(); _scriptAttackers.Clear();
        _grazingTorrTimer = null; _grazingDuntonScampers.Clear();
        _smileyPosition = null; _smileySkinning = false; _smileyLines.Clear(); _scriptFloats.Clear();
        _ratCollapse = null; _ratRubble = Array.Empty<MapObject>(); _ratCollapseLines.Clear();
        // The boxes' restock and the goods talks moved belong to this script world (their box locals are cleared above).
        foreach (var area in _areas.Values) area.Items.ClearKlamathMerchantState();
    }
    private SavedScriptWorld? CaptureScriptWorld()
    {
        var granted = new List<SavedScriptItem>(); var taken = new List<SavedScriptTaken>();
        foreach (var area in Areas)
        {
            int map = area.Map.Prefix.Header.MapIndex;
            foreach (var (owner, pid, quantity, created, key) in area.Items.ScriptGrantRows())
                granted.Add(new(map, owner, pid, quantity, created, owner.StartsWith(ItemTransferSession.SpawnOwnerPrefix, StringComparison.Ordinal)
                    || !created && area.Items.OwnerInventoryItem(owner, pid)?.Key != key ? key : null));
            if (area.Items.CaptureScriptTaken() is { Length: > 0 } rows) taken.Add(new(map, rows));
        }
        if (_scriptGlobals.Count == 0 && _scriptMapVars.Count == 0 && _scriptLocals.Count == 0 && granted.Count == 0 && taken.Count == 0
            && _npcReceived.Count == 0 && _scriptExperience == 0 && _scriptSkillPoints.All(p => p == 0) && _knownAreas.Count == 0 && _spawnedCritters.Count == 0
            && _scriptHidden.Count == 0 && _brahminDung.Count == 0 && Areas.All(a => a.Items.CaptureBoxStock().Length == 0 && a.Items.CaptureMovedInventories().Length == 0
                && a.Items.CaptureDestroyedGoods().Length == 0 && a.Items.CaptureBoxStock(merchantWeapons: true).Length == 0
                && a.Items.CaptureMerchantBoxRecipients().Length == 0)) return null;
        string fingerprint = ScriptProfile()?.Fingerprint ?? (Areas.Any(area => IsRpuBarterMap(area.Map)) ? RpuBarterCheckpointProfile : "");
        return new(fingerprint, _scriptGlobals.OrderBy(p => p.Key).Select(p => new SavedScriptVar(p.Key, p.Value)).ToArray(),
            _scriptMapVars.OrderBy(p => p.Key).Select(p => new SavedScriptMapVar(p.Key.Map, p.Key.Index, p.Value)).ToArray(),
            _scriptLocals.OrderBy(p => p.Key).Select(p => new SavedScriptLocals(p.Key.Map, p.Key.Sid, p.Value.ToArray())).ToArray(),
            granted.OrderBy(g => g.Map).ThenBy(g => g.Npc, StringComparer.Ordinal).ThenBy(g => g.Pid).ThenBy(g => g.Created).ToArray(), taken.ToArray(),
            _npcReceived.OrderBy(p => p.Key.Map).ThenBy(p => p.Key.Npc, StringComparer.Ordinal).ThenBy(p => p.Key.Pid)
                .Select(p => new SavedNpcReceived(p.Key.Map, p.Key.Npc, p.Key.Pid, p.Value)).ToArray(),
            _scriptExperience, _scriptSkillPoints.ToArray(), _knownAreas.OrderBy(a => a).ToArray()) { Critters = CaptureSpawnedCritters(), Hidden = CaptureHiddenObjects(), Stock = CaptureBoxStock() is { Length: > 0 } stock ? stock : null,
                MovedInventories = CaptureMovedInventories() is { Length: > 0 } moved ? moved : null,
                Destroyed = CaptureDestroyedGoods() is { Length: > 0 } destroyed ? destroyed : null,
                MerchantWeapons = CaptureMerchantWeapons() is { Length: > 0 } weapons ? weapons : null,
                MerchantBoxRecipients = CaptureMerchantBoxRecipients() is { Length: > 0 } recipients ? recipients : null,
                TorrTimer = _grazingTorrTimer, SmileyPosition = _smileyPosition, SmileySkinning = _smileySkinning, RatCollapse = _ratCollapse,
                Dung = CaptureBrahminDung() };
    }
    private static string CreatedKey(int map, MapObject npc, int pid) => $"grant:script:{map}:{npc.Key}:{pid}";
    // Early: variables, XP and skill points (the level and HP bounds read them). Items wait for the area ledgers.
    private void RestoreScriptState(SavedScriptWorld? saved)
    {
        ResetScriptWorld();
        if (saved == null) { RestoreHiddenObjects(null); return; }
        if (saved.Profile == RpuBarterCheckpointProfile)
        {
            ValidateRpuBarterCheckpoint(saved);
            return;
        }
        if (ScriptProfile() is not { } profile || !profile.MatchesCheckpoint(saved.Profile))
            throw new InvalidDataException("Checkpoint dialogue-script state requires the verified dialogue profile.");
        if (saved.Globals == null || saved.MapVariables == null || saved.Locals == null || saved.Granted == null || saved.Taken == null || saved.Received == null
            || saved.SkillPoints is not { Length: CharacterSkill.Count } points || points.Any(p => p is < 0 or > 300) || saved.Experience is < 0 or > 100000
            || saved.KnownAreas == null || saved.KnownAreas.Distinct().Count() != saved.KnownAreas.Length)
            throw new InvalidDataException("Checkpoint dialogue-script state is malformed.");
        foreach (var g in saved.Globals) if (!_scriptGlobals.TryAdd(g.Index, g.Value) || g.Index < 0) throw new InvalidDataException("Duplicate script global.");
        foreach (var m in saved.MapVariables)
            if (!_areas.TryGetValue(m.Map, out var area) || m.Index < 0 || m.Index >= area.Map.Prefix.GlobalVariables.Length || !_scriptMapVars.TryAdd((m.Map, m.Index), m.Value))
                throw new InvalidDataException("Checkpoint map variable is outside its map.");
        foreach (var l in saved.Locals)
            if (l.Values == null || LocalBlock(l.Map, l.Sid) is not { } block || block.Length != l.Values.Length || !_scriptLocals.TryAdd((l.Map, l.Sid), l.Values.ToArray()))
                throw new InvalidDataException("Checkpoint script locals do not match their MAP script.");
        foreach (var r in saved.Received)
            if (r.Npc == null || r.Quantity <= 0 || !_npcReceived.TryAdd((r.Map, r.Npc, r.Pid), r.Quantity)) throw new InvalidDataException("Checkpoint NPC item row is invalid.");
        _scriptExperience = saved.Experience; _scriptSkillPoints = points.ToArray();
        foreach (int a in saved.KnownAreas) _knownAreas.Add(a);
        RestoreSpawnedCritters(saved.Critters);
        RestoreHiddenObjects(saved.Hidden);
        if (saved.SmileySkinning && (SmileyTownActor(PrologueWorldMap.Downtown) == null
            || LocalBlock(PrologueWorldMap.Downtown, KlamathSmiley.TownSid)?.ElementAtOrDefault(6) != 1))
            throw new InvalidDataException("Checkpoint Gecko Skinning lesson was not available.");
        _smileySkinning = saved.SmileySkinning;
    }
    private void RestoreScriptItems(SavedScriptWorld? saved)
    {
        if (saved == null) return;
        RestoreBoxStock(saved.Stock);
        RestoreMovedInventories(saved.MovedInventories);
        foreach (var g in saved.Granted)
        {
            if (g.Npc?.StartsWith(ItemTransferSession.SpawnOwnerPrefix, StringComparison.Ordinal) == true)
            {
                // A MAP script's floor item (argarden's herbs): the grant alone; its ground rows follow with the area.
                if (g.Key == null || !_areas.TryGetValue(g.Map, out var floor) || g.Npc != ItemTransferSession.SpawnOwnerPrefix + g.Map || g.Quantity <= 0
                    || g.Key != $"grant:script:{g.Map}:spawn:{g.Pid}" || ItemPrototype(g.Map, g.Pid) is not { Type: 0 } floorProto)
                    throw new InvalidDataException("Checkpoint script floor item is invalid.");
                floor.Items.SpawnScriptItem(SpawnedItem(g.Key, g.Map, floorProto), floorProto, g.Quantity, null);
                continue;
            }
            // A Klamath box (KLA-001 4b) hands over the units its restock created, as a created grant.
            if (g.Npc == null || g.Quantity <= 0 || !_areas.TryGetValue(g.Map, out var area)
                || area.Map.AllObjects.FirstOrDefault(o => o.Key == g.Npc && (o.Header.Pid >> 24 == 1
                    || g.Created && o.Header.Pid >> 24 == 0 && RestockOf(area.Map, o) != null
                    // KLA-001 slice 35: scripted scenery that created the item (the Mall's Highwayman).
                    || g.Created && o.Header.Pid >> 24 == 2 && o.Header.Sid >= 0)) is not { } npc
                || ItemPrototype(g.Map, g.Pid) is not { Type: 0 } proto)
                throw new InvalidDataException("Checkpoint script grant has no source NPC or item prototype.");
            if (g.Created && g.Key != null) throw new InvalidDataException("Checkpoint created NPC item has an original source key.");
            MapObject source = g.Created ? CreatedItem(g.Map, npc, proto) : (g.Key == null
                ? area.Items.OwnerInventoryItem(npc.Key, g.Pid)
                : npc.Inventory.FirstOrDefault(row => row.Object.Key == g.Key && row.Object.Header.Pid == g.Pid)?.Object)
                ?? throw new InvalidDataException("Checkpoint script grant names an item the NPC never had.");
            area.Items.GrantScriptItem(npc.Key, source, proto, g.Quantity);
        }
        foreach (var t in saved.Taken)
        {
            if (!_areas.TryGetValue(t.Map, out var area) || t.Rows is not { Length: > 0 }) throw new InvalidDataException("Checkpoint script-taken rows are invalid.");
            area.Items.RestoreScriptTaken(t.Rows);
        }
        RestoreDestroyedGoods(saved.Destroyed);
    }
    internal static MapObject SpawnedItem(string key, int map, Prototype proto) => new(key, -1, 0, 0, 0,
        new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, proto.Fid, 0, 0, proto.Pid, 0, 0, 0, 0, -1, -1),
        0, 0, 0, proto.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
    private static MapObject CreatedItem(int map, MapObject npc, Prototype proto) => new(CreatedKey(map, npc, proto.Pid), -1, 0, 0, npc.ContainerElevation,
        new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, proto.Fid, 0, npc.Header.Elevation, proto.Pid, 0, 0, 0, 0, -1, -1),
        0, 0, 0, proto.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());

    /// <summary>One conversation: the machine plus everything it staged, applied only by <see cref="Commit"/>.</summary>
    private sealed class ScriptTalk : IIntScriptHost
    {
        private readonly WorldSession _world;
        private readonly ScriptDialogueProfile _profile;
        private readonly MapObject _npc;
        private readonly int _map;
        private readonly int _scriptMap;
        public IntDialogueMachine Machine { get; }
        private readonly Dictionary<int, int> _globals = new();
        private readonly Dictionary<int, int> _mapVars = new();
        private int[]? _locals;
        private readonly Dictionary<int, int> _dudeDelta = new(), _npcDelta = new();
        private readonly List<(int Pid, IntObjectKind? From)> _limbo = new();
        private readonly List<(int Pid, IntObjectKind? From, IntObjectKind To)> _moves = new();
        private int _xp, _ticks; private readonly int[] _skills = new int[CharacterSkill.Count];
        private bool _startTorrDiversion;
        private readonly HashSet<int> _areas = new();
        private readonly List<string> _lines = new();
        private readonly bool _sulik;
        private bool? _sulikPartyChange;
        private bool _sulikRecruitmentPending;
        private int? _sulikTeam;
        // Node1001: critter_heal on Sulik (immediate) and his use_obj_on_obj on himself (applied with the talk).
        private int _sulikHealed;
        private SulikItemUse? _sulikItemUse;
        private bool _startSmileyEscort, _teachGeckoSkinning, _yellowJoinsDude;
        private readonly bool _yellow;
        public ScriptTalk(WorldSession world, ScriptDialogueProfile profile, MapObject npc, IntProgram program, int skill = -1,
            bool sourceIsDude = true, bool merchantDeath = false, int? map = null)
        {
            _world = world; _profile = profile; _npc = npc; _map = map ?? world.CurrentMap; SkillBeingUsed = skill;
            SourceIsDude = sourceIsDude;
            _merchantDeath = merchantDeath;
            _sulik = KlamathSulik.Verified(program) && world.SulikDialogueActor(_map, npc);
            _scriptMap = _sulik ? PrologueWorldMap.Downtown : _map;
            _trailing = ScriptDialogueProfile.TrailingLocals.Contains(program.Source.Sha256);
            _yellow = KlamathFollowers.IsVerifiedYellow(program);
            Machine = new IntDialogueMachine(program, this, world._programGlobals.GetValueOrDefault((_scriptMap, npc.Header.Sid)));
        }
        public bool AllowsBarter(string npcKey) => _map == _world.CurrentMap && _npc.Key == npcKey && _dudeDelta.Count == 0 && _npcDelta.Count == 0;
        public int BarterReaction => Variable(IntVariableScope.ScriptLocal, 0);
        public int SkillBeingUsed { get; }
        public bool SourceIsDude { get; }
        public int? UsedItemPid { get; init; }
        public bool Overridden { get; private set; }
        public void Override() => Overridden = true;
        public string[] Lines => _lines.Concat(Machine.Transcript).ToArray();
        public ScriptTalkView View() => new(Machine.Stop, Machine.Speaker ?? NpcName, Machine.Reply,
            Machine.Options.Select(o => o.Text).ToArray(), _lines.Concat(Machine.Transcript).Distinct().ToArray(),
            Machine.Stop == IntDialogueStop.Unsupported ? $"{Machine.UnsupportedReason} (0x{Machine.UnsupportedOpcode:X4} @ {Machine.UnsupportedOffset})" : null,
            Machine.Stop is IntDialogueStop.AwaitingChoice or IntDialogueStop.AwaitingMessage ? Machine.ReplyMessage : -1)
            { OptionReactions = Machine.Options.Select(o => o.Reaction).ToArray(), OptionProcedures = Machine.Options.Select(o => o.Procedure).ToArray(),
              OptionProcedureNames = Machine.Options.Select(o => Machine.ProcedureName(o.Procedure)).ToArray(),
              HeadReaction = Machine.HeadReaction, BarterRequest = BarterRequest,
              SpeakerKey = _npc.Key, Floats = Machine.Floats.ToArray() };

        // KLA-001 (Klamath merchants). The barter box a talk may name: the exported variable the box's own script sets to
        // self_obj (kibbox/kisbox/kidbox start and map_enter_p_proc), present only when that box is on this MAP.
        public int? BarterRequest { get; private set; }
        /// <summary>A new choice starts a new option procedure: an earlier barter request was the previous node's.</summary>
        public void ClearBarterRequest() => BarterRequest = null;
        public (int Tile, int Elevation)? DudeMove { get; private set; }
        public (int Map, int Param)? MapLoad { get; private set; }
        /// <summary>The talk ran move_obj_inven_to_obj(self_obj, box): on commit the merchant's own goods go to its box.</summary>
        public bool InventoryToBox { get; private set; }
        private readonly bool _merchantDeath;
        private bool _inventoryFromBox;
        public int StatRoll(IntObjectKind who, int stat, int modifier) =>
            Random(1, 10) <= CritterStat(who, stat) + modifier ? (int)SkillRollOutcome.Success : (int)SkillRollOutcome.Failure;
        public int Elevation(IntObjectKind who) => who == IntObjectKind.Dude ? (DudeMove?.Elevation ?? _world.Location.Elevation)
            : _world.EffectiveObject(_map, _npc).Header.Elevation;
        public int MoveTo(IntObjectKind who, int tile, int elevation)
        {
            // Sajag's room (Node950): the dude sleeps where the script puts him, on the elevation he is on (CE opMoveTo does
            // not change gElevation for the dude). Other actors and elevations stay outside the subset.
            if (who != IntObjectKind.Dude || elevation != _world.Location.Elevation || _map != _world.CurrentMap
                || !_world.Current.Travel.CanArrive(_world.Location with { Hex = tile }))
                throw new InvalidDataException("move_to outside the dude's own elevation.");
            DudeMove = (tile, elevation); return tile;
        }
        public void LoadMap(IntValue map, int param)
        {
            if (map.Object != null || map.Text != null || map.Number <= 0 || map.Number == _map || MapLoad != null)
                throw new InvalidDataException("load_map outside the subset (map index only, once per talk).");
            MapLoad = (map.Number, param);
            SetVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal, param);
        }
        public IntValue External(string name)
        {
            if (KlamathMerchants.Box(_world._areas[_map].Map, name) is not { } box)
                throw new InvalidDataException($"External variable {name} does not exist.");
            return new(0, null, new IntObject(IntObjectKind.Container, box.Header.Pid, Serial: box.Header.Sid));
        }
        public void MoveInventory(IntObject from, IntObject to)
        {
            // Barter reads both holders during conversation. On death only the first receiver claims a shared box.
            bool pair = from.Kind == IntObjectKind.Container && to.Kind == IntObjectKind.Self
                || from.Kind == IntObjectKind.Self && to.Kind == IntObjectKind.Container;
            var box = from.Kind == IntObjectKind.Container ? from : to;
            if (!pair)
                throw new InvalidDataException("move_obj_inven_to_obj outside the merchant box swap.");
            if (!_world._areas[_map].Map.AllObjects.Any(o => o.Header.Sid == box.Serial && o.Header.Pid == box.Pid))
                throw new InvalidDataException("move_obj_inven_to_obj names an unknown box.");
            if (from.Kind == IntObjectKind.Self) InventoryToBox = true;
            else if (_merchantDeath) _inventoryFromBox = true;
        }
        public void RequestBarter(int modifier) => BarterRequest = modifier;
        public int Tile(IntObjectKind who) => who == IntObjectKind.Dude ? (DudeMove?.Tile ?? _world.Location.Hex)
            : _world.EffectiveObject(_map, _npc).Header.Tile;
        // CE marks a map's entrance when the map loads (mapLoad -> wmMapMarkMapEntranceState); entering it here is the same.
        public int MapKnown(int map) => _world._enteredMaps.Contains(map) ? 1 : 0;

        public int Variable(IntVariableScope scope, int index) => scope switch
        {
            IntVariableScope.GameGlobal => _globals.TryGetValue(index, out int g) ? g : _world.GlobalValue(index),
            IntVariableScope.Map => _mapVars.TryGetValue(index, out int m) ? m
                : index >= 0 && index < _world._areas[_map].Map.Prefix.GlobalVariables.Length ? _world.ScriptVariable(IntVariableScope.Map, index, _map)
                : throw new InvalidDataException("Map variable outside the MAP block."),
            _ => Locals() is { } l && index >= 0 && index < l.Length ? l[index]
                : Locals() is { } t && index >= t.Length && index < 64 && _trailing ? -1 // past the MAP pool (see TrailingLocals)
                : throw new InvalidDataException("Script local outside its block."),
        };
        private readonly bool _trailing;
        private int[]? Locals() => _locals ??= _world.ScriptLocalBlock(_scriptMap, _npc)?.ToArray();
        public void SetVariable(IntVariableScope scope, int index, int value)
        {
            if (scope == IntVariableScope.GameGlobal) { if (index < 0) throw new InvalidDataException("Negative GVAR."); _globals[index] = value; }
            else if (scope == IntVariableScope.Map) { Variable(scope, index); _mapVars[index] = value; }
            else if (Locals() is { } t && index >= t.Length && index < 64 && _trailing) { } // mapSetLocalVar out of range: dropped
            else { Variable(scope, index); _locals![index] = value; }
        }
        public int CritterStat(IntObjectKind who, int stat)
        {
            if (who == IntObjectKind.Dude)
            {
                var sheet = _world.Sheet;
                if (stat is >= 0 and <= 6) return sheet.Effective.ToArray()[stat];
                return stat switch
                {
                    7 => _world.MaxHitPoints, 8 => sheet.MaxActionPoints, 33 => sheet.Age, 34 => sheet.Gender,
                    35 => Math.Min(_world.MaxHitPoints, _world.HitPoints + _healed),
                    _ => throw new InvalidDataException($"Dude stat {stat} outside the dialogue subset."),
                };
            }
            var critter = NpcData();
            if (stat is >= 0 and <= 6 || stat == 34) return critter.BaseStat(stat) + critter.BonusStat(stat);
            if (_sulik && stat is 7 or 35)
            {
                int max = DerivedCombatStats.FromCritter(critter).MaxHitPoints;
                return stat == 7 ? max : Math.Min(max, _world.EffectiveObject(_map, _npc).State.GetValueOrDefault("hp", max) + _sulikHealed);
            }
            throw new InvalidDataException($"NPC stat {stat} outside the dialogue subset.");
        }
        public int KillType(IntObjectKind who) => who == IntObjectKind.Self ? NpcData().KillType
            : throw new InvalidDataException("critter_kill_type outside self_obj.");
        private CritterPrototypeData NpcData() => _world._areas[_npc.Key == KlamathSmiley.TownKey ? PrologueWorldMap.ToxicCaves : _scriptMap]
            .Map.Prototypes.FirstOrDefault(p => p.Pid == _npc.Header.Pid) is { } p
            ? CritterPrototypeData.Read(p) : throw new InvalidDataException("NPC prototype unavailable.");
        public int Skill(IntObjectKind who, int skill)
        {
            if (who != IntObjectKind.Dude)
            {
                // CE skillGetValue for a critter without a sheet: default + multiplier * (stat1 + stat2) + the PRO's skill points.
                return KlamathSulikHealing.SkillValue(NpcData(), skill);
            }
            int points = _skills[skill];
            var sheet = _world.Sheet;
            return points == 0 ? sheet.Skill(skill) : sheet.WithScriptSkillPoints(sheet.ScriptSkillPoints.Select((p, i) => p + (i == skill ? points : 0)).ToArray()).Skill(skill);
        }
        public int HasTrait(int type, IntObjectKind who, int trait)
        {
            if (_sulik && who == IntObjectKind.Self && type == 1 && trait == 6)
                return _sulikTeam ?? _world.CompanionAt(_map, _npc.Key)?.Equipment.SulikTeam ?? KlamathSulik.TownTeam;
            if (who != IntObjectKind.Dude) throw new InvalidDataException("NPC traits are outside the dialogue subset.");
            if (type == 2) return trait is >= 0 and <= 15 && _world.Character.Has((CharacterTrait)trait) ? 1 : 0;
            if (type == 0) return _world.Perks.Rank(trait);
            throw new InvalidDataException($"has_trait type {type} outside the dialogue subset.");
        }
        public int CurrentTown() => _sulik ? PrologueWorldMap.KlamathArea : throw new InvalidDataException("current_town outside the dialogue subset.");
        private bool SulikRegistered => _world.CompanionAt(_map, _npc.Key) != null;
        private bool SulikWasActive => SulikRegistered && !_world.SulikWaiting(_map, _npc.Key);
        private bool SulikInParty => _sulikPartyChange ?? SulikWasActive;
        // CE metarule 16 (_getPartyMemberCount): the dude and his party; in Sulik's own talk, the change it is making.
        public int PartyCount() => _sulik ? _world.PartyMembers().Count + 1 - (SulikWasActive ? 1 : 0) + (SulikInParty ? 1 : 0)
            : _world.PartyMembers().Count + 1;
        public IntObject? PartyMember(int pid)
        {
            if (!_sulik) throw new InvalidDataException("party_member_obj outside the dialogue subset.");
            return pid == _npc.Header.Pid && SulikInParty
                ? new(IntObjectKind.Self) : null;
        }
        // KLA-001 slice 34: obj_pid of the item a use_obj_on_p_proc runs with (obj_being_used_with) is that item's PID.
        public int ObjectPid(IntObject obj) => _sulik && obj.Kind == IntObjectKind.Self ? _npc.Header.Pid
            : UsedItemPid != null && obj is { Kind: IntObjectKind.Item, Holder: IntObjectKind.Dude } ? obj.Pid
            : throw new InvalidDataException("obj_pid outside Sulik's dialogue.");
        public int CritterState(IntObjectKind who) => _sulik && who == IntObjectKind.Self
            ? (_world.IsDefeated(_map, _npc.Key) ? 1 : 0) : throw new InvalidDataException("critter_state outside the dialogue subset.");
        public int SetCritterTrait(IntObjectKind who, int type, int trait, int value)
        {
            if (who == IntObjectKind.Self && type == 1 && trait == 6 && value == 0 && _world.IsCaveSmiley(_map, _npc)
                && Variable(IntVariableScope.ScriptLocal, KlamathSmiley.Following) == 1 && !_world.SmileyRescued)
            {
                _startSmileyEscort = true;
                return value;
            }
            // Yellow's Node002 (@6964): LVAR 7 = 1, then critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_TEAM_NUM, 0).
            if (who == IntObjectKind.Self && type == 1 && trait == 6 && value == 0 && _map == PrologueWorldMap.Downtown
                && _yellow && Variable(IntVariableScope.ScriptLocal, KlamathFollowers.YellowFed) == 1)
            {
                _yellowJoinsDude = true;
                return value;
            }
            if (who == IntObjectKind.Dude && type == 0 && trait == Perk.GeckoSkinning && value == 1 && _npc.Key == KlamathSmiley.TownKey)
            {
                _teachGeckoSkinning = true;
                return value;
            }
            if (!_sulik || who != IntObjectKind.Self || type != 1 || trait != 6
                || value != 0 && (SulikInParty || value != KlamathSulik.TownTeam || Variable(IntVariableScope.ScriptLocal, 13) != value))
                throw new InvalidDataException("critter_add_trait outside Sulik's verified party dialogue.");
            _sulikTeam = value;
            return value;
        }
        public void AddPartyMember(IntObjectKind who)
        {
            if (!_sulik || who != IntObjectKind.Self || _sulikTeam != 0
                || Variable(IntVariableScope.GameGlobal, KlamathSulik.DebtGlobal) != 1
                || Variable(IntVariableScope.ScriptLocal, KlamathSulik.PartyLocal) <= 0
                || Variable(IntVariableScope.ScriptLocal, KlamathSulik.WaitingLocal) != 0)
                throw new InvalidDataException("party_add outside Sulik's verified recruitment.");
            _sulikPartyChange = true;
            _sulikRecruitmentPending |= !SulikRegistered;
        }
        public void RemovePartyMember(IntObjectKind who)
        {
            // Node1002 writes game_time to LVAR 11 immediately before party_remove. Other removal paths are outside this slice.
            if (!_sulik || who != IntObjectKind.Self || !SulikInParty
                || Variable(IntVariableScope.ScriptLocal, KlamathSulik.WaitingLocal) != GameTime)
                throw new InvalidDataException("party_remove outside Sulik's verified wait order.");
            _sulikPartyChange = false;
        }
        public int Carrying(IntObjectKind who, int pid) => who == IntObjectKind.Dude
            ? _world.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity) + _dudeDelta.GetValueOrDefault(pid)
            // A companion Sulik carries his bag (the custody rows CMP-001 keeps for him).
            : _sulik && _world.SulikBagCount(_npc.Key, pid) is int bag ? bag + _npcDelta.GetValueOrDefault(pid)
            : _world._areas[_scriptMap].Items.OwnerRemaining(_npc.Key, pid) + _world._npcReceived.GetValueOrDefault((_scriptMap, _npc.Key, pid)) + _npcDelta.GetValueOrDefault(pid)
                + _world.PlantedQuantity(_map, _npc.Key, pid);
        public int RemoveItems(IntObjectKind who, int pid, int quantity)
        {
            int count = Math.Min(Math.Max(quantity, 0), Carrying(who, pid));
            var delta = who == IntObjectKind.Dude ? _dudeDelta : _npcDelta;
            delta[pid] = delta.GetValueOrDefault(pid) - count;
            for (int i = 0; i < count; i++) _limbo.Add((pid, who));
            return count;
        }
        public void AddItems(IntObjectKind who, IntObject item, int quantity)
        {
            // CE itemAdd(owner, object, quantity): an object fresh from create_object_sid becomes a stack of that quantity.
            if (item.Holder == null && _limbo.FindIndex(l => l.Pid == item.Pid && l.From == null) is int created and >= 0)
            {
                if (quantity <= 0 || quantity > 1000) throw new InvalidDataException("add_mult_objs_to_inven quantity outside the subset.");
                _limbo.RemoveAt(created);
                var target = who == IntObjectKind.Dude ? _dudeDelta : _npcDelta;
                target[item.Pid] = target.GetValueOrDefault(item.Pid) + quantity;
                for (int n = 0; n < quantity; n++) _moves.Add((item.Pid, null, who));
                return;
            }
            for (int n = 0; n < quantity; n++)
            {
                int index = _limbo.FindIndex(l => l.Pid == item.Pid);
                if (index < 0) throw new InvalidDataException("add_obj_to_inven of an item still held elsewhere.");
                var from = _limbo[index].From; _limbo.RemoveAt(index);
                var delta = who == IntObjectKind.Dude ? _dudeDelta : _npcDelta;
                delta[item.Pid] = delta.GetValueOrDefault(item.Pid) + 1;
                _moves.Add((item.Pid, from, who));
            }
        }
        public void DestroyItem(IntObject item) { } // removed units left in limbo are destroyed when the talk commits
        private const int CapsPid = 41;
        public int CapsTotal(IntObjectKind who) => who is IntObjectKind.Dude or IntObjectKind.Self ? Carrying(who, CapsPid)
            : throw new InvalidDataException("item_caps_total outside the dude and self_obj.");
        /// <summary>
        /// CE itemCapsAdjust on money carried directly (caps inside a carried container are outside the subset): a loss takes
        /// those units off (or nothing, -1, when they are short); a gain receives first the units another adjustment of this
        /// talk took off (so the Elder's own 152 caps reach the dude), the rest are new caps.
        /// </summary>
        public int AdjustCaps(IntObjectKind who, int amount)
        {
            if (who is not (IntObjectKind.Dude or IntObjectKind.Self) || Math.Abs((long)amount) > 100000) throw new InvalidDataException("item_caps_adjust outside the subset.");
            if (amount < 0) { if (CapsTotal(who) < -amount) return -1; RemoveItems(who, CapsPid, -amount); return 0; }
            var delta = who == IntObjectKind.Dude ? _dudeDelta : _npcDelta;
            for (int n = 0; n < amount; n++)
            {
                int index = _limbo.FindIndex(l => l.Pid == CapsPid && l.From != null && l.From != who);
                IntObjectKind? from = index >= 0 ? _limbo[index].From : null;
                if (index >= 0) _limbo.RemoveAt(index);
                delta[CapsPid] = delta.GetValueOrDefault(CapsPid) + 1;
                _moves.Add((CapsPid, from, who));
            }
            return 0;
        }
        public void CreateItem(int pid)
        {
            if (_world.ItemPrototype(_map, pid) is not { Type: 0 }) throw new InvalidDataException($"Created item PID {pid} has no item prototype.");
            _limbo.Add((pid, null));
        }
        public void GiveExperience(int amount) { if (amount < 0 || amount > 10000) throw new InvalidDataException("XP outside the dialogue subset."); _xp += amount; }
        public int RollVsSkill(IntObjectKind who, int skill, int modifier)
        {
            // CE skillRoll; criticals follow the project's first-day policy (none), as the lockpick preview. An NPC
            // (Slim's Barter roll, KLA-001) rolls its PRO skill the same way; with criticals off its critical chance is unused.
            var check = PercentileSkillCheck.Roll(Math.Clamp(Skill(who, skill), 0, 300), Math.Clamp(modifier, -300, 300),
                who == IntObjectKind.Dude ? _world.Sheet.CriticalChance : 0, false,
                () => _world.ScriptRandom(1, 100));
            return (int)check.Outcome;
        }
        public void AdvanceTime(int ticks) { if (ticks < 0 || ticks > 864000 * 30) throw new InvalidDataException("Time advance outside the dialogue subset."); _ticks += ticks; }
        public void AddTimer(IntObjectKind who, int ticks, int parameter)
        {
            if (who != IntObjectKind.Self || ticks != KlamathGrazing.ScamperDelay || parameter != KlamathGrazing.ScamperRun
                || _startTorrDiversion || !_world.CanStartTorrDiversion(_npc) || _world.GameTime + ticks * 2 >= CriticalRules.GameEndTicks
                || Variable(IntVariableScope.GameGlobal, KlamathGrazing.RustleQuest) != KlamathGrazing.Success
                || Variable(IntVariableScope.GameGlobal, KlamathGrazing.HerdStatus) != KlamathGrazing.HerdRustled
                || Variable(IntVariableScope.GameGlobal, KlamathGrazing.TorrMissing) != 1
                || Variable(IntVariableScope.GameGlobal, KlamathGrazing.RustlersLeaving) != 1)
                throw new InvalidDataException("add_timer_event outside Torr's verified Grazing diversion.");
            _startTorrDiversion = true;
        }
        public void ModifySkill(IntObjectKind who, int skill, int amount)
        {
            if (who != IntObjectKind.Dude || skill is < 0 or >= CharacterSkill.Count) throw new InvalidDataException("critter_mod_skill outside the dude.");
            int points = _world.Character.IsTagged(skill) ? amount / 2 : amount;
            if (_world._scriptSkillPoints[skill] + _skills[skill] + points < 0) throw new InvalidDataException("critter_mod_skill below the creation sheet.");
            _skills[skill] += points;
        }
        private int _healed, _poisonDelta;
        public int Poison(IntObjectKind who) => who == IntObjectKind.Dude ? _world.Poison.Add(_poisonDelta).Level
            : throw new InvalidDataException("NPC poison is outside the dialogue subset.");
        /// <summary>critterAdjustPoison: only a cure (negative amount, no resistance) is in the subset; a dose needs combat rules.</summary>
        public void AdjustPoison(IntObjectKind who, int amount)
        {
            if (who != IntObjectKind.Dude || amount > 0) throw new InvalidDataException("poison outside a cure of the dude.");
            _poisonDelta += amount;
        }
        /// <summary>critter_heal on the dude: HP rise up to the maximum (CE critterAdjustHitPoints).</summary>
        public void Heal(IntObjectKind who, int amount)
        {
            // Node1001's skill branch: critter_heal(self) on the recruited Sulik, up to his maximum (CritterStat reads it).
            if (_sulik && who == IntObjectKind.Self && amount >= 0 && SulikInParty) { _sulikHealed += amount; return; }
            if (who != IntObjectKind.Dude || amount < 0) throw new InvalidDataException("critter_heal outside healing the dude.");
            _healed = Math.Min(_world.MaxHitPoints - _world.HitPoints, _healed + amount);
        }
        /// <summary>Node1001's use_obj_on_obj(item, self): the recruited Sulik uses an item of his bag on himself, once a talk.</summary>
        public void UseItemOn(IntObject item, IntObjectKind target)
        {
            if (!_sulik || !SulikInParty || target != IntObjectKind.Self || item.Holder != IntObjectKind.Self || _sulikItemUse != null
                || _world.InCombat || Carrying(IntObjectKind.Self, item.Pid) <= 0)
                throw new InvalidDataException("use_obj_on_obj outside Sulik using his own item on himself.");
            int critical = KlamathSulikHealing.CriticalChance(NpcData());
            int skill = MedicalKits.For(item.Pid) is { } kit ? Skill(IntObjectKind.Self, kit.Skill) : 0;
            _sulikItemUse = _world.PlanSulikItemUse(_npc.Key, item.Pid, skill, critical, _world.ScriptRandom, _lines);
        }
        public int GameTime => (int)Math.Min(int.MaxValue, _world.GameTime + _ticks);
        public int CurrentMap => _map;
        public int Random(int min, int max) => max < min ? min : _world.ScriptRandom(min, max);
        public string Message(int list, int id) => _profile.Message(list, id);
        // CE opGetObjectName keeps the name in a static (_strName) that obj_name of a null object returns again.
        public string Name(IntObjectKind who) => _world.LastObjectName = who == IntObjectKind.Dude ? _world.Character.Name : NpcName;
        private string NpcName => _npc.Key == KlamathSmiley.TownKey && _world.SmileyCaveActor() is { } smiley
            ? _profile.CritterName(_world._areas[PrologueWorldMap.ToxicCaves].Map, smiley)
            : _profile.CritterName(_world._areas[_scriptMap].Map, _npc);
        public void Display(string text) => _lines.Add(text);
        public bool DialogueRequested { get; private set; }
        public void RequestDialogue() => DialogueRequested = true;
        /// <summary>A caught theft's pickup_p_proc may attack the thief (hcsulvan's second catch); elsewhere it stays unsupported.</summary>
        public bool AttackAllowed { get; init; }
        public bool AttackRequested { get; private set; }
        public void AttackComplex(IntObjectKind target)
        {
            if (!AttackAllowed || target != IntObjectKind.Dude) throw new InvalidDataException("attack_complex outside a caught theft's attack on the dude.");
            AttackRequested = true;
        }
        public void Float(IntObjectKind who, string text) { }
        // CE wmAreaVisitedState: 0 unknown, 1 known (mark_area_known MARK_STATE_KNOWN), 2 visited. Only "known" is staged here.
        public void MarkAreaKnown(int type, int area, int state)
        {
            if (type != 0 || state is < 0 or > 1) throw new InvalidDataException("mark_area_known outside town areas.");
            if (state == 1) _areas.Add(area);
        }
        public int AreaKnown(int area) => _world._knownAreas.Contains(area) || _areas.Contains(area) ? 1 : 0;

        /// <summary>Applies the staged effects atomically; returns a problem (and applies nothing) if an item cannot move.</summary>
        public string? Commit()
        {
            var area = _world._areas[_scriptMap];
            var recruitment = _sulikRecruitmentPending ? _world.PlanSulikRecruitment(_npc) : null;
            if (_sulikRecruitmentPending && recruitment == null) return "Sulik não pode entrar no grupo agora.";
            // Dude losses come first from script grants, then from collected items, in key order.
            var lost = _moves.Where(m => m.From == IntObjectKind.Dude && m.To != IntObjectKind.Dude).GroupBy(m => m.Pid).ToDictionary(g => g.Key, g => g.Count());
            foreach (var l in _limbo.Where(l => l.From == IntObjectKind.Dude)) lost[l.Pid] = lost.GetValueOrDefault(l.Pid) + 1;
            var plan = new List<(WorldArea Area, string Key, int Quantity)>();
            foreach (var (pid, count) in lost)
            {
                int left = count;
                foreach (var carried in _world.Areas.SelectMany(a => a.Items.Carried.Where(c => c.Source.Header.Pid == pid).Select(c => (Area: a, Item: c)))
                    .OrderBy(c => c.Area.Items.IsScriptGrant(c.Item.Source.Key) ? 0 : 1).ThenBy(c => c.Item.Source.Key, StringComparer.Ordinal))
                {
                    if (left == 0) break;
                    int take = Math.Min(left, carried.Item.Quantity); plan.Add((carried.Area, carried.Item.Source.Key, take)); left -= take;
                }
                if (left != 0) return $"O jogador não carrega {count} unidade(s) do PID {pid}.";
            }
            var gains = _moves.Where(m => m.To == IntObjectKind.Dude && m.From != IntObjectKind.Dude).GroupBy(m => (m.Pid, Created: m.From == null))
                .ToDictionary(g => g.Key, g => g.Count());
            var grants = new List<(MapObject Source, Prototype Proto, int Quantity)>();
            foreach (var ((pid, created), count) in gains)
            {
                if (_world.ItemPrototype(_map, pid) is not { Type: 0 } proto) return $"PID {pid} sem protótipo de item.";
                MapObject? source = created ? CreatedItem(_scriptMap, _npc, proto) : area.Items.OwnerInventoryItem(_npc.Key, pid);
                if (source == null || !created && area.Items.OwnerRemaining(_npc.Key, pid) < count) return $"{_profile.NameOf(_npc)} não tem o PID {pid} no inventário original.";
                if (!area.Items.CanGrantScriptItem(_npc.Key, created)) return $"{_profile.NameOf(_npc)} não pode entregar o PID {pid}.";
                grants.Add((source, proto, count));
            }
            foreach (var (a, key, quantity) in plan) if (!a.Items.TakeForScript(key, quantity)) return "Um item do jogador não pôde ser entregue.";
            foreach (var (source, proto, quantity) in grants) area.Items.GrantScriptItem(_npc.Key, source, proto, quantity);
            foreach (var m in _moves.Where(m => m.To == IntObjectKind.Self && m.From != IntObjectKind.Self).GroupBy(m => m.Pid))
                _world._npcReceived[(_scriptMap, _npc.Key, m.Key)] = _world._npcReceived.GetValueOrDefault((_scriptMap, _npc.Key, m.Key)) + m.Count();
            foreach (var (k, v) in _globals) _world._scriptGlobals[k] = v;
            _world._programGlobals[(_scriptMap, _npc.Header.Sid)] = Machine.Globals;
            if (_sulik && (_sulikHealed > 0 || _sulikItemUse != null)) _world.ApplySulikHealing(_npc.Key, _sulikHealed, _sulikItemUse);
            foreach (var (k, v) in _mapVars) _world._scriptMapVars[(_map, k)] = v;
            if (_locals != null) _world.CommitScriptLocals(_scriptMap, _npc, _locals);
            for (int s = 0; s < _skills.Length; s++) _world._scriptSkillPoints[s] += _skills[s];
            foreach (int a in _areas) _world._knownAreas.Add(a);
            if (_healed > 0) _world._playerDamage = Math.Max(0, _world._playerDamage - _healed);
            if (_poisonDelta < 0) _world._poison = _world._poison.Add(_poisonDelta);
            if (_ticks > 0) _world.AdvanceTime(_ticks);
            if (_startTorrDiversion) _world._grazingTorrTimer = new(_world.GameTime + KlamathGrazing.ScamperDelay, KlamathGrazing.ScamperRun);
            if (_xp > 0) { _world._scriptExperience += _xp; _world.GainExperience(_xp); }
            if (DudeMove is { } move) _world.Current.Travel.Arrive(_world.Location with { Hex = move.Tile });
            if (InventoryToBox) _world.MoveKlamathInventoryToBox(area, _npc);
            if (_inventoryFromBox) area.Items.ReceiveMerchantBox(_npc.Key);
            if (recruitment is { } joined) _world.RecruitSulik(_npc, joined.Strength, joined.Stock);
            if (_sulikTeam is int team && _world.CompanionAt(_map, _npc.Key) is { Equipment: var companion })
                companion.SulikTeam = team;
            if (_startSmileyEscort) _world.BeginSmileyEscort(_npc);
            if (_teachGeckoSkinning) _world._smileySkinning = true;
            if (_yellowJoinsDude) _world.JoinYellowToDudeTeam(_npc);
            _world.TempleRevision++;
            return null;
        }
    }
}
