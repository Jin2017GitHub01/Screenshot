using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shapes = System.Windows.Shapes;

namespace Screenshot;

public partial class MainWindow
{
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
}
