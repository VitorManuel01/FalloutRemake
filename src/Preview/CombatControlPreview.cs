using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class PreviewHud
{
    private readonly CheckButton _companionAiChoice = new() { Name = "CompanionAiAction", Text = "Companheiros pela IA", Disabled = true };
    private (bool Enabled, bool CanChange)? _lastCompanionAiChoice;
    public Action<bool>? CompanionAiRequested;
    private void BuildCompanionAiChoice(Container parent)
    { parent.AddChild(_companionAiChoice); _companionAiChoice.Toggled += value => CompanionAiRequested?.Invoke(value); }
    private readonly CheckButton _autoEndChoice = new() { Name = "AutoEndCombatAction", Text = "Fim automático da luta", Disabled = true };
    private (bool Enabled, bool CanChange)? _lastAutoEndChoice;
    public Action<bool>? AutoEndRequested;
    private void BuildAutoEndChoice(Container parent)
    { parent.AddChild(_autoEndChoice); _autoEndChoice.Toggled += value => AutoEndRequested?.Invoke(value); }
    public void AutoEndChoice(bool enabled, bool canChange)
    {
        if (_lastAutoEndChoice == (enabled, canChange)) return;
        _lastAutoEndChoice = (enabled, canChange);
        _autoEndChoice.SetPressedNoSignal(enabled); _autoEndChoice.Disabled = !canChange;
        _autoEndChoice.TooltipText = enabled
            ? "Fim automático da luta: ligado · a luta acaba sozinha quando nenhum inimigo ameaça mais você (todos saíram, desmaiaram ou fogem fora de vista). Não existe no Fallout 2. Alterar somente fora de combate."
            : "Fim automático da luta: desligado (como no Fallout 2) · com os inimigos fugindo ou se afastando, você encerra a luta pelo botão. Alterar somente fora de combate.";
    }
    public void CompanionAiChoice(bool enabled, bool canChange)
    {
        if (_lastCompanionAiChoice == (enabled, canChange)) return;
        _lastCompanionAiChoice = (enabled, canChange);
        _companionAiChoice.SetPressedNoSignal(enabled); _companionAiChoice.Disabled = !canChange;
        _companionAiChoice.TooltipText = enabled
            ? "Companheiros pela IA: ligado · cada companheiro joga o próprio turno com o pacote de IA que o Controle de combate da conversa escolhe (como no Fallout 2). Alterar somente fora de combate."
            : "Companheiros pela IA: desligado · você joga o turno de cada companheiro (controle total do grupo). Alterar somente fora de combate.";
    }
}

/// <summary>
/// CE's Combat Control (game_dialog.cc partyMemberControlWindow / partyMemberCustomizationWindow) for a recruited companion:
/// the five disposition buttons (off where party.txt does not list them) and, on Custom, the six choices of game/custom.msg,
/// each list showing only what party.txt offers. The values play when the companions-by-AI preference is on.
/// </summary>
public partial class TemplePreview
{
    // game_dialog.cc gGameDialogDispositionButtonsData, top to bottom: berserk 4, aggressive 3, defensive 2, coward 1, custom 0.
    private static readonly (int Disposition, string Label)[] DispositionButtons =
        { (4, "Berserker"), (3, "Agressivo"), (2, "Defensivo"), (1, "Covarde"), (0, "Personalizado") };
    // _custom_settings: custom.msg ids and the AI value each sets (run away: coward 0 .. never 5; chem use without "always").
    private static readonly (CombatControlOption Option, int Title, (int Message, int Value)[] Choices)[] CustomSettings =
    {
        (CombatControlOption.AreaAttackMode, 0, new[] { (100, 0), (101, 1), (102, 2), (103, 3), (104, 4) }),
        (CombatControlOption.RunAwayMode, 1, new[] { (200, 0), (201, 1), (202, 2), (203, 3), (204, 4), (205, 5) }),
        (CombatControlOption.BestWeapon, 2, new[] { (300, 0), (301, 1), (302, 2), (303, 3), (304, 4), (305, 5) }),
        (CombatControlOption.Distance, 3, new[] { (400, 0), (401, 1), (402, 2), (403, 3), (404, 4) }),
        (CombatControlOption.AttackWho, 4, new[] { (500, 0), (501, 1), (502, 2), (503, 3), (504, 4) }),
        (CombatControlOption.ChemUse, 5, new[] { (600, 0), (601, 1), (602, 2), (603, 3), (604, 4) }),
    };
    private IReadOnlyDictionary<int, PartyMemberOptions>? _partyMembers;
    private MessageTextFile? _customMessages, _protoMessages;
    // CE's W button (party control window): here P, since W and A walk.
    private const Key BestWeaponKey = Key.P;
    private AcceptDialog? _combatControlWindow;

    private bool CanChangeCompanionAi => _campaign != null && _combat == null && !_campaign.InCombat;

