using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace Screenshot.Tests;

public sealed class MediaProcessingTests
{
    [Theory]
    [InlineData(1280, 720, 1280, 720)]
    [InlineData(801, 601, 800, 600)]     // Odd dimensions rounded down to even for H.264
    [InlineData(3840, 2160, 1920, 1080)] // 4K scaled down to 1080p max
    [InlineData(20, 20, 64, 64)]         // Tiny region scaled up to MinVideoDimension (64)
    public void ComputeEncodeSize_EnforcesEvenDimensionsAndBounds(
        int inWidth, int inHeight, int expectedWidth, int expectedHeight)
    {
        var (w, h) = VideoRecorder.ComputeEncodeSize(inWidth, inHeight);
        Assert.Equal(expectedWidth, w);
        Assert.Equal(expectedHeight, h);
        Assert.Equal(0, w % 2);
        Assert.Equal(0, h % 2);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 32767)]
    [InlineData(-1f, -32767)]
    [InlineData(1.8f, 32767)]
    [InlineData(-1.8f, -32768)]
    public void FloatToInt16_ClampsAndScalesCorrectly(float sample, short expected)
    {
        Assert.Equal(expected, VideoRecorder.FloatToInt16(sample));
    }

    [Fact]
    public void ConvertToStereoPcm16_ConvertsFloat32StereoAndMeasuresPeak()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        float[] samples = [0.5f, -0.25f, -0.75f, 0.25f];
        byte[] raw = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();

        byte[]? pcm = VideoRecorder.ConvertToStereoPcm16(raw, format, 48000, out float peak);
        Assert.NotNull(pcm);
        Assert.Equal(8, pcm!.Length); // 2 stereo frames * 4 bytes/frame
        Assert.Equal(0.75f, peak, 3);

        var shorts = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
        Assert.Equal(VideoRecorder.FloatToInt16(0.5f), shorts[0]);
        Assert.Equal(VideoRecorder.FloatToInt16(-0.25f), shorts[1]);
        Assert.Equal(VideoRecorder.FloatToInt16(-0.75f), shorts[2]);
        Assert.Equal(VideoRecorder.FloatToInt16(0.25f), shorts[3]);
    }

    [Fact]
    public void ConvertToStereoPcm16_UpmixesMonoInt16AndResamples()
    {
        var format = new WaveFormat(24000, 16, 1);
        short[] monoSamples = [10000, -10000];
        byte[] raw = MemoryMarshal.AsBytes(monoSamples.AsSpan()).ToArray();

        byte[]? pcm = VideoRecorder.ConvertToStereoPcm16(raw, format, 48000, out float peak);
        Assert.NotNull(pcm);
        Assert.Equal(16, pcm!.Length); // 2 frames @ 24kHz -> 4 stereo frames @ 48kHz (16 bytes)
        Assert.True(peak > 0.3f && peak < 0.31f);

        var shorts = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
        // Mono channels must be duplicated identically to Left and Right
        for (int frame = 0; frame < 4; frame++)
            Assert.Equal(shorts[frame * 2], shorts[frame * 2 + 1]);
    }

    [Fact]
    public void MeasurePeak_CalculatesExpectedPeak_ForFloat32AndInt16()
    {
        var floatFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        float[] floats = [0.1f, -0.6f, 0.4f, 0.2f];
        float floatPeak = AudioRecorder.MeasurePeak(MemoryMarshal.AsBytes(floats.AsSpan()), floatFormat);
        Assert.Equal(0.6f, floatPeak, 3);

        var pcmFormat = new WaveFormat(48000, 16, 2);
        short[] shorts = [0, 16384, -8192, 4096];
        float pcmPeak = AudioRecorder.MeasurePeak(MemoryMarshal.AsBytes(shorts.AsSpan()), pcmFormat);
        Assert.Equal(0.5f, pcmPeak, 3);
    }

    [Fact]
    public void DeleteFileBestEffort_DeletesExistingFileAndIgnoresMissing()
    {
        string temp = Path.Combine(Path.GetTempPath(), $"CaptureEverything_Test_{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temp, "test");
        Assert.True(File.Exists(temp));

        AudioRecorder.DeleteFileBestEffort(temp);
        Assert.False(File.Exists(temp));

        // Calling again or with null should not throw.
        AudioRecorder.DeleteFileBestEffort(temp);
        AudioRecorder.DeleteFileBestEffort(null);
    }
}
