using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>
    /// RPU Downtown right after the rustled herd entered the pen (an entry: fixed_param 3 is 0..1 s away): the pen's
    /// brahmin floats ":: GRUNT ::" and its pile is drawn with the FO4 model, in the layout and hit by a ray on its mesh;
    /// O on a pen brahmin logs its description; a Beer lays it down (Hit_React, LayDown, LayIdle on the Weak Brahmin's rig).
    /// </summary>
    private async Task CheckKlamathBrahmins()
    {
        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        var world = _campaign!;
        Assert(world.CurrentMap == PrologueWorldMap.Downtown, "The brahmin check did not start in Downtown.");
        var penKeys = world.SpawnedCritters.Where(c => c.Map == PrologueWorldMap.Downtown && c.Pid == KlamathGrazing.RustledBrahminPid)
            .Select(c => c.Key).ToArray();
        Assert(penKeys.Length > 0, "The pen holds no rustled brahmin.");

        // fixed_param 3, 0..1 s after the entry: the pen's brahmins always drop.
        world.TakeScriptFloats();
        world.AdvanceTime(20, new SeededCombatRandom(11));
        StartCritterRuns(); RefreshBrahminDung();
        await Frames();
        var piles = world.BrahminDung.ToArray();
        Assert(piles.Length >= penKeys.Length && piles.All(p => _dungNodes.ContainsKey(p.Key) && _layout!.Objects.Any(o => o.Source.Key == p.Key && o.Kind == PreviewKind.Scenery)),
            $"The piles were not drawn: {piles.Length} piles, {_dungNodes.Count} nodes.");
        SavedBrahminDung pile = piles[0];
        Node3D pileNode = _dungNodes[pile.Key];
        var meshes = pileNode.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().ToArray();
        Assert(meshes.Length > 0, "The pile has no FO4 mesh.");
        Aabb bounds = meshes.Select(m => m.GlobalTransform * m.GetAabb()).Aggregate((a, b) => a.Merge(b));
        _focus = bounds.GetCenter(); _camera.Size = 10f; UpdateCamera();
        await Frames(3);
        PreviewObject? hit = RaycastKlamath3DPickLayer(_camera.UnprojectPosition(bounds.GetCenter()), false, out _);
        Assert(hit?.Source.Key == pile.Key, $"A click on the pile's mesh picked {hit?.Source.Key ?? "nothing"}.");

        // O on a pen brahmin: zcbrahmn's 203:105 line, shared by kcdunbra's description.
        string description = ScriptDialogueProfile.Create(GetOrLoadGameData(_directory!)).Message(KlamathBrahmins.Messages, 105);
        PreviewObject penBrahmin = _layout!.Objects.Single(o => o.Source.Key == penKeys[0]);
        ExamineCritterObject(penBrahmin);
        Assert(_hud.Modular.LogText.Contains(description, StringComparison.Ordinal), "O on the pen brahmin did not log its description.");

        // A Beer lays it down on the Weak Brahmin's rig.
        const int BeerPid = 124;
        Assert(_creatureModels.TryGetValue(penKeys[0], out var rig) && rig.Player is { } p0 && p0.HasAnimation("LayIdle"), "The pen brahmin has no rig with LayIdle.");
        MapObject owner = world.Current.Map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && o.Header.Sid != -1);
        Prototype beer = (_runtimePrototypes ??= new PrototypeCatalog(new ResourceCatalog(GetOrLoadGameData(_directory!).Read))).Get(BeerPid);
        var grant = new MapObject($"grant:script:{world.CurrentMap}:{owner.Key}:{BeerPid}", -1, 0, 0, owner.ContainerElevation,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, beer.Fid, 0, owner.Header.Elevation, beer.Pid, 0, 0, 0, 0, -1, -1),
            0, 0, 0, beer.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        world.Current.Items.GrantScriptItem(owner.Key, grant, beer, 1);
        CarriedItem drink = world.Carried.First(c => c.Source.Header.Pid == BeerPid);
        Assert(IsToxicToolTarget(penBrahmin, drink), "The bag does not offer the pen brahmin for the Beer.");
        UseItemOnScenery(penBrahmin, drink);
        var seen = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 30)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string clip = rig!.Player!.CurrentAnimation.ToString();
            if (seen.Count == 0 || seen[^1] != clip) seen.Add(clip);
            if (clip == "LayIdle") break;
        }
        int fall = seen.IndexOf("Hit_React"), down = seen.IndexOf("LayDown"), lie = seen.IndexOf("LayIdle");
        Assert(world.BrahminLying(penKeys[0]) && fall >= 0 && down > fall && lie > down, $"The pen brahmin's fall played {string.Join(" > ", seen)}.");
        if (!string.IsNullOrEmpty(_capture))
        {
            _focus = rig.Node.Position; _camera.Size = 10f; UpdateCamera();
            await Frames(30);
            await Capture(Path.ChangeExtension(_capture, "kla-brahmin-dung.png"));
        }
        GD.Print($"KLA001_BRAHMINS_OK: {piles.Length} piles drawn and picked by their mesh, O logged the description, the pen brahmin played {string.Join(" > ", seen.Skip(fall))}.");
    }
}
