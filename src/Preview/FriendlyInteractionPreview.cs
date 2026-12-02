using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const double FriendlyHoverDelay = .5;
    private PreviewObject? _friendlyHovered;
    private double _friendlyHoverTime;
    private bool _friendlyObservedThisHover;
    private Guid _friendlySession;
    private int _friendlyMap = -1, _friendlyElevation = -1;
    private readonly Dictionary<string, ulong> _friendlyLookTimes = new();
    private PendingFriendlyInteraction? _friendlyPending;
    private int? _pendingSkillUse;
    private CarriedItem? _pendingToolUse;
    private Label? _friendlyHint;
    private TextureRect? _friendlyIcon;
    private sealed record PendingFriendlyInteraction(Guid Session, int Map, int Elevation, string Key, int TargetHex,
        bool AfterStop = false, int? Skill = null, CarriedItem? Tool = null);

    private PreviewObject? FriendlyHoveredObject => _friendlyHovered;
    private bool TargetingWorldObject => _pendingSkillUse.HasValue || _pendingToolUse != null;
    private bool FriendlyHandReady => !_walkMode && !InCombat && !InspectorOpen && !TargetingWorldObject
        && _friendlyHoverTime >= FriendlyHoverDelay && (_friendlyGround != null || _friendlyHovered != null && FriendlyCanInteract(_friendlyHovered));
    private string SkillTargetHint()
    {
        if (!TargetingWorldObject || _walkMode || InCombat || InspectorOpen || _hud.MouseOverPanel || _friendlyHovered == null) return "";
        if (_pendingToolUse is { } tool)
            return IsToxicToolTarget(_friendlyHovered, tool) ? "Usar ferramenta neste objeto" : "Esta ferramenta não serve aqui";
        if (_pendingSkillUse == CharacterSkill.Repair) return RepairTargetHint(_friendlyHovered);
        if (_pendingSkillUse is CharacterSkill.Science or CharacterSkill.Steal) return ScriptedSkillHint(_friendlyHovered, _pendingSkillUse.GetValueOrDefault());
        if (_pendingSkillUse != CharacterSkill.Lockpick) return "";
        if (_friendlyHovered.Kind != PreviewKind.Door) return "Sem fechadura para arrombar";
        return LockpickStatus(_friendlyHovered.Source.Key) == DoorUseStatus.ScriptRequired
            ? "Porta sem fechadura"
            : _doors!.Get(_friendlyHovered.Source.Key)?.IsLocked == true ? "Arrombar porta trancada" : "Usar Arrombar na porta";
    }
    private void CancelSkilldexTargeting(bool notify = false)
    {
        if (!TargetingWorldObject) return;
        string action = _pendingSkillUse is int skill ? SkillVerb(skill) : "ferramenta";
        _pendingSkillUse = null;
        _pendingToolUse = null;
        _friendlyHoverTime = 0;
        _friendlyHint?.Hide(); _friendlyIcon?.Hide();
        if (notify) NavigationStatus($"Uso de {action} cancelado.");
        RefreshWorldCursor();
    }
    private void BeginSkilldexTargeting(int skill)
    {
        CloseModularWindow();
        if (_campaign == null || _walker == null || CombatRefuses("usar perícias")) return;
        CancelSkilldexTargeting();
        CancelFriendlyInteraction();
        ClearRouteHover();
        if (_walkMode) ToggleWalkMode();
        _pendingSkillUse = skill;
        UpdateFriendlyHover(GetViewport().GetMousePosition(), 0);
        RefreshWorldCursor();
        NavigationStatus(skill == CharacterSkill.Science ? "Selecione o objeto para usar Ciência. · botão direito ou Esc cancela"
            : skill == CharacterSkill.Steal ? "Selecione a criatura para usar Furtar. · botão direito ou Esc cancela"
            : skill == CharacterSkill.Repair ? "Selecione o objeto para usar Reparos. · botão direito ou Esc cancela"
            : "Selecione o objeto trancado para arrombar. · botão direito ou Esc cancela");
    }
    private string FriendlyInteractionHint => TargetingWorldObject ? SkillTargetHint()
        : !FriendlyHandReady ? "" : _friendlyGround != null ? $"Recolher {GroundName(_friendlyGround.SourceMap, _friendlyGround.Item)}" : _friendlyHovered!.Kind == PreviewKind.Door
            ? _doors!.Get(_friendlyHovered.Source.Key) is { IsLocked: true } ? "Porta trancada · tentar abrir"
                : _doors.Get(_friendlyHovered.Source.Key)?.IsOpen == true ? "Fechar porta" : "Abrir porta"
        : IsToxicGenerator(_friendlyHovered.Source.Key) ? "Usar gerador"
        : FriendlyHasSpeech(_friendlyHovered) ? "Conversar" : _friendlyHovered.Source.Header.Pid >> 24 == 1 ? "Recolher itens" : "Abrir recipiente";

    private FalloutRemake.Import.MapDocument? _friendlyElderDoc;
    private string? _friendlyElderKey;

    private string? FriendlyArroyoElderKey()
    {
        FalloutRemake.Import.MapDocument? doc = _campaign?.Current.Map;
        if (doc == null) return null;
        if (!ReferenceEquals(_friendlyElderDoc, doc))
        {
            _friendlyElderDoc = doc;
            _friendlyElderKey = ArroyoElderSource.Match(doc)?.Key;
        }
        return _friendlyElderKey;
    }

    private bool FriendlyIsCorpse(PreviewObject obj) => obj.Kind == PreviewKind.Critter
        && _campaign?.IsCorpse(_campaign.CurrentMap, obj.Source.Key) == true;

    private bool FriendlyContainsLoot(PreviewObject obj) => _campaign != null
        && (IsContainer(obj) || FriendlyIsCorpse(obj) && _campaign.Current.Items.IsBody(obj.Source.Key))
        && _campaign.HasContainerLoot(obj.Source.Key);

    private bool FriendlyCanInteract(PreviewObject obj)
    {
        if (_campaign == null || !VisibleObject(obj)) return false;
        if (obj.Kind == PreviewKind.Door)
            return _walker != null && HexNavigation.Valid(_walker.CurrentHex)
                && _doors != null && !IsDoorAnimating(obj.Source.Key)
                && _doors.IsAvailableDoor(obj.Source.Key, _elevation);
        return IsToxicGenerator(obj.Source.Key) || IsLadder(obj) || IsScriptedUse(obj) || IsContainer(obj) || IsFloorPickup(obj) || FriendlyHasSpeech(obj) || FriendlyIsCorpse(obj)
            && _campaign.Current.Items.IsBody(obj.Source.Key) && Lootable(obj.Source) && FriendlyContainsLoot(obj);
    }

    private bool IsLadder(PreviewObject obj) => _campaign != null && obj.Kind == PreviewKind.Scenery && _campaign.IsLadder(obj.Source.Key);
    // KLA-001 slice 28: scenery whose use_p_proc talks (Klamath's bulletin board).
    private bool IsScriptedUse(PreviewObject obj) => _campaign != null && obj.Kind == PreviewKind.Scenery && _campaign.HasScriptedUse(obj.Source.Key);

    private bool FriendlyHasSpeech(PreviewObject obj) => _campaign != null && obj.Kind == PreviewKind.Critter
        && !FriendlyIsCorpse(obj)
        && (_campaign.CurrentMap == 3 && _elevation == 2 && obj.Source.Offset == CameronOffset && _campaign.TempleDeparture == null
                && (_map?.Source.Sha256 == TempleBarrierEffectProposal.MapHash || IsRpu)
            || _campaign.CurrentMap == 4 && _elevation == 0 && FriendlyArroyoElderKey() == obj.Source.Key
            || IsJordan(obj) || _campaign.HasScriptedDialogue(obj.Source.Key)
            || ArroyoNpcCatalog.IsArroyoNpcMap(_campaign.CurrentMap) && _elevation == 0 && ResolveArroyoNpc(obj) != null);

    private IEnumerable<PreviewObject> FriendlyInteractables()
    {
        if (_layout == null) yield break;
        EnsureInteractionCandidateIndices();
        PreviewObject[] objects = _layout.Objects;
        int[] indices = _hlInteractableIndices;
        for (int i = 0; i < indices.Length; i++)
        {
            PreviewObject obj = objects[indices[i]];
            if (FriendlyCanInteract(obj)) yield return obj;
        }
    }

    private void ResetFriendlyInteraction()
    {
        _friendlyHovered = null; _friendlyHoverTime = 0; _friendlyObservedThisHover = false;
        _friendlyGround = null; _friendlyGroundPending = null;
        _friendlyPending = null; _friendlyLookTimes.Clear();
        _friendlySession = _campaign?.SessionToken ?? Guid.Empty;
        _friendlyMap = _campaign?.CurrentMap ?? -1; _friendlyElevation = _elevation;
        _friendlyHoverRayCached = false;
        _friendlyHint?.Hide(); _friendlyIcon?.Hide();
    }

    private bool _friendlyHoverRayCached;
    private Vector2 _lastFriendlyRayScreen;
    private Vector3 _lastFriendlyRayCamPos;
    private float _lastFriendlyRayCamSize;
    private HexNavigation? _lastFriendlyRayNav;
    private PreviewLayout? _lastFriendlyRayLayout;
    private int _lastFriendlyRayGroundCount = -1;

    private void CancelFriendlyInteraction() { _friendlyPending = null; _friendlyGroundPending = null; }

    private void UpdateFriendlyInteraction(double delta)
    {
        if (_campaign?.SessionToken != _friendlySession || _campaign?.CurrentMap != _friendlyMap || _elevation != _friendlyElevation)
            ResetFriendlyInteraction();
        if (InspectorOpen || InCombat) { ResetFriendlyInteraction(); return; }
        CompleteFriendlyApproach();
        CompleteFriendlyGroundApproach();
        UpdateFriendlyHover(GetViewport().GetMousePosition(), delta);
    }

    // Explicit screen coordinates let engine checks exercise the same dwell/state path without moving the OS pointer.
    private void UpdateFriendlyHover(Vector2 screen, double delta)
    {
        bool blocked = _walkMode || InspectorOpen || InCombat || _hud.MouseOverPanelAt(screen);
        FriendlyGroundTarget? ground;
        PreviewObject? hovered;
        Vector3 camPos = _camera.GlobalPosition;
        float camSize = _camera.Size;
        int groundCount = _groundNodes.Count;
        if (blocked)
        {
            ground = null;
            hovered = null;
            _friendlyHoverRayCached = false;
        }
        else if (_friendlyHoverRayCached
            && screen.IsEqualApprox(_lastFriendlyRayScreen)
            && camPos.IsEqualApprox(_lastFriendlyRayCamPos)
            && Mathf.IsEqualApprox(camSize, _lastFriendlyRayCamSize)
            && ReferenceEquals(_lastFriendlyRayNav, _navigation)
            && ReferenceEquals(_lastFriendlyRayLayout, _layout)
            && _lastFriendlyRayGroundCount == groundCount
            && (_friendlyHovered == null || (_friendlyHovered.Kind != PreviewKind.Critter && (_friendlyHovered.Kind != PreviewKind.Door || !IsDoorAnimating(_friendlyHovered.Source.Key)))))
        {
            ground = _friendlyGround;
            hovered = _friendlyHovered;
        }
        else
        {
            ground = FriendlyGroundAtScreen(screen);
            hovered = ground != null ? null : InteractionObjectAtScreen(screen);
            _friendlyHoverRayCached = true;
            _lastFriendlyRayScreen = screen;
            _lastFriendlyRayCamPos = camPos;
            _lastFriendlyRayCamSize = camSize;
            _lastFriendlyRayNav = _navigation;
            _lastFriendlyRayLayout = _layout;
            _lastFriendlyRayGroundCount = groundCount;
        }
        if (hovered?.Source.Key != _friendlyHovered?.Source.Key || ground?.Identity != _friendlyGround?.Identity)
        {
            _friendlyHovered = hovered; _friendlyGround = ground; _friendlyHoverTime = 0; _friendlyObservedThisHover = false;
        }
        if (hovered != null || ground != null)
        {
            _friendlyHoverTime += Math.Max(0, delta);
            if (_friendlyHoverTime >= FriendlyHoverDelay && !_friendlyObservedThisHover)
            { if (hovered != null) ObserveFriendlyObject(hovered); else ObserveFriendlyGround(ground!); _friendlyObservedThisHover = true; }
        }
        RefreshFriendlyHint(screen);
    }

    private void RefreshFriendlyHint(Vector2 screen)
    {
        string text = FriendlyInteractionHint;
        if (text.Length == 0) { _friendlyHint?.Hide(); _friendlyIcon?.Hide(); return; }
        if (_friendlyHint == null)
        {
            _friendlyHint = new Label { Name = "FriendlyInteractionHint", MouseFilter = Control.MouseFilterEnum.Ignore,
                ZIndex = 150, Modulate = new Color("e4d4a3"), TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
            ClassicUiFonts.Apply(_friendlyHint, 101);
            _friendlyHint.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0, 0, 0, .8f),
                ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 4, ContentMarginBottom = 4 });
            _hud.AddChild(_friendlyHint);
            _friendlyIcon = new TextureRect { Name = "FriendlyInteractionIcon", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 150, Size = new(44, 44) };
            _hud.AddChild(_friendlyIcon);
        }
        _friendlyHint.Text = text;
        Vector2 bounds = GetViewport().GetVisibleRect().Size;
        if (TargetingWorldObject)
        {
            _friendlyIcon?.Hide();
            _friendlyHint.Position = new(Math.Clamp(screen.X + 22, 0, Math.Max(0, bounds.X - 240)),
                Math.Clamp(screen.Y + 18, 0, Math.Max(0, bounds.Y - 40)));
            _friendlyHint.Show();
            return;
        }
        string iconId = "vanilla:art/intrface/" + (_friendlyHovered != null && FriendlyHasSpeech(_friendlyHovered) ? "talkn" : "usegetn");
        _friendlyIcon!.Texture = ClassicInterfaceAssets.GetAsset(iconId).Texture; _friendlyIcon.SetMeta("asset_id", iconId);
        _friendlyIcon.Position = new(Math.Clamp(screen.X + 20, 0, Math.Max(0, bounds.X - 270)),
            Math.Clamp(screen.Y + 18, 0, Math.Max(0, bounds.Y - 54)));
        _friendlyHint.Position = _friendlyIcon.Position + new Vector2(48, 10);
        _friendlyHint.Show(); _friendlyIcon.Show();
    }

    private void ObserveFriendlyObject(PreviewObject obj)
    {
        // Structural tiles and invisible script markers provide no useful exploration information.
        if (obj.Kind is PreviewKind.Wall or PreviewKind.Marker or PreviewKind.Exit || EntityPresentation.IsBlockingProxy(obj.Source)) return;
        string? name = OriginalText(obj.Source)?.Name;
        if (string.IsNullOrWhiteSpace(name)) return;
        string identity = obj.Source.Key + (FriendlyIsCorpse(obj) ? ":body" : "");
        ulong now = Time.GetTicksMsec();
        if (_friendlyLookTimes.TryGetValue(identity, out ulong previous) && now - previous < 4000) return;
        if (_friendlyLookTimes.Count > 128) _friendlyLookTimes.Clear();
        _friendlyLookTimes[identity] = now;
        bool body = FriendlyIsCorpse(obj);
        _hud.Modular.AppendLog("look", body ? $"Você vê os restos de {name}." : $"Você vê {name}.");
    }

    private bool TryFriendlyClick(Vector2 screen)
    {
        if (_walkMode || InCombat || InspectorOpen || _hud.MouseOverPanelAt(screen)) return false;
        if (_pendingToolUse is { } tool) return TryToxicToolClick(screen, tool);
        if (_pendingSkillUse.HasValue) return TrySkilldexTargetClick(screen);
        if (FriendlyGroundAtScreen(screen) is { } ground)
        {
            bool groundReady = FriendlyHandReady && _friendlyGround?.Identity == ground.Identity;
            if (groundReady && _walker?.Moving == true && _friendlyGroundPending?.Target.Identity == ground.Identity) return true;
            CancelFriendlyInteraction(); ObserveFriendlyGround(ground);
            if (groundReady) BeginFriendlyGroundInteraction(ground);
            return true;
        }
        var obj = InteractionObjectAtScreen(screen);
        if (obj == null) { CancelFriendlyInteraction(); Pick(screen); return true; }
        if (obj.Kind == PreviewKind.Exit && VisibleObject(obj)
            && _campaign?.PreviewExitAt(_elevation, obj.Source.Header.Tile).Status is ExitStatus.Ready or ExitStatus.ExternalMap or ExitStatus.WorldMap)
        {
            CancelFriendlyInteraction();
            SelectObject(obj);
            RequestWalk(obj.Source.Header.Tile);
            return true;
        }
        bool ready = FriendlyHandReady && _friendlyHovered?.Source.Key == obj.Source.Key;
        if (ready && _walker?.Moving == true && _friendlyPending?.Key == obj.Source.Key) return true;
        CancelFriendlyInteraction();
        SelectObject(obj); ObserveFriendlyObject(obj);
        if (!ready || !FriendlyCanInteract(obj))
        {
            if (FriendlyIsCorpse(obj) && !FriendlyContainsLoot(obj))
            {
                string corpseName = OriginalText(obj.Source)?.Name ?? "Corpo";
                NavigationStatus($"{ShortName(corpseName)} · corpo sem itens para recolher.");
            }
            return true;
        }
        BeginFriendlyInteraction(obj);
        return true;
    }

    private bool TrySkilldexTargetClick(Vector2 screen)
    {
        if (_campaign == null || _walker == null || _navigation == null) { CancelSkilldexTargeting(); return true; }
        if (_pendingSkillUse == CharacterSkill.Repair) return TryRepairTargetClick(screen);
        if (_pendingSkillUse is CharacterSkill.Science or CharacterSkill.Steal) return TryScriptedSkillClick(screen, _pendingSkillUse.Value);
        if (FriendlyGroundAtScreen(screen) != null)
        {
            CancelSkilldexTargeting();
            _hud.Navigation(_walker != null, _walkMode, "Este item no chão não possui fechadura para arrombar.");
            _hud.Modular.AppendLog("exploration", "Este item no chão não possui fechadura para arrombar.", repeat: true);
            return true;
        }
        var obj = InteractionObjectAtScreen(screen);
        if (obj == null)
        {
            _hud.Navigation(_walker != null, _walkMode, "Clique em uma porta trancada para usar Arrombar · botão direito ou Esc cancela.");
            _hud.Modular.AppendLog("exploration", "Clique em um objeto trancado para usar Arrombar.", repeat: true);
            return true;
        }
        CancelSkilldexTargeting();
        CancelFriendlyInteraction();
        SelectObject(obj); ObserveFriendlyObject(obj);
        if (obj.Kind != PreviewKind.Door)
        {
            _hud.Navigation(_walker != null, _walkMode, "Este objeto não possui fechadura para arrombar.");
            _hud.Modular.AppendLog("exploration", "Este objeto não possui fechadura para arrombar.", repeat: true);
            return true;
        }
        DoorUseStatus status = LockpickStatus(obj.Source.Key);
        if (status != DoorUseStatus.Ready && status != DoorUseStatus.TooFar)
        { UseLockpick(obj.Source.Key); return true; }
        BeginFriendlyInteraction(obj, CharacterSkill.Lockpick);
        return true;
    }

    private bool TryRepairTargetClick(Vector2 screen)
    {
        bool ground = FriendlyGroundAtScreen(screen) != null;
        var target = ground ? null : InteractionObjectAtScreen(screen);
        if (target == null && !ground)
        {
            _hud.Navigation(_walker != null, _walkMode, "Clique em um objeto para usar Reparos · botão direito ou Esc cancela.");
            return true;
        }
        CancelSkilldexTargeting(); CancelFriendlyInteraction();
        if (target == null || !SkillTargetSupported(target, CharacterSkill.Repair))
        {
            _hud.Navigation(_walker != null, _walkMode, "Nada para reparar aqui.");
            _hud.Modular.AppendLog("exploration", "Nada para reparar aqui.", repeat: true);
            return true;
        }
        SelectObject(target); ObserveFriendlyObject(target);
        BeginFriendlyInteraction(target, CharacterSkill.Repair);
        return true;
    }

    private bool FriendlyUsable(PreviewObject obj, int? skill, CarriedItem? tool) => tool != null
        ? IsToxicToolTarget(obj, tool)
        : FriendlyCanInteract(obj) || skill.HasValue && SkillTargetSupported(obj, skill.Value) && VisibleObject(obj);

    private void BeginFriendlyInteraction(PreviewObject obj, int? skill = null, CarriedItem? tool = null)
    {
        if (_campaign == null || _walker == null || _navigation == null || InCombat || InspectorOpen) return;
        if (_walker.Moving)
        {
            StopWalking();
            if (_walker.Moving)
            { _friendlyPending = new(_campaign.SessionToken, _campaign.CurrentMap, _elevation, obj.Source.Key, -1, AfterStop: true, Skill: skill, Tool: tool); return; }
        }
        RebuildWalkerNavigation();
        int? destination = obj.Kind == PreviewKind.Door
            ? (skill == CharacterSkill.Lockpick ? LockpickStatus(obj.Source.Key) : DoorStatus(obj.Source.Key)) == DoorUseStatus.TooFar
                ? ClosestDoorApproach(obj, _navigation.ReachableFrom(_walker.CurrentHex), _navigation) : _walker.CurrentHex
            : tool != null || IsToxicGenerator(obj.Source.Key) || IsLadder(obj) || IsScriptedUse(obj) || FriendlyHasSpeech(obj) || skill is CharacterSkill.Repair or CharacterSkill.Science or CharacterSkill.Steal
                ? FriendlyTalkApproach(obj) : ContainerApproach(obj.Source);
        if (!destination.HasValue) { NavigationStatus("Não há caminho até esse objeto."); return; }
        if (destination.Value == _walker.CurrentHex) { ExecuteFriendlyInteraction(obj, skill, tool); return; }
        var route = RequestWalk(destination.Value);
        if (route.Status != RouteStatus.Ready) return;
        _friendlyPending = new(_campaign.SessionToken, _campaign.CurrentMap, _elevation, obj.Source.Key, destination.Value, Skill: skill, Tool: tool);
    }

    private void CompleteFriendlyApproach()
    {
        if (_friendlyPending is not { } pending || _campaign == null || _walker == null) return;
        if (pending.Session != _campaign.SessionToken || pending.Map != _campaign.CurrentMap || pending.Elevation != _elevation
            || InCombat || InspectorOpen || _walkMode || _walker.StopRequested && !pending.AfterStop)
        { CancelFriendlyInteraction(); return; }
        if (_walker.Moving) return;
        var obj = _layout?.Objects.FirstOrDefault(o => o.Source.Key == pending.Key);
        if (pending.AfterStop)
        {
            CancelFriendlyInteraction();
            if (obj != null && FriendlyUsable(obj, pending.Skill, pending.Tool)) BeginFriendlyInteraction(obj, pending.Skill, pending.Tool);
            return;
        }
        if (obj?.Kind == PreviewKind.Door && IsDoorAnimating(obj.Source.Key)) return;
        CancelFriendlyInteraction();
        if (_walker.CurrentHex != pending.TargetHex || obj == null || !FriendlyUsable(obj, pending.Skill, pending.Tool)) return;
        ExecuteFriendlyInteraction(obj, pending.Skill, pending.Tool);
    }

    private void ExecuteFriendlyInteraction(PreviewObject obj, int? skill = null, CarriedItem? tool = null)
    {
        if (_campaign == null || _walker?.Moving != false || !FriendlyUsable(obj, skill, tool) || InCombat || InspectorOpen) return;
        SelectObject(obj);
        if (tool != null) { if (_campaign.AcceptsItemUse(obj.Source.Key)) UseItemOnScenery(obj, tool); else UseToxicToolOn(obj, tool); return; }
        if (skill == CharacterSkill.Repair) { UseRepairOn(obj); return; }
        if (skill == CharacterSkill.Science) { UseScienceOn(obj); return; }
        if (skill == CharacterSkill.Steal) { OpenStealWindow(obj); return; }
        if (IsToxicGenerator(obj.Source.Key)) { ShowToxicMachineMessage(_campaign.ToxicElevatorPowered ? 201 : 200, "", 0); return; }
        if (obj.Kind == PreviewKind.Door)
        {
            if (skill == CharacterSkill.Lockpick) UseLockpick(obj.Source.Key);
            else if (!IsDoorAnimating(obj.Source.Key)) UseDoor(obj.Source.Key);
        }
        else if (IsLadder(obj)) UseLadder(obj.Source.Key);
        else if (IsScriptedUse(obj))
        {
            if (_campaign.BeginScriptUse(obj.Source.Key, false) is { } notices) OpenScriptDialogue(obj, notices);
            else NavigationStatus("Não é possível usar isto agora.");
        }
        else if (FriendlyHasSpeech(obj))
        {
            // The NPC's own INT first (Jordan, Feargus and the villagers too, AI audit 02/12/2026); the ported talks below
            // stay for data whose copies are not the audited ones.
            if (_campaign.HasScriptedDialogue(obj.Source.Key)) OpenScriptDialogue(obj);
            else if (IsJordan(obj)) OpenJordanDialogue();
            else if (TryFloatFeargusTalk(obj)) return;
            else if (TryFloatHostileArroyoTalk(obj)) return;
            else if (_campaign.CurrentMap == 4 && ArroyoElderSource.Match(_campaign.Current.Map)?.Key == obj.Source.Key) OpenElderConsultation();
            else if (ArroyoNpcCatalog.IsArroyoNpcMap(_campaign.CurrentMap) && ResolveArroyoNpc(obj) != null) OpenNpcDialogue(obj);
            else OpenSpeechConsultation();
        }
        else OpenLoot();
    }

    private int? FriendlyTalkApproach(PreviewObject obj)
    {
        if (_walker == null || _navigation == null) return null;
        if (!_walker.Moving) RebuildWalkerNavigation();
        if (FalloutGrid.Distance(_walker.CurrentHex, obj.Source.Header.Tile) == 1) return _walker.CurrentHex;
        var reach = _navigation.ReachableFrom(_walker.CurrentHex);
        return Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(obj.Source.Header.Tile, d))
            .Where(t => t.HasValue && reach.Distance(t.Value) >= 0 && !_navigation.IsExit(t.Value) && !_navigation.IsHazard(t.Value))
            .OrderBy(t => reach.Distance(t!.Value)).ThenBy(t => t).FirstOrDefault();
    }
}
