using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// 3D models for the Temple's hostile creatures (Giant Ant PID 382, Radscorpion PID 5) in the kit view. Presentation
/// only: the source body keeps its ID, collision for picking and hex; combat and wandering move the body and the model
/// follows, turning toward where it walks. Skinned models play their clips: idle (combat idle in a fight), walking while
/// the body moves, an attack on each strike and a death that stays on its last frame. Without the models (or with the
/// provisional shapes) the capsule stays; a static model falls on its back instead.
/// </summary>
public partial class TemplePreview
{
    private const string CreatureDirectory = "res://Assets/Creatures/";
    // Model units to hex units, from the original sprites: 32 screen pixels per unit along a horizontal facing, and the
    // ant (43 px) and radscorpion (55 px) sprites span 1.34 and 1.72 units, 167 and 218 model units long.
    private const float CreatureScale = .008f;
    private const int GiantAntPid = 0x0100017E;
    private static readonly Dictionary<int, (string File, string[] Hidden)> CreatureFiles = new()
    {
        [GiantAntPid] = ("GiantAnt.glb", new[] { "GiantAnt_GoreCaps:0" }),
        [WorldSession.RadscorpionPid] = ("Radscorpion.glb", Array.Empty<string>())
    };
    private readonly Dictionary<int, PackedScene?> _creatureScenes = new();
    private readonly Dictionary<string, (Node3D Model, Vector3 Last)> _creatureModels = new();
    private readonly Dictionary<string, AnimationPlayer> _creaturePlayers = new();
    // Clip names of both skeletons (the ant's combat idle is IdleCombat, the radscorpion's Combat_Idle).
    private static readonly string[] CreatureLoops = { "Idle", "IdleCombat", "Combat_Idle", "WalkForward", "RunForward" };
    private static readonly string[] CreatureAttacks = { "Attack1", "Attack2", "Attack3" };
    private StandardMaterial3D? _fallenOverlay;

    private PackedScene? CreatureScene(int pid)
    {
        if (_creatureScenes.TryGetValue(pid, out PackedScene? scene)) return scene;
        string path = CreatureDirectory + CreatureFiles[pid].File;
        scene = ResourceLoader.Exists(path) ? _resources.Own(ResourceLoader.Load<PackedScene>(path)) : null;
        // glTF clips import without looping: the idles and the walk cycle loop (the animations are shared resources).
        if (scene != null)
        {
            Node root = scene.Instantiate();
            try
            {
                if (root.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player)
                    foreach (string clip in CreatureLoops.Where(c => player.HasAnimation(c))) player.GetAnimation(clip).LoopMode = Animation.LoopModeEnum.Linear;
            }
            finally { root.Free(); }
        }
        GD.Print(scene == null ? $"CREATURE_MODEL_UNAVAILABLE: {path}" : $"CREATURE_MODEL_READY: {path}");
        return _creatureScenes[pid] = scene;
    }

    // The model's head is its -Z (the source art's forward); it turns to the original facing.
    private static float CreatureYaw(GroundPoint facing) => Mathf.Atan2(-(float)facing.X, -(float)facing.Z);

    private void ConfigureCreatureModel(PreviewObject obj, StaticBody3D body)
    {
        if (!ArchitectureActive || obj.Kind != PreviewKind.Critter || !CreatureFiles.TryGetValue(obj.Source.Header.Pid, out var file)
            || CreatureScene(obj.Source.Header.Pid) is not { } scene) return;
        var model = scene.Instantiate<Node3D>();
        model.Name = "CreatureModel";
        foreach (string hidden in file.Hidden)
            if (model.FindChild(hidden, true, false) is Node3D part) part.Visible = false;
        // The body stands at the capsule's half height: the model's feet go on the floor.
        model.Position = new Vector3(0, -body.Position.Y, 0);
        model.Rotation = new Vector3(0, CreatureYaw(FalloutGrid.Facing(obj.Source.Header.Rotation)), 0);
        model.Scale = Vector3.One * CreatureScale;
        body.AddChild(model);
        body.GetChild<MeshInstance3D>(0).Visible = false;
        _creatureModels[obj.Source.Key] = (model, body.Position);
        if (model.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().FirstOrDefault() is { } player)
        {
            _creaturePlayers[obj.Source.Key] = player;
            PlayCreature(player, "Idle");
        }
    }

    private static void PlayCreature(AnimationPlayer player, params string[] clips)
    {
        string? clip = clips.FirstOrDefault(c => player.HasAnimation(c));
        if (clip != null && (player.CurrentAnimation != clip || !player.IsPlaying())) player.Play(clip, .2);
    }

