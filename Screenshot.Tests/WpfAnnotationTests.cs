using System.Collections.Concurrent;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

namespace Screenshot.Tests;

[Collection("L10nAndWpf")]
public sealed class WpfAnnotationTests
{
    public static IEnumerable<object[]> AllLanguagesMemberData =>
        L10n.SupportedLanguages.Select(item => new object[] { item.Code, item.NativeName });

    [Fact]
    public void ArrowPenHighlightBlurAndEraserSizes_ScaleMonotonically()
    {
        double prevArrow = 0;
        double prevPen = 0;
        double prevHighlight = 0;
        int prevBlur = 0;
        int prevMosaic = 0;
        double prevEraser = 0;
        for (int i = 0; i <= 10; i++)
        {
            double arrow = MainWindow.ArrowThickness(i);
            double pen = MainWindow.PenThickness(i);
            double highlight = MainWindow.HighlightThickness(i);
            int blur = MainWindow.BlurRadius(i);
            int mosaic = MainWindow.MosaicBlockSize(i);
            double eraser = MainWindow.EraserRadius(i);
            Assert.True(arrow >= prevArrow);
            Assert.True(pen >= prevPen);
            Assert.True(highlight >= prevHighlight);
            Assert.True(blur >= prevBlur);
            Assert.True(mosaic >= prevMosaic);
            Assert.True(eraser >= prevEraser);
            Assert.True(highlight > pen);
            prevArrow = arrow;
            prevPen = pen;
            prevHighlight = highlight;
            prevBlur = blur;
            prevMosaic = mosaic;
            prevEraser = eraser;
        }
    }

