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
}
