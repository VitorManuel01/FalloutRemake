using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Kit props for the Temple scenery (and its chest) in the kit view: each takes its source object's hex, at the kit's
/// 0.75 scale, in place of the provisional shapes. Presentation only: bodies, picking, IDs and blocking are unchanged,
/// and the scenery filter still hides them with their bodies.
/// </summary>
public partial class TemplePreview
{
    // Scenery art -> kit model and extra turn (tempsf05 is the same stone table as tempsf04, turned 90 degrees).
    private static readonly Dictionary<string, (string Model, float Turn)> PropModels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tempsf03.frm"] = ("Bacia_Rebaixada_tempsf03", 0), ["tempsf04.frm"] = ("Mesa_Pedra_tempsf04_05", 0),
        ["tempsf05.frm"] = ("Mesa_Pedra_tempsf04_05", Mathf.Pi / 2), ["tempsf06.frm"] = ("Braseiro_Pedestal_tempsf06", 0),
        ["firepit.frm"] = ("Fogueira_Cameron_firepit", 0), ["acavcol1.frm"] = ("Coluna_Caverna_acavcol1", 0)
    };
    private const string KitChest = "Bau_Madeira_chest1", KitTorch = "Tocha_Parede_atorch4", ChestClip = "Abrir";
    private const int ChestPid = 245;
    // The sunken basin paves the 4 floor squares it dips into, relative to its anchor square (x east, z south).
    private static readonly (int X, int Z)[] BasinSquares = { (-1, 0), (-1, 1), (0, 0), (0, 1) };
    private readonly Dictionary<string, PackedScene?> _propScenes = new();
    private readonly HashSet<int> _propSunkSquares = new();
    private readonly Dictionary<string, AnimationPlayer> _chestModels = new();
    private int _propCount;

    private PackedScene? PropScene(string name)
    {
        if (_propScenes.TryGetValue(name, out PackedScene? scene)) return scene;
        string path = KitDirectory + name + ".gltf";
        scene = ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<PackedScene>(path)) : null;
        if (scene != null)
        {
            Node root = scene.Instantiate();
            try { foreach (MeshInstance3D part in root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) RestoreKitColors(part.Mesh); }
            finally { root.Free(); }
        }
        else GD.Print($"TEMPLE_PROP_UNAVAILABLE: {path}");
        return _propScenes[name] = scene;
    }

    private Node3D AddProp(StaticBody3D body, string name, PackedScene scene, float turn)
    {
        foreach (MeshInstance3D shape in body.GetChildren().OfType<MeshInstance3D>()) shape.Visible = false;
        var model = scene.Instantiate<Node3D>();
        model.Name = "PropModel";
        // The body stands at its provisional half height: the prop's origin (its floor point) goes on the floor.
        model.Transform = new Transform3D(new Basis(Vector3.Up, turn).Scaled(Vector3.One * (float)TempleArchitecture.KitScale), new Vector3(0, -body.Position.Y, 0));
        body.AddChild(model);
        body.SetMeta("prop_model", name);
        _propCount++;
        return model;
    }

    private void BuildProps()
    {
        _propSunkSquares.Clear(); _chestModels.Clear(); _propCount = 0;
        var squares = _layout!.Floors.Select(f => f.Square).ToHashSet();
        foreach (PreviewObject obj in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery))
        {
            if (!PropModels.TryGetValue(ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF), out var prop) || PropScene(prop.Model) is not { } scene) continue;
            AddProp(_bodies[obj.Source.Key], prop.Model, scene, prop.Turn);
            if (prop.Model != "Bacia_Rebaixada_tempsf03" || FalloutGrid.SquareAt(FalloutGrid.HexCenter(obj.Source.Header.Tile)) is not int anchor) continue;
            foreach (var (x, z) in BasinSquares)
                if (squares.Contains(anchor - x + 100 * z)) _propSunkSquares.Add(anchor - x + 100 * z);
        }
        // The chest keeps its container state (contents, special, caption); the model's lid follows the provisional one.
        if (PropScene(KitChest) is { } chest)
            foreach (var (key, visual) in _containerVisuals.Where(c => _lookup.Values.Any(o => o.Source.Key == c.Key && o.Source.Header.Pid == ChestPid)))
            {
                Node3D model = AddProp(visual.Body, KitChest, chest, 0);
                visual.Contents.Visible = false;
                if (model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player && player.HasAnimation(ChestClip))
                    _chestModels[key] = player;
            }
        RefreshContainerVisuals(true);
    }

    // Open when the provisional lid is open (an emptied ordinary container), shut otherwise.
    private void PoseChestModel(string key, bool open)
    {
        if (!_chestModels.TryGetValue(key, out AnimationPlayer? player) || !IsInstanceValid(player)) return;
        player.Play(ChestClip); player.Seek(open ? player.GetAnimation(ChestClip).Length : 0, true); player.Pause();
    }

    private void CheckTempleProps(int elevation)
    {
        if (PropModels.Values.Select(p => p.Model).Distinct().Any(m => PropScene(m) == null)) return;
        var expected = _layout!.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery
            && PropModels.ContainsKey(ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF))).ToArray();
        foreach (PreviewObject obj in expected)
        {
            StaticBody3D body = _bodies[obj.Source.Key];
            if (body.GetNodeOrNull<Node3D>("PropModel") is not { } model || body.GetChildren().OfType<MeshInstance3D>().Any(m => m.Visible)
                || Mathf.Abs(body.Position.Y + model.Position.Y) > .001f || body.GetChild<CollisionShape3D>(1) == null)
                throw new InvalidDataException($"Scenery {obj.Source.Key} has no kit prop on the floor in place of its shapes.");
        }
        int basins = expected.Count(o => ArtName("art/scenery/scenery.lst", o.Source.Header.Fid & 0xFFF).Equals("tempsf03.frm", StringComparison.OrdinalIgnoreCase));
        if (_propSunkSquares.Count != basins * BasinSquares.Length) throw new InvalidDataException("A sunken basin did not clear its 4 floor squares.");
        if (_architectureFloor.Any(c => c.GetMeta("source_squares").AsInt32Array().Any(_propSunkSquares.Contains))) throw new InvalidDataException("Kit floor tile laid over a sunken basin.");
        GD.Print($"TEMPLE_PROPS_LAYER_OK: elevation {elevation}; {expected.Length} scenery props, {_chestModels.Count} chests, {basins} sunken basins ({_propSunkSquares.Count} floor squares cleared).");
    }
}
