using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Screen-space silhouette of the original animated meshes, including when world geometry occludes them.</summary>
public partial class CombatTargetPresentation : CanvasLayer
{
    public const uint OutlineLayer = 1u << 19;
    public uint MaskLayer { get; set; } = OutlineLayer;
    public Color OutlineColor { get; set; } = new(.95f, .035f, .025f, 1);
    public float ResolutionScale { get; set; } = 1.0f;
    public Func<MeshInstance3D, bool>? MeshAllowed { get; set; }
    public Camera3D SourceCamera { get; set; } = null!;
    public SubViewport MaskViewport { get; } = new();
    public IReadOnlyCollection<string> HighlightedIds => _ids;
    public bool ReticleVisible => _reticle.Visible;
    public Vector2 ReticlePosition { get; private set; }
    public string ReticleBadgeText { get; private set; } = "";
    private static Shader? _sharedOutlineShader;
    private readonly HashSet<string> _ids = new();
    private readonly Dictionary<MeshInstance3D, uint> _originalLayers = new();
    private readonly Dictionary<ulong, (int ChildCount, MeshInstance3D[] Meshes)> _rootMeshCache = new();
    private readonly Camera3D _maskCamera = new() { Name = "SilhouetteCamera", CullMask = OutlineLayer };
    private readonly TextureRect _outline = new() { Name = "EnemySilhouetteOutline", MouseFilter = Control.MouseFilterEnum.Ignore,
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale, Visible = false };
    private readonly AttackReticle _reticle = new() { Name = "AttackReticle", Visible = false };
    private readonly PanelContainer _reticleBadge = new() { Name = "ReticleHitBadge", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _badgeOdds = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _badgeDetails = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ResourceScope _resources = new();
    private bool _hidMouse;

    public override void _Ready()
    {
        Name = "CombatTargets"; Layer = 0; // Above the world; below HUD and embedded modal windows.
        _maskCamera.CullMask = MaskLayer;
        MaskViewport.Name = "EnemySilhouetteMask";
        MaskViewport.Size = new(2, 2);
        MaskViewport.TransparentBg = true;
        MaskViewport.OwnWorld3D = false;
        MaskViewport.World3D = SourceCamera.GetWorld3D();
        MaskViewport.GuiDisableInput = true;
        MaskViewport.Msaa3D = Viewport.Msaa.Disabled;
        MaskViewport.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        MaskViewport.UseTaa = false;
        MaskViewport.UseDebanding = false;
        // Silhouette mask ONLY reads the alpha channel — disable shadow atlas allocation (saves 4x 4096^2 atlases!)
        // and render unshaded so pressing/holding ALT never runs extra shadow map or PBR lighting passes!
        MaskViewport.PositionalShadowAtlasSize = 0;
        MaskViewport.PositionalShadowAtlasQuad0 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled;
        MaskViewport.PositionalShadowAtlasQuad1 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled;
        MaskViewport.PositionalShadowAtlasQuad2 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled;
        MaskViewport.PositionalShadowAtlasQuad3 = Viewport.PositionalShadowAtlasQuadrantSubdiv.Disabled;
        MaskViewport.DebugDraw = Viewport.DebugDrawEnum.Unshaded;
        MaskViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        AddChild(MaskViewport); MaskViewport.AddChild(_maskCamera); _maskCamera.Current = true;
        _maskCamera.Environment = _resources.Own(new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.ClearColor, AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = 1, ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled
        });
        if (_sharedOutlineShader == null || !GodotObject.IsInstanceValid(_sharedOutlineShader))
        {
            _sharedOutlineShader = new Shader { Code = """
                shader_type canvas_item;
                render_mode unshaded;
                uniform vec4 outline_color : source_color = vec4(0.95, 0.035, 0.025, 1.0);
                uniform float width_pixels = 1.15;
                void fragment() {
                    vec2 px = TEXTURE_PIXEL_SIZE * width_pixels;
                    float center = texture(TEXTURE, UV).a;
                    float around = 0.0;
                    around = max(around, texture(TEXTURE, UV + vec2(px.x, 0.0)).a);
                    around = max(around, texture(TEXTURE, UV - vec2(px.x, 0.0)).a);
                    around = max(around, texture(TEXTURE, UV + vec2(0.0, px.y)).a);
                    around = max(around, texture(TEXTURE, UV - vec2(0.0, px.y)).a);
                    around = max(around, texture(TEXTURE, UV + px * vec2(0.7071, 0.7071)).a);
                    around = max(around, texture(TEXTURE, UV + px * vec2(-0.7071, 0.7071)).a);
                    around = max(around, texture(TEXTURE, UV + px * vec2(0.7071, -0.7071)).a);
                    around = max(around, texture(TEXTURE, UV - px * vec2(0.7071, 0.7071)).a);
                    float edge = smoothstep(0.05, 0.6, around) * (1.0 - smoothstep(0.05, 0.5, center));
                    COLOR = vec4(outline_color.rgb, edge * outline_color.a);
                }
                """ };
        }
        var outlineMaterial = _resources.Own(new ShaderMaterial { Shader = _sharedOutlineShader });
        outlineMaterial.SetShaderParameter("outline_color", OutlineColor);
        outlineMaterial.SetShaderParameter("width_pixels", ResolutionScale < 0.9f ? 1.15f : 1.6f);
        _outline.Material = outlineMaterial;
        _outline.Texture = MaskViewport.GetTexture();
        _reticleBadge.AddThemeStyleboxOverride("panel", _resources.Own(new StyleBoxFlat
        {
            BgColor = new Color("0b140ee8"),
            BorderColor = new Color("3cf800"),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 7,
            ContentMarginRight = 7,
            ContentMarginTop = 4,
            ContentMarginBottom = 4
        }));
        var badgeCol = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        badgeCol.AddThemeConstantOverride("separation", 1);
        _reticleBadge.AddChild(badgeCol);
        _badgeOdds.AddThemeFontSizeOverride("font_size", 14);
        _badgeOdds.AddThemeColorOverride("font_color", new Color("7cf854"));
        badgeCol.AddChild(_badgeOdds);
        _badgeDetails.AddThemeFontSizeOverride("font_size", 11);
        _badgeDetails.AddThemeColorOverride("font_color", new Color("d5e2d9"));
        badgeCol.AddChild(_badgeDetails);
        AddChild(_outline); AddChild(_reticle); AddChild(_reticleBadge);
    }

