using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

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
        bool wasTopmost = Topmost;
        Topmost = true;
        Topmost = wasTopmost;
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
