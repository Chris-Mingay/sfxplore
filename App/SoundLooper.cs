using Godot;
using SoundShelf.Core;

namespace SoundShelf.App;

public partial class Main
{
    private PanelContainer _looperPanel = null!;
    private LoopWaveform _loopLane = null!;
    private Label _loopName = null!, _loopDuration = null!;
    private Button _loopPlay = null!, _loopWav = null!, _loopOgg = null!;
    private SpinBox _loopStart = null!, _loopEnd = null!, _loopFade = null!;
    private AudioStreamPlayer _loopPlayer = null!;
    private PcmSource? _loopSource;
    private SoundLoop? _loop;
    private string _loopPath = "";
    private long _loopCursor;
    private long? _outsideLoopFrame;
    private bool _previewOverlapHead;
    // Retain the loop settings for audio still queued in the generator, including live edits.
    private readonly record struct PreviewBlock(long First, int Count, SoundLoop Loop, long Cursor, bool ShowHead, long? Outside, int Prefix);
    private readonly Queue<PreviewBlock> _queuedLoopBlocks = new();
    private long _pushedLoopFrames;
    private int _loopBufferCapacity;
    private long? _chosenExportStart;
    private SpinBox _exportStartInput = null!;
    private int _loopRequest;
    private bool _syncLoopControls;

    private void BuildLooperTray()
    {
        _looperPanel = new PanelContainer { Visible = false, CustomMinimumSize = new(600, 210) };
        _mainSplit.AddChild(_looperPanel);
        var body = new VBoxContainer();
        _looperPanel.AddChild(body);
        var header = new HBoxContainer();
        body.AddChild(header);
        header.AddChild(Skin.Label("Sound Looper", 17, Skin.Accent));
        _loopName = Skin.Label("", 14);
        _loopName.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _loopName.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        header.AddChild(_loopName);
        _loopDuration = Skin.Label("", 13, Skin.Muted);
        header.AddChild(_loopDuration);
        header.AddChild(Skin.Button("Close", _looperPanel.Hide));
        _loopLane = new LoopWaveform { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddChild(_loopLane);
        _loopLane.SoundDropped += path => _ = Guard(() => OpenSoundLooper(path));
        _loopLane.Edited += SetLoop;
        _loopLane.ExportStartChanged += SetExportStart;
        _loopLane.PreviewRequested += PlayLoopFrom;
        var times = new HBoxContainer();
        body.AddChild(times);
        _loopStart = TimeInput("Start");
        _loopEnd = TimeInput("End");
        _loopFade = TimeInput("Crossfade");
        var actions = new HBoxContainer();
        body.AddChild(actions);
        _loopPlay = Skin.Button("Play loop", ToggleLoopPlayback);
        actions.AddChild(_loopPlay);
        actions.AddChild(Skin.Label("Export start", 13, Skin.Muted));
        _exportStartInput = new SpinBox { Step = .000001, CustomArrowStep = .001, Suffix = "s", CustomMinimumSize = new(130, 0) };
        actions.AddChild(_exportStartInput);
        _exportStartInput.ValueChanged += seconds =>
        {
            if (!_syncLoopControls) SetExportStart((long)Math.Round(seconds * PcmSource.SampleRate));
        };
        actions.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _loopWav = Skin.Button("Export WAV…", () => ChooseLoopExport(false));
        _loopOgg = Skin.Button("Export OGG…", () => ChooseLoopExport(true));
        actions.AddChild(_loopWav);
        actions.AddChild(_loopOgg);
        _loopPlayer = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = PcmSource.SampleRate, BufferLength = .1f } };
        AddChild(_loopPlayer);
        _looperPanel.VisibilityChanged += () => { if (!_looperPanel.Visible) StopLoopPlayback(); };
        _mixPanel.VisibilityChanged += () => { if (_mixPanel.Visible) _looperPanel.Hide(); };
        RefreshLoopControls();

