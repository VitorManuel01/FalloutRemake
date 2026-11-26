using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Isolated, read-only 3D container/prop preview for the loot transfer window.
/// Mirrors <see cref="CharacterModelPreview"/>'s SubViewport quality, orthographic framing,
/// gentle auto-rotation, and horizontal mouse-drag inspection without touching live world nodes.
/// </summary>
public partial class ContainerModelPreview : Control
{
    public bool AutoRotate { get; set; } = true;
    private float _rotationYaw;
    private bool _dragging;
    private double _manualPause;
    private bool _pointerDown;
    private float _dragDistance;
    private string? _modelPath;
    private Node3D? _model;
    private Node3D _pivot = null!;
    private SubViewport _viewport = null!;
    private Camera3D _camera = null!;
    private TextureRect _image = null!;

    public string? ModelSource => _modelPath;
    public bool HasModel => _model != null && IsInstanceValid(_model);
    public float RotationYaw => _rotationYaw;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        FocusMode = FocusModeEnum.All;
        ClipContents = true;
        MouseDefaultCursorShape = CursorShape.Drag;
        TooltipText = "Arraste para a esquerda ou direita para girar o recipiente.";

        _pivot = new Node3D { Name = "ContainerPreviewRotation" };
        Vector2I vpSize = new(Math.Max(1, (int)Size.X * 2), Math.Max(1, (int)Size.Y * 2));
        _viewport = new SubViewport
        {
            Name = "ContainerModelViewport",
            OwnWorld3D = true,
            Size = vpSize,
            Msaa3D = Viewport.Msaa.Msaa2X,
            GuiDisableInput = true,
            PhysicsObjectPicking = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible
        };
        AddChild(_viewport);
        _viewport.AddChild(_pivot);

        _image = new TextureRect
        {
            Name = "ContainerModelImage",
            Texture = _viewport.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore,
            Size = Size
        };
        AddChild(_image);
        Resized += () =>
        {
            _image.Size = Size;
            _viewport.Size = new(Math.Max(1, (int)Size.X * 2), Math.Max(1, (int)Size.Y * 2));
        };

