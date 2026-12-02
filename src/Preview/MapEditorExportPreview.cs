using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Headless work-scene exporter (<c>--export-editor-scene</c>) for the hybrid Godot Map Editor
/// (<c>addons/fallout_map_editor</c>). Runs the exact runtime map builder in editor export mode, promotes every
/// tracked <c>.map</c> object, dressing prop, critter, extra prop, and extra light into individually selectable
/// bottom-center-pivoted <see cref="Node3D"/>s with canonical <c>fo_*</c> metadata, attaches editor raycast colliders
/// to terrain meshes for the Terrain Brush, and packs a temporary <c>.scn</c> work scene under
/// <c>res://.local/editor_scenes/</c> (gitignored).
/// </summary>
public partial class TemplePreview
{
    private static readonly Regex UnsafeNodeNameChars = new(@"[^A-Za-z0-9_]", RegexOptions.Compiled);

    private sealed class EditorMultiMeshSnapshot
    {
        public Transform3D[] Transforms;
        public Color[]? InstanceColors;
        public int VisibleCount = -1;

        public EditorMultiMeshSnapshot(int count, bool useColors)
        {
            int n = Math.Max(0, count);
            Transforms = new Transform3D[n];
            for (int i = 0; i < n; i++) Transforms[i] = Transform3D.Identity;
            if (useColors)
            {
                InstanceColors = new Color[n];
                for (int i = 0; i < n; i++) InstanceColors[i] = Godot.Colors.White;
            }
        }
    }

    private readonly Dictionary<ulong, EditorMultiMeshSnapshot> _editorMultiMeshSnapshots = new();

    private EditorMultiMeshSnapshot GetOrCreateEditorMultiMeshSnapshot(MultiMesh mm)
    {
        ulong id = mm.GetInstanceId();
        int count = mm.InstanceCount;
        bool useColors = mm.UseColors;
        if (!_editorMultiMeshSnapshots.TryGetValue(id, out EditorMultiMeshSnapshot? snap)
            || snap.Transforms.Length != count
            || (useColors && snap.InstanceColors == null))
        {
            snap = new EditorMultiMeshSnapshot(count, useColors);
            _editorMultiMeshSnapshots[id] = snap;
        }
        return snap;
    }

    private void SetMultiMeshInstanceTransform(MultiMesh mm, int index, Transform3D tf)
    {
        mm.SetInstanceTransform(index, tf);
        if (!_editorExportMode || index < 0) return;
        EditorMultiMeshSnapshot snap = GetOrCreateEditorMultiMeshSnapshot(mm);
        if (index < snap.Transforms.Length)
            snap.Transforms[index] = tf;
    }

    private void SetMultiMeshInstanceColor(MultiMesh mm, int index, Color color)
    {
        mm.SetInstanceColor(index, color);
        if (!_editorExportMode || index < 0) return;
        EditorMultiMeshSnapshot snap = GetOrCreateEditorMultiMeshSnapshot(mm);
        if (snap.InstanceColors != null && index < snap.InstanceColors.Length)
            snap.InstanceColors[index] = color;
    }

    private void SetMultiMeshVisibleCount(MultiMesh mm, int count)
    {
        mm.VisibleInstanceCount = count;
        if (!_editorExportMode) return;
        GetOrCreateEditorMultiMeshSnapshot(mm).VisibleCount = count;
    }

    private static string SanitizeNodeName(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string cleaned = UnsafeNodeNameChars.Replace(raw.Trim(), "_");
        while (cleaned.Contains("__", StringComparison.Ordinal))
            cleaned = cleaned.Replace("__", "_", StringComparison.Ordinal);
        cleaned = cleaned.Trim('_');
        return cleaned.Length == 0 ? fallback : cleaned;
    }

