using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Kazak.Desktop.Models;
using Kazak.Desktop.Services;

namespace Kazak.Desktop.Views.Controls;

public sealed record BoardMovePlayedArgs(
    string From,
    string To,
    char Promotion,
    string Uci,
    string San,
    string FenAfter);

public partial class VirtualChessBoardControl : UserControl
{
    public static readonly StyledProperty<string> FenProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string>(nameof(Fen), DesktopChessBoard.StartFen);

    public static readonly StyledProperty<bool> IsFlippedProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(IsFlipped), false);

    public static readonly StyledProperty<bool> IsInteractiveProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(IsInteractive), true);

    public static readonly StyledProperty<int> EvaluationWhiteCpProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, int>(nameof(EvaluationWhiteCp), 0);

    public static readonly StyledProperty<string> EvaluationTextProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string>(nameof(EvaluationText), "0.00");

    public static readonly StyledProperty<string?> LastMoveUciProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string?>(nameof(LastMoveUci));

    public static readonly StyledProperty<string?> BestMoveUciProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string?>(nameof(BestMoveUci));

    public static readonly StyledProperty<bool> BestMoveIsBrilliantProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(BestMoveIsBrilliant), false);

    public static readonly StyledProperty<string?> PlayedMoveClassificationProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string?>(nameof(PlayedMoveClassification));

    public static readonly StyledProperty<bool> ShowBestMoveArrowProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(ShowBestMoveArrow), true);

    public static readonly StyledProperty<bool> ShowTopPvArrowsProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(ShowTopPvArrows), true);

    public static readonly StyledProperty<bool> ShowThreatArrowProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, bool>(nameof(ShowThreatArrow), false);

    public static readonly StyledProperty<string?> ThreatMoveUciProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string?>(nameof(ThreatMoveUci));

    public static readonly StyledProperty<IReadOnlyList<MoveInfo>?> TopPvMovesProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, IReadOnlyList<MoveInfo>?>(nameof(TopPvMoves));

    public static readonly StyledProperty<string> ArrowThemeProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, string>(nameof(ArrowTheme), KazakSettings.DefaultArrowTheme);

    public static readonly StyledProperty<double> ArrowOpacityProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, double>(nameof(ArrowOpacity), KazakSettings.DefaultArrowOpacity);

    public static readonly StyledProperty<ICommand?> MovePlayedCommandProperty =
        AvaloniaProperty.Register<VirtualChessBoardControl, ICommand?>(nameof(MovePlayedCommand));

    public string Fen
    {
        get => GetValue(FenProperty);
        set => SetValue(FenProperty, value);
    }

    public bool IsFlipped
    {
        get => GetValue(IsFlippedProperty);
        set => SetValue(IsFlippedProperty, value);
    }

    public bool IsInteractive
    {
        get => GetValue(IsInteractiveProperty);
        set => SetValue(IsInteractiveProperty, value);
    }

    public int EvaluationWhiteCp
    {
        get => GetValue(EvaluationWhiteCpProperty);
        set => SetValue(EvaluationWhiteCpProperty, value);
    }

    public string EvaluationText
    {
        get => GetValue(EvaluationTextProperty);
        set => SetValue(EvaluationTextProperty, value);
    }

    public string? LastMoveUci
    {
        get => GetValue(LastMoveUciProperty);
        set => SetValue(LastMoveUciProperty, value);
    }

    public string? BestMoveUci
    {
        get => GetValue(BestMoveUciProperty);
        set => SetValue(BestMoveUciProperty, value);
    }

    public bool BestMoveIsBrilliant
    {
        get => GetValue(BestMoveIsBrilliantProperty);
        set => SetValue(BestMoveIsBrilliantProperty, value);
    }

    public string? PlayedMoveClassification
    {
        get => GetValue(PlayedMoveClassificationProperty);
        set => SetValue(PlayedMoveClassificationProperty, value);
    }

    public bool ShowBestMoveArrow
    {
        get => GetValue(ShowBestMoveArrowProperty);
        set => SetValue(ShowBestMoveArrowProperty, value);
    }

    public bool ShowTopPvArrows
    {
        get => GetValue(ShowTopPvArrowsProperty);
        set => SetValue(ShowTopPvArrowsProperty, value);
    }

    public bool ShowThreatArrow
    {
        get => GetValue(ShowThreatArrowProperty);
        set => SetValue(ShowThreatArrowProperty, value);
    }

    public string? ThreatMoveUci
    {
        get => GetValue(ThreatMoveUciProperty);
        set => SetValue(ThreatMoveUciProperty, value);
    }

    public IReadOnlyList<MoveInfo>? TopPvMoves
    {
        get => GetValue(TopPvMovesProperty);
        set => SetValue(TopPvMovesProperty, value);
    }

    public string ArrowTheme
    {
        get => GetValue(ArrowThemeProperty);
        set => SetValue(ArrowThemeProperty, value);
    }

    public double ArrowOpacity
    {
        get => GetValue(ArrowOpacityProperty);
        set => SetValue(ArrowOpacityProperty, value);
    }

    public ICommand? MovePlayedCommand
    {
        get => GetValue(MovePlayedCommandProperty);
        set => SetValue(MovePlayedCommandProperty, value);
    }

    public event EventHandler<BoardMovePlayedArgs>? MovePlayed;

    public VirtualChessBoardControl()
    {
        InitializeComponent();
        BoardSurface.AttachOwner(this);
        SyncSurfaceState();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        const double evalBarAndGap = 28.0 + 8.0;
        const double borderThickness = 2.0;
        var maxBoardW = Math.Max(200.0, finalSize.Width - evalBarAndGap - borderThickness);
        var maxBoardH = Math.Max(200.0, finalSize.Height - borderThickness);
        var side = Math.Floor(Math.Min(maxBoardW, maxBoardH));

        if (BoardBorder != null && EvalBar != null)
        {
            BoardBorder.Width = side + borderThickness;
            BoardBorder.Height = side + borderThickness;
            EvalBar.Height = side + borderThickness;
        }

        return base.ArrangeOverride(finalSize);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (BoardSurface == null)
            return;

        if (change.Property == FenProperty ||
            change.Property == IsFlippedProperty ||
            change.Property == IsInteractiveProperty ||
            change.Property == LastMoveUciProperty ||
            change.Property == BestMoveUciProperty ||
            change.Property == BestMoveIsBrilliantProperty ||
            change.Property == PlayedMoveClassificationProperty ||
            change.Property == ShowBestMoveArrowProperty ||
            change.Property == ShowTopPvArrowsProperty ||
            change.Property == ShowThreatArrowProperty ||
            change.Property == ThreatMoveUciProperty ||
            change.Property == TopPvMovesProperty ||
            change.Property == ArrowThemeProperty ||
            change.Property == ArrowOpacityProperty)
        {
            SyncSurfaceState();
        }
    }

    private void SyncSurfaceState()
    {
        BoardSurface.UpdateBoardState(Fen);
        BoardSurface.InvalidateVisual();
    }

    internal void RaiseMovePlayed(BoardMovePlayedArgs args)
    {
        MovePlayed?.Invoke(this, args);
        if (MovePlayedCommand != null && MovePlayedCommand.CanExecute(args))
            MovePlayedCommand.Execute(args);
    }
}

