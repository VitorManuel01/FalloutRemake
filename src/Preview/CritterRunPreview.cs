using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// PRL-04: the village runs drawn hex by hex along CE's path (animate_move_obj_to_tile), instead of the body jumping
/// to where the world already stands: Nagor leaving after his quest is refused, acvillgr's flight, and Smoke following
/// the dude in argarden. The rig's walk/run clip and facing come from the body's motion (<see cref="UpdateRig"/>).
/// </summary>
public partial class TemplePreview
{
    private sealed class CritterRunPlayback
    {
        public required Vector3[] Points;
        public required int EndTile;
        public required bool Running, LeavesAtEnd;
        public float Travelled;
        // The doors the world opened on the way (CE _obj_use_door), each drawn open as the body reaches the hex before it.
        public List<(int Point, string Door)> Doors = new();
    }

    private readonly Dictionary<string, CritterRunPlayback> _critterRunPlayback = new(StringComparer.Ordinal);
    // Smoke's drawn hex while he follows the dude (the world keeps him in the party, off the map; presentation only).
    private (string Key, int Tile)? _smokeFollow;
    private double _smokeThink;
    private readonly Random _presentationRandom = new();
    // CE runs one critter script per background tick (_script_chk_critters); a follower re-plans about this often (inference).
    private const double FollowerThinkSeconds = .5;

    /// <summary>Starts playing the runs verified scripts began since the last call.</summary>
    private void StartCritterRuns()
    {
        if (_campaign == null) return;
        foreach (CritterRun run in _campaign.TakeCritterRuns())
        {
            var actor = _campaign.WalkingEscortActor(run.Key);
            if (actor == null && run.Map is PrologueWorldMap.Downtown or PrologueWorldMap.Mall)
                actor = _campaign.PartyMembers().FirstOrDefault(o => o.Key == run.Key);
            bool follower = actor != null && ProjectWalkingActor(actor);
            PlayCritterRun(run.Key, run.Tiles(), run.Running, run.LeavesAtEnd, append: follower, run.Doors);
        }
        if (_campaign.CurrentMap == PrologueWorldMap.ToxicCaves)
            ShowSmileyLines();
        // KLA-001 slice 23: what the townsfolk floated on their own goes to the log, and the balloon over the head of
        // whoever floated it (float_msg's color code).
        foreach (string line in _campaign.TakeTownsfolkLines()) _hud.Modular.AppendLog("exploration", line, repeat: true);
        foreach (ScriptFloat balloon in _campaign.TakeScriptFloats()) ShowFloatingSpeech(balloon.Speaker, balloon.Text, balloon.Color);
    }

    /// <summary>KLA-001 slice 24: a townsperson's dialogue_system_enter (Jenny after Sally's talk). The dude stops at his
    /// next hex and the talk opens as a click would open it.</summary>
    private void OpenTownsfolkTalkRequest()
    {
        if (_campaign?.TownsfolkTalkRequest is not { } key || InspectorOpen) return;
        if (_walker?.Moving == true) { _walker.RequestStop(); return; }
        _campaign.TakeTownsfolkTalkRequest();
        if (_layout?.Objects.FirstOrDefault(o => o.Source.Key == key) is { } npc) OpenScriptDialogue(npc);
    }

    private void ShowSmileyLines()
    {
        if (_campaign == null) return;
        foreach (string line in _campaign.TakeSmileyLines()) _hud.Modular.AppendLog("exploration", line, repeat: true);
    }

    private bool ProjectWalkingActor(MapObject follower)
    {
        string key = follower.Key;
        if (_layout == null || !_bodies.TryGetValue(key, out var body)) return false;
        int index = Array.FindIndex(_layout.Objects, o => o.Source.Key == key);
        if (index < 0) return false;
        PreviewObject live = ProjectPreviewObject(_layout.Objects[index], follower, _layout.Origin);
        _layout.Objects[index] = live;
        _lookup[body.GetInstanceId()] = live;
        body.SetMeta("hex", follower.Header.Tile);
        if (follower.Header.Elevation == _elevation) _navigationStale = true;
        if (_selected?.Source.Key == key) SelectObject(live);
        return true;
    }

