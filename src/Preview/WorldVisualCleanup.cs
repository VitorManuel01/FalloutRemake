using System;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private StandardMaterial3D? _subtleExitMaterial;

    private static void SuppressVisualLayerSafely(VisualInstance3D visual)
    {
        if (visual.Layers == 0 && !visual.Visible) return;
        // Godot 4.7.x (issue #121989): zeroing Layers while inside the scenario near Light3D nodes can leave stale
        // light->geometry pairings in RendererSceneCull. Detach first while Layers != 0, then reattach at same index.
        Node? parent = visual.GetParent();
        if (parent != null && visual.IsInsideTree() && visual.Layers != 0)
        {
            int idx = visual.GetIndex();
            parent.RemoveChild(visual);
            visual.Layers = 0;
            visual.Hide();
            parent.AddChild(visual);
            parent.MoveChild(visual, idx);
            return;
        }
        visual.Layers = 0;
        visual.Hide();
    }

    /// <summary>Suppress presentation helpers only; source bodies, picking shapes and traversal data stay intact.</summary>
    private void ApplyWorldVisualCleanup()
    {
        if (_layout == null) return;
        foreach (Node child in _world.GetChildren())
        {
            if (child is Label3D { Text: "ENTRADA" } caption) caption.Hide();
            // The entry beacon predates named helpers. Its exact primitive distinguishes it from source objects,
            // whose meshes are children of a StaticBody3D, and from the selection ring (radius .72).
            if (child is MeshInstance3D { Mesh: CylinderMesh cylinder } beacon
                && Math.Abs(cylinder.TopRadius - .63f) < .0001f && Math.Abs(cylinder.Height - .15f) < .0001f)
            {
                beacon.SetMeta("presentation_helper", "entry");
                SuppressVisualLayerSafely(beacon);
            }
        }
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (!_bodies.TryGetValue(obj.Source.Key, out var body) || body.GetChild(0) is not MeshInstance3D mesh) continue;
            // These brown cylinders are generated inspection stand-ins, never imported art. Keep all real prop,
            // Nature, wall and actor hierarchies, including fallback container visuals, untouched.
            bool brownStandIn = obj.Kind == PreviewKind.Scenery && EntityPresentation.Role(obj.Source) == EntityVisualRole.Original
                && mesh.Mesh is CylinderMesh;
            bool replacedDoorStandIn = obj.Kind == PreviewKind.Door && (_kitDoors.ContainsKey(obj.Source.Key) || _klamathDoors.ContainsKey(obj.Source.Key));
            bool technicalMarker = obj.Kind == PreviewKind.Marker && mesh.Mesh is CylinderMesh;
            if (brownStandIn || replacedDoorStandIn || technicalMarker)
            {
                mesh.SetMeta("presentation_helper_hidden", true);
                SuppressVisualLayerSafely(mesh);
            }
            if (obj.Kind != PreviewKind.Exit) continue;
            _subtleExitMaterial ??= _resources.Own(new StandardMaterial3D
            {
                AlbedoColor = new Color(.26f, .38f, .40f, .12f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                EmissionEnabled = false,
                NoDepthTest = false,
                Roughness = 1
            });
            mesh.MaterialOverride = _subtleExitMaterial;
            mesh.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
            mesh.Scale = new Vector3(1, .15f, 1);
            mesh.Position = new Vector3(0, -.03f, 0);
        }
        RefreshWorldVisualCleanup();
    }

    private static void RestoreVisualLayerSafely(VisualInstance3D visual)
    {
        if (visual.Layers == 1 && visual.Visible) return;
        Node? parent = visual.GetParent();
        if (parent != null && visual.IsInsideTree() && visual.Layers == 0)
        {
            int idx = visual.GetIndex();
            parent.RemoveChild(visual);
            visual.Layers = 1;
            visual.Show();
            parent.AddChild(visual);
            parent.MoveChild(visual, idx);
            return;
        }
        visual.Layers = 1;
        visual.Show();
    }

    /// <summary>
    /// Yellow directional selection circle &amp; facing arrow appear ONLY in Inspector Mode when an object is selected;
    /// normal gameplay remains 100% clean without debug gizmos.
    /// </summary>
    private void RefreshWorldVisualCleanup()
    {
        bool showInspectorGizmo = _hud.InspectionVisible && _selected != null && !InspectorOpen;
        if (_highlight != null)
        {
            if (showInspectorGizmo) RestoreVisualLayerSafely(_highlight);
            else SuppressVisualLayerSafely(_highlight);
        }
        if (_arrow != null)
        {
            if (showInspectorGizmo) RestoreVisualLayerSafely(_arrow);
            else SuppressVisualLayerSafely(_arrow);
        }
        // Movement has one red ground cursor, including when its target is a doorway, container or exit.
        if (_walkMode && _hoverTargetMaterial != null && _hoverTarget?.Visible == true)
            _hoverTargetMaterial.AlbedoColor = new Color(_hoverStatus is RouteStatus.Blocked or RouteStatus.Unreachable ? "a3261d" : "e8402f");
    }

    private void CheckWorldVisualCleanup()
    {
        byte[] before = CheckpointFile.Encode(_campaign!.Capture(_mapCatalog!.Source.Sha256));
        var navigation = _navigation;
        int? hex = _walker?.CurrentHex;
        var objects = _layout!.Objects.ToDictionary(obj => obj.Source.Key);
        var sources = _bodies.Select(pair => (Key: pair.Key, Body: pair.Value, Layers: pair.Value.CollisionLayer,
            Transform: pair.Value.Transform, Shapes: pair.Value.FindChildren("*", nameof(CollisionShape3D), true, false)
                .OfType<CollisionShape3D>().Select(shape => (Node: shape, shape.Shape, shape.Transform, shape.Disabled)).ToArray())).ToArray();
        ApplyWorldVisualCleanup();
        if (_lookup.Count != _layout!.Objects.Length || _bodies.Count != sources.Length || _navigation != navigation || _walker?.CurrentHex != hex
            || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
            throw new InvalidDataException("Removing presentation helpers changed source identities, traversal or checkpoint state.");
        foreach (var source in sources)
        {
            if (!_bodies.TryGetValue(source.Key, out var body) || body != source.Body || body.CollisionLayer != source.Layers || body.Transform != source.Transform
                || source.Shapes.Any(shape => shape.Node.Shape != shape.Shape || shape.Node.Transform != shape.Transform || shape.Node.Disabled != shape.Disabled))
                throw new InvalidDataException("Visual cleanup changed a source body or its picking shapes: " + source.Key);
            var obj = objects[source.Key];
            var mesh = body.GetChild<MeshInstance3D>(0);
            if (mesh.HasMeta("presentation_helper_hidden") && (mesh.Visible || mesh.Layers != 0))
                throw new InvalidDataException("A generated inspection stand-in is still rendered: " + source.Key);
            if (obj.Kind == PreviewKind.Exit && mesh.MaterialOverride is not StandardMaterial3D { EmissionEnabled: false, AlbedoColor.A: <= .15f })
                throw new InvalidDataException("An exit marker remains bright or opaque.");
        }
        if (_world.GetChildren().OfType<Label3D>().Any(label => label.Text == "ENTRADA" && label.Visible)
            || _world.GetChildren().OfType<MeshInstance3D>().Any(mesh => mesh.HasMeta("presentation_helper") && mesh.Visible)
            || ((!_hud.InspectionVisible || _selected == null) && (_highlight is not { Visible: false, Layers: 0 } || _arrow is not { Visible: false, Layers: 0 })))
            throw new InvalidDataException("Entry beacon or yellow selection helpers remain visible.");
        GD.Print("WORLD_VISUAL_CLEANUP_OK: entry beacon/caption, brown scenery stand-ins and yellow selection helpers suppressed; exits alpha <= .15 without emission; source bodies, collision shapes, navigation and checkpoint unchanged.");
    }
}
