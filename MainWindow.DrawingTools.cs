using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shapes = System.Windows.Shapes;

namespace Screenshot;

public partial class MainWindow
{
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
}