    private void PlayCritterRun(string key, int[] tiles, bool running, bool leavesAtEnd, bool append = false,
        IReadOnlyList<(int Step, string Door)>? doors = null)
    {
        // Until the body reaches them, the doors it opens are drawn closed (the world has them open already).
        foreach ((_, string door) in doors ?? Array.Empty<(int, string)>()) PoseRunDoor(door, open: false);
        if (_layout == null || tiles.Length < 2 || !_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body))
        {
            foreach ((_, string door) in doors ?? Array.Empty<(int, string)>()) PoseRunDoor(door, open: true);
            return;
        }
        float y = Dimensions(PreviewKind.Critter).Y / 2;
        GroundPoint origin = _layout.Origin;
        var points = tiles.Select(t => Point(FalloutGrid.HexCenter(t) - origin, y)).ToArray();
        if (append && _critterRunPlayback.TryGetValue(key, out var active) && active.EndTile == tiles[0])
        {
            int offset = active.Points.Length - 1;
            active.Doors.AddRange((doors ?? Array.Empty<(int, string)>()).Select(d => (d.Step + offset, d.Door)));
            active.Points = active.Points.Concat(points.Skip(1)).ToArray();
            active.EndTile = tiles[^1];
            active.Running = running;
            return;
        }
        _critterRunPlayback[key] = new CritterRunPlayback
        {
            Points = points,
            EndTile = tiles[^1], Running = running, LeavesAtEnd = leavesAtEnd,
            Doors = (doors ?? Array.Empty<(int, string)>()).Select(d => (d.Step, d.Door)).ToList(),
        };
        body.Position = _critterRunPlayback[key].Points[0];
    }

    /// <summary>Each frame, before the rigs read their bodies: moves every run on at walking or running pace.</summary>
    private void AdvanceCritterRuns(double delta)
    {
        AdvanceSmokeFollow(delta);
        AdvanceSmokeHome(delta);
        if (_critterRunPlayback.Count == 0) return;
        // A fight or an open dialogue ends the runs where the world already stands (CE cancels the animation).
        bool finish = InCombat || _campaign == null;
        bool refilter = false;
        foreach (var (key, run) in _critterRunPlayback.ToArray())
        {
            if (!_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body)) { _critterRunPlayback.Remove(key); continue; }
            run.Travelled += (float)delta * WalkPace * (run.Running ? RunSpeedMultiplier : 1f);
            float left = finish ? float.MaxValue : run.Travelled;
            Vector3 at = run.Points[^1];
            for (int i = 0; i + 1 < run.Points.Length; i++)
            {
                float length = run.Points[i].DistanceTo(run.Points[i + 1]);
                if (left <= length) { at = run.Points[i].Lerp(run.Points[i + 1], length <= 0 ? 1 : left / length); break; }
                left -= length;
            }
            body.Position = at;
            // Step i walks from point i into point i + 1: the door of that hex opens once the body stands on point i.
            float reached = finish ? float.MaxValue : run.Travelled;
            for (int i = 0; i < run.Points.Length - 1 && run.Doors.Count > 0; i++)
            {
                foreach (var door in run.Doors.Where(d => d.Point == i).ToArray()) { PoseRunDoor(door.Door, open: true); run.Doors.Remove(door); }
                reached -= run.Points[i].DistanceTo(run.Points[i + 1]);
                if (reached < 0) break;
            }
            if (at != run.Points[^1]) continue;
            foreach (var door in run.Doors) PoseRunDoor(door.Door, open: true);
            _critterRunPlayback.Remove(key);
            refilter |= run.LeavesAtEnd;
        }
        if (refilter) ApplyFilters();
    }

    /// <summary>Draws a door a walking critter opens: closed while it is still on its way, then open as the world has it.</summary>
    private void PoseRunDoor(string key, bool open)
    {
        if (open) { ApplyDoorVisualForKey(key, animate: true); _navigationStale = true; return; }
        if (_klamathDoors.TryGetValue(key, out KlamathDoorVisual? klaDoor)) PoseKlamathDoor(klaDoor, false);
        if (_kitDoors.TryGetValue(key, out KitDoorModel? kit)) PoseKitDoor(kit, false, false);
    }

    private bool CritterRunning(Node3D node) => _critterRunPlayback.Count > 0
        && _critterRunPlayback.Any(r => r.Value.Running && _bodies.GetValueOrDefault(r.Key) == node);

    /// <summary>
    /// The world hides this actor but the presentation still draws it: Nagor on his way out, Smoke following the dude.
    /// It is drawn without collision (nothing to click on: the world has it off the map or in the party).
    /// </summary>
    private bool PresentedOnly(string key) => _critterRunPlayback.TryGetValue(key, out CritterRunPlayback? run) && run.LeavesAtEnd
        || _smokeFollow?.Key == key || PartyInFight(key);

    /// <summary>CMP-001: a party member fighting beside the dude (the fight moves its body hex by hex, as any combatant's).</summary>
    private bool PartyInFight(string key) => _combat?.Combatants.Any(c => c.PartyMember && c.Id == key) == true;
    private object? _partyPlacedFor;

    /// <summary>
    /// acdog critter_p_proc while Smoke follows (LVAR 0 == 1, on argarden, Vanilla and RPU alike): a hex random(1,3) away
    /// from the dude in direction random(0,5); he runs there when it is more than 5 hexes from him, else walks. CE refuses
    /// a new move while the last one plays (_check_registry), so he plans again only after arriving.
    /// </summary>
    private void AdvanceSmokeFollow(double delta)
    {
        // In a fight Smoke is a combatant (CMP-001): the fight draws him; afterwards he follows on from the hex he ended on,
        // which the world keeps (a survivor), so the follow starts over from there.
        if (_campaign?.SmokeKey is { } fighting && PartyInFight(fighting))
        {
            _critterRunPlayback.Remove(fighting); _smokeFollow = null;
            // Once per fight: the body stands on the hex the fight gave him (where he was drawn, or the nearest free one).
            if (!ReferenceEquals(_partyPlacedFor, _combat) && _layout != null && _bodies.TryGetValue(fighting, out StaticBody3D? placed))
            {
                placed.Position = Point(FalloutGrid.HexCenter(_combat!.Get(fighting).Hex) - _layout.Origin, Dimensions(PreviewKind.Critter).Y / 2);
                _partyPlacedFor = _combat;
            }
            return;
        }
        bool following = _campaign is { CurrentMap: ArroyoSmokeProfile.GardenMap, Smoke: SmokeStatus.Following } && !InCombat
            && _campaign.SmokeKey is { } dogKey && _bodies.ContainsKey(dogKey);
        if (!following)
        {
            if (_smokeFollow == null) return;
            _critterRunPlayback.Remove(_smokeFollow.Value.Key); _smokeFollow = null; ApplyFilters();
            return;
        }
        string key = _campaign!.SmokeKey!;
        if (_smokeFollow?.Key != key)
        {
            MapObject dog = _campaign.EffectiveObject(_campaign.CurrentMap, _campaign.Current.Map.AllObjects.First(o => o.Key == key));
            _smokeFollow = (key, dog.Header.Tile); _smokeThink = 0; ApplyFilters();
            _campaign.SetFollowerHex(key, dog.Header.Tile);
        }
        if (_critterRunPlayback.ContainsKey(key)) return;
        // Standing: held on his drawn hex (a projection refresh puts the body back where the world keeps him).
        if (_layout != null && _bodies.TryGetValue(key, out StaticBody3D? standing))
            standing.Position = Point(FalloutGrid.HexCenter(_smokeFollow.Value.Tile) - _layout.Origin, Dimensions(PreviewKind.Critter).Y / 2);
        if ((_smokeThink -= delta) > 0) return;
        _smokeThink = FollowerThinkSeconds;
        int from = _smokeFollow.Value.Tile;
        int target = OriginalPathfinder.TileInDirection(_campaign.Location.Hex, _presentationRandom.Next(0, 6), _presentationRandom.Next(1, 4));
        if (_campaign.CritterMovePath(key, from, target) is not { } steps) return;
        var run = new CritterRun(_campaign.CurrentMap, key, from, steps, FalloutGrid.Distance(from, target) > 5, false);
        int[] tiles = run.Tiles();
        _smokeFollow = (key, tiles[^1]);
        _campaign.SetFollowerHex(key, tiles[^1]);
        PlayCritterRun(key, tiles, run.Running, false);
    }

    // Smoke drawn at home in arvillag: a body of his own (his record stays argarden's), no collision, roaming around Nagor.
    private (string Key, int Tile, StaticBody3D Body)? _smokeHome;
    // He just went home with the dude (the walker's step on another map): CE leaves him where the dude stands.
    private bool _smokeHomeBesideDude;
    private const int HomeRoamRoll = 49;

    /// <summary>acdog's roaming at home (<see cref="WorldSession.SmokeAtHome"/>), planned like the follow move.</summary>
    private void AdvanceSmokeHome(double delta)
    {
        (MapObject Dog, int NagorTile)? home = _campaign != null && _layout != null && !InCombat ? _campaign.SmokeAtHome() : null;
        if (home is not { } at)
        {
            if (_smokeHome is not { } gone) return;
            _critterRunPlayback.Remove(gone.Key); _creatureModels.Remove(gone.Key); _bodies.Remove(gone.Key);
            if (IsInstanceValid(gone.Body)) gone.Body.QueueFree();
            _smokeHome = null;
            return;
        }
        float y = Dimensions(PreviewKind.Critter).Y / 2;
        if (_smokeHome == null)
        {
            int start = _smokeHomeBesideDude ? _campaign!.Location.Hex : at.NagorTile;
            int? beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(start, d)).OfType<int>()
                .Cast<int?>().FirstOrDefault(t => _campaign!.CritterMovePath(at.Dog, start, t!.Value) is { Length: 1 });
            if (beside is not int tile) return;
            var obj = new PreviewObject(at.Dog with { Header = at.Dog.Header with { Tile = tile } }, PreviewKind.Critter,
                FalloutGrid.HexCenter(tile) - _layout!.Origin, false);
            Vector3 size = Dimensions(PreviewKind.Critter);
            var body = new StaticBody3D { Name = "SmokeAtHome", Position = Point(obj.Position, size.Y / 2), CollisionLayer = 0, CollisionMask = 0 };
            body.SetMeta("source_key", at.Dog.Key);
            body.AddChild(new MeshInstance3D { Mesh = ObjectMesh(PreviewKind.Critter), MaterialOverride = Material(PreviewKind.Critter) });
            if (!_shapes.TryGetValue(PreviewKind.Critter, out BoxShape3D? shape)) _shapes[PreviewKind.Critter] = shape = _resources.Own(new BoxShape3D { Size = size });
            body.AddChild(new CollisionShape3D { Shape = shape });
            ConfigureCreatureModel(obj, body);
            _world.AddChild(body); _bodies[at.Dog.Key] = body;
            _smokeHome = (at.Dog.Key, tile, body); _smokeHomeBesideDude = false; _smokeThink = FollowerThinkSeconds;
        }
        var (key, standing, dogBody) = _smokeHome.Value;
        if (_critterRunPlayback.ContainsKey(key)) return;
        dogBody.Position = Point(FalloutGrid.HexCenter(standing) - _layout!.Origin, y);
        if ((_smokeThink -= delta) > 0) return;
        _smokeThink = FollowerThinkSeconds;
        if (_presentationRandom.Next(0, HomeRoamRoll + 1) != 1) return;
        int target = OriginalPathfinder.TileInDirection(at.NagorTile, _presentationRandom.Next(0, 6), _presentationRandom.Next(1, 4));
        if (_campaign!.CritterMovePath(at.Dog, standing, target) is not { } steps) return;
        int[] tiles = new CritterRun(_campaign.CurrentMap, key, standing, steps, false, false).Tiles();
        _smokeHome = (key, tiles[^1], dogBody);
        PlayCritterRun(key, tiles, FalloutGrid.Distance(standing, target) > 5, false);
    }

    private void ResetCritterRuns()
    {
        _critterRunPlayback.Clear(); _smokeFollow = null; _smokeThink = 0; _smokeHome = null; _partyPlacedFor = null;
    }
}
