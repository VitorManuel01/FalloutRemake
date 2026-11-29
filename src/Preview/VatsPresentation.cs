using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// VATS 3D, the 3D half: while the player aims, a perspective camera frames the target from behind the shooter (the
/// isometric camera is left untouched and made current again on close), the target's meshes get an overlay that lights
/// the bones of the hovered location, and each location's screen anchor is its own bones' position. The odds, the AP
/// and the attack itself are still <see cref="CombatSession.Preview"/> and <see cref="CombatSession.Execute"/>.
/// </summary>
public partial class TemplePreview
{
    private const string VatsOverlayShader = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_back;
        uniform int bind_slot[256];
        uniform int selected_bits = 0;
        uniform vec4 body_color : source_color = vec4(0.12, 0.50, 0.16, 0.30);
        uniform vec4 part_color : source_color = vec4(0.70, 1.0, 0.42, 0.95);
        uniform float pulse = 0.0;
        varying float sel;
        void vertex() {
            float s = 0.0;
            for (int i = 0; i < 4; i++) {
                int b = int(BONE_INDICES[i]);
                if (b >= 0 && b < 256) {
                    int slot = bind_slot[b];
                    if (slot >= 0 && slot < 30 && ((selected_bits >> slot) & 1) == 1) s += BONE_WEIGHTS[i];
                }
            }
            sel = s;
        }
        void fragment() {
            float rim = pow(1.0 - clamp(abs(dot(NORMAL, VIEW)), 0.0, 1.0), 2.0);
            float k = smoothstep(0.3, 0.6, sel);
            vec4 c = mix(body_color, part_color, k);
            ALBEDO = c.rgb * (0.35 + 1.1 * rim + (0.9 + 0.4 * pulse) * k);
            ALPHA = clamp(c.a * (0.3 + 0.7 * rim) + 0.45 * k, 0.0, 1.0);
        }
        """;

    private sealed class VatsTarget
    {
        public Node3D? Model;
        public Skeleton3D? Skeleton;
        public Aabb Bounds;
        public readonly Dictionary<HitLocation, int[]> AnchorBones = new();
        public readonly Dictionary<HitLocation, VatsBodySlot[]> Slots = new();
        public readonly Dictionary<HitLocation, int> SlotBits = new();
        public readonly Dictionary<HitLocation, Vector3> AnchorOffset = new();
        /// <summary>Each part's vertices in its bone's space: (skeleton, bone, slot) → (sum, count), from the skinned meshes.</summary>
        public readonly Dictionary<(Skeleton3D Skeleton, int Bone, VatsBodySlot Slot), (Vector3 Sum, int Count)> Vertices = new();
        /// <summary>The anchors, fixed the first time each is asked for (the target's animation is paused while aiming).</summary>
        public readonly Dictionary<HitLocation, Vector3> Anchors = new();
        public AnimationPlayer? Player;
        public float PlayerSpeed = 1;
        public readonly List<(MeshInstance3D Mesh, Material? Previous, ShaderMaterial Overlay)> Overlays = new();
    }

    private static Shader? _vatsShader;
    private Camera3D? _vatsCamera;
    private VatsTarget? _vatsTarget;
    private MessageTextFile? _vatsCombatMessages;
    private string[]? _vatsCritterList;
    private string? _vatsTextDirectory;
    private double _vatsClock;
    private bool _vatsTest, _vatsHandyTest;
    private (bool Hud, bool Targets)? _vatsHidden;
    private Vector3 _vatsLook;
    private Tween? _vatsCameraTween;
    private string? _vatsFoeId;
    /// <summary>The shots queued in VATS (target, location), and those still to run after VATS closed.</summary>
    private readonly List<(string FoeId, HitLocation Location)> _vatsQueue = new();
    private readonly Queue<(string FoeId, HitLocation Location)> _vatsRun = new();
    private int _vatsRunSkipped;
    private string _vatsRunReason = "";
    /// <summary>True while queued VATS shots, or their cinematic, are still playing.</summary>
    private bool VatsQueueBusy => _vatsRun.Count > 0 || _vatsCinematic;
    /// <summary>The queue plays through the VATS camera (each shot framed from the side, a slow-motion kill cam on a kill).</summary>
    private bool _vatsCinematic;
    private ulong _vatsKillCamUntil;
    private bool _vatsSlowMotionSeen;
    private VatsCinematicInput? _vatsCinematicInput;
    private const float VatsKillCamTimeScale = 0.3f;
    private const ulong VatsKillCamMilliseconds = 2000;

    /// <summary>The CE art alias of a combatant's FID (critters.lst), which picks its combat.msg hit-location names.</summary>
    private int? VatsAlias(CombatantState foe)
    {
        if (_layout?.Objects.FirstOrDefault(o => o.Source.Key == foe.Id) is not { } obj || _directory == null) return null;
        try
        {
            if (_vatsCritterList == null || _vatsTextDirectory != _directory)
            {
                GameData data = GetOrLoadGameData(_directory);
                _vatsCritterList = System.Text.Encoding.Latin1.GetString(data.Read("art/critters/critters.lst").Bytes).Replace("\r", "").Split('\n');
                _vatsCombatMessages = MessageTextFile.Read(data.Read($"text/{_objectText?.Language ?? "english"}/game/combat.msg"));
                _vatsTextDirectory = _directory;
            }
            return VatsAnatomy.CritterAlias(_vatsCritterList, obj.Source.Header.Fid & 0xFFF);
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return null; }
    }

    private string VatsLocationName(HitLocation location, int? alias) =>
        VatsAnatomy.LocationName(location, id => _vatsCombatMessages != null && _vatsCombatMessages.Entries.TryGetValue(id, out var row) ? row.Text : null, alias);

    private VatsTarget BuildVatsTarget(CombatantState foe, int? alias)
    {
        var target = new VatsTarget();
        ActorRig? rig = _creatureModels.GetValueOrDefault(foe.Id);
        target.Model = rig?.Model;
        MeshInstance3D[] meshes = target.Model?.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
            .Where(m => m.Visible && m.Mesh != null).ToArray() ?? Array.Empty<MeshInstance3D>();
        bool any = false;
        foreach (MeshInstance3D mesh in meshes)
        {
            Aabb box = mesh.GlobalTransform * mesh.GetAabb();
            target.Bounds = any ? target.Bounds.Merge(box) : box; any = true;
        }
        if (!any)
        {
            Vector3 at = _bodies.TryGetValue(foe.Id, out StaticBody3D? body) ? body.GlobalPosition : Vector3.Zero;
            target.Bounds = new Aabb(at - new Vector3(.4f, 0, .4f), new Vector3(.8f, 1.6f, .8f));
        }

        target.Skeleton = target.Model?.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        VatsBodySlot?[] slots = Array.Empty<VatsBodySlot?>();
        if (target.Skeleton is { } skeleton)
        {
            int count = skeleton.GetBoneCount();
            string[] names = Enumerable.Range(0, count).Select(skeleton.GetBoneName).ToArray();
            int[] parents = Enumerable.Range(0, count).Select(skeleton.GetBoneParent).ToArray();
            slots = VatsAnatomy.SlotsOfSkeleton(names, parents);
            VatsBodySlot?[] own = names.Select(VatsAnatomy.Classify).ToArray();
            var present = own.Where(s => s != null).Select(s => s!.Value).ToHashSet();
            VatsBodyPlan plan = VatsAnatomy.PlanFor(alias, present);
            var used = new Dictionary<string, int>();
            foreach (HitLocation location in VatsAnatomy.Locations)
            {
                VatsBodySlot[] resolved = VatsAnatomy.ResolveSlots(plan, location, present);
                target.Slots[location] = resolved;
                target.AnchorBones[location] = Enumerable.Range(0, count).Where(b => own[b] is { } s && resolved.Contains(s)).ToArray();
                target.SlotBits[location] = resolved.Aggregate(0, (bits, s) => bits | 1 << (int)s);
                // Two locations on the same bones (a human's eyes on its head, a radscorpion's brain) are told apart by a nudge.
                string signature = string.Join(",", resolved);
                int seen = used.GetValueOrDefault(signature); used[signature] = seen + 1;
                target.AnchorOffset[location] = Vector3.Up * (target.Bounds.Size.Y * 0.07f * seen);
            }
        }

        _vatsShader ??= new Shader { Code = VatsOverlayShader };
        foreach (MeshInstance3D mesh in meshes)
        {
            var overlay = new ShaderMaterial { Shader = _vatsShader };
            int[] bindSlot = Enumerable.Repeat(31, 256).ToArray();
            // The mesh's own skeleton, and its bones' slots by name (a merged rig can order its bones differently).
            Skeleton3D? meshSkeleton = mesh.Skeleton.IsEmpty ? target.Skeleton : mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton) ?? target.Skeleton;
            if (meshSkeleton != null && slots.Length > 0)
            {
                VatsBodySlot? SlotOf(int bone)
                {
                    if (bone < 0 || bone >= meshSkeleton.GetBoneCount()) return null;
                    int own = ReferenceEquals(meshSkeleton, target.Skeleton) ? bone : target.Skeleton!.FindBone(meshSkeleton.GetBoneName(bone));
                    return own >= 0 && own < slots.Length ? slots[own] : null;
                }
                int binds = mesh.Skin?.GetBindCount() ?? meshSkeleton.GetBoneCount();
                var bindBone = new int[binds];
                var bindPose = new Transform3D[binds];
                for (int i = 0; i < binds; i++)
                {
                    if (mesh.Skin is { } skin)
                    {
                        // Godot's SkinReference binds by name when the bind has one, else by bone index.
                        string bindName = skin.GetBindName(i);
                        bindBone[i] = !string.IsNullOrEmpty(bindName) ? meshSkeleton.FindBone(bindName) : skin.GetBindBone(i);
                        bindPose[i] = skin.GetBindPose(i);
                    }
                    else { bindBone[i] = i; bindPose[i] = meshSkeleton.GetBoneGlobalRest(i).AffineInverse(); }
                    if (i < 256 && SlotOf(bindBone[i]) is { } s) bindSlot[i] = (int)s;
                }
                AccumulateVatsVertices(target, mesh, meshSkeleton, bindBone, bindPose, SlotOf);
            }
            overlay.SetShaderParameter("bind_slot", bindSlot);
            target.Overlays.Add((mesh, mesh.MaterialOverlay, overlay));
            mesh.MaterialOverlay = overlay;
        }
        // VATS holds the target still (FO4 all but stops time), so its parts, labels and dots do not drift.
        if (rig?.Player is { } player) { target.Player = player; target.PlayerSpeed = player.SpeedScale; player.SpeedScale = 0; }
        return target;
    }

    /// <summary>
    /// Adds every vertex of a skinned mesh to its dominant bone's part, in that bone's space (bind pose × vertex), so a
    /// part's dot can sit on the middle of what lights up (Mr. Handy's jet, an ant's abdomen) rather than on its bones.
    /// </summary>
    private static void AccumulateVatsVertices(VatsTarget target, MeshInstance3D mesh, Skeleton3D skeleton, int[] bindBone, Transform3D[] bindPose,
        Func<int, VatsBodySlot?> slotOf)
    {
        if (mesh.Mesh is not { } source) return;
        for (int surface = 0; surface < source.GetSurfaceCount(); surface++)
        {
            Godot.Collections.Array arrays = source.SurfaceGetArrays(surface);
            if (arrays.Count <= (int)Mesh.ArrayType.Weights || arrays[(int)Mesh.ArrayType.Bones].VariantType == Variant.Type.Nil) continue;
            Vector3[] vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            int[] bones = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            float[] weights = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            if (vertices.Length == 0 || bones.Length % vertices.Length != 0 || weights.Length != bones.Length) continue;
            int per = bones.Length / vertices.Length;
            for (int v = 0; v < vertices.Length; v++)
            {
                int best = -1; float bestWeight = 0;
                for (int k = 0; k < per; k++) if (weights[v * per + k] > bestWeight) { bestWeight = weights[v * per + k]; best = bones[v * per + k]; }
                if (best < 0 || best >= bindBone.Length || slotOf(bindBone[best]) is not { } slot) continue;
                var key = (skeleton, bindBone[best], slot);
                var (sum, count) = target.Vertices.GetValueOrDefault(key);
                target.Vertices[key] = (sum + bindPose[best] * vertices[v], count + 1);
            }
        }
    }

    private void VatsHighlight(HitLocation location)
    {
        if (_vatsTarget == null) return;
        int bits = _vatsTarget.SlotBits.GetValueOrDefault(location);
        foreach (var (_, _, overlay) in _vatsTarget.Overlays) overlay.SetShaderParameter("selected_bits", bits);
    }

    /// <summary>
    /// A location's point in the world, fixed once found: the middle of its part's vertices, else of its own bones,
    /// else a share of the target's box.
    /// </summary>
    private Vector3 VatsAnchorWorld(HitLocation location)
    {
        VatsTarget t = _vatsTarget!;
        if (t.Anchors.TryGetValue(location, out Vector3 fixedAnchor)) return fixedAnchor;
        Vector3 anchor = VatsAnchorNow(t, location);
        t.Anchors[location] = anchor;
        return anchor;
    }

    private Vector3 VatsAnchorNow(VatsTarget t, HitLocation location)
    {
        Vector3 offset = t.AnchorOffset.GetValueOrDefault(location);
        if (t.Slots.TryGetValue(location, out VatsBodySlot[]? slots) && slots.Length > 0)
        {
            Vector3 sum = Vector3.Zero; int count = 0;
            foreach (var ((skeleton, bone, slot), (local, n)) in t.Vertices)
            {
                if (!slots.Contains(slot) || !IsInstanceValid(skeleton)) continue;
                sum += skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(bone) * (local / n) * n; count += n;
            }
            if (count > 0) return sum / count + offset;
        }
        if (t.Skeleton is { } sk && IsInstanceValid(sk) && t.AnchorBones.TryGetValue(location, out int[]? bones) && bones.Length > 0)
        {
            Vector3 sum = Vector3.Zero;
            foreach (int b in bones) sum += sk.GlobalTransform * sk.GetBoneGlobalPose(b).Origin;
            return sum / bones.Length + offset;
        }
        Vector3 c = t.Bounds.GetCenter(), s = t.Bounds.Size;
        Vector3 right = _vatsCamera != null ? _vatsCamera.GlobalTransform.Basis.X : Vector3.Right;
        float w = Math.Max(s.X, s.Z) * 0.3f;
        return location switch
        {
            HitLocation.Head => c + Vector3.Up * s.Y * .35f, HitLocation.Eyes => c + Vector3.Up * s.Y * .42f,
            HitLocation.Groin => c - Vector3.Up * s.Y * .12f, HitLocation.LeftArm => c - right * w + Vector3.Up * s.Y * .1f,
            HitLocation.RightArm => c + right * w + Vector3.Up * s.Y * .1f, HitLocation.LeftLeg => c - right * w * .6f - Vector3.Up * s.Y * .38f,
            HitLocation.RightLeg => c + right * w * .6f - Vector3.Up * s.Y * .38f, _ => c
        } + offset;
    }

    private Vector2? VatsScreen(Vector3 world) =>
        _vatsCamera == null || _vatsCamera.IsPositionBehind(world) ? null : _vatsCamera.UnprojectPosition(world);

    private static Aabb? ModelBounds(Node3D? model)
    {
        Aabb? box = null;
        if (model == null) return null;
        foreach (MeshInstance3D mesh in model.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Where(m => m.Visible && m.Mesh != null))
        {
            Aabb b = mesh.GlobalTransform * mesh.GetAabb();
            box = box is { } a ? a.Merge(b) : b;
        }
        return box;
    }

    /// <summary>
    /// Frames the target from the shooter's side, a little above it: the first of a few angles around the shooter→target
    /// line whose view is neither blocked by the shooter's own body nor by a wall (else the clearest, pulled in front of the wall).
    /// </summary>
    private void PlaceVatsCamera(CombatantState shooter, CombatantState foe)
    {
        VatsTarget t = _vatsTarget!;
        Vector3 center = t.Bounds.GetCenter();
        ActorRig? shooterRig = shooter.IsPlayer ? _playerRig : _creatureModels.GetValueOrDefault(shooter.Id);
        Vector3 from = shooterRig?.Node.GlobalPosition ?? center - Vector3.Forward * 3;
        Vector3 dir = new Vector3(center.X - from.X, 0, center.Z - from.Z);
        dir = dir.LengthSquared() < 1e-4f ? Vector3.Forward : dir.Normalized();
        float frame = Math.Max(t.Bounds.Size.Y, Math.Max(t.Bounds.Size.X, t.Bounds.Size.Z) * 0.7f);
        float distance = Math.Max(frame * 0.9f / Mathf.Tan(Mathf.DegToRad(VatsFov / 2)), 1.4f);
        Vector3 look = center + Vector3.Up * frame * 0.04f;
        Vector3 goal = ChooseVatsCameraPosition(look, -dir, distance, frame * 0.55f + 0.2f, new[] { 32f, -32f, 55f, -55f, 15f, -15f, 80f, -80f },
            foe.Id, ModelBounds(shooterRig?.Model));
        MoveVatsCamera(goal, look, _vatsCamera == null || !IsInstanceValid(_vatsCamera) ? VatsCameraMove.DollyIn : VatsCameraMove.Pan, frame,
            settled: () => _calledShot?.Reveal());
    }

    private const float VatsFov = 40f;
    private enum VatsCameraMove { DollyIn, Pan, Cut }

    /// <summary>
    /// The first of a few angles around <paramref name="back"/> (from <paramref name="look"/>) whose view is blocked
    /// neither by a wall nor by <paramref name="blocker"/>; otherwise the clearest one, pulled in front of the wall.
    /// </summary>
    private Vector3 ChooseVatsCameraPosition(Vector3 look, Vector3 back, float distance, float height, float[] degreesList, string? excludeId, Aabb? blocker)
    {
        var exclude = new Godot.Collections.Array<Rid>();
        if (excludeId != null && _bodies.TryGetValue(excludeId, out StaticBody3D? body)) exclude.Add(body.GetRid());
        PhysicsDirectSpaceState3D space = GetWorld3D().DirectSpaceState;
        Vector3 goal = look + back * distance + Vector3.Up * height; float best = float.NegativeInfinity;
        foreach (float degrees in degreesList)
        {
            Vector3 candidate = look + back.Rotated(Vector3.Up, Mathf.DegToRad(degrees)) * distance + Vector3.Up * height;
            var query = PhysicsRayQueryParameters3D.Create(look, candidate); query.Exclude = exclude;
            var hit = space.IntersectRay(query);
            float reach = look.DistanceTo(candidate);
            float clear = hit.Count > 0 && hit.TryGetValue("position", out Variant p) ? p.AsVector3().DistanceTo(look) : reach;
            if (clear < reach) candidate = look + (candidate - look).Normalized() * Math.Max(clear - 0.3f, 0.6f);
            bool blocked = blocker is { } b && SegmentHitsBox(candidate, look, b.Grow(-Math.Min(b.Size.X, b.Size.Z) * 0.15f));
            float score = clear / reach - (blocked ? 1f : 0f) - Math.Abs(degrees) / 400f;
            if (score > best) { best = score; goal = candidate; }
            if (!blocked && clear >= reach) break;
        }
        return goal;
    }

    /// <summary>Moves (or creates) the VATS camera: a dolly-in from above, a pan from where it is, or a cut.</summary>
    private void MoveVatsCamera(Vector3 goal, Vector3 look, VatsCameraMove move, float frame, float seconds = 0, Action? settled = null)
    {
        bool fresh = _vatsCamera == null || !IsInstanceValid(_vatsCamera);
        if (fresh)
        {
            _vatsCamera = new Camera3D { Name = "VatsCamera", Projection = Camera3D.ProjectionType.Perspective, Fov = VatsFov, Near = 0.05f, Far = 400 };
            AddChild(_vatsCamera);
        }
        Camera3D camera = _vatsCamera!;
        Vector3 start = move == VatsCameraMove.DollyIn ? look + (goal - look) * 1.8f + Vector3.Up * frame : move == VatsCameraMove.Pan && !fresh ? camera.GlobalPosition : goal;
        Vector3 startLook = move == VatsCameraMove.Pan && !fresh ? _vatsLook : look;
        _vatsLook = look;
        void Place(float k)
        {
            if (!IsInstanceValid(camera)) return;
            camera.GlobalPosition = start.Lerp(goal, k);
            camera.LookAt(startLook.Lerp(look, k), Vector3.Up);
        }
        _vatsCameraTween?.Kill();
        Place(move == VatsCameraMove.Cut ? 1 : 0);
        camera.Current = true;
        if (move == VatsCameraMove.Cut) { _vatsCameraTween = null; settled?.Invoke(); return; }
        _vatsCameraTween = CreateTween();
        _vatsCameraTween.SetIgnoreTimeScale(true);
        _vatsCameraTween.TweenMethod(Callable.From<float>(Place), 0f, 1f, seconds > 0 ? seconds : move == VatsCameraMove.DollyIn ? 0.45f : 0.35f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        if (settled != null) _vatsCameraTween.Finished += settled;
    }

    private static bool SegmentHitsBox(Vector3 a, Vector3 b, Aabb box)
    {
        // Slab test on the segment a→b.
        Vector3 d = b - a; float t0 = 0, t1 = 1;
        for (int axis = 0; axis < 3; axis++)
        {
            float origin = a[axis], delta = d[axis], min = box.Position[axis], max = box.End[axis];
            if (Math.Abs(delta) < 1e-6f) { if (origin < min || origin > max) return false; continue; }
            float u = (min - origin) / delta, v = (max - origin) / delta;
            if (u > v) (u, v) = (v, u);
            t0 = Math.Max(t0, u); t1 = Math.Min(t1, v);
            if (t0 > t1) return false;
        }
        return true;
    }

    /// <summary>
    /// The fight's creatures the player can aim at from VATS: those a click can target (as <see cref="EnemyAtScreen"/>),
    /// on the player's elevation, ordered left to right as the isometric view shows them, so ←/→ move the way they look.
    /// </summary>
    private List<CombatantState> VatsTargets(CombatantState player)
    {
        if (_combat == null) return new();
        return _combat.Combatants
            .Where(c => !c.PlayerControlled && !IsSmileyCombatAlly(c) && c.Alive && _bodies.ContainsKey(c.Id))
            .Where(c => VatsReachable(player, c))
            .OrderBy(c => _camera.UnprojectPosition(_bodies[c.Id].GlobalPosition).X).ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// A target VATS may aim at: one the rules let this attack reach now. Out of range, a blocked line of fire, another
    /// elevation or an invalid target leave it out; lacking AP does not (the labels then say so).
    /// </summary>
    private bool VatsReachable(CombatantState player, CombatantState foe) =>
        _combat!.Preview(CombatActionProposal.Attack(player.Id, foe.Id, HitLocation.Torso)).Status
            is CombatActionStatus.Ready or CombatActionStatus.NotEnoughActionPoints;

    private void OpenVats(CombatantState player, CombatantState foe)
    {
        // FO4 hides its HUD in VATS; the isometric reticles would also point at the wrong camera.
        _vatsHidden = (_hud.Visible, _combatTargets.Visible);
        _hud.Visible = false; _combatTargets.Visible = false;
        var view = new VatsView { Name = "VatsView" };
        _calledShot = view; AddChild(view);
        view.ScreenAnchor = location => _vatsTarget == null ? null : VatsScreen(VatsAnchorWorld(location));
        view.TargetCenter = () => _vatsTarget == null ? null : VatsScreen(_vatsTarget.Bounds.GetCenter());
        view.TargetHalfWidth = () =>
        {
            if (_vatsTarget == null || _vatsCamera == null) return 120;
            Vector3 c = _vatsTarget.Bounds.GetCenter(), r = _vatsCamera.GlobalTransform.Basis.X * Math.Max(_vatsTarget.Bounds.Size.X, _vatsTarget.Bounds.Size.Z) * 0.5f;
            return VatsScreen(c) is { } a && VatsScreen(c + r) is { } b ? a.DistanceTo(b) : 120;
        };
        view.Focused = VatsHighlight; view.Tick = PulseVats;
        view.Cancelled = () => CloseCalledShot();
        view.TargetStep = step => VatsStepTarget(step);
        view.Chosen = location => { if (_calledShot == view) VatsEnqueue(location); };
        view.UnqueueRequested = () => { if (_calledShot == view) VatsUnqueue(); };
        view.ExecuteRequested = () => { if (_calledShot == view) VatsExecute(); };
        _vatsQueue.Clear();
        VatsSetTarget(player, foe);
        view.Flash();
    }

    /// <summary>Moves VATS to the previous or next target; the rules see nothing until a location is chosen.</summary>
    private bool VatsStepTarget(int step)
    {
        if (_calledShot == null || _combat?.Active is not { IsPlayer: true } player || CombatAnimationBlocksInput || _vatsFoeId == null) return false;
        List<CombatantState> targets = VatsTargets(player);
        if (targets.Count <= 1) return false;
        int index = targets.FindIndex(c => c.Id == _vatsFoeId);
        CombatantState next = targets[((index < 0 ? 0 : index + step) % targets.Count + targets.Count) % targets.Count];
        if (next.Id == _vatsFoeId) return false;
        VatsSetTarget(player, next);
        return true;
    }

    private void VatsSetTarget(CombatantState player, CombatantState foe)
    {
        RestoreVatsOverlays();
        _calledShot?.Conceal();
        _vatsFoeId = foe.Id;
        _vatsTarget = BuildVatsTarget(foe, VatsAlias(foe));
        PlaceVatsCamera(player, foe);
        VatsRefreshLabels(player);
    }

    /// <summary>The labels' texts (odds, AP left after the queue, queue marks) for the target on screen; the camera stays.</summary>
    private void VatsRefreshLabels(CombatantState player)
    {
        if (_calledShot == null || _combat == null || _vatsFoeId == null) return;
        CombatantState foe = _combat.Get(_vatsFoeId);
        int? alias = VatsAlias(foe);
        List<CombatantState> targets = VatsTargets(player);
        int index = Math.Max(0, targets.FindIndex(c => c.Id == foe.Id));
        _calledShot!.Refresh(CombatName(foe.Id), _combatWeapon.Name, player.ActionPoints, location => VatsLocationName(location, alias),
            location => _combat!.Preview(CombatActionProposal.Attack(player.Id, foe.Id, location)), Refusal, index, Math.Max(1, targets.Count),
            player.ActionPoints - VatsQueuedCost(player));
        VatsShowQueue(player);
    }

    private int VatsQueuedCost(CombatantState player) => _vatsQueue.Sum(q => CombatSession.AttackCost(player, q.Location));

    private void VatsShowQueue(CombatantState player)
    {
        if (_calledShot == null) return;
        var lines = _vatsQueue.Select(q =>
        {
            CombatantState? foe = _combat?.Combatants.FirstOrDefault(c => c.Id == q.FoeId);
            string name = foe != null ? VatsLocationName(q.Location, VatsAlias(foe)) : VatsAnatomy.GenericName(q.Location);
            return $"{CombatName(q.FoeId)} · {name} · {CombatSession.AttackCost(player, q.Location)} AP";
        }).ToArray();
        var here = _vatsQueue.Where(q => q.FoeId == _vatsFoeId).GroupBy(q => q.Location).ToDictionary(g => g.Key, g => g.Count());
        int spent = VatsQueuedCost(player);
        _calledShot.SetQueue(lines, player.ActionPoints - spent, spent, here);
    }

    /// <summary>
    /// Queues a shot at the part on screen. Nothing is rolled yet: the queue only reserves the AP each shot will cost
    /// (CombatSession.AttackCost), so it can never hold more shots than the turn's AP pays for.
    /// </summary>
    private bool VatsEnqueue(HitLocation location)
    {
        if (_calledShot == null || _combat?.Active is not { IsPlayer: true } player || _vatsFoeId == null || CombatAnimationBlocksInput) return false;
        CombatActionPreview preview = _combat.Preview(CombatActionProposal.Attack(player.Id, _vatsFoeId, location));
        int left = player.ActionPoints - VatsQueuedCost(player);
        if (preview.Status != CombatActionStatus.Ready) { _calledShot.Notice($"Tiro recusado · {Refusal(preview.Status)}"); return false; }
        if (preview.ActionPointCost > left) { _calledShot.Notice($"Sem AP para mais um tiro: custa {preview.ActionPointCost}, restam {left}."); return false; }
        _vatsQueue.Add((_vatsFoeId, location));
        _calledShot.Notice("");
        VatsRefreshLabels(player);
        return true;
    }

    private bool VatsUnqueue()
    {
        if (_calledShot == null || _combat?.Active is not { IsPlayer: true } player || _vatsQueue.Count == 0 || _vatsFoeId == null) return false;
        _vatsQueue.RemoveAt(_vatsQueue.Count - 1);
        _calledShot.Notice("");
        VatsRefreshLabels(player);
        return true;
    }

    /// <summary>
    /// Closes VATS and plays the queue: the shots go to <see cref="CombatSession.Execute"/> one at a time, each only
    /// after the previous one's animation, exactly as if the player had clicked them in turn (CE rolls each attack on
    /// its own). With nothing queued, the part in focus is the one shot.
    /// </summary>
    private void VatsExecute()
    {
        if (_calledShot == null || _combat?.Active is not { IsPlayer: true } || CombatAnimationBlocksInput || _vatsFoeId == null) return;
        if (_vatsQueue.Count == 0 && _calledShot.HighlightedLocation is { } focus && _calledShot.LocationReady(focus)) _vatsQueue.Add((_vatsFoeId, focus));
        if (_vatsQueue.Count == 0) { _calledShot.Notice("Nada na fila: escolha uma parte."); return; }
        _vatsRun.Clear(); _vatsRunSkipped = 0; _vatsRunReason = "";
        foreach (var shot in _vatsQueue) _vatsRun.Enqueue(shot);
        _vatsQueue.Clear();
        CloseCalledShot(keepCinematic: true);
        _vatsCinematic = _vatsCamera != null && IsInstanceValid(_vatsCamera);
        if (_vatsCinematic)
        {
            _vatsCinematicInput = new VatsCinematicInput { Name = "VatsCinematicInput", Skip = SkipVatsCinematic };
            AddChild(_vatsCinematicInput);
        }
        RunVatsQueue();
    }

    /// <summary>
    /// Frames a queued shot from the side so both the shooter and the target are in view (FO4's VATS playback).
    /// </summary>
    private void PlaceVatsShotCamera(CombatantState shooter, CombatantState foe)
    {
        ActorRig? shooterRig = shooter.IsPlayer ? _playerRig : _creatureModels.GetValueOrDefault(shooter.Id);
        Aabb shooterBox = ModelBounds(shooterRig?.Model) ?? new Aabb((shooterRig?.Node.GlobalPosition ?? Vector3.Zero) - new Vector3(.3f, 0, .3f), new Vector3(.6f, 1.7f, .6f));
        Aabb foeBox = ModelBounds(_creatureModels.GetValueOrDefault(foe.Id)?.Model)
            ?? new Aabb((_bodies.TryGetValue(foe.Id, out StaticBody3D? b) ? b.GlobalPosition : shooterBox.GetCenter()) - new Vector3(.4f, 0, .4f), new Vector3(.8f, 1f, .8f));
        Vector3 a = shooterBox.GetCenter(), t = foeBox.GetCenter();
        Vector3 line = new(t.X - a.X, 0, t.Z - a.Z);
        Vector3 dir = line.LengthSquared() < 1e-4f ? Vector3.Forward : line.Normalized();
        Vector3 side = dir.Cross(Vector3.Up).Normalized();
        float span = Math.Max(line.Length() + Math.Max(foeBox.Size.X, foeBox.Size.Z), Math.Max(shooterBox.Size.Y, foeBox.Size.Y));
        float distance = Math.Max(span * 0.62f / Mathf.Tan(Mathf.DegToRad(VatsFov / 2)), 1.6f);
        Vector3 look = a.Lerp(t, 0.6f);
        // Mostly side-on, a little behind the shooter, from either side, whichever a wall leaves open.
        Vector3 goal = ChooseVatsCameraPosition(look, side.Rotated(Vector3.Up, Mathf.DegToRad(-20)), distance, span * 0.28f + 0.3f,
            new[] { 0f, 180f + 40f, 25f, 180f + 15f, -20f, 180f + 60f }, foe.Id, null);
        MoveVatsCamera(goal, look, VatsCameraMove.Pan, span, 0.3f);
    }

    /// <summary>
    /// The kill cam: the shot that downed its target is watched in slow motion (Engine.TimeScale), the camera turning
    /// slowly around the falling body. Only the presentation slows: the rules already resolved the attack.
    /// </summary>
    private void StartVatsKillCam(CombatantState foe)
    {
        Aabb box = ModelBounds(_creatureModels.GetValueOrDefault(foe.Id)?.Model)
            ?? new Aabb((_bodies.TryGetValue(foe.Id, out StaticBody3D? b) ? b.GlobalPosition : Vector3.Zero) - new Vector3(.4f, 0, .4f), new Vector3(.8f, 1f, .8f));
        Vector3 center = box.GetCenter();
        float frame = Math.Max(box.Size.Y, Math.Max(box.Size.X, box.Size.Z) * 0.8f);
        Vector3 from = _vatsCamera != null && IsInstanceValid(_vatsCamera) ? _vatsCamera.GlobalPosition : center + Vector3.Back * 3;
        Vector3 back = new Vector3(from.X - center.X, 0, from.Z - center.Z);
        back = back.LengthSquared() < 1e-4f ? Vector3.Back : back.Normalized();
        float distance = Math.Max(frame * 0.95f / Mathf.Tan(Mathf.DegToRad(VatsFov / 2)), 1.2f);
        Vector3 start = ChooseVatsCameraPosition(center, back, distance, frame * 0.45f + 0.15f, new[] { 0f, 30f, -30f, 60f, -60f }, foe.Id, null);
        Vector3 orbitBack = new Vector3(start.X - center.X, 0, start.Z - center.Z).Normalized();
        Vector3 end = center + orbitBack.Rotated(Vector3.Up, Mathf.DegToRad(28)) * distance * 0.8f + Vector3.Up * (frame * 0.3f + 0.1f);
        MoveVatsCamera(start, center, VatsCameraMove.Pan, frame, 0.25f);
        Camera3D camera = _vatsCamera!;
        void Orbit(float k)
        {
            if (!IsInstanceValid(camera)) return;
            camera.GlobalPosition = start.Lerp(end, k);
            camera.LookAt(center, Vector3.Up);
        }
        _vatsCameraTween?.Kill();
        _vatsCameraTween = CreateTween();
        _vatsCameraTween.SetIgnoreTimeScale(true);
        _vatsCameraTween.TweenMethod(Callable.From<float>(Orbit), 0f, 1f, VatsKillCamMilliseconds / 1000f).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        Engine.TimeScale = VatsKillCamTimeScale;
        _vatsSlowMotionSeen = true;
        _vatsKillCamUntil = Time.GetTicksMsec() + VatsKillCamMilliseconds;
    }

    /// <summary>Space, Esc or a click during the playback: back to the isometric view at full speed; the queue goes on.</summary>
    private void SkipVatsCinematic()
    {
        if (!_vatsCinematic) return;
        EndVatsCinematic();
    }

    private void EndVatsCinematic()
    {
        _vatsCinematic = false;
        _vatsKillCamUntil = 0;
        Engine.TimeScale = 1;
        if (_vatsCinematicInput != null) { if (IsInstanceValid(_vatsCinematicInput)) _vatsCinematicInput.QueueFree(); _vatsCinematicInput = null; }
        CloseVats();
    }

    /// <summary>
    /// One queued shot per call, once the previous one's animation is done. Each is checked again against the rules
    /// right before it runs (the target may have died, fallen or left reach): a refused shot is dropped, not rerolled.
    /// </summary>
    private void RunVatsQueue()
    {
        bool killCam = Time.GetTicksMsec() < _vatsKillCamUntil;
        if (!killCam && _vatsKillCamUntil != 0) { _vatsKillCamUntil = 0; Engine.TimeScale = 1; }
        if (_vatsRun.Count == 0)
        {
            // The playback ends once the last shot's animation (and any kill cam) is over.
            if (_vatsCinematic && !killCam && !CombatAnimationCoreBusy) EndVatsCinematic();
            return;
        }
        if (killCam || CombatAnimationCoreBusy) return;
        if (_combat?.Active is not { IsPlayer: true } player)
        {
            _vatsRunSkipped += _vatsRun.Count; _vatsRun.Clear(); _vatsRunReason = "o turno do jogador acabou";
            VatsRunFinished();
            if (_vatsCinematic) EndVatsCinematic();
            return;
        }
        while (_vatsRun.Count > 0)
        {
            var (foeId, location) = _vatsRun.Dequeue();
            CombatActionProposal shot = CombatActionProposal.Attack(player.Id, foeId, location);
            CombatActionPreview preview = _combat.Preview(shot);
            if (preview.Status == CombatActionStatus.Ready)
            {
                CombatantState foe = _combat.Get(foeId);
                if (_vatsCinematic) PlaceVatsShotCamera(player, foe);
                ApplyCombatResult(_combat.Execute(shot));
                if (_vatsCinematic && !foe.Alive) StartVatsKillCam(foe);
                break;
            }
            _vatsRunSkipped++;
            _vatsRunReason = _combat.Combatants.FirstOrDefault(c => c.Id == foeId) is { Alive: false } ? "o alvo já caiu" : Refusal(preview.Status);
        }
        if (_vatsRun.Count == 0) VatsRunFinished();
    }

    private void VatsRunFinished()
    {
        if (_vatsRunSkipped > 0) NavigationStatus($"Fila do VATS: {_vatsRunSkipped} tiro(s) não disparado(s) · {_vatsRunReason}");
        _vatsRunSkipped = 0; _vatsRunReason = "";
    }

    private void RestoreVatsOverlays()
    {
        if (_vatsTarget == null) return;
        if (_vatsTarget.Player is { } player && IsInstanceValid(player)) player.SpeedScale = _vatsTarget.PlayerSpeed;
        foreach (var (mesh, previous, overlay) in _vatsTarget.Overlays)
            if (IsInstanceValid(mesh) && mesh.MaterialOverlay == overlay) mesh.MaterialOverlay = previous;
        _vatsTarget = null;
    }

    /// <summary>
    /// Leaves VATS. With <paramref name="keepCinematic"/> only the aiming (overlays, queue) goes away and the VATS camera
    /// stays for the playback; otherwise the isometric camera, the HUD and full speed all come back.
    /// </summary>
    private void CloseVats(bool keepCinematic = false)
    {
        RestoreVatsOverlays();
        _vatsFoeId = null;
        _vatsQueue.Clear();
        if (keepCinematic) return;
        if (_vatsCinematic || _vatsKillCamUntil != 0 || Engine.TimeScale != 1)
        {
            _vatsCinematic = false; _vatsKillCamUntil = 0; Engine.TimeScale = 1;
            if (_vatsCinematicInput != null) { if (IsInstanceValid(_vatsCinematicInput)) _vatsCinematicInput.QueueFree(); _vatsCinematicInput = null; }
        }
        _vatsCameraTween?.Kill(); _vatsCameraTween = null;
        if (_vatsCamera != null)
        {
            if (IsInstanceValid(_vatsCamera)) { _vatsCamera.Current = false; _vatsCamera.QueueFree(); }
            _vatsCamera = null;
        }
        _camera.Current = true;
        if (_vatsHidden is { } hidden) { _hud.Visible = hidden.Hud; _combatTargets.Visible = hidden.Targets; _vatsHidden = null; }
        _cameraDirty = true; UpdateCamera();
    }

    private void PulseVats(double delta)
    {
        if (_vatsTarget == null) return;
        _vatsClock += delta;
        float pulse = 0.5f + 0.5f * Mathf.Sin((float)_vatsClock * 6f);
        foreach (var (_, _, overlay) in _vatsTarget.Overlays) overlay.SetShaderParameter("pulse", pulse);
    }
}
