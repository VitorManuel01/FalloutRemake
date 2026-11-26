using System;
using FalloutRemake.Import;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Live 3D world cutout rendered inside the classic Fallout 2 dialogue / barter CRT aperture (<c>hr_alltlk.png</c>, 388x200)
/// for NPCs without Talking Head art, framing the player, the conversing NPC and their surrounding environment — matching
/// original Fallout 2's iconic live world cutout in conversation and barter screens.
/// </summary>
public partial class DialogueWorldCutoutView : Control
{
    private readonly ColorRect _backdrop = new()
    {
        Name = "WorldCutoutBackdrop",
        Color = new Color("060a06"),
        MouseFilter = MouseFilterEnum.Ignore
    };
    private readonly TextureRect _image = new()
    {
        Name = "WorldCutoutImage",
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
        MouseFilter = MouseFilterEnum.Ignore
    };
    private SubViewport? _viewport;
    private Camera3D? _camera;

    public bool HasWorld { get; private set; }

    public override void _Ready()
    {
        if (Size.X <= 0 || Size.Y <= 0)
            Size = new Vector2(TalkingHeadArt.HeadViewportWidth, TalkingHeadArt.HeadViewportHeight);
        CustomMinimumSize = Size;
        ClipContents = true;
        MouseFilter = MouseFilterEnum.Ignore;

        AddChild(_backdrop);
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddChild(_image);
        _image.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        VisibilityChanged += SyncViewportActive;
        Resized += ResizeViewport;
    }

    /// <summary>
    /// Frames the shared live <paramref name="world3D"/> on the midpoint between the player and NPC
    /// using the exact isometric yaw/pitch so wall/roof cutouts around the actors stay aligned.
    /// </summary>
    public void Configure(World3D? world3D, Vector3 playerPos, Vector3 npcPos, float yaw, float pitch, uint cullMask, float? orthoSizeOverride = null, int supersample = 2)
    {
        if (world3D == null)
        {
            HasWorld = false;
            Visible = false;
            return;
        }
        EnsureViewport(world3D, supersample);
        if (_camera == null || _viewport == null) return;

        Vector3 mid = (playerPos + npcPos) * 0.5f + new Vector3(0f, 0.90f, 0f);
        float horizontalDist = new Vector2(playerPos.X - npcPos.X, playerPos.Z - npcPos.Z).Length();
        float orthoSize = orthoSizeOverride ?? Mathf.Clamp(horizontalDist * 0.85f + 4.3f, 4.7f, 8.2f);

        Vector3 camOffset = new(Mathf.Sin(yaw) * 128f, 128f * Mathf.Tan(pitch), Mathf.Cos(yaw) * 128f);
        _camera.CullMask = cullMask;
        _camera.Size = orthoSize;
        _camera.Position = mid + camOffset;
        _camera.LookAt(mid, Vector3.Up);
        _camera.Current = true;

        HasWorld = true;
        SyncViewportActive();
    }

    private void EnsureViewport(World3D world3D, int supersample)
    {
        if (_viewport != null && GodotObject.IsInstanceValid(_viewport))
        {
            _viewport.World3D = world3D;
            return;
        }
        int w = Math.Max(64, (int)(Size.X > 0 ? Size.X : TalkingHeadArt.HeadViewportWidth) * Math.Clamp(supersample, 1, 2));
        int h = Math.Max(64, (int)(Size.Y > 0 ? Size.Y : TalkingHeadArt.HeadViewportHeight) * Math.Clamp(supersample, 1, 2));
        _viewport = new SubViewport
        {
            Name = "WorldCutoutViewport",
            OwnWorld3D = false,
            World3D = world3D,
            Size = new Vector2I(w, h),
            GuiDisableInput = true,
            PhysicsObjectPicking = false,
            Msaa3D = Viewport.Msaa.Msaa2X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        _camera = new Camera3D
        {
            Name = "WorldCutoutCamera",
            Projection = Camera3D.ProjectionType.Orthogonal,
            Near = 0.1f,
            Far = 700f,
            Current = true
        };
        _viewport.AddChild(_camera);
        AddChild(_viewport);
        _image.Texture = _viewport.GetTexture();
    }

    private void ResizeViewport()
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport)) return;
        int w = Math.Max(64, (int)Size.X * 2);
        int h = Math.Max(64, (int)Size.Y * 2);
        if (_viewport.Size != new Vector2I(w, h))
            _viewport.Size = new Vector2I(w, h);
    }

    private void SyncViewportActive()
    {
        if (_viewport == null || !GodotObject.IsInstanceValid(_viewport)) return;
        _viewport.RenderTargetUpdateMode = Visible && HasWorld
            ? SubViewport.UpdateMode.Always
            : SubViewport.UpdateMode.Disabled;
    }

    public override void _ExitTree()
    {
        if (_viewport != null && GodotObject.IsInstanceValid(_viewport))
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }
}