        SpinBox TimeInput(string label)
        {
            times.AddChild(Skin.Label(label, 13, Skin.Muted));
            var input = new SpinBox { Step = .000001, CustomArrowStep = .001, Suffix = "s", SizeFlagsHorizontal = SizeFlags.ExpandFill };
            times.AddChild(input);
            input.ValueChanged += _ =>
            {
                if (_syncLoopControls || _loop == null) return;
                static long Frames(double seconds) => (long)Math.Round(seconds * PcmSource.SampleRate);
                SetLoop(Frames(_loopStart.Value), Frames(_loopEnd.Value), Frames(_loopFade.Value), _loop.MidpointGain);
            };
            return input;
        }
    }

    private void ToggleLooperTray()
    {
        if (_looperPanel.Visible) { _looperPanel.Hide(); return; }
        if (_loop == null && _selectedTile?.Entry.Sound is { } sound)
            _ = Guard(() => OpenSoundLooper(sound.FullPath));
        else { StopMix(false); _mixPanel.Hide(); _looperPanel.Show(); }
    }

    private async Task OpenSoundLooper(string path)
    {
        var audio = _audio ?? throw new InvalidOperationException("Audio tools are unavailable.");
        int request = ++_loopRequest;
        StopMix(false);
        StopPreview();
        int previewVersion = _previewVersion;
        StopLoopPlayback();
        _mixPanel.Hide();
        _looperPanel.Show();
        _loopName.Text = "Loading " + Path.GetFileName(path) + "…";
        _loopPath = path;
        _loopSource = null;
        _loop = null;
        _chosenExportStart = null;
        _loopLane.SetSource(0, Array.Empty<float>());
        RefreshLoopControls();
        PcmSource source;
        float[] peaks;
        try
        {
            source = await audio.LoadAsync(path);
            peaks = await Task.Run(() => source.Peaks());
        }
        catch (Exception e)
        {
            if (request == _loopRequest && !_shuttingDown) { _loopName.Text = e.Message; Status(e.Message); }
            return;
        }
        if (request != _loopRequest || _shuttingDown) return;
        _loopSource = source;
        _loopName.Text = Path.GetFileName(path);
        _loopLane.SetSource(source.Frames, peaks);
        SetLoop(0, source.Frames, Math.Min(PcmSource.SampleRate / 20, source.Frames / 2));
        if (_looperPanel.Visible && previewVersion == _previewVersion) ToggleLoopPlayback();
    }

    private void SetLoop(long start, long end, long fade, double midpointGain = .5)
    {
        if (_loopSource == null) return;
        start = Math.Clamp(start, 0, _loopSource.Frames - 1);
        end = Math.Clamp(end, start + 1, _loopSource.Frames);
        fade = Math.Clamp(fade, 0, (end - start) / 2);
        long? position = _outsideLoopFrame ?? _loop?.SourceFrameAt(_loopCursor, _previewOverlapHead);
        if (_chosenExportStart.HasValue) _chosenExportStart = Math.Clamp(_chosenExportStart.Value, start, end - 1);
        _loop = new SoundLoop(_loopSource, start, end, fade, midpointGain, _chosenExportStart);
        _loopCursor = position is long frame && frame >= start && frame < end ? _loop.CursorAt(frame) : 0;
        if (_outsideLoopFrame.HasValue)
        {
            if (position >= start && position < end) _outsideLoopFrame = null;
            else _loopCursor = _loop.CursorAt(start);
        }
        RefreshLoopControls();
    }

    private void SetExportStart(long frame)
    {
        if (_loop == null || _loopSource == null) return;
        _chosenExportStart = Math.Clamp(frame, _loop.Start, _loop.End - 1);
        _loop = new SoundLoop(_loopSource, _loop.Start, _loop.End, _loop.Crossfade, _loop.MidpointGain, _chosenExportStart);
        _loopCursor = 0;
        _outsideLoopFrame = null;
        _previewOverlapHead = _loop.ExportStart < _loop.Start + _loop.Crossfade;
        RefreshLoopControls();
    }

    private void RefreshLoopControls()
    {
        _syncLoopControls = true;
        _loopLane.Loop = _loop;
        _loopLane.QueueRedraw();
        _loopPlay.Disabled = _loopWav.Disabled = _loopOgg.Disabled = _loop == null;
        _loopStart.Editable = _loopEnd.Editable = _loopFade.Editable = _loop != null;
        _loopDuration.Text = _loop == null ? "" : $"Cycle   {_loop.Frames / (double)PcmSource.SampleRate:0.######} s";
        Update(_loopStart, 0, (_loop?.End ?? 1) - 1, _loop?.Start ?? 0);
        Update(_loopEnd, _loop == null ? 0 : _loop.Start + 1, _loopSource?.Frames ?? 0, _loop?.End ?? 0);
        Update(_loopFade, 0, ((_loop?.End ?? 0) - (_loop?.Start ?? 0)) / 2, _loop?.Crossfade ?? 0);
        _exportStartInput.Editable = _loop != null;
        Update(_exportStartInput, _loop?.Start ?? 0, (_loop?.End ?? 1) - 1, _loop?.ExportStart ?? 0);
        _syncLoopControls = false;
        static void Update(SpinBox input, long min, long max, long value)
        {
            input.MinValue = min / (double)PcmSource.SampleRate;
            input.MaxValue = max / (double)PcmSource.SampleRate;
            input.Value = value / (double)PcmSource.SampleRate;
        }
    }

    private void StopLoopPlayback()
    {
        _loopPlayer.Stop();
        _queuedLoopBlocks.Clear();
        _outsideLoopFrame = null;
        _loopPlay.Text = "Play loop";
        _loopLane.Playhead = null;
        _loopLane.OverlapPlayhead = null;
        _loopLane.QueueRedraw();
    }

    private void ToggleLoopPlayback()
    {
        if (_loop == null) return;
        if (_loopPlayer.Playing) { StopLoopPlayback(); return; }
        PlayLoopFrom(_loop.ExportStart);
    }

    private void PlayLoopFrom(long frame)
    {
        if (_loop == null) return;
        if (_loopPlayer.Playing) _loopPlayer.Stop(); // Discard audio queued ahead of the click.
        else { StopMix(false); StopPreview(); }
        _outsideLoopFrame = frame < _loop.Start || frame >= _loop.End ? frame : null;
        long entry = _outsideLoopFrame.HasValue ? _loop.Start : frame;
        _loopCursor = _loop.CursorAt(entry);
        _previewOverlapHead = entry < _loop.Start + _loop.Crossfade;
        // Show the seek immediately, even if the generator cannot accept its first block yet.
        (_loopLane.Playhead, _loopLane.OverlapPlayhead) = _outsideLoopFrame.HasValue
            ? (frame, (long?)null)
            : _loop.PlayheadsAt(_loopCursor, _previewOverlapHead);
        _loopLane.QueueRedraw();
        _loopPlayer.Play();
        _queuedLoopBlocks.Clear();
        _pushedLoopFrames = 0;
        _loopBufferCapacity = ((AudioStreamGeneratorPlayback)_loopPlayer.GetStreamPlayback()).GetFramesAvailable();
        _loopPlay.Text = "Stop loop";
        FillLoop();
    }

    private void FillLoop()
    {
        if (_shuttingDown || _loop == null || !_loopPlayer.Playing) return;
        var playback = (AudioStreamGeneratorPlayback)_loopPlayer.GetStreamPlayback();
        int count = playback.GetFramesAvailable();
        if (count == 0) return;
        long playingFrame = Math.Clamp(_pushedLoopFrames - (_loopBufferCapacity - count), 0, _pushedLoopFrames);
        var frames = new Vector2[count];
        int prefix = 0;
        long? nextOutside = null;
        if (_outsideLoopFrame is long sourceFrame)
        {
            var source = _loopSource!;
            long limit = sourceFrame < _loop.Start ? _loop.Start : source.Frames;
            prefix = (int)Math.Min(count, limit - sourceFrame);
            for (int i = 0; i < prefix; i++)
                frames[i] = new(source.Sample(sourceFrame + i, 0), source.Sample(sourceFrame + i, 1));
            if (sourceFrame + prefix < limit) nextOutside = sourceFrame + prefix;
        }
        int loopFrames = count - prefix;
        if (loopFrames > 0)
        {
            var samples = new float[loopFrames * 2];
            _loop.Render(_loopCursor, loopFrames, samples);
            for (int i = 0; i < loopFrames; i++) frames[prefix + i] = new(samples[i * 2], samples[i * 2 + 1]);
        }
        if (playback.PushBuffer(frames))
        {
            _queuedLoopBlocks.Enqueue(new(_pushedLoopFrames, count, _loop, _loopCursor, _previewOverlapHead, _outsideLoopFrame, prefix));
            _pushedLoopFrames += count;
            _outsideLoopFrame = nextOutside;
            _loopCursor = (_loopCursor + loopFrames) % _loop.Frames;
        }
        while (_queuedLoopBlocks.TryPeek(out var block))
        {
            long offset = playingFrame - block.First;
            if (offset >= block.Count) { _queuedLoopBlocks.Dequeue(); continue; }
            if (offset < block.Prefix)
                (_loopLane.Playhead, _loopLane.OverlapPlayhead) = (block.Outside + offset, null);
            else
                (_loopLane.Playhead, _loopLane.OverlapPlayhead) = block.Loop.PlayheadsAt(block.Cursor + offset - block.Prefix, block.ShowHead);
            _loopLane.QueueRedraw();
            break;
        }
    }

    private void ChooseLoopExport(bool ogg)
    {
        if (_loop == null || _audio == null) return;
        if (_operationBusy) { Status("Wait for the current operation to finish."); return; }
        var snapshot = _loop;
        string path = _loopPath;
        string name = Path.GetFileNameWithoutExtension(path) + "-loop";
        var dialog = CreateSaveDialog("Export loop", ExportDestination.FileName(name, ogg), LastExportDirectory);
        dialog.AddFilter(ogg ? "*.ogg" : "*.wav", ogg ? "OGG Vorbis" : "WAV");
        ShowSaveDialog(dialog, chosen =>
        {
            string target = Path.Combine(Path.GetDirectoryName(chosen)!, ExportDestination.FileName(Path.GetFileName(chosen), ogg));
            SaveToChosenPath(chosen, target, overwrite => _ = Guard(() => Export(target, overwrite)));
        });
        async Task Export(string target, bool overwrite)
        {
            if (_operationBusy) throw new InvalidOperationException("Wait for the current operation to finish.");
            var token = BeginOperation();
            try
            {
                Status("Exporting loop…");
                await _audio.ExportLoopAsync(snapshot, path, target, ogg, token, overwrite);
                RememberSaveDirectory(LastExportDirectory, target);
                Status("Exported " + target);
            }
            finally { EndOperation(); }
        }
    }
}
