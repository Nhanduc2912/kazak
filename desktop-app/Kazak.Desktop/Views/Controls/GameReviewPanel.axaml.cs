using System.Globalization;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Media;
using Kazak.Desktop.Models;

namespace Kazak.Desktop.Views.Controls;

/// <summary>
/// Passive post-game / in-session review summary drawer displaying accuracy,
/// ACPL, 6-tier move classification counts, opening info, and up to 5 key moments.
/// </summary>
public partial class GameReviewPanel : UserControl
{
    public event Action<string>? FenCopied;

    public GameReviewPanel()
    {
        InitializeComponent();
    }

    private async void OnCopyFenClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string fen || string.IsNullOrWhiteSpace(fen))
            return;

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                await clipboard.SetTextAsync(fen);
            }
        }
        catch
        {
            // Clipboard access can fail in headless/restricted environments; ignore cleanly.
        }

        // Also invoke optional CopyFenCommand on DataContext if wired in ViewModel.
        if (DataContext != null)
        {
            var cmdProp = DataContext.GetType().GetProperty("CopyFenCommand");
            if (cmdProp?.GetValue(DataContext) is ICommand cmd && cmd.CanExecute(fen))
            {
                cmd.Execute(fen);
            }
        }

        FenCopied?.Invoke(fen);

        // Brief localized visual confirmation on the copy button without shifting layout.
        if (button.Content is StackPanel panel &&
            panel.Children.OfType<TextBlock>().LastOrDefault() is { } label)
        {
            var original = label.Text;
            var feedback = ResolveCopiedFeedback();
            label.Text = feedback;
            await Task.Delay(1400);
            if (label.Text == feedback)
            {
                label.Text = original;
            }
        }
    }

    private string ResolveCopiedFeedback()
    {
        if (DataContext is ViewModels.MainWindowViewModel vm)
            return vm.L["FenCopiedFeedback"];
        return "Copied";
    }
}

public sealed class ReviewClassificationBrushConverter : IValueConverter
{
    // WCAG AA badge fills paired with #FFFFFF badge text
    private static readonly IBrush BrilliantBrush = new SolidColorBrush(Color.Parse("#7E22CE"));
    private static readonly IBrush BestBrush = new SolidColorBrush(Color.Parse("#15803D"));
    private static readonly IBrush GoodBrush = new SolidColorBrush(Color.Parse("#4D7C0F"));
    private static readonly IBrush InaccuracyBrush = new SolidColorBrush(Color.Parse("#A16207"));
    private static readonly IBrush MistakeBrush = new SolidColorBrush(Color.Parse("#C2410C"));
    private static readonly IBrush BlunderBrush = new SolidColorBrush(Color.Parse("#DC2626"));
    private static readonly IBrush FallbackBrush = new SolidColorBrush(Color.Parse("#4B5563"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return (value as string)?.Trim().ToLowerInvariant() switch
        {
            "brilliant" => BrilliantBrush,
            "best" => BestBrush,
            "good" => GoodBrush,
            "inaccuracy" => InaccuracyBrush,
            "mistake" => MistakeBrush,
            "blunder" => BlunderBrush,
            _ => FallbackBrush
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ReviewDeltaTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not int delta)
            return string.Empty;

        var sign = delta > 0 ? "+" : string.Empty;
        return $"{sign}{delta} cp";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ReviewSuggestedMoveConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ReviewKeyMoment moment)
            return string.Empty;

        var san = moment.SuggestedSan?.Trim();
        var uci = moment.SuggestedMove?.Trim();

        if (!string.IsNullOrEmpty(san) && !string.IsNullOrEmpty(uci))
            return $"{san} ({uci})";
        if (!string.IsNullOrEmpty(san))
            return san;
        if (!string.IsNullOrEmpty(uci))
            return uci;
        return "—";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
