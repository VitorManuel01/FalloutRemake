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
        float hudMargin = role == "skilldex" ? 0f : Math.Max(0f, _hud.Modular.PanelHeight + 10f);
        float availH = Math.Max(native.Y * 0.75f, viewport.Y - hudMargin - 16f);
        float scale = Math.Min(preferredScale, Math.Min(viewport.X * .9f / native.X, availH * .96f / native.Y));
        var size = new Vector2I((int)MathF.Round(native.X * scale), (int)MathF.Round(native.Y * scale));
        var dialog = new AcceptDialog { Name = "ModularHudWindow", Title = title, Size = size,
            Exclusive = true, Transient = true, Borderless = true, Unresizable = true, TransparentBg = true,
            Theme = _hud.GetChild<Control>(0).Theme };
        dialog.AddThemeStyleboxOverride("embedded_border", new StyleBoxEmpty());
        dialog.AddThemeStyleboxOverride("embedded_unfocused_border", new StyleBoxEmpty());
        _modularWindow = dialog; _hud.AddChild(dialog); dialog.GetOkButton().Hide();
        dialog.Confirmed += CloseModularWindow; dialog.Canceled += CloseModularWindow; dialog.CloseRequested += CloseModularWindow;
        dialog.WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false } modalKey) return;
            if (modalKey.PhysicalKeycode == Key.Escape)
            { dialog.SetInputAsHandled(); _escapeSeenWhileModalOpenFrame = Engine.GetProcessFrames(); CloseModularWindow(); return; }
            if (role == "skilldex")
            {
                if (modalKey.PhysicalKeycode == Key.F)
                { dialog.SetInputAsHandled(); CloseModularWindow(); return; }
                if (TryHandleSkilldexShortcut(modalKey.PhysicalKeycode))
                { dialog.SetInputAsHandled(); return; }
            }
        };
        ClassicInterfaceSkin.Apply(dialog, role, new Rect2());
        var canvas = new NativeInterfaceCanvas { Name = "OriginalInterfaceCanvas", Role = role, ArtworkRegions = artworkRegions,
            ArtworkPadding = artworkPadding, FrameRole = role == "menu" ? "menu.frame" : null }; dialog.AddChild(canvas);
        Callable.From(() =>
        {
            if (_modularWindow != dialog) return;
            dialog.PopupCenteredClamped(size, .94f);
            if (role == "skilldex" && _hud.Modular.FindChild("HudSkilldex", true, false) is Control anchor)
            {
                Rect2 button = anchor.GetGlobalRect();
                dialog.Position = new((int)Math.Clamp(button.End.X - size.X, 8, Math.Max(8, viewport.X - size.X - 8)),
                    (int)Math.Clamp(_hud.Modular.ScreenRect.Position.Y - size.Y, 8, Math.Max(8, viewport.Y - size.Y - 8)));
            }
            else if (hudMargin > 0f)
            {
                int posX = (int)Math.Clamp((viewport.X - size.X) * 0.5f, 8f, Math.Max(8f, viewport.X - size.X - 8f));
                int posY = (int)Math.Clamp((viewport.Y - hudMargin - size.Y) * 0.5f, 8f, Math.Max(8f, viewport.Y - hudMargin - size.Y - 4f));
                dialog.Position = new Vector2I(posX, posY);
            }
            canvas.FitWindow();
        }).CallDeferred();
        return canvas;
    }

    /// <summary>Centers a classic 640x480 modal cleanly above the bottom HUD bar without overlapping it.</summary>
    private void PopupAboveHud(Window dialog, Vector2 nativeSize, float preferredMaxScale = 1.6f)
    {
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float hudReserve = Math.Max(0f, _hud.Modular.PanelHeight + 8f);
        float availW = Math.Max(nativeSize.X * 0.75f, viewport.X - 24f);
        float availH = Math.Max(nativeSize.Y * 0.75f, viewport.Y - hudReserve - 16f);
        float scale = Math.Clamp(MathF.Min(availW / nativeSize.X, availH / nativeSize.Y), 0.75f, preferredMaxScale);
        var size = new Vector2I((int)MathF.Round(nativeSize.X * scale), (int)MathF.Round(nativeSize.Y * scale));
        dialog.Size = size;
        dialog.PopupCenteredClamped(size, 0.96f);
        int posX = (int)Math.Clamp((viewport.X - size.X) * 0.5f, 8f, Math.Max(8f, viewport.X - size.X - 8f));
        int posY = (int)Math.Clamp((viewport.Y - hudReserve - size.Y) * 0.5f, 8f, Math.Max(8f, viewport.Y - hudReserve - size.Y - 4f));
        dialog.Position = new Vector2I(posX, posY);
    }

    private Action HudCommand(Action command, bool close = true)
    {
        var window = _modularWindow; Guid? token = _campaign?.SessionToken;
        return () => { if (_modularWindow != window || _campaign?.SessionToken != token) return; if (close) CloseModularWindow(); command(); };
    }
    private void OpenHudMenu()
    {
        var canvas = NativeHudWindow("Menu", "menu", 1.55f); if (canvas == null) return;
        void Entry(int row, string id, string text, Action action, bool enabled = true) =>
            canvas.Button(id, text, new(17, 19 + row * 41, 182, 33), HudCommand(action), enabled);
        Entry(0, "HudSave", "SALVAR", () => OpenHudCheckpoint(false), _campaign != null && !InCombat && _walker?.Moving != true);
        Entry(1, "HudLoad", "CARREGAR", () => OpenHudCheckpoint(true), _campaign != null && Slots.AnyOccupied);
        Entry(2, "HudMenuNewGame", "NOVO JOGO", OpenCharacterWindow, _campaign != null);
        Entry(3, "HudOptions", "OPÇÕES", OpenHudOptions);
        Entry(4, "HudQuit", "SAIR", () => _ = Shutdown(0));
        Entry(5, "HudResume", "VOLTAR", () => { });
    }
    private void OpenHudOptions()
    {
        var canvas = NativeHudWindow("Opções", "options", 1.5f); if (canvas == null) return;

        // Centered header cleanly seated inside the upper-right dark glass bezel of hr_scrn_bg.png.
        var title = canvas.Label("OptionsTitle", "OPÇÕES DE INTERFACE", new(374, 15, 244, 28), 11, ClassicUiFonts.Green);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.VerticalAlignment = VerticalAlignment.Center;

        // Subtle tagline in upper-left metal strip + concise status inside the authentic left CRT glass.
        var origin = canvas.Label("OptionsOrigin", "Configurações de combate, áudio, câmera e interface.", new(36, 62, 148, 44), 9, new Color("b8c9a8"));
        origin.VerticalAlignment = VerticalAlignment.Center;
        canvas.Monitor("HudOptionsSummary", "PERFIL ATIVO\n\nAjustes aplicados imediatamente à sessão atual.", new(58, 190, 116, 138), 10);

        // Two clean, symmetrical recessed steel cards covering unrelated baked slider/arrow tracks cleanly.
        canvas.RecessedPanel("OptionsCombatCard", new(186, 64, 204, 340));
        canvas.RecessedPanel("OptionsInterfaceCard", new(396, 64, 222, 340));
        canvas.RecessedPanel("OptionsFooterBar", new(42, 412, 576, 44), "111510f0", "3d402c");

        var combatToggles = new VBoxContainer { Name = "OptionsCombatToggles", Position = new(194, 282), Size = new(188, 116), ClipContents = true };
        combatToggles.AddThemeConstantOverride("separation", 4);
        canvas.AddChild(combatToggles);

        var interfaceToggles = new VBoxContainer { Name = "OptionsInterfaceToggles", Position = new(404, 194), Size = new(206, 152), ClipContents = true };
        interfaceToggles.AddThemeConstantOverride("separation", 4);
        canvas.AddChild(interfaceToggles);

        CheckButton MakeToggle(VBoxContainer host, string id, string text, bool pressed, string tooltip, Action<bool> onToggled)
        {
            var cb = new CheckButton
            {
                Name = id,
                Text = text,
                CustomMinimumSize = new(0, 26),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                ButtonPressed = pressed,
                TooltipText = tooltip,
                FocusMode = Control.FocusModeEnum.None,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            cb.AddThemeFontSizeOverride("font_size", 10);
            host.AddChild(cb);
            cb.Toggled += value => onToggled(value);
            return cb;
        }

        // --- LEFT CARD: COMBATE E ÁUDIO ---
        canvas.Label("OptionsCombatHeading", "COMBATE E ÁUDIO", new(194, 72, 188, 16), 10, ClassicUiFonts.Gold);
        canvas.Label("CombatPresetTitle", "Ritmo de combate", new(194, 92, 188, 15), 9);
        var combatPreset = new OptionButton
        {
            Name = "CombatPresetOption",
            Position = new(194, 108),
            Size = new(188, 24),
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        combatPreset.AddThemeFontSizeOverride("font_size", 11);
        combatPreset.AddItem("Moderno", 0);
        combatPreset.AddItem("Clássico", 1);
        combatPreset.AddItem("Personalizado", 2);
        canvas.AddChild(combatPreset);
        combatPreset.ItemSelected += index => OnHudCombatPresetSelected((int)index);

        canvas.Label("CombatAnimSpeedTitle", $"Velocidade de animação: {_combatPresentation.AnimationSpeed:0.00}×", new(194, 140, 188, 15), 9);
        var animSlider = new HSlider { Name = "CombatAnimSpeedSlider", Position = new(194, 156), Size = new(188, 20), MinValue = CombatPresentationSettings.MinSpeed, MaxValue = CombatPresentationSettings.MaxSpeed, Step = .05, Value = _combatPresentation.AnimationSpeed, FocusMode = Control.FocusModeEnum.None };
        canvas.AddChild(animSlider);
        animSlider.ValueChanged += value => OnHudCombatSliderChanged(anim: value);

        canvas.Label("CombatCameraSpeedTitle", $"Velocidade da câmera: {_combatPresentation.CameraSpeed:0.00}×", new(194, 184, 188, 15), 9);
        var cameraSlider = new HSlider { Name = "CombatCameraSpeedSlider", Position = new(194, 200), Size = new(188, 20), MinValue = CombatPresentationSettings.MinSpeed, MaxValue = CombatPresentationSettings.MaxSpeed, Step = .05, Value = _combatPresentation.CameraSpeed, FocusMode = Control.FocusModeEnum.None };
        canvas.AddChild(cameraSlider);
        cameraSlider.ValueChanged += value => OnHudCombatSliderChanged(cam: value);

        canvas.Label("CombatTransitionTitle", $"Duração de transições: {_combatPresentation.TransitionScale:0.00}×", new(194, 228, 188, 15), 9);
        var transitionSlider = new HSlider { Name = "CombatTransitionSlider", Position = new(194, 244), Size = new(188, 20), MinValue = CombatPresentationSettings.MinTransition, MaxValue = CombatPresentationSettings.MaxTransition, Step = .05, Value = _combatPresentation.TransitionScale, FocusMode = Control.FocusModeEnum.None };
        canvas.AddChild(transitionSlider);
        transitionSlider.ValueChanged += value => OnHudCombatSliderChanged(trans: value);
        RefreshCombatSpeedControls();

        canvas.AddChild(new ColorRect { Position = new(194, 273), Size = new(188, 1), Color = new Color("3d4230"), MouseFilter = Control.MouseFilterEnum.Ignore });

        MakeToggle(combatToggles, "HudAmbientAudio", "Áudio ambiente", AmbientAudioOn,
            "Ativa música ACM clássica por mapa, vento/ambiente e passos externos.", SetAmbientAudioEnabled);
        MakeToggle(combatToggles, "HudFo4CombatSounds", "Sons combate (FO4)", Fo4CombatSoundsOn,
            "Lança/corpo a corpo, formiga e radscorpion com sons do Fallout 4; armas de fogo, interface e vozes continuam clássicos.",
            value => ChangeFo4CombatSounds(value));
        MakeToggle(combatToggles, "HudWastelandSpears", "Lanças: Wasteland", WastelandSpearAttacks,
            "Troca só os ataques de lança pelos do mod Wasteland Spears; demais animações continuam originais.",
            value => ChangeWastelandSpearAttacks(value));
        MakeToggle(combatToggles, "HudDebugCheats", "Debug / Cheats (F10)", _debugCheatsEnabled,
            "Ativa o painel de desenvolvimento (F10). Nunca é salvo no checkpoint.", SetDebugCheatsEnabled);

        // --- RIGHT CARD: INTERFACE E CÂMERA ---
        canvas.Label("OptionsInterfaceHeading", "INTERFACE E CÂMERA", new(404, 72, 206, 16), 10, ClassicUiFonts.Gold);
        canvas.Label("HudScaleTitle", "Escala da HUD", new(404, 92, 206, 15), 9);
        var scale = new HSlider { Name = "HudScale", Position = new(404, 108), Size = new(206, 20), MinValue = .6, MaxValue = 1.5, Step = .05, Value = _hud.Modular.UserScale, FocusMode = Control.FocusModeEnum.None };
        canvas.AddChild(scale);
        scale.ValueChanged += value => _hud.Modular.SetPresentation((float)value, _hud.Modular.Expanded, _hud.Modular.DebugBounds);

        canvas.Label("ResolutionTitle", "Resolução da janela", new(404, 136, 206, 15), 9);
        var resolution = new OptionButton
        {
            Name = "HudResolution",
            Position = new(404, 152),
            Size = new(206, 24),
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        resolution.AddThemeFontSizeOverride("font_size", 11);
        Vector2I[] resSizes = { new(1280, 720), new(1440, 900), new(1920, 1080), new(2560, 1440) };
        string[] resLabels = { "1280 × 720", "1440 × 900", "1920 × 1080", "2560 × 1440" };
        for (int i = 0; i < resLabels.Length; i++) resolution.AddItem(resLabels[i], i);
        Vector2I currentWin = GetWindow().Size;
        int matchedRes = Array.FindIndex(resSizes, s => s == currentWin);
        if (matchedRes >= 0) resolution.Select(matchedRes);
        canvas.AddChild(resolution);
        resolution.ItemSelected += choice => GetWindow().Size = resSizes[(int)choice];

        canvas.AddChild(new ColorRect { Position = new(404, 185), Size = new(206, 1), Color = new Color("3d4230"), MouseFilter = Control.MouseFilterEnum.Ignore });

        MakeToggle(interfaceToggles, "HudBeltMode", "Cinto expandido", _hud.Modular.Expanded,
            "Alterna entre a barra compacta e o cinto expandido.",
            value => _hud.Modular.SetPresentation(_hud.Modular.UserScale, value, _hud.Modular.DebugBounds));
        MakeToggle(interfaceToggles, "HudWallCutout", "Visibilidade (paredes)", _revealActor,
            "Ativa o recorte de visibilidade estilo Fallout 2 através de paredes, tendas e obstáculos.", ChangeRevealActor);
        MakeToggle(interfaceToggles, "HudCameraRotation", "Rotação câmera (Q/E)", _cameraRotationEnabled,
            "Libera a rotação da câmera com Q/E para teste. Desativado por padrão na perspectiva isométrica fixa.", SetCameraRotationEnabled);
        MakeToggle(interfaceToggles, "HudInspection", "Painéis de inspeção", _hud.InspectionVisible,
            "Exibe ou oculta os painéis técnicos de inspeção espacial.", value => _hud.SetInspectionVisible(value));
        MakeToggle(interfaceToggles, "HudBounds", "Limites de calibração", _hud.Modular.DebugBounds,
            "Mostra guias de calibração sobre a HUD modular.",
            value => _hud.Modular.SetPresentation(_hud.Modular.UserScale, _hud.Modular.Expanded, value));

        // --- BOTTOM ACTION BAR: 3 evenly aligned classic buttons, zero overlap ---
        canvas.Button("HudNewGame", "NOVO JOGO", new(52, 419, 176, 30), HudCommand(OpenCharacterWindow), _campaign != null, fontId: 101);
        canvas.Button("HudDataDirectory", "ESCOLHER DADOS", new(241, 419, 176, 30), HudCommand(() => _hud.OpenRequested?.Invoke()), fontId: 101);
        canvas.Button("HudOptionsClose", "CONCLUÍDO", new(430, 419, 176, 30), HudCommand(() => { }), fontId: 101);
    }
    private void OpenHudMap()
    {
        if (_campaign == null || _layout == null) return;
        var canvas = NativeHudWindow("MAP", "map", 1.55f); if (canvas == null) return;
        canvas.Label("MapTitle", _mapCatalog?.Get(_campaign.CurrentMap).Name ?? "Mapa", new(53, 32, 360, 25), 11);
        var player = FalloutGrid.HexCenter(_combat?.Get("player").Hex ?? _campaign.Location.Hex) - _layout.Origin;
        var view = new LocalMapView { Name = "HudLocalMap", Position = new(42, 60), Size = new(385, 350) };
        canvas.AddChild(view); view.Configure(_layout, player, _campaign.Location.Elevation == _elevation);
        canvas.Hotspot("HudMapDetail", new(470, 343, 32, 73), "Detalhes: alto / baixo", () => view.SetDetail(!view.Detailed));
        bool exterior = _campaign.CurrentMap is 4 or 5 or 35 or 126;
        if (exterior)
            canvas.Button("HudWorldMapOpen", "MAPA-MÚNDI", new(96, 441, 118, 28), HudCommand(() => OpenWorldMapWindow()), fontId: 101);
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
        var monitor = canvas.Monitor("HudPipMonitor", status, new(268, 56, 334, 340), 11);
        string clock = RestClock(); int extra = clock.IndexOf(" · HP", StringComparison.Ordinal);
        var clockLbl = canvas.Label("HudPipClock", extra < 0 ? clock : clock[..extra], new(16, 16, 186, 22), 9, ClassicUiFonts.Green);
        clockLbl.HorizontalAlignment = HorizontalAlignment.Center;
        clockLbl.VerticalAlignment = VerticalAlignment.Center;
        canvas.Hotspot("HudPipStatus", new(48, 333, 143, 28), "Status", () => monitor.Text = status);
        canvas.Hotspot("HudPipAutomaps", new(48, 387, 143, 28), "Mapas locais", HudCommand(OpenHudMap));
        canvas.Hotspot("HudPipArchives", new(48, 413, 143, 28), "Diário da sessão", () => monitor.Text = temple + "\n\n" + elder + (village.Length > 0 ? "\n\n" + village : ""));
        canvas.Hotspot("HudPipClose", new(48, 442, 143, 28), "Fechar Pip-Boy", HudCommand(() => { }));
        canvas.Button("HudPipRest", "DESCANSAR", new(268, 406, 158, 28), HudCommand(OpenRestWindow), !InCombat, fontId: 101);
        canvas.Button("HudPipTimers", "TEMPORIZADORES", new(436, 406, 166, 28), HudCommand(OpenUseClock), !InCombat, fontId: 101);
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
            _campaign.Sneaking ? "[1] Desativar modo Furtividade." : "[1] Ativar modo Furtividade.");
        Skill(1, "HudLockpick", "Arrombar", CharacterSkill.Lockpick, () => BeginSkilldexTargeting(CharacterSkill.Lockpick), available, "[2] Selecionar um objeto trancado no mapa para usar Arrombar.");
        Skill(2, "HudSteal", "Furtar", CharacterSkill.Steal, () => BeginSkilldexTargeting(CharacterSkill.Steal), available, "[3] Selecionar uma criatura no mapa para usar Furtar.");
        Skill(3, "HudTraps", "Armadilhas", CharacterSkill.Traps, DisarmNearbyTrap, available, "[4] Desarmar armadilha descoberta ao alcance.");
        Skill(4, "HudFirstAid", "Prim. socorros", CharacterSkill.FirstAid, OpenMedicalWindow, available, "[5] Usar Primeiros socorros.");
        Skill(5, "HudDoctor", "Médico", CharacterSkill.Doctor, OpenMedicalWindow, available, "[6] Usar Médico.");
        Skill(6, "HudScience", "Ciência", CharacterSkill.Science, () => BeginSkilldexTargeting(CharacterSkill.Science), available, "[7] Selecionar um objeto no mapa para usar Ciência.");
        Skill(7, "HudRepair", "Reparos", CharacterSkill.Repair, () => BeginSkilldexTargeting(CharacterSkill.Repair), available, "[8] Selecionar um objeto no mapa para usar Reparos.");
        canvas.StencilledHotspotButton("HudSkilldexClose", new(38, 331, 120, 27), "CANCEL", HudCommand(() => { }), redButtonPosition: new(10, 6));
    }

    private bool TryHandleSkilldexShortcut(Key physicalKeycode)
    {
        int slot = physicalKeycode switch
        {
            Key.Key1 => 0, // Sneak
            Key.Key2 => 1, // Lockpick
            Key.Key3 => 2, // Steal
            Key.Key4 => 3, // Traps
            Key.Key5 => 4, // First Aid
            Key.Key6 => 5, // Doctor
            Key.Key7 => 6, // Science
            Key.Key8 => 7, // Repair
            _ => -1
        };
        if (slot < 0) return false;
        ActivateSkilldexSlot(slot);
        return true;
    }

    private void ActivateSkilldexSlot(int slot)
    {
        if (_campaign == null) return;
        if (_modularWindow?.Visible == true && _modularWindow.GetMeta("interface_role", "").AsString() == "skilldex")
            CloseModularWindow();
        if (slot == 0) { ToggleSneakMode(); return; }
        if (CombatRefuses("usar perícias")) return;
        if (_walker?.Moving == true) { NavigationStatus("Aguarde o personagem parar de andar para usar esta perícia."); return; }
        switch (slot)
        {
            case 1: BeginSkilldexTargeting(CharacterSkill.Lockpick); break;
            case 2: BeginSkilldexTargeting(CharacterSkill.Steal); break;
            case 3: DisarmNearbyTrap(); break;
            case 4: OpenMedicalWindow(); break;
            case 5: OpenMedicalWindow(); break;
            case 6: BeginSkilldexTargeting(CharacterSkill.Science); break;
            case 7: BeginSkilldexTargeting(CharacterSkill.Repair); break;
        }
    }
    private void OpenHudCheckpoint(bool load)
    {
        if (_campaign == null) return;
        var canvas = NativeHudWindow(load ? "Carregar partida" : "Salvar partida", "save-load", 1.5f); if (canvas == null) return;

        // Title aligned cleanly above the left black slot monitor (matching CE loadsave.cc:1419).
        var title = canvas.Label("CheckpointTitle", load ? "CARREGAR PARTIDA" : "SALVAR PARTIDA", new(52, 22, 236, 22), 11, ClassicUiFonts.Green);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.VerticalAlignment = VerticalAlignment.Center;

        // Top-right preview CRT (covers 1px white bottom artifact of baked Vault 13 photo).
        canvas.Cover(new(360, 53, 236, 144));
        var previewLabel = canvas.Label("CheckpointPreview", "Sem prévia gravada", new(364, 57, 228, 136), 10, new Color("74b868"));
        previewLabel.HorizontalAlignment = HorizontalAlignment.Center;
        previewLabel.VerticalAlignment = VerticalAlignment.Center;

        CheckpointSlots slots = Slots;
        IReadOnlyList<CheckpointSlot> all = slots.All();
        int chosen = load ? all.FirstOrDefault(s => s.Occupied)?.Index ?? CheckpointSlots.QuickIndex
            : all.FirstOrDefault(s => !s.Quick && !s.Occupied)?.Index ?? 1;
        var rows = new List<Button>();

        // Recessed dark glass monitor on right-center of lsgame.png (CE loadsave.cc:2074).
        RichTextLabel summary = canvas.Monitor("CheckpointSummary", "", new(392, 250, 174, 54), 9);

        LineEdit? name = null;
        if (!load)
        {
            canvas.Label("CheckpointNameTitle", "Nome do save", new(56, 384, 228, 14), 9, ClassicUiFonts.Gold);
            name = new LineEdit { Name = "CheckpointName", Position = new(56, 400), Size = new(228, 26), MaxLength = CheckpointSlots.MaxNameLength };
            name.AddThemeFontSizeOverride("font_size", 11);
            canvas.AddChild(name);
        }

        WorldCheckpoint? current = !load && _mapCatalog != null ? _campaign.Capture(_mapCatalog.Source.Sha256) : null;
        MechanicalHudButton? confirmBtn = null;

        void Confirm()
        {
            if (load) { if (slots.Get(chosen).Occupied) LoadFromSlot(chosen); }
            else if (!InCombat) SaveToSlot(chosen, name?.Text);
        }

        // Authentic riveted plates on lsgame.png: left (379,344,97x26), right (484,344,97x26) with red LEDs and crisp unclipped text.
        confirmBtn = canvas.StencilledHotspotButton(
            "HudCheckpointConfirm",
            new(379, 344, 97, 26),
            load ? "CARREGAR" : "SALVAR",
            HudCommand(Confirm),
            enabled: load ? slots.Get(chosen).Occupied : !InCombat,
            redButtonPosition: new(4, 5),
            fontId: 101);
        canvas.StencilledHotspotButton(
            "HudCheckpointCancel",
            new(484, 344, 97, 26),
            "CANCELAR",
            HudCommand(() => { }),
            enabled: true,
            redButtonPosition: new(4, 5),
            fontId: 101);

        var selectedRowStyle = new StyleBoxFlat
        {
            BgColor = new Color("133012cc"),
            BorderColor = new Color("3f8c30"),
            BorderWidthLeft = 2,
            ContentMarginLeft = 6,
            ContentMarginRight = 4
        };
        var normalRowStyle = new StyleBoxEmpty { ContentMarginLeft = 6, ContentMarginRight = 4 };

        void Choose(int index)
        {
            chosen = index;
            CheckpointSlot slot = all[index];
            for (int i = 0; i < rows.Count; i++)
            {
                bool active = i == index;
                rows[i].AddThemeStyleboxOverride("normal", active ? selectedRowStyle : normalRowStyle);
                rows[i].AddThemeColorOverride("font_color", active ? new Color("e8ffb8") : all[i].Occupied || !load ? ClassicUiFonts.Green : new Color("2a6620"));
            }
            summary.Text = slot.Occupied
                ? $"{slot.Info!.Name}\n{slot.Info.Character} · Mapa {slot.Info.Map} · XP {slot.Info.Experience}\n{slot.Info.SavedUtc.ToLocalTime():dd/MM/yyyy HH:mm}"
                : load ? "Slot vazio." : "Slot vazio · pronto para gravar.";
            if (name != null && current != null) name.Text = slots.SuggestedName(index, current, _campaign.Character.Name, DateTime.UtcNow);
            if (confirmBtn != null)
            {
                bool canConfirm = load ? slot.Occupied : (!InCombat && !slot.Quick);
                confirmBtn.Disabled = !canConfirm;
                confirmBtn.Modulate = canConfirm ? Colors.White : new Color(.45f, .45f, .45f);
            }
        }

        float slotStartY = load ? 64f : 58f;
        float slotPitch = load ? 32f : 29f;
        float slotHeight = load ? 28f : 25f;

        foreach (CheckpointSlot slot in all)
        {
            string slotTag = slot.Quick ? "QS" : $"{slot.Index:00}";
            string slotTitle = slot.Occupied ? slot.Info!.Name : "[vazio]";
            var row = new Button
            {
                Name = $"CheckpointSlot{slot.Index:00}",
                Text = $"{slotTag}  {slotTitle}",
                Flat = true,
                ClipText = true,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                Alignment = HorizontalAlignment.Left,
                Position = new(56, slotStartY + slot.Index * slotPitch),
                Size = new(228, slotHeight),
                FocusMode = Control.FocusModeEnum.None,
                Disabled = load ? !slot.Occupied : slot.Quick,
                MouseDefaultCursorShape = Control.CursorShape.PointingHand
            };
            ClassicUiFonts.Apply(row, 101);
            foreach (string state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
                row.AddThemeStyleboxOverride(state, normalRowStyle);
            row.AddThemeColorOverride("font_hover_color", new Color("e8ffb8"));
            row.AddThemeColorOverride("font_disabled_color", new Color("245c1b"));
            int index = slot.Index;
            row.Pressed += () => Choose(index);
            canvas.AddChild(row); rows.Add(row);
        }
        Choose(chosen);
    }
}
