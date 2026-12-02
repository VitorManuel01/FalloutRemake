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
/// First playable fight (roadmap COM-004): exploration hands over to a CombatSession when a Giant Ant notices the
/// actor. Rules stay in Runtime.Combat; this layer only feeds clicks, shows the preview and mirrors the events.
/// The outcome lives in WorldSession and is saved by the checkpoint (v10+); saving waits only while a fight is open.
/// H takes a carried Healing Powder for 4 AP (CE inventory access); the powder is used up when the won fight is applied.
/// </summary>
public partial class TemplePreview
{
    private CombatSession? _combat;
    private CombatWeapon _combatWeapon = CombatWeapon.Unarmed();
    private bool _combatEncounters = true;
    private ulong? _combatSeed;
    private bool _manualTargetMode;
    private long _combatGameTime;
    // data/ai.txt, read with the map: every world the preview builds or restores gives its creatures their packets.
    private IReadOnlyDictionary<int, AiPacket>? _aiPackets;
    private double _combatAiTimer;
    private int _encounterCheckedHex = -1;
    private string _combatHoverKey = "";
    private const double EnemyTurnDelay = .45, StepSeconds = .32, LungeSeconds = .11;
    private ulong _combatBusyUntil;
    private bool _finishAfterPresentation;
    // Keeps the HUD and Initiative Bar anchored on the animating enemy turn until its walk/attack clip finishes.
    private string? _presentingTurnActorId;
    private int _presentingTurnRound;
    private string[]? _presentingTurnOrder;
    private int _lastLoggedCombatRound;
    private string? _lastLoggedTurnActorId;
    private readonly Dictionary<Node3D, Tween> _combatTweens = new();
    // Automated checks resolve visuals instantly so positions are exact on the same frame.
    private bool _forceCombatAnimation;
    private bool AnimateCombat => _forceCombatAnimation || !_checkingNavigation && !_test;
    private bool InCombat => _combat != null;
    private bool _undoHudInputBlocked;
    private bool UndoMoveInputBlocked => CombatAnimationBlocksInput || _calledShot?.Visible == true || _travel == null || InspectorOpen;

    // The carried weapon keeps its original prototype name; bare hands otherwise (WorldSession.PlayerWeapon).
    private CombatWeapon NamedWeapon(CombatWeapon weapon)
    {
        if (weapon.Pid is not int pid) return weapon;
        CarriedItem? item = _campaign?.Carried.FirstOrDefault(i => i.Source.Header.Pid == pid);
        string mode = (weapon.Throws ? " (arremesso)" : weapon.Burst ? " (rajada)" : "") + (weapon.UsesAmmo ? $" {weapon.Rounds}/{weapon.AmmoCapacity}" : "");
        if (item != null && OriginalText(item.Source)?.Name is { } name) return weapon with { Name = ShortName(name) + mode };
        // A weapon not in the carried list (the debug arsenal, a merchant's) is named from its PRO, never "PID n".
        return WeaponPrototypeName(pid) is { } protoName ? weapon with { Name = ShortName(protoName) + mode } : weapon with { Name = weapon.Name + mode };
    }

    private PrototypeCatalog? _weaponNameCatalog;
    private string? WeaponPrototypeName(int pid)
    {
        if (_directory == null || _objectText == null) return null;
        try
        {
            _weaponNameCatalog ??= new PrototypeCatalog(new ResourceCatalog(GetOrLoadGameData(_directory).Read));
            return _objectText.Resolve(_weaponNameCatalog.Get(pid))?.Name;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or KeyNotFoundException) { return null; }
    }

    private bool CombatRefuses(string action)
    {
        if (!InCombat) return false;
        NavigationStatus($"Em combate · {action} indisponível até o fim da luta.");
        return true;
    }

    private void UpdateCombat(double delta)
    {
        if (_combat != null && _undoHudInputBlocked != UndoMoveInputBlocked) RefreshUndoMoveHud();
        if (_finishAfterPresentation)
        {
            if (!CombatAnimationBlocksInput && _playerRig?.Pistol?.ShotPending != true
                && !_creatureModels.Values.Any(rig => rig.Pistol?.ShotPending == true)) FinishCombat();
            return;
        }
        // This opt-in QA drives hover/clicks itself; desktop pointer position must not change its captures.
        if (_coverHudTest || _coverWallCampaignTest || _combatTargetTest || _movementUndoTest || _overwatchHudTest) return;
        if (_combat == null) { CheckEncounter(); return; }
        if (Time.GetTicksMsec() < _combatBusyUntil || _presentationQueue.Count > 0) return;
        if (_presentingTurnActorId != null)
        {
            _presentingTurnActorId = null;
            _presentingTurnRound = 0;
            _presentingTurnOrder = null;
            RefreshCombatView();
        }
        CompleteCombatGroundPickup();
        // CMP-001: the dude's and his party's turns wait for the player; everyone else's is the AI's.
        if (_combat.Active is { PlayerControlled: false })
        {
            _combatAiTimer += delta;
            if (_combatAiTimer >= ScaledEnemyTurnDelay) { _combatAiTimer = 0; RunEnemyTurn(); }
        }
        else CombatHoverAtScreen(GetViewport().GetMousePosition());
    }

    private void CheckEncounter()
    {
        if (!_combatEncounters || _campaign == null || _walker == null || _travel == null || _elevation != _travel.Location.Elevation || InspectorOpen) return;
        if (_explosionFightPending)
        {
            if (!InCombat && _walker.Moving) { _walker.RequestStop(); if (_walker.Moving) return; }
            _explosionFightPending = false;
            if (_campaign.ExplosionEncounter() is { } provoked) { _encounterCheckedHex = _walker.CurrentHex; StartCombat(provoked); return; }
        }
        int hex = _walker.CurrentHex;
        if (hex == _encounterCheckedHex && !_walker.Moving) return;
        if (_walker.Moving && hex == _encounterCheckedHex) return;
        _encounterCheckedHex = hex;
        CombatEncounter? encounter = _campaign.FindEncounter(_campaign.Location);
        if (encounter == null) return;
        // Finish the step in progress, then fight from a whole hex.
        if (_walker.Moving) _walker.RequestStop();
        if (_walker.Moving) { _encounterCheckedHex = -1; return; }
        StartCombat(encounter);
    }

