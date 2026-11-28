using System.Collections.Generic;
using System.Linq;

namespace FalloutRemake.Geometry;

/// <summary>Which rig a Klamath creature's model uses: its clip names follow the source it was exported from.</summary>
public enum KlamathCreatureRig
{
    /// <summary>tools/Export-KlamathCreaturePack.py (rodents and robots): Idle, IdleCombat, WalkForward, RunForward, Attack1-3,
    /// Hit_React, Death1-2.</summary>
    CreaturePack,
    /// <summary>The Brahmin model (Assets/Creatures/Brahmin.glb) at another scale.</summary>
    Brahmin,
    /// <summary>The static Pig Rat (Assets/Klamath/Downtown/Creatures/PigRat.glb): no skin, it falls on its back when it dies.</summary>
    StaticPigRat
}

/// <summary>A Klamath creature's 3D model: hex units per model unit and the body's height in hexes.</summary>
public sealed record KlamathCreatureSpec(int Pid, string Name, string ModelPath, KlamathCreatureRig Rig, float Scale, float Height);

/// <summary>
/// 3D models of the non-human creatures in the KLA-001 maps (presentation only: PIDs, FIDs and scripts stay as they are).
/// The roster comes from <c>--klamath-report</c> on the RPU: Downtown (9), Mall (10), Rat Caves (11), Toxic Caves (12),
/// Trapping Caves (13), Grazing (14) and Canyon (48). The creatures already mapped in the preview (Radscorpion, Dog,
/// Brahmin, the geckos and the Pig Rat) keep their models; this catalog adds the rest.
/// </summary>
public static class KlamathCreatureCatalog
{
    public const string CreatureDir = "res://Assets/Creatures/";

    public const int RatPid = 0x0100000B;          // Mall 16, Rat Caves 34, Toxic Caves 1 (zclrat)
    public const int MoleRatPid = 0x0100006E;      // Rat Caves 2 (zclrat)
    public const int ToughPigRatPid = 0x01000071;  // Rat Caves 4 (zclrat)
    public const int WeakBrahminPid = 0x01000072;  // Downtown 1 (kcdunbra), Grazing 4 (kcbrahmn)
    public const int KeengRaatPid = 0x01000135;    // Rat Caves 1 (kcratgod)
    public const int RepairBotPid = 0x01000049;    // Rat Caves 1, no script
    public const int SentryBotPid = 0x0100004E;    // Toxic Caves 1 (kcwupass)
    public const int MrHandyPid = 0x010000AC;      // Canyon 1 (kcrob)
    public const int ChildMalePid = 0x01000034;    // Downtown 3, Mall 2 (kchild)
    public const int ChildFemalePid = 0x01000035;  // Downtown 3, Mall 2 (kchild)
    public const int EnclavePersonPid = 0x01000123;     // Canyon 1 body, no script (art hanpwr)
    public const int EnclaveArmoredPid = 0x01000124;    // Canyon 1 body, no script (art hanpwr)

    public const string RatModel = CreatureDir + "KlamathRat.glb";
    public const string MoleRatModel = CreatureDir + "KlamathMoleRat.glb";
    public const string KeengRaatModel = CreatureDir + "KlamathKeengRaat.glb";
    public const string MrHandyModel = CreatureDir + "KlamathMrHandy.glb";
    public const string SentryBotModel = CreatureDir + "KlamathSentryBot.glb";
    public const string RepairBotModel = CreatureDir + "KlamathRepairBot.glb";
    public const string ChildMaleModel = CreatureDir + "KlamathChildMale.glb";
    public const string ChildFemaleModel = CreatureDir + "KlamathChildFemale.glb";
    public const string EnclavePowerArmorModel = CreatureDir + "KlamathEnclavePowerArmor.glb";
    public const string BrahminModel = CreatureDir + "Brahmin.glb";
    public const string PigRatModel = KlamathSceneryCatalog.CreaturesDir + "PigRat.glb";

    // Sizes against the original's sprites: a rat is about half a hex long, a mole rat close to a hex and Keeng Ra'at,
    // the giant mole rat, near one and a half. The FO4 rodents are 123-131 model units long.
    public static readonly IReadOnlyList<KlamathCreatureSpec> Creatures = new KlamathCreatureSpec[]
    {
        new(RatPid, "Rat", RatModel, KlamathCreatureRig.CreaturePack, .0045f, .45f),
        new(MoleRatPid, "Mole Rat", MoleRatModel, KlamathCreatureRig.CreaturePack, .0064f, .7f),
        new(KeengRaatPid, "Keeng Ra'at", KeengRaatModel, KlamathCreatureRig.CreaturePack, .0108f, 1.1f),
        new(WeakBrahminPid, "Weak Brahmin", BrahminModel, KlamathCreatureRig.Brahmin, .0098f, 1.35f),
        new(ToughPigRatPid, "Tough Pig Rat", PigRatModel, KlamathCreatureRig.StaticPigRat, 1f, .8f),
        // FO4 robots on their own skeletons: Mr. Handy (robot, about 103 units tall), the Sentry Bot (createabot, 133) at
        // about a human's height, and the Repair Bot as a Protectron (180 units) shrunk below a human.
        new(MrHandyPid, "Weak Mr. Handy", MrHandyModel, KlamathCreatureRig.CreaturePack, .0125f, 1.35f),
        new(SentryBotPid, "Sentry Bot Mk II", SentryBotModel, KlamathCreatureRig.CreaturePack, .0135f, 1.8f),
        new(RepairBotPid, "Repair Bot", RepairBotModel, KlamathCreatureRig.CreaturePack, .0075f, 1.35f),
        // The children (art nachld): FO4 child head, hands, kid outfit and hair on the human skeleton (134 units with the
        // hair), about two thirds of an adult's height.
        new(ChildMalePid, "Child (Male)", ChildMaleModel, KlamathCreatureRig.CreaturePack, .0087f, 1.2f),
        new(ChildFemalePid, "Child (Female)", ChildFemaleModel, KlamathCreatureRig.CreaturePack, .0087f, 1.2f),
        // The two Enclave bodies in the Canyon wear advanced power armor (art hanpwr): the plain classic APA (F34 CAPA, no
        // Tesla or other mods) on the FO4 power armor frame and skeleton (about 159 units), a little taller than a human.
        new(EnclavePersonPid, "Person", EnclavePowerArmorModel, KlamathCreatureRig.CreaturePack, .0128f, 2.05f),
        new(EnclaveArmoredPid, "Person in strange type of armor", EnclavePowerArmorModel, KlamathCreatureRig.CreaturePack, .0128f, 2.05f),
    };

    public static KlamathCreatureSpec? For(int pid) => Creatures.FirstOrDefault(c => c.Pid == pid);
}
