using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private readonly ClassicCursorPresentation _classicCursor = new();
    private bool _interfaceAssetsTest;
    private bool _interfaceLayoutTest;
    private async Task CheckInterfaceAssets()
    {
        void Assert(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
        async Task Frames() { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Shot(string suffix) { if (_capture != null) await Capture(Path.ChangeExtension(_capture, suffix + ".png")); }
        _checkingNavigation = true; _hud.SetInspectionVisible(false);
        CheckCharacterAppearanceCatalog();
        var pngs = new HashSet<string>(); int assets = 0;
        foreach (string id in ClassicInterfaceAssets.AssetIds.ToArray())
        {
            assets++; var data = ClassicInterfaceAssets.Metadata(id);
            foreach (var dir in data.GetProperty("directions").EnumerateArray()) foreach (var frame in dir.GetProperty("frames").EnumerateArray())
            {
                var image = frame.GetProperty("image"); string path = image.GetProperty("png").GetString()!;
                if (!pngs.Add(path)) continue;
                byte[] bytes = Godot.FileAccess.GetFileAsBytes(path);
                Assert(Convert.ToHexString(SHA256.HashData(bytes)).Equals(image.GetProperty("pngSha256").GetString(), StringComparison.OrdinalIgnoreCase), "PNG provenance hash differs: " + path);
                using var decoded = new Image(); Assert(decoded.LoadPngFromBuffer(bytes) == Error.Ok, "Godot cannot decode " + path);
                Assert(decoded.GetWidth() == image.GetProperty("width").GetInt32() && decoded.GetHeight() == image.GetProperty("height").GetInt32(), "PNG native dimensions differ: " + path);
            }
        }
        Assert(assets == 244 && pngs.Count == 291, $"Expected 244 unique FRMs / 291 PNGs, got {assets}/{pngs.Count}.");
        foreach (int fontId in new[] { 101, 103 })
        {
            var font = ClassicUiFonts.Get(fontId);
            Assert(font.GetStringSize("SKILLDEX", HorizontalAlignment.Left, -1, ClassicUiFonts.NativeSize(fontId)).X > 0, "Original bitmap font did not load.");
        }
        Assert(ClassicInterfaceAssets.Get("menu").Origin.StartsWith("HRP") && ClassicInterfaceAssets.Get("pipboy").Origin.StartsWith("Fallout 2 vanilla"), "Resource origin priority was lost.");
        using (var selected = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://ui/hud25d/selected/sources.json")))
            foreach (var source in selected.RootElement.GetProperty("Sources").EnumerateArray())
            {
                string path = "res://ui/hud25d/selected/" + source.GetProperty("File").GetString();
                Assert(Convert.ToHexString(SHA256.HashData(Godot.FileAccess.GetFileAsBytes(path))).Equals(source.GetProperty("Sha256").GetString(), StringComparison.OrdinalIgnoreCase), "A USE_THIS asset changed: " + path);
            }
        Assert(_hud.Modular.Expanded && _hud.Modular.Calibration?.LogFontSize == 30, "Expanded HUD / smaller monitor font are not the defaults.");
        _classicCursor.SetBusy(true); await ToSignal(GetTree().CreateTimer(.25), SceneTreeTimer.SignalName.Timeout);
        Assert(_classicCursor.FrameIndex > 0, "Original wait-cursor frames did not advance at FRM FPS."); _classicCursor.SetBusy(false);
        GD.Print($"INTERFACE_LIBRARY_OK: {assets} source assets / {pngs.Count} PNGs decoded by Godot with native dimensions and SHA256; HRP/vanilla origins and USE_THIS intact; animated wait cursor.");
        OpenHudMenu(); await Frames(); await Shot("menu");
        var options = (BaseButton)_hud.FindChild("HudOptions", true, false); options.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(); Assert(_modularWindow?.GetMeta("interface_role").AsString() == "options", "HRP options did not open through the real menu."); await Shot("options"); CloseModularWindow();
        OpenHudMap(); await Frames(); var map = (LocalMapView)_hud.FindChild("HudLocalMap", true, false);
        ((BaseButton)_hud.FindChild("HudMapDetail", true, false)).EmitSignal(BaseButton.SignalName.Pressed); Assert(!map.Detailed, "Native map high/low control failed.");
        await Shot("map"); CloseModularWindow();
        bool hadPipFromStart = _pipBoyFromStart;
        _pipBoyFromStart = false;
        OpenHudPip(); await Frames();
        Assert(_modularWindow == null, "#6 regression: OpenHudPip succeeded inside Temple without Arroyo/PipBoyFromStart.");
        _pipBoyFromStart = true;
        OpenHudPip(); await Frames(); Assert(((RichTextLabel)_hud.FindChild("HudPipMonitor", true, false)).Text.Contains(_campaign!.Character.Name), "Pip-Boy does not show the live character."); await Shot("pipboy"); CloseModularWindow();
        _pipBoyFromStart = hadPipFromStart;
        OpenHudSkilldex(); await Frames();
        Assert(_hud.FindChild("HudSneakValue", true, false) is HudDigitCounter { DigitCount: 3, DisplayText.Length: 3 }, "Skilldex lost its approved digit sprites / leading zero.");
        Assert(((Label)_hud.FindChild("HudSkilldexTitle", true, false)).HasMeta("font_asset_id"), "Skilldex header lost the original stencil font.");
        await Shot("skilldex");
        var cancelSkill = (MechanicalHudButton)_hud.FindChild("HudSkilldexClose", true, false);
        var red = (TextureRect)cancelSkill.FindChild("OriginalRedButton", true, false); Vector2 cancelPosition = cancelSkill.Position;
        cancelSkill.EmitSignal(BaseButton.SignalName.ButtonDown);
        Assert(red.Texture == ClassicInterfaceAssets.Get("button.red.pressed").Texture && cancelSkill.Position == cancelPosition, "Classic red-button pressed state moved the plate or lost its original sprite.");
        await Shot("skilldex-pressed"); cancelSkill.EmitSignal(BaseButton.SignalName.ButtonUp);
        Assert(red.Texture == ClassicInterfaceAssets.Get("button.red.normal").Texture, "Classic red button did not return to its normal sprite.");
        cancelSkill.EmitSignal(BaseButton.SignalName.Pressed); Assert(_modularWindow == null, "Skilldex CANCEL failed to close its real window.");
        OpenHudCheckpoint(false); await Frames(); await Shot("save-load"); CloseModularWindow();
        OpenBag(); await Frames(); await Shot("inventory"); Assert(_bag?.ReadableLayout == true, "Native inventory contents are not readable: " + _bag?.LayoutDiagnostic); CloseBag();
        OpenSkillSheet(); await Frames(); Assert(_skillSheet?.Visible == true, "Native character sheet did not open.");
        await CheckCharacterModelPreview((CharacterModelPreview)_skillSheet!.FindChild("CharacterPortrait", true, false), "character-rotated");
        Assert(_skillSheet!.SpecialDisplay(0) == _campaign!.Sheet.Effective.Strength.ToString("00"), "SPECIAL lost its two approved digit sprites / leading zero.");
        _skillSheet.SelectSkill(FalloutRemake.Runtime.CharacterSkill.Repair); await Frames();
        Assert(_skillSheet.SelectedSkill == FalloutRemake.Runtime.CharacterSkill.Repair && _skillSheet.DescriptionText.Length > 0, "Character skill selection lost its original description.");
        await Shot("character"); await Shot("character-repair");
        _skillSheet.SelectFolder("kills"); await Frames(); Assert(_skillSheet.SelectedFolder == "kills", "KILLS tab failed."); await Shot("character-kills");
        _skillSheet.SelectFolder("karma"); await Frames(); Assert(_skillSheet.SelectedFolder == "karma", "KARMA tab failed."); await Shot("character-karma");
        _skillSheet.SelectFolder("perks"); await Frames(); Assert(_skillSheet.SelectedFolder == "perks", "PERKS tab failed."); await Shot("character-perks"); CloseSkillSheet();
        OpenCharacterWindow(); await Frames(); Assert(_characterSelection?.Visible == true && _characterSelection.Selected?.Character.Name != null, "Premade selection page did not open.");
        _characterSelection!.Select(0); Assert(_characterSelection.PortraitAvailable, "Narg selection did not use the FO4 portrait.");
        await Shot("character-selection");
        _characterSelection.Select(1); Assert(_characterSelection.PortraitAvailable, "Mingan supplied portrait is missing."); await Shot("character-selection-mingan");
        _characterSelection.Select(2); Assert(_characterSelection.PortraitAvailable, "Chitsa supplied portrait is missing."); await Shot("character-selection-chitsa");
        for (int i = 0; i < _premadeChoices.Count; i++)
        {
            _characterSelection.Select(i); _characterSelection.Modify(); await Frames();
            string name = _premadeChoices[i].Character.Name.ToLowerInvariant();
            Assert(_characterWindow!.ModelPreview.AppearanceId == CharacterAppearanceCatalog.For(_premadeChoices[i].Character).Id, "Modify opened a different character's model.");
            await CheckCharacterModelPreview(_characterWindow.ModelPreview, "character-edit-" + name);
            CloseCharacterWindow(); OpenCharacterWindow(); await Frames();
        }
        _characterSelection.Select(0); _characterSelection.Create(); await Frames();
        Assert(_characterWindow?.Visible == true && !_characterWindow.CanStart, "CREATE CHARACTER did not open an uncommitted blank editor.");
        Assert(!((BaseButton)_characterWindow!.FindChild("AppearanceNext", true, false)).Disabled
            && !((BaseButton)_characterWindow.FindChild("AppearancePrevious", true, false)).Disabled
            && _characterWindow.ModelPreview.AppearanceId == CharacterAppearanceCatalog.Custom(0)[0].Id, "Ready custom model arrows or the initial creation model are unavailable.");
        await CheckCharacterModelPreview(_characterWindow!.ModelPreview, "character-create-rotated");
        await Shot("character-create"); CloseCharacterWindow();
        GD.Print("INTERFACE_WINDOWS_OK: HRP menu/options, vanilla fallback map/Pip-Boy/Skilldex/inventory/character/creation/save layout; real callbacks, modal input and native proportions.");
        if (_interfaceLayoutTest) { GD.Print("INTERFACE_LAYOUT_TEST_OK"); return; }
        byte[]? checkpoint = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        // The original skill-spending regression requires the real first arrival in Arroyo.
        // Its existing Temple progression checks exercise the dialogue windows as well.
        try
        {
            await CheckContainerLoot(); await CheckPlayerBag(); await CheckCharacterCreation();
            _hud.SetInspectionVisible(true); // Legacy progression audits also assert the technical combat inspector.
            await CheckPlacedUsePreview();
        }
        finally
        {
            _hud.SetInspectionVisible(false);
            if (checkpoint != null) File.WriteAllBytes(CheckpointPath, checkpoint);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
        Assert(!InspectorOpen, "A native interface retained an active modal after regression checks.");
        Assert(!_hud.Modular.LogText.Contains("andou ", StringComparison.OrdinalIgnoreCase) && !_hud.Modular.LogText.Contains("hex(es)", StringComparison.OrdinalIgnoreCase), "Movement bookkeeping leaked into the player monitor.");
        GD.Print("INTERFACE_GAMEPLAY_CALLBACKS_OK: original item transfer/carry/return/drug and character/skill callbacks retained; movement/AP telemetry omitted from player log.");
        GD.Print("INTERFACE_ASSETS_TEST_OK");
    }
}
