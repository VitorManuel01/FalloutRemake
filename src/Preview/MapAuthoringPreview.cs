using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Layer-2 authored map overrides runtime engine for <see cref="TemplePreview"/>.
/// Loads optional per-map overrides from <c>maps_authored/&lt;map&gt;_e&lt;elev&gt;/</c> (JSON + FHD1 height delta + PNG splat),
/// applies visual/physical transforms, extra props, extra lights, terrain sculpt/paint, and manual hex blockers
/// without mutating original RPU binaries, pure .NET domain contracts, or checkpoints v1-v14.
/// When no override files exist for a map, this layer is a complete no-op.
/// </summary>
public partial class TemplePreview
{
    private sealed record AuthoredTrackedObject(
        string Key,
        string Kind, // "map_object" | "dressing"
        string DisplayName,
        string BaseAssetPath,
        string EffectiveAssetPath,
        Vector3 BasePivotPos,
        Vector3 BaseRotDeg,
        Vector3 BaseScale,
        Vector3 EffectivePivotPos,
        Vector3 EffectiveRotDeg,
        Vector3 EffectiveScale,
        bool Hidden,
        bool SolidBlocker,
        float BlockerShrink,
        bool WallCutout,
        bool CastShadow,
        Material? MaterialOverride,
        PreviewObject? SourceObject,
        string FilterKey);

    private bool _disableAuthoredOverrides;
    private string? _authoredRootOverride;
    private bool _mapAuthoringTest;
    private bool _editorExportMode;
    private bool _listEditorMapsMode;
    private string? _editorTargetMapStem;
    private int? _editorTargetElevation;
    private string? _editorExportOutPath;
    private string? _editorLaunchMapStem;

    private string? _activeMapStem;
    private MapAuthoringDocument? _activeAuthoringDoc;
    private TerrainHeightDeltaGrid? _activeTerrainHeightDelta;
    private Image? _activeTerrainSplatImage;
    private ImageTexture? _activeTerrainSplatTexture;
    private Image? _activeFoliageMaskImage;

    private Node3D? _authoredExtrasRoot;
    private Node3D? _authoredWallExtrasRoot;
    private readonly List<OrientedSolidFootprint> _authoredOrientedBounds = new();
    private readonly Dictionary<string, AuthoredTrackedObject> _editorTrackedObjects = new(StringComparer.Ordinal);
    private readonly HashSet<string> _appliedObjectOverrideKeys = new(StringComparer.Ordinal);
    private readonly List<MeshInstance3D> _authoredTerrainNodes = new();

    // Snapshot from the last RegisterKlamath3DFootprintBlockers call so extra props & manual hex_blocks merge cleanly.
    private int _lastFootprintMapId = -1;
    private int _lastFootprintElevation = -1;
    private List<(Aabb Bounds, float ShrinkMargin)> _lastFootprintSolidBounds = new();
    private List<OrientedSolidFootprint> _lastFootprintOrientedBounds = new();
    private HashSet<int> _lastFootprintExplicitHexes = new();

    private string AuthoredRootPath =>
        !string.IsNullOrWhiteSpace(_authoredRootOverride)
            ? Path.GetFullPath(_authoredRootOverride)
            : ProjectSettings.GlobalizePath("res://" + MapAuthoringStore.DefaultFolderName);

    private int? ResolveRequestedInitialMapId(MapCatalog catalog)
    {
        string? stem = _editorTargetMapStem ?? _editorLaunchMapStem;
        if (string.IsNullOrWhiteSpace(stem))
            return (_mapAuthoringTest || _caveVoxelTest) ? PrologueWorldMap.ToxicCaves : null;

        string normalized = MapAuthoringStore.NormalizeMapStem(stem);
        foreach (var (id, known) in MapAuthoringStore.KnownCampaignMapStems)
        {
            if (string.Equals(known, normalized, StringComparison.Ordinal))
                return id;
        }
        foreach (MapCatalogEntry entry in catalog.Entries)
        {
            if (string.Equals(MapAuthoringStore.NormalizeMapStem(entry.ResourcePath), normalized, StringComparison.Ordinal))
                return entry.Id;
        }
        throw new InvalidDataException($"Unknown map stem '{stem}' requested for editor/launch.");
    }

    private string ResolveCurrentMapStem()
    {
        if (_campaign != null && MapAuthoringStore.KnownCampaignMapStems.TryGetValue(_campaign.CurrentMap, out string? known))
            return known;
        if (_map != null && !string.IsNullOrWhiteSpace(_map.Source.Path))
        {
            try { return MapAuthoringStore.NormalizeMapStem(_map.Source.Path); }
            catch (InvalidDataException) { }
        }
        if (_map != null && !string.IsNullOrWhiteSpace(_map.Prefix.Header.Name))
        {
            try { return MapAuthoringStore.NormalizeMapStem(_map.Prefix.Header.Name); }
            catch (InvalidDataException) { }
        }
        return $"map_{_campaign?.CurrentMap ?? 0}";
    }

