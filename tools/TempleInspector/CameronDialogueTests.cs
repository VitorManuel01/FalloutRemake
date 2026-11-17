using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

internal static class CameronDialogueTests
{
    public static void Run(Action<string, Action> check)
    {
        check("LIP decoder validates headers, maps phonemes to mouth frames, and tracks byte positions", () =>
        {
            byte[] validLip = BuildSyntheticLip(acmSize: 44100, phonemes: [0, 36, 13, 19, 8, 0], positions: [0, 4410, 11025, 17640, 26460, 39690]);
            LipSyncData lip = LipSyncData.Decode(validLip);
            if (lip.Version != 2 || lip.AcmSize != 44100 || lip.Phonemes.Length != 6 || lip.Markers.Length != 6)
                throw new InvalidDataException("Synthetic LIP header fields mismatch.");
            if (LipSyncData.MouthFrameForPhoneme(0) != 0 || LipSyncData.MouthFrameForPhoneme(36) != 8 || LipSyncData.MouthFrameForPhoneme(19) != 2)
                throw new InvalidDataException("Phoneme-to-mouth LUT mismatch.");
            if (lip.MouthFrameAtSeconds(0.05) != 0 || lip.MouthFrameAtSeconds(0.15) != 8 || lip.MouthFrameAtSeconds(0.45) != 2 || lip.MouthFrameAtSeconds(0.95) != 0)
                throw new InvalidDataException("LIP time-to-mouth mapping mismatch.");

            bool rejected = false;
            try { LipSyncData.Decode(new byte[10]); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new InvalidDataException("Truncated LIP payload was not rejected.");
        });

        check("ACM decoder validates headers and decodes real Talking Heads audio and FRMs", () =>
        {
            bool rejected = false;
            try { AcmDecoder.Decode(new byte[14]); } catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new InvalidDataException("Invalid ACM signature was not rejected.");

            string gameDir = File.Exists(@"D:\Games\fallout2\Fallout 2 English\master.dat")
                ? @"D:\Games\fallout2\Fallout 2 English"
                : @"C:\Dev\FalloutReference\Fallout2RestorationProject\fallout2\Fallout 2 English";
            if (!Directory.Exists(gameDir)) return;

            var sources = new TalkingHeadModSources(new GameData(gameDir));
            if (!sources.HasTalkingHeads) return;

            TalkingHeadAssets assets = TalkingHeadArt.LoadHead(sources, "cam", "art/backgrnd/cave0001.frm")
                ?? throw new InvalidDataException("Failed to load Cameron Talking Head assets.");
            if (assets.Background.Width != 388 || assets.Background.Height != 200)
                throw new InvalidDataException($"Unexpected cave0001 dimensions {assets.Background.Width}x{assets.Background.Height}.");
            if (assets.NeutralMouth.Frames.Length != 9 || assets.NeutralFidget1.Frames.Length != 4 || assets.NeutralFidget2.Frames.Length != 11
                || assets.GoodMouth?.Frames.Length != 9 || assets.BadMouth?.Frames.Length != 9
                || assets.NeutralToGood == null || assets.GoodToNeutral == null || assets.NeutralToBad == null || assets.BadToNeutral == null)
                throw new InvalidDataException("Missing expected Cameron Talking Head animation frames.");

            for (int i = 1; i <= 24; i++)
            {
                if (!sources.TryReadSpeechAudio($"CAM{i}", out DecodedAudio? audio, out LipSyncData? lip) || audio == null || lip == null)
                    throw new InvalidDataException($"Failed to read/decode CAM{i} ACM/LIP.");
                if (audio.SampleRate != 22050 || audio.Channels != 1 || audio.TotalSamples <= 0)
                    throw new InvalidDataException($"Invalid decoded metadata on CAM{i}.");
                if (Math.Abs(audio.TotalSamples * 2 - lip.AcmSize) > 1024)
                    throw new InvalidDataException($"CAM{i} ACM bytes ({audio.TotalSamples * 2}) diverged from LIP acm_size ({lip.AcmSize}).");

                int peak = 0;
                for (int s = 0; s < audio.Pcm16LittleEndian.Length; s += 2)
                {
                    int amp = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(audio.Pcm16LittleEndian.AsSpan(s, 2)));
                    if (amp > peak) peak = amp;
                }
                if (peak is < 1000 or > 32768)
                    throw new InvalidDataException($"Unexpected CAM{i} peak PCM amplitude {peak}.");
            }
        });

        check("CameronDialogueSession handles low-INT, standard-INT, question memory, prepare/Node008, duel, Speech pass/fail, and Arroyo nodes", () =>
        {
            MessageTextFile msg = BuildCameronMessageFixture();

            // 1. Low-INT prepare -> Node008 re-entry -> Duel start.
            var lowInt = new CameronDialogueSession(msg, "Ugluk", intelligence: 2, speechSkill: 10, criticalChance: 1, speechTagged: false);
            if (lowInt.CurrentNode != CameronNodeId.Node001 || lowInt.Current.VoiceKey != "CAM1" || lowInt.Current.Options.Count != 3)
                throw new InvalidDataException("Low-INT entry failed.");
            var v2 = lowInt.ChooseOption(0); // {105} -> Node002
            if (v2.NodeId != CameronNodeId.Node002 || v2.Options.Count != 5)
                throw new InvalidDataException("Low-INT Node002 option count mismatch.");
            var v3 = lowInt.ChooseOption(0); // {112} -> Node003, L7=1
            if (v3.NodeId != CameronNodeId.Node003 || v3.Options.Count != 1)
                throw new InvalidDataException("Low-INT Node003 should not expose Speech branch.");
            v2 = lowInt.ChooseOption(0); // back to Node002; {112} should now be hidden!
            if (v2.Options.Count != 4 || !lowInt.State.AskedWhy)
                throw new InvalidDataException("Node002 did not remember AskedWhy (L7).");
            var v7 = lowInt.ChooseOption(3); // {116} -> Node007
            if (v7.NodeId != CameronNodeId.Node007 || !lowInt.State.Prepared)
                throw new InvalidDataException("Node007 did not set Prepared (L11).");
            var closed = lowInt.ChooseOption(0); // [Done]
            if (closed.Outcome != CameronOutcome.ClosePrepared)
                throw new InvalidDataException("Node007 [Done] did not return ClosePrepared.");

            // Re-enter at Node008 (L11 == 1), postpone then fight.
            var lowReturn = new CameronDialogueSession(msg, "Ugluk", intelligence: 2, speechSkill: 10, criticalChance: 1, speechTagged: false, initialState: lowInt.State);
            if (lowReturn.CurrentNode != CameronNodeId.Node008 || lowReturn.Current.VoiceKey != "CAM8")
                throw new InvalidDataException("Prepared character did not re-enter at Node008.");
            var v9 = lowReturn.ChooseOption(0); // {141} -> Node009
            if (v9.NodeId != CameronNodeId.Node009 || v9.VoiceKey != "CAM9")
                throw new InvalidDataException("Node008 fight option did not enter Node009.");
            if (lowReturn.ChooseOption(0).Outcome != CameronOutcome.StartDuel)
                throw new InvalidDataException("Node009 [Done] did not trigger StartDuel.");

            // 2. Standard-INT Speech fail -> Node002, then Speech pass -> AcceptSpeech.
            var speechFail = new CameronDialogueSession(msg, "Chitsa", intelligence: 6, speechSkill: 45, criticalChance: 5, speechTagged: true, nextPercentile: () => 95);
            speechFail.ChooseOption(0); // 108 -> Node002
            speechFail.ChooseOption(0); // 117 -> Node003 (AskedWhy=true)
            var node14 = speechFail.ChooseOption(1); // 165 -> Node014
            if (node14.NodeId != CameronNodeId.Node014) throw new InvalidDataException("Option 165 did not enter Node014.");
            var failed = speechFail.ChooseOption(0); // 168 -> roll fail
            if (failed.NodeId != CameronNodeId.Node015Fail || failed.Mood != CameronHeadMood.Bad)
                throw new InvalidDataException("Failed Speech check did not enter Node015Fail.");
            var backTo2 = speechFail.ChooseOption(0); // 172 -> Node002
            if (backTo2.NodeId != CameronNodeId.Node002 || backTo2.Options.Count != 4)
                throw new InvalidDataException("Failed Speech return did not preserve AskedWhy in Node002.");

            var speechPass = new CameronDialogueSession(msg, "Chitsa", intelligence: 6, speechSkill: 45, criticalChance: 5, speechTagged: true, nextPercentile: () => 20);
            speechPass.ChooseOption(0);
            speechPass.ChooseOption(0);
            speechPass.ChooseOption(1);
            var passed = speechPass.ChooseOption(0); // roll pass
            if (passed.NodeId != CameronNodeId.Node015Pass || passed.Mood != CameronHeadMood.Good)
                throw new InvalidDataException("Passed Speech check did not enter Node015Pass.");
            if (speechPass.ChooseOption(0).Outcome != CameronOutcome.AcceptSpeech)
                throw new InvalidDataException("Option 171 did not return AcceptSpeech.");

            // 3. Arroyo Village post-trial nodes.
            var arroyoSpeech = new CameronDialogueSession(msg, "Chitsa", 6, 45, 5, true, inArroyoVillage: true, trialAlreadyPassed: true, wonBySpeech: true);
            if (arroyoSpeech.CurrentNode != CameronNodeId.Node010 || arroyoSpeech.ChooseOption(2).VoiceKey != "CAM13")
                throw new InvalidDataException("Arroyo Speech victory did not play CAM13 in Node012.");
            var arroyoTrain = new CameronDialogueSession(msg, "Scribe", 6, 45, 5, false, inArroyoVillage: true, trialAlreadyPassed: true, lowCombatSkills: true);
            if (arroyoTrain.CurrentNode != CameronNodeId.Node016 || arroyoTrain.Current.VoiceKey != "CAM19")
                throw new InvalidDataException("Arroyo low-combat did not offer CAM19 training.");
        });
    }

