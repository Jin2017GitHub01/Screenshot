using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Screenshot.Tests;

public sealed class ScreenCaptureTests
{
    internal static string ScreenshotsDir
    {
        get
        {
            // Place inside Screenshot.Tests/TestResults/Screenshots
            string dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestResults", "Screenshots"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    internal static string SavePng(BitmapSource bitmap, string relativePath)
    {
        string path = Path.Combine(ScreenshotsDir, relativePath);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    [Fact]
    public void VirtualScreenBounds_HasPositiveDimensions()
    {
        var bounds = ScreenCapture.VirtualScreenBounds;
        Assert.True(bounds.Width > 0);
        Assert.True(bounds.Height > 0);
    }

    [Fact]
    public void Capture_CapturesLiveScreenRegionAndSavesScreenshot()
    {
        var bounds = ScreenCapture.VirtualScreenBounds;
        int w = Math.Min(400, bounds.Width);
        int h = Math.Min(300, bounds.Height);

        var captured = ScreenCapture.Capture(new Int32Rect(bounds.X, bounds.Y, w, h));
        Assert.Equal(w, captured.PixelWidth);
        Assert.Equal(h, captured.PixelHeight);

        SavePng(captured, "01_live_screen_capture.png");
        Assert.True(File.Exists(Path.Combine(ScreenshotsDir, "01_live_screen_capture.png")));
    }

    [Fact]
    public void Crop_ExtractsExactSubregionAndPreservesPixels()
    {
        const int width = 80;
        const int height = 60;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];

        // Fill top-left quadrant with pure Red (B=0, G=0, R=255) and bottom-right with pure Green (B=0, G=255, R=0)
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = y * stride + x * 4;
                bool right = x >= width / 2;
                bool bottom = y >= height / 2;
                pixels[offset + 0] = (byte)(!right && bottom ? 255 : 0); // Blue
                pixels[offset + 1] = (byte)(right && bottom ? 255 : 0);  // Green
                pixels[offset + 2] = (byte)(!right && !bottom ? 255 : 0); // Red
                pixels[offset + 3] = 255;
            }
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        source.Freeze();

        var cropped = ScreenCapture.Crop(source, new Int32Rect(40, 30, 25, 20));
        Assert.Equal(25, cropped.PixelWidth);
        Assert.Equal(20, cropped.PixelHeight);

        byte[] sample = new byte[4];
        cropped.CopyPixels(new Int32Rect(0, 0, 1, 1), sample, 4, 0);
        Assert.Equal(0, sample[0]);   // B
        Assert.Equal(255, sample[1]); // G
        Assert.Equal(0, sample[2]);   // R
    }

    [Fact]
    public void Blur_SmoothsHighContrastStripesIntoMidtones()
    {
        const int width = 80;
        const int height = 60;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];

        // Alternating 2-pixel vertical black/white stripes
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte v = ((x / 2) % 2 == 0) ? (byte)255 : (byte)0;
                int offset = y * stride + x * 4;
                pixels[offset + 0] = v;
                pixels[offset + 1] = v;
                pixels[offset + 2] = v;
                pixels[offset + 3] = 255;
            }
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        source.Freeze();

        var blurred = ScreenCapture.Blur(source, new Int32Rect(10, 10, 60, 40), radius: 8);
        Assert.Equal(60, blurred.PixelWidth);
        Assert.Equal(40, blurred.PixelHeight);

        byte[] center = new byte[4];
        blurred.CopyPixels(new Int32Rect(30, 20, 1, 1), center, 4, 0);
        // High-contrast 0/255 stripes should blend cleanly to ~127 gray.
        Assert.InRange(center[0], 100, 155);
        Assert.InRange(center[1], 100, 155);
        Assert.InRange(center[2], 100, 155);
    }

    [Fact]
    public void Mosaic_PixelatesRegionIntoUniformBlocks()
    {
        const int width = 64;
        const int height = 64;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];

        // Left half: alternating black/white checkerboard (averages to ~127);
        // Right half: pure bright blue (B=255, G=0, R=0).
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = y * stride + x * 4;
                if (x < 32)
                {
                    byte v = ((x + y) % 2 == 0) ? (byte)255 : (byte)0;
                    pixels[offset + 0] = v;
                    pixels[offset + 1] = v;
                    pixels[offset + 2] = v;
                }
                else
                {
                    pixels[offset + 0] = 255;
                    pixels[offset + 1] = 0;
                    pixels[offset + 2] = 0;
                }
                pixels[offset + 3] = 255;
            }
        }

        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        source.Freeze();

        var mosaic = ScreenCapture.Mosaic(source, new Int32Rect(0, 0, 64, 64), blockSize: 16);
        Assert.Equal(64, mosaic.PixelWidth);
        Assert.Equal(64, mosaic.PixelHeight);

        // Two different pixels inside the first 16x16 block must have the exact same averaged gray color.
        byte[] p0 = new byte[4];
        byte[] p1 = new byte[4];
        mosaic.CopyPixels(new Int32Rect(0, 0, 1, 1), p0, 4, 0);
        mosaic.CopyPixels(new Int32Rect(15, 15, 1, 1), p1, 4, 0);
        Assert.Equal(p0[0], p1[0]);
        Assert.Equal(p0[1], p1[1]);
        Assert.Equal(p0[2], p1[2]);
        Assert.InRange(p0[0], 110, 145);

        // A pixel in the right-half blue block must remain pure blue.
        byte[] blue = new byte[4];
        mosaic.CopyPixels(new Int32Rect(40, 20, 1, 1), blue, 4, 0);
        Assert.Equal(255, blue[0]);
        Assert.Equal(0, blue[1]);
        Assert.Equal(0, blue[2]);
    }
}
