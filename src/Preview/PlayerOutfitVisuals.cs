using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

public enum PlayerOutfitKind
{
    Tribal,
    Vault13Suit,
    ArmoredVault13Suit,
    StreetWarrior
}

internal sealed record CachedGarmentPart(
    string SourceName,
    Mesh Mesh,
    Skin? NamedSkin,
    Transform3D Transform,
    Material?[] SurfaceOverrides);

/// <summary>
/// Shared modular garment attachment helper so the live 3D player rig and every 3D UI portrait
/// (<see cref="CharacterModelPreview"/>) render the exact same Vault 13 Jumpsuit, Armored Vault 13 Suit,
/// Street Warrior leathers, or Tribal base outfit on the shared 144-bone <see cref="Skeleton3D"/>.
/// </summary>
internal static class PlayerOutfitVisuals
{
    public const string GarmentDirectory = "res://Assets/Characters/Garments/";

    public static string? GarmentAssetPath(PlayerOutfitKind outfit, int gender)
    {
        string suffix = gender == 1 ? "Female.glb" : "Male.glb";
        return outfit switch
        {
            PlayerOutfitKind.Vault13Suit => GarmentDirectory + "Vault13Suit_" + suffix,
            PlayerOutfitKind.ArmoredVault13Suit => GarmentDirectory + "Vault13Suit_Armored_" + suffix,
            PlayerOutfitKind.StreetWarrior => GarmentDirectory + "StreetWarrior_" + suffix,
            _ => null
        };
    }

    public static bool IsReplaceableBodyOrTribalMesh(string nodeName) =>
        nodeName.Contains("BaseMaleBody", StringComparison.OrdinalIgnoreCase)
        || nodeName.Contains("BaseFemaleBody", StringComparison.OrdinalIgnoreCase)
        || nodeName.StartsWith("Arroyo", StringComparison.OrdinalIgnoreCase);

    public static CachedGarmentPart[] ExtractGarmentParts(PackedScene? garmentScene, Func<Skin, Skin>? ownSkin = null)
    {
        if (garmentScene == null) return Array.Empty<CachedGarmentPart>();

        var parts = new List<CachedGarmentPart>();
        Node root = garmentScene.Instantiate();
        try
        {
            Skeleton3D? srcSkel = root.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            MeshInstance3D[] srcMeshes = root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().ToArray();
            foreach (MeshInstance3D src in srcMeshes)
            {
                if (src.Mesh == null) continue;
                Skin? namedSkin = null;
                if (src.Skin != null)
                {
                    var skin = new Skin();
                    namedSkin = ownSkin != null ? ownSkin(skin) : skin;
                    int count = src.Skin.GetBindCount();
                    for (int i = 0; i < count; i++)
                    {
                        string boneName = src.Skin.GetBindName(i);
                        if (string.IsNullOrEmpty(boneName) && srcSkel != null)
                        {
                            int srcBone = src.Skin.GetBindBone(i);
                            if (srcBone >= 0 && srcBone < srcSkel.GetBoneCount())
                                boneName = srcSkel.GetBoneName(srcBone);
                        }
                        if (!string.IsNullOrEmpty(boneName))
                            namedSkin.AddNamedBind(boneName, src.Skin.GetBindPose(i));
                        else
                            namedSkin.AddBind(Math.Max(0, src.Skin.GetBindBone(i)), src.Skin.GetBindPose(i));
                    }
                }
                int ovCount = src.GetSurfaceOverrideMaterialCount();
                var overrides = new Material?[ovCount];
                for (int s = 0; s < ovCount; s++)
                    overrides[s] = src.GetSurfaceOverrideMaterial(s);
                parts.Add(new CachedGarmentPart(src.Name.ToString(), src.Mesh, namedSkin, src.Transform, overrides));
            }
        }
        finally { root.Free(); }
        return parts.ToArray();
    }

    public static PlayerOutfitKind ApplyPartsToSkeleton(
        Skeleton3D skeleton,
        PlayerOutfitKind desired,
        CachedGarmentPart[] parts,
        GeometryInstance3D.ShadowCastingSetting castShadow = GeometryInstance3D.ShadowCastingSetting.On)
    {
        foreach (Node child in skeleton.GetChildren().ToArray())
        {
            if (child.Name.ToString().StartsWith("DynamicPlayerOutfit", StringComparison.Ordinal))
            {
                skeleton.RemoveChild(child);
                child.QueueFree();
            }
        }

        bool swapped = false;
        int idx = 0;
        foreach (CachedGarmentPart part in parts)
        {
            var inst = new MeshInstance3D
            {
                Name = $"DynamicPlayerOutfit_{idx++}",
                Mesh = part.Mesh,
                Skin = part.NamedSkin,
                Transform = part.Transform,
                CastShadow = castShadow
            };
            for (int s = 0; s < part.SurfaceOverrides.Length; s++)
            {
                if (part.SurfaceOverrides[s] is { } ov)
                    inst.SetSurfaceOverrideMaterial(s, ov);
            }
            skeleton.AddChild(inst);
            inst.Skeleton = new NodePath("..");
            swapped = true;
        }

        foreach (MeshInstance3D mesh in skeleton.GetChildren().OfType<MeshInstance3D>())
        {
            if (mesh.Name.ToString().StartsWith("DynamicPlayerOutfit", StringComparison.Ordinal)) continue;
            if (IsReplaceableBodyOrTribalMesh(mesh.Name.ToString()))
                mesh.Visible = !swapped;
        }

        return swapped ? desired : PlayerOutfitKind.Tribal;
    }
}
