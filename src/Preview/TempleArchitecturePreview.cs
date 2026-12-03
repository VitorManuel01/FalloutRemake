using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const string KitDirectory = "res://Assets/TempleOfTrials/Godot_Cega_Inca_glTF/";
    // The cega inca kit has no vines: the Modular v2 ones stay, pressed from its 0.95 m wall onto the 0.45 m one.
    private const string VinesDirectory = "res://Assets/TempleOfTrials/Godot_Modular_glTF/";
    private const float VinesDepth = .45f / .95f;
    private const string KitFloor = "Tile_Piso_Inca_1.73x2.0";
    // Hierarchies kept whole: the pit replacing arhole1-4 and the acavedr4 door with its "Abrir" clip.
    private const string KitPit = "Fosso_arhole_22118", KitDoor = "Porta_Templo_acavedr4", KitDoorClip = "Abrir";
    private const float PitSink = -10.5f;
    // The sealed wall the Temple's explosive opens (acavedr2, PID 0x020003A4, TempleBarrierEffectProposal's barrier) stands
    // in an Arco_Vao archway like the doors; the scenery replacement (acavedr3) swaps it for the blasted one.
    private const int SealedWallPid = 0x020003A4;
    private const string KitSealedWall = "Porta_Falsa_Pedra", KitBlastedWall = "Porta_Falsa_Pedra_Explodida";
    // The iron arch around an Arco_Vao opening (rim, studs, keystone, plinths) is the door's Arch_Frame node, in the
    // archway's own frame; the sealed wall's archway takes it alone.
    private const string KitArchFrame = KitDoor + "/Arch_Frame";
    // Pipe outlets (tempsf01/02, pro_scen "Wall") and wall torches (atorch3-5) hang on the wall lines.
    private static readonly int[] PipePids = { 0x02000640, 0x02000641 };
    private static readonly int[] TorchPids = { 0x0200055D, 0x0200055E, 0x0200055F };
    private static string KitMesh(ArchitectureModule module, bool vines) => (module, vines) switch
    {
        (ArchitectureModule.DoorArch, _) => "Arco_Vao_4m", (ArchitectureModule.PassageArch, _) => "Arco_Completo_4m",
        (ArchitectureModule.TorchWall, _) => "Parede_Cega_Inca_2m_Pilar_Tocha", (ArchitectureModule.PipeWall, _) => "Parede_Cega_Inca_2m_Tubo",
        (ArchitectureModule.PipePairWall, _) => "Parede_Cega_Inca_2m_Tubos_Duplos",
        (ArchitectureModule.Corner1, _) => "Parede_Cega_Inca_L_1m", (ArchitectureModule.Corner2, _) => "Parede_Cega_Inca_L_2m",
        (ArchitectureModule.Tee1, _) => "Parede_Cega_Inca_T_1m", (ArchitectureModule.Tee2, _) => "Parede_Cega_Inca_T_2m",
        (ArchitectureModule.Cross1, _) => "Parede_Cega_Inca_Cruz_1m", (ArchitectureModule.Cross2, _) => "Parede_Cega_Inca_Cruz_2m",
        (ArchitectureModule.End1, _) => "Parede_Cega_Inca_Ponta_1m", (ArchitectureModule.End2, _) => "Parede_Cega_Inca_Ponta_2m",
        (ArchitectureModule.Wall1, false) => "Parede_Cega_Inca_1m", (ArchitectureModule.Wall2, false) => "Parede_Cega_Inca_2m",
        (ArchitectureModule.Wall4, false) => "Parede_Cega_Inca_4m", (ArchitectureModule.Pillar, false) => "Pilar_Pedra_Inca",
        (ArchitectureModule.Wall1, true) => "Vinhas_Parede_1m", (ArchitectureModule.Wall2, true) => "Vinhas_Parede",
        (ArchitectureModule.Wall4, true) => "Vinhas_Parede_4m", _ => "Vinhas_Pilar"
    };
    private static int KitMetres(ArchitectureModule module) => module switch
    {
        ArchitectureModule.Wall2 or ArchitectureModule.TorchWall or ArchitectureModule.PipeWall or ArchitectureModule.PipePairWall
            or ArchitectureModule.Corner2 or ArchitectureModule.Tee2 or ArchitectureModule.Cross2 or ArchitectureModule.End2 => 2,
        ArchitectureModule.Wall4 or ArchitectureModule.DoorArch or ArchitectureModule.PassageArch => 4, _ => 1
    };
    // Pilar_Tocha's Tocha_Encaixe empty, in kit metres from the module origin (along, front, up).
    private static readonly Vector3 TorchSocket = new(1.0f, .425f, 1.8f);

    private sealed record ArchitecturePart(GeometryInstance3D Node, string[] Keys, ArchitecturePiece? Piece = null);
    private sealed record KitDoorModel(PreviewObject Door, Node3D Model, AnimationPlayer Player)
    {
        public bool? Open { get; set; }
    }
    private Dictionary<string, Mesh>? _kit;
    private readonly Dictionary<string, PackedScene> _kitScenes = new();
    private readonly Dictionary<string, KitDoorModel> _kitDoors = new();
    private TemplePitPlan? _pit;
    private Node3D? _pitModel;
    private int _pitSunkSquares;
    private string _kitStatus = "Kit do templo não carregado.";
    private bool _architectureEnabled = true;
    private bool ArchitectureActive => _architectureEnabled && _kit != null;
    private ResourceCatalog? _artLists;
    private Node3D? _architecture;
    private MultiMeshInstance3D[] _architectureFloor = Array.Empty<MultiMeshInstance3D>();
    private readonly List<ArchitecturePart> _architectureParts = new();
    private WallPlan? _wallPlan;
    private int _architectureLights, _architectureTorches, _architectureFloorTiles;
    private Godot.Environment? _environment;
    private DirectionalLight3D? _sun;

    private void LoadKit()
    {
        var meshes = new Dictionary<string, Mesh>();
        var stone = new[] { ArchitectureModule.Wall1, ArchitectureModule.Wall2, ArchitectureModule.Wall4, ArchitectureModule.Pillar, ArchitectureModule.DoorArch,
                ArchitectureModule.PassageArch, ArchitectureModule.TorchWall, ArchitectureModule.PipeWall, ArchitectureModule.PipePairWall,
                ArchitectureModule.Corner1, ArchitectureModule.Corner2, ArchitectureModule.Tee1, ArchitectureModule.Tee2, ArchitectureModule.Cross1,
                ArchitectureModule.Cross2, ArchitectureModule.End1, ArchitectureModule.End2 }
            .Select(m => KitMesh(m, false)).Append(KitFloor);
        var vines = new[] { ArchitectureModule.Wall1, ArchitectureModule.Wall2, ArchitectureModule.Wall4, ArchitectureModule.Pillar }.Select(m => KitMesh(m, true));
        // The sealed wall pair is optional too: without it the barrier keeps its provisional shapes.
        foreach (var (name, directory, required) in stone.Select(n => (n, KitDirectory, true)).Concat(vines.Select(n => (n, VinesDirectory, false)))
                     .Concat(new[] { (KitSealedWall, KitDirectory, false), (KitBlastedWall, KitDirectory, false) }))
        {
            string path = directory + name + ".gltf";
            if (!ResourceLoader.Exists(path))
            {
                // Vines are decoration: without the old kit the walls stay bare.
                if (!required) { GD.Print($"TEMPLE_KIT_VINES_UNAVAILABLE: {path}"); continue; }
                _kitStatus = $"Kit do templo ausente ({name}.gltf); formas provisórias mantidas."; GD.Print($"TEMPLE_KIT_UNAVAILABLE: {path}"); return;
            }
            var scene = _resources.Own(ResourceLoader.Load<PackedScene>(path));
            Node root = scene.Instantiate();
            try
            {
                Mesh? mesh = (root as MeshInstance3D ?? root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().FirstOrDefault())?.Mesh;
                if (mesh == null) { _kitStatus = $"Kit do templo sem malha em {name}.gltf; formas provisórias mantidas."; return; }
                RestoreKitColors(mesh);
                meshes.Add(name, mesh);
            }
            finally { root.Free(); }
        }
        // The door completes the archway frame (rim, studs, plinths), so it is required; the pit is optional.
        _kitScenes.Clear();
        foreach (var (name, required) in new[] { (KitDoor, true), (KitPit, false) })
        {
            string path = KitDirectory + name + ".gltf";
            if (!ResourceLoader.Exists(path))
            {
                if (!required) { GD.Print($"TEMPLE_KIT_PIT_UNAVAILABLE: {path}"); continue; }
                _kitStatus = $"Kit do templo ausente ({name}.gltf); formas provisórias mantidas."; GD.Print($"TEMPLE_KIT_UNAVAILABLE: {path}"); return;
            }
            var scene = _resources.Own(ResourceLoader.Load<PackedScene>(path));
            Node root = scene.Instantiate();
            try
            {
                foreach (MeshInstance3D part in root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                {
                    RestoreKitColors(part.Mesh);
                    if (name == KitDoor && part.Name == "Arch_Frame" && part.Mesh != null) meshes[KitArchFrame] = part.Mesh;
                }
            }
            finally { root.Free(); }
            _kitScenes.Add(name, scene);
        }
        _kit = meshes; _kitStatus = $"Kit do templo · {meshes.Count} módulos{(_kitScenes.ContainsKey(KitPit) ? " · fosso" : "")}";
        GD.Print($"TEMPLE_KIT_READY: {meshes.Count} modules and {_kitScenes.Count} scenes from {KitDirectory}");
    }
    // Same fix as addons/temple_kit_import, in case the scene was imported without the plugin:
    // Godot 4.7.x drops COLOR_0 (baked tint and cavity AO) on the first primitive (godot#120625).
    private static void RestoreKitColors(Mesh? mesh)
    {
        if (mesh == null) return;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
            if (mesh.SurfaceGetMaterial(i) is BaseMaterial3D material
                && (material.ResourceName.StartsWith("M_Temple_", StringComparison.Ordinal) || material.ResourceName.StartsWith("M_Dry_Vines", StringComparison.Ordinal)))
                material.VertexColorUseAsAlbedo = true;
    }

    // Kit walls: the temple's own wall art (temple##.frm). The cave rock walls around it (ca###) and the invisible
    // blockers (block.frm) are not drawn: outside the temple stays black.
    private bool IsArchitectureWall(PreviewObject obj) => !obj.Hidden && obj.Kind == PreviewKind.Wall
        && ArtName("art/walls/walls.lst", obj.Source.Header.Fid & 0xFFF).StartsWith("temple", StringComparison.OrdinalIgnoreCase);
    // Invisible blocking block.frm walls/scenery: the footprint of a wall sprite, never drawn as stone.
    private bool IsWallFiller(PreviewObject obj)
    {
        if ((obj.Source.Header.Flags & (HexNavigation.Hidden | HexNavigation.NoBlock)) != 0) return false;
        string list = obj.Kind switch { PreviewKind.Wall => "art/walls/walls.lst", PreviewKind.Scenery => "art/scenery/scenery.lst", _ => "" };
        return list.Length != 0 && ArtName(list, obj.Source.Header.Fid & 0xFFF).StartsWith("block", StringComparison.OrdinalIgnoreCase);
    }
    private string ArtName(string list, int index)
    {
        try { return _artLists?.ListEntry(list, index, ".frm") ?? ""; }
        catch (InvalidDataException) { return ""; }
    }
    private bool IsTempleFloor(PreviewFloor floor) => ArtName("art/tiles/tiles.lst", (int)(floor.Raw & 0xFFF)).StartsWith("tepflr", StringComparison.OrdinalIgnoreCase);

    // Where each original wall sprite stands (WallFootprint) and what its art is (TempleArchitecture.ArtShape).
    private WallSource WallSourceOf(PreviewObject wall, Dictionary<(int, int), SpriteSilhouette?> sprites)
    {
        ObjectHeader h = wall.Source.Header;
        string art = ArtName("art/walls/walls.lst", h.Fid & 0xFFF);
        if (!sprites.TryGetValue((h.Fid, h.Rotation), out SpriteSilhouette? sprite))
        {
            try { sprite = art.Length == 0 ? null : SpriteSilhouette.Decode(_artLists!.Read("art/walls/" + art), h.Rotation); }
            catch (Exception e) when (e is InvalidDataException or FileNotFoundException or KeyNotFoundException) { sprite = null; }
            sprites[(h.Fid, h.Rotation)] = sprite;
        }
        WallArtShape shape = TempleArchitecture.ArtShape(art);
        WallSegment[] segments = sprite == null ? Array.Empty<WallSegment>()
            : WallFootprint.Of(sprite, h.Tile, h.X, h.Y, _layout!.Origin, shape is WallArtShape.ArchHalfX or WallArtShape.ArchHalfZ ? WallFootprint.ArchJambBand : 0);
        return new WallSource(h.Tile, shape, segments);
    }
    // A torch faces the original light emitter on the walkable hex beside it; a pipe outlet faces the camera side.
    private PreviewObject? TorchEmitter(PreviewObject torch) => _layout!.Objects.Where(l => EntityPresentation.Role(l.Source) == EntityVisualRole.LightSource
            && FalloutGrid.Distance(l.Source.Header.Tile, torch.Source.Header.Tile) <= 2)
        .MinBy(l => FalloutGrid.Distance(l.Source.Header.Tile, torch.Source.Header.Tile));

    private void BuildArchitecture()
    {
        _architectureParts.Clear(); _architectureFloor = Array.Empty<MultiMeshInstance3D>(); _wallPlan = null;
        _validatedTempleWallSource = null;
        _architectureLights = _architectureTorches = _architectureFloorTiles = 0; _architecture = null;
        _kitDoors.Clear(); _pit = null; _pitModel = null; _pitSunkSquares = 0;
        ClearTempleCaveAndFireState();
        ApplyLightingMode();
        if (!ArchitectureActive || _layout == null) return;
        using var resources = new ResourceScope();
        _architecture = new Node3D { Name = "TempleArchitecture" }; _world.AddChild(_architecture);
        var walls = _layout.Objects.Where(IsArchitectureWall).ToArray();
        var fillers = _layout.Objects.Where(IsWallFiller).ToArray();
        var doors = _layout.Objects.Where(IsTempleDoor).ToArray();
        bool isKlamathGrazing = _campaign != null && KlamathGrazingCatalog.IsKlamathGrazingMap(_campaign.CurrentMap);
        var torches = isKlamathGrazing
            ? Array.Empty<PreviewObject>()
            : _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery && TorchPids.Contains(o.Source.Header.Pid)).ToArray();
        var pipes = _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery && PipePids.Contains(o.Source.Header.Pid)).ToArray();
        var sealedWalls = _kit!.ContainsKey(KitSealedWall) && _kit.ContainsKey(KitBlastedWall)
            ? _layout.Objects.Where(o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == SealedWallPid).ToArray() : Array.Empty<PreviewObject>();
        if (walls.Length > 0 || doors.Length > 0 || torches.Length > 0 || pipes.Length > 0 || sealedWalls.Length > 0)
        {
            var sprites = new Dictionary<(int, int), SpriteSilhouette?>();
            var mounts = torches.Select(t => new WallMount(t.Source.Header.Tile, WallMountKind.Torch, t.Position, TorchEmitter(t)?.Position ?? new GroundPoint(t.Position.X, t.Position.Z + 1)))
                .Concat(pipes.Select(p => new WallMount(p.Source.Header.Tile, WallMountKind.Pipe, p.Position, new GroundPoint(p.Position.X + 1, p.Position.Z + 1))));
            // Every hex the source leaves walkable (doors open) stays clear of stone.
            var open = new HexNavigation(_map!.ObjectLayers.Single(l => l.Elevation == _layout.Elevation).Objects, _layout.Elevation,
                o => new ObjectTraversalState(PreviewLayout.Kind(o) == PreviewKind.Door ? o.Header.Flags | HexNavigation.NoBlock : o.Header.Flags, null));
            GroundPoint origin = _layout.Origin;
            var walkable = Enumerable.Range(0, 40000).Where(open.Walkable).Select(t => FalloutGrid.HexCenter(t) - origin).ToArray();
            _wallPlan = TempleArchitecture.PlanWalls(walls.Select(w => WallSourceOf(w, sprites)), _layout.Origin,
                doors.Concat(sealedWalls).Select(o => o.Source.Header.Tile), mounts, walkable);
            var keysAt = walls.Concat(doors).Concat(torches).Concat(pipes).GroupBy(o => o.Source.Header.Tile)
                .ToDictionary(g => g.Key, g => g.Select(o => o.Source.Key).ToArray());
            // Blocker plates are the sprites' footprints: under or beside the stone they would only poke through it, and
            // a pipe outlet's plate is replaced by the pipe wall. Their bodies stay selectable.
            var mounted = _wallPlan.Pieces.Where(p => p.Module is ArchitectureModule.PipeWall or ArchitectureModule.PipePairWall).SelectMany(p => p.Tiles).ToHashSet();
            foreach (PreviewObject plate in fillers.Where(o => o.Kind == PreviewKind.Scenery && _wallPlan.Draws(o.Position, .9))
                         .Concat(pipes.Where(p => mounted.Contains(p.Source.Header.Tile))))
                foreach (MeshInstance3D part in _bodies[plate.Source.Key].GetChildren().OfType<MeshInstance3D>()) part.Visible = false;
            float k = (float)TempleArchitecture.KitScale;
            foreach (ArchitecturePiece piece in _wallPlan.Pieces)
            {
                string[] keys = piece.Tiles.SelectMany(t => keysAt.GetValueOrDefault(t, Array.Empty<string>())).ToArray();
                Transform3D transform;
                bool vines = piece.Vines;
                if (piece.Module == ArchitectureModule.Pillar)
                {
                    int turn = (int)((uint)piece.Tiles[0] * 2654435761u >> 30);
                    vines = turn == 0 && piece.Tiles[0] % 3 == 0;
                    transform = new Transform3D(new Basis(Vector3.Up, turn * Mathf.Pi / 2).Scaled(Vector3.One * k), Point(piece.Origin, 0));
                }
                else
                {
                    // Kit +X runs along Direction; its front (glTF +Z) lands on the piece's left normal, so a joint's +Y arm
                    // (glTF -Z) lands on the right normal. Joints have arms of exactly 1 or 2 kit metres: uniform scale.
                    float yaw = Mathf.Atan2(-(float)piece.Direction.Z, (float)piece.Direction.X);
                    var scale = new Vector3((float)piece.Length / KitMetres(piece.Module), k, k * (float)piece.ThicknessScale);
                    transform = new Transform3D(new Basis(Vector3.Up, yaw) * Basis.FromScale(scale), Point(piece.Origin, 0));
                }
                AddArchitecturePart($"{piece.Module}_{piece.Tiles[0]}", KitMesh(piece.Module, false), transform, keys, piece);
                if (vines && piece.Module is ArchitectureModule.Wall1 or ArchitectureModule.Wall2 or ArchitectureModule.Wall4 or ArchitectureModule.Pillar
                    && _kit!.ContainsKey(KitMesh(piece.Module, true)))
                    AddArchitecturePart($"Vines_{piece.Tiles[0]}", KitMesh(piece.Module, true),
                        piece.Module == ArchitectureModule.Pillar ? transform : transform * Transform3D.Identity.Scaled(new Vector3(1, 1, VinesDepth)), keys);
                if (piece.Module == ArchitectureModule.DoorArch && doors.FirstOrDefault(d => d.Source.Header.Tile == piece.Tiles[0]) is { } door)
                    AddKitDoor(door, transform, keys);
                if (piece.Module == ArchitectureModule.DoorArch && sealedWalls.FirstOrDefault(w => w.Source.Header.Tile == piece.Tiles[0]) is { } sealedWall)
                {
                    // Intact until the explosive's scenery replacement is applied, then blasted (BuildWorld rebuilds on commit).
                    bool blasted = _campaign?.Current.Scenery.Replaces(sealedWall.Source.Key) == true;
                    AddArchitecturePart($"{(blasted ? "BlastedWall" : "SealedWall")}_{sealedWall.Source.Header.Tile}", blasted ? KitBlastedWall : KitSealedWall, transform,
                        keys.Append(sealedWall.Source.Key).ToArray());
                    // The iron arch stays through the blast: only the wall inside it is blown out.
                    if (_kit!.ContainsKey(KitArchFrame)) AddArchitecturePart($"ArchFrame_{sealedWall.Source.Header.Tile}", KitArchFrame, transform, keys);
                    // The barrier stays selectable (explosive placement picks it) but the kit draws it.
                    _bodies[sealedWall.Source.Key].GetChild<MeshInstance3D>(0).Visible = false;
                }
                if (piece.Module == ArchitectureModule.DoorArch)
                    // Blockers beside the door stand for the wide original door frame: inside the archway their plates would
                    // show between the panels (or the sealed wall).
                    foreach (PreviewObject blocker in fillers.Where(o => o.Kind == PreviewKind.Scenery && InArchway(piece, o.Source.Header.Tile)))
                        foreach (MeshInstance3D part in _bodies[blocker.Source.Key].GetChildren().OfType<MeshInstance3D>()) part.Visible = false;
            }
        }
        else
        {
            _wallPlan = new WallPlan(Array.Empty<WallRun>(), Array.Empty<ArchitecturePiece>(), Array.Empty<int>());
        }
        foreach (PreviewObject wall in _layout.Objects.Where(o => o.Kind == PreviewKind.Wall))
            _bodies[wall.Source.Key].GetChild<MeshInstance3D>(0).Mesh = null; // The kit draws walls; block.frm stays invisible as in CE.
        BuildPit();
        BuildProps(resources);
        BuildArchitectureFloor(resources);
        BuildTempleCaveEnvironment(resources);
        BuildTorches(resources);
        OrientDoors();
    }
    private bool InArchway(ArchitecturePiece arch, int tile)
    {
        GroundPoint p = FalloutGrid.HexCenter(tile) - _layout!.Origin;
        double dx = p.X - arch.Origin.X, dz = p.Z - arch.Origin.Z;
        double along = dx * arch.Direction.X + dz * arch.Direction.Z, across = -dx * arch.Direction.Z + dz * arch.Direction.X;
        return along > 0 && along < arch.Length && Math.Abs(across) <= .6;
    }
    // Temple doors (acavedr4 art, PID 0x020003A6 in arcaves) stand in a kit archway; other doors keep provisional shapes.
    private bool IsTempleDoor(PreviewObject obj) => obj.Kind == PreviewKind.Door
        && ArtName("art/scenery/scenery.lst", obj.Source.Header.Fid & 0xFFF).StartsWith("acavedr4", StringComparison.OrdinalIgnoreCase);

    private void AddKitDoor(PreviewObject door, Transform3D transform, string[] keys)
    {
        // Same frame as Arco_Vao_4m: the door panels and the arch rim are placed with the arch transform.
        var model = _kitScenes[KitDoor].Instantiate<Node3D>();
        model.Name = $"Door_{door.Source.Header.Id}"; model.Transform = transform;
        ApplyWallCutoutToNode(model);
        _architecture!.AddChild(model);
        AnimationPlayer? player = model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();
        if (player == null || !player.HasAnimation(KitDoorClip)) throw new InvalidDataException($"{KitDoor}.gltf without the {KitDoorClip} clip.");
        _kitDoors[door.Source.Key] = new KitDoorModel(door, model, player);
        // The provisional box keeps its hinge pose (picking follows it) but the kit door is what is drawn.
        _bodies[door.Source.Key].GetChild<MeshInstance3D>(0).Visible = false;
    }
    // The first pose and restored states snap; a door the player uses plays the clip, backwards to close.
    private void PoseKitDoor(KitDoorModel kit, bool open, bool animate)
    {
        if (kit.Open == open && animate) return;
        AnimationPlayer player = kit.Player;
        if (kit.Open == null || !animate)
        {
            player.Play(KitDoorClip); player.Seek(open ? player.GetAnimation(KitDoorClip).Length : 0, true); player.Pause();
        }
        else if (open) player.Play(KitDoorClip);
        else player.PlayBackwards(KitDoorClip);
        kit.Open = open;
    }

    // The arhole1-4 sprites become the kit pit: anchored on their hex, the floor squares cut out under it sink out of sight.
    private void BuildPit()
    {
        if (!_kitScenes.TryGetValue(KitPit, out PackedScene? scene)) return;
        if (!_layout!.Objects.Any(o => o.Source.Header.Elevation == _layout.Elevation
                && o.Source.Header.Pid is >= TemplePit.FirstPid and <= TemplePit.LastPid))
            return;
        MapObject[] roots = _layout.Objects.Select(o => o.Source).ToArray();
        _pit = TemplePit.Find(roots, _layout.Elevation, new HexNavigation(roots, _layout.Elevation), _layout.Floors);
        if (_pit == null) return;
        float k = (float)TempleArchitecture.KitScale;
        _pitModel = scene.Instantiate<Node3D>();
        _pitModel.Name = $"TemplePit_{_pit.Anchor}";
        _pitModel.Transform = new Transform3D(Basis.Identity.Scaled(Vector3.One * k), Point(FalloutGrid.HexCenter(_pit.Anchor) - _layout.Origin, 0));
        _architecture!.AddChild(_pitModel);
        // No collision: the blocker ring already seals the pocket, and layer 1 is the picking layer.
        foreach (MeshInstance3D part in _pitModel.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            _architectureParts.Add(new(part, _pit.Keys));
        // The four flat sprites and the ring blockers under the curb stay selectable through their bodies; the pit
        // replaces their proxies.
        var ring = _pit.Ring.ToHashSet();
        foreach (string key in _pit.Keys.Concat(_layout.Objects.Where(o => ring.Contains(o.Source.Header.Tile) && IsWallFiller(o)).Select(o => o.Source.Key)))
            foreach (MeshInstance3D proxy in _bodies[key].GetChildren().OfType<MeshInstance3D>()) proxy.Visible = false;
    }
    private void AddArchitecturePart(string name, string mesh, Transform3D transform, string[] keys, ArchitecturePiece? piece = null)
    {
        var node = new MeshInstance3D { Name = name, Mesh = _kit![mesh], Transform = transform };
        ApplyWallCutoutToMesh(node);
        _architecture!.AddChild(node); _architectureParts.Add(new(node, keys, piece));
    }

    private void BuildArchitectureFloor(ResourceScope resources)
    {
        // Tile_Piso_1.73x2.0 spans one original floor square: x 0..1.734, z -2..0, walking surface at y≈0.
        // Sunken basins pave their own squares.
        var cells = _layout!.Floors.Where(f => IsTempleFloor(f) && !_propSunkSquares.Contains(f.Square)).ToArray();
        var chunks = new List<MultiMeshInstance3D>();
        foreach (var chunk in cells.GroupBy(f => (f.Square % 100 / 8, f.Square / 100 / 8)))
        {
            PreviewFloor[] squares = chunk.ToArray();
            var instances = resources.Own(new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _kit![KitFloor], InstanceCount = squares.Length });
            for (int i = 0; i < squares.Length; i++)
            {
                bool turned = ((uint)squares[i].Square * 2246822519u >> 31) != 0;
                Vector3 corner = turned ? new Vector3(.867f, 0, -1) : new Vector3(-.867f, 0, 1);
                SetMultiMeshInstanceTransform(instances, i, new Transform3D(new Basis(Vector3.Up, turned ? Mathf.Pi : 0), Point(squares[i].Position, 0) + corner));
            }
            var node = new MultiMeshInstance3D { Name = $"TempleFloor_{chunk.Key.Item1}_{chunk.Key.Item2}", Multimesh = instances,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            node.SetMeta("source_squares", squares.Select(f => f.Square).ToArray());
            _architecture!.AddChild(node); chunks.Add(node);
        }
        _architectureFloor = chunks.ToArray(); _architectureFloorTiles = cells.Length;
        // Reference cells stay for counts and filters: under kit tiles they sink below the dirt bed (the kit's open
        // joints would show them), and the surrounding cave fill (cav4009/cav4010) reads as the void around the temple.
        // Squares cut out for the pit would cap it; they go below its 9.75-unit bottom.
        var pit = (_pitModel != null ? _pit?.CutSquares : null)?.ToHashSet() ?? new HashSet<int>();
        bool arroyoExterior = _campaign != null && ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap) && cells.Length == 0;
        if (_floor?.Multimesh is { } cellsMesh)
            for (int i = 0; i < _layout.Floors.Length; i++)
            {
                if (arroyoExterior)
                {
                    SetMultiMeshInstanceColor(cellsMesh, i, ArroyoExteriorFloorColor(_layout.Floors[i]));
                    continue;
                }
                bool temple = IsTempleFloor(_layout.Floors[i]);
                bool sunkenBasin = _propSunkSquares.Contains(_layout.Floors[i].Square);
                bool playableCave = IsTempleMap && IsTemplePlayableCaveFloor(_layout.Floors[i]);
                if (sunkenBasin || (IsTempleMap && !temple && !playableCave)) SetMultiMeshInstanceTransform(cellsMesh, i, new Transform3D(Basis.Identity, Point(_layout.Floors[i].Position, -1.5f)));
                else if (temple || playableCave) SetMultiMeshInstanceTransform(cellsMesh, i, new Transform3D(Basis.Identity, Point(_layout.Floors[i].Position, -.35f)));
                if (pit.Contains(_layout.Floors[i].Square)) { SetMultiMeshInstanceTransform(cellsMesh, i, new Transform3D(Basis.Identity, Point(_layout.Floors[i].Position, PitSink))); _pitSunkSquares++; }
                SetMultiMeshInstanceColor(cellsMesh, i, temple ? new Color(.02f, .018f, .016f) : new Color(.012f, .014f, .016f));
            }
    }

    private Color ArroyoExteriorFloorColor(PreviewFloor floor)
    {
        string art = ArtName("art/tiles/tiles.lst", (int)(floor.Raw & 0xFFF));
        float jitter = (((floor.Square * 37 + (int)(floor.Raw & 0xFFF) * 17) & 7) - 3) * 0.0055f;
        // Authentic Fallout 2 tile art prefixes verified across arvillag.map (4), arbridge.map (5) and argarden.map (35):
        // edg* = Arroyo desert earth, brda*/brdb* = Great Bridge canyon chasm, gar2* = tilled crop soil,
        // road*/capb* = worn dirt paths, head* = Vault Dweller monument terrace, mnt* = rocky mountain outcrops.
        Color baseColor =
            art.StartsWith("brda", StringComparison.OrdinalIgnoreCase) || art.StartsWith("brdb", StringComparison.OrdinalIgnoreCase)
            || art.StartsWith("blk", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.085f, 0.068f, 0.055f)
            : art.StartsWith("gar2", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.24f, 0.18f, 0.12f)
            : art.StartsWith("edg", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.35f, 0.28f, 0.20f)
            : art.StartsWith("road", StringComparison.OrdinalIgnoreCase) || art.StartsWith("capb", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.41f, 0.34f, 0.25f)
            : art.StartsWith("arfl", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.32f, 0.25f, 0.17f)
            : art.StartsWith("head", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.38f, 0.34f, 0.28f)
            : art.StartsWith("mnt", StringComparison.OrdinalIgnoreCase) || art.StartsWith("cav", StringComparison.OrdinalIgnoreCase)
              || art.StartsWith("roc", StringComparison.OrdinalIgnoreCase) || art.StartsWith("stn", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.29f, 0.24f, 0.19f)
            : art.StartsWith("grs", StringComparison.OrdinalIgnoreCase) || art.StartsWith("weed", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.31f, 0.30f, 0.19f)
            : art.StartsWith("wtr", StringComparison.OrdinalIgnoreCase) || art.StartsWith("riv", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.18f, 0.27f, 0.30f)
            : new Color(0.36f, 0.29f, 0.21f);
        return new Color(
            Math.Clamp(baseColor.R + jitter, 0.04f, 0.85f),
            Math.Clamp(baseColor.G + jitter * 0.9f, 0.04f, 0.85f),
            Math.Clamp(baseColor.B + jitter * 0.7f, 0.03f, 0.85f));
    }

    private void BuildTorches(ResourceScope resources)
    {
        var torches = _layout!.Objects.Where(o => o.Kind == PreviewKind.Scenery && TorchPids.Contains(o.Source.Header.Pid)).ToArray();
        var lights = _layout.Objects.Where(o => EntityPresentation.Role(o.Source) == EntityVisualRole.LightSource).ToArray();
        // Sunlit Arroyo exterior maps (Village, Bridge, Hunting Grounds, Temple Entrance) build their own authentic
        // campfire flames, entrance braziers, and subtle green toxic-pool glows in ArroyoSceneryModels /
        // ArroyoTempleEntrancePreview. Suppress provisional LightBulb placeholders here without spawning floating
        // 4.6-energy Temple Torch OmniLight3Ds over argarden.map's radioactive goo pools or duplicating campfires!
        // Klamath Downtown is a daylight map too: its lamps, stoves and fire barrels get their own lights in
        // KlamathDowntownPreview. Turning every original light-source object into an orange Temple torch light
        // (energy up to 4.6, range >= 11.5 m) tinted all interiors orange, unlike the neutral grey rooms of Fallout 2.
        bool isKlamathGrazing = _campaign != null && (KlamathGrazingCatalog.IsKlamathGrazingMap(_campaign.CurrentMap)
            || KlamathTrappingCatalog.IsKlamathTrappingMap(_campaign.CurrentMap)
            || KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(_campaign.CurrentMap));
        bool ownDaylightLights = _campaign != null
            && (ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap)
                || KlamathSceneryCatalog.IsKlamathUrbanMap(_campaign.CurrentMap)
                || KlamathCanyonCatalog.IsKlamathCanyonMap(_campaign.CurrentMap)
                || isKlamathGrazing);
        if (ownDaylightLights && (torches.Length == 0 || isKlamathGrazing))
        {
            foreach (PreviewObject light in lights)
            {
                if (!_bodies.TryGetValue(light.Source.Key, out StaticBody3D? body)) continue;
                body.GetChild<MeshInstance3D>(0).Visible = false;
                if (body.GetNodeOrNull<MeshInstance3D>("LightBulb") is { } bulb) bulb.Visible = false;
                if (body.GetNodeOrNull<MeshInstance3D>("LightFoot") is { } foot) foot.Visible = false;
            }
            return;
        }
        var iron = resources.Own(new StandardMaterial3D { AlbedoColor = new Color("2b2622"), Metallic = .6f, Roughness = .55f });
        var bracket = resources.Own(new BoxMesh { Size = new Vector3(.07f, .07f, .3f) });
        var cup = resources.Own(new CylinderMesh { TopRadius = .09f, BottomRadius = .05f, Height = .16f, RadialSegments = 10 });
        var torchFlameWorldPositions = new Dictionary<int, (Vector3 FlamePos, Vector3 Face)>();

        // Index lit standing braziers (brazr001/brazr002) and firepit so each LightSource OmniLight3D sits at its real flame socket!
        var brazier1ByTile = new Dictionary<int, PreviewObject>();
        var brazier2ByTile = new Dictionary<int, PreviewObject>();
        var firepitByTile = new Dictionary<int, PreviewObject>();
        foreach (PreviewObject sc in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery))
        {
            string sArt = ArtName("art/scenery/scenery.lst", sc.Source.Header.Fid & 0xFFF);
            if (sArt.Equals("brazr001.frm", StringComparison.OrdinalIgnoreCase)) brazier1ByTile[sc.Source.Header.Tile] = sc;
            else if (sArt.Equals("brazr002.frm", StringComparison.OrdinalIgnoreCase)) brazier2ByTile[sc.Source.Header.Tile] = sc;
            else if (sArt.Equals("firepit.frm", StringComparison.OrdinalIgnoreCase)) firepitByTile[sc.Source.Header.Tile] = sc;
        }

        foreach (PreviewObject torch in torches)
        {
            // The original light emitter sits on the walkable hex beside the wall torch; the torch faces it.
            GroundPoint at = torch.Position;
            PreviewObject? emitter = lights.Where(l => FalloutGrid.Distance(l.Source.Header.Tile, torch.Source.Header.Tile) <= 2)
                .MinBy(l => FalloutGrid.Distance(l.Source.Header.Tile, torch.Source.Header.Tile));
            GroundPoint toward = emitter != null ? emitter.Position - at : new GroundPoint(0, 1);
            double length = Math.Sqrt(toward.X * toward.X + toward.Z * toward.Z);
            if (length < 1e-6) { toward = new GroundPoint(0, 1); length = 1; }
            var face = new Vector3((float)(toward.X / length), 0, (float)(toward.Z / length));
            // The kit torch's origin is its wall socket: on the wall face, at the pilaster socket's height.
            bool kitTorch = PropScene(KitTorch) != null;
            float kTorch = (float)TempleArchitecture.KitScale;
            Vector3 position = kitTorch ? Point(at, TorchSocket.Z * kTorch) + face * (float)TempleArchitecture.WallHalfThickness
                : Point(at, 1.55f) + face * (float)(TempleArchitecture.WallHalfThickness + .05);
            // On a Pilar_Tocha wall the torch sits in the pilaster's Tocha_Encaixe socket, facing out of the pilaster.
            if (_wallPlan?.Pieces.FirstOrDefault(p => p.Module == ArchitectureModule.TorchWall && p.Tiles.Contains(torch.Source.Header.Tile)) is { } pilaster)
            {
                float scale = (float)pilaster.Length / (2 * kTorch);
                face = new Vector3((float)pilaster.Front.X, 0, (float)pilaster.Front.Z);
                position = Point(pilaster.At(TorchSocket.X * kTorch * scale), TorchSocket.Z * kTorch) + face * (TorchSocket.Y * kTorch);
            }
            else if (_wallPlan?.Pieces.Where(p => p.Module == ArchitectureModule.Pillar)
                .Select(p => (Piece: p, Dist: Math.Sqrt((p.Origin.X - at.X) * (p.Origin.X - at.X) + (p.Origin.Z - at.Z) * (p.Origin.Z - at.Z))))
                .Where(x => x.Dist <= 1.05)
                .OrderBy(x => x.Dist)
                .FirstOrDefault().Piece is { } stonePillar)
            {
                // Free-standing square stone pillar (Pilar_Pedra_Inca, half-width = 0.506 * KitScale = 0.380 m):
                // Snap face to the nearest cardinal pillar side facing the light emitter and mount flush on the exterior face!
                face = MathF.Abs(face.X) >= MathF.Abs(face.Z)
                    ? new Vector3(face.X >= 0f ? 1f : -1f, 0f, 0f)
                    : new Vector3(0f, 0f, face.Z >= 0f ? 1f : -1f);
                float pillarFaceOffset = 0.506f * kTorch + 0.018f;
                position = Point(stonePillar.Origin, kitTorch ? 1.24f : 1.48f) + face * pillarFaceOffset;
            }
            else if (_wallPlan != null)
            {
                // Safety clearance: never let a wall/corner/jamb torch sit buried inside any stone architecture piece!
                for (int step = 0; step < 12; step++)
                {
                    if (!_wallPlan.Draws(new GroundPoint(position.X, position.Z), 0.035)) break;
                    position += face * 0.055f;
                }
            }
            var root = new Node3D { Name = $"Torch_{torch.Source.Header.Id}", Basis = Basis.LookingAt(face, Vector3.Up, true), Position = position };
            Vector3 localFlamePos;
            if (PropScene(KitTorch) is { } torchScene)
            {
                // Tocha_Parede_atorch4 faces out of the wall along +Z; HD animated FO4 flame sits at its Tocha_Chama empty.
                var model = torchScene.Instantiate<Node3D>();
                model.Scale = Vector3.One * (float)TempleArchitecture.KitScale; root.AddChild(model);
                IgniteKitCoalBed(model, 3.8f, resources);
                Vector3 chama = model.GetNodeOrNull<Node3D>("Tocha_Chama")?.Position ?? new Vector3(0, .93f, .46f);
                localFlamePos = chama * (float)TempleArchitecture.KitScale;
            }
            else
            {
                root.AddChild(new MeshInstance3D { Mesh = bracket, MaterialOverride = iron, Position = new Vector3(0, 0, -.1f) });
                root.AddChild(new MeshInstance3D { Mesh = cup, MaterialOverride = iron, Position = new Vector3(0, .08f, .06f) });
                localFlamePos = new Vector3(0, .20f, .06f);
            }
            Vector3 worldFlame = root.Transform * localFlamePos;
            AttachTempleHdFire(root, localFlamePos, worldFlame, TempleFireKind.Torch, torch.Source.Header.Tile, resources);
            torchFlameWorldPositions[torch.Source.Header.Tile] = (worldFlame, face);
            _architecture!.AddChild(root);
            foreach (MeshInstance3D part in root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
                _architectureParts.Add(new(part, new[] { torch.Source.Key }));
            _bodies[torch.Source.Key].GetChild<MeshInstance3D>(0).Mesh = null;
            _architectureTorches++;
        }
        foreach (PreviewObject light in lights)
        {
            // Original radius in hexes; intensity 65536 is full strength in CE.
            float strength = Math.Clamp(light.Source.Header.LightIntensity / 65536f, .25f, 1f);
            int tile = light.Source.Header.Tile;
            TempleFireKind kind = TempleFireKind.Torch;
            Vector3 position;
            Color lightColor;
            float energy;
            float range;
            float attenuation;
            float shadowBias = 0.035f;
            float shadowBlur = 1.6f;

            if (firepitByTile.ContainsKey(tile))
            {
                // Cameron's roaring central stone hearth firepit: low height casts long dramatic pillar shadows across the cavern!
                kind = TempleFireKind.Firepit;
                position = Point(light.Position, 1.24f);
                lightColor = new Color(1.0f, 0.74f, 0.42f);
                energy = 8.2f * strength;
                range = MathF.Max(18.0f, light.Source.Header.LightDistance * 2.1f + 5.0f);
                attenuation = 1.15f;
                shadowBias = 0.03f;
                shadowBlur = 1.8f;
            }
            else if (brazier2ByTile.ContainsKey(tile))
            {
                // Tall blazing braziers flanking Cameron's Vault exit door (brazr002.frm, User Image 1!)
                kind = TempleFireKind.BlazingBrazier;
                position = Point(light.Position, 2.32f);
                lightColor = new Color(1.0f, 0.68f, 0.32f);
                energy = 5.6f * strength;
                range = MathF.Max(14.0f, light.Source.Header.LightDistance * 1.85f + 4.5f);
                attenuation = 1.20f;
            }
            else if (brazier1ByTile.ContainsKey(tile))
            {
                // Standing pedestal braziers (brazr001.frm — scorpion rooms, entry hall, Cameron antechamber!)
                kind = TempleFireKind.Brazier;
                position = Point(light.Position, 2.16f);
                lightColor = new Color(1.0f, 0.67f, 0.33f);
                energy = 5.2f * strength;
                range = MathF.Max(13.5f, light.Source.Header.LightDistance * 1.8f + 4.5f);
                attenuation = 1.22f;
            }
            else
            {
                PreviewObject? torch = torches.Where(t => FalloutGrid.Distance(t.Source.Header.Tile, tile) <= 2)
                    .MinBy(t => FalloutGrid.Distance(t.Source.Header.Tile, tile));
                if (torch != null && torchFlameWorldPositions.TryGetValue(torch.Source.Header.Tile, out var tf))
                {
                    // Offset slightly outward into the room along the wall normal so shadow cubemap clears the wall face cleanly!
                    position = tf.FlamePos + tf.Face * 0.42f + new Vector3(0f, 0.22f, 0f);
                }
                else
                {
                    position = torch != null ? (Point(torch.Position, 0) + Point(light.Position, 0)) / 2 + Vector3.Up * 2.15f : Point(light.Position, 2.15f);
                }
                lightColor = new Color(1.0f, 0.65f, 0.31f);
                energy = 4.6f * strength;
                range = MathF.Max(11.5f, light.Source.Header.LightDistance * 1.75f + 4.8f);
                attenuation = 1.25f;
            }

            // IMPORTANT: DistanceFadeEnabled MUST remain false because our orthographic isometric camera
            // sits >100m back along the view ray; distance fade evaluates from camera origin and would cull all lights!
            // ShadowEnabled is assigned dynamically by UpdateTempleShadowBudget() to the nearest 10 active lights.
            var omni = new OmniLight3D
            {
                Name = $"Light_{light.Source.Header.Id}",
                Position = position,
                LightColor = lightColor,
                LightEnergy = energy,
                LightSpecular = .32f,
                OmniRange = range,
                OmniAttenuation = attenuation,
                ShadowEnabled = false,
                ShadowBias = shadowBias,
                ShadowNormalBias = 1.2f,
                ShadowBlur = shadowBlur,
                DistanceFadeEnabled = false
            };
            _architecture!.AddChild(omni);
            RegisterTempleFlickerLight(omni, kind, tile);
            // The lamp stand stays selectable; the torch and its light replace the provisional bulb.
            StaticBody3D body = _bodies[light.Source.Key];
            body.GetChild<MeshInstance3D>(0).Visible = false;
            if (body.GetNodeOrNull<MeshInstance3D>("LightBulb") is { } bulb) bulb.Visible = false;
            if (body.GetNodeOrNull<MeshInstance3D>("LightFoot") is { } foot) foot.Visible = false; // A blocking lamp's red pedestal is a blocker: invisible in the kit view.
            _architectureLights++;
        }
        UpdateTempleShadowBudget();
    }

    private void OrientDoors()
    {
        var walls = _layout!.Objects.Where(o => o.Kind == PreviewKind.Wall).Select(o => o.Source.Header.Tile).ToHashSet();
        foreach (PreviewObject door in _layout.Objects.Where(o => o.Kind == PreviewKind.Door))
        {
            // Rotations 2 and 5 stay in the same hex column: a wall along world Z, so the door turns across it.
            bool alongZ = new[] { 2, 5 }.Any(d => FalloutGrid.Neighbor(door.Source.Header.Tile, d) is int n && walls.Contains(n));
            _bodies[door.Source.Key].Rotation = new Vector3(0, alongZ ? Mathf.Pi / 2 : 0, 0);
        }
    }

    private void ApplyArchitectureVisibility()
    {
        bool walls = _hud.Filters["wall"];
        // Keep Temple kit walls intact and reveal the player smoothly through the Fallout 2 circular shader cutout!
        foreach (ArchitecturePart part in _architectureParts)
            part.Node.Visible = walls;
        // A kit door follows its source door (exit filter) like the provisional box it replaces.
        foreach (KitDoorModel kit in _kitDoors.Values) kit.Model.Visible = VisibleObject(kit.Door);
        bool floor = _hud.Filters["floor"] && !_useOriginalFloor;
        foreach (MultiMeshInstance3D chunk in _architectureFloor) chunk.Visible = floor;
        ApplyTempleCaveVisibility();
        ApplyKlamathVisibility();
    }

    private void ApplyLightingMode()
    {
        if (_environment == null || _sun == null) return;
        bool kit = ArchitectureActive;
        bool klamathToxic = kit && _campaign != null && KlamathToxicCavesCatalog.IsKlamathToxicCavesMap(_campaign.CurrentMap);
        if (klamathToxic)
        {
            // Subterranean Toxic Caves & Pre-War Military Bunker lighting: crisp readability in cave/sewer tunnels and
            // bunker corridors while allowing radioactive goo rivers, gecko eggs, torch & elevator glow to bloom cleanly!
            bool isBunkerElev = _elevation == 2;
            _environment.BackgroundColor = new Color("0f0e0d");
            _environment.AmbientLightColor = isBunkerElev ? new Color("9fa8a2") : new Color("969e94");
            _environment.AmbientLightEnergy = isBunkerElev ? 0.88f : 0.78f;
            _environment.TonemapMode = Godot.Environment.ToneMapper.Aces;
            _environment.TonemapExposure = 0.96f;
            _environment.TonemapWhite = 5.8f;
            _environment.SsaoEnabled = true;
            _environment.SsaoRadius = 0.85f;
            _environment.SsaoIntensity = 2.60f;
            _environment.SsaoPower = 1.50f;
            _environment.SsaoDetail = 0.90f;
            _environment.SsaoHorizon = 0.12f;
            _environment.SsilEnabled = false;
            _environment.GlowEnabled = true;
            _environment.GlowIntensity = 0.45f;
            _environment.GlowBloom = 0.055f;
            _environment.GlowHdrThreshold = 1.02f;
            _environment.AdjustmentEnabled = true;
            _environment.AdjustmentBrightness = 1.00f;
            _environment.AdjustmentContrast = 1.06f;
            _environment.AdjustmentSaturation = 1.02f;
            _environment.FogEnabled = false;

            _sun.RotationDegrees = new Vector3(-52f, -34f, 0f);
            _sun.LightColor = isBunkerElev ? new Color("eef2eb") : new Color("e2e8dc");
            _sun.LightEnergy = isBunkerElev ? 1.12f : 1.02f;
            _sun.ShadowEnabled = true;
            _sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
            _sun.DirectionalShadowMaxDistance = 82f;
            _sun.DirectionalShadowSplit1 = 0.16f;
            _sun.DirectionalShadowSplit2 = 0.36f;
            _sun.DirectionalShadowSplit3 = 0.64f;
            _sun.DirectionalShadowBlendSplits = true;
            _sun.ShadowBias = 0.028f;
            _sun.ShadowNormalBias = 1.15f;
            _sun.ShadowBlur = 0.90f;
            return;
        }
        bool klamathExterior = kit && _campaign != null
            && (KlamathSceneryCatalog.IsKlamathUrbanMap(_campaign.CurrentMap)
                || KlamathCanyonCatalog.IsKlamathCanyonMap(_campaign.CurrentMap)
                || KlamathGrazingCatalog.IsKlamathGrazingMap(_campaign.CurrentMap)
                || KlamathTrappingCatalog.IsKlamathTrappingMap(_campaign.CurrentMap));
        if (klamathExterior)
        {
            // Klamath daylight calibrated against Fallout 2 screenshots: the original lights rooms almost as evenly as the
            // street, so the roofless interiors (which the sun never reaches) need a strong, near-neutral sky fill.
            // Sun shadows and SSAO keep the 3D contact depth.
            _environment.BackgroundColor = new Color("202020");
            _environment.AmbientLightColor = new Color("aab0b6");
            _environment.AmbientLightEnergy = 1.05f;
            _environment.TonemapMode = Godot.Environment.ToneMapper.Aces;
            _environment.TonemapExposure = 0.95f;
            _environment.TonemapWhite = 6.2f;
            _environment.SsaoEnabled = true;
            _environment.SsaoRadius = 0.82f;
            _environment.SsaoIntensity = 2.75f;
            _environment.SsaoPower = 1.55f;
            _environment.SsaoDetail = 0.92f;
            _environment.SsaoHorizon = 0.12f;
            _environment.SsilEnabled = false;
            _environment.GlowEnabled = true;
            _environment.GlowIntensity = 0.32f;
            _environment.GlowBloom = 0.035f;
            _environment.GlowHdrThreshold = 1.22f;
            _environment.AdjustmentEnabled = true;
            _environment.AdjustmentBrightness = 1.00f;
            _environment.AdjustmentContrast = 1.04f;
            _environment.AdjustmentSaturation = 1.00f;
            _environment.FogEnabled = false;

            _sun.RotationDegrees = new Vector3(-46f, -36f, 0f);
            _sun.LightColor = new Color("fff1df");
            _sun.LightEnergy = 1.66f;
            _sun.ShadowEnabled = true;
            _sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits;
            _sun.DirectionalShadowMaxDistance = 92f;
            _sun.DirectionalShadowSplit1 = 0.16f;
            _sun.DirectionalShadowSplit2 = 0.36f;
            _sun.DirectionalShadowSplit3 = 0.64f;
            _sun.DirectionalShadowBlendSplits = true;
            _sun.ShadowBias = 0.026f;
            _sun.ShadowNormalBias = 1.15f;
            _sun.ShadowBlur = 0.85f;
            return;
        }
        bool arroyoExterior = kit && _campaign != null && ArroyoSceneryCatalog.IsArroyoExteriorMap(_campaign.CurrentMap);
        if (arroyoExterior)
        {
            bool isBridge = _campaign!.CurrentMap == ArroyoSceneryCatalog.BridgeMapId;
            // Calibrated to Klamath Canyon's authentic northern Oregon wasteland daylight (neutral-warm sun + balanced sky fill
            // + crisp SSAO), eliminating the overly yellow cast while keeping smooth 2-split 125m shadows across wide Arroyo exteriors.
            _environment.BackgroundColor = isBridge ? new Color("221c17") : new Color("26201b");
            _environment.AmbientLightColor = new Color("aab0b6");
            _environment.AmbientLightEnergy = 0.96f;
            _environment.TonemapMode = Godot.Environment.ToneMapper.Aces;
            _environment.TonemapExposure = 0.96f;
            _environment.TonemapWhite = 6.2f;
            _environment.SsaoEnabled = true;
            _environment.SsaoRadius = 0.95f;
            _environment.SsaoIntensity = 2.45f;
            _environment.SsaoPower = 1.55f;
            _environment.SsaoDetail = 0.85f;
            _environment.SsaoHorizon = 0.12f;
            _environment.SsilEnabled = false;
            _environment.GlowEnabled = true;
            _environment.GlowIntensity = 0.34f;
            _environment.GlowBloom = 0.04f;
            _environment.GlowHdrThreshold = 1.20f;
            _environment.AdjustmentEnabled = true;
            _environment.AdjustmentBrightness = 1.00f;
            _environment.AdjustmentContrast = 1.04f;
            _environment.AdjustmentSaturation = 0.96f;
            // Orthographic isometric camera sits far back along the view ray, so depth fog would haze the entire world;
            // atmospheric canyon haze is applied directly per world-Y inside ArroyoTerrainPreview's shader instead.
            _environment.FogEnabled = false;

            _sun.RotationDegrees = new Vector3(-45f, -36f, 0f);
            _sun.LightColor = new Color("fff1df");
            _sun.LightEnergy = 1.72f;
            _sun.ShadowEnabled = true;
            _sun.DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel2Splits;
            _sun.DirectionalShadowMaxDistance = 125f;
            _sun.DirectionalShadowSplit1 = 0.35f;
            _sun.DirectionalShadowBlendSplits = true;
            _sun.ShadowBias = 0.03f;
            _sun.ShadowNormalBias = 1.25f;
            _sun.ShadowBlur = 0.95f;
            return;
        }
        // Subterranean Temple of Trials: dark carved stone inside rock caverns, readable ambient floor like FO2
        // so shadowed brickwork, recessed basins, pipes, and outer cave bedrock stay legible while flickering
        // torch/brazier/firepit shadow-casting lights carve bold warm pools and crisp pillar/bench/actor shadows!
        _environment.BackgroundColor = new Color(kit ? "080706" : "101918");
        _environment.AmbientLightColor = new Color(kit ? "b8a898" : "b2c4b7");
        _environment.AmbientLightEnergy = kit ? .62f : .65f;
        _environment.TonemapMode = kit ? Godot.Environment.ToneMapper.Aces : Godot.Environment.ToneMapper.Filmic;
        _environment.TonemapExposure = kit ? 1.08f : 1.0f;
        _environment.TonemapWhite = kit ? 6.0f : 1.0f;
        _environment.SsaoEnabled = kit; _environment.SsaoRadius = 1.0f; _environment.SsaoIntensity = 1.65f; _environment.SsaoPower = 1.4f; _environment.SsaoDetail = 0.55f;
        _environment.SsilEnabled = false;
        _environment.GlowEnabled = kit; _environment.GlowIntensity = .38f; _environment.GlowBloom = .045f; _environment.GlowHdrThreshold = 1.30f;
        _environment.AdjustmentEnabled = kit;
        _environment.AdjustmentBrightness = 1.02f;
        _environment.AdjustmentContrast = 1.06f;
        _environment.AdjustmentSaturation = 1.02f;
        _environment.FogEnabled = false;
        _sun.RotationDegrees = new Vector3(-58f, -35f, 0f);
        _sun.LightColor = new Color(kit ? "a89888" : "f0d8ac");
        _sun.LightEnergy = kit ? .34f : 1.3f;
        _sun.ShadowEnabled = !kit;
        _sun.DirectionalShadowMaxDistance = 180f;
        _sun.ShadowBias = 0.1f;
        _sun.ShadowNormalBias = 2.0f;
        _sun.ShadowBlur = 1.0f;
    }

    private void SetArchitecture(bool enabled)
    {
        if (enabled == _architectureEnabled) { _hud.Architecture(ArchitectureActive, _kit != null, _kitStatus); return; }
        if (CombatRefuses("trocar a arquitetura")) { _hud.Architecture(ArchitectureActive, _kit != null, _kitStatus); return; }
        if (_walker?.Moving == true) { _hud.Architecture(ArchitectureActive, _kit != null, _kitStatus); NavigationStatus("Termine ou pare a caminhada antes de trocar a arquitetura."); return; }
        _architectureEnabled = enabled;
        // Sizes of walls/doors differ between modes: rebuild shared shapes and meshes.
        _shapes.Clear(); _meshes.Clear(); _materials.Clear();
        if (_map != null) { PreviewObject? selected = _selected; BuildWorld(); if (selected != null && _bodies.ContainsKey(selected.Source.Key)) SelectObject(selected); }
        BindStatus();
        _hud.Architecture(ArchitectureActive, _kit != null, _kitStatus);
    }

    private async Task CheckTempleArchitecture()
    {
        if (_kit == null)
        {
            // Without the local kit the scene must stay fully usable with provisional shapes.
            if (_architectureParts.Count != 0 || _layout!.Objects.Where(o => o.Kind == PreviewKind.Wall).Any(w => _bodies[w.Source.Key].GetChild<MeshInstance3D>(0).Mesh == null))
                throw new InvalidDataException("Missing kit left walls without provisional meshes.");
            GD.Print($"TEMPLE_ARCHITECTURE_UNAVAILABLE: {_kitStatus}");
            return;
        }
        foreach (int elevation in new[] { 0, 1, 2 })
        {
            ChangeElevation(elevation);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var walls = _layout!.Objects.Where(IsArchitectureWall).ToArray();
            if (walls.Length == 0 || _wallPlan == null) throw new InvalidDataException("Temple elevation without kit walls.");
            // Every wall sprite that draws something stands under a kit module; blockers (block.frm) never become stone.
            var unplaced = _wallPlan.Unplaced.ToHashSet();
            foreach (PreviewObject wall in walls.Where(w => !unplaced.Contains(w.Source.Header.Tile)))
                if (!_wallPlan.Covers(wall.Source.Header.Tile) || !_architectureParts.Any(p => p.Keys.Contains(wall.Source.Key)))
                    throw new InvalidDataException($"Source wall {wall.Source.Key} has no kit module.");
            if (unplaced.Count * 20 > walls.Length) throw new InvalidDataException($"{unplaced.Count} wall sprites without a footprint.");
            // Torches and pipe outlets on the walls get their own modules (Pilar_Tocha, pipe walls).
            int torchWalls = _wallPlan.Pieces.Count(p => p.Module == ArchitectureModule.TorchWall);
            int pipeWalls = _wallPlan.Pieces.Count(p => p.Module is ArchitectureModule.PipeWall or ArchitectureModule.PipePairWall);
            int torchObjects = _layout.Objects.Count(o => !o.Hidden && o.Kind == PreviewKind.Scenery && TorchPids.Contains(o.Source.Header.Pid));
            int pipeObjects = _layout.Objects.Count(o => !o.Hidden && o.Kind == PreviewKind.Scenery && PipePids.Contains(o.Source.Header.Pid));
            if (torchWalls * 2 < torchObjects || pipeObjects > 0 && pipeWalls == 0)
                throw new InvalidDataException($"Mounted walls missing: {torchWalls} torch walls for {torchObjects} torches, {pipeWalls} pipe walls for {pipeObjects} outlets.");
            // Doors stay passable: every hex the source data leaves walkable (doors open) is clear of stone.
            var open = new HexNavigation(_map!.ObjectLayers.Single(l => l.Elevation == elevation).Objects, elevation,
                o => new ObjectTraversalState(PreviewLayout.Kind(o) == PreviewKind.Door ? o.Header.Flags | HexNavigation.NoBlock : o.Header.Flags, null));
            for (int tile = 0; tile < 40000; tile++)
            {
                if (!open.Walkable(tile)) continue;
                GroundPoint center = FalloutGrid.HexCenter(tile) - _layout.Origin;
                if (_wallPlan.Pieces.FirstOrDefault(p => p.Contains(center, .1)) is { } blocking)
                    throw new InvalidDataException($"Kit {blocking.Module} covers walkable hex {tile}.");
            }
            // Containers and items stay in sight: niche pots stand on blockers that must not become stone.
            foreach (PreviewObject item in _layout.Objects.Where(o => !o.Hidden && o.Kind == PreviewKind.Item))
                if (_wallPlan.Pieces.FirstOrDefault(p => p.Contains(FalloutGrid.HexCenter(item.Source.Header.Tile) - _layout.Origin, .25)) is { } cover)
                    throw new InvalidDataException($"Kit {cover.Module} covers {item.Source.Key} at hex {item.Source.Header.Tile}.");
            int temple = _layout.Floors.Count(f => IsTempleFloor(f) && !_propSunkSquares.Contains(f.Square));
            CheckTempleProps(elevation);
            if (_capture != null)
                foreach (var (key, visual) in _containerVisuals.Where(c => c.Value.Body.GetMeta("prop_model", "").AsString() == "SkeletonBareBody01.glb").ToArray())
                {
                    _hud.Filters["roof"] = false; ApplyFilters();
                    _focus = visual.Body.GlobalPosition with { Y = 0f }; _camera.Size = 3.4f; UpdateCamera();
                    for (int f = 0; f < 6; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    await Capture(Path.ChangeExtension(_capture, $"temple-skeleton-e{elevation}.png"));
                    _hud.Filters["roof"] = true; ApplyFilters();
                }
            if (temple == 0 || _architectureFloorTiles != temple || _architectureFloor.Sum(c => c.Multimesh.InstanceCount) != temple)
                throw new InvalidDataException("Temple floor squares and kit tiles differ.");
            int lights = _layout.Objects.Count(o => EntityPresentation.Role(o.Source) == EntityVisualRole.LightSource);
            if (_architectureLights != lights || _architecture!.GetChildren().OfType<OmniLight3D>().Count() != lights) throw new InvalidDataException("Original light emitters and torch lights differ.");
            if (_layout.Objects.Where(o => o.Kind == PreviewKind.Wall).Any(w => _bodies[w.Source.Key].GetChild<MeshInstance3D>(0).Mesh != null))
                throw new InvalidDataException("A provisional wall box remains under the kit.");
            // Every acavedr4 door stands in an archway with the kit door; its clip slides the bottom panels into the walls.
            var templeDoors = _layout.Objects.Where(IsTempleDoor).ToArray();
            foreach (PreviewObject door in templeDoors)
            {
                if (!_wallPlan.Pieces.Any(p => p.Module == ArchitectureModule.DoorArch && p.Tiles[0] == door.Source.Header.Tile)
                    || !_kitDoors.TryGetValue(door.Source.Key, out KitDoorModel? kit)) throw new InvalidDataException($"Temple door {door.Source.Key} has no kit archway.");
                if (_bodies[door.Source.Key].GetChild<MeshInstance3D>(0).Visible) throw new InvalidDataException("Provisional door box drawn over the kit door.");
                var panel = kit.Model.FindChild("Panel_Bottom_Left", true, false) as Node3D ?? throw new InvalidDataException("Kit door without Panel_Bottom_Left.");
                bool isOpen = _doors?.Get(door.Source.Key)?.IsOpen == true;
                PoseKitDoor(kit, false, false); float shut = panel.Position.X;
                PoseKitDoor(kit, true, false); float slid = panel.Position.X;
                PoseKitDoor(kit, isOpen, false);
                if (Mathf.Abs(Mathf.Abs(shut - slid) - 1.5f) > .05f) throw new InvalidDataException($"Kit door clip slides the panel {Mathf.Abs(shut - slid):F2} m, not 1.5 m.");
            }
            if (elevation == 1 && _kitScenes.ContainsKey(KitPit)) CheckTemplePit();
            if (IsTempleMap)
            {
                if (_templeCaveSurroundNode == null)
                    throw new InvalidDataException($"Temple cave surround bedrock missing on elevation {elevation}.");
                if (_templeFlickerLights.Count != lights)
                    throw new InvalidDataException($"Flicker light registry mismatch: {_templeFlickerLights.Count} vs {lights}.");
                if (elevation == 2)
                {
                    bool hasPlayableCave = _layout.Floors.Any(IsTemplePlayableCaveFloor);
                    if (hasPlayableCave && _templeCaveFloorNode == null)
                        throw new InvalidDataException("Elevation 2 Cameron cavern playable cave floor missing.");
                    int sourceCavernCols = _layout.Objects.Count(o => !o.Hidden && o.Kind == PreviewKind.Wall
                        && ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF).Equals("acavcol1.frm", StringComparison.OrdinalIgnoreCase));
                    if (IsRpu && sourceCavernCols != 4)
                        throw new InvalidDataException($"Expected 4 source acavcol1 columns in RPU Cameron's room, got {sourceCavernCols}.");
                    int cavernCols = _templeCaveRoot?.GetChildren().Count(c => c.Name.ToString().StartsWith("CavernColumn_", StringComparison.Ordinal)) ?? 0;
                    if (cavernCols != sourceCavernCols)
                        throw new InvalidDataException($"Expected {sourceCavernCols} carved round cavern columns (acavcol1) in Cameron's room, got {cavernCols}.");
                    if (IsRpu && _templeCaveRoot?.GetNodeOrNull<MeshInstance3D>("TempleCameronSculptedCavern") == null)
                        throw new InvalidDataException("Expected continuous 3D sculpted cavern wall mesh (TempleCameronSculptedCavern) in Cameron's room.");
                }
            }
            CheckCreatureModels(elevation);
            // The explosive's sealed wall stands in an Arco_Vao archway: intact, or blasted once its replacement is applied.
            foreach (PreviewObject sealedWall in _layout.Objects.Where(o => o.Kind == PreviewKind.Scenery && o.Source.Header.Pid == SealedWallPid && _kit!.ContainsKey(KitSealedWall)))
            {
                bool blasted = _campaign?.Current.Scenery.Replaces(sealedWall.Source.Key) == true;
                if (!_wallPlan.Pieces.Any(p => p.Module == ArchitectureModule.DoorArch && p.Tiles[0] == sealedWall.Source.Header.Tile)
                    || _architecture!.FindChild($"{(blasted ? "BlastedWall" : "SealedWall")}_{sealedWall.Source.Header.Tile}", false, false) == null
                    || _architecture.FindChild($"ArchFrame_{sealedWall.Source.Header.Tile}", false, false) == null
                    || _bodies[sealedWall.Source.Key].GetChild<MeshInstance3D>(0).Visible)
                    throw new InvalidDataException($"Sealed wall {sealedWall.Source.Key} is not in its kit archway (arch {_wallPlan.Pieces.Any(p => p.Module == ArchitectureModule.DoorArch && p.Tiles[0] == sealedWall.Source.Header.Tile)}, "
                        + $"part {_architecture.FindChild($"{(blasted ? "BlastedWall" : "SealedWall")}_{sealedWall.Source.Header.Tile}", false, false) != null}, box {_bodies[sealedWall.Source.Key].GetChild<MeshInstance3D>(0).Visible}, "
                        + $"arches at {string.Join(" ", _wallPlan.Pieces.Where(p => p.Module == ArchitectureModule.DoorArch).Select(p => p.Tiles[0]))}).");
            }
            GD.Print($"TEMPLE_ARCHITECTURE_LAYER_OK: elevation {elevation}; {walls.Length} source wall objects ({unplaced.Count} without footprint); items clear of stone; {_wallPlan.Runs.Length} wall lines; {_wallPlan.Pieces.Length} modules; {templeDoors.Length} kit doors in archways; {_wallPlan.Pieces.Count(p => p.Module == ArchitectureModule.PassageArch)} passage arches; {_wallPlan.Pieces.Count(p => p.Module == ArchitectureModule.Pillar)} pilasters; {_wallPlan.Pieces.Count(p => p.Joint)} joints; {_wallPlan.Pieces.Count(p => p.Module is ArchitectureModule.End1 or ArchitectureModule.End2)} end pieces; {torchWalls}/{torchObjects} torch walls; {pipeWalls} pipe walls for {pipeObjects} outlets; {temple} floor tiles; {lights} torch lights; walkable hexes clear.");
        }
        GoToEntry(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _hud.Filters["wall"] = false; ApplyFilters();
        if (_architectureParts.Any(p => p.Node.Visible)) throw new InvalidDataException("Wall filter left kit modules visible.");
        _hud.Filters["wall"] = true; ApplyFilters();
        if (_architectureParts.Any(p => !p.Node.Visible)) throw new InvalidDataException("Kit modules hidden without a cutaway.");
        SetOriginalFloor(true);
        if (_architectureFloor.Any(c => c.Visible)) throw new InvalidDataException("Kit floor overlaps the original floor reference.");
        SetOriginalFloor(false);
        int reach = _reachable!.Count, objects = _lookup.Count;
        SetArchitecture(false);
        if (ArchitectureActive || _architectureParts.Count != 0 || _layout!.Objects.Where(o => o.Kind == PreviewKind.Wall).Any(w => _bodies[w.Source.Key].GetChild<MeshInstance3D>(0).Mesh == null))
            throw new InvalidDataException("Provisional comparison did not restore the reference shapes.");
        if (_reachable!.Count != reach || _lookup.Count != objects) throw new InvalidDataException("Architecture switch changed navigation or source objects.");
        SetArchitecture(true);
        if (!ArchitectureActive || _architectureParts.Count == 0 || _reachable!.Count != reach) throw new InvalidDataException("Kit architecture did not return.");
        MapLayoutWriter.Verify(_map!);
        if (_capture != null)
        {
            FocusEntry(); await Capture(Path.ChangeExtension(_capture, "architecture.png"));
            _camera.Size = 14; UpdateCamera(); await Capture(Path.ChangeExtension(_capture, "architecture-close.png"));
            // Review shots: the first torch wall and pipe wall, the alcove wing (elevation 0, hex 14268), the first passage arch.
            foreach (var (module, name) in new[] { (ArchitectureModule.TorchWall, "torch"), (ArchitectureModule.PipeWall, "pipe"), (ArchitectureModule.PipePairWall, "pipes") })
                if (_wallPlan!.Pieces.FirstOrDefault(p => p.Module == module) is { } mounted)
                {
                    _focus = Point(mounted.At(mounted.Length / 2), 0); _camera.Size = 8; UpdateCamera();
                    await Capture(Path.ChangeExtension(_capture, $"architecture-{name}.png"));
                }
            _focus = Point(FalloutGrid.HexCenter(14268) - _layout!.Origin, 0); _camera.Size = 12; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "architecture-alcoves.png"));
            // Left scorpion room on Elevation 0 (hex 20124 — User Image 2: sunken basin + 2 blazing braziers + shadows + cave surround!)
            _focus = Point(FalloutGrid.HexCenter(20124) - _layout!.Origin, 0); _camera.Size = 14.5f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "architecture-scorpion-basin.png"));
            if (_wallPlan!.Pieces.FirstOrDefault(p => p.Module == ArchitectureModule.PassageArch) is { } passage)
            {
                _focus = Point(new GroundPoint(passage.Origin.X + passage.Direction.X * passage.Length / 2, passage.Origin.Z + passage.Direction.Z * passage.Length / 2), 0);
                _camera.Size = 9; UpdateCamera(); await Capture(Path.ChangeExtension(_capture, "architecture-passage.png"));
            }
            foreach (int elevation in new[] { 1, 2 })
            {
                ChangeElevation(elevation); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, $"architecture-elevation{elevation}.png"));
            }
            // Niche pot on elevation 1 (hex 14080): its blocker stays open between the two walls.
            ChangeElevation(1); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _focus = Point(FalloutGrid.HexCenter(14080) - _layout!.Origin, 0); _camera.Size = 9; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "architecture-niche-pot.png"));
            // The first giant ant and radscorpion of this elevation, close.
            foreach (int pid in new[] { GiantAntPid, FalloutRemake.Runtime.WorldSession.RadscorpionPid })
                if (_layout!.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == pid) is { } creature)
                {
                    _focus = Point(creature.Position, 0); _camera.Size = 5; UpdateCamera();
                    await Capture(Path.ChangeExtension(_capture, pid == GiantAntPid ? "creature-ant.png" : "creature-radscorpion.png"));
                }
            // A stone table of this elevation, close.
            if (_bodies.Values.FirstOrDefault(b => b.HasMeta("prop_model") && b.GetMeta("prop_model").AsString() == "Mesa_Pedra_tempsf04_05") is { } table)
            {
                _focus = new Vector3(table.Position.X, 0, table.Position.Z); _camera.Size = 6; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "prop-table.png"));
            }
            // The containers of this elevation (big vase, chests), close.
            foreach (string model in new[] { "ArroyoTallClayJar.glb", "gomorrahvase01.glb", "Bau_Madeira_chest1" })
                if (_bodies.Values.FirstOrDefault(b => b.HasMeta("prop_model") && b.GetMeta("prop_model").AsString() == model) is { } container)
                {
                    _focus = new Vector3(container.Position.X, 0, container.Position.Z); _camera.Size = 5; UpdateCamera();
                    await Capture(Path.ChangeExtension(_capture, $"prop-{Path.GetFileNameWithoutExtension(model)}.png"));
                }
            // The explosive's sealed wall (hex 14322) before the blast.
            _focus = Point(FalloutGrid.HexCenter(14322) - _layout!.Origin, 0); _camera.Size = 8; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "architecture-sealed-wall.png"));
            if (_pit != null)
            {
                _focus = Point(FalloutGrid.HexCenter(_pit.Anchor) - _layout!.Origin, 0); _camera.Size = 22; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "architecture-pit.png"));
                _camera.Size = 12; UpdateCamera(); await Capture(Path.ChangeExtension(_capture, "architecture-pit-close.png"));
            }
            GoToEntry(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            // First door from the entry (hex 24308), shut and open; the source door state is left as it was.
            if (_kitDoors.Values.OrderBy(d => d.Door.Source.Header.Tile != 24308).FirstOrDefault() is { } shown)
            {
                bool open = _doors?.Get(shown.Door.Source.Key)?.IsOpen == true;
                _focus = Point(shown.Door.Position, 0); _camera.Size = 9; UpdateCamera();
                PoseKitDoor(shown, false, false); await Capture(Path.ChangeExtension(_capture, "architecture-door-closed.png"));
                PoseKitDoor(shown, true, false); await Capture(Path.ChangeExtension(_capture, "architecture-door-open.png"));
                PoseKitDoor(shown, open, false);
                GoToEntry(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            // The player model at the entry and Cameron on elevation 2, close.
            if (_walkerNode != null)
            {
                _focus = _walkerNode.Position; _camera.Size = 3.5f; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "actor-player.png"));
                await CaptureActorPoses();
            }
            ChangeElevation(2); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            // Cameron's cavern wide shot matching User Image 1 (cave rock walls, 4 round pillars, roaring firepit, 2 blazing exit braziers, corridor!)
            _focus = Point(FalloutGrid.HexCenter(15127) - _layout!.Origin, 0); _camera.Size = 18.5f; UpdateCamera();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Capture(Path.ChangeExtension(_capture, "architecture-cameron-cavern.png"));
            // Verify Cameron's Vault door (tile 13528) opens into a 100% unobstructed carved cave exit tunnel (no cave rock blocking the open arch!)
            if (_kitDoors.Values.FirstOrDefault(d => d.Door.Source.Header.Tile == 13528) is { } cameronDoor)
            {
                PoseKitDoor(cameronDoor, open: true, animate: false);
                _focus = Point(FalloutGrid.HexCenter(13528) - _layout!.Origin, 0); _camera.Size = 9.5f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "architecture-cameron-door-open.png"));
                PoseKitDoor(cameronDoor, open: false, animate: false);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            _focus = Point(FalloutGrid.HexCenter(17327) - _layout!.Origin, 0); _camera.Size = 23.5f; UpdateCamera();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Capture(Path.ChangeExtension(_capture, "architecture-cameron-wide.png"));
            // Antechamber chest + wall torch (hex 20132): verify zero cave rock clipping through stone wall or chest!
            _focus = Point(FalloutGrid.HexCenter(20132) - _layout!.Origin, 0); _camera.Size = 9.5f; UpdateCamera();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Capture(Path.ChangeExtension(_capture, "architecture-cameron-chest.png"));
            if (_layout!.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == CameronPid) is { } cameron)
            {
                _focus = Point(cameron.Position, 0); _camera.Size = 3.5f; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "actor-cameron.png"));
            }
            GoToEntry(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        GD.Print($"TEMPLE_ARCHITECTURE_OK: kit walls, pillars, door archways, floor and torch lights on 3 elevations; filters, original floor, P switch, navigation and source bytes verified; {_kitStatus}.");
    }

    // arcaves elevation 1, identical in Vanilla and RPU: arhole1-4 on hex 22118, 151 sealed hexes (flood from the
    // anchor; the kit notes say 155), 52 blockers, 48 cut squares.
    private void CheckTemplePit()
    {
        if (_pit is not { Anchor: 22118 } pit || _pitModel == null) throw new InvalidDataException("Elevation 1 pit (arhole1-4 at hex 22118) was not built.");
        if (pit.Pocket.Length != 151 || pit.Ring.Length != 52 || pit.CutSquares.Length != 48)
            throw new InvalidDataException($"Pit plan differs from arcaves: {pit.Pocket.Length} pocket hexes, {pit.Ring.Length} ring hexes, {pit.CutSquares.Length} cut squares.");
        if (pit.Ring.Any(t => !_layout!.Objects.Any(o => o.Source.Header.Tile == t && IsWallFiller(o)))) throw new InvalidDataException("Pit ring hex without a block.frm blocker.");
        var cut = pit.CutSquares.ToHashSet();
        if (_architectureFloor.Any(c => c.GetMeta("source_squares").AsInt32Array().Any(cut.Contains))) throw new InvalidDataException("Kit floor tile laid over the pit.");
        // Counted when sunk: the headless renderer does not read multimesh transforms back.
        if (_pitSunkSquares != cut.Count || cut.Any(s => !_layout!.Floors.Any(f => f.Square == s))) throw new InvalidDataException("A cut-out floor square still caps the pit.");
        if (pit.Keys.Any(key => _bodies[key].GetChildren().OfType<MeshInstance3D>().Any(m => m.Visible))) throw new InvalidDataException("An arhole proxy is drawn over the pit.");
        if (pit.Pocket.Any(t => _wallPlan!.Draws(FalloutGrid.HexCenter(t) - _layout!.Origin))) throw new InvalidDataException("Kit stone inside the pit.");
        int parts = _architectureParts.Count(p => p.Keys == pit.Keys);
        if (parts == 0 || _pitModel.Scale.DistanceTo(Vector3.One * (float)TempleArchitecture.KitScale) > 1e-4f) throw new InvalidDataException("Pit model missing or not at kit scale.");
        GD.Print($"TEMPLE_PIT_OK: arhole1-4 at hex {pit.Anchor} by PID and tile; {pit.Pocket.Length} sealed hexes; {pit.Ring.Length} blockers; {pit.CutSquares.Length} floor squares sunk; {parts} pit meshes at scale {TempleArchitecture.KitScale}.");
    }
}

public partial class PreviewHud
{
    private readonly CheckButton _architecture = new() { Name = "ArchitectureAction", Text = "Arquitetura 3D", ButtonPressed = true, ClipText = true };
    public Action<bool>? ArchitectureRequested;
    private void AddArchitectureControls(VBoxContainer controls)
    {
        controls.AddChild(_architecture); _architecture.Toggled += enabled => ArchitectureRequested?.Invoke(enabled);
        _architecture.TooltipText = "Alternar entre o kit modular do Temple e as formas provisórias. IDs, bloqueios e caminhos permanecem iguais.";
    }
    public void Architecture(bool active, bool available, string status)
    {
        _architecture.SetPressedNoSignal(active); _architecture.Disabled = !available;
        _architecture.TooltipText = status + ". Alterna com as formas provisórias; IDs, bloqueios e caminhos permanecem iguais.";
    }
}
