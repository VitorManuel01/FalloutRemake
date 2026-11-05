using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

public sealed record ElderQuestProjection(
    [property:JsonRequired] string Profile,
    [property:JsonRequired] int[] Choices,
    [property:JsonRequired] string Procedure,
    [property:JsonRequired] bool Complete,
    [property:JsonRequired] int Reaction,
    [property:JsonRequired] int VicKnown,
    [property:JsonRequired] bool QuestGranted,
    [property:JsonRequired] int CapsTransferred,
    [property:JsonRequired] int FlaskGranted,
    int? ClosingMessage,
    [property:JsonRequired] ScriptStateSnapshot Scripts)
{
    public int Local(int index)
    {
        var block=Scripts?.Blocks?.SingleOrDefault(b=>b.Scope==ScriptVariableScope.ScriptLocal)
            ?? throw new InvalidDataException("Missing elder quest local variable block.");
        int slot=block.Indices!=null ? Array.IndexOf(block.Indices,index) : -1;
        return slot>=0 && block.Values!=null && slot<block.Values.Length
            ? block.Values[slot]
            : throw new InvalidDataException($"Elder local {index} is outside the bounded quest schema.");
    }
    public int Global(int index)
    {
        var block=Scripts?.Blocks?.SingleOrDefault(b=>b.Scope==ScriptVariableScope.GameGlobal)
            ?? throw new InvalidDataException("Missing elder quest global variable block.");
        int slot=block.Indices!=null ? Array.IndexOf(block.Indices,index) : -1;
        return slot>=0 && block.Values!=null && slot<block.Values.Length
            ? block.Values[slot]
            : throw new InvalidDataException($"Elder global {index} is outside the bounded quest schema.");
    }
}

