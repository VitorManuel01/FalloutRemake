using System;
using System.Collections.Generic;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Places <see cref="Fo4GoreCatalog"/> sets: FO4 gore and set-dressing models laid on the ground (each piece rests its
/// lowest point at its set height) and FO4 blood decals projected straight down onto whatever lies under them.
/// Presentation only.
/// </summary>
public partial class TemplePreview
{
    private readonly Dictionary<string, Texture2D?> _fo4BloodTextures = new(StringComparer.Ordinal);
    private int _fo4GorePieces, _fo4BloodDecals;

    private Texture2D? Fo4BloodTexture(string name)
    {
        if (_fo4BloodTextures.TryGetValue(name, out Texture2D? cached)) return cached;
        string path = Fo4GoreCatalog.BloodTexture(name);
        Texture2D? texture = ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : null;
        if (texture == null) GD.PushWarning($"FO4 blood decal missing: {path}");
        return _fo4BloodTextures[name] = texture;
    }

    /// <summary>
    /// Lays a gore set at <paramref name="ground"/> turned by <paramref name="yaw"/>: its models go to
    /// <paramref name="batches"/> (shared multimeshes) or, without them, under <paramref name="parent"/>; its decals under
    /// <paramref name="parent"/>. Returns false when a model could not be loaded.
    /// </summary>
    private bool PlaceFo4GoreSet(
        Fo4GoreSet set,
        Vector3 ground,
        float yaw,
        Node3D parent,
        Dictionary<string, List<Transform3D>>? batches,
        Action<ArroyoAsset, Transform3D>? onPlacedPart = null)
    {
        bool complete = true;
        var turn = new Basis(Vector3.Up, yaw);
        foreach (Fo4GorePart part in set.Parts)
        {
            ArroyoAsset? asset = LoadArroyoAsset(part.Asset);
            if (asset == null) { complete = false; continue; }
            float size = (float)(set.MetresPerUnit * part.Size);
            Basis pose = (new Basis(Vector3.Forward, Mathf.DegToRad((float)-part.RotZ))
                * new Basis(Vector3.Up, Mathf.DegToRad((float)part.RotY))
                * new Basis(Vector3.Right, Mathf.DegToRad((float)part.RotX))).Scaled(Vector3.One * size);
            // The piece rests its lowest point at the part's height, centred on the part's spot (FO4 origins sit at
            // hooks and pivots, not under the piece).
            Vector3 lo = new(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity), hi = -lo;
            for (int i = 0; i < 8; i++) { Vector3 c = pose * asset.Bounds.GetEndpoint(i); lo = lo.Min(c); hi = hi.Max(c); }
            Vector3 centre = (lo + hi) * 0.5f;
            var offset = new Vector3((float)(part.X * set.MetresPerUnit) - centre.X, (float)(part.Y * set.MetresPerUnit) - lo.Y,
                (float)(part.Z * set.MetresPerUnit) - centre.Z);
            var tf = new Transform3D(turn, ground) * new Transform3D(pose, offset);
            if (batches != null)
            {
                if (!batches.TryGetValue(part.Asset, out List<Transform3D>? list)) batches[part.Asset] = list = new List<Transform3D>();
                list.Add(tf);
            }
            else SpawnKlamathSingleNode(parent, $"Fo4Gore_{set.Name}_{_fo4GorePieces}", asset, tf, castShadow: true);
            onPlacedPart?.Invoke(asset, tf);
            _fo4GorePieces++;
        }
        foreach (Fo4BloodDecal blood in set.Blood)
        {
            if (Fo4BloodTexture(blood.Texture) is not { } texture) { complete = false; continue; }
            bool elevated = blood.Height > 0.01;
            // Ground blood decals project strictly along the terrain/floor [-0.26m .. +0.10m] so they NEVER wash over
            // living/dead critter backs or player legs, while elevated decals (tabletop/barrel lid) hug their top surface.
            float yCenter = elevated ? (float)blood.Height + 0.04f : -0.08f;
            float yHeight = elevated ? 0.28f : 0.36f;
            var at = ground + turn * new Vector3((float)blood.X, yCenter, (float)blood.Z);
            parent.AddChild(new Decal
            {
                Name = $"Fo4Blood_{set.Name}_{_fo4BloodDecals++}",
                Size = new Vector3((float)blood.Width, yHeight, (float)blood.Width),
                TextureAlbedo = texture,
                Position = at,
                Rotation = new Vector3(0f, yaw + (float)blood.Yaw, 0f),
                UpperFade = 0.08f,
                LowerFade = 0.18f,
                NormalFade = 0.45f,
                CullMask = 1,
            });
        }
        return complete;
    }
}