    [Fact]
    public void BlurAnnotation_BlursRegionAndSupportsSelectDeleteAndUndo()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                // High-contrast checkerboard so blurred region visibly differs from crisp original tiles
                int w = 200, h = 120, stride = w * 4;
                byte[] pixels = new byte[stride * h];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        byte v = ((x / 4) % 2 == 0) ? (byte)255 : (byte)0;
                        int idx = y * stride + x * 4;
                        pixels[idx + 0] = v;
                        pixels[idx + 1] = v;
                        pixels[idx + 2] = v;
                        pixels[idx + 3] = 255;
                    }
                }
                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
                bmp.Freeze();

                window.SetCurrent(bmp);
                window.AnnotationCanvas.Width = w;
                window.AnnotationCanvas.Height = h;
                window.AnnotationCanvas.Measure(new Size(w, h));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, w, h));
                window.AnnotationCanvas.UpdateLayout();

                var blur = window.CreateBlur(new Rect(40, 20, 120, 80));
                Assert.Single(window.AnnotationCanvas.Children);

                window.AnnotationCanvas.Measure(new Size(w, h));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, w, h));
                window.AnnotationCanvas.UpdateLayout();

                var output = window.GetOutputImage();
                Assert.NotNull(output);

                // Inside blurred region (100, 60) should be mid-gray instead of pure 0 or 255
                byte[] center = ReadPixel(output!, 100, 60);
                Assert.InRange(center[0], 90, 165);

                // Outside blurred region (1, 1) should stay pure white (255)
                byte[] corner = ReadPixel(output!, 1, 1);
                Assert.Equal(255, corner[0]);

                // Erase & Undo should remove and restore the blur box cleanly
                Assert.Equal(1, window.EraseAt(new Point(100, 60)));
                Assert.Empty(window.AnnotationCanvas.Children);
                window.UndoLastAnnotation();
                Assert.Single(window.AnnotationCanvas.Children);

                // Select & Delete should remove the blur box
                window.SelectBlur(blur);
                Assert.True(window.DeleteSelectedOrLastAnnotation());
                Assert.Empty(window.AnnotationCanvas.Children);
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void SavedItemsPanel_DisplaysSavedScreenshotVideoAndAudio_AndSavesSnapshot()
    {
        RunInSta(() =>
        {
            string tempJson = Path.Combine(Path.GetTempPath(), $"CaptureEverything_UiSaved_{Guid.NewGuid():N}.json");
            var window = new MainWindow();
            try
            {
                window.UseSavedItemsStore(new SavedItemsStore(tempJson));
                Assert.Equal(Visibility.Collapsed, window.SavedItemsPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, window.SavedCountBadge.Visibility);

                window.RecordSavedItem(@"C:\Users\Demo\Pictures\Screenshots\Screenshot_20261207_204101.png",
                    SavedItemKind.Screenshot, "1280 × 720 px");
                window.RecordSavedItem(@"C:\Users\Demo\Videos\Captures\Video_20261207_204130.mp4",
                    SavedItemKind.Video, "1920 × 1080 px  •  0:24");
                window.RecordSavedItem(@"C:\Users\Demo\Music\Recordings\Recording_20261207_204200.mp3",
                    SavedItemKind.Audio, "1:05");

                Assert.Equal(Visibility.Visible, window.SavedItemsPanel.Visibility);
                Assert.Equal(Visibility.Visible, window.SavedCountBadge.Visibility);
                Assert.Equal("3", window.SavedCountText.Text);
                Assert.Equal(3, window.SavedItemsList.Children.Count);

                var snap = RenderWindowContentToBitmap(window, 980, 620);
                ScreenCaptureTests.SavePng(snap, "00_saved_items_panel.png");
                Assert.True(File.Exists(Path.Combine(ScreenCaptureTests.ScreenshotsDir, "00_saved_items_panel.png")));

                window.SetSavedItemsPanelOpen(false);
                Assert.Equal(Visibility.Collapsed, window.SavedItemsPanel.Visibility);
            }
            finally
            {
                window.DisposeRecorder();
                AudioRecorder.DeleteFileBestEffort(tempJson);
            }
        });
    }

    [Fact]
    public void Eraser_ErasesTouchedAnnotationsAndSupportsUndo()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                var bitmap = CreateSolidBitmap(300, 200, Colors.White);
                window.SetCurrent(bitmap);
                window.AnnotationCanvas.Width = 300;
                window.AnnotationCanvas.Height = 200;
                window.AnnotationCanvas.Measure(new Size(300, 200));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 300, 200));
                window.AnnotationCanvas.UpdateLayout();

                // Add a pen stroke at y = 40 and a highlight stroke at y = 140
                var pen = window.CreatePen(new Point(20, 40));
                var penPoints = (List<Point>)pen.Tag!.GetType().GetField("Points")!.GetValue(pen.Tag)!;
                penPoints.Add(new Point(200, 40));
                MainWindow.UpdatePenGeometry(pen);

                var highlight = window.CreateHighlight(new Point(20, 140));
                var hlPoints = (List<Point>)highlight.Tag!.GetType().GetField("Points")!.GetValue(highlight.Tag)!;
                hlPoints.Add(new Point(200, 140));
                MainWindow.UpdateHighlightGeometry(highlight);

                Assert.Equal(2, window.AnnotationCanvas.Children.Count);

                // Erasing in empty space (y = 95) removes nothing.
                Assert.Equal(0, window.EraseAt(new Point(100, 95)));
                Assert.Equal(2, window.AnnotationCanvas.Children.Count);

                // Erasing on the pen stroke (y = 40) removes only the pen stroke.
                Assert.Equal(1, window.EraseAt(new Point(100, 40)));
                Assert.Single(window.AnnotationCanvas.Children);
                Assert.Contains(highlight, window.AnnotationCanvas.Children.Cast<UIElement>());

                // Undo restores the erased pen stroke.
                window.UndoLastAnnotation();
                Assert.Equal(2, window.AnnotationCanvas.Children.Count);
                Assert.Contains(pen, window.AnnotationCanvas.Children.Cast<UIElement>());
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void CanvasAnnotations_AddSelectDeleteAndUndo_WorkInStaThread()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                var bitmap = CreateSolidBitmap(200, 120, Colors.White);
                window.SetCurrent(bitmap);

                var arrow = window.CreateArrow(new Point(20, 20));
                var pen = window.CreatePen(new Point(30, 40));
                var highlight = window.CreateHighlight(new Point(40, 60));
                Assert.Equal(3, window.AnnotationCanvas.Children.Count);

                // Select and delete the highlight individually.
                window.SelectHighlight(highlight);
                Assert.True(window.DeleteSelectedOrLastAnnotation());
                Assert.Equal(2, window.AnnotationCanvas.Children.Count);
                Assert.Contains(arrow, window.AnnotationCanvas.Children.Cast<UIElement>());
                Assert.Contains(pen, window.AnnotationCanvas.Children.Cast<UIElement>());

                // Select and delete the pen stroke individually.
                window.SelectPen(pen);
                Assert.True(window.DeleteSelectedOrLastAnnotation());
                Assert.Single(window.AnnotationCanvas.Children);
                Assert.Contains(arrow, window.AnnotationCanvas.Children.Cast<UIElement>());

                // Undo removes the remaining arrow.
                window.UndoLastAnnotation();
                Assert.Empty(window.AnnotationCanvas.Children);
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void GetOutputImage_BurnsPenStrokeIntoBitmapPixels()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                var bitmap = CreateSolidBitmap(200, 120, Colors.White);
                window.SetCurrent(bitmap);

                window.AnnotationCanvas.Width = 200;
                window.AnnotationCanvas.Height = 120;
                window.AnnotationCanvas.Measure(new Size(200, 120));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 200, 120));
                window.AnnotationCanvas.UpdateLayout();

                // Draw a solid horizontal pen stroke across the center (y = 60).
                var pen = window.CreatePen(new Point(20, 60));
                var tag = pen.Tag!;
                var points = (List<Point>)tag.GetType().GetField("Points")!.GetValue(tag)!;
                points.Add(new Point(180, 60));
                MainWindow.UpdatePenGeometry(pen);

                window.AnnotationCanvas.Measure(new Size(200, 120));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 200, 120));
                window.AnnotationCanvas.UpdateLayout();

                var output = window.GetOutputImage();
                Assert.NotNull(output);
                Assert.Equal(200, output!.PixelWidth);
                Assert.Equal(120, output.PixelHeight);

                byte[] corner = ReadPixel(output, 5, 5);
                Assert.Equal(255, corner[0]);
                Assert.Equal(255, corner[1]);
                Assert.Equal(255, corner[2]);

                byte[] center = ReadPixel(output, 100, 60);
                Assert.True(center[0] < 200 || center[1] < 200 || center[2] < 200,
                    $"Expected pen stroke pixel to differ strongly from white, got B={center[0]}, G={center[1]}, R={center[2]}.");
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void GetOutputImage_BurnsHighlightIntoBitmapPixels()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                var bitmap = CreateSolidBitmap(200, 120, Colors.White);
                window.SetCurrent(bitmap);

                window.AnnotationCanvas.Width = 200;
                window.AnnotationCanvas.Height = 120;
                window.AnnotationCanvas.Measure(new Size(200, 120));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 200, 120));
                window.AnnotationCanvas.UpdateLayout();

                // Draw a horizontal highlight stroke across the center (y = 60).
                var highlight = window.CreateHighlight(new Point(20, 60));
                var tag = highlight.Tag!;
                var pointsField = tag.GetType().GetField("Points")!;
                var points = (List<Point>)pointsField.GetValue(tag)!;
                points.Add(new Point(180, 60));
                MainWindow.UpdateHighlightGeometry(highlight);

                window.AnnotationCanvas.Measure(new Size(200, 120));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 200, 120));
                window.AnnotationCanvas.UpdateLayout();

                var output = window.GetOutputImage();
                Assert.NotNull(output);
                Assert.Equal(200, output!.PixelWidth);
                Assert.Equal(120, output.PixelHeight);

                // Corner pixel (5, 5) should still be untouched white (B=255, G=255, R=255).
                byte[] corner = ReadPixel(output, 5, 5);
                Assert.Equal(255, corner[0]);
                Assert.Equal(255, corner[1]);
                Assert.Equal(255, corner[2]);

                // Center pixel (100, 60) should be blended with the highlight color (not pure white).
                byte[] center = ReadPixel(output, 100, 60);
                Assert.True(center[0] < 240 || center[1] < 240 || center[2] < 240,
                    $"Expected highlighted center pixel to differ from white, got B={center[0]}, G={center[1]}, R={center[2]}.");

                ScreenCaptureTests.SavePng(output, "00_exported_annotated_image.png");
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void CreateMosaic_PixelatesSelectedRegionAndSupportsEraseUndo()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                // High-contrast 2px vertical black/white stripes
                const int width = 160;
                const int height = 100;
                int stride = width * 4;
                byte[] pixels = new byte[stride * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte v = ((x / 2) % 2 == 0) ? (byte)255 : (byte)0;
                        int i = y * stride + x * 4;
                        pixels[i + 0] = v;
                        pixels[i + 1] = v;
                        pixels[i + 2] = v;
                        pixels[i + 3] = 255;
                    }
                }
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
                bitmap.Freeze();

                window.SetCurrent(bitmap);
                window.AnnotationCanvas.Width = width;
                window.AnnotationCanvas.Height = height;
                window.AnnotationCanvas.Measure(new Size(width, height));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, width, height));
                window.AnnotationCanvas.UpdateLayout();

                var mosaic = window.CreateMosaic(new Rect(30, 20, 100, 60));
                Assert.Single(window.AnnotationCanvas.Children);

                window.AnnotationCanvas.Measure(new Size(width, height));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, width, height));
                window.AnnotationCanvas.UpdateLayout();

                var output = window.GetOutputImage();
                Assert.NotNull(output);

                // Outside mosaic: pure stripe value (0 or 255)
                byte[] outside = ReadPixel(output!, 4, 4);
                Assert.True(outside[0] == 0 || outside[0] == 255);

                // Inside mosaic: averaged gray midtone across block
                byte[] inside = ReadPixel(output, 80, 50);
                Assert.InRange(inside[0], 100, 155);
                Assert.InRange(inside[1], 100, 155);
                Assert.InRange(inside[2], 100, 155);

                // Erase and Undo restore the mosaic element
                Assert.Equal(1, window.EraseAt(new Point(80, 50)));
                Assert.Empty(window.AnnotationCanvas.Children);
                window.UndoLastAnnotation();
                Assert.Contains(mosaic, window.AnnotationCanvas.Children.Cast<UIElement>());
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void BlurAndMosaicStrengthSlider_ShowsContextuallyAndUpdatesLive()
    {
        RunInSta(() =>
        {
            var window = new MainWindow();
            try
            {
                // Left half white, right half black so mosaic block sizes visibly alter boundary block averages.
                const int width = 200;
                const int height = 120;
                int stride = width * 4;
                byte[] pixels = new byte[stride * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte v = (x % 16 < 8) ? (byte)255 : (byte)0;
                        int i = y * stride + x * 4;
                        pixels[i + 0] = v;
                        pixels[i + 1] = v;
                        pixels[i + 2] = v;
                        pixels[i + 3] = 255;
                    }
                }
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
                bitmap.Freeze();

                window.SetCurrent(bitmap);
                window.AnnotationCanvas.Width = width;
                window.AnnotationCanvas.Height = height;
                window.AnnotationCanvas.Measure(new Size(width, height));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, width, height));
                window.AnnotationCanvas.UpdateLayout();

                // Default state: color/size controls visible, strength slider collapsed
                Assert.Equal(Visibility.Visible, window.StyleControlsPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, window.StrengthControlsPanel.Visibility);

                // Selecting a mosaic annotation reveals the strength slider
                var mosaic = window.CreateMosaic(new Rect(16, 16, 160, 80));
                window.SelectBlur(mosaic);
                Assert.Equal(Visibility.Collapsed, window.StyleControlsPanel.Visibility);
                Assert.Equal(Visibility.Visible, window.StrengthControlsPanel.Visibility);
                Assert.Equal(5, (int)window.StrengthSlider.Value);
                Assert.Equal("5", window.StrengthValueText.Text);

                // Adjust mosaic strength to 1 (4px blocks: stays pure 0 or 255 inside 8px stripes)
                window.SetRedactionStrength(1);
                Assert.Equal(1, (int)window.StrengthSlider.Value);
                Assert.Equal("1", window.StrengthValueText.Text);
                var imgLow = (Image)mosaic.Child;
                byte[] lowSample = ReadPixel((BitmapSource)imgLow.Source, 2, 10);
                Assert.Equal(255, lowSample[0]);

                // Adjust mosaic strength to 10 (44px blocks: averages multiple stripes into mid-gray)
                window.SetRedactionStrength(10);
                Assert.Equal(10, (int)window.StrengthSlider.Value);
                Assert.Equal("10", window.StrengthValueText.Text);
                var imgHigh = (Image)mosaic.Child;
                byte[] highSample = ReadPixel((BitmapSource)imgHigh.Source, 2, 10);
                Assert.InRange(highSample[0], 95, 165);

                // Capture visual check screenshot with strength slider visible
                var snap = RenderWindowContentToBitmap(window, 980, 620);
                ScreenCaptureTests.SavePng(snap, "02_mosaic_strength_slider.png");

                // Selecting a blur annotation switches slider to blur's own strength (independent of mosaic's 10)
                var blur = window.CreateBlur(new Rect(20, 20, 80, 50));
                window.SelectBlur(blur);
                Assert.Equal(5, (int)window.StrengthSlider.Value);
                window.SetRedactionStrength(8);
                Assert.Equal(8, (int)window.StrengthSlider.Value);

                // Switching back to mosaic still remembers level 10
                window.SelectBlur(mosaic);
                Assert.Equal(10, (int)window.StrengthSlider.Value);

                // Deselecting restores color/size controls
                window.SelectBlur(null);
                Assert.Equal(Visibility.Visible, window.StyleControlsPanel.Visibility);
                Assert.Equal(Visibility.Collapsed, window.StrengthControlsPanel.Visibility);
            }
            finally
            {
                window.DisposeRecorder();
            }
        });
    }

    [Fact]
    public void SettingsWindow_UpdateUiReflectsStatesAndMainWindowBadgeToggles()
    {
        RunInSta(() =>
        {
            var main = new MainWindow();
            var settings = new SettingsWindow();
            try
            {
                Assert.Equal(Visibility.Collapsed, main.UpdateBadgeDot.Visibility);
                main.SetUpdateAvailable(true);
                Assert.Equal(Visibility.Visible, main.UpdateBadgeDot.Visibility);
                Assert.Equal(L10n.MainUpdateAvailableTip, main.SettingButton.ToolTip);

                settings.ApplyUpdateResultForUi(new UpdateCheckResult(UpdateState.UpToDate, new Version(1, 6, 0)));
                Assert.Equal(L10n.SettingsUpdateUpToDate, settings.UpdateStatusText.Text);
                Assert.Equal(L10n.SettingsCheckUpdateButton, settings.UpdateActionButtonText.Text);

                settings.ApplyUpdateResultForUi(new UpdateCheckResult(UpdateState.UpdateAvailable, new Version(1, 6, 0), new Version(1, 7, 0)));
                Assert.Equal(L10n.SettingsUpdateAvailableVersion("v1.7.0"), settings.UpdateStatusText.Text);
                Assert.Equal(L10n.SettingsUpdateNowButton, settings.UpdateActionButtonText.Text);

                settings.ApplyUpdateResultForUi(new UpdateCheckResult(UpdateState.StoreCheckRequired, new Version(1, 6, 0)));
                Assert.Equal(L10n.SettingsUpdateStoreHint, settings.UpdateStatusText.Text);
                Assert.Equal(L10n.SettingsOpenStoreButton, settings.UpdateActionButtonText.Text);

                main.SetUpdateAvailable(false);
                Assert.Equal(Visibility.Collapsed, main.UpdateBadgeDot.Visibility);
            }
            finally
            {
                settings.Close();
                main.DisposeRecorder();
            }
        });
    }

    [Theory]
    [MemberData(nameof(AllLanguagesMemberData))]
    public void LanguageUiAndScreenshots_VerifyAllLabelsAndCaptureScreenshots_ForLanguage(
        string code, string nativeName)
    {
        RunInSta(() =>
        {
            var original = L10n.Current;
            var targetLang = L10n.SupportedLanguages.First(x => x.Code == code).Language;
            var window = new MainWindow();
            try
            {
                L10n.SetLanguage(targetLang);

                // 1. Verify MainWindow localized labels and RTL flow direction match L10n for this language
                var expectedFlow = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                Assert.Equal(expectedFlow, window.FlowDirection);
                Assert.Equal(FlowDirection.LeftToRight, window.PreviewHost.FlowDirection);
                Assert.Equal(L10n.AppSubtitle, window.SubtitleText.Text);
                Assert.Equal(UpdateManager.FormatVersion(UpdateManager.CurrentVersion), window.AppVersionText.Text);
                Assert.Equal(L10n.NewCapture, window.CaptureLabel.Text);
                Assert.Equal(L10n.RecordAudio, window.RecordLabel.Text);
                Assert.Equal(L10n.RecordVideo, window.VideoLabel.Text);
                Assert.Equal(L10n.EmptyTitle, window.EmptyTitleText.Text);
                Assert.Equal(L10n.ToolText, window.TextToolLabel.Text);
                Assert.Equal(L10n.ToolArrow, window.ArrowToolLabel.Text);
                Assert.Equal(L10n.ToolPen, window.PenToolLabel.Text);
                Assert.Equal(L10n.ToolHighlight, window.HighlightToolLabel.Text);
                Assert.Equal(L10n.ToolBlur, window.BlurToolLabel.Text);
                Assert.Equal(L10n.ToolMosaic, window.MosaicToolLabel.Text);
                Assert.Equal(L10n.ToolStrengthLabel, window.StrengthLabel.Text);
                Assert.Equal(L10n.ToolEraser, window.EraserToolLabel.Text);
                Assert.Equal(L10n.ToolCrop, window.CropToolLabel.Text);
                Assert.Equal(L10n.Copy, window.CopyLabel.Text);
                Assert.Equal(L10n.SaveAs, window.SaveLabel.Text);
                Assert.Equal(L10n.SavedItemsTitle, window.SavedItemsTitleText.Text);

                // 2. Capture screenshot of MainWindow in Empty state for this language
                string emptyFile = Path.Combine(code, "1_main_empty.png");
                var emptySnap = RenderWindowContentToBitmap(window, 980, 620);
                ScreenCaptureTests.SavePng(emptySnap, emptyFile);

                // 3. Load sample capture, add Highlight, Arrow, Pen, and localized Text label, then capture MainWindow screenshot
                var sampleBmp = CreateCheckerGradientBitmap(640, 360);
                window.SetCurrent(sampleBmp);
                window.AnnotationCanvas.Width = 640;
                window.AnnotationCanvas.Height = 360;
                window.AnnotationCanvas.Measure(new Size(640, 360));
                window.AnnotationCanvas.Arrange(new Rect(0, 0, 640, 360));
                window.AnnotationCanvas.UpdateLayout();

                var highlight = window.CreateHighlight(new Point(80, 140));
                var hTag = highlight.Tag!;
                hTag.GetType().GetField("Color")!.SetValue(hTag, Color.FromRgb(0xFA, 0xCC, 0x15));
                highlight.Stroke = new SolidColorBrush(Color.FromRgb(0xFA, 0xCC, 0x15));
                var points = (List<Point>)hTag.GetType().GetField("Points")!.GetValue(hTag)!;
                points.Add(new Point(480, 140));
                MainWindow.UpdateHighlightGeometry(highlight);

                var arrow = window.CreateArrow(new Point(130, 265));
                var aTag = arrow.Tag!;
                aTag.GetType().GetField("End")!.SetValue(aTag, new Point(350, 170));
                MainWindow.UpdateArrowGeometry(arrow);

                var pen = window.CreatePen(new Point(410, 250));
                var pTag = pen.Tag!;
                pTag.GetType().GetField("Color")!.SetValue(pTag, Color.FromRgb(0x3B, 0x82, 0xF6));
                pen.Stroke = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
                var pPoints = (List<Point>)pTag.GetType().GetField("Points")!.GetValue(pTag)!;
                pPoints.Add(new Point(445, 220));
                pPoints.Add(new Point(485, 260));
                pPoints.Add(new Point(530, 215));
                pPoints.Add(new Point(570, 245));
                MainWindow.UpdatePenGeometry(pen);

                var textLabel = new TextBlock
                {
                    Text = $"{nativeName} ({code}) – {L10n.AppSubtitle}",
                    FontSize = 22,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B))
                };
                Canvas.SetLeft(textLabel, 88);
                Canvas.SetTop(textLabel, 124);
                window.AnnotationCanvas.Children.Add(textLabel);

                string annotatedFile = Path.Combine(code, "2_main_annotated.png");
                var annotatedSnap = RenderWindowContentToBitmap(window, 980, 620);
                ScreenCaptureTests.SavePng(annotatedSnap, annotatedFile);

                // 4. Verify SettingsWindow localized labels and capture SettingsWindow screenshot for this language
                var settings = new SettingsWindow();
                Assert.Equal(L10n.SettingsTitle, settings.Title);
                Assert.Equal(L10n.SettingsTitle, settings.HeaderTitle.Text);
                Assert.Equal(L10n.SettingsShortcutHeader, settings.ShortcutHeaderText.Text);
                Assert.Equal(L10n.SettingsPrintScreenLabel, settings.PrintScreenLabelText.Text);
                Assert.Equal(L10n.SettingsStartupHeader, settings.StartupHeaderText.Text);
                Assert.Equal(L10n.SettingsStartupLabel, settings.StartupLabelText.Text);
                Assert.Equal(L10n.SettingsTrayHeader, settings.TrayHeaderText.Text);
                Assert.Equal(L10n.SettingsOpenTaskbarSettings, settings.OpenTaskbarSettingsButtonText.Text);
                Assert.Equal(L10n.SettingsLanguageHeader, settings.LangHeaderText.Text);
                Assert.Equal(L10n.SettingsUpdateHeader, settings.UpdateHeaderText.Text);
                Assert.Equal(L10n.SettingsCheckUpdateButton, settings.UpdateActionButtonText.Text);
                Assert.Equal(
                    L10n.SettingsCurrentVersion(UpdateManager.FormatVersion(UpdateManager.CurrentVersion)),
                    settings.VersionBadgeText.Text);
                Assert.Equal(L10n.SettingsClose, settings.CloseButton.Content);

                string settingsFile = Path.Combine(code, "3_settings.png");
                var settingsSnap = RenderWindowContentToBitmap(settings, 460, 780);
                ScreenCaptureTests.SavePng(settingsSnap, settingsFile);
                settings.Close();

                // 5. Verify TrayIcon context menu localized items and capture System Tray menu screenshot
                using var tray = new TrayIcon();
                Assert.Equal(L10n.TrayCaptureScreen, tray.ContextMenu.Items[0].Text);
                Assert.Equal(L10n.TrayCaptureAudio, tray.ContextMenu.Items[1].Text);
                Assert.Equal(L10n.TrayCaptureVideo, tray.ContextMenu.Items[2].Text);
                Assert.Equal(L10n.TrayOpen, tray.ContextMenu.Items[3].Text);
                Assert.Equal(L10n.TraySetting, tray.ContextMenu.Items[4].Text);
                Assert.Equal(L10n.TrayExit, tray.ContextMenu.Items[6].Text);

                string trayFile = Path.Combine(code, "4_tray_menu.png");
                var traySnap = RenderTrayMenuSnapshot(tray);
                ScreenCaptureTests.SavePng(traySnap, trayFile);

                Assert.True(File.Exists(Path.Combine(ScreenCaptureTests.ScreenshotsDir, emptyFile)));
                Assert.True(File.Exists(Path.Combine(ScreenCaptureTests.ScreenshotsDir, annotatedFile)));
                Assert.True(File.Exists(Path.Combine(ScreenCaptureTests.ScreenshotsDir, settingsFile)));
                Assert.True(File.Exists(Path.Combine(ScreenCaptureTests.ScreenshotsDir, trayFile)));
            }
            finally
            {
                L10n.SetLanguage(original);
                window.DisposeRecorder();
            }
        });
    }

    private static BitmapSource RenderWindowContentToBitmap(Window window, int width, int height)
    {
        var element = (FrameworkElement)window.Content;
        window.Content = null;
        try
        {
            var host = new Border
            {
                Width = width,
                Height = height,
                FlowDirection = window.FlowDirection,
                Background = (Brush)Application.Current.FindResource("BgBrush"),
                Child = element
            };
            System.Windows.Documents.TextElement.SetForeground(host, (Brush)Application.Current.FindResource("TextBrush"));
            host.Measure(new Size(width, height));
            host.Arrange(new Rect(0, 0, width, height));
            host.UpdateLayout();

            var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            host.Child = null;
            rtb.Freeze();
            return rtb;
        }
        finally
        {
            window.Content = element;
        }
    }

    private static BitmapSource RenderTrayMenuSnapshot(TrayIcon tray)
    {
        const int snapW = 320;
        const int snapH = 240;

        // Capture the real bottom-right system tray area of the primary monitor as the backdrop.
        int screenW = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN);
        int screenH = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSCREEN);
        int grabX = Math.Max(0, screenW - snapW);
        int grabY = Math.Max(0, screenH - snapH);
        var backdrop = ScreenCapture.Capture(new Int32Rect(grabX, grabY, Math.Min(snapW, screenW), Math.Min(snapH, screenH)));

        // Build a visual matching the WinForms ContextMenuStrip popped up above the system tray.
        var menuStack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        for (int i = 0; i < tray.ContextMenu.Items.Count; i++)
        {
            var item = tray.ContextMenu.Items[i];
            if (item is System.Windows.Forms.ToolStripSeparator)
            {
                menuStack.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(30, 4, 4, 4),
                    Background = new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD4))
                });
            }
            else
            {
                menuStack.Children.Add(new TextBlock
                {
                    Text = item.Text,
                    FontSize = 12.5,
                    FontWeight = i == 0 ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = Brushes.Black,
                    Margin = new Thickness(32, 5, 24, 5)
                });
            }
        }

        var menuGrid = new Grid();
        // Left icon gutter matching standard Windows context menu strip
        menuGrid.Children.Add(new Border
        {
            Width = 26,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0))
        });
        menuGrid.Children.Add(menuStack);

        var menuPopup = new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0)),
            BorderThickness = new Thickness(1),
            MinWidth = 165,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(78, 0, 0, 46),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 2,
                Opacity = 0.4,
                Color = Colors.Black
            },
            Child = menuGrid
        };

        var root = new Grid { Width = snapW, Height = snapH };
        root.Children.Add(new Image { Source = backdrop, Stretch = Stretch.Fill });
        root.Children.Add(menuPopup);

        root.Measure(new Size(snapW, snapH));
        root.Arrange(new Rect(0, 0, snapW, snapH));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap(snapW, snapH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }

    private static BitmapSource CreateCheckerGradientBitmap(int width, int height)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * stride + x * 4;
                bool darkTile = ((x / 32) + (y / 32)) % 2 == 0;
                byte baseVal = darkTile ? (byte)235 : (byte)250;
                pixels[i + 0] = baseVal;
                pixels[i + 1] = baseVal;
                pixels[i + 2] = baseVal;
                pixels[i + 3] = 255;
            }
        }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource CreateSolidBitmap(int width, int height, Color color)
    {
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i + 0] = color.B;
            pixels[i + 1] = color.G;
            pixels[i + 2] = color.R;
            pixels[i + 3] = 255;
        }
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        bmp.Freeze();
        return bmp;
    }

    private static byte[] ReadPixel(BitmapSource bitmap, int x, int y)
    {
        byte[] pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return pixel;
    }

    private static readonly BlockingCollection<(Action Work, TaskCompletionSource Done)> StaQueue = new();
    private static readonly Thread PersistentStaThread = StartPersistentStaThread();

    private static Thread StartPersistentStaThread()
    {
        var thread = new Thread(() =>
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();

            foreach (var (work, done) in StaQueue.GetConsumingEnumerable())
            {
                try
                {
                    work();
                    done.SetResult();
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            }
        })
        {
            IsBackground = true,
            Name = "WpfTestStaThread"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    internal static void RunInSta(Action action)
    {
        _ = PersistentStaThread;
        var done = new TaskCompletionSource();
        StaQueue.Add((action, done));
        done.Task.GetAwaiter().GetResult();
    }
}