    private void ClearActiveMapAuthoring()
    {
        _activeMapStem = null;
        _activeAuthoringDoc = null;
        _activeTerrainHeightDelta = null;
        _activeTerrainSplatImage = null;
        _activeTerrainSplatTexture = null;
        _activeFoliageMaskImage = null;
        _authoredExtrasRoot = null;
        _authoredWallExtrasRoot = null;
        _authoredOrientedBounds.Clear();
        _editorTrackedObjects.Clear();
        _appliedObjectOverrideKeys.Clear();
        _authoredTerrainNodes.Clear();
        _editorMultiMeshSnapshots.Clear();
        ClearActiveCaveVoxels();
        _lastFootprintMapId = -1;
        _lastFootprintElevation = -1;
        _lastFootprintSolidBounds.Clear();
        _lastFootprintOrientedBounds.Clear();
        _lastFootprintExplicitHexes.Clear();
    }

    private void LoadActiveMapAuthoring()
    {
        ClearActiveMapAuthoring();
        if (_map == null) return;
        _activeMapStem = ResolveCurrentMapStem();
        if (_disableAuthoredOverrides)
        {
            if (_campaign != null) _campaign.SetAuthoredCritterOverrides(_campaign.CurrentMap, null);
            return;
        }

        string root = AuthoredRootPath;
        try
        {
            _activeAuthoringDoc = MapAuthoringStore.TryLoadDocument(root, _activeMapStem, _elevation);
            if (_campaign != null)
                _campaign.SetAuthoredCritterOverrides(_campaign.CurrentMap, _activeAuthoringDoc?.CritterOverrides);
            _activeTerrainHeightDelta = MapAuthoringStore.TryLoadTerrainHeightDelta(root, _activeMapStem, _elevation);
            LoadActiveCaveVoxels(root, _activeMapStem, _elevation);

            string splatPath = MapAuthoringStore.TerrainSplatPath(root, _activeMapStem, _elevation);
            if (File.Exists(splatPath))
            {
                var img = new Image();
                if (img.Load(splatPath) == Error.Ok && img.GetWidth() >= 2 && img.GetHeight() >= 2)
                {
                    if (img.GetFormat() != Image.Format.Rgba8) img.Convert(Image.Format.Rgba8);
                    _activeTerrainSplatImage = img;
                    _activeTerrainSplatTexture = _worldResources.Own(ImageTexture.CreateFromImage(img));
                }
            }

            string maskPath = MapAuthoringStore.FoliageMaskPath(root, _activeMapStem, _elevation);
            if (File.Exists(maskPath))
            {
                var maskImg = new Image();
                if (maskImg.Load(maskPath) == Error.Ok && maskImg.GetWidth() >= 2 && maskImg.GetHeight() >= 2)
                    _activeFoliageMaskImage = maskImg;
            }

            if (_activeAuthoringDoc != null || _activeTerrainHeightDelta != null || _activeTerrainSplatTexture != null)
            {
                GD.Print($"MAP_AUTHORING_LOADED: map={_activeMapStem}, elev={_elevation}, " +
                    $"objOverrides={_activeAuthoringDoc?.Objects.Count ?? 0}, " +
                    $"extraProps={_activeAuthoringDoc?.ExtraProps.Length ?? 0}, " +
                    $"extraLights={_activeAuthoringDoc?.ExtraLights.Length ?? 0}, " +
                    $"critters={_activeAuthoringDoc?.CritterOverrides.Count ?? 0}, " +
                    $"heightDelta={(_activeTerrainHeightDelta?.HasNonZeroDelta == true ? "yes" : "no")}, " +
                    $"splat={(_activeTerrainSplatTexture != null ? "yes" : "no")}.");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GD.PushWarning($"MAP_AUTHORING_LOAD_ERROR ({_activeMapStem}_e{_elevation}): {ex.Message}");
        }
    }

    private static Vector3 AssetBottomCenterAnchor(ArroyoAsset asset) =>
        asset.Bounds.Position + new Vector3(asset.Bounds.Size.X * 0.5f, 0f, asset.Bounds.Size.Z * 0.5f);

    private static void PivotFromTransform(ArroyoAsset asset, Transform3D tf, out Vector3 pivotPos, out Vector3 rotDeg, out Vector3 scale)
    {
        Vector3 anchor = AssetBottomCenterAnchor(asset);
        pivotPos = tf.Origin + tf.Basis * anchor;
        scale = tf.Basis.Scale;
        Vector3 euler = tf.Basis.Orthonormalized().GetEuler();
        rotDeg = new Vector3(Mathf.RadToDeg(euler.X), Mathf.RadToDeg(euler.Y), Mathf.RadToDeg(euler.Z));
    }

    private static Transform3D TransformFromPivot(ArroyoAsset asset, Vector3 pivotPos, Vector3 rotDeg, Vector3 scale)
    {
        Vector3 anchor = AssetBottomCenterAnchor(asset);
        Basis rot = Basis.FromEuler(new Vector3(Mathf.DegToRad(rotDeg.X), Mathf.DegToRad(rotDeg.Y), Mathf.DegToRad(rotDeg.Z)));
        Basis basis = rot * Basis.FromScale(scale);
        return new Transform3D(basis, pivotPos - basis * anchor);
    }

    private static Vector3 ToVector3(Vec3Data v) => new(v.X, v.Y, v.Z);

    /// <summary>
    /// Resolves Layer-2 authored overrides for a placed 3D asset (either a Fallout 2 <c>.map</c> object keyed by
    /// <see cref="MapObject.Key"/> or a procedural dressing prop keyed by <c>dress:...</c>).
    /// Returns <c>true</c> if the caller should emit the prop into its runtime MultiMesh/node batch;
    /// returns <c>false</c> when hidden by an override or deferred to individual selectable nodes in editor export mode.
    /// </summary>
    private bool ResolveAuthoredPropPlacement(
        string key,
        string kind,
        string displayName,
        ref string assetPath,
        ref ArroyoAsset asset,
        ref Transform3D tf,
        ref bool solidBlocker,
        ref float blockerShrink,
        ref bool castShadow,
        ref bool wallCutout,
        out bool hidden,
        Material? materialOverride = null,
        PreviewObject? sourceObject = null,
        string filterKey = "scenery")
    {
        string baseAssetPath = assetPath;
        PivotFromTransform(asset, tf, out Vector3 basePos, out Vector3 baseRotDeg, out Vector3 baseScale);

        Vector3 effPos = basePos;
        Vector3 effRotDeg = baseRotDeg;
        Vector3 effScale = baseScale;
        hidden = false;

        if (_activeAuthoringDoc != null && _activeAuthoringDoc.Objects.TryGetValue(key, out ObjectOverride? ov))
        {
            _appliedObjectOverrideKeys.Add(key);
            hidden = ov.Hidden;

            if (!string.IsNullOrWhiteSpace(ov.AssetPath) && !string.Equals(ov.AssetPath, assetPath, StringComparison.OrdinalIgnoreCase))
            {
                if (LoadArroyoAsset(ov.AssetPath) is { } swapped)
                {
                    if (ov.Scale == null)
                    {
                        float oldW = MathF.Max(0.05f, MathF.Max(asset.Bounds.Size.X * baseScale.X, asset.Bounds.Size.Z * baseScale.Z));
                        float newNativeW = MathF.Max(0.05f, MathF.Max(swapped.Bounds.Size.X, swapped.Bounds.Size.Z));
                        float ratio = oldW / newNativeW;
                        effScale = new Vector3(ratio, ratio, ratio);
                    }
                    assetPath = ov.AssetPath;
                    asset = swapped;
                }
            }

            if (ov.Position is { } p) effPos = ToVector3(p);
            if (ov.RotationDeg is { } r) effRotDeg = ToVector3(r);
            if (ov.Scale is { } s) effScale = ToVector3(s);
            if (ov.SolidBlocker is bool sb) solidBlocker = sb;
            if (ov.BlockerShrink is float bs) blockerShrink = bs;
            if (ov.CastShadow is bool cs) castShadow = cs;
            if (ov.WallCutout is bool wc) wallCutout = wc;

            tf = TransformFromPivot(asset, effPos, effRotDeg, effScale);
        }

        if (_editorExportMode)
        {
            _editorTrackedObjects[key] = new AuthoredTrackedObject(
                key, kind, displayName,
                baseAssetPath, assetPath,
                basePos, baseRotDeg, baseScale,
                effPos, effRotDeg, effScale,
                hidden, solidBlocker, blockerShrink, wallCutout, castShadow,
                materialOverride, sourceObject, filterKey);
            // In editor export mode, suppress MultiMesh batch emission so each object becomes an individually selectable Node3D.
            return false;
        }

        return !hidden;
    }

    private float SampleAuthoredTerrainHeightDelta(GroundPoint localPos) =>
        _activeTerrainHeightDelta?.SampleDelta(localPos.X, localPos.Z) ?? 0f;

    /// <summary>
    /// Applies optional Layer-2 <c>terrain_height_delta.fhd</c> displacements to a procedural terrain mesh's vertex array
    /// and recomputes smooth area-weighted vertex normals for any displaced vertices.
    /// </summary>
    private bool ApplyAuthoredTerrainDeltaToMesh(Vector3[] verts, Vector3[] norms, int[] indices)
    {
        if (_activeTerrainHeightDelta == null || !_activeTerrainHeightDelta.HasNonZeroDelta)
            return false;

        bool anyMoved = false;
        for (int i = 0; i < verts.Length; i++)
        {
            float dy = _activeTerrainHeightDelta.SampleDelta(verts[i].X, verts[i].Z);
            if (MathF.Abs(dy) > 1e-5f)
            {
                verts[i].Y += dy;
                anyMoved = true;
            }
        }
        if (!anyMoved) return false;

        // Recompute smooth normals across the displaced mesh so sculpted slopes shade naturally.
        var accum = new Vector3[verts.Length];
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
            Vector3 e1 = verts[i1] - verts[i0];
            Vector3 e2 = verts[i2] - verts[i0];
            // Godot clockwise front-face convention -> e2 x e1 points +Y for upward floor faces.
            Vector3 fn = e2.Cross(e1);
            if (fn.Y < 0f) fn = -fn;
            accum[i0] += fn;
            accum[i1] += fn;
            accum[i2] += fn;
        }
        for (int i = 0; i < norms.Length; i++)
        {
            if (accum[i].LengthSquared() > 1e-8f)
                norms[i] = accum[i].Normalized();
        }
        return true;
    }

