using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// 3D models for the Temple's actors in the kit view: the hostile creatures (Giant Ant PID 382, Radscorpion PID 5),
/// Cameron (PID 0x01000112) and the player (Narg's model). Presentation only: the source body (or the player marker)
/// keeps its ID, collision for picking and hex. The model walks between hexes: a body that moves smoothly is followed,
/// a body that jumps a hex or two (wandering, scripted steps) is caught up at walking pace, and the model turns toward
/// where it goes. Skinned models play their clips: idle (combat idle in a fight), walking while moving, an attack on
/// each strike and a death that stays on its last frame. Without the models (or with the provisional shapes) the
/// capsules stay; a static model falls on its back instead.
/// </summary>
public partial class TemplePreview
{
    // Model units to hex units (1 hex = 1 unit), set against the original's proportions: a human stands about 0.6 of
    // the Temple's iron arch and as tall as a pillar's four upper blocks (140 model units -> 1.8 hexes), and an ant is
    // a little shorter than a human is tall (167 units long -> 1.1 hexes); the radscorpion shares the ant's scale.
    private const float CreatureScale = .0065f, HumanScale = .0128f;
    // The spear, in model units of the human skeleton: a little shorter than the human (140 units).
    private const float SpearLength = 128f;
    private const int GiantAntPid = 0x0100017E, CameronPid = 0x01000112, SpearPid = 7;
    // Walking pace of the catch-up and of the clips (hexes per second), turn rate (radians per second); jumps longer
    // than CatchUpLimit are real relocations (elevation change, load) and are not walked.
    private const float WalkPace = 2.6f, TurnRate = 9f, CatchUpLimit = 8f;
    // A catch-up longer than this many seconds at walking pace speeds up, so the model never trails far behind.
    private const float CatchUpSeconds = .9f;
    private const string CreatureDirectory = "res://Assets/Creatures/", CharacterDirectory = "res://Assets/Characters/";
    private const string SpearModel = "res://Assets/Weapons/fallout_spear_handpainted.glb";

    /// <summary>An actor's model and clip names (first one present wins; the death clips play in sequence: the ant's
    /// Death1 is a spasm that ends standing, its Death2 the collapse); spear clips for an armed human.</summary>
    private sealed record ActorModel(string Path, string[] Idle, string[] CombatIdle, string[] Walk, string[] Attacks, string[] Death,
        string[]? SpearIdle = null, string[]? SpearAttacks = null, string[]? SpearWalk = null, float Scale = CreatureScale);
    private static readonly ActorModel AntModel = new(CreatureDirectory + "GiantAnt.glb", new[] { "Idle" }, new[] { "IdleCombat", "Idle" },
        new[] { "WalkForward" }, new[] { "Attack1", "Attack2", "Attack3" }, new[] { "Death1", "Death2" });
    private static readonly ActorModel ScorpionModel = new(CreatureDirectory + "Radscorpion.glb", new[] { "Idle" }, new[] { "Combat_Idle", "Idle" },
        new[] { "WalkForward" }, new[] { "Attack1", "Attack2", "Attack3" }, new[] { "Death1" });
    // The humans' only walk cycle holds a rifle up: its upper body is replaced by the idle pose (unarmed) or the spear
    // idle pose (spear in hand), keeping the legs and hips of the cycle.
    private const string UnarmedWalk = "Walk_Unarmed", SpearWalk = "Walk_Spear";
    private static ActorModel HumanModel(string file) => new(file.StartsWith("res://", StringComparison.Ordinal) ? file : CharacterDirectory + file, new[] { "Idle" }, new[] { "Combat_Unarmed_Idle", "Idle" },
        new[] { UnarmedWalk, "WalkForward" }, new[] { "Attack_Unarmed_1", "Attack_Unarmed_Power" }, new[] { "Death1" },
        new[] { "Combat_Spear_Idle", "Combat_Unarmed_Idle" }, new[] { "Attack_Spear_1", "Attack_Spear_Power" }, new[] { SpearWalk, UnarmedWalk, "WalkForward" }, HumanScale);
    private static readonly Dictionary<int, ActorModel> CreatureFiles = new()
    {
        [GiantAntPid] = AntModel, [WorldSession.RadscorpionPid] = ScorpionModel, [CameronPid] = HumanModel("Cameron.glb")
    };
    private ActorModel PlayerModel => HumanModel(CharacterAppearanceCatalog.For(_campaign?.Character).Model!);
    private static readonly string[] LoopClips = { "Idle", "IdleCombat", "Combat_Idle", "Combat_Unarmed_Idle", "Combat_Spear_Idle", "WalkForward", "RunForward",
        "Dialogue_Idle", UnarmedWalk, SpearWalk, "Combat_Spear_Idle_L", SpearWalk + "_L" };

