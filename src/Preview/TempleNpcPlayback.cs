using System;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private readonly NpcPlaybackClock _templeClock = new();
    private bool _templeAutomatic, _skipTempleFrame;
    private Guid _templeClockToken;
    private long _templeClockRevision;
    private TempleWorldStatus? _lastPlaybackRefusal;
    private (Guid Token, long Revision, int PlayerHex, int Elevation, int? NextHex)? _templeDepartureNextHexCache;
    private void SynchronizeTemplePlayback()
    {
        if (_campaign == null || _templeClockToken != _campaign.TempleToken
            || _campaign.TempleProgress?.Departure.Phase == NpcDeparturePhase.Hidden || _campaign.TempleProgress == null)
        {
            _templeAutomatic = false; _templeClock.Reset(); _lastPlaybackRefusal = null;
            _templeDepartureNextHexCache = null;
            _templeClockToken = _campaign?.TempleToken ?? Guid.Empty;
            _templeClockRevision = _campaign?.TempleRevision ?? 0;
        }
    }
    private bool IsTempleDepartureActor(Node3D node) =>
        _campaign is { CurrentMap: 3, TempleProgress: { Departure.Phase: not NpcDeparturePhase.Hidden } progress }
        && _elevation == 2 && !InCombat
        && _bodies.TryGetValue(progress.Scripts.Blocks[0].Key, out StaticBody3D? camBody)
        && node == camBody;

    // Resolves the exact next hex StepTempleNpc(..., allowDetour: true) will enter on the next tick so visual
    // presentation interpolates continuously along the real path without lagging behind or cutting corners.
    private int? NextTempleDepartureHex()
    {
        if (_campaign == null || _campaign.CurrentMap != 3 || _elevation != 2 || _campaign.Location.Elevation != 2) return null;
        SavedTempleProgress? progress = _campaign.TempleProgress;
        if (progress == null) return null;
        NpcDepartureSnapshot state = progress.Departure;
        if (state.Phase is not (NpcDeparturePhase.ToGate or NpcDeparturePhase.ToMiddle or NpcDeparturePhase.ToExit))
            return null;

        Guid token = _campaign.TempleToken;
        long revision = _campaign.TempleRevision;
        int playerHex = _campaign.Location.Hex;
        if (_templeDepartureNextHexCache is { } cached
            && cached.Token == token && cached.Revision == revision
            && cached.PlayerHex == playerHex && cached.Elevation == _elevation)
        {
            return cached.NextHex;
        }

        int? nextHex = null;
        if (state.DetourHex == null)
        {
            TempleNpcRouteInfo canon = _campaign.InspectTempleNpcRoute(allowDetour: false);
            if (canon.Tiles.Length >= 2)
            {
                int canonNext = canon.Tiles[1];
                if (playerHex != canonNext && _doors != null
                    && _doors.NavigationForNpc(2, progress.Scripts.Blocks[0].Key).Walkable(canonNext))
                {
                    nextHex = canonNext;
                }
            }
        }
        if (!nextHex.HasValue)
        {
            TempleNpcRouteInfo detour = _campaign.InspectTempleNpcRoute(allowDetour: true);
            if (detour.Status == TempleWorldStatus.Ready && detour.Tiles.Length >= 2)
                nextHex = detour.Tiles[1];
        }

        _templeDepartureNextHexCache = (token, revision, playerHex, _elevation, nextHex);
        return nextHex;
    }

    private bool TryGetTempleDepartureVisualTarget(Node3D node, out Vector3 worldTarget)
    {
        worldTarget = node.Position;
        if (!IsTempleDepartureActor(node) || _layout == null) return false;
        if (!_templeAutomatic || _skipTempleFrame || _checkingNavigation || InspectorOpen || PauseForTestWalk
            || _campaign?.Location.Elevation != 2)
            return false;
        if (NextTempleDepartureHex() is not int nextHex) return false;
        float progress = Mathf.Clamp((float)(_templeClock.PendingSeconds / NpcPlaybackClock.StepSeconds), 0f, 1f);
        Vector3 nextPos = Point(FalloutGrid.HexCenter(nextHex) - _layout.Origin, node.Position.Y);
        worldTarget = node.Position.Lerp(nextPos, progress);
        return true;
    }
    private bool PauseForTestWalk => _test && !_blocoBTest && _walker?.Moving != false;
    private void SetTemplePlayback(bool enabled)
    {
        SynchronizeTemplePlayback();
        if (enabled && (_campaign?.TempleProgress == null || _campaign.CurrentMap != 3 || _campaign.Location.Elevation != 2 || _elevation != 2
            || PauseForTestWalk || InspectorOpen || _campaign.TempleProgress.Departure.Phase == NpcDeparturePhase.Hidden))
        { RefreshActiveTempleHud(); return; }
        _templeAutomatic = enabled; _skipTempleFrame = enabled; _templeClock.Reset(); _lastPlaybackRefusal = null;
        _templeClockToken = _campaign?.TempleToken ?? Guid.Empty; _templeClockRevision = _campaign?.TempleRevision ?? 0;
        RefreshActiveTempleHud();
    }
    private void AdvanceTemplePlayback(double seconds)
    {
        SynchronizeTemplePlayback();
        if (!_templeAutomatic || _checkingNavigation) return;
        if (_skipTempleFrame) { _skipTempleFrame = false; _templeClock.Reset(); return; }
        if (_campaign!.CurrentMap != 3 || _campaign.Location.Elevation != 2 || _elevation != 2 || PauseForTestWalk || InspectorOpen)
        { _templeClock.Reset(); return; }
        if (_campaign.TempleRevision != _templeClockRevision) { SetTemplePlayback(false); return; }
        _templeClock.Add(seconds); long before = _campaign.TempleRevision;
        TempleWorldStatus result = TempleWorldStatus.Ready;
        // Bound work per frame after a stall. Remaining active time stays in the clock.
        for (int work = 0; work < 16; work++)
        {
            var state = _campaign.TempleProgress!.Departure;
            if (state.Phase == NpcDeparturePhase.Hidden) break;
            if (state.Phase == NpcDeparturePhase.GateDelay)
            {
                int ticks = _templeClock.TakeTicks(state.RemainingTicks); if (ticks == 0) break;
                result = _campaign.AdvanceTempleNpcTime(ticks,_campaign.TempleToken,_campaign.TempleRevision,false).Status;
            }
            else
            {
                if (!_templeClock.TakeStep()) break;
                result = _campaign.StepTempleNpc(_campaign.TempleToken,_campaign.TempleRevision,false, allowDetour: true);
            }
            if (result != TempleWorldStatus.Ready) { _templeClock.Reset(); break; }
        }
        _templeClockRevision = _campaign.TempleRevision;
        if (_campaign.TempleRevision != before)
        { RefreshActiveTempleProjection(); _lastPlaybackRefusal = null; }
        if (result != TempleWorldStatus.Ready && result != _lastPlaybackRefusal)
        { _lastPlaybackRefusal = result; NavigationStatus(TempleActionText(result)); }
        SynchronizeTemplePlayback(); RefreshActiveTempleHud();
    }
}
