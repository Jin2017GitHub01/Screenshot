using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.Wave;
using Xunit;
using Xunit.Abstractions;

namespace Screenshot.Tests;

[Collection("L10nAndWpf")]
public sealed class PerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void Benchmark_ScreenCapture_LiveDesktopRegion()
    {
        var bounds = ScreenCapture.VirtualScreenBounds;
        int w = Math.Min(1920, bounds.Width);
        int h = Math.Min(1080, bounds.Height);
        var rect = new Int32Rect(bounds.X, bounds.Y, w, h);

        // Warmup
        _ = ScreenCapture.Capture(rect);

        const int runs = 10;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < runs; i++)
            _ = ScreenCapture.Capture(rect);
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / runs;
        output.WriteLine($"[Perf] ScreenCapture.Capture ({w}x{h}): avg {avgMs:F2} ms over {runs} runs");
        Assert.True(avgMs < 150, $"ScreenCapture.Capture was too slow: {avgMs:F2} ms");
    }

    [Fact]
    public void Benchmark_Crop_1080pAnd4K()
    {
        var bmp1080 = CreateSyntheticBitmap(1920, 1080);
        var bmp4k = CreateSyntheticBitmap(3840, 2160);

        // Warmup
        _ = ScreenCapture.Crop(bmp1080, new Int32Rect(100, 100, 1280, 720));

        const int runs = 10;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < runs; i++)
            _ = ScreenCapture.Crop(bmp1080, new Int32Rect(100, 100, 1280, 720));
        sw.Stop();
        double avg1080 = sw.Elapsed.TotalMilliseconds / runs;

        sw.Restart();
        for (int i = 0; i < runs; i++)
            _ = ScreenCapture.Crop(bmp4k, new Int32Rect(200, 200, 2560, 1440));
        sw.Stop();
        double avg4k = sw.Elapsed.TotalMilliseconds / runs;

        output.WriteLine($"[Perf] ScreenCapture.Crop 1080p->720p: avg {avg1080:F2} ms");
        output.WriteLine($"[Perf] ScreenCapture.Crop 4K->1440p:   avg {avg4k:F2} ms");
        Assert.True(avg1080 < 50, $"1080p crop too slow: {avg1080:F2} ms");
        Assert.True(avg4k < 150, $"4K crop too slow: {avg4k:F2} ms");
    }

    [Fact]
    public void Benchmark_Blur_RedactionBoxAndFull1080p()
    {
        var bmp1080 = CreateSyntheticBitmap(1920, 1080);

        // Warmup
        _ = ScreenCapture.Blur(bmp1080, new Int32Rect(100, 100, 400, 200), radius: 16);

        const int boxRuns = 10;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < boxRuns; i++)
            _ = ScreenCapture.Blur(bmp1080, new Int32Rect(100, 100, 400, 200), radius: 16);
        sw.Stop();
        double avgBox = sw.Elapsed.TotalMilliseconds / boxRuns;

        const int fullRuns = 3;
        sw.Restart();
        for (int i = 0; i < fullRuns; i++)
            _ = ScreenCapture.Blur(bmp1080, new Int32Rect(0, 0, 1920, 1080), radius: 24);
        sw.Stop();
        double avgFull = sw.Elapsed.TotalMilliseconds / fullRuns;

        output.WriteLine($"[Perf] ScreenCapture.Blur (400x200, r=16):   avg {avgBox:F2} ms");
        output.WriteLine($"[Perf] ScreenCapture.Blur (1920x1080, r=24): avg {avgFull:F2} ms");
        Assert.True(avgBox < 40, $"400x200 blur too slow: {avgBox:F2} ms");
        Assert.True(avgFull < 400, $"Full 1080p blur too slow: {avgFull:F2} ms");
    }

    [Fact]
    public void Benchmark_AudioConversionAndPeakMetering_OneSecondOf48kHzStereo()
    {
        var format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        float[] samples = new float[48000 * 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = MathF.Sin(i * 0.01f) * 0.8f;
        byte[] raw = MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();

        // Warmup
        _ = VideoRecorder.ConvertToStereoPcm16(raw, format, 48000, out _);
        _ = AudioRecorder.MeasurePeak(raw, format);

        const int runs = 20;
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < runs; i++)
            _ = VideoRecorder.ConvertToStereoPcm16(raw, format, 48000, out _);
        sw.Stop();
        double avgConvert = sw.Elapsed.TotalMilliseconds / runs;

        sw.Restart();
        for (int i = 0; i < runs; i++)
            _ = AudioRecorder.MeasurePeak(raw, format);
        sw.Stop();
        double avgPeak = sw.Elapsed.TotalMilliseconds / runs;

        output.WriteLine($"[Perf] ConvertToStereoPcm16 (1s @ 48kHz stereo): avg {avgConvert:F2} ms");
        output.WriteLine($"[Perf] AudioRecorder.MeasurePeak (1s @ 48kHz):   avg {avgPeak:F2} ms");
        Assert.True(avgConvert < 30, $"Audio conversion too slow: {avgConvert:F2} ms per 1s audio");
        Assert.True(avgPeak < 15, $"Peak metering too slow: {avgPeak:F2} ms per 1s audio");
    }

    [Fact]
    public void Benchmark_HighDensityAnnotations_EraserAnd1080pExport()
    {
        double avgEraseMs = 0;
        double export1080Ms = 0;
        double avgLangSwitchMs = 0;

        WpfAnnotationTests.RunInSta(() =>
        {
            string tempJson = Path.Combine(Path.GetTempPath(), $"CaptureEverything_Perf_{Guid.NewGuid():N}.json");
            var window = new MainWindow();
            var originalLang = L10n.Current;
            try
            {
                window.UseSavedItemsStore(new SavedItemsStore(tempJson));
                var bmp = CreateSyntheticBitmap(1920, 1080);
                window.SetCurrent(bmp);
                window.AnnotationCanvas.Width = 1920;
                window.AnnotationCanvas.Height = 1080;
                window.AnnotationCanvas.Measure(new Size(1920, 1080));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 1920, 1080));
                window.AnnotationCanvas.UpdateLayout();

                // 1. Create 100 pen strokes x 50 points = 5,000 segments
                for (int s = 0; s < 100; s++)
                {
                    double y = 50 + (s % 50) * 18;
                    var pen = window.CreatePen(new Point(40, y));
                    var pts = (List<Point>)pen.Tag!.GetType().GetField("Points")!.GetValue(pen.Tag)!;
                    for (int p = 1; p < 50; p++)
                        pts.Add(new Point(40 + p * 35, y + (p % 2 == 0 ? 4 : -4)));
                    MainWindow.UpdatePenGeometry(pen);
                }

                // Add a blur box and an arrow as well
                _ = window.CreateBlur(new Rect(100, 100, 300, 150));
                var arrow = window.CreateArrow(new Point(200, 800));
                arrow.Tag!.GetType().GetField("End")!.SetValue(arrow.Tag, new Point(600, 500));
                MainWindow.UpdateArrowGeometry(arrow);

                // 2. Benchmark 100 eraser hit-test sweeps in empty space (worst-case scanning all 5,000 segments)
                const int eraseProbes = 100;
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < eraseProbes; i++)
                    _ = window.EraseAt(new Point(10, 10));
                sw.Stop();
                avgEraseMs = sw.Elapsed.TotalMilliseconds / eraseProbes;

                // 3. Benchmark flattening all 102 annotations onto 1920x1080 output bitmap
                window.AnnotationCanvas.Measure(new Size(1920, 1080));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 1920, 1080));
                window.AnnotationCanvas.UpdateLayout();

                sw.Restart();
                var exported = window.GetOutputImage();
                sw.Stop();
                export1080Ms = sw.Elapsed.TotalMilliseconds;
                Assert.NotNull(exported);
                Assert.Equal(1920, exported!.PixelWidth);

                // 4. Benchmark switching across all 12 languages live
                sw.Restart();
                foreach (var (lang, _, _) in L10n.SupportedLanguages)
                    L10n.SetLanguage(lang);
                sw.Stop();
                avgLangSwitchMs = sw.Elapsed.TotalMilliseconds / L10n.SupportedLanguages.Count;
            }
            finally
            {
                L10n.SetLanguage(originalLang);
                window.DisposeRecorder();
                AudioRecorder.DeleteFileBestEffort(tempJson);
            }
        });

        output.WriteLine($"[Perf] Eraser hit-test (102 annotations / 5,000 segments): avg {avgEraseMs:F3} ms/probe");
        output.WriteLine($"[Perf] GetOutputImage export (1920x1080, 102 annotations): {export1080Ms:F2} ms");
        output.WriteLine($"[Perf] Live UI language switch (12 languages):             avg {avgLangSwitchMs:F2} ms/switch");

        Assert.True(avgEraseMs < 8.0, $"Eraser hit-test exceeded 60fps frame budget: {avgEraseMs:F3} ms");
        Assert.True(export1080Ms < 500.0, $"1080p export too slow: {export1080Ms:F2} ms");
        Assert.True(avgLangSwitchMs < 30.0, $"Language switch too slow: {avgLangSwitchMs:F2} ms");
    }

    private static BitmapSource CreateSyntheticBitmap(int width, int height)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                int i = row + x * 4;
                pixels[i + 0] = (byte)(x & 255);
                pixels[i + 1] = (byte)(y & 255);
                pixels[i + 2] = (byte)((x + y) & 255);
                pixels[i + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }
}