    /// <summary>A model on its node: its clips, the node position last seen and the catch-up offset still to walk.</summary>
    private sealed class ActorRig(ActorModel spec, Node3D node, Node3D model, AnimationPlayer? player)
    {
        public ActorModel Spec { get; } = spec;
        public Node3D Node { get; } = node;
        public Node3D Model { get; } = model;
        public AnimationPlayer? Player { get; } = player;
        public Vector3 Last { get; set; } = node.Position;
        public Vector3 Lag { get; set; }
        public float Yaw { get; set; } = model.Rotation.Y;
        public float Moving { get; set; }
        public float Floor { get; init; }
        public Node3D? Spear { get; set; }
        // FO4 pipeline models: one spear per place (right/left hand, back on either side), the hand the spear is
        // wielded in (null: not wielded) and the draw/holster clip in progress with the moment it moves the spear.
        public Dictionary<string, Node3D>? Spears { get; set; }
        public Hand? Wielded { get; set; }
        public bool SpearKnown { get; set; }
        public (string Clip, float SwapAt, Hand Hand, bool Draw)? Swap { get; set; }
        public Dictionary<string, Dictionary<string, float>> Events { get; set; } = new();
        // Shown for at least a frame: a death from then on is played, before it (a rebuild or a load) it is already over.
        public bool Settled { get; set; }
    }
    private readonly Dictionary<string, PackedScene?> _actorScenes = new();
    private readonly Dictionary<string, ActorRig> _creatureModels = new();
    private ActorRig? _playerRig;
    private BoxShape3D? _humanCritterShape;
    private StandardMaterial3D? _fallenOverlay;

    private float CritterHeight(int pid) =>
        CreatureFiles.TryGetValue(pid, out ActorModel? spec) && Mathf.IsEqualApprox(spec.Scale, HumanScale)
            ? 1.92f
            : Dimensions(PreviewKind.Critter).Y;

