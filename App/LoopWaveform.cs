using Godot;
using SoundShelf.Core;

namespace SoundShelf.App;

public partial class LoopWaveform : Control
{
    private enum Handle { None, Start, End, Fade, Easing, ExportStart }
    private static readonly Color FadeColor = new("f2b478");
    private static readonly Color ExportColor = new("86dbac");
    private const float ExportRowHeight = 23;
    private const float Inset = 18;
    private long _frames;
    private Handle _drag;
    private float _grabOffset;
    internal float[] Peaks { get; private set; } = Array.Empty<float>();
    internal SoundLoop? Loop { get; set; }
    internal long? Playhead { get; set; }
    internal long? OverlapPlayhead { get; set; }
    internal event Action<string>? SoundDropped;
    internal event Action<long, long, long, double>? Edited;
    internal event Action<long>? ExportStartChanged;
    internal event Action<long>? PreviewRequested;

    public override void _Ready()
    {
        CustomMinimumSize = new(0, 100 + ExportRowHeight);
        FocusMode = FocusModeEnum.Click;
        TooltipText = "Left-click the waveform to preview from that point. Drag the green ruler marker to set the export start.";
        VisibilityChanged += () => { _drag = Handle.None; };
        GetWindow().FocusExited += EndDrag;
    }

    public override void _ExitTree() => GetWindow().FocusExited -= EndDrag;
    private void EndDrag() => _drag = Handle.None;

    internal void SetSource(long frames, float[] peaks)
    {
        _frames = frames;
        Peaks = peaks;
        EndDrag();
        QueueRedraw();
    }

    private float Width => Math.Max(1, Size.X - 2 * Inset);
    private float X(long frame) => Inset + (float)(frame / (double)Math.Max(1, _frames) * Width);
    internal Vector2 Point(long frame, bool fade) => new(X(frame), fade ? Size.Y - ExportRowHeight - 12 : 12);
    internal Vector2 ExportPoint(long frame) => new(X(frame), Size.Y - ExportRowHeight / 2);
    private const float WaveTop = 23;
    private float WaveBottom => Size.Y - ExportRowHeight - 23;
    internal Vector2 EasingPoint => new((X(Loop!.Start) + X(Loop.Start + Loop.Crossfade)) / 2,
        Mathf.Lerp(WaveBottom, WaveTop, (float)Loop.MidpointGain));

    private Handle Hit(Vector2 p)
    {
        if (Loop == null) return Handle.None;
        if (p.Y >= Size.Y - ExportRowHeight) return Handle.ExportStart;
        if (p.DistanceTo(Point(Loop.End - Loop.Crossfade, true)) <= 14) return Handle.Fade;
        if (Loop.Crossfade > 0 && p.Y > WaveTop && p.DistanceTo(EasingPoint) <= 11) return Handle.Easing;
        float start = X(Loop.Start), end = X(Loop.End);
        // Flags face outward so each stays reachable even for a one-frame selection.
        bool flags = p.Y <= 23;
        float left = Math.Abs(p.X - start), right = Math.Abs(p.X - end);
        if (flags && p.X <= start && left <= 16) return Handle.Start;
        if (flags && p.X >= end && right <= 16) return Handle.End;
        if (Math.Min(left, right) > 8) return Handle.None;
        return left <= right ? Handle.Start : Handle.End;
    }