    private async Task ExportCurrentMapForEditor()
    {
        if (_map == null || _layout == null || _campaign == null)
            throw new InvalidOperationException("Cannot export editor scene before map is loaded.");

        // Allow 1 frame for all deferred visuals to settle.
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        string stem = _activeMapStem ?? ResolveCurrentMapStem();
        string defaultOut = $"res://.local/editor_scenes/{MapAuthoringStore.MapFolderName(stem, _elevation)}_work.scn";
        string outPath = string.IsNullOrWhiteSpace(_editorExportOutPath) ? defaultOut : _editorExportOutPath!;
        string absOutPath = outPath.StartsWith("res://", StringComparison.Ordinal)
            ? ProjectSettings.GlobalizePath(outPath)
            : Path.GetFullPath(outPath);
        string? outDir = Path.GetDirectoryName(absOutPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        var root = new Node3D { Name = $"MapEditor_{stem}_e{_elevation}" };
        root.SetMeta("fo_editor_scene", true);
        root.SetMeta("fo_map_name", stem);
        root.SetMeta("fo_map_id", _campaign.CurrentMap);
        root.SetMeta("fo_elevation", _elevation);
        root.SetMeta("fo_origin_x", (float)_layout.Origin.X);
        root.SetMeta("fo_origin_z", (float)_layout.Origin.Z);
        root.SetMeta("fo_authored_root", AuthoredRootPath);
        root.SetMeta("fo_entering_tile", _map.Prefix.Header.EnteringTile);
        root.SetMeta("fo_entering_elev", _map.Prefix.Header.EnteringElevation);
        var (navTotal, navBlocked) = ExportNavigationHexMetadata(root);

        // 1. Environment + Sun + Exact Fallout 2 Isometric Reference Camera
        var envGroup = new Node3D { Name = "Environment" };
        root.AddChild(envGroup);
        if (_environment != null)
        {
            envGroup.AddChild(new WorldEnvironment
            {
                Name = "WorldEnvironment",
                Environment = (Godot.Environment)_environment.Duplicate()
            });
        }
        if (_sun != null && IsInstanceValid(_sun))
        {
            envGroup.AddChild(new DirectionalLight3D
            {
                Name = "Sun",
                LightColor = _sun.LightColor,
                LightEnergy = _sun.LightEnergy,
                RotationDegrees = _sun.RotationDegrees,
                ShadowEnabled = _sun.ShadowEnabled,
                DirectionalShadowMaxDistance = _sun.DirectionalShadowMaxDistance
            });
        }

        Vector3 entryFocus = Point(FalloutGrid.HexCenter(_map.Prefix.Header.EnteringTile) - _layout.Origin, 0f);
        float camDist = 60f;
        Vector3 camOffset = new(
            Mathf.Sin(DefaultIsometricYaw) * Mathf.Cos(CameraPitch) * camDist,
            Mathf.Sin(CameraPitch) * camDist,
            Mathf.Cos(DefaultIsometricYaw) * Mathf.Cos(CameraPitch) * camDist);
        var isoCam = new Camera3D
        {
            Name = "IsometricReferenceCamera",
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = DefaultGameplayZoom,
            Near = 0.1f,
            Far = 700f,
            Position = entryFocus + camOffset
        };
        envGroup.AddChild(isoCam);
        isoCam.LookAtFromPosition(entryFocus + camOffset, entryFocus, Vector3.Up);

        // 2. BaseGeometry: transfer non-editable map base layers (terrain, cavern shell, walls, doors, goo, base lights)
        var baseGroup = new Node3D { Name = "BaseGeometry" };
        root.AddChild(baseGroup);

        var skipNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "OriginalFloorCells",
            "Selection",
            "AuthoredMapExtras",
            "AuthoredWallExtras",
            "ExitHighlightMarkers",
            "ExitGridZones",
            "NavigationMarker",
            "PlannedRoute",
            "RoutePreviewLine",
            "RoutePreviewTarget",
            "HexPassability",
            "TrapPlates",
            "PlacedUses",
            "GroundItems"
        };
        var toTransfer = new List<Node>();
        foreach (Node child in _world.GetChildren())
        {
            if (ReferenceEquals(child, _highlight) || ReferenceEquals(child, _arrow)) continue;
            if (child is MeshInstance3D mi && _sharedBeaconMesh != null && ReferenceEquals(mi.Mesh, _sharedBeaconMesh)) continue;
            string n = child.Name.ToString();
            if (skipNames.Contains(n)) continue;
            if (n.StartsWith("Object_", StringComparison.Ordinal)) continue;
            if (n.StartsWith("Pick3D", StringComparison.Ordinal)) continue;
            if (child is Label3D) continue;
            toTransfer.Add(child);
        }

        foreach (Node child in toTransfer)
        {
            _world.RemoveChild(child);
            StripPickBodiesRecursive(child);
            baseGroup.AddChild(child);
        }

        // Attach editor raycast colliders to every terrain mesh so the Godot Terrain Brush can paint/sculpt smoothly!
        int terrainCount = 0;
        foreach (MeshInstance3D terrainMi in _authoredTerrainNodes)
        {
            if (!IsInstanceValid(terrainMi) || terrainMi.Mesh == null || !baseGroup.IsAncestorOf(terrainMi))
                continue;
            AttachEditorTerrainCollider(terrainMi);
            terrainCount++;
        }

        // For maps without a custom 3D terrain mesh (e.g. Temple of Trials, Rat Caves, Den, Modoc, Vault City):
        // preserve OriginalFloorCells when no 3D floor exists, add fallback Object_* reference geometry on generic RPU maps,
        // and attach a flat EditorTerrainCollider plane so Asset Placement & Hex Brush work across all 173 RPU maps!
        bool has3DFloor = terrainCount > 0 || _architectureFloor.Length > 0;
        if (!has3DFloor && _floor != null && IsInstanceValid(_floor))
        {
            _floor.GetParent()?.RemoveChild(_floor);
            _floor.Visible = true;
            baseGroup.AddChild(_floor);
        }
        if (terrainCount == 0 && _layout.Floors.Length > 0)
        {
            AttachFallbackFloorCollider(baseGroup);
        }
        if (!has3DFloor && _editorTrackedObjects.Count == 0)
        {
            TransferFallbackMapReferenceObjects(baseGroup);
        }

        // Transfer universal 3D voxel cave walls if mounted under AuthoredWallExtras (for maps without a custom wall container)
        if (_activeCaveVoxelNode != null && IsInstanceValid(_activeCaveVoxelNode))
        {
            if (!baseGroup.IsAncestorOf(_activeCaveVoxelNode))
            {
                _activeCaveVoxelNode.GetParent()?.RemoveChild(_activeCaveVoxelNode);
                baseGroup.AddChild(_activeCaveVoxelNode);
            }
            AttachEditorCaveVoxelColliders(_activeCaveVoxelNode);
        }

        // Lock BaseGeometry nodes in the Godot 3D Viewport so terrain/walls/roofs never hijack clicks from editable props!
        SetEditLockRecursive(baseGroup, true);

        // 3. MapObjects & Dressing: individually selectable bottom-center-pivoted Node3Ds!
        var mapObjectsGroup = new Node3D { Name = "MapObjects" };
        var dressingGroup = new Node3D { Name = "Dressing" };
        root.AddChild(mapObjectsGroup);
        root.AddChild(dressingGroup);

        int mapObjCount = 0;
        int dressingCount = 0;
        foreach (AuthoredTrackedObject rec in _editorTrackedObjects.Values.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            Node3D targetParent = rec.Kind == "map_object" ? mapObjectsGroup : dressingGroup;
            string nodeName = SanitizeNodeName(rec.DisplayName, rec.Kind == "map_object" ? "MapObj" : "Dress");
            Node3D? spawned = SpawnEditorSelectableAssetNode(targetParent, nodeName, rec);
            if (spawned == null) continue;
            if (rec.Kind == "map_object") mapObjCount++;
            else dressingCount++;
        }

        // 4. Critters: living .map critters on this elevation with hex-snap & script-warning metadata!
        var crittersGroup = new Node3D { Name = "Critters" };
        root.AddChild(crittersGroup);
        int critterCount = PopulateEditorCritters(crittersGroup);

        // 5. ExtraProps & ExtraLights from active overrides.json
        var extraPropsGroup = new Node3D { Name = "ExtraProps" };
        var extraLightsGroup = new Node3D { Name = "ExtraLights" };
        root.AddChild(extraPropsGroup);
        root.AddChild(extraLightsGroup);

        int extraPropCount = 0;
        int extraLightCount = 0;
        if (_activeAuthoringDoc != null)
        {
            foreach (ExtraPropPlacement prop in _activeAuthoringDoc.ExtraProps)
            {
                ArroyoAsset? asset = LoadArroyoAsset(prop.AssetPath);
                if (asset == null) continue;
                Node3D node = SpawnEditorExtraPropNode(extraPropsGroup, prop, asset);
                if (node != null) extraPropCount++;
            }
            foreach (ExtraLightPlacement light in _activeAuthoringDoc.ExtraLights)
            {
                var lNode = new OmniLight3D
                {
                    Name = SanitizeNodeName($"ExtraLight_{light.Id}", "ExtraLight"),
                    Position = ToVector3(light.Position),
                    LightColor = new Color(light.ColorHex),
                    LightEnergy = light.Energy,
                    OmniRange = light.Range,
                    OmniAttenuation = 1.35f,
                    ShadowEnabled = light.CastShadow
                };
                lNode.SetMeta("fo_kind", "extra_light");
                lNode.SetMeta("fo_extra_id", light.Id);
                lNode.SetMeta("fo_authored_by", light.AuthoredBy);
                extraLightsGroup.AddChild(lNode);
                extraLightCount++;
            }
        }

        // Preserve CPU-side MultiMesh buffers & Texture2DArray layer sources before headless PackedScene.Pack
        // (Godot's Dummy Renderer drops GPU-only MultiMesh buffers and Texture2DArray slices during serialization).
        var processedMats = new HashSet<ulong>();
        PrepareEditorSceneResourcesForHeadlessPack(root, processedMats);

        // Assign Owner = root cleanly for PackedScene.Pack (never overwriting internal children of instanced .glb scenes!)
        AssignSceneOwnersRecursive(root, root);

        var packed = new PackedScene();
        Error packErr = packed.Pack(root);
        if (packErr != Error.Ok)
            throw new InvalidOperationException($"PackedScene.Pack failed for {stem}_e{_elevation}: {packErr}");

        Error saveErr = ResourceSaver.Save(packed, outPath);
        if (saveErr != Error.Ok)
            throw new InvalidOperationException($"ResourceSaver.Save failed for '{outPath}': {saveErr}");

        root.Free();

        GD.Print($"MAP_EDITOR_EXPORT_OK: path={outPath}, map={stem}, elev={_elevation}, " +
            $"mapObjects={mapObjCount}, dressing={dressingCount}, critters={critterCount}, " +
            $"extraProps={extraPropCount}, extraLights={extraLightCount}, terrains={terrainCount}, " +
            $"navHexes={navTotal}, blockedHexes={navBlocked}.");
    }

