using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Shapes = System.Windows.Shapes;

namespace Screenshot;

public partial class MainWindow : Window
{
    private BitmapSource? _current;
    private bool _capturing;
    private SettingsWindow? _settingsWindow;
    private SavedItemsStore _savedItems = new();

    public MainWindow()
    {
        InitializeComponent();
        AppVersionText.Text = UpdateManager.FormatVersion(UpdateManager.CurrentVersion);
        SourceInitialized += (_, _) => NativeMethods.ApplyDarkTitleBar(this);
        DpiChanged += (_, _) => UpdatePreviewSize();
        InitAnnotationTools();
        InitRecording();
        RefreshSavedItemsUi();
        ApplyLanguage();
        L10n.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => L10n.LanguageChanged -= OnLanguageChanged;
    }

    internal SavedItemsStore SavedItems => _savedItems;

    internal void UseSavedItemsStore(SavedItemsStore store)
    {
        _savedItems = store;
        RefreshSavedItemsUi();
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => ApplyLanguage();

    private bool _updateAvailable;

    internal void SetUpdateAvailable(bool available)
    {
        _updateAvailable = available;
        UpdateBadgeDot.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        SettingButton.ToolTip = available ? L10n.MainUpdateAvailableTip : L10n.SettingsTitle;
    }

    private void SettingButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    internal void OpenSettings()
    {
        if (_settingsWindow is { IsLoaded: true })
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow { Icon = Icon };
        if (IsVisible && WindowState != WindowState.Minimized)
        {
            _settingsWindow.Owner = this;
            _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplyLanguage()
    {
        FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        SubtitleText.Text = L10n.AppSubtitle;
        CaptureLabel.Text = L10n.NewCapture;
        CaptureButton.ToolTip = L10n.NewCaptureTip;
        SavedItemsButton.ToolTip = L10n.SavedItemsButtonTip;
        SavedItemsTitleText.Text = L10n.SavedItemsTitle;
        SavedItemsEmptyText.Text = L10n.SavedItemsEmpty;
        ClearSavedItemsButton.Content = L10n.SavedItemsClear;
        SettingButton.ToolTip = _updateAvailable ? L10n.MainUpdateAvailableTip : L10n.SettingsTitle;

        RecordButton.ToolTip = _recorder.IsRecording ? L10n.StopAudioTip : L10n.RecordAudioTip;
        RecordLabel.Text = _recorder.IsRecording
            ? $"{L10n.StopPrefix}  {FormatDuration(_recorder.Elapsed)}"
            : L10n.RecordAudio;

        VideoButton.ToolTip = _videoRecorder.IsRecording ? L10n.StopVideoTip : L10n.RecordVideoTip;
        VideoLabel.Text = _videoRecorder.IsRecording
            ? $"{L10n.StopPrefix}  {FormatDuration(_videoRecorder.Elapsed)}"
            : L10n.RecordVideo;

        EmptyTitleText.Text = L10n.EmptyTitle;
        EmptyClickRun.Text = L10n.EmptyPrefix;
        EmptyCaptureRun.Text = L10n.NewCapture;
        EmptyOrPressRun.Text = L10n.EmptyOrPress;
        EmptySuffixRun.Text = L10n.EmptySuffix;

        TextToolLabel.Text = L10n.ToolText;
        TextToolButton.ToolTip = L10n.ToolTextTip;
        ArrowToolLabel.Text = L10n.ToolArrow;
        ArrowToolButton.ToolTip = L10n.ToolArrowTip;
        PenToolLabel.Text = L10n.ToolPen;
        PenToolButton.ToolTip = L10n.ToolPenTip;
        HighlightToolLabel.Text = L10n.ToolHighlight;
        HighlightToolButton.ToolTip = L10n.ToolHighlightTip;
        BlurToolLabel.Text = L10n.ToolBlur;
        BlurToolButton.ToolTip = L10n.ToolBlurTip;
        MosaicToolLabel.Text = L10n.ToolMosaic;
        MosaicToolButton.ToolTip = L10n.ToolMosaicTip;
        StrengthLabel.Text = L10n.ToolStrengthLabel;
        StrengthSlider.ToolTip = L10n.ToolStrengthTip;
        EraserToolLabel.Text = L10n.ToolEraser;
        EraserToolButton.ToolTip = L10n.ToolEraserTip;
        CropToolLabel.Text = L10n.ToolCrop;
        CropToolButton.ToolTip = L10n.ToolCropTip;
        foreach (var swatch in ColorSwatches.Children.OfType<Button>())
            swatch.ToolTip = L10n.SwatchTip;
        SmallerButton.ToolTip = L10n.SmallerTip;
        LargerButton.ToolTip = L10n.LargerTip;
        UndoButton.ToolTip = L10n.UndoTip;
        ClearButton.ToolTip = L10n.ClearTip;
        ZoomOutButton.ToolTip = L10n.ZoomOutTip;
        ZoomResetButton.ToolTip = L10n.ZoomResetTip;
        ZoomInButton.ToolTip = L10n.ZoomInTip;

        CopyLabel.Text = L10n.Copy;
        CopyButton.ToolTip = L10n.CopyTip;
        SaveLabel.Text = L10n.SaveAs;
        SaveButton.ToolTip = L10n.SaveAsTip;

        if (_current is null && !_audioBusy && !_videoBusy)
            InfoText.Text = L10n.Ready;

        RefreshSavedItemsUi();
    }

    #region Saved items drawer

    private void SavedItemsButton_Click(object sender, RoutedEventArgs e) =>
        SetSavedItemsPanelOpen(SavedItemsPanel.Visibility != Visibility.Visible);

    private void CloseSavedItemsButton_Click(object sender, RoutedEventArgs e) =>
        SetSavedItemsPanelOpen(false);

    private void ClearSavedItemsButton_Click(object sender, RoutedEventArgs e)
    {
        _savedItems.Clear();
        RefreshSavedItemsUi();
    }

    internal void SetSavedItemsPanelOpen(bool open)
    {
        SavedItemsPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        StyleToolButton(SavedItemsButton, open);
        if (open) RefreshSavedItemsUi();
    }

    internal void RecordSavedItem(string filePath, SavedItemKind kind, string detail, bool openPanel = true)
    {
        _savedItems.Add(filePath, kind, detail);
        RefreshSavedItemsUi();
        if (openPanel) SetSavedItemsPanelOpen(true);
    }

    private void RefreshSavedItemsUi()
    {
        int count = _savedItems.Items.Count;
        SavedCountBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SavedCountText.Text = count > 99 ? "99+" : count.ToString();
        ClearSavedItemsButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;

        SavedItemsList.Children.Clear();
        if (count == 0)
        {
            SavedItemsEmptyText.Visibility = Visibility.Visible;
            SavedItemsScroller.Visibility = Visibility.Collapsed;
            return;
        }

        SavedItemsEmptyText.Visibility = Visibility.Collapsed;
        SavedItemsScroller.Visibility = Visibility.Visible;

        var surfaceHi = (Brush)FindResource("SurfaceHiBrush");
        var stroke = (Brush)FindResource("StrokeBrush");
        var textBrush = (Brush)FindResource("TextBrush");
        var muted = (Brush)FindResource("MutedBrush");
        var iconFont = (FontFamily)FindResource("IconFont");
        var iconBtnStyle = (Style)FindResource("IconButton");

        foreach (var item in _savedItems.Items)
        {
            string glyph = item.Kind switch
            {
                SavedItemKind.Video => "\uE714",
                SavedItemKind.Audio => "\uE767",
                _ => "\uEB9F"
            };
            Brush badgeBg = item.Kind switch
            {
                SavedItemKind.Video => Frozen(Color.FromRgb(0x3B, 0x82, 0xF6)),
                SavedItemKind.Audio => Frozen(Color.FromRgb(0x10, 0xB9, 0x81)),
                _ => (Brush)FindResource("AccentBrush")
            };

            var iconBox = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = badgeBg,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontFamily = iconFont,
                    FontSize = 14,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };

            string meta = string.IsNullOrWhiteSpace(item.Detail)
                ? item.SavedAt.ToString("HH:mm")
                : $"{item.Detail}  •  {item.SavedAt:HH:mm}";

            var textStack = new StackPanel { Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock
            {
                Text = item.FileName,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = textBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = item.FilePath
            });
            textStack.Children.Add(new TextBlock
            {
                Text = meta,
                FontSize = 11,
                Foreground = muted,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            textStack.Children.Add(new TextBlock
            {
                Text = ShortenFolderPath(item.FolderPath),
                FontSize = 10.5,
                Foreground = muted,
                Opacity = 0.8,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = item.FolderPath
            });

            string path = item.FilePath;
            var openFolderBtn = new Button
            {
                Style = iconBtnStyle,
                Content = "\uED25",
                Padding = new Thickness(6, 5, 6, 5),
                FontSize = 13,
                ToolTip = L10n.SavedItemsOpenFolderTip
            };
            openFolderBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!SavedItemsStore.OpenContainingFolder(path))
                    ShowToast(L10n.SavedItemsFileMissing);
            };

            var openFileBtn = new Button
            {
                Style = iconBtnStyle,
                Content = "\uE8A7",
                Padding = new Thickness(6, 5, 6, 5),
                FontSize = 12,
                ToolTip = L10n.SavedItemsOpenFileTip
            };
            openFileBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!SavedItemsStore.OpenFile(path))
                    ShowToast(L10n.SavedItemsFileMissing);
            };

            var removeBtn = new Button
            {
                Style = iconBtnStyle,
                Content = "\uE711",
                Padding = new Thickness(5, 5, 5, 5),
                FontSize = 10,
                Foreground = muted,
                ToolTip = L10n.SavedItemsRemoveTip
            };
            removeBtn.Click += (_, e) =>
            {
                e.Handled = true;
                _savedItems.Remove(path);
                RefreshSavedItemsUi();
            };

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            actions.Children.Add(openFolderBtn);
            actions.Children.Add(openFileBtn);
            actions.Children.Add(removeBtn);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(iconBox, 0);
            Grid.SetColumn(textStack, 1);
            Grid.SetColumn(actions, 2);
            row.Children.Add(iconBox);
            row.Children.Add(textStack);
            row.Children.Add(actions);

            var card = new Border
            {
                Background = surfaceHi,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(9, 8, 6, 8),
                Margin = new Thickness(0, 0, 0, 6),
                Cursor = Cursors.Hand,
                Child = row
            };
            card.MouseEnter += (_, _) => card.BorderBrush = stroke;
            card.MouseLeave += (_, _) => card.BorderBrush = Brushes.Transparent;
            card.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount >= 2)
                {
                    if (!SavedItemsStore.OpenFile(path))
                        ShowToast(L10n.SavedItemsFileMissing);
                }
            };

