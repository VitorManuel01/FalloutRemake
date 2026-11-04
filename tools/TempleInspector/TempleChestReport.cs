using System.Buffers.Binary;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class TempleChestReport
{
    public static object Create(GameData data)
    {
        MapDocument map = MapDocument.Read(data.Read("maps/arcaves.map"), data.Read); MapLayoutWriter.Verify(map);
        if (map.Source.Sha256 != TempleBarrierEffectProposal.MapHash && map.Source.Sha256 != TempleBarrierEffectProposal.RpuMapHash)
            throw new InvalidDataException("Chest analysis requires the verified temple source profile.");
        bool isRpu = map.Source.Sha256 == TempleBarrierEffectProposal.RpuMapHash;
        MapObject chest = map.AllObjects.Single(o => (o.Offset == 465604 || (o.Header.Tile == 20132 && o.Header.Elevation == 2 && o.Header.Pid == 245)) && o.Header.Id == 100);
        var binding = map.ScriptBindings.Single(b => b.Sid == chest.Header.Sid && (b.Index == 758 || isRpu));
        IntProgram publisher = IntProgram.Read(data.Read(binding.Program.Path));
        string expectedPubHash = isRpu
            ? "A06835ED2B557BB91D58462B709DEF26F5BBD816115691CB605758314EBBC37B"
            : "D80BC3F24D0936D43CA030ED4A24332B4C34CB655982BEFC64402813E451963C";
        if (publisher.Source.Sha256 != expectedPubHash)
            throw new InvalidDataException("Chest script differs from the inspected program.");
        IntExternalReference store = IntExternalReferences.Inspect(publisher).Single(r => r.Identifier == "temple_chest_ptr" && r.Operation == "store" && r.ValueSource == "self_obj");
        ScriptBinding consumerBinding = map.ScriptBindings.Single(b => b.Program.Path == "scripts/actemvil.int");
        IntProgram consumer = IntProgram.Read(data.Read(consumerBinding.Program.Path));
        string expectedConsumerHash = isRpu
            ? TempleSpeechProfile.RpuActorProgramHash
            : "D865DF15AA53995F69D9A211034622E34A5D9D9AC10E406AEBBCE6E3B19D61F5";
        if (consumer.Source.Sha256 != expectedConsumerHash)
            throw new InvalidDataException("Consumer script differs from the inspected program.");
        IntExternalReference fetch = IntExternalReferences.Inspect(consumer).Single(r => r.Identifier == store.Identifier && r.Operation == "fetch");
        int seqStart = isRpu ? 12134 : 13346;
        int seqEnd = isRpu ? 12144 : 13356;
        IntInstruction[] sequence = consumer.Instructions.Where(i => i.Offset >= seqStart && i.Offset <= seqEnd).ToArray();
        if (sequence.Length != 4 || sequence[0].Opcode != 0x80BF || sequence[1].Opcode != 0x9001
            || sequence[2].Offset != fetch.Offset || sequence[2].Opcode != 0x8014 || sequence[3].Opcode != 0x8147)
            throw new InvalidDataException("Expected player-inventory transfer sequence changed.");
        MapObject actor = map.AllObjects.Single(o => o.Header.Sid == consumerBinding.Sid);
        var text = new PrototypeTextCatalog(data.Read, data.FindPaths("pro_"));
        string[] related = data.FindPaths("actemvil").ToArray();
        string dialoguePath = related.Single(p => p.EndsWith("/actemvil.msg", StringComparison.OrdinalIgnoreCase));
        MessageTextFile dialogue = MessageTextFile.Read(data.Read(dialoguePath));
        // Count decoded instructions once: procedure aliases can share a physical body.
        int expectedMove = isRpu ? 12144 : 13356;
        int[] moves = consumer.Instructions.Where(i => i.Opcode == 0x8147).Select(i => i.Offset).ToArray();
        if (!moves.SequenceEqual(new[] { expectedMove }) || publisher.Instructions.Any(i => i.Opcode == 0x8147))
            throw new InvalidDataException("Inspected whole-inventory transfer census changed.");
        var options = new List<object>();
        var sites = isRpu
            ? new[] { ("Node006", 11760, 134), ("Node006", 11824, 136), ("Node008", 12004, 141), ("Node008", 12068, 143) }
            : new[] { ("Node006", 12966, 134), ("Node006", 13032, 136), ("Node008", 13214, 141), ("Node008", 13280, 143) };
        int targetIndex = consumer.Procedures.Single(p => p.Name == "Node009").Index;
        foreach (var site in sites)
        {
            IntProcedure procedure = consumer.Procedures.Single(p => p.Name == site.Item1);
            // giq_option pops reaction, procedure, message and message-list after IQ.
            // These literal arguments identify a possible target, not arrival at this node.
            Expect(consumer, (site.Item2 - 24, 0xC001, 749), (site.Item2 - 18, 0xC001, site.Item3),
                (site.Item2 - 12, 0xC001, targetIndex), (site.Item2 - 6, 0xC001, 50), (site.Item2, 0x8121, null));
            if (!consumer.ProcedureInstructions(procedure.Index).Any(i => i.Offset == site.Item2)
                || consumer.Procedures[targetIndex].Name != "Node009") throw new InvalidDataException("Dialogue target changed.");
            options.Add(new { Procedure = site.Item1, Offset = site.Item2, MessageList = 749, Message = site.Item3,
                TargetIndex = targetIndex, Target = "Node009", ReachabilityProven = false });
        }
        // The object closed and locked here is a tile/PID lookup, not temple_chest_ptr.
        if (isRpu)
        {
            Expect(consumer, (12146, 0xC001, 19928), (12152, 0xC001, 2), (12158, 0xC001, 33555366),
                (12164, 0x80A7, null), (12166, 0xC001, 0), (12172, 0x8031, null),
                (12174, 0xC001, 0), (12180, 0x8032, null), (12182, 0x8132, null),
                (12184, 0xC001, 0), (12190, 0x8032, null), (12192, 0x812E, null));
        }
        else
        {
            Expect(consumer, (13358, 0xC001, 19928), (13364, 0xC001, 2), (13370, 0xC001, 33555366),
                (13376, 0x80A7, null), (13378, 0xC001, 0), (13384, 0x8031, null),
                (13386, 0xC001, 0), (13392, 0x8032, null), (13394, 0x8132, null),
                (13396, 0xC001, 0), (13402, 0x8032, null), (13404, 0x812E, null));
        }
        Prototype chestPrototype = map.Prototypes.Single(p => p.Pid == chest.Header.Pid);
        bool validPublisherProc = isRpu
            ? publisher.Procedures[1] is { Name: "start", BodyOffset: 218, Flags: 0 }
            : publisher.Procedures[1] is { Name: "checkPartyMembersNearDoor", BodyOffset: 754, Flags: 0 };
        if (chest.Header is not { Pid: 245, Fid: 131, Frame: 0 } || chest.Subtype != 1
            || chest.State.GetValueOrDefault("flags", -1) != 0 || chestPrototype.ScriptId != -1
            || chestPrototype.Resource.Sha256 != "AF59B61FF1E07313112E5160F6DA59E54F4DF3D82E0952409F01CE3A0FB32CA6"
            || publisher.Instructions.Any(i => i.Opcode == 0x80B9)
            || !validPublisherProc)
            throw new InvalidDataException("Native chest recovery assumptions changed.");
        var resources = new ResourceCatalog(data.Read);
        string chestArtworkPath = "art/items/" + resources.ListEntry("art/items/items.lst", chest.Header.Fid, ".frm");
        GameResource chestArtwork = resources.Read(chestArtworkPath);
        if (chestArtwork.Bytes.Length < 62 || BinaryPrimitives.ReadInt32BigEndian(chestArtwork.Bytes) != 4)
            throw new InvalidDataException("Unknown chest animation header.");
        int frames = BinaryPrimitives.ReadInt16BigEndian(chestArtwork.Bytes.AsSpan(8, 2));
        if (frames < 2) throw new InvalidDataException("Expected an animated container with a closed frame.");
        return new
        {
            Status = "Verified source identities and physical reference sequence; no scripts executed", Map = map.Source,
            Chest = new { chest.Key, chest.Offset, chest.Header.Id, chest.Header.Pid, chest.Header.Tile, chest.Header.Elevation,
                SourceInventoryEntries = chest.Inventory.Length, Binding = binding, Program = publisher.Source },
            Publisher = new { Procedure = "map_update_p_proc", Reference = store },
            Consumer = new { actor.Key, actor.Header.Id, PrototypeName = text.Resolve(map.Prototypes.Single(p => p.Pid == actor.Header.Pid))?.Name,
                Program = consumer.Source, Procedure = "Node009", Reference = fetch, InventoryMoveOffset = isRpu ? 12144 : 13356,
                Operation = "dude_obj -> fetched temple_chest_ptr -> move_obj_inven_to_obj" },
            RuntimeAdapterEnabled = false,
            StaticInventoryFlow = new
            {
                Scope = "Only the two hash-bound programs; decoded physical instructions, not execution or a global script search",
                ConsumerWholeInventoryMoveOffsets = moves, PublisherWholeInventoryMoveCount = 0,
                AutomaticReturnProven = false,
                Recovery = "No reverse whole-inventory move in these programs. See NativeRecovery for the engine path; challenge completion remains unproven.",
                PossibleDialogueOptions = options,
                SeparateGateOperation = new { Tile = 19928, Elevation = 2, Pid = 33555366,
                    LookupOffset = isRpu ? 12164 : 13376, CloseOffset = isRpu ? 12182 : 13394, LockOffset = isRpu ? 12192 : 13404, IsChest = false },
                PublisherHasUseProcedure = publisher.Procedures.Any(p => p.Name == "use_p_proc"),
                PublisherHasPickupProcedure = publisher.Procedures.Any(p => p.Name == "pickup_p_proc")
            },
            NativeRecovery = new
            {
                SourceState = "Empty, unlocked and on closed frame zero",
                StateFlags = chest.State["flags"], chest.Header.Frame, Prototype = chestPrototype.Resource,
                Artwork = ResourceIdentity.From(chestArtwork), HeaderFrameCount = frames,
                ArtworkScope = "Header metadata only; no pixels decoded, files extracted or animation executed",
                MissingProcedureFallback = new { Index = 1, Name = publisher.Procedures[1].Name,
                    BodyOffset = publisher.Procedures[1].BodyOffset, ScriptOverrideInstructionCount = 0 },
                EngineRoute = "actionPickUp -> _obj_use_container -> scriptsRequestLooting -> inventoryOpenLooting",
                Transfer = "Manual itemMove(target, player, selected quantity), or itemMoveAll after the carry-weight check",
                Evidence = "Static native path supports manual recovery when open, reachable and not overridden; no automatic return required",
                ChallengeStateAndReachabilityProven = false, RuntimeAdapterEnabled = false
            },
            RelatedResources = related, DialogueMessage100 = dialogue.Entries.GetValueOrDefault(100)?.Text,
            RequiredBeforeEnabling = new[] { "map external-variable lifecycle", "scripted dialogue/combat transition", "runtime item ownership beyond original source container", "validated storage/restoration checkpoint format" },
            OriginalReconstruction = "verified"
        };
    }

    private static void Expect(IntProgram program, params (int Offset, ushort Opcode, int? Operand)[] expected)
    {
        foreach (var item in expected)
        {
            IntInstruction? instruction = program.Instructions.SingleOrDefault(i => i.Offset == item.Offset);
            if (instruction == null || instruction.Opcode != item.Opcode || instruction.OperandBits != item.Operand)
                throw new InvalidDataException($"Chest flow evidence changed at byte {item.Offset}.");
        }
    }
}
