using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Screenshot;

public partial class SettingsWindow : Window
{
    private readonly List<(AppLanguage Language, Button Button, TextBlock Check)> _languageButtons = [];
    private StartupStatus _startupStatus = StartupStatus.Disabled;
    private bool _startupBusy;

    public SettingsWindow()
    {
        InitializeComponent();
        BuildLanguageButtons();
        SourceInitialized += (_, _) => NativeMethods.ApplyDarkTitleBar(this);
        Loaded += async (_, _) => await RefreshStartupStatusAsync();
        Activated += async (_, _) => await RefreshStartupStatusAsync();
        Closed += (_, _) =>
        {
            L10n.LanguageChanged -= OnLanguageChanged;
            L10n.PrintScreenKeyChanged -= OnPrintScreenKeyChanged;
        };
        L10n.LanguageChanged += OnLanguageChanged;
        L10n.PrintScreenKeyChanged += OnPrintScreenKeyChanged;
        ApplyLanguage();
        ApplyPrintScreenState();
        ApplyStartupState();
    }

    private void BuildLanguageButtons()
    {
        var iconFont = (FontFamily)FindResource("IconFont");
        var buttonStyle = (Style)FindResource("GhostButton");

        foreach (var (lang, _, nativeName) in L10n.SupportedLanguages)
        {
            var check = new TextBlock
            {
                Text = "\uE73E",
                FontFamily = iconFont,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0),
                Visibility = Visibility.Collapsed
            };

            var label = new TextBlock
            {
                Text = nativeName,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center
            };

            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            panel.Children.Add(check);
            panel.Children.Add(label);

            var btn = new Button
            {
                Style = buttonStyle,
                Padding = new Thickness(8, 8, 8, 8),
                Margin = new Thickness(3),
                Content = panel
            };

            var captured = lang;
            btn.Click += (_, _) => L10n.SetLanguage(captured);

            LanguageGrid.Children.Add(btn);
            _languageButtons.Add((lang, btn, check));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => ApplyLanguage();
    private void OnPrintScreenKeyChanged(object? sender, EventArgs e) => ApplyPrintScreenState();

    private void ApplyLanguage()
    {
        FlowDirection = L10n.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Title = L10n.SettingsTitle;
        HeaderTitle.Text = L10n.SettingsTitle;
        ShortcutHeaderText.Text = L10n.SettingsShortcutHeader;
        PrintScreenLabelText.Text = L10n.SettingsPrintScreenLabel;
        PrintScreenDescText.Text = L10n.SettingsPrintScreenDesc;
        StartupHeaderText.Text = L10n.SettingsStartupHeader;
        StartupLabelText.Text = L10n.SettingsStartupLabel;
        ApplyStartupDescription();
        TrayHeaderText.Text = L10n.SettingsTrayHeader;
        TrayDescText.Text = L10n.SettingsTrayDesc;
        OpenTaskbarSettingsButtonText.Text = L10n.SettingsOpenTaskbarSettings;
        LangHeaderText.Text = L10n.SettingsLanguageHeader;
        LangDescText.Text = L10n.SettingsLanguageDesc;
        CloseButton.Content = L10n.SettingsClose;

        foreach (var (lang, button, check) in _languageButtons)
        {
            StyleLanguageButton(button, check, L10n.Current == lang);
        }
    }

    private void ApplyPrintScreenState()
    {
        bool enabled = L10n.UsePrintScreenKey;
        if (enabled)
        {
            PrintScreenCheckBox.Background = (Brush)FindResource("AccentSolidBrush");
            PrintScreenCheckIcon.HorizontalAlignment = HorizontalAlignment.Right;
        }
        else
        {
            PrintScreenCheckBox.Background = (Brush)FindResource("StrokeBrush");
            PrintScreenCheckIcon.HorizontalAlignment = HorizontalAlignment.Left;
        }
    }

    private void PrintScreenToggleButton_Click(object sender, RoutedEventArgs e) =>
        L10n.SetUsePrintScreenKey(!L10n.UsePrintScreenKey);

    private async Task RefreshStartupStatusAsync()
    {
        if (_startupBusy) return;
        _startupStatus = await StartupManager.GetStatusAsync();
        ApplyStartupState();
    }

    private void ApplyStartupState()
    {
        bool enabled = _startupStatus == StartupStatus.Enabled;
        if (enabled)
        {
            StartupCheckBox.Background = (Brush)FindResource("AccentSolidBrush");
            StartupCheckIcon.HorizontalAlignment = HorizontalAlignment.Right;
        }
        else
        {
            StartupCheckBox.Background = (Brush)FindResource("StrokeBrush");
            StartupCheckIcon.HorizontalAlignment = HorizontalAlignment.Left;
        }

        bool disabledByPolicy = _startupStatus is StartupStatus.DisabledByPolicy or StartupStatus.Unavailable;
        StartupToggleButton.IsEnabled = !_startupBusy && !disabledByPolicy;
        StartupCheckBox.Opacity = disabledByPolicy ? 0.45 : 1.0;
        ApplyStartupDescription();
    }

    private void ApplyStartupDescription()
    {
        StartupDescText.Text = _startupStatus switch
        {
            StartupStatus.DisabledByUser => L10n.SettingsStartupDisabledByUser,
            StartupStatus.DisabledByPolicy => L10n.SettingsStartupDisabledByPolicy,
            _ => L10n.SettingsStartupDesc
        };
    }

    private async void StartupToggleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_startupBusy) return;

        if (_startupStatus == StartupStatus.DisabledByUser)
        {
            StartupManager.OpenWindowsStartupSettings();
            return;
        }

        _startupBusy = true;
        StartupToggleButton.IsEnabled = false;
        try
        {
            bool wantEnable = _startupStatus != StartupStatus.Enabled;
            _startupStatus = await StartupManager.SetEnabledAsync(wantEnable);
        }
        finally
        {
            _startupBusy = false;
            ApplyStartupState();
        }
    }

    private void OpenTaskbarSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true });
        }
        catch { /* ignore if URI cannot be launched */ }
    }

    private void StyleLanguageButton(Button button, UIElement checkIcon, bool selected)
    {
        if (selected)
        {
            button.Background = (Brush)FindResource("AccentSolidBrush");
            button.Foreground = Brushes.White;
            checkIcon.Visibility = Visibility.Visible;
        }
        else
        {
            button.Background = (Brush)FindResource("SurfaceHiBrush");
            button.ClearValue(ForegroundProperty);
            checkIcon.Visibility = Visibility.Collapsed;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape) Close();
    }
}
