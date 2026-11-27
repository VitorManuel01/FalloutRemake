using System;

using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Hosts <see cref="WorldMapWindow"/> on <see cref="TemplePreview"/>, ticks <see cref="WorldSession.AdvanceTime"/>
/// during overland marches (processing <c>WorldDrugs</c>, poison and natural healing), plays <c>03wrldmp.acm</c>,
/// and handles transitions from <c>arbridge.map</c> (Map 5) western exit or the HUD Map button.
/// </summary>
public partial class TemplePreview
{
    private WorldMapWindow? _worldMapWindow;


    private void CloseWorldMapWindow()
    {
        if (_worldMapWindow == null) return;
        if (GodotObject.IsInstanceValid(_worldMapWindow))
        {
            _worldMapWindow.Hide();
            _worldMapWindow.QueueFree();
        }
        _worldMapWindow = null;
        if (_campaign != null) SyncMapAmbientAudio(_campaign.CurrentMap);
    }

    private WorldMapWindow? OpenWorldMapWindow(int? explicitAnchorHex = null)
    {
        if (_campaign == null) return null;
        bool opened = explicitAnchorHex.HasValue
            ? _campaign.OpenWorldMapAt(_elevation, explicitAnchorHex.Value, _walker?.Moving == true)
            : _campaign.OpenWorldMap(_walker?.Moving == true);
        if (!opened)
        {
            NavigationStatus("Use a saída para o mapa-múndi na ponte de Arroyo ou em Klamath.");
            return null;
        }
        CloseWorldMapWindow();
        CloseModularWindow();
        ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;

        GameData? data = !string.IsNullOrWhiteSpace(_directory) ? GetOrLoadGameData(_directory) : null;
        var session = new PreviewWorldMapSession(_campaign, data, _mapCatalog);

        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));

        var dialog = new WorldMapWindow { Name = "WorldMapWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _worldMapWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.DialogHideOnOk = false;
        dialog.DialogCloseOnEscape = false;
        dialog.CloseRequested += session.StopMarch;
        dialog.EntranceSelected = OnWorldMapEntranceSelected;
        dialog.MarchProgressed = step =>
        {
            if (!step.Died) return;
            CloseWorldMapWindow();
            ResetWalker();
            NavigationStatus(_campaign?.RadiationDeath == true ? "Você morreu de doença por radiação durante a marcha." : "Você morreu envenenado durante a marcha.");
        };
        dialog.SaveRequested = SaveCheckpoint;
        dialog.LoadRequested = LoadCheckpoint;
        dialog.Bind(session, data);
        PlayWorldMapAmbientMusic();
        dialog.PopupCenteredClamped(size, 0.92f);
        return dialog;
    }

    private void OnWorldMapEntranceSelected(WorldMapAreaEntry area, WorldMapEntranceEntry entrance)
    {
        if (!entrance.Enabled || _campaign?.EnterWorldMapArea(area.AreaId, entrance.MapId) is not { } destination)
        {
            _worldMapWindow?.ShowTravelStatus("Não foi possível entrar neste local.");
            return;
        }

        CloseWorldMapWindow();
        BindCurrentArea();
        ChangeElevation(destination.Elevation);
        FocusEntry();
        _suppressAutoExitHex = destination.Hex;
        NavigationStatus($"Chegou a {area.Name} · {entrance.MapLookupName}");
        // KLA-001 slice 26: the map script's first-run "You have entered ..." line.
        foreach (string line in _campaign.TakeMapEntryLines()) _hud.Modular.AppendLog("exploration", line, repeat: true);
    }
    /// <summary>Loads an Arroyo exterior map (4 Village, 5 Bridge, 35 Garden, 126 Temple) cleanly into the 3D scene.</summary>
    private void LoadArroyoExteriorPreviewMap(int mapId)
    {
        if (string.IsNullOrWhiteSpace(_directory) || _mapCatalog == null) return;
        var data = GetOrLoadGameData(_directory);

        _campaign = new WorldSession(id => _mapCatalog.Load(data, id), PrologueWorldMap.CampaignMaps, initialMap: mapId);
        BindCurrentArea();
        ChangeElevation(_map!.Prefix.Header.EnteringElevation);
        FocusEntry();
    }
}