    private PackedScene? ActorScene(string path)
    {
        if (_actorScenes.TryGetValue(path, out PackedScene? scene)) return scene;
        scene = ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<PackedScene>(path)) : null;
        // glTF clips import without looping: the idles and the walk cycle loop (the animations are shared resources).
        if (scene != null)
        {
            Node root = scene.Instantiate();
            try
            {
                if (root.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player)
                {
                    if (root.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault() is { } skeleton)
                    {
                        DeriveWalk(player, skeleton, UnarmedWalk, "Idle");
                        DeriveWalk(player, skeleton, SpearWalk, "Combat_Spear_Idle");
                    }
                    foreach (string clip in LoopClips.Where(c => player.HasAnimation(c))) player.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.Linear;
                }
            }
            finally { root.Free(); }
        }
        GD.Print(scene == null ? $"CREATURE_MODEL_UNAVAILABLE: {path}" : $"CREATURE_MODEL_READY: {path}");
        return _actorScenes[path] = scene;
    }
    // A copy of the walk cycle whose upper body (the spine and everything above it) holds the first frame of a pose clip.
    private static void DeriveWalk(AnimationPlayer player, Skeleton3D skeleton, string name, string poseClip)
    {
        int spine = skeleton.FindBone("Spine1");
        if (player.HasAnimation(name) || !player.HasAnimation("WalkForward") || !player.HasAnimation(poseClip) || spine < 0) return;
        bool Upper(string bone)
        {
            for (int b = skeleton.FindBone(bone); b >= 0; b = skeleton.GetBoneParent(b)) if (b == spine) return true;
            return false;
        }
        Animation pose = player.GetAnimation(poseClip), walk = (Animation)player.GetAnimation("WalkForward").Duplicate(true);
        for (int track = walk.GetTrackCount() - 1; track >= 0; track--)
        {
            NodePath path = walk.TrackGetPath(track);
            Animation.TrackType type = walk.TrackGetType(track);
            if (!Upper(path.GetConcatenatedSubNames()) || type is not (Animation.TrackType.Rotation3D or Animation.TrackType.Position3D or Animation.TrackType.Scale3D)) continue;
            int source = pose.FindTrack(path, type);
            walk.RemoveTrack(track);
            if (source < 0) continue;
            int held = walk.AddTrack(type);
            walk.TrackSetPath(held, path);
            if (type == Animation.TrackType.Rotation3D) walk.RotationTrackInsertKey(held, 0, pose.RotationTrackInterpolate(source, 0));
            else if (type == Animation.TrackType.Position3D) walk.PositionTrackInsertKey(held, 0, pose.PositionTrackInterpolate(source, 0));
            else walk.ScaleTrackInsertKey(held, 0, pose.ScaleTrackInterpolate(source, 0));
        }
        player.GetAnimationLibrary(player.FindAnimationLibrary(player.GetAnimation("WalkForward"))).AddAnimation(name, walk);
    }

    private PackedScene? CreatureScene(int pid) => CreatureFiles.TryGetValue(pid, out ActorModel? spec) ? ActorScene(spec.Path) : null;

    // The model's head is its -Z (the source art's forward).
    private static float CreatureYaw(GroundPoint facing) => Mathf.Atan2(-(float)facing.X, -(float)facing.Z);

    private ActorRig AttachActor(ActorModel spec, PackedScene scene, Node3D node, float floor, float yaw)
    {
        var model = scene.Instantiate<Node3D>();
        model.Name = "CreatureModel";
        model.Position = new Vector3(0, floor, 0);
        model.Rotation = new Vector3(0, yaw, 0);
        model.Scale = Vector3.One * spec.Scale;
        node.AddChild(model);
        var player = model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault();
        var rig = new ActorRig(spec, node, model, player) { Floor = floor };
        // Models from the FO4 NPC pipeline carry their spears in the grip their clips were authored with: in either hand
        // (Weapon / WeaponLeft bones) and on the back (Chest), all hidden until wielded or drawn. They replace the
        // generic spear fitted to Arm_Hand.R; <model>.clips.json gives the draw/holster swap moments.
        var spears = new Dictionary<string, Node3D>();
        foreach (string name in new[] { "Spear_hand", "Spear_hand_L", "Spear_back", "Spear_back_L" })
            if (model.FindChild(name, true, false) is Node3D s) { s.Visible = false; spears[name] = s; }
        if (spears.Count > 0) { rig.Spears = spears; rig.Spear = spears.GetValueOrDefault("Spear_hand"); rig.Events = ClipEvents(spec.Path); }
        if (player != null) PlayClip(player, spec.Idle);
        return rig;
    }

    private void ConfigureCreatureModel(PreviewObject obj, StaticBody3D body)
    {
        if (!ArchitectureActive || obj.Kind != PreviewKind.Critter || !CreatureFiles.TryGetValue(obj.Source.Header.Pid, out ActorModel? spec)
            || ActorScene(spec.Path) is not { } scene) return;
        // The body stands at the capsule's half height: the model's feet go on the floor.
        _creatureModels[obj.Source.Key] = AttachActor(spec, scene, body, -body.Position.Y, CreatureYaw(FalloutGrid.Facing(obj.Source.Header.Rotation)));
        body.GetChild<MeshInstance3D>(0).Visible = false;
        if (Mathf.IsEqualApprox(spec.Scale, HumanScale) && body.GetChildOrNull<CollisionShape3D>(1) is { } collision)
        {
            const float humanHeight = 1.92f;
            _humanCritterShape ??= _resources.Own(new BoxShape3D { Size = new Vector3(.68f, humanHeight, .68f) });
            collision.Shape = _humanCritterShape;
            collision.Position = new Vector3(0, humanHeight / 2f - body.Position.Y, 0);
        }
    }

    // The player marker (capsule and floor ring) gives way to the model.
    private void ConfigurePlayerModel()
    {
        SetPlayerRunning(false);
        _playerRig = null;
        if (!ArchitectureActive || _walkerNode == null || ActorScene(PlayerModel.Path) is not { } scene) return;
        _playerRig = AttachActor(PlayerModel, scene, _walkerNode, 0, 0);
        // The original draws no marker under the player: capsule and ring both go.
        _walkerNode.GetChild<MeshInstance3D>(0).Visible = false;
        _walkerNode.GetChild<MeshInstance3D>(1).Visible = false;
    }

    private static void PlayClip(AnimationPlayer player, IEnumerable<string> clips, double blend = .2)
    {
        string? clip = clips.FirstOrDefault(c => player.HasAnimation(c));
        if (clip != null && (player.CurrentAnimation != clip || !player.IsPlaying())) player.Play(clip, blend);
    }

    private ActorRig? RigOf(Node3D node) => node == _walkerNode ? _playerRig : _creatureModels.Values.FirstOrDefault(r => r.Node == node);
    private bool PlayerArmed => _campaign?.PlayerWeapon().Pid == SpearPid;
    // The spear in the game's left-hand slot is held in the model's left hand (the "_L" clips, mirrored).
    private bool SpearInLeftHand => _campaign?.ActiveHand == Hand.Left;

    // Spear clips for the hand that wields it: "<clip>_L" first for the left hand, the authored one as fallback.
    private static IEnumerable<string> Handed(IEnumerable<string> clips, bool left) =>
        left ? clips.SelectMany(c => c.Contains("Spear") ? new[] { c + "_L", c } : new[] { c }) : clips;

    // A clip that runs to its end before the actor walks or idles again: strikes and drawing/holstering the spear.
    private static bool OneShot(ActorRig rig, string clip) =>
        rig.Spec.Attacks.Contains(clip) || clip.StartsWith("Attack_") || clip.StartsWith("Equip_Spear") || clip.StartsWith("Unequip_Spear");

    // <model>.clips.json, written next to the model by export_game_glb.py: {"events": {clip: {AttachHand: s, ...}}}.
    private static Dictionary<string, Dictionary<string, float>> ClipEvents(string modelPath)
    {
        var events = new Dictionary<string, Dictionary<string, float>>();
        string path = modelPath[..^Path.GetExtension(modelPath).Length] + ".clips.json";
        if (!Godot.FileAccess.FileExists(path)) return events;
        using var doc = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
        if (!doc.RootElement.TryGetProperty("events", out var all)) return events;
        foreach (var clip in all.EnumerateObject())
            events[clip.Name] = clip.Value.EnumerateObject().ToDictionary(e => e.Name, e => (float)e.Value.GetDouble());
        return events;
    }

    // A strike: the attacker turns to its target and plays one of its attack clips, chosen by attacker and target.
    // Returns the clip's length, or 0 when the actor has no attack clip (the provisional lunge is used instead).
    private float CreatureAttack(Node3D node, string targetId)
    {
        if (RigOf(node) is not { Player: { } player } rig || !IsInstanceValid(player)) return 0;
        if (AttackClip(rig, node, targetId) is not { } clip) return 0;
        Node3D? target = targetId == "player" ? _walkerNode : _bodies.GetValueOrDefault(targetId);
        if (target != null && IsInstanceValid(target))
        {
            Vector3 toward = target.GlobalPosition - node.GlobalPosition;
            if (new Vector2(toward.X, toward.Z).Length() > .05f) rig.Yaw = CreatureYaw(new GroundPoint(toward.X, toward.Z));
        }
        player.SpeedScale = 1; player.Play(clip, .1);
        return (float)player.GetAnimation(clip).Length;
    }

    private bool HasAttackClips(Node3D node) => RigOf(node) is { Player: { } player } rig && IsInstanceValid(player)
        && rig.Spec.Attacks.Concat(rig.Spec.SpearAttacks ?? Array.Empty<string>()).Any(c => player.HasAnimation(c));

    // Each frame: catch up jumps at walking pace, turn toward the way the model goes and pick its clip.
    private void UpdateCreatureFacing(double delta)
    {
        if (_posingActors) return;
        float dt = (float)delta;
        foreach (var (key, rig) in _creatureModels.ToArray())
        {
            if (!IsInstanceValid(rig.Model) || !_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body)) { _creatureModels.Remove(key); continue; }
            UpdateRig(rig, dt, body.HasMeta("defeated"));
        }
        if (_playerRig != null)
        {
            if (!IsInstanceValid(_playerRig.Model)) _playerRig = null;
            else { UpdateRig(_playerRig, dt, false); UpdatePlayerSpear(); }
        }
    }

    private void UpdateRig(ActorRig rig, float dt, bool defeated)
    {
        Vector3 jump = rig.Node.Position - rig.Last; jump.Y = 0;
        rig.Last = rig.Node.Position;
        // A hex or two at once is walked from where the model stood; a longer jump is a relocation.
        if (jump.Length() > .3f) rig.Lag = jump.Length() <= CatchUpLimit && !defeated ? rig.Lag + jump : Vector3.Zero;
        Vector3 travel = jump.Length() <= .3f ? jump : Vector3.Zero;
        rig.Settled = true;
        if (rig.Lag.LengthSquared() > 1e-6f)
        {
            float pace = Mathf.Max(WalkPace * (rig == _playerRig && PlayerRunning ? RunSpeedMultiplier : 1), rig.Lag.Length() / CatchUpSeconds);
            float step = Mathf.Min(rig.Lag.Length(), pace * dt);
            Vector3 move = rig.Lag.Normalized() * step;
            rig.Lag -= move; travel += move;
        }
        rig.Model.Position = new Vector3(-rig.Lag.X, rig.Floor, -rig.Lag.Z);
        // Moving: a short hold keeps the walk cycle between tween steps instead of flickering to idle.
        rig.Moving = travel.Length() > 1e-4f && !defeated ? .15f : Mathf.Max(0, rig.Moving - dt);
        if (travel.Length() > 1e-4f && !defeated) rig.Yaw = CreatureYaw(new GroundPoint(travel.X, travel.Z));
        // Standing in a fight: face the nearest live opponent.
        else if (!defeated && rig.Moving <= 0 && CombatFoe(rig.Node) is { } foe && new Vector2(foe.X, foe.Z).Length() > .05f)
            rig.Yaw = CreatureYaw(new GroundPoint(foe.X, foe.Z));
        float yaw = rig.Model.Rotation.Y, turn = Mathf.Wrap(rig.Yaw - yaw, -Mathf.Pi, Mathf.Pi);
        rig.Model.Rotation = new Vector3(rig.Model.Rotation.X, yaw + Mathf.Clamp(turn, -TurnRate * dt, TurnRate * dt), rig.Model.Rotation.Z);
        if (defeated || rig.Player is not { } player || !IsInstanceValid(player)) return;
        bool attacking = player.IsPlaying() && OneShot(rig, player.CurrentAnimation.ToString());
        bool armed = rig == _playerRig && PlayerArmed, left = armed && SpearInLeftHand;
        // A strike (or drawing/holstering the spear) runs to its end before the actor walks again.
        if (rig.Moving > 0 && !attacking)
        {
            bool running = rig == _playerRig && PlayerRunning && player.HasAnimation("RunForward");
            if (running) PlayClip(player, new[] { "RunForward" });
            else PlayClip(player, Handed((armed ? rig.Spec.SpearWalk : null) ?? rig.Spec.Walk, left));
            // The stride follows the ground speed.
            player.SpeedScale = Mathf.Clamp(travel.Length() / Mathf.Max(dt, 1e-3f) / (WalkPace * (running ? RunSpeedMultiplier : 1)), .6f, 1.8f);
        }
        else if (!attacking)
        {
            player.SpeedScale = 1;
            // A model with its own spear clips keeps the spear stance while wielding it, in or out of a fight.
            bool spearStance = armed && (InCombat || rig.Spears != null);
            PlayClip(player, Handed(spearStance ? rig.Spec.SpearIdle! : !InCombat ? rig.Spec.Idle : rig.Spec.CombatIdle, left));
        }
        else player.SpeedScale = 1;
    }

    // Ground offset from a combatant's node to its nearest live opponent (another team), or null outside a fight.
    private Vector3? CombatFoe(Node3D node)
    {
        if (_combat == null) return null;
        Node3D? Host(CombatantState c) => c.IsPlayer ? _walkerNode : _bodies.GetValueOrDefault(c.Id);
        if (_combat.Combatants.FirstOrDefault(c => Host(c) == node) is not { } self) return null;
        return _combat.Combatants.Where(c => c.Alive && c.Team != self.Team && Host(c) is { } h && IsInstanceValid(h))
            .Select(c => (Vector3?)(Host(c)!.GlobalPosition - node.GlobalPosition)).OrderBy(d => d!.Value.LengthSquared()).FirstOrDefault();
    }

    // The spear (PID 7) in the player model's right hand while it is wielded.
    private void UpdatePlayerSpear()
    {
        if (_playerRig == null) return;
        bool armed = PlayerArmed;
        if (_playerRig.Spears != null) { UpdateHandedSpear(_playerRig, armed ? SpearInLeftHand ? Hand.Left : Hand.Right : null); return; }
        if (_playerRig.Spear != null && IsInstanceValid(_playerRig.Spear)) { _playerRig.Spear.Visible = armed; return; }
        if (armed) AttachSpear();
    }

    // Drawing (Equip_Spear) and holstering (Unequip_Spear) when the wielded hand changes: the spear goes from the back
    // to the hand at the clip's AttachHand moment (and back at AttachBack); switching hands with a spear in each shows
    // the other one at once. Without the clips the spear simply appears in (or leaves) the hand.
    private void UpdateHandedSpear(ActorRig rig, Hand? want)
    {
        if (rig.Player is not { } player || !IsInstanceValid(player)) return;
        string Sfx(Hand h) => h == Hand.Left ? "_L" : "";
        // A model just placed (new game, load, rebuild) starts as the hands are, without drawing.
        if (!rig.SpearKnown) { rig.SpearKnown = true; rig.Wielded = want; }
        if (want != rig.Wielded)
        {
            Hand? from = rig.Wielded;
            rig.Wielded = want;
            rig.Swap = null;
            string? clip = from == null && want is { } draw ? "Equip_Spear" + Sfx(draw)
                : want == null && from is { } holster ? "Unequip_Spear" + Sfx(holster) : null;
            if (clip != null && player.HasAnimation(clip))
            {
                bool drawing = want != null;
                float at = rig.Events.GetValueOrDefault(clip)?.GetValueOrDefault(drawing ? "AttachHand" : "AttachBack") ?? 0;
                rig.Swap = (clip, at, (want ?? from)!.Value, drawing);
                player.SpeedScale = 1; player.Play(clip, .1);
            }
        }
        string? show = rig.Wielded is { } w ? "Spear_hand" + Sfx(w) : null;
        if (rig.Swap is { } swap)
        {
            bool running = player.IsPlaying() && player.CurrentAnimation == swap.Clip;
            if (running)
            {
                bool before = player.CurrentAnimationPosition < swap.SwapAt;
                show = swap.Draw ? (before ? "Spear_back" : "Spear_hand") + Sfx(swap.Hand) : (before ? "Spear_hand" : "Spear_back") + Sfx(swap.Hand);
            }
            else rig.Swap = null;
        }
        foreach (var (name, node) in rig.Spears!) if (IsInstanceValid(node)) node.Visible = name == show;
        rig.Spear = show != null ? rig.Spears!.GetValueOrDefault(show) : rig.Spears!.GetValueOrDefault("Spear_hand");
    }

    private void AttachSpear()
    {
        if (_playerRig == null || ActorScene(SpearModel) is not { } scene
            || _playerRig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault() is not { } skeleton
            || skeleton.FindBone("Arm_Hand.R") < 0) return;
        var hand = new BoneAttachment3D { Name = "SpearHand", BoneName = "Arm_Hand.R" };
        skeleton.AddChild(hand);
        var spear = scene.Instantiate<Node3D>();
        var holder = new Node3D { Name = "Spear" };
        holder.AddChild(spear); hand.AddChild(holder);
        // Fit: the spear's longest extent, centered on the grip, across the hand (local X), SpearLength long.
        Aabb box = spear.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Select(m => spear.GlobalTransform.AffineInverse() * m.GlobalTransform * m.GetAabb()).Aggregate((a, b) => a.Merge(b));
        Vector3 size = box.Size;
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        float length = axis == 0 ? size.X : axis == 1 ? size.Y : size.Z, scale = SpearLength / length;
        Basis toX = axis == 0 ? Basis.Identity : axis == 1 ? new Basis(Vector3.Back, -Mathf.Pi / 2) : new Basis(Vector3.Up, Mathf.Pi / 2);
        spear.Transform = new Transform3D(toX.Scaled(Vector3.One * scale), toX * (-box.GetCenter() * scale));
        _playerRig.Spear = holder;
    }

    // Captures only: still frames of the clips (walking, striking with and without the spear, an ant dying, a
    // radscorpion striking), each paused mid-clip; the rigs resume their own clips afterwards.
    private bool _posingActors;
    private async Task CaptureActorPoses()
    {
        if (_capture == null || _playerRig?.Player is not { } human || _walkerNode == null) return;
        _posingActors = true;
        try
        {
            async Task Pose(AnimationPlayer player, string clip, double at, string name)
            {
                if (!player.HasAnimation(clip)) return;
                player.SpeedScale = 1; player.Play(clip, 0); player.Seek(at, true); player.Pause();
                await Capture(Path.ChangeExtension(_capture, name));
            }
            _focus = _walkerNode.Position + Vector3.Up * .5f; _camera.Size = 3.2f; UpdateCamera();
            await Pose(human, UnarmedWalk, .35, "actor-walk.png");
            await Pose(human, "Attack_Unarmed_1", .9, "actor-attack.png");
            if (_playerRig.Spear == null || !IsInstanceValid(_playerRig.Spear)) AttachSpear();
            if (_playerRig.Spear != null)
            {
                _playerRig.Spear.Visible = true;
                await Pose(human, "Combat_Spear_Idle", 0, "actor-spear-idle.png");
                await Pose(human, SpearWalk, .35, "actor-spear-walk.png");
                await Pose(human, "Attack_Spear_1", 1.0, "actor-spear-attack.png");
                _playerRig.Spear.Visible = PlayerArmed;
            }
            human.Play(PlayerModel.Idle[0]);
            foreach (var (pid, clip, at, name) in new[] { (GiantAntPid, "Death2", .33, "actor-ant-death.png"), (WorldSession.RadscorpionPid, "Attack1", .6, "actor-scorpion-attack.png") })
                if (_creatureModels.Values.FirstOrDefault(r => r.Player != null && r.Spec == CreatureFiles[pid] && !r.Node.HasMeta("defeated")) is { Player: { } creature } rig)
                {
                    _focus = Point(_layout!.Objects.First(o => _bodies.GetValueOrDefault(o.Source.Key) == rig.Node).Position, .3f); _camera.Size = 3.2f; UpdateCamera();
                    await Pose(creature, clip, at, name);
                    creature.Play(rig.Spec.Idle[0]);
                }
        }
        finally { _posingActors = false; }
    }

    // A fallen creature dies on its own clip and stays on its last frame; on a rebuild or a load it is already down.
    // A static model lies on its back, darkened. The body stays selectable on its hex.
    private bool ApplyCreatureCorpse(StaticBody3D body)
    {
        if (body.GetChildOrNull<CollisionShape3D>(1) is { } collision && _shapes.TryGetValue(PreviewKind.Critter, out BoxShape3D? corpseShape))
        {
            collision.Shape = corpseShape;
            collision.Position = Vector3.Zero;
        }
        if (body.GetNodeOrNull<Node3D>("CreatureModel") is not { } model) return false;
        ActorRig? rig = _creatureModels.Values.FirstOrDefault(r => r.Node == body);
        if (rig?.Player is { } player && IsInstanceValid(player) && rig.Spec.Death.Where(c => player.HasAnimation(c)).ToArray() is { Length: > 0 } deaths)
        {
            rig.Lag = Vector3.Zero;
            if (!deaths.Contains(player.CurrentAnimation.ToString()))
            {
                // A death seen happening plays (the last blow ends the fight too); a rebuilt or loaded corpse is already down.
                player.SpeedScale = 1; player.ClearQueue(); player.Play(deaths[0], .1);
                foreach (string next in deaths.Skip(1)) player.Queue(next);
                if (!rig.Settled || !AnimateCombat)
                {
                    player.ClearQueue(); player.Play(deaths[^1], 0); player.Seek(player.GetAnimation(deaths[^1]).Length, true); player.Pause();
                }
            }
            return true;
        }
        float height = model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.Visible)
            .Select(m => m.GetAabb().End.Y).DefaultIfEmpty(0).Max() * (rig?.Spec.Scale ?? CreatureScale);
        model.Rotation = new Vector3(0, model.Rotation.Y, Mathf.Pi);
        model.Position = new Vector3(0, height - body.Position.Y, 0);
        _fallenOverlay ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color(.05f, .02f, .02f, .55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
        foreach (MeshInstance3D part in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) part.MaterialOverlay = _fallenOverlay;
        return true;
    }

    private void CheckCreatureModels(int elevation)
    {
        var creatures = _layout!.Objects.Where(o => o.Kind == PreviewKind.Critter && CreatureFiles.ContainsKey(o.Source.Header.Pid)).ToArray();
        if (creatures.Length == 0 || creatures.Select(c => c.Source.Header.Pid).Distinct().Any(pid => CreatureScene(pid) == null)) return;
        foreach (PreviewObject creature in creatures)
        {
            StaticBody3D body = _bodies[creature.Source.Key];
            if (body.GetNodeOrNull<Node3D>("CreatureModel") is not { } model || body.GetChild<MeshInstance3D>(0).Visible
                || Mathf.Abs(body.Position.Y + model.Position.Y) > .001f && !body.HasMeta("defeated") || body.GetChild<CollisionShape3D>(1) == null)
                throw new InvalidDataException($"Creature {creature.Source.Key} has no model on the floor in place of its capsule.");
        }
        var animated = _creatureModels.Values.Where(r => r.Player != null && IsInstanceValid(r.Player)).ToArray();
        if (animated.Length > 0 && creatures.Any(c => !_bodies[c.Source.Key].HasMeta("defeated") && (!_creatureModels.TryGetValue(c.Source.Key, out ActorRig? r)
                || r.Player is not { } p || !p.IsPlaying() || !LoopClips.Contains(p.CurrentAnimation.ToString()))))
            throw new InvalidDataException("A skinned creature is not playing an idle or walk clip.");
        if (_walkerNode != null && ActorScene(PlayerModel.Path) != null && (_playerRig == null || _walkerNode.GetChild<MeshInstance3D>(0).Visible
                || _walkerNode.GetChild<MeshInstance3D>(1).Visible))
            throw new InvalidDataException("The player marker kept its capsule or ring in place of the model.");
        if (_playerRig?.Player is { } human && (!human.HasAnimation(UnarmedWalk) || !human.HasAnimation(SpearWalk)))
            throw new InvalidDataException("The human walk cycles without the rifle pose were not derived.");
        GD.Print($"CREATURE_MODELS_LAYER_OK: elevation {elevation}; {animated.Length} animated; {creatures.Count(c => c.Source.Header.Pid == GiantAntPid)} giant ants, "
            + $"{creatures.Count(c => c.Source.Header.Pid == WorldSession.RadscorpionPid)} radscorpions, {creatures.Count(c => c.Source.Header.Pid == CameronPid)} Cameron; "
            + $"player model {(_playerRig != null ? "on" : "absent")}; capsules hidden, picking bodies kept.");
    }
}