/// <summary>
/// Vertical Chess.com-style advantage bar positioned alongside the 2D board.
/// </summary>
public sealed class VerticalEvalBarControl : Control
{
    public static readonly StyledProperty<int> EvaluationWhiteCpProperty =
        AvaloniaProperty.Register<VerticalEvalBarControl, int>(nameof(EvaluationWhiteCp), 0);

    public static readonly StyledProperty<string> EvaluationTextProperty =
        AvaloniaProperty.Register<VerticalEvalBarControl, string>(nameof(EvaluationText), "0.00");

    public static readonly StyledProperty<bool> IsFlippedProperty =
        AvaloniaProperty.Register<VerticalEvalBarControl, bool>(nameof(IsFlipped), false);

    private static readonly IBrush WhiteBarBrush = new SolidColorBrush(Color.Parse("#F4F5F7"));
    private static readonly IBrush BlackBarBrush = new SolidColorBrush(Color.Parse("#2B303D"));
    private static readonly IBrush BorderStrokeBrush = new SolidColorBrush(Color.Parse("#373F54"));
    private static readonly IPen BorderPen = new Pen(BorderStrokeBrush, 1.0);
    private static readonly IPen MidTickPen = new Pen(new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)), 1.0);
    private static readonly IBrush DarkLabelBrush = new SolidColorBrush(Color.Parse("#181B24"));
    private static readonly IBrush LightLabelBrush = new SolidColorBrush(Color.Parse("#F5F6F8"));

    static VerticalEvalBarControl()
    {
        AffectsRender<VerticalEvalBarControl>(
            EvaluationWhiteCpProperty,
            EvaluationTextProperty,
            IsFlippedProperty);
    }

    public int EvaluationWhiteCp
    {
        get => GetValue(EvaluationWhiteCpProperty);
        set => SetValue(EvaluationWhiteCpProperty, value);
    }

    public string EvaluationText
    {
        get => GetValue(EvaluationTextProperty);
        set => SetValue(EvaluationTextProperty, value);
    }

    public bool IsFlipped
    {
        get => GetValue(IsFlippedProperty);
        set => SetValue(IsFlippedProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 2 || h <= 2)
            return;

        var whiteFraction = EvalFormatter.ComputeWhitePercent(EvaluationWhiteCp) / 100.0;
        var outer = new Rect(0, 0, w, h);

        using (context.PushClip(new RoundedRect(outer, 6)))
        {
            if (!IsFlipped)
            {
                // White at bottom, Black at top
                var whiteH = h * whiteFraction;
                var blackH = h - whiteH;
                context.DrawRectangle(BlackBarBrush, null, new Rect(0, 0, w, blackH));
                context.DrawRectangle(WhiteBarBrush, null, new Rect(0, blackH, w, whiteH));
            }
            else
            {
                // Black at bottom, White at top
                var whiteH = h * whiteFraction;
                context.DrawRectangle(WhiteBarBrush, null, new Rect(0, 0, w, whiteH));
                context.DrawRectangle(BlackBarBrush, null, new Rect(0, whiteH, w, h - whiteH));
            }

            // Center equilibrium tick
            context.DrawLine(MidTickPen, new Point(0, h * 0.5), new Point(w, h * 0.5));
        }

        context.DrawRectangle(null, BorderPen, outer, 6, 6);

        var text = CompactEvalLabel(EvaluationText, EvaluationWhiteCp);
        var whiteAdvantage = EvaluationWhiteCp >= 0;
        var placeAtBottom = (!IsFlipped && whiteAdvantage) || (IsFlipped && !whiteAdvantage);
        var labelBrush = whiteAdvantage ? DarkLabelBrush : LightLabelBrush;

        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Cascadia Mono, Consolas, Inter, sans-serif", FontStyle.Normal, FontWeight.Bold),
            9.5,
            labelBrush);

        var tx = (w - formatted.Width) * 0.5;
        var ty = placeAtBottom ? h - formatted.Height - 5.0 : 5.0;
        context.DrawText(formatted, new Point(tx, ty));
    }

    private static string CompactEvalLabel(string? evaluationText, int evalWhiteCp)
    {
        if (!string.IsNullOrWhiteSpace(evaluationText))
        {
            var trimmed = evaluationText.Trim();
            if (trimmed.Contains('M', StringComparison.OrdinalIgnoreCase))
                return trimmed.TrimStart('+');
        }

        if (evalWhiteCp >= EvalFormatter.MateThreshold)
            return "M";
        if (evalWhiteCp <= -EvalFormatter.MateThreshold)
            return "-M";

        var absPawns = Math.Abs(evalWhiteCp) / 100.0;
        return absPawns >= 10.0
            ? absPawns.ToString("0", CultureInfo.InvariantCulture)
            : absPawns.ToString("0.0", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// Custom DPI-independent 8x8 vector board surface supporting click-to-move,
/// pointer drag-and-drop, legal move dots/rings, check halo, tactical arrows,
/// and Chess.com 10-tier classification badges directly on destination squares.
/// </summary>
public sealed class ChessBoardSurface : Control
{
    private static readonly IBrush LightSquareBrush = new SolidColorBrush(Color.Parse("#EEEED2"));
    private static readonly IBrush DarkSquareBrush = new SolidColorBrush(Color.Parse("#769656"));
    private static readonly IBrush LastMoveHighlightBrush = new SolidColorBrush(Color.FromArgb(140, 246, 246, 105));
    private static readonly IBrush SelectedSquareBrush = new SolidColorBrush(Color.FromArgb(185, 186, 202, 68));
    private static readonly IBrush CheckHaloBrush = new SolidColorBrush(Color.FromArgb(175, 239, 68, 68));
    private static readonly IBrush HoverRingBrush = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255));
    private static readonly IBrush LegalDotBrush = new SolidColorBrush(Color.FromArgb(88, 17, 24, 39));
    private static readonly IPen LegalCapturePen = new Pen(new SolidColorBrush(Color.FromArgb(105, 17, 24, 39)), 4.0);

    private static readonly IBrush WhitePieceFill = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IPen WhitePieceStroke = new Pen(new SolidColorBrush(Color.Parse("#1D212B")), 1.65, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IBrush BlackPieceFill = new SolidColorBrush(Color.Parse("#1E2330"));
    private static readonly IPen BlackPieceStroke = new Pen(new SolidColorBrush(Color.Parse("#E2E8F0")), 1.25, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly IPen WhiteInnerDetailPen = new Pen(new SolidColorBrush(Color.Parse("#2B3140")), 1.1, lineCap: PenLineCap.Round);
    private static readonly IPen BlackInnerDetailPen = new Pen(new SolidColorBrush(Color.Parse("#CBD5E1")), 1.0, lineCap: PenLineCap.Round);

    private static readonly IBrush CoordOnLightBrush = new SolidColorBrush(Color.Parse("#769656"));
    private static readonly IBrush CoordOnDarkBrush = new SolidColorBrush(Color.Parse("#EEEED2"));

    // Crisp Staunton-style vector silhouettes normalized in a 45x45 viewbox (zero emojis, zero bitmaps).
    private static readonly StreamGeometry PawnGeometry = StreamGeometry.Parse(
        "M22.5,9 C20.3,9 18.5,10.8 18.5,13 C18.5,14.5 19.3,15.8 20.5,16.5 C18.3,17.7 16.8,20 16.8,22.6 C16.8,24.8 17.9,26.8 19.6,28 C16.3,29.5 13.4,33.2 12.2,38.5 L32.8,38.5 C31.6,33.2 28.7,29.5 25.4,28 C27.1,26.8 28.2,24.8 28.2,22.6 C28.2,20 26.7,17.7 24.5,16.5 C25.7,15.8 26.5,14.5 26.5,13 C26.5,10.8 24.7,9 22.5,9 Z");

    private static readonly StreamGeometry RookGeometry = StreamGeometry.Parse(
        "M11,38.5 L34,38.5 L34,35 L11,35 Z M13,35 L14.5,30.5 L30.5,30.5 L32,35 Z M15,30.5 L15,18 L30,18 L30,30.5 Z M12,18 L12,10.5 L16.5,10.5 L16.5,13.5 L20,13.5 L20,10.5 L25,10.5 L25,13.5 L28.5,13.5 L28.5,10.5 L33,10.5 L33,18 Z");

    private static readonly StreamGeometry KnightGeometry = StreamGeometry.Parse(
        "M12.5,38.5 L33.5,38.5 L33.5,35 C33.5,27 32,16.5 24,11.5 C23.5,9.5 21.5,8.5 19.5,9.2 C18.2,9.7 17.5,11 17.5,11.8 C15,13.2 12.5,16.8 11.2,20.5 C10.6,22.2 11.5,23.8 13.2,24 C14.6,24.2 16.5,23 18.2,21.8 C18.8,24.4 17.2,27.8 14.5,31.2 C13.2,32.8 12.5,35.2 12.5,38.5 Z");

    private static readonly StreamGeometry BishopGeometry = StreamGeometry.Parse(
        "M22.5,7 C21.1,7 20,8.1 20,9.5 C20,10.6 20.7,11.5 21.7,11.9 C16.8,14.2 14,19.2 14,24.2 C14,27.6 15.8,30.4 18,32 L14,35.2 L11.5,38.5 L33.5,38.5 L31,35.2 L27,32 C29.2,30.4 31,27.6 31,24.2 C31,19.2 28.2,14.2 23.3,11.9 C24.3,11.5 25,10.6 25,9.5 C25,8.1 23.9,7 22.5,7 Z");

    private static readonly StreamGeometry QueenGeometry = StreamGeometry.Parse(
        "M11.5,38.5 L33.5,38.5 L32.2,34 L12.8,34 Z M13,33.5 L9,14.5 L16.2,24 L22.5,11.5 L28.8,24 L36,14.5 L32,33.5 Z M9,12.5 A2,2 0 1 1 9.01,12.5 Z M22.5,9.5 A2.2,2.2 0 1 1 22.51,9.5 Z M36,12.5 A2,2 0 1 1 36.01,12.5 Z");

    private static readonly StreamGeometry KingGeometry = StreamGeometry.Parse(
        "M21.2,6.5 L23.8,6.5 L23.8,9.8 L27,9.8 L27,12.2 L23.8,12.2 L23.8,15.5 L21.2,15.5 L21.2,12.2 L18,12.2 L18,9.8 L21.2,9.8 Z M12,38.5 L33,38.5 L33,35 L12,35 Z M13.5,34.5 C11.2,29.5 9.5,24.8 11.2,20.2 C12.5,16.8 16.5,15.2 20,17.5 C21.2,18.3 22,19.5 22.5,20.8 C23,19.5 23.8,18.3 25,17.5 C28.5,15.2 32.5,16.8 33.8,20.2 C35.5,24.8 33.8,29.5 31.5,34.5 Z");

    // Classification badge crisp vector icons (normalized in 24x24 box, zero emojis).
    private static readonly StreamGeometry StarIconGeometry = StreamGeometry.Parse(
        "M12,2.4 L14.8,8.2 L21.2,9.1 L16.5,13.6 L17.6,20 L12,17 L6.4,20 L7.5,13.6 L2.8,9.1 L9.2,8.2 Z");

    private static readonly StreamGeometry CheckIconGeometry = StreamGeometry.Parse(
        "M5.5,12.6 L10,17.2 L18.8,7.4");

    private static readonly StreamGeometry BookIconGeometry = StreamGeometry.Parse(
        "M4.5,6.5 C7.2,5.6 10,6.2 12,7.8 C14,6.2 16.8,5.6 19.5,6.5 L19.5,17.8 C16.8,16.8 14,17.3 12,18.8 C10,17.3 7.2,16.8 4.5,17.8 Z M12,7.8 L12,18.8");

    private static readonly StreamGeometry CrossIconGeometry = StreamGeometry.Parse(
        "M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5");

    private VirtualChessBoardControl? _owner;
    private DesktopChessBoard _board = DesktopChessBoard.CreateStartingPosition();
    private string? _selectedSquare;
    private IReadOnlyList<DesktopLegalMove> _legalFromSelected = [];
    private bool _isDragging;
    private string? _dragFromSquare;
    private char _dragPieceChar;
    private Point _dragPointerPos;
    private string? _dragHoverSquare;

    public ChessBoardSurface()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = true;
    }

    internal void AttachOwner(VirtualChessBoardControl owner)
    {
        _owner = owner;
    }

    internal void UpdateBoardState(string? fen)
    {
        if (!DesktopChessBoard.TryParseFen(fen, out var parsed))
            parsed = DesktopChessBoard.CreateStartingPosition();

        _board = parsed;
        _selectedSquare = null;
        _legalFromSelected = [];
        _isDragging = false;
        _dragFromSquare = null;
        _dragHoverSquare = null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsInfinity(availableSize.Width) ? 440.0 : availableSize.Width;
        var h = double.IsInfinity(availableSize.Height) ? w : availableSize.Height;
        var side = Math.Max(200.0, Math.Min(w, h));
        return new Size(side, side);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_owner == null || !_owner.IsInteractive)
            return;

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var pos = e.GetPosition(this);
        if (!TryHitSquare(pos, out var file, out var rank))
            return;

        var clickedSquare = DesktopChessBoard.SquareToString(rank * 8 + file);

        // If a square was already selected and clicked square is a legal target -> execute click-to-move.
        if (_selectedSquare != null && _selectedSquare != clickedSquare &&
            _legalFromSelected.Any(m => string.Equals(m.ToSquare, clickedSquare, StringComparison.OrdinalIgnoreCase)))
        {
            ExecuteMove(_selectedSquare, clickedSquare);
            e.Handled = true;
            return;
        }

        // Otherwise select side-to-move piece and begin drag tracking.
        if (_board.IsSideToMovePiece(file, rank))
        {
            _selectedSquare = clickedSquare;
            _legalFromSelected = _board.GetLegalMovesFrom(clickedSquare);
            _isDragging = true;
            _dragFromSquare = clickedSquare;
            _dragPieceChar = _board.GetPieceChar(file, rank);
            _dragPointerPos = pos;
            _dragHoverSquare = clickedSquare;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        // Clear selection when clicking empty or opponent non-target square.
        if (_selectedSquare != null)
        {
            _selectedSquare = null;
            _legalFromSelected = [];
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging)
            return;

        _dragPointerPos = e.GetPosition(this);
        _dragHoverSquare = TryHitSquare(_dragPointerPos, out var file, out var rank)
            ? DesktopChessBoard.SquareToString(rank * 8 + file)
            : null;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
            return;

        var pos = e.GetPosition(this);
        var from = _dragFromSquare;
        _isDragging = false;
        _dragFromSquare = null;
        _dragHoverSquare = null;
        e.Pointer.Capture(null);

        if (from != null && TryHitSquare(pos, out var file, out var rank))
        {
            var dropSquare = DesktopChessBoard.SquareToString(rank * 8 + file);
            if (!string.Equals(from, dropSquare, StringComparison.OrdinalIgnoreCase) &&
                _legalFromSelected.Any(m => string.Equals(m.ToSquare, dropSquare, StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteMove(from, dropSquare);
                e.Handled = true;
                return;
            }
        }

        InvalidateVisual();
        e.Handled = true;
    }

    private void ExecuteMove(string from, string to)
    {
        var outcome = _board.TryMakeMove(from, to, 'q');
        _selectedSquare = null;
        _legalFromSelected = [];
        if (outcome == null)
        {
            InvalidateVisual();
            return;
        }

        _board = outcome.BoardAfter;
        InvalidateVisual();
        _owner?.RaiseMovePlayed(new BoardMovePlayedArgs(
            outcome.FromSquare,
            outcome.ToSquare,
            outcome.IsPromotion ? 'q' : '\0',
            outcome.Uci,
            outcome.San,
            outcome.FenAfter));
    }

    private bool TryHitSquare(Point p, out int file, out int rank)
    {
        file = -1;
        rank = -1;
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 8)
            return false;

        var sqSize = side / 8.0;
        var col = (int)Math.Floor(p.X / sqSize);
        var row = (int)Math.Floor(p.Y / sqSize);
        if (col is < 0 or > 7 || row is < 0 or > 7)
            return false;

        var flipped = _owner?.IsFlipped == true;
        file = flipped ? 7 - col : col;
        rank = flipped ? row : 7 - row;
        return true;
    }

    private Rect GetSquareRect(int file, int rank, double sqSize, bool flipped)
    {
        var col = flipped ? 7 - file : file;
        var row = flipped ? rank : 7 - rank;
        return new Rect(col * sqSize, row * sqSize, sqSize, sqSize);
    }

    private Point GetSquareCenter(int file, int rank, double sqSize, bool flipped)
    {
        var r = GetSquareRect(file, rank, sqSize, flipped);
        return new Point(r.X + r.Width * 0.5, r.Y + r.Height * 0.5);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 8)
            return;

        var sqSize = side / 8.0;
        var flipped = _owner?.IsFlipped == true;

        var hasLastMove = DesktopChessBoard.TryParseUci(_owner?.LastMoveUci, out var lastFrom, out var lastTo, out _);
        var checkedKingSq = _board.CheckedKingSquare;

        // 1. Draw 8x8 board squares + highlights + coordinates
        for (var rank = 0; rank < 8; rank++)
        {
            for (var file = 0; file < 8; file++)
            {
                var rect = GetSquareRect(file, rank, sqSize, flipped);
                var isLight = ((file + rank) & 1) == 1;
                context.DrawRectangle(isLight ? LightSquareBrush : DarkSquareBrush, null, rect);

                var sqName = DesktopChessBoard.SquareToString(rank * 8 + file);

                if (hasLastMove && (sqName == lastFrom || sqName == lastTo))
                    context.DrawRectangle(LastMoveHighlightBrush, null, rect);

                if (_selectedSquare == sqName)
                    context.DrawRectangle(SelectedSquareBrush, null, rect);

                if (checkedKingSq == sqName)
                    context.DrawRectangle(CheckHaloBrush, null, rect);

                if (_isDragging && _dragHoverSquare == sqName)
                {
                    var inset = rect.Deflate(2.0);
                    context.DrawRectangle(null, new Pen(HoverRingBrush, 2.5), inset);
                }

                // Rank & file coordinates along outer edges
                var col = flipped ? 7 - file : file;
                var row = flipped ? rank : 7 - rank;
                var coordBrush = isLight ? CoordOnLightBrush : CoordOnDarkBrush;

                if (col == 0)
                {
                    var rankLabel = new FormattedText(
                        ((char)('1' + rank)).ToString(),
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.Bold),
                        Math.Max(9.0, sqSize * 0.19),
                        coordBrush);
                    context.DrawText(rankLabel, new Point(rect.X + 3.0, rect.Y + 2.0));
                }

                if (row == 7)
                {
                    var fileLabel = new FormattedText(
                        ((char)('a' + file)).ToString(),
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.Bold),
                        Math.Max(9.0, sqSize * 0.19),
                        coordBrush);
                    context.DrawText(
                        fileLabel,
                        new Point(rect.Right - fileLabel.Width - 3.5, rect.Bottom - fileLabel.Height - 1.5));
                }
            }
        }

        // 2. Legal move destination dots & capture rings
        foreach (var move in _legalFromSelected)
        {
            if (!DesktopChessBoard.TryParseSquareCoords(move.ToSquare, out var tf, out var tr))
                continue;

            var center = GetSquareCenter(tf, tr, sqSize, flipped);
            if (move.IsCapture)
            {
                context.DrawEllipse(null, LegalCapturePen, center, sqSize * 0.41, sqSize * 0.41);
            }
            else
            {
                context.DrawEllipse(LegalDotBrush, null, center, sqSize * 0.16, sqSize * 0.16);
            }
        }

        // 3. Draw static pieces
        for (var rank = 0; rank < 8; rank++)
        {
            for (var file = 0; file < 8; file++)
            {
                var ch = _board.GetPieceChar(file, rank);
                if (ch == '\0')
                    continue;

                var sqName = DesktopChessBoard.SquareToString(rank * 8 + file);
                if (_isDragging && _dragFromSquare == sqName)
                    continue;

                var rect = GetSquareRect(file, rank, sqSize, flipped);
                DrawPiece(context, ch, rect);
            }
        }

        // 4. Draw board arrows (secondary PV, played vs best, threat)
        DrawArrows(context, sqSize, flipped, hasLastMove ? _owner?.LastMoveUci : null);

        // 5. Draw Chess.com-style classification badge on top-right corner of destination square
        if (hasLastMove && !string.IsNullOrWhiteSpace(_owner?.PlayedMoveClassification) &&
            DesktopChessBoard.TryParseSquareCoords(lastTo, out var destFile, out var destRank))
        {
            var destRect = GetSquareRect(destFile, destRank, sqSize, flipped);
            DrawClassificationBadge(context, destRect, _owner.PlayedMoveClassification!);
        }

        // 6. Draw floating dragged piece on top
        if (_isDragging && _dragPieceChar != '\0')
        {
            var dragSize = sqSize * 1.08;
            var dragRect = new Rect(
                _dragPointerPos.X - dragSize * 0.5,
                _dragPointerPos.Y - dragSize * 0.5,
                dragSize,
                dragSize);
            DrawPiece(context, _dragPieceChar, dragRect);
        }
    }

    private void DrawPiece(DrawingContext context, char fenPiece, Rect rect)
    {
        var isWhite = char.IsUpper(fenPiece);
        var geo = char.ToUpperInvariant(fenPiece) switch
        {
            'P' => PawnGeometry,
            'R' => RookGeometry,
            'N' => KnightGeometry,
            'B' => BishopGeometry,
            'Q' => QueenGeometry,
            'K' => KingGeometry,
            _ => null
        };

        if (geo == null)
            return;

        var scale = rect.Width / 45.0;
        var transform = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(rect.X, rect.Y);

        using (context.PushTransform(transform))
        {
            context.DrawGeometry(
                isWhite ? WhitePieceFill : BlackPieceFill,
                isWhite ? WhitePieceStroke : BlackPieceStroke,
                geo);

            // Crisp internal accent lines for extra visual distinction
            var detailPen = isWhite ? WhiteInnerDetailPen : BlackInnerDetailPen;
            switch (char.ToUpperInvariant(fenPiece))
            {
                case 'R':
                    context.DrawLine(detailPen, new Point(14.5, 31.0), new Point(30.5, 31.0));
                    context.DrawLine(detailPen, new Point(15.0, 18.5), new Point(30.0, 18.5));
                    break;
                case 'K':
                    context.DrawLine(detailPen, new Point(13.5, 34.5), new Point(31.5, 34.5));
                    break;
                case 'Q':
                    context.DrawLine(detailPen, new Point(13.2, 34.0), new Point(31.8, 34.0));
                    break;
                case 'B':
                    context.DrawLine(detailPen, new Point(18.5, 22.0), new Point(26.5, 22.0));
                    context.DrawLine(detailPen, new Point(22.5, 18.0), new Point(22.5, 26.0));
                    break;
                case 'N':
                    context.DrawEllipse(isWhite ? BlackPieceFill : WhitePieceFill, null, new Point(16.6, 16.4), 1.3, 1.3);
                    break;
            }
        }
    }

    private void DrawArrows(DrawingContext context, double sqSize, bool flipped, string? playedMoveUci)
    {
        if (_owner == null)
            return;

        var opacity = KazakSettings.NormalizeArrowOpacity(_owner.ArrowOpacity);
        var theme = KazakSettings.NormalizeArrowTheme(_owner.ArrowTheme);

        // Top-3 PV secondary arrows (rank 2 & 3)
        if (_owner.ShowTopPvArrows && _owner.TopPvMoves is { Count: > 1 } pvMoves)
        {
            var limit = Math.Min(3, pvMoves.Count);
            for (var i = 1; i < limit; i++)
            {
                var moveUci = pvMoves[i].Move;
                if (string.IsNullOrWhiteSpace(moveUci))
                    continue;

                var secondaryColor = GetSecondaryArrowColor(theme, i);
                DrawArrow(context, moveUci, sqSize, flipped, secondaryColor, opacity * 0.58, sqSize * 0.11, dashed: false);
            }
        }

        // Played move arrow (when different from best move and best arrow is shown)
        if (_owner.ShowBestMoveArrow &&
            !string.IsNullOrWhiteSpace(playedMoveUci) &&
            !string.IsNullOrWhiteSpace(_owner.BestMoveUci) &&
            !string.Equals(playedMoveUci.Trim(), _owner.BestMoveUci.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            var playedColor = Color.Parse("#64748B");
            DrawArrow(context, playedMoveUci, sqSize, flipped, playedColor, opacity * 0.60, sqSize * 0.11, dashed: false);
        }

        // Best move arrow (or purple brilliant arrow)
        if (_owner.ShowBestMoveArrow && !string.IsNullOrWhiteSpace(_owner.BestMoveUci))
        {
            var bestColor = _owner.BestMoveIsBrilliant
                ? Color.Parse("#A855F7")
                : GetPrimaryArrowColor(theme);
            DrawArrow(context, _owner.BestMoveUci, sqSize, flipped, bestColor, opacity * 0.92, sqSize * 0.15, dashed: false);
        }

        // Optional opponent Threat Arrow (dashed red-orange)
        if (_owner.ShowThreatArrow && !string.IsNullOrWhiteSpace(_owner.ThreatMoveUci))
        {
            var threatColor = theme == KazakSettings.ArrowThemeColorblind
                ? Color.Parse("#D97706")
                : Color.Parse("#F97316");
            DrawArrow(context, _owner.ThreatMoveUci, sqSize, flipped, threatColor, opacity * 0.90, sqSize * 0.13, dashed: true);
        }
    }

    private void DrawArrow(
        DrawingContext context,
        string uci,
        double sqSize,
        bool flipped,
        Color baseColor,
        double alpha,
        double shaftWidth,
        bool dashed)
    {
        if (!DesktopChessBoard.TryParseUci(uci, out var fromSq, out var toSq, out _))
            return;

        if (!DesktopChessBoard.TryParseSquareCoords(fromSq, out var ff, out var fr) ||
            !DesktopChessBoard.TryParseSquareCoords(toSq, out var tf, out var tr))
        {
            return;
        }

        var start = GetSquareCenter(ff, fr, sqSize, flipped);
        var end = GetSquareCenter(tf, tr, sqSize, flipped);
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 4.0)
            return;

        var ux = dx / len;
        var uy = dy / len;
        var headLen = Math.Max(12.0, shaftWidth * 2.25);
        var headHalfW = shaftWidth * 1.35;

        var lineStart = new Point(start.X + ux * (sqSize * 0.14), start.Y + uy * (sqSize * 0.14));
        var lineEnd = new Point(end.X - ux * headLen, end.Y - uy * headLen);

        var aByte = (byte)Math.Clamp((int)Math.Round(alpha * 255.0), 40, 245);
        var color = Color.FromArgb(aByte, baseColor.R, baseColor.G, baseColor.B);
        var brush = new SolidColorBrush(color);
        var pen = dashed
            ? new Pen(brush, shaftWidth, dashStyle: new DashStyle([1.8, 1.4], 0), lineCap: PenLineCap.Flat)
            : new Pen(brush, shaftWidth, lineCap: PenLineCap.Round);

        context.DrawLine(pen, lineStart, lineEnd);

        // Arrowhead triangle
        var tip = end;
        var perpX = -uy;
        var perpY = ux;
        var left = new Point(lineEnd.X + perpX * headHalfW, lineEnd.Y + perpY * headHalfW);
        var right = new Point(lineEnd.X - perpX * headHalfW, lineEnd.Y - perpY * headHalfW);

        var headGeo = new StreamGeometry();
        using (var g = headGeo.Open())
        {
            g.BeginFigure(tip, true);
            g.LineTo(left);
            g.LineTo(right);
            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, headGeo);
    }

    private static Color GetPrimaryArrowColor(string theme) => theme switch
    {
        KazakSettings.ArrowThemeColorblind => Color.Parse("#3B82F6"),
        KazakSettings.ArrowThemeHighContrast => Color.Parse("#00E5FF"),
        _ => Color.Parse("#22C55E")
    };

    private static Color GetSecondaryArrowColor(string theme, int index) => theme switch
    {
        KazakSettings.ArrowThemeColorblind => index == 1 ? Color.Parse("#0EA5E9") : Color.Parse("#6366F1"),
        KazakSettings.ArrowThemeHighContrast => index == 1 ? Color.Parse("#FACC15") : Color.Parse("#FB7185"),
        _ => index == 1 ? Color.Parse("#38BDF8") : Color.Parse("#94A3B8")
    };

    private static void DrawClassificationBadge(DrawingContext context, Rect squareRect, string classification)
    {
        var key = classification.Trim().ToLowerInvariant();
        if (key is "" or "unknown")
            return;

        var (bgHex, symbol, vectorKind) = key switch
        {
            "brilliant" => ("#A855F7", "!!", BadgeVectorKind.Text),
            "great" => ("#5C8BB0", "!", BadgeVectorKind.Text),
            "best" => ("#96BC4B", "", BadgeVectorKind.Star),
            "excellent" => ("#96BC4B", "", BadgeVectorKind.Check),
            "good" => ("#96AF8B", "", BadgeVectorKind.Check),
            "book" => ("#A88865", "", BadgeVectorKind.Book),
            "inaccuracy" => ("#F7C631", "?!", BadgeVectorKind.Text),
            "mistake" => ("#E58F2A", "?", BadgeVectorKind.Text),
            "miss" => ("#FF7769", "", BadgeVectorKind.Cross),
            "blunder" => ("#CA3431", "??", BadgeVectorKind.Text),
            _ => ("", "", BadgeVectorKind.None)
        };

        if (vectorKind == BadgeVectorKind.None)
            return;

        var radius = Math.Clamp(squareRect.Width * 0.175, 8.5, 14.0);
        var center = new Point(squareRect.Right - radius * 0.72, squareRect.Y + radius * 0.72);
        var fill = new SolidColorBrush(Color.Parse(bgHex));
        var ringPen = new Pen(new SolidColorBrush(Colors.White), 1.4);

        context.DrawEllipse(fill, ringPen, center, radius, radius);

        var iconFg = key == "inaccuracy" ? new SolidColorBrush(Color.Parse("#181B24")) : new SolidColorBrush(Colors.White);
        if (vectorKind == BadgeVectorKind.Text)
        {
            var ft = new FormattedText(
                symbol,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface("Inter, Segoe UI, sans-serif", FontStyle.Normal, FontWeight.ExtraBold),
                radius * 1.12,
                iconFg);
            context.DrawText(ft, new Point(center.X - ft.Width * 0.5, center.Y - ft.Height * 0.52));
            return;
        }

        var iconScale = (radius * 1.32) / 24.0;
        var transform = Matrix.CreateScale(iconScale, iconScale) *
                        Matrix.CreateTranslation(center.X - 12.0 * iconScale, center.Y - 12.0 * iconScale);

        using (context.PushTransform(transform))
        {
            switch (vectorKind)
            {
                case BadgeVectorKind.Star:
                    context.DrawGeometry(iconFg, null, StarIconGeometry);
                    break;
                case BadgeVectorKind.Check:
                    context.DrawGeometry(null, new Pen(iconFg, 2.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), CheckIconGeometry);
                    break;
                case BadgeVectorKind.Book:
                    context.DrawGeometry(null, new Pen(iconFg, 2.0, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), BookIconGeometry);
                    break;
                case BadgeVectorKind.Cross:
                    context.DrawGeometry(null, new Pen(iconFg, 2.8, lineCap: PenLineCap.Round), CrossIconGeometry);
                    break;
            }
        }
    }

    private enum BadgeVectorKind
    {
        None,
        Text,
        Star,
        Check,
        Book,
        Cross
    }
}
