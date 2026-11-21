using System;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

internal partial class CompanionInventoryWindow : AcceptDialog
{
    private readonly OptionButton _members = new() { Name = "CompanionSelector", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly ItemList _playerItems = new() { Name = "CompanionPlayerItems", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly ItemList _allyItems = new() { Name = "CompanionCarriedItems", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly Button _give = new() { Name = "GiveCompanionItem", Text = "Entregar →" };
    private readonly Button _take = new() { Name = "TakeCompanionItem", Text = "← Recolher" };
    private readonly Button _equip = new() { Name = "EquipCompanionWeapon", Text = "Equipar na mão principal" };
    private readonly Label _weapon = new() { Name = "CompanionMainWeapon", TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
    private readonly Label _status = new() { Name = "CompanionInventoryStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private WorldSession _world = null!;
    private MapObject[] _roster = Array.Empty<MapObject>();
    private CarriedItem[] _player = Array.Empty<CarriedItem>(), _ally = Array.Empty<CarriedItem>();
    private Func<CarriedItem, string> _itemName = null!;
    private Func<CarriedItem, Texture2D?> _art = null!;
    private Func<bool> _current = null!;
    private Action _changed = null!;
    private string? MemberKey => _members.Selected >= 0 ? _roster[_members.Selected].Key : null;

    public void Configure(WorldSession world, MapObject[] roster, Func<MapObject, string?> memberName, Func<CarriedItem, string> itemName,
        Func<CarriedItem, Texture2D?> art, Func<bool> current, Action changed)
    {
        _world = world; _roster = roster; _itemName = itemName; _art = art; _current = current; _changed = changed;
        for (int i = 0; i < roster.Length; i++) _members.AddItem(memberName(roster[i]) ?? $"Companheiro {i + 1}");
        RefreshItems();
    }

    public override void _Ready()
    {
        Title = "Inventário do companheiro";
        Transient = Exclusive = true;
        GetOkButton().Text = "Voltar à bolsa";
        Confirmed += Close; Canceled += Close; CloseRequested += Close;
        var margin = new MarginContainer();
        AddChild(margin);
        margin.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        margin.OffsetLeft = 20; margin.OffsetTop = 16; margin.OffsetRight = -20; margin.OffsetBottom = -52;
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 12);
        margin.AddChild(body);
        var picker = new HBoxContainer();
        body.AddChild(picker);
        picker.AddChild(new Label { Text = "Companheiro" });
        picker.AddChild(_members);

        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 16);
        body.AddChild(columns);
        var player = AddColumn(columns, "Sua bolsa", _playerItems);
        player.AddChild(_give);
        var ally = AddColumn(columns, "Bolsa do companheiro", _allyItems);
        var actions = new HFlowContainer();
        ally.AddChild(actions);
        actions.AddChild(_take);
        actions.AddChild(_equip);
        body.AddChild(_weapon);
        body.AddChild(_status);

        _members.ItemSelected += _ => { _allyItems.DeselectAll(); _status.Text = ""; RefreshItems(); };
        _playerItems.ItemSelected += _ => UpdateActions();
        _allyItems.ItemSelected += _ => UpdateActions();
        _give.Pressed += () => Transfer(give: true);
        _take.Pressed += () => Transfer(give: false);
        _equip.Pressed += Equip;
    }

    private static VBoxContainer AddColumn(HBoxContainer columns, string title, ItemList items)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddChild(column);
        column.AddChild(new Label { Text = title });
        items.CustomMinimumSize = new Vector2(184, 140);
        items.FixedIconSize = new Vector2I(28, 28);
        column.AddChild(items);
        return column;
    }

    private void Close() { Hide(); QueueFree(); }

    private void RefreshItems()
    {
        ReplaceItems(_playerItems, ref _player, _world.Carried);
        string? key = MemberKey;
        ReplaceItems(_allyItems, ref _ally, key == null ? Array.Empty<CarriedItem>() : _world.CompanionItems(key));
        HeldItem? held = key == null ? null : _world.CompanionWeapon(key);
        CarriedItem? weapon = held == null ? null : _ally.FirstOrDefault(i => i.Map == held.Map && i.Source.Key == held.ItemKey);
        _weapon.Text = "Mão principal · " + (weapon == null ? "Vazia" : _itemName(weapon));
        _weapon.TooltipText = _weapon.Text;
        UpdateActions();
    }

    private void ReplaceItems(ItemList list, ref CarriedItem[] previous, CarriedItem[] items)
    {
        CarriedItem? selected = Selected(list, previous);
        previous = items;
        list.Clear();
        for (int i = 0; i < items.Length; i++)
        {
            CarriedItem item = items[i];
            string line = $"{_itemName(item)} ×{item.Quantity}";
            list.AddItem(line, _art(item));
            list.SetItemTooltip(i, line);
            if (selected != null && (selected.Map, selected.OwnerKey, selected.Source.Key) == (item.Map, item.OwnerKey, item.Source.Key))
                list.Select(i);
        }
    }

    private static CarriedItem? Selected(ItemList list, CarriedItem[] items)
    {
        int[] selection = list.GetSelectedItems();
        return selection.Length == 1 ? items[selection[0]] : null;
    }

    private void UpdateActions()
    {
        _give.Disabled = MemberKey == null || !_playerItems.IsAnythingSelected();
        _take.Disabled = MemberKey == null || !_allyItems.IsAnythingSelected();
        CarriedItem? item = Selected(_allyItems, _ally);
        _equip.Disabled = MemberKey == null || item == null
            || _world.InventoryPrototype(item.Map, item.Source) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype };
    }

    private bool CanAct(string key) => Visible && _current() && MemberKey == key
        && _world.CompanionEquipmentMembers().Any(m => m.Key == key);

    private void Transfer(bool give)
    {
        CarriedItem? item = give ? Selected(_playerItems, _player) : Selected(_allyItems, _ally);
        if (item == null || MemberKey is not { } key || !CanAct(key)) return;
        ItemTakeStatus Check(int qty) => CanAct(key) ? _world.CanTransferCompanionItem(key, item, qty, give) : ItemTakeStatus.Unavailable;
        void Commit(int qty)
        {
            if (!CanAct(key)) return;
            ItemTakeStatus outcome = give ? _world.GiveCompanionItem(key, item, qty) : _world.TakeCompanionItem(key, item, qty);
            if (outcome == ItemTakeStatus.Ready)
            {
                _changed();
                RefreshItems();
            }
            _status.Text = outcome == ItemTakeStatus.Ready ? $"{_itemName(item)} ×{qty} {(give ? "entregue" : "recolhido")}."
                : TransferHint(outcome, give);
        }
        ItemTakeStatus first = Check(1);
        if (first != ItemTakeStatus.Ready) { _status.Text = TransferHint(first, give); return; }
        InventoryQuantityPopup.Open(this, item.Quantity, () => CanAct(key), Check, Commit, _art(item));
    }

    private static string TransferHint(ItemTakeStatus status, bool give) => status == ItemTakeStatus.OverCapacity
        ? (give ? "A bolsa do companheiro atingiria o limite de carga." : "Sua bolsa atingiria o limite de carga.")
        : ContainerLootWindow.Hint(status);

    private void Equip()
    {
        if (Selected(_allyItems, _ally) is not { } item || MemberKey is not { } key || !CanAct(key)) return;
        HandStatus outcome = _world.EquipCompanionWeapon(key, item);
        if (outcome == HandStatus.Ready) RefreshItems();
        _status.Text = outcome switch
        {
            HandStatus.Ready => $"{_itemName(item)} equipada na mão principal.",
            HandStatus.Unsupported => "A arma é incompatível ou exige mais Força do companheiro.",
            _ => "A arma está indisponível."
        };
    }
}
