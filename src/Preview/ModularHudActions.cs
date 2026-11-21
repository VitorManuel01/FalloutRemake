using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private AcceptDialog? _modularWindow;

    private void ConnectModularHudActions()
    {
        var hud = _hud.Modular;
        hud.InventoryRequested = OpenBag; hud.CharacterRequested = OpenSkillSheet;
        hud.SwapHandRequested = ActivateHudPrimarySlot;
        hud.AttackModeRequested = SwitchActiveHandFromHud;
        hud.CycleAttackModeRequested = CycleWeaponAttackMode;
        hud.EndTurnRequested = EndCombatTurn; hud.EndCombatRequested = LeaveCombat;
        hud.OverwatchRequested = OpenOverwatch;
        hud.UndoMoveRequested = UndoCombatMove;
        hud.MenuRequested = OpenHudMenu; hud.MapRequested = OpenHudMap; hud.PipRequested = OpenHudPip; hud.SkilldexRequested = OpenHudSkilldex;
        _hud.InitiativeBar.CombatantClicked = FocusCombatantById;
    }
    private void ActivateHudPrimarySlot()
    {
        if (_campaign == null || InspectorOpen) return;
        var fighter = _combat?.Get("player");
        var hand = fighter == null ? _campaign.ActiveHand : fighter.RightHandActive ? Hand.Right : Hand.Left;
        if (_campaign.HoldsUsableItem(hand) && _campaign.HeldCarried(hand) is { } usable)
        {
            OpenExplosivePreparation(usable, fromHud: true);
            return;
        }
        StartManualCombat();
    }
    private void SwitchActiveHandFromHud()
    {
        if (_campaign == null) return;
        if (InCombat) SwitchCombatHand(); else SwitchUnarmedHand();
    }
    private void CloseModularWindow()
    {
        if (_modularWindow == null || !GodotObject.IsInstanceValid(_modularWindow)) { _modularWindow = null; return; }
        _modularWindow.Hide(); _modularWindow.QueueFree(); _modularWindow = null;
    }
    private NativeInterfaceCanvas? NativeHudWindow(string title, string role, float preferredScale = 1.6f, Rect2[]? artworkRegions = null)
    {
        if (_modularWindow?.Visible == true) { CloseModularWindow(); return null; }
        if (InspectorOpen) return null;
        ClearRouteHover(); GetTree().Root.GuiEmbedSubwindows = true;
        Vector2 native = ClassicInterfaceAssets.Get(role).NativeSize;
        if (artworkRegions != null) native = new(artworkRegions.Max(r => r.Size.X), artworkRegions.Sum(r => r.Size.Y));
        Vector2 artworkPadding = role == "menu" ? new(13, 16) : Vector2.Zero;
        native += artworkPadding * 2;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Min(preferredScale, Math.Min(viewport.X * .9f / native.X, viewport.Y * .9f / native.Y));
        var size = new Vector2I((int)(native.X * scale), (int)(native.Y * scale));
        var dialog = new AcceptDialog { Name = "ModularHudWindow", Title = title, Size = size,
            Exclusive = true, Transient = true, Borderless = true, Unresizable = true, Theme = _hud.GetChild<Control>(0).Theme };
        _modularWindow = dialog; _hud.AddChild(dialog); dialog.GetOkButton().Hide();
        dialog.Confirmed += CloseModularWindow; dialog.Canceled += CloseModularWindow; dialog.CloseRequested += CloseModularWindow;
        ClassicInterfaceSkin.Apply(dialog, role, new Rect2());
        var canvas = new NativeInterfaceCanvas { Name = "OriginalInterfaceCanvas", Role = role, ArtworkRegions = artworkRegions,
            ArtworkPadding = artworkPadding, FrameRole = role == "menu" ? "menu.frame" : null }; dialog.AddChild(canvas);
        Callable.From(() =>
        {
            if (_modularWindow != dialog) return;
            dialog.PopupCenteredClamped(size, .9f); canvas.FitWindow();
            if (role == "skilldex" && _hud.Modular.FindChild("HudSkilldex", true, false) is Control anchor)
            {
                Rect2 button = anchor.GetGlobalRect();
                dialog.Position = new((int)Math.Clamp(button.End.X - size.X, 8, Math.Max(8, viewport.X - size.X - 8)),
                    (int)Math.Clamp(_hud.Modular.ScreenRect.Position.Y - size.Y, 8, Math.Max(8, viewport.Y - size.Y - 8)));
            }
        }).CallDeferred();
        return canvas;
    }
    private Action HudCommand(Action command, bool close = true)
    {
        var window = _modularWindow; Guid? token = _campaign?.SessionToken;
        return () => { if (_modularWindow != window || _campaign?.SessionToken != token) return; if (close) CloseModularWindow(); command(); };
    }
    private void OpenHudMenu()
    {
        var canvas = NativeHudWindow("Menu", "menu", 1.6f, new[] { new Rect2(0, 0, 191, 164), new Rect2(0, 205, 191, 37) }); if (canvas == null) return;
        void Entry(int row, string id, string text, Action action, bool enabled = true) =>
            canvas.Button(id, text, new(17, 19 + row * 41, 182, 33), HudCommand(action), enabled);
        Entry(0, "HudSave", "SAVE GAME", () => OpenHudCheckpoint(false), _campaign != null && !InCombat && _walker?.Moving != true);
        Entry(1, "HudLoad", "LOAD GAME", () => OpenHudCheckpoint(true), _campaign != null && Slots.AnyOccupied);
        Entry(2, "HudOptions", "PREFERENCES", OpenHudOptions);
        Entry(3, "HudQuit", "EXIT GAME", () => _ = Shutdown(0));
        Entry(4, "HudResume", "DONE", () => { });
    }
    private void OpenHudOptions()
    {
        var canvas = NativeHudWindow("Opções", "options", 1.5f); if (canvas == null) return;
        canvas.Label("OptionsTitle", "OPÇÕES DE INTERFACE", new(375, 7, 235, 30), 13);
        canvas.Label("HudScaleTitle", "Escala da HUD", new(398, 95, 195, 20));
        var scale = new HSlider { Name = "HudScale", Position = new(398, 120), Size = new(199, 22), MinValue = .6, MaxValue = 1.5, Step = .05, Value = _hud.Modular.UserScale };
        canvas.AddChild(scale); scale.ValueChanged += value => _hud.Modular.SetPresentation((float)value, _hud.Modular.Expanded, _hud.Modular.DebugBounds);
        canvas.Label("ResolutionTitle", "Resolução da janela", new(398, 175, 208, 20));
        var resolution = new OptionButton { Name = "HudResolution", Position = new(398, 199), Size = new(200, 24) };
        foreach (string value in new[] { "1280 × 720", "1440 × 900", "1920 × 1080", "2560 × 1440" }) resolution.AddItem(value);
        canvas.AddChild(resolution); resolution.ItemSelected += choice =>
        {
            Vector2I[] sizes = { new(1280, 720), new(1440, 900), new(1920, 1080), new(2560, 1440) };
            GetWindow().Size = sizes[(int)choice];
        };
        var belt = new CheckButton { Name = "HudBeltMode", Text = "Cinto expandido", Position = new(395, 228), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = _hud.Modular.Expanded };
        belt.AddThemeFontSizeOverride("font_size", 12);
        canvas.AddChild(belt); belt.Toggled += value => _hud.Modular.SetPresentation(_hud.Modular.UserScale, value, _hud.Modular.DebugBounds);
        var inspection = new CheckButton { Name = "HudInspection", Text = "Painéis de inspeção", Position = new(395, 253), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = _hud.InspectionVisible };
        inspection.AddThemeFontSizeOverride("font_size", 12);
        canvas.AddChild(inspection); inspection.Toggled += value => _hud.SetInspectionVisible(value);
        var bounds = new CheckButton { Name = "HudBounds", Text = "Limites de calibração", Position = new(395, 278), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = _hud.Modular.DebugBounds };
        bounds.AddThemeFontSizeOverride("font_size", 12);
        canvas.AddChild(bounds); bounds.Toggled += value => _hud.Modular.SetPresentation(_hud.Modular.UserScale, _hud.Modular.Expanded, value);
        var camRotation = new CheckButton { Name = "HudCameraRotation", Text = "Rotação de câmera (Q/E)", Position = new(395, 303), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = _cameraRotationEnabled };
        camRotation.AddThemeFontSizeOverride("font_size", 12);
        camRotation.TooltipText = "Libera a rotação da câmera com Q/E para teste. Desativado por padrão para preservar a perspectiva isométrica fixa do Fallout 2 original.";
        canvas.AddChild(camRotation); camRotation.Toggled += SetCameraRotationEnabled;
        var revealCutout = new CheckButton { Name = "HudWallCutout", Text = "Círculo de visibilidade (V)", Position = new(395, 328), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = _revealActor };
        revealCutout.AddThemeFontSizeOverride("font_size", 12);
        revealCutout.TooltipText = "Ativa o círculo de visibilidade estilo Fallout 2 através de paredes, tendas e obstáculos [V].";
        canvas.AddChild(revealCutout); revealCutout.Toggled += ChangeRevealActor;
        canvas.Monitor("HudOptionsSummary", "HUD modernizada\n\nOs ajustes afetam a apresentação desta execução.", new(66, 205, 98, 114), 10);
        canvas.Label("OptionsOrigin", "A interface principal mantém seus componentes modernizados.", new(38, 56, 325, 37), 11);
        canvas.Label("CombatPresetTitle", "Ritmo de combate", new(182, 102, 190, 18));
        var combatPreset = new OptionButton { Name = "CombatPresetOption", Position = new(182, 122), Size = new(190, 24) };
        combatPreset.AddItem("Moderno", 0);
        combatPreset.AddItem("Clássico", 1);
        combatPreset.AddItem("Personalizado", 2);
        canvas.AddChild(combatPreset);
        combatPreset.ItemSelected += index => OnHudCombatPresetSelected((int)index);
        canvas.Label("CombatAnimSpeedTitle", $"Velocidade de animação: {_combatPresentation.AnimationSpeed:0.00}×", new(182, 156, 190, 18));
        var animSlider = new HSlider { Name = "CombatAnimSpeedSlider", Position = new(182, 176), Size = new(190, 20), MinValue = CombatPresentationSettings.MinSpeed, MaxValue = CombatPresentationSettings.MaxSpeed, Step = .05, Value = _combatPresentation.AnimationSpeed };
        canvas.AddChild(animSlider);
        animSlider.ValueChanged += value => OnHudCombatSliderChanged(anim: value);
        canvas.Label("CombatCameraSpeedTitle", $"Velocidade da câmera: {_combatPresentation.CameraSpeed:0.00}×", new(182, 208, 190, 18));
        var cameraSlider = new HSlider { Name = "CombatCameraSpeedSlider", Position = new(182, 228), Size = new(190, 20), MinValue = CombatPresentationSettings.MinSpeed, MaxValue = CombatPresentationSettings.MaxSpeed, Step = .05, Value = _combatPresentation.CameraSpeed };
        canvas.AddChild(cameraSlider);
        cameraSlider.ValueChanged += value => OnHudCombatSliderChanged(cam: value);
        canvas.Label("CombatTransitionTitle", $"Duração de transições: {_combatPresentation.TransitionScale:0.00}×", new(182, 260, 190, 18));
        var transitionSlider = new HSlider { Name = "CombatTransitionSlider", Position = new(182, 280), Size = new(190, 20), MinValue = CombatPresentationSettings.MinTransition, MaxValue = CombatPresentationSettings.MaxTransition, Step = .05, Value = _combatPresentation.TransitionScale };
        canvas.AddChild(transitionSlider);
        transitionSlider.ValueChanged += value => OnHudCombatSliderChanged(trans: value);
        RefreshCombatSpeedControls();
        var spears = new CheckButton { Name = "HudWastelandSpears", Text = "Lanças: Wasteland Spears", Position = new(395, 353), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = WastelandSpearAttacks };
        spears.AddThemeFontSizeOverride("font_size", 12);
        spears.TooltipText = "Troca só os ataques de lança pelos do mod Wasteland Spears; sacar, guardar, parado e andar continuam os do jogo.";
        canvas.AddChild(spears); spears.Toggled += value => ChangeWastelandSpearAttacks(value);
        var sounds = new CheckButton { Name = "HudFo4CombatSounds", Text = "Sons de combate (FO4)", Position = new(395, 378), Size = new(220, 23), CustomMinimumSize = new(220, 23), ClipText = true, ButtonPressed = Fo4CombatSoundsOn };
        sounds.AddThemeFontSizeOverride("font_size", 12);
        sounds.TooltipText = "Lança/corpo a corpo, formiga e radscorpion com sons do Fallout 4; armas de fogo, interface e vozes humanas continuam clássicos.";
        canvas.AddChild(sounds); sounds.Toggled += value => ChangeFo4CombatSounds(value);
        var ambient = new CheckButton { Name = "HudAmbientAudio", Text = "Áudio ambiente ACM", Position = new(182, 306), Size = new(196, 24), CustomMinimumSize = new(196, 24), ClipText = true, ButtonPressed = AmbientAudioOn };
        ambient.AddThemeFontSizeOverride("font_size", 12);
        ambient.TooltipText = "Ativa música ACM clássica por mapa (Arroyo, Cavernas, Mapa-Múndi), vento/ambiente e passos externos.";
        canvas.AddChild(ambient); ambient.Toggled += SetAmbientAudioEnabled;
        var debugCheats = new CheckButton { Name = "HudDebugCheats", Text = "Debug / Cheats (F10)", Position = new(182, 334), Size = new(196, 24), CustomMinimumSize = new(196, 24), ClipText = true, ButtonPressed = _debugCheatsEnabled };
        debugCheats.AddThemeFontSizeOverride("font_size", 12);
        debugCheats.TooltipText = "Ativa o painel de desenvolvimento (Modo Deus, Golpe Fatal, Matar Hostis e Dar Item). F10 alterna o painel; nunca é salvo no checkpoint.";
        canvas.AddChild(debugCheats); debugCheats.Toggled += SetDebugCheatsEnabled;
        canvas.Button("HudDataDirectory", "Escolher dados", new(74, 415, 182, 33), HudCommand(() => _hud.OpenRequested?.Invoke()));
        canvas.Button("HudOptionsClose", "Concluído", new(398, 415, 182, 33), HudCommand(() => { }));
        canvas.Button("HudNewGame", "NEW GAME", new(74, 365, 182, 33), HudCommand(OpenCharacterWindow), _campaign != null && !InCombat);
    }
    private void OpenHudMap()
    {
        if (_campaign == null || _layout == null) return;
        var canvas = NativeHudWindow("MAP", "map", 1.6f); if (canvas == null) return;
        canvas.Label("MapTitle", _mapCatalog?.Get(_campaign.CurrentMap).Name ?? "Mapa", new(53, 32, 360, 25), 12);
        var player = FalloutGrid.HexCenter(_combat?.Get("player").Hex ?? _campaign.Location.Hex) - _layout.Origin;
        var view = new LocalMapView { Name = "HudLocalMap", Position = new(42, 60), Size = new(385, 350) };
        canvas.AddChild(view); view.Configure(_layout, player, _campaign.Location.Elevation == _elevation);
        canvas.Hotspot("HudMapDetail", new(470, 343, 32, 73), "Detalhes: alto / baixo", () => view.SetDetail(!view.Detailed));
        bool exterior = _campaign.CurrentMap is 4 or 5 or 35 or 126;
        if (exterior)
            canvas.Button("HudWorldMapOpen", "MAPA-MÚNDI", new(94, 440, 128, 30), HudCommand(() => OpenWorldMapWindow()));
        else
            canvas.Hotspot("HudMapScanner", new(94, 442, 120, 28), "Scanner de movimento ainda indisponível", () => { }, false);
        canvas.Hotspot("HudMapClose", new(266, 442, 114, 28), "Fechar mapa", HudCommand(() => { }));
    }
    private void OpenHudPip()
    {
        if (_campaign == null) return;
        PrepareRest();
        if (!_campaign.HasPipBoy)
        {
            NavigationStatus("Pip-Boy indisponível no Templo dos Ensaios · você o receberá ao concluir a prova de Cameron e chegar a Arroyo.");
            return;
        }
        var canvas = NativeHudWindow("PIP", "pipboy", 1.5f); if (canvas == null) return;
        string temple = _campaign.ArroyoReward != null ? "Templo dos Ensaios: concluído."
            : _campaign.TempleProgress != null ? "Cameron: passagem aceita; saída em andamento." : "Templo dos Ensaios: encontre a saída para Arroyo.";
        string elder = _campaign.ElderQuestGranted ? "Anciã: encontre o G.E.C.K."
            : _campaign.TalkedToElder != 0 ? "Anciã: conversa registrada." : "Anciã: conversa ainda não registrada.";
        string village = ArroyoQuestLog();
        string status = $"{_campaign.Character.Name}\nNível {_campaign.Level}    XP {_campaign.Experience}\n\n{temple}\n\n{elder}" + (village.Length > 0 ? "\n\n" + village : "");
        // Dialogue scripts may change karma (Nagor's Node009): read GVAR 0 / 47 through the script layer.
        if (_campaign.ArroyoGlobals != null)
            status += $"\n\nKarma {_campaign.ScriptVariable(IntVariableScope.GameGlobal, 0)}\nArroyo {_campaign.ScriptVariable(IntVariableScope.GameGlobal, 47)}";
        var monitor = canvas.Monitor("HudPipMonitor", status, new(267, 53, 337, 344), 12);
        string clock = RestClock(); int extra = clock.IndexOf(" · HP", StringComparison.Ordinal);
        canvas.Label("HudPipClock", extra < 0 ? clock : clock[..extra], new(15, 14, 182, 24), 9);
        canvas.Hotspot("HudPipStatus", new(48, 333, 143, 28), "Status", () => monitor.Text = status);
        canvas.Hotspot("HudPipAutomaps", new(48, 387, 143, 28), "Mapas locais", HudCommand(OpenHudMap));
        canvas.Hotspot("HudPipArchives", new(48, 413, 143, 28), "Diário da sessão", () => monitor.Text = temple + "\n\n" + elder + (village.Length > 0 ? "\n\n" + village : ""));
        canvas.Hotspot("HudPipClose", new(48, 442, 143, 28), "Fechar Pip-Boy", HudCommand(() => { }));
        canvas.Button("HudPipRest", "Descansar", new(268, 405, 155, 28), HudCommand(OpenRestWindow), !InCombat);
        canvas.Button("HudPipTimers", "Temporizadores", new(438, 405, 166, 28), HudCommand(OpenUseClock), !InCombat);
    }
    private void OpenHudSkilldex()
    {
        if (_campaign == null) return;
        var canvas = NativeHudWindow("Skilldex", "skilldex", 1.5f); if (canvas == null) return;
        canvas.Stencil("HudSkilldexTitle", "SKILLDEX", new(44, 9, 94, 25));
        bool available = !InCombat && _walker?.Moving != true;
        void Skill(int row, string id, string name, int skill, Action action, bool enabled, string hint = "")
        {
            float y = 45 + row * 36;
            canvas.Cover(new(110, y + 3, 44, 24));
            canvas.Counter(id + "Value", new(110, y + 3, 44, 24), _campaign.Sheet.Skill(skill), 3);
            name = (_characterTexts?.Skill(skill) ?? name).ToUpperInvariant();
            var button = canvas.Button(id, name, new(15, y, 90, 32), HudCommand(action), enabled, "skilldex.normal", "skilldex.pressed", hint);
        }
        Skill(0, "HudSneak", "Furtividade", CharacterSkill.Sneak, ToggleSneakMode, !InCombat,
            _campaign.Sneaking ? "Desativar modo Furtividade." : "Ativar modo Furtividade.");
        Skill(1, "HudLockpick", "Arrombar", CharacterSkill.Lockpick, () => BeginSkilldexTargeting(CharacterSkill.Lockpick), available, "Selecionar um objeto trancado no mapa para usar Arrombar.");
        Skill(2, "HudSteal", "Furtar", CharacterSkill.Steal, () => BeginSkilldexTargeting(CharacterSkill.Steal), available, "Selecionar uma criatura no mapa para usar Furtar.");
        Skill(3, "HudTraps", "Armadilhas", CharacterSkill.Traps, DisarmNearbyTrap, available);
        Skill(4, "HudFirstAid", "Prim. socorros", CharacterSkill.FirstAid, OpenMedicalWindow, available);
        Skill(5, "HudDoctor", "Médico", CharacterSkill.Doctor, OpenMedicalWindow, available);
        Skill(6, "HudScience", "Ciência", CharacterSkill.Science, () => BeginSkilldexTargeting(CharacterSkill.Science), available, "Selecionar um objeto no mapa para usar Ciência.");
        Skill(7, "HudRepair", "Reparos", CharacterSkill.Repair, () => BeginSkilldexTargeting(CharacterSkill.Repair), available, "Selecionar um objeto no mapa para usar Reparos.");
        canvas.StencilledHotspotButton("HudSkilldexClose", new(38, 331, 120, 27), "CANCEL", HudCommand(() => { }), redButtonPosition: new(10, 6));
    }
    private void OpenHudCheckpoint(bool load)
    {
        if (_campaign == null) return;
        var canvas = NativeHudWindow(load ? "Carregar partida" : "Salvar partida", "save-load", 1.5f); if (canvas == null) return;
        canvas.Label("CheckpointTitle", load ? "CARREGAR PARTIDA" : "SALVAR PARTIDA", new(36, 20, 270, 23), 12);
        canvas.Cover(new(360, 54, 235, 140));
        canvas.Label("CheckpointPreview", "Sem prévia gravada", new(377, 107, 200, 30), 12);
        // Backlog #9: the quick slot and the manual slots; saving offers an editable name, prefilled for the chosen slot.
        CheckpointSlots slots = Slots;
        IReadOnlyList<CheckpointSlot> all = slots.All();
        int chosen = load ? all.FirstOrDefault(s => s.Occupied)?.Index ?? CheckpointSlots.QuickIndex
            : all.FirstOrDefault(s => !s.Quick && !s.Occupied)?.Index ?? 1;
        var rows = new List<Button>();
        RichTextLabel summary = canvas.Monitor("CheckpointSummary", "", new(392, 214, 167, 84), 10);
        LineEdit? name = null;
        if (!load)
        {
            canvas.Label("CheckpointNameTitle", "Nome do save", new(37, 366, 249, 16), 10);
            name = new LineEdit { Name = "CheckpointName", Position = new(37, 384), Size = new(249, 24), MaxLength = CheckpointSlots.MaxNameLength };
            canvas.AddChild(name);
        }
        WorldCheckpoint? current = !load && _mapCatalog != null ? _campaign.Capture(_mapCatalog.Source.Sha256) : null;
        void Choose(int index)
        {
            chosen = index;
            CheckpointSlot slot = all[index];
            for (int i = 0; i < rows.Count; i++)
                rows[i].AddThemeColorOverride("font_color", i == index ? new Color("e8ffb8") : all[i].Occupied || !load ? ClassicUiFonts.Green : new Color("1f6a00"));
            summary.Text = slot.Occupied
                ? $"{slot.Info!.Name}\n{slot.Info.Character}\nmapa {slot.Info.Map} · XP {slot.Info.Experience}\n{slot.Info.SavedUtc.ToLocalTime():dd/MM/yyyy HH:mm}"
                : load ? "Slot vazio." : "Slot vazio · novo save.";
            if (name != null && current != null) name.Text = slots.SuggestedName(index, current, _campaign.Character.Name, DateTime.UtcNow);
        }
        foreach (CheckpointSlot slot in all)
        {
            string label = (slot.Quick ? "QS" : $"{slot.Index:00}") + "  " + (slot.Occupied ? slot.Info!.Name : "[vazio]");
            var row = new Button { Name = $"CheckpointSlot{slot.Index:00}", Text = label, Flat = true, ClipText = true, Alignment = HorizontalAlignment.Left,
                Position = new(37, 64 + slot.Index * 27), Size = new(249, 24), FocusMode = Control.FocusModeEnum.None,
                Disabled = load ? !slot.Occupied : slot.Quick, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" }) row.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
            row.AddThemeColorOverride("font_disabled_color", new Color("1f6a00"));
            int index = slot.Index;
            row.Pressed += () => Choose(index);
            canvas.AddChild(row); rows.Add(row);
        }
        Choose(chosen);
        void Confirm()
        {
            if (load) { if (slots.Get(chosen).Occupied) LoadFromSlot(chosen); }
            else SaveToSlot(chosen, name?.Text);
        }
        canvas.Button("HudCheckpointConfirm", load ? "Carregar" : "Salvar", new(381, 344, 92, 27), HudCommand(Confirm), !InCombat);
        canvas.Button("HudCheckpointCancel", "Cancelar", new(486, 344, 92, 27), HudCommand(() => { }));
    }
}
