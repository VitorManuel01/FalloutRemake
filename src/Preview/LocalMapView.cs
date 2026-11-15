using System;
using System.Linq;
using FalloutRemake.Geometry;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Read-only plan of the currently loaded MAP elevation; no travel or runtime mutations.</summary>
public partial class LocalMapView : Control
{
    private PreviewLayout? _layout;
    private GroundPoint _player;
    private bool _showPlayer;
    public bool Detailed { get; private set; } = true;
    public void SetDetail(bool detailed) { Detailed = detailed; QueueRedraw(); }

    public void Configure(PreviewLayout layout, GroundPoint player, bool showPlayer)
    { _layout = layout; _player = player; _showPlayer = showPlayer; QueueRedraw(); }

    public override void _Notification(int what)
    { if (what == NotificationResized) QueueRedraw(); }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color("07170f"));
        if (_layout == null) return;
        var points = _layout.Floors.Select(f => f.Position)
            .Concat(_layout.Objects.Where(o => !o.Hidden).Select(o => o.Position)).Append(_player).ToArray();
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X), minZ = points.Min(p => p.Z), maxZ = points.Max(p => p.Z);
        float scale = Math.Min((Size.X - 40) / (float)Math.Max(1, maxX - minX), (Size.Y - 40) / (float)Math.Max(1, maxZ - minZ));
        Vector2 offset = (Size - new Vector2((float)(maxX - minX), (float)(maxZ - minZ)) * scale) / 2;
        Vector2 At(GroundPoint p) => offset + new Vector2((float)(p.X - minX), (float)(p.Z - minZ)) * scale;
        foreach (var floor in Detailed ? _layout.Floors : Array.Empty<PreviewFloor>())
            DrawRect(new Rect2(At(floor.Position) - new Vector2(scale * .5f, scale * .5f), new Vector2(scale, scale)), new Color("17432b"));
        foreach (var obj in _layout.Objects.Where(o => !o.Hidden && o.Kind is PreviewKind.Wall or PreviewKind.Door or PreviewKind.Exit))
        {
            Color color = obj.Kind == PreviewKind.Door ? new("d7af58") : obj.Kind == PreviewKind.Exit ? new("73d9ce") : new("47a86a");
            DrawCircle(At(obj.Position), Math.Max(1, scale * .6f), color);
        }
        if (_showPlayer)
        {
            DrawCircle(At(_player), 7, new Color("08170d"));
            DrawCircle(At(_player), 4, new Color("e4ff8b"));
        }
    }
}
