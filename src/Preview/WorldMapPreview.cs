using System;
using System.Linq;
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
    private PreviewWorldMapSession? _worldMapSession;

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

    private WorldMapWindow? OpenWorldMapWindow()
    {
        if (_campaign == null) return null;
        CloseWorldMapWindow();
        CloseModularWindow();
        ClearRouteHover();
        GetTree().Root.GuiEmbedSubwindows = true;

        GameData? data = !string.IsNullOrWhiteSpace(_directory) ? new GameData(_directory) : null;
        _worldMapSession ??= PreviewWorldMapSession.CreateForPrologue(
            data,
            _mapCatalog,
            readGameTime: () => _campaign?.GameTime ?? 0L,
            advanceGameTicks: AdvanceCampaignFromWorldMap);

        Vector2 viewport = GetViewport().GetVisibleRect().Size;
        float scale = Math.Clamp(MathF.Min((viewport.X * 0.88f) / 640f, (viewport.Y * 0.88f) / 480f), 1.0f, 1.8f);
        var size = new Vector2I((int)(640 * scale), (int)(480 * scale));

        var dialog = new WorldMapWindow { Name = "WorldMapWindow", Size = size, Theme = _hud.GetChild<Control>(0).Theme };
        _worldMapWindow = dialog;
        _hud.AddChild(dialog);
        dialog.UiSfxRequested = path => PlayUiClickSfx(path);
        dialog.Confirmed += CloseWorldMapWindow;
        dialog.Canceled += CloseWorldMapWindow;
        dialog.CloseRequested += CloseWorldMapWindow;
        dialog.EntranceSelected = OnWorldMapEntranceSelected;
        dialog.Bind(_worldMapSession, data);
        PlayWorldMapAmbientMusic();
        dialog.PopupCenteredClamped(size, 0.92f);
        return dialog;
    }

    private void AdvanceCampaignFromWorldMap(int ticks)
    {
        if (_campaign == null || ticks <= 0) return;
        // Advance world clock in bounded slices so queued drugs (Healing Powder PE reversal) & poison fire cleanly.
        int remaining = ticks;
        while (remaining > 0)
        {
            int slice = Math.Min(remaining, 36000);
            _campaign.AdvanceTime(slice);
            remaining -= slice;
        }
    }

    private void OnWorldMapEntranceSelected(WorldMapAreaEntry area, WorldMapEntranceEntry entrance)
    {
        CloseWorldMapWindow();
        if (_campaign == null || _mapCatalog == null || string.IsNullOrWhiteSpace(_directory)) return;

        // If the destination map is already part of the active WorldSession (e.g. Arroyo Village/Temple), switch cleanly;
        // for prologue exterior maps (Map 4/5/35/126) or Klamath preview, display status and load if supported.
        if (_campaign.Areas.Any(a => a.Map.Prefix.Header.MapIndex == entrance.MapId))
        {
            NavigationStatus($"Mapa-Múndi: destino {area.Name} · {entrance.MapLookupName} (Map {entrance.MapId}) selecionado.");
        }
        else if (entrance.MapId is 4 or 5 or 35 or 126)
        {
            LoadArroyoExteriorPreviewMap(entrance.MapId);
            NavigationStatus($"Mapa-Múndi: entrada em {area.Name} · {entrance.MapLookupName} (Map {entrance.MapId}).");
        }
        else
        {
            NavigationStatus($"Mapa-Múndi: {area.Name} ({entrance.MapLookupName}, Map {entrance.MapId}) desbloqueado para a Fase 3.");
        }
    }

    /// <summary>Loads an Arroyo exterior map (4 Village, 5 Bridge, 35 Garden, 126 Temple) cleanly into the 3D scene.</summary>
    private void LoadArroyoExteriorPreviewMap(int mapId)
    {
        if (string.IsNullOrWhiteSpace(_directory) || _mapCatalog == null) return;
        var data = new GameData(_directory);
        int[] allowed = new[] { 3, 4, 5, 35, 126 };
        _campaign = new WorldSession(id => _mapCatalog.Load(data, id), allowed, initialMap: mapId);
        BindCurrentArea();
        ChangeElevation(_map!.Prefix.Header.EnteringElevation);
        FocusEntry();
    }
}