    public override void _GuiInput(InputEvent input)
    {
        if (Loop == null) return;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            if (button.Pressed)
            {
                _drag = Hit(button.Position);
                if (_drag == Handle.None)
                {
                    if (button.Position.Y < WaveTop || button.Position.Y > WaveBottom) return;
                    PreviewRequested?.Invoke(Math.Min(FrameAt(button.Position.X), _frames - 1));
                    GrabFocus();
                    AcceptEvent();
                    return;
                }
                if (_drag == Handle.ExportStart)
                {
                    _grabOffset = 0;
                    ExportStartChanged?.Invoke(FrameAt(button.Position.X));
                }
                else if (_drag == Handle.Easing)
                {
                    if (button.DoubleClick)
                    {
                        Edited?.Invoke(Loop.Start, Loop.End, Loop.Crossfade, .5);
                        EndDrag();
                    }
                    else _grabOffset = button.Position.Y - EasingPoint.Y;
                }
                else
                {
                    long frame = _drag == Handle.Start ? Loop.Start : _drag == Handle.End ? Loop.End : Loop.End - Loop.Crossfade;
                    _grabOffset = button.Position.X - X(frame);
                }
                GrabFocus();
            }
            else EndDrag();
            AcceptEvent();
        }
        else if (input is InputEventMouseMotion motion)
        {
            MouseDefaultCursorShape = (_drag == Handle.None ? Hit(motion.Position) : _drag) switch
            {
                Handle.Easing => CursorShape.Vsize, Handle.None => CursorShape.Arrow, _ => CursorShape.Hsize
            };
            if (_drag == Handle.None) return;
            if (_drag == Handle.Easing)
            {
                double gain = (WaveBottom - motion.Position.Y + _grabOffset) / (WaveBottom - WaveTop);
                Edited?.Invoke(Loop.Start, Loop.End, Loop.Crossfade, Math.Clamp(gain, SoundLoop.MinMidpointGain, SoundLoop.MaxMidpointGain));
                AcceptEvent();
                return;
            }
            long frame = FrameAt(motion.Position.X - _grabOffset);
            if (_drag == Handle.ExportStart)
            {
                ExportStartChanged?.Invoke(frame);
                AcceptEvent();
                return;
            }
            long start = Loop.Start, end = Loop.End, fade = Loop.Crossfade;
            if (_drag == Handle.Start) start = Math.Min(frame, end - 1);
            else if (_drag == Handle.End) end = Math.Max(frame, start + 1);
            else fade = end - frame;
            Edited?.Invoke(start, end, Math.Clamp(fade, 0, (end - start) / 2), Loop.MidpointGain);
            AcceptEvent();
        }
    }

    private long FrameAt(float x) => (long)Math.Round(Math.Clamp((x - Inset) / (double)Width, 0, 1) * _frames);

    public override bool _CanDropData(Vector2 position, Variant data)
    {
        if (data.VariantType != Variant.Type.Dictionary) return false;
        var item = data.AsGodotDictionary();
        return item.TryGetValue("kind", out var kind) && kind.AsString() == "mix-sound" && item.ContainsKey("path");
    }

    public override void _DropData(Vector2 position, Variant data)
    {
        if (_CanDropData(position, data)) SoundDropped?.Invoke(data.AsGodotDictionary()["path"].AsString());
    }

    public override void _Draw()
    {
        DrawRect(new(Vector2.Zero, Size), Skin.Background);
        var font = ThemeDB.FallbackFont;
        if (Loop == null)
        {
            DrawString(font, new(0, Size.Y / 2 + 5), "Drop a sound here to loop it", HorizontalAlignment.Center, Size.X, 14, Skin.Muted);
            return;
        }
        float start = X(Loop.Start), end = X(Loop.End), fade = X(Loop.End - Loop.Crossfade);
        float top = WaveTop, bottom = WaveBottom, center = (top + bottom) / 2;
        DrawRect(new(start, top, end - start, bottom - top), new Color("2e4659"));
        DrawLine(new(Inset, center), new(Size.X - Inset, center), Skin.Border);
        for (int i = 0; i < (int)Width && Peaks.Length > 0; i++)
        {
            int first = i * Peaks.Length / (int)Width;
            int last = Math.Min(Peaks.Length, Math.Max(first + 1, (i + 1) * Peaks.Length / (int)Width));
            float peak = 0;
            for (int j = first; j < last; j++) peak = Math.Max(peak, Peaks[j]);
            float x = Inset + i, h = Math.Min(1, peak) * (bottom - top) / 2;
            DrawLine(new(x, center - h), new(x, center + h), x >= start && x <= end ? Skin.Accent : Skin.Muted);
        }
        if (Loop.Crossfade > 0)
        {
            float head = X(Loop.Start + Loop.Crossfade);
            foreach (var area in new[] { new Rect2(start, top, head - start, bottom - top), new Rect2(fade, top, end - fade, bottom - top) })
                DrawRect(area, new Color(FadeColor, .14f));
            const int segments = 32;
            var incoming = new Vector2[segments + 1];
            var outgoing = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float t = i / (float)segments, gain = (float)Loop.IncomingGain(t);
                incoming[i] = new(Mathf.Lerp(start, head, t), Mathf.Lerp(bottom, top, gain));
                outgoing[i] = new(Mathf.Lerp(fade, end, t), Mathf.Lerp(top, bottom, gain));
            }
            DrawPolyline(incoming, FadeColor, 1.5f, true);
            DrawPolyline(outgoing, FadeColor, 1.5f, true);
        }
        DrawLine(new(start, 5), new(start, bottom), Skin.Accent, 2);
        DrawLine(new(end, 5), new(end, bottom), Skin.Accent, 2);
        DrawColoredPolygon(new Vector2[] { new(start - 14, 5), new(start, 5), new(start, 21) }, Skin.Accent);
        DrawColoredPolygon(new Vector2[] { new(end + 14, 5), new(end, 5), new(end, 21) }, Skin.Accent);
        DrawString(font, new(start + 4, 16), "Start", width: Math.Max(0, end - start - 40), fontSize: 11, modulate: Skin.Accent);
        if (end - start >= 60) DrawString(font, new(end - 26, 16), "End", fontSize: 11, modulate: Skin.Accent);
        var knob = Point(Loop.End - Loop.Crossfade, true);
        DrawLine(new(fade, bottom), knob, FadeColor);
        DrawCircle(knob, 6, FadeColor);
        if (Loop.Crossfade > 0)
        {
            var point = EasingPoint;
            DrawColoredPolygon(new[] { point + Vector2.Up * 7, point + Vector2.Right * 7, point + Vector2.Down * 7, point + Vector2.Left * 7 }, FadeColor);
            DrawString(font, point + new Vector2(point.X < Size.X - 70 ? 11 : -45, 4), "Easing", fontSize: 11, modulate: Skin.Text);
        }
        DrawString(font, new(fade > Size.X / 2 ? fade - 65 : fade + 12, knob.Y + 4), "Crossfade", fontSize: 11, modulate: FadeColor);
        var marker = ExportPoint(Loop.ExportStart);
        DrawLine(new(start, marker.Y), new(end, marker.Y), new Color(ExportColor, .4f), 1);
        DrawLine(new(marker.X, top), marker, new Color(ExportColor, .7f), 1);
        DrawColoredPolygon(new[] { marker + new Vector2(0, -7), marker + new Vector2(-6, 5), marker + new Vector2(6, 5) }, ExportColor);
        DrawString(font, marker + new Vector2(marker.X < Size.X - 85 ? 10 : -76, 5), "Export start", fontSize: 12, modulate: ExportColor);
        if (Playhead is long play) DrawLine(new(X(play), top), new(X(play), bottom), Colors.White, 1.5f);
        if (OverlapPlayhead is long overlap) DrawLine(new(X(overlap), top), new(X(overlap), bottom), Colors.White, 1.5f);
    }
}
