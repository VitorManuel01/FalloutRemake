using FalloutRemake.Runtime;

/// <summary>AI audit (02/12/2026): Jordan, Feargus and the villagers join the dialogue profile without breaking older saves.</summary>
internal static class ArroyoSpeakerTests
{
    static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    public static void Run(Action<string, Action> check)
    {
        check("AI audit: Jordan, Feargus, the villagers and the warriors talk on their INT; saves made before (a profile without them) still restore", () =>
        {
            var program = ElderScriptTests.Program();
            ScriptDialogueProfile Profile(params string[] paths) => new(paths.ToDictionary(p => p, _ => program), new Dictionary<int, int>(), _ => null, _ => null, _ => "NPC", _ => 8);
            var before = Profile(ScriptDialogueTests.Path, ScriptDialogueProfile.ElderProgram);
            var now = Profile(ScriptDialogueTests.Path, ScriptDialogueProfile.ElderProgram,
                ScriptDialogueProfile.JordanProgram, ScriptDialogueProfile.FeargusProgram, ScriptDialogueProfile.VillagerProgram, ScriptDialogueProfile.WarriorProgram);
            var withoutWarrior = Profile(ScriptDialogueTests.Path, ScriptDialogueProfile.ElderProgram,
                ScriptDialogueProfile.JordanProgram, ScriptDialogueProfile.FeargusProgram, ScriptDialogueProfile.VillagerProgram);
            Assert(now.Fingerprint != withoutWarrior.Fingerprint && now.MatchesCheckpoint(withoutWarrior.Fingerprint),
                "A save made with the villagers but before the warriors no longer matches.");
            Assert(now.Fingerprint != before.Fingerprint && now.MatchesCheckpoint(before.Fingerprint) && now.MatchesCheckpoint(before.BaseFingerprint)
                && now.BaseFingerprint == before.BaseFingerprint, "A save made before the Arroyo speakers no longer matches.");
            // Their pinned copies are the skill entries' own (Vanilla and RPU), so the Skilldex and the talk read the same program.
            foreach (string path in ScriptDialogueProfile.ArroyoSpeakers)
                Assert(ScriptDialogueProfile.SkillPrograms.ContainsKey(path) && ScriptDialogueProfile.RpuSkillPrograms.ContainsKey(path), $"{path} has no pinned copy.");
        });
    }
}