    private static Aabb ComputeVertexAabb(Vector3[] verts)
    {
        if (verts.Length == 0) return new Aabb(Vector3.Zero, Vector3.One);
        Vector3 min = verts[0];
        Vector3 max = verts[0];
        for (int i = 1; i < verts.Length; i++)
        {
            min = min.Min(verts[i]);
            max = max.Max(verts[i]);
        }
        return new Aabb(min, max - min);
    }

    private void RegisterAuthoredTerrainMesh(MeshInstance3D meshNode, ShaderMaterial? mat, Aabb bounds, string[] layerNames)
    {
        _authoredTerrainNodes.Add(meshNode);
        Vector4 boundsVec = new(bounds.Position.X, bounds.Position.Z, bounds.End.X, bounds.End.Z);
        meshNode.SetMeta("fo_kind", "terrain");
        meshNode.SetMeta("fo_terrain_bounds", boundsVec);
        var arr = new Godot.Collections.Array();
        foreach (string name in layerNames) arr.Add(name);
        meshNode.SetMeta("fo_terrain_layers", arr);

        if (mat != null)
        {
            mat.SetShaderParameter("authored_splat_bounds", boundsVec);
            if (_activeTerrainSplatTexture != null)
            {
                mat.SetShaderParameter("use_authored_splat", 1.0f);
                mat.SetShaderParameter("authored_splat_map", _activeTerrainSplatTexture);
            }
            else
            {
                mat.SetShaderParameter("use_authored_splat", 0.0f);
            }
        }
    }

