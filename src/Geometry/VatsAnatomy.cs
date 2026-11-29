using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Geometry;

/// <summary>A body part of a 3D (FO4) skeleton that a Fallout 2 hit location can be shown on.</summary>
public enum VatsBodySlot { Head, Eyes, Antennae, Mouth, Torso, Pelvis, Tail, ArmL, ArmR, ForeLegL, ForeLegR, HindLegL, HindLegR, LeafL, LeafR, RootL, RootR,
    /// <summary>Mr. Handy: its three hanging arms (Arm*|0, |1, |2) and the ring they hang from.</summary>
    HandyArm0, HandyArm1, HandyArm2, Ring }

/// <summary>
/// Presentation only: where each of the eight Fallout 2 hit locations sits on a creature's 3D skeleton, and what the
/// original calls it. The names follow CE hitLocationGetName: combat.msg 1000 + 10 * the critter art's alias
/// (critters.lst second field) + the location, so a radscorpion's "left arm" is its tail and an ant's "eyes" its
/// feelers. The rules (odds, AP, criticals) stay in <see cref="CombatSession"/>; nothing here changes them.
/// </summary>
public static class VatsAnatomy
{
    public static readonly HitLocation[] Locations =
        { HitLocation.Head, HitLocation.Eyes, HitLocation.Torso, HitLocation.Groin, HitLocation.LeftArm, HitLocation.RightArm, HitLocation.LeftLeg, HitLocation.RightLeg };

    /// <summary>CE hitLocationGetName's combat.msg row for this art alias.</summary>
    public static int MessageId(int alias, HitLocation location) => 1000 + 10 * alias + (int)location;

    /// <summary>
    /// The alias of critters.lst entry <paramref name="index"/> (the FID's low 12 bits): the number after the first
    /// comma (art.cc reads it with atoi). An entry without one yields null; the caller then keeps the generic names.
    /// </summary>
    public static int? CritterAlias(IReadOnlyList<string> critterListLines, int index)
    {
        if (index < 0 || index >= critterListLines.Count) return null;
        string[] fields = critterListLines[index].Trim().Split(',');
        return fields.Length >= 2 && int.TryParse(fields[1].Trim(), out int alias) && alias >= 0 ? alias : null;
    }

    /// <summary>The body plan an alias's names describe (combat.msg 1150/1160: hindlegs on the "arms", forelegs on the "legs").</summary>
    public static VatsBodyPlan PlanFor(int? alias) => alias switch
    {
        15 or 16 => VatsBodyPlan.QuadrupedHindFirst,
        22 or 59 => VatsBodyPlan.Scorpion,
        97 => VatsBodyPlan.Ant,
        65 => VatsBodyPlan.Plant,
        _ => VatsBodyPlan.Biped
    };

    /// <summary>
    /// As <see cref="PlanFor(int?)"/>, but a skeleton with Mr. Handy's hanging arms is drawn as Mr. Handy whatever art
    /// alias names it (combat.msg 1170s: CPU, manipulators, frame, motivators, sensors, regulator).
    /// </summary>
    public static VatsBodyPlan PlanFor(int? alias, ISet<VatsBodySlot> present) =>
        present.Contains(VatsBodySlot.HandyArm0) ? VatsBodyPlan.MrHandy : PlanFor(alias);