    private void StartCombat(CombatEncounter encounter, bool manual = false)
    {
        _manualTargetMode = false;
        CancelSkilldexTargeting(); ClearRouteHover(); ClearRouteVisual(); ClearSelection();
        _combatWeapon = NamedWeapon(_campaign!.PlayerWeapon());
        _combat = _campaign.BeginCombat(encounter, _combatWeapon, new SeededCombatRandom(_combatSeed ?? (ulong)DateTime.UtcNow.Ticks));
        AttachThrownClassifier(_combat);
        _combatGameTime = _combat.GameTime;
        OpenCombatView(manual
            ? $"Modo de combate ativo ({_combatWeapon.Name}) · selecione um alvo para atacar ou use CMBT / Enter para sair do combate"
            : $"{CombatName(encounter.InitiatorKey)} percebeu você · combate iniciado");
        // Authentic RPU actemvil.int Node013: Cameron shouts his hostile line when initiating non-duel combat.
        if (!manual && _layout?.Objects.FirstOrDefault(o => o.Source.Key == encounter.InitiatorKey) is { } initObj
            && (initObj.Source.Header.Pid == CameronPid || ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(initObj.Source)) == "actemvil"))
            ShowCameronFloat(160, encounter.InitiatorKey);
    }

    internal void AttachThrownClassifier(CombatSession? session)
    {
        if (session == null) return;
        Func<HexBlocker, ThrownImpactKind>? inner = session.ThrownObstacleClassifier;
        session.ThrownObstacleClassifier = blocker =>
        {
            if (blocker.IsDoor) return ThrownImpactKind.ThinMetalWall;
            if (_layout?.Objects.FirstOrDefault(o => o.Source.Key == blocker.Key)?.Source is { } source)
            {
                if (PipePids.Contains(source.Header.Pid)) return ThrownImpactKind.ThinMetalWall;
                if (source.Header.Pid == SealedWallPid) return ThrownImpactKind.ThickStoneWall;
                if (blocker.FidType == 3)
                {
                    string art = ArtName("art/walls/walls.lst", source.Header.Fid & 0xFFF);
                    if (TempleArchitecture.ArtShape(art) is WallArtShape.ArchHalfX or WallArtShape.ArchHalfZ
                        || art.Contains("metal", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("iron", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("fence", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("grate", StringComparison.OrdinalIgnoreCase))
                        return ThrownImpactKind.ThinMetalWall;
                    return ThrownImpactKind.ThickStoneWall;
                }
                if (blocker.FidType == 2)
                {
                    string art = ArtName("art/scenery/scenery.lst", source.Header.Fid & 0xFFF);
                    if (art.Contains("pipe", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("metal", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("grate", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("door", StringComparison.OrdinalIgnoreCase))
                        return ThrownImpactKind.ThinMetalWall;
                    if (art.Contains("rock", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("stone", StringComparison.OrdinalIgnoreCase)
                        || art.Contains("boulder", StringComparison.OrdinalIgnoreCase))
                        return ThrownImpactKind.ThickStoneWall;
                }
            }
            return inner?.Invoke(blocker) ?? (blocker.FidType == 3 ? ThrownImpactKind.ThickStoneWall : ThrownImpactKind.SceneryObstacle);
        };
    }

    private void StartManualCombat()
    {
        if (_campaign == null || InspectorOpen || PlayerReloadAnimating) return;
        if (InCombat)
        {
            if (CombatAnimationBlocksInput) return;
            if (_combat!.Active is not { PlayerControlled: true } actor) { NavigationStatus("Aguarde: é o turno da criatura."); return; }
            _walkMode = false;
            CombatHoverAtScreen(GetViewport().GetMousePosition());
            RefreshWorldCursor();
            NavigationStatus($"Seleção de alvo ativa ({ActorWeaponName(actor)}) · clique em um alvo para atacar ou em CMBT / Enter para sair do combate.");
            return;
        }
        if (_walker?.Moving == true) _walker.RequestStop();
        if (_walker?.Moving == true) { NavigationStatus("Pare de andar para iniciar o combate."); return; }
        if (_campaign.FindManualEncounter(_campaign.Location) is { } encounter)
        {
            StartCombat(encounter, manual: true);
            CombatHoverAtScreen(GetViewport().GetMousePosition());
            RefreshWorldCursor();
            return;
        }
        _manualTargetMode = true;
        _walkMode = false; SetPlayerRunning(false); CancelFriendlyInteraction(); CancelSkilldexTargeting();
        ClearRouteHover(); ClearRouteVisual(); ClearSelection();
        UpdatePlayerSpear();
        if (AnimateCombat) PlaySfx(CombatSfxResolver.CombatStart);
        RefreshModularHud(); RefreshWorldCursor();
        NavigationStatus($"Modo de combate ativo ({HandBlowName(_campaign.ActiveHand)}) · use CMBT / Enter para sair do combate.");
    }

    // HUD and the first status line of a fight opened by an encounter or by Cameron's challenge.
    private void OpenCombatView(string message)
    {
        ApplyDebugCheats();
        _walkMode = false; SetPlayerRunning(false); CancelFriendlyInteraction(); CancelSkilldexTargeting();
        if (_navigationOverlay != null) _navigationOverlay.Hide();
        _combatAiTimer = 0; _combatHoverKey = ""; _combatBusyUntil = 0; KillCombatTweens(); _combatGroundPending = null; _combatGroundHover = false;
        _presentingTurnActorId = null; _presentingTurnRound = 0; _presentingTurnOrder = null;
        _lastLoggedCombatRound = _combat?.Turn.Round ?? 1;
        _lastLoggedTurnActorId = _combat?.Turn.ActiveId;
        ResetCombatAimAndLunge(_playerRig);
        foreach (ActorRig rig in _creatureModels.Values) ResetCombatAimAndLunge(rig);
        ClearCombatTargetPresentation();
        if (_layout != null)
            foreach (CombatantState ally in _combat!.Combatants.Where(c => c.PartyMember && c.Pid == KlamathSulik.Pid))
            {
                _critterRunPlayback.Remove(ally.Id);
                if (_bodies.TryGetValue(ally.Id, out var body))
                    body.Position = Point(FalloutGrid.HexCenter(ally.Hex) - _layout.Origin, Dimensions(PreviewKind.Critter).Y / 2);
            }
        if (_combat!.Combatants.FirstOrDefault(IsSmileyCombatant) is { } smiley)
        {
            _critterRunPlayback.Remove(smiley.Id);
            ProjectSmileyCombatPose(smiley.Id);
            RestoreCombatPose(smiley);
        }
        UpdatePlayerSpear();
        if (AnimateCombat) PlaySfx(CombatSfxResolver.CombatStart);
        RefreshCombatView();
        NavigationStatus(message);
        GD.Print($"COMBAT_STARTED: {string.Join(",", _combat!.Turn.Order)} at hex {_campaign!.Location.Hex}");
    }

    private string CombatName(string id)
    {
        if (id == "player") return "Você";
        // A fight that names its combatant (Cameron, whose PRO is called Dumar) keeps that name; encounters use the PRO text.
        if (_combat?.Combatants.FirstOrDefault(c => c.Id == id) is { } named && !named.Name.StartsWith("PID ", StringComparison.Ordinal)) return named.Name;
        PreviewObject? obj = _layout?.Objects.FirstOrDefault(o => o.Source.Key == id);
        return obj != null && OriginalText(obj.Source)?.Name is { } name ? ShortName(name) : "Criatura";
    }

    private static string Refusal(CombatActionStatus status) => status switch
    {
        CombatActionStatus.NotEnoughActionPoints => "AP insuficientes", CombatActionStatus.OutOfRange => "fora de alcance",
        CombatActionStatus.Unreachable => "sem caminho livre", CombatActionStatus.NotActive => "não é o seu turno",
        CombatActionStatus.AlreadyThere => "você já está aqui", CombatActionStatus.CombatOver => "o combate terminou",
        CombatActionStatus.UndoUnavailable => "Nenhum movimento pode ser desfeito neste turno.",
        CombatActionStatus.OtherElevation => "outra elevação", CombatActionStatus.NoItem => "sem Healing Powder na bolsa",
        CombatActionStatus.EnemiesAware => "inimigos ainda percebem você",
        CombatActionStatus.ArmCrippled => "braço aleijado não segura a arma",
        CombatActionStatus.CannotAim => "este golpe não pode ser mirado",
        CombatActionStatus.AimBlocked => "a linha de tiro está bloqueada",
        CombatActionStatus.NoAmmo => "a arma está sem munição", CombatActionStatus.AlreadyLoaded => "a arma já está carregada", _ => "alvo inválido"
    };

    // CE combat results in the HUD's words; the critical tables only ever produce these on the torso.
    private static string Conditions(DamageFlags flags)
    {
        var words = new List<string>();
        if ((flags & DamageFlags.Dead) != 0) words.Add("morte instantânea");
        if ((flags & DamageFlags.KnockedOut) != 0) words.Add("nocauteado");
        else if ((flags & DamageFlags.KnockedDown) != 0) words.Add("caído");
        if ((flags & DamageFlags.LoseTurn) != 0) words.Add("perde o turno");
        if ((flags & DamageFlags.LoseAmmo) != 0) words.Add("perde a munição");
        if ((flags & DamageFlags.CrippledLegs) == DamageFlags.CrippledLegs) words.Add("pernas aleijadas");
        else if ((flags & DamageFlags.CrippledLegs) != 0) words.Add("perna aleijada");
        if ((flags & DamageFlags.CrippledArms) == DamageFlags.CrippledArms) words.Add("braços aleijados");
        else if ((flags & DamageFlags.CrippledArms) != 0) words.Add("braço aleijado");
        if ((flags & DamageFlags.Blind) != 0) words.Add("cego");
        if ((flags & DamageFlags.HitSelf) != 0) words.Add("acerta a si mesmo");
        return string.Join(", ", words);
    }
    // A creature's called shot names its target location; the plain blow (torso or uncalled) says nothing.
    // The player's plain blow is Uncalled, so a torso it names was aimed; a critter's plain blow names the torso.
    private static string Aimed(HitLocation location, bool player = false) => location switch
    {
        HitLocation.Torso when player => " mirando o tronco",
        HitLocation.Head => " mirando a cabeça", HitLocation.LeftArm => " mirando o braço esquerdo", HitLocation.RightArm => " mirando o braço direito",
        HitLocation.RightLeg => " mirando a perna direita", HitLocation.LeftLeg => " mirando a perna esquerda", HitLocation.Eyes => " mirando os olhos",
        HitLocation.Groin => " mirando a virilha", _ => ""
    };
    private static string Multiplier(int multiplier) => multiplier % 2 == 0 ? $"×{multiplier / 2}" : $"×{multiplier / 2},5";

    private bool IsPlayerAimedActive() =>
        _campaign != null && _combat?.Active is { IsPlayer: true } player
        && _campaign.UsesAimedMode(player.RightHandActive ? Hand.Right : Hand.Left)
        && CombatSession.CanAim(player);

    private bool IsSmileyCombatant(CombatantState combatant) => combatant.Pid == KlamathSmiley.Pid
        && _campaign?.IsSmileyCombatant(_campaign.CurrentMap, combatant.Id) == true;

    private bool IsSmileyCombatAlly(CombatantState fighter) => IsSmileyCombatant(fighter) && fighter.Team == _combat?.Get("player").Team;

    private void ProjectSmileyCombatPose(string key)
    {
        if (_campaign?.WalkingEscortActor(key) is { } projection) ProjectWalkingActor(projection);
    }

    // Screen proximity along the critter's full body height rather than a physics ray:
    // tall kit walls must not swallow a click on a creature behind them, and clicking head/chest hits human NPCs cleanly.
    private CombatantState? EnemyAtScreen(Vector2 screen) => _combat?.Combatants
        .Where(c => !c.DudeParty && !IsSmileyCombatAlly(c) && c.Alive && _bodies.ContainsKey(c.Id))
        .Select(c => (Foe: c, Distance: EnemyScreenDistance(c, _bodies[c.Id], screen)))
        .Where(p => p.Distance <= 40).OrderBy(p => p.Distance).Select(p => p.Foe).FirstOrDefault();

    private float EnemyScreenDistance(CombatantState foe, StaticBody3D body, Vector2 screen)
    {
        float floorOffset = body.Position.Y;
        float height = foe.Pid is int pid ? CritterHeight(pid) : Dimensions(PreviewKind.Critter).Y;
        Vector3 bottomWorld = body.GlobalPosition + new Vector3(0, 0.15f - floorOffset, 0);
        Vector3 topWorld = body.GlobalPosition + new Vector3(0, height - floorOffset, 0);
        if (_camera.IsPositionBehind(bottomWorld) || _camera.IsPositionBehind(topWorld)) return float.PositiveInfinity;
        Vector2 a = _camera.UnprojectPosition(bottomWorld);
        Vector2 b = _camera.UnprojectPosition(topWorld);
        Vector2 ab = b - a;
        float lenSq = ab.LengthSquared();
        float t = lenSq < 1e-4f ? 0f : Mathf.Clamp((screen - a).Dot(ab) / lenSq, 0f, 1f);
        return screen.DistanceTo(a + ab * t);
    }

    /// <summary>What the active player-controlled combatant strikes with: the dude's named weapon, or a party member's own blow.</summary>
    private string ActorWeaponName(CombatantState actor) => actor.IsPlayer ? _combatWeapon.Name : $"{CombatName(actor.Id)} ({actor.Weapon.Name})";

    /// <summary>A refusal on a party member's turn names whose turn it is: inventory, hands, aim, undo and leaving are the dude's.</summary>
    private string NotDudeTurn() => _combat?.Active is { PartyMember: true } ally
        ? $"Turno de {CombatName(ally.Id)}: essa ação é só do Escolhido." : "Aguarde: é o turno da criatura.";

    private string AttackSummary(CombatActionPreview preview, CombatantState target, CombatantState actor) =>
        $"{ActorWeaponName(actor)} → {CombatName(target.Id)}: {preview.ToHit!.Chance}% de acerto · dano {preview.Damage!.MinDamage}–{preview.Damage.MaxDamage} · {preview.ActionPointCost} AP"
        + (preview.ToHit.StrengthPenalty > 0 ? $" · Força insuficiente −{preview.ToHit.StrengthPenalty}%" : "")
        + (preview.ToHit.OneHanderModifier != 0 ? $" · One Hander {preview.ToHit.OneHanderModifier:+0;−0}%" : "")
        + CoverSummary(preview.ToHit)
        + (preview.Status == CombatActionStatus.Ready ? "" : $" · {Refusal(preview.Status)}");

    private void CombatHoverAtScreen(Vector2 screen)
    {
        if (_combat?.Active is not { PlayerControlled: true } player || _hud.MouseOverPanelAt(screen) || InspectorOpen || CombatAnimationBlocksInput)
        { SetHexCursor(null, CursorReady, false); SetCombatHoverTarget(null, screen); _combatHoverKey = ""; _combatGroundHover = false; return; }
        string key; string text;
        _combatGroundHover = false;
        if (!_walkMode && EnemyAtScreen(screen) is { } foe)
        {
            SetHexCursor(null, CursorReady, false);
            SetCombatHoverTarget(foe.Id, screen);
            bool aimed = IsPlayerAimedActive();
            key = "attack:" + foe.Id + ":" + player.ActionPoints + ":" + player.Hex + ":" + (aimed ? "aim" : "std");
            if (key == _combatHoverKey) return;
            CombatActionPreview attack = _combat.Preview(CombatActionProposal.Attack(player.Id, foe.Id, aimed ? HitLocation.Torso : HitLocation.Uncalled));
            RefreshCombatCoverIndicators(hoveredTargetId: foe.Id);
            bool readyToYield = foe.YieldsBelowHalf && foe.HitPoints < foe.Stats.MaxHitPoints / 2;
            Color chanceColor = readyToYield ? new Color("ffd166")
                : attack.ToHit!.Chance >= 70 ? new Color("66ee55")
                : attack.ToHit.Chance >= 45 ? new Color("ffe169") : new Color("f47264");
            string badgeHeadline = $"{CombatName(foe.Id)} · {attack.ToHit!.Chance}% · {attack.ActionPointCost} AP{(aimed ? " (VATS)" : "")}";
            string badgeDetails = $"HP {foe.HitPoints}/{foe.Stats.MaxHitPoints} · Dano {attack.Damage!.MinDamage}–{attack.Damage.MaxDamage}"
                + (readyToYield ? " · Espaço: rende-se" : "")
                + (attack.ToHit.CoverPenalty > 0 ? $" · Cob. −{attack.ToHit.CoverPenalty}%" : "")
                + (attack.ToHit.ProneTarget > 0 ? " · Caído +40%" : "")
                + (attack.Status != CombatActionStatus.Ready ? $" · {Refusal(attack.Status)}" : "");
            _combatTargets.SetReticleBadge(badgeHeadline, badgeDetails, chanceColor);
            text = AttackSummary(attack, foe, player)
                + $"\nAcerto: perícia {attack.ToHit!.Skill} − AC {attack.ToHit.TargetArmorClass}{(attack.ToHit.DistanceModifier != 0 ? $" {attack.ToHit.DistanceModifier:+0;−0} distância" : "")}{(attack.ToHit.StrengthPenalty > 0 ? $" − {attack.ToHit.StrengthPenalty} força" : "")}{(attack.ToHit.ProneTarget > 0 ? $" + {attack.ToHit.ProneTarget} alvo caído" : "")}{(attack.ToHit.CoverPenalty > 0 ? $" − {attack.ToHit.CoverPenalty} cobertura" : "")} = {attack.ToHit.Raw}"
                + $" · DT {attack.Damage!.Threshold} · DR {attack.Damage.Resistance}%"
                + (readyToYield ? $"\n{CombatName(foe.Id)} está abaixo da metade do HP — passe o turno [Espaço] para ele se render (continuar atacando pode matá-lo)." : "")
                + (aimed ? " · VATS ativo: clique no alvo para escolher a parte" : player.IsPlayer && CombatSession.CanAim(player) ? " · clique direito no painel inferior ou Ctrl+clique: mirar (VATS)" : "");
        }
        else if (!_walkMode && player.IsPlayer && FriendlyGroundAtScreen(screen) is { } ground)
        {
            SetHexCursor(null, CursorReady, false);
            SetCombatHoverTarget(null, screen);
            _combatGroundHover = true;
            key = "ground:" + ground.Identity + ":" + player.ActionPoints + ":" + player.Hex;
            if (key == _combatHoverKey) return;
            text = CombatGroundHint(player, ground);
        }
        else if (_walkMode && GroundHexAtScreen(screen) is int hex)
        {
            SetCombatHoverTarget(null, screen);
            key = "move:" + hex + ":" + player.ActionPoints + ":" + player.Hex;
            if (key == _combatHoverKey) return;
            CombatActionPreview move = _combat.Preview(CombatActionProposal.Move(player.Id, hex));
            RefreshCombatCoverIndicators(hoveredMoveHex: hex);
            // The movement cursor: the move's AP cost on the hex, crossed out when the move is refused.
            bool movable = move.Status == CombatActionStatus.Ready;
            SetHexCursor(hex, movable ? CursorReady : CursorRefused, !movable, move.Status is CombatActionStatus.Ready or CombatActionStatus.NotEnoughActionPoints ? $"{move.ActionPointCost}" : null);
            text = move.Status == CombatActionStatus.Ready ? $"Mover até hex {hex}: {move.ActionPointCost} AP · restam {move.ActionPointsAfter}"
                : move.Status == CombatActionStatus.NotEnoughActionPoints ? $"Mover até hex {hex}: {move.ActionPointCost} AP · você tem {player.ActionPoints}"
                : $"Hex {hex}: {Refusal(move.Status)}";
            if (_combat.Preview(CombatActionProposal.UndoMove(player.Id)).Status == CombatActionStatus.Ready)
                text += " · Z / Back desfaz o último movimento";
        }
        else { SetHexCursor(null, CursorReady, false); SetCombatHoverTarget(null, screen); RefreshCombatCoverIndicators(); key = "none"; if (key == _combatHoverKey) return; text = "Observação · M para mover; clique no inimigo para atacar (Ctrl+clique para mirar)."; }
        _combatHoverKey = key; _hud.CombatPreview(text);
    }

    private bool HandleCombatInput(InputEvent input)
    {
        if (_combat == null)
        {
            if (_manualTargetMode && input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Enter or Key.KpEnter })
            { LeaveCombat(); return true; }
            return false;
        }
        if (input is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Back })
        { UndoCombatMove(); return true; }
        if (input is InputEventKey { Pressed: true, Echo: false } key)
        {
            if (key.PhysicalKeycode == Key.Space) { EndCombatTurn(); return true; }
            if (key.PhysicalKeycode == Key.H) { UseCombatHealing(); return true; }
            if (key.PhysicalKeycode == Key.X) { SwitchCombatHand(); return true; }
            if (key.PhysicalKeycode == Key.Z)
            {
                if (_walkMode || _combat.Active?.PartyMember == true) UndoCombatMove();
                else ToggleAttackMode();
                return true;
            }
            // J beside a thrown item picks it up on the player's turn; otherwise looting waits for the fight's end.
            if (key.PhysicalKeycode == Key.J && PickUpGroundItem()) return true;
            if (key.PhysicalKeycode is Key.Enter or Key.KpEnter) { LeaveCombat(); return true; }
            // Camera, view and inspection keys stay available; anything that would act in the world waits.
            if (key.PhysicalKeycode is Key.Q or Key.E or Key.C or Key.F or Key.Home or Key.G or Key.I or Key.Escape or Key.F4 or Key.F5 or Key.F6 or Key.F7 or Key.F10 or Key.F11) return false;
            if (key.PhysicalKeycode is Key.M or Key.U or Key.L or Key.J or Key.T)
            { CombatRefuses("essa ação"); return true; }
            return false;
        }
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mouse && !_hud.MouseOverPanelAt(mouse.Position))
        {
            if (!_walkMode && _combat.Active is { IsPlayer: true } && (mouse.CtrlPressed || IsPlayerAimedActive()) && EnemyAtScreen(mouse.Position) is { } aimed) OpenCalledShot(aimed);
            else if (_walkMode || EnemyAtScreen(mouse.Position) != null) CombatClickAtScreen(mouse.Position);
            else if (FriendlyGroundAtScreen(mouse.Position) is { } ground) CombatPickUpGround(ground);
            else { Pick(mouse.Position); if (_selected != null) ObserveFriendlyObject(_selected); }
            return true;
        }
        return false;
    }

    private void UndoCombatMove()
    {
        if (UndoMoveInputBlocked) return;
        if (_combat?.Active is not { PlayerControlled: true } actor) { NavigationStatus(NotDudeTurn()); return; }
        CompleteCombatGroundPickup();
        CombatActionResult result = _combat.Execute(CombatActionProposal.UndoMove(actor.Id));
        if (result.Status != CombatActionStatus.Ready) { NavigationStatus(Refusal(result.Status)); return; }
        ApplyCombatResult(result);
        RefreshWorldCursor();
    }

    private void CombatClickAtScreen(Vector2 screen)
    {
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { PlayerControlled: true } player) { NavigationStatus("Aguarde: é o turno da criatura."); return; }
        if ((_walkMode || EnemyAtScreen(screen) == null) && GroundHexAtScreen(screen) is int destination
            && PathWaitsForOpeningDoor(_combat.Preview(CombatActionProposal.Move(player.Id, destination)).Path)) return;
        CombatActionResult result = !_walkMode && EnemyAtScreen(screen) is { } foe
            ? _combat.Execute(CombatActionProposal.Attack(player.Id, foe.Id))
            : GroundHexAtScreen(screen) is int hex ? _combat.Execute(CombatActionProposal.Move(player.Id, hex))
            : new(CombatActionStatus.InvalidTarget, CombatActionPreview.Refused(CombatActionStatus.InvalidTarget, player.ActionPoints), Array.Empty<CombatEvent>());
        ApplyCombatResult(result);
    }

    private VatsView? _calledShot;

    // CE aimed attack, shown as VATS 3D: the eight locations on the target's own body with their odds; choosing one attacks it.
    private void OpenCalledShot(CombatantState foe)
    {
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { IsPlayer: true } player) return;
        if (!CombatSession.CanAim(player)) { NavigationStatus("Mira recusada · " + (player.Stats.FastShot ? "o trait Fast Shot impede ataques mirados" : "este golpe não pode ser mirado")); return; }
        // VATS opens only on a target this attack can reach; otherwise the log says why and nothing opens.
        CombatActionStatus reach = _combat.Preview(CombatActionProposal.Attack(player.Id, foe.Id, HitLocation.Torso)).Status;
        if (reach is not (CombatActionStatus.Ready or CombatActionStatus.NotEnoughActionPoints))
        {
            string why = reach == CombatActionStatus.OutOfRange ? "Alvo fora de alcance" : $"Mira recusada · {Refusal(reach)}";
            _hud.CombatLog(why); NavigationStatus(why);
            return;
        }
        CloseCalledShot();
        OpenVats(player, foe);
    }

    private void CloseCalledShot(bool keepCinematic = false)
    {
        // A VATS playback (cinematic camera, slow motion) outlives the view: closing combat ends it too.
        if (_calledShot == null) { if (!keepCinematic && (_vatsCinematic || _vatsCamera != null)) CloseVats(); return; }
        VatsView view = _calledShot; _calledShot = null;
        CloseVats(keepCinematic);
        view.Visible = false; view.QueueFree();
    }

    private void EndCombatTurn()
    {
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { PlayerControlled: true } player) return;
        ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn(player.Id)));
    }

    // CE combatAttemptEnd: refused (combat.msg 103) while any enemy still perceives the player; Cameron's challenge is fought out.
    private void LeaveCombat()
    {
        if (_manualTargetMode && _combat == null)
        {
            _manualTargetMode = false;
            UpdatePlayerSpear();
            if (AnimateCombat) PlaySfx(CombatSfxResolver.CombatEnd);
            RefreshModularHud(); RefreshWorldCursor();
            NavigationStatus("Você saiu do modo de combate.");
            return;
        }
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { IsPlayer: true } player) { NavigationStatus(NotDudeTurn()); return; }
        if (_campaign!.TempleDuel == TempleDuelOutcome.InProgress) { NavigationStatus("Ação recusada · o desafio de Cameron vai até o fim"); return; }
        CombatActionResult result = _combat.Execute(CombatActionProposal.LeaveCombat(player.Id));
        if (result.Status == CombatActionStatus.EnemiesAware)
        {
            string aware = string.Join(", ", _combat.AwareEnemies(player).Select(c => $"{CombatName(c.Id)} a {FalloutGrid.Distance(c.Hex, player.Hex)} hex(es)"));
            NavigationStatus($"Ação recusada · inimigos ainda percebem você ({aware})"); return;
        }
        ApplyCombatResult(result);
    }

    // CE _combat_attack turned a critter's punch into a kick for this blow only (AttackResolved.Kick): animate and name the kick.
    private static CombatWeapon KickedWith(CombatWeapon weapon, AttackResolved attack) =>
        attack.Kick && !weapon.Kick ? weapon with { Kick = true, Name = "Chute" } : weapon;

    // FO2's hand swap: bare hands punch with the left and kick with the right; no AP.
    private void SwitchCombatHand()
    {
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { IsPlayer: true } player) { NavigationStatus(NotDudeTurn()); return; }
        CombatActionResult result = _combat.Execute(CombatActionProposal.SwitchHand(player.Id));
        if (result.Status != CombatActionStatus.Ready) { NavigationStatus("Ação recusada · a arma carregada não tem outra mão"); return; }
        _combatWeapon = NamedWeapon(player.Weapon);
        ApplyCombatResult(result);
    }

    // CE _intface_item_reload: 2 AP in a fight (1 with Fast Reload), free outside one.
    private void ReloadActiveWeapon()
    {
        if (_campaign == null) return;
        if (PlayerReloadAnimating || InCombat && CombatAnimationBlocksInput) return;
        if (_combat != null)
        {
            if (_combat.Active is not { IsPlayer: true } player) { NavigationStatus(NotDudeTurn()); return; }
            CombatActionResult result = _combat.Execute(CombatActionProposal.Reload(player.Id));
            if (result.Status == CombatActionStatus.NoItem) { NavigationStatus("Ação recusada · nenhuma munição do calibre na bolsa"); return; }
            ApplyCombatResult(result); return;
        }
        CombatWeapon held = _campaign.PlayerWeapon();
        ReloadStatus status = _campaign.Reload(_campaign.ActiveHand, _walker?.Moving == true);
        if (status == ReloadStatus.Ready && AnimateCombat && Firearm(held) != null)
            PresentPistolReload(_walkerNode, held, 0, held.Rounds == 0);
        NavigationStatus(status switch
        {
            ReloadStatus.Ready => $"Arma recarregada · {HandsLine()}",
            ReloadStatus.NoWeapon => "Recarregar: a mão ativa não tem arma que use munição.",
            ReloadStatus.AlreadyLoaded => "Recarregar: a arma já está carregada.",
            ReloadStatus.NoAmmo => "Recarregar: nenhuma munição do calibre na bolsa.",
            ReloadStatus.Busy => "Recarregar: pare de andar primeiro.",
            _ => "Recarregar: indisponível agora."
        });
        RefreshBag(); RefreshDoorAction();
    }

    private void UseCombatHealing()
    {
        if (CombatAnimationBlocksInput) return;
        if (_combat?.Active is not { IsPlayer: true } player) { NavigationStatus(NotDudeTurn()); return; }
        ApplyCombatResult(_combat.Execute(CombatActionProposal.UseHealing(player.Id)));
    }

    private void RunEnemyTurn()
    {
        if (_combat?.Active is not { PlayerControlled: false } acting) return;
        string actingId = acting.Id;
        int actingRound = _combat.Turn.Round;
        string[] actingOrder = _combat.Turn.Order;
        bool animate = AnimateCombat;
        CombatEvent[] events = CombatAi.TakeTurn(_combat);
        bool hadVisibleAction = events.Any(e => e is CombatantMoved or AttackResolved or BurstFired or WeaponThrown
            or WeaponReloaded or CombatantFleeing or CombatantDisengaged or HealingUsed or CombatantDied
            or CombatantYielded or TurnLost or StoodUp);
        if (animate)
        {
            _presentingTurnActorId = actingId;
            _presentingTurnRound = actingRound;
            _presentingTurnOrder = actingOrder;
        }
        ApplyCombatEvents(events);
        if (!hadVisibleAction && _combat != null && !_combat.Turn.Over)
        {
            string reason = acting.Immobile ? "fora de alcance"
                : acting.ActionPoints < CombatSession.AttackCost(acting, HitLocation.Uncalled) ? "sem AP suficiente"
                : "sem ação possível";
            string note = $"{CombatName(actingId)} passou o turno ({reason}).";
            _hud.CombatLog(note, note, $"[R{actingRound}] {note}");
            if (animate) Busy(Math.Clamp(0.32 * EffectiveTransitionScale, 0.18, 0.40));
        }
        if (_presentingTurnActorId != null && (!InCombat || (Time.GetTicksMsec() >= _combatBusyUntil && _presentationQueue.Count == 0)))
        {
            _presentingTurnActorId = null;
            _presentingTurnRound = 0;
            _presentingTurnOrder = null;
            if (InCombat) RefreshCombatView();
        }
    }

    private void ApplyCombatResult(CombatActionResult result)
    {
        if (result.Status != CombatActionStatus.Ready) { NavigationStatus($"Ação recusada · {Refusal(result.Status)}"); return; }
        ApplyCombatEvents(result.Events);
    }

    private int CombatantGender(CombatantState combatant) =>
        combatant.IsPlayer ? _campaign?.Character.Gender ?? 0 : 0;

    private static DeathPresentationKind ResolveDeathKind(DamageFlags flags, bool critical, CombatWeapon weapon, string? killerId)
    {
        if (killerId == CombatSession.PoisonKiller) return DeathPresentationKind.Poison;
        if (killerId == CombatSession.TrapKiller) return DeathPresentationKind.Trap;
        if (killerId == CombatSession.ExplosionKiller) return DeathPresentationKind.RangedOrExplosion;
        if (critical || (flags & (DamageFlags.Dead | DamageFlags.KnockedOut)) != 0) return DeathPresentationKind.HeavyOrCritical;
        if (weapon.Throws || weapon.UsesAmmo || weapon.DamageType == DamageType.Explosion) return DeathPresentationKind.RangedOrExplosion;
        return DeathPresentationKind.Normal;
    }

    private void KillCombatTweens()
    {
        foreach (Tween tween in _combatTweens.Values)
            if (tween.IsValid()) tween.Kill();
        _combatTweens.Clear();
    }

    private void ApplyCombatEvents(IEnumerable<CombatEvent> events)
    {
        if (_combat == null || _layout == null) return;
        CombatEvent[] batch = events as CombatEvent[] ?? events.ToArray();
        var lines = new List<string>();
        var monitor = new List<string>();
        var detailedLines = new List<string>();
        var actorOffsets = new Dictionary<string, double>(StringComparer.Ordinal);
        var reloadStarts = new Dictionary<string, int>(StringComparer.Ordinal);
        var crits = new Dictionary<string, CriticalHit>(StringComparer.Ordinal);
        var handledDeaths = new HashSet<string>(StringComparer.Ordinal);
        double lastAttackDelay = 0;
        OverwatchTriggered? pendingReaction = null;
        BurstFired? pendingBurst = null;
        bool hadReaction = false;
        bool hadFirearmAttack = false;
        bool ended = false;
        var wanderWalks = new HashSet<string>(StringComparer.Ordinal);
        _combatTweens.Clear();
        for (int eventIndex = 0; eventIndex < batch.Length; eventIndex++)
        {
            CombatEvent e = batch[eventIndex];
            if (PlayerCombatMessage(e) is { Length: > 0 } message) monitor.Add(message);
            switch (e)
            {
                case CombatantJoined joined:
                    if (_bodies.TryGetValue(joined.CombatantId, out StaticBody3D? joinBody) && GodotObject.IsInstanceValid(joinBody))
                    {
                        // A wanderer that walked into the fight this batch keeps its walk; it ends on the hex it joins from.
                        if (!wanderWalks.Contains(joined.CombatantId))
                            joinBody.Position = Point(FalloutGrid.HexCenter(joined.Hex) - _layout.Origin, Dimensions(PreviewKind.Critter).Y / 2);
                        joinBody.SetMeta("hex", joined.Hex);
                    }
                    lines.Add($"{CombatName(joined.CombatantId)} entrou no combate"); break;
                case WorldTimeElapsed elapsed:
                    // Backlog #19: creatures outside the fight walked during its turns; their bodies follow the world state.
                    WalkWanderers(elapsed, wanderWalks); break;
                case CombatantMoved moved:
                    CombatantState mover = _combat.Get(moved.CombatantId);
                    PlaceCombatant(mover, moved.Path);
                    if (AnimateCombat)
                    {
                        double moveStep = mover.Pid == KlamathCreatureCatalog.MrHandyPid ? ScaledCombatStepSeconds * 1.35 : ScaledCombatStepSeconds;
                        actorOffsets[moved.CombatantId] = actorOffsets.GetValueOrDefault(moved.CombatantId) + moved.Path.Length * moveStep;
                    }
                    lines.Add($"{CombatName(moved.CombatantId)} andou {moved.Path.Length} hex(es) · {moved.ActionPointsSpent} AP"); break;
                case OverwatchArmed watch:
                    monitor.Add(OverwatchMessage(watch));
                    lines.Add(monitor[^1]);
                    break;
                case OverwatchTriggered reaction:
                    pendingReaction = reaction;
                    hadReaction = true;
                    monitor.Add(OverwatchMessage(reaction));
                    lines.Add(monitor[^1]);
                    break;
                case CombatMoveUndone undone:
                    RestoreCombatPose(_combat.Get(undone.CombatantId));
                    lines.Add($"Movimento desfeito · {undone.ActionPointsRestored} AP recuperados"
                        + (undone.FreeMoveRestored > 0 ? $" · {undone.FreeMoveRestored} de movimento livre" : ""));
                    monitor.Add(lines[^1]);
                    break;
                case CriticalHit critical:
                    crits[$"{critical.AttackerId}->{critical.TargetId}"] = critical;
                    string effects = Conditions(critical.Flags);
                    lines.Add($"Crítico{(critical.Massive ? " maciço" : "")}! {critical.Roll} até {critical.Needed} · efeito {critical.EffectRoll} · dano {Multiplier(critical.Multiplier)}"
                        + ((critical.Flags & DamageFlags.Bypass) != 0 ? " · ignora 80% da armadura" : "") + (effects.Length > 0 ? $" · {CombatName(critical.TargetId)}: {effects}" : "")); break;
                case AttackResolved attack:
                    CombatantState attacker = _combat.Get(attack.AttackerId);
                    CombatantState target = _combat.Get(attack.TargetId);
                    CombatWeapon usedWeapon = attacker.IsPlayer ? _combatWeapon : KickedWith(attacker.Weapon, attack);
                    bool threwWeapon = batch.OfType<WeaponThrown>().Any(w => w.AttackerId == attack.AttackerId);
                    hadFirearmAttack |= !threwWeapon && !usedWeapon.Throws && usedWeapon.AttackType == WeaponAttackType.Ranged
                        && Firearm(usedWeapon) != null;
                    BurstFired? burstShot = pendingBurst is { } spray && spray.AttackerId == attack.AttackerId && spray.TargetId == attack.TargetId
                        ? spray : null;
                    pendingBurst = null;
                    CriticalHit? attackCrit = crits.GetValueOrDefault($"{attack.AttackerId}->{attack.TargetId}");
                    bool fatal = attack.TargetHitPoints <= 0 && !target.IsPlayer;
                    if (fatal) handledDeaths.Add(attack.TargetId);
                    OverwatchTriggered? reactionShot = pendingReaction;
                    pendingReaction = null;
                    double afterStep = reactionShot == null ? 0 : actorOffsets.GetValueOrDefault(target.Id);
                    CombatantState? strayTarget = null;
                    bool dud = false;
                    if (Firearm(usedWeapon) != null && !attack.Hit)
                    {
                        var aftermath = batch.Skip(eventIndex + 1).TakeWhile(next => next is not AttackResolved).ToArray();
                        if (aftermath.OfType<StrayHit>().FirstOrDefault(s => s.AttackerId == attack.AttackerId) is { } strayShot)
                            strayTarget = _combat.Get(strayShot.TargetId);
                        dud = aftermath.OfType<CriticalFailure>().Any(f => f.AttackerId == attack.AttackerId && (f.Flags & DamageFlags.Dud) != 0);
                    }
                    lastAttackDelay = LungeAndStrike(attacker, target, attack, usedWeapon, attackCrit, threwWeapon, burstShot, actorOffsets,
                        afterStep, reactionShot?.TargetHex, strayTarget, dud);
                    if (burstShot != null)
                    {
                        foreach (BurstHit hit in burstShot.Others)
                        {
                            if (hit.HitPoints <= 0 && !hit.TargetId.Equals("player", StringComparison.Ordinal))
                                handledDeaths.Add(hit.TargetId);
                            ScheduleExtraImpact(burstShot.AttackerId, hit.TargetId, hit.Damage, hit.HitPoints, Math.Max(0.15, lastAttackDelay));
                        }
                    }
                    if (reactionShot != null && AnimateCombat && CombatNode(target) is { } movingTarget)
                    {
                        // Hold the entered hex until the shot lands before playing any remaining steps.
                        double hold = Math.Max(0, lastAttackDelay - afterStep) + ScaledCombatStepSeconds / 3;
                        CombatTween(movingTarget).TweenInterval(hold);
                        actorOffsets[target.Id] = afterStep + hold;
                        Busy(ScaledCombatStepSeconds / 3);
                    }
                    if (attack.UnderStrength) lines.Add("Você não tem força suficiente para usar esta arma direito.");
                    lines.Add($"{CombatName(attack.AttackerId)} ataca {CombatName(attack.TargetId)}{Aimed(attack.Location, attack.AttackerId == "player")}: {attack.Roll} em {attack.Chance}% · "
                        + (attack.Hit ? $"acerto, {attack.Damage} de dano ({attack.TargetHitPoints} HP)" : "erro"));
                    if (attack.Hit && target.Alive && !target.Yielded && target.YieldsBelowHalf && attack.TargetHitPoints < target.Stats.MaxHitPoints / 2)
                    {
                        string yieldTip = $"{CombatName(target.Id)} está abaixo da metade do HP — passe o turno (Espaço) para ele se render.";
                        lines.Add(yieldTip);
                        monitor.Add(yieldTip);
                    }
                    break;
                case InventoryOpened opened:
                    lines.Add($"Você abre a bolsa · {opened.ActionPointsSpent} AP"); break;
                case WeaponsChanged changed:
                    UpdatePlayerSpear();
                    lines.Add($"Nas mãos: {changed.Blow} (ativa) · {changed.OtherHand}"); break;
                case WeaponThrown thrown:
                    if (thrown.AttackerId == "player") { _combatWeapon = NamedWeapon(_combat.Get("player").Weapon); UpdatePlayerSpear(); }
                    RecordThrownGroundVisual(thrown);
                    RefreshGroundItems();
                    SpawnThrownSpearFlight(thrown, lastAttackDelay);
                    if (thrown.AttackerId == "player") RefreshDoorAction();
                    string impactDetail = thrown.Spent ? $"explodiu no hex {thrown.LandingHex}" : thrown.Impact switch
                    {
                        ThrownImpactKind.ThinMetalWall => $"fincou na estrutura metálica no hex {thrown.LandingHex}",
                        ThrownImpactKind.ThickStoneWall => $"ricocheteou na parede de pedra e caiu no hex {thrown.LandingHex}",
                        _ => $"caiu no hex {thrown.LandingHex}"
                    };
                    lines.Add($"{CombatName(thrown.AttackerId)} arremessou {(thrown.AttackerId == "player" ? "a arma" : "")}: {impactDetail}"
                        + (thrown.AttackerId == "player" && !thrown.Spent ? " · clique nela para recolher" : "")); break;
                case WeaponLost lost:
                    if (lost.CombatantId == "player") { _combatWeapon = NamedWeapon(_combat.Get("player").Weapon); UpdatePlayerSpear(); RefreshDoorAction(); }
                    lines.Add($"A arma de {CombatName(lost.CombatantId)} ({lost.Weapon}) explodiu e se perdeu."); break;
                case WeaponExploded exploded:
                    foreach (ExplosionHit struck in exploded.Backwash is { } own ? exploded.Hits.Append(own) : exploded.Hits)
                    {
                        if (struck.HitPoints <= 0 && !struck.TargetId.Equals("player", StringComparison.Ordinal)) handledDeaths.Add(struck.TargetId);
                        ScheduleExtraImpact(exploded.AttackerId, struck.TargetId, struck.Damage, struck.HitPoints, BlastDelay(lastAttackDelay));
                    }
                    ScheduleWeaponBlast(exploded, BlastDelay(lastAttackDelay));
                    lines.Add($"Explosão no hex {exploded.CenterHex} (raio {exploded.Radius})"
                        + string.Concat(exploded.Hits.Select(h => $" · {CombatName(h.TargetId)} −{h.Damage} HP ({h.HitPoints} HP)"))
                        + (exploded.Backwash is { } back ? $" · retorno em {CombatName(back.TargetId)} −{back.Damage} HP ({back.HitPoints} HP)" : "")); break;
                case StrayHit stray:
                    if (stray.TargetHitPoints <= 0 && !stray.TargetId.Equals("player", StringComparison.Ordinal))
                        handledDeaths.Add(stray.TargetId);
                    ScheduleExtraImpact(stray.AttackerId, stray.TargetId, stray.Damage, stray.TargetHitPoints, Math.Max(0.15, lastAttackDelay));
                    lines.Add($"O arremesso perdido atinge {CombatName(stray.TargetId)}: {stray.Damage} de dano ({stray.TargetHitPoints} HP)"); break;
                case AmmoSpent spent:
                    if (spent.CombatantId == "player") _combatWeapon = NamedWeapon(_combat.Get("player").Weapon);
                    lines.Add($"{CombatName(spent.CombatantId)} gastou {spent.Rounds} bala(s) · {spent.Left} no pente"); break;
                case WeaponReloaded reloaded:
                    CombatantState reloader = _combat.Get(reloaded.CombatantId);
                    if (reloaded.CombatantId == "player") _combatWeapon = NamedWeapon(reloader.Weapon);
                    reloadStarts.TryAdd(reloader.Id, reloaded.Rounds - reloaded.RoundsLoaded);
                    if (eventIndex + 1 == batch.Length || batch[eventIndex + 1] is not WeaponReloaded nextReload || nextReload.CombatantId != reloader.Id)
                    {
                        if (AnimateCombat)
                        {
                            double start = actorOffsets.GetValueOrDefault(reloader.Id);
                            double duration = PresentPistolReload(CombatNode(reloader), reloader.Weapon, start, reloadStarts[reloader.Id] == 0);
                            if (duration > 0)
                            {
                                if (CombatNode(reloader) is { } body) CombatTween(body).TweenInterval(duration);
                                actorOffsets[reloader.Id] = start + duration;
                                Busy(duration);
                            }
                        }
                        reloadStarts.Remove(reloader.Id);
                    }
                    lines.Add($"{CombatName(reloaded.CombatantId)} recarregou {reloaded.RoundsLoaded} bala(s) · {reloaded.Rounds} no pente"
                        + (reloaded.ActionPointsSpent > 0 ? $" · {reloaded.ActionPointsSpent} AP" : "")); break;
                case BurstFired burst:
                    pendingBurst = burst;
                    lines.Add($"Rajada de {burst.RoundsFired}: {burst.Roll} em {burst.Chance}% · {burst.MainHits} bala(s) em {CombatName(burst.TargetId)}"
                        + string.Concat(burst.Others.Select(o => $" · {o.Rounds} em {CombatName(o.TargetId)} ({o.Damage} de dano, {o.HitPoints} HP)"))); break;
                case AttackModeChanged mode:
                    lines.Add($"Modo de ataque: {NamedWeapon(_combat.Get(mode.CombatantId).Weapon).Name}"); break;
                case ArmorChanged armor:
                    lines.Add(armor.Armor == null ? $"Você tira a armadura · CA {armor.ArmorClass}" : $"Você veste a armadura · CA {armor.ArmorClass}"); break;
                case HandSwitched hand:
                    UpdatePlayerSpear();
                    lines.Add($"Você troca para {hand.Blow} (0 AP)"); break;
                case CombatantFleeing fleeing:
                    lines.Add($"{CombatName(fleeing.CombatantId)} foge"); break;
                case CritterPickedUp picked:
                    lines.Add($"{CombatName(picked.CombatantId)} pega {(WeaponPrototypeName(picked.Pid) is { } pickedName ? ShortName(pickedName) : $"PID {picked.Pid}")} do chão · {picked.ActionPointsSpent} AP");
                    RefreshGroundItems(); break;
                case CritterTookDrug dosed:
                    lines.Add($"{CombatName(dosed.CombatantId)} usa {(WeaponPrototypeName(dosed.Pid) is { } drugName ? ShortName(drugName) : $"PID {dosed.Pid}")} · {dosed.HitPoints} HP · {dosed.ActionPointsSpent} AP"); break;
                case CritterWielded wielded:
                    // _ai_switch_weapons: the NPC models hold no weapon art, so the log names the swap.
                    lines.Add(wielded.Pid is int wieldedPid
                        ? $"{CombatName(wielded.CombatantId)} empunha {(WeaponPrototypeName(wieldedPid) is { } wieldedName ? ShortName(wieldedName) : $"PID {wieldedPid}")}"
                        : $"{CombatName(wielded.CombatantId)} guarda a arma sem munição"); break;
                case CombatantTaunted taunt:
                    ShowCombatTaunt(taunt); break;
                case CombatantDisengaged gone:
                    lines.Add($"{CombatName(gone.CombatantId)} deixa a luta com {gone.HitPoints} HP"); break;
                case HealingUsed used:
                    lines.Add($"{CombatName(used.CombatantId)} usou Healing Powder: +{used.Healed} HP ({used.HitPoints} HP)"
                        + (used.Healed < used.Rolled ? $" · {used.Rolled - used.Healed} além do máximo se perderam" : "") + $" · {used.ActionPointsSpent} AP"); break;
                case CombatantYielded yielded:
                    if (_combat?.Get(yielded.CombatantId) is { Pid: CameronPid } || (_layout?.Objects.FirstOrDefault(o => o.Source.Key == yielded.CombatantId) is { } yObj
                        && ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(yObj.Source)) == "actemvil"))
                        ShowCameronFloat(161, yielded.CombatantId);
                    lines.Add($"{CombatName(yielded.CombatantId)} se rende com {yielded.HitPoints} HP"); break;
                case CombatantDied died:
                    if (!died.CombatantId.Equals("player", StringComparison.Ordinal) && !handledDeaths.Contains(died.CombatantId)
                        && _bodies.TryGetValue(died.CombatantId, out StaticBody3D? deadBody) && GodotObject.IsInstanceValid(deadBody))
                    {
                        handledDeaths.Add(died.CombatantId);
                        CombatantState fallen = _combat.Get(died.CombatantId);
                        DeathPresentationKind deathKind = died.KillerId == CombatSession.PoisonKiller ? DeathPresentationKind.Poison
                            : died.KillerId == CombatSession.TrapKiller ? DeathPresentationKind.Trap
                            : died.KillerId == CombatSession.ExplosionKiller ? DeathPresentationKind.RangedOrExplosion
                            : DeathPresentationKind.Normal;
                        if (AnimateCombat) PlaySfx(CombatSound(CombatSfxResolver.CritterDeath(fallen.Pid, CombatantGender(fallen), false, NextSfxVariant(), SfxExists), CombatSoundCue.CreatureDeath, critterPid: fallen.Pid));
                        deadBody.SetMeta("defeated", true);
                        ApplyCorpseOrFallback(deadBody, instant: !AnimateCombat, deathKind, null);
                    }
                    lines.Add($"{CombatName(died.CombatantId)} morreu" + (died.KillerId == CombatSession.PoisonKiller ? " envenenado" : died.KillerId == CombatSession.TrapKiller ? " atravessado por uma lança"
                        : died.KillerId == CombatSession.ExplosionKiller ? " na explosão"
                        : died.KillerId == CombatSession.GooKiller ? " na gosma tóxica" : "")
                        + (died.Experience > 0 ? $" · +{died.Experience} XP" : "")); break;
                case TrapTriggered trap:
                    lines.Add(TrapCombatText(trap)); RefreshTrapPlates(); _combatHoverKey = ""; break;
                case ToxicGooTriggered goo when ToxicGooCombatText(goo) is { } gooText:
                    lines.Add(gooText); break;
                case PoisonChecked sting:
                    lines.Add(sting.Poisoned ? $"Ferroada: Sorte {sting.LuckRoll} acima de {sting.Needed} · veneno {sting.Rolled}, {sting.Absorbed} após resistência · nível {sting.Level}"
                        : $"Ferroada: Sorte {sting.LuckRoll} até {sting.Needed} · você resistiu ao veneno"); break;
                case RadiationExposure exposure:
                    lines.Add($"{CombatName(exposure.AttackerId)}: +{exposure.Dose} rad"); break;
                case CombatRemark remark:
                    lines.Add(remark.Text); break;
                case PoisonDamage poisoned:
                    lines.Add($"Veneno: −{poisoned.Lost} HP ({poisoned.HitPoints} HP) · nível {poisoned.Level}"); break;
                case CriticalFailure failure when failure.Flags != DamageFlags.None:
                    string fumble = Conditions(failure.Flags);
                    lines.Add($"Falha crítica de {CombatName(failure.AttackerId)}: {failure.Roll} até {failure.Needed}" + (fumble.Length > 0 ? $" · {fumble}" : "")
                        + (failure.SelfDamage > 0 ? $" · −{failure.SelfDamage} HP ({failure.HitPoints} HP)" : "")); break;
                case TurnLost lost:
                    lines.Add($"{CombatName(lost.CombatantId)} perde o turno ({((lost.Reason & DamageFlags.KnockedOut) != 0 ? "nocauteado" : "turno perdido")})"); break;
                case CombatantKnockedBack kb:
                    ApplyKnockbackPresentation(_combat.Get(kb.CombatantId), kb, lastAttackDelay);
                    lines.Add($"{CombatName(kb.CombatantId)} foi arremessado {kb.Distance} hex(es) para trás"
                        + (kb.StaysProne ? " e caiu no chão (Prone)" : "")); break;
                case StoodUp up:
                    ApplyStandUpPresentation(_combat.Get(up.CombatantId), actorOffsets);
                    lines.Add($"{CombatName(up.CombatantId)} se levanta · {up.ActionPointsSpent} AP"); break;
                case WokeUp woke:
                    lines.Add($"{CombatName(woke.CombatantId)} recobra a consciência"); break;
                case CombatLeft left:
                    lines.Add($"Você saiu do combate · {left.Survivors.Length} criatura(s) de pé"); break;
                case ExplosionTriggered blast:
                    lines.Add(blast.Hits.Length == 0
                        ? $"Explosão no hex {blast.CenterHex}: nenhum combatente atingido"
                        : $"Explosão no hex {blast.CenterHex}: " + string.Join(" · ", blast.Hits.Select(h => $"{CombatName(h.TargetId)} −{h.Damage} HP ({h.HitPoints} HP)"))); break;
                case TurnStarted started:
                    if (started.CombatantId != "player") _combatAiTimer = 0;
                    if (started.Round > _lastLoggedCombatRound)
                    {
                        bool backToBackPlayer = started.CombatantId == "player" && _lastLoggedTurnActorId == "player"
                            && !batch.Any(ev => ev is TurnLost);
                        string roundMsg = backToBackPlayer && started.Round == 2 && _combat.Combatants.Any(c => !c.DudeParty && c.ParticipatingInCombat)
                            ? $"Rodada {started.Round} · sua Sequência maior faz você agir primeiro."
                            : backToBackPlayer
                                ? $"Rodada {started.Round} · seu turno novamente."
                                : $"— Rodada {started.Round} —";
                        lines.Add(roundMsg);
                        monitor.Add(roundMsg);
                    }
                    _lastLoggedCombatRound = started.Round;
                    _lastLoggedTurnActorId = started.CombatantId;
                    break;
                case CombatEnded:
                    ended = true; break;
            }
        }
        if (_combat != null && _combat.GameTime > _combatGameTime)
        {
            int elapsed = (int)(_combat.GameTime - _combatGameTime);
            _combatGameTime = _combat.GameTime;
            if (_campaign != null && _campaign.ItemUses.Any(u => u.Allocation.Phase == ItemUsePhase.Placed))
            {
                AdvanceLiveExplosiveTime(elapsed, lines);
                if (_combat == null) return;
                if (_combat.Turn.Over) ended = true;
            }
            _campaign?.AdvanceRatCollapseInCombat(_combat);
            if (_combat.Turn.Over) ended = true;
            else RefreshRatCollapse(lines);
        }
        _combatHoverKey = "";
        foreach (CombatEvent e in batch)
            if (FormatExpandedCombatEvent(e, _combat, crits) is { Length: > 0 } det)
                detailedLines.Add(det);
        if (lines.Count > 0)
            _hud.CombatLog(string.Join("\n", lines), string.Join("\n", monitor),
                detailedLines.Count > 0 ? string.Join("\n", detailedLines) : null);
        if (!ended) RefreshCombatView();
        // Keep the shooter posed until the last round and impact have been presented.
        // Reactions also need their timeline because they fire after the mover's step; a VATS playback (its kill cam) too.
        else if ((hadReaction || hadFirearmAttack || _vatsCinematic) && AnimateCombat && CombatAnimationBlocksInput) _finishAfterPresentation = true;
        else FinishCombat();
    }

    private string? FormatExpandedCombatEvent(CombatEvent ev, CombatSession? session, Dictionary<string, CriticalHit> crits)
    {
        if (session == null) return null;
        string roundTag = $"[R{session.Turn.Round}]";
        switch (ev)
        {
            case OverwatchArmed watch:
                return $"{roundTag} {OverwatchMessage(watch)}";
            case OverwatchTriggered reaction:
                return $"{roundTag} {OverwatchMessage(reaction)} · hex {reaction.TargetHex}";
            case AttackResolved attack:
                CombatantState attacker = session.Get(attack.AttackerId);
                CombatantState target = session.Get(attack.TargetId);
                CombatWeapon weapon = attacker.IsPlayer ? _combatWeapon : KickedWith(attacker.Weapon, attack);
                string aimText = Aimed(attack.Location, attack.AttackerId == "player");
                if (!attack.Hit)
                    return $"{roundTag} {CombatName(attack.AttackerId)} -> {CombatName(attack.TargetId)}{aimText} ({weapon.Name}): ERRO (rolagem {attack.Roll} > chance {attack.Chance}%) · {attack.ActionPointsSpent} AP";
                crits.TryGetValue($"{attack.AttackerId}->{attack.TargetId}", out CriticalHit? crit);
                int dt = target.Stats.Threshold(weapon.DamageType);
                int dr = target.Stats.Resistance(weapon.DamageType);
                string critPart = crit != null
                    ? $" · CRÍTICO {Multiplier(crit.Multiplier)} (rol {crit.Roll}/{crit.Needed}, efeito {crit.EffectRoll}{((crit.Flags & DamageFlags.Bypass) != 0 ? ", ignora 80% armadura" : "")}{(Conditions(crit.Flags) is { Length: > 0 } fx ? $", {fx}" : "")})"
                    : "";
                return $"{roundTag} {CombatName(attack.AttackerId)} -> {CombatName(attack.TargetId)}{aimText} ({weapon.Name}): ACERTO (rol {attack.Roll} <= {attack.Chance}%) · bruto {attack.DamageRoll} -> final {attack.Damage} (DT {dt} / DR {dr}%){critPart} · HP {attack.TargetHitPoints}/{target.Stats.MaxHitPoints} · {attack.ActionPointsSpent} AP";
            case CriticalFailure failure when failure.Flags != DamageFlags.None:
                return $"{roundTag} {CombatName(failure.AttackerId)}: FALHA CRÍTICA (rol {failure.Roll}/{failure.Needed}, efeito {failure.EffectRoll}) · {Conditions(failure.Flags)}{(failure.SelfDamage > 0 ? $" · autodano bruto {failure.SelfDamageRoll} -> final {failure.SelfDamage} (HP {failure.HitPoints})" : "")}";
            case BurstFired burst:
                return $"{roundTag} {CombatName(burst.AttackerId)} -> {CombatName(burst.TargetId)} (Rajada {burst.RoundsFired} tiros): rol {burst.Roll} vs {burst.Chance}% · {burst.MainHits} acertos no alvo"
                    + (burst.Others.Length > 0 ? " · " + string.Join(", ", burst.Others.Select(o => $"{CombatName(o.TargetId)}: {o.Rounds} tiro(s), {o.Damage} dano (HP {o.HitPoints})")) : "");
            case RadiationExposure exposure:
                return $"{roundTag} {CombatName(exposure.AttackerId)}: +{exposure.Dose} rad";
            case CombatRemark remark:
                return $"{roundTag} {CombatName(remark.CombatantId)}: {remark.Text}";
            case ToxicGooTriggered goo when ToxicGooCombatText(goo) is { } gooText:
                return $"{roundTag} {gooText}";
            case PoisonChecked sting:
                return sting.Poisoned
                    ? $"{roundTag} {CombatName(sting.TargetId)}: VENENO (Sorte {sting.LuckRoll} > {sting.Needed}) · bruto {sting.Rolled}, após res. {sting.Absorbed} · nível {sting.Level}"
                    : $"{roundTag} {CombatName(sting.TargetId)}: resistiu ao veneno (Sorte {sting.LuckRoll} <= {sting.Needed})";
            case PoisonDamage pd:
                return $"{roundTag} {CombatName(pd.CombatantId)}: veneno causou {pd.Lost} de dano (HP {pd.HitPoints}, nível {pd.Level})";
            case WeaponExploded exploded:
                return $"{roundTag} {CombatName(exploded.AttackerId)}: explosão no hex {exploded.CenterHex} (raio {exploded.Radius}, {exploded.DamageType})"
                    + (exploded.Hits.Length == 0 ? ": sem atingidos" : ": " + string.Join("; ", exploded.Hits.Select(h => $"{CombatName(h.TargetId)} bruto {h.DamageRoll} -> {h.Damage} dano (HP {h.HitPoints})")))
                    + (exploded.Backwash is { } own ? $" · retorno: bruto {own.DamageRoll} -> {own.Damage} dano (HP {own.HitPoints})" : "");
            case ExplosionTriggered blast:
                return blast.Hits.Length == 0
                    ? $"{roundTag} Explosão no hex {blast.CenterHex} (raio {blast.Radius}): sem atingidos"
                    : $"{roundTag} Explosão no hex {blast.CenterHex} (raio {blast.Radius}): " + string.Join("; ", blast.Hits.Select(h => $"{CombatName(h.TargetId)} bruto {h.DamageRoll} -> {h.Damage} dano (HP {h.HitPoints})"));
            case HealingUsed heal:
                return $"{roundTag} {CombatName(heal.CombatantId)}: Healing Powder rolou {heal.Rolled}, curou +{heal.Healed} HP (HP {heal.HitPoints}) · {heal.ActionPointsSpent} AP";
            case CombatantDied died:
                return $"{roundTag} {CombatName(died.CombatantId)} morreu" + (died.Experience > 0 ? $" (+{died.Experience} XP)" : "");
            case CombatantMoved moved:
                return $"{roundTag} {CombatName(moved.CombatantId)} moveu {moved.Path.Length} hex(es) ({moved.From} -> {moved.To}) · {moved.ActionPointsSpent} AP";
            case CombatantKnockedBack kb:
                return $"{roundTag} {CombatName(kb.CombatantId)} foi arremessado {kb.Distance} hex(es) ({kb.FromHex} -> {kb.ToHex}){(kb.StaysProne ? " · caído (Prone)" : "")}";
            default:
                return null;
        }
    }

    private void ApplyCorpseOrFallback(StaticBody3D body, bool instant, DeathPresentationKind kind, Vector3? hitFrom)
    {
        if (_combatTweens.Remove(body, out Tween? deadTween) && deadTween.IsValid())
            deadTween.Kill();
        body.SetMeta("defeated", true);
        if (ApplyCreatureCorpse(body, instant, kind, hitFrom)) return;
        var main = body.GetChild<MeshInstance3D>(0);
        main.RotationDegrees = new Vector3(0, 0, 90);
        main.Position = new Vector3(0, .25f - body.Position.Y, 0);
        main.MaterialOverride = EntityMaterial("5b3a33");
    }

    // The blast goes off once the grenade or rocket has flown (the attack's own impact delay plus a short flight).
    private double BlastDelay(double attackDelay) => Math.Max(0.15, attackDelay) + 0.3 / EffectiveAnimationSpeed;

    /// <summary>
    /// A grenade's or rocket's blast (<see cref="WeaponExploded"/>): the FO4 explosion VFX and sound the placed explosives use
    /// (<see cref="SpawnExplosionVfx"/>), on the center hex. Plasma and EMP blasts play FO4's own plasma and EMP grenade
    /// explosions instead (<see cref="SpawnFo4Burst"/>; CE also draws them with their own FRMs), the generic one without
    /// the FO4 data.
    /// </summary>
    private void ScheduleWeaponBlast(WeaponExploded blast, double delay)
    {
        if (_layout == null || _campaign == null || !HexNavigation.Valid(blast.CenterHex)) return;
        Vector3 position = Point(FalloutGrid.HexCenter(blast.CenterHex) - _layout.Origin, 0f);
        int map = _campaign.CurrentMap, elevation = _elevation;
        string? fo4 = Fo4BurstFor(blast.DamageType);
        void Detonate()
        {
            PlayExplosionSfx(false);
            if (fo4 == null || !SpawnFo4Burst(fo4, position, map, elevation)) SpawnExplosionVfx(position, false, map, elevation);
        }
        if (AnimateCombat) SchedulePresentation(delay, Detonate); else Detonate();
    }

    private void ScheduleExtraImpact(string attackerId, string targetId, int damage, int targetHpAfter, double impactDelay)
    {
        if (_combat == null || targetId.Equals("player", StringComparison.Ordinal)) return;
        CombatantState attacker = _combat.Get(attackerId);
        CombatantState target = _combat.Get(targetId);
        if (!_bodies.TryGetValue(targetId, out StaticBody3D? body) || !GodotObject.IsInstanceValid(body)) return;
        bool fatal = targetHpAfter <= 0;
        if (fatal && AnimateCombat) _pendingCorpseDeaths.Add(targetId);
        Vector3 attackerPos = CombatNode(attacker)?.GlobalPosition ?? CombatPoint(attacker, attacker.Hex);
        if (!AnimateCombat)
        {
            if (fatal) { _pendingCorpseDeaths.Remove(targetId); ApplyCorpseOrFallback(body, instant: true, DeathPresentationKind.RangedOrExplosion, attackerPos); }
            return;
        }
        int? targetPid = target.Pid;
        int targetGender = CombatantGender(target);
        int maxHp = target.Stats.MaxHitPoints;
        int variant = NextSfxVariant();
        SchedulePresentation(impactDelay, () =>
        {
            if (!GodotObject.IsInstanceValid(body)) return;
            if (fatal)
            {
                _pendingCorpseDeaths.Remove(targetId);
                PlaySfx(CombatSound(CombatSfxResolver.CritterDeath(targetPid, targetGender, true, variant, SfxExists), CombatSoundCue.CreatureDeath, critterPid: targetPid));
                ApplyCorpseOrFallback(body, instant: false, DeathPresentationKind.RangedOrExplosion, attackerPos);
            }
            else
            {
                TriggerHitReaction(body, attackerPos, damage, maxHp, HitLocation.Torso, WeaponAttackType.Ranged, false, DamageFlags.None);
            }
        });
    }

    private Node3D? CombatNode(CombatantState combatant) => combatant.IsPlayer ? _walkerNode : _bodies.GetValueOrDefault(combatant.Id);
    private Vector3 CombatPoint(CombatantState combatant, int hex) =>
        Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, combatant.IsPlayer ? 0 : Dimensions(PreviewKind.Critter).Y / 2);

    // One tween per node and event batch, so a creature walks its path and then strikes, in order.
    private Tween CombatTween(Node3D node)
    {
        if (!_combatTweens.TryGetValue(node, out Tween? tween)) _combatTweens[node] = tween = node.CreateTween();
        return tween;
    }
    private void Busy(double seconds) => _combatBusyUntil = Math.Max(_combatBusyUntil, Time.GetTicksMsec()) + (ulong)(seconds * 1000);

    // Backlog #19: creatures outside the fight walked during its turns. The world state moves their bodies at once; with
    // animation on they walk there hex by hex instead (the rig plays its walk cycle while its body travels), without
    // holding the fight: the turns go on while they walk, and a joiner's own moves queue after its walk.
    private void WalkWanderers(WorldTimeElapsed elapsed, HashSet<string> walked)
    {
        var starts = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        if (AnimateCombat)
            foreach (string key in elapsed.Wandered)
                if (_bodies.TryGetValue(key, out StaticBody3D? body) && GodotObject.IsInstanceValid(body)) starts[key] = body.Position;
        ShowWanderers(elapsed.Wandered); ShowWanderTraps();
        foreach (var (key, start) in starts)
        {
            if (!elapsed.Paths.TryGetValue(key, out int[]? path) || path.Length == 0) continue;
            StaticBody3D body = _bodies[key];
            Vector3 end = body.Position;
            body.Position = start;
            Tween tween = CombatTween(body);
            float height = Dimensions(PreviewKind.Critter).Y / 2;
            foreach (int hex in path) tween.TweenProperty(body, "position", Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, height), ScaledCombatStepSeconds);
            tween.TweenProperty(body, "position", end, 0);
            walked.Add(key);
        }
    }

    private void PlaceCombatant(CombatantState combatant, int[] path)
    {
        if (combatant.IsPlayer) { _travel?.MoveTo(combatant.Hex); RefreshNpcRouteView(); }
        else if (IsSmileyCombatant(combatant)) ProjectSmileyCombatPose(combatant.Id);
        if (CombatNode(combatant) is not { } node) return;
        if (!AnimateCombat) { node.Position = CombatPoint(combatant, combatant.Hex); return; }
        bool hoverRobot = combatant.Pid == KlamathCreatureCatalog.MrHandyPid;
        double step = hoverRobot ? ScaledCombatStepSeconds * 1.35 : ScaledCombatStepSeconds;
        Tween tween = CombatTween(node);
        for (int i = 0; i < path.Length; i++)
        {
            var pt = tween.TweenProperty(node, "position", CombatPoint(combatant, path[i]), step);
            if (hoverRobot)
                pt.SetTrans(Tween.TransitionType.Sine).SetEase(path.Length == 1
                    ? Tween.EaseType.InOut
                    : i == 0 ? Tween.EaseType.In : i == path.Length - 1 ? Tween.EaseType.Out : Tween.EaseType.InOut);
        }
        Busy(path.Length * step);
    }

    private void RestoreCombatPose(CombatantState actor)
    {
        if (actor.IsPlayer)
        {
            _travel!.Arrive(_travel.Location with { Hex = actor.Hex, Rotation = actor.Rotation });
            RefreshNpcRouteView();
        }
        SetHexCursor(null, CursorReady, false);
        if (CombatNode(actor) is not { } node || !IsInstanceValid(node)) return;
        node.Position = CombatPoint(actor, actor.Hex);
        if (node is StaticBody3D body) body.SetMeta("hex", actor.Hex);
        ActorRig? rig = actor.IsPlayer ? _playerRig : _creatureModels.GetValueOrDefault(actor.Id);
        if (rig == null || !IsInstanceValid(rig.Model)) return;
        // The reset is a snap. Do not let the rig interpret it as a new walk.
        ResetCombatAimAndLunge(rig);
        rig.Last = node.Position;
        rig.Lag = Vector3.Zero;
        rig.Moving = 0;
        rig.Yaw = rig.BaseYaw = CreatureYaw(FalloutGrid.Facing(actor.Rotation));
        rig.Model.Position = new Vector3(0, rig.Floor, 0);
        rig.Model.Rotation = new Vector3(0, rig.BaseYaw, 0);
    }

    private void ApplyKnockbackPresentation(CombatantState target, CombatantKnockedBack kb, double impactDelay)
    {
        if (target.IsPlayer) { _travel?.MoveTo(kb.ToHex); RefreshNpcRouteView(); }
        if (CombatNode(target) is not { } node || !GodotObject.IsInstanceValid(node)) return;
        if (node is StaticBody3D body) body.SetMeta("hex", kb.ToHex);
        Vector3 dest = CombatPoint(target, kb.ToHex);
        if (!AnimateCombat) { node.Position = dest; return; }
        double slideSeconds = Math.Clamp(kb.Distance * 0.22 / EffectiveAnimationSpeed, 0.16, 0.70);
        double totalHold = impactDelay + slideSeconds + (kb.StaysProne ? 0.35 : 0.65);
        Busy(totalHold);
        SchedulePresentation(impactDelay, () =>
        {
            if (!GodotObject.IsInstanceValid(node)) return;
            Tween slide = node.CreateTween();
            slide.SetEase(Tween.EaseType.Out);
            slide.SetTrans(Tween.TransitionType.Quad);
            slide.TweenProperty(node, "position", dest, slideSeconds);
            if (RigOf(node) is { Player: { } player } && IsInstanceValid(player) && player.HasAnimation("KnockedDown"))
            {
                player.ClearQueue();
                player.SpeedScale = (float)EffectiveAnimationSpeed;
                player.Stop();
                player.Play("KnockedDown", 0.08);
                if (!kb.StaysProne && player.HasAnimation("GetUp"))
                    player.Queue("GetUp");
            }
        });
    }

    private void ApplyStandUpPresentation(CombatantState combatant, Dictionary<string, double> actorOffsets)
    {
        if (!AnimateCombat || CombatNode(combatant) is not { } node || !GodotObject.IsInstanceValid(node)) return;
        if (RigOf(node) is not { Player: { } player } || !IsInstanceValid(player) || !player.HasAnimation("GetUp"))
        {
            double fallbackHold = Math.Clamp(0.35 / EffectiveAnimationSpeed, 0.20, 0.45);
            actorOffsets[combatant.Id] = actorOffsets.GetValueOrDefault(combatant.Id) + fallbackHold;
            Busy(fallbackHold);
            return;
        }
        double startDelay = actorOffsets.GetValueOrDefault(combatant.Id);
        double duration = Math.Clamp(player.GetAnimation("GetUp").Length / EffectiveAnimationSpeed, 0.35, 1.4);
        SchedulePresentation(startDelay, () =>
        {
            if (!GodotObject.IsInstanceValid(player)) return;
            player.ClearQueue();
            player.SpeedScale = (float)EffectiveAnimationSpeed;
            player.Play("GetUp", 0.10);
        });
        actorOffsets[combatant.Id] = startDelay + duration;
        Busy(duration);
    }

    private double LungeAndStrike(CombatantState attacker, CombatantState target, AttackResolved attack, CombatWeapon weapon,
        CriticalHit? crit, bool threwWeapon, BurstFired? burst, Dictionary<string, double> actorOffsets, double afterStep = 0, int? targetHex = null,
        CombatantState? strayTarget = null, bool dud = false)
    {
        if (CombatNode(attacker) is not { } node) return 0;
        bool fatal = attack.TargetHitPoints <= 0 && !target.IsPlayer;
        bool heavy = crit != null || attack.Location != HitLocation.Uncalled;
        DeathPresentationKind deathKind = ResolveDeathKind(crit?.Flags ?? DamageFlags.None, crit != null, weapon, attacker.Id);
        Vector3 attackerWorldPos = CombatPoint(attacker, attacker.Hex);
        Node3D? targetNode = CombatNode(target);

        if (!AnimateCombat)
        {
            if (fatal && targetNode is StaticBody3D corpseBody && GodotObject.IsInstanceValid(corpseBody))
            {
                _pendingCorpseDeaths.Remove(target.Id);
                ApplyCorpseOrFallback(corpseBody, instant: true, deathKind, attackerWorldPos);
            }
            return 0;
        }

        double attackerOffset = actorOffsets.GetValueOrDefault(attacker.Id);
        double startDelay = Math.Max(attackerOffset, afterStep);
        double hitFrameSeconds;
        Tween tween = CombatTween(node);
        if (startDelay > attackerOffset) tween.TweenInterval(startDelay - attackerOffset);
        bool preferHeavy = heavy || (weapon.Throws && threwWeapon);
        var profile = weapon.AttackType == WeaponAttackType.Ranged && !(threwWeapon || weapon.Throws) ? Firearm(weapon) : null;
        bool automatic = !dud && burst is { RoundsFired: > 1 } && profile is { AutomaticRpm: > 0 };
        double burstInterval = profile is { AutomaticRpm: > 0 } ? 60.0 / profile.AutomaticRpm / EffectiveAnimationSpeed : 0;
        if (HasAttackClips(node) && PrepareAttackAnimation(node, preferHeavy, weapon.Kick, burst != null)
            is { Clip: { } clip, DurationSeconds: var clipSeconds, HitFrameSeconds: var hf })
        {
            hitFrameSeconds = hf;
            double duration = Math.Max(.1, clipSeconds);
            bool shortenBurst = burstInterval > 0 && burst != null && PistolClipBase(clip) == profile!.Burst;
            if (shortenBurst)
                duration = Math.Min(duration, hf + (burst!.RoundsFired - 1) * burstInterval + .16 / EffectiveAnimationSpeed);
            void StartAttackPose()
            {
                PlayPreparedAttackAnimation(node, target.Id, clip);
                if (profile != null)
                    SetFirearmAttackAim(node, () => PistolTargetPoint(strayTarget ?? target,
                        strayTarget == null ? attack.Location : HitLocation.Torso, strayTarget?.Hex ?? targetHex), automatic);
                else
                    StartMeleeAttackLunge(node, target.Id, weapon, hf, duration);
            }
            if (startDelay <= 0.001) StartAttackPose();
            else tween.TweenCallback(Callable.From(StartAttackPose));
            tween.TweenInterval(duration);
            if (shortenBurst) tween.TweenCallback(Callable.From(() =>
            {
                if (RigOf(node) is { Player: { } player } rig && player.CurrentAnimation.ToString() == clip
                    && PistolStanceClip(rig, PistolReady) is { } ready)
                    player.Play(ready, .1);
            }));
            if (!dud && profile is { CycleAfterShot: true } && RigOf(node) is { Player: { } cyclingPlayer } cyclingRig
                && PistolHand(cyclingRig) is { } cyclingHand && PistolHandedClip(cyclingPlayer, profile.Cycle, cyclingHand) is { } cycle)
            {
                double cycleStart = startDelay + duration;
                double speed = EffectiveAnimationSpeed;
                SchedulePresentation(cycleStart, () =>
                {
                    if (IsInstanceValid(cyclingPlayer)) cyclingPlayer.Play(cycle, .08);
                });
                ScheduleFirearmActionSounds(cyclingRig, profile, profile.Cycle, cycleStart, FirearmCycleSounds);
                float eject = PistolEvent(cyclingRig, profile.Cycle, "EjectShellCasing", -1);
                if (profile.EjectsDuringCycle && eject >= 0)
                    SchedulePresentation(cycleStart + eject / speed, () => EjectFirearmCase(cyclingRig));
                double cycleDuration = cyclingPlayer.GetAnimation(cycle).Length / speed;
                tween.TweenInterval(cycleDuration);
                duration += cycleDuration;
            }
            actorOffsets[attacker.Id] = startDelay + duration;
            Busy(duration + .1);
        }
        else
        {
            double lunge = ScaledCombatLungeSeconds;
            hitFrameSeconds = lunge;
            Vector3 home = CombatPoint(attacker, attacker.Hex), toward = CombatPoint(attacker, targetHex ?? target.Hex) - home;
            if (toward.LengthSquared() >= 1e-6f)
            {
                tween.TweenProperty(node, "position", home + toward.Normalized() * .35f, lunge);
                tween.TweenProperty(node, "position", home, lunge * 1.4);
                actorOffsets[attacker.Id] = startDelay + lunge * 2.4;
                Busy(lunge * 2.4 + .15);
            }
        }

        if (fatal) _pendingCorpseDeaths.Add(target.Id);

        int variant = NextSfxVariant();
        bool secondary = burst != null || threwWeapon || weapon.Throws || weapon.Burst;
        bool throws = threwWeapon || weapon.Throws;
        bool pistol = profile != null;
        var (attackSfx, flightSfx) = profile != null ? (dud ? profile.Audio("Dry") : profile.Fire(variant), (string?)null)
            : CombatSfxResolver.WeaponAttack(weapon.SoundCode, secondary, throws, attacker.Pid, CombatantGender(attacker), variant, SfxExists);
        var (impactSfx, reactionSfx) = CombatSfxResolver.AttackImpact(weapon.SoundCode, secondary, attack.Hit, target.Pid, CombatantGender(target), variant, SfxExists);
        string? deathSfx = fatal ? CombatSfxResolver.CritterDeath(target.Pid, CombatantGender(target), heavy, variant, SfxExists) : null;
        // Bloco F audio review: the Fallout 4 set replaces what it covers (melee handling, ant, radscorpion and gecko cries).
        // Non-human creatures & robots without FO4 overrides (e.g. Mr. Handy, Sentry Bot, rats, Brahmin) keep their classic ACM SFX instead of human unarmed punches.
        bool creatureAttacker = Fo4CombatSounds.Category(CombatSoundCue.CreatureAttack, critterPid: attacker.Pid) != null
            || CombatSfxResolver.IsNonHumanCreature(attacker.Pid);
        if (!pistol) attackSfx = CombatSound(attackSfx, creatureAttacker ? CombatSoundCue.CreatureAttack : CombatSoundCue.WeaponSwing, weapon.SoundCode, attacker.Pid);
        if (throws) flightSfx = CombatSound(flightSfx, CombatSoundCue.ThrowFlight);
        if (pistol) impactSfx = null;
        else if (attack.Hit) impactSfx = CombatSound(impactSfx, CombatSoundCue.WeaponHit, weapon.SoundCode, attacker.Pid);
        if (attack.Hit) reactionSfx = CombatSound(reactionSfx, CombatSoundCue.CreatureHurt, critterPid: target.Pid);
        if (fatal) deathSfx = CombatSound(deathSfx, CombatSoundCue.CreatureDeath, critterPid: target.Pid);

        double releaseAt = startDelay + hitFrameSeconds;
        CombatantState projectileTarget = strayTarget ?? target;
        double flight = pistol && !dud
            ? PistolFlightSeconds(attackerWorldPos, CombatPoint(projectileTarget, strayTarget?.Hex ?? targetHex ?? target.Hex))
            : 0;
        if (automatic)
        {
            ScheduleFirearmBurst(node, projectileTarget, attack.Location, targetHex, burst!, profile!, releaseAt, flight, variant);
        }
        else SchedulePresentation(pistol ? releaseAt : startDelay, () =>
        {
            PlaySfx(attackSfx);
            if (dud) return;
            if (flightSfx != null && !string.Equals(flightSfx, attackSfx, StringComparison.OrdinalIgnoreCase))
                PlaySfx(flightSfx);
            if (pistol)
                ShowPistolShot(node, projectileTarget, attack.Hit || strayTarget != null, strayTarget != null ? HitLocation.Torso : attack.Location,
                    strayTarget?.Hex ?? targetHex, flight);
        });

        int? targetMaxHp = target.Stats.MaxHitPoints;
        HitLocation hitLocation = attack.Location;
        WeaponAttackType attackType = weapon.AttackType;
        DamageFlags critFlags = crit?.Flags ?? DamageFlags.None;
        bool wasCrit = crit != null;
        bool hit = attack.Hit;
        int damage = attack.Damage;
        int roll = attack.Roll;
        int chance = attack.Chance;
        string targetId = target.Id;

        double burstTime = automatic ? (burst!.RoundsFired - 1) * burstInterval : 0;
        double impactAt = releaseAt + burstTime + flight;
        SchedulePresentation(impactAt, () =>
        {
            PlaySfx(impactSfx);
            if (fatal)
            {
                _pendingCorpseDeaths.Remove(targetId);
                PlaySfx(deathSfx);
                if (targetNode is StaticBody3D body && GodotObject.IsInstanceValid(body))
                    ApplyCorpseOrFallback(body, instant: false, deathKind, attackerWorldPos);
                return;
            }
            PlaySfx(reactionSfx);
            if (targetNode == null || !IsInstanceValid(targetNode)) return;
            if (hit) TriggerHitReaction(targetNode, attackerWorldPos, damage, targetMaxHp.Value, hitLocation, attackType, wasCrit, critFlags);
            else TriggerMissReaction(targetNode, attackerWorldPos, target, attackType, roll, chance);
        });

        return impactAt;
    }

    private void ScheduleFirearmBurst(Node3D shooter, CombatantState target, HitLocation location, int? targetHex,
        BurstFired burst, FirearmProfile profile, double release, double flight, int variant)
    {
        double interval = 60.0 / profile.AutomaticRpm / EffectiveAnimationSpeed;
        // A short magazine uses individual source shots instead of the sustained sample.
        bool fullBurst = burst.RoundsFired == profile.BurstRecordingRounds;
        if (fullBurst) SchedulePresentation(release, () => PlaySfx(profile.Audio("Burst")));
        var hits = burst.Others.SelectMany(hit => Enumerable.Repeat(_combat!.Get(hit.TargetId), hit.Rounds)).ToArray();
        for (int i = 0; i < burst.RoundsFired; i++)
        {
            int shot = i;
            bool mainHit = shot < burst.MainHits;
            int extra = shot - burst.MainHits;
            CombatantState? other = !mainHit && extra < hits.Length ? hits[extra] : null;
            SchedulePresentation(release + interval * shot, () =>
            {
                if (!fullBurst) PlaySfx(profile.Fire(variant + shot), profile.BurstShotVolumeDb);
                ShowPistolShot(shooter, other ?? target, mainHit || other != null,
                    other == null ? location : HitLocation.Torso, other == null ? targetHex : other.Hex, flight, shot);
            });
        }
    }

    private string? _initiativePortraitId;
    private Texture2D? _initiativePortraitTexture;

    private Texture2D? PlayerPortraitTexture()
    {
        CharacterAppearance app = CharacterAppearanceCatalog.For(_campaign?.Character);
        if (_initiativePortraitId == app.Id && _initiativePortraitTexture != null)
            return _initiativePortraitTexture;
        _initiativePortraitId = app.Id;
        _initiativePortraitTexture = CharacterPresentationAssets.Portrait(app.Label) is { } namedPortrait
            ? _resources.Own(namedPortrait)
            : null;
        if (_initiativePortraitTexture == null && app.Portrait != null && app.PortraitRegion is { Length: 4 } r && ResourceLoader.Exists(app.Portrait))
        {
            var imgTex = GD.Load<Texture2D>(app.Portrait);
            if (imgTex != null)
                _initiativePortraitTexture = _resources.Own(new AtlasTexture { Atlas = imgTex, Region = new(r[0], r[1], r[2], r[3]), FilterClip = true });
        }
        return _initiativePortraitTexture;
    }

    private void FocusCombatantById(string id)
    {
        if (_combat == null) return;
        if (id == "player" && _walkerNode != null && IsInstanceValid(_walkerNode))
        {
            SetCameraFollow(true);
            _focus = new Vector3(_walkerNode.Position.X, .4f, _walkerNode.Position.Z);
            UpdateCamera();
            return;
        }
        if (_bodies.TryGetValue(id, out StaticBody3D? body) && IsInstanceValid(body))
        {
            SetCameraFollow(false);
            _focus = new Vector3(body.Position.X, Dimensions(PreviewKind.Critter).Y * .35f, body.Position.Z);
            UpdateCamera();
        }
    }

    private void RefreshCombatView()
    {
        RefreshModularHud();
        _hud.InitiativeBar.Refresh(_combat, CombatName, PlayerPortraitTexture(),
            _presentingTurnActorId, _presentingTurnRound > 0 ? _presentingTurnRound : null, _presentingTurnOrder, IsSmileyCombatAlly);
        if (_combat == null) { _hud.Combat(false, "", "", false); ClearCombatCoverIndicators(); return; }
        RefreshCombatCoverIndicators();
        CombatantState player = _combat.Get("player");
        CombatTurnState turn = _combat.Turn;
        string? displayActiveId = _presentingTurnActorId ?? turn.ActiveId;
        int displayRound = _presentingTurnRound > 0 ? _presentingTurnRound : turn.Round;
        string State(CombatantState c) => (Conditions(c.Conditions) is { Length: > 0 } words ? $" · {words}" : "")
            + (c.Alive && c.YieldsBelowHalf && c.HitPoints < c.Stats.MaxHitPoints / 2 ? " · pronto para se render" : "");
        string Line(CombatantState c) => $"{CombatName(c.Id)}: {(c.Alive ? $"{c.HitPoints}/{c.Stats.MaxHitPoints} HP · AC {c.EffectiveArmorClass}{State(c)}" : "morto")}";
        string foes = string.Join("   ", _combat.Combatants.Where(c => !c.DudeParty && !IsSmileyCombatAlly(c) && (c.ParticipatingInCombat || !c.Alive)).Select(Line));
        string escort = string.Join("   ", _combat.Combatants.Where(IsSmileyCombatAlly).Select(Line));
        // CMP-001: the party's line (HP, AP, AC), played by hand on its own turns.
        string party = string.Join("   ", _combat.Combatants.Where(c => c.PartyMember).Select(c => c.Alive ? $"{Line(c)} · {c.ActionPoints}/{c.Stats.MaxActionPoints} AP" : Line(c)));
        bool mine = _presentingTurnActorId == null && _combat.Active?.IsPlayer == true;
        CombatantState? ally = _presentingTurnActorId == null && _combat.Active is { PartyMember: true } member ? member : null;
        CombatantState? yieldingFoe = mine ? _combat.Combatants.FirstOrDefault(c => !c.DudeParty && !IsSmileyCombatAlly(c)
            && c.Alive && c.YieldsBelowHalf && c.HitPoints < c.Stats.MaxHitPoints / 2) : null;
        _hud.Combat(true, $"COMBATE · Rodada {displayRound} · {(mine ? "seu turno" : ally != null ? $"turno de {CombatName(ally.Id)} (você controla)" : $"turno de {CombatName(displayActiveId!)}")}",
            $"Você: {player.HitPoints}/{player.Stats.MaxHitPoints} HP · {player.ActionPoints}/{player.Stats.MaxActionPoints} AP · AC {player.EffectiveArmorClass} · {_combatWeapon.Name}{(player.HealingDoses > 0 ? $" · Healing Powder ×{player.HealingDoses}" : "")}{(player.Poison.Active ? $" · envenenado ({player.Poison.Level})" : "")}{State(player)}"
            + (party.Length > 0 ? $"\nGrupo: {party}" : "") + (escort.Length > 0 ? $"\nAliado: {escort}" : "") + $"\n{foes}", mine || ally != null);
        if (ally != null && _combatHoverKey.Length == 0)
            _hud.CombatPreview($"Turno de {CombatName(ally.Id)}: clique no chão para mover ({ally.ActionPointsPerHex} AP por hex) ou na criatura para atacar. Espaço encerra o turno dele.");
        if (mine && _combatHoverKey.Length == 0) _hud.CombatPreview(yieldingFoe != null
            ? $"{CombatName(yieldingFoe.Id)} está abaixo da metade do HP ({yieldingFoe.HitPoints}/{yieldingFoe.Stats.MaxHitPoints}) — pressione Espaço (Fim do Turno) para ele se render. Continuar atacando pode matá-lo."
            : $"Clique no chão para mover ({player.ActionPointsPerHex} AP por hex) ou na criatura para atacar. Espaço encerra o turno; Enter sai do combate longe da percepção das criaturas."
                + (player.HealingDoses > 0 ? $" H usa Healing Powder ({CombatSession.InventoryCost(player)} AP)." : "")
                + (player.AlternateWeapon != null ? $" X troca para {player.AlternateWeapon.Name}." : "")
                + (_combat.InventoryOpen ? " Bolsa aberta: trocar o que está nas mãos não custa mais AP." : $" B abre a bolsa ({CombatSession.InventoryCost(player)} AP)."));
    }

    private void FinishCombat()
    {
        _finishAfterPresentation = false;
        _manualTargetMode = false;
        SetHexCursor(null, CursorReady, false);
        CloseCalledShot();
        CloseOverwatch();
        CombatSession fight = _combat!;
        int levelBefore = _campaign!.Level;
        _combat = null; _combatBusyUntil = 0; _presentingTurnActorId = null; _presentingTurnRound = 0; _presentingTurnOrder = null; _lastLoggedCombatRound = 0; _lastLoggedTurnActorId = null; ClearCombatTargetPresentation(); ClearCombatCoverIndicators(); _encounterCheckedHex = -1; KillCombatTweens(); _combatGroundPending = null; _combatGroundHover = false;
        CombatCommitStatus status = _campaign!.CommitCombat(fight);
        _hud.Combat(false, "", "", false);
        _hud.InitiativeBar.Refresh(null, CombatName, null);
        if (AnimateCombat) PlaySfx(CombatSfxResolver.CombatEnd);
        RefreshModularHud();
        if (status == CombatCommitStatus.PlayerDefeated)
        {
            ClearPresentationQueue(flushPendingDeaths: true);
            ResetWalker();
            NavigationStatus("Você foi derrotado · a prévia voltou ao início do Templo.");
            GD.Print("COMBAT_LOST");
            return;
        }
        if (status != CombatCommitStatus.Ready) { ClearPresentationQueue(flushPendingDeaths: true); ResetWalker(); NavigationStatus($"Resultado do combate recusado ({status}) · prévia reiniciada."); return; }
        // In-place synchronization preserves _world, playing death animations and SFX without frame hitch or ghost walk.
        SyncWorldAfterCombat();
        ShowDeathScriptLines();
        RefreshRatCollapse();
        CombatantState player = fight.Get("player");
        if (fight.Left)
        {
            NavigationStatus($"Você saiu do combate · {fight.Combatants.Count(c => !c.IsPlayer && c.Alive)} criatura(s) de pé onde estão"
                + (fight.Turn.ExperienceAwarded > 0 ? $" · +{fight.Turn.ExperienceAwarded} XP" : "") + $" · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP{LevelUpText(levelBefore)}");
            GD.Print($"COMBAT_LEFT: {fight.Turn.ExperienceAwarded} XP, player {player.HitPoints} HP, round {fight.Turn.Round}");
            return;
        }
        string? duel = DuelOutcomeText(fight);
        if (_campaign.TempleDuel == TempleDuelOutcome.Yielded && (!_test || _blocoBTest))
            SetTemplePlayback(true);
        NavigationStatus(duel != null ? $"{duel} · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP{LevelUpText(levelBefore)}"
            : $"Vitória · +{fight.Turn.ExperienceAwarded} XP · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP{LevelUpText(levelBefore)} · salve com K para guardar o resultado");
        GD.Print($"COMBAT_WON: {fight.Turn.ExperienceAwarded} XP, player {player.HitPoints} HP, round {fight.Turn.Round}");
    }

    private void SyncWorldAfterCombat()
    {
        if (_campaign == null || _layout == null || _map == null || _doors == null || _travel == null)
        {
            BuildWorld();
            return;
        }
        CloseBag(); CloseInventory(); CloseLoot();
        _layout = ProjectTempleLayout(_layout);
        foreach (PreviewObject obj in _layout.Objects)
        {
            if (!_bodies.TryGetValue(obj.Source.Key, out StaticBody3D? body) || !IsInstanceValid(body))
            {
                BuildWorld();
                return;
            }
            _lookup[body.GetInstanceId()] = obj;
            body.SetMeta("hex", obj.Source.Header.Tile);
            body.Position = Point(obj.Position, Dimensions(obj.Kind).Y / 2);
            ConfigureActiveTempleBody(obj, body);
            if (obj.Kind == PreviewKind.Critter)
            {
                bool defeated = FriendlyIsCorpse(obj);
                if (_creatureModels.TryGetValue(obj.Source.Key, out ActorRig? rig) && IsInstanceValid(rig.Model))
                {
                    ResetCombatAimAndLunge(rig);
                    rig.Last = body.Position;
                    rig.Lag = Vector3.Zero;
                    if (!defeated)
                    {
                        rig.Yaw = CreatureYaw(FalloutGrid.Facing(obj.Source.Header.Rotation));
                        rig.BaseYaw = rig.Yaw;
                    }
                }
                if (defeated)
                {
                    body.SetMeta("defeated", true);
                    if (_pendingCorpseDeaths.Contains(obj.Source.Key))
                    {
                        if (body.GetChildOrNull<CollisionShape3D>(1) is { } col && _shapes.TryGetValue(PreviewKind.Critter, out BoxShape3D? corpseShape))
                        {
                            col.Shape = corpseShape;
                            col.Position = Vector3.Zero;
                        }
                    }
                    else
                    {
                        ApplyCorpseOrFallback(body, instant: !AnimateCombat, DeathPresentationKind.Normal, null);
                    }
                }
            }
        }
        _navigation = _doors.Navigation(_elevation);
        int playerHex = _travel.Location.Hex;
        if (_elevation != _travel.Location.Elevation || !_navigation.Walkable(playerHex) || _walkerNode == null || !IsInstanceValid(_walkerNode))
        {
            BuildWorld();
            return;
        }
        _walker = new HexWalker(_navigation, playerHex);
        _walkerNode.Position = Point(_walker.Position - _layout.Origin, 0);
        if (_playerRig != null && IsInstanceValid(_playerRig.Model))
        {
            ResetCombatAimAndLunge(_playerRig);
            _playerRig.Last = _walkerNode.Position;
            _playerRig.Lag = Vector3.Zero;
            _playerRig.Moving = 0;
        }
        ClearRouteHover();
        ClearRouteVisual();
        _committedRoute = Array.Empty<int>();
        _navigationStale = false;
        ApplyDoorVisuals();
        ApplyCombatCover();
        ApplyFilters();
        RefreshReachability();
        UpdateWalkerPosition();
        RefreshPlacedUses();
        RefreshGroundItems();
        RefreshTrapPlates();
        RefreshContainerVisuals(true);
        BuildAppliedSceneryVisuals();
        if (_selected != null)
        {
            PreviewObject? reselected = _layout.Objects.FirstOrDefault(o => o.Source.Key == _selected.Source.Key && VisibleObject(o));
            if (reselected != null) SelectObject(reselected);
            else ClearSelection();
        }
        RefreshActiveTempleHud();
        RefreshDoorAction();
        UpdatePlayerSpear();
    }

    // CE shows message 600 per level gained; unspent skill points and perks wait for a character screen.
    private string LevelUpText(int levelBefore)
    {
        if (_campaign == null || _campaign.Level <= levelBefore) return "";
        var gains = CharacterProgression.Gains(_campaign.Character, levelBefore, _campaign.Level);
        return $" · subiu para o nível {_campaign.Level}: +{gains.Sum(g => g.HitPoints)} HP, +{gains.Sum(g => g.SkillPoints)} pontos de perícia"
            + (gains.Any(g => g.PerkAvailable) ? ", perk disponível" : "");
    }

    private void DiscardCombat()
    {
        _finishAfterPresentation = false;
        _manualTargetMode = false;
        CloseCalledShot();
        CloseOverwatch();
        ClearPresentationQueue(flushPendingDeaths: true);
        KillCombatTweens();
        if (_combat == null) { UpdatePlayerSpear(); RefreshModularHud(); return; }
        _campaign?.AbandonCombat();
        _combat = null; _combatBusyUntil = 0; _presentingTurnActorId = null; _presentingTurnRound = 0; _presentingTurnOrder = null; _lastLoggedCombatRound = 0; _lastLoggedTurnActorId = null; ClearCombatTargetPresentation(); ClearCombatCoverIndicators(); _encounterCheckedHex = -1; _combatGroundPending = null; _combatGroundHover = false; _hud.Combat(false, "", "", false);
        _hud.InitiativeBar.Refresh(null, CombatName, null);
        UpdatePlayerSpear();
        RefreshModularHud();
    }

    // Presentation of fallen source critters: lying down, darker, still selectable; WorldSession frees their hex.
    private void ApplyCombatCorpses()
    {
        if (_campaign == null || _layout == null) return;
        foreach (PreviewObject obj in _layout.Objects.Where(FriendlyIsCorpse))
        {
            StaticBody3D body = _bodies[obj.Source.Key];
            body.SetMeta("defeated", true);
            if (ApplyCreatureCorpse(body)) continue;
            var main = body.GetChild<MeshInstance3D>(0);
            main.RotationDegrees = new Vector3(0, 0, 90); main.Position = new Vector3(0, .25f - body.Position.Y, 0);
            main.MaterialOverride = EntityMaterial("5b3a33");
            body.SetMeta("defeated", true);
        }
    }

    private async Task CheckCombat()
    {
        _checkingNavigation = true;
        bool encounters = _combatEncounters, grid = _showNavigationGrid;
        try
        {
            ResetWalker(); ToggleWalkMode(); SetNavigationGrid(false);
            string checkpointBefore = File.Exists(CheckpointPath) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(CheckpointPath))) : "";
            // The first door opens the way to the ants of the first chambers.
            RequestWalk(24508); CompleteReadabilityWalk(); UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            FinishDoorAnimations();
            int xpBefore = _campaign!.Experience;
            if (_campaign.PlayerWeapon().Pid != null) throw new InvalidDataException("An empty bag must fight bare-handed.");
            // The only weapon of the temple is the spear in a container behind the locked door; carry it, and the
            // Healing Powder ID 106 of pot 206348, as if collected.
            var spear = _campaign.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
                .SelectMany(o => o.Inventory.Select(e => (Owner: o, Item: e.Object))).Single(p => p.Item.Header.Pid == 7);
            MapObject pot = _campaign.Current.Items.Containers.Single(o => o.Offset == HealingPotOffset);
            MapObject powder = pot.Inventory.Select(e => e.Object).Single(i => i.Header.Pid == HealingDrugProfile.Pid && i.Header.Id == 106);
            _campaign.Current.Items.Restore(new[] { new TakenItem(spear.Owner.Key, spear.Item.Key, 1), new TakenItem(pot.Key, powder.Key, 1) });
            if (_campaign.HealingDoses != 1) throw new InvalidDataException("The original Healing Powder is not a supported dose.");
            // Carrying is not wielding (FO2's hand slots): the bag puts the spear into the left hand.
            if (_campaign.PlayerWeapon().Pid != null) throw new InvalidDataException("A carried spear was wielded without the bag.");
            OpenBag();
            if (_bag?.Select(_campaign.Carried.Single(c => c.Source.Key == spear.Item.Key)) != true) throw new InvalidDataException("The spear is missing from the bag.");
            ((Button)_bag.FindChild("WieldLeftAction", true, false)).EmitSignal(Button.SignalName.Pressed);
            CloseBag();
            if (_campaign.Held(Hand.Left)?.ItemKey != spear.Item.Key || _campaign.PlayerWeapon().Pid != 7 || !HandsLine().Contains("(ativa)"))
                throw new InvalidDataException("The bag did not put the spear into the left hand.");
            var ants = _layout.Objects.Where(o => o.Source.Header.Pid == 0x0100017E && o.Source.Header.Elevation == 0).ToArray();
            // Walk toward the first reachable ant with encounters on: the actor stops on a whole hex once the ant sees it.
            int target = -1;
            foreach (PreviewObject candidate in ants.OrderBy(o => o.Source.Offset))
            {
                target = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(candidate.Source.Header.Tile, d) ?? -1)
                    .Where(t => t >= 0 && _reachable!.Distance(t) > 5).OrderBy(t => _reachable!.Distance(t)).FirstOrDefault(-1);
                if (target >= 0) break;
            }
            if (target < 0) throw new InvalidDataException("No reachable approach to an elevation-0 ant.");
            _combatEncounters = true; _combatSeed = 2026;
            if (RequestWalk(target).Status != RouteStatus.Ready) throw new InvalidDataException("Approach route unavailable.");
            for (int i = 0; i < 400 && !InCombat; i++)
            {
                if (_walker!.Moving) { _checkingNavigation = false; AdvanceWalker(.2); _checkingNavigation = true; }
                UpdateCombat(0);
                if (!InCombat && !_walker.Moving) throw new InvalidDataException("Walk ended without an encounter.");
            }
            if (_combat == null) throw new InvalidDataException("Approaching the ant did not start combat.");
            PreviewObject ant = _layout!.Objects.Single(o => o.Source.Key == _combat.Turn.Order[0]);
            int perception = CritterSight.Perception(CritterPrototypeData.Read(_campaign.Current.Map.Prototypes.Single(p => p.Pid == ant.Source.Header.Pid)));
            if (_walker!.Moving || !WorldSession.EncounterPids.Contains(ant.Source.Header.Pid) || _combat.Get("player").Hex != _campaign.Location.Hex
                || !CritterSight.Sees(ant.Source, perception, _campaign.Location.Hex, _campaign.Current.Doors.Navigation(_campaign.Location.Elevation)))
                throw new InvalidDataException("Combat started mid-step, unseen or with the wrong initiator.");
            // Every creature that saw the actor joins (each one's critter_p_proc attacks on sight), plus any nearby creature pulled in mid-fight.
            var foes = new HashSet<string>(_combat.Combatants.Where(c => !c.IsPlayer).Select(c => c.Id), StringComparer.Ordinal);
            // Their scripts' AI packets drive them (zclrat Rat 7, zclscorp Scorpion 8).
            if (_combat.Combatants.Where(c => !c.IsPlayer).Any(c => c.Ai?.Number != WorldSession.ScriptPackets[c.Pid!.Value]))
                throw new InvalidDataException("A creature in the fight lacks its script's ai.txt packet.");
            var hud = (Control)_hud.FindChild("CombatBar", true, false);
            if (!hud.Visible || _world.FindChildren("CombatHitPoints", recursive: true, owned: false).Count != 0)
                throw new InvalidDataException("Combat HUD missing or unwanted overhead HP labels remain.");
            // Hover/click checks need the same framing even without a screenshot in headless mode.
            _focus = (_walkerNode!.Position + _bodies[ant.Source.Key].Position) / 2; _camera.Size = 16; UpdateCamera();
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "combat-start.png"));
            // World actions wait for the fight; refused actions leave the session unchanged.
            int hexBefore = _campaign.Location.Hex;
            SaveCheckpoint(); UseExit(); SetArchitecture(!_architectureEnabled);
            if (RequestWalk(28906).Status != RouteStatus.Busy || TryInspectionElevation(1) || _campaign.Location.Hex != hexBefore || !InCombat
                || checkpointBefore != (File.Exists(CheckpointPath) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(CheckpointPath))) : ""))
                throw new InvalidDataException("World actions or a mid-fight save leaked into combat.");
            // One animated creature turn: the next action waits for the tweens, which end on the logical hex.
            if (_combat.Active is { IsPlayer: false } mover)
            {
                _forceCombatAnimation = true;
                Node3D node = _bodies[mover.Id];
                UpdateCombat(EnemyTurnDelay);
                bool waited = Time.GetTicksMsec() < _combatBusyUntil;
                CombatantState? nextActor = _combat?.Active;
                UpdateCombat(EnemyTurnDelay);
                if (!waited || _combat != null && _combat.Active != nextActor) throw new InvalidDataException("Creature turn did not wait for its animation.");
                // Check completion in engine time too: slow startup/headless frames can lag the wall-clock guard.
                for (int frame = 0; frame < 240 && (Time.GetTicksMsec() < _combatBusyUntil || _combatTweens.Values.Any(t => t.IsValid() && t.IsRunning())); frame++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                for (int frame = 0; frame < 3; frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (_combatTweens.Values.Any(t => t.IsValid() && t.IsRunning())) throw new InvalidDataException("Animated creature exceeded the bounded tween wait.");
                if (node.Position.DistanceTo(CombatPoint(mover, mover.Hex)) > .01f) throw new InvalidDataException("Animated creature did not end on its logical hex.");
                _forceCombatAnimation = false;
            }
            int rounds = 0; bool healed = false;
            for (int guard = 0; guard < 300 && InCombat; guard++)
            {
                foreach (CombatantState c in _combat!.Combatants) if (!c.IsPlayer) foes.Add(c.Id);
                if (_combat.Active is { IsPlayer: false }) { UpdateCombat(EnemyTurnDelay); continue; }
                CombatantState player = _combat.Get("player"), foe = _combat.Combatants.First(c => !c.IsPlayer && c.Alive);
                if (!healed)
                {
                    // Enter is refused while the creatures beside the player still perceive it (combatAttemptEnd).
                    using (var enter = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Enter }) _UnhandledInput(enter);
                    if (!InCombat || _combat.Left || !_combat.AwareEnemies(player).Any()) throw new InvalidDataException("Enter left a fight the creatures still perceive.");
                    // H takes the dose for 4 AP; a second dose this turn is refused for lack of AP and of powder.
                    int apBefore = player.ActionPoints; healed = true;
                    using var heal = new InputEventKey { Pressed = true, PhysicalKeycode = Key.H }; _UnhandledInput(heal);
                    if (player.ActionPoints != apBefore - CombatSession.InventoryActionPoints || player.HealingDoses != 0 || _combat.Log.OfType<HealingUsed>().Count() != 1
                        || _campaign.HealingDoses != 1) throw new InvalidDataException("H did not take one dose for 4 AP inside the fight only.");
                    _UnhandledInput(heal);
                    if (player.ActionPoints != apBefore - CombatSession.InventoryActionPoints || _combat.Log.OfType<HealingUsed>().Count() != 1)
                        throw new InvalidDataException("A refused second dose changed the fight.");
                    continue;
                }
                Vector3 foePoint = _bodies[foe.Id].GlobalPosition + Vector3.Up * .2f;
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                CombatActionPreview attack = _combat.Preview(CombatActionProposal.Attack("player", foe.Id));
                if (attack.Status == CombatActionStatus.Ready)
                {
                    _combatHoverKey = ""; CombatHoverAtScreen(_camera.UnprojectPosition(foePoint));
                    if (!_hud.CombatPreviewText.Contains($"{attack.ToHit!.Chance}%")) throw new InvalidDataException("Hover preview differs from the rules: " + _hud.CombatPreviewText);
                    CombatClickAtScreen(_camera.UnprojectPosition(foePoint));
                }
                else if (attack.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, foe.Hex) <= _combatWeapon.Range) is { Length: > 0 } path)
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move("player", path[player.StepsAffordable(path.Length) - 1])));
                else { using var space = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Space }; _UnhandledInput(space); rounds++; }
                if (_combat != null && _walkerNode!.Position.DistanceTo(Point(FalloutGrid.HexCenter(_combat.Get("player").Hex) - _layout!.Origin, 0)) > .001f)
                    throw new InvalidDataException("Actor marker does not follow the combat position.");
            }
            if (InCombat) throw new InvalidDataException("Seeded fight did not end.");
            if (!foes.All(f => _campaign.IsDefeated(_campaign.CurrentMap, f))) throw new InvalidDataException("Seeded fight was lost; expected the documented victory.");
            if (_combatWeapon.Pid != 7 || !_combatWeapon.Name.Contains("Spear", StringComparison.OrdinalIgnoreCase) || _combatWeapon.Range != 2)
                throw new InvalidDataException($"The carried spear was not used ({_combatWeapon.Name}).");
            var sources = _campaign.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => foes.Contains(o.Key)).ToArray();
            int reward = sources.Sum(o => CritterPrototypeData.Read(_campaign.Current.Map.Prototypes.Single(p => p.Pid == o.Header.Pid)).Experience);
            if (_campaign.Experience != xpBefore + reward || _campaign.CombatExperience != reward) throw new InvalidDataException("Creature XP was not awarded once.");
            if (_campaign.HealingDoses != 0 || _campaign.Current.Items.Balance(pot.Key, powder.Key) is not { Consumed: 1, Carried: 0 } || _campaign.PlayerWeapon().Pid != 7)
                throw new InvalidDataException("The dose taken in the won fight was not used up, or the spear went with it.");
            MapObject corpse = _campaign.EffectiveObject(_campaign.CurrentMap, _campaign.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Single(o => o.Key == ant.Source.Key));
            if (!_navigation!.Walkable(corpse.Header.Tile) || !_bodies[ant.Source.Key].HasMeta("defeated")
                || _bodies[ant.Source.Key].Position.DistanceTo(Point(FalloutGrid.HexCenter(corpse.Header.Tile) - _layout!.Origin, Dimensions(PreviewKind.Critter).Y / 2)) > .001f)
                throw new InvalidDataException("Corpse is not shown where it fell or still blocks.");
            if (_hud.FindChild("CombatBar", true, false) is Control { Visible: true }) throw new InvalidDataException("Combat HUD stayed open.");
            if (_capture != null) { _focus = _walkerNode!.Position; _camera.Size = 18; UpdateCamera(); await Capture(Path.ChangeExtension(_capture, "combat-victory.png")); }
            // Checkpoint v11 keeps the outcome: save, reset (the ant returns), load (the corpse, XP and used powder return).
            int corpseHex = corpse.Header.Tile; int? hitPoints = _campaign.PlayerHitPoints;
            SaveCheckpoint();
            WorldCheckpoint saved = CheckpointFile.Read(CheckpointPath);
            if (saved.Version != 14 || saved.Combat is not { } combat || combat.Experience != reward || combat.PlayerHitPoints != hitPoints
                || !combat.Defeated.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(foes.OrderBy(k => k, StringComparer.Ordinal))
                || combat.Defeated.Single(d => d.Key == ant.Source.Key).Hex != corpseHex
                || saved.Areas.Single(a => a.Map == _campaign.CurrentMap).Consumed?.SingleOrDefault() != new ConsumedItem(pot.Key, powder.Key, 1))
                throw new InvalidDataException("Checkpoint v11 did not record the won fight or the used powder.");
            ResetWalker();
            if (_campaign.HasCombatOutcome || foes.Any(f => _campaign.IsDefeated(_campaign.CurrentMap, f)) || InCombat) throw new InvalidDataException("Reset kept the combat outcome.");
            LoadCheckpoint();
            if (!foes.All(f => _campaign.IsDefeated(_campaign.CurrentMap, f)) || _campaign.Experience != xpBefore + reward || _campaign.PlayerHitPoints != hitPoints
                || !_bodies[ant.Source.Key].HasMeta("defeated") || !_navigation!.Walkable(corpseHex) || InCombat || _campaign.HealingDoses != 0 || _campaign.PlayerWeapon().Pid != 7)
                throw new InvalidDataException("Loading checkpoint v11 lost the corpse, XP, HP or the used powder.");
            ResetWalker();
            MapLayoutWriter.Verify(_map!);
            GD.Print($"COMBAT_SLICE_OK: PID 0x{ant.Source.Header.Pid:X8} {ant.Source.Key} saw the actor at hex {hexBefore} ({foes.Count} creature(s) joined, driven by their ai.txt packets), spear put into the left hand from the bag, Healing Powder taken with H for 4 AP and used up on commit, animated creature turn awaited, seeded fight won in {rounds + 1}+ player turns, {reward} XP once, corpse freed its hex, world actions and mid-fight save refused, checkpoint v11 save/reset/load round trip; source bytes verified.");
        }
        finally { _forceCombatAnimation = false; _combatEncounters = encounters; _combatSeed = null; DiscardCombat(); SetNavigationGrid(grid); _checkingNavigation = false; }
    }
}