/// <summary>
/// Audited quest-acceptance and reminder state for Arroyo Elder (Node015, Node007, Node016, and post-quest Node004).
/// Models L7 (quest/items granted once), GVAR_DEN_VIC_KNOWN (452 = 2), 152 Bottle Caps (PID 41 at offset 126820),
/// and 1x Vic's Water Flask (PID 267 created dynamically in Node015), while refusing Node009 (out-of-range L10).
/// </summary>
public sealed class ArroyoElderQuestProfile
{
    public const int TalkedToElderGlobal=531;
    public const int VicKnownGlobal=452;
    public const int ArroyoSpecGlobal=619;
    public const int QuestLocal=7;
    public const int CapsPid=41;
    public const int FlaskPid=267;
    public const int ElderCapsOffset=126820;
    public const int ElderCapsAmount=152;
    public const int ElderKnifeOffset=126720;
    public const int ElderKnifePid=4;
    public const int FlaskQuantity=1;
    public const int ClosingReplyMessage=163;
    public const string CapsPrototypeHash="F817461512EB21A31238CE8AB41CB8E5AC2CAD415DD14F509D50B062B5BE5AAD";
    public const string FlaskPrototypeHash="425A7A25DBB5ACC579D19F734FA1B50F0891AB24D67576EBDC6F883AA2738435";
    private const string GameKey="data/vault13.gam";
    public bool IsRpu { get; }
    public string ActorKey => (IsRpu ? ArroyoRewardProfile.RpuMapHash : ArroyoRewardProfile.MapHash) + ":" + (IsRpu ? "232808" : "126588");
    public string CapsItemKey => (IsRpu ? ArroyoRewardProfile.RpuMapHash : ArroyoRewardProfile.MapHash) + ":" + (IsRpu ? "232940" : "126820");
    public string Fingerprint { get; }
    internal ArroyoElderQuestProfile(bool isRpu = false)
    {
        IsRpu = isRpu;
        string listHash = isRpu ? TempleInitialGateProfile.RpuListHash : TempleInitialGateProfile.ListHash;
        Fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            CreateInitial().SchemaHash+"|"+listHash+"|"+ArroyoElderStateProfile.PrototypeHash
            +"|"+CapsPrototypeHash+"|"+FlaskPrototypeHash+(isRpu ? "|elder-quest-reminder-detached-rpu-v1" : "|elder-quest-reminder-detached-v1"))));
    }
    public BoundedScriptState CreateInitial()
    {
        int[] indices=new[] {0,1,10,11}.Concat(Enumerable.Range(37,9)).Concat(new[] {47,VicKnownGlobal,TalkedToElderGlobal,ArroyoSpecGlobal}).ToArray();
        int Value(int index)=>index switch {0=>15,10=>2,41=>1,47=>65,ArroyoSpecGlobal=>1,_=>0};
        string progHash = IsRpu ? ArroyoElderSource.RpuProgramHash : ArroyoElderSource.ProgramHash;
        string globHash = IsRpu ? TempleSpeechProfile.RpuGlobalHash : TempleSpeechProfile.GlobalHash;
        return new(new[] {
            new ScriptVariableBlock(ScriptVariableScope.ScriptLocal,ActorKey,progHash,Enumerable.Range(0,10).ToArray(),new int[10]),
            new ScriptVariableBlock(ScriptVariableScope.GameGlobal,GameKey,globHash,indices,indices.Select(Value).ToArray())});
    }
    private static void Adjust(int[] locals,int delta)
    {
        locals[3]+=delta; locals[0]+=delta;
        locals[1]=locals[0] switch {<=-75=>-4,<=-50=>-3,<=-25=>-2,<=-10=>-1,<=10=>0,<=25=>1,<=50=>2,<=75=>3,_=>4};
    }
    private ElderQuestProjection CaptureProjection(int[] route,string procedure,bool complete,int[] locals,int vicKnown,int caps,int flask)
    {
        var candidate=CreateInitial();
        var writes=Enumerable.Range(0,10).Select(i=>new ScriptVariableWrite(ScriptVariableScope.ScriptLocal,ActorKey,i,locals[i]))
            .Append(new(ScriptVariableScope.GameGlobal,GameKey,TalkedToElderGlobal,1))
            .Append(new(ScriptVariableScope.GameGlobal,GameKey,VicKnownGlobal,vicKnown))
            .Append(new(ScriptVariableScope.GameGlobal,GameKey,ArroyoSpecGlobal,1)).ToArray();
        if (candidate.Apply(writes,candidate.SessionToken,0)!=ScriptWriteStatus.Ready)
            throw new InvalidDataException("Elder quest state projection failed.");
        int? closing=procedure=="Node016" ? ClosingReplyMessage : null;
        return new(Fingerprint,route.ToArray(),procedure,complete,locals[0],vicKnown,locals[QuestLocal]==1,caps,flask,closing,candidate.Capture());
    }
    private static bool SameScripts(ScriptStateSnapshot a,ScriptStateSnapshot b)=>a!=null && b!=null
        && a.Version==b.Version && a.SchemaHash==b.SchemaHash && a.Blocks!=null && b.Blocks!=null
        && a.Blocks.Length==b.Blocks.Length && a.Blocks.Zip(b.Blocks).All(pair=>pair.First!=null && pair.Second!=null
        && pair.First.Scope==pair.Second.Scope
        && pair.First.Key==pair.Second.Key && pair.First.SourceHash==pair.Second.SourceHash
        && pair.First.Indices!=null && pair.Second.Indices!=null && pair.First.Values!=null && pair.Second.Values!=null
        && pair.First.Indices.SequenceEqual(pair.Second.Indices) && pair.First.Values.SequenceEqual(pair.Second.Values));
    public ElderQuestProjection ProjectFirst(IEnumerable<int> choices)
    {
        if (choices==null) throw new InvalidDataException("Missing elder quest rehearsal choices.");
        int[] route=choices.Take(6).ToArray();
        if (route.Length>5) throw new InvalidDataException("Elder quest rehearsal exceeds the supported path length.");
        var text=new ArroyoElderConsultation(new ArroyoElderConsultationProfile(IsRpu),repeat:false,questMode:true);
        var locals=new int[10]; locals[0]=32; locals[2]=1; locals[4]=1;
        int vicKnown=0,caps=0,flask=0;
        foreach (int offset in route)
        {
            var choice=text.Current.Choices.SingleOrDefault(c=>c.Offset==offset);
            if (choice==null || !text.Choose(offset,text.Revision))
                throw new InvalidDataException("Choice outside the supported elder quest path.");
            switch (choice.TargetProcedure)
            {
                case "Node008": Adjust(locals,-10); break;
                case "Node006a": Adjust(locals,-10); Adjust(locals,-10); break;
                case "Node013": Adjust(locals,-20); break;
                case "Node015":
                    locals[QuestLocal]=1;
                    vicKnown=2;
                    caps=ElderCapsAmount;
                    flask=FlaskQuantity;
                    break;
                case "Node007":
                    Adjust(locals,-10);
                    vicKnown=2;
                    break;
                case "Node016":
                    vicKnown=2;
                    break;
            }
        }
        return CaptureProjection(route,text.Procedure,text.Complete,locals,vicKnown,caps,flask);
    }
    public ElderQuestProjection ProjectRepeat(ElderQuestProjection first,IEnumerable<int> choices)
    {
        if (choices==null) throw new InvalidDataException("Elder repeat quest talk requires a completed first talk.");
        var baseline=ValidateFirst(first);
        var locals=baseline.Scripts.Blocks.Single(b=>b.Scope==ScriptVariableScope.ScriptLocal).Values.ToArray();
        if (locals[2]!=1 || locals[4]!=1 || locals[5]!=0 || locals[QuestLocal] is not (0 or 1) || locals[1]<0)
            throw new InvalidDataException("Elder repeat quest talk guards are not satisfied.");
        int[] route=choices.Take(5).ToArray();
        if (route.Length>4) throw new InvalidDataException("Elder repeat quest rehearsal exceeds the supported path length.");
        bool alreadyGranted=locals[QuestLocal]==1;
        locals[0]=locals[3]+32;
        int vicKnown=baseline.VicKnown;
        int caps=baseline.CapsTransferred;
        int flask=baseline.FlaskGranted;
        var text=new ArroyoElderConsultation(new ArroyoElderConsultationProfile(IsRpu),repeat:true,questMode:true,questCompleted:alreadyGranted);
        foreach (int offset in route)
        {
            var choice=text.Current.Choices.SingleOrDefault(c=>c.Offset==offset);
            if (choice==null || !text.Choose(offset,text.Revision))
                throw new InvalidDataException("Choice outside the supported elder repeat quest path.");
            switch (choice.TargetProcedure)
            {
                case "Node013": Adjust(locals,-20); break;
                case "Node015":
                    locals[QuestLocal]=1;
                    vicKnown=2;
                    caps=ElderCapsAmount;
                    flask=FlaskQuantity;
                    break;
                case "Node007":
                    Adjust(locals,-10);
                    vicKnown=2;
                    break;
                case "Node016":
                    vicKnown=2;
                    break;
            }
        }
        return CaptureProjection(route,text.Procedure,text.Complete,locals,vicKnown,caps,flask);
    }
    public ElderQuestProjection ValidateFirst(ElderQuestProjection? projection)
    {
        if (projection==null || projection.Choices==null)
            throw new InvalidDataException("Elder quest dialogue requires a completed first-talk projection.");
        if (projection.Profile != Fingerprint)
        {
            if (!IsRpu)
            {
                var rpu = new ArroyoElderQuestProfile(true);
                if (projection.Profile == rpu.Fingerprint) return rpu.ValidateFirst(projection);
            }
            else
            {
                var vanilla = new ArroyoElderQuestProfile(false);
                if (projection.Profile == vanilla.Fingerprint) return vanilla.ValidateFirst(projection);
            }
            throw new InvalidDataException("Elder quest dialogue requires a completed first-talk projection.");
        }
        if (!projection.Complete || projection.Procedure is not ("Node999" or "Node016"))
            throw new InvalidDataException("Elder quest dialogue requires a completed first-talk projection.");
        var expected=ProjectFirst(projection.Choices);
        if (!Matches(expected,projection))
            throw new InvalidDataException("Elder quest projection contradicts its audited script and item state.");
        return expected;
    }
    public ElderQuestProjection ValidateRepeat(ElderQuestProjection? first,ElderQuestProjection? repeat)
    {
        var baseline=ValidateFirst(first);
        if (repeat==null || repeat.Choices==null)
            throw new InvalidDataException("Elder repeat quest dialogue requires a completed repeat-talk projection.");
        if (repeat.Profile != Fingerprint)
        {
            if (!IsRpu)
            {
                var rpu = new ArroyoElderQuestProfile(true);
                if (repeat.Profile == rpu.Fingerprint) return rpu.ValidateRepeat(first, repeat);
            }
            else
            {
                var vanilla = new ArroyoElderQuestProfile(false);
                if (repeat.Profile == vanilla.Fingerprint) return vanilla.ValidateRepeat(first, repeat);
            }
            throw new InvalidDataException("Elder repeat quest dialogue requires a completed repeat-talk projection.");
        }
        if (!repeat.Complete || repeat.Procedure is not ("Node999" or "Node016"))
            throw new InvalidDataException("Elder repeat quest dialogue requires a completed repeat-talk projection.");
        var expected=ProjectRepeat(baseline,repeat.Choices);
        if (!Matches(expected,repeat))
            throw new InvalidDataException("Elder repeat quest projection contradicts its audited script and item state.");
        return expected;
    }
    private static bool Matches(ElderQuestProjection expected,ElderQuestProjection candidate)=>
        expected.Complete && expected.Procedure==candidate.Procedure && expected.Reaction==candidate.Reaction
        && expected.VicKnown==candidate.VicKnown && expected.QuestGranted==candidate.QuestGranted
        && expected.CapsTransferred==candidate.CapsTransferred && expected.FlaskGranted==candidate.FlaskGranted
        && expected.ClosingMessage==candidate.ClosingMessage && SameScripts(expected.Scripts,candidate.Scripts);
    public static ArroyoElderQuestProfile Create(MapDocument map,Func<string,GameResource> read)
    {
        _=ArroyoElderStateProfile.Create(map,read);
        bool isRpu = map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
        var actor=ArroyoElderSource.Match(map)!;
        var knife = actor.Inventory.SingleOrDefault(i => i.Object.Header.Pid == ElderKnifePid);
        var caps = actor.Inventory.SingleOrDefault(i => i.Object.Header.Pid == CapsPid);
        if (actor.Inventory.Length!=2
            || knife is not {Quantity:1,Object:{Header:{Id:78,Pid:ElderKnifePid,Sid:-1,Flags:8}}}
            || caps is not {Quantity:ElderCapsAmount,Object:{Header:{Id:322,Pid:CapsPid,Sid:-1,Flags:8}}})
            throw new InvalidDataException("Unknown Arroyo elder inventory for quest item transfer.");
        var capsProto=PrototypeCatalog.Read(read("proto/items/00000041.pro"),CapsPid);
        var flask=PrototypeCatalog.Read(read("proto/items/00000267.pro"),FlaskPid);
        if (capsProto.Resource is not {Path:"proto/items/00000041.pro",Size:69,Sha256:CapsPrototypeHash}
            || capsProto is not {Pid:CapsPid,Type:0,Subtype:5,Fid:3,ScriptId:-1,BaseWeight:0,InventoryFid:117440552,MessageId:4100}
            || flask.Resource is not {Path:"proto/items/00000267.pro",Size:69,Sha256:FlaskPrototypeHash}
            || flask is not {Pid:FlaskPid,Type:0,Subtype:5,Fid:41,ScriptId:-1,BaseWeight:2,InventoryFid:117440676,MessageId:26700})
            throw new InvalidDataException("Unknown Arroyo elder quest item prototypes.");
        var globals=GameGlobalFile.Read(read(GameKey));
        string expectedGlobalHash = isRpu ? TempleSpeechProfile.RpuGlobalHash : TempleSpeechProfile.GlobalHash;
        string expectedProgHash = isRpu ? ArroyoElderSource.RpuProgramHash : ArroyoElderSource.ProgramHash;
        if (globals.Source.Sha256!=expectedGlobalHash || globals.Entries[VicKnownGlobal].Value!=0)
            throw new InvalidDataException("Unknown GVAR_DEN_VIC_KNOWN initial state.");
        var program=IntProgram.Read(read("scripts/ahelder.int"));
        if (program.Source.Sha256!=expectedProgHash)
            throw new InvalidDataException("Elder quest program changed during validation.");
        void Span(int start,params (ushort,int?)[] expected)
        {
            var code=program.Instructions.Where(i=>i.Offset>=start).Take(expected.Length).ToArray();
            if (code.FirstOrDefault()?.Offset!=start || !code.Select(i=>(i.Opcode,i.OperandBits)).SequenceEqual(expected))
                throw new InvalidDataException($"Elder quest bytecode changed at {start}.");
        }
        void Adjustment(int start,int delta,int classify,int end)
        {
            Span(start,(0xC001,3),(0xC001,3),(0x80C1,null),(0xC001,delta),(0x8046,null),(0x8039,null),(0x80C2,null),
                (0xC001,0),(0xC001,0),(0x80C1,null),(0xC001,delta),(0x8046,null),(0x8039,null),(0x80C2,null));
            int cursor=classify;
            int[] bounds={-75,-50,-25,-10,10,25,50,75};
            for (int i=0;i<bounds.Length;i++)
            {
                int next=cursor+(i<4 ? 50 : 46),band=i-4;
                var code=new List<(ushort,int?)> {(0xC001,next),(0xC001,0),(0x80C1,null),(0xC001,Math.Abs(bounds[i]))};
                if (bounds[i]<0) code.Add((0x8046,null));
                code.AddRange(new (ushort,int?)[] {(0x8035,null),(0x802F,null),(0xC001,1),(0xC001,Math.Abs(band))});
                if (band<0) code.Add((0x8046,null));
                code.AddRange(new (ushort,int?)[] {(0x80C2,null),(0xC001,end),(0x8004,null)});
                Span(cursor,code.ToArray()); cursor=next;
            }
            Span(cursor,(0xC001,1),(0xC001,4),(0x80C2,null));
        }
        void AdjustmentRpu(int start,int delta,int classify,int end)
        {
            Span(start,(0xC001,3),(0xC001,3),(0x80C1,null),(0xC001,-delta),(0x8039,null),(0x80C2,null),
                (0xC001,0),(0xC001,0),(0x80C1,null),(0xC001,-delta),(0x8039,null),(0x80C2,null));
            int cursor=classify;
            int[] bounds={-75,-50,-25,-10,10,25,50,75};
            for (int i=0;i<bounds.Length;i++)
            {
                int next=cursor+46,band=i-4;
                var code=new List<(ushort,int?)> {
                    (0xC001,next),(0xC001,0),(0x80C1,null),(0xC001,bounds[i]),(0x8035,null),(0x802F,null),
                    (0xC001,1),(0xC001,band),(0x80C2,null),(0xC001,end),(0x8004,null)};
                Span(cursor,code.ToArray()); cursor=next;
            }
            Span(cursor,(0xC001,1),(0xC001,4),(0x80C2,null));
        }
        if (isRpu)
        {
            AdjustmentRpu(13796,10,13844,14226);
            Span(14226,(0xC001,14264),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),(0x8038,null),(0x802F,null),
                (0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null),(0xC001,14302),(0xC001,ArroyoSpecGlobal),(0x80C5,null),
                (0xC001,0),(0x8033,null),(0x802F,null),(0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),
                (0xC001,11),(0xC001,131),(0x811E,null));
            Span(16164,(0xC001,0),(0xC001,0),(0x80BC,null),(0x8138,null),(0xC001,1),(0x8031,null),(0x80BC,null),
                (0xC001,1),(0x8032,null),(0x8046,null),(0x8139,null),(0x801A,null),(0x80BF,null),(0xC001,1),(0x8032,null),(0x8139,null),(0x801A,null));
            Span(16218,(0xC001,FlaskPid),(0xC001,0),(0xC001,0),(0xC001,-1),(0x80B7,null),
                (0xC001,0),(0x8031,null),(0x80BF,null),(0xC001,0),(0x8032,null),(0xC001,FlaskQuantity),(0x8116,null));
            Span(16270,(0xC001,16308),(0xC001,ArroyoSpecGlobal),(0x80C5,null),(0xC001,0),(0x8033,null),(0x802F,null),
                (0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),(0xC001,QuestLocal),(0xC001,1),(0x80C2,null),
                (0xC001,11),(0xC001,159),(0x811E,null),(0xC001,16374),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),
                (0x8038,null),(0x802F,null),(0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null));
            Span(16496,(0xC001,16534),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),(0x8038,null),(0x802F,null),
                (0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null),(0xC001,16572),(0xC001,ArroyoSpecGlobal),(0x80C5,null),
                (0xC001,0),(0x8033,null),(0x802F,null),(0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),
                (0xC001,11),(0xC001,ClosingReplyMessage),(0xC001,50),(0x8120,null));
        }
        else
        {
            Adjustment(15224,10,15276,15674);
            Span(15674,(0xC001,15712),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),(0x8038,null),(0x802F,null),
                (0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null),(0xC001,15750),(0xC001,ArroyoSpecGlobal),(0x80C5,null),
                (0xC001,0),(0x8033,null),(0x802F,null),(0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),
                (0xC001,11),(0xC001,131),(0x811E,null));
            Span(17628,(0xC001,0),(0xC001,0),(0x80BC,null),(0x8138,null),(0xC001,1),(0x8031,null),(0x80BC,null),
                (0xC001,1),(0x8032,null),(0x8046,null),(0x8139,null),(0x801A,null),(0x80BF,null),(0xC001,1),(0x8032,null),(0x8139,null),(0x801A,null));
            Span(17682,(0xC001,FlaskPid),(0xC001,0),(0xC001,0),(0xC001,1),(0x8046,null),(0x80B7,null),
                (0xC001,0),(0x8031,null),(0x80BF,null),(0xC001,0),(0x8032,null),(0xC001,FlaskQuantity),(0x8116,null));
            Span(17736,(0xC001,17774),(0xC001,ArroyoSpecGlobal),(0x80C5,null),(0xC001,0),(0x8033,null),(0x802F,null),
                (0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),(0xC001,QuestLocal),(0xC001,1),(0x80C2,null),
                (0xC001,11),(0xC001,159),(0x811E,null),(0xC001,17840),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),
                (0x8038,null),(0x802F,null),(0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null));
            Span(17962,(0xC001,18000),(0xC001,2),(0xC001,VicKnownGlobal),(0x80C5,null),(0x8038,null),(0x802F,null),
                (0xC001,VicKnownGlobal),(0xC001,2),(0x80C6,null),(0xC001,18038),(0xC001,ArroyoSpecGlobal),(0x80C5,null),
                (0xC001,0),(0x8033,null),(0x802F,null),(0xC001,ArroyoSpecGlobal),(0xC001,1),(0x80C6,null),
                (0xC001,11),(0xC001,ClosingReplyMessage),(0xC001,50),(0x8120,null));
        }
        return new(isRpu);
    }
}
