using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _covNativeTest;
    private sealed record MeasuredNatureCover(CoverSurface Surface, int Pid, int Fid, int Offset, string Model, string ModelSourceHash);
    private readonly List<MeasuredNatureCover> _measuredNatureCover = new();
    private readonly Dictionary<string,string> _coverModelHashes = new(StringComparer.Ordinal);

    private void MeasureNatureCover(MapObject source, NatureModel model, Aabb bounds, Transform3D placement)
    {
        if (_layout==null || model.Tree || ((source.Header.Fid>>24)&0xF)!=2
            || (source.Header.Flags&(HexNavigation.Hidden|HexNavigation.Multihex))!=0) return;
        Vector3 min=new(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity), max=-min;
        // Bounds already includes each imported mesh/part transform. Apply its scene placement only once.
        for (int i=0;i<8;i++)
        {
            Vector3 point=placement*bounds.GetEndpoint(i);
            point.X+=(float)_layout.Origin.X; point.Z+=(float)_layout.Origin.Z;
            min=min.Min(point); max=max.Max(point);
        }
        if (!min.IsFinite() || !max.IsFinite() || max.Y<=CombatCoverProfile.LowerHeight
            || max.Y>CombatCoverProfile.AimHeight || min.Y>CombatCoverProfile.LowerHeight) return;
        var center=new SightPoint(((double)min.X+max.X)/2,((double)min.Y+max.Y)/2,((double)min.Z+max.Z)/2);
        var half=new SightPoint(((double)max.X-min.X)/2,((double)max.Y-min.Y)/2,((double)max.Z-min.Z)/2);
        string hash = "";
        if (_test && !_coverModelHashes.TryGetValue(model.Name,out hash!))
        {
            // An imported scene can be available even when the original GLB is absent (e.g. an exported PCK).
            // Optional measurement provenance must not make the normal renderer fail.
            try
            {
                string path=ProjectSettings.GlobalizePath(NaturePath(model.Name));
                hash=File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { hash=""; GD.Print("COV_MODEL_HASH_UNAVAILABLE: "+model.Name); }
            _coverModelHashes.Add(model.Name,hash);
        }
        _measuredNatureCover.Add(new(new(source.Key,source.Header.Tile,source.Header.Elevation,CoverHeight.Low,center,half),
            source.Header.Pid,source.Header.Fid,source.Offset,model.Name,hash));
    }

    private sealed class CoverProbeRandom : ICombatRandom
    {
        public int Calls { get; private set; }
        public int Between(int min,int max) { Calls++; return min; }
    }

    private void CheckMeasuredNatureCover()
    {
        if (_campaign?.CurrentMap!=4 || _layout==null || _mapCatalog==null || _navigation==null)
            throw new InvalidDataException("Native cover witness requires the loaded Arroyo scene.");
        byte[] before=CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
        var nav=_campaign.Current.Doors.Navigation(_elevation);
        var rows=_measuredNatureCover.Where(row=>row.Surface.Elevation==_elevation
            && nav.ShotBlockersAt(row.Surface.Hex).Any(s=>s.Key==row.Surface.SourceKey && s.FidType==2 && !s.IsDoor && !s.Multihex)).ToArray();
        if (!rows.Any(row=>row.Model=="RockS01" && row.ModelSourceHash.Length==64 && row.Surface.HalfSize.Y*2 is >.75 and <.77))
            throw new InvalidDataException("Measured RockS01 bounds did not survive normalization and world placement.");
        var profile=new CombatCoverProfile(rows.Select(row=>row.Surface));
        bool verified=false; string witness=""; object? witnessScenario=null;
        foreach (var row in rows.Where(row=>row.Model=="RockS01"))
        {
            for (int direction=0;direction<6 && !verified;direction++)
            {
                int? targetHex=FalloutGrid.Neighbor(row.Surface.Hex,(direction+3)%6);
                if (targetHex==null || !nav.Walkable(targetHex.Value) || nav.IsExit(targetHex.Value)) continue;
                int? from=targetHex;
                for (int step=0;step<5 && from.HasValue;step++) from=FalloutGrid.Neighbor(from.Value,direction);
                if (!from.HasValue || !nav.Walkable(from.Value) || nav.IsExit(from.Value)) continue;
                var stats=DerivedCombatStats.ForCharacter(Special.Neutral) with {MaxHitPoints=500,CombatSkills=Enumerable.Repeat(80,6).ToArray()};
                var weapon=new CombatWeapon("isolated native-cover probe",null,WeaponAttackType.Ranged,1,1,DamageType.Normal,10,3,0,DerivedCombatStats.SmallGuns);
                var actor=new CombatantState("cover-probe","probe",null,0,true,from.Value,_elevation,stats,weapon,500);
                var target=new CombatantState("cover-target","probe target",null,1,false,targetHex.Value,_elevation,stats,CombatWeapon.Unarmed(),500);
                var random=new CoverProbeRandom();
                var fight=new CombatSession(new[] {actor,target},nav,random,actor.Id,cover:profile);
                var action=CombatActionProposal.Attack(actor.Id,target.Id); var preview=fight.Preview(action);
                if (preview.Status!=CombatActionStatus.Ready || preview.ToHit is not {Cover:CoverKind.Half}
                    || row.ModelSourceHash.Length!=64 || !fight.CoverAt(actor,target).Sources.Contains(row.Surface.SourceKey)) continue;
                if (random.Calls!=0 || preview.ToHit.CoverPenalty!=20 || preview.ToHit.CoverArmorClassBonus!=10)
                    throw new InvalidDataException("Native cover prediction mutated RNG or lost its declared modifiers.");
                var result=fight.Execute(action);
                if (result.Events.OfType<AttackResolved>().Single().Chance!=preview.ToHit.Chance
                    || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
                    throw new InvalidDataException("Isolated native-cover resolution changed the campaign or disagreed with its preview.");
                verified=true; witness=string.Join(",",fight.CoverAt(actor,target).Sources);
                witnessScenario=new {FromHex=actor.Hex,TargetHex=target.Hex,Elevation=_elevation,Prediction=preview.ToHit,
                    ResolvedChance=result.Events.OfType<AttackResolved>().Single().Chance,CampaignUnchanged=true};
            }
            if (verified) break;
        }
        if (!verified) throw new InvalidDataException("No unobstructed native RockS01 cover scenario was verified.");
        var report=new {Map=4,MapHash=_campaign.Current.Map.Source.Sha256,Measurement="Imported mesh AABB with actual scene placement; fixed reference body",ActivatedInWorldSession=false,
            Witness=witness,WitnessScenario=witnessScenario,Surfaces=rows};
        string output=ProjectSettings.GlobalizePath("res://.local/cov001-native-"+_campaign.Current.Map.Source.Sha256[..12]+".json");
        File.WriteAllText(output,JsonSerializer.Serialize(report,new JsonSerializerOptions {WriteIndented=true}));
        GD.Print($"COV_NATIVE_PROFILE_OK: {rows.Length} measured source-bound low surfaces; actual RockS01 height/rotation/normalization, isolated ranged preview/execute, unchanged campaign; witness {witness}; report {output}.");
    }
}
