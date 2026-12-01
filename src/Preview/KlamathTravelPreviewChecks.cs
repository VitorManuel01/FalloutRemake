using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _klamathTest;

    /// <summary>
    /// KLA-001 in the Godot presentation (--klamath-test, starting in Klamath Downtown): the Mall exit grid on foot, a click on
    /// the Mall manhole that walks next to it and climbs down into the Rat Caves, the elevation-0 ladder down to elevation 2 on
    /// the same map and back, up to the Mall and back to Downtown, all on foot: the Mall's template doors are opened and the
    /// locked ksmalldr picked on the way. The map, elevation and hex shown follow the runtime each time.
    /// </summary>
    private string ScriptedKey(string program, int elevation = 0)
    {
        var map = _map!;
        var sids = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
        return map.AllObjects.Single(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid) && o.Header.Elevation == elevation).Key;
    }

    private async Task CheckKlamathTravel()
    {
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        Assert(_campaign!.CurrentMap == PrologueWorldMap.Downtown, "The Klamath check did not start in Downtown.");
        if (_walkMode) ToggleWalkMode();
        void Arrived(int map, int elevation, string leg)
        {
            Assert(_campaign!.CurrentMap == map && _elevation == elevation && _campaign.Location.Elevation == elevation
                && _walker!.CurrentHex == _campaign.Location.Hex, $"{leg}: shown map {_campaign.CurrentMap}/{_elevation} hex {_walker?.CurrentHex}, runtime {_campaign.Location}.");
        }
        void WalkToExit(int to)
        {
            RequestWalk(ClosestExitTo(to)); _walker!.Advance(2000); UpdateWalkerPosition();
        }
        void Exit(int to) { WalkToExit(to); UseExit(); }
        async Task Climb(int tile, string leg)
        {
            var ladder = _campaign!.Ladders.Single(l => l.Header.Tile == tile);
            var obj = _layout!.Objects.Single(o => o.Source.Key == ladder.Key);
            Assert(FriendlyCanInteract(obj), $"{leg}: the ladder is not usable by a click.");
            int map = _campaign.CurrentMap, elevation = _elevation;
            Assert(FriendlyTalkApproach(obj) != null, $"{leg}: no hex next to the ladder is reachable from {_walker!.CurrentHex}.");
            BeginFriendlyInteraction(obj);
            for (int i = 0; i < 40 && _campaign.CurrentMap == map && _elevation == elevation; i++)
            { _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
        }

        async Task OpenDoor(int tile)
        {
            // Walk next to the door, pick it when map_enter locked it (Lockpick forced to success; the roll is the skill
            // system's own test), then open it with the HUD's door use.
            var door = _layout!.Objects.Single(o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == tile && o.Source.Header.Elevation == _elevation);
            string key = door.Source.Key;
            int? approach = ClosestDoorApproach(door, _navigation!.ReachableFrom(_walker!.CurrentHex), _navigation);
            Assert(approach != null, $"No reachable hex next to the door at {tile}.");
            RequestWalk(approach!.Value); _walker.Advance(2000); UpdateWalkerPosition(); await Frames(1);
            if (_doors!.Get(key)!.IsLocked)
            {
                int xp = _campaign!.Experience;
                var pick = _doors.UseLockpick(key, _walker.CurrentHex, _elevation, false, _ => SkillRollOutcome.Success);
                Assert(pick.Status == DoorUseStatus.Ready && _campaign.Experience > xp && !_doors.Get(key)!.IsLocked, $"The template lock at {tile} was not picked ({pick.Status}).");
            }
            Assert(UseDoor(key) == DoorUseStatus.Ready, $"The door at {tile} did not open.");
            for (int i = 0; i < 120 && IsDoorAnimating(key); i++) await Frames(1);
            RefreshReachability();
            Assert(_doors.Get(key)!.IsOpen, $"The door at {tile} is not open.");
        }

        async Task OpenRouteTo(PreviewObject npc)
        {
            foreach (int tile in new[] { 19124, 16726, 23290, 23476 })
            {
                if (FriendlyTalkApproach(npc) != null) break;
                var door = _layout!.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Door && o.Source.Header.Tile == tile && o.Source.Header.Elevation == _elevation);
                if (door != null && _doors!.Get(door.Source.Key) is { IsOpen: false, IsLocked: false }
                    && ClosestDoorApproach(door, _navigation!.ReachableFrom(_walker!.CurrentHex), _navigation) != null) await OpenDoor(tile);
            }
        }

        async Task TalkTo(PreviewObject npc)
        {
            await OpenRouteTo(npc);
            Assert(FriendlyTalkApproach(npc) != null, $"No dialogue route to {npc.Source.Key}.");
            BeginFriendlyInteraction(npc);
            for (int i = 0; i < 60 && _villageDialogue == null; i++)
            {
                _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1);
            }
            Assert(_villageDialogue is ClassicDialogueWindow, $"Dialogue did not open for {npc.Source.Key}.");
        }

        async Task Choose(params string[] procedures)
        {
            var node = _campaign!.ActiveScriptTalk;
            int index = node == null ? -1 : Array.FindIndex(node.OptionProcedureNames, p => procedures.Contains(p, StringComparer.OrdinalIgnoreCase));
            Assert(index >= 0 && _villageDialogue is ClassicDialogueWindow,
                $"Expected {string.Join("/", procedures)}, got {string.Join(",", node?.OptionProcedureNames ?? Array.Empty<string>())}.");
            ((ClassicDialogueWindow)_villageDialogue!).Choose(index);
            await Frames(1);
        }

        // KLA-001 3D humans: Downtown's townsfolk stand on FO4 presets in the outfit of their original art (KlamathNpcCatalog).
        PreviewObject[] townsfolk = _layout!.Objects.Where(o => o.Kind == PreviewKind.Critter && ResolveKlamathNpc(o) != null).ToArray();
        PreviewObject DowntownNpc(string script) => townsfolk.Single(o => ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == script);
        bool Dressed(PreviewObject npc, NpcGarmentKind garment) => _creatureModels.TryGetValue(npc.Source.Key, out ActorRig? rig)
            && rig.Player is { } player && player.HasAnimation("Idle") && IsInstanceValid(rig.Model)
            && rig.Model.HasMeta("npc_garment") && (string)rig.Model.GetMeta("npc_garment") == garment.ToString();
        Assert(Dressed(DowntownNpc("kcsulik"), NpcGarmentKind.ArroyoCameronMale) && Dressed(DowntownNpc("kcmaida"), NpcGarmentKind.StreetWarrior)
            && Dressed(DowntownNpc("kctorr"), NpcGarmentKind.ArroyoCameronMale)
            && townsfolk.Length >= 25 && townsfolk.All(o => _creatureModels.ContainsKey(o.Source.Key)),
            $"Downtown's townsfolk are not dressed on their presets ({townsfolk.Length} cast, {townsfolk.Count(o => _creatureModels.ContainsKey(o.Source.Key))} rigged).");
        PreviewObject[] children = _layout.Objects.Where(o => o.Kind == PreviewKind.Critter
            && o.Source.Header.Pid is KlamathCreatureCatalog.ChildMalePid or KlamathCreatureCatalog.ChildFemalePid).ToArray();
        Assert(children.Length == 6 && children.All(c => _creatureModels.TryGetValue(c.Source.Key, out ActorRig? kid)
            && kid.Spec.Path == (c.Source.Header.Pid == KlamathCreatureCatalog.ChildMalePid ? KlamathCreatureCatalog.ChildMaleModel : KlamathCreatureCatalog.ChildFemaleModel)
            && kid.Player?.HasAnimation("WalkForward") == true), $"Downtown's {children.Length} children do not carry their FO4 child models.");
        // The townsfolk's float_msg balloons (TakeScriptFloats) anchor above the head of the model that floated them: a child's
        // sits lower than an adult's.
        PreviewObject girl = townsfolk.FirstOrDefault(o => ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "kcbgirl") ?? townsfolk[0];
        ShowFloatingSpeech(girl.Source.Key, "Go talk to Sally if you want some action.", 8);
        ShowFloatingSpeech(children[0].Source.Key, "::Giggle::", 8);
        Assert(_floatingSpeech.ContainsKey(girl.Source.Key) && TryGetActorHeadWorldPosition(girl.Source.Key, out Vector3 girlHead)
            && TryGetActorHeadWorldPosition(children[0].Source.Key, out Vector3 kidHead)
            && kidHead.Y - _creatureModels[children[0].Source.Key].Node.GlobalPosition.Y < girlHead.Y - _creatureModels[girl.Source.Key].Node.GlobalPosition.Y,
            "The townsfolk's balloons do not anchor above their Klamath models.");
        ClearFloatingSpeech();
        // zswsign: with karma 0 and no childkiller reputation, Downtown's two Wanted Signs stay hidden (map_enter_p_proc).
        PreviewObject[] wanted = _layout.Objects.Where(o => ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "zswsign").ToArray();
        Assert(wanted.Length == 2 && wanted.All(o => o.Hidden), $"Downtown's {wanted.Length} Wanted Signs are not hidden for a dude with clean karma.");
        GD.Print($"KLA001_TOWNSFOLK_MODELS_OK: {townsfolk.Length} Downtown humans stand on FO4 presets; Sulik and Torr in tribal wear, Maida in leather; {children.Length} children on the FO4 child models.");

        Exit(PrologueWorldMap.Mall); await Frames();
        Arrived(PrologueWorldMap.Mall, 0, "Downtown→Mall");
        // On foot to the manhole (the RPU route of --klamath-travel-report): an unscripted door, two zimtldor and the locked ksmalldr.
        int startXp = _campaign!.Experience;
        foreach (int tile in new[] { 21306, 22100, 21496, 18090 }) await OpenDoor(tile);
        Assert(_campaign.Experience == startXp + 45, $"Picking ksmalldr gave {_campaign.Experience - startXp} XP, not 45.");
        await Climb(10690, "manhole");
        Arrived(PrologueWorldMap.RatCaves, 0, "manhole→Rat Caves");
        // KLA-001 3D creatures: every elevation's rodents carry the models of KlamathCreatureCatalog, skinned and with their clips.
        bool Rigged(PreviewObject critter, string model) => _creatureModels.TryGetValue(critter.Source.Key, out ActorRig? rig)
            && rig.Spec.Path == model && rig.Player is { } player && player.HasAnimation("Idle") && player.HasAnimation("Death1");
        var rodentsSeen = new Dictionary<int, int>();
        void CheckRodents()
        {
            foreach (var (pid, model) in new[] { (KlamathCreatureCatalog.RatPid, KlamathCreatureCatalog.RatModel),
                (KlamathCreatureCatalog.MoleRatPid, KlamathCreatureCatalog.MoleRatModel), (KlamathCreatureCatalog.KeengRaatPid, KlamathCreatureCatalog.KeengRaatModel),
                (KlamathCreatureCatalog.RepairBotPid, KlamathCreatureCatalog.RepairBotModel) })
            {
                PreviewObject[] here = _layout!.Objects.Where(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == pid).ToArray();
                Assert(here.All(r => Rigged(r, model)), $"Rat Caves elevation {_elevation}: PID {pid:X} has no model (architecture {ArchitectureActive}).");
                rodentsSeen[pid] = rodentsSeen.GetValueOrDefault(pid) + here.Length;
            }
        }
        CheckRodents();
        Assert(_campaign!.Location == new ActorLocation(PrologueWorldMap.RatCaves, 0, 16948, 3), $"The manhole left the dude at {_campaign.Location}.");
        await Climb(20090, "Rat Caves ladder down");
        Arrived(PrologueWorldMap.RatCaves, 2, "Rat Caves 0→2");
        var keeng = _layout!.Objects.Single(o => o.Source.Header.Sid == KlamathRats.KeengSid && o.Source.Header.Pid == KlamathRats.KeengPid);
        var ratEncounter = _campaign.FindManualEncounter(_campaign.Location)
            ?? throw new InvalidOperationException("The lower Rat Caves have no encounter.");
        StartCombat(ratEncounter, manual: true);
        Assert(_combat?.Combatants.SingleOrDefault(c => c.Id == keeng.Source.Key) is { Team: KlamathRats.Team, Ai.Number: KlamathRats.KeengPacket }
            && _combat.Combatants.Count(c => !c.IsPlayer && c.Team == KlamathRats.Team) > 1,
            "The Rat Caves combat view did not bind Keeng Ra'at and the original rodents.");
        DiscardCombat();
        GD.Print("KLA001_RAT_ENCOUNTER_OK: the lower cave combat view bound Keeng Ra'at and the original rodents to the verified team and AI.");
        Assert(Rigged(keeng, KlamathCreatureCatalog.KeengRaatModel), "Keeng Ra'at has no model.");
        CheckRodents();

        await Climb(17072, "Rat Caves ladder to the dynamite shelf");
        Arrived(PrologueWorldMap.RatCaves, 1, "Rat Caves 2→1");
        CheckRodents();
        Assert(rodentsSeen.Values.All(n => n > 0), $"Rodents seen per PID: {string.Join(", ", rodentsSeen.Select(p => $"{p.Key:X}={p.Value}"))}.");
        GD.Print($"KLA001_CREATURE_MODELS_OK: Keeng Ra'at, {rodentsSeen[KlamathCreatureCatalog.RatPid]} rats, {rodentsSeen[KlamathCreatureCatalog.MoleRatPid]} mole rats and the Repair Bot across the Rat Caves carry their skinned FO4 models.");
        var shelf = _layout!.Objects.Single(o => o.Source.Header.Tile == 15885 && o.Source.Inventory.Any(i => i.Object.Header.Pid == 51));
        string dynamiteKey = shelf.Source.Inventory.Single(i => i.Object.Header.Pid == 51).Object.Key;
        int? shelfApproach = FriendlyTalkApproach(shelf);
        Assert(shelfApproach != null && RequestWalk(shelfApproach.Value).Status == RouteStatus.Ready, "No route to the native dynamite shelf.");
        _walker!.Advance(2000); UpdateWalkerPosition();
        Assert(_campaign.TakeItem(shelf.Source.Key, dynamiteKey, 1, false) == ItemTakeStatus.Ready, "The shelf dynamite could not be taken.");
        await Climb(14918, "Rat Caves ladder to the supports");
        Arrived(PrologueWorldMap.RatCaves, 2, "Rat Caves 1→2");
        Assert(RequestWalk(17898).Status == RouteStatus.Ready, "The native blast position was unreachable.");
        _walker!.Advance(2000); UpdateWalkerPosition();

        CarriedItem dynamite = _campaign.Carried.Single(i => i.Source.Key == dynamiteKey);
        ulong trapSeed = 1;
        while (new Runtime.Combat.SeededCombatRandom(trapSeed).Between(1, 100) > _campaign.Sheet.Skill(CharacterSkill.Traps)) trapSeed++;
        _combatSeed = trapSeed;
        OpenExplosivePreparation(dynamite);
        Assert(_explosivePreparation?.Plan?.ActivePid == 206, "SET TIMER did not resolve the original armed dynamite.");
        ((BaseButton)_explosivePreparation!.FindChild("TimerDoneAction", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
        _combatSeed = null;
        Assert(_placedUseNodes.Count == 1 && _placedUseNodes.Values.Single().GetMeta("active_pid").AsInt32() == 206,
            "The placed dynamite did not project the armed PID.");
        Assert(RequestWalk(17306).Status == RouteStatus.Ready, "The safe retreat was unreachable.");
        _walker!.Advance(2000); UpdateWalkerPosition();
        int beforeCollapseXp = _campaign.Experience;
        ApplyGameTime(_campaign.ItemUses.Single(u => u.Allocation.ItemKey == dynamiteKey).Allocation.RemainingTicks);
        Assert(_campaign.RatCollapseStage == 1 && _shownRatCollapseStage == 1 && _placedUseNodes.Count == 0,
            "The live fuse did not trigger the first support and refresh the cave.");
        ApplyGameTime(90);
        Assert(_campaign.RatCollapseStage == 4 && _shownRatCollapseStage == 4 && _campaign.Experience == beforeCollapseXp + 600
            && _layout!.Objects.Any(o => o.Source.Key.StartsWith("rat-cave-rubble:", StringComparison.Ordinal))
            && !_navigation!.Walkable(17505) && _campaign.Location.Hex == 17306,
            "The cave-in did not rebuild the view and navigation with the original rubble and reward.");
        GD.Print("KLA001_RAT_COLLAPSE_OK: original shelf dynamite armed in SET TIMER, native support chain refreshed the rubble and navigation.");
        await Climb(18712, "Rat Caves ladder up");
        Arrived(PrologueWorldMap.RatCaves, 0, "Rat Caves 2→0");
        await Climb(16748, "Rat Caves ladder to the Mall");
        Arrived(PrologueWorldMap.Mall, 0, "Rat Caves→Mall");
        Assert(_campaign.Location.Hex == 11092, $"The Rat Caves ladder came up at {_campaign.Location}.");
        Exit(PrologueWorldMap.Downtown); await Frames();
        Arrived(PrologueWorldMap.Downtown, 0, "Mall→Downtown");
        Assert(_campaign.EnteredMaps.SequenceEqual(new[] { 9, 10, 11 }) && _campaign.KlamathEntranceOpen(PrologueWorldMap.Mall),
            "The visits did not open the Mall entrance.");

        var ardin = _layout!.Objects.Single(o => o.Source.Key == ScriptedKey(ScriptDialogueProfile.ArdinProgram));
        var beforeArdin = new PreviewWorldMapSession(_campaign, new GameData(_directory!), _mapCatalog);
        Assert(beforeArdin.Areas.All(a => a.AreaId != PrologueWorldMap.ToxicCavesArea), "Toxic Caves were listed before Ardin's directions.");
        await TalkTo(ardin);
        foreach (string node in new[] { "Node008", "Node023", "Node024", "Node025" }) await Choose(node);
        Assert(_campaign.ActiveScriptTalk?.ReplyMessage == 350, "Ardin did not give the directions to Toxic Caves.");
        await Choose("Node970");
        if (_campaign.ActiveScriptTalk is { Stop: IntDialogueStop.AwaitingMessage } && _villageDialogue is ClassicDialogueWindow line)
        {
            line.Choose(0);
            await Frames(1);
        }
        if (_campaign.ActiveScriptTalk != null) await Choose("Node999");
        Assert(_villageDialogue == null && _campaign.WorldMapAreaKnown(PrologueWorldMap.ToxicCavesArea),
            "Ardin's directions did not reveal the caves after the conversation.");

        Exit(TempleTravel.WorldMapDestination); await Frames();
        var worldMap = _worldMapWindow ?? throw new InvalidOperationException("Downtown did not open the world map.");
        worldMap.ClickTownTab(PrologueWorldMap.ToxicCavesArea);
        Assert(worldMap.AdvanceMarchToDestination() is { ArrivedAtTarget: true, ArrivedArea.AreaId: PrologueWorldMap.ToxicCavesArea },
            "The world-map tab did not guide the march to Toxic Caves.");
        worldMap.ClickTownTab(PrologueWorldMap.ToxicCavesArea); await Frames();
        Arrived(PrologueWorldMap.ToxicCaves, 0, "Toxic Caves direct entry");
        Assert(_campaign.Location == new ActorLocation(PrologueWorldMap.ToxicCaves, 0, 20100, 0), "Toxic Caves used the wrong MAP entry.");

        var caveGeckos = _layout!.Objects.Where(o => o.Source.Header.Pid is LittleGeckoPid or GoldenGeckoPid).ToArray();
        Assert(caveGeckos.Count(o => o.Source.Header.Pid == LittleGeckoPid) == 2
            && caveGeckos.Count(o => o.Source.Header.Pid == GoldenGeckoPid) == 3, "The Toxic Caves entrance did not show the five native geckos.");
        var entranceGecko = caveGeckos.Single(o => o.Source.Header.Tile == 20314);
        Assert(_campaign.FindEncounter(_campaign.Location)?.InitiatorKey == entranceGecko.Source.Key,
            "The Little Gecko that sees the original Toxic Caves arrival did not request combat.");
        var geckoEncounter = _campaign.FindManualEncounter(_campaign.Location)
            ?? throw new InvalidOperationException("The Toxic Caves entrance has no gecko encounter.");
        StartCombat(geckoEncounter, manual: true);
        Assert(_combat != null && caveGeckos.All(o => _bodies[o.Source.Key].Visible && _combat.Combatants.Any(c => c.Id == o.Source.Key
            && c.Team == 49 && c.Ai?.Number == 26 && c.HitPoints == (o.Source.Header.Pid == GoldenGeckoPid ? 45 : 25))),
            "The Toxic Caves combat view did not bind the native Little and Golden Geckos to their team and AI.");
        DiscardCombat();
        GD.Print("KLA001_TOXIC_GECKOS_OK: the entrance Little Gecko noticed the player, and the combat view bound both native species to team 49 and AI packet 26.");

        const int dryGooEdge = 19893, wetGooEdge = 19692;
        void WalkGooCheck(int tile)
        {
            Assert(RequestWalk(tile).Status == RouteStatus.Ready, $"No route to the goo test hex {tile}.");
            _walker!.Advance(2000);
            UpdateWalkerPosition();
            Assert(_campaign.Location.Hex == tile, $"The goo walk did not reach {tile}.");
        }
        _gooInChecks = true;
        try
        {
            int hp = _campaign.HitPoints;
            WalkGooCheck(dryGooEdge);
            Assert(_campaign.HitPoints == hp, "The dry route to the pool damaged the player.");
            WalkGooCheck(wetGooEdge);
            Assert(_campaign.HitPoints == hp - 2 && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 132) == 2
                && _campaign.Radiation == 0, "The animated walk into the western pool did not apply 2 plasma HP and exposure.");
            WalkGooCheck(dryGooEdge);
            Assert(_campaign.HitPoints == hp - 2, "Leaving the pool caused another hit.");
        }
        finally { _gooInChecks = false; }
        GD.Print("KLA001_TOXIC_GOO_OK: the walking view crossed a native spatial, took 2 plasma damage and gained exposure without radiation.");

        await Climb(20879, "Toxic Caves ladder down");
        Arrived(PrologueWorldMap.ToxicCaves, 1, "Toxic Caves 0→1");
        Assert(_campaign.Location.Hex == 15348, $"The cave ladder left the player at {_campaign.Location}.");
        async Task<Vector2> FrameInteractionObject(PreviewObject target)
        {
            var position = _bodies[target.Source.Key].GlobalPosition;
            SetCameraFollow(false);
            _focus = new Vector3(position.X, 0, position.Z);
            _camera.Size = DefaultGameplayZoom;
            UpdateCamera();
            await Frames(2);
            Vector2 centre = _camera.UnprojectPosition(position);
            var candidates = from y in Enumerable.Range(-4, 9) from x in Enumerable.Range(-4, 9)
                orderby x * x + y * y select centre + new Vector2(x * 3, y * 3);
            Vector2? picked = candidates.Where(p => !_hud.MouseOverPanelAt(p)
                && InteractionObjectAtScreen(p)?.Source.Key == target.Source.Key).Select(p => (Vector2?)p).FirstOrDefault();
            Assert(picked.HasValue, $"The object at {target.Source.Header.Tile} was not pickable on screen"
                + $" (centre {centre}, picked {InteractionObjectAtScreen(centre)?.Source.Header.Tile}, shown {VisibleObject(target)}).");
            return picked!.Value;
        }

        async Task UseToxicSkill(PreviewObject target, int skill, string hint)
        {
            Vector2 screen = await FrameInteractionObject(target);
            BeginSkilldexTargeting(skill);
            UpdateFriendlyHover(screen, FriendlyHoverDelay + .05);
            Assert(FriendlyInteractionHint.Contains(hint) && TryFriendlyClick(screen), "Skilldex did not target the Toxic Caves object.");
            for (int i = 0; i < 60 && _friendlyPending != null; i++)
            {
                _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1);
            }
            Assert(_friendlyPending == null && !_walker!.Moving, "The Toxic Caves skill approach did not finish.");
        }

        PreviewObject? liftDoor = null;
        if (IsRpu)
        {
            liftDoor = _layout!.Objects.Single(o => IsToxicElevatorDoor(o.Source.Key));
            await UseToxicSkill(liftDoor, CharacterSkill.Lockpick, "Arrombar");
            Assert(_hud.Modular.LogText.Contains("A porta do elevador não tem energia.")
                && _doors!.Get(liftDoor.Source.Key) is { IsLocked: true, IsOpen: false },
                "Skilldex bypassed the unpowered Toxic Caves elevator lock.");
        }
        string smileyKey = ScriptedKey(KlamathSmiley.Program, 1);
        PreviewObject SmileyView() => _layout!.Objects.Single(o => o.Source.Key == smileyKey);
        await OpenDoor(18252);
        if (liftDoor != null)
        {
            var generator = _layout!.Objects.Single(o => IsToxicGenerator(o.Source.Key));
            Assert(_campaign.Sheet.Skill(CharacterSkill.Repair) > 40 && !_campaign.ToxicElevatorPowered
                && _campaign.ToxicElevatorStops.Count == 0, "The elevator check lacks its initial player and generator state.");
            var prior = _toxicMachineRandom;
            _toxicMachineRandom = new FixedRandom(1);
            try { await UseToxicSkill(generator, CharacterSkill.Repair, "Reparos"); }
            finally { _toxicMachineRandom = prior; }
            Assert(_campaign.ToxicElevatorPowered && _hud.Modular.LogText.Contains("Você consertou o gerador e ligou o elevador."),
                "The live Repair action did not power the Toxic Caves elevator.");
            await UseToxicSkill(liftDoor, CharacterSkill.Lockpick, "Arrombar");
            Assert(_hud.Modular.LogText.Contains("Você precisa de um arrombador eletrônico")
                && _doors!.Get(liftDoor.Source.Key) is { IsLocked: true, IsOpen: false } && _toxicElevator == null,
                "Skilldex opened the powered electronic lock or showed the lift outside its native spatial.");
            GD.Print("KLA001_TOXIC_GENERATOR_OK: native Skilldex Repair powered the lift; its electronic door rejected ordinary Lockpick before and after repair.");

            // The authentic lockpick sources are outside the campaign. Stage only this presentation check at the original lift arrival.
            ActorLocation atGeneratorLevel = _campaign.Location;
            try
            {
                _campaign.Current.Travel.Arrive(new ActorLocation(PrologueWorldMap.ToxicCaves, 2, 14480, 2));
                ChangeElevation(2);
                await Frames();
                var sentry = _layout!.Objects.Single(o => o.Source.Header is { Pid: 0x0100004E, Sid: 0x04000010 });
                Assert(_bodies[sentry.Source.Key].Visible, "The native Sentry Bot was not shown at the basement arrival.");
                Assert(_creatureModels.TryGetValue(sentry.Source.Key, out ActorRig? sentryRig) && sentryRig.Spec.Path == KlamathCreatureCatalog.SentryBotModel
                    && sentryRig.Player?.HasAnimation("Attack1") == true, "The Sentry Bot does not carry its FO4 model.");
                Assert(RequestWalk(15074).Status == RouteStatus.Ready, "The basement corridor was not reachable from the lift.");
                _walker!.Advance(2000); UpdateWalkerPosition();
                var encounter = _campaign.FindEncounter(_campaign.Location);
                Assert(encounter?.InitiatorKey == sentry.Source.Key, "The native Sentry Bot did not detect the approaching player.");
                StartCombat(encounter!);
                Assert(_combat?.Active is { HitPoints: 120, Team: 154, Ai.Number: 32, Weapon: { Pid: 270, Rounds: 6 } } bot
                    && bot.Id == sentry.Source.Key, "The combat view did not bind the native Sentry Bot and loaded launcher.");
                GD.Print("KLA001_TOXIC_SENTRY_OK: the displayed native Sentry initiated combat with team 154, packet 32 and its loaded rocket launcher.");
            }
            finally
            {
                DiscardCombat();
                _campaign.Current.Travel.Arrive(atGeneratorLevel);
                ChangeElevation(atGeneratorLevel.Elevation);
                await Frames();
            }
        }
        await TalkTo(SmileyView());
        foreach (string node in new[] { "Node005", "Node007", "Node008", "Node009", "Node970" }) await Choose(node);
        Assert(_villageDialogue == null && _campaign.SmileyEscort is { Elevation: 1, Hex: 18651 }
            && _campaign.PartyMembers().All(o => o.Key != smileyKey), "Smiley's dialogue did not start the temporary escort.");

        void CheckShownEscort()
        {
            var actor = _campaign.WalkingEscortActor(smileyKey);
            var body = _bodies[smileyKey];
            Assert(actor != null && actor.Header.Elevation == _elevation && body.Visible
                && _lookup[body.GetInstanceId()].Source.Header.Tile == actor.Header.Tile
                && body.Position.DistanceTo(Point(FalloutGrid.HexCenter(actor.Header.Tile) - _layout!.Origin,
                    Dimensions(PreviewKind.Critter).Y / 2)) < .01f, "The shown escort did not match Smiley's current location.");
        }

        string upKey = _campaign.Ladders.Single(l => l.Header.Tile == 15148).Key;
        var up = _layout!.Objects.Single(o => o.Source.Key == upKey);
        int? approach = FriendlyTalkApproach(up);
        Assert(approach != null, "No route back to the upper Toxic Caves ladder.");
        var ascentPath = _navigation!.ReachableFrom(_walker!.CurrentHex, h => !IsHexInPlayableBounds(h)).PathTo(approach!.Value);
        Assert(ascentPath.Length > 25, "The return path through the Toxic Caves was too short to check the escort.");
        Assert(RequestWalk(ascentPath[25]).Status == RouteStatus.Ready, "The escort walk did not start.");
        _walker.Advance(2000); UpdateWalkerPosition();
        Assert(_critterRunPlayback.ContainsKey(smileyKey) && _campaign.SmileyEscort?.Hex is int followerTile && followerTile != 18651,
            "Smiley did not follow the walk from his original cave hex.");
        AdvanceCritterRuns(1000);
        CheckShownEscort();

        await Climb(15148, "Toxic Caves ladder up with Smiley");
        Arrived(PrologueWorldMap.ToxicCaves, 0, "Smiley follows Toxic Caves 1→0");
        CheckShownEscort();
        if (IsRpu)
        {
            OpenBag(); await Frames();
            Assert(_bag?.FindChild("BagCompanionsAction", true, false) is Button { Visible: false },
                "The temporary escort appeared in the companion inventory.");
            CloseBag();

            var escortNode = _bodies[smileyKey];
            var encounter = _campaign.FindManualEncounter(_campaign.Location)
                ?? throw new InvalidOperationException("The upper cave offered no live geckos for Smiley's escort combat check.");
            StartCombat(encounter, manual: true);
            try
            {
                var fighter = _combat!.Combatants.SingleOrDefault(c => c.Id == smileyKey);
                Assert(fighter is { IsPlayer: false, PartyMember: false, Ai.Number: 24, Elevation: 0 }
                    && fighter.Team == _combat.Get("player").Team
                    && _hud.InitiativeBar.SlotButtonFor(smileyKey) != null
                    && ReferenceEquals(_bodies[smileyKey], escortNode)
                    && _lookup[escortNode.GetInstanceId()].Source.Header.Tile == fighter.Hex
                    && escortNode.Position.DistanceTo(CombatPoint(fighter, fighter.Hex)) < .01f,
                    "The original Smiley body did not join as an autonomous ally on the new elevation.");
                var escortScreen = _camera.UnprojectPosition(escortNode.GlobalPosition);
                Assert(EnemyAtScreen(escortScreen)?.Id != smileyKey, "The combat picker offered the allied escort as an enemy.");
            }
            finally { DiscardCombat(); SyncWorldAfterCombat(); }
            CheckShownEscort();
            GD.Print("KLA001_SMILEY_COMBAT_OK: the same visible escort joined the gecko fight on the upper level as an autonomous ally, outside the companion inventory.");
        }
        Assert(RequestWalk(KlamathSmiley.RescueHex).Status == RouteStatus.Ready, "The route to Smiley's departure point was unavailable.");
        _walker!.Advance(2000); UpdateWalkerPosition(); AdvanceCritterRuns(1000);
        Assert(_campaign.SmileyRescued && _campaign.SmileyEscort == null && _bodies[smileyKey].Visible,
            "Smiley did not finish the escort at the cave departure point.");

        Exit(TempleTravel.WorldMapDestination); await Frames();
        worldMap = _worldMapWindow ?? throw new InvalidOperationException("Toxic Caves did not open the world map.");
        Assert(_campaign.WorldMapPosition == PrologueWorldMap.ToxicCavesPosition, "Exiting Toxic Caves opened the map at the wrong area.");
        worldMap.ClickTownTab(PrologueWorldMap.KlamathArea);
        Assert(worldMap.AdvanceMarchToDestination() is { ArrivedAtTarget: true, ArrivedArea.AreaId: PrologueWorldMap.KlamathArea },
            "The march from Toxic Caves did not return to Klamath.");
        worldMap.ClickTownTab(PrologueWorldMap.KlamathArea);
        Assert(worldMap.SelectEntrance(PrologueWorldMap.Downtown), "Downtown's entrance was unavailable after the march.");
        await Frames();
        Arrived(PrologueWorldMap.Downtown, 0, "Toxic Caves return to Downtown");
        GD.Print("KLA001_TOXIC_CAVES_OK: Ardin revealed the area, the world map entered the original cave and its exit led back to Downtown.");
        Assert(_campaign.SmileyTownActor(PrologueWorldMap.Downtown) is { Header.Tile: KlamathSmiley.TownHex } townSmiley
            && _layout!.Objects.Count(o => o.Source.Key == townSmiley.Key) == 1 && _bodies[townSmiley.Key].Visible
            && FriendlyCanInteract(_layout.Objects.Single(o => o.Source.Key == townSmiley.Key)),
            "Downtown did not show the rescued Smiley at the original town destination.");
        GD.Print("KLA001_SMILEY_ESCORT_OK: Smiley followed through the Toxic Caves, reached the original rescue point, and appeared for dialogue in Downtown.");

        // KLA-001 4b: Maida's kcmaida.int through the window to maida_barter; gdialog_barter opens the barter screen with the
        // goods her box's own restock (kibbox.int) created on entering Downtown.
        if (_campaign.HasScriptedDialogue(ScriptedKey("scripts/kcmaida.int")))
        {
            var maida = _layout!.Objects.Single(o => o.Source.Key == ScriptedKey("scripts/kcmaida.int"));
            // The unlocked doors --klamath-talk-report's walk opens on the way (Buckner's store and its neighbours).
            await TalkTo(maida);
            await Choose("Node007"); await Choose("maida_barter");
            Assert(_barterWindow != null && _campaign.ActiveScriptTalk?.BarterRequest != null
                && _campaign.InspectBarter(maida.Source.Key, false)?.Stock.Any(l => l.Owner != maida.Source.Key) == true,
                "gdialog_barter did not open the barter screen with Maida's box goods.");
            CloseBarterWindow(); _campaign.AbandonScriptTalk(); CloseVillageDialogue(); await Frames();
            GD.Print("KLA001_BARTER_OK: Maida's maida_barter opened the barter screen with her box's restocked goods.");

            var sajag = _layout.Objects.Single(o => o.Source.Key == ScriptedKey("scripts/kcsajag.int"));
            await OpenRouteTo(sajag);
            Assert(FriendlyTalkApproach(sajag) != null, "Sajag cannot be reached for Steal.");
            BeginFriendlyInteraction(sajag, CharacterSkill.Steal);
            for (int i = 0; i < 60 && _villageDialogue == null; i++)
            {
                _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1);
            }
            Assert(_villageDialogue is ClassicDialogueWindow && _campaign.StealItems is { Length: > 0 }, "Sajag's Steal window did not offer an item.");
            var beforeRoll = _campaign.ScriptRandom;
            var rolls = new Queue<int>(new[] { 100, 100, 1, 100 });
            _campaign.ScriptRandom = (min, max) => Math.Clamp(rolls.TryDequeue(out int roll) ? roll : max, min, max);
            try
            {
                ((ClassicDialogueWindow)_villageDialogue!).Choose(0);
                Assert(_campaign.StealTarget == null && _villageDialogue == null, "Caught theft did not close the window.");
                _combatEncounters = true;
                CheckEncounter();
                Assert(_combat?.Active is { } attacker && attacker.Id == sajag.Source.Key && attacker.Weapon.Pid == 5,
                    "Sajag did not start combat with the club after catching the theft.");
            }
            finally { _campaign.ScriptRandom = beforeRoll; _combatEncounters = false; DiscardCombat(); }
            GD.Print("KLA001_STEAL_COMBAT_OK: Sajag caught a theft in the Skilldex window and opened combat with the club.");

            // Fund only this UI fixture. The inspector's RPU scenario collects real caps and checks the save round trips.
            var data = new GameData(_directory!);
            var caps = new PrototypeCatalog(new ResourceCatalog(data.Read)).Get(41);
            var cash = WorldSession.SpawnedItem($"grant:script:{_campaign.CurrentMap}:{maida.Source.Key}:41", _campaign.CurrentMap, caps);
            _campaign.Current.Items.GrantScriptItem(maida.Source.Key, cash, caps, 350);
            int beforeXp = _campaign.Experience;
            await TalkTo(maida);
            foreach (var procedure in new[] { "Node005", "Node013", "Node014", "Node015", "Node016", "Node017", "Node018" })
                await Choose(procedure);
            await Choose("Node945", "Node955");
            await Choose("barter_for_sulik");
            await Choose("Node999");
            Assert(_campaign.Experience == beforeXp + 500 && !_campaign.Carried.Any(i => i.Source.Header.Pid == 41)
                && _campaign.PartyMembers().Count == 0, "Maida's payment did not settle before Sulik's own dialogue.");

            var sulik = _layout.Objects.Single(o => o.Source.Key == ScriptedKey(KlamathSulik.Program));
            await TalkTo(sulik);
            foreach (var procedure in new[] { "Node044", "Node052", "Node053", "Node800", "Node999" }) await Choose(procedure);
            Assert(_campaign.PartyMembers().SingleOrDefault()?.Key == sulik.Source.Key && _campaign.Experience == beforeXp + 500,
                "Sulik did not join from dialogue, or joining changed the payment XP.");
            OpenBag(); await Frames();
            Assert(_bag?.FindChild("BagCompanionsAction", true, false) is Button { Visible: true }, "The bag did not expose companions.");
            OpenCompanionInventory(_bag!); await Frames();
            var companion = _bag!.GetChildren().OfType<CompanionInventoryWindow>().SingleOrDefault();
            Assert(companion?.FindChild("CompanionSelector", true, false) is OptionButton { ItemCount: 1 }
                && companion.FindChild("CompanionCarriedItems", true, false) is ItemList { ItemCount: 2 },
                "Sulik's actual inventory did not appear in the companion window.");
            CloseBag();
            GD.Print("KLA001_SULIK_OK: Maida's payment, Sulik's recruitment and his original gear in the companion window.");

            // Combat Control (game_dialog.cc): the window's buttons and lists follow party.txt and set his packets.
            Assert(CombatControlAvailable(sulik.Source.Key), "A recruited Sulik offered no Combat Control.");
            var own = _campaign.CombatControl(sulik.Source.Key)!;
            int customPacket = own.Packet + own.Disposition;
            OpenCombatControlWindow(sulik.Source.Key, "Sulik"); await Frames();
            var control = _combatControlWindow ?? throw new InvalidOperationException("The Combat Control window did not open.");
            Button Disposition(int d) => control.FindChild($"Disposition{d}", true, false) as Button ?? throw new InvalidOperationException($"No disposition button {d}.");
            Assert(Disposition(1).Disabled && !Disposition(4).Disabled && Disposition(own.Disposition).ButtonPressed,
                "The disposition buttons do not follow Sulik's party.txt entry.");
            Disposition(4).EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            Assert(_campaign.CombatControl(sulik.Source.Key)!.Packet == customPacket - 4, "The berserk button did not choose his berserk packet.");
            var runAway = control.FindChild($"Custom{CombatControlOption.RunAwayMode}", true, false) as OptionButton
                ?? throw new InvalidOperationException("No run-away list.");
            Assert(runAway.Disabled, "The Custom lists were open outside the custom disposition.");
            Disposition(0).EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            Assert(!runAway.Disabled && runAway.IsItemDisabled(0) && !runAway.IsItemDisabled(5), "The run-away list does not follow party.txt.");
            runAway.Select(5); runAway.EmitSignal(OptionButton.SignalName.ItemSelected, 5L); await Frames();
            var chosen = _campaign.CombatControl(sulik.Source.Key)!;
            Assert(chosen.Packet == customPacket && chosen.RunAwayMode == 5, "The Custom window did not set his run-away mode.");
            // CE's W button (P here): the window answers with proto.msg and the world's choice is his weapon now.
            var bestWeapon = control.FindChild("CombatControlBestWeapon", true, false) as Button ?? throw new InvalidOperationException("No best-weapon button.");
            var statusLabel = control.FindChild("CombatControlStatus", true, false) as Label ?? throw new InvalidOperationException("No Combat Control status.");
            Assert(bestWeapon.Shortcut?.Events.Count == 1 && bestWeapon.Shortcut.Events[0].As<InputEventKey>().Keycode == Key.P,
                "The best-weapon button is not on P.");
            bestWeapon.EmitSignal(BaseButton.SignalName.Pressed); await Frames();
            var bestHeld = _campaign.CompanionWeapon(sulik.Source.Key);
            Assert(bestHeld == null ? statusLabel.Text.Contains("mãos vazias") : statusLabel.Text.StartsWith("Sulik: \"") && statusLabel.Text.Contains("empunha"),
                $"The best-weapon button did not answer as CE does: {statusLabel.Text}");
            GD.Print($"COMBAT_CONTROL_BEST_WEAPON_OK: {statusLabel.Text}");
            control.EmitSignal(AcceptDialog.SignalName.Confirmed); await Frames();
            bool automated = _campaign.CompanionsAutomated;
            ChangeCompanionAiPreference(true);
            Assert(_campaign.CompanionsAutomated, "The companions-by-AI preference did not reach the world.");
            ChangeCompanionAiPreference(automated);
            GD.Print($"COMBAT_CONTROL_OK: Sulik packet {own.Packet} (disposition {own.Disposition}); berserk {customPacket - 4}; custom {customPacket} with run-away 'never'; coward off as in party.txt.");

            // With "Companheiros pela IA" on, the combat view's own driver (RunEnemyTurn) plays Sulik's turn by his packet; he
            // stays on the dude's side in the initiative bar and the picker never offers him as an enemy.
            ChangeCompanionAiPreference(true);
            int packetNow = _campaign.CombatControl(sulik.Source.Key)!.Packet;
            var aiEncounter = _campaign.FindManualEncounter(_campaign.Location)
                ?? throw new InvalidOperationException("Downtown offered no encounter for Sulik's AI turn.");
            StartCombat(aiEncounter, manual: true);
            try
            {
                string fighterKey = sulik.Source.Key;
                var fighter = _combat!.Combatants.Single(c => c.Id == fighterKey);
                Assert(fighter is { AutoTurns: true, PlayerControlled: false, DudeParty: true } && fighter.Ai?.Number == packetNow
                    &&_hud.InitiativeBar.SlotButtonFor(fighterKey) != null,
                    "Sulik did not join the fight as an ally played by his packet.");
                if (_bodies.TryGetValue(fighterKey, out var fighterNode))
                    Assert(EnemyAtScreen(_camera.UnprojectPosition(fighterNode.GlobalPosition))?.Id != fighterKey, "The combat picker offered Sulik as an enemy.");
                int sulikTurns = 0;
                for (int step = 0; step < 60 && _combat is { Turn.Over: false } && sulikTurns == 0; step++)
                {
                    if (_combat.Active!.IsPlayer) { ApplyCombatResult(_combat.Execute(Runtime.Combat.CombatActionProposal.EndTurn("player"))); continue; }
                    bool his = _combat.Active.Id == fighterKey;
                    string before = _combat.Active.Id;
                    int round = _combat.Turn.Round;
                    RunEnemyTurn();
                    Assert(_combat == null || _combat.Turn.Over || _combat.Active?.Id != before || _combat.Turn.Round != round,
                        $"The combat view did not play {(his ? "Sulik's" : before)} turn.");
                    if (his) sulikTurns++;
                }
                Assert(sulikTurns > 0, "Sulik's turn never came by his packet.");
            }
            finally { DiscardCombat(); SyncWorldAfterCombat(); ChangeCompanionAiPreference(automated); }
            GD.Print("COMBAT_CONTROL_AI_TURN_OK: with companions by AI the combat view played Sulik's turn by his packet, as an ally in the bar and never a target.");

            string sulikKey = sulik.Source.Key;
            var gear = _campaign.CompanionItems(sulikKey);
            PreviewObject SulikView() => _layout!.Objects.Single(o => o.Source.Header.Pid == KlamathSulik.Pid);
            MapObject ShownSulik(bool following = true)
            {
                PreviewObject projection = SulikView();
                var member = _campaign.PartyMembers().SingleOrDefault(o => o.Header.Pid == KlamathSulik.Pid);
                Assert((member != null) == following, $"Sulik's roster state differs from the dialogue in {_campaign.CurrentMap}.");
                var actor = member ?? _campaign.EffectiveObject(_campaign.CurrentMap, projection.Source);
                var body = _bodies[sulikKey];
                Assert(actor.Key == sulikKey && projection.Source.Key == sulikKey && body.Visible
                    && _lookup[body.GetInstanceId()].Source.Header.Tile == actor.Header.Tile
                    && body.Position.DistanceTo(Point(FalloutGrid.HexCenter(actor.Header.Tile) - _layout.Origin, Dimensions(PreviewKind.Critter).Y / 2)) < .01f,
                    $"Sulik's shown body does not match his active map and hex ({_campaign.CurrentMap}/{actor.Header.Tile}).");
                if (following) Assert(_campaign.CompanionItems(sulikKey).SequenceEqual(gear), "Sulik's original gear changed during travel.");
                return actor;
            }

            int recruitmentHex = ShownSulik().Header.Tile;
            WalkToExit(PrologueWorldMap.Mall);
            Assert(_critterRunPlayback.ContainsKey(sulikKey), "Walking to the Mall exit did not animate the recruited Sulik.");
            AdvanceCritterRuns(1000);
            Assert(ShownSulik().Header.Tile != recruitmentHex, "Sulik remained where the recruitment ended.");
            UseExit(); await Frames();
            Arrived(PrologueWorldMap.Mall, 0, "Sulik follows Downtown→Mall");
            Assert(FalloutGrid.Distance(ShownSulik().Header.Tile, _campaign.Location.Hex) is > 0 and <= 3,
                "The Mall put Sulik outside the player's arrival group.");
            OpenBag(); await Frames();
            OpenCompanionInventory(_bag!); await Frames();
            var mallInventory = _bag!.GetChildren().OfType<CompanionInventoryWindow>().SingleOrDefault();
            Assert(mallInventory?.FindChild("CompanionSelector", true, false) is OptionButton { ItemCount: 1 } mallPicker
                && mallPicker.GetItemText(0).Equals("Sulik", StringComparison.OrdinalIgnoreCase)
                && mallInventory.FindChild("CompanionCarriedItems", true, false) is ItemList { ItemCount: 2 },
                "The Mall companion window did not show Sulik's name and original gear.");
            CloseBag();

            await TalkTo(SulikView());
            await Choose("Node1002"); await Choose("Node999");
            int waitingHex = ShownSulik(following: false).Header.Tile;
            Exit(PrologueWorldMap.Downtown); await Frames();
            Arrived(PrologueWorldMap.Downtown, 0, "Leaving Sulik in the Mall");
            Assert(_campaign.PartyMembers().All(o => o.Key != sulikKey)
                && _layout!.Objects.Where(o => o.Source.Key == sulikKey).All(o => !VisibleObject(o))
                && (!_bodies.TryGetValue(sulikKey, out var ghost) || !ghost.Visible && ghost.CollisionLayer == 0),
                "Waiting Sulik accompanied the player or appeared at his original Downtown location.");

            Exit(PrologueWorldMap.Mall); await Frames();
            Arrived(PrologueWorldMap.Mall, 0, "Returning to waiting Sulik");
            Assert(ShownSulik(following: false).Header.Tile == waitingHex, "Waiting Sulik left his Mall hex while the player was away.");
            await TalkTo(SulikView());
            await Choose("Node1100"); await Choose("Node999");
            Assert(ShownSulik().Header.Tile == waitingHex && _campaign.Experience == beforeXp + 500,
                "Sulik did not rejoin at the same hex and keep his original recruitment XP.");

            Exit(PrologueWorldMap.Downtown); await Frames();
            Arrived(PrologueWorldMap.Downtown, 0, "Sulik follows Mall→Downtown");
            Assert(FalloutGrid.Distance(ShownSulik().Header.Tile, _campaign.Location.Hex) is > 0 and <= 3,
                "The return to Downtown did not place the same Sulik near the player.");
            GD.Print("KLA001_SULIK_TRAVEL_OK: Sulik followed on foot and returned from the Mall with one identity and the same bag.");
            GD.Print("KLA001_SULIK_WAIT_OK: Sulik waited in the Mall, stayed visible there, rejoined through dialogue, and crossed back into Downtown.");
        }
        // KLA-001 slice 28: the bulletin board's ksbboard.int (RPU) use_p_proc opens the dialogue window. Node001 hides Slim's
        // rat notice (Node006) once GVAR 390 = 2 and Smiley's missing-person notice (Node004) unless GVAR 197 is at most 1 or 4;
        // Node004 sets GVAR 465. The check reads Smiley's notice when it is up, the Torr drawing (Node002) otherwise.
        if (_campaign.CurrentMap == PrologueWorldMap.Downtown
            && _layout!.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Scenery && _campaign.HasScriptedUse(o.Source.Key)) is { } board)
        {
            Assert(FriendlyCanInteract(board) && FriendlyTalkApproach(board) != null, "The bulletin board cannot be reached.");
            BeginFriendlyInteraction(board);
            for (int i = 0; i < 60 && _villageDialogue == null; i++) { _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
            int rats = _campaign.ScriptVariable(IntVariableScope.GameGlobal, 390), smileyState = _campaign.ScriptVariable(IntVariableScope.GameGlobal, 197);
            int noted = _campaign.ScriptVariable(IntVariableScope.GameGlobal, 465);
            bool missing = smileyState <= 1 || smileyState == 4;
            int expected = 6 + (rats != 2 ? 1 : 0) + (missing ? 1 : 0);
            Assert(_villageDialogue is ClassicDialogueWindow && _campaign.ActiveScriptTalk is { ReplyMessage: 110 } opened && opened.Options.Length == expected
                    && opened.OptionProcedureNames.Contains("Node006") == (rats != 2) && opened.OptionProcedureNames.Contains("Node004") == missing,
                $"The bulletin board did not open its {expected} notices (GVAR 390 = {rats}, GVAR 197 = {smileyState}): "
                + string.Join(",", _campaign.ActiveScriptTalk?.OptionProcedureNames ?? Array.Empty<string>()));
            await Choose(missing ? "Node004" : "Node002");
            if (_campaign.ActiveScriptTalk is not { } notice || notice.ReplyMessage != (missing ? 270 : 210) || _villageDialogue is not ClassicDialogueWindow notices)
                throw new System.IO.InvalidDataException("The bulletin board did not show the chosen notice.");
            notices.Choose(notice.Options.Length - 1);
            await Frames(1);
            Assert(_villageDialogue == null && _campaign.ActiveScriptTalk == null
                    && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 465) == (missing ? 1 : noted),
                "Leaving the bulletin board did not close the window with the notice's effect (GVAR 465).");
            GD.Print($"KLA001_BULLETIN_BOARD_OK: ksbboard.int's use_p_proc opened {expected} notices (GVAR 390 = {rats}, GVAR 197 = {smileyState}), "
                + $"read {(missing ? "Smiley's Node004" : "the Torr drawing")} and closed the window.");
        }
        // KLA-001 slice 34: a loose MAP item on Downtown's floor is picked up through the loot window and leaves the floor.
        PreviewObject? loose = null;
        if (_campaign.CurrentMap == PrologueWorldMap.Downtown && _walker != null)
            // The loose items lie inside Downtown's shacks: open the doors on the way, as the talks do, until one is reachable.
            for (int opened = 0; opened <= 12; opened++)
            {
                RebuildWalkerNavigation();
                loose = _layout!.Objects.Where(o => IsFloorPickup(o) && o.Source.Header.Elevation == _elevation && ContainerApproach(o.Source) != null)
                    .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _walker.CurrentHex)).FirstOrDefault();
                if (loose != null) break;
                var reach = _navigation!.ReachableFrom(_walker.CurrentHex);
                var door = _layout.Objects.Where(o => o.Kind == PreviewKind.Door && o.Source.Header.Elevation == _elevation
                        && _doors!.Get(o.Source.Key) is { IsOpen: false } && ClosestDoorApproach(o, reach, _navigation) != null
                        // Vic's trapped door (slice 38) answers the use with its trap, not by opening.
                        && !(_doors.TemplateDoors.TryGetValue(o.Source.Key, out var vic) && vic.TrapArmed))
                    .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _walker.CurrentHex)).FirstOrDefault();
                if (door == null) break;
                await OpenDoor(door.Source.Header.Tile);
            }
        if (_campaign.CurrentMap == PrologueWorldMap.Downtown)
        {
            Assert(loose != null, "No loose Downtown item could be reached through the opened doors.");
            string key = loose!.Source.Key;
            BeginFriendlyInteraction(loose);
            for (int i = 0; i < 80 && _loot == null; i++) { _walker.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
            Assert(_loot is ContainerLootWindow && _lootOwner == key, $"The loose item {key} did not open the loot window.");
            TakeFromContainer(key, 1);
            await Frames(1);
            Assert(!_campaign.Current.Items.FloorItemPresent(key) && _campaign.Carried.Any(c => c.Source.Key == key)
                    && _layout!.Objects.Single(o => o.Source.Key == key).Hidden,
                $"Taking the loose item {key} did not move it from the floor to the bag.");
            CloseLoot();
            GD.Print($"KLA001_FLOOR_ITEM_OK: the loose PID {loose.Source.Header.Pid} at hex {loose.Source.Header.Tile} was picked up through the loot window and left the floor.");
        }
        // KLA-001 slice 38: Vic's trapped door through the HUD: using it notices the trap (msg 204, LVAR 1 = 1), so the Traps
        // action's first success disarms it at once, without Disarm_Traps' finding XP (that branch needs LVAR 1 = 0).
        if (_campaign.CurrentMap == PrologueWorldMap.Downtown && _walker != null
            && _doors!.TemplateDoors.FirstOrDefault(p => p.Value.Script.Program == TemplateDoorProfile.VicDoorProgram) is { Key: { } vicKey, Value.TrapArmed: true })
        {
            var vicDoor = _layout!.Objects.Single(o => o.Source.Key == vicKey);
            int? vicApproach = null;
            for (int opened = 0; opened <= 12; opened++)
            {
                RebuildWalkerNavigation();
                var vicReach = _navigation!.ReachableFrom(_walker.CurrentHex);
                vicApproach = ClosestDoorApproach(vicDoor, vicReach, _navigation);
                if (vicApproach != null) break;
                var shut = _layout.Objects.Where(o => o.Kind == PreviewKind.Door && o.Source.Key != vicKey && o.Source.Header.Elevation == _elevation
                        && _doors.Get(o.Source.Key) is { IsOpen: false } && ClosestDoorApproach(o, vicReach, _navigation) != null)
                    .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, vicDoor.Source.Header.Tile)).FirstOrDefault();
                if (shut == null) break;
                await OpenDoor(shut.Source.Header.Tile);
            }
            Assert(vicApproach != null, "No route beside Vic's door.");
            RequestWalk(vicApproach!.Value);
            for (int i = 0; i < 80 && _walker.Moving; i++) { _walker.Advance(1000); UpdateWalkerPosition(); await Frames(1); }
            Func<int, int, int> rolls = _campaign.ScriptRandom;
            _campaign.ScriptRandom = (min, _) => min;
            int xp = _campaign.Experience;
            Assert(UseDoor(vicKey) == DoorUseStatus.Ready && _doors.TemplateDoors[vicKey].TrapArmed && !_doors.Get(vicKey)!.IsOpen
                    && _hud.NavigationStatusText.Contains("trap", StringComparison.OrdinalIgnoreCase),
                $"Using Vic's door did not notice its trap: {_hud.NavigationStatusText}.");
            DisarmNearbyTrap();
            _campaign.ScriptRandom = rolls;
            Assert(!_doors.TemplateDoors[vicKey].TrapArmed && _campaign.Experience == xp && _doors.Get(vicKey)!.IsLocked,
                $"The HUD Traps action did not disarm Vic's noticed trap (XP +{_campaign.Experience - xp}).");
            GD.Print("KLA001_VIC_DOOR_OK: using Vic's door noticed its trap; the HUD Traps action disarmed it at once (no finding XP); the door stays locked.");
        }
        // KLA-001 slice 4: Torr's own kctorr.int (RPU) through the dialogue window; Node020's load_map(14, 13) takes the dude
        // to the Grazing start klagraz.int overrides (17704, elevation 0, rotation 1) once the talk ends.
        if (_campaign.HasScriptedDialogue(ScriptedKey("scripts/kctorr.int")))
        {
            var torr = _layout!.Objects.Single(o => o.Source.Key == ScriptedKey("scripts/kctorr.int"));
            Assert(FriendlyCanInteract(torr) && FriendlyTalkApproach(torr) != null, "Torr cannot be reached for a talk.");
            BeginFriendlyInteraction(torr);
            for (int i = 0; i < 60 && _villageDialogue == null; i++) { _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
            Assert(_villageDialogue is ClassicDialogueWindow, "Torr's dialogue did not open.");
            for (int i = 0; i < 6 && _villageDialogue is ClassicDialogueWindow window; i++) { window.Choose(0); await Frames(1); }
            await Frames();
            Arrived(KlamathMerchants.GrazingMap, 0, "Torr→Grazing");
            Assert(_campaign.Location == new ActorLocation(KlamathMerchants.GrazingMap, 0, 17704, 1)
                && _campaign.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) == 0,
                $"Torr's load_map left the dude at {_campaign.Location}.");
            var guard = _layout!.Objects.Single(o => o.Source.Key == ScriptedKey("scripts/kctorr.int"));
            Assert(VisibleObject(guard) && guard.Source.Header.Tile == 17701 && guard.Source.Header.Rotation == 3,
                "Grazing did not draw Torr at the guard position set by kctorr.int.");
            GD.Print("KLA001_TALK_OK: Torr's kctorr.int ran in the dialogue window; load_map(14, 13) rebuilt the scene at the Grazing start 17704.");
            int beforeExit = _campaign.Experience;
            Exit(PrologueWorldMap.Downtown); await Frames();
            Arrived(PrologueWorldMap.Downtown, 0, "Grazing→Downtown");
            Assert(_campaign.ScriptVariable(IntVariableScope.GameGlobal, KlamathGrazing.GuardStatus) == KlamathGrazing.Failure
                && _campaign.Experience == beforeExit, "Leaving the Grazing fight unfinished did not settle as a failure.");
            GD.Print("KLA001_GRAZING_EXIT_OK: Torr appeared at his guard post and the native exit to Downtown settled the incomplete mission.");

            // The guard and rustling jobs are alternatives. Start a new preview session at the real Downtown entry.
            LoadMap(_directory!);
            if (_walkMode) ToggleWalkMode();
            await Frames();
            PreviewObject Dunton() => _layout!.Objects.Where(o => o.Kind == PreviewKind.Critter && o.Source.Header.Elevation == _elevation
                && _map!.ScriptBindings.Any(b => b.Sid == o.Source.Header.Sid && b.Program.Path == "scripts/kcdunton.int"))
                .OrderBy(o => o.Source.Header.Tile).First();
            var world = _campaign!;
            int Gvar(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int TorrPresent() => world.ScriptVariable(IntVariableScope.Map, KlamathGrazing.TorrPresent, KlamathMerchants.GrazingMap);
            int CountItem(int pid) => world.Carried.Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity);
            int beforeRustlingXp = world.Experience, beforeCaps = CountItem(41), beforeMeat = CountItem(284);
            // Both Duntons are behind the same openable door on the original Downtown route.
            await OpenDoor(19100);
            await TalkTo(Dunton());
            foreach (string node in new[] { "Node003", "Node006", "Node010", "Node975" }) await Choose(node);
            Arrived(KlamathMerchants.GrazingMap, 0, "Duntons→Grazing");
            Assert(world.Location == new ActorLocation(KlamathMerchants.GrazingMap, 0, 17704, 1)
                && Gvar(KlamathGrazing.Rustling) == 1 && Gvar(KlamathGrazing.RustleQuest) == KlamathGrazing.Active && TorrPresent() == 1,
                "Dunton's offer did not open the rustling job at the real Grazing start.");

            string torrKey = ScriptedKey("scripts/kctorr.int");
            await TalkTo(_layout!.Objects.Single(o => o.Source.Key == torrKey));
            Assert(world.ActiveScriptTalk?.ReplyMessage is 240 or 241, "Torr did not open the rustling dialogue submenu.");
            await Choose("Node018");
            Assert(world.ActiveScriptTalk is { Stop: IntDialogueStop.AwaitingMessage, ReplyMessage: 300 }
                && _villageDialogue is ClassicDialogueWindow, "Torr did not show the warning message.");
            ((ClassicDialogueWindow)_villageDialogue!).Choose(0);
            await Frames(1);
            Assert(_villageDialogue == null && Gvar(KlamathGrazing.RustleQuest) == KlamathGrazing.Success
                && world.Experience == beforeRustlingXp, "Acknowledging Torr's warning did not settle the bluff.");

            ApplyGameTime(KlamathGrazing.ScamperDelay);
            Assert(TorrPresent() == 1 && _bodies[torrKey].Visible, "The first timer hid Torr before his flight.");
            AdvanceCritterRuns(1000);
            ApplyGameTime(KlamathGrazing.ScamperDelay);
            Assert(TorrPresent() == 0 && !_bodies[torrKey].Visible && _bodies[torrKey].CollisionLayer == 0,
                "Torr's second timer did not remove the Grazing actor and its collider.");

            Exit(PrologueWorldMap.Downtown); await Frames();
            Arrived(PrologueWorldMap.Downtown, 0, "Rustling Grazing→Downtown");
            Assert(Gvar(KlamathGrazing.HerdStatus) == KlamathGrazing.HerdInDowntown && world.Experience == beforeRustlingXp,
                "Returning the herd did not unlock an unpaid Dunton reward.");
            await TalkTo(Dunton());
            await Choose("Node985");
            Assert(world.ActiveScriptTalk?.ReplyMessage == 190, "Dunton did not acknowledge the payout in Node009.");
            await Choose("Node999");
            Assert(Gvar(181) == 1 && world.Experience == beforeRustlingXp + 150
                && CountItem(41) == beforeCaps + 50 && CountItem(284) == beforeMeat + 5,
                "Finishing Dunton's payout did not award the verified caps, meat and XP.");
            GD.Print("KLA001_DUNTON_RUSTLING_OK: Dunton offered the job, Torr left the Grazing after both timers, and the Downtown dialogue paid.");
            // AI audit: the pen's brahmins (kcdunbra) and their piles, right after the herd's entry.
            if (IsRpu) await CheckKlamathBrahmins();
        }
        if (IsRpu)
        {
            Exit(PrologueWorldMap.Canyon); await Frames();
            Arrived(PrologueWorldMap.Canyon, 0, "Downtown→Canyon");
            Assert(_campaign.Location == new ActorLocation(PrologueWorldMap.Canyon, 0, 20060, 3),
                "Downtown's Canyon exit did not reach the authored arrival hex.");

            PreviewObject CanyonObject(int tile, int pid) => _layout!.Objects.Single(o => o.Source.Header.Tile == tile && o.Source.Header.Pid == pid);
            var robot = CanyonObject(18472, 0x010000AC);
            var body = CanyonObject(19701, 0x01000124);
            var otherBody = CanyonObject(17102, 0x01000123);
            var wreck = CanyonObject(17699, 0x020006A1);
            Assert(_bodies[robot.Source.Key] is { Visible: true, CollisionLayer: 1 } robotBody
                && !robotBody.HasMeta("defeated") && _creatureModels.TryGetValue(robot.Source.Key, out ActorRig? handyRig)
                && handyRig.Spec.Path == KlamathCreatureCatalog.MrHandyModel && handyRig.Player?.HasAnimation("Idle") == true,
                "Mr. Handy did not show its active, selectable FO4 model.");
            Assert(new[] { body, otherBody }.All(source => FriendlyIsCorpse(source)
                && _bodies[source.Source.Key] is { Visible: true, CollisionLayer: 1 } corpse
                && corpse.HasMeta("defeated") && _creatureModels.TryGetValue(source.Source.Key, out ActorRig? armor)
                && armor.Spec.Path == KlamathCreatureCatalog.EnclavePowerArmorModel && armor.CorpseApplied)
                && !_campaign.Defeated.Any(entry => entry.Map == PrologueWorldMap.Canyon),
                "The two original Enclave bodies were not presented as native corpses.");
            Assert(_layout!.Objects.Count(o => o.Source.Header.Pid is >= 0x020006A1 and <= 0x020006A6 && _bodies[o.Source.Key].Visible) == 6,
                "The six native wreck pieces were not visible.");
            Vector2 wreckScreen = await FrameInteractionObject(wreck);
            Assert(TryFriendlyClick(wreckScreen) && _selected?.Source.Key == wreck.Source.Key
                && OriginalText(wreck.Source) is { MessageId: 169700 }, "The wreck was not selectable with the original scenery text.");

            void WalkCanyon(int tile)
            {
                Assert(RequestWalk(tile).Status == RouteStatus.Ready, $"No Canyon route to {tile} from {_walker!.CurrentHex}.");
                _walker!.Advance(2000); UpdateWalkerPosition(); RefreshReachability();
                Assert(_campaign.Location.Hex == tile, $"The Canyon walk stopped at {_campaign.Location.Hex} before {tile}.");
            }
            WalkCanyon(19500);
            Vector2 bodyScreen = await FrameInteractionObject(body);
            UpdateFriendlyHover(bodyScreen, FriendlyHoverDelay + .05);
            Assert(FriendlyHandReady && TryFriendlyClick(bodyScreen), "The Enclave body did not offer the usual loot interaction.");
            for (int i = 0; i < 40 && _friendlyPending != null; i++)
            { _walker!.Advance(1000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames(1); }
            var keycard = body.Source.Inventory.Single(entry => entry.Object.Header.Pid == 305).Object;
            Assert(_loot is { Visible: true } loot && _lootOwner == body.Source.Key && loot.SelectedKey == keycard.Key
                && loot.FindChild("TakeOneAction", true, false) is Button { Disabled: false }, "The Enclave corpse did not offer its original keycard.");
            ((Button)_loot!.FindChild("TakeOneAction", true, false)).EmitSignal(Button.SignalName.Pressed);
            Assert(_campaign.Carried.Any(item => item.OwnerKey == body.Source.Key && item.Source.Key == keycard.Key && item.Quantity == 1)
                && !_campaign.ContainerContents(body.Source.Key).Any(item => item.Quantity > 0), "Taking the keycard did not transfer the original item.");
            CloseLoot();

            WalkCanyon(18670);
            bool encounters = _combatEncounters;
            try
            {
                _combatEncounters = true;
                CheckEncounter();
                Assert(_combat?.Active is { Team: 80, Ai.Number: 145, HitPoints: 60 } attacker && attacker.Id == robot.Source.Key,
                    "The native Mr. Handy did not start the Canyon encounter.");
            }
            finally { _combatEncounters = encounters; DiscardCombat(); }
            Exit(PrologueWorldMap.Downtown); await Frames();
            Arrived(PrologueWorldMap.Downtown, 0, "Canyon→Downtown");
            GD.Print("KLA001_CANYON_OK: native exits, six visible wreck pieces, both Enclave bodies, a looted keycard and the Mr. Handy encounter.");

            // Day and night: Downtown's kladwtwn map_update_p_proc sets the light level; the calibrated sun and sky fill are
            // dimmed by the CE intensity of that level over the map's daylight (WorldSession.MapLightFactor).
            await Frames(2);
            ApplyLightingMode();
            float baseSun = _sun!.LightEnergy, baseAmbient = _environment!.AmbientLightEnergy;
            UpdateMapLight();
            bool Lit(float factor) => Mathf.IsEqualApprox(AppliedMapLightFactor, factor) && Mathf.IsEqualApprox(_sun!.LightEnergy, baseSun * factor)
                && Mathf.IsEqualApprox(_environment!.AmbientLightEnergy, baseAmbient * factor);
            Assert(Lit(_campaign.MapLightFactor), $"Downtown's light factor {_campaign.MapLightFactor} was not applied ({AppliedMapLightFactor}).");
            int now = MapLight.Hour(_campaign.GameTime), minutesToNight = ((22 * 60 + 30) - (now / 100 * 60 + now % 100) + 1440) % 1440;
            // The fixture has no Pip-Boy to rest with: plain game time (no wandering) to 22:30, then twelve hours on.
            Assert(!_campaign.AdvanceTime(Math.Max(minutesToNight, 1) * 600).Died, "Waiting until night killed the dude.");
            await Frames(2);
            float nightFactor = MapLight.Intensity(49);
            Assert(_campaign.MapLightLevel == 49 && Lit(nightFactor),
                $"At {MapLight.Hour(_campaign.GameTime):D4} the light stayed at level {_campaign.MapLightLevel}, factor {AppliedMapLightFactor}.");
            Assert(!_campaign.AdvanceTime(12 * 36000).Died, "Waiting until morning killed the dude.");
            await Frames(2);
            Assert(_campaign.MapLightLevel == 100 && Lit(1f),
                $"At {MapLight.Hour(_campaign.GameTime):D4} the daylight did not come back (level {_campaign.MapLightLevel}).");
            GD.Print($"KLA001_DAY_NIGHT_OK: Downtown's map_update_p_proc dims the sun and sky fill to {nightFactor:0.###} at night (level 49) and restores them by day (level 100).");
        }
        GD.Print($"KLA001_TRAVEL_OK: Downtown→Mall on foot through 4 doors (ksmalldr picked, +45 XP), manhole→Rat Caves, ladders 0→2→0, back to the Mall and Downtown.");
    }
}
