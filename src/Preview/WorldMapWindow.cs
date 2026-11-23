using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Classic Fallout 2 World Map screen built around <c>vanilla:art/intrface/wmapbox</c> (640×480),
/// <c>wmdial</c> (24-frame day/night dial), <c>wmaploc</c>/<c>wmaptarg</c> markers, real decoded
/// <c>WRLDMP00..07.FRM</c> world tiles and <c>twnarroy.frm</c>/<c>twnklama.frm</c> town entrance selectors.
/// </summary>
public partial class WorldMapWindow : AcceptDialog
{
    private const float BaseWidth = 640f;
    private const float BaseHeight = 480f;
    private static readonly Rect2 MapViewportRect = new(21, 21, 451, 438);
    private const int TileWidth = 350, TileHeight = 300, TileCols = 4, LoadedTileRows = 2; // Northern California/Oregon (Arroyo..Den..Vault City)

    public enum ViewMode { World, Town }

    private sealed partial class WorldCanvasControl : Control
    {
        public ImageTexture? StitchedTiles;
        public Dictionary<int, ImageTexture> AreaLabels = new();
        public Texture2D? PlayerMarker;
        public Texture2D? TargetMarker;
        public IWorldMapUiSession? Session;
        public Vector2 CameraOffset;
        public Action<Vector2>? WorldClicked;

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb)
            {
                AcceptEvent();
                WorldClicked?.Invoke(mb.Position + CameraOffset);
            }
        }

        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero, Size), new Color("0b130c"));
            if (Session == null) return;

            if (StitchedTiles != null)
            {
                DrawTexture(StitchedTiles, -CameraOffset);
            }
            else
            {
                // Clean topographic parchment fallback if original WRLDMP*.FRM tiles are absent.
                DrawRect(new Rect2(-CameraOffset, new Vector2(TileWidth * TileCols, TileHeight * LoadedTileRows)), new Color("3d3325"));
                for (int x = 0; x <= TileWidth * TileCols; x += 50)
                    DrawLine(new Vector2(x, 0) - CameraOffset, new Vector2(x, TileHeight * LoadedTileRows) - CameraOffset, new Color(0.28f, 0.23f, 0.16f, 0.45f), 1f);
                for (int y = 0; y <= TileHeight * LoadedTileRows; y += 50)
                    DrawLine(new Vector2(0, y) - CameraOffset, new Vector2(TileWidth * TileCols, y) - CameraOffset, new Color(0.28f, 0.23f, 0.16f, 0.45f), 1f);
            }

            // Fog-of-war unexplored 50x50 quadrants (classic darkened veil leaving explored path bright).
            var explored = Session.ExploredQuadrants;
            int minCol = Math.Max(0, (int)(CameraOffset.X / PreviewWorldMapSession.QuadrantSize));
            int maxCol = Math.Min(PreviewWorldMapSession.WorldWidth / PreviewWorldMapSession.QuadrantSize - 1, (int)((CameraOffset.X + Size.X) / PreviewWorldMapSession.QuadrantSize) + 1);
            int minRow = Math.Max(0, (int)(CameraOffset.Y / PreviewWorldMapSession.QuadrantSize));
            int maxRow = Math.Min(LoadedTileRows * TileHeight / PreviewWorldMapSession.QuadrantSize - 1, (int)((CameraOffset.Y + Size.Y) / PreviewWorldMapSession.QuadrantSize) + 1);
            for (int r = minRow; r <= maxRow; r++)
            {
                for (int c = minCol; c <= maxCol; c++)
                {
                    if (explored.Contains((c, r))) continue;
                    var qRect = new Rect2(c * PreviewWorldMapSession.QuadrantSize - CameraOffset.X, r * PreviewWorldMapSession.QuadrantSize - CameraOffset.Y,
                        PreviewWorldMapSession.QuadrantSize, PreviewWorldMapSession.QuadrantSize);
                    DrawRect(qRect, new Color(0.03f, 0.05f, 0.04f, 0.62f));
                }
            }

            // Discovered city circles & classic labels
            foreach (WorldMapAreaEntry area in Session.Areas.Where(a => a.Discovered))
            {
                Vector2 p = area.WorldPos - CameraOffset;
                Color ring = area.Visited ? new Color("54e86a") : new Color("e8c454");
                DrawCircle(p, area.Radius, new Color(ring.R, ring.G, ring.B, 0.20f));
                DrawArc(p, area.Radius, 0, Mathf.Tau, 36, ring, 1.8f, true);
                if (AreaLabels.TryGetValue(area.AreaId, out ImageTexture? lblTex))
                {
                    DrawTexture(lblTex, p + new Vector2(-lblTex.GetWidth() * 0.5f, area.Radius + 3f));
                }
                else
                {
                    DrawString(ThemeDB.FallbackFont, p + new Vector2(-24, area.Radius + 14), area.Name.ToUpperInvariant(),
                        HorizontalAlignment.Left, -1, 11, ring);
                }
            }

            // Active march line & target crosshair
            Vector2 playerPt = Session.PlayerPosition - CameraOffset;
            if (Session.TargetPosition is Vector2 targetWorld)
            {
                Vector2 targetPt = targetWorld - CameraOffset;
                DrawDashedLine(playerPt, targetPt, new Color("7dff88"), 2.0f, 5.0f);
                if (TargetMarker != null) DrawTexture(TargetMarker, targetPt - TargetMarker.GetSize() * 0.5f);
                else DrawArc(targetPt, 6f, 0, Mathf.Tau, 16, new Color("ffe86c"), 1.6f, true);
            }

            // Player marker
            if (PlayerMarker != null) DrawTexture(PlayerMarker, playerPt - PlayerMarker.GetSize() * 0.5f);
            else DrawCircle(playerPt, 4.5f, new Color("f4ff8a"));
        }
    }

    private readonly Control _host = new() { Name = "WorldMapHost" };
    private readonly Control _stage = new() { Name = "WorldMapStage", Size = new Vector2(BaseWidth, BaseHeight) };
    private readonly Control _mapClip = new() { Name = "WorldMapViewport", Position = MapViewportRect.Position, Size = MapViewportRect.Size, ClipContents = true };
    private readonly WorldCanvasControl _worldCanvas = new() { Name = "WorldMapCanvas", Position = Vector2.Zero, Size = MapViewportRect.Size };
    private readonly Control _townOverlay = new() { Name = "TownMapOverlay", Position = Vector2.Zero, Size = MapViewportRect.Size, Visible = false };
    private readonly TextureRect _townImage = new() { Name = "TownMapArt", Position = Vector2.Zero, Size = MapViewportRect.Size, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
    private readonly Control _townPins = new() { Name = "TownMapPins", Position = Vector2.Zero, Size = MapViewportRect.Size };
    private readonly TextureRect _chromeOverlay = new() { Name = "WorldMapChrome", Position = Vector2.Zero, Size = new Vector2(BaseWidth, BaseHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly TextureRect _dialRect = new() { Name = "WorldMapDial", Position = new Vector2(531, 61), Size = new Vector2(58, 29), MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _dateTimeLabel = new() { Name = "WorldMapClock", Position = new Vector2(482, 10), Size = new Vector2(148, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly VBoxContainer _townTabs = new() { Name = "WorldMapTownTabs", Position = new Vector2(502, 142), Size = new Vector2(118, 172) };
    private readonly Label _statusLabel = new() { Name = "WorldMapStatus", Position = new Vector2(482, 326), Size = new Vector2(146, 86), AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Button _townWorldBtn = new() { Name = "WorldMapTownToggle", Position = new Vector2(510, 425), Size = new Vector2(106, 42), TooltipText = "Alternar mapa da cidade / entrar no local" };
    private readonly Button _closeBtn = new() { Name = "WorldMapClose", Text = "×", Position = new Vector2(610, 4), Size = new Vector2(24, 20), TooltipText = "Voltar ao mapa ou parar a marcha (Esc)" };

    private readonly List<ImageTexture> _ownedTextures = new();
    private readonly Dictionary<int, ImageTexture> _townTextures = new();
    private ImageTexture? _hotspotTexture;
    private GameData? _data;
    private byte[]? _palette;
    private IWorldMapUiSession? _session;
    private WorldMapAreaEntry? _townFocus;
    private ViewMode _mode = ViewMode.World;

    public Action<string>? UiSfxRequested;
    public Action<WorldMapAreaEntry, WorldMapEntranceEntry>? EntranceSelected;
    public Action? SaveRequested;
    public Action? LoadRequested;

    internal void ShowTravelStatus(string text) => RefreshReadouts(text);
    public Action<WorldMapStepResult>? MarchProgressed;

    public bool HasClassicChrome => _chromeOverlay.Texture != null;
    public int LoadedTileCount { get; private set; }
    public ViewMode CurrentMode => _mode;
    public string SelectedAreaName => (_townFocus ?? _session?.CurrentArea)?.Name ?? "Ermo";
    public Vector2 PlayerMapPosition => _session?.PlayerPosition ?? Vector2.Zero;
    public int ExploredQuadrantCount => _session?.ExploredQuadrants.Count ?? 0;
    public double TotalHoursMarched => _session?.TotalHoursMarched ?? 0.0;
    public string ClockText => _dateTimeLabel.Text;
    public string StatusText => _statusLabel.Text;
    public bool ReadableLayout =>
        _mapClip.GetGlobalRect().Size is { X: >= 320, Y: >= 300 }
        && _townTabs.GetGlobalRect().Size is { X: >= 90, Y: >= 120 };

    public override void _Ready()
    {
        Title = "Mapa-Múndi";
        Borderless = true;
        Unresizable = true;
        Exclusive = true;
        Transient = true;
        MinSize = new Vector2I(640, 480);
        if (Size.X < 640 || Size.Y < 480) Size = new Vector2I(896, 672);
        TransparentBg = true;
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_border", new StyleBoxEmpty());
        AddThemeStyleboxOverride("embedded_unfocused_border", new StyleBoxEmpty());
        GetOkButton().Hide();

        _host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _host.Resized += LayoutStage;
        SizeChanged += LayoutStage;
        AddChild(_host);
        _host.AddChild(_stage);

        _stage.AddChild(_mapClip);
        _mapClip.AddChild(_worldCanvas);
        _mapClip.AddChild(_townOverlay);
        _townOverlay.AddChild(_townImage);
        _townOverlay.AddChild(_townPins);

        LoadClassicChrome();
        _stage.AddChild(_chromeOverlay);
        _stage.AddChild(_dialRect);

        _dateTimeLabel.AddThemeFontSizeOverride("font_size", 10);
        _dateTimeLabel.AddThemeColorOverride("font_color", new Color("74f280"));
        _statusLabel.AddThemeFontSizeOverride("font_size", 9);
        _statusLabel.AddThemeColorOverride("font_color", new Color("b8ebb4"));
        _stage.AddChild(_dateTimeLabel);
        _stage.AddChild(_townTabs);
        _stage.AddChild(_statusLabel);

        _townWorldBtn.Flat = HasClassicChrome;
        _townWorldBtn.Text = HasClassicChrome ? "" : "TOWN / WORLD";
        if (HasClassicChrome)
        {
            _townWorldBtn.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
            _townWorldBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.55f, 0.95f, 0.55f, 0.14f) });
        }
        _townWorldBtn.Pressed += ToggleTownView;
        _stage.AddChild(_townWorldBtn);

        _closeBtn.Pressed += BackOrStop;
        _stage.AddChild(_closeBtn);

        _worldCanvas.WorldClicked = OnWorldClicked;

        WindowInput += input =>
        {
            if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
            switch (key.PhysicalKeycode)
            {
                case Key.Escape: SetInputAsHandled(); BackOrStop(); break;
                case Key.K or Key.F6: SetInputAsHandled(); SaveRequested?.Invoke(); break;
                case Key.R or Key.F7: SetInputAsHandled(); LoadRequested?.Invoke(); break;
            }
        };

        CallDeferred(nameof(LayoutStage));
    }

    private void BackOrStop()
    {
        if (_mode == ViewMode.Town) SetMode(ViewMode.World);
        else
        {
            _session?.StopMarch();
            RefreshReadouts("Marcha parada.");
            _worldCanvas.QueueRedraw();
        }
    }

    public override void _Process(double delta)
    {
        if (!Visible || _session == null || !_session.IsMarching || _mode != ViewMode.World) return;
        WorldMapStepResult step = _session.AdvanceMarch(delta);
        MarchProgressed?.Invoke(step);
        if (step.Died) return;
        CenterCameraOn(_session.PlayerPosition);
        RefreshReadouts(step.ArrivedArea != null && step.ArrivedAtTarget
            ? $"Chegou a {step.ArrivedArea.Name}. Clique em TOWN/WORLD para escolher a entrada."
            : null);
        _worldCanvas.QueueRedraw();
    }

    public void Bind(IWorldMapUiSession session, GameData? data)
    {
        _session = session;
        _data = data;
        _worldCanvas.Session = session;
        _mode = ViewMode.World;
        _townOverlay.Visible = false;
        _worldCanvas.Visible = true;
        LoadClassicTilesAndLabels();
        CenterCameraOn(session.PlayerPosition);
        RebuildTownTabs();
        RefreshReadouts("Clique em Klamath ou no mapa para marchar pelo Ermo.");
        _worldCanvas.QueueRedraw();
    }

    public void ClickTownTab(int areaId)
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiWorldMapClick);
        WorldMapAreaEntry? area = _session.Areas.FirstOrDefault(a => a.AreaId == areaId && a.Discovered);
        if (area == null) return;
        _townFocus = area;
        if (_session.CurrentArea?.AreaId == areaId)
        {
            _session.StopMarch();
            OpenArea(area);
        }
        else
        {
            SetMode(ViewMode.World);
            _session.SetTargetArea(areaId);
            CenterCameraOn(_session.PlayerPosition);
            RefreshReadouts($"Marchando rumo a {area.Name}...");
            _worldCanvas.QueueRedraw();
        }
    }

    public WorldMapStepResult AdvanceMarchToDestination()
    {
        if (_session == null)
            return new(Vector2.Zero, 0, 0, 0, WorldMapTerrain.Desert, null, false);
        WorldMapStepResult step = _session.AdvanceToTargetImmediate();
        MarchProgressed?.Invoke(step);
        if (step.Died) return step;
        CenterCameraOn(_session.PlayerPosition);
        if (step.ArrivedArea != null) _townFocus = step.ArrivedArea;
        RefreshReadouts(step.ArrivedArea != null
            ? $"Chegou a {step.ArrivedArea.Name} após {step.HoursElapsed:0.0} h."
            : $"Marchou {step.HoursElapsed:0.0} h pelo Ermo.");
        _worldCanvas.QueueRedraw();
        return step;
    }

    public void ToggleTownView()
    {
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiButtonPress);
        if (_mode == ViewMode.Town)
        {
            SetMode(ViewMode.World);
            return;
        }
        WorldMapAreaEntry? area = _session?.IsMarching == false ? _session.CurrentArea : null;
        if (area == null) return;
        OpenArea(area);
    }

    public bool SelectEntrance(int mapId)
    {
        WorldMapAreaEntry? area = _mode == ViewMode.Town && _session?.IsMarching == false ? _session.CurrentArea : null;
        WorldMapEntranceEntry? entrance = area?.Entrances.FirstOrDefault(e => e.MapId == mapId && e.Enabled);
        if (area == null || entrance == null) return false;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiWorldMapClick);
        EntranceSelected?.Invoke(area, entrance);
        return true;
    }

    private void OnWorldClicked(Vector2 worldPos)
    {
        if (_session == null) return;
        UiSfxRequested?.Invoke(AmbientAudioCatalog.UiWorldMapClick);
        WorldMapAreaEntry? clickedArea = _session.Areas
            .Where(a => a.Discovered && a.WorldPos.DistanceTo(worldPos) <= a.Radius + 8f)
            .OrderBy(a => a.WorldPos.DistanceSquaredTo(worldPos)).FirstOrDefault();
        if (clickedArea != null && clickedArea.AreaId == _session.CurrentArea?.AreaId && !_session.IsMarching)
        {
            OpenArea(clickedArea);
            return;
        }
        _session.SetTarget(clickedArea?.WorldPos ?? worldPos);
        RefreshReadouts(clickedArea != null ? $"Rota traçada para {clickedArea.Name}." : $"Marchando para ({worldPos.X:0}, {worldPos.Y:0}).");
        _worldCanvas.QueueRedraw();
    }

    private void OpenArea(WorldMapAreaEntry area)
    {
        if (area.TownMapArtIndex == -1 && area.Entrances.FirstOrDefault(e => e.Enabled) is { } entrance)
            EntranceSelected?.Invoke(area, entrance);
        else
            OpenTownEntranceView(area);
    }

    private void SetMode(ViewMode mode)
    {
        _mode = mode;
        _worldCanvas.Visible = mode == ViewMode.World;
        _townOverlay.Visible = mode == ViewMode.Town;
        RefreshReadouts();
    }

    private void OpenTownEntranceView(WorldMapAreaEntry area)
    {
        _townFocus = area;
        _townImage.Texture = LoadTownMapTexture(area);
        foreach (Node child in _townPins.GetChildren()) child.QueueFree();

        float scaleX = MapViewportRect.Size.X / 450f;
        float scaleY = MapViewportRect.Size.Y / 450f;
        foreach (WorldMapEntranceEntry ent in area.Entrances.Where(e => e.Enabled))
        {
            var btn = new Button
            {
                Name = $"Entrance_{ent.MapId}",
                Text = ent.MapLookupName,
                Position = new Vector2(Math.Clamp(ent.TownMapPos.X * scaleX - 62f, 8f, MapViewportRect.Size.X - 150f),
                                       Math.Clamp(ent.TownMapPos.Y * scaleY - 12f, 8f, MapViewportRect.Size.Y - 30f)),
                Size = new Vector2(142, 24),
                TooltipText = $"Entrar em {ent.MapLookupName} (Map {ent.MapId})"
            };
            btn.AddThemeFontSizeOverride("font_size", 10);
            btn.AddThemeColorOverride("font_color", new Color("d8ffd0"));
            if (_hotspotTexture != null) btn.Icon = _hotspotTexture;
            WorldMapEntranceEntry captured = ent;
            btn.Pressed += () =>
            {
                UiSfxRequested?.Invoke(AmbientAudioCatalog.UiWorldMapClick);
                EntranceSelected?.Invoke(area, captured);
            };
            _townPins.AddChild(btn);
        }
        SetMode(ViewMode.Town);
        RefreshReadouts($"{area.Name}: selecione uma entrada para descer ao mapa local.");
    }

    private void RebuildTownTabs()
    {
        foreach (Node child in _townTabs.GetChildren()) child.QueueFree();
        if (_session == null) return;
        foreach (WorldMapAreaEntry area in _session.Areas.Where(a => a.Discovered))
        {
            var btn = new Button
            {
                Name = $"TownTab_{area.AreaId}",
                Text = area.Name.ToUpperInvariant(),
                CustomMinimumSize = new Vector2(114, 24),
                Alignment = HorizontalAlignment.Left,
                TooltipText = $"Viajar / abrir {area.Name}"
            };
            btn.AddThemeFontSizeOverride("font_size", 10);
            btn.AddThemeColorOverride("font_color", area.Visited ? new Color("6df078") : new Color("f0d474"));
            int capturedId = area.AreaId;
            btn.Pressed += () => ClickTownTab(capturedId);
            _townTabs.AddChild(btn);
        }
    }

    private void RefreshReadouts(string? customStatus = null)
    {
        if (_session == null) return;
        DateTime dt = PreviewWorldMapSession.GameDateTime(_session.GameTimeTicks);
        _dateTimeLabel.Text = $"{dt.ToString("MMM dd yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()} · {dt:HH:mm}";
        UpdateDialFrame(_session.GameTimeTicks);
        string terrain = _session.TerrainAt(_session.PlayerPosition) switch
        {
            WorldMapTerrain.Mountain => "Montanha",
            WorldMapTerrain.City => "Assentamento",
            _ => "Deserto"
        };
        string areaText = _session.CurrentArea != null ? _session.CurrentArea.Name : "Ermo";
        string footer = $"Local: {areaText}\nTerreno: {terrain}\nQuadrantes: {_session.ExploredQuadrants.Count} · {_session.TotalHoursMarched:0.0}h";
        _statusLabel.Text = string.IsNullOrWhiteSpace(customStatus) ? footer : customStatus + "\n" + footer;
    }

    private void CenterCameraOn(Vector2 worldPos)
    {
        float maxX = Math.Max(0, TileWidth * TileCols - MapViewportRect.Size.X);
        float maxY = Math.Max(0, TileHeight * LoadedTileRows - MapViewportRect.Size.Y);
        _worldCanvas.CameraOffset = new Vector2(
            Math.Clamp(worldPos.X - MapViewportRect.Size.X * 0.5f, 0, maxX),
            Math.Clamp(worldPos.Y - MapViewportRect.Size.Y * 0.5f, 0, maxY));
    }

    private void LoadClassicChrome()
    {
        try { _chromeOverlay.Texture = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/wmapbox").Texture; } catch (Exception) { }
        try { _worldCanvas.PlayerMarker = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/wmaploc").Texture; } catch (Exception) { }
        try { _worldCanvas.TargetMarker = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/wmaptarg").Texture; } catch (Exception) { }
        UpdateDialFrame(0);
    }

    private void UpdateDialFrame(long ticks)
    {
        try
        {
            int frame = PreviewWorldMapSession.DialFrameForTime(ticks);
            _dialRect.Texture = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/wmdial", frame).Texture;
        }
        catch (Exception) { }
    }

    private void LoadClassicTilesAndLabels()
    {
        LoadedTileCount = 0;
        if (_data == null) return;
        try { _palette ??= _data.Read("color.pal").Bytes; } catch (Exception) { return; }

        // Stitch WRLDMP00..07.FRM (4x2 tiles = 1400x600 px covering Arroyo, Klamath, Den, Modoc, Vault City).
        using var stitched = Image.CreateEmpty(TileWidth * TileCols, TileHeight * LoadedTileRows, false, Image.Format.Rgba8);
        for (int row = 0; row < LoadedTileRows; row++)
        {
            for (int col = 0; col < TileCols; col++)
            {
                int tileIdx = row * TileCols + col;
                string path = $"art/intrface/wrldmp{tileIdx:00}.frm";
                try
                {
                    DecodedFrmFrame frame = TalkingHeadArt.DecodeStaticFrm(_data.Read(path).Bytes, _palette);
                    using var tileImg = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, frame.Rgba);
                    stitched.BlitRect(tileImg, new Rect2I(0, 0, frame.Width, frame.Height), new Vector2I(col * TileWidth, row * TileHeight));
                    LoadedTileCount++;
                }
                catch (Exception) { }
            }
        }
        if (LoadedTileCount > 0)
        {
            var tex = ImageTexture.CreateFromImage(stitched);
            _ownedTextures.Add(tex);
            _worldCanvas.StitchedTiles = tex;
        }

        // Decode classic town label stamps (wm_arroy.frm, wm_klam.frm) and entrance hotspot icon.
        TryDecodeLabel(0, "art/intrface/wm_arroy.frm");
        TryDecodeLabel(2, "art/intrface/wm_klam.frm");
        try
        {
            DecodedFrmFrame hs = TalkingHeadArt.DecodeStaticFrm(_data.Read("art/intrface/hotspot1.frm").Bytes, _palette);
            using var hsImg = Image.CreateFromData(hs.Width, hs.Height, false, Image.Format.Rgba8, hs.Rgba);
            _hotspotTexture = ImageTexture.CreateFromImage(hsImg);
            _ownedTextures.Add(_hotspotTexture);
        }
        catch (Exception) { }
    }

    private void TryDecodeLabel(int areaId, string path)
    {
        if (_data == null || _palette == null) return;
        try
        {
            DecodedFrmFrame frame = TalkingHeadArt.DecodeStaticFrm(_data.Read(path).Bytes, _palette);
            using var img = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, frame.Rgba);
            var tex = ImageTexture.CreateFromImage(img);
            _ownedTextures.Add(tex);
            _worldCanvas.AreaLabels[areaId] = tex;
        }
        catch (Exception) { }
    }

    private ImageTexture? LoadTownMapTexture(WorldMapAreaEntry area)
    {
        if (_townTextures.TryGetValue(area.AreaId, out ImageTexture? cached)) return cached;
        if (_data == null || _palette == null) return null;
        string path = area.AreaId switch
        {
            0 => "art/intrface/twnarroy.frm",
            2 => "art/intrface/twnklama.frm",
            _ => ""
        };
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            DecodedFrmFrame frame = TalkingHeadArt.DecodeStaticFrm(_data.Read(path).Bytes, _palette);
            using var img = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, frame.Rgba);
            var tex = ImageTexture.CreateFromImage(img);
            _ownedTextures.Add(tex);
            _townTextures[area.AreaId] = tex;
            return tex;
        }
        catch (Exception) { return null; }
    }

    private void LayoutStage()
    {
        Vector2 avail = _host.Size;
        if (avail.X < 64 || avail.Y < 64) avail = new Vector2(Size.X, Size.Y);
        float scale = Math.Clamp(MathF.Min(avail.X / BaseWidth, avail.Y / BaseHeight), 0.75f, 2.0f);
        _stage.Scale = new Vector2(scale, scale);
        _stage.Position = (avail - new Vector2(BaseWidth, BaseHeight) * scale) * 0.5f;
    }

    public override void _ExitTree()
    {
        foreach (ImageTexture tex in _ownedTextures) tex.Dispose();
        _ownedTextures.Clear();
        _townTextures.Clear();
    }
}
