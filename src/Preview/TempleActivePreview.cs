using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private int _shownRatCollapseStage;

    private PreviewLayout ProjectTempleLayout(PreviewLayout layout)
    {
        if (_campaign == null) return layout;
        int map = _campaign.CurrentMap;
        var roots = _campaign.Current.Map.ObjectLayers.SelectMany(l => l.Objects);
        var visitors = _campaign.ExtraPartyActors(map).AsEnumerable();
        _shownRatCollapseStage = map == RatCollapseProfile.Map ? _campaign.RatCollapseStage : 0;
        if (map == RatCollapseProfile.Map)
            visitors = visitors.Concat(_campaign.RatCaveRubble(map).Where(o => o.Header.Pid != RatCollapseProfile.BlockerPid));
        string? escortOnAnotherElevation = null;
        if (_campaign.SmileyTownActor(map) is { } townActor) visitors = visitors.Append(townActor);
        if (map == PrologueWorldMap.ToxicCaves
            && roots.FirstOrDefault(o => o.Header is { Pid: KlamathSmiley.Pid, Sid: KlamathSmiley.CaveSid }) is { } native
            && _campaign.WalkingEscortActor(native.Key) is { } escort && escort.Header.Elevation != native.Header.Elevation)
        {
            if (escort.Header.Elevation == layout.Elevation) visitors = visitors.Append(escort);
            else escortOnAnotherElevation = native.Key;
        }
        var localVisitors = visitors.Where(o => o.Header.Elevation == layout.Elevation).ToArray();
        bool temple = _campaign.TempleProgress != null && map == 3;
        // Corpses of won fights and survivors of left fights are WorldSession projections too: they lie or stand where they stopped.
        // Rebuild from the origin object so a travelling companion is drawn once, even on a map that has no native record for him.
        if (!temple && localVisitors.Length == 0 && !_campaign.Defeated.Any(d => d.Map == map)
            && !_campaign.Survivors.Any(s => s.Map == map)
            && map is not (PrologueWorldMap.Downtown or PrologueWorldMap.Grazing or PrologueWorldMap.ToxicCaves)) return layout;
        var originals = roots.ToDictionary(o => o.Key);
        var displayed = layout.Objects.Select(o => o.Source.Key).ToHashSet(StringComparer.Ordinal);
        var extras = localVisitors.Where(o => !displayed.Contains(o.Key))
            .Select(o => new PreviewObject(o, PreviewLayout.Kind(o), default, false));
        return layout with { Objects = layout.Objects.Where(o => o.Source.Key != escortOnAnotherElevation).Concat(extras).Select(obj =>
        {
            var source = originals.GetValueOrDefault(obj.Source.Key, obj.Source);
            return ProjectPreviewObject(obj, _campaign.EffectiveObject(map, source), layout.Origin);
        }).ToArray() };
    }

    private static PreviewObject ProjectPreviewObject(PreviewObject view, MapObject source, GroundPoint origin) => view with
    {
        Source = source,
        Position = HexNavigation.Valid(source.Header.Tile) ? FalloutGrid.HexCenter(source.Header.Tile) - origin : view.Position,
        Hidden = (source.Header.Flags & HexNavigation.Hidden) != 0,
    };
    private void RefreshActiveTempleHud()
    {
        SynchronizeTemplePlayback();
        RefreshNpcRouteView();
        RefreshTempleVillageGuidance();
        var progress = _campaign?.TempleProgress;
        bool present = progress != null; bool current = present && _campaign!.CurrentMap == 3 && _campaign.Location.Elevation == 2 && _elevation == 2;
        bool enabled = current && _walker?.Moving == false && !InspectorOpen;
        var phase = progress?.Departure.Phase;
        string text = phase switch { NpcDeparturePhase.ToGate => "Indo até a porta", NpcDeparturePhase.GateDelay => $"Junto à porta · espera {progress!.Departure.RemainingTicks / 10.0:0.0} s",
            NpcDeparturePhase.ToMiddle => "Trecho intermediário", NpcDeparturePhase.ToExit => "Indo até a saída", NpcDeparturePhase.Hidden => "Saída concluída · NPC oculto", _ => "" };
        string trial = _campaign?.TempleTrial == TempleTrialPath.Duel ? "Desafio vencido" : "Speech aceito";
        text += phase == NpcDeparturePhase.Hidden ? $"\n{trial} · K salva a partida"
            : current ? _templeAutomatic ? "\nAutomático · K pausa e salva" : "\nAvanço manual · K salva a partida" : "\nSequência pausada · volte à elevação 2 do templo";
        if (_campaign?.CurrentMap == 4 && _campaign.ArroyoGlobals is { } entry)
            text += $"\nArroyo · karma {entry.Karma} · reputação {entry.ArroyoReputation}";
        if (present && _campaign!.CurrentMap == 3) _hud.Status(phase == NpcDeparturePhase.Hidden ? "NPC concluiu a saída · passagem para Arroyo disponível" : $"{trial} · acompanhe a saída do NPC", monitor: false);
        _hud.TempleProgress(present,text,phase is NpcDeparturePhase.ToGate or NpcDeparturePhase.ToMiddle or NpcDeparturePhase.ToExit,
            phase == NpcDeparturePhase.GateDelay,enabled && !_templeAutomatic,current && phase != NpcDeparturePhase.Hidden && !InspectorOpen,phase == NpcDeparturePhase.Hidden);
        _hud.TemplePlayback(_templeAutomatic,enabled && phase != NpcDeparturePhase.Hidden);
        var campaign = _campaign; Guid token = campaign?.TempleToken ?? Guid.Empty; long revision = campaign?.TempleRevision ?? 0;
        _hud.TempleAutoRequested = value =>
        {
            if (_campaign != campaign || campaign?.TempleToken != token || campaign.TempleRevision != revision) { RefreshActiveTempleHud(); return; }
            SetTemplePlayback(value);
        };
        bool Valid() => campaign != null && _campaign == campaign && campaign.TempleToken == token && campaign.TempleRevision == revision
            && campaign.CurrentMap == 3 && campaign.Location.Elevation == 2 && _elevation == 2 && !InspectorOpen;
        void Move(bool leg)
        {
            if (!Valid()) return;
            if (_templeAutomatic) return;
            var originalPhase = campaign!.TempleProgress?.Departure.Phase;
            long beforeRevision = campaign.TempleRevision;
            TempleWorldStatus status;
            do { status = campaign.StepTempleNpc(token,campaign.TempleRevision,_walker?.Moving == true); }
            while (leg && status == TempleWorldStatus.Ready && campaign.TempleProgress!.Departure.Phase == originalPhase);
            if (campaign.TempleRevision != beforeRevision) RefreshActiveTempleProjection();
            NavigationStatus(TempleActionText(status));
        }
        _hud.TempleStepRequested = () => Move(false); _hud.TempleLegRequested = () => Move(true);
        void Wait(bool full)
        {
            if (!Valid()) return;
            if (_templeAutomatic) return;
            var result = campaign!.AdvanceTempleNpcTime(full ? campaign.TempleProgress?.Departure.RemainingTicks ?? 0 : 10,token,revision,_walker?.Moving == true);
            if (result.Status == TempleWorldStatus.Ready) RefreshActiveTempleProjection();
            NavigationStatus(TempleActionText(result.Status));
        }
        _hud.TempleWaitRequested = () => Wait(true); _hud.TempleTickRequested = () => Wait(false);
        _hud.TempleFocusRequested = () =>
        {
            if (!Valid() || !current || campaign!.TempleProgress!.Departure.Phase == NpcDeparturePhase.Hidden) return;
            var actor = _layout!.Objects.Single(o => o.Source.Key == progress!.Scripts.Blocks[0].Key);
            SetCameraFollow(false); _focus = Point(actor.Position,0); _camera.Size = 20; UpdateCamera();
        };
    }
    private static string TempleActionText(TempleWorldStatus status) => status switch
    {
        TempleWorldStatus.Ready => "Saída do NPC atualizada · K para salvar a partida",
        TempleWorldStatus.Occupied => "Você está no próximo hex do NPC. Afaste-se para liberar o percurso.",
        TempleWorldStatus.Busy => "Termine ou pare sua caminhada antes de avançar o NPC.",
        TempleWorldStatus.Blocked => "O próximo hex está bloqueado. O NPC permanece no lugar.",
        TempleWorldStatus.Complete => "O NPC já concluiu a saída.",
        _ => "Esta ação não está disponível na fase ou elevação atual."
    };
    private void RefreshActiveTempleProjection()
    {
        if (_campaign == null || _layout == null || _campaign.CurrentMap != 3 || _elevation != 2) return;
        bool walking = _walkMode; int playerHex = _walker!.CurrentHex; string? selected = _selected?.Source.Key;
        _layout = ProjectTempleLayout(_layout);
        foreach (var obj in _layout.Objects)
        {
            var body = _bodies[obj.Source.Key]; _lookup[body.GetInstanceId()] = obj;
            body.Position = Point(obj.Position,Dimensions(obj.Kind).Y / 2);
            ConfigureActiveTempleBody(obj,body);
        }
        _navigation = _doors!.Navigation(2);
        if (_walker != null && _walker.Moving)
        {
            _walker.UpdateNavigation(_navigation);
            if (!_walker.Moving) { ClearRouteVisual(); _committedRoute = Array.Empty<int>(); }
        }
        else
        {
            _walker = new HexWalker(_navigation, playerHex);
            ClearRouteVisual(); _committedRoute = Array.Empty<int>();
        }
        ApplyDoorVisuals(animate: _templeAutomatic); ApplyFilters(); RefreshReachability(); UpdateWalkerPosition();
        _walkMode = walking;
        var chosen = _layout.Objects.FirstOrDefault(o => o.Source.Key == selected && VisibleObject(o));
        if (chosen != null) SelectObject(chosen); else ClearSelection();
        RefreshActiveTempleHud();
    }
    private void ConfigureActiveTempleBody(PreviewObject obj, StaticBody3D body)
    {
        if (_campaign?.CurrentMap != 3 || _campaign.TempleProgress == null || obj.Source.Offset != CameronOffset) return;
        // Keep the StaticBody3D unrotated whenever a 3D CreatureModel is attached: UpdateRig drives the child
        // model's local offset and yaw in world space assuming an unrotated parent body, just like all other critters.
        body.Rotation = ArchitectureActive || _creatureModels.ContainsKey(obj.Source.Key)
            ? Vector3.Zero
            : new Vector3(0, obj.Source.Header.Rotation * Mathf.Pi / 3, 0);
        body.SetMeta("hex", obj.Source.Header.Tile);
        if (body.FindChild("ActiveNpcCaption", false, false) is Label3D staleCaption)
            staleCaption.Visible = false;
    }
}
