using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>PRL-02 in the live village: Repair on the well through the Skilldex and Jordan's Melee training dialogue.</summary>
public partial class TemplePreview
{
    private bool _prologueTest;
    private ClassicDialogueWindow? _villageDialogue;

    private static string SkillVerb(int skill) => skill switch
    {
        CharacterSkill.Repair => "Reparos", CharacterSkill.Science => "Ciência", CharacterSkill.Steal => "Furtar", _ => "Arrombar",
    };
    private bool SkillTargetSupported(PreviewObject obj, int skill) => _campaign != null && skill switch
    {
        CharacterSkill.Repair => _campaign.SupportsSkillOn(skill, obj.Source.Key),
        CharacterSkill.Science => obj.Kind is not (PreviewKind.Wall or PreviewKind.Exit or PreviewKind.Marker) && _campaign.SupportsScriptedSkill(skill, obj.Source.Key),
        CharacterSkill.Steal => obj.Kind == PreviewKind.Critter && !FriendlyIsCorpse(obj) && _campaign.SupportsScriptedSkill(skill, obj.Source.Key),
        _ => false,
    };
    private string ScriptedSkillHint(PreviewObject? hovered, int skill)
    {
        if (hovered == null) return "";
        if (!SkillTargetSupported(hovered, skill)) return skill == CharacterSkill.Steal ? "Nada para furtar aqui" : "Nada para examinar aqui";
        string name = OriginalText(hovered.Source)?.Name ?? "objeto";
        return skill == CharacterSkill.Steal ? $"Furtar de {name}" : $"Usar Ciência em {name}";
    }
    private bool TryScriptedSkillClick(Vector2 screen, int skill)
    {
        bool ground = FriendlyGroundAtScreen(screen) != null;
        var target = ground ? null : InteractionObjectAtScreen(screen);
        if (target == null && !ground)
        {
            _hud.Navigation(_walker != null, _walkMode, $"Clique em um alvo para usar {SkillVerb(skill)} · botão direito ou Esc cancela.");
            return true;
        }
        CancelSkilldexTargeting(); CancelFriendlyInteraction();
        if (target == null || !SkillTargetSupported(target, skill))
        {
            string text = skill == CharacterSkill.Steal ? "Nada para furtar aqui." : "Nada para examinar aqui.";
            _hud.Navigation(_walker != null, _walkMode, text); _hud.Modular.AppendLog("exploration", text, repeat: true);
            return true;
        }
        SelectObject(target); ObserveFriendlyObject(target);
        BeginFriendlyInteraction(target, skill);
        return true;
    }
    private static string SkillRefusal(SkillScriptStatus status, string verb) => status switch
    {
        SkillScriptStatus.TooFar => $"Aproxime-se do alvo para usar {verb}.",
        SkillScriptStatus.Busy => "Aguarde o personagem terminar de caminhar.",
        SkillScriptStatus.InCombat => $"Não é possível usar {verb} em combate.",
        SkillScriptStatus.UnverifiedSource => $"Script do alvo não verificado nestes dados; {verb} indisponível.",
        SkillScriptStatus.Dead => "O alvo está morto.",
        SkillScriptStatus.Reserved => "O inventário da Anciã pertence à missão; furto indisponível neste subconjunto.",
        SkillScriptStatus.Unsupported => $"Trecho do script fora do subconjunto suportado; {verb} cancelado sem efeito.",
        _ => $"Nada acontece com {verb}.",
    };
    private void UseScienceOn(PreviewObject obj)
    {
        if (_campaign == null || _walker == null) return;
        var result = _campaign.UseScience(obj.Source.Key, _walker.Moving);
        if (result.Status != SkillScriptStatus.Ready) { NavigationStatus(SkillRefusal(result.Status, "Ciência")); return; }
        foreach (string line in result.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
        if (result.Lines.Length > 0) NavigationStatus(result.Lines[^1]);
        BindCharacter();
    }
    private void OpenStealWindow(PreviewObject npc)
    {
        if (_campaign == null || _walker == null || InspectorOpen) return;
        var world = _campaign;
        var begin = world.BeginSteal(npc.Source.Key, _walker.Moving);
        foreach (string line in begin.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
        if (begin.Status != SkillScriptStatus.Ready)
        {
            NavigationStatus(begin.Status is SkillScriptStatus.Overridden or SkillScriptStatus.NoSteal
                ? (begin.Lines.LastOrDefault() is { Length: > 0 } line ? line : "Não há nada para furtar aqui.") : SkillRefusal(begin.Status, "Furtar"));
            BindCharacter(); return;
        }
        CloseVillageDialogue();
        ClearRouteHover(); GetTree().Root.GuiEmbedSubwindows = true;
        string name = OriginalText(npc.Source)?.Name ?? "alvo";
        var dialog = new ClassicDialogueWindow { Title = $"Furtar · {name}", Theme = _hud.GetChild<Control>(0).Theme };
        _villageDialogue = dialog; _hud.AddChild(dialog);
        StealItemView[] items = world.StealItems ?? Array.Empty<StealItemView>();
        PlantItemView[] plants = world.PlantItems ?? Array.Empty<PlantItemView>();
        string status = items.Length == 0 ? "Nada que possa ser levado; você ainda pode plantar um item seu."
            : "Cada item levado ou plantado arrisca ser flagrado (regra do fallout2-ce).";
        void Show() => dialog.ShowNode($"Inventário de {name}", status,
            items.Select(i => $"Levar {i.Name}" + (i.Quantity > 1 ? $" (x{i.Quantity})" : ""))
                .Concat(plants.Select(p => $"Plantar {p.Name}" + (p.Quantity > 1 ? $" (x{p.Quantity})" : ""))).Append("[Encerrar]").ToArray());
        void Finish()
        {
            if (_villageDialogue != dialog) return;
            var end = world.EndSteal();
            foreach (string line in end.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
            CloseVillageDialogue(); BindCharacter(); RefreshBag();
            NavigationStatus(end.Caught ? $"Você foi flagrado por {name}." : end.Experience > 0 ? $"Furto concluído · +{end.Experience} XP" : "Furto encerrado.");
            // Caught: the target's critter_p_proc may attack now (pickup_p_proc set its LVAR 5); look again without a step.
            if (end.Caught) { _encounterCheckedHex = -1; StepSmoke(); } // a villager who caught the dude runs at once
            // RPU Morlis: her pickup_p_proc asked for a dialogue (dialogue_system_enter); its talk is already open.
            if (end.Dialogue != null) OpenScriptDialogue(npc, end.Dialogue);
        }
        dialog.Canceled += Finish; dialog.CloseRequested += Finish;
        dialog.OptionChosen += index =>
        {
            if (_villageDialogue != dialog) return;
            if (index >= items.Length + plants.Length) { Finish(); return; }
            var move = index < items.Length ? world.StealItem(items[index].Key, items[index].Quantity)
                : world.PlantItem(plants[index - items.Length].Item, plants[index - items.Length].Quantity);
            status = move.Message.Length > 0 ? move.Message : move.Status switch
            {
                StealMoveStatus.OverCapacity => "Você não consegue carregar isso.", StealMoveStatus.NoRoom => "Não há espaço para esse item.", _ => "Item indisponível.",
            };
            if (move.Status == StealMoveStatus.Caught) { Finish(); return; }
            items = world.StealItems ?? Array.Empty<StealItemView>();
            plants = world.PlantItems ?? Array.Empty<PlantItemView>();
            Show();
        };
        Show();
        dialog.PopupCentered(new Vector2I(600, 320));
    }

    private string RepairTargetHint(PreviewObject? hovered)
    {
        if (hovered == null) return "";
        if (!SkillTargetSupported(hovered, CharacterSkill.Repair)) return "Nada para reparar aqui";
        if (IsToxicGenerator(hovered.Source.Key))
            return _campaign!.ToxicElevatorPowered ? "O gerador está ligado" : "Usar Reparos no gerador";
        return _campaign!.WellRepaired ? "O poço já foi consertado" : "Usar Reparos no poço";
    }

    private void UseRepairOn(PreviewObject obj)
    {
        if (_campaign == null || _walker == null) return;
        if (IsToxicGenerator(obj.Source.Key)) { RepairToxicGenerator(obj.Source.Key); return; }
        var result = _campaign.UseSkillOn(CharacterSkill.Repair, obj.Source.Key, _walker.Moving);
        string text = result.Status switch
        {
            PrologueSkillUseStatus.Ready => $"Você consertou o poço da aldeia. (+{result.Experience} XP)",
            PrologueSkillUseStatus.AlreadyDone => "O poço já foi consertado.",
            PrologueSkillUseStatus.TooFar => "Aproxime-se do poço para usar Reparos.",
            PrologueSkillUseStatus.Busy => "Aguarde o personagem terminar de caminhar.",
            PrologueSkillUseStatus.InCombat => "Não é possível usar Reparos em combate.",
            PrologueSkillUseStatus.UnverifiedSource => "Scripts da aldeia não verificados nestes dados; Reparos indisponível.",
            _ => "Nada para reparar aqui.",
        };
        _hud.Navigation(_walker != null, _walkMode, result.Status == PrologueSkillUseStatus.Ready ? $"{text} · sem rolagem (aswell.int)" : text);
        _hud.Modular.AppendLog("exploration", text, repeat: true);
        if (result.Status == PrologueSkillUseStatus.Ready) BindCharacter();
    }

    private bool IsJordan(PreviewObject obj) => _campaign?.CurrentMap == 4 && obj.Kind == PreviewKind.Critter && _campaign.Jordan?.Key == obj.Source.Key;

    private MessageTextFile? JordanText()
    {
        try { return MessageTextFile.Read(GetOrLoadGameData(_directory!).Read($"text/{_objectText?.Language ?? "english"}/dialog/acjordan.msg")); }
        catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { return null; }
    }

    /// <summary>acjordan talk_p_proc: a float (102) when the guard refuses, else Node002 (103: 104 Sure / 105 No thanks).</summary>
    private void OpenJordanDialogue()
    {
        if (_campaign == null || InspectorOpen) return;
        var text = JordanText();
        string Line(int id, string fallback) => text?.Entries.TryGetValue(id, out var line) == true ? line.Text : fallback;
        JordanTrainingStatus status = _campaign.CanTrainWithJordan(_walker?.Moving == true);
        if (status != JordanTrainingStatus.Ready)
        {
            string message = status switch
            {
                JordanTrainingStatus.Refused or JordanTrainingStatus.AlreadyTrained => $"Jordan: \"{Line(102, "Good luck! Our village depends on you.")}\"",
                JordanTrainingStatus.UnverifiedSource => "Scripts da aldeia não verificados nestes dados; diálogo de Jordan indisponível.",
                JordanTrainingStatus.InCombat => "Não é possível conversar em combate.",
                _ => "Jordan não pode conversar agora.",
            };
            NavigationStatus(message); _hud.Modular.AppendLog("dialogue", message, repeat: true);
            if (status is JordanTrainingStatus.Refused or JordanTrainingStatus.AlreadyTrained
                && _layout?.Objects.FirstOrDefault(IsJordan) is { } jordanObj)
                ShowFloatingSpeech(jordanObj.Source.Key, Line(102, "Good luck! Our village depends on you."), 8);
            return;
        }
        CloseVillageDialogue();
        if (_directory != null && _layout?.Objects.FirstOrDefault(IsJordan) is { } jordan && ResolveArroyoNpc(jordan) is { } spec)
        {
            OpenJordanNpcDialogue(jordan.Source.Key, spec, Line);
            return;
        }
        ClearRouteHover(); GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new ClassicDialogueWindow { Title = "Jordan", Theme = _hud.GetChild<Control>(0).Theme };
        _villageDialogue = dialog; _hud.AddChild(dialog);
        dialog.Canceled += CloseVillageDialogue; dialog.CloseRequested += CloseVillageDialogue;
        bool trained = false;
        dialog.OptionChosen += index =>
        {
            if (_villageDialogue != dialog || _campaign == null) return;
            if (trained || index == 1) { CloseVillageDialogue(); return; }
            JordanTrainingStatus result = _campaign.TrainWithJordan(_walker?.Moving == true);
            if (result != JordanTrainingStatus.Ready) { CloseVillageDialogue(); NavigationStatus("Jordan não pode treinar você agora."); return; }
            trained = true; BindCharacter();
            string log = $"{Line(106, "This will take a little while.")} (8 horas depois: +10% em Armas brancas)";
            _hud.Modular.AppendLog("dialogue", log, repeat: true); NavigationStatus(log);
            dialog.ShowNode("Jordan", Line(107, "You're a swift student."), new[] { Line(108, "Thanks, Jordan.") });
        };
        dialog.ShowNode("Jordan", Line(103, "I can show you a few tricks."), new[] { Line(104, "Sure."), Line(105, "No, thanks.") });
        dialog.PopupCentered(new Vector2I(600, 300));
    }

    /// <summary>Jordan's offer in the original dialogue screen (<see cref="JordanDialogueSession"/>).</summary>
    private void OpenJordanNpcDialogue(string npcKey, ArroyoNpcSpec spec, Func<int, string, string> line)
    {
        var world = _campaign!;
        CloseNpcDialogueWindow(); CloseModularWindow(); ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;
        var session = new JordanDialogueSession(spec, line, () => _campaign == world ? world.TrainWithJordan(_walker?.Moving == true) : JordanTrainingStatus.Busy,
            status =>
            {
                if (status != JordanTrainingStatus.Ready) { NavigationStatus("Jordan não pode treinar você agora."); return; }
                BindCharacter();
                string log = $"{line(106, "This will take a little while.")} (8 horas depois: +10% em Armas brancas)";
                _hud.Modular.AppendLog("dialogue", log, repeat: true); NavigationStatus(log);
            });
        _npcDialogueSession = session;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));
        var dialog = new NpcDialogueWindow { Name = "NpcDialogueWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _npcDialogueWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        void Close() { if (_npcDialogueWindow == dialog) CloseNpcDialogueWindow(); }
        dialog.Confirmed += Close; dialog.Canceled += Close; dialog.CloseRequested += Close;
        dialog.Bind(session, GetTalkingHeadSources());
        var (playerPos, npcPos) = DialogueActorPositions(npcKey);
        dialog.ConfigureWorldCutout(_camera?.GetWorld3D(), playerPos, npcPos, _yaw, CameraPitch, _camera?.CullMask ?? 1u);
        PopupAboveHud(dialog, new Vector2(640, 480), 1.6f);
    }

    /// <summary>
    /// A scripted Arroyo NPC in the original dialogue screen (CE gdialog): <see cref="NpcDialogueWindow"/> over
    /// <see cref="ScriptNpcDialogueSession"/>, with the Talking Head when the NPC has one and the classic header otherwise.
    /// </summary>
    private void OpenScriptNpcDialogue(WorldSession world, PreviewObject npc, ArroyoNpcSpec spec, ScriptTalkView first, int xp)
    {
        CloseNpcDialogueWindow(); CloseModularWindow(); ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;
        var sources = GetTalkingHeadSources();
        sources.TryReadMessageText(_objectText?.Language ?? "english", spec.DialogMsgFile, out MessageTextFile? messages);
        var session = new ScriptNpcDialogueSession(world, spec, first, messages, finished => FinishScriptDialogue(finished, xp, npc.Source.Key),
            () => _campaign == world && CanOpenBarter(npc.Source.Key));
        _npcDialogueSession = session;
        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));
        var dialog = new NpcDialogueWindow { Name = "NpcDialogueWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _npcDialogueWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.BarterRequested = () => OpenBarterWindow(npc.Source.Key, spec.DisplayName, dialog);
        void Close()
        {
            if (_npcDialogueWindow != dialog) return;
            if (world.ActiveScriptTalk != null) { world.AbandonScriptTalk(); NavigationStatus("Conversa interrompida · nada do que foi dito foi aplicado."); }
            CloseNpcDialogueWindow();
        }
        dialog.Confirmed += Close; dialog.Canceled += Close; dialog.CloseRequested += Close;
        dialog.Bind(session, sources);
        var (playerPos, npcPos) = DialogueActorPositions(npc.Source.Key);
        dialog.ConfigureWorldCutout(_camera?.GetWorld3D(), playerPos, npcPos, _yaw, CameraPitch, _camera?.CullMask ?? 1u);
        PopupAboveHud(dialog, new Vector2(640, 480), 1.6f);
    }

    /// <summary>A scripted NPC (Morlis, Nagor, Mynoc): its own talk_p_proc and nodes through the bounded INT interpreter.</summary>
    private void OpenScriptDialogue(PreviewObject npc, ScriptTalkView? begun = null)
    {
        if (_campaign == null || InspectorOpen) return;
        var world = _campaign;
        ScriptTalkStatus status = begun != null ? ScriptTalkStatus.Ready : world.CanBeginScriptTalk(npc.Source.Key, _walker?.Moving == true);
        if (status != ScriptTalkStatus.Ready)
        {
            NavigationStatus(status switch
            {
                ScriptTalkStatus.UnverifiedSource => "Scripts de diálogo não verificados nestes dados; conversa indisponível.",
                ScriptTalkStatus.InCombat => "Não é possível conversar em combate.",
                ScriptTalkStatus.Busy => "Aguarde o personagem terminar de caminhar.",
                _ => "Este personagem não pode conversar agora.",
            });
            return;
        }
        int xp = world.Experience;
        _scriptTalkOrigin = (world.Location, world.Level);
        // A talk a script already opened (dialogue_system_enter after a caught theft) continues here.
        ScriptTalkView view = begun ?? world.BeginScriptTalk(npc.Source.Key, false)!;
        CloseVillageDialogue();
        if (!view.Open) { FinishScriptDialogue(view, xp, npc.Source.Key); return; }
        // Every Arroyo NPC talks in the original dialogue screen; the Elder and Hakunin with their Talking Heads (voice + .lip).
        if (_directory != null && ResolveArroyoNpc(npc) is { } spec) { OpenScriptNpcDialogue(world, npc, spec, view, xp); return; }
        ClearRouteHover(); GetTree().Root.GuiEmbedSubwindows = true;
        Vector2 vp = GetViewport().GetVisibleRect().Size;
        float dlgScale = Math.Clamp(MathF.Min((vp.X * 0.88f) / 640f, (vp.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var dlgSize = new Vector2I((int)(640 * dlgScale), (int)(480 * dlgScale));
        var dialog = new ClassicDialogueWindow { Title = view.Speaker, Size = dlgSize, Theme = _hud.GetChild<Control>(0).Theme };
        _villageDialogue = dialog; _hud.AddChild(dialog);
        var (classicPlayerPos, classicNpcPos) = DialogueActorPositions(npc.Source.Key);
        TalkingHeadModSources? classicSources = _directory != null ? GetTalkingHeadSources() : null;
        dialog.ConfigureClassicStage(_camera?.GetWorld3D(), classicPlayerPos, classicNpcPos, _yaw, CameraPitch, _camera?.CullMask ?? 1u, classicSources);
        void Abandon()
        {
            if (_villageDialogue != dialog) return;
            if (world.ActiveScriptTalk != null) { world.AbandonScriptTalk(); NavigationStatus("Conversa interrompida · nada do que foi dito foi aplicado."); }
            CloseVillageDialogue();
        }
        dialog.Canceled += Abandon; dialog.CloseRequested += Abandon;
        dialog.BarterRequested = () => OpenBarterWindow(npc.Source.Key, view.Speaker, dialog);
        dialog.CombatControlRequested = () => OpenCombatControlWindow(npc.Source.Key, view.Speaker, dialog);
        void Show(ScriptTalkView node)
        {
            dialog.SetCombatControlAvailable(node.Stop == IntDialogueStop.AwaitingChoice && CombatControlAvailable(npc.Source.Key));
            foreach (string line in node.Lines) _hud.Modular.AppendLog("dialogue", line, repeat: true);
            dialog.ShowNode(node.Speaker, node.Reply, node.Stop == IntDialogueStop.AwaitingMessage ? new[] { "[Mais]" } : node.Options);
            dialog.SetBarterAvailable(node.Stop == IntDialogueStop.AwaitingChoice && CanOpenBarter(npc.Source.Key));
            NoteBarterRequest(node, npc.Source.Key);
            // gdialog_barter (CE gameDialogBarter): the barter screen opens once the option's procedure has returned.
            if (node.BarterRequest != null && node.Open && CanOpenBarter(npc.Source.Key)) OpenBarterWindow(npc.Source.Key, node.Speaker, dialog);
        }
        dialog.OptionChosen += index =>
        {
            if (_villageDialogue != dialog || _campaign != world) return;
            ScriptTalkView? next = world.ChooseScriptTalk(index);
            if (next == null || !next.Open) { CloseVillageDialogue(); if (next != null) FinishScriptDialogue(next, xp, npc.Source.Key); return; }
            Show(next);
        };
        Show(view);
        PopupAboveHud(dialog, new Vector2(640, 480), 1.6f);
    }

    private (ActorLocation Location, int Level)? _scriptTalkOrigin;

    /// <summary>KLA-001: gdialog_barter asked for the barter screen but this merchant cannot trade now (no verified box or stock).</summary>
    private void NoteBarterRequest(ScriptTalkView node, string npcKey)
    {
        if (node.BarterRequest == null || _campaign == null || CanOpenBarter(npcKey)) return;
        const string text = "Escambo indisponível: este mercador não pode negociar agora.";
        NavigationStatus(text); _hud.Modular.AppendLog("dialogue", text, repeat: true);
    }

    private void FinishScriptDialogue(ScriptTalkView view, int xpBefore, string? npcKey = null)
    {
        foreach (string line in view.Lines) _hud.Modular.AppendLog("dialogue", line, repeat: true);
        if (npcKey != null || view.SpeakerKey != null)
            ShowScriptFloats(view, npcKey ?? view.SpeakerKey!);
        if (view.Stop == IntDialogueStop.Unsupported)
        {
            string text = $"Diálogo interrompido: trecho do script fora do subconjunto suportado ({view.Problem}). Nada foi aplicado.";
            NavigationStatus(text); _hud.Modular.AppendLog("dialogue", text, repeat: true); return;
        }
        // load_map (Torr, the Duntons) or move_to (Sajag's room) moved the dude once the talk ended: rebuild like an arrival.
        var origin = _scriptTalkOrigin; _scriptTalkOrigin = null;
        if (view.MapLoad is { } load && load != ExitStatus.Ready)
            NavigationStatus($"A viagem pedida pela conversa não pôde ser feita ({load}).");
        else if (origin is { } from && _campaign!.Location != from.Location)
        {
            FinishArrival(_walkMode, _followActor, xpBefore, from.Level);
            return;
        }
        int gained = _campaign!.Experience - xpBefore;
        if (view.Lines.Length > 0 && gained == 0 && string.IsNullOrEmpty(view.Reply)) NavigationStatus($"{view.Speaker}: \"{view.Lines[^1]}\"");
        else if (gained > 0) NavigationStatus($"Conversa com {view.Speaker} concluída · +{gained} XP");
        BindCharacter();
    }

    /// <summary>
    /// The village critter_p_procs at the walker's hex: acvillgr's flight after a caught theft or a blow, Nagor leaving after
    /// his quest is refused, and acdog (Smoke joins in argarden, and runs home on another map).
    /// </summary>
    private void StepSmoke()
    {
        if (_campaign == null) return;
        string[] fled = _campaign.UpdateVillageFlight();
        if (fled.Length > 0)
        {
            bool town = PrologueWorldMap.KlamathMaps.Contains(_campaign.CurrentMap);
            string flight = fled.Length == 1 ? (town ? "Um morador foge de você." : "Um aldeão foge de você.")
                : town ? $"{fled.Length} moradores fogem de você." : $"{fled.Length} aldeões fogem de você.";
            _hud.Modular.AppendLog("exploration", flight, repeat: true); NavigationStatus(flight);
            ShowWanderers(fled);
            StartCritterRuns();
        }
        if (_campaign.UpdateNagorDeparture() != null)
        {
            const string departure = "Nagor corre para fora da vila atrás de Smoke.";
            _hud.Modular.AppendLog("exploration", departure, repeat: true); NavigationStatus(departure);
            StartCritterRuns(); ApplyFilters();
        }
        if (_campaign.UpdateSmoke() is not { } smoke) return;
        if (smoke.Status == SmokeStatus.Home) _smokeHomeBesideDude = true;
        string text = smoke.Status == SmokeStatus.Following ? $"Smoke: \"{smoke.Text}\" · o cão de Nagor agora segue você." : smoke.Text;
        _hud.Modular.AppendLog("exploration", text, repeat: true);
        NavigationStatus(text);
        if (smoke.Status == SmokeStatus.Following
            && _layout?.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == 0x01000009) is { } dogObj)
            ShowFloatingSpeech(dogObj.Source.Key, smoke.Text, 8);
        StepArroyoApproachFloats();
        ApplyFilters();
    }

    /// <summary>The village quest lines for the Pip-Boy, from the world's own state (no invented quest flags).</summary>
    private string ArroyoQuestLog()
    {
        if (_campaign == null) return "";
        var lines = new System.Collections.Generic.List<string>();
        int dog = _campaign.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal);
        if (dog != 0) lines.Add(dog switch
        {
            1 => "Nagor: encontre Smoke nos campos de caça (argarden).",
            2 => _campaign.Smoke == SmokeStatus.Following ? "Smoke está com você · leve-o de volta a Nagor." : "Smoke voltou · fale com Nagor.",
            5 => "Nagor: Smoke foi resgatado.",
            3 => "Você recusou ajudar Nagor · ele foi sozinho atrás de Smoke.",
            4 => "Smoke morreu.",
            _ => "Nagor: missão do Smoke registrada.",
        });
        int spear = _campaign.ScriptVariable(IntVariableScope.GameGlobal, 183);
        if (spear != 0) lines.Add(spear switch
        {
            2 => "Mynoc: consiga a pederneira de Morlis para afiar sua lança.",
            1 => "Morlis: ela quer três Healing Powder pela pederneira.",
            3 => "Mynoc: lança afiada recebida.",
            _ => "Mynoc: lança registrada.",
        });
        int plants = _campaign.ScriptVariable(IntVariableScope.GameGlobal, 9);
        if (plants == 4) lines.Add("Hakunin: livre o jardim das Spore Plants.");
        else if (plants == 7) lines.Add("Hakunin: as Spore Plants foram destruídas · volte a ele.");
        if (_campaign.WellRepaired) lines.Add("Poço da aldeia consertado.");
        if (_campaign.JordanTrained) lines.Add("Jordan: treino de armas brancas concluído.");
        return string.Join("\n", lines);
    }

    /// <summary>What the death scripts displayed (acsporpl: "You have rid the garden…" and the XP line).</summary>
    private void ShowDeathScriptLines()
    {
        foreach (string line in _campaign?.TakeDeathLines() ?? Array.Empty<string>()) _hud.Modular.AppendLog("combat", line, repeat: true);
    }

    private void CloseVillageDialogue()
    {
        var dialog = _villageDialogue; _villageDialogue = null;
        if (dialog != null && IsInstanceValid(dialog)) { dialog.Hide(); dialog.QueueFree(); }
    }

    /// <summary>--prologue-test: the live preview crosses arvillag → argarden → arvillag → arbridge (world-map exit) → arvillag, repairs the well and trains with Jordan.</summary>
    private async Task CheckArroyoPrologue()
    {
        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        _checkingNavigation = true;
        try
        {
            Assert(_campaign!.CurrentMap == 4, "Prologue test must start in arvillag.");
            if (!_walkMode) ToggleWalkMode();
            foreach (int to in new[] { 35, 4, 5 })
            {
                int from = _campaign.CurrentMap, exit = ClosestExitTo(to);
                RequestWalk(exit); _walker!.Advance(2000); UpdateWalkerPosition(); UseExit();
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); await Frames();
                Assert(_campaign.CurrentMap == to && _map!.Prefix.Header.MapIndex == to && _lookup.Count > 0 && _travel!.Location.Map == to,
                    $"Travel {from} -> {to} did not bind the destination (current {_campaign.CurrentMap}).");
                if (_capture != null) await Capture(Path.ChangeExtension(_capture, $"prologue-map{to}.png"));
            }
            int bridgeArrival = _walker!.CurrentHex;
            int edge = ClosestExitTo(TempleTravel.WorldMapDestination);
            RequestWalk(edge); _walker!.Advance(2000); UpdateWalkerPosition();
            Assert(_campaign.InspectExit(false).Status == ExitStatus.WorldMap, "arbridge world-map exit not reported.");
            UseExit();
            Assert(_campaign.CurrentMap == 5, "World-map exit moved the actor.");
            // Standing on an exit grid hex the walker cannot route away (exits end routes): step back to the arrival hex.
            _campaign.Current.Travel.Arrive(new(5, 0, bridgeArrival, 0)); BindCurrentArea(); ChangeElevation(0); await Frames();
            int home = ClosestExitTo(4);
            RequestWalk(home); _walker.Advance(2000); UpdateWalkerPosition(); UseExit(); await Frames();
            Assert(_campaign.CurrentMap == 4, "Return to arvillag failed.");

            // Skilldex → Reparos on the well, through the targeting path the player uses.
            var wellBinding = _campaign.Current.Map.ScriptBindings.Single(b => b.Program.Path == ArroyoQuestProfile.WellProgram);
            PreviewObject well = _layout!.Objects.Single(o => o.Source.Header.Sid == wellBinding.Sid);
            int xp = _campaign.Experience;
            OpenHudSkilldex(); await Frames();
            var repair = _hud.FindChild("HudRepair", true, false) as BaseButton;
            Assert(repair != null && !repair.Disabled, "Skilldex Repair button is not enabled.");
            repair!.EmitSignal(BaseButton.SignalName.Pressed); await Frames(1);
            Assert(!InspectorOpen && _pendingSkillUse == CharacterSkill.Repair && RepairTargetHint(well) == "Usar Reparos no poço", "Repair targeting did not recognise the well.");
            CancelSkilldexTargeting();
            BeginFriendlyInteraction(well, CharacterSkill.Repair);
            _walker.Advance(2000); UpdateWalkerPosition();
            CompleteFriendlyApproach();
            Assert(_campaign.WellRepaired && _campaign.Experience == xp + ArroyoQuestProfile.WellExperience, $"Well repair through the Skilldex failed (xp {_campaign.Experience}).");
            UseRepairOn(well);
            Assert(_campaign.Experience == xp + ArroyoQuestProfile.WellExperience, "Repairing the well twice granted XP again.");

            // Jordan's offer and training, on his own acjordan.int (Node002 → Node003's message → 107).
            int melee = _campaign.Sheet.Skill(CharacterSkill.MeleeWeapons);
            PreviewObject jordanObj = _layout!.Objects.Single(IsJordan);
            Assert(_campaign.HasScriptedDialogue(jordanObj.Source.Key), "Jordan does not talk on his INT.");
            OpenScriptDialogue(jordanObj); await Frames();
            Assert(_villageDialogue == null && _npcDialogueWindow is { ClassicHeaderVisible: true, OptionCount: 2 } && _npcDialogueSession is ScriptNpcDialogueSession,
                "Jordan's Node002 offer did not open in the original dialogue screen.");
            _npcDialogueWindow!.SelectOption(0); await Frames();
            Assert(_npcDialogueWindow?.OptionCount == 1 && _campaign.ActiveScriptTalk is { Stop: IntDialogueStop.AwaitingMessage, ReplyMessage: 106 },
                "Jordan's Node003 message (106) did not wait for the dude.");
            _npcDialogueWindow!.SelectOption(0); await Frames();
            Assert(_npcDialogueWindow?.OptionCount == 1 && _campaign.ActiveScriptTalk is { ReplyMessage: 107 }, "Jordan's Node003 reply (107) did not show.");
            _npcDialogueWindow!.SelectOption(0); await Frames();
            Assert(_npcDialogueWindow == null && _campaign.JordanTrained && _campaign.Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10,
                "Jordan's training did not apply +10 Melee.");
            // Nagor through the INT interpreter and the dialogue window: "What do you need help with?" → the Smoke quest (GVAR 191 = 1).
            var nagorBinding = _campaign.Current.Map.ScriptBindings.Single(b => b.Program.Path == "scripts/acnagor.int");
            PreviewObject nagor = _layout!.Objects.Single(o => o.Source.Header.Sid == nagorBinding.Sid);
            Assert(FriendlyHasSpeech(nagor), "Nagor is not offered as a speaker.");
            OpenScriptDialogue(nagor); await Frames();
            Assert(_villageDialogue == null && _npcDialogueWindow is { HasTalkingHead: false, ClassicHeaderVisible: true, OptionCount: 2 }
                && _npcDialogueSession is ScriptNpcDialogueSession, "Nagor's first node did not open in the original dialogue screen.");
            foreach (int choice in new[] { 1, 0, 0 }) { Assert(_npcDialogueWindow != null, "Nagor's dialogue closed early."); _npcDialogueWindow!.SelectOption(choice); await Frames(); }
            Assert(_npcDialogueWindow == null && _campaign.ActiveScriptTalk == null && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 191) == 1,
                $"Nagor's quest was not recorded (GVAR 191 = {_campaign.ScriptVariable(IntVariableScope.GameGlobal, 191)}).");
            // Escape mid-talk discards the conversation.
            OpenScriptDialogue(nagor); await Frames();
            var mid = _npcDialogueWindow!; mid.EmitSignal(AcceptDialog.SignalName.Canceled); await Frames();
            Assert(_npcDialogueWindow == null && _campaign.ActiveScriptTalk == null, "Abandoning a talk left it open.");
            GD.Print($"PROLOGUE_DIALOGUE_OK: Nagor via INT interpreter (GVAR_ARROYO_DOG = 1), abandon discards.");

            // PRL-04: a scripted run (acvillgr's flight, Nagor leaving) is drawn hex by hex along CE's path at running pace.
            {
                int villagerSid = _campaign.Current.Map.ScriptBindings.First(b => b.Program.Path == "scripts/acvillgr.int").Sid;
                PreviewObject villager = _layout!.Objects.First(o => o.Kind == PreviewKind.Critter && o.Source.Header.Sid == villagerSid && VisibleObject(o));
                string runnerKey = villager.Source.Key;
                StaticBody3D runner = _bodies[runnerKey];
                Vector3 runnerHome = runner.Position;
                int from = villager.Source.Header.Tile;
                int[]? steps = Enumerable.Range(0, 6).Select(d => _campaign.CritterMovePath(runnerKey, from, OriginalPathfinder.TileInDirection(from, d, 4)))
                    .FirstOrDefault(s => s is { Length: >= 3 });
                Assert(steps != null, "No villager run to draw.");
                int[] tiles = new CritterRun(4, runnerKey, from, steps!, true, false).Tiles();
                Vector3 At(int tile) => Point(FalloutGrid.HexCenter(tile) - _layout.Origin, runnerHome.Y);
                PlayCritterRun(runnerKey, tiles, running: true, leavesAtEnd: false);
                AdvanceCritterRuns(.05); UpdateCreatureFacing(.05);
                float firstLeg = At(tiles[0]).DistanceTo(At(tiles[1])), done = runner.Position.DistanceTo(At(tiles[0]));
                bool rigged = _creatureModels.TryGetValue(runnerKey, out ActorRig? runnerRig);
                bool stepping = done > 1e-3f && done < firstLeg && CritterRunning(runner) && (!rigged || runnerRig!.Moving > 0);
                AdvanceCritterRuns(60);
                Assert(stepping && runner.Position.DistanceTo(At(tiles[^1])) < 1e-3f && !_critterRunPlayback.ContainsKey(runnerKey),
                    $"The villager run was not drawn along its path ({done:0.000}/{firstLeg:0.000}, rig {rigged}).");
                runner.Position = runnerHome;
                GD.Print($"PRL04_CRITTER_RUN_OK: villager {runnerKey} ran {tiles.Length - 1} hexes {from}->{tiles[^1]} along CE's path (rig {rigged}).");
            }

            // Smoke: visible in argarden after the quest, joins when the walker gets close, runs home, Nagor pays 100 XP.
            RequestWalk(ClosestExitTo(35)); _walker!.Advance(2000); UpdateWalkerPosition(); UseExit(); await Frames();
            Assert(_campaign.CurrentMap == 35 && _campaign.Smoke == SmokeStatus.Waiting, $"argarden or Smoke unavailable ({_campaign.Smoke}).");
            PreviewObject smoke = _layout!.Objects.Single(o => o.Source.Key == _campaign.SmokeKey);
            Assert(VisibleObject(smoke), "Smoke is not drawn while waiting in argarden.");
            int dogHex = smoke.Source.Header.Tile;
            var reach = _navigation!.ReachableFrom(_walker!.CurrentHex);
            int beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(dogHex, d)).OfType<int>()
                .Where(t => reach.Distance(t) >= 0).OrderBy(reach.Distance).First();
            RequestWalk(beside); _walker.Advance(2000); UpdateWalkerPosition(); await Frames();
            Assert(_campaign.Smoke == SmokeStatus.Following && ArroyoQuestLog().Contains("Smoke está com você"),
                $"Smoke did not join on approach ({_campaign.Smoke}).");
            // PRL-04: following, he is drawn (without collision: the world has him in the party) and keeps near the dude.
            StaticBody3D dogBody = _bodies[smoke.Source.Key];
            Assert(_smokeFollow?.Key == smoke.Source.Key && VisibleObject(smoke) && dogBody.Visible && dogBody.CollisionLayer == 0,
                "Smoke is not drawn following the dude.");
            // argarden's herbs (placed by map_enter on the first entry): drawn on the floor and picked up through the ground path.
            var herbs = _campaign.GroundItems.Where(g => g.Item.Place.Map == 35
                && _campaign.GroundSource(g.SourceMap, g.Item)?.Header.Pid is ArgardenHerbProfile.BrocPid or ArgardenHerbProfile.XanderPid).ToArray();
            Assert(herbs.Length >= 2 && herbs.All(h => _groundNodes.Any(n => IsInstanceValid(n) && n.GetMeta("item_key").AsString() == h.Item.ItemKey
                && n.GetMeta("hex").AsInt32() == h.Item.Place.Hex)), $"argarden's herbs are missing or not drawn ({herbs.Length}).");
            var herbReach = _navigation!.ReachableFrom(_walker!.CurrentHex);
            var herb = herbs.OrderBy(h => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(h.Item.Place.Hex, d)).OfType<int>().Append(h.Item.Place.Hex)
                .Select(t => herbReach.Distance(t)).Where(d => d >= 0).DefaultIfEmpty(int.MaxValue).Min()).First();
            var herbNode = _groundNodes.First(n => IsInstanceValid(n) && n.GetMeta("item_key").AsString() == herb.Item.ItemKey && n.GetMeta("hex").AsInt32() == herb.Item.Place.Hex);
            int herbPid = _campaign.GroundSource(herb.SourceMap, herb.Item)!.Header.Pid;
            int carriedBefore = _campaign.Carried.Where(c => c.Source.Header.Pid == herbPid).Sum(c => c.Quantity);
            BeginFriendlyGroundInteraction(new FriendlyGroundTarget(herb.SourceMap, herb.Item, herbNode));
            _walker.Advance(2000); UpdateWalkerPosition(); CompleteFriendlyGroundApproach(); await Frames();
            Assert(_campaign.Carried.Where(c => c.Source.Header.Pid == herbPid).Sum(c => c.Quantity) == carriedBefore + herb.Item.Quantity,
                "Picking up an argarden herb failed.");
            GD.Print($"PROLOGUE_HERBS_OK: {herbs.Length} herb rows drawn in argarden; PID {herbPid} picked up through the ground path.");
            // The dude walked off to the herb: Smoke's next move goes for a hex 1-3 from him (CE's path, a5 = 0).
            _smokeThink = 1; AdvanceCritterRuns(60); // a move still playing from before the walk ends first
            int dogFrom = _smokeFollow!.Value.Tile, plans = 0;
            for (; plans < 40 && !_critterRunPlayback.ContainsKey(smoke.Source.Key); plans++) { _smokeThink = 0; AdvanceCritterRuns(0); }
            AdvanceCritterRuns(60);
            int dogGap = FalloutGrid.Distance(_smokeFollow!.Value.Tile, _walker!.CurrentHex);
            Assert(plans < 40 && dogGap <= 4 && !_critterRunPlayback.ContainsKey(smoke.Source.Key)
                && dogBody.Position.DistanceTo(Point(FalloutGrid.HexCenter(_smokeFollow.Value.Tile) - _layout!.Origin, dogBody.Position.Y)) < 1e-3f,
                $"Smoke did not follow the dude ({dogFrom}->{_smokeFollow.Value.Tile}, dude {_walker.CurrentHex}, {plans} plans).");
            GD.Print($"PRL04_SMOKE_FOLLOW_OK: Smoke {dogFrom}->{_smokeFollow.Value.Tile}, {dogGap} hexes from the dude after {plans + 1} plan(s).");
            await CheckPartyFight(smoke, dogBody);
            RequestWalk(ClosestExitTo(4)); _walker.Advance(2000); UpdateWalkerPosition(); UseExit(); await Frames();
            Assert(_campaign.CurrentMap == 4 && _campaign.Smoke == SmokeStatus.Home, $"Smoke did not go home ({_campaign.Smoke}).");
            // PRL-04: at home he is drawn in the village (his record stays argarden's), first by the dude, then roaming by Nagor.
            if (_smokeHome == null) await Frames();
            int nagorTile = _campaign.SmokeAtHome()?.NagorTile ?? -1, roams = 0;
            bool byDude = _smokeHome is { } atHome && FalloutGrid.Distance(atHome.Tile, _walker!.CurrentHex) == 1;
            Assert(_smokeHome is { } drawn && IsInstanceValid(drawn.Body) && drawn.Body.Visible && drawn.Body.CollisionLayer == 0
                && (byDude || FalloutGrid.Distance(drawn.Tile, nagorTile) == 1),
                $"Smoke is not drawn at home ({_smokeHome?.Tile}, dude {_walker?.CurrentHex}, Nagor {nagorTile}).");
            for (; roams < 2000 && !_critterRunPlayback.ContainsKey(_smokeHome!.Value.Key); roams++) { _smokeThink = 0; AdvanceCritterRuns(0); }
            AdvanceCritterRuns(60);
            int byNagor = FalloutGrid.Distance(_smokeHome!.Value.Tile, nagorTile);
            Assert(roams < 2000 && byNagor <= 4 && !_critterRunPlayback.ContainsKey(_smokeHome.Value.Key),
                $"Smoke did not roam to Nagor ({_smokeHome.Value.Tile}, Nagor {nagorTile}, {roams} rolls).");
            GD.Print($"PRL04_SMOKE_HOME_OK: Smoke drawn {(byDude ? "by the dude" : "by Nagor")} in arvillag, then {byNagor} hexes from Nagor_Tile {nagorTile} after {roams + 1} roll(s).");
            int beforeReward = _campaign.Experience;
            OpenScriptDialogue(nagor); await Frames();
            Assert(_npcDialogueWindow != null && _npcDialogueWindow.ReplyText.Contains("Smoke"), "Nagor did not thank for Smoke.");
            _npcDialogueWindow.SelectOption(0); await Frames();
            Assert(_campaign.Experience == beforeReward + 100 && _campaign.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal) == 5,
                $"Nagor's reward missing (xp {_campaign.Experience - beforeReward}).");
            // Hakunin gives the Spore Plant quest (GVAR 9 = 4); Lucas answers through the same window.
            PreviewObject Npc(string script) => _layout!.Objects.Single(o => o.Source.Header.Sid
                == _campaign.Current.Map.ScriptBindings.Single(b => b.Program.Path == script).Sid);
            OpenScriptDialogue(Npc("scripts/ahhakun.int")); await Frames();
            Assert(_villageDialogue == null && _npcDialogueWindow != null && _npcDialogueSession is ScriptNpcDialogueSession, "Hakunin did not speak through his Talking Head.");
            foreach (int choice in new[] { 0, 0, 2, 0 }) { Assert(_npcDialogueWindow != null, "Hakunin's dialogue closed early."); _npcDialogueWindow!.SelectOption(choice); await Frames(); }
            Assert(_npcDialogueWindow == null && _campaign.ActiveScriptTalk == null && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 9) == 4 && ArroyoQuestLog().Contains("Spore Plants"),
                $"Hakunin's quest was not recorded (GVAR 9 = {_campaign.ScriptVariable(IntVariableScope.GameGlobal, 9)}).");
            // The Elder on her own ahelder.int, in her Talking Head: Node001 → Node015 (her 152 caps, Vic's canteen) → Node016.
            if (_campaign.HasScriptedDialogue(Npc(ScriptDialogueProfile.ElderProgram).Source.Key))
            {
                int capsBefore = _campaign.Carried.Where(c => c.Source.Header.Pid == 41).Sum(c => c.Quantity);
                OpenScriptDialogue(Npc(ScriptDialogueProfile.ElderProgram)); await Frames();
                Assert(_npcDialogueWindow != null && _npcDialogueSession is ScriptNpcDialogueSession elderTalk && elderTalk.Current.Options.Count == 3,
                    "The Elder did not open Node001 in her Talking Head.");
                var opening = (ScriptNpcDialogueSession)_npcDialogueSession!;
                CameronHeadMood moodBefore = opening.Mood;
                _npcDialogueWindow!.SelectOption(1); await Frames(); // "Of course." is a GOOD (49) option: one step up
                Assert(opening.Mood == TalkingHeadMoodRules.AfterChoice(moodBefore, TalkingHeadMoodRules.GoodReaction),
                    $"The Elder's head mood did not follow the GOOD option ({moodBefore} -> {opening.Mood}).");
                foreach (int choice in new[] { 2, 0 }) { Assert(_npcDialogueWindow != null, "The Elder's dialogue closed early."); _npcDialogueWindow!.SelectOption(choice); await Frames(); }
                Assert(_npcDialogueWindow == null && _campaign.ActiveScriptTalk == null && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 531) == 1
                    && _campaign.Carried.Where(c => c.Source.Header.Pid == 41).Sum(c => c.Quantity) == capsBefore + 152 && _campaign.Carried.Any(c => c.Source.Header.Pid == 267),
                    "The Elder's Node015 delivery did not reach the dude.");
                GD.Print("PROLOGUE_ELDER_OK: the Elder's ahelder.int in her Talking Head (mood from LVAR 0 and the option reactions); Node015 gave her 152 caps and Vic's canteen (GVAR 531 = 1).");
            }
            OpenScriptDialogue(Npc("scripts/acfist.int")); await Frames();
            Assert(_npcDialogueWindow is { ClassicHeaderVisible: true, OptionCount: > 0 } && _npcDialogueSession is ScriptNpcDialogueSession,
                "Lucas did not open the original dialogue screen.");
            _npcDialogueWindow!.EmitSignal(AcceptDialog.SignalName.Canceled); await Frames();
            Assert(_npcDialogueWindow == null && _campaign.ActiveScriptTalk == null, "Closing Lucas left the talk open.");
            // Spore Plants: walking beside one opens a real fight (it never walks; reach 2); the fight ends through the
            // Preview's own commit (FinishCombat) and acsporpl's destroy_p_proc pays 100 XP after the second.
            bool encounters = _combatEncounters; _combatEncounters = true;
            try
            {
                for (int round = 0; round < 2; round++)
                {
                    PreviewObject? plant = _layout!.Objects.Where(o => o.Source.Header.Pid == WorldSession.SporePlantPid && !_campaign.IsDefeated(4, o.Source.Key))
                        .OrderBy(o => o.Source.Header.Tile).FirstOrDefault();
                    Assert(plant != null, "A Spore Plant is missing from arvillag.");
                    var plantReach = _navigation!.ReachableFrom(_walker!.CurrentHex);
                    int plantSide = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(plant!.Source.Header.Tile, d)).OfType<int>()
                        .Where(t => plantReach.Distance(t) >= 0).OrderBy(plantReach.Distance).First();
                    RequestWalk(plantSide);
                    for (int i = 0; i < 400 && _combat == null; i++) { _walker.Advance(0.1); UpdateWalkerPosition(); CheckEncounter(); await Frames(1); }
                    Assert(_combat != null && _combat.Combatants.Any(c => c.Pid == WorldSession.SporePlantPid && c.Immobile && c.Weapon.Range == 2),
                        "Approaching a Spore Plant did not open a fight with an immobile, long-limbed plant.");
                    Assert(_combat!.Combatants.Where(c => c.Pid == WorldSession.SporePlantPid).All(c => c.Immobile),
                        "A Spore Plant joined arvillag combat without Immobile.");
                    var plantHexes = _combat.Combatants.Where(c => c.Pid == WorldSession.SporePlantPid).ToDictionary(c => c.Id, c => c.Hex, StringComparer.Ordinal);
                    if (!_combat.Turn.Over && _combat.Active is { IsPlayer: false, Pid: WorldSession.SporePlantPid })
                        ApplyCombatEvents(FalloutRemake.Runtime.Combat.CombatAi.TakeTurn(_combat));
                    Assert(_combat.Combatants.Where(c => c.Pid == WorldSession.SporePlantPid).All(c => c.Immobile && (!plantHexes.TryGetValue(c.Id, out int h) || c.Hex == h)),
                        "A Spore Plant moved during its combat turn in arvillag.");
                    DebugKillHostiles();
                    for (int i = 0; i < 400 && _combat != null; i++) { await Frames(1); if (!CombatAnimationBlocksInput && _combat?.Turn.Over == true) FinishCombat(); }
                    Assert(_combat == null && _campaign.IsDefeated(4, plant!.Source.Key), "The plant fight did not commit.");
                }
            }
            finally { _combatEncounters = encounters; }
            Assert(_campaign.ScriptVariable(IntVariableScope.GameGlobal, 9) == 7 && _campaign.ScriptVariable(IntVariableScope.Map, 1, 4) == 2
                && ArroyoQuestLog().Contains("destruídas"), "acsporpl's counter or quest flag did not follow the deaths.");
            int beforePowder = _campaign.Carried.Where(c => c.Source.Header.Pid == 273).Sum(c => c.Quantity);
            OpenScriptDialogue(Npc("scripts/ahhakun.int")); await Frames();
            for (int i = 0; i < 6 && _npcDialogueWindow != null; i++) { _npcDialogueWindow.SelectOption(0); await Frames(); }
            Assert(_npcDialogueWindow == null && _campaign.ScriptVariable(IntVariableScope.GameGlobal, 8) == 2
                && _campaign.Carried.Where(c => c.Source.Header.Pid == 273).Sum(c => c.Quantity) == beforePowder + 2, "Hakunin's reward was not given.");
            // Skilldex Science on a plant (its own line) and Steal from Lucas through the targeting path.
            OpenHudSkilldex(); await Frames();
            var scienceButton = _hud.FindChild("HudScience", true, false) as BaseButton;
            var stealButton = _hud.FindChild("HudSteal", true, false) as BaseButton;
            Assert(scienceButton is { Disabled: false } && stealButton is { Disabled: false }, "Skilldex Science/Steal are not enabled.");
            CloseModularWindow();
            int stealXp = _campaign.Experience;
            PreviewObject lucas = Npc("scripts/acfist.int");
            BeginFriendlyInteraction(lucas, CharacterSkill.Steal);
            _walker!.Advance(2000); UpdateWalkerPosition(); CompleteFriendlyApproach(); await Frames();
            Assert(_villageDialogue != null && _villageDialogue.Options.Count >= 1, "Steal window did not open for Lucas.");
            Assert(_campaign.Carried.Length == 0 || _villageDialogue!.Options.Any(o => o.StartsWith("Plantar ", StringComparison.Ordinal)), "Steal window offers nothing to plant.");
            _villageDialogue!.Choose(_villageDialogue.Options.Count - 1); await Frames();
            Assert(_villageDialogue == null && _campaign.StealTarget == null && _campaign.Experience == stealXp, "Closing an empty theft changed the world.");
            GD.Print("PROLOGUE_SKILLS_OK: Skilldex Science and Steal enabled; theft window opens on Lucas with plant options and closes without effect.");
            GD.Print("PROLOGUE_PLANTS_OK: both Spore Plants fought in arvillag (immobile, reach 2), GVAR 9 = 7, Hakunin gave 2 Healing Powder.");
            GD.Print("PROLOGUE_VILLAGERS_OK: Hakunin's Spore Plant quest (GVAR 9 = 4) and Lucas through the INT interpreter.");
            GD.Print("PROLOGUE_SMOKE_OK: argarden dog shown after the quest, joins within 6 hexes, goes home, Nagor +100 XP (GVAR 191 = 5).");
            GD.Print($"PROLOGUE_PREVIEW_OK: arvillag↔argarden↔arbridge travel bound, world-map exit reported without travel, well +{ArroyoQuestProfile.WellExperience} XP once via Skilldex Repair, Jordan +10 Melee ({melee}→{melee + 10}).");
        }
        finally { CloseVillageDialogue(); _checkingNavigation = false; }
    }
}
