using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Screenshot;

public partial class MainWindow
{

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

}
