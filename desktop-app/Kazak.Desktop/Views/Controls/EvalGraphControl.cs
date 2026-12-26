using System.Collections.Specialized;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace Kazak.Desktop.Views.Controls;

public sealed record EvalGraphPoint(
    int Ply,
    int EvalWhiteCp,
    string Classification = "Unknown",
    bool IsWhiteMove = true,
    string? Label = null);

/// <summary>
/// Interactive Chess.com-style advantage chart showing White vs Black evaluation
/// across all plies with shape+color WCAG-accessible anomaly markers and
/// click/drag scrubbing to jump directly to any ply.
/// </summary>
public sealed class EvalGraphControl : Control
{
    public const int MaxDisplayCp = 1000;
    public const int MateThresholdCp = 29000;

    public static readonly StyledProperty<IReadOnlyList<EvalGraphPoint>?> PointsProperty =
        AvaloniaProperty.Register<EvalGraphControl, IReadOnlyList<EvalGraphPoint>?>(nameof(Points));

    public static readonly StyledProperty<int> SelectedPlyProperty =
        AvaloniaProperty.Register<EvalGraphControl, int>(
            nameof(SelectedPly),
            defaultValue: 0,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<ICommand?> SelectPlyCommandProperty =
        AvaloniaProperty.Register<EvalGraphControl, ICommand?>(nameof(SelectPlyCommand));

    public static readonly StyledProperty<IBrush?> ChartBackgroundBrushProperty =
        AvaloniaProperty.Register<EvalGraphControl, IBrush?>(
            nameof(ChartBackgroundBrush),
            defaultValue: new SolidColorBrush(Color.Parse("#1C202B")));

    public static readonly StyledProperty<IBrush?> ChartBorderBrushProperty =
        AvaloniaProperty.Register<EvalGraphControl, IBrush?>(
            nameof(ChartBorderBrush),
            defaultValue: new SolidColorBrush(Color.Parse("#262B38")));

    public static readonly StyledProperty<IBrush?> CurveBrushProperty =
        AvaloniaProperty.Register<EvalGraphControl, IBrush?>(
            nameof(CurveBrush),
            defaultValue: null);

    private static readonly IBrush WhiteFillBrush = new SolidColorBrush(Color.FromArgb(62, 244, 245, 247));
    private static readonly IBrush BlackFillBrush = new SolidColorBrush(Color.FromArgb(95, 20, 23, 32));
    private static readonly IBrush LightModeWhiteFillBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
    private static readonly IBrush LightModeBlackFillBrush = new SolidColorBrush(Color.FromArgb(72, 30, 35, 48));
    private static readonly IPen CurvePen = new Pen(new SolidColorBrush(Color.Parse("#E2E8F0")), 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen MidlinePen = new Pen(
        new SolidColorBrush(Color.FromArgb(145, 148, 163, 184)),
        1.0,
        dashStyle: new DashStyle([4, 3], 0));
    private static readonly IPen GuidePen = new Pen(
        new SolidColorBrush(Color.FromArgb(55, 148, 163, 184)),
        0.75);
    private static readonly IPen CursorPen = new Pen(new SolidColorBrush(Color.Parse("#E11D48")), 1.6);
    private static readonly IBrush CursorDotBrush = new SolidColorBrush(Color.Parse("#E11D48"));
    private static readonly IBrush WhiteStrokeBrush = new SolidColorBrush(Colors.White);
    private static readonly IPen MarkerOutlinePen = new Pen(WhiteStrokeBrush, 1.3);

    private static readonly IBrush BrilliantMarkerBrush = new SolidColorBrush(Color.Parse("#A855F7"));
    private static readonly IBrush BlunderMarkerBrush = new SolidColorBrush(Color.Parse("#CA3431"));
    private static readonly IBrush MistakeMarkerBrush = new SolidColorBrush(Color.Parse("#E58F2A"));
    private static readonly IBrush MissMarkerBrush = new SolidColorBrush(Color.Parse("#FF7769"));
    private static readonly IBrush GreatMarkerBrush = new SolidColorBrush(Color.Parse("#5C8BB0"));

    private bool _isDragging;
    private INotifyCollectionChanged? _subscribedPoints;

    static EvalGraphControl()
    {
        AffectsRender<EvalGraphControl>(
            PointsProperty,
            SelectedPlyProperty,
            ChartBackgroundBrushProperty,
            ChartBorderBrushProperty,
            CurveBrushProperty);
    }

    public EvalGraphControl()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = true;
    }

    public IBrush? CurveBrush
    {
        get => GetValue(CurveBrushProperty);
        set => SetValue(CurveBrushProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachCollectionSubscription(Points);
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachCollectionSubscription();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PointsProperty)
        {
            AttachCollectionSubscription(change.NewValue as IReadOnlyList<EvalGraphPoint>);
            InvalidateVisual();
        }
    }

    private void AttachCollectionSubscription(IReadOnlyList<EvalGraphPoint>? list)
    {
        DetachCollectionSubscription();
        if (list is INotifyCollectionChanged notify)
        {
            _subscribedPoints = notify;
            _subscribedPoints.CollectionChanged += OnPointsCollectionChanged;
        }
    }

    private void DetachCollectionSubscription()
    {
        if (_subscribedPoints != null)
        {
            _subscribedPoints.CollectionChanged -= OnPointsCollectionChanged;
            _subscribedPoints = null;
        }
    }

    private void OnPointsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    public IReadOnlyList<EvalGraphPoint>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public int SelectedPly
    {
        get => GetValue(SelectedPlyProperty);
        set => SetValue(SelectedPlyProperty, value);
    }

    public ICommand? SelectPlyCommand
    {
        get => GetValue(SelectPlyCommandProperty);
        set => SetValue(SelectPlyCommandProperty, value);
    }

    public IBrush? ChartBackgroundBrush
    {
        get => GetValue(ChartBackgroundBrushProperty);
        set => SetValue(ChartBackgroundBrushProperty, value);
    }

    public IBrush? ChartBorderBrush
    {
        get => GetValue(ChartBorderBrushProperty);
        set => SetValue(ChartBorderBrushProperty, value);
    }

    public event EventHandler<int>? PlySelected;

    /// <summary>
    /// Maps a White-perspective centipawn evaluation to normalized vertical coordinate in [0.0, 1.0].
    /// 0.0 = top (+10.00 / White mate), 0.5 = equilibrium (0.00), 1.0 = bottom (-10.00 / Black mate).
    /// </summary>
    public static double ComputeNormalizedY(int evalCp)
    {
        if (evalCp >= MateThresholdCp)
            return 0.0;
        if (evalCp <= -MateThresholdCp)
            return 1.0;

        var clamped = Math.Clamp(evalCp, -MaxDisplayCp, MaxDisplayCp);
        return 0.5 - (clamped / (2.0 * MaxDisplayCp));
    }

    /// <summary>
    /// Maps a horizontal pointer coordinate into the nearest 0-based ply index in [0, count - 1].
    /// </summary>
    public static int HitTestPly(double x, double width, int count)
    {
        if (count <= 1 || width <= 0.0 || !double.IsFinite(x))
            return 0;

        var clampedX = Math.Clamp(x, 0.0, width);
        var ratio = clampedX / width;
        var index = (int)Math.Round(ratio * (count - 1), MidpointRounding.AwayFromZero);
        return Math.Clamp(index, 0, count - 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isDragging = true;
        e.Pointer.Capture(this);
        SelectFromPointerX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging)
            return;

        SelectFromPointerX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
            return;

        _isDragging = false;
        e.Pointer.Capture(null);
        SelectFromPointerX(e.GetPosition(this).X);
        e.Handled = true;
    }

    private void SelectFromPointerX(double x)
    {
        var points = Points;
        if (points == null || points.Count == 0)
            return;

        const double padX = 6.0;
        var plotWidth = Math.Max(1.0, Bounds.Width - padX * 2.0);
        var index = HitTestPly(x - padX, plotWidth, points.Count);
        var targetPly = points[index].Ply;

        if (SelectedPly != targetPly)
            SetCurrentValue(SelectedPlyProperty, targetPly);

        PlySelected?.Invoke(this, targetPly);

        if (SelectPlyCommand != null && SelectPlyCommand.CanExecute(targetPly))
            SelectPlyCommand.Execute(targetPly);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var width = Bounds.Width;
        var height = Bounds.Height;
        if (width <= 2 || height <= 2)
            return;

        var outerRect = new Rect(0, 0, width, height);
        var bg = ChartBackgroundBrush ?? new SolidColorBrush(Color.Parse("#1C202B"));
        var borderPen = new Pen(ChartBorderBrush ?? new SolidColorBrush(Color.Parse("#262B38")), 1.0);
        context.DrawRectangle(bg, borderPen, outerRect, 8, 8);

        const double padX = 6.0;
        const double padY = 8.0;
        var plotW = Math.Max(1.0, width - padX * 2.0);
        var plotH = Math.Max(1.0, height - padY * 2.0);
        var midY = padY + plotH * 0.5;

        // Subtle +5 / -5 horizontal reference lines and dashed equilibrium midline.
        context.DrawLine(GuidePen, new Point(padX, padY + plotH * 0.25), new Point(padX + plotW, padY + plotH * 0.25));
        context.DrawLine(GuidePen, new Point(padX, padY + plotH * 0.75), new Point(padX + plotW, padY + plotH * 0.75));
        context.DrawLine(MidlinePen, new Point(padX, midY), new Point(padX + plotW, midY));

        var points = Points;
        if (points == null || points.Count == 0)
            return;

        var screenPts = new Point[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            var x = points.Count == 1
                ? padX + plotW * 0.5
                : padX + (plotW * i / (points.Count - 1));
            var normY = ComputeNormalizedY(points[i].EvalWhiteCp);
            var y = padY + normY * plotH;
            screenPts[i] = new Point(x, y);
        }

        if (screenPts.Length >= 2)
        {
            var isLightBg = IsLightBrush(bg);
            var whiteFill = isLightBg ? LightModeWhiteFillBrush : WhiteFillBrush;
            var blackFill = isLightBg ? LightModeBlackFillBrush : BlackFillBrush;
            var curvePen = CurveBrush != null
                ? new Pen(CurveBrush, 1.85, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)
                : (isLightBg
                    ? new Pen(new SolidColorBrush(Color.Parse("#1E293B")), 1.85, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round)
                    : CurvePen);

            // White area fill (clipped above midline)
            using (context.PushClip(new Rect(padX, padY, plotW, Math.Max(1.0, midY - padY))))
            {
                var areaGeo = BuildAreaGeometry(screenPts, midY);
                context.DrawGeometry(whiteFill, null, areaGeo);
            }

            // Black area fill (clipped below midline)
            using (context.PushClip(new Rect(padX, midY, plotW, Math.Max(1.0, padY + plotH - midY))))
            {
                var areaGeo = BuildAreaGeometry(screenPts, midY);
                context.DrawGeometry(blackFill, null, areaGeo);
            }

            // Advantage curve polyline
            var lineGeo = new StreamGeometry();
            using (var g = lineGeo.Open())
            {
                g.BeginFigure(screenPts[0], false);
                for (var i = 1; i < screenPts.Length; i++)
                    g.LineTo(screenPts[i]);
                g.EndFigure(false);
            }

            context.DrawGeometry(null, curvePen, lineGeo);
        }

        // Anomaly markers using BOTH shape AND color (WCAG chart accessibility)
        for (var i = 0; i < points.Count; i++)
        {
            var cls = points[i].Classification?.Trim().ToLowerInvariant();
            var pt = screenPts[i];
            switch (cls)
            {
                case "brilliant":
                    DrawDiamond(context, pt, 4.6, BrilliantMarkerBrush, MarkerOutlinePen);
                    break;
                case "blunder":
                    context.DrawEllipse(BlunderMarkerBrush, MarkerOutlinePen, pt, 4.2, 4.2);
                    break;
                case "mistake":
                    DrawTriangle(context, pt, 4.5, MistakeMarkerBrush, MarkerOutlinePen);
                    break;
                case "miss":
                    DrawTriangle(context, pt, 4.5, MissMarkerBrush, MarkerOutlinePen);
                    break;
                case "great":
                    var sq = new Rect(pt.X - 3.2, pt.Y - 3.2, 6.4, 6.4);
                    context.DrawRectangle(GreatMarkerBrush, MarkerOutlinePen, sq, 1, 1);
                    break;
            }
        }

        // Active ply vertical cursor + focus dot
        var activeIdx = FindActiveIndex(points, SelectedPly);
        if (activeIdx >= 0 && activeIdx < screenPts.Length)
        {
            var activePt = screenPts[activeIdx];
            context.DrawLine(CursorPen, new Point(activePt.X, padY - 2), new Point(activePt.X, padY + plotH + 2));
            context.DrawEllipse(CursorDotBrush, MarkerOutlinePen, activePt, 4.4, 4.4);
        }
    }

    private static bool IsLightBrush(IBrush brush)
    {
        if (brush is ISolidColorBrush solid)
        {
            var c = solid.Color;
            var luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            return luminance > 0.55;
        }
        return false;
    }

    private static int FindActiveIndex(IReadOnlyList<EvalGraphPoint> points, int selectedPly)
    {
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].Ply == selectedPly)
                return i;
        }

        return Math.Clamp(selectedPly, 0, points.Count - 1);
    }

    private static StreamGeometry BuildAreaGeometry(Point[] pts, double baselineY)
    {
        var geo = new StreamGeometry();
        using var ctx = geo.Open();
        ctx.BeginFigure(new Point(pts[0].X, baselineY), true);
        for (var i = 0; i < pts.Length; i++)
            ctx.LineTo(pts[i]);
        ctx.LineTo(new Point(pts[^1].X, baselineY));
        ctx.EndFigure(true);
        return geo;
    }

    private static void DrawDiamond(DrawingContext context, Point center, double r, IBrush fill, IPen pen)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - r), true);
            ctx.LineTo(new Point(center.X + r, center.Y));
            ctx.LineTo(new Point(center.X, center.Y + r));
            ctx.LineTo(new Point(center.X - r, center.Y));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(fill, pen, geo);
    }

    private static void DrawTriangle(DrawingContext context, Point center, double r, IBrush fill, IPen pen)
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - r), true);
            ctx.LineTo(new Point(center.X + r * 0.95, center.Y + r * 0.78));
            ctx.LineTo(new Point(center.X - r * 0.95, center.Y + r * 0.78));
            ctx.EndFigure(true);
        }
        context.DrawGeometry(fill, pen, geo);
    }
}
