using System;
using System.Linq;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private Mesh? _bulletTracerMesh, _bulletFlashMesh, _bulletImpactMesh, _bulletDustMesh, _bulletCaseMesh;
    private const float BulletFlashLength = .18f;

    private double PistolFlightSeconds(Vector3 from, Vector3 to) =>
        Math.Clamp(.035 + from.DistanceTo(to) * .006, .055, .11) / EffectiveAnimationSpeed;

    private void ShowPistolShot(Node3D shooter, CombatantState target, bool hit, HitLocation location, int? targetHex, double flight,
        int? burstRound = null)
    {
        if (!IsInstanceValid(shooter) || _layout == null) return;
        PistolVisual? pistol = RigOf(shooter)?.Pistol;
        Vector3 aim = PistolTargetPoint(target, location, targetHex);
        Vector3 origin = pistol is { Model.Visible: true } && IsInstanceValid(pistol.Muzzle)
            ? pistol.Muzzle.GlobalPosition : shooter.GlobalPosition + Vector3.Up * .62f;
        if (!hit && burstRound == null)
        {
            Vector3 direction = (aim - origin).Normalized();
            Vector3 sideways = direction.Cross(Vector3.Up).Normalized();
            aim += (direction + sideways * .42f - Vector3.Up * .20f) * 3.7f;
        }

        if (pistol is { Model.Visible: true, ReadyHand: not null, PoseModifier: not null }
            && (pistol.Model.GetParent() == pistol.Right || pistol.Model.GetParent() == pistol.Left))
        {
            Vector3 intendedImpact = aim;
            pistol.Shots.Enqueue(new FirearmShot(intendedImpact, burstRound != null, muzzle =>
                EmitPistolShot(shooter, target, hit, pistol, muzzle, intendedImpact, flight, burstRound)));
            pistol.NativeSkeleton.Advance(0);
            return;
        }
        EmitPistolShot(shooter, target, hit, pistol, origin, aim, flight, burstRound);
    }

    private void EmitPistolShot(Node3D shooter, CombatantState target, bool hit, PistolVisual? pistol,
        Vector3 origin, Vector3 aim, double flight, int? burstRound)
    {
        if (!IsInstanceValid(shooter) || _layout == null) return;
        Node3D? muzzle = pistol is { Model.Visible: true } && IsInstanceValid(pistol.Muzzle) ? pistol.Muzzle : null;
        Vector3 impactPoint = aim;
        if (burstRound is int round && muzzle != null)
        {
            Vector3 bore = -muzzle.GlobalBasis.Z.Normalized();
            Vector3 toTarget = aim - origin;
            if (!hit)
            {
                // Render spread around the held barrel. The combat result already decided the hit.
                float spread = (round % 2 == 0 ? -1f : 1f) * (.018f + .005f * (round % 4));
                Vector3 lateral = muzzle.GlobalBasis.X.Normalized();
                Vector3 scattered = (bore + lateral * spread + Vector3.Down * .018f).Normalized();
                aim = origin + scattered * (toTarget.Length() + 3.7f);
            }
            else if (toTarget.Dot(bore) < .04f)
            {
                // A contact hit can resolve inside the muzzle. Keep the visible ray forward
                // while the impact still lands at the resolved point on the actor.
                aim = origin + bore * .05f;
            }
        }
        bool struckScenery = false;
        if (!hit)
        {
            var exclude = new Godot.Collections.Array<Rid>();
            if (shooter is CollisionObject3D body) exclude.Add(body.GetRid());
            if (CombatNode(target) is CollisionObject3D targetBody) exclude.Add(targetBody.GetRid());
            using var query = PhysicsRayQueryParameters3D.Create(origin, aim, 1, exclude);
            using var collision = GetWorld3D().DirectSpaceState.IntersectRay(query);
            if (collision.TryGetValue("position", out Variant position) && collision.TryGetValue("collider", out Variant collider)
                && (collider.AsGodotObject() is not StaticBody3D obstacle || RigOf(obstacle) == null))
            {
                aim = position.AsVector3();
                impactPoint = aim;
                struckScenery = true;
            }
        }

        Vector3 path = aim - origin;
        float length = path.Length();
        if (length < .04f) return;
        Vector3 direction = path / length;
        var fx = new Node3D { Name = "PistolShotFx", Position = _world.ToLocal(origin) };
        fx.SetMeta("firearm_shot", true);
        fx.SetMeta("firearm_direction", direction);
        _world.AddChild(fx);
        var tracer = new MeshInstance3D { Name = "Tracer", Mesh = BulletTracerMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        fx.AddChild(tracer);
        Basis alignment = new(new Quaternion(Vector3.Up, direction));
        void DrawTracer(float progress)
        {
            float head = Math.Min(length, Mathf.Lerp(.18f, length + 1.2f, progress));
            float tail = Mathf.Clamp(Mathf.Lerp(-1.2f, length, progress), 0f, head);
            tracer.GlobalTransform = new Transform3D(alignment * Basis.FromScale(new Vector3(1f, Math.Max(.001f, head - tail), 1f)),
                origin + direction * ((head + tail) * .5f));
        }
        DrawTracer(0);
        Tween travel = tracer.CreateTween();
        travel.TweenMethod(Callable.From<float>(DrawTracer), 0f, 1f, flight);
        travel.TweenCallback(Callable.From(tracer.Hide));
        ShowPistolFlash(fx, muzzle, origin, direction);
        if (pistol?.Profile.EjectsOnShot != false)
        {
            Vector3 ejection = pistol is { Model.Visible: true, Casing: { } casing } && IsInstanceValid(casing)
                ? casing.GlobalPosition : origin - direction * .16f;
            ShowPistolCasing(fx, ejection, direction, pistol?.ReadyHand == FalloutRemake.Runtime.Hand.Left);
        }
        bool impact = hit || struckScenery;
        if (impact)
        {
            fx.CreateTween().TweenInterval(flight).Finished += () => ShowPistolImpact(fx, impactPoint, direction, hit);
        }
        fx.CreateTween().TweenInterval(.52 / EffectiveAnimationSpeed).Finished += fx.QueueFree;
    }

    private Vector3 PistolTargetPoint(CombatantState target, HitLocation location, int? targetHex)
    {
        if (CombatNode(target) is { } node && IsInstanceValid(node))
        {
            if ((targetHex == null || targetHex == target.Hex) && RigOf(node) is { } rig
                && rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault() is { } skeleton)
            {
                string bone = location switch
                {
                    HitLocation.Head or HitLocation.Eyes => "Head",
                    HitLocation.LeftArm => "LArm_ForeArm1", HitLocation.RightArm => "RArm_ForeArm1",
                    HitLocation.LeftLeg => "LLeg_Calf", HitLocation.RightLeg => "RLeg_Calf",
                    HitLocation.Groin => "Pelvis", _ => "Chest"
                };
                int index = skeleton.FindBone(bone);
                if (index >= 0) return skeleton.ToGlobal(skeleton.GetBoneGlobalPose(index).Origin);
            }
            if (targetHex == null || targetHex == target.Hex)
                return node.GlobalPosition + Vector3.Up * (target.IsPlayer ? .78f : .14f);
        }
        return CombatPoint(target, targetHex ?? target.Hex) + Vector3.Up * (target.IsPlayer ? .78f : .14f);
    }

    private void ShowPistolFlash(Node3D fx, Node3D? muzzle, Vector3 origin, Vector3 direction)
    {
        var flash = new MeshInstance3D { Name = "MuzzleFlash", Mesh = BulletFlashMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        Node3D parent = muzzle ?? fx;
        Vector3 forward = muzzle == null ? direction : -muzzle.GlobalBasis.Z.Normalized();
        var worldPose = new Transform3D(new Basis(new Quaternion(Vector3.Up, forward)),
            origin + forward * (.5f * BulletFlashLength + .002f));
        flash.Transform = parent.GlobalTransform.AffineInverse() * worldPose;
        parent.AddChild(flash);
        var light = new OmniLight3D { LightColor = new Color("ffb365"), LightEnergy = 2.0f, OmniRange = 2.4f };
        flash.AddChild(light);
        Tween flicker = flash.CreateTween().SetParallel();
        flicker.TweenProperty(flash, "scale", flash.Scale * new Vector3(.10f, .3f, .10f), .065 / EffectiveAnimationSpeed);
        flicker.TweenProperty(light, "light_energy", 0f, .055 / EffectiveAnimationSpeed);
        flicker.Chain().TweenCallback(Callable.From(flash.QueueFree));
    }

    private void EjectFirearmCase(ActorRig rig)
    {
        if (rig.Pistol is not { Model.Visible: true, Casing: { } casing } visual || !IsInstanceValid(casing)) return;
        ShowPistolCasing(_world, casing.GlobalPosition, -visual.Muzzle.GlobalBasis.Z.Normalized(),
            visual.ReadyHand == FalloutRemake.Runtime.Hand.Left);
    }

    private void ShowPistolCasing(Node3D fx, Vector3 origin, Vector3 direction, bool leftHand)
    {
        var casing = new MeshInstance3D { Name = "SpentCasing", Mesh = BulletCaseMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        fx.AddChild(casing);
        var outwards = direction.Cross(Vector3.Up).Normalized() * (leftHand ? -1f : 1f);
        casing.GlobalPosition = origin;
        Tween eject = casing.CreateTween();
        eject.TweenMethod(Callable.From<float>(time =>
        {
            casing.GlobalPosition = origin + (outwards * .42f - direction * .10f) * time + Vector3.Up * (.95f * time - 1.39f * time * time);
            casing.Rotation = new Vector3(time * 8.1f, time * 3f, time * 4.8f);
        }), 0f, 1f, .42 / EffectiveAnimationSpeed);
        eject.TweenCallback(Callable.From(casing.QueueFree));
    }

    private void ShowPistolImpact(Node3D fx, Vector3 point, Vector3 direction, bool actorHit)
    {
        Vector3 side = direction.Cross(Vector3.Up).Normalized();
        for (int i = 0; i < 5; i++)
        {
            var piece = new MeshInstance3D { Name = i == 0 ? "BulletImpact" : "ImpactFragment",
                Mesh = actorHit ? BulletDustMesh() : BulletSparkMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            fx.AddChild(piece);
            piece.GlobalPosition = point;
            Vector3 scatter = side * ((i - 2) * .075f) - direction * (.055f + i * .025f) + Vector3.Up * (.07f + i * .023f);
            Tween decay = piece.CreateTween().SetParallel();
            decay.TweenProperty(piece, "global_position", point + scatter, .16 / EffectiveAnimationSpeed);
            decay.TweenProperty(piece, "scale", Vector3.One * .10f, .18 / EffectiveAnimationSpeed);
            decay.Chain().TweenCallback(Callable.From(piece.QueueFree));
        }
    }

    private StandardMaterial3D ShotMaterial(string color, bool glow)
    {
        var material = new StandardMaterial3D { AlbedoColor = new Color(color) };
        if (glow)
        {
            material.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
            material.EmissionEnabled = true;
            material.Emission = new Color(color);
        }
        return _resources.Own(material);
    }

    private Mesh BulletTracerMesh() => _bulletTracerMesh ??= _resources.Own(new CylinderMesh { Height = 1f, TopRadius = .015f,
        BottomRadius = .009f, RadialSegments = 6, Material = ShotMaterial("ffd78f", true) });
    private Mesh BulletFlashMesh() => _bulletFlashMesh ??= _resources.Own(new SphereMesh { Radius = .05f, Height = BulletFlashLength,
        RadialSegments = 8, Rings = 4, Material = ShotMaterial("ffc46e", true) });
    private Mesh BulletSparkMesh() => _bulletImpactMesh ??= _resources.Own(new SphereMesh { Radius = .027f, Height = .064f,
        RadialSegments = 5, Rings = 3, Material = ShotMaterial("ffbe73", true) });
    private Mesh BulletDustMesh() => _bulletDustMesh ??= _resources.Own(new SphereMesh { Radius = .038f, Height = .065f,
        RadialSegments = 6, Rings = 3, Material = ShotMaterial("a38c76", false) });
    private Mesh BulletCaseMesh() => _bulletCaseMesh ??= _resources.Own(new CylinderMesh { Height = .035f, TopRadius = .011f,
        BottomRadius = .011f, RadialSegments = 6, Material = ShotMaterial("c9a455", false) });
}
