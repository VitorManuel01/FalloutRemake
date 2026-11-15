using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private void CheckCharacterAppearanceCatalog()
    {
        var profiles = CharacterAppearanceCatalog.All;
        if (profiles.Select(a => a.Id).Distinct().Count() != profiles.Count || profiles.Count(a => a.Ready) != 33
            || CharacterAppearanceCatalog.Custom(0).Length != 15 || CharacterAppearanceCatalog.Custom(1).Length != 15
            || profiles.Any(a => !a.Ready))
            throw new InvalidDataException("The appearance registry lost the 3 premades or 30 playable custom presets.");
        using var document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(CharacterAppearanceCatalog.ManifestPath));
        foreach (var record in document.RootElement.GetProperty("appearances").EnumerateArray().Where(a => a.GetProperty("status").GetString() == "ready"))
        {
            string? image = record.GetProperty("portrait").GetString();
            if (image != null && Convert.ToHexString(SHA256.HashData(Godot.FileAccess.GetFileAsBytes(image))) != record.GetProperty("portraitSha256").GetString())
                throw new InvalidDataException("A user-supplied portrait changed: " + image);
            if (!ResourceLoader.Exists(record.GetProperty("model").GetString()!)) throw new InvalidDataException("An approved playable model was not imported.");
        }
        GD.Print("CHARACTER_APPEARANCE_CATALOG_OK: 3 supplied portrait hashes and original GCD identities, 15 male / 15 female playable custom models imported.");
    }
    private async Task CheckCharacterModelPreview(CharacterModelPreview preview, string suffix)
    {
        byte[] before = CheckpointFile.Encode(_campaign!.Capture(_mapCatalog!.Source.Sha256));
        var large = preview.MirrorOf ?? throw new InvalidDataException("The compact preview lost its large side preview.");
        if (large.Visible) throw new InvalidDataException("The large preview must start collapsed.");
        float worldYaw = _yaw, start = preview.RotationYaw;
        await ToSignal(GetTree().CreateTimer(.2), SceneTreeTimer.SignalName.Timeout);
        if (Math.Abs(preview.RotationYaw - start) < .01f) throw new InvalidDataException("The FO4 preview did not rotate automatically.");
        using var down = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = preview.Size / 2 };
        using var motion = new InputEventMouseMotion { Relative = new(40, 0), ButtonMask = MouseButtonMask.Left };
        preview.EmitSignal(Control.SignalName.GuiInput, down); float pressed = preview.RotationYaw;
        preview.EmitSignal(Control.SignalName.GuiInput, motion);
        if (!preview.Dragging || Math.Abs(preview.RotationYaw - pressed) < .1f) throw new InvalidDataException("Horizontal GUI dragging did not rotate the FO4 model.");
        float held = preview.RotationYaw;
        await ToSignal(GetTree().CreateTimer(.15), SceneTreeTimer.SignalName.Timeout);
        if (Math.Abs(preview.RotationYaw - held) > .001f) throw new InvalidDataException("Automatic spin continued during manual dragging.");
        using var up = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = preview.Size / 2 };
        preview.EmitSignal(Control.SignalName.GuiInput, up);
        if (large.Visible) throw new InvalidDataException("Dragging the miniature opened the large preview.");
        preview.EmitSignal(Control.SignalName.GuiInput, down); preview.EmitSignal(Control.SignalName.GuiInput, up);
        if (!large.Visible) throw new InvalidDataException("Clicking the miniature did not expand the large preview.");
        float compactYaw = preview.RotationYaw;
        using var largeDown = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = large.Size / 2 };
        using var largeMotion = new InputEventMouseMotion { Relative = new(-25, 0), ButtonMask = MouseButtonMask.Left };
        large.EmitSignal(Control.SignalName.GuiInput, largeDown); large.EmitSignal(Control.SignalName.GuiInput, largeMotion);
        large.EmitSignal(Control.SignalName.GuiInput, up);
        if (large.Size.X <= 100 || Math.Abs(preview.RotationYaw - compactYaw) < .1f || preview.RotationYaw != large.RotationYaw)
            throw new InvalidDataException("The large side preview did not drive the shared model orientation.");
        if (preview.Dragging || _yaw != worldYaw || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
            throw new InvalidDataException("Appearance preview changed the game camera/state or retained its drag after release.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, suffix + ".png"));
        preview.EmitSignal(Control.SignalName.GuiInput, down); preview.EmitSignal(Control.SignalName.GuiInput, up);
        if (large.Visible) throw new InvalidDataException("Clicking the miniature again did not collapse the large preview.");
        GD.Print("CHARACTER_MODEL_DRAG_OK: " + suffix + ": FO4 source, auto rotation, GUI horizontal drag/pause/release; world camera and checkpoint unchanged.");
    }
}