    public void SetReticleBadge(string? headline, string? details, Color chanceColor)
    {
        if (string.IsNullOrWhiteSpace(headline))
        {
            ReticleBadgeText = "";
            _reticleBadge.Visible = false;
            return;
        }
        _badgeOdds.Text = headline;
        _badgeOdds.AddThemeColorOverride("font_color", chanceColor);
        _badgeDetails.Text = details ?? "";
        _badgeDetails.Visible = !string.IsNullOrEmpty(details);
        ReticleBadgeText = string.IsNullOrEmpty(details) ? headline : $"{headline}\n{details}";
        _reticleBadge.Visible = _reticle.Visible;
        PositionReticleBadge(_reticle.Position + new Vector2(16, 16));
    }

    public void InvalidateMeshCache() => _rootMeshCache.Clear();

    private MeshInstance3D[] CachedMeshesOf(Node3D root)
    {
        if (root is MeshInstance3D direct && root.GetChildCount() == 0)
            return new[] { direct };
        ulong id = root.GetInstanceId();
        int childCount = root.GetChildCount();
        if (_rootMeshCache.TryGetValue(id, out var entry) && entry.ChildCount == childCount)
        {
            bool allValid = true;
            for (int i = 0; i < entry.Meshes.Length; i++)
                if (!GodotObject.IsInstanceValid(entry.Meshes[i])) { allValid = false; break; }
            if (allValid) return entry.Meshes;
        }
        var found = new List<MeshInstance3D>(4);
        CollectMeshes(root, found);
        MeshInstance3D[] arr = found.ToArray();
        if (_rootMeshCache.Count > 512) _rootMeshCache.Clear();
        _rootMeshCache[id] = (childCount, arr);
        return arr;
    }

    private static void CollectMeshes(Node node, List<MeshInstance3D> dst)
    {
        if (node is MeshInstance3D mi) dst.Add(mi);
        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
            CollectMeshes(node.GetChild(i), dst);
    }

    public void ShowTargets(IReadOnlyDictionary<string, Node3D> targets, bool reticle, Vector2 screen)
    {
        if (targets.Count == 0 && _originalLayers.Count == 0)
        {
            _ids.Clear();
            if (_outline.Visible) _outline.Visible = false;
            if (MaskViewport.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled)
                MaskViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            SetReticle(false, screen);
            return;
        }
        var wanted = new HashSet<MeshInstance3D>();
        _ids.Clear();
        foreach (var (id, root) in targets)
        {
            if (!GodotObject.IsInstanceValid(root) || !root.IsVisibleInTree()) continue;
            MeshInstance3D[] meshes = CachedMeshesOf(root);
            for (int mi = 0; mi < meshes.Length; mi++)
            {
                MeshInstance3D mesh = meshes[mi];
                if (mesh.Mesh == null || !mesh.IsVisibleInTree() || mesh.HasMeta("no_outline") || MeshAllowed?.Invoke(mesh) == false) continue;
                uint original = mesh.Layers;
                if ((original & SourceCamera.CullMask) == 0) continue;
                wanted.Add(mesh); _ids.Add(id);
                if (!_originalLayers.ContainsKey(mesh))
                {
                    _originalLayers.Add(mesh, original & MaskLayer);
                    mesh.Layers = original | MaskLayer;
                }
            }
        }
        if (_originalLayers.Count != wanted.Count)
        {
            foreach (var (mesh, hadMaskBit) in _originalLayers.ToArray())
            {
                if (wanted.Contains(mesh)) continue;
                if (GodotObject.IsInstanceValid(mesh) && hadMaskBit == 0u) mesh.Layers &= ~MaskLayer;
                _originalLayers.Remove(mesh);
            }
        }
        _outline.Visible = wanted.Count > 0;
        MaskViewport.RenderTargetUpdateMode = _outline.Visible ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        SetReticle(reticle && _ids.Count > 0, screen);
        if (_outline.Visible) SyncCamera();
    }

