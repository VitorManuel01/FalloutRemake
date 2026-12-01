using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class PreviewHud
{
    private readonly CheckButton _coverChoice = new() { Name = "DirectionalCoverAction", Text = "Cobertura experimental", Disabled = true };
    private (bool Enabled, int Sources, bool CanChange)? _lastCoverChoice;
    public Action<bool>? DirectionalCoverRequested;
    private void BuildCoverChoice(Container parent)
    { parent.AddChild(_coverChoice); _coverChoice.Toggled += value => DirectionalCoverRequested?.Invoke(value); }
    public void CoverChoice(bool enabled, int sources, bool canChange)
    {
        if (_lastCoverChoice == (enabled, sources, canChange)) return;
        _lastCoverChoice = (enabled, sources, canChange);
        _coverChoice.SetPressedNoSignal(enabled); _coverChoice.Disabled = !canChange;
        _coverChoice.TooltipText = $"Cobertura experimental: {(enabled ? "ligada" : "desligada")} · {sources} fontes neste andar. "
            + "Meia cobertura: −20 no acerto e +10 AC. Quina: −40 no acerto. A visibilidade dos objetos não muda a proteção. Alterar somente fora de combate.";
    }
}

public partial class TemplePreview
{
    private CombatPreferences _combatPreferences = CombatPreferences.Defaults;
    private bool _checkingCombatPreferences, _coverRuntimeTest;
    private readonly List<CoverSurface> _measuredArchitectureCover = new();
    private Node3D? _coverIndicatorsLayer;
    private Texture2D? _halfBlueShieldTexture, _fullBlueShieldTexture;
    private string _coverIndicatorsKey = "";
    private string CombatPreferencesPath => ProjectSettings.GlobalizePath(_test
        ? "res://.local/combat-preferences-test.json" : "res://.local/combat-preferences.json");
    private bool CanChangeCover => _campaign != null && _combat == null && !_campaign.InCombat
        && _walker?.Moving != true && !InspectorOpen && _campaign.Location.Elevation == _elevation;

