using FalloutRemake.Import;
using FalloutRemake.Runtime;
using System.Text.Json;

internal static class TempleStateReport
{
    public static object Create(GameData data)
    {
        string path = data.FindPaths("vault13.gam").Single(p => p == "data/vault13.gam");
        GameGlobalFile configuration = GameGlobalFile.Read(data.Read(path));
        MapDocument map = MapDocument.Read(data.Read("maps/arcaves.map"), data.Read); MapLayoutWriter.Verify(map);
        bool isRpu = map.Source.Sha256 == TempleBarrierEffectProposal.RpuMapHash;
        string expectedGlobalHash = isRpu ? TempleSpeechProfile.RpuGlobalHash : "724464005C0B99AADA0E7808A2D13E7C67CDF7A3FC06EF50010DEC133BF42B12";
        if ((map.Source.Sha256 != TempleBarrierEffectProposal.MapHash && !isRpu) || configuration.Source.Sha256 != expectedGlobalHash)
            throw new InvalidDataException("Unknown state source profile.");
        int expectedActorOffset = isRpu ? 434088 : 425776;
        int expectedGateOffset = isRpu ? 481616 : 462744;
        MapObject actor = map.AllObjects.Single(o => o.Offset == expectedActorOffset || (o.Header.Elevation == 2 && o.Header.Tile == 13728 && o.Header.Pid == 16777490));
        MapObject gate = map.AllObjects.Single(o => o.Offset == expectedGateOffset || (o.Header.Elevation == 2 && o.Header.Tile == 19928 && o.Header.Pid == 33555366));
        var actorBinding = map.ScriptBindings.Single(b => b.Sid == actor.Header.Sid); var gateBinding = map.ScriptBindings.Single(b => b.Sid == gate.Header.Sid);
        var list = data.Read("scripts/scripts.lst"); var actorMeta = ScriptListMetadata.Read(list, actorBinding.Index); var gateMeta = ScriptListMetadata.Read(list, gateBinding.Index);
        int expectedActorLocals = isRpu ? 17 : 16;
        if (actorMeta.DeclaredLocals != expectedActorLocals || gateMeta.DeclaredLocals != 9 || configuration.Entries[10].Value != 0)
            throw new InvalidDataException("Original variable declarations differ.");
        string actorKey = actor.Key, gateKey = gate.Key;
        var state = new BoundedScriptState(new[] {
            new ScriptVariableBlock(ScriptVariableScope.ScriptLocal, actorKey, actorBinding.Program.Sha256, Enumerable.Range(0, actorMeta.DeclaredLocals).ToArray(), new int[actorMeta.DeclaredLocals]),
            new ScriptVariableBlock(ScriptVariableScope.ScriptLocal, gateKey, gateBinding.Program.Sha256, Enumerable.Range(0, 9).ToArray(), new int[9]),
            new ScriptVariableBlock(ScriptVariableScope.Map, map.Source.Sha256, map.Source.Sha256, Enumerable.Range(0, map.Prefix.GlobalVariables.Length).ToArray(), map.Prefix.GlobalVariables),
            new ScriptVariableBlock(ScriptVariableScope.GameGlobal, path, configuration.Source.Sha256, new[] { 10 }, new[] { configuration.Entries[10].Value }) });
        var initialized = state.Apply(new[] { new ScriptVariableWrite(ScriptVariableScope.ScriptLocal, gateKey, 3, 1),
            new ScriptVariableWrite(ScriptVariableScope.ScriptLocal, gateKey, 1, 1), new ScriptVariableWrite(ScriptVariableScope.ScriptLocal, gateKey, 0, 1) }, state.SessionToken, 0);
        string before = JsonSerializer.Serialize(state.Capture());
        var refused = state.Apply(new[] { new ScriptVariableWrite(ScriptVariableScope.ScriptLocal, actorKey, 12, 1),
            new ScriptVariableWrite(ScriptVariableScope.ScriptLocal, actorKey, actorMeta.DeclaredLocals, 1) }, state.SessionToken, state.Revision);
        if (initialized != ScriptWriteStatus.Ready || refused != ScriptWriteStatus.OutOfRange || before != JsonSerializer.Serialize(state.Capture()))
            throw new InvalidDataException("Real source-bounded storage failed isolation.");
        var speech = TempleSpeechProfile.Create(map, data.Read); var speechState = speech.CreateInitial();
        var exitDoor = TempleExitDoorProfile.Create(map, data.Read);
        var language = new PrototypeTextCatalog(data.Read, data.FindPaths("pro_")).Language;
        var speechText = new TempleSpeechText(speech, MessageTextFile.Read(data.Read($"text/{language}/dialog/actemvil.msg")), language);
        var draft = TempleSpeechDraft.Begin(speech, speechState, 5, true) ?? throw new InvalidDataException("Known rehearsal profile failed.");
        for (int i = 0; i < 5; i++)
            if (draft.Choose(speech.Step(i).ChoiceOffset) != TempleSpeechStatus.Ready) throw new InvalidDataException("Known Speech choice failed.");
        if (draft.CommitDetached() != TempleSpeechStatus.Ready || speech.Classify(speechState.Capture()) != TempleSpeechState.Accepted
            || map.Prefix.GlobalVariables[20] != 0) throw new InvalidDataException("Detached Speech route changed original state or failed.");
        byte[] savedSpeech = TempleSpeechStateFile.Encode(speech, speechState);
        var restoredSpeech = TempleSpeechStateFile.Decode(speech, savedSpeech);
        if (speech.Classify(restoredSpeech.Capture()) != TempleSpeechState.Accepted || restoredSpeech.SessionToken == speechState.SessionToken)
            throw new InvalidDataException("Detached Speech persistence failed.");
        return new { Status = "TEMPLE_STATE_PROFILE_OK", Map = map.Source, configuration.Source, GlobalEntry = configuration.Entries[10], ArroyoEntry = ArroyoEntryAudit.Create(data),
            ActorMetadata = actorMeta, GateMetadata = gateMeta, ExitDoor = new { exitDoor.Key, exitDoor.InitialGlobal, Unlock = "M20=2 and G369=0; audited aitemdor span 5912..6014" }, State = state.Capture(), InitialGateWrites = "Verified entry subset applied to detached storage only",
            SpeechRehearsal = new { Profile = speech.Fingerprint, EffectiveIntelligence = 5, SpeechTagged = true, TextSource = speechText.Source,
                Result = "Accepted in detached rehearsal; no active world, VM, NPC movement or original RNG replay", State = speechState.Capture(), SourceMapVariable20 = 0,
                Persistence = new { Version = 1, Bytes = savedSpeech.Length, RoundTrip = "verified in memory; no file written", FreshSessionToken = true } },
            InvalidLocal16 = "refused atomically", RuntimeAdapterEnabled = false, OriginalReconstruction = "verified" };
    }
}