    private (int TotalHexes, int BaseBlockedHexes) ExportNavigationHexMetadata(Node3D root)
    {
        if (_layout == null) return (0, 0);

        var hexSet = new HashSet<int>();
        foreach (PreviewFloor fl in _layout.Floors)
        {
            int? centerHex = FalloutGrid.HexAt(new GroundPoint(
                fl.Position.X + _layout.Origin.X,
                fl.Position.Z + _layout.Origin.Z));
            if (centerHex is not int h || !HexNavigation.Valid(h)) continue;
            int col = h % 200;
            int row = h / 200;
            for (int dr = -2; dr <= 2; dr++)
            {
                int nr = row + dr;
                if (nr < 0 || nr >= 200) continue;
                int rowBase = nr * 200;
                for (int dc = -2; dc <= 2; dc++)
                {
                    int nc = col + dc;
                    if (nc < 0 || nc >= 200) continue;
                    hexSet.Add(rowBase + nc);
                }
            }
        }

        foreach (PreviewObject po in _layout.Objects)
        {
            int tile = po.Source.Header.Tile;
            if (!HexNavigation.Valid(tile)) continue;
            hexSet.Add(tile);
            for (int dir = 0; dir < 6; dir++)
            {
                if (FalloutGrid.Neighbor(tile, dir) is int nb && HexNavigation.Valid(nb))
                    hexSet.Add(nb);
            }
        }

        if (_elevation == _map!.Prefix.Header.EnteringElevation && HexNavigation.Valid(_map.Prefix.Header.EnteringTile))
            hexSet.Add(_map.Prefix.Header.EnteringTile);

        var manualBlock = new HashSet<int>();
        if (_activeAuthoringDoc?.HexBlocks?.Block != null)
            foreach (int h in _activeAuthoringDoc.HexBlocks.Block)
                manualBlock.Add(h);

        int[] sortedHexes = hexSet.OrderBy(h => h).ToArray();
        var baseBlocked = new List<int>();
        var exits = new List<int>();
        var hazards = new List<int>();
        var doors = new List<int>();

        // BuildNavigation() leaves _navigation null when exporting a non-entry elevation (e.g. E1/E2);
        // fall back directly to DoorSession.Navigation(_elevation) so every elevation exports real blocked hexes!
        HexNavigation? nav = _navigation ?? _doors?.Navigation(_elevation);
        if (nav != null)
        {
            foreach (int h in sortedHexes)
            {
                if (nav.IsExit(h)) exits.Add(h);
                if (nav.IsHazard(h)) hazards.Add(h);
                bool isDoor = false;
                IReadOnlyList<HexBlocker> blockers = nav.BlockersAt(h);
                for (int i = 0; i < blockers.Count; i++)
                {
                    if (blockers[i].IsDoor) { isDoor = true; break; }
                }
                if (isDoor) doors.Add(h);
                if (!nav.Walkable(h) && !manualBlock.Contains(h))
                    baseBlocked.Add(h);
            }
        }

        root.SetMeta("fo_nav_map_hexes", sortedHexes);
        root.SetMeta("fo_nav_base_blocked_hexes", baseBlocked.ToArray());
        root.SetMeta("fo_nav_exit_hexes", exits.ToArray());
        root.SetMeta("fo_nav_hazard_hexes", hazards.ToArray());
        root.SetMeta("fo_nav_door_hexes", doors.ToArray());
        return (sortedHexes.Length, baseBlocked.Count);
    }

