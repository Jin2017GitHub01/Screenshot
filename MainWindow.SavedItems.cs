using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Screenshot;

public partial class MainWindow
{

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

}
