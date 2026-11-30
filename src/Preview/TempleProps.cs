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
    // brazr001 (12x lit standing braziers) and brazr002 (2x blazing braziers flanking Cameron's Vault exit door)
    // share the pedestal brazier mesh with HD animated fire attached at Braseiro_Chama; tempsf06 stays unlit.
    private static readonly Dictionary<string, (string Model, float Turn)> PropModels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tempsf03.frm"] = ("Bacia_Rebaixada_tempsf03", 0), ["tempsf04.frm"] = ("Mesa_Pedra_tempsf04_05", 0),
        ["tempsf05.frm"] = ("Mesa_Pedra_tempsf04_05", Mathf.Pi / 2), ["tempsf06.frm"] = ("Braseiro_Pedestal_tempsf06", 0),
        ["brazr001.frm"] = ("Braseiro_Pedestal_tempsf06", 0), ["brazr002.frm"] = ("Braseiro_Pedestal_tempsf06", 0),
        ["firepit.frm"] = ("Fogueira_Cameron_firepit", 0), ["acavcol1.frm"] = ("Coluna_Caverna_acavcol1", 0)
    };
    private const string KitChest = "Bau_Madeira_chest1", KitTorch = "Tocha_Parede_atorch4", ChestClip = "Abrir";
    private const int ChestPid = 245;
    // The Temple's other containers (item art) take models from the shared props library, in source units (1 unit =
    // 1.43 cm) at the kit's 0.75 scale: a small pot (arvase1) and the bones (arbones).
    private const string ContainerDirectory = "res://Assets/Containers/";
    private const float SourceUnitScale = .0142875f * (float)TempleArchitecture.KitScale;
    private static readonly Dictionary<string, string> ContainerModels = new(StringComparer.OrdinalIgnoreCase)
    {
        // arbones is a whole human skeleton: FO4's bare skeleton (modelled slumped upright), laid on its back.
        ["arvase1.frm"] = "MS09AncientPot.glb", ["arbones.frm"] = "SkeletonBareBody01.glb"
    };

    /// <summary>Lays FO4's upright bare skeleton on its back (its face, glTF −Z, turned up), centred on its container and
    /// resting on the floor, and fits the container's click box to the bones.</summary>
    private static void LayDownSkeleton(StaticBody3D body, Node3D model)
    {
        model.Basis *= new Basis(Vector3.Right, Mathf.Pi / 2);
        Aabb Bounds()
        {
            Aabb? all = null;
            Transform3D toBody = body.GlobalTransform.AffineInverse();
            foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            {
                Aabb a = toBody * mi.GlobalTransform * mi.GetAabb();
                all = all is { } b ? b.Merge(a) : a;
            }
            return all ?? new Aabb();
        }
        Aabb box = Bounds();
        Vector3 centre = box.GetCenter();
        // The body sits at its provisional half height; the floor is at -body.Position.Y in its frame.
        model.Position += new Vector3(-centre.X, -body.Position.Y - box.Position.Y, -centre.Z);
        box = Bounds();
        if (body.GetChildren().OfType<CollisionShape3D>().FirstOrDefault() is { } shape)
        {
            shape.Shape = new BoxShape3D { Size = box.Size.Max(new Vector3(0.1f, 0.1f, 0.1f)) };
            shape.Position = box.GetCenter();
        }
    }
    // Meter-space revamped Arroyo & shared container models (matching original Fallout 2 FRM silhouettes 1:1):
    //   abkshlf1.frm -> rustic 2-tier wooden shelf along East (+X) tent wall, open face toward -X
    //   abkshlf2.frm -> rustic 2-tier wooden shelf along North (-Z) tent wall, open face toward +Z
    //   arvase2.frm  -> tall coiled red-brown terracotta jar (replaces white casino vase!)
    //   arvase3.frm  -> dark rounded tribal pot
    //   arvase4.frm  -> wide tapered clay bucket with blue band
    private const string ArroyoOverhaulContainerDir = "res://Assets/Arroyo/Overhaul/";
    private static readonly Dictionary<string, (string File, float TargetWidth, float Turn, float HalfX, float HalfZ)> ArroyoContainerModels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["abkshlf1.frm"] = ("res://Assets/Arroyo/Revamp/ArroyoTribalShelf.glb", 1.44f, -Mathf.Pi * 0.5f, 0.24f, 0.74f),
        ["abkshlf2.frm"] = ("res://Assets/Arroyo/Revamp/ArroyoTribalShelf.glb", 1.44f, 0f, 0.74f, 0.24f),
        ["arvase2.frm"] = ("res://Assets/Arroyo/Revamp/ArroyoTallClayJar.glb", 0.50f, 0f, 0.27f, 0.27f),
        ["arvase3.frm"] = ("res://Assets/Arroyo/Vault13/V13_VaseShort.glb", 0.44f, 0f, 0.24f, 0.24f),
        ["arvase4.frm"] = ("res://Assets/Arroyo/Vault13/V13_ClayBucket.glb", 0.56f, 0f, 0.30f, 0.30f)
    };
    // The sunken basin paves the 4 floor squares it dips into, relative to its anchor square (x east, z south).
    private static readonly (int X, int Z)[] BasinSquares = { (-1, 0), (-1, 1), (0, 0), (0, 1) };
    private readonly Dictionary<string, PackedScene?> _propScenes = new();
    private readonly HashSet<int> _propSunkSquares = new();
    private readonly Dictionary<string, AnimationPlayer> _chestModels = new();
    private int _propCount;

    private PackedScene? PropScene(string name) => PropSceneAt(KitDirectory + name + ".gltf");
    private PackedScene? PropSceneAt(string path)
    {
        if (_propScenes.TryGetValue(path, out PackedScene? scene)) return scene;
        scene = ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<PackedScene>(path)) : null;
        if (scene != null)
        {
            Node root = scene.Instantiate();
            try { foreach (MeshInstance3D part in root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) RestoreKitColors(part.Mesh); }
            finally { root.Free(); }
        }
        else GD.Print($"TEMPLE_PROP_UNAVAILABLE: {path}");
        return _propScenes[path] = scene;
    }

    private Node3D AddProp(StaticBody3D body, string name, PackedScene scene, float turn, float scale = (float)TempleArchitecture.KitScale, bool restOnFloor = false)
    {
        // Every provisional shape goes, nested ones too (a container's lid hangs from its hinge).
        foreach (MeshInstance3D shape in body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) shape.Visible = false;
        var model = scene.Instantiate<Node3D>();
        model.Name = "PropModel";
        // The body stands at its provisional half height: the prop's origin (its floor point) goes on the floor.
        model.Transform = new Transform3D(new Basis(Vector3.Up, turn).Scaled(Vector3.One * scale), new Vector3(0, -body.Position.Y, 0));
        body.AddChild(model);
        // Library models are not all built on their floor point (the bones lie around their center): rest the lowest one.
        if (restOnFloor)
        {
            float lowest = model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
                .Select(m => (m.GlobalTransform * m.GetAabb()).Position.Y).DefaultIfEmpty(0).Min();
            model.Position += new Vector3(0, -lowest, 0); // world floor is y = 0
        }
        if (!name.Contains("Bacia_Rebaixada", StringComparison.OrdinalIgnoreCase))
        {
            ApplyWallCutoutToNode(model);
            foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.On;
        }
        else
        {
            foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }
        body.SetMeta("prop_model", name);
        _propCount++;
        return model;
    }

    private void BuildProps(ResourceScope resources)
    {
        _propSunkSquares.Clear(); _chestModels.Clear(); _propCount = 0;
        var squares = _layout!.Floors.Select(f => f.Square).ToHashSet();
        // Blocking scenery (red X plates, technical outlines, red pedestals) is invisible in the kit view: it still blocks,
        // and its body stays selectable for inspection and the explosive.
        // Temple map only: outdoors, blocking rocks and plants keep their shapes or Nature models.
        foreach (PreviewObject blocker in _layout.Objects.Where(o => _map!.Prefix.Header.MapIndex == 3 && EntityPresentation.Role(o.Source) == EntityVisualRole.Barrier))
        {
            StaticBody3D body = _bodies[blocker.Source.Key];
            foreach (MeshInstance3D shape in body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) shape.Visible = false;
            body.SetMeta("kit_invisible_blocker", true);
        }
        foreach (PreviewObject obj in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery))
        {
            string art = ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF);
            if (!PropModels.TryGetValue(art, out var prop) || PropScene(prop.Model) is not { } scene) continue;
            StaticBody3D body = _bodies[obj.Source.Key];
            Node3D model = AddProp(body, prop.Model, scene, prop.Turn);

            // Attach HD Fallout 4 animated fire + glowing coal beds directly under PropModel (so IsUnderProp stays true!)
            // Disable shadow casting on the lit brazier bowl & firepit ring themselves so their wide rims do not cast
            // a huge artificial black shadow umbrella right under their own OmniLight3D onto the surrounding floor/basin!
            if (art.Equals("brazr001.frm", StringComparison.OrdinalIgnoreCase)
                || art.Equals("brazr002.frm", StringComparison.OrdinalIgnoreCase))
            {
                foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                bool blazing = art.Equals("brazr002.frm", StringComparison.OrdinalIgnoreCase);
                IgniteKitCoalBed(model, blazing ? 4.8f : 3.6f, resources);
                Vector3 chama = model.GetNodeOrNull<Node3D>("Braseiro_Chama")?.Position ?? new Vector3(0f, 2.24f, 0f);
                Vector3 worldFire = body.Position + model.Position + chama * (float)TempleArchitecture.KitScale;
                AttachTempleHdFire(model, chama, worldFire,
                    blazing ? TempleFireKind.BlazingBrazier : TempleFireKind.Brazier, obj.Source.Header.Tile, resources,
                    invParentScale: 1f / (float)TempleArchitecture.KitScale);
            }
            else if (art.Equals("firepit.frm", StringComparison.OrdinalIgnoreCase))
            {
                foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                    mi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                IgniteKitCoalBed(model, 5.2f, resources);
                Vector3 chama = model.GetNodeOrNull<Node3D>("Fogueira_Chama")?.Position ?? new Vector3(0f, 0.50f, 0f);
                Vector3 worldFire = body.Position + model.Position + chama * (float)TempleArchitecture.KitScale;
                AttachTempleHdFire(model, chama, worldFire,
                    TempleFireKind.Firepit, obj.Source.Header.Tile, resources,
                    invParentScale: 1f / (float)TempleArchitecture.KitScale);
            }

            if (prop.Model != "Bacia_Rebaixada_tempsf03" || FalloutGrid.SquareAt(FalloutGrid.HexCenter(obj.Source.Header.Tile)) is not int anchor) continue;
            var cutCenters = new List<GroundPoint>(BasinSquares.Length);
            foreach (var (x, z) in BasinSquares)
            {
                int sq = anchor - x + 100 * z;
                if (squares.Contains(sq))
                {
                    _propSunkSquares.Add(sq);
                    cutCenters.Add(FalloutGrid.SquareCenter(sq) - _layout.Origin);
                }
            }
            // Align Bacia_Rebaixada_tempsf03 seamlessly with its 4 cut floor squares (fixes even-row 1.0m Z overhang
            // in the left scorpion room at hex 20124 so zero floor tiles overlap the sunken stone basin!).
            if (cutCenters.Count == BasinSquares.Length)
            {
                double avgZ = cutCenters.Average(p => p.Z);
                double meshCenterZ = obj.Position.Z + 0.125; // Bacia GLTF bounds Z center at KitScale 0.75
                float dz = (float)(avgZ - meshCenterZ);
                if (MathF.Abs(dz) > 0.25f)
                    model.Position += new Vector3(0f, 0f, dz);
            }
        }
        int currentMapId = _campaign?.CurrentMap ?? _map?.Prefix.Header.MapIndex ?? -1;
        ArroyoStructureCluster[] arroyoYurts = ArroyoSceneryCatalog.IsArroyoExteriorMap(currentMapId)
            ? ArroyoSceneryCatalog.BuildStructures(currentMapId, _layout.Objects)
                .Where(c => c.Category == ArroyoSceneryCategory.Yurt)
                .ToArray()
            : Array.Empty<ArroyoStructureCluster>();

        void ApplyContainerYurtClearance(Node3D model, PreviewObject item, float halfX, float halfZ)
        {
            if (arroyoYurts.Length == 0) return;
            GroundPoint nudged = ArroyoSceneryCatalog.ComputeYurtClearancePosition(item.Position, halfX, halfZ, arroyoYurts);
            float dx = (float)(nudged.X - item.Position.X);
            float dz = (float)(nudged.Z - item.Position.Z);
            if (MathF.Abs(dx) > 1e-4f || MathF.Abs(dz) > 1e-4f)
                model.Position += new Vector3(dx, 0f, dz);
        }

        // The chest keeps its container state (contents, special, caption); the model's lid follows the provisional one.
        if (PropScene(KitChest) is { } chest)
            foreach (var (key, visual) in _containerVisuals.Where(c => _lookup.Values.Any(o => o.Source.Key == c.Key && o.Source.Header.Pid == ChestPid)))
            {
                Node3D model = AddProp(visual.Body, KitChest, chest, 0);
                if (_lookup.Values.FirstOrDefault(o => o.Source.Key == key) is { } chestItem)
                    ApplyContainerYurtClearance(model, chestItem, 0.44f, 0.36f);
                visual.Contents.Visible = false;
                if (model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player && player.HasAnimation(ChestClip))
                    _chestModels[key] = player;
            }
        foreach (var (key, visual) in _containerVisuals)
        {
            PreviewObject? item = _lookup.Values.FirstOrDefault(o => o.Source.Key == key);
            if (item == null || visual.Body.HasMeta("prop_model")) continue;
            string art = ArtName("art/items/items.lst", item.Source.Header.Fid & 0xFFF);
            if (ContainerModels.TryGetValue(art, out string? file) && PropSceneAt(ContainerDirectory + file) is { } scene)
            {
                Node3D model = AddProp(visual.Body, file, scene, 0, SourceUnitScale, true);
                if (art.Equals("arbones.frm", StringComparison.OrdinalIgnoreCase)) LayDownSkeleton(visual.Body, model);
                ApplyContainerYurtClearance(model, item, 0.28f, 0.28f);
                continue;
            }
            if (ArroyoContainerModels.TryGetValue(art, out var arroyoContainer))
            {
                string fullPath = arroyoContainer.File.StartsWith("res://", StringComparison.OrdinalIgnoreCase)
                    ? arroyoContainer.File
                    : ArroyoOverhaulContainerDir + arroyoContainer.File;
                if (PropSceneAt(fullPath) is not { } arroyoScene) continue;
                // Measure exported meter-space bounds across full node hierarchy so each shelf/jar sits centered & flush on the ground.
                Node probe = arroyoScene.Instantiate();
                float maxHoriz = 1f;
                Vector3 centerOffset = Vector3.Zero;
                try
                {
                    Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), max = -min;
                    void Visit(Node node, Transform3D parent)
                    {
                        Transform3D tf = node is Node3D n ? parent * n.Transform : parent;
                        if (node is MeshInstance3D { Mesh: { } mesh })
                        {
                            Aabb b = mesh.GetAabb();
                            for (int i = 0; i < 8; i++)
                            {
                                Vector3 pt = tf * b.GetEndpoint(i);
                                min = min.Min(pt);
                                max = max.Max(pt);
                            }
                        }
                        foreach (Node child in node.GetChildren()) Visit(child, tf);
                    }
                    Visit(probe, Transform3D.Identity);
                    if (min.IsFinite() && max.IsFinite())
                    {
                        maxHoriz = MathF.Max(0.05f, MathF.Max(max.X - min.X, max.Z - min.Z));
                        centerOffset = new Vector3((min.X + max.X) * 0.5f, 0f, (min.Z + max.Z) * 0.5f);
                    }
                }
                finally { probe.Free(); }
                float scale = arroyoContainer.TargetWidth / maxHoriz;
                string propName = Path.GetFileName(fullPath);
                Node3D model = AddProp(visual.Body, propName, arroyoScene, arroyoContainer.Turn, scale, true);
                if (centerOffset.LengthSquared() > 1e-6f)
                    model.Position -= new Basis(Vector3.Up, arroyoContainer.Turn).Scaled(Vector3.One * scale) * centerOffset;
                ApplyContainerYurtClearance(model, item, arroyoContainer.HalfX, arroyoContainer.HalfZ);
            }
        }
        RefreshContainerVisuals(true);
    }

    /// <summary>
    /// Resolves the exact 3D PackedScene used in the world for a lootable container so the transfer screen
    /// displays the same 3D model (with open-lid pose for chests and 3/4 shelf/jar framing).
    /// </summary>
    private (PackedScene? Scene, string? SourcePath, float InitialYaw, string? PoseClipAtEnd) ResolveContainerPreviewModel(FalloutRemake.Import.MapObject owner)
    {
        if (owner.Header.Pid == ChestPid)
        {
            string chestPath = KitDirectory + KitChest + ".gltf";
            return (PropScene(KitChest), chestPath, -0.45f, ChestClip);
        }
        if ((owner.Header.Pid >> 24) != 0)
            return (null, null, 0f, null);

        string art = ArtName("art/items/items.lst", owner.Header.Fid & 0xFFF);
        if (ContainerModels.TryGetValue(art, out string? file))
        {
            string full = ContainerDirectory + file;
            return (PropSceneAt(full), full, -0.35f, null);
        }
        if (ArroyoContainerModels.TryGetValue(art, out var arroyoContainer))
        {
            string full = arroyoContainer.File.StartsWith("res://", StringComparison.OrdinalIgnoreCase)
                ? arroyoContainer.File
                : ArroyoOverhaulContainerDir + arroyoContainer.File;
            float yaw = art.StartsWith("abkshlf", StringComparison.OrdinalIgnoreCase) ? -0.40f : -0.25f;
            return (PropSceneAt(full), full, yaw, null);
        }
        return (null, null, 0f, null);
    }

    // Open when the provisional lid is open (an emptied ordinary container), shut otherwise.
    private void PoseChestModel(string key, bool open)
    {
        if (!_chestModels.TryGetValue(key, out AnimationPlayer? player) || !IsInstanceValid(player)) return;
        player.Play(ChestClip); player.Seek(open ? player.GetAnimation(ChestClip).Length : 0, true); player.Pause();
    }

    private static bool IsUnderProp(Node node)
    {
        for (Node? n = node; n != null; n = n.GetParent()) if (n.Name == "PropModel") return true;
        return false;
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
        // Blockers drawn by a kit prop (stone tables) show the prop, not their provisional shapes.
        var blockers = _layout.Objects.Where(o => _map!.Prefix.Header.MapIndex == 3 && EntityPresentation.Role(o.Source) == EntityVisualRole.Barrier).ToArray();
        if (blockers.FirstOrDefault(b => _bodies[b.Source.Key].FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Any(m => m.Visible && !IsUnderProp(m))) is { } shown)
            throw new InvalidDataException($"A blocking scenery shape is drawn in the kit view: {shown.Source.Key} hex {shown.Source.Header.Tile} pid 0x{shown.Source.Header.Pid:X8} "
                + string.Join(",", _bodies[shown.Source.Key].FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.Visible && !IsUnderProp(m)).Select(m => m.GetPath().ToString().Split('/').Last())));
        foreach (var key in _containerVisuals.Where(c => c.Value.Body.HasMeta("prop_model")).Select(c => c.Key))
            if (_containerVisuals[key].Body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Any(m => m.Visible && !IsUnderProp(m)))
                throw new InvalidDataException($"Provisional container shapes drawn over the chest {key}.");
        var containers = _containerVisuals.Where(c => _lookup.Values.FirstOrDefault(o => o.Source.Key == c.Key) is { } item
            && (item.Source.Header.Pid == ChestPid
                || ContainerModels.ContainsKey(ArtName("art/items/items.lst", item.Source.Header.Fid & 0xFFF))
                || ArroyoContainerModels.ContainsKey(ArtName("art/items/items.lst", item.Source.Header.Fid & 0xFFF)))).ToArray();
        if (containers.Any(c => !c.Value.Body.HasMeta("prop_model"))) throw new InvalidDataException("A Temple container kept its provisional box.");
        GD.Print($"TEMPLE_PROPS_LAYER_OK: elevation {elevation}; {blockers.Length} blockers invisible; {expected.Length} scenery props, {_chestModels.Count} chests, {containers.Length - _chestModels.Count} pots and bones, {basins} sunken basins ({_propSunkSquares.Count} floor squares cleared).");
    }
}