    private Node3D SpawnBottomCenteredAssetNode(
        Node3D parent,
        string nodeName,
        ArroyoAsset asset,
        Vector3 pivotPos,
        Vector3 rotDeg,
        Vector3 scale,
        bool castShadow,
        bool wallCutout,
        Material? materialOverride = null)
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

        Transform3D shift = new(Basis.Identity, -anchor);
        int partIdx = 0;
        foreach (ArroyoPart part in asset.Parts)
        {
            Material? mat = materialOverride ?? part.Material;
            if (wallCutout && mat != null)
                mat = GetOrCreateWallCutoutMaterial(mat);
            var mi = new MeshInstance3D
            {
                Name = $"Part_{partIdx++}",
                Mesh = part.Mesh,
                MaterialOverride = mat,
                Transform = shift * part.Transform,
                CastShadow = castShadow
                    ? GeometryInstance3D.ShadowCastingSetting.On
                    : GeometryInstance3D.ShadowCastingSetting.Off
            };
            root.AddChild(mi);
        }
        return root;
    }

    /// <summary>
    /// Instantiates Layer-2 <c>extra_props</c>, <c>extra_lights</c>, fallback object overrides for any map without
    /// dedicated builder hooks, and merges solid footprints + manual <c>hex_blocks</c> into <see cref="HexNavigation"/>.
    /// </summary>
    private void BuildAuthoredMapExtras()
    {
        _authoredOrientedBounds.Clear();
        if ((_activeAuthoringDoc == null && _activeCaveVoxelWalls == null) || _layout == null) return;

        _authoredExtrasRoot = new Node3D { Name = "AuthoredMapExtras" };
        _world.AddChild(_authoredExtrasRoot);
        _authoredWallExtrasRoot = new Node3D { Name = "AuthoredWallExtras" };
        _world.AddChild(_authoredWallExtrasRoot);

        // 0. Universal 3D Voxel/SDF cave walls fallback: if cave_walls.fvox exists for ANY map/elevation
        //    and a map-specific builder did not already mount it, mount it cleanly in the independent wall layer!
        if (_activeCaveVoxelWalls != null && (_activeCaveVoxelNode == null || !IsInstanceValid(_activeCaveVoxelNode)))
        {
            TryBuildAuthoredCaveVoxelWalls(_authoredWallExtrasRoot, CreateToxicE0CavernTriplanarMaterial());
        }

        if (_activeAuthoringDoc != null)
        {
            var pickShapeCache = new Dictionary<Mesh, Shape3D>();

            // 1. Extra authored 3D props (routed into wall layer vs scenery layer so wall On/Off works on modular props too!)
            foreach (ExtraPropPlacement prop in _activeAuthoringDoc.ExtraProps)
            {
                ArroyoAsset? asset = LoadArroyoAsset(prop.AssetPath);
                if (asset == null)
                {
                    GD.PushWarning($"MAP_AUTHORING_MISSING_ASSET: extra_prop '{prop.Id}' -> '{prop.AssetPath}'.");
                    continue;
                }
                Vector3 pos = ToVector3(prop.Position);
                Vector3 rot = ToVector3(prop.RotationDeg);
                Vector3 scl = ToVector3(prop.Scale);
                bool isWallLayer = string.Equals(prop.Layer, "wall", StringComparison.OrdinalIgnoreCase);
                Node3D targetRoot = isWallLayer ? _authoredWallExtrasRoot : _authoredExtrasRoot;
                Node3D node = SpawnBottomCenteredAssetNode(
                    targetRoot, $"ExtraProp_{prop.Id}", asset, pos, rot, scl,
                    castShadow: prop.CastShadow, wallCutout: prop.WallCutout);
                node.SetMeta("fo_kind", "extra_prop");
                node.SetMeta("fo_extra_id", prop.Id);
                node.SetMeta("fo_label", prop.Label);
                node.SetMeta("fo_asset_path", prop.AssetPath);
                node.SetMeta("fo_solid_blocker", prop.SolidBlocker);
                node.SetMeta("fo_blocker_shrink", prop.BlockerShrink);
                node.SetMeta("fo_wall_cutout", prop.WallCutout);
                node.SetMeta("fo_cast_shadow", prop.CastShadow);
                node.SetMeta("fo_layer", isWallLayer ? "wall" : "scenery");

                if (prop.SolidBlocker)
                {
                    Transform3D tf = TransformFromPivot(asset, pos, rot, scl);
                    _authoredOrientedBounds.Add(new OrientedSolidFootprint(asset.Bounds, tf, prop.BlockerShrink));
                }
            }

            // 2. Extra authored lights
            foreach (ExtraLightPlacement lightSpec in _activeAuthoringDoc.ExtraLights)
            {
                var light = new OmniLight3D
                {
                    Name = $"ExtraLight_{lightSpec.Id}",
                    Position = ToVector3(lightSpec.Position),
                    LightColor = new Color(lightSpec.ColorHex),
                    LightEnergy = lightSpec.Energy,
                    OmniRange = lightSpec.Range,
                    OmniAttenuation = 1.35f,
                    ShadowEnabled = lightSpec.CastShadow,
                    DistanceFadeEnabled = false
                };
                light.SetMeta("fo_kind", "extra_light");
                light.SetMeta("fo_extra_id", lightSpec.Id);
                _authoredExtrasRoot.AddChild(light);
                _klamathLights.Add(light);
            }

            // 3. Universal fallback for object overrides not already consumed by a specialized map builder
            foreach (var (key, ov) in _activeAuthoringDoc.Objects)
            {
                if (_appliedObjectOverrideKeys.Contains(key)) continue;
                if (!_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body)) continue;

                if (ov.Hidden)
                {
                    SuppressAllKlamathBodyVisuals(body);
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(ov.AssetPath) && LoadArroyoAsset(ov.AssetPath) is { } asset)
                {
                    SuppressAllKlamathBodyVisuals(body);
                    Vector3 pos = ov.Position is { } p ? ToVector3(p) : new Vector3(body.Position.X, 0f, body.Position.Z);
                    Vector3 rot = ov.RotationDeg is { } r ? ToVector3(r) : body.RotationDegrees;
                    Vector3 scl = ov.Scale is { } s ? ToVector3(s) : Vector3.One;
                    SpawnBottomCenteredAssetNode(
                        _authoredExtrasRoot, $"OverrideObj_{key.Replace(':', '_')}", asset, pos, rot, scl,
                        castShadow: ov.CastShadow ?? true, wallCutout: ov.WallCutout ?? false);
                    Transform3D tf = TransformFromPivot(asset, pos, rot, scl);
                    PreviewObject? po = _layout.Objects.FirstOrDefault(o => o.Source.Key == key);
                    if (po != null)
                        RegisterKlamath3DPickForAsset(_authoredExtrasRoot, po, "scenery", asset, tf, pickShapeCache);
                    if (ov.SolidBlocker == true)
                        _authoredOrientedBounds.Add(new OrientedSolidFootprint(asset.Bounds, tf, ov.BlockerShrink ?? 0.16f));
                }
                else
                {
                    if (ov.Position is { } p) body.Position = ToVector3(p);
                    if (ov.RotationDeg is { } r) body.RotationDegrees = ToVector3(r);
                    if (ov.Scale is { } s) body.Scale = ToVector3(s);
                }
            }
        }

        // 4. Re-synchronize HexNavigation with extra_props solid bounds + voxel cave blockers + manual hex_blocks on ANY map
        HexBlockOverrides? hexOverrides = _activeAuthoringDoc?.HexBlocks;
        bool hasHexOverrides = hexOverrides != null && (hexOverrides.Block.Length > 0 || hexOverrides.Unblock.Length > 0);
        bool hasVoxelHexBlocks = _activeCaveVoxelBlockedHexes != null && _activeCaveVoxelBlockedHexes.Count > 0;
        if (_campaign != null && (_authoredOrientedBounds.Count > 0 || hasHexOverrides || hasVoxelHexBlocks))
        {
            bool sameSnapshot = _lastFootprintMapId == _campaign.CurrentMap && _lastFootprintElevation == _elevation;
            var combinedBounds = new List<(Aabb Bounds, float ShrinkMargin)>(sameSnapshot
                ? _lastFootprintSolidBounds
                : Enumerable.Empty<(Aabb, float)>());
            var combinedOriented = new List<OrientedSolidFootprint>(sameSnapshot
                ? _lastFootprintOrientedBounds
                : Enumerable.Empty<OrientedSolidFootprint>());
            combinedOriented.AddRange(_authoredOrientedBounds);
            HashSet<int>? combinedExplicit = null;
            if (sameSnapshot && _lastFootprintExplicitHexes.Count > 0)
                combinedExplicit = new HashSet<int>(_lastFootprintExplicitHexes);
            if (hasVoxelHexBlocks)
            {
                combinedExplicit ??= new HashSet<int>();
                foreach (int vh in _activeCaveVoxelBlockedHexes!)
                    combinedExplicit.Add(vh);
            }
            RegisterKlamath3DFootprintBlockers(_campaign.CurrentMap, combinedBounds, combinedExplicit, hexOverrides, combinedOriented);
        }
    }

    private void RecordLastFootprintInputs(
        int mapId,
        List<(Aabb Bounds, float ShrinkMargin)> solidBounds,
        IEnumerable<int>? explicitBlockedHexes,
        List<OrientedSolidFootprint>? orientedBounds = null)
    {
        _lastFootprintMapId = mapId;
        _lastFootprintElevation = _elevation;
        _lastFootprintSolidBounds = new List<(Aabb Bounds, float ShrinkMargin)>(solidBounds);
        _lastFootprintOrientedBounds = orientedBounds != null ? new List<OrientedSolidFootprint>(orientedBounds) : new List<OrientedSolidFootprint>();
        _lastFootprintExplicitHexes = explicitBlockedHexes != null ? new HashSet<int>(explicitBlockedHexes) : new HashSet<int>();
    }

    /// <summary>
    /// End-to-end headless verification (<c>--map-authoring-test</c>) proving Layer-2 overrides work cleanly on real RPU
    /// Toxic Caves E0: moves/rotates a real .map barrel, hides a dressing prop, adds an extra prop + extra light,
    /// applies a terrain height delta bump + manual hex block, verifies picking/navigation/ground height, then cleans up.
    /// </summary>
    private async Task CheckMapAuthoringOverrides()
    {
        async Task Frames(int count)
        {
            for (int i = 0; i < count; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        static void Assert(bool cond, string msg)
        {
            if (!cond) throw new InvalidOperationException("MapAuthoring check failed: " + msg);
        }

        Assert(_campaign != null && _campaign.CurrentMap == PrologueWorldMap.ToxicCaves && _elevation == 0,
            $"Expected Toxic Caves E0, got map {_campaign?.CurrentMap} elev {_elevation}.");
        Assert(_layout != null && _klamathToxicRoot != null, "Toxic Caves E0 base scene did not build.");

        // 1. Capture baseline state of a real .map barrel on Toxic Caves E0
        PreviewObject barrel = _layout!.Objects.First(o => o.Kind == PreviewKind.Scenery && _klamathInspectorPose.ContainsKey(o.Source.Key));
        Vector3 baselineCenter = _klamathInspectorPose[barrel.Source.Key].WorldBounds.GetCenter();

        // 2. Write temporary authored overrides in an isolated scratch directory under .local/
        string tempAuthored = ProjectSettings.GlobalizePath("res://.local/map_authoring_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            Vector3 shiftedPos = new(baselineCenter.X + 0.85f, 0f, baselineCenter.Z - 0.55f);
            // Pick an open walkable hex near the entrance for manual block test
            int manualBlockHex = Enumerable.Range(18520, 60)
                .First(h => _navigation != null && _navigation.Walkable(h)
                    && h != _map!.Prefix.Header.EnteringTile
                    && !_navigation.IsExit(h));

            // Pick a living critter on Toxic Caves E0 to test hex-snapped spawn & facing override
            PreviewObject? testCritter = _layout!.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Critter && !o.Hidden);
            Assert(testCritter != null, "Expected at least one living critter on Toxic Caves E0.");
            int origCritterHex = testCritter!.Source.Header.Tile;
            int newCritterHex = FalloutGrid.Neighbor(origCritterHex, 2) is int nHex && _navigation != null && _navigation.Walkable(nHex)
                ? nHex
                : manualBlockHex + 2;
            int newCritterFacing = (testCritter.Source.Header.Rotation + 2) % 6;

            var doc = new MapAuthoringDocument(
                SchemaVersion: 1,
                MapName: "klatoxcv",
                MapId: PrologueWorldMap.ToxicCaves,
                Elevation: 0,
                Objects: new Dictionary<string, ObjectOverride>
                {
                    [barrel.Source.Key] = new ObjectOverride(
                        AuthoredBy: "human",
                        Hidden: false,
                        Position: new Vec3Data(shiftedPos.X, 0f, shiftedPos.Z),
                        RotationDeg: new Vec3Data(0f, 135f, 0f),
                        Scale: null,
                        SolidBlocker: true),
                    ["dress:e0:pallet_0"] = new ObjectOverride(AuthoredBy: "human", Hidden: true)
                },
                ExtraProps: new[]
                {
                    new ExtraPropPlacement(
                        Id: "test_crate_01",
                        AuthoredBy: "human",
                        Label: "Test Authored Crate",
                        AssetPath: KlamathToxicCavesCatalog.WoodCrate02Asset,
                        Position: new Vec3Data(shiftedPos.X + 1.1f, 0f, shiftedPos.Z),
                        RotationDeg: new Vec3Data(0f, 30f, 0f),
                        Scale: new Vec3Data(0.014f, 0.014f, 0.014f),
                        SolidBlocker: true,
                        BlockerShrink: 0.08f,
                        Layer: "scenery"),
                    new ExtraPropPlacement(
                        Id: "test_wall_prop_01",
                        AuthoredBy: "human",
                        Label: "Test Wall Layer Prop",
                        AssetPath: KlamathToxicCavesCatalog.TimberPostAsset,
                        Position: new Vec3Data(shiftedPos.X - 1.1f, 0f, shiftedPos.Z),
                        RotationDeg: new Vec3Data(0f, 0f, 0f),
                        Scale: new Vec3Data(0.014f, 0.014f, 0.014f),
                        SolidBlocker: false,
                        Layer: "wall")
                },
                ExtraLights: new[]
                {
                    new ExtraLightPlacement(
                        Id: "test_light_01",
                        AuthoredBy: "human",
                        Position: new Vec3Data(shiftedPos.X, 2.2f, shiftedPos.Z),
                        ColorHex: "#ffcc88",
                        Energy: 1.5f,
                        Range: 7.0f)
                },
                CritterOverrides: new Dictionary<string, CritterOverride>
                {
                    [testCritter.Source.Key] = new CritterOverride("human", SpawnHex: newCritterHex, Facing: newCritterFacing, Hidden: false)
                },
                HexBlocks: new HexBlockOverrides(new[] { manualBlockHex }, Array.Empty<int>()));

            MapAuthoringStore.SaveDocument(tempAuthored, doc);

            // Also save a small FHD1 height delta bump (+0.45m at (0,0))
            float[] deltas = { 0f, 0f, 0f, 0f, 0.45f, 0f, 0f, 0f, 0f };
            var heightGrid = new TerrainHeightDeltaGrid(3, 3, -4f, -4f, 4f, 4f, deltas);
            heightGrid.Save(MapAuthoringStore.TerrainHeightDeltaPath(tempAuthored, "klatoxcv", 0));

            // 3. Rebuild Toxic Caves E0 with the authored overrides active
            _authoredRootOverride = tempAuthored;
            BuildWorld();
            await Frames(2);

            // Verify barrel moved in inspector pose / 3D pick bounds
            Assert(_klamathInspectorPose.TryGetValue(barrel.Source.Key, out KlamathInspectorProp? movedPose),
                "Overridden barrel missing from _klamathInspectorPose.");
            Vector3 newCenter = movedPose!.WorldBounds.GetCenter();
            Assert(MathF.Abs(newCenter.X - shiftedPos.X) < 0.35f && MathF.Abs(newCenter.Z - shiftedPos.Z) < 0.35f,
                $"Barrel did not move to overridden position (expected ~{shiftedPos}, got {newCenter}).");

            // Verify extra prop (scenery + wall layer) & extra light instantiated
            Assert(_authoredExtrasRoot != null && _authoredExtrasRoot.GetNodeOrNull("ExtraProp_test_crate_01") != null,
                "ExtraProp_test_crate_01 was not instantiated.");
            Assert(_authoredWallExtrasRoot != null && _authoredWallExtrasRoot.GetNodeOrNull("ExtraProp_test_wall_prop_01") != null,
                "ExtraProp_test_wall_prop_01 was not routed to wall layer.");
            Assert(_authoredExtrasRoot!.GetNodeOrNull("ExtraLight_test_light_01") is OmniLight3D,
                "ExtraLight_test_light_01 was not instantiated.");

            // Verify critter spawn hex & facing override took effect in BOTH WorldSession and 3D layout
            PreviewObject movedCritter = _layout!.Objects.Single(o => o.Source.Key == testCritter.Source.Key);
            Assert(movedCritter.Source.Header.Tile == newCritterHex && movedCritter.Source.Header.Rotation == newCritterFacing,
                $"Critter override did not project into WorldSession/layout (expected hex {newCritterHex} dir {newCritterFacing}, got hex {movedCritter.Source.Header.Tile} dir {movedCritter.Source.Header.Rotation}).");

            // Verify manual hex block took effect in HexNavigation
            Assert(_navigation != null && !_navigation.Walkable(manualBlockHex),
                $"Manual hex block {manualBlockHex} was not applied to HexNavigation.");

            // Verify terrain height delta flows into SampleWalkableGroundY
            float groundY = SampleWalkableGroundY(new GroundPoint(0.0, 0.0));
            Assert(MathF.Abs(groundY - 0.45f) < 0.02f,
                $"SampleWalkableGroundY did not reflect FHD1 height delta (expected ~0.45, got {groundY}).");

            // 4. Verify --no-authored-overrides cleanly bypasses overrides and restores baseline
            _disableAuthoredOverrides = true;
            BuildWorld();
            await Frames(1);
            Assert(_authoredExtrasRoot == null, "Authored extras should be absent when overrides are disabled.");
            Assert(MathF.Abs(SampleWalkableGroundY(new GroundPoint(0.0, 0.0))) < 0.001f,
                "Terrain delta should be 0 when overrides are disabled.");
            Assert(_navigation != null && _navigation.Walkable(manualBlockHex),
                "Baseline walkability was not cleanly restored when overrides disabled.");
            PreviewObject restoredCritter = _layout!.Objects.Single(o => o.Source.Key == testCritter.Source.Key);
            Assert(restoredCritter.Source.Header.Tile == origCritterHex,
                "Baseline critter spawn hex was not cleanly restored when overrides disabled.");

            GD.Print($"MAP_AUTHORING_TEST_OK: map=klatoxcv, movedObj={barrel.Source.Key}, movedCritter={testCritter.Source.Key}->{newCritterHex}, manualHex={manualBlockHex}, deltaY={groundY:F2}.");
        }
        finally
        {
            _authoredRootOverride = null;
            _disableAuthoredOverrides = false;
            if (Directory.Exists(tempAuthored))
                Directory.Delete(tempAuthored, recursive: true);
        }
    }
}
