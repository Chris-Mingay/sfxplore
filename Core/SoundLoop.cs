namespace SoundShelf.Core;

public sealed class SoundLoop
{
    private readonly PcmSource _source;
    public long Start { get; }
    public long End { get; }
    public long Crossfade { get; }
    public double MidpointGain { get; }
    public const double MinMidpointGain = .1, MaxMidpointGain = .9;
    public long Frames => End - Start - Crossfade;
    public long ExportStart { get; }
    private readonly long _startPhase;

    public SoundLoop(PcmSource source, long start, long end, long crossfade, double midpointGain = .5, long? exportStart = null)
    {
        if (start < 0 || end <= start || end > source.Frames)
            throw new ArgumentOutOfRangeException(nameof(end));
        if (crossfade < 0 || crossfade > (end - start) / 2)
            throw new ArgumentOutOfRangeException(nameof(crossfade));
        if (!double.IsFinite(midpointGain) || midpointGain < MinMidpointGain || midpointGain > MaxMidpointGain)
            throw new ArgumentOutOfRangeException(nameof(midpointGain));
        MidpointGain = midpointGain;
        _source = source;
        Start = start;
        End = end;
        Crossfade = crossfade;
        ExportStart = exportStart ?? (start + crossfade);
        if (ExportStart < start || ExportStart >= end) throw new ArgumentOutOfRangeException(nameof(exportStart));
        _startPhase = PhaseAt(ExportStart);
    }

    // Head and tail frames that play together in the overlap have the same cycle phase.
    private long PhaseAt(long sourceFrame) => (sourceFrame - Start - Crossfade + Frames) % Frames;
    public long CursorAt(long sourceFrame) => (PhaseAt(sourceFrame) - _startPhase + Frames) % Frames;
    public long SourceFrameAt(long cursor) => SourceFrameAt(cursor, ExportStart < Start + Crossfade);
    public long SourceFrameAt(long cursor, bool showOverlappingHead) => PlayheadsAt(cursor, showOverlappingHead).Primary;
    public (long Primary, long? Secondary) PlayheadsAt(long cursor, bool showOverlappingHead)
    {
        long frame = Start + Crossfade + (_startPhase + cursor % Frames) % Frames;
        if (frame < End - Crossfade) return (frame, null);
        long head = frame - Frames;
        return showOverlappingHead ? (head, frame) : (frame, head);
    }

    // The incoming gain at the middle of the fade is exactly the height of the easing handle.
    public double IncomingGain(double progress)
    {
        if (MidpointGain == .5) return progress;
        double incoming = MidpointGain * progress;
        return incoming / (incoming + (1 - MidpointGain) * (1 - progress));
    }

    public void Render(long firstFrame, int count, float[] samples)
    {
        long phase = (_startPhase + firstFrame % Frames) % Frames;
        for (int i = 0; i < count; i++)
        {
            long frame = Start + Crossfade + phase;
            long overlap = frame - (End - Crossfade);
            float weight = overlap < 0 ? 0 : (float)IncomingGain(Crossfade == 1 ? .5 : overlap / (double)(Crossfade - 1));
            for (int channel = 0; channel < 2; channel++)
            {
                float value = _source.Sample(frame, channel);
                if (overlap >= 0)
                {
                    value += (_source.Sample(Start + overlap, channel) - value) * weight;
                }
                samples[2 * i + channel] = value;
            }
            if (++phase == Frames) phase = 0;
        }
    }
}
