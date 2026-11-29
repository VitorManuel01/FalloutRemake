using System;
using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>One FO4 model in a gore set: its offset (FO4 units, set frame, Y up), its rotation (degrees, X then Y then
/// Z) and a size factor. The piece is laid so that its lowest point rests at the offset's height, centred on it.</summary>
public sealed record Fo4GorePart(string Asset, double X, double Y, double Z, double RotX = 0, double RotY = 0, double RotZ = 0, double Size = 1);

/// <summary>A FO4 blood decal (Textures\Decals, projected straight down): its offset in metres in the set frame, the
/// height it is projected from, its width in metres and its turn (radians).</summary>
public sealed record Fo4BloodDecal(string Texture, double X, double Z, double Width, double Yaw = 0, double Height = 0);

/// <summary>A gore set: FO4 models and FO4 blood decals placed together, at <see cref="MetresPerUnit"/>.</summary>
public sealed record Fo4GoreSet(string Name, double MetresPerUnit, IReadOnlyList<Fo4GorePart> Parts, IReadOnlyList<Fo4BloodDecal> Blood);

/// <summary>
/// Klamath's slaughterhouse and corpses built from Fallout 4's own gore and set dressing (converted from
/// Fallout4 - Meshes.ba2 by the FalloutAssetPipeline into Assets/Props/Fo4Gore) and FO4's blood decal textures
/// (Textures\Decals\BloodSmear*, Blood_Splatter_Drip*, in Assets/Effects/Fo4Blood). FO4 draws blood as decals, not
/// meshes, so the old modelled blood pools, tube entrails and ribs are gone. Presentation only.
/// </summary>
public static class Fo4GoreCatalog
{
    public const string GoreDir = "res://Assets/Props/Fo4Gore/";
    public const string BloodDir = "res://Assets/Effects/Fo4Blood/";
    /// <summary>FO4 units to metres: the FO4 human's scale in this scene, and the live brahmin's for brahmin remains.</summary>
    public const double HumanMetresPerUnit = 0.0128, BrahminMetresPerUnit = 0.0115;

    public static string Asset(string name) => GoreDir + name + ".glb";
    public static string BloodTexture(string name) => BloodDir + name + "_d.dds";

    public static readonly IReadOnlyList<string> BloodTextures = new[]
    {
        "BloodSmear01", "BloodSmear02", "BloodSmear03", "BloodSmear04",
        "Blood_Splatter_Drip01", "Blood_Splatter_Drip02", "Blood_Splatter_Drip03", "Blood_Splatter_Drip04",
        "Blood_Splatter_Drip05", "Blood_Splatter_Drip06", "Blood_Splatter_Drip07", "Blood_Splatter_Drip08",
    };

    public static readonly Fo4GoreSet BrahminCarcass = new("BrahminCarcass", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminCorpse01"), 0, 0, 0) },
        new[] { new Fo4BloodDecal("BloodSmear01", 0, 0.1, 2.4, 0.4), new Fo4BloodDecal("Blood_Splatter_Drip03", 0.7, 0.35, 1.1, 1.9) });

    /// <summary>
    /// A blasted brahmin scattered on the floor: FO4's butcher cuts, a brahmin skull and the top of another laid flat and
    /// turned every way, in a wide splash of blood (FO4's rib cage and spine set dressing is human, so it is not used). FO4's own exploded-brahmin gibs are hide flaps made to fly with physics (flat beige
    /// squares at rest), FO4's bloodworm-sucked corpse stands upright, and Witch's Debris swaps the brahmin head for a
    /// human one, so none of them is used.
    /// </summary>
    public static readonly Fo4GoreSet BrahminExploded = new("BrahminExploded", HumanMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("ButcherMeat03_NoHook"), 0, 0, 0, RotX: 90, RotY: 20),
            new Fo4GorePart(Asset("ButcherMeat03_NoHook"), 62, 0, 38, RotX: 90, RotY: 130),
            new Fo4GorePart(Asset("ButcherMeat02_NoHook"), -58, 0, 45, RotX: 90, RotY: 35),
            new Fo4GorePart(Asset("ButcherMeat01_NoHook"), 30, 0, -70, RotX: 90, RotY: 250),
            new Fo4GorePart(Asset("ButcherMeat02_NoHook"), -80, 0, -35, RotX: 90, RotY: 300, Size: 0.8),
            new Fo4GorePart(Asset("BrahminCranium"), 95, 0, -20, RotY: 75),
            new Fo4GorePart(Asset("BrahminSkull"), -25, 0, 95, RotY: 200),
        },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip01", 0, 0, 2.6, 0.2), new Fo4BloodDecal("Blood_Splatter_Drip04", 1.0, 0.6, 1.4, 2.4),
            new Fo4BloodDecal("BloodSmear03", -0.9, 0.5, 1.6, 1.0), new Fo4BloodDecal("Blood_Splatter_Drip06", 0.2, -1.0, 1.1, 4.0),
        });

    /// <summary>A pig rat's remains: FO4's mole rat carcass, the nearest FO4 kin.</summary>
    public static readonly Fo4GoreSet PigRatCarcass = new("PigRatCarcass", HumanMetresPerUnit,
        new[] { new Fo4GorePart(Asset("CorpseMolerat01"), 0, 0, 0, Size: 1.25) },
        new[] { new Fo4BloodDecal("BloodSmear04", 0, 0, 1.5, 0.8), new Fo4BloodDecal("Blood_Splatter_Drip06", 0.5, -0.3, 0.8, 2.0) });

    /// <summary>bone05.frm: a picked brahmin — FO4's brahmin skull and the top of another (FO4 has no other brahmin
    /// bones; its rib cages and spines are human).</summary>
    public static readonly Fo4GoreSet BoneHeap = new("BoneHeap", HumanMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("BrahminSkull"), 0, 0, 0, RotY: 30),
            new Fo4GorePart(Asset("BrahminCranium"), 42, 0, 30, RotY: -60),
        },
        new[] { new Fo4BloodDecal("Blood_Splatter_Drip07", 0, 0, 1.2, 0.6) });

    /// <summary>table7.frm: FO4's large industrial metal table with its butcher's cuts laid across it.</summary>
    public static readonly Fo4GoreSet ButcherTable = new("ButcherTable", HumanMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("IndustrialMetalTableLarge01"), 0, 0, 0),
            // FO4's cuts hang from hooks (along −Y); the two straightest lie flat across the table, centred on their spots.
            new Fo4GorePart(Asset("ButcherMeat03_NoHook"), -25, 56, 0, RotX: 90, RotY: 75),
            new Fo4GorePart(Asset("ButcherMeat02_NoHook"), 25, 56, 5, RotX: 90, RotY: 100),
        },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip02", 0, 0, 1.3, 0.5, Height: 56 * HumanMetresPerUnit),
            new Fo4BloodDecal("BloodSmear01", 0.3, 0.45, 1.5, 2.2),
        });

    /// <summary>barrel04/05.frm: FO4's metal drum, blood splashed over its lid and run down to the floor.</summary>
    public static readonly Fo4GoreSet BloodBarrel = new("BloodBarrel", HumanMetresPerUnit,
        new[] { new Fo4GorePart(Asset("MetalBarrel01"), 0, 0, 0) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0, 0, 0.7, 0.9, Height: 77 * HumanMetresPerUnit),
            new Fo4BloodDecal("Blood_Splatter_Drip05", 0.35, 0.25, 0.9, 2.6),
        });

    /// <summary>Blood alone, for a corpse that keeps its own 3D body (geckos, dogs, the Enclave soldiers).</summary>
    public static Fo4GoreSet BloodOnly(int variant, double width) => new($"Blood{variant}", HumanMetresPerUnit, Array.Empty<Fo4GorePart>(),
        new[]
        {
            new Fo4BloodDecal(BloodTextures[(variant & 0x7FFFFFFF) % 4], 0, 0, width, variant * 0.7),
            new Fo4BloodDecal(BloodTextures[4 + (variant & 0x7FFFFFFF) % 8], width * 0.3, -width * 0.2, width * 0.5, variant * 1.3),
        });

    public static IEnumerable<Fo4GoreSet> All => new[] { BrahminCarcass, BrahminExploded, PigRatCarcass, BoneHeap, ButcherTable, BloodBarrel };

    public static Fo4GoreSet? ByName(string? name) => name == null ? null : All.FirstOrDefault(s => s.Name == name);
}
