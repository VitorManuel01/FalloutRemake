using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;

/// <summary>VATS 3D (presentation): each creature's hit locations land on its own FO4 bones and carry its combat.msg names.</summary>
internal static class VatsAnatomyTests
{
    // The skeletons the combat roster draws (bone names as the .glb files ship them).
    private static readonly string[] Human = { "Pelvis", "LLeg_Thigh", "LLeg_Calf", "RLeg_Thigh", "RLeg_Calf", "Spine1", "Spine2", "Chest", "LArm_Collarbone", "LArm_UpperArm", "LArm_Hand", "RArm_Collarbone", "RArm_UpperArm", "Neck", "Head", "Head_skin" };
    private static readonly string[] Ant = { "Root", "Pelvis", "Mid_LLeg1", "Rear_LLeg1", "Rear_RLeg1", "Spine", "Chest", "Front_LLeg1", "Front_RLeg1", "Neck", "Head", "LAntenna1", "RAntenna1", "Tail1", "Tail2" };
    private static readonly string[] Scorpion = { "Root", "Hub", "Head", "LArmCollarbone", "LArm1", "LPalm", "LLeg11", "LLeg21", "LLeg31", "LLeg41", "LFoot4", "Mouth", "RArm1", "RLeg11", "RLeg41", "Tail1", "Tail7", "TailStinger" };
    private static readonly string[] Gecko = { "Root", "Pelvis", "LLeg1", "RLeg1", "Spine1", "Chest", "LArm1", "RArm1", "Neck", "Head", "EyeL", "EyeR", "JawLower", "Tail1" };
    private static readonly string[] Dog = { "Dogmeat_Root", "Dogmeat_Rear_LLeg1", "Dogmeat_Rear_RLeg1", "Dogmeat_Pelvis", "Dogmeat_Spine1", "Dogmeat_Ribcage", "Dogmeat_Front_LLeg1", "Dogmeat_Front_RLeg1", "Dogmeat_Head", "Dogmeat_Eye_L", "Dogmeat_Tail1" };
    private static readonly string[] Brahmin = { "Root", "Pelvis", "LLeg1", "RLeg1", "Sack", "Spine1", "HubSpine", "LArm1", "RArm1", "LHead", "RHead", "Tail1" };
    private static readonly string[] Plant = { "Bip01", "Bip01 Base", "Bip01 Bush01", "Bip01 Bush02", "Bip01 Spine01", "Bip01 LeafR1 01", "Bip01 LeafL2 01", "Bip01 Neck04", "Bip01 Pitch", "Bip01 JawD01", "Bip01 Sack" };
    private static readonly string[] Handy = { "Root", "COM", "Pelvis", "Ring", "C-ArmsTypeA1|0", "ArmHub1|0", "Arm1|0", "Arm7|0", "ArmPalm|0", "Arm1|1", "ArmPalm|1",
        "Arm1|2", "ArmPalm|2", "RingMesh", "Spine1", "Chest", "C-Head", "HeadNod", "Visor", "EyeArm1|0", "EyeArmPalm|0", "EyeArmPalm_Lens|0", "LClavicle", "LUpperArm", "RClavicle", "RUpperArm" };
    private static readonly string[] Robot = { "Root", "COM", "Pelvis", "LUpperLegBiped", "RUpperLegBiped", "Spine1", "Chest", "C-Head", "HeadNod", "Visor", "EyeArmPalm_Lens|0", "LClavicle", "LUpperArm", "RClavicle", "RUpperArm" };

    private static HashSet<VatsBodySlot> Present(string[] bones) =>
        bones.Select(VatsAnatomy.Classify).Where(s => s != null).Select(s => s!.Value).ToHashSet();