        _viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color("040a03"),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color("fff6e8"),
                AmbientLightEnergy = 0.85f
            }
        });
        _viewport.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-40, -32, 0),
            LightColor = new Color("fff3df"),
            LightEnergy = 1.25f
        });
        _viewport.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new(-18, 145, 0),
            LightColor = new Color("c8d8e8"),
            LightEnergy = 0.35f
        });
        _camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Near = 0.01f,
            Far = 50f,
            Current = true
        };
        _viewport.AddChild(_camera);

        GuiInput += HandleDrag;
        FocusExited += () => { _dragging = false; _pointerDown = false; };
    }

    public bool SetModel(PackedScene? scene, string? sourcePath, float initialYawRadians = 0f, string? poseClipAtEnd = null)
    {
        if (scene == null || string.IsNullOrWhiteSpace(sourcePath))
        {
            ClearModel();
            return false;
        }
        if (_modelPath == sourcePath && _model != null && IsInstanceValid(_model))
            return true;

        ClearModel();
        Node3D instance;
        try
        {
            instance = scene.Instantiate<Node3D>();
        }
        catch (Exception error)
        {
            GD.Print($"CONTAINER_MODEL_PREVIEW_ERROR: {sourcePath} · {error.Message}");
            return false;
        }

        _modelPath = sourcePath;
        _model = instance;
        _pivot.AddChild(instance);

        if (!string.IsNullOrEmpty(poseClipAtEnd))
        {
            AnimationPlayer? anim = instance.FindChildren("*", nameof(AnimationPlayer), true, false)
                .OfType<AnimationPlayer>()
                .FirstOrDefault(p => p.HasAnimation(poseClipAtEnd));
            if (anim != null)
            {
                anim.Play(poseClipAtEnd);
                anim.Seek(anim.GetAnimation(poseClipAtEnd).Length, true);
                anim.Pause();
            }
        }

        // Normalize into unit-ish space and center around the origin so rotation spins around the container's axis.
        if (!CenterAndFitModel(instance))
        {
            ClearModel();
            return false;
        }

        SetYaw(initialYawRadians);
        SetMeta("model_source", sourcePath);
        _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        return true;
    }

    public void ClearModel()
    {
        if (_model != null)
        {
            if (IsInstanceValid(_model))
            {
                _pivot.RemoveChild(_model);
                _model.QueueFree();
            }
            _model = null;
        }
        _modelPath = null;
        if (HasMeta("model_source")) RemoveMeta("model_source");
    }

    private bool CenterAndFitModel(Node3D model)
    {
        var bounds = ComputeLocalBounds(model);
        if (!bounds.HasValue) return false;
        Aabb box = bounds.Value;
        Vector3 size = box.Size;
        float maxDim = MathF.Max(0.001f, MathF.Max(size.X, MathF.Max(size.Y, size.Z)));
        // Normalize visual scale to ~1.0m max dimension so camera clipping & ortho zoom stay stable across FO4/meter/kit units.
        float normScale = 1.0f / maxDim;
        Vector3 center = box.GetCenter();
        model.Scale = Vector3.One * normScale;
        model.Position = -center * normScale;

        Vector3 normSize = size * normScale;
        float aspect = Size.Y > 1f ? Size.X / Size.Y : 64f / 98f;
        // Fit both the horizontal rotating bounding cylinder and vertical height with generous margin inside the narrow 64x98 slot.
        float horizDia = MathF.Sqrt(normSize.X * normSize.X + normSize.Z * normSize.Z);
        float pitchRad = Mathf.DegToRad(24f);
        float projectedHeight = normSize.Y * MathF.Cos(pitchRad) + horizDia * MathF.Sin(pitchRad);
        float neededForHeight = projectedHeight * 1.24f;
        float neededForWidth = (horizDia * 1.24f) / MathF.Max(0.35f, aspect);
        _camera.Size = MathF.Max(neededForHeight, neededForWidth);

        float dist = 4.2f;
        _camera.Position = new Vector3(0f, dist * MathF.Sin(pitchRad), dist * MathF.Cos(pitchRad));
        _camera.LookAt(Vector3.Zero, Vector3.Up);
        return true;
    }

    private static Aabb? ComputeLocalBounds(Node3D root)
    {
        bool any = false;
        Vector3 min = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 max = -min;
        void Visit(Node node, Transform3D parent)
        {
            Transform3D tf = node is Node3D n ? parent * n.Transform : parent;
            if (node is MeshInstance3D { Mesh: { } mesh, Visible: true })
            {
                Aabb b = mesh.GetAabb();
                for (int i = 0; i < 8; i++)
                {
                    Vector3 pt = tf * b.GetEndpoint(i);
                    if (!pt.IsFinite()) continue;
                    min = min.Min(pt);
                    max = max.Max(pt);
                    any = true;
                }
            }
            foreach (Node child in node.GetChildren()) Visit(child, tf);
        }
        Visit(root, Transform3D.Identity);
        if (!any || !min.IsFinite() || !max.IsFinite() || (max - min).Length() <= 1e-4f) return null;
        return new Aabb(min, max - min);
    }

    public void SetYaw(float radians)
    {
        _rotationYaw = Mathf.Wrap(radians, -Mathf.Pi, Mathf.Pi);
        if (_pivot != null && IsInstanceValid(_pivot))
            _pivot.Rotation = new Vector3(0f, _rotationYaw, 0f);
    }

    private void HandleDrag(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            if (button.Pressed) { GrabFocus(); _dragDistance = 0f; }
            _pointerDown = button.Pressed;
            _dragging = button.Pressed;
            _manualPause = 2.0;
            AcceptEvent();
        }
        else if (input is InputEventMouseMotion motion && _dragging)
        {
            _dragDistance += motion.Relative.Length();
            SetYaw(_rotationYaw + motion.Relative.X * 0.018f);
            _manualPause = 2.0;
            AcceptEvent();
        }
    }

    public override void _Input(InputEvent input)
    {
        if (_dragging && input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false })
            _dragging = false;
    }

    public override void _Process(double delta)
    {
        bool visible = HasModel && GetWindow().Visible && IsVisibleInTree();
        var desiredUpdate = visible ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (_viewport.RenderTargetUpdateMode != desiredUpdate)
            _viewport.RenderTargetUpdateMode = desiredUpdate;
        if (!visible) return;
        _manualPause = Math.Max(0.0, _manualPause - delta);
        if (AutoRotate && !_dragging && _manualPause <= 0.0)
            SetYaw(_rotationYaw + (float)delta * 0.35f);
    }
}
