using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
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
    private const float CreatureScale = .0065f, HumanScale = .0128f, BrahminScale = .0115f, DogScale = .0108f, SporePlantScale = .0115f,
        GeckoScale = .0092f, GeckoToughScale = .0108f;
    // The spear, in model units of the human skeleton: a little shorter than the human (140 units).
    private const float SpearLength = 128f;
    private const int GiantAntPid = 0x0100017E, CameronPid = 0x01000112, SpearPid = 7,
        DogPid = 0x01000009, BrahminPid = 0x0100000A, SporePlantPid = 0x01000010,
        LittleGeckoPid = ArroyoGeckoProfile.LittlePid, ToughGeckoPid = ArroyoGeckoProfile.ToughPid,
        GoldenGeckoPid = 0x01000053, ToughGoldenGeckoPid = 0x01000056;
    // Walking pace of the catch-up and of the clips (hexes per second), turn rate (radians per second); jumps longer
    // than CatchUpLimit are real relocations (elevation change, load) and are not walked.
    private const float WalkPace = 2.15f, TurnRate = 9f, CatchUpLimit = 8f;
    // Physically measured FO4 animation foot-stance speeds (m/s at HumanScale = 0.0128) for zero foot-sliding:
    //   Walk_Unarmed / WalkForward / Walk_Spear (dur 1.233s, stride 1.394m) -> 1.130 m/s
    //   RunForward / Unarmed_Run                (dur 0.633s, stride 2.593m) -> 4.094 m/s
    //   Walk_Sneak                              (dur 2.000s, stride 1.161m) -> 0.580 m/s
    private const float HumanWalkNaturalSpeed = 1.130f;
    private const float HumanRunNaturalSpeed = 4.094f;
    private const float HumanSneakNaturalSpeed = 0.580f;
    // A catch-up longer than this many seconds at walking pace speeds up, so the model never trails far behind.
    private const float CatchUpSeconds = .9f;
    private const string CreatureDirectory = "res://Assets/Creatures/", CharacterDirectory = "res://Assets/Characters/",
        GarmentDirectory = "res://Assets/Characters/Garments/";
    private const string SpearModel = "res://Assets/Weapons/fallout_spear_handpainted.glb";
    private const string HumanFo4AnimsModel = CharacterDirectory + "Human_FO4_Anims.glb";
    // Authentic FO4 unarmed kick, knockdown and get-up clips (tools/Export-UnarmedKickAnims.py).
    internal const string UnarmedKickFo4AnimsModel = CharacterDirectory + "UnarmedKick_FO4_Anims.glb";
    // Bloco F (test swap): the Wasteland Spears mod's 1HMSpear attacks (tools/Export-WastelandSpearAnims.py). Attacks only:
    // draw, holster, idle and walk stay the game's own.
    internal const string WastelandSpearAnimsModel = CharacterDirectory + "WastelandSpear_FO4_Anims.glb";
    internal static readonly string[] SpearAttackClips =
        { "Attack_Spear_1", "Attack_Spear_2", "Attack_Spear_3", "Attack_Spear_Power", "Attack_Spear_1_L", "Attack_Spear_2_L", "Attack_Spear_3_L", "Attack_Spear_Power_L" };
    private const string AntFo4AnimsModel = CreatureDirectory + "GiantAnt_FO4_Anims.glb";
    private const string ScorpionFo4AnimsModel = CreatureDirectory + "Radscorpion_FO4_Anims.glb";
    private const string BrahminFo4AnimsModel = CreatureDirectory + "Brahmin_FO4_Anims.glb";
    private const string DogFo4AnimsModel = CreatureDirectory + "Dog_FO4_Anims.glb";
    private const string SporePlantFo4AnimsModel = CreatureDirectory + "SporePlant_FO4_Anims.glb";
    private const string GeckoFo4AnimsModel = CreatureDirectory + "Gecko_FO4_Anims.glb";
    private const string GeckoToughFo4AnimsModel = CreatureDirectory + "GeckoTough_FO4_Anims.glb";

    /// <summary>An actor's model and clip names (first one present wins; the death clips play in sequence: the ant's
    /// Death1 is a spasm that ends standing, Death2/Death3/Death4 are collapses); spear clips for an armed human.</summary>
    private sealed record ActorModel(string Path, string[] Idle, string[] CombatIdle, string[] Walk, string[] Attacks, string[] Death,
        string[]? SpearIdle = null, string[]? SpearAttacks = null, string[]? SpearWalk = null, float Scale = CreatureScale);
    private static readonly ActorModel AntModel = new(CreatureDirectory + "GiantAnt.glb", new[] { "Idle" }, new[] { "IdleCombat", "Idle" },
        new[] { "WalkForward" }, new[] { "Attack1", "Attack2", "Attack3", "Attack4", "Attack5" }, new[] { "Death1", "Death2", "Death3", "Death4" });
    private static readonly ActorModel ScorpionModel = new(CreatureDirectory + "Radscorpion.glb", new[] { "Idle" }, new[] { "Combat_Idle", "Idle" },
        new[] { "WalkForward" }, new[] { "Attack1", "Attack2", "Attack3", "Attack4", "Attack5" }, new[] { "Death1", "Death2", "Death3" });
    private static readonly ActorModel BrahminModel = new(CreatureDirectory + "Brahmin.glb", new[] { "Idle" }, new[] { "IdleCombat", "Idle" },
        new[] { "WalkForward", "RunForward" }, new[] { "Attack1", "Attack2", "Attack3" }, new[] { "Death1", "Death2" }, Scale: BrahminScale);
    private static readonly ActorModel DogModel = new(CreatureDirectory + "Dog.glb", new[] { "Idle" }, new[] { "Combat_Idle", "Idle" },
        new[] { "WalkForward", "RunForward" }, new[] { "Attack1", "Attack2", "Attack3" }, new[] { "Death1", "Death2" }, Scale: DogScale);
    private static readonly ActorModel SporePlantModel = new(CreatureDirectory + "SporePlant.glb", new[] { "Idle" }, new[] { "IdleCombat", "Idle" },
        new[] { "IdleCombat", "Idle" }, new[] { "Attack1", "Attack2" }, new[] { "Death1" }, Scale: SporePlantScale);
    private static readonly ActorModel GeckoModel = new(CreatureDirectory + "Gecko.glb", new[] { "Idle" }, new[] { "IdleCombat", "Combat_Idle", "Idle" },
        new[] { "WalkForward", "RunForward" }, new[] { "Attack1", "Attack2", "Attack3", "Attack4", "Attack5", "Attack6" }, new[] { "Death1", "Death2" }, Scale: GeckoScale);
    private static readonly ActorModel GeckoToughModel = new(CreatureDirectory + "GeckoTough.glb", new[] { "Idle" }, new[] { "IdleCombat", "Combat_Idle", "Idle" },
        new[] { "WalkForward", "RunForward" }, new[] { "Attack1", "Attack2", "Attack3", "Attack4", "Attack5", "Attack6" }, new[] { "Death1", "Death2" }, Scale: GeckoToughScale);
    private static readonly ActorModel PigRatModel = new(KlamathSceneryCatalog.CreaturesDir + "PigRat.glb", new[] { "Idle" }, new[] { "IdleCombat", "Idle" },
        new[] { "WalkForward" }, new[] { "Attack1" }, new[] { "Death1" }, Scale: 0.88f);
    // The humans' only walk cycle holds a rifle up: its upper body is replaced by the idle pose (unarmed) or the spear
    // idle pose (spear in hand), keeping the legs and hips of the cycle.
    private const string UnarmedWalk = "Walk_Unarmed", SpearWalk = "Walk_Spear",
        AntNaturalCollapse = "Death_Collapse_Natural", AntNaturalCollapse3 = "Death3_Collapse_Natural",
        SneakIdleClip = "Sneak_Idle", SneakWalkClip = "Walk_Sneak",
        CoverHalfIdleClip = "Cover_Half_Crouch_Idle", CoverTallIdleClip = "Cover_Tall_Wall_Back_Idle", CoverFirearmShootClip = "Cover_Firearm_Lean_Shoot";
    private int _deathVarietyCounter;
    private static ActorModel HumanModel(string file) => new(file.StartsWith("res://", StringComparison.Ordinal) ? file : CharacterDirectory + file, new[] { "Idle" }, new[] { "Combat_Unarmed_Idle", "Idle" },
        new[] { UnarmedWalk, "WalkForward" }, new[] { "Attack_Unarmed_1", "Attack_Unarmed_2", "Attack_Unarmed_3", "Attack_Unarmed_Power" },
        new[] { "Death1", "Death2", "Death3", "DeathBack01", "DeathChest01" },
        new[] { "Combat_Spear_Idle", "Combat_Unarmed_Idle" }, new[] { "Attack_Spear_1", "Attack_Spear_2", "Attack_Spear_3", "Attack_Spear_Power" },
        new[] { SpearWalk, UnarmedWalk, "WalkForward" }, HumanScale);
    private static readonly Dictionary<int, ActorModel> CreatureFiles = WithKlamathCreatures(new()
    {
        [GiantAntPid] = AntModel, [WorldSession.RadscorpionPid] = ScorpionModel, [CameronPid] = HumanModel("Cameron.glb"),
        [BrahminPid] = BrahminModel, [DogPid] = DogModel, [SporePlantPid] = SporePlantModel,
        [LittleGeckoPid] = GeckoModel, [ToughGeckoPid] = GeckoToughModel,
        [GoldenGeckoPid] = GeckoToughModel, [ToughGoldenGeckoPid] = GeckoToughModel,
        [KlamathSceneryCatalog.PigRatPid] = PigRatModel
    });
    // The Klamath creatures without a model of their own in this table (KlamathCreatureCatalog): the FO4 rodents
    // and robots (tools/Export-KlamathCreaturePack.py), the Weak Brahmin on the Brahmin's rig and the Tough Pig Rat on the Pig Rat.
    private static Dictionary<int, ActorModel> WithKlamathCreatures(Dictionary<int, ActorModel> files)
    {
        foreach (KlamathCreatureSpec creature in KlamathCreatureCatalog.Creatures)
            files[creature.Pid] = creature.Rig switch
            {
                KlamathCreatureRig.Brahmin => BrahminModel with { Scale = creature.Scale },
                KlamathCreatureRig.StaticPigRat => PigRatModel with { Scale = creature.Scale },
                _ => new(creature.ModelPath, new[] { "Idle" }, new[] { "IdleCombat", "Idle" }, new[] { "WalkForward", "RunForward" },
                    new[] { "Attack1", "Attack2", "Attack3" }, new[] { "Death1", "Death2" }, Scale: creature.Scale)
            };
        return files;
    }
    private ActorModel PlayerModel => HumanModel(CharacterAppearanceCatalog.For(_campaign?.Character).Model!);
    private static readonly string[] LoopClips = { "Idle", "IdleCombat", "Combat_Idle", "Combat_Unarmed_Idle", "Combat_Spear_Idle", "WalkForward", "RunForward",
        "Dialogue_Idle", UnarmedWalk, SpearWalk, "Combat_Spear_Idle_L", SpearWalk + "_L", SneakIdleClip, SneakWalkClip, CoverHalfIdleClip, CoverTallIdleClip };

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
        public float BaseYaw { get; set; } = model.Rotation.Y;
        public float Moving { get; set; }
        public float SmoothedSpeed { get; set; }
        public float Floor { get; init; }
        public Vector3 ReactionOffset { get; set; }
        public Vector3 ReactionVelocity { get; set; }
        public Vector3 ReactionTilt { get; set; }
        public Vector3 ReactionTiltVelocity { get; set; }
        public string? AttackTargetId { get; set; }
        public float? EngagedAimYaw { get; set; }
        public Vector3 AttackLungeDir { get; set; }
        public float AttackLungeDistance { get; set; }
        public float AttackLungeElapsed { get; set; }
        public float AttackLungeHitTime { get; set; }
        public float AttackLungeTotalTime { get; set; }
        public float HoverTime { get; set; }
        public float HoverPitch { get; set; }
        public Node3D? ThrusterFlame { get; set; }
        public string? LastAttackClip { get; set; }
        public uint AttackVarietyCounter { get; set; }
        public int LastDeathVariant { get; set; } = -1;
        public bool CorpseApplied { get; set; }
        public bool CorpseCentered { get; set; }
        public bool CorpseNeedsCentering { get; set; }
        public bool CorpseColliderFitted { get; set; }
        public int CorpseColliderFitCountdown { get; set; }
        public Aabb? FittedCorpseLocalAabb { get; set; }
        public Node3D? Spear { get; set; }
        public PistolVisual? Pistol { get; set; }
        // FO4 pipeline models: one spear per place (right/left hand, back on either side), the hand the spear is
        // wielded in (null: not wielded) and the draw/holster clip in progress with the moment it moves the spear.
        public Dictionary<string, Node3D>? Spears { get; set; }
        public Hand? Wielded { get; set; }
        public bool SpearKnown { get; set; }
        public (string Clip, float SwapAt, Hand Hand, bool Draw)? Swap { get; set; }
        public Dictionary<string, Dictionary<string, float>> Events { get; set; } = new();
        /// <summary>The model's own spear attack clips before any library replaced them (restored when the mod swap is turned off).</summary>
        public Dictionary<string, Animation> OwnSpearAttacks { get; set; } = new();
        // Shown for at least a frame: a death from then on is played, before it (a rebuild or a load) it is already over.
        public bool Settled { get; set; }
        public PlayerOutfitKind ActiveOutfit { get; set; } = PlayerOutfitKind.Tribal;
        public int ActiveOutfitGender { get; set; } = -1;
    }

    private PlayerOutfitKind? _playerOutfitOverride;
    private readonly Dictionary<string, PackedScene?> _garmentScenes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedGarmentPart[]> _garmentParts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PackedScene?> _actorScenes = new();
    private readonly Dictionary<string, ActorRig> _creatureModels = new();
    private ActorRig? _playerRig;
    private BoxShape3D? _humanCritterShape;
    private StandardMaterial3D? _fallenOverlay;
    private Dictionary<string, Animation>? _humanFo4Animations;
    private Dictionary<string, Dictionary<string, float>>? _humanFo4Events;
    private readonly Dictionary<string, Dictionary<string, Animation>> _remappedHumanFo4Cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _threadedPreloadPaths = new(StringComparer.Ordinal);
    private bool _arroyoPreloadRequested;
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, float>>> _creatureFo4Events = new(StringComparer.Ordinal);
    private bool _humanFo4Loaded;

    private PackedScene? LoadPackedSceneFast(string path)
    {
        if (!ResourceLoader.Exists(path)) return null;
        if (_threadedPreloadPaths.Remove(path))
        {
            ResourceLoader.ThreadLoadStatus status = ResourceLoader.LoadThreadedGetStatus(path);
            if (status is ResourceLoader.ThreadLoadStatus.Loaded or ResourceLoader.ThreadLoadStatus.InProgress)
            {
                if (ResourceLoader.LoadThreadedGet(path) is PackedScene threaded)
                    return _resources.Own(threaded);
            }
        }
        return _resources.Own(ResourceLoader.Load<PackedScene>(path));
    }

    private void RequestArroyoBackgroundPreload()
    {
        if (_arroyoPreloadRequested || _test || _capture != null || DisplayServer.GetName() == "headless") return;
        _arroyoPreloadRequested = true;
        string[] paths =
        {
            CreatureDirectory + "Brahmin.glb",
            CreatureDirectory + "SporePlant.glb",
            CreatureDirectory + "Dog.glb",
            CreatureDirectory + "Gecko.glb",
            CreatureDirectory + "GeckoTough.glb",
            ArroyoOverhaulDir + "ArroyoBrocFlower.glb",
            ArroyoOverhaulDir + "ArroyoXanderRoot.glb",
            ArroyoOverhaulDir + "ArroyoRadGooSplat.glb",
            ArroyoNpcCatalog.ElderModel,
            ArroyoNpcCatalog.HakuninModel,
            ArroyoNpcCatalog.MynocModel,
            ArroyoNpcCatalog.CameronModel,
            ArroyoNpcCatalog.MaleVillagerA,
            ArroyoNpcCatalog.MaleVillagerB,
            ArroyoNpcCatalog.FemaleVillagerA,
            ArroyoNpcCatalog.FemaleVillagerB,
            ArroyoOverhaulDir + "ArroyoLodgeOpen.glb",
            ArroyoOverhaulDir + "ArroyoLodgeOpenSide.glb",
            ArroyoOverhaulDir + "ArroyoHeadShrine.glb",
            ArroyoOverhaulDir + "ArroyoCaveEntrance.glb",
            ArroyoOverhaulDir + "ArroyoCanyonWall01.glb",
            ArroyoOverhaulDir + "ArroyoCanyonWall02.glb",
            ArroyoVault13Dir + "V13_ArroyoWell.glb",
            GarmentDirectory + "Vault13Suit_Male.glb",
            GarmentDirectory + "Vault13Suit_Female.glb",
            GarmentDirectory + "Vault13Suit_Armored_Male.glb",
            GarmentDirectory + "Vault13Suit_Armored_Female.glb",
            GarmentDirectory + "ArroyoCameronOutfit_Male.glb",
            GarmentDirectory + "ArroyoCameronPantsTop_Female.glb",
            GarmentDirectory + "ArroyoRobe_Male.glb",
            GarmentDirectory + "ArroyoRobe_Female.glb",
            ArroyoOverhaulDir + "ArroyoBoulder01.glb",
            ArroyoOverhaulDir + "ArroyoBoulder02.glb",
            ArroyoOverhaulDir + "ArroyoBoulder03.glb"
        };
        foreach (string path in paths)
        {
            if (_actorScenes.ContainsKey(path) || _arroyoAssets.ContainsKey(path) || !ResourceLoader.Exists(path)) continue;
            if (ResourceLoader.LoadThreadedRequest(path) == Error.Ok)
                _threadedPreloadPaths.Add(path);
        }
    }

    private float CritterHeight(int pid) => pid switch
    {
        BrahminPid => 1.55f,
        SporePlantPid => 1.55f,
        DogPid => 0.95f,
        LittleGeckoPid => 1.05f,
        ToughGeckoPid or GoldenGeckoPid or ToughGoldenGeckoPid => 1.25f,
        _ when KlamathCreatureCatalog.For(pid) is { } klamath => klamath.Height,
        _ when ArroyoNpcCatalog.IsArroyoHumanPid(pid) => 1.92f,
        _ => CreatureFiles.TryGetValue(pid, out ActorModel? spec) && Mathf.IsEqualApprox(spec.Scale, HumanScale)
            ? 1.92f
            : Dimensions(PreviewKind.Critter).Y
    };

    private PackedScene? ActorScene(string path)
    {
        if (_actorScenes.TryGetValue(path, out PackedScene? scene)) return scene;
        scene = LoadPackedSceneFast(path);
        // glTF clips import without looping: the idles and the walk cycle loop (the animations are shared resources).
        if (scene != null)
        {
            Node root = scene.Instantiate();
            try
            {
                if (root.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player)
                {
                    Skeleton3D? skeleton = root.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
                    if (skeleton != null)
                    {
                        DeriveWalk(player, skeleton, UnarmedWalk, "Idle");
                        DeriveWalk(player, skeleton, SpearWalk, "Combat_Spear_Idle");
                    }
                    if (path.EndsWith("GiantAnt.glb", StringComparison.Ordinal))
                    {
                        MergeExternalCreatureClips(player, skeleton, AntFo4AnimsModel);
                        if (player.HasAnimation("Death2"))
                            DeriveStretchedClip(player, AntNaturalCollapse, "Death2", 0.72f);
                        if (player.HasAnimation("Death3"))
                            DeriveStretchedClip(player, AntNaturalCollapse3, "Death3", 0.75f);
                        if (player.HasAnimation("Death1"))
                        {
                            foreach (string collapseClip in new[] { "Death2", AntNaturalCollapse, "Death3", AntNaturalCollapse3, "Death4" })
                                if (player.HasAnimation(collapseClip)) player.SetBlendTime("Death1", collapseClip, 0.22);
                        }
                    }
                    else if (path.EndsWith("Radscorpion.glb", StringComparison.Ordinal))
                    {
                        MergeExternalCreatureClips(player, skeleton, ScorpionFo4AnimsModel);
                    }
                    else if (path.EndsWith("Gecko.glb", StringComparison.Ordinal) || path.EndsWith("GeckoTough.glb", StringComparison.Ordinal))
                    {
                        MergeExternalCreatureClips(player, skeleton, GeckoFo4AnimsModel);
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

    // Stretches a short collapse clip (Giant Ant Death2 = 0.333s) into a smoother natural fall (~0.72s) without editing source GLBs.
    private static void DeriveStretchedClip(AnimationPlayer player, string name, string sourceClip, float targetSeconds)
    {
        if (player.HasAnimation(name) || !player.HasAnimation(sourceClip)) return;
        Animation src = player.GetAnimation(sourceClip);
        if (src.Length <= 0.01f) return;
        float ratio = targetSeconds / (float)src.Length;
        Animation copy = (Animation)src.Duplicate(true);
        copy.Length = targetSeconds;
        for (int track = 0; track < copy.GetTrackCount(); track++)
        {
            for (int key = copy.TrackGetKeyCount(track) - 1; key >= 0; key--)
                copy.TrackSetKeyTime(track, key, copy.TrackGetKeyTime(track, key) * ratio);
        }
        player.GetAnimationLibrary(player.FindAnimationLibrary(src)).AddAnimation(name, copy);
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
        if (player != null && Mathf.IsEqualApprox(spec.Scale, HumanScale))
        {
            rig.OwnSpearAttacks = SpearAttackClips.Where(c => player.HasAnimation(c)).ToDictionary(c => c, c => player.GetAnimation(c), StringComparer.Ordinal);
            EnsureHumanFo4Clips(model, player);
            MergeClipEvents(rig.Events, _humanFo4Events);
            if (player.HasAnimation(CoverFirearmShootClip) && !rig.Events.ContainsKey(CoverFirearmShootClip))
                rig.Events[CoverFirearmShootClip] = new Dictionary<string, float> { ["HitFrame"] = 0.05f };
        }
        else if (player != null && (spec == AntModel || spec == ScorpionModel || spec == BrahminModel || spec == DogModel || spec == SporePlantModel || spec == GeckoModel || spec == GeckoToughModel))
        {
            string animModel = spec == AntModel ? AntFo4AnimsModel
                : spec == ScorpionModel ? ScorpionFo4AnimsModel
                : spec == BrahminModel ? BrahminFo4AnimsModel
                : spec == DogModel ? DogFo4AnimsModel
                : spec == GeckoModel ? GeckoFo4AnimsModel
                : spec == GeckoToughModel ? GeckoToughFo4AnimsModel
                : SporePlantFo4AnimsModel;
            MergeClipEvents(rig.Events, CreatureFo4EventsFor(animModel));
            if (spec == AntModel && player.HasAnimation("Death1"))
            {
                foreach (string collapseClip in new[] { "Death2", AntNaturalCollapse, "Death3", AntNaturalCollapse3, "Death4" })
                    if (player.HasAnimation(collapseClip)) player.SetBlendTime("Death1", collapseClip, 0.22);
            }
        }
        if (player != null) PlayClip(player, spec.Idle);
        if (IsHoverRobotRig(rig)) AttachMrHandyThrusterFlame(rig);
        return rig;
    }

    private static bool IsHoverRobotRig(ActorRig rig) =>
        rig.Spec.Path.Equals(KlamathCreatureCatalog.MrHandyModel, StringComparison.Ordinal);

    private void AttachMrHandyThrusterFlame(ActorRig rig)
    {
        if (rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault() is not { } skeleton)
            return;
        // COM sits centered at (0, +68.9, 0) directly above the thruster nozzle (Y = +46..+52); in COM's local frame,
        // +X is world UP (+Y), so placing the flame at (-26, 0, 0) rotated -90 deg around Z aims the exhaust straight DOWN.
        string? attachBone = skeleton.FindBone("COM") >= 0 ? "COM" : skeleton.FindBone("Pelvis") >= 0 ? "Pelvis" : null;
        if (attachBone == null) return;
        var boneAttach = new BoneAttachment3D { Name = "MrHandyThrusterSocket", BoneName = attachBone };
        skeleton.AddChild(boneAttach);
        var jetPivot = new Node3D
        {
            Name = "MrHandyThrusterFlame",
            Position = new Vector3(-28f, 0f, 0f),
            RotationDegrees = new Vector3(0f, 0f, -90f)
        };
        boneAttach.AddChild(jetPivot);

        var outerCone = new CylinderMesh
        {
            TopRadius = 4.2f,
            BottomRadius = 0.45f,
            Height = 22f,
            RadialSegments = 12,
            Rings = 1
        };
        var outerMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(1.0f, 0.58f, 0.16f, 0.48f),
            EmissionEnabled = true,
            Emission = new Color(1.0f, 0.52f, 0.14f),
            EmissionEnergyMultiplier = 2.0f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        });
        var outerMesh = new MeshInstance3D
        {
            Name = "OuterExhaust",
            Mesh = _worldResources.Own(outerCone),
            MaterialOverride = outerMat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        outerMesh.SetMeta("no_outline", true);
        jetPivot.AddChild(outerMesh);

        var innerCone = new CylinderMesh
        {
            TopRadius = 2.3f,
            BottomRadius = 0.22f,
            Height = 13f,
            RadialSegments = 10,
            Rings = 1
        };
        var innerMat = _worldResources.Own(new StandardMaterial3D
        {
            AlbedoColor = new Color(0.68f, 0.88f, 1.0f, 0.72f),
            EmissionEnabled = true,
            Emission = new Color(0.55f, 0.84f, 1.0f),
            EmissionEnergyMultiplier = 2.8f,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled
        });
        var innerMesh = new MeshInstance3D
        {
            Name = "InnerCore",
            Mesh = _worldResources.Own(innerCone),
            MaterialOverride = innerMat,
            Position = new Vector3(0f, 4.5f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        innerMesh.SetMeta("no_outline", true);
        jetPivot.AddChild(innerMesh);
        rig.ThrusterFlame = jetPivot;
    }

    private static void MergeClipEvents(Dictionary<string, Dictionary<string, float>> target, Dictionary<string, Dictionary<string, float>>? source)
    {
        if (source == null) return;
        foreach (var (clipName, ev) in source)
            target[clipName] = new Dictionary<string, float>(ev);
    }

    private Dictionary<string, Dictionary<string, float>> CreatureFo4EventsFor(string animGlbPath)
    {
        if (_creatureFo4Events.TryGetValue(animGlbPath, out var cached)) return cached;
        return _creatureFo4Events[animGlbPath] = LoadAnimLibEvents(animGlbPath);
    }

    private static Dictionary<string, Dictionary<string, float>> LoadAnimLibEvents(string animGlbPath)
    {
        var events = new Dictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
        string metaPath = animGlbPath[..^Path.GetExtension(animGlbPath).Length] + ".animlib.json";
        if (!Godot.FileAccess.FileExists(metaPath)) return events;
        using var doc = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(metaPath));
        if (!doc.RootElement.TryGetProperty("clips", out var clipsObj)) return events;
        foreach (var clipProp in clipsObj.EnumerateObject())
        {
            if (!clipProp.Value.TryGetProperty("events", out var eventsArr)) continue;
            var map = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var ev in eventsArr.EnumerateArray())
            {
                if (!ev.TryGetProperty("name", out var nameEl) || !ev.TryGetProperty("time_sec", out var timeEl)) continue;
                string evName = (nameEl.GetString() ?? "").Trim();
                float t = (float)timeEl.GetDouble();
                // Havok annotations differ in case between sources ("HitFrame", "hitframe", "PreHitFrame").
                string? known = evName.ToLowerInvariant() switch
                {
                    "hitframe" => "HitFrame", "prehitframe" => "preHitFrame", "attachhand" => "AttachHand", "attachback" => "AttachBack",
                    "soundplay.wpnpistol10mmreloadmagout" => "MagazineOut", "soundplay.wpnpistol10mmreloadmagin" => "MagazineIn",
                    "soundplay.wpnpistol10mmreloadboltclose" => "BoltClose", _ => null
                };
                if (known != null)
                    map[known] = t;
                if (FirearmAnimationModels.Contains(animGlbPath)
                    && (evName.StartsWith("SoundPlay.", StringComparison.OrdinalIgnoreCase)
                    || evName.StartsWith("CullBone.", StringComparison.OrdinalIgnoreCase)
                    || evName.StartsWith("UnCullBone.", StringComparison.OrdinalIgnoreCase)
                    || evName.Equals("EjectShellCasing", StringComparison.OrdinalIgnoreCase)))
                {
                    if ((animGlbPath is SecondWeaponPackAnimationModel or ThirdWeaponPackAnimationModel) && map.ContainsKey(evName))
                        map[$"{evName}#{map.Count}"] = t;
                    else map[evName] = t;
                }
                else if (evName.StartsWith("weaponFire", StringComparison.Ordinal) && !map.ContainsKey("HitFrame"))
                    map["HitFrame"] = Math.Max(0.05f, t);
            }
            if (map.Count > 0) events[clipProp.Name] = map;
        }
        return events;
    }

    private readonly Dictionary<string, Dictionary<string, Animation>> _rawGlbAnimationsCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, Dictionary<string, float>>> _clipEventsCache = new(StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, Animation> ReadAnimationsFromGlb(string animGlbPath)
    {
        if (_rawGlbAnimationsCache.TryGetValue(animGlbPath, out Dictionary<string, Animation>? cached))
            return cached;
        var clips = new Dictionary<string, Animation>(StringComparer.Ordinal);
        if (ResourceLoader.Exists(animGlbPath) && ResourceLoader.Load<PackedScene>(animGlbPath) is { } animScene)
        {
            Node animRoot = animScene.Instantiate();
            try
            {
                if (animRoot.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } srcPlayer)
                {
                    foreach (StringName animName in srcPlayer.GetAnimationList())
                    {
                        string key = animName.ToString();
                        int slash = key.LastIndexOf('/');
                        string clipName = slash >= 0 ? key[(slash + 1)..] : key;
                        clips[clipName] = _resources.Own((Animation)srcPlayer.GetAnimation(animName).Duplicate(true));
                    }
                }
            }
            finally { animRoot.Free(); }
        }
        else
        {
            GD.PushWarning($"CREATURE_MODEL_UNAVAILABLE: {animGlbPath}");
        }
        _rawGlbAnimationsCache[animGlbPath] = clips;
        return clips;
    }

    private static string ResolveSkeletonTrackPrefix(AnimationPlayer player, Skeleton3D skeleton, string referenceClip)
    {
        string skeletonPath = player.GetNodeOrNull(player.RootNode) is { } rootNode
            ? rootNode.GetPathTo(skeleton).ToString()
            : skeleton.Name.ToString();
        if (player.HasAnimation(referenceClip))
        {
            Animation refAnim = player.GetAnimation(referenceClip);
            for (int t = 0; t < refAnim.GetTrackCount(); t++)
            {
                string raw = refAnim.TrackGetPath(t).ToString();
                int colon = raw.LastIndexOf(':');
                if (colon > 0) { skeletonPath = raw[..colon]; break; }
            }
        }
        return skeletonPath;
    }

    private static Animation CloneRemappedAnimation(Animation template, string clipName, string skeletonPath, Skeleton3D? skeleton)
    {
        var cloned = (Animation)template.Duplicate(true);
        cloned.LoopMode = LoopClips.Contains(clipName) || IsPistolLoop(clipName) ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None;
        for (int t = cloned.GetTrackCount() - 1; t >= 0; t--)
        {
            string raw = cloned.TrackGetPath(t).ToString();
            int colon = raw.LastIndexOf(':');
            if (colon <= 0) continue;
            string boneName = raw[(colon + 1)..];
            if (skeleton != null && skeleton.FindBone(boneName) < 0)
            {
                cloned.RemoveTrack(t);
                continue;
            }
            if (raw[..colon] != skeletonPath)
                cloned.TrackSetPath(t, new NodePath($"{skeletonPath}:{boneName}"));
        }
        return cloned;
    }

    private void MergeExternalCreatureClips(AnimationPlayer targetPlayer, Skeleton3D? targetSkeleton, string externalGlbPath)
    {
        if (targetSkeleton == null || !targetPlayer.HasAnimation("Idle")) return;
        Dictionary<string, Animation> imported = ReadAnimationsFromGlb(externalGlbPath);
        if (imported.Count == 0) return;

        string refClip = targetPlayer.HasAnimation("WalkForward") ? "WalkForward" : "Idle";
        string skeletonPath = ResolveSkeletonTrackPrefix(targetPlayer, targetSkeleton, refClip);
        StringName libName = targetPlayer.FindAnimationLibrary(targetPlayer.GetAnimation("Idle"));
        AnimationLibrary lib = targetPlayer.GetAnimationLibrary(libName);

        foreach (var (clipName, template) in imported)
        {
            Animation remapped = CloneRemappedAnimation(template, clipName, skeletonPath, targetSkeleton);
            if (lib.HasAnimation(clipName)) lib.RemoveAnimation(clipName);
            lib.AddAnimation(clipName, remapped);
        }
    }

    private void LoadHumanFo4Animations()
    {
        if (_humanFo4Loaded) return;
        _humanFo4Loaded = true;
        _humanFo4Animations = ReadAnimationsFromGlb(HumanFo4AnimsModel);
        _humanFo4Events = LoadAnimLibEvents(HumanFo4AnimsModel);
        if (ResourceLoader.Exists(PistolAnimationModel))
        {
            foreach (var (clip, anim) in ReadAnimationsFromGlb(PistolAnimationModel)) _humanFo4Animations[clip] = anim;
            foreach (var (clip, events) in LoadAnimLibEvents(PistolAnimationModel)) _humanFo4Events[clip] = events;
        }
        foreach (string path in FirearmAnimationModels)
        {
            if (!ResourceLoader.Exists(path)) continue;
            foreach (var (clip, anim) in ReadAnimationsFromGlb(path)) _humanFo4Animations[clip] = anim;
            foreach (var (clip, events) in LoadAnimLibEvents(path)) _humanFo4Events[clip] = events;
        }
        // Merge authentic FO4 unarmed kick, knockdown and get-up clips onto the shared human library.
        if (ResourceLoader.Exists(UnarmedKickFo4AnimsModel))
        {
            foreach (var (clipName, anim) in ReadAnimationsFromGlb(UnarmedKickFo4AnimsModel))
                _humanFo4Animations[clipName] = anim;
            foreach (var (clipName, ev) in LoadAnimLibEvents(UnarmedKickFo4AnimsModel))
                _humanFo4Events[clipName] = ev;
        }
        if (!WastelandSpearAttacks) return;
        // The mod's attacks replace the spear attack clips (and their events); everything else keeps the FO4 library's.
        Dictionary<string, Animation> mod = ReadAnimationsFromGlb(WastelandSpearAnimsModel);
        Dictionary<string, Dictionary<string, float>> modEvents = LoadAnimLibEvents(WastelandSpearAnimsModel);
        foreach (string clip in SpearAttackClips)
        {
            if (!mod.TryGetValue(clip, out Animation? animation)) continue;
            _humanFo4Animations[clip] = animation;
            if (modEvents.TryGetValue(clip, out var ev)) _humanFo4Events[clip] = ev; else _humanFo4Events.Remove(clip);
        }
    }

    /// <summary>Spear attacks from the Wasteland Spears mod instead of the FO4 2HM/authored ones (test swap, a preference).</summary>
    internal bool WastelandSpearAttacks { get; private set; }

    /// <summary>Switches the spear attack clips on every human actor already in the scene, and on those attached later.</summary>
    internal void SetWastelandSpearAttacks(bool on)
    {
        if (WastelandSpearAttacks == on && _humanFo4Loaded) return;
        WastelandSpearAttacks = on;
        _humanFo4Loaded = false;
        _remappedHumanFo4Cache.Clear();
        foreach (ActorRig rig in _creatureModels.Values.Append(_playerRig).OfType<ActorRig>())
        {
            if (rig.Player == null || !Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale)) continue;
            ReplaceSpearAttacks(rig);
            Dictionary<string, Dictionary<string, float>> own = ClipEvents(rig.Spec.Path);
            foreach (string clip in SpearAttackClips)
            {
                rig.Events.Remove(clip);
                if (own.TryGetValue(clip, out var ev)) rig.Events[clip] = new Dictionary<string, float>(ev);
            }
            MergeClipEvents(rig.Events, _humanFo4Events);
        }
    }

    // Only the spear attack clips change: from the loaded library (FO4, or the mod when the swap is on), else the model's own
    // (Attack_Spear_1 comes from each NPC's GLB). Every other clip keeps its instance.
    private void ReplaceSpearAttacks(ActorRig rig)
    {
        LoadHumanFo4Animations();
        AnimationPlayer player = rig.Player!;
        Skeleton3D? skeleton = rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        string? walkBase = player.HasAnimation(UnarmedWalk) ? UnarmedWalk : player.HasAnimation("WalkForward") ? "WalkForward" : null;
        if (skeleton == null || walkBase == null || !player.HasAnimation("Idle")) return;
        string skeletonPath = ResolveSkeletonTrackPrefix(player, skeleton, walkBase);
        AnimationLibrary lib = player.GetAnimationLibrary(player.FindAnimationLibrary(player.GetAnimation("Idle")));
        foreach (string clip in SpearAttackClips)
        {
            if (lib.HasAnimation(clip)) lib.RemoveAnimation(clip);
            if (_humanFo4Animations?.TryGetValue(clip, out Animation? template) == true) lib.AddAnimation(clip, CloneRemappedAnimation(template!, clip, skeletonPath, skeleton));
            else if (rig.OwnSpearAttacks.TryGetValue(clip, out Animation? kept)) lib.AddAnimation(clip, kept);
        }
    }

    // Loads authentic Fallout 4 HKX clips from Human_FO4_Anims.glb onto a shallow-duplicated AnimationLibrary
    // per actor instance so shared PresetMale*.glb scenes retain their 21 authored clips for CharacterModelPreview checks.
    private void EnsureHumanFo4Clips(Node3D model, AnimationPlayer player)
    {
        LoadHumanFo4Animations();
        if (_humanFo4Animations == null || _humanFo4Animations.Count == 0) return;

        Skeleton3D? skeleton = model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (skeleton == null || !player.HasAnimation("Idle")) return;
        string? walkBase = player.HasAnimation(UnarmedWalk) ? UnarmedWalk : player.HasAnimation("WalkForward") ? "WalkForward" : null;
        if (walkBase == null) return;

        Animation idleSrc = player.GetAnimation("Idle");
        StringName libName = player.FindAnimationLibrary(idleSrc);
        AnimationLibrary origLib = player.GetAnimationLibrary(libName);
        if (!origLib.HasAnimation("Hit_Chest_Front"))
        {
            var customLib = new AnimationLibrary();
            foreach (StringName animName in origLib.GetAnimationList())
                customLib.AddAnimation(animName, origLib.GetAnimation(animName));
            player.RemoveAnimationLibrary(libName);
            player.AddAnimationLibrary(libName, customLib);
            origLib = customLib;
        }

        string skeletonPath = ResolveSkeletonTrackPrefix(player, skeleton, walkBase);
        string cacheKey = $"{skeletonPath}|{skeleton.GetBoneCount()}|{(WastelandSpearAttacks ? 1 : 0)}";
        if (!_remappedHumanFo4Cache.TryGetValue(cacheKey, out Dictionary<string, Animation>? remappedSet))
        {
            remappedSet = new Dictionary<string, Animation>(_humanFo4Animations.Count, StringComparer.Ordinal);
            foreach (var (clipName, template) in _humanFo4Animations)
                remappedSet[clipName] = _resources.Own(CloneRemappedAnimation(template, clipName, skeletonPath, skeleton));
            foreach (string clip in PistolClips.Concat(LongGunClips)
                .Concat(FirearmPack.Values.SelectMany(p => new[] { p.Shot, p.Reload, p.Burst, p.Cycle })).Distinct())
                if (remappedSet.TryGetValue(clip, out Animation? animation))
                    remappedSet[clip + "_L"] = _resources.Own(MirrorPistolClip(animation, skeleton, skeletonPath));
            _remappedHumanFo4Cache[cacheKey] = remappedSet;
        }

        foreach (var (clipName, sharedAnim) in remappedSet)
        {
            if (origLib.HasAnimation(clipName)) origLib.RemoveAnimation(clipName);
            origLib.AddAnimation(clipName, sharedAnim);
        }
    }

    private readonly Dictionary<string, ActorModel> _arroyoHumanModels = new(StringComparer.OrdinalIgnoreCase);
    private ResourceCatalog? _scriptNameCatalog;
    private readonly Dictionary<int, string?> _scriptNameCache = new();

    private string? ScriptNameFor(MapObject obj)
    {
        int idx = obj.Header.ScriptIndex;
        if (idx <= 0 || _artLists == null) return null;
        if (!ReferenceEquals(_scriptNameCatalog, _artLists))
        {
            _scriptNameCatalog = _artLists;
            _scriptNameCache.Clear();
        }
        if (_scriptNameCache.TryGetValue(idx, out string? cached)) return cached;
        string? resolved;
        try { resolved = _artLists.ListEntry("scripts/scripts.lst", idx, ""); }
        catch (InvalidDataException) { resolved = null; }
        _scriptNameCache[idx] = resolved;
        return resolved;
    }

    private ArroyoNpcSpec? ResolveArroyoNpc(PreviewObject obj) =>
        _campaign != null && obj.Kind == PreviewKind.Critter
            ? ArroyoNpcCatalog.Resolve(_campaign.CurrentMap, obj.Source, ScriptNameFor(obj.Source))
            : null;

    private string? CritterArtFor(MapObject obj)
    {
        if (_artLists == null) return null;
        try { return _artLists.ListEntry("art/critters/critters.lst", obj.Header.Fid & 0xFFF, ""); }
        catch (InvalidDataException) { return null; }
    }

    private KlamathNpcSpec? ResolveKlamathNpc(PreviewObject obj) =>
        _campaign != null && obj.Kind == PreviewKind.Critter
            ? KlamathNpcCatalog.Resolve(_campaign.CurrentMap, obj.Source, ScriptNameFor(obj.Source), CritterArtFor(obj.Source))
            : null;

    private ActorModel? ResolveCritterActorModel(PreviewObject obj, out ArroyoNpcSpec? arroyoNpc, out NpcGarmentKind fallbackGarment,
        out bool fallbackFemale)
    {
        arroyoNpc = null;
        fallbackGarment = NpcGarmentKind.None;
        fallbackFemale = false;
        if (CreatureFiles.TryGetValue(obj.Source.Header.Pid, out ActorModel? direct))
            return direct;
        arroyoNpc = ResolveArroyoNpc(obj);
        if (arroyoNpc != null)
        {
            string cacheKey = arroyoNpc.ModelPath + (arroyoNpc.CarriesSpear ? "|spear" : "");
            if (!_arroyoHumanModels.TryGetValue(cacheKey, out ActorModel? model))
            {
                ActorModel baseHuman = HumanModel(arroyoNpc.ModelPath);
                model = arroyoNpc.CarriesSpear
                    ? baseHuman with { Idle = new[] { "Combat_Spear_Idle", "Idle" } }
                    : baseHuman;
                _arroyoHumanModels[cacheKey] = model;
            }
            return model;
        }
        // KLA-001 3D: the Klamath townsfolk on FO4 presets, dressed after their original art (KlamathNpcCatalog).
        if (ResolveKlamathNpc(obj) is { } klamathNpc)
        {
            fallbackGarment = klamathNpc.Garment;
            fallbackFemale = klamathNpc.IsFemale;
            if (!_arroyoHumanModels.TryGetValue(klamathNpc.ModelPath, out ActorModel? klamathModel))
                _arroyoHumanModels[klamathNpc.ModelPath] = klamathModel = HumanModel(klamathNpc.ModelPath);
            return klamathModel;
        }
        // Global robed NPC fallback across any Fallout 2 map (Bridgekeeper, Hubologists, Monks, Elders with narobe/marobe/harobe FID)
        if (ArroyoNpcCatalog.IsRobeCritterFid(obj.Source.Header.Fid))
        {
            fallbackGarment = NpcGarmentKind.MonkRobe;
            string robeKey = ArroyoNpcCatalog.HakuninModel + "|robe";
            if (!_arroyoHumanModels.TryGetValue(robeKey, out ActorModel? robeModel))
                _arroyoHumanModels[robeKey] = robeModel = HumanModel(ArroyoNpcCatalog.HakuninModel);
            return robeModel;
        }
        return null;
    }

    private static string? NpcGarmentAssetPath(NpcGarmentKind garment, bool isFemale) => garment switch
    {
        NpcGarmentKind.ArroyoCameronMale => GarmentDirectory + "ArroyoCameronOutfit_Male.glb",
        NpcGarmentKind.ArroyoCameronFemaleTopPants => GarmentDirectory + "ArroyoCameronPantsTop_Female.glb",
        NpcGarmentKind.MonkRobe => GarmentDirectory + (isFemale ? "ArroyoRobe_Female.glb" : "ArroyoRobe_Male.glb"),
        NpcGarmentKind.StreetWarrior => GarmentDirectory + (isFemale ? "StreetWarrior_Female.glb" : "StreetWarrior_Male.glb"),
        _ => null
    };

    private static bool IsHairOrHeadwearMesh(string nodeName) =>
        nodeName.Contains("Hair", StringComparison.OrdinalIgnoreCase);

    private void EquipNpcGarment(ActorRig rig, NpcGarmentKind garment, bool isFemale)
    {
        if (garment == NpcGarmentKind.None || !IsInstanceValid(rig.Model)) return;
        string? garmentPath = NpcGarmentAssetPath(garment, isFemale);
        if (garmentPath == null) return;
        CachedGarmentPart[] parts = LoadGarmentParts(garmentPath);
        if (parts.Length == 0) return;

        Skeleton3D? skeleton = rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (skeleton == null) return;

        // Preserve the NPC's own skin tone when a garment supplies an untrimmed replacement body (full bare feet & wrists).
        Material? npcBodySkin = null;
        foreach (MeshInstance3D existing in skeleton.GetChildren().OfType<MeshInstance3D>())
        {
            string nm = existing.Name.ToString();
            if (nm.Contains("BaseMaleBody", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("BaseFemaleBody", StringComparison.OrdinalIgnoreCase))
            {
                npcBodySkin = existing.GetActiveMaterial(0);
                break;
            }
        }

        bool swapped = false;
        bool hasReplacementBody = false;
        int idx = 0;
        foreach (CachedGarmentPart part in parts)
        {
            bool isReplacementBody = part.SourceName.StartsWith("ReplacementBody", StringComparison.OrdinalIgnoreCase);
            var inst = new MeshInstance3D
            {
                Name = isReplacementBody ? $"DynamicNpcOutfit_Body_{idx++}" : $"DynamicNpcOutfit_{idx++}",
                Mesh = part.Mesh,
                Skin = part.NamedSkin,
                Transform = part.Transform,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On
            };
            for (int s = 0; s < part.SurfaceOverrides.Length; s++)
            {
                if (part.SurfaceOverrides[s] is { } ov)
                    inst.SetSurfaceOverrideMaterial(s, ov);
            }
            if (isReplacementBody)
            {
                hasReplacementBody = true;
                if (npcBodySkin != null)
                    inst.SetSurfaceOverrideMaterial(0, npcBodySkin);
            }
            skeleton.AddChild(inst);
            inst.Skeleton = new NodePath("..");
            swapped = true;
        }

        if (!swapped) return;

        bool hideBody = garment == NpcGarmentKind.MonkRobe || hasReplacementBody;
        bool hideHair = garment == NpcGarmentKind.MonkRobe;
        foreach (MeshInstance3D mesh in skeleton.GetChildren().OfType<MeshInstance3D>())
        {
            string nm = mesh.Name.ToString();
            if (nm.StartsWith("DynamicNpcOutfit", StringComparison.Ordinal)) continue;
            bool isOldTribal = nm.StartsWith("Arroyo", StringComparison.OrdinalIgnoreCase);
            bool isBody = nm.Contains("BaseMaleBody", StringComparison.OrdinalIgnoreCase)
                || nm.Contains("BaseFemaleBody", StringComparison.OrdinalIgnoreCase);
            if (isOldTribal || (hideBody && isBody) || (hideHair && IsHairOrHeadwearMesh(nm)))
                mesh.Visible = false;
        }
        rig.Model.SetMeta("npc_garment", garment.ToString());
    }

    private void ConfigureCreatureModel(PreviewObject obj, StaticBody3D body)
    {
        if (!ArchitectureActive || obj.Kind != PreviewKind.Critter
            || ResolveCritterActorModel(obj, out ArroyoNpcSpec? arroyoNpc, out NpcGarmentKind fallbackGarment, out bool fallbackFemale) is not { } spec
            || ActorScene(spec.Path) is not { } scene) return;
        // The body stands at the capsule's half height: the model's feet go on the floor, and the parent body stays unrotated.
        body.Rotation = Vector3.Zero;
        ActorRig rig = AttachActor(spec, scene, body, -body.Position.Y, CreatureYaw(FalloutGrid.Facing(obj.Source.Header.Rotation)));
        NpcGarmentKind desiredGarment = arroyoNpc?.Garment ?? fallbackGarment;
        bool isFemale = arroyoNpc?.IsFemale ?? fallbackFemale;
        if (desiredGarment != NpcGarmentKind.None)
            EquipNpcGarment(rig, desiredGarment, isFemale);
        if (arroyoNpc != null)
        {
            body.SetMeta("arroyo_npc_role", arroyoNpc.Role.ToString());
            body.SetMeta("arroyo_npc_name", arroyoNpc.DisplayName);
            if (arroyoNpc.CarriesSpear && rig.Spears != null && rig.Spears.TryGetValue("Spear_hand", out Node3D? handSpear) && IsInstanceValid(handSpear))
            {
                handSpear.Visible = true;
                rig.Spear = handSpear;
            }
        }
        _creatureModels[obj.Source.Key] = rig;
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
        float initialYaw = _travel != null ? CreatureYaw(FalloutGrid.Facing(_travel.Location.Rotation)) : 0f;
        _playerRig = AttachActor(PlayerModel, scene, _walkerNode, 0, initialYaw);
        // The original draws no marker under the player: capsule and ring both go.
        _walkerNode.GetChild<MeshInstance3D>(0).Visible = false;
        _walkerNode.GetChild<MeshInstance3D>(1).Visible = false;
        UpdatePlayerOutfit();
        UpdatePlayerSpear();
    }

    internal PlayerOutfitKind ResolvePlayerOutfitKind()
    {
        if (_playerOutfitOverride is { } forced) return forced;
        if (_campaign == null) return PlayerOutfitKind.Tribal;
        if (_campaign.WornArmor() is { } worn)
            return worn.Pid is 74 or 265 ? PlayerOutfitKind.StreetWarrior : PlayerOutfitKind.ArmoredVault13Suit;
        // Original Fallout 2: the Chosen One wears tribal garb through the Temple of Trials (maps 3 & 126), then
        // emerges from the cave into Arroyo Village (and the rest of the wasteland) dressed in the Vault 13 Jumpsuit.
        bool leftTemple = _campaign.CurrentMap is not (3 or 126)
            || _campaign.Areas.Any(a => a.Map.Prefix.Header.MapIndex is not (3 or 126));
        return leftTemple ? PlayerOutfitKind.Vault13Suit : PlayerOutfitKind.Tribal;
    }

    private static string? GarmentAssetPath(PlayerOutfitKind outfit, int gender) =>
        PlayerOutfitVisuals.GarmentAssetPath(outfit, gender);

    private PackedScene? LoadGarmentScene(string path)
    {
        if (_garmentScenes.TryGetValue(path, out PackedScene? cached)) return cached;
        PackedScene? loaded = LoadPackedSceneFast(path);
        GD.Print(loaded == null ? $"GARMENT_MODEL_UNAVAILABLE: {path}" : $"GARMENT_MODEL_READY: {path}");
        return _garmentScenes[path] = loaded;
    }

    private CachedGarmentPart[] LoadGarmentParts(string path)
    {
        if (_garmentParts.TryGetValue(path, out CachedGarmentPart[]? cached)) return cached;
        PackedScene? garmentScene = LoadGarmentScene(path);
        return _garmentParts[path] = PlayerOutfitVisuals.ExtractGarmentParts(garmentScene, skin => _resources.Own(skin));
    }

    private static bool IsReplaceableBodyOrTribalMesh(string nodeName) =>
        PlayerOutfitVisuals.IsReplaceableBodyOrTribalMesh(nodeName);

    private Skin? RebindSkinToSkeleton(Skin? srcSkin, Skeleton3D? srcSkeleton, Skeleton3D dstSkeleton)
    {
        if (srcSkin == null) return null;
        var rebound = _resources.Own(new Skin());
        int count = srcSkin.GetBindCount();
        for (int i = 0; i < count; i++)
        {
            string boneName = srcSkin.GetBindName(i);
            if (string.IsNullOrEmpty(boneName) && srcSkeleton != null)
            {
                int srcBone = srcSkin.GetBindBone(i);
                if (srcBone >= 0 && srcBone < srcSkeleton.GetBoneCount())
                    boneName = srcSkeleton.GetBoneName(srcBone);
            }
            if (!string.IsNullOrEmpty(boneName) && dstSkeleton.FindBone(boneName) >= 0)
                rebound.AddNamedBind(boneName, srcSkin.GetBindPose(i));
            else
                rebound.AddBind(Math.Clamp(srcSkin.GetBindBone(i), 0, Math.Max(0, dstSkeleton.GetBoneCount() - 1)), srcSkin.GetBindPose(i));
        }
        return rebound;
    }

    /// <summary>
    /// Modular runtime garment equip onto the player's shared 144-bone <see cref="Skeleton3D"/> across all 33 playable
    /// character models (Narg, Mingan, Chitsa and 30 presets), preserving head, hair, beard, hands, spear and animations,
    /// while keeping every open 3D UI portrait synchronized with the active outfit.
    /// </summary>
    internal void UpdatePlayerOutfit()
    {
        PlayerOutfitKind desired = ResolvePlayerOutfitKind();
        if (_playerRig != null && IsInstanceValid(_playerRig.Model))
        {
            Skeleton3D? skeleton = _playerRig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            if (skeleton != null)
            {
                int gender = CharacterAppearanceCatalog.For(_campaign?.Character).Gender;
                if (_playerRig.ActiveOutfit != desired || _playerRig.ActiveOutfitGender != gender)
                {
                    string? garmentPath = GarmentAssetPath(desired, gender);
                    CachedGarmentPart[] parts = garmentPath != null ? LoadGarmentParts(garmentPath) : Array.Empty<CachedGarmentPart>();
                    _playerRig.ActiveOutfit = PlayerOutfitVisuals.ApplyPartsToSkeleton(skeleton, desired, parts);
                    _playerRig.ActiveOutfitGender = gender;
                    _playerRig.Model.SetMeta("player_outfit", _playerRig.ActiveOutfit.ToString());
                }
            }
        }
        SyncOpenPortraitOutfits(desired);
    }

    private void SyncOpenPortraitOutfits(PlayerOutfitKind outfit)
    {
        if (_skillSheet != null && IsInstanceValid(_skillSheet)) _skillSheet.SetPlayerOutfit(outfit);
        if (_bag != null && IsInstanceValid(_bag)) _bag.SetPlayerOutfit(outfit);
        if (_loot != null && IsInstanceValid(_loot)) _loot.SetPlayerOutfit(outfit);
        if (_barterWindow != null && IsInstanceValid(_barterWindow)) _barterWindow.SetPlayerOutfit(outfit);
    }

    // The fall still to play for each brahmin just given a drink (the clips in order, the first one already started or not);
    // presentation only.
    private sealed class BrahminFall(IEnumerable<string> clips)
    {
        public Queue<string> Clips { get; } = new(clips);
        public bool Started { get; set; }
    }
    private readonly Dictionary<string, BrahminFall> _brahminFalls = new(StringComparer.Ordinal);

    private string? LyingBrahminKey(ActorRig rig) =>
        _campaign == null ? null : _creatureModels.FirstOrDefault(p => p.Value == rig) is { Key: { } key } && _campaign.BrahminLying(key) ? key : null;

    private void PoseLyingBrahmin(AnimationPlayer player, string key)
    {
        player.SpeedScale = 1f;
        if (_brahminFalls.TryGetValue(key, out BrahminFall? fall) && fall.Clips.Count > 0)
        {
            string clip = fall.Clips.Peek();
            if (!player.HasAnimation(clip)) { fall.Clips.Dequeue(); fall.Started = false; return; }
            if (!fall.Started) { player.Play(clip, .15); fall.Started = true; return; }
            if (player.IsPlaying() && player.CurrentAnimation.ToString() == clip) return;
            fall.Clips.Dequeue(); fall.Started = false;
            if (fall.Clips.Count > 0) { player.Play(fall.Clips.Peek(), .15); fall.Started = true; }
            return;
        }
        _brahminFalls.Remove(key);
        PlayClip(player, new[] { "LayIdle" }, .2);
    }

    private static void PlayClip(AnimationPlayer player, IEnumerable<string> clips, double blend = .2)
    {
        string? clip = clips.FirstOrDefault(c => player.HasAnimation(c));
        if (clip != null && (player.CurrentAnimation != clip || !player.IsPlaying())) player.Play(clip, blend);
    }

    private ActorRig? RigOf(Node3D node) => node == _walkerNode ? _playerRig : _creatureModels.Values.FirstOrDefault(r => r.Node == node);
    private Hand EffectivePlayerHand => _combat?.Combatants.FirstOrDefault(c => c.IsPlayer) is { } fighter
        ? (fighter.RightHandActive ? Hand.Right : Hand.Left)
        : (_campaign?.ActiveHand ?? Hand.Left);
    private CombatWeapon? EffectivePlayerWeapon => _combat?.Combatants.FirstOrDefault(c => c.IsPlayer)?.Weapon ?? _campaign?.PlayerWeapon();
    private bool PlayerArmed => EffectivePlayerWeapon?.Pid == SpearPid;
    // The spear in the game's left-hand slot is held in the model's left hand (the "_L" clips, mirrored).
    private bool SpearInLeftHand => EffectivePlayerHand == Hand.Left;
    private bool PlayerInCombatStance => InCombat || _manualTargetMode || _posingActors;

    // Spear clips for the hand that wields it: "<clip>_L" first for the left hand, the authored one as fallback.
    private static IEnumerable<string> Handed(IEnumerable<string> clips, bool left) =>
        left ? clips.SelectMany(c => c.Contains("Spear") ? new[] { c + "_L", c } : new[] { c }) : clips;

    // A clip that runs to its end before the actor walks or idles again: strikes, reactions and drawing/holstering the spear.
    private static bool OneShot(ActorRig rig, string clip) =>
        rig.Spec.Attacks.Contains(clip) || clip.StartsWith("Attack_", StringComparison.Ordinal)
        || clip.StartsWith("Equip_Spear", StringComparison.Ordinal) || clip.StartsWith("Unequip_Spear", StringComparison.Ordinal)
        || clip.StartsWith(CoverFirearmShootClip, StringComparison.Ordinal) || IsPistolShotClip(clip) || IsPistolActionClip(clip)
        || clip is "KnockedDown" or "GetUp"
        || clip.StartsWith("Hit_", StringComparison.Ordinal)
        || clip.StartsWith("Block_", StringComparison.Ordinal)
        || clip.StartsWith("Dodge_", StringComparison.Ordinal)
        || clip is "Hit_React" or "HitReact" or "Hit_Reaction" or "Block" or "Parry" or "Hit_Block" or "Dodge" or "Evade";

    private CombatantState? CombatantForRig(ActorRig rig)
    {
        if (_combat == null) return null;
        return rig == _playerRig
            ? _combat.Combatants.FirstOrDefault(c => c.IsPlayer)
            : _combat.Combatants.FirstOrDefault(c => !c.IsPlayer && _bodies.GetValueOrDefault(c.Id) == rig.Node);
    }

    private CombatWeapon? WeaponForRig(ActorRig rig)
    {
        if (rig == _playerRig) return _combat?.Combatants.FirstOrDefault(c => c.IsPlayer)?.Weapon ?? _combatWeapon;
        return _combat?.Combatants.FirstOrDefault(c => !c.IsPlayer && _bodies.GetValueOrDefault(c.Id) == rig.Node)?.Weapon;
    }

    private bool RigParticipatingInCombat(ActorRig rig)
    {
        if (rig == _playerRig) return PlayerInCombatStance;
        if (_combat == null || _combat.Turn.Over) return false;
        CombatantState? self = CombatantForRig(rig);
        return self != null && (self.ParticipatingInCombat || _combat.Turn.ActiveId == self.Id);
    }

    private CoverKind ActiveCombatCoverKind(ActorRig rig)
    {
        if (_combat is not { CoverEnabled: true } || _combat.Turn.Over) return CoverKind.None;
        CombatantState? self = rig == _playerRig
            ? _combat.Combatants.FirstOrDefault(c => c.IsPlayer && c.Alive)
            : _combat.Combatants.FirstOrDefault(c => !c.IsPlayer && c.Alive && _bodies.GetValueOrDefault(c.Id) == rig.Node);
        if (self == null || (!self.ParticipatingInCombat && _combat.Turn.ActiveId != self.Id)) return CoverKind.None;
        CombatantState? threat = _combat.Combatants
            .Where(o => o.ParticipatingInCombat && o.Team != self.Team)
            .OrderBy(o => FalloutGrid.Distance(o.Hex, self.Hex))
            .FirstOrDefault();
        return threat == null ? CoverKind.None : _combat.EvaluateCoverBetween(threat.Hex, self.Hex, self.Elevation).Kind;
    }

    // <model>.clips.json, written next to the model by export_game_glb.py: {"events": {clip: {AttachHand: s, ...}}}.
    private Dictionary<string, Dictionary<string, float>> ClipEvents(string modelPath)
    {
        if (!_clipEventsCache.TryGetValue(modelPath, out Dictionary<string, Dictionary<string, float>>? cached))
        {
            cached = new Dictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
            string path = modelPath[..^Path.GetExtension(modelPath).Length] + ".clips.json";
            if (Godot.FileAccess.FileExists(path))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString(path));
                if (doc.RootElement.TryGetProperty("events", out var all))
                {
                    foreach (var clip in all.EnumerateObject())
                        cached[clip.Name] = clip.Value.EnumerateObject().ToDictionary(e => e.Name, e => (float)e.Value.GetDouble(), StringComparer.Ordinal);
                }
            }
            _clipEventsCache[modelPath] = cached;
        }
        var copy = new Dictionary<string, Dictionary<string, float>>(cached.Count, StringComparer.Ordinal);
        foreach (var (clipName, evMap) in cached)
            copy[clipName] = new Dictionary<string, float>(evMap, StringComparer.Ordinal);
        return copy;
    }

    public enum DeathPresentationKind { Normal, HeavyOrCritical, RangedOrExplosion, Poison, Trap }

    private (string? Clip, double DurationSeconds, double HitFrameSeconds) PrepareAttackAnimation(Node3D node,
        bool preferHeavy = false, bool preferKick = false, bool burst = false)
    {
        if (RigOf(node) is not { Player: { } player } rig || !IsInstanceValid(player)) return (null, 0, 0);
        if (PickAttackClip(rig, preferHeavy, preferKick, burst) is not { } clip) return (null, 0, 0);
        double speed = EffectiveAnimationSpeed;
        double rawDuration = player.GetAnimation(clip).Length;
        double rawHit = rig.Events.GetValueOrDefault(clip.EndsWith("_L", StringComparison.Ordinal) && IsPistolShotClip(clip) ? clip[..^2] : clip)
            is { } clipEvents && clipEvents.TryGetValue("HitFrame", out float hf) && hf > 0
            ? hf
            : (clip.Contains("Spear", StringComparison.Ordinal) ? 0.30
                : clip.Contains("Kick", StringComparison.Ordinal) ? 0.42
                : clip.Contains("Unarmed", StringComparison.Ordinal) ? 0.50
                : Math.Min(0.40, rawDuration * 0.38));
        double duration = rawDuration / speed;
        return (clip, duration, Math.Clamp(rawHit / speed, 0.05, Math.Max(0.05, duration)));
    }

    private static bool IsAttackAnimation(ActorRig rig, string clip) =>
        clip.Length > 0 && (rig.Spec.Attacks.Contains(clip)
            || (rig.Spec.SpearAttacks != null && (rig.Spec.SpearAttacks.Contains(clip)
                || (clip.EndsWith("_L", StringComparison.Ordinal) && rig.Spec.SpearAttacks.Contains(clip[..^2]))))
            || clip.StartsWith("Attack_", StringComparison.Ordinal)
            || clip.StartsWith(CoverFirearmShootClip, StringComparison.Ordinal)
            || IsPistolShotClip(clip));

    private static void ResetCombatAimAndLunge(ActorRig? rig)
    {
        if (rig == null) return;
        rig.AttackTargetId = null;
        rig.EngagedAimYaw = null;
        rig.AttackLungeDistance = 0f;
        rig.AttackLungeElapsed = 0f;
        rig.AttackLungeHitTime = 0f;
        rig.AttackLungeTotalTime = 0f;
        rig.HoverPitch = 0f;
    }

    private float? CombatHoverAimYaw(ActorRig rig)
    {
        if (rig != _playerRig || _combat == null || !_combatHoverKey.StartsWith("attack:", StringComparison.Ordinal))
            return null;
        CombatantState? target = _combat.Combatants.FirstOrDefault(c =>
            c.Alive && _combatHoverKey.StartsWith($"attack:{c.Id}:", StringComparison.Ordinal));
        if (target == null || CombatNode(target) is not { } targetNode || !IsInstanceValid(targetNode))
            return null;
        Vector3 offset = targetNode.GlobalPosition - rig.Node.GlobalPosition;
        return new Vector2(offset.X, offset.Z).LengthSquared() > 0.0025f
            ? CreatureYaw(new GroundPoint(offset.X, offset.Z))
            : null;
    }

    private void StartMeleeAttackLunge(Node3D node, string targetId, CombatWeapon weapon, double hitFrameSeconds, double durationSeconds)
    {
        if (RigOf(node) is not { } rig || !IsInstanceValid(rig.Model) || rig.Spec == SporePlantModel) return;
        if (weapon.AttackType is not (WeaponAttackType.Unarmed or WeaponAttackType.Melee) || weapon.Throws) return;
        Node3D? target = targetId == "player" ? _walkerNode : _bodies.GetValueOrDefault(targetId);
        if (target == null || !IsInstanceValid(target)) return;
        Vector3 toward = target.GlobalPosition - node.GlobalPosition;
        toward.Y = 0f;
        float dist = toward.Length();
        if (dist < 0.15f) return;

        // Visual-only melee close-in lunge compensating for root-motion-stripped FO4 clips so punches, kicks, spears,
        // and Mr. Handy's sawblade/pincer physically bridge the 1-hex (or 2-hex spear) gap without overlapping bodies.
        float desiredLunge;
        if (IsHoverRobotRig(rig))
            desiredLunge = Mathf.Clamp(dist - 0.78f, 0f, 0.22f);
        else if (Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale))
            desiredLunge = weapon.AttackType == WeaponAttackType.Unarmed
                ? Mathf.Clamp(dist - 0.80f, 0f, 0.20f)
                : (dist > 1.35f ? Mathf.Clamp(dist - 0.78f, 0f, 0.44f) : Mathf.Clamp(dist - 0.82f, 0f, 0.18f));
        else
            desiredLunge = Mathf.Clamp(dist - 0.76f, 0f, 0.22f);

        if (desiredLunge < 0.02f) return;
        rig.AttackLungeDir = toward / dist;
        rig.AttackLungeDistance = desiredLunge;
        rig.AttackLungeElapsed = 0f;
        rig.AttackLungeHitTime = MathF.Max(0.08f, (float)hitFrameSeconds);
        rig.AttackLungeTotalTime = MathF.Max(rig.AttackLungeHitTime + 0.18f, (float)durationSeconds);
    }

    private static float EvaluateMeleeLungeFactor(ActorRig rig)
    {
        if (rig.AttackLungeDistance <= 1e-4f || rig.AttackLungeTotalTime <= 1e-4f) return 0f;
        float t = rig.AttackLungeElapsed;
        float hit = rig.AttackLungeHitTime;
        float holdEnd = MathF.Min(rig.AttackLungeTotalTime, hit + 0.11f);
        if (t <= 0f || t >= rig.AttackLungeTotalTime) return 0f;
        if (t < hit)
        {
            float u = Mathf.Clamp(t / MathF.Max(hit, 0.01f), 0f, 1f);
            return MathF.Sin(u * MathF.PI * 0.5f);
        }
        if (t <= holdEnd) return 1f;
        float back = Mathf.Clamp((t - holdEnd) / MathF.Max(rig.AttackLungeTotalTime - holdEnd, 0.05f), 0f, 1f);
        return 0.5f * (1f + MathF.Cos(back * MathF.PI));
    }

    private void PlayPreparedAttackAnimation(Node3D node, string targetId, string clip)
    {
        if (RigOf(node) is not { Player: { } player } rig || !IsInstanceValid(player) || !player.HasAnimation(clip)) return;
        if (rig == _playerRig && PlayerArmed && rig.Swap is { Draw: true })
        {
            rig.Swap = null;
            UpdatePlayerSpear();
        }
        if (IsPistolShotClip(clip) && PistolHand(rig) is { } pistolHand)
            ShowPistolInHand(rig, pistolHand);
        Node3D? target = targetId == "player" ? _walkerNode : _bodies.GetValueOrDefault(targetId);
        if (target != null && IsInstanceValid(target))
        {
            Vector3 toward = target.GlobalPosition - node.GlobalPosition;
            if (new Vector2(toward.X, toward.Z).Length() > .05f)
            {
                float aimYaw = CreatureYaw(new GroundPoint(toward.X, toward.Z));
                rig.AttackTargetId = targetId;
                rig.Yaw = aimYaw;
                rig.BaseYaw = aimYaw;
                if (rig == _playerRig) rig.EngagedAimYaw = aimYaw;
                rig.Model.Rotation = new Vector3(rig.ReactionTilt.X + rig.HoverPitch, rig.BaseYaw + rig.ReactionTilt.Y, rig.ReactionTilt.Z);
            }
        }
        player.SpeedScale = (float)EffectiveAnimationSpeed;
        if (player.CurrentAnimation == clip) player.Stop();
        // Finish entering the shotgun's recoil pose before its release marker.
        double blend = rig.Pistol?.Profile.BreakAction == true && IsPistolShotClip(clip) ? .035 : .08;
        player.Play(clip, blend);
        if (clip.StartsWith(CoverFirearmShootClip, StringComparison.Ordinal) && ActiveCombatCoverKind(rig) != CoverKind.None && target != null && IsInstanceValid(target))
        {
            Vector3 forward = target.GlobalPosition - node.GlobalPosition;
            forward.Y = 0;
            if (forward.LengthSquared() > 1e-4f)
            {
                Vector3 right = new(-forward.Z, 0f, forward.X);
                Vector3 localLean = rig.Model.GlobalTransform.Basis.Inverse() * right.Normalized() * 0.16f;
                localLean.Y = 0;
                rig.ReactionVelocity += localLean * 4.5f;
            }
        }
    }

    private (string? Clip, double DurationSeconds, double HitFrameSeconds) StartAttackAnimation(Node3D node, string targetId, bool preferHeavy = false)
    {
        var prepared = PrepareAttackAnimation(node, preferHeavy);
        if (prepared.Clip != null) PlayPreparedAttackAnimation(node, targetId, prepared.Clip);
        return prepared;
    }

    // A strike: the attacker turns to its target and plays one of its attack clips, chosen without immediate repetition.
    // Returns the clip's length, or 0 when the actor has no attack clip (the provisional lunge is used instead).
    private float CreatureAttack(Node3D node, string targetId) =>
        (float)StartAttackAnimation(node, targetId).DurationSeconds;

    private bool HasAttackClips(Node3D node) => RigOf(node) is { Player: { } player } rig && IsInstanceValid(player)
        && rig.Spec.Attacks.Concat(rig.Spec.SpearAttacks ?? Array.Empty<string>()).Any(c => player.HasAnimation(c));

    // Each frame: catch up jumps at walking pace, turn toward the way the model goes and pick its clip.
    private void UpdateCreatureFacing(double delta)
    {
        if (_posingActors) return;
        float dt = (float)delta;
        List<string>? invalidKeys = null;
        foreach (var (key, rig) in _creatureModels)
        {
            if (!IsInstanceValid(rig.Model) || !_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body))
            {
                (invalidKeys ??= new List<string>()).Add(key);
                continue;
            }
            CombatantState? fighter = _combat?.Combatants.FirstOrDefault(c => !c.IsPlayer && c.Id == key);
            if (fighter is { Alive: false } && !_pendingCorpseDeaths.Contains(key) && !body.HasMeta("defeated"))
                ApplyCorpseOrFallback(body, instant: !AnimateCombat, DeathPresentationKind.Normal, null);
            bool defeated = body.HasMeta("defeated") || rig.CorpseApplied;
            if (!defeated && _pendingCorpseDeaths.Contains(key))
            {
                rig.Moving = 0;
                rig.Yaw = rig.BaseYaw;
            }
            UpdateRig(rig, dt, defeated);
            if (defeated && (!rig.CorpseColliderFitted || rig.CorpseColliderFitCountdown > 0))
            {
                bool clipDone = rig.Player == null || !IsInstanceValid(rig.Player) || !rig.Player.IsPlaying();
                if (clipDone)
                {
                    if (rig.CorpseColliderFitCountdown > 0) rig.CorpseColliderFitCountdown--;
                    FitCorpseCollisionToModel(body, rig.Model, rig);
                }
            }
        }
        if (invalidKeys != null)
        {
            foreach (string key in invalidKeys) _creatureModels.Remove(key);
        }
        if (_playerRig != null)
        {
            if (!IsInstanceValid(_playerRig.Model)) _playerRig = null;
            else { UpdateRig(_playerRig, dt, false); UpdatePlayerSpear(); }
        }
    }

    private void UpdateRig(ActorRig rig, float dt, bool defeated)
    {
        bool immobileRig = rig.Spec == SporePlantModel;
        bool cameronDeparting = IsTempleDepartureActor(rig.Node);
        Vector3 targetPos = TryGetTempleDepartureVisualTarget(rig.Node, out Vector3 departureTarget)
            ? departureTarget
            : rig.Node.Position;
        Vector3 jump = targetPos - rig.Last; jump.Y = 0;
        rig.Last = targetPos;
        bool actorRunning = (rig == _playerRig && PlayerRunning) || cameronDeparting || CritterRunning(rig.Node);
        float basePace = WalkPace * (actorRunning ? RunSpeedMultiplier : 1f);
        float smoothLimit = Mathf.Max(.3f, basePace * Mathf.Max(dt, 0f) * 1.8f);
        // A hex or two at once is walked from where the model stood; a longer jump is a relocation.
        // Rooted critters (Spore Plants) never glide or accumulate walk lag; they stay fixed on their soil hex.
        if (immobileRig) rig.Lag = Vector3.Zero;
        else if (jump.Length() > smoothLimit) rig.Lag = jump.Length() <= CatchUpLimit && !defeated ? rig.Lag + jump : Vector3.Zero;
        Vector3 travel = immobileRig ? Vector3.Zero : (jump.Length() <= smoothLimit ? jump : Vector3.Zero);
        rig.Settled = true;
        if (!immobileRig && rig.Lag.LengthSquared() > 1e-6f)
        {
            float pace = cameronDeparting
                ? Mathf.Max(5.0f, rig.Lag.Length() / .25f)
                : Mathf.Max(basePace, rig.Lag.Length() / CatchUpSeconds);
            float step = Mathf.Min(rig.Lag.Length(), pace * dt);
            Vector3 move = rig.Lag.Normalized() * step;
            rig.Lag -= move; travel += move;
        }
        AdvancePhysicalReaction(rig, dt);
        bool isHoverRobot = IsHoverRobotRig(rig);
        if (defeated)
        {
            rig.AttackTargetId = null;
            rig.AttackLungeDistance = 0f;
            rig.HoverPitch = 0f;
        }
        else if (rig.AttackLungeDistance > 1e-4f)
        {
            rig.AttackLungeElapsed += dt;
            if (rig.AttackLungeElapsed >= rig.AttackLungeTotalTime)
                rig.AttackLungeDistance = 0f;
        }
        float lungeFactor = defeated ? 0f : EvaluateMeleeLungeFactor(rig);
        Vector3 lungeLocal = Vector3.Zero;
        if (lungeFactor > 1e-4f && rig.AttackLungeDir.LengthSquared() > 1e-4f)
        {
            lungeLocal = rig.Node.GlobalTransform.Basis.Inverse() * (rig.AttackLungeDir * (rig.AttackLungeDistance * lungeFactor));
            lungeLocal.Y = 0f;
        }
        float hoverBobY = 0f;
        if (isHoverRobot)
        {
            if (defeated)
            {
                if (rig.ThrusterFlame != null && IsInstanceValid(rig.ThrusterFlame))
                    rig.ThrusterFlame.Visible = false;
            }
            else
            {
                rig.HoverTime += dt;
                hoverBobY = MathF.Sin(rig.HoverTime * 3.2f) * 0.032f;
                float targetPitch = (rig.Moving > 0f || lungeFactor > 0.15f) ? -0.18f : 0f;
                rig.HoverPitch = Mathf.Lerp(rig.HoverPitch, targetPitch, Mathf.Clamp(dt * 9f, 0f, 1f));
                if (rig.ThrusterFlame != null && IsInstanceValid(rig.ThrusterFlame))
                {
                    rig.ThrusterFlame.Visible = true;
                    float thrust = (rig.Moving > 0f || lungeFactor > 0.15f) ? 1.28f : 0.92f;
                    float flicker = 0.90f + 0.14f * MathF.Sin(rig.HoverTime * 37f) + 0.08f * MathF.Cos(rig.HoverTime * 61f);
                    rig.ThrusterFlame.Scale = new Vector3(0.95f + 0.08f * flicker, thrust * flicker, 0.95f + 0.08f * flicker);
                }
            }
        }
        Vector3 lead = targetPos - rig.Node.Position;
        rig.Model.Position = new Vector3(
            lead.X - rig.Lag.X + rig.ReactionOffset.X + lungeLocal.X,
            rig.Floor + rig.ReactionOffset.Y + hoverBobY,
            lead.Z - rig.Lag.Z + rig.ReactionOffset.Z + lungeLocal.Z);
        // Moving: when the player's HexWalker actually stops with no catch-up lag left, drop cleanly to Idle immediately
        // instead of holding walk frames in place for 0.15s (eliminates stop-sliding).
        bool movingThisFrame = !immobileRig && travel.Length() > 1e-4f && !defeated;
        bool playerStopped = rig == _playerRig && _walker?.Moving != true && rig.Lag.LengthSquared() <= 1e-6f;
        rig.Moving = movingThisFrame ? .12f : (playerStopped ? 0f : Mathf.Max(0, rig.Moving - dt));
        if (rig.Moving > 0f) rig.EngagedAimYaw = null;
        float instSpeed = movingThisFrame ? travel.Length() / Mathf.Max(dt, 1e-3f) : 0f;
        rig.SmoothedSpeed = movingThisFrame
            ? (rig.SmoothedSpeed > 0.05f ? Mathf.Lerp(rig.SmoothedSpeed, instSpeed, Mathf.Clamp(dt * 14f, 0.15f, 1f)) : instSpeed)
            : 0f;
        string activeAnimName = rig.Player != null && IsInstanceValid(rig.Player) && rig.Player.IsPlaying()
            ? rig.Player.CurrentAnimation.ToString()
            : "";
        bool playingAttack = !defeated && IsAttackAnimation(rig, activeAnimName);
        if (!playingAttack) rig.AttackTargetId = null;

        float activeTurnRate = playingAttack ? 36f : TurnRate;
        if (travel.Length() > 1e-4f && !defeated) rig.Yaw = CreatureYaw(new GroundPoint(travel.X, travel.Z));
        // Actively striking: stay dead-locked onto the exact 3D target vector (never overwritten by coarse hex facing!).
        else if (playingAttack && rig.AttackTargetId != null)
        {
            Node3D? atkTarget = rig.AttackTargetId == "player" ? _walkerNode : _bodies.GetValueOrDefault(rig.AttackTargetId);
            if (atkTarget != null && IsInstanceValid(atkTarget))
            {
                Vector3 toward = atkTarget.GlobalPosition - rig.Node.GlobalPosition;
                if (new Vector2(toward.X, toward.Z).Length() > .05f)
                    rig.Yaw = CreatureYaw(new GroundPoint(toward.X, toward.Z));
            }
        }
        // Keep the player's logical heading at rest, turning smoothly toward hovered/engaged combat targets (and restoring exact facing after undo).
        else if (!defeated && rig.Moving <= 0 && rig == _playerRig && _combat is { } fight)
            rig.Yaw = CombatHoverAimYaw(rig) ?? PistolAimYaw(rig) ?? rig.EngagedAimYaw ?? CreatureYaw(FalloutGrid.Facing(fight.Get("player").Rotation));
        // Other standing combatants face their nearest live opponent.
        else if (!defeated && rig.Moving <= 0 && CombatFoe(rig.Node) is { } foe && new Vector2(foe.X, foe.Z).Length() > .05f)
            rig.Yaw = CreatureYaw(new GroundPoint(foe.X, foe.Z));
        if (!defeated)
        {
            float turn = Mathf.Wrap(rig.Yaw - rig.BaseYaw, -Mathf.Pi, Mathf.Pi);
            rig.BaseYaw = Mathf.Wrap(rig.BaseYaw + Mathf.Clamp(turn, -activeTurnRate * dt, activeTurnRate * dt), -Mathf.Pi, Mathf.Pi);
        }
        if (!defeated || (rig.Player != null && IsInstanceValid(rig.Player)))
            rig.Model.Rotation = new Vector3(rig.ReactionTilt.X + (defeated ? 0f : rig.HoverPitch), rig.BaseYaw + rig.ReactionTilt.Y, rig.ReactionTilt.Z);
        UpdatePistol(rig, defeated);
        if (defeated || rig.Player is not { } player || !IsInstanceValid(player)) return;
        // While a combatant is Prone (KnockedDown / KnockedOut), hold them on the ground at the end of KnockedDown until StoodUp plays GetUp.
        if (InCombat && CombatantForRig(rig) is { Alive: true, Prone: true } && player.HasAnimation("KnockedDown"))
        {
            string cur = player.CurrentAnimation.ToString();
            string assigned = player.AssignedAnimation.ToString();
            if (cur != "KnockedDown" && assigned != "KnockedDown")
            {
                player.SpeedScale = (float)EffectiveAnimationSpeed;
                player.Play("KnockedDown", 0.08);
            }
            return;
        }
        // acbrahmn: a village brahmin lying after a drink plays its fall, then stays down (LayIdle) until it stands up.
        // By the model file: Klamath's Weak Brahmin share the Brahmin's rig at another scale (a `with` copy of the spec).
        if (!InCombat && rig.Spec.Path == BrahminModel.Path && LyingBrahminKey(rig) is { } lying) { PoseLyingBrahmin(player, lying); return; }
        string currentClip = player.CurrentAnimation.ToString();
        bool movingOutOfStow = rig.Moving > 0 && IsPistolStow(currentClip);
        bool attacking = player.IsPlaying() && OneShot(rig, currentClip) && !movingOutOfStow;
        bool combatStance = PlayerInCombatStance;
        bool armed = rig == _playerRig && PlayerArmed && combatStance, left = armed && SpearInLeftHand;
        bool sneaking = rig == _playerRig && _campaign?.Sneaking == true && !InCombat && !combatStance;
        // Locomotion can replace a firearm stow as soon as movement begins.
        if (rig.Moving > 0 && !attacking)
        {
            bool running = actorRunning && player.HasAnimation("RunForward");
            double blend = movingOutOfStow ? .08 : .2;
            if (running) PlayClip(player, new[] { "RunForward" }, blend);
            else if (sneaking && player.HasAnimation(SneakWalkClip)) PlayClip(player, new[] { SneakWalkClip }, blend);
            else if (PistolStanceClip(rig, PistolWalk) is { } pistolWalk) PlayClip(player, new[] { pistolWalk });
            else PlayClip(player, Handed((armed ? rig.Spec.SpearWalk : null) ?? rig.Spec.Walk, left), blend);
            // Lock animation playback rate directly to the playing clip's physical foot-stance speed so feet never slide.
            string activeClip = player.CurrentAnimation.ToString();
            float naturalSpeed = Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale)
                ? (activeClip is "RunForward" or "Unarmed_Run" ? HumanRunNaturalSpeed
                    : activeClip == SneakWalkClip ? HumanSneakNaturalSpeed
                    : PistolClipBase(activeClip) is PistolWalk or "LongGun_Walk" ? PistolWalkNaturalSpeed
                    : HumanWalkNaturalSpeed)
                : WalkPace * (running ? RunSpeedMultiplier : 1f);
            float groundSpeed = rig.SmoothedSpeed > 0.05f
                ? rig.SmoothedSpeed
                : basePace;
            player.SpeedScale = isHoverRobot
                ? Mathf.Clamp(groundSpeed / Mathf.Max(naturalSpeed, 0.1f), 0.85f, 1.35f)
                : Mathf.Clamp(groundSpeed / Mathf.Max(naturalSpeed, 0.1f), 0.55f, 2.35f);
        }
        else if (!attacking)
        {
            bool actorInCombat = RigParticipatingInCombat(rig);
            player.SpeedScale = actorInCombat ? (float)EffectiveAnimationSpeed : 1f;
            // In combat (or pose preview) with spear wielded, keep combat spear idle; in exploration keep relaxed idle with spear on back.
            // Peaceful bystanders outside the active combat never assume combat stance.
            bool spearStance = armed && (combatStance || rig.Spears != null);
            CoverKind coverKind = actorInCombat && Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale) && !armed ? ActiveCombatCoverKind(rig) : CoverKind.None;
            if (coverKind == CoverKind.Half && player.HasAnimation(CoverHalfIdleClip)) PlayClip(player, new[] { CoverHalfIdleClip });
            else if (coverKind is CoverKind.Full or CoverKind.Corner && player.HasAnimation(CoverTallIdleClip)) PlayClip(player, new[] { CoverTallIdleClip });
            else if (PistolStanceClip(rig, rig == _playerRig && (_combatHoverKey.StartsWith("attack:", StringComparison.Ordinal) || _calledShot != null)
                ? PistolAim : PistolReady) is { } pistolIdle) PlayClip(player, new[] { pistolIdle });
            else if (sneaking && player.HasAnimation(SneakIdleClip)) PlayClip(player, new[] { SneakIdleClip });
            else PlayClip(player, Handed(spearStance ? rig.Spec.SpearIdle! : !actorInCombat ? rig.Spec.Idle : rig.Spec.CombatIdle, left));
        }
        else player.SpeedScale = InCombat ? (float)EffectiveAnimationSpeed : 1f;
    }

    // Ground offset from a combatant's node to its nearest live participating opponent (another team), or null outside a fight.
    private Vector3? CombatFoe(Node3D node)
    {
        if (_combat == null) return null;
        Node3D? Host(CombatantState c) => c.IsPlayer ? _walkerNode : _bodies.GetValueOrDefault(c.Id);
        if (_combat.Combatants.FirstOrDefault(c => Host(c) == node) is not { } self || !self.Alive
            || (!self.ParticipatingInCombat && _combat.Turn.ActiveId != self.Id)) return null;
        return _combat.Combatants.Where(c => c.ParticipatingInCombat && c.Team != self.Team && Host(c) is { } h && IsInstanceValid(h))
            .Select(c => (Vector3?)(Host(c)!.GlobalPosition - node.GlobalPosition)).OrderBy(d => d!.Value.LengthSquared()).FirstOrDefault();
    }

    // The spear (PID 7) in the player model's hand during combat, or strapped on the back during peaceful exploration.
    private void UpdatePlayerSpear()
    {
        if (_playerRig == null) return;
        bool armed = PlayerArmed;
        bool holdForFinalStrike = armed && PlayerAttackAnimating && _playerRig.Wielded != null;
        if (_playerRig.Spears != null)
        {
            Hand? want = armed && PlayerInCombatStance ? EffectivePlayerHand
                : (holdForFinalStrike ? _playerRig.Wielded : null);
            UpdateHandedSpear(_playerRig, want);
            return;
        }
        if (_playerRig.Spear != null && IsInstanceValid(_playerRig.Spear)) { _playerRig.Spear.Visible = armed && (PlayerInCombatStance || holdForFinalStrike); return; }
        if (armed) AttachSpear();
    }

    // Drawing (Equip_Spear) and holstering (Unequip_Spear) when combat stance or the wielded hand changes:
    // the spear moves between back and hand at AttachHand / AttachBack. In peaceful exploration while equipped,
    // the spear remains visibly carried on the back (Spear_back / Spear_back_L).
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
                player.SpeedScale = InCombat || _manualTargetMode ? (float)EffectiveAnimationSpeed : 1f;
                player.Play(clip, .1);
                char code = EffectivePlayerWeapon?.SoundCode ?? ' ';
                if (drawing && !_posingActors && AnimateCombat)
                    PlaySfx(CombatSound(CombatSfxResolver.WeaponReady(code, SfxExists), CombatSoundCue.WeaponReady, code));
                else if (!drawing && !_posingActors && AnimateCombat)
                    PlaySfx(CombatSound(null, CombatSoundCue.WeaponHolster, code));
            }
        }
        string? show = rig.Wielded is { } w
            ? "Spear_hand" + Sfx(w)
            : (rig == _playerRig && PlayerArmed && !PlayerInCombatStance ? "Spear_back" + Sfx(EffectivePlayerHand) : null);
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
    private bool ApplyCreatureCorpse(StaticBody3D body, bool instant = false, DeathPresentationKind kind = DeathPresentationKind.Normal, Vector3? hitFrom = null)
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
            rig.Moving = 0;
            rig.Yaw = rig.BaseYaw;
            string current = player.CurrentAnimation.ToString();
            string assigned = player.AssignedAnimation.ToString();
            bool alreadyDying = rig.CorpseApplied || deaths.Contains(current) || current == AntNaturalCollapse || current == AntNaturalCollapse3
                || deaths.Contains(assigned) || assigned == AntNaturalCollapse || assigned == AntNaturalCollapse3;
            if (!alreadyDying)
            {
                rig.CorpseApplied = true;
                if (instant || !rig.Settled || !AnimateCombat)
                {
                    rig.ReactionOffset = Vector3.Zero;
                    rig.ReactionVelocity = Vector3.Zero;
                    rig.ReactionTilt = Vector3.Zero;
                    rig.ReactionTiltVelocity = Vector3.Zero;
                    int hash = Math.Abs(body.Name.ToString().GetHashCode());
                    string restClip;
                    if (rig.Spec == AntModel)
                    {
                        string[] antPool = AntCollapsePool(player, deaths);
                        restClip = antPool[hash % antPool.Length];
                    }
                    else if ((instant || !rig.Settled) && MathF.Abs(rig.Spec.Scale - HumanScale) < 0.001f && Array.IndexOf(deaths, "Death1") >= 0)
                    {
                        // Pre-placed human corpses (e.g., Mall NW dead peasant) use flat Death1 and re-center
                        // horizontally onto their authored hex once the posed skeleton evaluates so root motion never slides them through walls.
                        restClip = "Death1";
                        rig.CorpseNeedsCentering = true;
                        rig.CorpseCentered = false;
                    }
                    else
                    {
                        restClip = deaths[hash % deaths.Length];
                    }
                    player.SpeedScale = 1; player.ClearQueue(); player.Play(restClip, 0);
                    player.Seek(player.GetAnimation(restClip).Length, true); player.Advance(0); player.Pause();
                    rig.CorpseColliderFitted = false;
                    rig.CorpseColliderFitCountdown = 2;
                    FitCorpseCollisionToModel(body, model, rig);
                }
                else
                {
                    rig.CorpseColliderFitted = false;
                    rig.CorpseColliderFitCountdown = 2;
                    PlayLiveDeathClip(rig, body, player, deaths, kind, hitFrom);
                }
            }
            else if (!rig.CorpseColliderFitted && !player.IsPlaying())
            {
                FitCorpseCollisionToModel(body, model, rig);
            }
            return true;
        }
        if (rig != null)
        {
            rig.Lag = Vector3.Zero;
            rig.Moving = 0;
            rig.Yaw = rig.BaseYaw;
            rig.CorpseApplied = true;
            rig.CorpseColliderFitted = false;
            rig.CorpseColliderFitCountdown = 1;
        }
        float height = model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.Visible)
            .Select(m => m.GetAabb().End.Y).DefaultIfEmpty(0).Max() * (rig?.Spec.Scale ?? CreatureScale);
        model.Rotation = new Vector3(0, model.Rotation.Y, Mathf.Pi);
        model.Position = new Vector3(0, height - body.Position.Y, 0);
        _fallenOverlay ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color(.05f, .02f, .02f, .55f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded });
        foreach (MeshInstance3D part in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()) part.MaterialOverlay = _fallenOverlay;
        FitCorpseCollisionToModel(body, model, rig);
        return true;
    }

    /// <summary>
    /// Fits a fallen creature's <see cref="CollisionShape3D"/> directly to the posed 3D skeleton/mesh bounds of its
    /// actual 3D body (e.g., Enclave Advanced Power Armor soldier lying horizontally on the ground) rather than leaving
    /// the small upright Godot placeholder box at <c>Vector3.Zero</c>.
    /// </summary>
    private static bool IsNonBodyHelperBone(string bName) =>
        bName.Equals("Root", StringComparison.OrdinalIgnoreCase)
        || bName.Equals("NPC Root [Root]", StringComparison.OrdinalIgnoreCase)
        || bName.Equals("COM", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("Camera", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("Weapon", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("AnimObject", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("Attach", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("Magic", StringComparison.OrdinalIgnoreCase)
        || bName.Contains("Shield", StringComparison.OrdinalIgnoreCase);

    private bool FitCorpseCollisionToModel(StaticBody3D body, Node3D model, ActorRig? rig)
    {
        if (!IsInstanceValid(body) || !IsInstanceValid(model) || !body.IsInsideTree() || !model.IsInsideTree())
            return false;
        if (body.GetChildOrNull<CollisionShape3D>(1) is not { } collision)
            return false;

        Transform3D bodyInv = body.GlobalTransform.AffineInverse();
        bool hasAny = false;
        Vector3 minPt = new(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 maxPt = new(float.MinValue, float.MinValue, float.MinValue);

        void Expand(Vector3 localPt)
        {
            if (!float.IsFinite(localPt.X) || !float.IsFinite(localPt.Y) || !float.IsFinite(localPt.Z)) return;
            if (!hasAny) { minPt = maxPt = localPt; hasAny = true; }
            else
            {
                minPt = new Vector3(MathF.Min(minPt.X, localPt.X), MathF.Min(minPt.Y, localPt.Y), MathF.Min(minPt.Z, localPt.Z));
                maxPt = new Vector3(MathF.Max(maxPt.X, localPt.X), MathF.Max(maxPt.Y, localPt.Y), MathF.Max(maxPt.Z, localPt.Z));
            }
        }

        Skeleton3D? skeleton = model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        if (skeleton != null && skeleton.GetBoneCount() > 0)
        {
            Transform3D skelToBody = bodyInv * skeleton.GlobalTransform;
            int boneCount = skeleton.GetBoneCount();
            bool hasCoreHumanBones = false;
            for (int b = 0; b < boneCount; b++)
            {
                string bn = skeleton.GetBoneName(b);
                if (bn.Contains("Pelvis", StringComparison.OrdinalIgnoreCase) || bn.Contains("Spine", StringComparison.OrdinalIgnoreCase))
                {
                    hasCoreHumanBones = true;
                    break;
                }
            }
            bool KeepBone(string bn)
            {
                if (IsNonBodyHelperBone(bn)) return false;
                if (!hasCoreHumanBones) return true;
                return bn.Contains("Pelvis", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Spine", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Chest", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Neck", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Head", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Clavicle", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("UpperArm", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Forearm", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Hand", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Thigh", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Calf", StringComparison.OrdinalIgnoreCase)
                    || bn.Contains("Foot", StringComparison.OrdinalIgnoreCase);
            }

            // Re-center pre-placed human corpse horizontally onto its authored hex once the posed skeleton evaluates!
            if (rig != null && rig.CorpseNeedsCentering && !rig.CorpseCentered && rig.CorpseColliderFitCountdown <= 0)
            {
                Vector3 sum = Vector3.Zero;
                int cnt = 0;
                for (int b = 0; b < boneCount; b++)
                {
                    if (!KeepBone(skeleton.GetBoneName(b))) continue;
                    Vector3 pt = skelToBody * skeleton.GetBoneGlobalPose(b).Origin;
                    if (float.IsFinite(pt.X) && float.IsFinite(pt.Z)) { sum += pt; cnt++; }
                }
                if (cnt > 0)
                {
                    Vector3 avg = sum / cnt;
                    model.Position = new Vector3(model.Position.X - avg.X, model.Position.Y, model.Position.Z - avg.Z);
                    rig.CorpseCentered = true;
                    skelToBody = bodyInv * skeleton.GlobalTransform;
                }
            }

            for (int b = 0; b < boneCount; b++)
            {
                if (!KeepBone(skeleton.GetBoneName(b))) continue;
                Expand(skelToBody * skeleton.GetBoneGlobalPose(b).Origin);
            }
            if (hasAny)
            {
                // Pad bone centers so bulky Power Armor chest/pauldrons/helmet & limbs are fully clickable everywhere!
                Vector3 pad = new(0.28f, 0.24f, 0.28f);
                minPt -= pad;
                maxPt += pad;
            }
        }

        if (!hasAny)
        {
            foreach (MeshInstance3D mi in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
            {
                if (!mi.Visible || mi.Mesh == null) continue;
                Aabb mBox = mi.GetAabb();
                if (mBox.Size.LengthSquared() < 1e-6f) continue;
                Transform3D mToBody = bodyInv * mi.GlobalTransform;
                for (int ix = 0; ix < 2; ix++)
                for (int iy = 0; iy < 2; iy++)
                for (int iz = 0; iz < 2; iz++)
                {
                    Expand(mToBody * new Vector3(
                        mBox.Position.X + ix * mBox.Size.X,
                        mBox.Position.Y + iy * mBox.Size.Y,
                        mBox.Position.Z + iz * mBox.Size.Z));
                }
            }
        }

        if (!hasAny) return false;

        Vector3 size = maxPt - minPt;
        Vector3 center = (minPt + maxPt) * 0.5f;
        size = new Vector3(
            Math.Clamp(size.X, 0.90f, 3.20f),
            Math.Clamp(size.Y, 0.52f, 2.20f),
            Math.Clamp(size.Z, 0.90f, 3.20f));
        float groundLocalY = -body.Position.Y;
        if (center.Y - size.Y * 0.5f < groundLocalY - 0.05f)
            center.Y = groundLocalY + size.Y * 0.5f - 0.05f;

        var fittedShape = _worldResources.Own(new BoxShape3D { Size = size });
        collision.Shape = fittedShape;
        collision.Position = center;
        if (rig != null)
        {
            rig.FittedCorpseLocalAabb = new Aabb(center - size * 0.5f, size);
            rig.CorpseColliderFitted = true;
        }
        return true;
    }

    private bool TryGetCritterWorldAabb(PreviewObject obj, out Aabb worldBox)
    {
        worldBox = default;
        if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body) || !IsInstanceValid(body))
            return false;
        if (body.GetChildOrNull<CollisionShape3D>(1) is { Shape: BoxShape3D box } col)
        {
            Vector3 center = body.GlobalPosition + col.Position;
            worldBox = new Aabb(center - box.Size * 0.5f, box.Size);
            return true;
        }
        Vector3 basePos = new(body.Position.X, 0f, body.Position.Z);
        worldBox = new Aabb(basePos - new Vector3(0.46f, 0.05f, 0.46f), new Vector3(0.92f, 1.85f, 0.92f));
        return true;
    }

    private static string[] AntCollapsePool(AnimationPlayer player, string[] deaths)
    {
        string[] pool = new[] { AntNaturalCollapse, AntNaturalCollapse3, "Death4" }
            .Where(c => player.HasAnimation(c)).ToArray();
        return pool.Length > 0 ? pool : new[] { deaths[^1] };
    }

    private void PlayLiveDeathClip(ActorRig rig, StaticBody3D body, AnimationPlayer player, string[] deaths,
        DeathPresentationKind kind, Vector3? hitFrom)
    {
        player.SpeedScale = (float)EffectiveAnimationSpeed;
        player.ClearQueue();
        int variant = ++_deathVarietyCounter;
        if (hitFrom is { } origin)
        {
            Vector3 push = body.GlobalPosition - origin;
            push.Y = 0;
            if (push.LengthSquared() > 1e-5f)
            {
                Vector3 localPush = body.GlobalTransform.Basis.Inverse() * push.Normalized();
                localPush.Y = 0;
                if (localPush.LengthSquared() > 1e-5f)
                {
                    float mag = kind is DeathPresentationKind.HeavyOrCritical or DeathPresentationKind.RangedOrExplosion ? 0.22f : 0.14f;
                    rig.ReactionOffset = localPush.Normalized() * mag;
                    rig.ReactionVelocity = localPush.Normalized() * (mag * 3.0f);
                }
            }
        }

        if (rig.Spec == AntModel)
        {
            string[] collapsePool = AntCollapsePool(player, deaths);
            int collapseIdx = kind switch
            {
                DeathPresentationKind.HeavyOrCritical or DeathPresentationKind.RangedOrExplosion when collapsePool.Length > 2 => 2,
                DeathPresentationKind.Poison when collapsePool.Length > 1 => 1,
                _ => variant % collapsePool.Length
            };
            if (collapsePool.Length > 1 && collapseIdx == rig.LastDeathVariant)
                collapseIdx = (collapseIdx + 1) % collapsePool.Length;
            rig.LastDeathVariant = collapseIdx;
            string collapse = collapsePool[collapseIdx];

            bool useSpasmFirst = (kind == DeathPresentationKind.Poison || (kind == DeathPresentationKind.Normal && (variant & 1) == 0))
                && player.HasAnimation("Death1");
            if (useSpasmFirst)
            {
                player.SetBlendTime("Death1", collapse, 0.22);
                player.Play("Death1", 0.14);
                player.Queue(collapse);
            }
            else
            {
                player.Play(collapse, 0.16);
            }
            return;
        }

        if (rig.Spec == ScorpionModel && deaths.Length > 1)
        {
            int idx = kind is DeathPresentationKind.HeavyOrCritical or DeathPresentationKind.RangedOrExplosion
                ? (rig.LastDeathVariant == 1 && deaths.Length > 2 ? 2 : 1)
                : variant % deaths.Length;
            if (idx == rig.LastDeathVariant)
                idx = (idx + 1) % deaths.Length;
            rig.LastDeathVariant = idx;
            player.Play(deaths[Math.Clamp(idx, 0, deaths.Length - 1)], 0.14);
            return;
        }

        if (Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale))
        {
            string[] available = deaths.Where(d => player.HasAnimation(d)).ToArray();
            string? chosen = null;
            if (kind is DeathPresentationKind.HeavyOrCritical or DeathPresentationKind.RangedOrExplosion
                && Array.IndexOf(available, "DeathBack01") >= 0
                && rig.LastDeathVariant != Array.IndexOf(available, "DeathBack01"))
            {
                chosen = "DeathBack01";
            }
            else if (kind == DeathPresentationKind.Poison
                && Array.IndexOf(available, "DeathChest01") >= 0
                && rig.LastDeathVariant != Array.IndexOf(available, "DeathChest01"))
            {
                chosen = "DeathChest01";
            }
            else
            {
                string[] pool = available.Length > 1
                    ? available.Where((_, i) => i != rig.LastDeathVariant).ToArray()
                    : available;
                if (pool.Length == 0) pool = available;
                chosen = pool[variant % pool.Length];
            }
            rig.LastDeathVariant = Math.Max(0, Array.IndexOf(available, chosen));
            player.Play(chosen, 0.14);
            return;
        }

        if ((rig.Spec == GeckoModel || rig.Spec == GeckoToughModel) && deaths.Length > 0)
        {
            string collapse = deaths[variant % deaths.Length];
            rig.LastDeathVariant = variant % deaths.Length;
            if (kind is DeathPresentationKind.HeavyOrCritical or DeathPresentationKind.RangedOrExplosion && player.HasAnimation("Hit_Stagger_Back"))
            {
                player.SetBlendTime("Hit_Stagger_Back", collapse, 0.16);
                player.Play("Hit_Stagger_Back", 0.08);
                player.Queue(collapse);
            }
            else
            {
                player.Play(collapse, 0.14);
            }
            return;
        }

        string chosenFallback = deaths[variant % deaths.Length];
        rig.LastDeathVariant = variant % deaths.Length;
        player.Play(chosenFallback, 0.15);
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
