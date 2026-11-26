using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Isolated, read-only appearance preview. Horizontal dragging never rotates the live actor.</summary>
public partial class CharacterModelPreview : Control
{
    public bool AutoRotate { get; set; } = true;
    public CharacterModelPreview? MirrorOf { get; set; }
    private CharacterModelPreview PreviewOwner => MirrorOf?.PreviewOwner ?? this;
    private float _rotationYaw;
    private bool _dragging;
    public float RotationYaw => PreviewOwner._rotationYaw;
    public bool Dragging => PreviewOwner._dragging;
    private CharacterAppearance? _appearance;
    private Node3D? _model;
    private PlayerOutfitKind _outfit = PlayerOutfitKind.Tribal;
    private PlayerOutfitKind _appliedOutfit = PlayerOutfitKind.Tribal;
    private int _appliedOutfitGender = -1;
    private readonly ResourceScope _outfitResources = new();
    public string AppearanceId => PreviewOwner.Appearance.Id;
    public PlayerOutfitKind Outfit => PreviewOwner._model != null ? PreviewOwner._appliedOutfit : PreviewOwner._outfit;
    private CharacterAppearance Appearance => _appearance ??= CharacterAppearanceCatalog.Default;
    private Node3D _pivot = null!;
    private SubViewport _viewport = null!;
    private Camera3D _camera = null!;
    private AnimationPlayer? _animation;
    private double _manualPause;
    private readonly List<CharacterModelPreview> _mirrors = new();
    private bool _pointerDown;
    private float _dragDistance;
    public event Action? Clicked;
    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop; FocusMode = FocusModeEnum.All; ClipContents = true;
        MouseDefaultCursorShape = CursorShape.Drag;
        TooltipText = "Arraste para a esquerda ou direita para girar o personagem.";
        SetMeta("model_source", PreviewOwner.Appearance.Model!); SetMeta("appearance_id", AppearanceId);
        SetMeta("player_outfit", Outfit.ToString());
        SetMeta("source_manifest", CharacterPresentationAssets.ManifestPath);
        if (MirrorOf != null) { PreviewOwner._mirrors.Add(this); AddPreviewImage(PreviewOwner._viewport.GetTexture()); ConnectDrag(); return; }
        _pivot = new Node3D { Name = "PreviewRotation" };
        _viewport = new SubViewport { Name = "CharacterModelViewport", OwnWorld3D = true, Size = new(Math.Max(1, (int)Size.X * 2), Math.Max(1, (int)Size.Y * 2)),
            Msaa3D = Viewport.Msaa.Msaa2X, GuiDisableInput = true, PhysicsObjectPicking = false, RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible };
        AddChild(_viewport); _viewport.AddChild(_pivot);
        AddPreviewImage(_viewport.GetTexture());
        Resized += () => _viewport.Size = new(Math.Max(1, (int)Size.X * 2), Math.Max(1, (int)Size.Y * 2));
        _viewport.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("040a03"), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, AmbientLightEnergy = .75f } });
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new(-35, -30, 0), LightEnergy = 1.1f });
        _camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Near = .01f, Far = 30, Current = true };
        _viewport.AddChild(_camera);
        LoadAppearance(); ConnectDrag();
    }
    public void SetAppearance(CharacterAppearance appearance, PlayerOutfitKind? outfit = null)
    {
        if (!appearance.Ready) throw new InvalidOperationException("A pending character model cannot be selected.");
        if (MirrorOf != null) { PreviewOwner.SetAppearance(appearance, outfit); return; }
        bool appearanceChanged = Appearance.Id != appearance.Id;
        bool outfitChanged = outfit.HasValue && (_outfit != outfit.Value || (_model != null && _appliedOutfit != outfit.Value));
        if (!appearanceChanged && !outfitChanged) return;
        _appearance = appearance;
        if (outfit.HasValue) _outfit = outfit.Value;
        if (_pivot != null)
        {
            if (appearanceChanged) LoadAppearance();
            else ApplyOutfit(refitCamera: true);
        }
        SyncMetadata();
    }
    public void SetOutfit(PlayerOutfitKind outfit)
    {
        if (MirrorOf != null) { PreviewOwner.SetOutfit(outfit); return; }
        if (_outfit == outfit && (_model == null || (_appliedOutfit == outfit && _appliedOutfitGender == Appearance.Gender))) return;
        _outfit = outfit;
        if (_model != null) ApplyOutfit(refitCamera: true);
        SyncMetadata();
    }
    private void SyncMetadata()
    {
        string outfitName = Outfit.ToString();
        foreach (var view in _mirrors.Prepend(this))
        {
            if (!IsInstanceValid(view)) continue;
            view.SetMeta("model_source", Appearance.Model!);
            view.SetMeta("appearance_id", Appearance.Id);
            view.SetMeta("player_outfit", outfitName);
        }
    }
    private void LoadAppearance()
    {
        if (_model != null) { _pivot.RemoveChild(_model); _model.QueueFree(); }
        var model = GD.Load<PackedScene>(Appearance.Model!).Instantiate<Node3D>(); _model = model;
        model.Scale = Vector3.One * .0128f; _pivot.AddChild(model);
        foreach (var attachment in model.FindChildren("Spear_*", nameof(Node3D), true, false).OfType<Node3D>()) attachment.Hide();
        _appliedOutfit = PlayerOutfitKind.Tribal;
        _appliedOutfitGender = -1;
        ApplyOutfit(refitCamera: false);
        _animation = model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();
        string? idle = _animation?.GetAnimationList().FirstOrDefault(a => a == "Idle" || a.EndsWith("/Idle", StringComparison.Ordinal));
        if (idle != null)
        {
            _animation!.Play(idle); _animation.Advance(0);
            _animation.AnimationFinished += name => { if (name == idle && IsInsideTree()) _animation.Play(idle); };
        }
        FitModel(model);
        SyncMetadata();
    }
    private void ApplyOutfit(bool refitCamera)
    {
        if (_model == null || !IsInstanceValid(_model)) return;
        Skeleton3D? skeleton = _model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (skeleton == null)
        {
            _appliedOutfit = PlayerOutfitKind.Tribal;
            _appliedOutfitGender = Appearance.Gender;
            return;
        }
        int gender = Appearance.Gender;
        if (_appliedOutfit == _outfit && _appliedOutfitGender == gender) return;
        string? garmentPath = PlayerOutfitVisuals.GarmentAssetPath(_outfit, gender);
        CachedGarmentPart[] parts = garmentPath != null && ResourceLoader.Exists(garmentPath)
            ? PlayerOutfitVisuals.ExtractGarmentParts(GD.Load<PackedScene>(garmentPath), skin => _outfitResources.Own(skin))
            : Array.Empty<CachedGarmentPart>();
        _appliedOutfit = PlayerOutfitVisuals.ApplyPartsToSkeleton(skeleton, _outfit, parts);
        _appliedOutfitGender = gender;
        _model.SetMeta("player_outfit", _appliedOutfit.ToString());
        if (refitCamera && _camera != null) FitModel(_model);
    }
    private void AddPreviewImage(Texture2D texture)
    {
        var image = new TextureRect { Name = "CharacterModelImage", Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Linear, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(image); image.Size = Size; Resized += () => image.Size = Size;
    }
    private void ConnectDrag() { GuiInput += HandleDrag; FocusExited += () => { PreviewOwner._dragging = false; _pointerDown = false; }; }
    private void FitModel(Node3D model)
    {
        bool first = true; Aabb bounds = default;
        Transform3D inverse = _pivot.GlobalTransform.AffineInverse();
        foreach (var mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.IsVisibleInTree()))
        {
            Aabb box = inverse * mesh.GlobalTransform * mesh.GetAabb(); bounds = first ? box : bounds.Merge(box); first = false;
        }
        if (first) bounds = new(new(-.4f, 0, -.2f), new(.8f, 1.8f, .4f));
        Vector3 center = bounds.GetCenter();
        // Imported skinned AABBs include the wide rest pose. Fit the body's height, not the extended arms.
        _camera.Size = bounds.Size.Y * 1.1f;
        _camera.Position = center + new Vector3(0, 0, -Math.Max(3, bounds.Size.Y * 2));
        _camera.LookAt(center);
    }
    public void SetYaw(float radians)
    {
        PreviewOwner._rotationYaw = Mathf.Wrap(radians, -Mathf.Pi, Mathf.Pi); PreviewOwner._pivot.Rotation = new(0, RotationYaw, 0);
    }
    private void HandleDrag(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            bool clicked = !button.Pressed && _pointerDown && _dragDistance <= 4 && new Rect2(Vector2.Zero, Size).HasPoint(button.Position);
            if (button.Pressed) { GrabFocus(); _dragDistance = 0; }
            _pointerDown = button.Pressed; PreviewOwner._dragging = button.Pressed; PreviewOwner._manualPause = 2; AcceptEvent();
            if (clicked) Clicked?.Invoke();
        }
        else if (input is InputEventMouseMotion motion && Dragging)
        { _dragDistance += motion.Relative.Length(); SetYaw(RotationYaw - motion.Relative.X * .015f); PreviewOwner._manualPause = 2; AcceptEvent(); }
    }
    public override void _Input(InputEvent input)
    { if (Dragging && input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }) PreviewOwner._dragging = false; }
    public override void _Process(double delta)
    {
        if (MirrorOf != null) return;
        bool visible = GetWindow().Visible && (IsVisibleInTree() || _mirrors.Any(m => IsInstanceValid(m) && m.IsVisibleInTree()));
        var desiredUpdate = visible ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (_viewport.RenderTargetUpdateMode != desiredUpdate) _viewport.RenderTargetUpdateMode = desiredUpdate;
        if (_animation != null) _animation.SpeedScale = visible ? 1 : 0;
        if (!visible) return;
        _manualPause = Math.Max(0, _manualPause - delta);
        if (AutoRotate && !Dragging && _manualPause <= 0) SetYaw(RotationYaw + (float)delta * .3f);
    }
    public override void _ExitTree()
    {
        if (MirrorOf != null) PreviewOwner._mirrors.Remove(this);
        else _outfitResources.Dispose();
    }
    public static CharacterModelPreview AddSideAndMini(NativeInterfaceCanvas canvas, string miniName, Vector2 miniPosition)
    {
        var source = ClassicInterfaceAssets.Get("character");
        Vector2 ratio = source.Texture.GetSize() / source.NativeSize; Rect2 region = new(174, 35, 154, 126);
        var texture = new AtlasTexture { Atlas = source.Texture, Region = new(region.Position * ratio, region.Size * ratio), FilterClip = true };
        var frame = new NinePatchRect { Name = "LargeCharacterFrame", Texture = texture, Position = new(648, 7), Size = new Vector2(204, 466) * ratio, Scale = Vector2.One / ratio,
            PatchMarginLeft = (int)(8 * ratio.X), PatchMarginRight = (int)(8 * ratio.X), PatchMarginTop = (int)(8 * ratio.Y), PatchMarginBottom = (int)(8 * ratio.Y),
            MouseFilter = MouseFilterEnum.Ignore, TextureFilter = TextureFilterEnum.Nearest };
        frame.SetMeta("asset_id", source.StableId); frame.Hide(); canvas.AddChild(frame);
        var large = new CharacterModelPreview { Name = "LargeCharacterPreview", Position = new(657, 17), Size = new(186, 429), AutoRotate = true, Visible = false };
        canvas.AddChild(large);
        var hint = canvas.Label("CharacterRotationHint", "Arraste para girar", new(658, 451, 184, 13)); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Hide();
        var mini = new CharacterModelPreview { Name = miniName, Position = miniPosition, Size = new(66, 145), MirrorOf = large };
        canvas.AddChild(mini); mini.TooltipText = "Clique para ampliar ou recolher. Arraste para girar.";
        Vector2I compactPosition = default;
        Vector2I compactSize = default;
        mini.Clicked += () =>
        {
            bool expanded = !large.Visible; var window = canvas.GetWindow();
            if (expanded) { compactPosition = window.Position; compactSize = window.Size; }
            float scale = canvas.Scale.Y; Vector2 viewport = window.GetTree().Root.GetVisibleRect().Size;
            Vector2 logical = new(expanded ? 860 : 640, 480);
            scale = Math.Min(scale, Math.Min(viewport.X * .94f / logical.X, viewport.Y * .94f / logical.Y));
            large.Visible = frame.Visible = hint.Visible = expanded;
            canvas.SetLogicalSize(logical); window.Size = expanded ? new((int)(logical.X * scale), (int)(logical.Y * scale)) : compactSize;
            Vector2 target = expanded ? window.Position : compactPosition;
            window.Position = new((int)Math.Clamp(target.X, 8, Math.Max(8, viewport.X - window.Size.X - 8)),
                (int)Math.Clamp(target.Y, 8, Math.Max(8, viewport.Y - window.Size.Y - 8)));
            canvas.FitWindow();
        };
        return mini;
    }
}
