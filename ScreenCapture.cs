using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Screenshot.NativeMethods;

namespace Screenshot;

/// <summary>GDI-based screen capture helpers.</summary>
public static class ScreenCapture
{
    /// <summary>Bounds of the whole virtual desktop (all monitors) in physical pixels.</summary>
    public static Int32Rect VirtualScreenBounds => new(
        GetSystemMetrics(SM_XVIRTUALSCREEN),
        GetSystemMetrics(SM_YVIRTUALSCREEN),
        GetSystemMetrics(SM_CXVIRTUALSCREEN),
        GetSystemMetrics(SM_CYVIRTUALSCREEN));

    /// <summary>Captures the given screen rectangle (physical pixels) into a frozen bitmap.</summary>
    public static BitmapSource Capture(Int32Rect area)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = CreateCompatibleBitmap(screenDc, area.Width, area.Height);
        IntPtr oldObject = SelectObject(memDc, hBitmap);
        try
        {
            if (!BitBlt(memDc, 0, 0, area.Width, area.Height, screenDc, area.X, area.Y, SRCCOPY | CAPTUREBLT))
                throw new InvalidOperationException("BitBlt failed while capturing the screen.");

            SelectObject(memDc, oldObject);

            BitmapSource raw = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

            // Normalize to opaque Bgr32 and materialize so the HBITMAP can be freed safely.
            var result = new WriteableBitmap(new FormatConvertedBitmap(raw, PixelFormats.Bgr32, null, 0));
            result.Freeze();
            return result;
        }
        finally
        {
            SelectObject(memDc, oldObject);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Crops a bitmap to the given pixel rectangle.</summary>
    public static BitmapSource Crop(BitmapSource source, Int32Rect region)
    {
        var cropped = new WriteableBitmap(new CroppedBitmap(source, region));
        cropped.Freeze();
        return cropped;
    }

    /// <summary>
    /// Crops <paramref name="region"/> from <paramref name="source"/> and applies a fast 3-pass
    /// separable box blur (approximating a smooth Gaussian blur) for irreversible redaction.
    /// </summary>
    public static BitmapSource Blur(BitmapSource source, Int32Rect region, int radius)
    {
        int x = Math.Clamp(region.X, 0, Math.Max(0, source.PixelWidth - 1));
        int y = Math.Clamp(region.Y, 0, Math.Max(0, source.PixelHeight - 1));
        int w = Math.Clamp(region.Width, 1, source.PixelWidth - x);
        int h = Math.Clamp(region.Height, 1, source.PixelHeight - y);

        BitmapSource cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
        if (cropped.Format != PixelFormats.Bgr32 && cropped.Format != PixelFormats.Bgra32 && cropped.Format != PixelFormats.Pbgra32)
            cropped = new FormatConvertedBitmap(cropped, PixelFormats.Bgr32, null, 0);

        int stride = w * 4;
        byte[] src = new byte[stride * h];
        cropped.CopyPixels(src, stride, 0);

        int r = Math.Clamp(radius, 1, Math.Max(1, Math.Min(w, h)));
        if (w > 1 || h > 1)
        {
            byte[] tmp = new byte[src.Length];
            byte[] dst = new byte[src.Length];

            // 3 passes of separable box blur closely approximate a smooth Gaussian kernel.
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlurHorizontal(src, tmp, w, h, r);
                BoxBlurVertical(tmp, dst, w, h, r);
                (src, dst) = (dst, src);
            }
        }

        var result = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Bgr32, null, src, stride);
        result.Freeze();
        return result;
    }

    /// <summary>
    /// Crops <paramref name="region"/> from <paramref name="source"/> and applies a pixelate / mosaic
    /// effect by averaging each <paramref name="blockSize"/> × <paramref name="blockSize"/> square tile.
    /// </summary>
    public static BitmapSource Mosaic(BitmapSource source, Int32Rect region, int blockSize)
    {
        int x = Math.Clamp(region.X, 0, Math.Max(0, source.PixelWidth - 1));
        int y = Math.Clamp(region.Y, 0, Math.Max(0, source.PixelHeight - 1));
        int w = Math.Clamp(region.Width, 1, source.PixelWidth - x);
        int h = Math.Clamp(region.Height, 1, source.PixelHeight - y);

        BitmapSource cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
        if (cropped.Format != PixelFormats.Bgr32 && cropped.Format != PixelFormats.Bgra32 && cropped.Format != PixelFormats.Pbgra32)
            cropped = new FormatConvertedBitmap(cropped, PixelFormats.Bgr32, null, 0);

        int stride = w * 4;
        byte[] pixels = new byte[stride * h];
        cropped.CopyPixels(pixels, stride, 0);

        int cell = Math.Clamp(blockSize, 2, Math.Max(2, Math.Max(w, h)));
        for (int by = 0; by < h; by += cell)
        {
            int yEnd = Math.Min(h, by + cell);
            for (int bx = 0; bx < w; bx += cell)
            {
                int xEnd = Math.Min(w, bx + cell);
                long sumB = 0, sumG = 0, sumR = 0;
                int count = 0;

                for (int py = by; py < yEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < xEnd; px++)
                    {
                        int idx = row + px * 4;
                        sumB += pixels[idx + 0];
                        sumG += pixels[idx + 1];
                        sumR += pixels[idx + 2];
                        count++;
                    }
                }

                byte avgB = (byte)(sumB / count);
                byte avgG = (byte)(sumG / count);
                byte avgR = (byte)(sumR / count);

                for (int py = by; py < yEnd; py++)
                {
                    int row = py * stride;
                    for (int px = bx; px < xEnd; px++)
                    {
                        int idx = row + px * 4;
                        pixels[idx + 0] = avgB;
                        pixels[idx + 1] = avgG;
                        pixels[idx + 2] = avgR;
                        pixels[idx + 3] = 255;
                    }
                }
            }
        }

        var result = BitmapSource.Create(w, h, source.DpiX, source.DpiY, PixelFormats.Bgr32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        int stride = w * 4;
        int window = r * 2 + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int sumB = 0, sumG = 0, sumR = 0;
            for (int dx = -r; dx <= r; dx++)
            {
                int idx = row + Math.Clamp(dx, 0, w - 1) * 4;
                sumB += src[idx + 0];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
            }

            for (int x = 0; x < w; x++)
            {
                int outIdx = row + x * 4;
                dst[outIdx + 0] = (byte)(sumB / window);
                dst[outIdx + 1] = (byte)(sumG / window);
                dst[outIdx + 2] = (byte)(sumR / window);
                dst[outIdx + 3] = 255;

                int addIdx = row + Math.Min(w - 1, x + r + 1) * 4;
                int subIdx = row + Math.Max(0, x - r) * 4;
                sumB += src[addIdx + 0] - src[subIdx + 0];
                sumG += src[addIdx + 1] - src[subIdx + 1];
                sumR += src[addIdx + 2] - src[subIdx + 2];
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        int stride = w * 4;
        int window = r * 2 + 1;
        for (int x = 0; x < w; x++)
        {
            int col = x * 4;
            int sumB = 0, sumG = 0, sumR = 0;
            for (int dy = -r; dy <= r; dy++)
            {
                int idx = Math.Clamp(dy, 0, h - 1) * stride + col;
                sumB += src[idx + 0];
                sumG += src[idx + 1];
                sumR += src[idx + 2];
            }

            for (int y = 0; y < h; y++)
            {
                int outIdx = y * stride + col;
                dst[outIdx + 0] = (byte)(sumB / window);
                dst[outIdx + 1] = (byte)(sumG / window);
                dst[outIdx + 2] = (byte)(sumR / window);
                dst[outIdx + 3] = 255;

                int addIdx = Math.Min(h - 1, y + r + 1) * stride + col;
                int subIdx = Math.Max(0, y - r) * stride + col;
                sumB += src[addIdx + 0] - src[subIdx + 0];
                sumG += src[addIdx + 1] - src[subIdx + 1];
                sumR += src[addIdx + 2] - src[subIdx + 2];
            }
        }
    }
}
