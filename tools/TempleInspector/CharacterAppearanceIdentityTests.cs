using System.Text.Json.Nodes;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class CharacterAppearanceIdentityTests
{
    private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception(message);
    }
    private static PlayerCharacter Created(int gender) => PlayerCharacter.Create("Escolhido", new(5, 5, 5, 5, 5, 10, 5),
        Array.Empty<CharacterTrait>(), new[] { 0, 3, 14 }, 25, gender);
    private static IEnumerable<(string Id, int Gender)> Custom()
    {
        foreach (int n in new[] { 1, 2, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 }) yield return ("chosen-one-presetmale" + n, 0);
        foreach (int n in new[] { 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 13, 14, 15, 16, 17 }) yield return ("chosen-one-presetfemale" + n, 1);
    }

    public static void Run(Action<string, Action> check)
    {
        check("all thirty custom appearance identities survive real world checkpoint roundtrip without changing gameplay", () =>
        {
            var map = WorldCombatTests.Map();
            foreach (var (id, gender) in Custom())
            {
                var bare = Created(gender); var character = bare.WithAppearance(id);
                var world = new WorldSession(_ => map, new[] { 3, 126 }); world.StartNewGame(character);
                var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("appearance-test")));
                var loaded = WorldSession.Restore(_ => map, new[] { 3, 126 }, saved, "appearance-test");
                Assert(saved.Version == 14 && saved.Character!.AppearanceId == id && loaded.Character.AppearanceId == id
                    && loaded.Sheet.AppearanceId == id, "Cosmetic identity lost during save/load: " + id);
                Assert(bare.AppearanceId == null && character.Capture().Matches(bare.Capture() with { AppearanceId = id })
                    && character.Skill(CharacterSkill.Speech) == bare.Skill(CharacterSkill.Speech)
                    && loaded.MaxHitPoints == bare.BaseMaxHitPoints && loaded.CarryCapacity == bare.CarryWeight,
                    "Appearance changed the original character or gameplay: " + id);
                loaded.Reset(); Assert(loaded.Character.AppearanceId == id, "Reset lost appearance.");
            }
        });
        check("appearance changes preserve derived sheet raises perks armor and the creation identity", () =>
        {
            var raises = new int[CharacterSkill.Count]; raises[CharacterSkill.SmallGuns] = 4;
            var perks = new PerkRanks(new[] { new ChosenPerk(Perk.Educated, 6) });
            var armor = new ArmorPerk(999, 2, 0);
            var bare = Created(0).WithAppearance("chosen-one-presetmale1");
            var raised = bare.WithSkillRaises(raises).Wearing(armor).WithPerks(perks);
            var changed = raised.WithAppearance("chosen-one-presetmale17");
            Assert(raised.AppearanceId == "chosen-one-presetmale1" && raised.Creation.AppearanceId == raised.AppearanceId,
                "Appearance change mutated the old derived sheet.");
            Assert(changed.AppearanceId == "chosen-one-presetmale17" && changed.Creation.AppearanceId == changed.AppearanceId
                && changed.SkillRaises.SequenceEqual(raises) && changed.Armor == armor && ReferenceEquals(changed.Perks, perks)
                && changed.Skill(0) == raised.Skill(0) && changed.Effective == raised.Effective, "Derived state lost.");
            Assert(changed.WithSkillRaises(new int[CharacterSkill.Count]).AppearanceId == changed.AppearanceId,
                "Removing all skill raises reverted appearance.");
            Assert(bare.WithSkillRaises(raises).AppearanceId == bare.AppearanceId, "Raising skill points lost appearance.");
        });
        check("legacy checkpoints omit optional cosmetic identity and restore their original fallback", () =>
        {
            var map = WorldCombatTests.Map(); var world = new WorldSession(_ => map, new[] { 3, 126 }); world.StartNewGame(Created(1));
            byte[] encoded = CheckpointFile.Encode(world.Capture("legacy"));
            var json = JsonNode.Parse(encoded)!;
            Assert(!json["Character"]!.AsObject().ContainsKey("AppearanceId"), "Null appearance altered the legacy shape.");
            var restored = WorldSession.Restore(_ => map, new[] { 3, 126 }, CheckpointFile.Decode(encoded), "legacy");
            Assert(restored.Character.AppearanceId == null && restored.Character.Gender == 1, "Legacy fallback changed.");
        });
        check("unknown paths unsupported presets and gender mismatches cannot enter a character or checkpoint", () =>
        {
            foreach (string id in new[] { "", "res://Assets/Characters/Narg.glb", "../Narg", "CHOSEN-ONE-PRESETMALE1",
                "chosen-one-presetmale3", "chosen-one-presetmale5", "chosen-one-presetmale18", "chosen-one-presetfemale6" })
            {
                Reject(() => Created(0).WithAppearance(id), "Unknown appearance accepted: " + id);
                Reject(() => PlayerCharacter.Restore(Created(0).Capture() with { AppearanceId = id }, null), "Forged checkpoint accepted: " + id);
            }
            Reject(() => Created(0).WithAppearance("chosen-one-presetfemale1"), "Female appearance accepted for male character.");
            Reject(() => Created(1).WithAppearance("chosen-one-presetmale1"), "Male appearance accepted for female character.");
            Reject(() => PlayerCharacter.Restore(Created(1).Capture() with { AppearanceId = "narg-fo4" }, null), "Premade gender mismatch accepted.");
            Reject(() => PlayerCharacter.Neutral.WithAppearance("narg-fo4"), "Neutral test profile gained appearance.");
        });
        check("premade identity remains fixed while modifying a premade into a created character can retain its appearance", () =>
        {
            CharacterFile Premade(string path) => CharacterFile.Read(PlayerCharacterTests.Gcd(path));
            var narg = PlayerCharacter.FromPremade(Premade("premade/combat.gcd"));
            var explicitNarg = narg.WithAppearance("narg-fo4");
            Assert(PlayerCharacter.Restore(explicitNarg.Capture(), Premade).AppearanceId == "narg-fo4", "Compatible premade identity rejected.");
            Assert(PlayerCharacter.Restore(narg.Capture(), Premade).AppearanceId == null, "Legacy premade changed.");
            Reject(() => narg.WithAppearance("mingan-fo4"), "Premade identity switched.");
            Reject(() => PlayerCharacter.Restore(narg.Capture() with { AppearanceId = "chosen-one-presetmale1" }, Premade), "Forged premade identity accepted.");
            Assert(Created(0).WithAppearance("narg-fo4").AppearanceId == "narg-fo4"
                && Created(0).WithAppearance("mingan-fo4").AppearanceId == "mingan-fo4"
                && Created(1).WithAppearance("chitsa-fo4").AppearanceId == "chitsa-fo4", "Modified premade cannot preserve appearance.");
        });
    }
}