    /// <summary>
    /// The slots a location is drawn on, as alternatives in order: the first alternative the skeleton has any bone
    /// for is used. The last resort is the torso or pelvis, so every location the rules allow can still be picked.
    /// </summary>
    public static VatsBodySlot[][] SlotsFor(VatsBodyPlan plan, HitLocation location)
    {
        VatsBodySlot[][] Alt(params VatsBodySlot[][] alts) => alts;
        VatsBodySlot[] S(params VatsBodySlot[] s) => s;
        VatsBodySlot[][] own = (plan, location) switch
        {
            (VatsBodyPlan.QuadrupedHindFirst, HitLocation.LeftArm) => Alt(S(VatsBodySlot.HindLegL)),
            (VatsBodyPlan.QuadrupedHindFirst, HitLocation.RightArm) => Alt(S(VatsBodySlot.HindLegR)),
            (VatsBodyPlan.QuadrupedHindFirst, HitLocation.RightLeg) => Alt(S(VatsBodySlot.ForeLegR), S(VatsBodySlot.ArmR)),
            (VatsBodyPlan.QuadrupedHindFirst, HitLocation.LeftLeg) => Alt(S(VatsBodySlot.ForeLegL), S(VatsBodySlot.ArmL)),
            (VatsBodyPlan.Scorpion, HitLocation.LeftArm) => Alt(S(VatsBodySlot.Tail)),
            (VatsBodyPlan.Scorpion, HitLocation.RightArm) => Alt(S(VatsBodySlot.ArmL, VatsBodySlot.ArmR)),
            (VatsBodyPlan.Scorpion, HitLocation.RightLeg) => Alt(S(VatsBodySlot.ForeLegL, VatsBodySlot.ForeLegR)),
            (VatsBodyPlan.Scorpion, HitLocation.LeftLeg) => Alt(S(VatsBodySlot.HindLegL, VatsBodySlot.HindLegR)),
            (VatsBodyPlan.Scorpion, HitLocation.Groin) => Alt(S(VatsBodySlot.Mouth), S(VatsBodySlot.Head)),
            (VatsBodyPlan.Ant, HitLocation.LeftArm) => Alt(S(VatsBodySlot.ForeLegL)),
            (VatsBodyPlan.Ant, HitLocation.RightArm) => Alt(S(VatsBodySlot.ForeLegR)),
            (VatsBodyPlan.Ant, HitLocation.Torso) => Alt(S(VatsBodySlot.Tail), S(VatsBodySlot.Pelvis)),
            (VatsBodyPlan.Ant, HitLocation.Eyes) => Alt(S(VatsBodySlot.Antennae), S(VatsBodySlot.Head)),
            (VatsBodyPlan.Ant, HitLocation.Groin) => Alt(S(VatsBodySlot.Torso), S(VatsBodySlot.Pelvis)),
            (VatsBodyPlan.Plant, HitLocation.Head) => Alt(S(VatsBodySlot.Mouth), S(VatsBodySlot.Head)),
            (VatsBodyPlan.Plant, HitLocation.LeftArm) => Alt(S(VatsBodySlot.LeafL)),
            (VatsBodyPlan.Plant, HitLocation.RightArm) => Alt(S(VatsBodySlot.LeafR)),
            (VatsBodyPlan.Plant, HitLocation.RightLeg) => Alt(S(VatsBodySlot.RootR)),
            (VatsBodyPlan.Plant, HitLocation.LeftLeg) => Alt(S(VatsBodySlot.RootL)),
            (VatsBodyPlan.Plant, HitLocation.Eyes) => Alt(S(VatsBodySlot.Head)),
            // Mr. Handy: one visible hanging arm per manipulator (the back arm, |0, with the left one), motivators on the thruster
            // (the Pelvis-weighted jet and lower shell), the regulator on the ring, sensors on the eye stalks.
            (VatsBodyPlan.MrHandy, HitLocation.LeftArm) => Alt(S(VatsBodySlot.HandyArm0, VatsBodySlot.HandyArm1), S(VatsBodySlot.ArmL)),
            (VatsBodyPlan.MrHandy, HitLocation.RightArm) => Alt(S(VatsBodySlot.HandyArm2), S(VatsBodySlot.ArmR)),
            (VatsBodyPlan.MrHandy, HitLocation.LeftLeg or HitLocation.RightLeg) => Alt(S(VatsBodySlot.Pelvis)),
            (VatsBodyPlan.MrHandy, HitLocation.Groin) => Alt(S(VatsBodySlot.Ring), S(VatsBodySlot.Pelvis)),
            (_, HitLocation.Head) => Alt(S(VatsBodySlot.Head)),
            (_, HitLocation.Eyes) => Alt(S(VatsBodySlot.Eyes), S(VatsBodySlot.Head)),
            (_, HitLocation.Torso) => Alt(S(VatsBodySlot.Torso), S(VatsBodySlot.Pelvis)),
            (_, HitLocation.Groin) => Alt(S(VatsBodySlot.Pelvis)),
            (_, HitLocation.LeftArm) => Alt(S(VatsBodySlot.ArmL), S(VatsBodySlot.ForeLegL)),
            (_, HitLocation.RightArm) => Alt(S(VatsBodySlot.ArmR), S(VatsBodySlot.ForeLegR)),
            (_, HitLocation.RightLeg) => Alt(S(VatsBodySlot.HindLegR)),
            (_, HitLocation.LeftLeg) => Alt(S(VatsBodySlot.HindLegL)),
            _ => Alt()
        };
        var all = new List<VatsBodySlot[]>(own) { S(VatsBodySlot.Torso), S(VatsBodySlot.Pelvis) };
        return all.ToArray();
    }

