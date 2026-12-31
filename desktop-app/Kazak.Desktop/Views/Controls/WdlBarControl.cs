using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Kazak.Desktop.Views.Controls;

/// <summary>
/// Crisp 3-segment proportional Win / Draw / Loss horizontal bar (zero emojis, Dark &amp; Light theme ready).
/// </summary>
public sealed class WdlBarControl : Control
{
    public static readonly StyledProperty<double> WhitePercentProperty =
        AvaloniaProperty.Register<WdlBarControl, double>(nameof(WhitePercent), 33.3);

    public static readonly StyledProperty<double> DrawPercentProperty =
        AvaloniaProperty.Register<WdlBarControl, double>(nameof(DrawPercent), 33.4);

    public static readonly StyledProperty<double> BlackPercentProperty =
        AvaloniaProperty.Register<WdlBarControl, double>(nameof(BlackPercent), 33.3);

    public static readonly StyledProperty<IBrush?> BarBorderBrushProperty =
        AvaloniaProperty.Register<WdlBarControl, IBrush?>(
            nameof(BarBorderBrush),
            defaultValue: new SolidColorBrush(Color.Parse("#373F54")));

    private static readonly IBrush WhiteSegmentBrush = new SolidColorBrush(Color.Parse("#F4F5F7"));
    private static readonly IBrush DrawSegmentBrush = new SolidColorBrush(Color.Parse("#64748B"));
    private static readonly IBrush BlackSegmentBrush = new SolidColorBrush(Color.Parse("#222734"));

    static WdlBarControl()
    {
        AffectsRender<WdlBarControl>(
            WhitePercentProperty,
            DrawPercentProperty,
            BlackPercentProperty,
            BarBorderBrushProperty);
    }

    public double WhitePercent
    {
        get => GetValue(WhitePercentProperty);
        set => SetValue(WhitePercentProperty, value);
    }

    public double DrawPercent
    {
        get => GetValue(DrawPercentProperty);
        set => SetValue(DrawPercentProperty, value);
    }

    public double BlackPercent
    {
        get => GetValue(BlackPercentProperty);
        set => SetValue(BlackPercentProperty, value);
    }

    public IBrush? BarBorderBrush
    {
        get => GetValue(BarBorderBrushProperty);
        set => SetValue(BarBorderBrushProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 2 || h <= 2)
            return;

        var wp = double.IsFinite(WhitePercent) ? Math.Max(0, WhitePercent) : 0;
        var dp = double.IsFinite(DrawPercent) ? Math.Max(0, DrawPercent) : 0;
        var bp = double.IsFinite(BlackPercent) ? Math.Max(0, BlackPercent) : 0;
        var sum = wp + dp + bp;

        if (sum <= 0.01)
        {
            wp = 33.3;
            dp = 33.4;
            bp = 33.3;
            sum = 100.0;
        }

        var wWidth = w * (wp / sum);
        var dWidth = w * (dp / sum);
        var bWidth = Math.Max(0, w - wWidth - dWidth);

        var radius = Math.Min(4.5, h * 0.5);
        var outer = new Rect(0, 0, w, h);

        using (context.PushClip(new RoundedRect(outer, radius)))
        {
            if (wWidth > 0)
                context.DrawRectangle(WhiteSegmentBrush, null, new Rect(0, 0, wWidth + 0.5, h));
            if (dWidth > 0)
                context.DrawRectangle(DrawSegmentBrush, null, new Rect(wWidth, 0, dWidth + 0.5, h));
            if (bWidth > 0)
                context.DrawRectangle(BlackSegmentBrush, null, new Rect(wWidth + dWidth, 0, bWidth, h));
        }

        var borderBrush = BarBorderBrush ?? new SolidColorBrush(Color.Parse("#373F54"));
        context.DrawRectangle(null, new Pen(borderBrush, 1.0), outer, radius, radius);
    }
}
