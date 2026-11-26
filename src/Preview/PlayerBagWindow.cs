using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class PlayerBagWindow : AcceptDialog
{
    private readonly Tree _items = new() { Name = "CarriedItems", Columns = 4, HideRoot = true, ColumnTitlesVisible = true,
        CustomMinimumSize = new Vector2(860, 240), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
    private readonly TextureRect _art = new() { CustomMinimumSize = new Vector2(96, 100), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = Control.TextureFilterEnum.Nearest, Visible = false, TooltipText = "Imagem original do item" };
    private readonly RichTextLabel _detail = new() { BbcodeEnabled = false, CustomMinimumSize = new Vector2(0, 100), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _summary = new();
    private readonly Button _returnOne = new() { Name = "ReturnOneAction", Text = "Devolver 1", Disabled = true },
        _returnStack = new() { Name = "ReturnStackAction", Text = "Devolver esta pilha", Disabled = true },
        _returnOrigin = new() { Name = "ReturnOriginAction", Text = "Devolver tudo à origem", Disabled = true },
        _approach = new() { Name = "BagOriginApproachAction", Text = "Voltar ao recipiente", Disabled = true },
        _dropItem = new() { Name = "DropItemAction", Text = "Jogar no chão", Disabled = true };
    private readonly RichTextLabel _returnStatus = new() { BbcodeEnabled = false, CustomMinimumSize = new Vector2(860, 64) };
    private readonly Dictionary<string, CarriedItem> _lines = new();
    private readonly QuantityTransfer _quantity = new() { Name = "ReturnQuantity", Visible = false };
    private readonly Button _prepareExplosive = new() { Name = "PrepareExplosiveAction", Text = "Armar explosivo", Visible = false, Disabled = true };
    private readonly Button _useDrug = new() { Name = "UseDrugAction", Text = "Usar (8–18 HP)", Visible = false, Disabled = true };
    private readonly Button _useTool = new() { Name = "UseToolAction", Text = "Usar em objeto", Visible = false };
    // FO2's two item slots: a carried weapon goes into a hand; an empty left hand punches and an empty right hand kicks.
    private readonly Button _wieldLeft = new() { Name = "WieldLeftAction", Text = "Mão esquerda", Visible = false, Disabled = true },
        _wieldRight = new() { Name = "WieldRightAction", Text = "Mão direita", Visible = false, Disabled = true },
        _putAway = new() { Name = "PutAwayAction", Text = "Guardar na bolsa", Visible = false, Disabled = true };
    // FO2's armor slot: one carried armor is worn and adds its AC, DR and DT.
    private readonly Button _wear = new() { Name = "WearAction", Text = "Vestir", Visible = false, Disabled = true },
        _takeOff = new() { Name = "TakeOffAction", Text = "Tirar", Visible = false, Disabled = true };
    private Func<CarriedItem, Hand?>? _heldIn;
    private Func<CarriedItem, Hand, HandStatus>? _canWield;
    private Func<CarriedItem, bool>? _worn;
    private Func<CarriedItem, HandStatus>? _canWear;
    public Action<CarriedItem, Hand>? WieldRequested;
    public Action<Hand>? PutAwayRequested;
    public Action<CarriedItem>? WearRequested;
    public Action? TakeOffRequested;
    private Func<CarriedItem, DrugUseStatus>? _canUseDrug;
    public Action<CarriedItem>? UseDrugRequested;
    public Func<CarriedItem, bool>? CanUseTool;
    public Action<CarriedItem>? UseToolRequested;
    public Action<CarriedItem>? PrepareExplosiveRequested;
    private Func<CarriedItem, ExplosiveProposalStatus>? _canPrepareExplosive;
    private readonly Button _barrierApproach = new() { Name = "BarrierPlacementApproach", Text = "Ir à barreira", Visible = false, Disabled = true };
    private Func<CarriedItem, bool>? _canApproachBarrier;
    private Func<ExplosiveProposalStatus, string>? _preparationHint;
    public Action<CarriedItem>? BarrierApproachRequested;
    private Func<CarriedItem, PrototypeText?>? _text;
    private Func<int, string>? _mapName;
    private Func<CarriedItem, int, ItemTakeStatus>? _canReturn;
    private Func<CarriedItem, ItemTakeStatus>? _canReturnAll;
    private Func<CarriedItem, int, ItemTakeStatus>? _canDrop;
    private Func<CarriedItem, ItemOriginPlan?>? _originRoute;
    public Action<CarriedItem, int>? ReturnRequested;
    public Action<CarriedItem>? ReturnAllRequested;
    public Action<CarriedItem, int>? DropRequested;
    public Action<CarriedItem>? ApproachRequested;
    public CarriedItem? SelectedItem { get; private set; }
    public long TotalQuantity { get; private set; }
    public int RowCount => _lines.Count;
    public string DetailText => _detail.Text;
    public string SummaryText => _summary.Text;
    public string SelectedWeightText => _items.GetSelected()?.GetText(2) ?? "";
    public int? SelectedArtFid => _art.Texture?.GetMeta("inventory_fid").AsInt32();
    public string ReturnStatusText => _returnStatus.Text;
    private ClassicNativeDialogCanvas? _native;
    private readonly Button _companions = new() { Name = "BagCompanionsAction", Text = "Companheiros", Visible = false };
    public Action? CompanionsRequested;
    public void SetCompanionsAvailable(bool available) => _companions.Visible = available;
    private readonly TextureRect _leftHandArt = new(), _rightHandArt = new(), _armorArt = new();
    public bool ReadableLayout => _items.GetGlobalRect().Size.X >= 68 && _items.GetGlobalRect().Size.Y >= 180
        && _detail.GetGlobalRect().Size.X >= 140 && _detail.GetGlobalRect().Size.Y >= 140;
    public string LayoutDiagnostic => $"items={_items.GetGlobalRect()}, detail={_detail.GetGlobalRect()}, native={_native?.Scale}, window={Size}";
    public override void _Ready()
    {
        Title = "Bolsa do personagem"; Exclusive = true; Transient = true; GetOkButton().Text = "Fechar";
        WindowInput += input => { if (input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.I }) { SetInputAsHandled(); EmitSignal(SignalName.Canceled); } };
        var scroll = new ScrollContainer { Name = "DialogScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect); AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill }; scroll.AddChild(body);
        scroll.OffsetLeft = 20; scroll.OffsetRight = -20; scroll.OffsetTop = 20; scroll.OffsetBottom = -60; body.AddThemeConstantOverride("separation", 12);
        body.AddChild(_summary); body.AddChild(_items); var detail = new HBoxContainer(); detail.AddThemeConstantOverride("separation", 16);
        detail.AddChild(_art); detail.AddChild(_detail); body.AddChild(detail);
        body.AddChild(_returnStatus); var actions = new HFlowContainer(); body.AddChild(actions); actions.AddChild(_approach); actions.AddChild(_returnOne); actions.AddChild(_returnStack); actions.AddChild(_returnOrigin);
        actions.AddChild(_quantity); _quantity.Requested = qty => { if (SelectedItem != null) ReturnRequested?.Invoke(SelectedItem, qty); };
        actions.AddChild(_useDrug); actions.AddChild(_wieldLeft); actions.AddChild(_wieldRight); actions.AddChild(_putAway);
        _wieldLeft.Pressed += () => { if (!_wieldLeft.Disabled && SelectedItem != null) WieldRequested?.Invoke(SelectedItem, Hand.Left); };
        _wieldRight.Pressed += () => { if (!_wieldRight.Disabled && SelectedItem != null) WieldRequested?.Invoke(SelectedItem, Hand.Right); };
        _putAway.Pressed += () => { if (!_putAway.Disabled && SelectedItem != null && _heldIn?.Invoke(SelectedItem) is Hand hand) PutAwayRequested?.Invoke(hand); };
        actions.AddChild(_wear); actions.AddChild(_takeOff);
        _wear.Pressed += () => { if (!_wear.Disabled && SelectedItem != null) WearRequested?.Invoke(SelectedItem); };
        _takeOff.Pressed += () => { if (!_takeOff.Disabled && SelectedItem != null && _worn?.Invoke(SelectedItem) == true) TakeOffRequested?.Invoke(); };
        actions.AddChild(_prepareExplosive);
        actions.AddChild(_barrierApproach);
        actions.AddChild(_dropItem);
        _dropItem.Pressed += () => { if (!_dropItem.Disabled && SelectedItem != null) RequestDrop(SelectedItem, SelectedItem.Quantity); };
        _useDrug.Pressed += () => { if (!_useDrug.Disabled && SelectedItem != null) UseDrugRequested?.Invoke(SelectedItem); };
        actions.AddChild(_useTool);
        _useTool.Pressed += () => { if (SelectedItem is { } item && CanUseTool?.Invoke(item) == true) UseToolRequested?.Invoke(item); };
        _barrierApproach.Pressed += () => { if (!_barrierApproach.Disabled && SelectedItem != null) BarrierApproachRequested?.Invoke(SelectedItem); };
        _prepareExplosive.Pressed += () => { if (!_prepareExplosive.Disabled && SelectedItem != null) PrepareExplosiveRequested?.Invoke(SelectedItem); };
        _approach.Pressed += () => { if (!_approach.Disabled && SelectedItem != null) ApproachRequested?.Invoke(SelectedItem); };
        _returnOne.Pressed += () => { if (!_returnOne.Disabled && SelectedItem != null) ReturnRequested?.Invoke(SelectedItem, 1); };
        _returnStack.Pressed += () => { if (!_returnStack.Disabled && SelectedItem != null) ReturnRequested?.Invoke(SelectedItem, SelectedItem.Quantity); };
        _returnOrigin.Pressed += () => { if (!_returnOrigin.Disabled && SelectedItem != null) ReturnAllRequested?.Invoke(SelectedItem); };
        body.AddChild(new Label { Text = "K salva a bolsa junto da posição, portas e XP, depois de fechar esta janela." });
        _items.SetColumnTitle(0, "Item"); _items.SetColumnTitle(1, "Quantidade"); _items.SetColumnTitle(2, "Peso"); _items.SetColumnTitle(3, "Encontrado em");
        _items.SetColumnExpand(1, false); _items.SetColumnCustomMinimumWidth(1, 100);
        _items.SetColumnExpand(2, false); _items.SetColumnCustomMinimumWidth(2, 110);
        _items.SetColumnExpand(3, false); _items.SetColumnCustomMinimumWidth(3, 220);
        _items.ItemSelected += ShowSelected;
        ConfigureClassicLayout(scroll, actions);
    }
    private void ConfigureClassicLayout(ScrollContainer oldScroll, HFlowContainer actions)
    {
        ClassicInterfaceSkin.Apply(this, "inventory", new Rect2());
        _native = new ClassicNativeDialogCanvas(this, "inventory"); AddChild(_native); oldScroll.Hide();
        _native.Ready += () => _native.MouseFilter = Control.MouseFilterEnum.Stop;
        _native.Place(_items, new(46, 35, 64, 288), 8);
        _items.ColumnTitlesVisible = false;
        _items.SetColumnExpand(0, true); _items.SetColumnClipContent(0, true);
        _items.SetColumnCustomMinimumWidth(1, 15);
        _items.SetColumnCustomMinimumWidth(2, 1); _items.SetColumnClipContent(2, true);
        _items.SetColumnCustomMinimumWidth(3, 1); _items.SetColumnClipContent(3, true);
        _native.Place(_detail, new(297, 44, 143, 146), 9);
        _summary.AutowrapMode = TextServer.AutowrapMode.WordSmart; _summary.ClipText = true;
        _native.Place(_summary, new(297, 197, 143, 37), 8);
        foreach (var (art, name, rect) in new[] { (_leftHandArt, "ClassicLeftHand", new Rect2(154, 286, 90, 61)),
            (_rightHandArt, "ClassicRightHand", new Rect2(245, 286, 90, 61)), (_armorArt, "ClassicArmor", new Rect2(154, 183, 90, 61)) })
        {
            art.Name = name; art.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize; art.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
            art.MouseFilter = Control.MouseFilterEnum.Ignore; _native.AddChild(art); _native.Place(art, rect);
        }
        var overlay = ClassicNativeDialogCanvas.Overlay(this, "BagManagementOverlay");
        var drawer = new ScrollContainer { Name = "BagManagementDrawer", Visible = false, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        overlay.AddChild(drawer); var content = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; drawer.AddChild(content);
        var detailRow = new HBoxContainer(); content.AddChild(detailRow);
        _art.Reparent(detailRow, false); _art.CustomMinimumSize = new(70, 70);
        _returnStatus.Reparent(detailRow, false); _returnStatus.CustomMinimumSize = new(0, 70); _returnStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        actions.Reparent(content, false);
        var toggle = new Button { Name = "BagManagementToggle", Text = "", Flat = true, TooltipText = "Ações especiais e origem do item" }; _native.AddChild(toggle);
        _native.Place(toggle, new(367, 256, 75, 52));
        void Layout()
        {
            float reserve = drawer.Visible ? 220 : 0;
            drawer.Position = new(20, Size.Y - reserve + 4); drawer.Size = new(Size.X - 40, reserve - 48);
            _native.SetBottomReserve(reserve);
        }
        toggle.Pressed += () => { drawer.Visible = !drawer.Visible; Layout(); };
        SizeChanged += Layout; Layout();
        GetOkButton().Hide();
        ClassicNativeDialogCanvas.NativeButton(_native, "ClassicBagDone", new(354, 322, 120, 32), "", "Fechar inventário", () => GetOkButton().EmitSignal(BaseButton.SignalName.Pressed));
        _items.ItemActivated += () => { drawer.Show(); Layout(); };
        BuildDragLayout();
        _native.AddChild(_companions);
        _native.Place(_companions, new(154, 250, 134, 25), 10);
        _companions.Pressed += () => { if (_companions.Visible) CompanionsRequested?.Invoke(); };
    }
    public void Refresh(CarriedItem[] items, Func<CarriedItem, PrototypeText?> text, Func<int, string> mapName, long? carriedWeight, int capacity,
        Func<CarriedItem, long?> unitWeight, Func<CarriedItem, int, ItemTakeStatus>? canReturn = null, Func<CarriedItem, ItemOriginPlan?>? originRoute = null,
        Func<CarriedItem, Texture2D?>? artwork = null, Func<CarriedItem, ExplosiveProposalStatus>? canPrepareExplosive = null,
        Func<ExplosiveProposalStatus, string>? preparationHint = null, Func<CarriedItem, bool>? canApproachBarrier = null,
        Func<CarriedItem, ItemTakeStatus>? canReturnAll = null, Func<CarriedItem, DrugUseStatus>? canUseDrug = null, string? carrier = null,
        Func<CarriedItem, Hand?>? heldIn = null, Func<CarriedItem, Hand, HandStatus>? canWield = null,
        Func<CarriedItem, bool>? worn = null, Func<CarriedItem, HandStatus>? canWear = null,
        Func<CarriedItem, int, ItemTakeStatus>? canDrop = null)
    {
        _heldIn = heldIn; _canWield = canWield; _worn = worn; _canWear = canWear; _canDrop = canDrop;
        string? selected = SelectedItem == null ? null : RowKey(SelectedItem);
        _text = text; _mapName = mapName; _canReturn = canReturn; _originRoute = originRoute; _canPrepareExplosive = canPrepareExplosive;
        _preparationHint = preparationHint; _canApproachBarrier = canApproachBarrier; _canReturnAll = canReturnAll; _canUseDrug = canUseDrug;
        _lines.Clear(); _items.Clear(); TreeItem root = _items.CreateItem(); TreeItem? select = null;
        TotalQuantity = items.Sum(i => (long)i.Quantity);
        _summary.Text = items.Length == 0 ? "Sua bolsa está vazia." : $"{TotalQuantity} {(TotalQuantity == 1 ? "unidade" : "unidades")} em {items.Length} {(items.Length == 1 ? "pilha" : "pilhas")}";
        _summary.Text += $" · Carga: {CarryWeightText.Load(carriedWeight, capacity)} · {carrier ?? $"Força {CarryWeight.TestStrength} (perfil de teste)"}";
        _summary.TooltipText = _summary.Text;
        _leftHandArt.Texture = _rightHandArt.Texture = _armorArt.Texture = null;
        foreach (CarriedItem item in items)
        {
            string key = RowKey(item); _lines.Add(key, item); TreeItem row = _items.CreateItem(root);
            string held = heldIn?.Invoke(item) switch { Hand.Left => " · mão esquerda", Hand.Right => " · mão direita", _ => worn?.Invoke(item) == true ? " · vestida" : "" };
            row.SetText(0, (text(item)?.Name ?? "Item sem nome") + held); row.SetText(1, item.Quantity.ToString()); row.SetText(2, CarryWeightText.Stack(unitWeight(item), item.Quantity));
            row.SetText(3, mapName(item.Map)); row.SetMetadata(0, key);
            row.SetTooltipText(0, $"{text(item)?.Name ?? "Item sem nome"}{held}\n{item.Quantity} unidade(s) · {CarryWeightText.Stack(unitWeight(item), item.Quantity)}\nOrigem: {mapName(item.Map)}");
            Texture2D? icon = artwork?.Invoke(item); if (icon != null) { row.SetIcon(0, icon); row.SetIconMaxWidth(0, 38); }
            if (heldIn?.Invoke(item) == Hand.Left) _leftHandArt.Texture = icon;
            if (heldIn?.Invoke(item) == Hand.Right) _rightHandArt.Texture = icon;
            if (worn?.Invoke(item) == true) _armorArt.Texture = icon;
            if (key == selected || select == null) select = row;
        }
        SelectedItem = null; _art.Texture = null; _art.Visible = false;
        _detail.Text = items.Length == 0 ? "Recolha itens de recipientes com J. Itens recolhidos acompanham você ao trocar de área." : "Selecione um item para consultar a descrição.";
        _returnOne.Disabled = _returnStack.Disabled = _returnOrigin.Disabled = _approach.Disabled = _dropItem.Disabled = true; _returnOrigin.TooltipText = "";
        _returnStatus.Text = ""; _quantity.Configure(0, "Devolver quantidade", null);
        _prepareExplosive.Visible = false; _prepareExplosive.Disabled = true;
        _useDrug.Visible = false; _useDrug.Disabled = true;
        _useTool.Visible = false;
        _wieldLeft.Visible = _wieldRight.Visible = _putAway.Visible = _wear.Visible = _takeOff.Visible = false;
        _barrierApproach.Visible = false; _barrierApproach.Disabled = true;
        if (select != null) { select.Select(0); ShowSelected(); }
        RefreshDragInventory();
    }
    public static string DrugHint(DrugUseStatus status) => status switch
    {
        DrugUseStatus.Ready => "Tomar uma unidade agora: cura de 8 a 18 HP e PE −1 por 6 horas de jogo (sem custo de AP fora do combate). O que passar do máximo se perde.",
        DrugUseStatus.Busy => "Pare de andar para usar o item.",
        DrugUseStatus.InCombat => "Em combate, use H (4 AP).",
        DrugUseStatus.NoItem => "Você já não carrega esta unidade.",
        _ => "Este item ainda não tem uso modelado."
    };
    /// <summary>Selects the row of a carried stack, as a click would.</summary>
    public bool Select(CarriedItem item)
    {
        TreeItem? row = _items.GetRoot()?.GetChildren().FirstOrDefault(r => r.GetMetadata(0).AsString() == RowKey(item));
        if (row == null) return false;
        row.Select(0); ShowSelected(); return true;
    }
    public static string HandHint(HandStatus status) => status switch
    {
        HandStatus.Ready => "Empunhar nesta mão. A mão ativa é a que ataca; X troca de mão.",
        HandStatus.Busy => "Pare de andar para trocar o que está na mão.",
        HandStatus.InCombat => "Empunhar fica para fora do combate.",
        HandStatus.Unsupported => "Esta arma não é suportada: lança-chamas, uma pilha de armas iguais ou munição que o jogo não lê.",
        HandStatus.NoItem => "Você já não carrega este item.",
        _ => "Este item não é uma arma."
    };
    public static string WearHint(HandStatus status) => status switch
    {
        HandStatus.Ready => "Vestir: a CA, a resistência (RD), o limiar de dano (LD) e o perk da armadura (Força, radiação) passam a valer.",
        HandStatus.Unsupported => "O perk desta armadura não é um dos que as armaduras originais usam.",
        HandStatus.Busy => "Pare de andar para trocar de armadura.",
        HandStatus.InCombat => "Em combate, abra a bolsa no seu turno (4 AP) para trocar de armadura.",
        HandStatus.NoItem => "Você já não carrega este item.",
        _ => "Este item não é uma armadura."
    };
    internal static string RowKey(CarriedItem item) => $"{item.Map}:{item.Source.Key}";
    private void ShowSelected()
    {
        TreeItem? selected = _items.GetSelected(); if (selected == null || !_lines.TryGetValue(selected.GetMetadata(0).AsString(), out var item)) return;
        SelectedItem = item; PrototypeText? text = _text!(item);
        ExplosiveProposalStatus preparation = _canPrepareExplosive?.Invoke(item) ?? ExplosiveProposalStatus.Unsupported;
        _prepareExplosive.Visible = ItemUseProfile.ForPid(item.Source.Header.Pid) != null;
        _prepareExplosive.Disabled = preparation != ExplosiveProposalStatus.Ready;
        _prepareExplosive.TooltipText = preparation == ExplosiveProposalStatus.Ready ? "Escolher prazo e posicionar uma unidade" : _preparationHint?.Invoke(preparation) ?? ExplosivePreparationWindow.Hint(preparation);
        _barrierApproach.Visible = _prepareExplosive.Visible;
        DrugUseStatus drug = _canUseDrug?.Invoke(item) ?? DrugUseStatus.Unsupported;
        _useDrug.Visible = item.Source.Header.Pid == HealingDrugProfile.Pid;
        _useDrug.Disabled = drug != DrugUseStatus.Ready;
        _useDrug.TooltipText = DrugHint(drug);
        _useTool.Visible = CanUseTool?.Invoke(item) == true;
        _barrierApproach.Disabled = _canApproachBarrier?.Invoke(item) != true;
        HandStatus left = _canWield?.Invoke(item, Hand.Left) ?? HandStatus.NotWeapon, right = _canWield?.Invoke(item, Hand.Right) ?? HandStatus.NotWeapon;
        Hand? holding = _heldIn?.Invoke(item);
        _wieldLeft.Visible = _wieldRight.Visible = left != HandStatus.NotWeapon;
        _wieldLeft.Disabled = left != HandStatus.Ready || holding == Hand.Left; _wieldRight.Disabled = right != HandStatus.Ready || holding == Hand.Right;
        _wieldLeft.TooltipText = _wieldRight.TooltipText = HandHint(left);
        _putAway.Visible = holding != null; _putAway.Disabled = holding == null;
        HandStatus wear = _canWear?.Invoke(item) ?? HandStatus.NotArmor; bool wearing = _worn?.Invoke(item) == true;
        _wear.Visible = wear != HandStatus.NotArmor; _wear.Disabled = wear != HandStatus.Ready || wearing; _wear.TooltipText = WearHint(wear);
        _takeOff.Visible = wearing; _takeOff.Disabled = !wearing;
        _art.Texture = selected.GetIcon(0); _art.Visible = _art.Texture != null;
        _detail.Text = $"{text?.Name ?? "Item sem nome"}\n\n{text?.Description ?? "Descrição indisponível."}\n\nEncontrado em {_mapName!(item.Map)}.";
        ItemTakeStatus status = _canReturn?.Invoke(item, 1) ?? ItemTakeStatus.Unsupported;
        _returnStatus.Text = status == ItemTakeStatus.Ready ? "Você pode devolver ao recipiente de origem, sem usar o item."
            : status == ItemTakeStatus.Unavailable ? "Volte à área e elevação de origem para devolver este item."
            : status == ItemTakeStatus.TooFar ? "Aproxime-se do recipiente de origem para devolver."
            : status == ItemTakeStatus.Empty ? "Você já não carrega esta pilha." : ContainerLootWindow.Hint(status);
        _returnOne.Disabled = status != ItemTakeStatus.Ready;
        _returnStack.Disabled = status != ItemTakeStatus.Ready || _canReturn!(item, item.Quantity) != ItemTakeStatus.Ready;
        ItemTakeStatus allStatus = _canReturnAll?.Invoke(item) ?? ItemTakeStatus.Unsupported;
        _returnOrigin.Disabled = allStatus != ItemTakeStatus.Ready;
        long originQuantity = _lines.Values.Where(i => i.Map == item.Map && i.OwnerKey == item.OwnerKey).Sum(i => (long)i.Quantity);
        _returnOrigin.TooltipText = allStatus == ItemTakeStatus.Ready
            ? $"Devolver {originQuantity} unidade(s) ao recipiente de origem deste item. Itens de outras origens continuam na bolsa."
            : "Devolver tudo à origem: " + ContainerLootWindow.Hint(allStatus);
        ItemOriginPlan? plan = status is ItemTakeStatus.TooFar or ItemTakeStatus.Unavailable or ItemTakeStatus.AtExit ? _originRoute?.Invoke(item) : null;
        _approach.Disabled = plan == null;
        _approach.Text = plan?.Legs[0].Destination != null ? (plan.Legs[0].Tiles.Length == 1 ? "Ver passagem" : "Ir à passagem") : "Voltar ao recipiente";
        if (plan?.Legs[0].Destination is ActorLocation destination)
            _returnStatus.Text += $"\nRota: {plan.WalkingSteps} passos e {plan.Transitions} {(plan.Transitions == 1 ? "passagem" : "passagens")}. Vá até {_mapName!(destination.Map)} e use Enter. Abra B depois para continuar.";
        if (status == ItemTakeStatus.TooFar && _approach.Disabled) _returnStatus.Text = "Sem caminho até o recipiente com os bloqueios atuais.";
        _quantity.Configure(item.Quantity, "Devolver quantidade", qty => _canReturn?.Invoke(item, qty) ?? ItemTakeStatus.Unsupported);
        ItemTakeStatus dropStatus = _canDrop?.Invoke(item, 1) ?? ItemTakeStatus.Unsupported;
        _dropItem.Disabled = dropStatus != ItemTakeStatus.Ready;
        _dropItem.TooltipText = dropStatus == ItemTakeStatus.Ready ? "Jogar no chão no hex atual (J ou clique para recolher)" : ContainerLootWindow.Hint(dropStatus);
    }
}