    public static void Run(Action<string, Action> check)
    {
        check("VATS 3D anatomy places the eight Fallout 2 hit locations on each creature's own skeleton", () =>
        {
            var skeletons = new (string Name, string[] Bones, int Alias)[]
            {
                ("human", Human, 11), ("ant", Ant, 97), ("radscorpion", Scorpion, 22), ("gecko", Gecko, 68),
                ("dog", Dog, 16), ("brahmin", Brahmin, 15), ("spore plant", Plant, 65), ("robot", Robot, 53)
            };
            foreach (var (name, bones, alias) in skeletons)
            {
                var present = Present(bones); VatsBodyPlan plan = VatsAnatomy.PlanFor(alias);
                foreach (HitLocation location in VatsAnatomy.Locations)
                    Assert(VatsAnatomy.ResolveSlots(plan, location, present).Length > 0, $"{name}: {location} has no bone to stand on.");
            }
            VatsBodySlot[] Slots(string[] bones, int alias, HitLocation location) => VatsAnatomy.ResolveSlots(VatsAnatomy.PlanFor(alias), location, Present(bones));
            // combat.msg 1221/1222: a radscorpion's "left arm" is its tail, its "right arm" the claws; 1224/1225 forelegs/hindlegs.
            Assert(Slots(Scorpion, 22, HitLocation.LeftArm).SequenceEqual(new[] { VatsBodySlot.Tail }));
            Assert(Slots(Scorpion, 22, HitLocation.RightArm).SequenceEqual(new[] { VatsBodySlot.ArmL, VatsBodySlot.ArmR }));
            Assert(Slots(Scorpion, 22, HitLocation.RightLeg).SequenceEqual(new[] { VatsBodySlot.ForeLegL, VatsBodySlot.ForeLegR }));
            Assert(Slots(Scorpion, 22, HitLocation.LeftLeg).SequenceEqual(new[] { VatsBodySlot.HindLegL, VatsBodySlot.HindLegR }));
            Assert(Slots(Scorpion, 22, HitLocation.Torso).SequenceEqual(new[] { VatsBodySlot.Torso }));
            // 1970s: the ant's feelers, abdomen (its gaster bones) and metathorax.
            Assert(Slots(Ant, 97, HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Antennae }));
            Assert(Slots(Ant, 97, HitLocation.Torso).SequenceEqual(new[] { VatsBodySlot.Tail }));
            Assert(Slots(Ant, 97, HitLocation.Groin).SequenceEqual(new[] { VatsBodySlot.Torso }));
            Assert(Slots(Ant, 97, HitLocation.RightLeg).SequenceEqual(new[] { VatsBodySlot.HindLegR }));
            // 1150/1160: brahmin and dog carry their hindlegs on the "arms" and their forelegs on the "legs".
            Assert(Slots(Brahmin, 15, HitLocation.LeftArm).SequenceEqual(new[] { VatsBodySlot.HindLegL }));
            Assert(Slots(Brahmin, 15, HitLocation.LeftLeg).SequenceEqual(new[] { VatsBodySlot.ArmL }));
            Assert(Slots(Brahmin, 15, HitLocation.Groin).SequenceEqual(new[] { VatsBodySlot.Pelvis }));
            Assert(Slots(Dog, 16, HitLocation.RightLeg).SequenceEqual(new[] { VatsBodySlot.ForeLegR }));
            Assert(Slots(Dog, 16, HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Eyes }));
            // 1650s: the spore plant's stalks, roots and mouth.
            Assert(Slots(Plant, 65, HitLocation.LeftArm).SequenceEqual(new[] { VatsBodySlot.LeafL }));
            Assert(Slots(Plant, 65, HitLocation.LeftLeg).SequenceEqual(new[] { VatsBodySlot.RootL }));
            Assert(Slots(Plant, 65, HitLocation.Head).SequenceEqual(new[] { VatsBodySlot.Mouth }));
            Assert(Slots(Plant, 65, HitLocation.Groin).SequenceEqual(new[] { VatsBodySlot.Pelvis }));
            // Humans and geckos: arms on the arms, legs on the legs; a human has no eye bone, so its eyes sit on the head.
            Assert(Slots(Human, 11, HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Head }));
            Assert(Slots(Human, 11, HitLocation.LeftLeg).SequenceEqual(new[] { VatsBodySlot.HindLegL }));
            Assert(Slots(Gecko, 68, HitLocation.RightArm).SequenceEqual(new[] { VatsBodySlot.ArmR }));
            Assert(Slots(Gecko, 68, HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Eyes }));
            Assert(Slots(Robot, 53, HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Eyes }));
            // Mr. Handy (combat.msg 1170s, whatever alias its art carries): three hanging arms, a thruster, a ring and eye stalks.
            var handy = Present(Handy);
            Assert(VatsAnatomy.PlanFor(17, handy) == VatsBodyPlan.MrHandy && VatsAnatomy.PlanFor(53, handy) == VatsBodyPlan.MrHandy && VatsAnatomy.PlanFor(53, Present(Robot)) == VatsBodyPlan.Biped);
            VatsBodySlot[] HandySlots(HitLocation location) => VatsAnatomy.ResolveSlots(VatsBodyPlan.MrHandy, location, handy);
            Assert(HandySlots(HitLocation.LeftArm).SequenceEqual(new[] { VatsBodySlot.HandyArm0, VatsBodySlot.HandyArm1 }));
            Assert(HandySlots(HitLocation.RightArm).SequenceEqual(new[] { VatsBodySlot.HandyArm2 }));
            Assert(HandySlots(HitLocation.LeftLeg).SequenceEqual(new[] { VatsBodySlot.Pelvis }) && HandySlots(HitLocation.RightLeg).SequenceEqual(new[] { VatsBodySlot.Pelvis }));
            Assert(HandySlots(HitLocation.Groin).SequenceEqual(new[] { VatsBodySlot.Ring }));
            Assert(HandySlots(HitLocation.Eyes).SequenceEqual(new[] { VatsBodySlot.Eyes }) && HandySlots(HitLocation.Head).SequenceEqual(new[] { VatsBodySlot.Head }));
            Assert(VatsAnatomy.Classify("EyeArm2|1") == VatsBodySlot.Eyes && VatsAnatomy.Classify("ArmPalmBone3|0") == VatsBodySlot.HandyArm0 && VatsAnatomy.Classify("Arm4|2") == VatsBodySlot.HandyArm2);
        });

        check("VATS 3D anatomy lets skin helpers follow their bone and names locations after combat.msg's art alias", () =>
        {
            int[] parents = Human.Select(b => b switch
            {
                "Head_skin" => Array.IndexOf(Human, "Head"), "Head" => Array.IndexOf(Human, "Neck"), "Neck" => Array.IndexOf(Human, "Chest"),
                _ => -1
            }).ToArray();
            var slots = VatsAnatomy.SlotsOfSkeleton(Human, parents);
            Assert(slots[Array.IndexOf(Human, "Head_skin")] == VatsBodySlot.Head && slots[Array.IndexOf(Human, "Neck")] == VatsBodySlot.Torso);

            // critters.lst: "mascrp,22" → alias 22; "maantt,97" → 97; an entry without a comma has none.
            string[] list = { "reserv", "hapowr,21,1", "mascrp,22", "maantt,97", "NMSOLO" };
            Assert(VatsAnatomy.CritterAlias(list, 2) == 22 && VatsAnatomy.CritterAlias(list, 3) == 97 && VatsAnatomy.CritterAlias(list, 4) == null && VatsAnatomy.CritterAlias(list, 9) == null);
            Assert(VatsAnatomy.MessageId(22, HitLocation.LeftArm) == 1221 && VatsAnatomy.MessageId(97, HitLocation.Eyes) == 1976);

            var msg = new Dictionary<int, string> { [1221] = "the tail", [1222] = "the claw", [1976] = "the feelers", [1977] = "the metathorax" };
            string? Lookup(int id) => msg.TryGetValue(id, out string? text) ? text : null;
            Assert(VatsAnatomy.LocationName(HitLocation.LeftArm, Lookup, 22) == "Cauda" && VatsAnatomy.LocationName(HitLocation.RightArm, Lookup, 22) == "Garra");
            Assert(VatsAnatomy.LocationName(HitLocation.Eyes, Lookup, 97) == "Antenas" && VatsAnatomy.LocationName(HitLocation.Groin, Lookup, 97) == "Metatórax");
            // No row (or no alias) keeps the generic name rather than inventing one.
            Assert(VatsAnatomy.LocationName(HitLocation.Head, Lookup, 22) == "Cabeça" && VatsAnatomy.LocationName(HitLocation.LeftArm, Lookup, null) == "Braço esquerdo");
        });
    }

    private static void Assert(bool condition, string? message = null)
    {
        if (!condition) throw new InvalidDataException(message ?? "VATS anatomy expectation failed.");
    }
}