    public void SyncCamera()
    {
        if (!IsNodeReady() || !GodotObject.IsInstanceValid(SourceCamera)) return;
        Vector2 size = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(ResolutionScale, 0.25f, 1.0f);
        var pixels = new Vector2I(Math.Max(2, (int)(size.X * scale)), Math.Max(2, (int)(size.Y * scale)));
        if (MaskViewport.Size != pixels) MaskViewport.Size = pixels;
        _outline.Size = size;
        _maskCamera.GlobalTransform = SourceCamera.GlobalTransform;
        _maskCamera.Projection = SourceCamera.Projection; _maskCamera.KeepAspect = SourceCamera.KeepAspect;
        _maskCamera.Size = SourceCamera.Size; _maskCamera.Fov = SourceCamera.Fov;
        _maskCamera.Near = SourceCamera.Near; _maskCamera.Far = SourceCamera.Far;
        _maskCamera.HOffset = SourceCamera.HOffset; _maskCamera.VOffset = SourceCamera.VOffset;
        _maskCamera.FrustumOffset = SourceCamera.FrustumOffset;
    }

    private void SetReticle(bool visible, Vector2 screen)
    {
        _reticle.Visible = visible; ReticlePosition = screen;
        _reticle.Position = screen - new Vector2(16, 16);
        _reticleBadge.Visible = visible && ReticleBadgeText.Length > 0;
        if (_reticleBadge.Visible) PositionReticleBadge(screen);
        if (visible && Input.MouseMode == Input.MouseModeEnum.Visible)
        { Input.MouseMode = Input.MouseModeEnum.Hidden; _hidMouse = true; }
        else if (!visible && _hidMouse)
        { if (Input.MouseMode == Input.MouseModeEnum.Hidden) Input.MouseMode = Input.MouseModeEnum.Visible; _hidMouse = false; }
    }

    private void PositionReticleBadge(Vector2 screen)
    {
        Vector2 vp = GetViewport().GetVisibleRect().Size;
        Vector2 badgeSize = _reticleBadge.GetCombinedMinimumSize();
        float x = screen.X + 22f;
        if (x + badgeSize.X > vp.X - 8f) x = Math.Max(8f, screen.X - badgeSize.X - 20f);
        float y = Math.Clamp(screen.Y - badgeSize.Y * 0.5f, 8f, Math.Max(8f, vp.Y - badgeSize.Y - 8f));
        _reticleBadge.Position = new Vector2(x, y);
    }

    public void Clear()
    {
        if (_originalLayers.Count == 0 && _ids.Count == 0 && !_outline.Visible && !_reticle.Visible && !_reticleBadge.Visible && ReticleBadgeText.Length == 0)
            return;
        foreach (var (mesh, hadMaskBit) in _originalLayers)
            if (GodotObject.IsInstanceValid(mesh) && hadMaskBit == 0u) mesh.Layers &= ~MaskLayer;
        _originalLayers.Clear(); _ids.Clear(); ReticleBadgeText = ""; _reticleBadge.Visible = false;
        SetReticle(false, Vector2.Zero); _outline.Visible = false;
        MaskViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }
    public override void _ExitTree() { Clear(); _resources.Dispose(); }
}

public partial class AttackReticle : Control
{
    public override void _Ready() { Size = new(32, 32); MouseFilter = MouseFilterEnum.Ignore; }
    public override void _Draw()
    {
        Vector2 center = new(16, 16); var red = new Color("f32f25"); var shadow = new Color(0, 0, 0, .85f);
        DrawArc(center, 8, 0, Mathf.Tau, 40, shadow, 4, true);
        DrawArc(center, 8, 0, Mathf.Tau, 40, red, 1.5f, true);
        foreach (Vector2 direction in new[] { Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down })
        {
            DrawLine(center + direction * 5, center + direction * 14, shadow, 4, true);
            DrawLine(center + direction * 5, center + direction * 14, red, 1.5f, true);
        }
        DrawCircle(center, 1.2f, new Color("ffe3c4"));
    }
}