    private static readonly Regex Prefix = new(@"^(Dogmeat_|Bip01 )", RegexOptions.Compiled), Instance = new(@"\|\d+$", RegexOptions.Compiled),
        HandyArm = new(@"^(Arm\d+|ArmHub\d+|ArmPalm\w*|C-ArmsTypeA1|C-ModHands)\|([012])$", RegexOptions.Compiled);
    private static readonly (VatsBodySlot Slot, Regex Pattern)[] Rules =
    {
        (VatsBodySlot.Eyes, new(@"^(Eye[LR]?|Eye_[LR]|[LR]Eye)$|^EyeArm")),
        (VatsBodySlot.Ring, new(@"^Ring(Mesh)?$")),
        (VatsBodySlot.Antennae, new(@"Antenna")),
        (VatsBodySlot.Head, new(@"^(C-)?Head$|^[LR]Head$|^HeadNod$|^Visor$|^Pitch$|^Neck0[34]$")),
        (VatsBodySlot.Mouth, new(@"^Jaw[DU][LR]?\d|^Tooth|^Orifice$|^Mouth$")),
        (VatsBodySlot.Tail, new(@"Tail")),
        (VatsBodySlot.LeafL, new(@"^LeafL")), (VatsBodySlot.LeafR, new(@"^LeafR")),
        (VatsBodySlot.RootL, new(@"^Bush01$")), (VatsBodySlot.RootR, new(@"^Bush02$")),
        (VatsBodySlot.ForeLegL, new(@"^Front_LLeg|^LLeg_(Front|Scapula)|^LLeg[12]\d$|^LFoot[12]$")),
        (VatsBodySlot.ForeLegR, new(@"^Front_RLeg|^RLeg_(Front|Scapula)|^RLeg[12]\d$|^RFoot[12]$")),
        (VatsBodySlot.HindLegL, new(@"^(Rear_|Back_|Mid_)?LLeg|^L(Upper|Middle|Lower)Leg|^LFoot|^LWheel")),
        (VatsBodySlot.HindLegR, new(@"^(Rear_|Back_|Mid_)?RLeg|^R(Upper|Middle|Lower)Leg|^RFoot|^RWheel")),
        (VatsBodySlot.ArmL, new(@"^LArm|^LClavicle|^LUpperArm|^LForearm|^LHand")),
        (VatsBodySlot.ArmR, new(@"^RArm|^RClavicle|^RUpperArm|^RForearm|^RHand")),
        (VatsBodySlot.Torso, new(@"^(Chest|Ribcage|HubSpine|Hub|Spine|Spine\d|Spine0\d|Neck0[12])$")),
        (VatsBodySlot.Pelvis, new(@"^(Pelvis|Hips|Sack|Base)$"))
    };

    /// <summary>The slot a bone names by itself (no inheritance); null for helpers that take their parent's.</summary>
    public static VatsBodySlot? Classify(string boneName)
    {
        string stripped = Prefix.Replace(boneName, "");
        // Mr. Handy's arms are one rig instanced three times; the instance number tells them apart.
        if (HandyArm.Match(stripped) is { Success: true } arm)
            return arm.Groups[2].Value switch { "0" => VatsBodySlot.HandyArm0, "1" => VatsBodySlot.HandyArm1, _ => VatsBodySlot.HandyArm2 };
        string name = Instance.Replace(stripped, "");
        foreach (var (slot, pattern) in Rules) if (pattern.IsMatch(name)) return slot;
        return null;
    }

    /// <summary>
    /// Every bone's slot: its own, else its nearest classified ancestor's (skin helpers such as Head_skin follow their
    /// bone). <paramref name="parents"/>[i] is bone i's parent index, -1 at a root.
    /// </summary>
    public static VatsBodySlot?[] SlotsOfSkeleton(IReadOnlyList<string> names, IReadOnlyList<int> parents)
    {
        var own = new VatsBodySlot?[names.Count];
        for (int i = 0; i < names.Count; i++) own[i] = Classify(names[i]);
        var result = new VatsBodySlot?[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            int b = i, guard = 0;
            while (b >= 0 && own[b] == null && guard++ < names.Count) b = parents[b];
            result[i] = b >= 0 ? own[b] : null;
        }
        return result;
    }

