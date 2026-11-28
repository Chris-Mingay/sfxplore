using SoundShelf.Core;
using Xunit;

namespace SoundShelf.Tests;

public class SoundLoopTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(5, .2)]
    [InlineData(5, .8)]
    [InlineData(1, .8)]
    public void TrimAndBlendRepeatAcrossBlockBoundaries(int overlap, double midpoint = .5)
    {
        using var workspace = new Workspace();
        string path = Path.Combine(workspace.Root, "ramp.f32");
        using (var writer = new BinaryWriter(File.Create(path)))
            for (int i = 0; i < 15; i++) { writer.Write((float)i); writer.Write((float)-i); }
        using var source = new PcmSource(path);
        var loop = new SoundLoop(source, 2, 12, overlap, midpoint);
        Assert.Equal(10 - overlap, loop.Frames);
        var samples = new float[38];
        loop.Render(4, 19, samples);
        for (int i = 0; i < 19; i++)
        {
            int frame = 2 + overlap + (4 + i) % (10 - overlap);
            int offset = frame - (12 - overlap);
            long? head = offset >= 0 ? 2 + offset : null;
            Assert.Equal(((long)frame, head), loop.PlayheadsAt(4 + i, false));
            Assert.Equal((head ?? frame, head.HasValue ? (long?)frame : null), loop.PlayheadsAt(4 + i, true));
            double weight = offset < 0 ? 0 : overlap == 1 ? .5 : offset / (double)(overlap - 1);
            weight = weight * midpoint / (weight * midpoint + (1 - weight) * (1 - midpoint));
            float expected = (float)(frame * (1 - weight) + (2 + offset) * weight);
            Assert.Equal(expected, samples[2 * i], 5);
            Assert.Equal(-expected, samples[2 * i + 1], 5);
        }
    }

    [Theory]
    [InlineData(2, 5)] // First frame of the overlapping head.
    [InlineData(3, 6)]
    [InlineData(7, 2)] // Unblended middle.
    [InlineData(11, 6)] // Tail blended with head frame 3.
    public void ExportStartRotatesTheEntireStereoCycle(int marker, int phase)
    {
        using var workspace = new Workspace();
        string path = Path.Combine(workspace.Root, "marker.f32");
        using (var writer = new BinaryWriter(File.Create(path)))
            for (int i = 0; i < 14; i++) { writer.Write((float)i); writer.Write((float)-i); }
        using var source = new PcmSource(path);
        var original = new SoundLoop(source, 2, 13, 3, .8);
        var rotated = new SoundLoop(source, 2, 13, 3, .8, marker);
        Assert.Equal(original.Frames, rotated.Frames);
        Assert.Equal(marker, rotated.SourceFrameAt(0));
        for (int block = 0; block < 20; block += 3)
        {
            var expected = new float[6];
            var actual = new float[6];
            original.Render(phase + block, 3, expected);
            rotated.Render(block, 3, actual);
            Assert.Equal(expected, actual);
            Assert.Equal(block % rotated.Frames, rotated.CursorAt(rotated.SourceFrameAt(block)));
        }
    }

    [Fact]
    public async Task ExportOneCycleInBothFormats()
    {
        using var workspace = new Workspace();
        string path = Path.Combine(workspace.Root, "source.wav");
        AudioTests.WriteWave(path, .5);
        using var audio = new AudioLibrary(Path.Combine(workspace.Root, "cache"), AudioTests.Tools);
        var source = await audio.LoadAsync(path);
        var loop = new SoundLoop(source, 1200, 21000, 600, .8, 6517);
        var expected = new float[loop.Frames * 2];
        loop.Render(0, (int)loop.Frames, expected);
        Assert.Equal(source.Sample(6517, 0), expected[0]);
        foreach (bool ogg in new[] { false, true })
        {
            string output = Path.Combine(workspace.Root, ogg ? "loop.ogg" : "loop.wav");
            await audio.ExportLoopAsync(loop, path, output, ogg, default);
            var decoded = await audio.LoadAsync(output);
            if (ogg)
            {
                // Vorbis records the exact cycle length, but some FFmpeg decoders emit trailing padding.
                using var probe = AudioLibrary.Start(audio.Ffprobe, new[] {
                    "-v", "error", "-select_streams", "a:0", "-show_entries", "stream=duration_ts",
                    "-of", "default=noprint_wrappers=1:nokey=1", output
                });
                string duration = await probe.StandardOutput.ReadToEndAsync();
                await probe.WaitForExitAsync();
                Assert.Equal(0, probe.ExitCode);
                Assert.Equal(loop.Frames.ToString(System.Globalization.CultureInfo.InvariantCulture), duration.Trim());
                Assert.InRange(decoded.Frames, loop.Frames, loop.Frames + 2048);
            }
            else
                Assert.Equal(loop.Frames, decoded.Frames);
            for (int i = 0; i < expected.Length; i++)
                Assert.InRange(Math.Abs(decoded.Sample(i / 2, i % 2) - expected[i]), 0, ogg ? .05f : .000001f);
        }
        await Assert.ThrowsAsync<IOException>(() => audio.ExportLoopAsync(loop, path, path, false, default, true));
    }
}