    private Node3D? SpawnEditorSelectableAssetNode(Node3D parent, string nodeName, AuthoredTrackedObject rec)
    {
        ArroyoAsset? asset = LoadArroyoAsset(rec.EffectiveAssetPath);
        if (asset == null) return null;

        Node3D node = BuildBottomCenteredEditorNode(
            parent, nodeName, rec.EffectiveAssetPath, asset,
            rec.EffectivePivotPos, rec.EffectiveRotDeg, rec.EffectiveScale,
            rec.CastShadow, rec.WallCutout, rec.MaterialOverride);

        node.Visible = !rec.Hidden;
        node.SetMeta("_edit_group_", true);
        node.SetMeta("fo_kind", rec.Kind);
        node.SetMeta("fo_key", rec.Key);
        node.SetMeta("fo_asset_path", rec.EffectiveAssetPath);
        node.SetMeta("fo_base_asset_path", rec.BaseAssetPath);
        node.SetMeta("fo_base_pos", rec.BasePivotPos);
        node.SetMeta("fo_base_rot_deg", rec.BaseRotDeg);
        node.SetMeta("fo_base_scale", rec.BaseScale);
        node.SetMeta("fo_solid_blocker", rec.SolidBlocker);
        node.SetMeta("fo_base_solid_blocker", rec.SolidBlocker);
        node.SetMeta("fo_blocker_shrink", rec.BlockerShrink);
        node.SetMeta("fo_wall_cutout", rec.WallCutout);
        node.SetMeta("fo_cast_shadow", rec.CastShadow);
        if (rec.SourceObject != null)
        {
            node.SetMeta("fo_hex", rec.SourceObject.Source.Header.Tile);
            node.SetMeta("fo_pid", rec.SourceObject.Source.Header.Pid);
        }
        return node;
    }

