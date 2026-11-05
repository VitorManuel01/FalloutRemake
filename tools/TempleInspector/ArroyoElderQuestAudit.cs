using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>Read-only audit of Node015, Node007, Node016 and post-quest Node004 (L7==1).</summary>
internal static class ArroyoElderQuestAudit
{
    public static object Create(GameData data,MapDocument map,IntProgram program)
    {
        bool isRpu = map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
        var questProfile=ArroyoElderQuestProfile.Create(map,data.Read);
        var actor=ArroyoElderSource.Match(map) ?? throw new InvalidDataException("Elder actor not found.");
        var protoCatalog=new PrototypeCatalog(new ResourceCatalog(data.Read));
        var caps=protoCatalog.Get(ArroyoElderQuestProfile.CapsPid);
        var flask=protoCatalog.Get(ArroyoElderQuestProfile.FlaskPid);
        int directFirstChoice = isRpu ? 10992 : 11868;
        int directFirstEnd = isRpu ? 14880 : 16348;
        int directAcceptChoice = isRpu ? 10960 : 11836;
        int directAcceptEnd = isRpu ? 16468 : 17934;
        var directPreQuest=questProfile.ProjectFirst(new[] {directFirstChoice,directFirstEnd});
        var directAccept=questProfile.ProjectFirst(new[] {directAcceptChoice,directAcceptEnd});
        int c104 = isRpu ? 10928 : 11804;
        int c128 = isRpu ? 13224 : 14632;
        int c130 = isRpu ? 13288 : 14696;
        int c154 = isRpu ? 16078 : 17542;
        int c160 = isRpu ? 16404 : 17870;
        int c134 = isRpu ? 14378 : 15826;
        int c119 = isRpu ? 12482 : 13870;
        int c121 = isRpu ? 12514 : 13902;
        int c122 = isRpu ? 12586 : 13974;
        int c123 = isRpu ? 12618 : 14006;
        int elderCapsOffset = isRpu ? 232940 : ArroyoElderQuestProfile.ElderCapsOffset;
        object procedures = isRpu ? new
        {
            Node015=new {Index=30,BodyOffset=16162,ReplyMessage=159,SetsLocal7=1,SetsGlobal452=2,SetsGlobal619=1,
                Options=new[] {(16404,160,"Node007",true),(16436,161,"Node009",false),(16468,162,"Node016",true)}},
            Node007=new {Index=22,BodyOffset=13794,ReplyMessage=131,ReactionDelta=-10,SetsGlobal452=2,SetsGlobal619=1,
                Options=new[] {(14346,133,"Node009",false),(14378,134,"Node016",true)}},
            Node016=new {Index=31,BodyOffset=16494,ClosingMessage=163,Opcode="0x8120 (gsay_message)",SetsGlobal452=2,SetsGlobal619=1},
            Node009Boundary=new {Index=24,BodyOffset=14906,OutOfRangeLocal=10,DeclaredLocals=12,BlockedChoiceOffsets=new[] {12554,14346,16436}},
            Node014Note="Procedure 29 (offset 16104) is the hostile float_msg(155..158) branch, not a quest dialogue node"
        }
        : new
        {
            Node015=new {Index=31,BodyOffset=17626,ReplyMessage=159,SetsLocal7=1,SetsGlobal452=2,SetsGlobal619=1,
                Options=new[] {(17870,160,"Node007",true),(17902,161,"Node009",false),(17934,162,"Node016",true)}},
            Node007=new {Index=23,BodyOffset=15222,ReplyMessage=131,ReactionDelta=-10,SetsGlobal452=2,SetsGlobal619=1,
                Options=new[] {(15794,133,"Node009",false),(15826,134,"Node016",true)}},
            Node016=new {Index=32,BodyOffset=17960,ClosingMessage=163,Opcode="0x8120 (gsay_message)",SetsGlobal452=2,SetsGlobal619=1},
            Node009Boundary=new {Index=25,BodyOffset=16374,OutOfRangeLocal=10,DeclaredLocals=10,BlockedChoiceOffsets=new[] {13942,15794,17902}},
            Node014Note="Procedure 30 (offset 17568) is the hostile float_msg(155..158) branch, not a quest dialogue node"
        };
        return new
        {
            Status="ARROYO_ELDER_QUEST_REMINDER_AUDIT_OK",
            questProfile.Fingerprint,
            Items=new
            {
                Caps=new {caps.Pid,caps.Type,caps.Subtype,caps.Fid,caps.ScriptId,caps.BaseWeight,caps.InventoryFid,caps.MessageId,caps.Resource,
                    ElderInventoryKey=questProfile.CapsItemKey,ElderOffset=elderCapsOffset,ElderQuantity=ArroyoElderQuestProfile.ElderCapsAmount},
                Flask=new {flask.Pid,flask.Type,flask.Subtype,flask.Fid,flask.ScriptId,flask.BaseWeight,flask.InventoryFid,flask.MessageId,flask.Resource,
                    CreatedBy=isRpu ? "create_object_sid(267, 0, 0, -1) at 16218..16242; add_mult_objs_to_inven(dude_obj, item, 1) at 16244..16268" : "create_object_sid(267, 0, 0, -1) at 17682..17700; add_mult_objs_to_inven(dude_obj, item, 1) at 17702..17734",
                    Quantity=ArroyoElderQuestProfile.FlaskQuantity},
                ElderInventory=actor.Inventory.Select(e=>new {e.Quantity,e.Object.Key,e.Object.Offset,e.Object.Header.Id,e.Object.Header.Pid,e.Object.Header.Sid}).ToArray()
            },
            Procedures=procedures,
            FirstTalkProjections=new
            {
                DirectAccept=directAccept,
                DirectAcceptWithReminder=questProfile.ProjectFirst(new[] {directAcceptChoice,c160,c134}),
                Node006Accept=questProfile.ProjectFirst(new[] {c104,c128,directAcceptEnd}),
                Node006AcceptWithReminder=questProfile.ProjectFirst(new[] {c104,c128,c160,c134}),
                Node013Accept=questProfile.ProjectFirst(new[] {c104,c130,c154,directAcceptEnd}),
                Node013AcceptWithReminder=questProfile.ProjectFirst(new[] {c104,c130,c154,c160,c134})
            },
            RepeatTalkProjections=new
            {
                PreQuestAccept=questProfile.ProjectRepeat(directPreQuest,new[] {c119,directAcceptEnd}),
                PreQuestAcceptWithReminder=questProfile.ProjectRepeat(directPreQuest,new[] {c119,c160,c134}),
                PreQuestNode013Accept=questProfile.ProjectRepeat(directPreQuest,new[] {c121,c154,directAcceptEnd}),
                PreQuestNode013AcceptWithReminder=questProfile.ProjectRepeat(directPreQuest,new[] {c121,c154,c160,c134}),
                PreQuestReminderOnly=questProfile.ProjectRepeat(directPreQuest,new[] {c122,c134}),
                PostQuestOpening=questProfile.ProjectRepeat(directAccept,Array.Empty<int>()),
                PostQuestImmediateExit=questProfile.ProjectRepeat(directAccept,new[] {c123}),
                PostQuestReminder=questProfile.ProjectRepeat(directAccept,new[] {c122,c134})
            },
            AppliedToWorld=false
        };
    }
}
