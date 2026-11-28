using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

/// <summary>KLA-001 3D creatures: the Klamath critters without a model of their own get one from KlamathCreatureCatalog.</summary>
internal static class KlamathCreatureTests
{
    public static void Run(Action<string, Action> check)
    {
        check("KLA-001 3D Klamath creature catalog maps the rodents, the Weak Brahmin, the Tough Pig Rat, the robots, the children and the Enclave bodies", () =>
        {
            // The non-human creatures of the RPU roster (--klamath-report) that had no model: each maps once, to its rig.
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.RatPid) is { Rig: KlamathCreatureRig.CreaturePack, ModelPath: KlamathCreatureCatalog.RatModel });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.MoleRatPid) is { Rig: KlamathCreatureRig.CreaturePack, ModelPath: KlamathCreatureCatalog.MoleRatModel });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.KeengRaatPid) is { Rig: KlamathCreatureRig.CreaturePack, ModelPath: KlamathCreatureCatalog.KeengRaatModel });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.WeakBrahminPid) is { Rig: KlamathCreatureRig.Brahmin });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.ToughPigRatPid) is { Rig: KlamathCreatureRig.StaticPigRat });
            Assert(KlamathCreatureCatalog.Creatures.Select(c => c.Pid).Distinct().Count() == KlamathCreatureCatalog.Creatures.Count);
            Assert(KlamathCreatureCatalog.Creatures.All(c => c.ModelPath.StartsWith("res://Assets/", StringComparison.Ordinal)
                && c.ModelPath.EndsWith(".glb", StringComparison.Ordinal) && c.Scale > 0 && c.Height > 0));
            // Sizes follow the original: rat < mole rat < Keeng Ra'at, and the weak brahmin is a little smaller than a brahmin.
            float Len(int pid) => KlamathCreatureCatalog.For(pid)!.Scale;
            Assert(Len(KlamathCreatureCatalog.RatPid) < Len(KlamathCreatureCatalog.MoleRatPid)
                && Len(KlamathCreatureCatalog.MoleRatPid) < Len(KlamathCreatureCatalog.KeengRaatPid));
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.WeakBrahminPid)!.Height < 1.55f);
            // The robots: Mr. Handy, the Sentry Bot and the Repair Bot on the FO4 robot models; the Repair Bot stays below a human.
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.MrHandyPid) is { Rig: KlamathCreatureRig.CreaturePack, ModelPath: KlamathCreatureCatalog.MrHandyModel });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.SentryBotPid) is { ModelPath: KlamathCreatureCatalog.SentryBotModel });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.RepairBotPid) is { ModelPath: KlamathCreatureCatalog.RepairBotModel, Height: < 1.92f });
            // The Canyon's two Enclave bodies share the advanced power armor model.
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.EnclavePersonPid) is { ModelPath: KlamathCreatureCatalog.EnclavePowerArmorModel }
                && KlamathCreatureCatalog.For(KlamathCreatureCatalog.EnclaveArmoredPid) is { ModelPath: KlamathCreatureCatalog.EnclavePowerArmorModel });
            // The children: one model per sex, about two thirds of an adult (1.92 hexes).
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.ChildMalePid) is { ModelPath: KlamathCreatureCatalog.ChildMaleModel, Height: < 1.4f and > 1f });
            Assert(KlamathCreatureCatalog.For(KlamathCreatureCatalog.ChildFemalePid) is { ModelPath: KlamathCreatureCatalog.ChildFemaleModel, Height: < 1.4f and > 1f });
            // The creatures the preview already models are not taken over (Pig Rat, the geckos, the brahmin, the dog).
            foreach (int kept in new[] { KlamathSceneryCatalog.PigRatPid, 0x0100000A, 0x01000009, 0x01000050, 0x01000051, 0x01000053, 0x01000005 })
                Assert(KlamathCreatureCatalog.For(kept) == null);
        });
    }

    public static void RunNpcs(Action<string, Action> check)
    {
        check("KLA-001 3D Klamath humans are cast on FO4 presets and dressed after their original critter art", () =>
        {
            MapObject Human(int pid, int offset) => new($"o:{offset}", offset, 0, 0, 0,
                new ObjectHeader(1, 20000, 0, 0, 0, 0, 0, 0, 0, 0, 0, pid, -1, 0, 0, 0, -1, -1),
                0, 0, 0, null, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
            KlamathNpcSpec? sulik = KlamathNpcCatalog.Resolve(9, Human(0x01000061, 10), "scripts/kcsulik.int", "nmwarr,11");
            Assert(sulik is { Name: "Sulik", IsFemale: false, Garment: NpcGarmentKind.ArroyoCameronMale } && sulik.ModelPath.EndsWith("PresetMale12.glb"));
            Assert(KlamathNpcCatalog.Resolve(9, Human(0x01000039, 12), "kcmaida.int", "nfbrlp") is { Name: "Maida Buckner", IsFemale: true, Garment: NpcGarmentKind.StreetWarrior });
            Assert(KlamathNpcCatalog.Resolve(12, Human(0x0100005F, 14), "kcsmiley", "nmlthr") is { Name: "Smiley", Garment: NpcGarmentKind.StreetWarrior });
            Assert(KlamathNpcCatalog.Resolve(9, Human(0x0100003C, 16), "kcdunton", "nmpeas") is { IsFemale: false, Garment: NpcGarmentKind.MonkRobe });
            Assert(KlamathNpcCatalog.Resolve(10, Human(0x01000040, 18), "kcitizen", "nftrmp") is { IsFemale: true, Garment: NpcGarmentKind.MonkRobe });
            // Generic townsfolk vary by offset, always on a preset of their sex.
            var faces = Enumerable.Range(0, 16).Select(i => KlamathNpcCatalog.Resolve(9, Human(0x01000043, i), "kcitizen", "nmbrlp")!.ModelPath).ToArray();
            Assert(faces.Distinct().Count() > 3 && faces.All(f => f.Contains("PresetMale")));
            // No model: children, power armor, creatures; nothing outside the Klamath maps.
            Assert(KlamathNpcCatalog.Resolve(9, Human(0x01000034, 20), "kchild", "nachld") == null);
            Assert(KlamathNpcCatalog.Resolve(48, Human(0x01000123, 22), null, "hanpwr") == null);
            Assert(KlamathNpcCatalog.Resolve(11, Human(0x0100000B, 24), "zclrat", "mamrat") == null);
            Assert(KlamathNpcCatalog.Resolve(4, Human(0x01000061, 10), "kcsulik", "nmwarr") == null);
            Assert(KlamathNpcCatalog.NormalizeArt(" NMWARR.FRM,11 ") == "nmwarr" && KlamathNpcCatalog.IsFemaleArt("hflthr") && !KlamathNpcCatalog.IsFemaleArt("nmlthr"));
        });
    }

    private static void Assert(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Assertion failed.");
    }
}