    private void ApplyCompanionAiPreference()
    {
        if (_campaign != null) { _campaign.CompanionsAutomated = _combatPreferences.CompanionsAutomated; _campaign.AutoEndCombat = _combatPreferences.AutoEndCombat; }
        _hud.CompanionAiChoice(_combatPreferences.CompanionsAutomated, CanChangeCompanionAi);
        _hud.AutoEndChoice(_combatPreferences.AutoEndCombat, CanChangeCompanionAi);
    }

    // The automatic end of a fight (not in CE), off by default; read when a fight opens.
    private void ChangeAutoEndPreference(bool enabled)
    {
        if (!CanChangeCompanionAi) { ApplyCompanionAiPreference(); return; }
        _combatPreferences = _combatPreferences with { AutoEndCombat = enabled };
        if (!_test || _checkingCombatPreferences)
        {
            try { CombatPreferencesFile.Write(CombatPreferencesPath, _combatPreferences); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                GD.Print("COMBAT_PREFERENCES_SAVE_FAILED: " + error.Message);
                NavigationStatus("Preferência aplicada nesta sessão · não foi possível salvá-la");
            }
        }
        ApplyCompanionAiPreference();
        NavigationStatus(enabled ? "Fim automático da luta: a luta acaba quando nenhum inimigo ameaça mais." : "Fim da luta como no Fallout 2: você a encerra pelo botão.");
    }

    private void ChangeCompanionAiPreference(bool enabled)
    {
        if (!CanChangeCompanionAi) { ApplyCompanionAiPreference(); return; }
        _combatPreferences = _combatPreferences with { CompanionsAutomated = enabled };
        if (!_test || _checkingCombatPreferences)
        {
            try { CombatPreferencesFile.Write(CombatPreferencesPath, _combatPreferences); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                GD.Print("COMBAT_PREFERENCES_SAVE_FAILED: " + error.Message);
                NavigationStatus("Preferência aplicada nesta sessão · não foi possível salvá-la");
            }
        }
        ApplyCompanionAiPreference();
        NavigationStatus(enabled ? "Companheiros pela IA: cada um joga o próprio turno." : "Companheiros pela sua mão: você joga o turno de cada um.");
    }

    private static IReadOnlyDictionary<int, PartyMemberOptions>? ReadPartyMembers(GameData data)
    {
        try { return PartyMemberCatalog.Read(data.Read("data/party.txt").Bytes); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException)
        { GD.Print("PARTY_TXT_UNAVAILABLE: " + error.Message); return null; }
    }

    /// <summary>The talk offers Combat Control for a recruited companion party.txt lists (CE: the speaker is a party member).</summary>
    private bool CombatControlAvailable(string key) => _campaign?.CombatControl(key) is { Options: not null };

    private string CustomText(int id)
    {
        if (_customMessages == null && _directory != null)
        {
            try { _customMessages = MessageTextFile.Read(GetOrLoadGameData(_directory).Read($"text/{_objectText?.Language ?? "english"}/game/custom.msg")); }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { GD.Print("CUSTOM_MSG_UNAVAILABLE: " + error.Message); }
        }
        return _customMessages?.Entries.TryGetValue(id, out var entry) == true ? entry.Text : $"[{id}]";
    }

    // proto.msg (CE gProtoMessageList): the companion's answer to the best-weapon button.
    private string ProtoText(int id)
    {
        if (_protoMessages == null && _directory != null)
        {
            try { _protoMessages = MessageTextFile.Read(GetOrLoadGameData(_directory).Read($"text/{_objectText?.Language ?? "english"}/game/proto.msg")); }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { GD.Print("PROTO_MSG_UNAVAILABLE: " + error.Message); }
        }
        return _protoMessages?.Entries.TryGetValue(id, out var entry) == true ? entry.Text : $"[{id}]";
    }

