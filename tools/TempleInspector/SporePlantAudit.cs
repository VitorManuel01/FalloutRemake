using System;
using System.Linq;
using FalloutRemake.Import;

namespace FalloutRemake.TempleInspector;

/// <summary>PRL-02 read-only audit of arvillag's Spore Plants: their PRO, the AI packet acsporpl sets, the MAP counters and their art.</summary>
public static class SporePlantAudit
{
    public const int Pid = 0x01000010;
    private static string ArtLine(GameData data, int index)
    {
        string[] lines = System.Text.Encoding.Latin1.GetString(data.Read("art/critters/critters.lst").Bytes).Replace("\r", "").Split('\n');
        return lines[index].Split(',')[0].Trim().ToLowerInvariant();
    }
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        MapDocument village = catalog.Load(data, 4);
        var proto = village.Prototypes.Single(p => p.Pid == Pid);
        var critter = CritterPrototypeData.Read(proto);
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        var plants = village.AllObjects.Where(o => o.Header.Pid == Pid).Select(o => new { o.Key, o.Header.Tile, o.Header.Elevation, o.Header.Sid, o.Header.Flags,
            o.Header.Rotation, State = o.State.ToDictionary(p => p.Key, p => p.Value) }).ToArray();
        string art = ArtLine(data, proto.Fid & 0xFFF);
        return new
        {
            Status = "SPORE_PLANT_AUDIT", proto.Resource, critter.Team, critter.AiPacket, critter.Flags, critter.BodyType, critter.Experience,
            critter.KillType, critter.DamageType, critter.HeadFid, proto.Fid,
            BaseStats = critter.BaseStats, BonusStats = critter.BonusStats, Skills = critter.Skills,
            Packet5 = packets.TryGetValue(5, out var p5) ? p5 : null,
            MapVariables = village.Prefix.GlobalVariables, Plants = plants,
            TempleFlags = catalog.Load(data, 3).Prototypes.Where(p => p.Type == 1).Select(p => new { p.Pid, CritterPrototypeData.Read(p).Flags, p.Fid }).ToArray(),
            CritterArt = art, CritterArtFiles = data.FindPaths("art/critters/" + art).Take(60).ToArray(),
        };
    }
}