    // A creature strikes (combat lunge): one of its attack clips, chosen by the attacker and its target.
    private void CreatureAttack(Node3D node, string targetId)
    {
        string? key = _bodies.FirstOrDefault(b => b.Value == node).Key;
        if (key == null || !_creaturePlayers.TryGetValue(key, out AnimationPlayer? player) || !IsInstanceValid(player)) return;
        string[] attacks = CreatureAttacks.Where(c => player.HasAnimation(c)).ToArray();
        if (attacks.Length > 0) player.Play(attacks[(int)((uint)(key + targetId).GetHashCode() % attacks.Length)], .1);
    }

    // Combat and wandering move the bodies: each model turns toward its last step.
    private void UpdateCreatureFacing()
    {
        foreach (var (key, (model, last)) in _creatureModels.ToArray())
        {
            if (!IsInstanceValid(model) || !_bodies.TryGetValue(key, out StaticBody3D? body) || !IsInstanceValid(body)) { _creatureModels.Remove(key); continue; }
            Vector3 step = body.Position - last;
            bool moving = new Vector2(step.X, step.Z).Length() >= .01f;
            // Clips: walking while the body moves, an attack runs to its end, otherwise the (combat) idle.
            if (!body.HasMeta("defeated") && _creaturePlayers.TryGetValue(key, out AnimationPlayer? player) && IsInstanceValid(player))
            {
                bool attacking = player.IsPlaying() && CreatureAttacks.Contains(player.CurrentAnimation.ToString());
                if (moving) PlayCreature(player, "WalkForward");
                else if (!attacking) PlayCreature(player, InCombat ? new[] { "IdleCombat", "Combat_Idle", "Idle" } : new[] { "Idle" });
            }
            if (!moving || body.HasMeta("defeated")) { if (!moving) _creatureModels[key] = (model, body.Position); continue; }
            model.Rotation = new Vector3(model.Rotation.X, CreatureYaw(new GroundPoint(step.X, step.Z)), model.Rotation.Z);
            _creatureModels[key] = (model, body.Position);
        }
    }

    // A fallen creature lies on its back, darkened; the body stays selectable on its hex.
    private bool ApplyCreatureCorpse(StaticBody3D body)
    {
        if (body.GetNodeOrNull<Node3D>("CreatureModel") is not { } model) return false;
        // A skinned creature dies on its own clip and stays on its last frame; on a rebuild or a load it is already down.
        string? key = _bodies.FirstOrDefault(b => b.Value == body).Key;
        if (key != null && _creaturePlayers.TryGetValue(key, out AnimationPlayer? player) && IsInstanceValid(player) && player.HasAnimation("Death1"))
        {
            if (player.CurrentAnimation != "Death1")
            {
                player.Play("Death1");
                if (!InCombat || !AnimateCombat) { player.Seek(player.GetAnimation("Death1").Length, true); player.Pause(); }
            }
            return true;
        }
        float height = model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.Visible)
            .Select(m => m.GetAabb().End.Y).DefaultIfEmpty(0).Max() * CreatureScale;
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
        if (creatures.Length == 0 || CreatureFiles.Keys.Any(pid => CreatureScene(pid) == null)) return;
        foreach (PreviewObject creature in creatures)
        {
            StaticBody3D body = _bodies[creature.Source.Key];
            if (body.GetNodeOrNull<Node3D>("CreatureModel") is not { } model || body.GetChild<MeshInstance3D>(0).Visible
                || Mathf.Abs(body.Position.Y + model.Position.Y) > .001f && !body.HasMeta("defeated") || body.GetChild<CollisionShape3D>(1) == null)
                throw new InvalidDataException($"Creature {creature.Source.Key} has no model on the floor in place of its capsule.");
        }
        if (_creaturePlayers.Count > 0 && creatures.Any(c => !_bodies[c.Source.Key].HasMeta("defeated") && (!_creaturePlayers.TryGetValue(c.Source.Key, out AnimationPlayer? p)
                || !p.IsPlaying() || !CreatureLoops.Contains(p.CurrentAnimation.ToString()))))
            throw new InvalidDataException("A skinned creature is not playing an idle or walk clip.");
        GD.Print($"CREATURE_MODELS_LAYER_OK: elevation {elevation}; {_creaturePlayers.Count(p => IsInstanceValid(p.Value))} animated; {creatures.Count(c => c.Source.Header.Pid == GiantAntPid)} giant ants, "
            + $"{creatures.Count(c => c.Source.Header.Pid == WorldSession.RadscorpionPid)} radscorpions; capsules hidden, picking bodies kept.");
    }
}