    private static byte[] BuildSyntheticLip(int acmSize, byte[] phonemes, int[] positions)
    {
        var data = new byte[LipSyncData.HeaderBytes + phonemes.Length + positions.Length * 8];
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(0, 4), 2);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16, 4), acmSize);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20, 4), phonemes.Length);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(28, 4), positions.Length);
        phonemes.CopyTo(data.AsSpan(LipSyncData.HeaderBytes));
        int off = LipSyncData.HeaderBytes + phonemes.Length;
        for (int i = 0; i < positions.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(off + i * 8, 4), i == 0 ? 1 : 0);
            BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(off + i * 8 + 4, 4), positions[i]);
        }
        return data;
    }

    private static MessageTextFile BuildCameronMessageFixture()
    {
        var lines = new (int Id, string Audio, string Text)[]
        {
            (103, "", "Greetings, "), (104, "", ". Final challenge."),
            (105, "", "Me got questions."), (106, "", "Okay, we fight."), (107, "", "No, me get ready first."),
            (108, "", "I've got some questions for you first."), (109, "", "Sure, let's party."), (110, "", "I think I need a moment."),
            (111, "CAM2", "What would you like to know?"),
            (112, "", "Why we fight?"), (113, "", "We fight to death?"), (114, "", "We fight unarmed?"), (115, "", "Okay, we fight now."), (116, "", "Me need get ready."),
            (117, "", "Why do we have to fight?"), (118, "", "Is this a fight to the death?"), (119, "", "Fight unarmed?"), (120, "", "Let's fight."), (121, "", "Prepare."),
            (122, "", "Path of the Chosen One, "), (123, "", "."), (124, "", "Okay."), (125, "", "I see."),
            (126, "CAM4", "Only defeat me."), (127, "", "Me understand."), (128, "", "All right."),
            (129, "", "Weapons distance us, "), (130, "", "."), (131, "", "Me got it."), (132, "", "I understand."),
            (133, "CAM6", "Shall we begin?"), (134, "", "Me ready."), (135, "", "Prepare."), (136, "", "I'm ready."), (137, "", "Prepare."),
            (138, "CAM7", "Return when ready."),
            (139, "", "Ready, "), (140, "", "?"), (141, "", "Me ready."), (142, "", "Not yet."), (143, "", "I think so."), (144, "", "Give me a minute."),
            (145, "", "Trunk outside, "), (146, "", "."),
            (147, "CAM10", "Good to see you."), (148, "", "Temple."), (149, "", "Fight."), (150, "", "Bye."),
            (151, "", "Visit temple."), (152, "", "Another fight?"), (153, "", "Bye."),
            (154, "CAM11", "Path to my left."), (155, "", "Okay."), (156, "", "Thanks."),
            (157, "CAM12", "Still carry bruises."), (158, "", "Bye."), (159, "", "Good day."),
            (165, "", "Peaceful solution."), (166, "", "Correct, "), (167, "", ", still defeat me."), (168, "", "Accidents happen."),
            (169, "CAM16", "Very well -- you may pass."), (170, "CAM17", "Still do battle."), (171, "", "See you back in the village."), (172, "", "I see."),
            (200, "CAM14", "Wonder how."), (201, "CAM13", "Tongue of purest silver."),
            (300, "CAM18", "May spirits guide."), (301, "", "Thanks."), (302, "CAM19", "Lack strong combat."),
            (303, "", "Yes."), (304, "", "No."), (305, "", "Teach me."), (306, "", "Handle myself."),
            (307, "CAM20", "Learn well."), (308, "", "Thank you."), (309, "", "Remember."),
            (310, "CAM21", "Change your mind."), (311, "", "Thank you."), (312, "", "Remember offer."),
            (400, "", "Stepping down?"), (401, "CAM22", "Series of risks."), (402, "", "Talk later."), (403, "", "Predecessor."),
            (410, "CAM23", "Dark day."), (411, "", "Good day."), (412, "", "Chosen One?"),
            (420, "CAM24", "Honor doing my part."), (421, "", "See you later."),
            (7700, "CAM1", "Greetings, Chosen."), (7701, "CAM3", "Path..."), (7702, "CAM5", "Weapons..."),
            (7703, "CAM8", "Are you ready?"), (7704, "CAM9", "Excellent!"), (7705, "CAM15", "You may be correct.")
        };
        string raw = string.Join("\n", Array.ConvertAll(lines, x => $"{{{x.Id}}}{{{x.Audio}}}{{{x.Text}}}"));
        return MessageTextFile.Read(new GameResource("synthetic/actemvil.msg", "synthetic", System.Text.Encoding.ASCII.GetBytes(raw)));
    }
}
