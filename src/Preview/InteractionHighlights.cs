using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const string ExitGridBandShaderCode = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

// Unified merged exit-zone mask (R = seamless soft fill, G = merged outer perimeter contour only).
// Conforms smoothly over sculpted 3D terrain hills with organic dust-feathered edges (ZERO flat square sheets!).
uniform sampler2D zone_mask : filter_linear, repeat_disable;
uniform vec3 band_color : source_color = vec3(0.37, 0.34, 0.30);
uniform vec3 outline_color : source_color = vec3(0.24, 0.86, 0.98);
uniform float band_alpha = 0.16;
uniform float highlight_boost = 0.0;

varying vec3 v_world_pos;

float exHash(vec2 p) {
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 34.23);
    return fract(p.x * p.y);
}

float exNoise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(
        mix(exHash(i), exHash(i + vec2(1.0, 0.0)), f.x),
        mix(exHash(i + vec2(0.0, 1.0)), exHash(i + vec2(1.0, 1.0)), f.x),
        f.y);
}

void vertex() {
    v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    vec2 m = texture(zone_mask, UV).rg;
    // Organic windblown edge dissolution when passive (zero geometric curtains/hex staircases); crisp complete perimeter when [Alt] is held!
    float org_n = (exNoise(v_world_pos.xz * 0.48) * 0.62 + exNoise(v_world_pos.xz * 1.35 + 4.2) * 0.38) - 0.5;
    float fill_raw = m.r + org_n * mix(0.54, 0.06, highlight_boost);
    float fill = smoothstep(0.28, 0.88, fill_raw);
    float border = smoothstep(0.18, 0.65, m.g) * highlight_boost;
    if (fill < 0.01 && border < 0.01) discard;

    // Subtle classic Fallout 2 micro-grain so the ground cracks & dust stay crisp underneath
    vec2 cell = floor(FRAGCOORD.xy * 0.5);
    float stipple = mix(0.93, 1.05, mod(cell.x + cell.y, 2.0));

    float fill_a = fill * (band_alpha + highlight_boost * 0.22);
    float border_a = border * 0.88;
    float out_a = clamp(max(fill_a, border_a), 0.0, 0.92);

    vec3 fill_col = mix(band_color, mix(band_color, outline_color, 0.34), highlight_boost) * stipple;
    vec3 col = mix(fill_col, outline_color, clamp(border / max(out_a, 0.001), 0.0, 1.0));
    ALBEDO = col;
    ALPHA = out_a;
}
";

    private CombatTargetPresentation? _interactionDull, _interactionGold, _interactionRed, _interactionObjectives;
    private Node3D? _exitGridZonesNode;
    private Node3D? _exitHighlightMarkers;
    private readonly Dictionary<int, MeshInstance3D> _exitHighlightPadsByOffset = new();
    private QuadMesh? _exitHighlightProxyMesh;
    private StandardMaterial3D? _exitHighlightProxyMat;
    private Shader? _exitGridBandShader;
    private ExitZoneMap? _exitZoneMap;
    private GroundPoint _exitZoneMapOrigin;
    private int _exitZoneMapExitCount = -1;
    private int _exitZoneMapMap = -1;
    private int _exitZoneMapElevation = -1;
    private ulong _exitZoneMapWalkableHash;
    private bool _exitZoneMapFilterExit;
    private bool _exitZoneMapFilterHidden;
    private readonly HashSet<int> _validExitOffsets = new();
    private PreviewLayout? _hlCandidateLayout;
    private int[] _hlInteractableIndices = Array.Empty<int>();
    private int[] _hlCritterIndices = Array.Empty<int>();
    private int[] _hlExitIndices = Array.Empty<int>();
    private int _exitHighlightElevation = -1;
    private bool _interactablesHighlighted;
    private bool _forceAltHighlights;
    private string _interactionHighlightKey = "";

    private void EnsureInteractionCandidateIndices()
    {
        if (_layout == null)
        {
            _hlCandidateLayout = null;
            _hlInteractableIndices = Array.Empty<int>();
            _hlCritterIndices = Array.Empty<int>();
            _hlExitIndices = Array.Empty<int>();
            return;
        }
        if (ReferenceEquals(_hlCandidateLayout, _layout)) return;
        _hlCandidateLayout = _layout;
        PreviewObject[] objects = _layout.Objects;
        var interactables = new List<int>(64);
        var critters = new List<int>(32);
        var exits = new List<int>(64);
        for (int i = 0; i < objects.Length; i++)
        {
            PreviewObject obj = objects[i];
            switch (obj.Kind)
            {
                case PreviewKind.Door:
                    interactables.Add(i);
                    break;
                case PreviewKind.Critter:
                    interactables.Add(i);
                    critters.Add(i);
                    break;
                case PreviewKind.Exit:
                    exits.Add(i);
                    break;
                default:
                    if (IsContainer(obj) || IsScriptedUse(obj) || IsFloorPickup(obj) || (obj.Kind == PreviewKind.Scenery && _campaign?.Current.Travel.IsLadder(_elevation, obj.Source.Key) == true))
                        interactables.Add(i);
                    break;
            }
        }
        _hlInteractableIndices = interactables.ToArray();
        _hlCritterIndices = critters.ToArray();
        _hlExitIndices = exits.ToArray();
    }

    private void SetExitBandHighlightBoost(float boost)
    {
        if (_exitGridZonesNode == null || !IsInstanceValid(_exitGridZonesNode)) return;
        foreach (Node child in _exitGridZonesNode.GetChildren())
        {
            if (child is MeshInstance3D mi && mi.MaterialOverride is ShaderMaterial sm)
                sm.SetShaderParameter("highlight_boost", boost);
        }
    }

    private void ClearInteractionHighlights()
    {
        _interactionDull?.Clear(); _interactionGold?.Clear(); _interactionRed?.Clear(); _interactionObjectives?.Clear();
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)) _exitHighlightMarkers.Visible = false;
        SetExitBandHighlightBoost(0.0f);
        _interactablesHighlighted = false;
        _interactionHighlightKey = "";
    }

    private Func<PreviewObject, bool> CreateExitValidityFilter(HexNavigation? nav)
    {
        var destCache = new Dictionary<(int Map, int Elev, int Tile, int Rot), bool>();
        return obj =>
        {
            if (obj.Kind != PreviewKind.Exit || !VisibleObject(obj)) return false;
            int tile = obj.Source.Header.Tile;
            if (!HexNavigation.Valid(tile)) return false;
            if (nav != null && !nav.Walkable(tile)) return false;
            if (_campaign == null) return true;

            int destMap = obj.Source.State.TryGetValue("destinationMap", out int dm) ? dm : 0;
            if (TempleTravel.IsWorldMapDestination(destMap))
                return ((obj.Source.Header.Fid >> 24) & 15) == 5;

            int destElev = obj.Source.State.TryGetValue("destinationElevation", out int de) ? de : -1;
            int destTile = obj.Source.State.TryGetValue("destinationTile", out int dt) ? dt : -1;
            int destRot = obj.Source.State.TryGetValue("destinationRotation", out int dr) ? dr : -1;
            var key = (destMap, destElev, destTile, destRot);
            if (destCache.TryGetValue(key, out bool cached)) return cached;

            ExitStatus status = _campaign.PreviewExitAt(_elevation, tile).Status;
            bool valid = status is ExitStatus.Ready or ExitStatus.ExternalMap or ExitStatus.WorldMap;
            destCache[key] = valid;
            return valid;
        };
    }

    private ulong ComputeExitWalkableHash(HexNavigation nav)
    {
        EnsureInteractionCandidateIndices();
        ulong hash = 14695981039346656037UL;
        PreviewObject[] objects = _layout!.Objects;
        int[] exits = _hlExitIndices;
        for (int i = 0; i < exits.Length; i++)
        {
            PreviewObject obj = objects[exits[i]];
            int tile = obj.Source.Header.Tile;
            bool w = VisibleObject(obj) && HexNavigation.Valid(tile) && nav.Walkable(tile);
            hash ^= (ulong)(uint)(obj.Source.Offset ^ (w ? 0x55AA55AA : 0));
            hash *= 1099511628211UL;
        }
        return hash;
    }

    private ExitZoneMap EnsureExitZoneMap(HexNavigation nav)
    {
        bool filterExit = _hud.Filters["exit"];
        bool filterHidden = _hud.Filters["hidden"];
        int mapId = _campaign?.CurrentMap ?? -1;
        ulong walkHash = ComputeExitWalkableHash(nav);
        int exitCount = _hlExitIndices.Length;
        if (_exitZoneMap != null
            && _exitZoneMapOrigin == _layout!.Origin
            && _exitZoneMapExitCount == exitCount
            && _exitZoneMapMap == mapId
            && _exitZoneMapElevation == _elevation
            && _exitZoneMapWalkableHash == walkHash
            && _exitZoneMapFilterExit == filterExit
            && _exitZoneMapFilterHidden == filterHidden)
        {
            return _exitZoneMap;
        }
        _exitZoneMapOrigin = _layout!.Origin;
        _exitZoneMapExitCount = exitCount;
        _exitZoneMapMap = mapId;
        _exitZoneMapElevation = _elevation;
        _exitZoneMapWalkableHash = walkHash;
        _exitZoneMapFilterExit = filterExit;
        _exitZoneMapFilterHidden = filterHidden;
        _validExitOffsets.Clear();
        Func<PreviewObject, bool> rawFilter = CreateExitValidityFilter(nav);
        Func<PreviewObject, bool> trackingFilter = obj =>
        {
            bool valid = rawFilter(obj);
            if (valid) _validExitOffsets.Add(obj.Source.Offset);
            return valid;
        };
        _exitZoneMap = ExitZoneMap.Build(_layout!, nav, trackingFilter);
        return _exitZoneMap;
    }

    private void RebuildExitZoneMap()
    {
        if (_layout == null || _navigation == null) { _exitZoneMap = null; return; }
        EnsureExitZoneMap(_navigation);
    }

    private static bool PointInQuad2D(double px, double pz, GroundPoint[] q)
    {
        bool? sign = null;
        for (int i = 0; i < q.Length; i++)
        {
            GroundPoint a = q[i];
            GroundPoint b = q[(i + 1) % q.Length];
            double cross = (b.X - a.X) * (pz - a.Z) - (b.Z - a.Z) * (px - a.X);
            if (Math.Abs(cross) < 1e-6) continue;
            bool pos = cross > 0;
            if (sign == null) sign = pos;
            else if (sign.Value != pos) return false;
        }
        return true;
    }

    private static List<List<ExitGridPolygon>> ClusterExitPolygons(IReadOnlyList<ExitGridPolygon> polys)
    {
        var clusters = new List<List<ExitGridPolygon>>();
        var visited = new bool[polys.Count];
        var bounds = new (double MinX, double MaxX, double MinZ, double MaxZ)[polys.Count];
        for (int i = 0; i < polys.Count; i++)
        {
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
            foreach (GroundPoint c in polys[i].GroundCorners)
            {
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Z < minZ) minZ = c.Z;
                if (c.Z > maxZ) maxZ = c.Z;
            }
            bounds[i] = (minX, maxX, minZ, maxZ);
        }

        const double MergeGap = 5.0;
        var queue = new Queue<int>();
        for (int i = 0; i < polys.Count; i++)
        {
            if (visited[i]) continue;
            visited[i] = true;
            var group = new List<ExitGridPolygon>();
            queue.Enqueue(i);
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                group.Add(polys[cur]);
                var b = bounds[cur];
                for (int j = 0; j < polys.Count; j++)
                {
                    if (visited[j] || polys[j].IsWorldMap != polys[cur].IsWorldMap) continue;
                    var o = bounds[j];
                    if (o.MaxX >= b.MinX - MergeGap && o.MinX <= b.MaxX + MergeGap
                        && o.MaxZ >= b.MinZ - MergeGap && o.MinZ <= b.MaxZ + MergeGap)
                    {
                        visited[j] = true;
                        queue.Enqueue(j);
                    }
                }
            }
            clusters.Add(group);
        }
        return clusters;
    }

    private MeshInstance3D? BuildMergedExitClusterMesh(string name, List<ExitGridPolygon> cluster, bool isWorldMap)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
        foreach (ExitGridPolygon poly in cluster)
        {
            foreach (GroundPoint c in poly.GroundCorners)
            {
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Z < minZ) minZ = c.Z;
                if (c.Z > maxZ) maxZ = c.Z;
            }
        }
        const double Pad = 1.1;
        minX -= Pad; maxX += Pad; minZ -= Pad; maxZ += Pad;
        double spanX = Math.Max(1.0, maxX - minX);
        double spanZ = Math.Max(1.0, maxZ - minZ);

        // ~10 px/meter capped cleanly at 320px per side for crisp seamless contours and instant CPU rasterization (<1ms).
        double ppm = Math.Min(10.0, Math.Min(320.0 / spanX, 320.0 / spanZ));
        int w = Math.Clamp((int)Math.Ceiling(spanX * ppm), 24, 320);
        int h = Math.Clamp((int)Math.Ceiling(spanZ * ppm), 24, 320);
        var raw = new byte[w * h];

        foreach (ExitGridPolygon poly in cluster)
        {
            GroundPoint[] q = poly.GroundCorners;
            double pMinX = double.PositiveInfinity, pMaxX = double.NegativeInfinity;
            double pMinZ = double.PositiveInfinity, pMaxZ = double.NegativeInfinity;
            for (int k = 0; k < q.Length; k++)
            {
                if (q[k].X < pMinX) pMinX = q[k].X;
                if (q[k].X > pMaxX) pMaxX = q[k].X;
                if (q[k].Z < pMinZ) pMinZ = q[k].Z;
                if (q[k].Z > pMaxZ) pMaxZ = q[k].Z;
            }
            int x0 = Math.Clamp((int)Math.Floor((pMinX - minX) / spanX * w) - 1, 0, w - 1);
            int x1 = Math.Clamp((int)Math.Ceiling((pMaxX - minX) / spanX * w) + 1, 0, w - 1);
            int z0 = Math.Clamp((int)Math.Floor((pMinZ - minZ) / spanZ * h) - 1, 0, h - 1);
            int z1 = Math.Clamp((int)Math.Ceiling((pMaxZ - minZ) / spanZ * h) + 1, 0, h - 1);
            for (int y = z0; y <= z1; y++)
            {
                double wz = minZ + (y + 0.5) / h * spanZ;
                int rowOff = y * w;
                for (int x = x0; x <= x1; x++)
                {
                    if (raw[rowOff + x] != 0) continue;
                    double wx = minX + (x + 0.5) / w * spanX;
                    if (PointInQuad2D(wx, wz, q))
                        raw[rowOff + x] = 255;
                }
            }
        }

        // Morphological closing (dilate 1px -> erode 1px) fuses tiny sub-hex seams between adjacent exitgrd tiles.
        var dil1 = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - 1), y1 = Math.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - 1), x1 = Math.Min(w - 1, x + 1);
                byte m = 0;
                for (int yy = y0; yy <= y1 && m == 0; yy++)
                    for (int xx = x0; xx <= x1; xx++)
                        if (raw[yy * w + xx] != 0) { m = 255; break; }
                dil1[y * w + x] = m;
            }
        }
        var closed = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - 1), y1 = Math.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - 1), x1 = Math.Min(w - 1, x + 1);
                byte m = 255;
                for (int yy = y0; yy <= y1 && m != 0; yy++)
                    for (int xx = x0; xx <= x1; xx++)
                        if (dil1[yy * w + xx] == 0) { m = 0; break; }
                closed[y * w + x] = m;
            }
        }

        // Soft 2-pass box feather on fill (organic edges, zero rigid geometric cut-out look) + outer perimeter contour for Alt.
        byte[] BoxBlur(byte[] src)
        {
            var dst = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                int y0 = Math.Max(0, y - 1), y1 = Math.Min(h - 1, y + 1);
                for (int x = 0; x < w; x++)
                {
                    int x0 = Math.Max(0, x - 1), x1 = Math.Min(w - 1, x + 1);
                    int sum = 0, cnt = 0;
                    for (int yy = y0; yy <= y1; yy++)
                        for (int xx = x0; xx <= x1; xx++)
                        { sum += src[yy * w + xx]; cnt++; }
                    dst[y * w + x] = (byte)(sum / cnt);
                }
            }
            return dst;
        }
        // Wide 7-pass box feather on passive fill (~70cm ultra-organic fade eliminating straight vertical curtains & hex staircases)
        // while keeping outer perimeter contour crisp whenever [Alt] highlight is held!
        byte[] fill = closed;
        for (int b = 0; b < 7; b++) fill = BoxBlur(fill);
        var rawBorder = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - 1), y1 = Math.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - 1), x1 = Math.Min(w - 1, x + 1);
                bool anyOn = false, anyOff = false;
                for (int yy = y0; yy <= y1; yy++)
                {
                    for (int xx = x0; xx <= x1; xx++)
                    {
                        if (closed[yy * w + xx] != 0) anyOn = true;
                        else anyOff = true;
                    }
                }
                rawBorder[y * w + x] = (anyOn && anyOff) ? (byte)255 : (byte)0;
            }
        }
        byte[] smoothBorder = BoxBlur(rawBorder);

        var rgb = new byte[w * h * 3];
        for (int i = 0; i < w * h; i++)
        {
            rgb[i * 3] = fill[i];
            rgb[i * 3 + 1] = smoothBorder[i];
            rgb[i * 3 + 2] = 0;
        }

        using var img = Image.CreateFromData(w, h, false, Image.Format.Rgb8, rgb);
        var tex = _worldResources.Own(ImageTexture.CreateFromImage(img));
        var mat = _worldResources.Own(new ShaderMaterial { Shader = _exitGridBandShader });
        mat.SetShaderParameter("zone_mask", tex);
        // Classic Fallout 2 subtle dusty earth-muted veil for local exits; warm earth-taupe for World Map exits.
        mat.SetShaderParameter("band_color", isWorldMap ? new Color(0.42f, 0.35f, 0.26f) : new Color(0.36f, 0.34f, 0.31f));
        mat.SetShaderParameter("outline_color", isWorldMap ? new Color(0.98f, 0.72f, 0.26f) : new Color(0.24f, 0.86f, 0.98f));
        mat.SetShaderParameter("band_alpha", isWorldMap ? 0.075f : 0.065f);
        mat.SetShaderParameter("highlight_boost", 0.0f);

        float cx = (float)(0.5 * (minX + maxX));
        float cz = (float)(0.5 * (minZ + maxZ));

        // On sculpted 3D terrain (Klamath Downtown), conform exit zone as a subdivided terrain-hugging mesh
        // so it drapes seamlessly over 3D hills, ruts & roads without EVER slicing flatly through earth mounds!
        if (KlamathTerrainActive && _klamathTerrainPlan != null)
        {
            int segX = Math.Clamp((int)Math.Ceiling(spanX / 0.50), 2, 48);
            int segZ = Math.Clamp((int)Math.Ceiling(spanZ / 0.50), 2, 48);
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            var gridV = new Vector3[(segZ + 1) * (segX + 1)];
            var gridUv = new Vector2[(segZ + 1) * (segX + 1)];
            for (int iz = 0; iz <= segZ; iz++)
            {
                float v = iz / (float)segZ;
                double wz = minZ + v * spanZ;
                for (int ix = 0; ix <= segX; ix++)
                {
                    float u = ix / (float)segX;
                    double wx = minX + u * spanX;
                    float wy = SampleWalkableGroundY(new GroundPoint(wx, wz)) + 0.026f;
                    gridV[iz * (segX + 1) + ix] = new Vector3((float)wx, wy, (float)wz);
                    gridUv[iz * (segX + 1) + ix] = new Vector2(u, v);
                }
            }
            void EmitTri(int a, int b, int c)
            {
                st.SetNormal(Vector3.Up); st.SetUV(gridUv[a]); st.AddVertex(gridV[a]);
                st.SetNormal(Vector3.Up); st.SetUV(gridUv[b]); st.AddVertex(gridV[b]);
                st.SetNormal(Vector3.Up); st.SetUV(gridUv[c]); st.AddVertex(gridV[c]);
            }
            for (int iz = 0; iz < segZ; iz++)
            {
                for (int ix = 0; ix < segX; ix++)
                {
                    int i00 = iz * (segX + 1) + ix;
                    int i10 = i00 + 1;
                    int i01 = i00 + (segX + 1);
                    int i11 = i01 + 1;
                    EmitTri(i00, i10, i11);
                    EmitTri(i00, i11, i01);
                }
            }
            st.Index();
            ArrayMesh conformedMesh = _worldResources.Own(st.Commit());
            var conformedNode = new MeshInstance3D
            {
                Name = name,
                Mesh = conformedMesh,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Transform = Transform3D.Identity
            };
            conformedNode.SetMeta("exit_cluster_center_x", cx);
            conformedNode.SetMeta("exit_cluster_center_z", cz);
            conformedNode.SetMeta("exit_conformed_mesh", true);
            return conformedNode;
        }

        var quad = _worldResources.Own(new QuadMesh { Size = new Vector2((float)spanX, (float)spanZ) });
        float gy = SampleWalkableGroundY(new GroundPoint(cx, cz));
        var meshNode = new MeshInstance3D
        {
            Name = name,
            Mesh = quad,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi * 0.5f), new Vector3(cx, gy + 0.032f, cz))
        };
        meshNode.SetMeta("exit_cluster_center_x", cx);
        meshNode.SetMeta("exit_cluster_center_z", cz);
        return meshNode;
    }

    /// <summary>
    /// Builds authentic Fallout 2 seamless low-opacity exit zones (weathered grey for local exits,
    /// muted earth-taupe for World Map exits) merged into unified masks with zero overlapping rectangles.
    /// Keeps source bodies (<see cref="ApplyWorldVisualCleanup"/>) completely untouched.
    /// </summary>
    private void BuildExitGridZones()
    {
        if (_exitGridZonesNode != null && IsInstanceValid(_exitGridZonesNode))
        {
            _exitGridZonesNode.QueueFree();
            _exitGridZonesNode = null;
        }
        if (_layout == null || _world == null) return;

        var nav = _navigation ?? _doors?.Navigation(_elevation) ?? (_map != null ? HexNavigation.FromMap(_map, _elevation) : null);
        if (nav == null) return;
        _exitZoneMap = EnsureExitZoneMap(nav);
        if (_camera != null && IsInstanceValid(_camera) && _camera.IsInsideTree())
            EnsureInteractionHighlightLayers();
        EnsureExitHighlightMarkers();
        if (_exitZoneMap.Polygons.Count == 0) return;

        _exitGridBandShader ??= _resources.Own(new Shader { Code = ExitGridBandShaderCode });
        _exitGridZonesNode = new Node3D { Name = "ExitGridZones" };
        List<List<ExitGridPolygon>> clusters = ClusterExitPolygons(_exitZoneMap.Polygons);
        for (int i = 0; i < clusters.Count; i++)
        {
            bool wm = clusters[i][0].IsWorldMap;
            string nodeName = wm ? $"WorldMapExitBand_{i}" : $"LocalExitBand_{i}";
            if (BuildMergedExitClusterMesh(nodeName, clusters[i], wm) is { } mi)
                _exitGridZonesNode.AddChild(mi);
        }
        _world.AddChild(_exitGridZonesNode);
    }

    private void EnsureExitHighlightMarkers()
    {
        if (_layout == null || _world == null) return;
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)
            && _exitHighlightMarkers.GetParent() == _world && _exitHighlightElevation == _elevation) return;
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers)) _exitHighlightMarkers.QueueFree();
        _exitHighlightPadsByOffset.Clear();
        _exitHighlightElevation = _elevation;
        _exitHighlightMarkers = new Node3D { Name = "ExitHighlightMarkers", Visible = false };
        _world.AddChild(_exitHighlightMarkers);
        // Transparent proxy pads register each exit in _interactionObjectives for BlocoB/Alt tracking while
        // the unified merged ExitGridZones mask draws the clean seam-free Alt contour without overlapping boxes!
        // Sharing one tiny QuadMesh + StandardMaterial3D avoids building 120+ unique ArrayMeshes on first ALT press.
        _exitHighlightProxyMat ??= _resources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0f, 0f, 0f, 0f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        });
        _exitHighlightProxyMesh ??= _resources.Own(new QuadMesh { Size = new Vector2(0.05f, 0.05f) });
        EnsureInteractionCandidateIndices();
        PreviewObject[] objects = _layout.Objects;
        int[] exits = _hlExitIndices;
        for (int i = 0; i < exits.Length; i++)
        {
            PreviewObject obj = objects[exits[i]];
            var pad = new MeshInstance3D
            {
                Name = $"ExitHighlight_{obj.Source.Offset}",
                Position = Point(obj.Position, .042f),
                Mesh = _exitHighlightProxyMesh,
                MaterialOverride = _exitHighlightProxyMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Visible = false
            };
            _exitHighlightMarkers.AddChild(pad);
            _exitHighlightPadsByOffset[obj.Source.Offset] = pad;
        }
    }

    private void EnsureInteractionHighlightLayers()
    {
        CombatTargetPresentation Add(uint layer, Color color)
        {
            var view = new CombatTargetPresentation { SourceCamera = _camera, MaskLayer = layer, OutlineColor = color,
                ResolutionScale = 0.5f, MeshAllowed = mesh => mesh.Name != "Arch_Frame" };
            AddChild(view); return view;
        }
        _interactionDull ??= Add(1u << 16, new(.58f, .51f, .24f, .65f));
        _interactionGold ??= Add(1u << 17, new(1f, .72f, .13f, 1));
        _interactionRed ??= Add(1u << 18, new(.95f, .035f, .025f, 1));
        _interactionObjectives ??= Add(1u << 15, new(.22f, .78f, .96f, .95f));
    }

    private void InvalidateInteractionHighlightCaches()
    {
        _interactionHighlightKey = "";
        _exitHighlightPadsByOffset.Clear();
        _hlCandidateLayout = null;
        _cameronLayoutIndex = -1;
        _lastProjectedTempleGate = null;
        _combatTargets.InvalidateMeshCache();
        _interactionDull?.InvalidateMeshCache();
        _interactionGold?.InvalidateMeshCache();
        _interactionRed?.InvalidateMeshCache();
        _interactionObjectives?.InvalidateMeshCache();
    }

    private string InteractionHighlightSignature()
    {
        int openDoors = 0;
        foreach (var kd in _kitDoors.Values)
            if (kd.Open == true) openDoors++;
        return $"{_campaign?.CurrentMap ?? -1}:{_elevation}:{_campaign?.Current.Items.Revision ?? -1}:{_campaign?.DefeatedCount ?? 0}:{_campaign?.Traps.Count ?? 0}:{_groundNodes.Count}:{_placedUseNodes.Count}:{_replacementNodes.Count}:{openDoors}:{(int)(_campaign?.TempleDeparture?.Phase ?? 0)}:{(InCombat ? _combat!.Combatants.Count(c => c.InFight) : 0)}:{_campaign?.SpawnedCritters.Count ?? 0}:{_campaign?.ScriptVariable(IntVariableScope.GameGlobal, 7) ?? 0}";
    }

    private void RefreshInteractionHighlights(bool? requested = null)
    {
        bool show = requested ?? (_forceAltHighlights || Input.IsPhysicalKeyPressed(Key.Alt));
        if (!show || InspectorOpen || _layout == null)
        { if (_interactablesHighlighted) ClearInteractionHighlights(); return; }

        // While ALT is held and world interactables haven't changed, ONLY sync the 4 overlay cameras instead of
        // scanning all 1,800+ map objects and recursing through 144-bone rigs 60 times/second (eliminates ALT freeze!).
        string signature = InteractionHighlightSignature();
        if (_interactablesHighlighted && requested == null && signature == _interactionHighlightKey)
        {
            _interactionDull?.SyncCamera();
            _interactionGold?.SyncCamera();
            _interactionRed?.SyncCamera();
            _interactionObjectives?.SyncCamera();
            return;
        }
        _interactionHighlightKey = signature;
        EnsureInteractionHighlightLayers();
        var dull = new Dictionary<string, Node3D>();
        var gold = new Dictionary<string, Node3D>();
        var red = new Dictionary<string, Node3D>();
        var objectives = new Dictionary<string, Node3D>();
        foreach (var obj in FriendlyInteractables())
        {
            string key = obj.Source.Key;
            Node3D? root = _kitDoors.TryGetValue(key, out var door) ? door.Model : _bodies.GetValueOrDefault(key);
            if (root == null) continue;
            if (obj.Kind == PreviewKind.Door)
            {
                objectives[key] = root;
                continue;
            }
            bool loot = FriendlyContainsLoot(obj);
            if (obj.Kind == PreviewKind.Critter && loot) red[key] = root;
            else if (loot) gold[key] = root;
            else dull[key] = root;
        }
        foreach (var node in _groundNodes)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["ground:" + node.GetInstanceId()] = node;
        foreach (var node in _placedUseNodes.Values)
            if (IsInstanceValid(node) && node.IsVisibleInTree()) gold["use:" + node.GetInstanceId()] = node;
        if (_campaign != null)
        {
            if (_combat != null)
            {
                foreach (CombatantState combatant in _combat.Combatants)
                {
                    if (combatant.PlayerControlled || combatant.Team == 0 || !combatant.InFight) continue;
                    bool hostile = !combatant.Passive;
                    if (!hostile && _layout.Objects.FirstOrDefault(o => o.Source.Key == combatant.Id) is { } passiveObj)
                        hostile = _campaign.IsEnemyHighlightTarget(_campaign.CurrentMap, passiveObj.Source);
                    if (!hostile) continue;
                    if (_bodies.TryGetValue(combatant.Id, out StaticBody3D? enemyBody) && IsInstanceValid(enemyBody) && enemyBody.IsVisibleInTree())
                    {
                        red[combatant.Id] = enemyBody;
                        dull.Remove(combatant.Id);
                    }
                }
            }
            else
            {
                EnsureInteractionCandidateIndices();
                PreviewObject[] objects = _layout.Objects;
                int[] critters = _hlCritterIndices;
                for (int ci = 0; ci < critters.Length; ci++)
                {
                    PreviewObject obj = objects[critters[ci]];
                    if (obj.Source.Header.Elevation != _elevation) continue;
                    if (!_campaign.IsEnemyHighlightTarget(_campaign.CurrentMap, obj.Source)) continue;
                    if (_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? enemyBody) && IsInstanceValid(enemyBody) && enemyBody.IsVisibleInTree())
                    {
                        red[obj.Source.Key] = enemyBody;
                        dull.Remove(obj.Source.Key);
                    }
                }
            }
        }
        if (_campaign != null)
        {
            if (_trapPlates == null || !IsInstanceValid(_trapPlates) || _trapPlates.GetParent() != _world) RefreshTrapPlates();
            if (_trapPlates != null && IsInstanceValid(_trapPlates))
            {
                foreach (var (trap, plate) in _campaign.Traps)
                {
                    if (plate == TrapPlate.Hidden || trap.Elevation != _elevation) continue;
                    if (_trapPlates.FindChild($"TrapPlate_{trap.Sid:X8}", false, false) is Node3D plateNode)
                        objectives[$"trap:{trap.Sid:X8}"] = plateNode;
                }
            }
            foreach (SceneryReplacement replacement in _campaign.Current.Scenery.Capture())
            {
                if (replacement.Location.Elevation != _elevation) continue;
                Node3D? opened = ArchitectureActive && _architecture?.FindChild($"BlastedWall_{replacement.Location.Hex}", false, false) is Node3D blasted
                    ? blasted
                    : _replacementNodes.GetValueOrDefault(replacement.Id);
                if (opened != null && IsInstanceValid(opened) && opened.IsVisibleInTree())
                    objectives[$"passage:{replacement.ReplacesKey}"] = opened;
            }
        }
        EnsureExitHighlightMarkers();
        if (_exitHighlightMarkers != null && IsInstanceValid(_exitHighlightMarkers))
        {
            bool useCachedValidExits = _navigation != null;
            if (useCachedValidExits) EnsureExitZoneMap(_navigation!);
            Func<PreviewObject, bool>? fallbackExitFilter = useCachedValidExits ? null : CreateExitValidityFilter(null);
            _exitHighlightMarkers.Visible = true;
            PreviewObject[] objects = _layout.Objects;
            int[] exits = _hlExitIndices;
            for (int ei = 0; ei < exits.Length; ei++)
            {
                PreviewObject obj = objects[exits[ei]];
                if (!_exitHighlightPadsByOffset.TryGetValue(obj.Source.Offset, out MeshInstance3D? pad) || !IsInstanceValid(pad)) continue;
                bool valid = useCachedValidExits ? _validExitOffsets.Contains(obj.Source.Offset) : fallbackExitFilter!(obj);
                pad.Visible = valid;
                if (valid) objectives[obj.Source.Key] = pad;
            }
        }
        SetExitBandHighlightBoost(1.0f);
        _interactionDull!.ShowTargets(dull, false, Vector2.Zero);
        _interactionGold!.ShowTargets(gold, false, Vector2.Zero);
        _interactionRed!.ShowTargets(red, false, Vector2.Zero);
        _interactionObjectives!.ShowTargets(objectives, false, Vector2.Zero);
        _interactablesHighlighted = true;
    }

    private void RefreshWorldCursor() => RefreshWorldCursor(GetViewport().GetMousePosition());

    private void RefreshWorldCursor(Vector2 screen)
    {
        bool world = !InspectorOpen && !_hud.MouseOverPanelAt(screen);
        bool skillTarget = world && !_walkMode && !InCombat && TargetingWorldObject;
        _classicCursor.SetWorldState(world && (_walkMode || _combatTargets.ReticleVisible),
            world && !skillTarget && (FriendlyHandReady || InCombat && !_walkMode && _combatGroundHover), skillTarget);
    }
}
