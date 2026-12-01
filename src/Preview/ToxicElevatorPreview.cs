using System;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private ICombatRandom _toxicMachineRandom = new SeededCombatRandom(unchecked((ulong)System.Environment.TickCount64));
    private AcceptDialog? _toxicElevator;

    private bool IsToxicGenerator(string key) => _campaign?.ToxicGenerator?.Key == key;
    private bool IsToxicElevatorDoor(string key) => _campaign?.ToxicElevatorDoor?.Key == key;

    private bool CanTargetToxicTool(CarriedItem item) => !InCombat && (ItemUseSceneryHere() || item.Source.Header.Pid switch
    {
        75 or 308 => _campaign?.ToxicGenerator?.Header.Elevation == _elevation,
        20 or 77 or 411 => _campaign?.ToxicElevatorDoor?.Header.Elevation == _elevation,
        _ => false,
    });

    // KLA-001 slice 34: scenery whose use_obj_on_p_proc takes any carried item (Whiskey Bob's still); kstill decides by PID.
    // Arroyo's village brahmins too (acbrahmn use_obj_on_p_proc: its drinks).
    private bool ItemUseSceneryHere() => _layout != null && System.Linq.Enumerable.Any(_layout.Objects, o => o.Kind is PreviewKind.Scenery or PreviewKind.Critter && o.Source.Header.Elevation == _elevation
        && _campaign?.AcceptsItemUse(o.Source.Key) == true);
    private bool IsToxicToolTarget(PreviewObject obj, CarriedItem item) => VisibleObject(obj) && (_campaign?.AcceptsItemUse(obj.Source.Key) == true || item.Source.Header.Pid switch
    {
        75 or 308 => IsToxicGenerator(obj.Source.Key),
        20 or 77 or 411 => IsToxicElevatorDoor(obj.Source.Key),
        _ => false,
    });

    private void BeginToxicToolTarget(CarriedItem item)
    {
        if (_walker == null || !CanTargetToxicTool(item)) return;
        CloseBag();
        CancelFriendlyInteraction();
        CancelSkilldexTargeting();
        ClearRouteHover();
        if (_walkMode) ToggleWalkMode();
        _pendingToolUse = item;
        UpdateFriendlyHover(GetViewport().GetMousePosition(), 0);
        RefreshWorldCursor();
        NavigationStatus("Selecione o objeto para usar a ferramenta. · botão direito ou Esc cancela");
    }

    private bool TryToxicToolClick(Vector2 screen, CarriedItem item)
    {
        var target = InteractionObjectAtScreen(screen);
        if (target == null || !IsToxicToolTarget(target, item))
        {
            NavigationStatus("Esta ferramenta precisa de um objeto compatível. · botão direito ou Esc cancela");
            return true;
        }
        CancelSkilldexTargeting();
        CancelFriendlyInteraction();
        BeginFriendlyInteraction(target, tool: item);
        return true;
    }

    private void RepairToxicGenerator(string key)
    {
        var result = _campaign!.UseSkillOn(CharacterSkill.Repair, key, _walker!.Moving, _toxicMachineRandom);
        string fallback = result.Status switch
        {
            PrologueSkillUseStatus.AlreadyDone => "O gerador já está ligado.",
            PrologueSkillUseStatus.TooFar => "Aproxime-se do gerador para usar Reparos.",
            PrologueSkillUseStatus.Busy => "Aguarde o personagem terminar de caminhar.",
            _ => "Não foi possível usar Reparos no gerador.",
        };
        ShowToxicMachineMessage(result.MessageId, fallback, result.Experience);
        RefreshDoorAction();
    }

    private void UseToxicToolOn(PreviewObject obj, CarriedItem tool)
    {
        var result = _campaign!.UseToxicTool(obj.Source.Key, tool, _walker!.Moving, _toxicMachineRandom);
        ShowToxicMachineMessage(result.MessageId, "Não foi possível usar esta ferramenta.", result.Experience);
        RefreshDoorAction();
    }

    private void ShowToxicMachineMessage(int messageId, string fallback, int experience)
    {
        string message = messageId switch
        {
            170 => "Você destrancou a fechadura eletrônica.",
            171 => "A fechadura eletrônica emperrou.",
            172 => "Você não conseguiu destrancar a fechadura eletrônica.",
            189 => "Você trancou a fechadura eletrônica.",
            190 => "Você não conseguiu trancar a fechadura eletrônica.",
            200 => "O gerador precisa de reparos.",
            201 => "O gerador está ligado.",
            400 => "Você consertou o gerador e ligou o elevador.",
            401 => "Você não conseguiu consertar o gerador.",
            500 => "O pé de cabra não abriu a porta do elevador.",
            501 => "A porta do elevador não tem energia.",
            503 => "Você precisa de um arrombador eletrônico para esta fechadura.",
            _ => fallback,
        };
        if (experience > 0) { BindCharacter(); message += $" (+{experience} XP)"; }
        _hud.Navigation(_walker != null, _walkMode, message);
        _hud.Modular.AppendLog("exploration", message, repeat: true);
    }

    private bool OpenToxicElevatorAt(int hex)
    {
        if (_campaign is not { } world || _walker == null || InspectorOpen || InCombat
            || world.Location.Map != PrologueWorldMap.ToxicCaves
            || world.ToxicElevatorStops is not { Count: > 0 } stops) return false;
        _walker.Halt(hex);
        SetPlayerRunning(false);
        ClearRouteVisual();
        CancelFriendlyInteraction();
        CancelSkilldexTargeting();
        if (_walkerNode != null && _layout != null) _walkerNode.Position = Point(_walker.Position - _layout.Origin, 0);

        GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new AcceptDialog
        {
            Name = "ToxicElevator", Title = "Elevador", DialogText = "Selecione o andar.", OkButtonText = "Cancelar",
            Exclusive = true, Transient = true, Theme = _hud.GetChild<Control>(0).Theme,
        };
        _toxicElevator = dialog;
        _hud.AddChild(dialog);
        var from = world.Location;
        foreach (var stop in stops)
        {
            var button = dialog.AddButton($"Andar {stop.Floor}", true);
            button.Name = $"ToxicElevatorFloor{stop.Floor}";
            button.Pressed += () =>
            {
                if (_toxicElevator != dialog || _campaign != world || world.Location != from) return;
                bool walking = _walkMode, following = _followActor;
                int xp = world.Experience, level = world.Level;
                ExitOption result = world.UseToxicElevator(stop.Floor, _walker?.Moving == true);
                CloseToxicElevator();
                if (world.Location == from) { RefreshReachability(); RefreshDoorAction(); }
                if (result.Status != ExitStatus.Ready) NavigationStatus(ExitHint(result));
                else if (world.Location != from) FinishArrival(walking, following, xp, level);
            };
        }
        void Dismiss()
        {
            if (_toxicElevator != dialog) return;
            CloseToxicElevator();
            RefreshReachability();
            RefreshDoorAction();
        }
        dialog.Confirmed += Dismiss;
        dialog.Canceled += Dismiss;
        dialog.CloseRequested += Dismiss;
        dialog.PopupCentered(new Vector2I(370, 155));
        return true;
    }

    private void CloseToxicElevator()
    {
        if (_toxicElevator is not { } dialog) return;
        _toxicElevator = null;
        dialog.Hide();
        dialog.QueueFree();
    }
}
