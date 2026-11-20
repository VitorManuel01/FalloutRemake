using System;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // Bloco F #16: development cheats, isolated from normal saves. Enabled via Preferences (HudDebugCheats) or
    // --debug-cheats (F10 toggles the panel); when disabled, F10 does nothing and active combat cheats are cleared.
    private bool _debugCheatsEnabled;
    private CombatCheats _debugCheats = CombatCheats.None;
    private PanelContainer? _debugPanel;
    private OptionButton? _debugItems;

    private void ApplyDebugCheats() { if (_combat != null) _combat.Cheats = _debugCheats; }

    private void SetDebugCheatsEnabled(bool enabled)
    {
        if (_debugCheatsEnabled == enabled) return;
        _debugCheatsEnabled = enabled;
        if (enabled)
        {
            ShowDebugPanel();
            NavigationStatus("Modo Debug / Cheats ativado · F10 alterna o painel");
        }
        else
        {
            _debugCheats = CombatCheats.None;
            ApplyDebugCheats();
            if (_debugPanel != null && IsInstanceValid(_debugPanel))
            {
                _debugPanel.QueueFree();
                _debugPanel = null;
                _debugItems = null;
            }
            NavigationStatus("Modo Debug / Cheats desativado");
        }
    }

    private void ShowDebugPanel()
    {
        if (!_debugCheatsEnabled) return;
        if (_debugPanel != null && IsInstanceValid(_debugPanel))
        {
            _debugPanel.Visible = true;
            RefreshDebugItems();
            return;
        }
        EnsureDebugPanel();
    }

    private void ToggleDebugPanel()
    {
        if (!_debugCheatsEnabled) return;
        if (_debugPanel != null && IsInstanceValid(_debugPanel)) { _debugPanel.Visible = !_debugPanel.Visible; if (_debugPanel.Visible) RefreshDebugItems(); return; }
        EnsureDebugPanel();
    }

    private void EnsureDebugPanel()
    {
        _debugPanel = new PanelContainer { Name = "DebugCheatsPanel", Position = new(16, 120), MouseFilter = Control.MouseFilterEnum.Stop };
        var box = new VBoxContainer { Name = "DebugCheatsBox" };
        _debugPanel.AddChild(box);
        box.AddChild(new Label { Text = "DEBUG / CHEATS (F10)", Modulate = new Color("ffcf40") });
        var god = new CheckButton { Name = "DebugGodMode", Text = "Modo deus (combate)", ButtonPressed = _debugCheats.PlayerInvulnerable };
        god.Toggled += on => { _debugCheats = _debugCheats with { PlayerInvulnerable = on }; ApplyDebugCheats(); NavigationStatus(on ? "Debug: modo deus" : "Debug: modo deus desligado"); };
        var oneHit = new CheckButton { Name = "DebugOneHitKill", Text = "Golpe fatal", ButtonPressed = _debugCheats.PlayerOneHitKill };
        oneHit.Toggled += on => { _debugCheats = _debugCheats with { PlayerOneHitKill = on }; ApplyDebugCheats(); NavigationStatus(on ? "Debug: golpe fatal" : "Debug: golpe fatal desligado"); };
        var kill = new Button { Name = "DebugKillHostiles", Text = "Matar hostis da área" };
        kill.Pressed += DebugKillHostiles;
        _debugItems = new OptionButton { Name = "DebugGrantItem", CustomMinimumSize = new(260, 0) };
        var grant = new Button { Name = "DebugGrantConfirm", Text = "Dar item" };
        grant.Pressed += DebugGrantSelected;
        foreach (Control c in new Control[] { god, oneHit, kill, _debugItems, grant }) box.AddChild(c);
        _hud.AddChild(_debugPanel);
        RefreshDebugItems();
    }

    private void RefreshDebugItems()
    {
        if (_debugItems == null || _campaign == null) return;
        _debugItems.Clear();
        foreach (DebugGrantableItem item in _campaign.DebugGrantableItems())
        {
            _debugItems.AddItem($"{ItemName(item)} ×{item.Quantity} · {item.OwnerKey.Split(':').Last()}");
            _debugItems.SetItemMetadata(_debugItems.ItemCount - 1, $"{item.OwnerKey}\n{item.ItemKey}");
        }
    }

    // The item's original name (pro_item.msg, as the bag shows it) followed by its PID.
    private string ItemName(DebugGrantableItem item)
    {
        string? name = null;
        if (_objectText != null && _campaign != null)
            try { name = _campaign.InventoryPrototype(_campaign.CurrentMap, item.Source) is { } prototype ? _objectText.Resolve(prototype)?.Name : null; }
            catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException) { GD.Print("DEBUG_ITEM_TEXT_UNAVAILABLE: " + error.Message); }
        return string.IsNullOrWhiteSpace(name) ? $"PID {item.Pid:X8}" : $"{ShortName(name)} (PID {item.Pid:X8})";
    }

    private void DebugKillHostiles()
    {
        if (_campaign == null) return;
        if (_combat != null) { ApplyCombatEvents(_combat.CheatKillHostiles()); NavigationStatus("Debug: hostis da luta mortos"); return; }
        string[] killed = _campaign.DebugKillHostilesOnMap();
        SyncWorldAfterCombat();
        ShowDeathScriptLines();
        NavigationStatus($"Debug: {killed.Length} hostil(is) da área morto(s)");
    }

    private void DebugGrantSelected()
    {
        if (_campaign == null || _debugItems == null || _debugItems.Selected < 0) return;
        string[] keys = _debugItems.GetItemMetadata(_debugItems.Selected).AsString().Split('\n');
        ItemTakeStatus status = _campaign.DebugGrantItem(keys[0], keys[1], 1);
        NavigationStatus(status == ItemTakeStatus.Ready ? "Debug: item no inventário" : $"Debug: item recusado ({status})");
        RefreshBag(); RefreshDebugItems();
    }
}
