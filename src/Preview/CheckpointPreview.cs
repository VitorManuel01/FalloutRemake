using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private string CheckpointPath => ProjectSettings.GlobalizePath(_test
        ? "res://.local/checkpoints/preview-test.json" : "res://.local/checkpoints/preview.json");
    // Backlog #9: the quick slot is the historic single checkpoint; manual slots sit beside it (CheckpointSlots).
    private CheckpointSlots Slots => new(CheckpointPath, ProjectSettings.GlobalizePath(_test
        ? "res://.local/checkpoints/preview-test-slots" : "res://.local/checkpoints/slots"));
    private void RefreshCheckpointActions() => _hud.CheckpointActions(_campaign != null && _walker?.Moving != true, File.Exists(CheckpointPath));
    /// <summary>Quick save (K / F6): the quick slot.</summary>
    private void SaveCheckpoint() => SaveToSlot(CheckpointSlots.QuickIndex, null);
    /// <summary>Quick load (R / F7): the quick slot.</summary>
    private void LoadCheckpoint() => LoadFromSlot(CheckpointSlots.QuickIndex);
    private bool SaveToSlot(int index, string? name)
    {
        if (_campaign == null || _mapCatalog == null) return false;
        if (_walker?.Moving == true) { NavigationStatus("Aguarde terminar o percurso para salvar."); return false; }
        if (CombatRefuses("salvar")) return false;
        SetTemplePlayback(false);
        try
        {
            CheckpointSlot slot = Slots.Save(index, _campaign.Capture(_mapCatalog.Source.Sha256), name, _campaign.Character.Name, DateTime.UtcNow);
            NavigationStatus(slot.Quick ? "Quick save gravado · R / F7 para continuar desta posição" : $"Partida salva no slot {index:00} · {slot.Info!.Name}");
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        { NavigationStatus("Não foi possível salvar o checkpoint."); GD.Print("CHECKPOINT_SAVE_FAILED: " + error.Message); return false; }
    }
    private void LoadFromSlot(int index)
    {
        if (_campaign == null || _directory == null) return;
        DiscardCombat();
        _skipTempleFrame = true;
        try
        {
            WorldCheckpoint saved = Slots.Read(index);
            var data = GetOrLoadGameData(_directory);
            var catalog = _mapCatalog ?? new MapCatalog(data.Read("data/maps.txt"));
            var runtimePrototypes = _runtimePrototypes ??= new PrototypeCatalog(new ResourceCatalog(data.Read));
            int restoreInitialMap = saved.InitialMap is 3 or 126 ? saved.InitialMap : _campaign.InitialMap;
            WorldSession restored = WorldSession.Restore(id => catalog.Load(data, id), PrologueWorldMap.CampaignMaps, saved, catalog.Source.Sha256, initialMap: restoreInitialMap, runtimePrototype: runtimePrototypes.Get,
                templeProfile: map => TempleNpcDepartureProfile.Create(map,data.Read),arroyoProfile: map => ArroyoRewardProfile.Create(map,data.Read),
                elderProfile: map => ArroyoElderStateProfile.Create(map,data.Read),
                premade: path => CharacterFile.Read(data.Read(path)), aiPackets: _aiPackets, trapProfile: map => TrapProfile(map, data.Read),
                questProfile: map => ArroyoQuestProfile.Create(map, data.Read), scriptProfile: () => ScriptDialogueProfile.Create(data),
                partyMembers: _partyMembers ??= ReadPartyMembers(data));
            restored.CompanionsAutomated = _combatPreferences.CompanionsAutomated;
            restored.AutoEndCombat = _combatPreferences.AutoEndCombat;
            bool walking = _walkMode; string? selectedKey = _selected?.Source.Key;
            _campaign = restored; _mapCatalog = catalog; BindCharacter(); BindCurrentArea();
            ChangeElevation(_travel!.Location.Elevation); if (walking != _walkMode) ToggleWalkMode();
            var selected = _layout!.Objects.FirstOrDefault(o => o.Source.Key == selectedKey && VisibleObject(o));
            if (selected != null) SelectObject(selected);
            GroundPoint restoredLocal = FalloutGrid.HexCenter(_travel.Location.Hex) - _layout!.Origin;
            _focus = Point(restoredLocal, SampleWalkableGroundY(restoredLocal)); _camera.Size = 32; UpdateCamera();
            if (restored.OnWorldMap) OpenWorldMapWindow();
            NavigationStatus($"{(index == CheckpointSlots.QuickIndex ? "Quick save" : $"Slot {index:00}")} carregado · mapa {_campaign.CurrentMap} · XP {_campaign.Experience}");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        { NavigationStatus("Checkpoint indisponível ou incompatível · sessão atual preservada"); GD.Print("CHECKPOINT_REJECTED: " + error.Message); }
    }
    private async Task CheckCheckpoint()
    {
        _checkingNavigation = true;
        try
        {
            ResetWalker(); ToggleWalkMode();
            string first = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key;
            string second = _doors!.TempleDoor!.SourceKey;
            RequestWalk(24508); _walker!.Advance(100); UpdateWalkerPosition(); UseDoor(first);
            HexReachability reach = _navigation!.ReachableFrom(_walker.CurrentHex);
            int approach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(11108, d))
                .Where(t => t.HasValue && reach.Distance(t.Value) >= 0 && !_navigation.IsExit(t.Value))
                .Select(t => t!.Value).OrderBy(reach.Distance).First();
            RequestWalk(approach); _walker.Advance(100); UpdateWalkerPosition();
            SelectObject(_layout.Objects.Single(o => o.Source.Key == second)); UseSelectedLockpick(); UseDoor(second);
            RequestWalk(ClosestExitTo(126)); _walker.Advance(1000); UpdateWalkerPosition(); UseExit();
            ActorLocation savedLocation = _campaign!.Location;
            using var save = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F6 };
            using var load = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F7 };
            _UnhandledInput(save);
            WorldCheckpoint checkpoint = CheckpointFile.Read(CheckpointPath);
            if (checkpoint.CurrentMap != 126 || checkpoint.Areas.Length != 2) throw new InvalidDataException("Checkpoint failed to capture both areas.");
            ResetWalker();
            WorldSession beforeLegacyKey = _campaign;
            using var legacyLoad = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F9 };
            _UnhandledInput(legacyLoad);
            if (!ReferenceEquals(beforeLegacyKey, _campaign) || _campaign.CurrentMap != 3 || _campaign.Experience != 0)
                throw new InvalidDataException("Reserved editor key still loads a checkpoint.");
            _UnhandledInput(load);
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (_campaign!.Location != savedLocation || _campaign.Experience != 25 || _campaign.CurrentMap != 126)
                throw new InvalidDataException("Checkpoint did not restore actor, area and XP.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "checkpoint.png"));
            RequestWalk(ClosestExitTo(3)); _walker!.Advance(1000); UpdateWalkerPosition(); UseExit();
            if (!_doors!.Get(first)!.IsOpen || !_doors.Get(second)!.IsOpen || _campaign.Experience != 25)
                throw new InvalidDataException("Checkpoint lost the inactive temple state.");
            WorldSession live = _campaign;
            CheckpointFile.Write(CheckpointPath, checkpoint with { CatalogHash = "incompatible" });
            _UnhandledInput(load);
            if (!ReferenceEquals(live, _campaign) || _campaign.Experience != 25)
                throw new InvalidDataException("Rejected checkpoint changed the live session.");
            var saveButton = _hud.FindChild("SaveAction", true, false) as Button ?? throw new InvalidDataException("Save button missing.");
            saveButton.EmitSignal(Button.SignalName.Pressed);
            ResetWalker();
            var loadButton = _hud.FindChild("LoadAction", true, false) as Button ?? throw new InvalidDataException("Load button missing.");
            loadButton.EmitSignal(Button.SignalName.Pressed);
            if (_campaign.Experience != 25 || !_doors!.Get(second)!.IsOpen) throw new InvalidDataException("Checkpoint HUD actions failed.");
            foreach (WorldArea area in _campaign.Areas) MapLayoutWriter.Verify(area.Map);
            ResetWalker();
            GD.Print("CHECKPOINT_PREVIEW_OK: K/R and HUD; F9 ignored by preview; exterior actor, 2 areas, doors, XP 25, incompatible-source rejection and byte reconstruction verified; production slot untouched.");
        }
        finally { _checkingNavigation = false; }
    }
}
