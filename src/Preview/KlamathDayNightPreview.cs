using System;
using System.IO;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // The light ApplyLightingMode calibrated for the map (its daylight), dimmed by the map script's set_light_level
    // (WorldSession.MapLightFactor): the sun and the sky fill scale; fires and lamps keep their own light, as CE's
    // light sources add to the ambient intensity.
    private float _mapLightFactor = 1f, _mapLightSunEnergy = -1f;
    private bool _klamathDayNightTest;

    /// <summary>The current map light factor, applied over the calibrated scene light (for the checks).</summary>
    internal float AppliedMapLightFactor => _mapLightFactor;

    private void UpdateMapLight()
    {
        if (_environment == null || _sun == null || _campaign == null) return;
        float factor = _campaign.MapLightFactor;
        // ApplyLightingMode ran again (map change, architecture toggle): its values are the calibrated base.
        bool calibrated = !Mathf.IsEqualApprox(_sun.LightEnergy, _mapLightSunEnergy);
        if (!calibrated && Mathf.IsEqualApprox(factor, _mapLightFactor)) return;
        if (!calibrated) ApplyLightingMode();
        _environment.AmbientLightEnergy *= factor;
        _sun.LightEnergy *= factor;
        _mapLightFactor = factor;
        _mapLightSunEnergy = _sun.LightEnergy;
    }

    /// <summary>--klamath-day-night-test: Downtown by day (the start, 08:24) and at 22:30, with captures when --capture is set.</summary>
    private async Task CheckKlamathDayNight()
    {
        async Task Frames(int count = 3) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Assert(_campaign?.CurrentMap == PrologueWorldMap.Downtown, "The day-night check must start in Klamath Downtown.");
        _camera.Size = 23f;
        _focus = new Vector3(-6f, 0f, -6f);
        await Frames(6);
        Assert(_campaign.MapLightLevel == 100 && Mathf.IsEqualApprox(AppliedMapLightFactor, 1f), $"Downtown at the start is not in daylight (level {_campaign.MapLightLevel}).");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "day.png"));
        int now = MapLight.Hour(_campaign.GameTime), minutes = ((22 * 60 + 30) - (now / 100 * 60 + now % 100) + 1440) % 1440;
        Assert(!_campaign.AdvanceTime(Math.Max(minutes, 1) * 600).Died, "Waiting until night killed the dude.");
        await Frames(6);
        Assert(_campaign.MapLightLevel == 49 && Mathf.IsEqualApprox(AppliedMapLightFactor, MapLight.Intensity(49)),
            $"Downtown at {MapLight.Hour(_campaign.GameTime):D4} is at level {_campaign.MapLightLevel}, factor {AppliedMapLightFactor}.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "night.png"));
        GD.Print($"KLAMATH_DAY_NIGHT_CAPTURE_OK: Downtown by day (level 100) and at {MapLight.Hour(_campaign.GameTime):D4} (level 49, factor {AppliedMapLightFactor:0.###}).");
    }
}
