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

    /// <summary>FID 0x013E000F (mabromro.frm, anim 0x3E): standard full dead Brahmin carcass in a heavy pool of blood.</summary>
    public static readonly Fo4GoreSet BrahminCarcass = new("BrahminCarcass", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminCorpse01"), 0, 0, 0) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.08, 3.2, 0.45),
            new Fo4BloodDecal("Blood_Splatter_Drip08", -0.32, -0.14, 2.6, 2.75),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.48, 0.24, 2.5, 1.70),
            new Fo4BloodDecal("BloodSmear02", -0.78, 0.28, 2.1, 0.90),
            new Fo4BloodDecal("Blood_Splatter_Drip06", 0.85, -0.26, 1.7, 4.10),
        });

    /// <summary>FID 0x0138000F (mabromri.frm, anim 0x38): Brahmin with its LEFT head severed lying nearby in a heavy blood pool.</summary>
    public static readonly Fo4GoreSet BrahminLeftHeadSevered = new("BrahminLeftHeadSevered", BrahminMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("BrahminBodyNoLeftHead"), 0, 0, 0),
            new Fo4GorePart(Asset("BrahminHeadSeveredL"), -104, 0, 32, RotY: 36, Size: 1.08),
        },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", -0.88, 0.22, 3.0, 0.65),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -1.16, 0.36, 2.5, 2.95),
            new Fo4BloodDecal("Blood_Splatter_Drip08", -1.26, 0.40, 2.1, 4.30),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.08, 0.08, 2.8, 1.85),
            new Fo4BloodDecal("BloodSmear02", -0.55, 0.28, 2.1, 0.35),
            new Fo4BloodDecal("Blood_Splatter_Drip06", 0.68, -0.22, 1.7, 3.40),
        });

    /// <summary>FID 0x0135000F (mabromrf.frm, anim 0x35): Brahmin with its RIGHT head severed and missing, bleeding heavily.</summary>
    public static readonly Fo4GoreSet BrahminRightHeadMissing = new("BrahminRightHeadMissing", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminBodyNoRightHead"), 0, 0, 0) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", -0.85, -0.36, 3.0, 0.90),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -0.96, -0.44, 2.5, 3.15),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.08, 0.08, 2.9, 2.10),
            new Fo4BloodDecal("BloodSmear02", -1.25, -0.58, 2.2, 0.40),
            new Fo4BloodDecal("Blood_Splatter_Drip02", 0.56, 0.28, 1.9, 4.60),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.35, 0.42, 1.6, 1.40),
        });

    /// <summary>
    /// Modular torn Brahmin remains (PID 0x02000514 · FID 0x0200051F dedbrom2.frm, plus dedbrom1/dedbrom3 in Grazing):
    /// torn ribcage torso chunk, one severed Brahmin leg, and smaller bloody meat chunks soaked in layered blood pools.
    /// </summary>
    public static readonly Fo4GoreSet BrahminTornParts = new("BrahminTornParts", BrahminMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("BrahminTorsoChunk"), 0, 0, 0, RotY: 12),
            new Fo4GorePart(Asset("BrahminLegSevered"), 62, 0, -16, RotY: -42, Size: 1.18),
            new Fo4GorePart(Asset("BrahminMeatChunkB"), -50, 0, 28, RotY: 48, Size: 0.70),
            new Fo4GorePart(Asset("ButcherMeat01_NoHook"), 42, 0, 36, RotX: 90, RotY: 132, Size: 0.52),
            new Fo4GorePart(Asset("BrahminMeatChunkB"), -22, 0, -40, RotY: 215, Size: 0.54),
        },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.9, 0.40),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.36, 0.14, 2.5, 2.20),
            new Fo4BloodDecal("Blood_Splatter_Drip08", -0.42, 0.24, 2.2, 4.10),
            new Fo4BloodDecal("BloodSmear02", 0.68, -0.24, 2.0, 1.10),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.22, -0.52, 1.7, 3.00),
        });

    /// <summary>
    /// FID 0x013B000F (mabromrl.frm, anim 0x3B): same modular torn torso + leg + smaller chunks as <see cref="BrahminTornParts"/>,
    /// plus a severed Brahmin head thrown a bit further away with a bloody smear trail and pool beneath it.
    /// </summary>
    public static readonly Fo4GoreSet BrahminExploded = new("BrahminExploded", BrahminMetresPerUnit,
        new[]
        {
            new Fo4GorePart(Asset("BrahminTorsoChunk"), 0, 0, 0, RotY: 12),
            new Fo4GorePart(Asset("BrahminLegSevered"), 62, 0, -16, RotY: -42, Size: 1.18),
            new Fo4GorePart(Asset("BrahminMeatChunkB"), -50, 0, 28, RotY: 48, Size: 0.70),
            new Fo4GorePart(Asset("ButcherMeat01_NoHook"), 42, 0, 36, RotX: 90, RotY: 132, Size: 0.52),
            new Fo4GorePart(Asset("BrahminMeatChunkB"), -22, 0, -40, RotY: 215, Size: 0.54),
            new Fo4GorePart(Asset("BrahminHeadSeveredR"), 112, 0, -64, RotY: 142, Size: 1.12),
        },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.9, 0.40),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.36, 0.14, 2.5, 2.20),
            new Fo4BloodDecal("Blood_Splatter_Drip08", -0.42, 0.24, 2.2, 4.10),
            new Fo4BloodDecal("BloodSmear02", 0.78, -0.44, 2.0, 0.55),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 1.28, -0.74, 2.2, 1.40),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 1.26, -0.72, 1.8, 3.85),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.22, -0.52, 1.7, 3.00),
        });

    /// <summary>PID 0x02000518 · FID 0x02000523 (dedbrom6.frm): severed Brahmin head alone in a generous blood pool.</summary>
    public static readonly Fo4GoreSet BrahminHeadOnly = new("BrahminHeadOnly", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminHeadSeveredR"), 0, 0, 0, RotY: 24, Size: 1.16) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.2, 0.50),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.22, 0.14, 1.8, 2.60),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.26, -0.18, 1.5, 4.10),
        });

    /// <summary>PID 0x02000517 · FID 0x02000522 (dedbrom5.frm): alternate severed Brahmin head alone in a generous blood pool.</summary>
    public static readonly Fo4GoreSet BrahminHeadOnlyAlt = new("BrahminHeadOnlyAlt", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminHeadSeveredL"), 0, 0, 0, RotY: -38, Size: 1.16) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.3, 1.25),
            new Fo4BloodDecal("Blood_Splatter_Drip02", -0.20, 0.18, 1.9, 3.45),
            new Fo4BloodDecal("BloodSmear02", 0.30, -0.16, 1.6, 0.80),
        });

    /// <summary>PID 0x02000516 · FID 0x02000521 (dedbrom4.frm): severed Brahmin leg alone in a generous blood pool.</summary>
    public static readonly Fo4GoreSet BrahminLegOnly = new("BrahminLegOnly", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BrahminLegSevered"), 0, 0, 0, RotY: 18, Size: 1.25) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.1, 0.75),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -0.18, 0.15, 1.8, 2.90),
            new Fo4BloodDecal("BloodSmear04", 0.24, -0.18, 1.6, 4.40),
        });

    /// <summary>A pig rat's remains: FO4's mole rat carcass, the nearest FO4 kin, soaked in blood.</summary>
    public static readonly Fo4GoreSet PigRatCarcass = new("PigRatCarcass", HumanMetresPerUnit,
        new[] { new Fo4GorePart(Asset("CorpseMolerat01"), 0, 0, 0, Size: 1.25) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.1, 0.80),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.38, -0.22, 1.6, 2.10),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.35, 0.25, 1.2, 4.00),
        });

    /// <summary>PID 0x02000056 · FID 0x02000024 (bone05.frm): desiccated skeletal Brahmin carcass (<c>DeadBrahmin01.glb</c>) over blood.</summary>
    public static readonly Fo4GoreSet BoneHeap = new("BoneHeap", BrahminMetresPerUnit,
        new[] { new Fo4GorePart(Asset("DeadBrahmin01"), 0, 0, 0) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.05, 2.8, 0.60),
            new Fo4BloodDecal("Blood_Splatter_Drip03", 0.42, -0.18, 2.1, 2.40),
            new Fo4BloodDecal("BloodSmear04", -0.45, 0.20, 1.9, 1.30),
        });

    /// <summary>PID 0x02000531 · FID 0x0200053C (blood09.frm) &amp; blood07.frm: <c>BonesForBlood01.glb</c> combined with rich layered blood pools.</summary>
    public static readonly Fo4GoreSet BloodWithBones = new("BloodWithBones", HumanMetresPerUnit,
        new[] { new Fo4GorePart(Asset("BonesForBlood01"), 0, 0, 0, Size: 0.78) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 2.6, 0.30),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.16, -0.12, 2.3, 2.25),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -0.24, 0.18, 2.2, 0.95),
            new Fo4BloodDecal("Blood_Splatter_Drip02", 0.46, 0.28, 1.6, 3.55),
            new Fo4BloodDecal("Blood_Splatter_Drip06", -0.44, -0.34, 1.4, 1.75),
        });

    /// <summary>table7.frm: FO4's large industrial metal table with butcher cuts and heavy slaughterhouse blood top &amp; floor.</summary>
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
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 1.5, 0.50, Height: 56 * HumanMetresPerUnit),
            new Fo4BloodDecal("Blood_Splatter_Drip02", 0.18, -0.08, 1.3, 2.40, Height: 56 * HumanMetresPerUnit),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.20, 0.35, 2.7, 1.15),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -0.38, -0.22, 2.2, 3.30),
            new Fo4BloodDecal("BloodSmear02", 0.55, 0.50, 1.9, 2.20),
        });

    /// <summary>barrel04/05.frm: FO4's metal drum, blood splashed over its lid and pooled widely on the floor.</summary>
    public static readonly Fo4GoreSet BloodBarrel = new("BloodBarrel", HumanMetresPerUnit,
        new[] { new Fo4GorePart(Asset("MetalBarrel01"), 0, 0, 0) },
        new[]
        {
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.0, 0.0, 0.85, 0.90, Height: 77 * HumanMetresPerUnit),
            new Fo4BloodDecal("Blood_Splatter_Drip08", 0.25, 0.20, 1.9, 2.60),
            new Fo4BloodDecal("Blood_Splatter_Drip03", -0.22, -0.18, 1.5, 0.70),
        });

    private static readonly string[] HeavyBloodPools =
    {
        "Blood_Splatter_Drip08", "Blood_Splatter_Drip03", "Blood_Splatter_Drip02", "BloodSmear02",
    };

    /// <summary>Generous layered crimson blood pools for ground blood splatters and corpses that keep their own 3D body.</summary>
    public static Fo4GoreSet BloodOnly(int variant, double width)
    {
        int v = variant & 0x7FFFFFFF;
        return new($"Blood{variant}", HumanMetresPerUnit, Array.Empty<Fo4GorePart>(),
            new[]
            {
                new Fo4BloodDecal(HeavyBloodPools[v % HeavyBloodPools.Length], 0.0, 0.0, width * 1.25, variant * 0.7),
                new Fo4BloodDecal("Blood_Splatter_Drip08", width * 0.14, -width * 0.10, width * 1.05, variant * 1.9 + 1.1),
                new Fo4BloodDecal(BloodTextures[4 + v % 8], -width * 0.22, width * 0.18, width * 0.85, variant * 1.3 + 2.4),
            });
    }

    public static IEnumerable<Fo4GoreSet> All => new[]
    {
        BrahminCarcass, BrahminLeftHeadSevered, BrahminRightHeadMissing,
        BrahminTornParts, BrahminExploded,
        BrahminHeadOnly, BrahminHeadOnlyAlt, BrahminLegOnly,
        PigRatCarcass, BoneHeap, BloodWithBones, ButcherTable, BloodBarrel,
    };

    public static Fo4GoreSet? ByName(string? name) => name == null ? null : All.FirstOrDefault(s => s.Name == name);
}
