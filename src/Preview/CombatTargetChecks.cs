using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _combatTargetTest;

    // Controlled presentation QA: a real original enemy and session, with a temporary opaque test occluder.
    // The forced encounter, movement and occluder are discarded; this is not a manual campaign-playthrough claim.
    private async Task CheckCombatTargets()
    {
        if (_campaign == null || _layout == null || _mapCatalog == null) throw new InvalidDataException("Combat target QA requires original game data.");
        var world = _campaign;
        var location = world.Location;
        byte[] before = CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256));
        bool checking = _checkingNavigation, forced = _forceCombatAnimation, inspection = _hud.InspectionVisible, reveal = _revealActor;
        Vector3 oldFocus = _focus; float oldYaw = _yaw, oldSize = _camera.Size;
        MeshInstance3D? occluder = null;
        using var fixtureResources = new ResourceScope();
        void Assert(bool condition, string reason) { if (!condition) throw new InvalidDataException(reason); }
        async Task Frames()
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            RefreshCombatTargets();
        }
        async Task Shot(string name)
        {
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, name + ".png"));
        }
        try
        {
            _checkingNavigation = true; _forceCombatAnimation = false; _hud.SetInspectionVisible(false);
            var creature = _layout.Objects.Where(o => o.Kind == PreviewKind.Critter && WorldSession.EncounterPids.Contains(o.Source.Header.Pid)
                && _bodies.ContainsKey(o.Source.Key)).OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, location.Hex)).First();
            StartCombat(new CombatEncounter(location, new[] { creature.Source.Key }, "player"));
            var fight = _combat!;
            var player = fight.Get("player"); var foe = fight.Get(creature.Source.Key);
            var body = _bodies[foe.Id];
            Assert(_creatureModels.ContainsKey(foe.Id), "The QA enemy has no live animated model.");
            _focus = body.Position + Vector3.Up * .3f; _camera.Size = 5; UpdateCamera();
            _hud.Modular.AppendLog("target-qa", "QA de apresentação · inimigo original e obstáculo temporário; resultado descartado.");
            await Frames();
            Vector2 screen = _camera.UnprojectPosition(body.GlobalPosition);
            CombatHoverAtScreen(screen); await Frames();
            Assert(_combatTargets.ReticleVisible && _combatTargets.ReticlePosition.DistanceTo(screen) < .1f, "Hover did not put the attack reticle at the target pointer.");
            Assert(_combatTargets.HighlightedIds.Count == 1 && _combatTargets.HighlightedIds.Contains(foe.Id)
                && !_combatTargets.HighlightedIds.Contains("player"), "Hover highlighted the wrong actor or the player.");
            Assert(!GetTree().Root.FindChildren("CombatHitPoints", nameof(Label3D), true, false).Any(), "Floating combat HP labels remain in the scene.");
            Assert(!_combatTargets.MaskViewport.OwnWorld3D && _combatTargets.MaskViewport.FindWorld3D().GetInstanceId() == GetWorld3D().GetInstanceId(),
                "Silhouette renderer duplicates or isolates the animated world.");
            Assert(body.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
                .Any(m => m.IsVisibleInTree() && (m.Layers & CombatTargetPresentation.OutlineLayer) != 0), "Highlight does not use the enemy's actual visible mesh instances.");
            await Shot("target-hover");
            CombatHoverAtScreen(_hud.Modular.ScreenRect.GetCenter()); await Frames();
            Assert(!_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Count == 0, "Hover over the HUD retained an attack target.");
            CombatHoverAtScreen(new Vector2(30, 100)); await Frames();
            Assert(!_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Count == 0, "Moving away retained the reticle or outline.");
            GD.Print("COMBAT_TARGET_HOVER_OK: original animated enemy, pointer reticle, HUD/away clearing, shared world, player excluded and no overhead HP nodes.");

            // Exercise a real non-player movement event and its presentation tween, rather than setting a test outline flag.
            ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn(player.Id)));
            Assert(fight.Active == foe, "The original enemy did not receive the next turn.");
            int destination = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(foe.Hex, d) ?? -1)
                .FirstOrDefault(hex => hex >= 0 && !_layout.Objects.Any(o => o.Source.Header.Tile == hex)
                    && fight.Preview(CombatActionProposal.Move(foe.Id, hex)).Status == CombatActionStatus.Ready, -1);
            Assert(destination >= 0, "No ordinary adjacent enemy step is available for target QA.");
            Vector3 start = body.Position;
            _forceCombatAnimation = true;
            ApplyCombatResult(fight.Execute(CombatActionProposal.Move(foe.Id, destination)));
            await ToSignal(GetTree().CreateTimer(.06), SceneTreeTimer.SignalName.Timeout);
            RefreshCombatTargets();
            Assert(body.Position.DistanceTo(start) > .001f && _combatTargets.HighlightedIds.Contains(foe.Id)
                && !_combatTargets.ReticleVisible, "The actual moving enemy did not receive its red silhouette independently of hover.");
            await Shot("target-moving");
            await ToSignal(GetTree().CreateTimer(.65), SceneTreeTimer.SignalName.Timeout);
            RefreshCombatTargets();
            Assert(!_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Count == 0, "Enemy outline remained after movement settled and no hover was active.");
            GD.Print("COMBAT_TARGET_MOVING_OK: actual enemy Move proposal/event/tween produces an outline during the walking rig, cleared at rest.");
            _forceCombatAnimation = false;
            ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn(foe.Id)));
            Assert(fight.Active == player, "Target QA could not return to the player's turn.");
            _combatBusyUntil = 0;

            foreach (var (yaw, size) in new[] { (oldYaw + .3f, 5f), (oldYaw + 1.1f, 7f) })
            {
                _focus = body.Position + Vector3.Up * .3f; _yaw = yaw; _camera.Size = size; UpdateCamera();
                screen = _camera.UnprojectPosition(body.GlobalPosition); CombatHoverAtScreen(screen); await Frames();
                var maskCamera = _combatTargets.MaskViewport.GetCamera3D();
                Assert(_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Contains(foe.Id)
                    && maskCamera.GlobalTransform.IsEqualApprox(_camera.GlobalTransform) && maskCamera.Size == _camera.Size,
                    "Zoom/rotation detached the silhouette camera from the live view.");
                Assert(_combatTargets.MaskViewport.Size == new Vector2I((int)GetViewport().GetVisibleRect().Size.X, (int)GetViewport().GetVisibleRect().Size.Y),
                    "Silhouette dimensions differ from the displayed viewport.");
            }
            _camera.Size = 5; UpdateCamera(); screen = _camera.UnprojectPosition(body.GlobalPosition); CombatHoverAtScreen(screen); await Frames();

            if (DisplayServer.GetName() != "headless")
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using Image mask = _combatTargets.MaskViewport.GetTexture().GetImage();
                mask.Convert(Image.Format.Rgba8);
                byte[] data = mask.GetData(); int width = mask.GetWidth(), height = mask.GetHeight();
                int minX = width, minY = height, maxX = -1, maxY = -1, opaque = 0;
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                    if (data[(y * width + x) * 4 + 3] > 192)
                    { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); opaque++; }
                Assert(opaque > 20 && maxX > minX && maxY > minY, "The actual skinned enemy did not render a silhouette alpha mask.");
                Vector2 center = new((minX + maxX) * .5f, (minY + maxY) * .5f);
                float pxX = _camera.UnprojectPosition(body.GlobalPosition + _camera.GlobalBasis.X).DistanceTo(screen);
                float pxY = _camera.UnprojectPosition(body.GlobalPosition + _camera.GlobalBasis.Y).DistanceTo(screen);
                occluder = new MeshInstance3D
                {
                    Name = "QAOnlyOpaqueTargetOccluder", Layers = 1,
                    Mesh = fixtureResources.Own(new BoxMesh { Size = new((maxX - minX + 1) / pxX + .5f, (maxY - minY + 1) / pxY + .5f, .2f) }),
                    MaterialOverride = fixtureResources.Own(new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                        AlbedoColor = new Color(.06f, .16f, .30f), CullMode = BaseMaterial3D.CullModeEnum.Disabled })
                };
                _world.AddChild(occluder);
                occluder.GlobalTransform = new Transform3D(_camera.GlobalBasis, _camera.ProjectPosition(center, 4));
                await Frames();
                await Shot("target-occluded");
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using Image view = GetViewport().GetTexture().GetImage(); view.Convert(Image.Format.Rgba8);
                Assert(view.GetWidth() == width && view.GetHeight() == height, "Pixel QA requires matching mask/output dimensions.");
                byte[] output = view.GetData(); int coreBlue = 0, ring = 0, ringRed = 0;
                for (int y = Math.Max(3, minY - 3); y <= Math.Min(height - 4, maxY + 3); y++)
                for (int x = Math.Max(3, minX - 3); x <= Math.Min(width - 4, maxX + 3); x++)
                {
                    int at = (y * width + x) * 4; byte r = output[at], g = output[at + 1], b = output[at + 2];
                    if (data[at + 3] > 192) { if (b > r * 1.35 && g > r * 1.15) coreBlue++; continue; }
                    // A passing red-edge check must come from the body contour, never from the aim reticle.
                    if (Math.Abs(x - _combatTargets.ReticlePosition.X) <= 18 && Math.Abs(y - _combatTargets.ReticlePosition.Y) <= 18) continue;
                    if (data[at + 3] > 32) continue;
                    bool neighbor = false;
                    for (int dy = -3; dy <= 3 && !neighbor; dy++) for (int dx = -3; dx <= 3; dx++)
                        if (data[((y + dy) * width + x + dx) * 4 + 3] > 128) { neighbor = true; break; }
                    if (!neighbor) continue;
                    ring++;
                    if (r > 110 && r > g * 1.7 && r > b * 1.7) ringRed++;
                }
                Assert(coreBlue > opaque * .70, "The QA occluder did not visibly cover the enemy, or the outline became a filled x-ray body.");
                Assert(ringRed >= Math.Max(40, ring * .12), $"No convincing red silhouette survives the opaque obstacle: {ringRed}/{ring} edge pixels.");
                GD.Print($"COMBAT_TARGET_PIXELS_OK: live skinned alpha {opaque} pixels; opaque fixture covers {coreBlue}; {ringRed}/{ring} outside-silhouette pixels remain red through it. Controlled opaque-box fixture, not an original-wall parity claim.");
                occluder.QueueFree(); occluder = null; await Frames();
            }
            else GD.Print("COMBAT_TARGET_GRAPHICS_SKIPPED: headless verifies presentation state only; no silhouette rasterization/occlusion claim.");
            await CheckCombatTargetOriginalWall(foe, body);
            CombatHoverAtScreen(new Vector2(30, 100)); await Frames();
            Assert(!_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Count == 0, "Final pointer-away retained highlight state.");
            await Shot("target-clear");
        }
        finally
        {
            if (occluder != null && GodotObject.IsInstanceValid(occluder)) occluder.QueueFree();
            DiscardCombat(); ClearCombatTargetPresentation();
            world.Current.Travel.Arrive(location); BuildWorld();
            SetRevealActor(reveal);
            _focus = oldFocus; _yaw = oldYaw; _camera.Size = oldSize; UpdateCamera();
            _checkingNavigation = checking; _forceCombatAnimation = forced; _hud.SetInspectionVisible(inspection);
        }
        Assert(before.SequenceEqual(CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256))), "Target presentation QA changed the campaign checkpoint.");
        Assert(!_combatTargets.ReticleVisible && _combatTargets.HighlightedIds.Count == 0, "Ending combat retained a target outline or reticle.");
        GD.Print("COMBAT_TARGET_TEST_OK: hover, movement, zoom/rotation, no overhead HP, combat cleanup and unchanged campaign checkpoint.");
    }

    private async Task CheckCombatTargetOriginalWall(CombatantState foe, StaticBody3D body)
    {
        SetRevealActor(false);
        _camera.Size = 5; _focus = body.Position + Vector3.Up * .3f;
        var wallKeys = _walls.Select(w => w.Source.Key).ToHashSet();
        var exclude = new Godot.Collections.Array<Rid>();
        foreach (var entry in _bodies) if (!wallKeys.Contains(entry.Key)) exclude.Add(entry.Value.GetRid());
        bool graphical = DisplayServer.GetName() != "headless";
        var model = body.GetNodeOrNull<Node3D>("CreatureModel") ?? throw new InvalidDataException("Original wall QA needs the actual creature model.");
        async Task Frames()
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            RefreshCombatTargets();
        }
        for (int angle = 0; angle < 24; angle++)
        {
            _yaw = angle * Mathf.Tau / 24; UpdateCamera();
            Vector2 screen = _camera.UnprojectPosition(body.GlobalPosition);
            PreviewObject? wall = null;
            foreach (float height in new[] { .25f, .4f, .6f })
            {
                Vector3 target = model.GlobalPosition + Vector3.Up * height;
                Vector3 from = _camera.ProjectRayOrigin(_camera.UnprojectPosition(target));
                using var query = PhysicsRayQueryParameters3D.Create(from, target, 1, exclude);
                using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
                if (hit.TryGetValue("collider", out Variant value) && value.AsGodotObject() is StaticBody3D collider
                    && _lookup.TryGetValue(collider.GetInstanceId(), out var original) && original.Kind == PreviewKind.Wall
                    && wallKeys.Contains(original.Source.Key)) { wall = original; break; }
            }
            if (wall == null) continue;
            CombatHoverAtScreen(screen); await Frames();
            if (!_combatTargets.HighlightedIds.Contains(foe.Id)) throw new InvalidDataException("An original wall swallowed the enemy hover.");
            if (!graphical)
            {
                GD.Print($"COMBAT_TARGET_ORIGINAL_WALL_STATE_OK: original MAP wall offset {wall.Source.Offset}, tile {wall.Source.Header.Tile}, yaw {_yaw}; collision ray and target state only, rasterization unverified in headless.");
                return;
            }
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using Image mask = _combatTargets.MaskViewport.GetTexture().GetImage(); mask.Convert(Image.Format.Rgba8);
            using Image visible = GetViewport().GetTexture().GetImage(); visible.Convert(Image.Format.Rgba8);
            byte[] alpha = mask.GetData(), shown = visible.GetData(); int width = mask.GetWidth(), heightPx = mask.GetHeight();
            using Image hidden = new();
            bool wasVisible = model.Visible;
            try
            {
                // A genuinely occluded body's core pixels do not change when only that body is hidden.
                // This verifies actual wall rasterization instead of assuming its collision proxy proves it.
                model.Visible = false; await Frames();
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using Image frame = GetViewport().GetTexture().GetImage(); hidden.CopyFrom(frame); hidden.Convert(Image.Format.Rgba8);
            }
            finally { model.Visible = wasVisible; await Frames(); }
            byte[] absent = hidden.GetData();
            int core = 0, unchanged = 0, ring = 0, red = 0;
            for (int y = 3; y < heightPx - 3; y++) for (int x = 3; x < width - 3; x++)
            {
                if (Math.Abs(x - _combatTargets.ReticlePosition.X) <= 18 && Math.Abs(y - _combatTargets.ReticlePosition.Y) <= 18) continue;
                int at = (y * width + x) * 4;
                if (alpha[at + 3] > 192)
                {
                    if (alpha[((y - 2) * width + x) * 4 + 3] < 192 || alpha[((y + 2) * width + x) * 4 + 3] < 192
                        || alpha[(y * width + x - 2) * 4 + 3] < 192 || alpha[(y * width + x + 2) * 4 + 3] < 192) continue;
                    core++;
                    int delta = Math.Abs(shown[at] - absent[at]) + Math.Abs(shown[at + 1] - absent[at + 1]) + Math.Abs(shown[at + 2] - absent[at + 2]);
                    if (delta <= 24) unchanged++;
                    continue;
                }
                if (alpha[at + 3] > 32) continue;
                bool neighbor = false;
                for (int dy = -3; dy <= 3 && !neighbor; dy++) for (int dx = -3; dx <= 3; dx++)
                    if (alpha[((y + dy) * width + x + dx) * 4 + 3] > 128) { neighbor = true; break; }
                if (!neighbor) continue;
                ring++;
                if (shown[at] > 110 && shown[at] > shown[at + 1] * 1.7 && shown[at] > shown[at + 2] * 1.7) red++;
            }
            if (core < 100 || unchanged < core * .65 || red < Math.Max(40, ring * .12)) continue;
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "target-original-wall.png"));
            GD.Print($"COMBAT_TARGET_ORIGINAL_WALL_OK: original wall offset {wall.Source.Offset}, tile {wall.Source.Header.Tile}, yaw {_yaw}; collision ray verified; {unchanged}/{core} body-core pixels remain wall-colored when actor hidden; {red}/{ring} red silhouette-edge pixels outside cursor; wall cutaway disabled. No staged wall geometry.");
            File.WriteAllText(ProjectSettings.GlobalizePath("res://.local/combat-target-original-wall.json"), System.Text.Json.JsonSerializer.Serialize(new
            {
                Map = _campaign!.CurrentMap, OriginalWallOffset = wall.Source.Offset, OriginalWallTile = wall.Source.Header.Tile,
                EnemyKey = foe.Id, Yaw = _yaw, OriginalWallGeometryUnchanged = true, BodyCorePixels = core,
                BodyPixelsOccludedByWall = unchanged, RedEdgePixelsOutsideCursor = red, EdgeSamples = ring,
                ControlledForcedEncounter = true, TemporaryActorVisibilityComparison = true
            }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return;
        }
        throw new InvalidDataException("No original wall viewpoint passed collision and actual wall/body pixel-occlusion checks.");
    }
}
