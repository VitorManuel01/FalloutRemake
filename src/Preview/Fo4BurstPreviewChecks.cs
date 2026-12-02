using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _fo4BurstTest;

    /// <summary>
    /// FO4 grenade bursts in Klamath Downtown: the plasma and EMP explosions load from FO4's NIF data, every particle
    /// system that emits becomes a one-shot node carrying its whole schedule (one texture row per particle), the light
    /// follows the sequence and the burst frees itself once its last particle and light are gone. With --capture,
    /// each burst at several moments of its sequence.
    /// </summary>
    private async Task CheckFo4Bursts()
    {
        async Task Frames(int count) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task Seconds(double s) { ulong until = Time.GetTicksMsec() + (ulong)(s * 1000); while (Time.GetTicksMsec() < until) await Frames(1); }
        Fo4BurstLibrary library = Fo4Bursts() ?? throw new InvalidDataException("FO4 burst: Assets/Effects/Fo4Explosions/fo4_explosion_fx.json did not load.");
        foreach (string name in new[] { "Plasma", "Emp" })
            if (!library.Effects.ContainsKey(name)) throw new InvalidDataException($"FO4 burst: no {name} effect.");

        Vector3 at = _walkerNode.GlobalPosition + new Vector3(-2.5f, 0f, -1.5f);
        at.Y = _walkerNode.GlobalPosition.Y;
        string summary = "";
        foreach (string name in new[] { "Plasma", "Emp" })
        {
            Fo4Burst burst = library.Effects[name];
            ClearFo4Bursts();
            if (!SpawnFo4Burst(name, at, _campaign!.CurrentMap, _elevation)) throw new InvalidDataException($"FO4 burst: {name} did not spawn.");
            ActiveFo4Burst active = _activeFo4Bursts.Single();
            int emitting = burst.Systems.Count(s => s.Spawns(burst, 0).Count > 0);
            if (active.Parts.Count != emitting)
                throw new InvalidDataException($"FO4 burst: {name} built {active.Parts.Count} particle nodes, {emitting} systems emit.");
            foreach (var (system, node, process, draw) in active.Parts)
            {
                var tex = process.GetShaderParameter("spawn_tex").AsGodotObject() as Texture2D;
                if (tex == null || tex.GetHeight() != node.Amount || !node.OneShot || !(bool)process.GetShaderParameter("scripted"))
                    throw new InvalidDataException($"FO4 burst: {name}/{system.Particles.Name} schedule {tex?.GetHeight()} rows for {node.Amount} particles.");
                if (draw.GetShaderParameter("base_tex").AsGodotObject() is not Texture2D || draw.GetShaderParameter("palette_tex").AsGodotObject() is not Texture2D)
                    throw new InvalidDataException($"FO4 burst: {name}/{system.Particles.Name} is missing {system.Particles.SourceTexture} or {system.Particles.GreyscaleTexture}.");
            }
            int systems = active.Parts.Count, particles = active.Parts.Sum(p => p.Node.Amount);
            if (active.Meshes.Count != burst.Meshes.Count || active.Bolts.Count != burst.Bolts.Count)
                throw new InvalidDataException($"FO4 burst: {name} built {active.Meshes.Count}/{burst.Meshes.Count} meshes and {active.Bolts.Count}/{burst.Bolts.Count} bolts.");
            foreach (var mesh in active.Meshes)
                if (mesh.Material.GetShaderParameter("base_tex").AsGodotObject() is not Texture2D)
                    throw new InvalidDataException($"FO4 burst: {name}/{mesh.Mesh.Name} is missing {mesh.Mesh.Shader.SourceTexture}.");
            int meshCount = active.Meshes.Count, boltCount = active.Bolts.Count;
            OmniLight3D light = active.Light ?? throw new InvalidDataException($"FO4 burst: {name} has no light.");
            float firstEnergy = light.LightEnergy;
            if (_capture != null)
            {
                _hud.Filters["roof"] = false;
                ApplyFilters();
                _camera.Size = 9f;
                _focus = new Vector3(at.X, 0f, at.Z);
                UpdateCamera();
            }
            // Moments of the sequence; each capture starts a fresh burst so the time is its own.
            double[] moments = { 0.12, 0.3, 0.6, 1.2 };
            float peak = firstEnergy;
            foreach (double moment in moments)
            {
                ClearFo4Bursts();
                SpawnFo4Burst(name, at, _campaign.CurrentMap, _elevation);
                await Seconds(moment);
                ActiveFo4Burst now = _activeFo4Bursts.Single();
                peak = Math.Max(peak, now.Light?.LightEnergy ?? 0);
                if (_capture != null) await Capture(Path.ChangeExtension(_capture, $"fo4-burst-{name.ToLowerInvariant()}-{(int)(moment * 1000):0000}ms.png"));
            }
            if (peak <= firstEnergy * 0.99f && name == "Plasma")
                throw new InvalidDataException($"FO4 burst: {name}'s light did not rise along its dimmer ({firstEnergy:0.##} → {peak:0.##}).");
            // It ends: particles done, light out, node freed.
            ActiveFo4Burst last = _activeFo4Bursts.Single();
            await Seconds(last.End - last.Elapsed + 0.3);
            if (_activeFo4Bursts.Count != 0 || IsInstanceValid(last.Root) && !last.Root.IsQueuedForDeletion())
                throw new InvalidDataException($"FO4 burst: {name} still active after its end ({last.End:0.##} s).");
            if (_capture != null)
                foreach (Fo4BurstSystem system in burst.Systems)
                {
                    var spawns = system.Spawns(burst, 0);
                    if (spawns.Count == 0) continue;
                    ClearFo4Bursts();
                    SpawnFo4Burst(name, at, _campaign.CurrentMap, _elevation, onlySystem: system.Particles.Name);
                    await Seconds(spawns[0].Time + 0.25);
                    await Capture(Path.ChangeExtension(_capture, $"fo4-burst-{name.ToLowerInvariant()}-only-{system.Particles.Name}.png"));
                }
            ClearFo4Bursts();
            summary += $"{name}: {systems} systems, {particles} particles, {meshCount} meshes, {boltCount} bolts, light {firstEnergy:0.#} → {peak:0.#}, gone by {last.End:0.##} s; ";
        }
        if (_capture != null) { _hud.Filters["roof"] = true; ApplyFilters(); }
        GD.Print($"FO4_BURST_OK: {summary.TrimEnd(' ', ';')}.");
    }
}