    private void RestoreCombatPreferences()
    {
        try { _combatPreferences = _test && !_checkingCombatPreferences ? CombatPreferences.Defaults : CombatPreferencesFile.Read(CombatPreferencesPath); }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _combatPreferences = CombatPreferences.Defaults;
            GD.Print("COMBAT_PREFERENCES_UNAVAILABLE: " + error.Message);
            NavigationStatus("Preferências de combate indisponíveis · cobertura experimental desligada");
        }
    }

    private void BuildTacticalArchitectureCover()
    {
        _measuredArchitectureCover.Clear();
        if (_layout == null || _campaign == null || _measuredNatureCover.Any(r => r.Surface.Elevation == _elevation)) return;
        HexNavigation nav = _campaign.Current.Doors.Navigation(_elevation);
        foreach (PreviewObject obj in _layout.Objects)
        {
            MapObject src = obj.Source;
            if (src.Header.Elevation != _elevation || (src.Header.Flags & (HexNavigation.Hidden | HexNavigation.Multihex)) != 0)
                continue;
            int hex = src.Header.Tile;
            HexBlocker? blocker = nav.ShotBlockersAt(hex).FirstOrDefault(b => b.Key == src.Key && !b.IsDoor && !b.Multihex);
            if (blocker == null) continue;
            GroundPoint centerPt = FalloutGrid.HexCenter(hex);
            if (blocker.FidType == 3
                || IsWallFiller(obj)
                || src.Header.Pid == SealedWallPid
                || PipePids.Contains(src.Header.Pid)
                || TorchPids.Contains(src.Header.Pid))
            {
                _measuredArchitectureCover.Add(new CoverSurface(src.Key, hex, _elevation, CoverHeight.Tall,
                    new SightPoint(centerPt.X, 1.00, centerPt.Z), new SightPoint(0.22, 1.00, 0.22)));
            }
            else if (blocker.FidType == 2)
            {
                _measuredArchitectureCover.Add(new CoverSurface(src.Key, hex, _elevation, CoverHeight.Low,
                    new SightPoint(centerPt.X, 0.40, centerPt.Z), new SightPoint(0.42, 0.40, 0.42)));
            }
        }
    }

    private CombatCoverProfile? MeasuredCoverProfile()
    {
        var rows = _measuredNatureCover.Where(r => r.Surface.Elevation == _elevation).Select(r => r.Surface).ToArray();
        if (rows.Length > 0) return new CombatCoverProfile(rows);
        return _measuredArchitectureCover.Count == 0 ? null : new CombatCoverProfile(_measuredArchitectureCover);
    }

    private void ApplyCombatCover()
    {
        BuildTacticalArchitectureCover();
        ConfigureSceneCombatCover(_combatPreferences.DirectionalCoverEnabled);
        RefreshCoverChoice();
        ApplyCompanionAiPreference();
    }

    private bool ConfigureSceneCombatCover(bool enabled)
    {
        if (_campaign is not { InCombat: false } world || world.Location.Elevation != _elevation) return false;
        return world.ConfigureCombatCover(enabled, world.CurrentMap, world.Current.Map.Source.Sha256, _elevation,
            MeasuredCoverProfile(), enabled ? BindValidatedTempleWall(world) : null);
    }

    private void RefreshCoverChoice()
    {
        int natureCount = _measuredNatureCover.Count(r => r.Surface.Elevation == _elevation);
        _hud.CoverChoice(_combatPreferences.DirectionalCoverEnabled,
            natureCount > 0 ? natureCount : _measuredArchitectureCover.Count, CanChangeCover);
    }

    private Texture2D GetBlueCoverShieldTexture(bool fullShield)
    {
        if (fullShield && _fullBlueShieldTexture != null) return _fullBlueShieldTexture;
        if (!fullShield && _halfBlueShieldTexture != null) return _halfBlueShieldTexture;

        const int size = 64;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.Fill(new Color(0, 0, 0, 0));
        var brightBlue = new Color("4fc3f7");
        var deepBlue = new Color("1e88e5");
        var borderColor = new Color("b3e5fc");
        var hollowTop = new Color(0.08f, 0.16f, 0.24f, 0.42f);

        for (int py = 0; py < size; py++)
        {
            float y = (py + 0.5f) / size;
            if (y < 0.08f || y > 0.92f) continue;
            float taper = y <= 0.36f ? 1f : MathF.Max(0f, 1f - MathF.Pow((y - 0.36f) / 0.56f, 1.65f));
            float halfW = 0.70f * taper;
            for (int px = 0; px < size; px++)
            {
                float x = ((px + 0.5f) / size) * 2f - 1f;
                float ax = MathF.Abs(x);
                if (ax > halfW) continue;
                bool border = y <= 0.13f || y >= 0.87f || ax >= halfW - 0.085f
                    || (!fullShield && MathF.Abs(y - 0.49f) <= 0.03f);
                if (border)
                {
                    image.SetPixel(px, py, borderColor);
                    continue;
                }
                if (!fullShield && y < 0.48f)
                {
                    image.SetPixel(px, py, hollowTop);
                    continue;
                }
                float grad = Math.Clamp((y - 0.12f) / 0.78f, 0f, 1f);
                Color fill = brightBlue.Lerp(deepBlue, grad);
                if (x < 0f) fill = fill.Lightened(0.08f);
                image.SetPixel(px, py, fill);
            }
        }
        var tex = _resources.Own(ImageTexture.CreateFromImage(image));
        if (fullShield) _fullBlueShieldTexture = tex; else _halfBlueShieldTexture = tex;
        return tex;
    }

    private void ClearCombatCoverIndicators()
    {
        _coverIndicatorsKey = "";
        if (_coverIndicatorsLayer != null && GodotObject.IsInstanceValid(_coverIndicatorsLayer))
        {
            foreach (Node child in _coverIndicatorsLayer.GetChildren())
            {
                _coverIndicatorsLayer.RemoveChild(child);
                child.QueueFree();
            }
        }
    }

    private void RefreshCombatCoverIndicators(string? hoveredTargetId = null, int? hoveredMoveHex = null)
    {
        if (_layout == null || _world == null) return;
        if (_combat is not { CoverEnabled: true } || _combat.Turn.Over)
        {
            ClearCombatCoverIndicators();
            return;
        }
        var entries = new Dictionary<string, (int Hex, CoverKind Kind)>(StringComparer.Ordinal);
        void Record(CoverResult res)
        {
            if (res.Kind == CoverKind.None) return;
            foreach (string sourceKey in res.Sources)
            {
                PreviewObject? obj = _layout.Objects.FirstOrDefault(o => o.Source.Key == sourceKey);
                if (obj == null) continue;
                if (!entries.TryGetValue(sourceKey, out var cur) || (int)res.Kind > (int)cur.Kind)
                    entries[sourceKey] = (obj.Source.Header.Tile, res.Kind);
            }
        }

        CombatantState[] living = _combat.Combatants.Where(c => c.Alive && c.InFight).ToArray();
        foreach (CombatantState c in living)
        {
            CombatantState? threat = living.Where(o => o.Team != c.Team)
                .OrderBy(o => FalloutGrid.Distance(o.Hex, c.Hex))
                .FirstOrDefault();
            if (threat != null)
                Record(_combat.EvaluateCoverBetween(threat.Hex, c.Hex, c.Elevation));
        }
        if (hoveredTargetId != null && _combat.Combatants.FirstOrDefault(c => c.Id == hoveredTargetId && c.Alive) is { } target
            && _combat.Combatants.FirstOrDefault(c => c.IsPlayer) is { } player)
        {
            Record(_combat.EvaluateCoverBetween(player.Hex, target.Hex, player.Elevation));
        }
        if (hoveredMoveHex is int moveHex && _combat.Combatants.FirstOrDefault(c => c.IsPlayer) is { } movePlayer)
        {
            CombatantState? nearestEnemy = living.Where(o => o.Team != movePlayer.Team)
                .OrderBy(o => FalloutGrid.Distance(o.Hex, moveHex))
                .FirstOrDefault();
            if (nearestEnemy != null)
                Record(_combat.EvaluateCoverBetween(nearestEnemy.Hex, moveHex, movePlayer.Elevation));
        }

        string nextKey = string.Join("|", entries.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}:{p.Value.Hex}:{p.Value.Kind}"));
        if (nextKey == _coverIndicatorsKey && _coverIndicatorsLayer != null && GodotObject.IsInstanceValid(_coverIndicatorsLayer)) return;
        _coverIndicatorsKey = nextKey;

        if (_coverIndicatorsLayer == null || !IsInstanceValid(_coverIndicatorsLayer))
        {
            _coverIndicatorsLayer = new Node3D { Name = "CombatCoverIndicators" };
            _world.AddChild(_coverIndicatorsLayer);
        }
        foreach (Node child in _coverIndicatorsLayer.GetChildren())
        {
            _coverIndicatorsLayer.RemoveChild(child);
            child.QueueFree();
        }

        foreach (var (sourceKey, info) in entries.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            bool isFull = info.Kind is CoverKind.Full or CoverKind.Corner;
            var sprite = new Sprite3D
            {
                Name = $"CoverShield_{sourceKey.Replace(':', '_')}",
                Texture = GetBlueCoverShieldTexture(isFull),
                Position = Point(FalloutGrid.HexCenter(info.Hex) - _layout.Origin, isFull ? 1.35f : 0.95f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true,
                PixelSize = 0.011f,
                RenderPriority = 10
            };
            sprite.SetMeta("source_key", sourceKey);
            sprite.SetMeta("hex", info.Hex);
            sprite.SetMeta("cover_kind", info.Kind.ToString());
            sprite.SetMeta("shield_type", isFull ? "full_blue_shield" : "half_blue_shield");
            _coverIndicatorsLayer.AddChild(sprite);
        }
    }
    private void ChangeCoverPreference(bool enabled)
    {
        if (!CanChangeCover || !ConfigureSceneCombatCover(enabled)) { RefreshCoverChoice(); return; }
        _combatPreferences = _combatPreferences with { DirectionalCoverEnabled = enabled };
        _encounterCheckedHex = -1;
        if (!_test || _checkingCombatPreferences)
        {
            try { CombatPreferencesFile.Write(CombatPreferencesPath, _combatPreferences); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                GD.Print("COMBAT_PREFERENCES_SAVE_FAILED: " + error.Message);
                NavigationStatus("Cobertura aplicada nesta sessão · não foi possível salvar a preferência");
            }
        }
        RefreshCoverChoice();
    }
    private static string CoverSummary(ToHitBreakdown hit) => hit.Cover switch
    {
        CoverKind.Half => $" · meia cobertura (−{hit.CoverPenalty} acerto, +{hit.CoverArmorClassBonus} AC)",
        CoverKind.Corner => $" · quina (−{hit.CoverPenalty} acerto)",
        CoverKind.Full => " · cobertura total · tiro bloqueado",
        _ => ""
    };
}