    private void OpenCombatControlWindow(string key, string name, Window? parent = null)
    {
        if (_campaign is not { } world || world.CombatControl(key) is not { Options: { } options }) { NavigationStatus("Controle de combate indisponível agora."); return; }
        _combatControlWindow?.QueueFree();
        var window = new AcceptDialog { Name = "CombatControlWindow", Title = $"Controle de combate · {name}", Exclusive = true, Transient = true, Theme = _hud.GetChild<Control>(0).Theme };
        window.GetOkButton().Text = CustomText(10);
        _combatControlWindow = window;
        var layout = new VBoxContainer { Name = "CombatControlLayout" };
        layout.AddThemeConstantOverride("separation", 8);
        var status = new Label { Name = "CombatControlStatus", Modulate = new Color("9fb2a8") };
        var dispositions = new HBoxContainer { Name = "CombatControlDispositions" };
        var custom = new GridContainer { Name = "CombatControlCustom", Columns = 2 };
        // CE's W button: the companion takes the best weapon of its bag by its packet and reloads it.
        var bestWeapon = new Button
        {
            Name = "CombatControlBestWeapon", Text = $"Pegar melhor arma ({OS.GetKeycodeString(BestWeaponKey)})", FocusMode = Control.FocusModeEnum.None,
            Shortcut = new Shortcut { Events = new Godot.Collections.Array { new InputEventKey { Keycode = BestWeaponKey } } }
        };
        layout.AddChild(dispositions); layout.AddChild(bestWeapon); layout.AddChild(new HSeparator()); layout.AddChild(custom); layout.AddChild(status);
        window.AddChild(layout);

        void Refresh()
        {
            if (world.CombatControl(key) is not { } now) { window.Hide(); return; }
            foreach (var (disposition, label) in DispositionButtons)
                if (dispositions.GetNodeOrNull<Button>($"Disposition{disposition}") is { } button)
                {
                    button.Disabled = !options.SupportsDisposition(disposition);
                    button.SetPressedNoSignal(now.Disposition == disposition);
                }
            foreach (var (option, _, choices) in CustomSettings)
                if (custom.GetNodeOrNull<OptionButton>($"Custom{option}") is { } list)
                {
                    int current = option switch
                    {
                        CombatControlOption.AreaAttackMode => now.AreaAttackMode, CombatControlOption.RunAwayMode => now.RunAwayMode,
                        CombatControlOption.BestWeapon => now.BestWeapon, CombatControlOption.Distance => now.Distance,
                        CombatControlOption.AttackWho => now.AttackWho, _ => now.ChemUse,
                    };
                    list.Select(Array.FindIndex(choices, c => c.Value == current));
                    list.Disabled = now.Disposition != 0;
                }
            status.Text = $"Pacote {now.Packet}" + (world.CompanionsAutomated ? " · joga pela IA" : " · você joga o turno dele (ligue \"Companheiros pela IA\" no HUD)");
        }

        bestWeapon.Pressed += () =>
        {
            if (world.UseCompanionBestWeapon(key, new FalloutRemake.Runtime.Combat.SeededCombatRandom((ulong)DateTime.UtcNow.Ticks)) is not { } result)
            {
                NavigationStatus("Controle de combate indisponível agora.");
                Refresh();
                return;
            }
            string weaponName = result.Weapon is { } held && world.CompanionItems(key).FirstOrDefault(i => i.Map == held.Map && i.Source.Key == held.ItemKey) is { } item
                ? ShortName(OriginalText(item.Source)?.Name ?? WeaponPrototypeName(item.Source.Header.Pid) ?? $"PID {item.Source.Header.Pid}") : "";
            Refresh();
            status.Text = result.Message is int message
                ? $"{name}: \"{ProtoText(message)}\" · empunha {weaponName}" + (result.RoundsLoaded > 0 ? $", recarregada com {result.RoundsLoaded}" : "")
                : $"{name} não tem arma que o pacote dele use; fica de mãos vazias.";
        };
        foreach (var (disposition, label) in DispositionButtons)
        {
            var button = new Button { Name = $"Disposition{disposition}", Text = label, ToggleMode = true, FocusMode = Control.FocusModeEnum.None };
            int chosen = disposition;
            button.Pressed += () =>
            {
                if (!world.SetCompanionDisposition(key, chosen)) NavigationStatus("Esta disposição não está disponível para este companheiro.");
                Refresh();
            };
            dispositions.AddChild(button);
        }
        foreach (var (option, title, choices) in CustomSettings)
        {
            custom.AddChild(new Label { Text = CustomText(title) });
            var list = new OptionButton { Name = $"Custom{option}", FocusMode = Control.FocusModeEnum.None };
            for (int i = 0; i < choices.Length; i++)
            {
                list.AddItem(CustomText(choices[i].Message), i);
                bool offered = option switch
                {
                    CombatControlOption.AreaAttackMode => options.SupportsAreaAttackMode(choices[i].Value),
                    CombatControlOption.RunAwayMode => options.SupportsRunAwayMode(choices[i].Value),
                    CombatControlOption.BestWeapon => options.SupportsBestWeapon(choices[i].Value),
                    CombatControlOption.Distance => options.SupportsDistance(choices[i].Value),
                    CombatControlOption.AttackWho => options.SupportsAttackWho(choices[i].Value),
                    _ => options.SupportsChemUse(choices[i].Value),
                };
                list.SetItemDisabled(i, !offered);
            }
            CombatControlOption which = option;
            list.ItemSelected += index =>
            {
                if (index < 0 || index >= choices.Length || !world.SetCompanionCustom(key, which, choices[index].Value))
                    NavigationStatus("Esta escolha não está disponível para este companheiro.");
                Refresh();
            };
            custom.AddChild(list);
        }
        window.Confirmed += () => { if (_combatControlWindow == window) _combatControlWindow = null; window.QueueFree(); };
        window.Canceled += () => { if (_combatControlWindow == window) _combatControlWindow = null; window.QueueFree(); };
        (parent ?? (Node)_hud).AddChild(window);
        Refresh();
        window.PopupCentered(new Vector2I(560, 320));
    }
}
