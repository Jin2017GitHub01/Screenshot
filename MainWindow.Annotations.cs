using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shapes = System.Windows.Shapes;

namespace Screenshot;

public partial class MainWindow
{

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

}