    /// <summary>The slots of a location this skeleton can show (the first alternative it has a named bone for).</summary>
    public static VatsBodySlot[] ResolveSlots(VatsBodyPlan plan, HitLocation location, ISet<VatsBodySlot> present)
    {
        foreach (VatsBodySlot[] alternative in SlotsFor(plan, location))
            if (Array.Exists(alternative, present.Contains)) return Array.FindAll(alternative, present.Contains);
        return Array.Empty<VatsBodySlot>();
    }

    /// <summary>The player-facing name of a location: the original's combat.msg row in Portuguese, else the generic name.</summary>
    public static string LocationName(HitLocation location, Func<int, string?>? combatMessage, int? alias)
    {
        if (alias is int a && combatMessage?.Invoke(MessageId(a, location)) is { } english && Translate(english) is { } name) return name;
        return GenericName(location);
    }

    public static string GenericName(HitLocation location) => location switch
    {
        HitLocation.Head => "Cabeça", HitLocation.Eyes => "Olhos", HitLocation.RightArm => "Braço direito", HitLocation.RightLeg => "Perna direita",
        HitLocation.Torso => "Tronco", HitLocation.Groin => "Virilha", HitLocation.LeftArm => "Braço esquerdo", HitLocation.LeftLeg => "Perna esquerda",
        _ => "Sem mira"
    };

    /// <summary>combat.msg's hit-location phrases (RPU 1110–2038) in Portuguese; null for a phrase not in the table.</summary>
    public static string? Translate(string english) => Phrases.TryGetValue(english.Trim(), out string? pt) ? pt : null;

    public static IReadOnlyDictionary<string, string> Phrases { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["the head"] = "Cabeça", ["the left arm"] = "Braço esquerdo", ["the right arm"] = "Braço direito", ["the torso"] = "Tronco",
        ["the right leg"] = "Perna direita", ["the left leg"] = "Perna esquerda", ["the eyes"] = "Olhos", ["the groin"] = "Virilha",
        ["uncalled"] = "Sem mira", ["the left hindleg"] = "Pata traseira esquerda", ["the right hindleg"] = "Pata traseira direita",
        ["the right foreleg"] = "Pata dianteira direita", ["the left foreleg"] = "Pata dianteira esquerda", ["the udder"] = "Úbere",
        ["the hindleg"] = "Pata traseira", ["the foreleg"] = "Pata dianteira", ["the body"] = "Corpo", ["the CPU"] = "CPU",
        ["the manipulator"] = "Manipulador", ["the frame"] = "Estrutura", ["the motivator"] = "Propulsor", ["the sensors"] = "Sensores",
        ["the regulator"] = "Regulador", ["the left paw"] = "Pata esquerda", ["the right paw"] = "Pata direita", ["the tail"] = "Cauda",
        ["the claw"] = "Garra", ["the carapace"] = "Carapaça", ["the forelegs"] = "Patas dianteiras", ["the hindlegs"] = "Patas traseiras",
        ["the brain"] = "Cérebro", ["the mouth"] = "Boca", ["the fore mouth"] = "Boca frontal", ["the float sac"] = "Bolsa de flutuação",
        ["the ganglion"] = "Gânglio", ["the ovipositor"] = "Ovipositor", ["???"] = "???", ["the raptorial leg"] = "Pata raptorial",
        ["the abdomen"] = "Abdômen", ["the legs"] = "Pernas", ["the wings"] = "Asas", ["the metathorax"] = "Metatórax",
        ["the shell"] = "Casco", ["the stalk"] = "Caule", ["the central stalk"] = "Caule central", ["the roots"] = "Raízes",
        ["the sense-tendrils"] = "Gavinhas sensoriais", ["the base"] = "Base", ["the missile hand"] = "Mão de mísseis",
        ["the gun hand"] = "Mão da arma", ["the lower torso"] = "Tronco inferior", ["the left claw"] = "Garra esquerda",
        ["the right claw"] = "Garra direita", ["the left tentacle"] = "Tentáculo esquerdo", ["the right tentacle"] = "Tentáculo direito",
        ["the right foot"] = "Pé direito", ["the left foot"] = "Pé esquerdo", ["the eyes?"] = "Olhos?", ["the groin socket"] = "Encaixe da virilha",
        ["the gun servo"] = "Servo da arma", ["the base servo"] = "Servo da base", ["the feelers"] = "Antenas", ["the stinger"] = "Ferrão",
        ["the antennae"] = "Antenas", ["the thorax"] = "Tórax"
    };
}

public enum VatsBodyPlan { Biped, QuadrupedHindFirst, Scorpion, Ant, Plant, MrHandy }