    private Node3D SpawnEditorExtraPropNode(Node3D parent, ExtraPropPlacement prop, ArroyoAsset asset)
    {
        Node3D node = BuildBottomCenteredEditorNode(
            parent,
            SanitizeNodeName($"ExtraProp_{prop.Id}", "ExtraProp"),
            prop.AssetPath,
            asset,
            ToVector3(prop.Position),
            ToVector3(prop.RotationDeg),
            ToVector3(prop.Scale),
            prop.CastShadow,
            prop.WallCutout,
            materialOverride: null);

        node.SetMeta("_edit_group_", true);
        node.SetMeta("fo_kind", "extra_prop");
        node.SetMeta("fo_extra_id", prop.Id);
        node.SetMeta("fo_authored_by", prop.AuthoredBy);
        node.SetMeta("fo_label", prop.Label);
        node.SetMeta("fo_asset_path", prop.AssetPath);
        node.SetMeta("fo_solid_blocker", prop.SolidBlocker);
        node.SetMeta("fo_blocker_shrink", prop.BlockerShrink);
        node.SetMeta("fo_wall_cutout", prop.WallCutout);
        node.SetMeta("fo_cast_shadow", prop.CastShadow);
        node.SetMeta("fo_layer", string.IsNullOrWhiteSpace(prop.Layer) ? "scenery" : prop.Layer);
        return node;
    }