            SavedItemsList.Children.Add(card);
        }
    }

    private static string ShortenFolderPath(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return string.Empty;
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(userProfile) &&
            folder.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase))
        {
            string relative = folder[userProfile.Length..].TrimStart('\\', '/');
            return string.IsNullOrEmpty(relative) ? "~" : relative;
        }
        return folder;
    }

    #endregion

    #region Capture

    private async void CaptureButton_Click(object sender, RoutedEventArgs e) => await CaptureAsync();

    internal async Task CaptureAsync()
    {
        var selection = await SelectRegionOnScreenAsync(
            forVideo: false, showAfterSelection: true, "It got away! Capture failed:");
        if (selection is not var (screen, _, region)) return;

        SetCurrent(ScreenCapture.Crop(screen, region));
        if (TryCopyToClipboard())
            ShowToast(L10n.ToastCaughtCopied);
    }

    /// <summary>
    /// Hides the main window, snapshots the virtual desktop, and opens <see cref="RegionSelectorWindow"/>.
    /// Restores the window automatically on cancel/failure or when <paramref name="showAfterSelection"/> is true.
    /// </summary>
    private async Task<(BitmapSource Screen, Int32Rect Bounds, Int32Rect Region)?> SelectRegionOnScreenAsync(
        bool forVideo, bool showAfterSelection, string errorPrefix)
    {
        if (_capturing) return null;
        _capturing = true;

        bool wasVisible = IsVisible;
        var previousState = WindowState;
        Hide();
        // Give DWM time to finish hiding the window / tray menu so it isn't in the snapshot.
        await Task.Delay(300);

        bool selected = false;
        try
        {
            var bounds = ScreenCapture.VirtualScreenBounds;
            var screen = ScreenCapture.Capture(bounds);
            var selector = new RegionSelectorWindow(screen, bounds, forVideo);
            if (selector.ShowDialog() == true)
            {
                selected = true;
                return (screen, bounds, selector.SelectedRegion);
            }
            return null;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"{errorPrefix}\n{ex.Message}", "Capture Everything", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
        finally
        {
            if (selected ? showAfterSelection : wasVisible)
                RestoreWindow(previousState);
            _capturing = false;
        }
    }

    /// <summary>Brings the window back from the tray.</summary>
    internal void ShowFromTray() => RestoreWindow(WindowState);

    private void RestoreWindow(WindowState previousState)
    {
        Show();
        WindowState = previousState == WindowState.Minimized ? WindowState.Normal : previousState;
        Activate();
    }

    internal void SetCurrent(BitmapSource image, bool clearHistory = true)
    {
        if (clearHistory) _cropHistory.Clear();
        _current = image;
        PreviewImage.Source = image;
        UpdatePreviewSize();

        // A new capture starts with a clean annotation layer and 100% zoom.
        AnnotationCanvas.Children.Clear();
        _undoStack.Clear();
        HideEraserIndicator();
        _activeText = null;
        _selectedTextHolder = null;
        _selectedArrow = null;
        _selectedPen = null;
        _selectedHighlight = null;
        _selectedBlur = null;
        _drawingBlur = null;
        _cropBorder = null;
        ResetZoom();
        SetTool(AnnotationTool.None);
        UpdateToolUi();

        EmptyState.Visibility = Visibility.Collapsed;
        PreviewHost.Visibility = Visibility.Visible;
        AnnotateBar.Visibility = Visibility.Visible;
        ZoomBar.Visibility = Visibility.Visible;
        CopyButton.IsEnabled = SaveButton.IsEnabled = true;
        InfoText.Text = $"{image.PixelWidth} × {image.PixelHeight} px  •  {DateTime.Now:HH:mm:ss}";

        AnimatePreviewIn();
    }

    /// <summary>Shows the image at its true physical size (1 image pixel = 1 screen pixel), shrinking if needed.</summary>
    private void UpdatePreviewSize()
    {
        if (_current is null) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        PreviewImage.Width = _current.PixelWidth / dpi.DpiScaleX;
        PreviewImage.Height = _current.PixelHeight / dpi.DpiScaleY;
    }

    #endregion

    #region Zoom & pan

    private const double MinZoom = 0.25;
    private const double MaxZoom = 8.0;
    private const double ZoomStep = 1.15;

    private double _zoom = 1.0;
    private double _panX, _panY;
    private bool _panning;
    private Point _panStartMouse;
    private double _panStartX, _panStartY;

    private void PreviewViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_current is null || e.Delta == 0) return;

        // Do not hijack wheel scrolling inside the annotation toolbar itself.
        if (e.OriginalSource is DependencyObject d && IsDescendantOf(d, AnnotateBar))
            return;

        e.Handled = true;
        double factor = Math.Pow(ZoomStep, e.Delta / 120.0);
        ZoomTo(_zoom * factor, e.GetPosition(PreviewViewport));
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) =>
        ZoomTo(_zoom * ZoomStep, GetPreviewHostCenter());

    private void ZoomOut_Click(object sender, RoutedEventArgs e) =>
        ZoomTo(_zoom / ZoomStep, GetPreviewHostCenter());

    private void ZoomReset_Click(object sender, RoutedEventArgs e) => ResetZoom();

    private void ResetZoom()
    {
        _zoom = 1.0;
        _panX = _panY = 0;
        ApplyZoomTransform();
    }

    private void ZoomTo(double targetZoom, Point anchorInViewport)
    {
        double newZoom = Math.Clamp(targetZoom, MinZoom, MaxZoom);
        if (Math.Abs(newZoom - 1.0) < 0.03) newZoom = 1.0;
        if (Math.Abs(newZoom - _zoom) < 1e-6) return;

        // Keep the point under the cursor stationary relative to PreviewHost's center.
        Point center = GetPreviewHostCenter();
        double ratio = newZoom / _zoom;
        _panX = anchorInViewport.X - center.X - (anchorInViewport.X - center.X - _panX) * ratio;
        _panY = anchorInViewport.Y - center.Y - (anchorInViewport.Y - center.Y - _panY) * ratio;
        _zoom = newZoom;

        ClampPan();
        ApplyZoomTransform();
    }

    private Point GetPreviewHostCenter()
    {
        var m = PreviewHost.Margin;
        double w = Math.Max(0, PreviewViewport.ActualWidth - m.Left - m.Right);
        double h = Math.Max(0, PreviewViewport.ActualHeight - m.Top - m.Bottom);
        return new Point(m.Left + w / 2.0, m.Top + h / 2.0);
    }

    private void ClampPan()
    {
        if (_zoom <= 1.0)
        {
            _panX = _panY = 0;
            return;
        }

        double hostW = Math.Max(100, PreviewHost.ActualWidth);
        double hostH = Math.Max(100, PreviewHost.ActualHeight);
        double maxPanX = Math.Max(0, (hostW * _zoom - hostW * 0.25) / 2.0);
        double maxPanY = Math.Max(0, (hostH * _zoom - hostH * 0.25) / 2.0);
        _panX = Math.Clamp(_panX, -maxPanX, maxPanX);
        _panY = Math.Clamp(_panY, -maxPanY, maxPanY);
    }

    private void ApplyZoomTransform()
    {
        ZoomScale.ScaleX = ZoomScale.ScaleY = _zoom;
        ZoomTranslate.X = _panX;
        ZoomTranslate.Y = _panY;
        ZoomResetButton.Content = $"{Math.Round(_zoom * 100):0}%";
        RenderOptions.SetBitmapScalingMode(
            PreviewImage,
            _zoom >= 2.0 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        UpdateCanvasCursor();
    }

    private void PreviewViewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_current is null) return;
        if (e.OriginalSource is DependencyObject d && IsDescendantOf(d, AnnotateBar)) return;

        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            if (e.ClickCount == 2) ResetZoom();
            else if (_zoom > 1.0) StartPan(e.GetPosition(PreviewViewport));
        }
        else if (e.ChangedButton == MouseButton.Left && _zoom > 1.0 && _tool == AnnotationTool.None)
        {
            if (e.OriginalSource == AnnotationCanvas && HitTestCropEdge(e.GetPosition(AnnotationCanvas)) != CropEdge.None)
                return;
            e.Handled = true;
            EndTextEditing();
            SelectTextHolder(null);
            SelectArrow(null);
            StartPan(e.GetPosition(PreviewViewport));
        }
    }

    private void StartPan(Point mouseInViewport)
    {
        _panning = true;
        _panStartMouse = mouseInViewport;
        _panStartX = _panX;
        _panStartY = _panY;
        PreviewViewport.CaptureMouse();
        UpdateCanvasCursor();
    }

    private void PreviewViewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        var delta = e.GetPosition(PreviewViewport) - _panStartMouse;
        _panX = _panStartX + delta.X;
        _panY = _panStartY + delta.Y;
        ClampPan();
        ApplyZoomTransform();
    }

    private void PreviewViewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        if (e.ChangedButton is MouseButton.Left or MouseButton.Middle)
        {
            e.Handled = true;
            PreviewViewport.ReleaseMouseCapture();
        }
    }

    private void PreviewViewport_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        _panning = false;
        UpdateCanvasCursor();
    }

    private static bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
    {
        while (node != null)
        {
            if (ReferenceEquals(node, ancestor)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    #endregion

    #region Copy / Save

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (TryCopyToClipboard()) ShowToast(L10n.ToastCopied);
    }

    private bool TryCopyToClipboard()
    {
        var output = GetOutputImage();
        if (output is null) return false;

        // The clipboard can be briefly locked by other apps; retry a few times.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetImage(output);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(60);
            }
        }

        MessageBox.Show(L10n.ClipboardError, "Capture Everything",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveAs();

    private void SaveAs()
    {
        var output = GetOutputImage();
        if (output is null) return;

        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(folder);

        var dialog = new SaveFileDialog
        {
            Title = L10n.SaveScreenshotTitle,
            InitialDirectory = folder,
            FileName = $"Screenshot_{DateTime.Now:yyyyMMdd_HHmmss}",
            DefaultExt = ".png",
            AddExtension = true,
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg;*.jpeg|Bitmap image (*.bmp)|*.bmp"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            BitmapEncoder encoder = Path.GetExtension(dialog.FileName).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
                ".bmp" => new BmpBitmapEncoder(),
                _ => new PngBitmapEncoder()
            };
            encoder.Frames.Add(BitmapFrame.Create(output));

            using var stream = File.Create(dialog.FileName);
            encoder.Save(stream);

            RecordSavedItem(dialog.FileName, SavedItemKind.Screenshot, $"{output.PixelWidth} × {output.PixelHeight} px");
            ShowToast(L10n.ToastSaved(Path.GetFileName(dialog.FileName)));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not save the file:\n{ex.Message}", "Capture Everything",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    #endregion

    #region Text annotations

    private static readonly Color[] TextPalette =
    {
        Color.FromRgb(0xEF, 0x44, 0x44), // red
        Color.FromRgb(0xFA, 0xCC, 0x15), // yellow
        Color.FromRgb(0x22, 0xC5, 0x5E), // green
        Color.FromRgb(0x3B, 0x82, 0xF6), // blue
        Color.FromRgb(0xA8, 0x55, 0xF7), // purple
        Colors.White,
        Color.FromRgb(0x11, 0x11, 0x11), // black
    };

    private static readonly double[] TextSizes = { 12, 14, 16, 20, 24, 28, 32, 40, 48, 64, 80 };

    private static readonly Brush FocusChromeBrush = Frozen(Color.FromRgb(0x8B, 0x5C, 0xF6));
    private static readonly Brush HoverChromeBrush = Frozen(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF));

    private enum AnnotationTool { None, Text, Arrow, Pen, Highlight, Blur, Mosaic, Eraser, Crop }

    private readonly record struct UndoRecord(UIElement Element, int Index, bool WasErased);

    [Flags]
    private enum CropEdge
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8
    }

    private const double EdgeHitZone = 12.0;

    /// <summary>Model behind an arrow <see cref="Shapes.Path"/> (stored in its Tag).</summary>
    private sealed class ArrowData
    {
        public Point Start, End;
        public Color Color;
        public int SizeIndex;
    }

    /// <summary>Model behind a freehand pen stroke <see cref="Shapes.Path"/> (stored in its Tag).</summary>
    private sealed class PenData
    {
        public List<Point> Points = [];
        public Color Color;
        public int SizeIndex;
    }

    /// <summary>Model behind a highlighter stroke <see cref="Shapes.Path"/> (stored in its Tag).</summary>
    private sealed class HighlightData
    {
        public List<Point> Points = [];
        public Color Color;
        public int SizeIndex;
    }

    /// <summary>Model behind a blur or mosaic region <see cref="Border"/> (stored in its Tag).</summary>
    private sealed class BlurData
    {
        public Rect Rect;
        public int Strength = DefaultRedactionStrength;
        public bool IsMosaic;
    }

    private const int MinRedactionStrength = 1;
    private const int MaxRedactionStrength = 10;
    private const int DefaultRedactionStrength = 5;

    private static readonly int[] BlurRadii = [3, 5, 8, 11, 14, 18, 22, 27, 32, 38];
    private static readonly int[] MosaicBlockSizes = [4, 6, 8, 11, 14, 18, 23, 28, 36, 44];

    private AnnotationTool _tool;
    private Color _textColor = TextPalette[0];
    private int _textSizeIndex = 4; // 24
    private int _blurStrength = DefaultRedactionStrength;
    private int _mosaicStrength = DefaultRedactionStrength;
    private bool _updatingStrengthSlider;
    private TextBox? _activeText;
    private Border? _selectedTextHolder;
    private bool _exporting;

    private Border? _dragging;
    private bool _dragMoved;
    private Point _dragStart, _dragOrigin;

    private Shapes.Path? _drawingArrow;   // arrow currently being drawn
    private Shapes.Path? _draggingArrow;  // arrow currently being moved
    private Shapes.Path? _selectedArrow;
    private Point _arrowOriginStart, _arrowOriginEnd;

    private Shapes.Path? _drawingPen;   // pen stroke currently being drawn
    private Shapes.Path? _draggingPen;  // pen stroke currently being moved
    private Shapes.Path? _selectedPen;
    private List<Point>? _penOriginPoints;

    private Shapes.Path? _drawingHighlight;   // highlight stroke currently being drawn
    private Shapes.Path? _draggingHighlight;  // highlight stroke currently being moved
    private Shapes.Path? _selectedHighlight;
    private List<Point>? _highlightOriginPoints;

    private Border? _drawingBlur;
    private Border? _draggingBlur;
    private Border? _selectedBlur;
    private Point _blurStart;

    private readonly Stack<UndoRecord> _undoStack = new();
    private bool _erasing;
    private Point? _lastErasePos;
    private Shapes.Ellipse? _eraserIndicator;

    private readonly Stack<BitmapSource> _cropHistory = new();
    private Border? _cropBorder;
    private CropEdge _activeCropEdge;
    private Rect _cropRect;
    private Point _cropStart;
    private Point _cropEnd;

    private static SolidColorBrush Frozen(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private void InitAnnotationTools()
    {
        foreach (var color in TextPalette)
        {
            var swatch = new Button
            {
                Style = (Style)FindResource("SwatchButton"),
                Background = Frozen(color),
                Tag = color,
                ToolTip = "Color (text & arrows)"
            };
            swatch.Click += (_, _) => SetTextColor(color);
            ColorSwatches.Children.Add(swatch);
        }
        UpdateToolUi();
    }

    private void TextToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Text);
    private void ArrowToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Arrow);
    private void PenToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Pen);
    private void HighlightToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Highlight);
    private void BlurToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Blur);
    private void MosaicToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Mosaic);
    private void EraserToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Eraser);
    private void CropToolButton_Click(object sender, RoutedEventArgs e) => ToggleTool(AnnotationTool.Crop);

    private void ToggleTool(AnnotationTool tool) => SetTool(_tool == tool ? AnnotationTool.None : tool);

    private void SetTool(AnnotationTool tool)
    {
        if (tool != AnnotationTool.Crop) CancelCropSelection();
        if (tool != AnnotationTool.Eraser) HideEraserIndicator();
        if (tool is AnnotationTool.Crop or AnnotationTool.Eraser) EndTextEditing();
        if (tool is AnnotationTool.Blur or AnnotationTool.Mosaic &&
            _selectedBlur?.Tag is BlurData sel &&
            sel.IsMosaic != (tool == AnnotationTool.Mosaic))
        {
            SelectBlur(null);
        }
        _tool = tool;
        if (tool == AnnotationTool.Highlight &&
            _selectedHighlight is null && _selectedPen is null && _selectedArrow is null && _selectedTextHolder is null && _selectedBlur is null &&
            _textColor == TextPalette[0])
        {
            _textColor = TextPalette[1]; // Default highlighter to yellow
        }
        UpdateToolUi();
        bool allowTextHitTest = tool is not (AnnotationTool.Crop or AnnotationTool.Eraser);
        foreach (var holder in AnnotationCanvas.Children.OfType<Border>())
        {
            if (holder.Child is TextBox tb)
                tb.IsHitTestVisible = allowTextHitTest;
        }
        UpdateCanvasCursor();
        StyleToolButton(TextToolButton, tool == AnnotationTool.Text);
        StyleToolButton(ArrowToolButton, tool == AnnotationTool.Arrow);
        StyleToolButton(PenToolButton, tool == AnnotationTool.Pen);
        StyleToolButton(HighlightToolButton, tool == AnnotationTool.Highlight);
        StyleToolButton(BlurToolButton, tool == AnnotationTool.Blur);
        StyleToolButton(MosaicToolButton, tool == AnnotationTool.Mosaic);
        StyleToolButton(EraserToolButton, tool == AnnotationTool.Eraser);
        StyleToolButton(CropToolButton, tool == AnnotationTool.Crop);

        if (tool == AnnotationTool.Text) ShowToast(L10n.ToastTextHint);
        else if (tool == AnnotationTool.Arrow) ShowToast(L10n.ToastArrowHint);
        else if (tool == AnnotationTool.Pen) ShowToast(L10n.ToastPenHint);
        else if (tool == AnnotationTool.Highlight) ShowToast(L10n.ToastHighlightHint);
        else if (tool == AnnotationTool.Blur) ShowToast(L10n.ToastBlurHint);
        else if (tool == AnnotationTool.Mosaic) ShowToast(L10n.ToastMosaicHint);
        else if (tool == AnnotationTool.Eraser) ShowToast(L10n.ToastEraserHint);
        else if (tool == AnnotationTool.Crop) ShowToast(L10n.ToastCropHint);
    }

    private void UpdateCanvasCursor()
    {
        AnnotationCanvas.Cursor = _tool switch
        {
            AnnotationTool.Text => Cursors.IBeam,
            AnnotationTool.Arrow or AnnotationTool.Pen or AnnotationTool.Highlight or AnnotationTool.Blur or AnnotationTool.Mosaic or AnnotationTool.Crop => Cursors.Cross,
            AnnotationTool.Eraser => Cursors.None,
            _ => _panning ? Cursors.SizeAll : _zoom > 1.0 ? Cursors.Hand : null
        };
    }

    private void StyleToolButton(Button button, bool active)
    {
        if (active)
        {
            button.Background = (Brush)FindResource("AccentSolidBrush");
            button.Foreground = Brushes.White;
        }
        else
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
        }
    }

    private void SetTextColor(Color color)
    {
        _textColor = color;
        if (_activeText != null) ApplyTextStyle(_activeText);
        else if (_selectedTextHolder?.Child is TextBox selectedBox) ApplyTextStyle(selectedBox);
        if (_selectedArrow != null) ApplyArrowStyle(_selectedArrow);
        if (_selectedPen != null) ApplyPenStyle(_selectedPen);
        if (_selectedHighlight != null) ApplyHighlightStyle(_selectedHighlight);
        if (_tool == AnnotationTool.Eraser && _eraserIndicator != null && _lastErasePos is Point lastPos)
            UpdateEraserIndicator(lastPos);
        UpdateToolUi();
    }

    private void FontSmaller_Click(object sender, RoutedEventArgs e) => ChangeTextSize(-1);
    private void FontLarger_Click(object sender, RoutedEventArgs e) => ChangeTextSize(+1);

    private void ChangeTextSize(int delta)
    {
        _textSizeIndex = Math.Clamp(_textSizeIndex + delta, 0, TextSizes.Length - 1);
        if (_activeText != null) ApplyTextStyle(_activeText);
        else if (_selectedTextHolder?.Child is TextBox selectedBox) ApplyTextStyle(selectedBox);
        if (_selectedArrow != null) ApplyArrowStyle(_selectedArrow);
        if (_selectedPen != null) ApplyPenStyle(_selectedPen);
        if (_selectedHighlight != null) ApplyHighlightStyle(_selectedHighlight);
        if (_tool == AnnotationTool.Eraser && _eraserIndicator != null && _lastErasePos is Point lastPos)
            UpdateEraserIndicator(lastPos);
        UpdateToolUi();
    }

    private void StrengthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingStrengthSlider || !IsInitialized) return;
        SetRedactionStrength((int)Math.Round(e.NewValue));
    }

    internal void SetRedactionStrength(int level)
    {
        int clamped = Math.Clamp(level, MinRedactionStrength, MaxRedactionStrength);

        if (_selectedBlur != null && _selectedBlur.Tag is BlurData blurData)
        {
            blurData.Strength = clamped;
            if (blurData.IsMosaic) _mosaicStrength = clamped;
            else _blurStrength = clamped;
            ApplyBlurImage(_selectedBlur);
        }
        else if (_tool == AnnotationTool.Mosaic)
        {
            _mosaicStrength = clamped;
        }
        else if (_tool == AnnotationTool.Blur)
        {
            _blurStrength = clamped;
        }

        UpdateToolUi();
    }

    private void ClearText_Click(object sender, RoutedEventArgs e) => DeleteSelectedOrLastAnnotation();

    private void Undo_Click(object sender, RoutedEventArgs e) => UndoLastAnnotation();

    /// <summary>Deletes the currently selected/active annotation, or the most recently created one if none is selected.</summary>
    internal bool DeleteSelectedOrLastAnnotation()
    {
        if (_activeText?.Parent is Border activeHolder && AnnotationCanvas.Children.Contains(activeHolder))
        {
            AnnotationCanvas.Children.Remove(activeHolder);
            _activeText = null;
            if (_selectedTextHolder == activeHolder) _selectedTextHolder = null;
            Keyboard.ClearFocus();
            Focus();
            UpdateToolUi();
            return true;
        }

        if (_selectedTextHolder != null && AnnotationCanvas.Children.Contains(_selectedTextHolder))
        {
            AnnotationCanvas.Children.Remove(_selectedTextHolder);
            _selectedTextHolder = null;
            UpdateToolUi();
            return true;
        }

        if (_selectedArrow != null && AnnotationCanvas.Children.Contains(_selectedArrow))
        {
            AnnotationCanvas.Children.Remove(_selectedArrow);
            _selectedArrow = null;
            UpdateToolUi();
            return true;
        }

        if (_selectedPen != null && AnnotationCanvas.Children.Contains(_selectedPen))
        {
            AnnotationCanvas.Children.Remove(_selectedPen);
            _selectedPen = null;
            UpdateToolUi();
            return true;
        }

        if (_selectedHighlight != null && AnnotationCanvas.Children.Contains(_selectedHighlight))
        {
            AnnotationCanvas.Children.Remove(_selectedHighlight);
            _selectedHighlight = null;
            UpdateToolUi();
            return true;
        }

        if (_selectedBlur != null && AnnotationCanvas.Children.Contains(_selectedBlur))
        {
            AnnotationCanvas.Children.Remove(_selectedBlur);
            _selectedBlur = null;
            UpdateToolUi();
            return true;
        }

        if (AnnotationCanvas.Children.Count > 0)
        {
            UndoLastAnnotation();
            return true;
        }

        return false;
    }

    internal void UndoLastAnnotation()
    {
        EndTextEditing();
        while (_undoStack.Count > 0)
        {
            var rec = _undoStack.Pop();
            if (rec.WasErased)
            {
                if (!AnnotationCanvas.Children.Contains(rec.Element))
                {
                    int insertAt = Math.Clamp(rec.Index, 0, AnnotationCanvas.Children.Count);
                    AnnotationCanvas.Children.Insert(insertAt, rec.Element);
                    if (rec.Element is Border restoredHolder && restoredHolder.Child is TextBox tb)
                        tb.IsHitTestVisible = _tool is not (AnnotationTool.Crop or AnnotationTool.Eraser);
                    RefreshChrome();
                    UpdateToolUi();
                    return;
                }
            }
            else if (AnnotationCanvas.Children.Contains(rec.Element))
            {
                AnnotationCanvas.Children.Remove(rec.Element);
                ClearSelectionIfMatches(rec.Element);
                UpdateToolUi();
                return;
            }
        }

        int count = AnnotationCanvas.Children.Count;
        if (count > 0)
        {
            var last = AnnotationCanvas.Children[count - 1];
            AnnotationCanvas.Children.RemoveAt(count - 1);
            ClearSelectionIfMatches(last);
            UpdateToolUi();
            return;
        }

        if (_cropHistory.Count > 0)
        {
            SetCurrent(_cropHistory.Pop(), clearHistory: false);
        }
    }

    private void ClearSelectionIfMatches(UIElement element)
    {
        if (element == _selectedArrow) _selectedArrow = null;
        if (element == _selectedPen) _selectedPen = null;
        if (element == _selectedHighlight) _selectedHighlight = null;
        if (element == _selectedBlur) _selectedBlur = null;
        if (element == _selectedTextHolder) _selectedTextHolder = null;
    }

    private void UpdateToolUi()
    {
        foreach (var swatch in ColorSwatches.Children.OfType<Button>())
            swatch.BorderBrush = swatch.Tag is Color c && c == _textColor ? Brushes.White : Brushes.Transparent;
        FontSizeText.Text = TextSizes[_textSizeIndex].ToString("0");

        bool showStrength = _selectedBlur != null || _tool is AnnotationTool.Blur or AnnotationTool.Mosaic;
        StyleControlsPanel.Visibility = showStrength ? Visibility.Collapsed : Visibility.Visible;
        StrengthControlsPanel.Visibility = showStrength ? Visibility.Visible : Visibility.Collapsed;

        if (showStrength)
        {
            int level = _selectedBlur?.Tag is BlurData selected
                ? selected.Strength
                : (_tool == AnnotationTool.Mosaic ? _mosaicStrength : _blurStrength);

            _updatingStrengthSlider = true;
            try
            {
                StrengthSlider.Value = level;
                StrengthValueText.Text = level.ToString();
            }
            finally
            {
                _updatingStrengthSlider = false;
            }
        }
    }

    private void ApplyTextStyle(TextBox box)
    {
        var brush = Frozen(_textColor);
        box.Foreground = brush;
        box.CaretBrush = brush;
        box.FontSize = TextSizes[_textSizeIndex];
    }

    private void AnnotationCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource != AnnotationCanvas && _tool is not (AnnotationTool.Crop or AnnotationTool.Eraser)) return;
        e.Handled = true;

        bool wasTyping = IsEditingText(out var editing) && !string.IsNullOrWhiteSpace(editing!.Text);
        EndTextEditing();
        SelectTextHolder(null);
        SelectArrow(null);
        SelectPen(null);
        SelectHighlight(null);
        SelectBlur(null);

        var pos = e.GetPosition(AnnotationCanvas);
        if (_tool is AnnotationTool.None or AnnotationTool.Crop)
        {
            var edge = HitTestCropEdge(pos);
            if (edge != CropEdge.None)
            {
                StartEdgeCrop(edge);
                AnnotationCanvas.CaptureMouse();
                return;
            }
        }

        switch (_tool)
        {
            case AnnotationTool.Text:
                AddTextAnnotation(pos);
                break;
            case AnnotationTool.Arrow:
                _drawingArrow = CreateArrow(pos);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Pen:
                _drawingPen = CreatePen(pos);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Highlight:
                _drawingHighlight = CreateHighlight(pos);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Blur:
                StartBlurSelection(pos, isMosaic: false);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Mosaic:
                StartBlurSelection(pos, isMosaic: true);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Eraser:
                _erasing = true;
                _lastErasePos = pos;
                UpdateEraserIndicator(pos);
                EraseAt(pos);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.Crop:
                StartCropSelection(pos);
                AnnotationCanvas.CaptureMouse();
                break;
            case AnnotationTool.None when !wasTyping && _zoom > 1.0:
                StartPan(e.GetPosition(PreviewViewport));
                break;
        }
    }

    private void AnnotationCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(AnnotationCanvas);
        if (_drawingArrow != null)
        {
            ((ArrowData)_drawingArrow.Tag).End = pos;
            UpdateArrowGeometry(_drawingArrow);
        }
        else if (_drawingPen != null)
        {
            var d = (PenData)_drawingPen.Tag;
            Point clamped = ClampToCanvas(pos);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && d.Points.Count >= 1)
            {
                Point start = d.Points[0];
                d.Points.Clear();
                d.Points.Add(start);
                d.Points.Add(clamped);
            }
            else if (d.Points.Count == 0 || (clamped - d.Points[^1]).Length >= 1.5)
            {
                d.Points.Add(clamped);
            }
            UpdatePenGeometry(_drawingPen);
        }
        else if (_drawingHighlight != null)
        {
            var d = (HighlightData)_drawingHighlight.Tag;
            Point clamped = ClampToCanvas(pos);
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && d.Points.Count >= 1)
            {
                Point start = d.Points[0];
                d.Points.Clear();
                d.Points.Add(start);
                d.Points.Add(clamped);
            }
            else if (d.Points.Count == 0 || (clamped - d.Points[^1]).Length >= 2.0)
            {
                d.Points.Add(clamped);
            }
            UpdateHighlightGeometry(_drawingHighlight);
        }
        else if (_drawingBlur != null)
        {
            UpdateBlurSelection(pos);
        }
        else if (_erasing)
        {
            UpdateEraserIndicator(pos);
            if (_lastErasePos is Point prev)
                EraseAlong(prev, pos);
            else
                EraseAt(pos);
            _lastErasePos = pos;
        }
        else if (_tool == AnnotationTool.Eraser)
        {
            _lastErasePos = pos;
            UpdateEraserIndicator(pos);
        }
        else if (_cropBorder != null)
        {
            if (_activeCropEdge != CropEdge.None)
                UpdateEdgeCrop(pos);
            else
                UpdateCropSelection(pos);
        }
        else if (_tool is AnnotationTool.None or AnnotationTool.Crop)
        {
            var edge = HitTestCropEdge(pos);
            if (edge != CropEdge.None)
                AnnotationCanvas.Cursor = GetEdgeCursor(edge);
            else
                UpdateCanvasCursor();
        }
    }

    private void AnnotationCanvas_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_erasing) HideEraserIndicator();
        if (_cropBorder is null && _drawingArrow is null && _drawingPen is null && _drawingHighlight is null && _drawingBlur is null && !_erasing)
            UpdateCanvasCursor();
    }

    private void AnnotationCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_drawingArrow is null && _drawingPen is null && _drawingHighlight is null && _drawingBlur is null && _cropBorder is null && !_erasing) return;
        e.Handled = true;
        AnnotationCanvas.ReleaseMouseCapture(); // finishes in LostMouseCapture
    }

    private void AnnotationCanvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource != AnnotationCanvas) return;

        if (_drawingArrow != null)
        {
            var arrow = _drawingArrow;
            _drawingArrow = null;

            // A plain click (no real drag) doesn't leave a stray dot behind.
            var d = (ArrowData)arrow.Tag;
            if ((d.End - d.Start).Length < 6) AnnotationCanvas.Children.Remove(arrow);
        }
        else if (_drawingPen != null)
        {
            var pen = _drawingPen;
            _drawingPen = null;

            var d = (PenData)pen.Tag;
            double totalLen = 0;
            for (int i = 1; i < d.Points.Count; i++)
                totalLen += (d.Points[i] - d.Points[i - 1]).Length;
            if (totalLen < 3) AnnotationCanvas.Children.Remove(pen);
        }
        else if (_drawingHighlight != null)
        {
            var highlight = _drawingHighlight;
            _drawingHighlight = null;

            var d = (HighlightData)highlight.Tag;
            double totalLen = 0;
            for (int i = 1; i < d.Points.Count; i++)
                totalLen += (d.Points[i] - d.Points[i - 1]).Length;
            if (totalLen < 6) AnnotationCanvas.Children.Remove(highlight);
        }
        else if (_drawingBlur != null)
        {
            FinishBlurSelection();
        }
        else if (_erasing)
        {
            _erasing = false;
            if (!AnnotationCanvas.IsMouseOver) HideEraserIndicator();
        }
        else if (_cropBorder != null)
        {
            FinishCropSelection();
        }
    }

    private CropEdge HitTestCropEdge(Point pos)
    {
        double w = AnnotationCanvas.ActualWidth;
        double h = AnnotationCanvas.ActualHeight;
        if (w < EdgeHitZone * 2.5 || h < EdgeHitZone * 2.5) return CropEdge.None;

        var edge = CropEdge.None;
        if (pos.X >= 0 && pos.X <= EdgeHitZone) edge |= CropEdge.Left;
        else if (pos.X <= w && pos.X >= w - EdgeHitZone) edge |= CropEdge.Right;

        if (pos.Y >= 0 && pos.Y <= EdgeHitZone) edge |= CropEdge.Top;
        else if (pos.Y <= h && pos.Y >= h - EdgeHitZone) edge |= CropEdge.Bottom;

        return edge;
    }

    private static Cursor GetEdgeCursor(CropEdge edge) => edge switch
    {
        CropEdge.Left | CropEdge.Top or (CropEdge.Right | CropEdge.Bottom) => Cursors.SizeNWSE,
        CropEdge.Right | CropEdge.Top or (CropEdge.Left | CropEdge.Bottom) => Cursors.SizeNESW,
        CropEdge.Left or CropEdge.Right => Cursors.SizeWE,
        CropEdge.Top or CropEdge.Bottom => Cursors.SizeNS,
        _ => Cursors.Cross
    };

    private void StartEdgeCrop(CropEdge edge)
    {
        _activeCropEdge = edge;
        _cropRect = new Rect(0, 0, AnnotationCanvas.ActualWidth, AnnotationCanvas.ActualHeight);
        _cropBorder = CreateCropPreviewBorder();
        ApplyCropBorderRect(_cropRect);
        AnnotationCanvas.Children.Add(_cropBorder);
    }

    private void UpdateEdgeCrop(Point current)
    {
        if (_cropBorder is null) return;
        Point p = ClampToCanvas(current);
        double w = AnnotationCanvas.ActualWidth;
        double h = AnnotationCanvas.ActualHeight;
        const double minSize = 16;

        double left = 0, top = 0, right = w, bottom = h;
        if (_activeCropEdge.HasFlag(CropEdge.Left))
            left = Math.Min(p.X, right - minSize);
        if (_activeCropEdge.HasFlag(CropEdge.Right))
            right = Math.Max(p.X, left + minSize);
        if (_activeCropEdge.HasFlag(CropEdge.Top))
            top = Math.Min(p.Y, bottom - minSize);
        if (_activeCropEdge.HasFlag(CropEdge.Bottom))
            bottom = Math.Max(p.Y, top + minSize);

        _cropRect = new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        ApplyCropBorderRect(_cropRect);
    }

    private void StartCropSelection(Point start)
    {
        _activeCropEdge = CropEdge.None;
        _cropStart = ClampToCanvas(start);
        _cropEnd = _cropStart;
        _cropRect = new Rect(_cropStart.X, _cropStart.Y, 0, 0);
        _cropBorder = CreateCropPreviewBorder();
        ApplyCropBorderRect(_cropRect);
        AnnotationCanvas.Children.Add(_cropBorder);
    }

    private void UpdateCropSelection(Point current)
    {
        if (_cropBorder is null) return;
        _cropEnd = ClampToCanvas(current);
        double x = Math.Min(_cropStart.X, _cropEnd.X);
        double y = Math.Min(_cropStart.Y, _cropEnd.Y);
        double w = Math.Abs(_cropEnd.X - _cropStart.X);
        double h = Math.Abs(_cropEnd.Y - _cropStart.Y);
        _cropRect = new Rect(x, y, w, h);
        ApplyCropBorderRect(_cropRect);
    }

    private static Border CreateCropPreviewBorder() => new()
    {
        BorderBrush = FocusChromeBrush,
        BorderThickness = new Thickness(2),
        Background = Frozen(Color.FromArgb(0x28, 0x8B, 0x5C, 0xF6)),
        CornerRadius = new CornerRadius(2),
        IsHitTestVisible = false
    };

    private void ApplyCropBorderRect(Rect r)
    {
        if (_cropBorder is null) return;
        Canvas.SetLeft(_cropBorder, r.X);
        Canvas.SetTop(_cropBorder, r.Y);
        _cropBorder.Width = r.Width;
        _cropBorder.Height = r.Height;
    }

    private void CancelCropSelection()
    {
        if (_cropBorder is null) return;
        var border = _cropBorder;
        _cropBorder = null;
        _activeCropEdge = CropEdge.None;
        AnnotationCanvas.Children.Remove(border);
        if (ReferenceEquals(Mouse.Captured, AnnotationCanvas))
            AnnotationCanvas.ReleaseMouseCapture();
        UpdateCanvasCursor();
    }

    private void FinishCropSelection()
    {
        if (_cropBorder is null) return;
        var border = _cropBorder;
        var edge = _activeCropEdge;
        var rect = _cropRect;
        _cropBorder = null;
        _activeCropEdge = CropEdge.None;
        AnnotationCanvas.Children.Remove(border);
        UpdateCanvasCursor();

        if (_current is null) return;
        double canvasW = AnnotationCanvas.ActualWidth;
        double canvasH = AnnotationCanvas.ActualHeight;
        if (canvasW <= 0 || canvasH <= 0) return;

        if (rect.Width < 8 || rect.Height < 8) return;
        // If dragging from an edge/corner, ignore accidental tiny nudges (< 4 DIPs trimmed).
        if (edge != CropEdge.None &&
            Math.Abs(rect.Width - canvasW) < 4 &&
            Math.Abs(rect.Height - canvasH) < 4)
            return;

        var flattened = GetOutputImage();
        if (flattened is null) return;

        double sx = flattened.PixelWidth / canvasW;
        double sy = flattened.PixelHeight / canvasH;
        int x1 = Math.Clamp((int)Math.Round(rect.X * sx), 0, flattened.PixelWidth);
        int y1 = Math.Clamp((int)Math.Round(rect.Y * sy), 0, flattened.PixelHeight);
        int x2 = Math.Clamp((int)Math.Round((rect.X + rect.Width) * sx), 0, flattened.PixelWidth);
        int y2 = Math.Clamp((int)Math.Round((rect.Y + rect.Height) * sy), 0, flattened.PixelHeight);
        if (x2 - x1 < 4 || y2 - y1 < 4) return;
        if (x1 == 0 && y1 == 0 && x2 == flattened.PixelWidth && y2 == flattened.PixelHeight) return;

        _cropHistory.Push(flattened);
        var cropped = ScreenCapture.Crop(flattened, new Int32Rect(x1, y1, x2 - x1, y2 - y1));
        SetCurrent(cropped, clearHistory: false);
        if (TryCopyToClipboard())
            ShowToast(L10n.ToastCropped);
    }

    private Point ClampToCanvas(Point p) => new(
        Math.Clamp(p.X, 0, Math.Max(0, AnnotationCanvas.ActualWidth)),
        Math.Clamp(p.Y, 0, Math.Max(0, AnnotationCanvas.ActualHeight)));

    internal Shapes.Path CreateArrow(Point start)
    {
        var path = new Shapes.Path
        {
            Tag = new ArrowData { Start = start, End = start, Color = _textColor, SizeIndex = _textSizeIndex },
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Cursor = Cursors.SizeAll,
            Effect = AnnotationShadow()
        };
        ApplyArrowStyle(path);

        path.MouseLeftButtonDown += (_, e) =>
        {
            if (_drawingArrow != null || _drawingPen != null || _drawingHighlight != null || _drawingBlur != null || _tool is AnnotationTool.Crop or AnnotationTool.Eraser) return;
            EndTextEditing();
            SelectTextHolder(null);
            SelectPen(null);
            SelectHighlight(null);
            SelectBlur(null);
            SelectArrow(path);
            var d = (ArrowData)path.Tag;
            _draggingArrow = path;
            _dragStart = e.GetPosition(AnnotationCanvas);
            _arrowOriginStart = d.Start;
            _arrowOriginEnd = d.End;
            path.CaptureMouse();
            e.Handled = true;
        };
        path.MouseMove += (_, e) =>
        {
            if (_draggingArrow != path) return;
            var delta = e.GetPosition(AnnotationCanvas) - _dragStart;
            var d = (ArrowData)path.Tag;
            d.Start = _arrowOriginStart + delta;
            d.End = _arrowOriginEnd + delta;
            UpdateArrowGeometry(path);
        };
        path.MouseLeftButtonUp += (_, e) =>
        {
            if (_draggingArrow != path) return;
            _draggingArrow = null;
            path.ReleaseMouseCapture();
            e.Handled = true;
        };

        AnnotationCanvas.Children.Add(path);
        _undoStack.Push(new UndoRecord(path, -1, WasErased: false));
        return path;
    }

    /// <summary>Applies the toolbar's current color/size to an arrow.</summary>
    private void ApplyArrowStyle(Shapes.Path path)
    {
        var d = (ArrowData)path.Tag;
        d.Color = _textColor;
        d.SizeIndex = _textSizeIndex;
        var brush = Frozen(d.Color);
        path.Stroke = brush;
        path.Fill = brush;
        path.StrokeThickness = ArrowThickness(d.SizeIndex);
        UpdateArrowGeometry(path);
    }

    /// <summary>Arrow thickness follows the shared size control (24 → 4 px, 80 → ~13 px).</summary>
    internal static double ArrowThickness(int sizeIndex) => Math.Max(2, TextSizes[sizeIndex] / 6);

    internal static void UpdateArrowGeometry(Shapes.Path path)
    {
        var d = (ArrowData)path.Tag;
        var geometry = new PathGeometry();
        Vector v = d.End - d.Start;
        double length = v.Length;
        if (length >= 0.5)
        {
            v /= length;
            double thickness = ArrowThickness(d.SizeIndex);
            double headLength = Math.Min(length, Math.Max(10, thickness * 3.5));
            double headHalfWidth = headLength * 0.6;
            Point headBase = d.End - v * headLength;
            var normal = new Vector(-v.Y, v.X);

            // Shaft (stroke only), stopping inside the head so the tip stays sharp.
            var shaft = new PathFigure { StartPoint = d.Start, IsFilled = false };
            shaft.Segments.Add(new LineSegment(headBase + v * Math.Min(thickness, headLength / 2), true));
            geometry.Figures.Add(shaft);

            // Filled triangular head.
            var head = new PathFigure { StartPoint = d.End, IsClosed = true, IsFilled = true };
            head.Segments.Add(new LineSegment(headBase + normal * headHalfWidth, true));
            head.Segments.Add(new LineSegment(headBase - normal * headHalfWidth, true));
            geometry.Figures.Add(head);
        }
        path.Data = geometry;
    }

    internal Shapes.Path CreatePen(Point start)
    {
        Point clamped = ClampToCanvas(start);
        var path = new Shapes.Path
        {
            Tag = new PenData { Points = [clamped, clamped], Color = _textColor, SizeIndex = _textSizeIndex },
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Cursor = Cursors.SizeAll,
            Effect = AnnotationShadow()
        };
        ApplyPenStyle(path);

        path.MouseLeftButtonDown += (_, e) =>
        {
            if (_drawingPen != null || _drawingHighlight != null || _drawingArrow != null || _drawingBlur != null || _tool is AnnotationTool.Crop or AnnotationTool.Eraser) return;
            EndTextEditing();
            SelectTextHolder(null);
            SelectArrow(null);
            SelectHighlight(null);
            SelectBlur(null);
            SelectPen(path);
            var d = (PenData)path.Tag;
            _draggingPen = path;
            _dragStart = e.GetPosition(AnnotationCanvas);
            _penOriginPoints = [.. d.Points];
            path.CaptureMouse();
            e.Handled = true;
        };
        path.MouseMove += (_, e) =>
        {
            if (_draggingPen != path || _penOriginPoints is null) return;
            var delta = e.GetPosition(AnnotationCanvas) - _dragStart;
            var d = (PenData)path.Tag;
            for (int i = 0; i < _penOriginPoints.Count && i < d.Points.Count; i++)
                d.Points[i] = _penOriginPoints[i] + delta;
            UpdatePenGeometry(path);
        };
        path.MouseLeftButtonUp += (_, e) =>
        {
            if (_draggingPen != path) return;
            _draggingPen = null;
            _penOriginPoints = null;
            path.ReleaseMouseCapture();
            e.Handled = true;
        };

        AnnotationCanvas.Children.Add(path);
        _undoStack.Push(new UndoRecord(path, -1, WasErased: false));
        return path;
    }

    private void ApplyPenStyle(Shapes.Path path)
    {
        var d = (PenData)path.Tag;
        d.Color = _textColor;
        d.SizeIndex = _textSizeIndex;
        path.Stroke = Frozen(d.Color);
        path.StrokeThickness = PenThickness(d.SizeIndex);
        UpdatePenGeometry(path);
    }

    /// <summary>Pen stroke width follows the shared size control (12 → 2 px, 24 → 4 px, 80 → ~13 px).</summary>
    internal static double PenThickness(int sizeIndex) => Math.Max(2, TextSizes[sizeIndex] / 6);

    internal static void UpdatePenGeometry(Shapes.Path path)
    {
        var d = (PenData)path.Tag;
        var geometry = new PathGeometry();
        if (d.Points.Count >= 2)
        {
            var fig = new PathFigure { StartPoint = d.Points[0], IsFilled = false, IsClosed = false };
            for (int i = 1; i < d.Points.Count; i++)
                fig.Segments.Add(new LineSegment(d.Points[i], true));
            geometry.Figures.Add(fig);
        }
        path.Data = geometry;
    }

    internal Shapes.Path CreateHighlight(Point start)
    {
        Point clamped = ClampToCanvas(start);
        var path = new Shapes.Path
        {
            Tag = new HighlightData { Points = [clamped, clamped], Color = _textColor, SizeIndex = _textSizeIndex },
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Opacity = 0.42,
            Cursor = Cursors.SizeAll
        };
        ApplyHighlightStyle(path);

        path.MouseLeftButtonDown += (_, e) =>
        {
            if (_drawingHighlight != null || _drawingPen != null || _drawingArrow != null || _drawingBlur != null || _tool is AnnotationTool.Crop or AnnotationTool.Eraser) return;
            EndTextEditing();
            SelectTextHolder(null);
            SelectArrow(null);
            SelectPen(null);
            SelectBlur(null);
            SelectHighlight(path);
            var d = (HighlightData)path.Tag;
            _draggingHighlight = path;
            _dragStart = e.GetPosition(AnnotationCanvas);
            _highlightOriginPoints = [.. d.Points];
            path.CaptureMouse();
            e.Handled = true;
        };
        path.MouseMove += (_, e) =>
        {
            if (_draggingHighlight != path || _highlightOriginPoints is null) return;
            var delta = e.GetPosition(AnnotationCanvas) - _dragStart;
            var d = (HighlightData)path.Tag;
            for (int i = 0; i < _highlightOriginPoints.Count && i < d.Points.Count; i++)
                d.Points[i] = _highlightOriginPoints[i] + delta;
            UpdateHighlightGeometry(path);
        };
        path.MouseLeftButtonUp += (_, e) =>
        {
            if (_draggingHighlight != path) return;
            _draggingHighlight = null;
            _highlightOriginPoints = null;
            path.ReleaseMouseCapture();
            e.Handled = true;
        };

        AnnotationCanvas.Children.Add(path);
        _undoStack.Push(new UndoRecord(path, -1, WasErased: false));
        return path;
    }

    /// <summary>Blur kernel radius for strength level 1–10 (3 px → 38 px).</summary>
    internal static int BlurRadius(int level) => BlurRadii[Math.Clamp(level, MinRedactionStrength, MaxRedactionStrength) - 1];

    /// <summary>Mosaic tile size for strength level 1–10 (4 px → 44 px).</summary>
    internal static int MosaicBlockSize(int level) => MosaicBlockSizes[Math.Clamp(level, MinRedactionStrength, MaxRedactionStrength) - 1];

    private void StartBlurSelection(Point start, bool isMosaic = false)
    {
        _blurStart = ClampToCanvas(start);
        var rect = new Rect(_blurStart.X, _blurStart.Y, 0, 0);
        int strength = isMosaic ? _mosaicStrength : _blurStrength;
        _drawingBlur = CreateBlurElement(rect, strength, isMosaic, renderPixels: false);
        AnnotationCanvas.Children.Add(_drawingBlur);
    }

    private void UpdateBlurSelection(Point current)
    {
        if (_drawingBlur is null || _drawingBlur.Tag is not BlurData d) return;
        Point end = ClampToCanvas(current);
        double x = Math.Min(_blurStart.X, end.X);
        double y = Math.Min(_blurStart.Y, end.Y);
        double w = Math.Abs(end.X - _blurStart.X);
        double h = Math.Abs(end.Y - _blurStart.Y);
        d.Rect = new Rect(x, y, w, h);
        ApplyBlurBounds(_drawingBlur, d.Rect);
    }

    private void FinishBlurSelection()
    {
        if (_drawingBlur is null) return;
        var blur = _drawingBlur;
        _drawingBlur = null;

        if (blur.Tag is not BlurData d || d.Rect.Width < 6 || d.Rect.Height < 6)
        {
            AnnotationCanvas.Children.Remove(blur);
            return;
        }

        ApplyBlurImage(blur);
        _undoStack.Push(new UndoRecord(blur, -1, WasErased: false));
        SelectBlur(blur);
    }

    internal Border CreateBlur(Rect rect) => CreateRedaction(rect, isMosaic: false);

    internal Border CreateMosaic(Rect rect) => CreateRedaction(rect, isMosaic: true);

    private Border CreateRedaction(Rect rect, bool isMosaic)
    {
        var clamped = new Rect(
            Math.Clamp(rect.X, 0, Math.Max(0, AnnotationCanvas.ActualWidth)),
            Math.Clamp(rect.Y, 0, Math.Max(0, AnnotationCanvas.ActualHeight)),
            Math.Max(1, rect.Width),
            Math.Max(1, rect.Height));
        int strength = isMosaic ? _mosaicStrength : _blurStrength;
        var holder = CreateBlurElement(clamped, strength, isMosaic, renderPixels: true);
        AnnotationCanvas.Children.Add(holder);
        _undoStack.Push(new UndoRecord(holder, -1, WasErased: false));
        return holder;
    }

    private Border CreateBlurElement(Rect rect, int strength, bool isMosaic, bool renderPixels)
    {
        var image = new Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(image, isMosaic ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

        var holder = new Border
        {
            Tag = new BlurData { Rect = rect, Strength = strength, IsMosaic = isMosaic },
            Child = image,
            Background = Frozen(Color.FromArgb(0x38, 0x8B, 0x5C, 0xF6)),
            BorderThickness = new Thickness(1),
            BorderBrush = renderPixels ? Brushes.Transparent : FocusChromeBrush,
            CornerRadius = new CornerRadius(2),
            ClipToBounds = true,
            Cursor = Cursors.SizeAll
        };
        ApplyBlurBounds(holder, rect);

        holder.MouseEnter += (_, _) => UpdateChrome(holder);
        holder.MouseLeave += (_, _) => UpdateChrome(holder);
        holder.MouseLeftButtonDown += (_, e) =>
        {
            if (_drawingBlur != null || _drawingArrow != null || _drawingPen != null || _drawingHighlight != null ||
                _tool is AnnotationTool.Crop or AnnotationTool.Eraser)
                return;
            EndTextEditing();
            SelectTextHolder(null);
            SelectArrow(null);
            SelectPen(null);
            SelectHighlight(null);
            SelectBlur(holder);
            _draggingBlur = holder;
            _dragStart = e.GetPosition(AnnotationCanvas);
            _dragOrigin = new Point(Canvas.GetLeft(holder), Canvas.GetTop(holder));
            holder.CaptureMouse();
            e.Handled = true;
        };
        holder.MouseMove += (_, e) =>
        {
            if (_draggingBlur != holder || holder.Tag is not BlurData d) return;
            var delta = e.GetPosition(AnnotationCanvas) - _dragStart;
            double maxX = Math.Max(0, AnnotationCanvas.ActualWidth - d.Rect.Width);
            double maxY = Math.Max(0, AnnotationCanvas.ActualHeight - d.Rect.Height);
            double nx = Math.Clamp(_dragOrigin.X + delta.X, 0, maxX);
            double ny = Math.Clamp(_dragOrigin.Y + delta.Y, 0, maxY);
            d.Rect = new Rect(nx, ny, d.Rect.Width, d.Rect.Height);
            ApplyBlurBounds(holder, d.Rect);
        };
        holder.MouseLeftButtonUp += (_, e) =>
        {
            if (_draggingBlur != holder) return;
            _draggingBlur = null;
            holder.ReleaseMouseCapture();
            ApplyBlurImage(holder);
            e.Handled = true;
        };

        if (renderPixels) ApplyBlurImage(holder);
        return holder;
    }

    private static void ApplyBlurBounds(Border holder, Rect rect)
    {
        Canvas.SetLeft(holder, rect.X);
        Canvas.SetTop(holder, rect.Y);
        holder.Width = rect.Width;
        holder.Height = rect.Height;
    }

    private void ApplyBlurImage(Border holder)
    {
        if (_current is null || holder.Tag is not BlurData d || holder.Child is not Image img) return;
        double canvasW = AnnotationCanvas.ActualWidth > 0 ? AnnotationCanvas.ActualWidth : AnnotationCanvas.Width;
        double canvasH = AnnotationCanvas.ActualHeight > 0 ? AnnotationCanvas.ActualHeight : AnnotationCanvas.Height;
        if (double.IsNaN(canvasW) || double.IsNaN(canvasH) || canvasW <= 0 || canvasH <= 0) return;

        double sx = _current.PixelWidth / canvasW;
        double sy = _current.PixelHeight / canvasH;
        int x1 = Math.Clamp((int)Math.Round(d.Rect.X * sx), 0, Math.Max(0, _current.PixelWidth - 1));
        int y1 = Math.Clamp((int)Math.Round(d.Rect.Y * sy), 0, Math.Max(0, _current.PixelHeight - 1));
        int x2 = Math.Clamp((int)Math.Round((d.Rect.X + d.Rect.Width) * sx), x1 + 1, _current.PixelWidth);
        int y2 = Math.Clamp((int)Math.Round((d.Rect.Y + d.Rect.Height) * sy), y1 + 1, _current.PixelHeight);

        var pixelRect = new Int32Rect(x1, y1, x2 - x1, y2 - y1);
        if (d.IsMosaic)
        {
            int blockPx = Math.Max(2, (int)Math.Round(MosaicBlockSize(d.Strength) * Math.Max(sx, sy)));
            img.Source = ScreenCapture.Mosaic(_current, pixelRect, blockPx);
        }
        else
        {
            int radiusPx = Math.Max(2, (int)Math.Round(BlurRadius(d.Strength) * Math.Max(sx, sy)));
            img.Source = ScreenCapture.Blur(_current, pixelRect, radiusPx);
        }
        holder.Background = Brushes.Transparent;
        UpdateChrome(holder);
    }

    internal void SelectBlur(Border? blur)
    {
        _selectedBlur = blur;
        if (blur?.Tag is BlurData d)
        {
            if (d.IsMosaic) _mosaicStrength = d.Strength;
            else _blurStrength = d.Strength;
        }
        UpdateToolUi();
        RefreshChrome();
    }

    /// <summary>Eraser hit radius follows the shared size control (12 → 8 px, 24 → 11 px, 80 → 36 px).</summary>
    internal static double EraserRadius(int sizeIndex) => Math.Max(8, TextSizes[sizeIndex] / 2.2);

    internal int EraseAt(Point pos)
    {
        double radius = EraserRadius(_textSizeIndex);
        int erased = 0;

        for (int i = AnnotationCanvas.Children.Count - 1; i >= 0; i--)
        {
            var child = AnnotationCanvas.Children[i];
            if (child == _cropBorder) continue;

            if (HitTestAnnotation(child, pos, radius))
            {
                AnnotationCanvas.Children.RemoveAt(i);
                ClearSelectionIfMatches(child);
                _undoStack.Push(new UndoRecord(child, i, WasErased: true));
                erased++;
            }
        }

        if (erased > 0) UpdateToolUi();
        return erased;
    }

    private void EraseAlong(Point from, Point to)
    {
        Vector delta = to - from;
        double dist = delta.Length;
        double step = Math.Max(4, EraserRadius(_textSizeIndex) * 0.5);
        int steps = Math.Max(1, (int)Math.Ceiling(dist / step));
        for (int s = 1; s <= steps; s++)
        {
            double t = (double)s / steps;
            EraseAt(new Point(from.X + delta.X * t, from.Y + delta.Y * t));
        }
    }

    private static bool HitTestAnnotation(UIElement element, Point pos, double radius)
    {
        if (element is Shapes.Path path)
        {
            switch (path.Tag)
            {
                case PenData pen:
                    return DistanceToPolyline(pos, pen.Points) <= radius + PenThickness(pen.SizeIndex) / 2.0;
                case HighlightData hl:
                    return DistanceToPolyline(pos, hl.Points) <= radius + HighlightThickness(hl.SizeIndex) / 2.0;
                case ArrowData arrow:
                    return DistanceToSegment(pos, arrow.Start, arrow.End) <= radius + Math.Max(ArrowThickness(arrow.SizeIndex), 8.0);
            }
        }
        else if (element is Border holder)
        {
            double left = Canvas.GetLeft(holder);
            double top = Canvas.GetTop(holder);
            if (double.IsNaN(left) || double.IsNaN(top)) return false;
            double width = holder.ActualWidth > 0 ? holder.ActualWidth : holder.DesiredSize.Width;
            double height = holder.ActualHeight > 0 ? holder.ActualHeight : holder.DesiredSize.Height;
            var rect = new Rect(left, top, Math.Max(width, 16), Math.Max(height, 16));
            rect.Inflate(radius, radius);
            return rect.Contains(pos);
        }
        return false;
    }

    private static double DistanceToPolyline(Point p, List<Point> points)
    {
        if (points.Count == 0) return double.PositiveInfinity;
        if (points.Count == 1) return (p - points[0]).Length;

        double best = double.PositiveInfinity;
        for (int i = 1; i < points.Count; i++)
        {
            double d = DistanceToSegment(p, points[i - 1], points[i]);
            if (d < best) best = d;
        }
        return best;
    }

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        Vector ab = b - a;
        double lenSq = ab.LengthSquared;
        if (lenSq < 1e-6) return (p - a).Length;
        double t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lenSq, 0.0, 1.0);
        var closest = new Point(a.X + ab.X * t, a.Y + ab.Y * t);
        return (p - closest).Length;
    }

    private void UpdateEraserIndicator(Point pos)
    {
        double radius = EraserRadius(_textSizeIndex);
        if (_eraserIndicator is null)
        {
            _eraserIndicator = new Shapes.Ellipse
            {
                Stroke = Brushes.White,
                StrokeThickness = 1.5,
                Fill = Frozen(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                IsHitTestVisible = false,
                Effect = AnnotationShadow()
            };
            OverlayCanvas.Children.Add(_eraserIndicator);
        }
        _eraserIndicator.Width = radius * 2;
        _eraserIndicator.Height = radius * 2;
        Canvas.SetLeft(_eraserIndicator, pos.X - radius);
        Canvas.SetTop(_eraserIndicator, pos.Y - radius);
        _eraserIndicator.Visibility = Visibility.Visible;
    }

    private void HideEraserIndicator()
    {
        if (_eraserIndicator != null)
            _eraserIndicator.Visibility = Visibility.Collapsed;
    }

    private void ApplyHighlightStyle(Shapes.Path path)
    {
        var d = (HighlightData)path.Tag;
        d.Color = _textColor;
        d.SizeIndex = _textSizeIndex;
        path.Stroke = Frozen(d.Color);
        path.StrokeThickness = HighlightThickness(d.SizeIndex);
        UpdateHighlightGeometry(path);
    }

    /// <summary>Highlighter band height follows the shared size control (12 → 12 px, 24 → 23 px, 80 → 76 px).</summary>
    internal static double HighlightThickness(int sizeIndex) => Math.Max(12, TextSizes[sizeIndex] * 0.95);

    internal static void UpdateHighlightGeometry(Shapes.Path path)
    {
        var d = (HighlightData)path.Tag;
        var geometry = new PathGeometry();
        if (d.Points.Count >= 2)
        {
            var fig = new PathFigure { StartPoint = d.Points[0], IsFilled = false, IsClosed = false };
            for (int i = 1; i < d.Points.Count; i++)
                fig.Segments.Add(new LineSegment(d.Points[i], true));
            geometry.Figures.Add(fig);
        }
        path.Data = geometry;
    }

    private void SelectTextHolder(Border? holder)
    {
        _selectedTextHolder = holder;
        if (holder?.Child is TextBox box)
        {
            if (box.Foreground is SolidColorBrush b) _textColor = b.Color;
            int idx = Array.IndexOf(TextSizes, box.FontSize);
            if (idx >= 0) _textSizeIndex = idx;
            UpdateToolUi();
        }
        RefreshChrome();
    }

    internal void SelectArrow(Shapes.Path? arrow)
    {
        _selectedArrow = arrow;
        if (arrow?.Tag is ArrowData d)
        {
            // Reflect the selected arrow's style in the toolbar.
            _textColor = d.Color;
            _textSizeIndex = d.SizeIndex;
            UpdateToolUi();
        }
        RefreshChrome();
    }

    internal void SelectPen(Shapes.Path? pen)
    {
        _selectedPen = pen;
        if (pen?.Tag is PenData d)
        {
            _textColor = d.Color;
            _textSizeIndex = d.SizeIndex;
            UpdateToolUi();
        }
        RefreshChrome();
    }

    internal void SelectHighlight(Shapes.Path? highlight)
    {
        _selectedHighlight = highlight;
        if (highlight?.Tag is HighlightData d)
        {
            _textColor = d.Color;
            _textSizeIndex = d.SizeIndex;
            UpdateToolUi();
        }
        RefreshChrome();
    }

    private static System.Windows.Media.Effects.DropShadowEffect AnnotationShadow() =>
        new() { BlurRadius = 3, ShadowDepth = 1, Opacity = 0.55, Color = Colors.Black };

    private static System.Windows.Media.Effects.DropShadowEffect SelectionGlow() =>
        new() { BlurRadius = 12, ShadowDepth = 0, Opacity = 1, Color = Color.FromRgb(0x8B, 0x5C, 0xF6) };

    /// <summary>Updates selection / hover visuals of every annotation (hidden while exporting).</summary>
    private void RefreshChrome()
    {
        foreach (var child in AnnotationCanvas.Children)
        {
            if (child is Border holder && holder != _cropBorder) UpdateChrome(holder);
            else if (child is Shapes.Path path && path.Tag is ArrowData)
                path.Effect = !_exporting && path == _selectedArrow ? SelectionGlow() : AnnotationShadow();
            else if (child is Shapes.Path pen && pen.Tag is PenData)
                pen.Effect = !_exporting && pen == _selectedPen ? SelectionGlow() : AnnotationShadow();
            else if (child is Shapes.Path highlight && highlight.Tag is HighlightData)
                highlight.Effect = !_exporting && highlight == _selectedHighlight ? SelectionGlow() : null;
        }
    }

    private void AddTextAnnotation(Point at)
    {
        var box = new TextBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            AcceptsReturn = true,
            MinWidth = 12,
            FontFamily = new FontFamily("Segoe UI"),
            FontWeight = FontWeights.Bold,
            SelectionBrush = FocusChromeBrush,
            Effect = AnnotationShadow()
        };
        ApplyTextStyle(box);

        // The border is the move handle (drag its edge) and shows the editing chrome.
        var holder = new Border
        {
            Child = box,
            Padding = new Thickness(6, 3, 6, 3),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(4),
            Cursor = Cursors.SizeAll,
            ToolTip = null
        };
        Canvas.SetLeft(holder, at.X - 7);
        Canvas.SetTop(holder, at.Y - box.FontSize * 0.7);

        box.GotKeyboardFocus += (_, _) =>
        {
            SelectArrow(null);
            SelectPen(null);
            SelectHighlight(null);
            SelectBlur(null);
            _activeText = box;
            _selectedTextHolder = holder;
            // Reflect this text's style in the toolbar.
            if (box.Foreground is SolidColorBrush b) _textColor = b.Color;
            int idx = Array.IndexOf(TextSizes, box.FontSize);
            if (idx >= 0) _textSizeIndex = idx;
            UpdateToolUi();
            RefreshChrome();
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            if (_activeText == box) _activeText = null;
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                if (_selectedTextHolder == holder) _selectedTextHolder = null;
                AnnotationCanvas.Children.Remove(holder);
            }
            else
            {
                UpdateChrome(holder);
            }
        };
        holder.MouseEnter += (_, _) => UpdateChrome(holder);
        holder.MouseLeave += (_, _) => UpdateChrome(holder);

        holder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource != holder || _tool is AnnotationTool.Crop or AnnotationTool.Eraser) return; // clicks on the text itself go to the TextBox
            EndTextEditing();
            SelectArrow(null);
            SelectPen(null);
            SelectHighlight(null);
            SelectBlur(null);
            SelectTextHolder(holder);
            _dragging = holder;
            _dragMoved = false;
            _dragStart = e.GetPosition(AnnotationCanvas);
            _dragOrigin = new Point(Canvas.GetLeft(holder), Canvas.GetTop(holder));
            holder.CaptureMouse();
            e.Handled = true;
        };
        holder.MouseMove += (_, e) =>
        {
            if (_dragging != holder) return;
            var delta = e.GetPosition(AnnotationCanvas) - _dragStart;
            if (Math.Abs(delta.X) + Math.Abs(delta.Y) > 2) _dragMoved = true;
            Canvas.SetLeft(holder, _dragOrigin.X + delta.X);
            Canvas.SetTop(holder, _dragOrigin.Y + delta.Y);
        };
        holder.MouseLeftButtonUp += (_, e) =>
        {
            if (_dragging != holder) return;
            _dragging = null;
            holder.ReleaseMouseCapture();
            if (!_dragMoved && e.ClickCount >= 2)
            {
                box.Focus();
                box.CaretIndex = box.Text.Length;
            }
            e.Handled = true;
        };

        box.Loaded += (_, _) =>
        {
            box.Focus();
            Keyboard.Focus(box);
        };
        AnnotationCanvas.Children.Add(holder);
        _undoStack.Push(new UndoRecord(holder, -1, WasErased: false));
    }

    private void UpdateChrome(Border holder)
    {
        if (holder == _drawingBlur)
        {
            holder.BorderBrush = FocusChromeBrush;
            return;
        }
        holder.BorderBrush =
            _exporting ? Brushes.Transparent :
            holder.IsKeyboardFocusWithin || holder == _selectedTextHolder || holder == _selectedBlur ? FocusChromeBrush :
            holder.IsMouseOver ? HoverChromeBrush :
            Brushes.Transparent;
    }

    private bool IsEditingText(out TextBox? box)
    {
        box = Keyboard.FocusedElement as TextBox;
        return box?.Parent is Border b && AnnotationCanvas.Children.Contains(b);
    }

    private void EndTextEditing()
    {
        if (!IsEditingText(out _)) return;
        Keyboard.ClearFocus();
        Focus();
    }

    /// <summary>The captured image with all annotations burned in at full pixel resolution.</summary>
    internal BitmapSource? GetOutputImage()
    {
        if (_current is null) return null;

        EndTextEditing();
        foreach (var empty in AnnotationCanvas.Children.OfType<Border>()
                     .Where(h => h.Child is TextBox t && string.IsNullOrWhiteSpace(t.Text)).ToList())
            AnnotationCanvas.Children.Remove(empty);

        double w = AnnotationCanvas.ActualWidth, h = AnnotationCanvas.ActualHeight;
        if (AnnotationCanvas.Children.Count == 0 || w <= 0 || h <= 0) return _current;

        _exporting = true;
        try
        {
            RefreshChrome();
            AnnotationCanvas.UpdateLayout();

            int pw = _current.PixelWidth, ph = _current.PixelHeight;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(_current, new Rect(0, 0, pw, ph));
                // Canvas is laid out in DIPs; scale it up to the bitmap's physical pixels.
                dc.PushTransform(new ScaleTransform(pw / w, ph / h));
                dc.DrawRectangle(new VisualBrush(AnnotationCanvas)
                {
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = new Rect(0, 0, w, h)
                }, null, new Rect(0, 0, w, h));
                dc.Pop();
            }

            var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var result = new WriteableBitmap(new FormatConvertedBitmap(rtb, PixelFormats.Bgr32, null, 0));
            result.Freeze();
            return result;
        }
        finally
        {
            _exporting = false;
            RefreshChrome();
        }
    }

    #endregion

    #region Audio & video recording

    private readonly AudioRecorder _recorder = new();
    private readonly VideoRecorder _videoRecorder = new();
    private readonly System.Windows.Threading.DispatcherTimer _recordingTimer =
        new() { Interval = TimeSpan.FromMilliseconds(50) };
    private RecordingOverlayWindow? _videoOverlay;
    private bool _audioBusy;
    private bool _videoBusy;
    private double _level;

    public bool IsRecording => _recorder.IsRecording;
    public bool IsVideoRecording => _videoRecorder.IsRecording;

    /// <summary>Raised when audio recording starts (true) or stops (false); used by the tray menu.</summary>
    public event EventHandler<bool>? RecordingStateChanged;

    /// <summary>Raised when video recording starts (true) or stops (false); used by the tray menu.</summary>
    public event EventHandler<bool>? VideoRecordingStateChanged;

    private void InitRecording()
    {
        _recordingTimer.Tick += (_, _) => UpdateRecordingTick();
        _recorder.StoppedUnexpectedly += (_, _) => Dispatcher.InvokeAsync(async () =>
        {
            if (_audioBusy) return;
            ShowFromTray();
            MessageBox.Show(this, "Recording stopped because the audio output device changed or became unavailable.\n" +
                                  "You can still save what was recorded so far.", "Capture Everything",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            await StopRecordingAsync();
        });
        _videoRecorder.StoppedUnexpectedly += (_, ex) => Dispatcher.InvokeAsync(async () =>
        {
            if (_videoBusy) return;
            CloseVideoOverlay();
            ShowFromTray();
            MessageBox.Show(this,
                $"Video recording stopped unexpectedly:\n{ex.Message}\n\nYou can still save what was recorded so far.",
                "Capture Everything", MessageBoxButton.OK, MessageBoxImage.Warning);
            await StopVideoRecordingAsync();
        });
    }

    private async void RecordButton_Click(object sender, RoutedEventArgs e) => await ToggleRecordingAsync();
    private async void VideoButton_Click(object sender, RoutedEventArgs e) => await ToggleVideoRecordingAsync();

    internal async Task ToggleRecordingAsync()
    {
        if (_audioBusy || _videoRecorder.IsRecording || _videoBusy) return;
        if (_recorder.IsRecording) await StopRecordingAsync();
        else StartRecording();
    }

    internal async Task ToggleVideoRecordingAsync()
    {
        if (_videoBusy || _audioBusy || _recorder.IsRecording) return;
        if (_videoRecorder.IsRecording) await StopVideoRecordingAsync();
        else await StartVideoRecordingAsync();
    }

    private void StartRecording()
    {
        try
        {
            _recorder.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not start audio recording:\n{ex.Message}", "Capture Everything",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        SetRecordingUi(true);
        ShowToast(L10n.ToastRecordingAudio);
    }

    /// <summary>Stops audio recording and (unless <paramref name="save"/> is false) asks where to save the MP3.</summary>
    private async Task StopRecordingAsync(bool save = true)
    {
        if (_audioBusy) return;
        _audioBusy = true;
        RecordButton.IsEnabled = false;
        try
        {
            var duration = _recorder.Elapsed;
            string? wav = await _recorder.StopAsync();
            SetRecordingUi(false);

            if (!save) return;
            if (wav is null)
            {
                ShowToast(L10n.ToastNothingRecorded);
                return;
            }
            await SaveRecordingAsync(wav, duration);
        }
        finally
        {
            _recorder.DeleteTempFile();
            RecordButton.IsEnabled = !_videoRecorder.IsRecording;
            _audioBusy = false;
        }
    }

    private async Task SaveRecordingAsync(string wav, TimeSpan duration)
    {
        string? target = PromptSaveRecordingPath(
            Environment.SpecialFolder.MyMusic, "Recordings",
            L10n.SaveAudioTitle(FormatDuration(duration)),
            "Recording", ".mp3", "MP3 audio (*.mp3)|*.mp3",
            L10n.DiscardAudioQuestion, L10n.ToastAudioDiscarded);
        if (target is null) return;

        string previousInfo = InfoText.Text;
        InfoText.Text = L10n.SavingMp3;
        try
        {
            await Task.Run(() => AudioRecorder.EncodeMp3(wav, target));
            RecordSavedItem(target, SavedItemKind.Audio, FormatDuration(duration));
            ShowToast(L10n.ToastSaved(Path.GetFileName(target)));
        }
        catch (Exception ex)
        {
            AudioRecorder.DeleteFileBestEffort(target);
            string wavTarget = Path.ChangeExtension(target, ".wav");
            if (MessageBox.Show(this,
                    $"Could not create the MP3 file:\n{ex.Message}\n\n" +
                    $"Save the recording as a WAV file instead?\n{wavTarget}", "Capture Everything",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try
                {
                    File.Copy(wav, wavTarget, overwrite: true);
                    RecordSavedItem(wavTarget, SavedItemKind.Audio, FormatDuration(duration));
                    ShowToast(L10n.ToastSaved(Path.GetFileName(wavTarget)));
                }
                catch (Exception copyEx)
                {
                    MessageBox.Show(this, $"Could not save the file:\n{copyEx.Message}", "Capture Everything",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        finally
        {
            InfoText.Text = previousInfo;
        }
    }

    private async Task StartVideoRecordingAsync()
    {
        if (_videoBusy || _recorder.IsRecording || _videoRecorder.IsRecording) return;
        bool wasVisible = IsVisible;
        var previousState = WindowState;

        var selection = await SelectRegionOnScreenAsync(
            forVideo: true, showAfterSelection: false, "Could not select video region:");
        if (selection is not var (_, bounds, r)) return;

        var region = new Int32Rect(bounds.X + r.X, bounds.Y + r.Y, r.Width, r.Height);
        try
        {
            _videoRecorder.Start(region);
        }
        catch (Exception ex)
        {
            if (wasVisible) RestoreWindow(previousState);
            MessageBox.Show($"Could not start video recording:\n{ex.Message}", "Capture Everything",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _videoOverlay = new RecordingOverlayWindow(region);
        _videoOverlay.StopRequested += async (_, _) => await StopVideoRecordingAsync();
        _videoOverlay.ShowOverlay();
        SetVideoRecordingUi(true);
    }

    private async Task StopVideoRecordingAsync(bool save = true)
    {
        if (_videoBusy) return;
        _videoBusy = true;
        VideoButton.IsEnabled = false;
        CloseVideoOverlay();

        try
        {
            var duration = _videoRecorder.Elapsed;
            var region = _videoRecorder.Region;
            string? mp4 = await _videoRecorder.StopAsync();
            SetVideoRecordingUi(false);

            if (!save) return;

            ShowFromTray();
            if (mp4 is null)
            {
                ShowToast(L10n.ToastNothingRecorded);
                return;
            }
            await SaveVideoRecordingAsync(mp4, duration, region);
        }
        finally
        {
            _videoRecorder.DeleteTempFile();
            VideoButton.IsEnabled = !_recorder.IsRecording;
            _videoBusy = false;
        }
    }

    private async Task SaveVideoRecordingAsync(string mp4, TimeSpan duration, Int32Rect region)
    {
        string? target = PromptSaveRecordingPath(
            Environment.SpecialFolder.MyVideos, "Captures",
            L10n.SaveVideoTitle(FormatDuration(duration)),
            "Video", ".mp4", "MP4 video (*.mp4)|*.mp4",
            L10n.DiscardVideoQuestion, L10n.ToastVideoDiscarded);
        if (target is null) return;

        string previousInfo = InfoText.Text;
        InfoText.Text = L10n.SavingMp4;
        try
        {
            await Task.Run(() => File.Copy(mp4, target, overwrite: true));
            InfoText.Text = $"{region.Width} × {region.Height} px  •  {FormatDuration(duration)}  •  {DateTime.Now:HH:mm:ss}";
            RecordSavedItem(target, SavedItemKind.Video, $"{region.Width} × {region.Height} px  •  {FormatDuration(duration)}");
            ShowToast(L10n.ToastSaved(Path.GetFileName(target)));
        }
        catch (Exception ex)
        {
            InfoText.Text = previousInfo;
            MessageBox.Show(this, $"Could not save the video file:\n{ex.Message}", "Capture Everything",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private string? PromptSaveRecordingPath(
        Environment.SpecialFolder baseFolder, string subfolder, string title,
        string filePrefix, string defaultExt, string filter,
        string discardQuestion, string discardedToast)
    {
        if (!IsVisible || WindowState == WindowState.Minimized) ShowFromTray();

        string folder = Path.Combine(Environment.GetFolderPath(baseFolder), subfolder);
        Directory.CreateDirectory(folder);

        var dialog = new SaveFileDialog
        {
            Title = title,
            InitialDirectory = folder,
            FileName = $"{filePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}",
            DefaultExt = defaultExt,
            AddExtension = true,
            Filter = filter
        };

        // Cancelling would lose the recording, so confirm first.
        while (dialog.ShowDialog(this) != true)
        {
            if (MessageBox.Show(this, discardQuestion, "Capture Everything",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                ShowToast(discardedToast);
                return null;
            }
        }
        return dialog.FileName;
    }

    /// <summary>Called before the app exits. Returns false if the user cancels the exit.</summary>
    internal async Task<bool> ConfirmExitWhileRecordingAsync()
    {
        if (!_videoRecorder.IsRecording && !_recorder.IsRecording)
            return !_audioBusy && !_videoBusy;

        bool isVideo = _videoRecorder.IsRecording;
        ShowFromTray();
        var answer = MessageBox.Show(this,
            isVideo ? L10n.ExitWhileVideoRecording : L10n.ExitWhileAudioRecording,
            "Capture Everything", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) return false;

        bool save = answer == MessageBoxResult.Yes;
        if (isVideo) await StopVideoRecordingAsync(save);
        else await StopRecordingAsync(save);
        return true;
    }

    internal void DisposeRecorder()
    {
        L10n.LanguageChanged -= OnLanguageChanged;
        try { _settingsWindow?.Close(); } catch { /* best effort */ }
        CloseVideoOverlay();
        _videoRecorder.Dispose();
        _recorder.Dispose();
    }

    private void CloseVideoOverlay()
    {
        if (_videoOverlay is null) return;
        var overlay = _videoOverlay;
        _videoOverlay = null;
        try { overlay.Close(); } catch { /* best effort */ }
    }

    private void SetRecordingUi(bool recording)
    {
        ApplyRecordingButtonVisuals(RecordButton, RecordIcon, RecordDot, RecordLabel,
            recording, L10n.RecordAudio, L10n.RecordAudioTip, L10n.StopAudioTip);
        LevelMeter.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        LevelFill.Width = 0;
        VideoButton.IsEnabled = !recording;
        RecordingStateChanged?.Invoke(this, recording);
    }

    private void SetVideoRecordingUi(bool recording)
    {
        ApplyRecordingButtonVisuals(VideoButton, VideoIcon, VideoDot, VideoLabel,
            recording, L10n.RecordVideo, L10n.RecordVideoTip, L10n.StopVideoTip);
        RecordButton.IsEnabled = !recording;
        VideoRecordingStateChanged?.Invoke(this, recording);
    }

    private void ApplyRecordingButtonVisuals(
        Button button, UIElement icon, UIElement dot, TextBlock label,
        bool recording, string idleLabel, string idleTip, string stopTip)
    {
        if (recording)
        {
            button.Background = (Brush)FindResource("RecordBrush");
            button.BorderBrush = button.Background;
            button.Foreground = Brushes.White;
            button.ToolTip = stopTip;
            icon.Visibility = Visibility.Collapsed;
            dot.Visibility = Visibility.Visible;
            label.Text = $"{L10n.StopPrefix}  0:00";
            dot.BeginAnimation(OpacityProperty, CreatePulseAnimation());
            _level = 0;
            _recordingTimer.Start();
        }
        else
        {
            _recordingTimer.Stop();
            dot.BeginAnimation(OpacityProperty, null);
            button.ClearValue(BackgroundProperty);
            button.ClearValue(BorderBrushProperty);
            button.ClearValue(ForegroundProperty);
            button.ToolTip = idleTip;
            icon.Visibility = Visibility.Visible;
            dot.Visibility = Visibility.Collapsed;
            label.Text = idleLabel;
        }
    }

    internal static DoubleAnimation CreatePulseAnimation() =>
        new(1, 0.25, TimeSpan.FromMilliseconds(700))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever
        };

    private void UpdateRecordingTick()
    {
        if (_recorder.IsRecording)
        {
            RecordLabel.Text = $"{L10n.StopPrefix}  {FormatDuration(_recorder.Elapsed)}";
            _level = Math.Max(Math.Sqrt(_recorder.ReadPeak()), _level * 0.85);
            LevelFill.Width = LevelMeter.Width * _level;
        }
        else if (_videoRecorder.IsRecording)
        {
            var elapsed = _videoRecorder.Elapsed;
            VideoLabel.Text = $"{L10n.StopPrefix}  {FormatDuration(elapsed)}";
            _level = Math.Max(Math.Sqrt(_videoRecorder.ReadPeak()), _level * 0.85);
            _videoOverlay?.UpdateStatus(elapsed, _level);
        }
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    #endregion

    #region Keyboard shortcuts

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        bool editing = IsEditingText(out _);

        if (Keyboard.Modifiers == ModifierKeys.None)
        {
            if (e.Key == Key.Escape && _cropBorder != null)
            {
                e.Handled = true;
                CancelCropSelection();
            }
            else if (e.Key == Key.Escape && editing)
            {
                e.Handled = true;
                EndTextEditing();
            }
            else if (e.Key == Key.Escape && (_selectedArrow != null || _selectedPen != null || _selectedHighlight != null || _selectedBlur != null || _selectedTextHolder != null))
            {
                e.Handled = true;
                SelectTextHolder(null);
                SelectArrow(null);
                SelectPen(null);
                SelectHighlight(null);
                SelectBlur(null);
            }
            else if (e.Key == Key.Escape && _tool != AnnotationTool.None)
            {
                e.Handled = true;
                SetTool(AnnotationTool.None);
            }
            else if (e.Key is Key.Delete or Key.Back && !editing && _current != null)
            {
                if (DeleteSelectedOrLastAnnotation())
                    e.Handled = true;
            }
            else if (e.Key == Key.T && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Text);
            }
            else if (e.Key == Key.A && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Arrow);
            }
            else if (e.Key == Key.P && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Pen);
            }
            else if (e.Key == Key.H && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Highlight);
            }
            else if (e.Key == Key.B && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Blur);
            }
            else if (e.Key == Key.M && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Mosaic);
            }
            else if (e.Key == Key.E && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Eraser);
            }
            else if (e.Key == Key.K && !editing && _current != null)
            {
                e.Handled = true;
                ToggleTool(AnnotationTool.Crop);
            }
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.R)
        {
            e.Handled = true;
            await ToggleVideoRecordingAsync();
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        switch (e.Key)
        {
            case Key.Enter when editing:
                e.Handled = true;
                EndTextEditing();
                break;
            case Key.Z when !editing && _current != null:
                e.Handled = true;
                UndoLastAnnotation();
                break;
            case Key.N:
                e.Handled = true;
                await CaptureAsync();
                break;
            case Key.R:
                e.Handled = true;
                await ToggleRecordingAsync();
                break;
            case Key.C when _current != null && !editing:
                e.Handled = true;
                if (TryCopyToClipboard()) ShowToast(L10n.ToastCopied);
                break;
            case Key.S when _current != null:
                e.Handled = true;
                SaveAs();
                break;
            case Key.D0 or Key.NumPad0 when _current != null && !editing:
                e.Handled = true;
                ResetZoom();
                break;
            case Key.OemPlus or Key.Add when _current != null && !editing:
                e.Handled = true;
                ZoomTo(_zoom * ZoomStep, GetPreviewHostCenter());
                break;
            case Key.OemMinus or Key.Subtract when _current != null && !editing:
                e.Handled = true;
                ZoomTo(_zoom / ZoomStep, GetPreviewHostCenter());
                break;
        }
    }

    #endregion

    #region Visual polish

    private void AnimatePreviewIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(280);

        PreviewHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        var scale = new DoubleAnimation(0.94, 1, duration) { EasingFunction = ease };
        PreviewScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        PreviewScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        var animation = new DoubleAnimationUsingKeyFrames();
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2000))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(2400))));
        Toast.BeginAnimation(OpacityProperty, animation);
    }

    #endregion
}