    private Node3D BuildBottomCenteredEditorNode(
        Node3D parent,
        string nodeName,
        string assetPath,
        ArroyoAsset asset,
        Vector3 pivotPos,
        Vector3 rotDeg,
        Vector3 scale,
        bool castShadow,
        bool wallCutout,
        Material? materialOverride)
    {
        Vector3 anchor = AssetBottomCenterAnchor(asset);
        var root = new Node3D
        {
            Name = nodeName,
            Position = pivotPos,
            RotationDegrees = rotDeg,
            Scale = scale
        };
        parent.AddChild(root);

        // Prefer instancing the external .glb PackedScene directly when no custom material override is needed:
        // keeps the work .scn lightweight, fast to open, and preserves exact live textures!
        if (materialOverride == null && !wallCutout && ResourceLoader.Exists(assetPath)
            && ResourceLoader.Load<PackedScene>(assetPath) is { } externalScene)
        {
            Node3D inst = externalScene.Instantiate<Node3D>();
            inst.Name = "Model";
            inst.Position = -anchor;
            if (!castShadow)
                DisableShadowsRecursive(inst);
            root.AddChild(inst);
            return root;
        }

        // Fallback for weathered/custom-material or cutout props: emit clean MeshInstance3Ds directly under root.
        Transform3D shift = new(Basis.Identity, -anchor);
        int idx = 0;
        foreach (ArroyoPart part in asset.Parts)
        {
            Material? mat = materialOverride ?? part.Material;
            if (wallCutout && mat != null)
                mat = GetOrCreateWallCutoutMaterial(mat);
            root.AddChild(new MeshInstance3D
            {
                Name = $"Part_{idx++}",
                Mesh = part.Mesh,
                MaterialOverride = mat,
                Transform = shift * part.Transform,
                CastShadow = castShadow
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        return root;
    }

    private int PopulateEditorCritters(Node3D crittersGroup)
    {
        if (_layout == null || _map == null) return 0;
        int count = 0;
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Kind != PreviewKind.Critter) continue;
            ProjectedCritterSpawn proj = MapAuthoringStore.ProjectCritterSpawn(obj.Source, _activeAuthoringDoc);
            int baseHex = obj.Source.Header.Tile;
            int baseFacing = ((obj.Source.Header.Rotation % 6) + 6) % 6;
            GroundPoint localPos = FalloutGrid.HexCenter(proj.SpawnHex) - _layout.Origin;
            float gy = SampleWalkableGroundY(localPos);
            float yaw = MapAuthoringStore.HexFacingToYawRadians(proj.Facing);

            string? scriptName = ScriptNameFor(obj.Source);
            bool hasScript = obj.Source.Header.ScriptIndex > 0;
            string critterLabel = ResolveEditorCritterLabel(obj);

            var node = new Node3D
            {
                Name = SanitizeNodeName($"{critterLabel}_h{proj.SpawnHex}", $"Critter_{obj.Source.Offset}"),
                Position = Point(localPos, gy),
                Rotation = new Vector3(0f, yaw, 0f),
                Visible = !proj.Hidden
            };
            node.SetMeta("_edit_group_", true);
            node.SetMeta("fo_kind", "critter");
            node.SetMeta("fo_key", obj.Source.Key);
            node.SetMeta("fo_pid", obj.Source.Header.Pid);
            node.SetMeta("fo_base_hex", baseHex);
            node.SetMeta("fo_base_facing", baseFacing);
            node.SetMeta("fo_current_hex", proj.SpawnHex);
            node.SetMeta("fo_current_facing", proj.Facing);
            node.SetMeta("fo_has_script", hasScript);
            node.SetMeta("fo_script_name", scriptName ?? "");
            crittersGroup.AddChild(node);

            // Attach the creature's actual 3D model if resolved, plus a subtle directional ground ring/arrow!
            bool attachedModel = false;
            ActorModel? actorSpec = ResolveCritterActorModel(obj, out _, out _, out _);
            if (actorSpec != null && ResourceLoader.Exists(actorSpec.Path)
                && ResourceLoader.Load<PackedScene>(actorSpec.Path) is { } actorScene)
            {
                Node3D inst = actorScene.Instantiate<Node3D>();
                inst.Name = "CritterModel";
                // CreatureModels faces -Z while HexFacingToYawRadians faces +Z -> rotate child 180 deg around Y.
                inst.RotationDegrees = new Vector3(0f, 180f, 0f);
                inst.Scale = Vector3.One * actorSpec.Scale;
                node.AddChild(inst);
                attachedModel = true;
            }
            if (!attachedModel)
            {
                float h = CritterHeight(obj.Source.Header.Pid);
                var cap = new CapsuleMesh { Radius = 0.28f, Height = MathF.Max(0.7f, h) };
                var mat = new StandardMaterial3D { AlbedoColor = hasScript ? new Color("f0b44c") : new Color("d9534f"), Roughness = 0.6f };
                node.AddChild(new MeshInstance3D
                {
                    Name = "CritterProxy",
                    Mesh = cap,
                    MaterialOverride = mat,
                    Position = new Vector3(0f, cap.Height * 0.5f, 0f)
                });
            }

            // Small forward direction cone (+Z) so facing direction 0..5 is immediately legible in Godot Editor!
            var arrowMesh = new PrismMesh { Size = new Vector3(0.28f, 0.42f, 0.10f) };
            var arrowMat = new StandardMaterial3D
            {
                AlbedoColor = hasScript ? new Color("ffcf55") : new Color("ff5544"),
                EmissionEnabled = true,
                Emission = hasScript ? new Color("ffaa22") : new Color("ff3322"),
                EmissionEnergyMultiplier = 0.8f,
                Roughness = 0.4f
            };
            node.AddChild(new MeshInstance3D
            {
                Name = "FacingArrow",
                Mesh = arrowMesh,
                MaterialOverride = arrowMat,
                Position = new Vector3(0f, 0.08f, 0.55f),
                RotationDegrees = new Vector3(90f, 0f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            count++;
        }
        return count;
    }

    private string ResolveEditorCritterLabel(PreviewObject obj)
    {
        if (KlamathCreatureCatalog.For(obj.Source.Header.Pid) is { } k) return k.Name;
        if (ResolveKlamathNpc(obj) is { } kn) return kn.Name;
        if (ResolveArroyoNpc(obj) is { } an) return an.DisplayName;
        if (CritterArtFor(obj.Source) is { Length: > 0 } art) return art;
        return $"Critter_{obj.Source.Offset}";
    }

    private static void AttachEditorTerrainCollider(MeshInstance3D terrainMi)
    {
        if (terrainMi.Mesh == null) return;
        Shape3D? trimesh = terrainMi.Mesh.CreateTrimeshShape();
        if (trimesh == null) return;
        var body = new StaticBody3D
        {
            Name = "EditorTerrainCollider",
            CollisionLayer = 1u << 19, // Dedicated editor terrain brush raycast layer (layer 20)
            CollisionMask = 0
        };
        body.AddChild(new CollisionShape3D { Name = "TerrainShape", Shape = trimesh });
        terrainMi.AddChild(body);
    }

    private void AttachFallbackFloorCollider(Node3D baseGroup)
    {
        if (_layout == null || _layout.Floors.Length == 0) return;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        foreach (PreviewFloor fl in _layout.Floors)
        {
            if ((float)fl.Position.X < minX) minX = (float)fl.Position.X;
            if ((float)fl.Position.X > maxX) maxX = (float)fl.Position.X;
            if ((float)fl.Position.Z < minZ) minZ = (float)fl.Position.Z;
            if ((float)fl.Position.Z > maxZ) maxZ = (float)fl.Position.Z;
        }
        if (!float.IsFinite(minX)) return;
        float sx = MathF.Max(16f, (maxX - minX) + 12f);
        float sz = MathF.Max(16f, (maxZ - minZ) + 12f);
        var body = new StaticBody3D
        {
            Name = "EditorTerrainCollider",
            Position = new Vector3(0.5f * (minX + maxX), -0.05f, 0.5f * (minZ + maxZ)),
            CollisionLayer = 1u << 19,
            CollisionMask = 0
        };
        body.AddChild(new CollisionShape3D
        {
            Name = "FallbackFloorBox",
            Shape = new BoxShape3D { Size = new Vector3(sx, 0.10f, sz) }
        });
        baseGroup.AddChild(body);
    }

    private void TransferFallbackMapReferenceObjects(Node3D baseGroup)
    {
        if (_layout == null) return;
        var refGroup = new Node3D { Name = "FallbackMapReference" };
        int transferred = 0;
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (obj.Hidden || obj.Kind == PreviewKind.Critter || obj.Kind == PreviewKind.Exit) continue;
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body) || !IsInstanceValid(body) || !body.Visible)
                continue;
            var holder = new Node3D
            {
                Name = $"Ref_{obj.Kind}_{obj.Source.Offset}",
                Position = body.Position,
                Rotation = body.Rotation,
                Scale = body.Scale
            };
            bool addedVisual = false;
            foreach (Node ch in body.GetChildren())
            {
                if (ch is MeshInstance3D mi && mi.Visible && mi.Mesh != null)
                {
                    holder.AddChild(new MeshInstance3D
                    {
                        Name = mi.Name,
                        Mesh = mi.Mesh,
                        MaterialOverride = mi.MaterialOverride,
                        Transform = mi.Transform,
                        CastShadow = mi.CastShadow
                    });
                    addedVisual = true;
                }
            }
            if (addedVisual)
            {
                refGroup.AddChild(holder);
                transferred++;
            }
            else
            {
                holder.Free();
            }
        }
        if (transferred > 0)
            baseGroup.AddChild(refGroup);
        else
            refGroup.Free();
    }

    private void PrepareEditorSceneResourcesForHeadlessPack(Node node, HashSet<ulong> processedMats)
    {
        if (node is MeshInstance3D mi)
        {
            SanitizeShaderMaterialForHeadlessPack(mi.MaterialOverride, processedMats);
            if (mi.Mesh != null)
            {
                int sc = mi.Mesh.GetSurfaceCount();
                for (int s = 0; s < sc; s++)
                {
                    SanitizeShaderMaterialForHeadlessPack(mi.GetSurfaceOverrideMaterial(s), processedMats);
                    SanitizeShaderMaterialForHeadlessPack(mi.Mesh.SurfaceGetMaterial(s), processedMats);
                }
            }
        }
        else if (node is MultiMeshInstance3D mmi)
        {
            SanitizeShaderMaterialForHeadlessPack(mmi.MaterialOverride, processedMats);
            if (mmi.Multimesh != null)
            {
                if (mmi.Multimesh.Mesh != null)
                {
                    int sc = mmi.Multimesh.Mesh.GetSurfaceCount();
                    for (int s = 0; s < sc; s++)
                        SanitizeShaderMaterialForHeadlessPack(mmi.Multimesh.Mesh.SurfaceGetMaterial(s), processedMats);
                }
                if (_editorMultiMeshSnapshots.TryGetValue(mmi.Multimesh.GetInstanceId(), out EditorMultiMeshSnapshot? snap)
                    && snap.Transforms.Length > 0)
                {
                    bool useColors = mmi.Multimesh.UseColors && snap.InstanceColors != null;
                    int stride = useColors ? 16 : 12;
                    int count = snap.Transforms.Length;
                    var buf = new float[count * stride];
                    for (int i = 0; i < count; i++)
                    {
                        Transform3D tf = snap.Transforms[i];
                        int b = i * stride;
                        // Godot 4 MultiMesh 3D buffer layout: 3x4 row-major affine matrix (Row0, Row1, Row2) + optional RGBA color.
                        buf[b + 0] = tf.Basis.X.X; buf[b + 1] = tf.Basis.Y.X; buf[b + 2] = tf.Basis.Z.X; buf[b + 3] = tf.Origin.X;
                        buf[b + 4] = tf.Basis.X.Y; buf[b + 5] = tf.Basis.Y.Y; buf[b + 6] = tf.Basis.Z.Y; buf[b + 7] = tf.Origin.Y;
                        buf[b + 8] = tf.Basis.X.Z; buf[b + 9] = tf.Basis.Y.Z; buf[b + 10] = tf.Basis.Z.Z; buf[b + 11] = tf.Origin.Z;
                        if (useColors)
                        {
                            Color c = snap.InstanceColors![i];
                            buf[b + 12] = c.R; buf[b + 13] = c.G; buf[b + 14] = c.B; buf[b + 15] = c.A;
                        }
                    }
                    mmi.SetMeta("fo_mm_buffer", buf);
                    mmi.SetMeta("fo_mm_visible_count", snap.VisibleCount >= 0 ? snap.VisibleCount : mmi.Multimesh.VisibleInstanceCount);
                }
            }
        }

        if (string.IsNullOrEmpty(node.SceneFilePath))
        {
            foreach (Node ch in node.GetChildren())
                PrepareEditorSceneResourcesForHeadlessPack(ch, processedMats);
        }
    }

    private void SanitizeShaderMaterialForHeadlessPack(Material? mat, HashSet<ulong> processedMats)
    {
        if (mat is not ShaderMaterial sm || !processedMats.Add(sm.GetInstanceId()))
            return;
        if (string.IsNullOrEmpty(_arroyoTerrainLayerDir) || _arroyoTerrainLayerStems.Length == 0)
            return;

        Variant alb = sm.GetShaderParameter("albedo_layers");
        Variant nrm = sm.GetShaderParameter("normal_layers");
        Variant orm = sm.GetShaderParameter("orm_layers");
        bool usesTerrainArrays = (alb.VariantType == Variant.Type.Object && alb.AsGodotObject() is Texture2DArray)
            || (nrm.VariantType == Variant.Type.Object && nrm.AsGodotObject() is Texture2DArray)
            || (orm.VariantType == Variant.Type.Object && orm.AsGodotObject() is Texture2DArray);
        if (!usesTerrainArrays)
            return;

        // Store the exact layer PNG sources in CPU metadata and strip the empty headless Texture2DArray objects
        // so loading the .scn in Godot Editor produces zero ERR_INVALID_PARAMETER errors and rebuilds crisp 1024px arrays on GPU.
        sm.SetMeta("fo_tex_array_dir", _arroyoTerrainLayerDir);
        sm.SetMeta("fo_tex_array_stems", _arroyoTerrainLayerStems);
        sm.SetMeta("fo_tex_array_size", _arroyoTerrainLayerSize);
        sm.SetShaderParameter("albedo_layers", default);
        sm.SetShaderParameter("normal_layers", default);
        sm.SetShaderParameter("orm_layers", default);
    }

    private static void SetEditLockRecursive(Node node, bool locked)
    {
        if (node is Node3D n3)
        {
            if (locked) n3.SetMeta("_edit_lock_", true);
            else if (n3.HasMeta("_edit_lock_")) n3.RemoveMeta("_edit_lock_");
        }
        if (string.IsNullOrEmpty(node.SceneFilePath))
        {
            foreach (Node ch in node.GetChildren())
                SetEditLockRecursive(ch, locked);
        }
    }

    private static void StripPickBodiesRecursive(Node node)
    {
        var toRemove = new List<Node>();
        foreach (Node ch in node.GetChildren())
        {
            string n = ch.Name.ToString();
            if (n.StartsWith("Pick3D", StringComparison.Ordinal))
                toRemove.Add(ch);
            else
                StripPickBodiesRecursive(ch);
        }
        foreach (Node rm in toRemove)
        {
            node.RemoveChild(rm);
            rm.QueueFree();
        }
    }

    private static void DisableShadowsRecursive(Node node)
    {
        if (node is GeometryInstance3D gi)
            gi.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        foreach (Node ch in node.GetChildren())
            DisableShadowsRecursive(ch);
    }

    /// <summary>
    /// Headless command <c>--list-editor-maps</c>: writes a clean JSON catalog of EVERY map present in the RPU
    /// <c>data/maps.txt</c> catalog (with map ID, normalized stem, display name, and authored-override flags) to
    /// <c>res://.local/editor_scenes/map_catalog.json</c> (or <c>--editor-out</c>) so the Godot Editor plugin can open
    /// any map in Fallout 2 without hardcoding map lists.
    /// </summary>
    private void ExportEditorMapCatalogJson()
    {
        if (_mapCatalog == null)
            throw new InvalidOperationException("MapCatalog is not loaded.");

        string defaultOut = "res://.local/editor_scenes/map_catalog.json";
        string outPath = string.IsNullOrWhiteSpace(_editorExportOutPath) ? defaultOut : _editorExportOutPath!;
        string absOutPath = outPath.StartsWith("res://", StringComparison.Ordinal)
            ? ProjectSettings.GlobalizePath(outPath)
            : Path.GetFullPath(outPath);
        string? outDir = Path.GetDirectoryName(absOutPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        string authoredRoot = AuthoredRootPath;
        var entries = new List<object>(_mapCatalog.Entries.Count);
        foreach (MapCatalogEntry e in _mapCatalog.Entries)
        {
            string stem;
            try { stem = MapAuthoringStore.NormalizeMapStem(e.ResourcePath); }
            catch (InvalidDataException) { continue; }
            bool hasAuthored = false;
            for (int el = 0; el < 3; el++)
            {
                if (File.Exists(MapAuthoringStore.OverridesFilePath(authoredRoot, stem, el))
                    || File.Exists(MapAuthoringStore.TerrainHeightDeltaPath(authoredRoot, stem, el))
                    || File.Exists(MapAuthoringStore.TerrainSplatPath(authoredRoot, stem, el))
                    || File.Exists(MapAuthoringStore.CaveWallsVoxelPath(authoredRoot, stem, el)))
                {
                    hasAuthored = true;
                    break;
                }
            }
            entries.Add(new
            {
                id = e.Id,
                stem,
                name = e.Name,
                known_3d = MapAuthoringStore.KnownCampaignMapStems.ContainsKey(e.Id),
                has_authored = hasAuthored
            });
        }

        string json = System.Text.Json.JsonSerializer.Serialize(entries, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(absOutPath, json);
        GD.Print($"MAP_EDITOR_CATALOG_OK: count={entries.Count}, path={outPath}.");
    }

    private static void AssignSceneOwnersRecursive(Node node, Node sceneRoot)
    {
        foreach (Node child in node.GetChildren())
        {
            child.Owner = sceneRoot;
            // Do NOT reassign owners inside an instanced external .glb PackedScene; Godot packs it cleanly by path!
            if (string.IsNullOrEmpty(child.SceneFilePath))
                AssignSceneOwnersRecursive(child, sceneRoot);
        }
    }
}
