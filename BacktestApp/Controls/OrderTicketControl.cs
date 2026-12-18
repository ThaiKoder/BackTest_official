using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MarketData.Core;
using System;
using System.Globalization;
using System.Linq;

namespace BacktestApp.Controls;

internal enum OrderTicketType : sbyte
{
    Market,
    Limit,
    Stop
}

/// <summary>
/// Draws and owns the state of the compact order-entry ticket displayed over
/// the chart. The control deliberately uses one rendering surface rather than
/// composing a second set of standard form controls.
/// <para>
/// The Strategy Builder reuses the same ticket for the levels of a strategy position (refonte §20) through
/// <see cref="OpenForReference"/>: the prices are then a dynamic reference (a characteristic such as « N.Low »),
/// never a fixed price taken from the construction chart, so the entry price is shown as that reference and is
/// not editable, and the exit ticks are offsets beyond it (0 allowed: at the reference itself).
/// </para>
/// </summary>
public sealed class OrderTicketControl : Control
{
    private enum EditableExitField : byte
    {
        None,
        EntryPrice,
        TakeProfit,
        StopLoss
    }

    private const double PanelRadius = 8;
    private const double ElementRadius = 5;
    private const double HorizontalPadding = 14;
    private const int DefaultTakeProfitTicks = 75;
    private const int DefaultStopLossTicks = 32;

    private readonly IBrush _backgroundBrush;
    private readonly IBrush _surfaceBrush;
    private readonly IBrush _mutedBrush;
    private readonly IBrush _primaryBrush;
    private readonly IBrush _buyBrush;
    private readonly IBrush _sellBrush;
    private readonly IBrush _buySelectedBrush;
    private readonly IBrush _sellSelectedBrush;
    private readonly IBrush _onActionBrush;
    private readonly IBrush _accentBrush;
    private readonly Pen _separatorPen;
    private readonly Pen _closePen;
    private readonly Cursor _arrowCursor = new(StandardCursorType.Arrow);
    private readonly Cursor _handCursor = new(StandardCursorType.Hand);
    private readonly Cursor _dragCursor = new(StandardCursorType.SizeAll);
    private readonly Cursor _textCursor = new(StandardCursorType.Ibeam);
    private readonly TranslateTransform _translation = new();

    private Rect _headerBounds;
    private Rect _closeBounds;
    private Rect _sellBounds;
    private Rect _buyBounds;
    private Rect _marketBounds;
    private Rect _limitBounds;
    private Rect _stopBounds;
    private Rect _takeProfitToggleBounds;
    private Rect _stopLossToggleBounds;
    private Rect _takeProfitValueBounds;
    private Rect _stopLossValueBounds;
    private Rect _entryPriceBounds;
    private Rect _actionBounds;
    private bool _isDragging;
    private Point _dragPointerOrigin;
    private Point _dragTranslationOrigin;
    private EditableExitField _editableExitField;
    private bool _replaceExitValueOnInput;
    private string _entryPriceEditText = string.Empty;

    public OrderTicketControl()
    {
        Focusable = true;
        ClipToBounds = true;
        IsVisible = false;
        RenderTransform = _translation;
        Cursor = _arrowCursor;
        _backgroundBrush = new SolidColorBrush(ChartPalette.Background);
        _surfaceBrush = new SolidColorBrush(ChartPalette.Surface);
        _mutedBrush = new SolidColorBrush(ChartPalette.Text);
        _primaryBrush = Brushes.White;
        _buyBrush = new SolidColorBrush(ChartPalette.Positive);
        _sellBrush = new SolidColorBrush(ChartPalette.Negative);
        _buySelectedBrush = new SolidColorBrush(
            ChartPalette.WithAlpha(70, ChartPalette.Positive));
        _sellSelectedBrush = new SolidColorBrush(
            ChartPalette.WithAlpha(70, ChartPalette.Negative));
        _onActionBrush = new SolidColorBrush(ChartPalette.OnAccent);
        _accentBrush = new SolidColorBrush(ChartPalette.Accent);
        _separatorPen = new Pen(
            new SolidColorBrush(ChartPalette.WithAlpha(90, ChartPalette.Text)),
            1);
        _closePen = new Pen(_primaryBrush, 2, lineCap: PenLineCap.Round);
    }

    internal SimulatedOrderSide SelectedSide { get; private set; } =
        SimulatedOrderSide.Buy;
    internal OrderTicketType SelectedType { get; private set; } =
        OrderTicketType.Market;
    internal bool IsTakeProfitEnabled { get; private set; }
    internal bool IsStopLossEnabled { get; private set; }
    internal int Quantity { get; private set; } = 1;
    internal int TakeProfitTicks { get; private set; } = DefaultTakeProfitTicks;
    internal int StopLossTicks { get; private set; } = DefaultStopLossTicks;
    internal string InstrumentLabel { get; private set; } = "NQ";

    /// <summary>The dynamic reference the levels are anchored on (Strategy Builder), null for a simulated order.</summary>
    internal string? ReferenceLabel { get; private set; }

    internal bool IsReferenceMode => ReferenceLabel != null;

    /// <summary>Smallest exit offset: a simulated order needs a distance, a reference level may sit on it.</summary>
    private int MinimumExitTicks => IsReferenceMode ? 0 : 1;
    internal long ReferencePriceFixed { get; private set; }
    internal long EntryPriceFixed { get; private set; }
    internal int? EnabledTakeProfitTicks =>
        IsTakeProfitEnabled ? TakeProfitTicks : null;
    internal int? EnabledStopLossTicks =>
        IsStopLossEnabled ? StopLossTicks : null;
    internal bool IsActionEnabled => SelectedType is
        OrderTicketType.Market or OrderTicketType.Limit;
    internal string ActionLabel => IsReferenceMode
        ? $"APPLY · {SelectedSide.ToString().ToUpperInvariant()} {SelectedType.ToString().ToUpperInvariant()}"
        : $"{SelectedSide.ToString().ToUpperInvariant()} {Quantity} " +
          SelectedType.ToString().ToUpperInvariant();

    internal Point Test_CloseTarget => _closeBounds.Center;
    internal Point Test_HeaderTarget => new(_headerBounds.Center.X, 24);
    internal Point Test_BuyTarget => _buyBounds.Center;
    internal Point Test_LimitTarget => _limitBounds.Center;
    internal Point Test_StopTarget => _stopBounds.Center;
    internal Point Test_TakeProfitTarget => _takeProfitToggleBounds.Center;
    internal Point Test_StopLossTarget => _stopLossToggleBounds.Center;
    internal Point Test_TakeProfitValueTarget => _takeProfitValueBounds.Center;
    internal Point Test_StopLossValueTarget => _stopLossValueBounds.Center;
    internal Point Test_EntryPriceTarget => _entryPriceBounds.Center;
    internal Point Test_ActionTarget => _actionBounds.Center;
    internal StandardCursorType Test_CursorType { get; private set; } =
        StandardCursorType.Arrow;

    public event EventHandler? CloseRequested;
    public event EventHandler? SubmitRequested;
    public event EventHandler? ConfigurationChanged;

    internal void Open(
        SimulatedOrderSide side,
        string? instrumentLabel,
        long referencePriceFixed)
    {
        SelectedSide = side;
        SelectedType = OrderTicketType.Market;
        IsTakeProfitEnabled = false;
        IsStopLossEnabled = false;
        TakeProfitTicks = DefaultTakeProfitTicks;
        StopLossTicks = DefaultStopLossTicks;
        _editableExitField = EditableExitField.None;
        Quantity = 1;
        InstrumentLabel = string.IsNullOrWhiteSpace(instrumentLabel)
            ? "NQ"
            : instrumentLabel;
        ReferenceLabel = null;
        ReferencePriceFixed = referencePriceFixed;
        EntryPriceFixed = referencePriceFixed;
        _entryPriceEditText = FormatEditablePrice(referencePriceFixed);
        IsVisible = true;
        UpdateInteractionBounds();
        InvalidateVisual();
    }

    /// <summary>
    /// Opens the ticket on a dynamic reference of a strategy (refonte §20): direction and entry type of the position,
    /// and the exits asked for enabled at 0 tick from the reference. <paramref name="referencePriceFixed"/> only
    /// places the illustration; the result keeps the reference, never this price.
    /// </summary>
    internal void OpenForReference(
        SimulatedOrderSide side,
        OrderTicketType type,
        string referenceLabel,
        long referencePriceFixed,
        bool stopLoss,
        bool takeProfit)
    {
        Open(side, referenceLabel, referencePriceFixed);
        ReferenceLabel = referenceLabel;
        SelectedType = type == OrderTicketType.Limit ? OrderTicketType.Limit : OrderTicketType.Market;
        IsStopLossEnabled = stopLoss;
        IsTakeProfitEnabled = takeProfit;
        StopLossTicks = 0;
        TakeProfitTicks = 0;
        UpdateInteractionBounds();
        InvalidateVisual();
    }

    internal void Close()
    {
        IsVisible = false;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    internal void UpdateLimitPriceFromChart(long priceFixed)
    {
        EntryPriceFixed = priceFixed;
        _entryPriceEditText = FormatEditablePrice(priceFixed);
        _replaceExitValueOnInput = true;
        InvalidateVisual();
    }

    internal void UpdateLimitExitFromChart(
        SimulatedOrderAxisKind kind,
        int? ticks)
    {
        if (kind == SimulatedOrderAxisKind.StopLoss)
        {
            IsStopLossEnabled = ticks is not null;
            if (ticks is int stopLossTicks)
                StopLossTicks = stopLossTicks;
        }
        else
        {
            IsTakeProfitEnabled = ticks is not null;
            if (ticks is int takeProfitTicks)
                TakeProfitTicks = takeProfitTicks;
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        Rect panel = new(0, 0, Bounds.Width, Bounds.Height);
        UpdateInteractionBounds();
        context.DrawRectangle(
            _backgroundBrush,
            null,
            new RoundedRect(panel, PanelRadius));

        double width = Bounds.Width;
        double contentWidth = width - HorizontalPadding * 2;
        double price = ReferencePriceFixed /
                       (double)MarketDataFormat.FixedPointScale;
        string priceText = price.ToString("N2", CultureInfo.InvariantCulture);

        DrawText(context, InstrumentLabel, 14, 14, 12, _primaryBrush, true);
        DrawText(context, IsReferenceMode ? "DYNAMIC REFERENCE · STRATEGY" : "SIMULATED ORDER", 14, 32, 9, _mutedBrush);
        DrawClose(context, _closeBounds);

        DrawQuote(
            context,
            _sellBounds,
            "SELL",
            priceText,
            SimulatedOrderSide.Sell,
            _sellBrush);
        DrawQuote(
            context,
            _buyBounds,
            "BUY",
            priceText,
            SimulatedOrderSide.Buy,
            _buyBrush);

        double tabsTop = 116;
        DrawTypeTab(context, _marketBounds, "MARKET", OrderTicketType.Market);
        DrawTypeTab(context, _limitBounds, "LIMIT", OrderTicketType.Limit);
        DrawTypeTab(context, _stopBounds, "STOP", OrderTicketType.Stop);
        context.DrawLine(
            _separatorPen,
            new Point(HorizontalPadding, tabsTop + 38),
            new Point(width - HorizontalPadding, tabsTop + 38));

        double limitOffset = SelectedType == OrderTicketType.Limit ? 58 : 0;
        if (SelectedType == OrderTicketType.Limit)
        {
            DrawText(
                context,
                "ENTRY PRICE",
                HorizontalPadding,
                166,
                9,
                _mutedBrush,
                true);
            DrawSurface(context, _entryPriceBounds);
            DrawText(
                context,
                ReferenceLabel ?? FormatEditablePrice(EntryPriceFixed),
                _entryPriceBounds.X + 10,
                _entryPriceBounds.Y + 12,
                12,
                _primaryBrush);
        }
        else
        {
            _entryPriceBounds = default;
        }

        DrawText(
            context,
            "UNITS",
            HorizontalPadding,
            170 + limitOffset,
            9,
            _mutedBrush,
            true);
        Rect units = new(
            HorizontalPadding,
            188 + limitOffset,
            contentWidth,
            40);
        DrawSurface(context, units);
        DrawText(context, Quantity.ToString(CultureInfo.InvariantCulture), units.X + 10,
            units.Y + 12, 12, _primaryBrush);
        DrawTextRight(context, "1 contract", units.Right - 10, units.Y + 12, 10,
            _mutedBrush);

        Rect summary = new(
            HorizontalPadding,
            240 + limitOffset,
            contentWidth,
            78);
        DrawSurface(context, summary);
        DrawSummaryLine(context, summary, 13, "Trade value", "—");
        DrawSummaryLine(context, summary, 35, "Available margin", "—");
        DrawSummaryLine(
            context,
            summary,
            57,
            "Tick value",
            NqFuturesContract.TickValueLabel);

        DrawText(
            context,
            "EXITS",
            HorizontalPadding,
            338 + limitOffset,
            10,
            _primaryBrush,
            true);
        DrawExit(
            context,
            "Take profit ticks",
            TakeProfitTicks.ToString(CultureInfo.InvariantCulture),
            360 + limitOffset,
            IsTakeProfitEnabled,
            out _takeProfitToggleBounds,
            out _takeProfitValueBounds);
        DrawExit(
            context,
            "Stop loss ticks",
            StopLossTicks.ToString(CultureInfo.InvariantCulture),
            428 + limitOffset,
            IsStopLossEnabled,
            out _stopLossToggleBounds,
            out _stopLossValueBounds);

        Rect ratio = new(
            HorizontalPadding,
            496 + limitOffset,
            contentWidth,
            36);
        DrawSurface(context, ratio);
        DrawText(context, "Risk / Reward", ratio.X + 10, ratio.Y + 11, 10, _mutedBrush);
        DrawTextRight(context, "—", ratio.Right - 10, ratio.Y + 11, 10, _mutedBrush);
        DrawText(
            context,
            "+  ADD LEVEL",
            HorizontalPadding,
            548 + limitOffset,
            10,
            _accentBrush,
            true);

        IBrush actionBrush = IsActionEnabled
            ? SelectedSide == SimulatedOrderSide.Buy
                ? _buyBrush
                : _sellBrush
            : _surfaceBrush;
        context.DrawRectangle(
            actionBrush,
            null,
            new RoundedRect(_actionBounds, ElementRadius));
        DrawTextCentered(
            context,
            ActionLabel,
            _actionBounds,
            12,
            IsActionEnabled ? _onActionBrush : _mutedBrush,
            true);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        Point point = e.GetPosition(this);
        if (_closeBounds.Contains(point))
        {
            Close();
            e.Handled = true;
            return;
        }
        else if (_sellBounds.Contains(point))
        {
            SelectedSide = SimulatedOrderSide.Sell;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_buyBounds.Contains(point))
        {
            SelectedSide = SimulatedOrderSide.Buy;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_marketBounds.Contains(point))
        {
            SelectedType = OrderTicketType.Market;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_limitBounds.Contains(point))
        {
            if (SelectedType != OrderTicketType.Limit)
            {
                EntryPriceFixed = ReferencePriceFixed;
                _entryPriceEditText = FormatEditablePrice(EntryPriceFixed);
            }
            SelectedType = OrderTicketType.Limit;
            UpdateInteractionBounds();
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_stopBounds.Contains(point))
        {
            SelectedType = OrderTicketType.Stop;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_takeProfitToggleBounds.Contains(point))
        {
            IsTakeProfitEnabled = !IsTakeProfitEnabled;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_stopLossToggleBounds.Contains(point))
        {
            IsStopLossEnabled = !IsStopLossEnabled;
            ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (_takeProfitValueBounds.Contains(point))
        {
            BeginExitEdit(EditableExitField.TakeProfit);
        }
        else if (_stopLossValueBounds.Contains(point))
        {
            BeginExitEdit(EditableExitField.StopLoss);
        }
        else if (_entryPriceBounds.Contains(point))
        {
            // A dynamic reference is never replaced by a price typed in the ticket.
            if (!IsReferenceMode)
                BeginExitEdit(EditableExitField.EntryPrice);
        }
        else if (_actionBounds.Contains(point))
        {
            if (!IsActionEnabled)
                return;

            SubmitRequested?.Invoke(this, EventArgs.Empty);
        }
        else if (_headerBounds.Contains(point))
        {
            BeginHeaderDrag(e);
        }
        else
        {
            return;
        }

        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isDragging && Parent is Visual parent)
        {
            Point current = e.GetPosition(parent);
            double requestedX = _dragTranslationOrigin.X +
                                current.X - _dragPointerOrigin.X;
            double requestedY = _dragTranslationOrigin.Y +
                                current.Y - _dragPointerOrigin.Y;
            _translation.X = ClampTranslation(
                requestedX,
                -Bounds.X,
                parent.Bounds.Width - Bounds.Right);
            _translation.Y = ClampTranslation(
                requestedY,
                -Bounds.Y,
                parent.Bounds.Height - Bounds.Bottom);
            SetCursor(_dragCursor, StandardCursorType.SizeAll);
            e.Handled = true;
            return;
        }

        UpdateCursor(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
            return;

        _isDragging = false;
        e.Pointer.Capture(null);
        UpdateCursor(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_editableExitField == EditableExitField.EntryPrice)
        {
            HandleEntryPriceText(e);
            return;
        }

        if (_editableExitField == EditableExitField.None ||
            string.IsNullOrEmpty(e.Text) ||
            e.Text.Any(character => !char.IsAsciiDigit(character)))
        {
            return;
        }

        int current = GetEditedExitTicks();
        string candidate = _replaceExitValueOnInput
            ? e.Text
            : current.ToString(CultureInfo.InvariantCulture) + e.Text;
        if (!int.TryParse(
                candidate,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int ticks) ||
            ticks < MinimumExitTicks || ticks > 1_000_000)
        {
            return;
        }

        SetEditedExitTicks(ticks);
        _replaceExitValueOnInput = false;
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_editableExitField == EditableExitField.None)
            return;

        if (e.Key == Key.Escape || e.Key == Key.Enter)
        {
            _editableExitField = EditableExitField.None;
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Back)
            return;

        if (_editableExitField == EditableExitField.EntryPrice)
        {
            if (_entryPriceEditText.Length > 0)
                _entryPriceEditText = _entryPriceEditText[..^1];
            TryApplyEntryPrice(_entryPriceEditText);
            _replaceExitValueOnInput = false;
            e.Handled = true;
            return;
        }

        SetEditedExitTicks(Math.Max(MinimumExitTicks, GetEditedExitTicks() / 10));
        _replaceExitValueOnInput = false;
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        e.Handled = true;
    }

    private void BeginHeaderDrag(PointerPressedEventArgs e)
    {
        if (Parent is not Visual parent)
            return;

        _editableExitField = EditableExitField.None;
        _isDragging = true;
        _dragPointerOrigin = e.GetPosition(parent);
        _dragTranslationOrigin = new Point(_translation.X, _translation.Y);
        e.Pointer.Capture(this);
        SetCursor(_dragCursor, StandardCursorType.SizeAll);
    }

    private void BeginExitEdit(EditableExitField field)
    {
        _editableExitField = field;
        _replaceExitValueOnInput = true;
        Focus();
        SetCursor(_textCursor, StandardCursorType.Ibeam);
    }

    private void HandleEntryPriceText(TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text))
            return;

        string normalized = e.Text.Replace(',', '.');
        if (normalized.Any(character =>
                !char.IsAsciiDigit(character) && character != '.'))
        {
            return;
        }

        string candidate = _replaceExitValueOnInput
            ? normalized
            : _entryPriceEditText + normalized;
        if (candidate.Count(character => character == '.') > 1 ||
            !TryApplyEntryPrice(candidate))
        {
            return;
        }

        _entryPriceEditText = candidate;
        _replaceExitValueOnInput = false;
        e.Handled = true;
    }

    private bool TryApplyEntryPrice(string candidate)
    {
        if (!decimal.TryParse(
                candidate,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal price) ||
            price <= 0)
        {
            return false;
        }

        decimal scaled = decimal.Round(
            price * MarketDataFormat.FixedPointScale,
            0,
            MidpointRounding.AwayFromZero);
        if (scaled > long.MaxValue)
            return false;

        EntryPriceFixed = (long)scaled;
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
        return true;
    }

    private int GetEditedExitTicks() => _editableExitField switch
    {
        EditableExitField.TakeProfit => TakeProfitTicks,
        EditableExitField.StopLoss => StopLossTicks,
        _ => 1
    };

    private void SetEditedExitTicks(int ticks)
    {
        if (_editableExitField == EditableExitField.TakeProfit)
            TakeProfitTicks = ticks;
        else if (_editableExitField == EditableExitField.StopLoss)
            StopLossTicks = ticks;
    }

    private void UpdateCursor(Point point)
    {
        if (_takeProfitValueBounds.Contains(point) ||
            _stopLossValueBounds.Contains(point) ||
            _entryPriceBounds.Contains(point))
        {
            SetCursor(_textCursor, StandardCursorType.Ibeam);
            return;
        }

        if (_closeBounds.Contains(point) ||
            _sellBounds.Contains(point) ||
            _buyBounds.Contains(point) ||
            _marketBounds.Contains(point) ||
            _limitBounds.Contains(point) ||
            _stopBounds.Contains(point) ||
            _takeProfitToggleBounds.Contains(point) ||
            _stopLossToggleBounds.Contains(point) ||
            (IsActionEnabled && _actionBounds.Contains(point)))
        {
            SetCursor(_handCursor, StandardCursorType.Hand);
            return;
        }

        if (_headerBounds.Contains(point))
            SetCursor(_dragCursor, StandardCursorType.SizeAll);
        else
            SetCursor(_arrowCursor, StandardCursorType.Arrow);
    }

    private void SetCursor(Cursor cursor, StandardCursorType type)
    {
        Cursor = cursor;
        Test_CursorType = type;
    }

    private static double ClampTranslation(double value, double first, double second) =>
        Math.Clamp(value, Math.Min(first, second), Math.Max(first, second));

    private static string FormatEditablePrice(long priceFixed) =>
        (priceFixed / (decimal)MarketDataFormat.FixedPointScale)
        .ToString("0.#########", CultureInfo.InvariantCulture);

    private void DrawQuote(
        DrawingContext context,
        Rect bounds,
        string label,
        string price,
        SimulatedOrderSide side,
        IBrush color)
    {
        bool selected = SelectedSide == side;
        context.DrawRectangle(
            selected
                ? (side == SimulatedOrderSide.Buy
                    ? _buySelectedBrush
                    : _sellSelectedBrush)
                : _surfaceBrush,
            null,
            new RoundedRect(bounds, ElementRadius));
        DrawText(context, label, bounds.X + 10, bounds.Y + 8, 10, color, true);
        DrawText(context, price, bounds.X + 10, bounds.Y + 27, 14,
            selected ? _primaryBrush : _mutedBrush, true);
    }

    private void DrawTypeTab(
        DrawingContext context,
        Rect bounds,
        string label,
        OrderTicketType type)
    {
        bool selected = SelectedType == type;
        DrawTextCentered(
            context,
            label,
            bounds,
            10,
            selected ? _primaryBrush : _mutedBrush,
            selected);
        if (selected)
        {
            IBrush brush = SelectedSide == SimulatedOrderSide.Buy
                ? _buyBrush
                : _sellBrush;
            context.DrawRectangle(
                brush,
                null,
                new RoundedRect(
                    new Rect(bounds.X + 8, bounds.Bottom - 3, bounds.Width - 16, 3),
                    1.5));
        }
    }

    private void DrawExit(
        DrawingContext context,
        string label,
        string value,
        double top,
        bool enabled,
        out Rect toggleBounds,
        out Rect valueBounds)
    {
        DrawText(context, label, HorizontalPadding, top, 10, _mutedBrush);
        toggleBounds = new Rect(Bounds.Width - 54, top - 7, 40, 22);
        DrawToggle(context, toggleBounds, enabled);
        valueBounds = new Rect(
            HorizontalPadding,
            top + 20,
            Bounds.Width - HorizontalPadding * 2,
            36);
        DrawSurface(context, valueBounds);
        DrawText(context, value, valueBounds.X + 10, valueBounds.Y + 11, 11,
            enabled ? _primaryBrush : _mutedBrush);
        DrawTextRight(context, "ticks", valueBounds.Right - 10, valueBounds.Y + 11,
            10, _mutedBrush);
    }

    private void UpdateInteractionBounds()
    {
        double width = Bounds.Width > 0 ? Bounds.Width : Width;
        double height = Bounds.Height > 0 ? Bounds.Height : Height;
        if (width <= 0 || height <= 0)
            return;

        double contentWidth = width - HorizontalPadding * 2;
        _headerBounds = new Rect(0, 0, width, 48);
        _closeBounds = new Rect(width - 38, 8, 30, 30);
        double quoteWidth = contentWidth / 2;
        _sellBounds = new Rect(HorizontalPadding, 52, quoteWidth, 54);
        _buyBounds = new Rect(HorizontalPadding + quoteWidth, 52, quoteWidth, 54);
        double tabWidth = contentWidth / 3;
        _marketBounds = new Rect(HorizontalPadding, 116, tabWidth, 38);
        _limitBounds = new Rect(HorizontalPadding + tabWidth, 116, tabWidth, 38);
        _stopBounds = new Rect(HorizontalPadding + tabWidth * 2, 116, tabWidth, 38);
        double limitOffset = SelectedType == OrderTicketType.Limit ? 58 : 0;
        _entryPriceBounds = SelectedType == OrderTicketType.Limit
            ? new Rect(HorizontalPadding, 184, contentWidth, 40)
            : default;
        _takeProfitToggleBounds = new Rect(width - 54, 353 + limitOffset, 40, 22);
        _takeProfitValueBounds = new Rect(
            HorizontalPadding,
            380 + limitOffset,
            contentWidth,
            36);
        _stopLossToggleBounds = new Rect(width - 54, 421 + limitOffset, 40, 22);
        _stopLossValueBounds = new Rect(
            HorizontalPadding,
            448 + limitOffset,
            contentWidth,
            36);
        _actionBounds = new Rect(
            HorizontalPadding,
            Math.Max(570, height - 58),
            contentWidth,
            46);
    }

    private void DrawToggle(DrawingContext context, Rect bounds, bool enabled)
    {
        IBrush track = enabled
            ? (SelectedSide == SimulatedOrderSide.Buy ? _buyBrush : _sellBrush)
            : _surfaceBrush;
        context.DrawRectangle(track, null, new RoundedRect(bounds, bounds.Height / 2));
        double diameter = bounds.Height - 6;
        double x = enabled ? bounds.Right - diameter - 3 : bounds.X + 3;
        context.DrawEllipse(
            _primaryBrush,
            null,
            new Point(x + diameter / 2, bounds.Center.Y),
            diameter / 2,
            diameter / 2);
    }

    private void DrawSummaryLine(
        DrawingContext context,
        Rect bounds,
        double offset,
        string label,
        string value)
    {
        DrawText(context, label, bounds.X + 10, bounds.Y + offset, 10, _mutedBrush);
        DrawTextRight(context, value, bounds.Right - 10, bounds.Y + offset, 10,
            _primaryBrush);
    }

    private void DrawSurface(DrawingContext context, Rect bounds) =>
        context.DrawRectangle(
            _surfaceBrush,
            null,
            new RoundedRect(bounds, ElementRadius));

    private void DrawClose(DrawingContext context, Rect bounds)
    {
        const double half = 6;
        context.DrawLine(
            _closePen,
            new Point(bounds.Center.X - half, bounds.Center.Y - half),
            new Point(bounds.Center.X + half, bounds.Center.Y + half));
        context.DrawLine(
            _closePen,
            new Point(bounds.Center.X + half, bounds.Center.Y - half),
            new Point(bounds.Center.X - half, bounds.Center.Y + half));
    }

    private static void DrawText(
        DrawingContext context,
        string text,
        double x,
        double y,
        double size,
        IBrush brush,
        bool bold = false)
    {
        FormattedText formatted = CreateText(text, size, brush, bold);
        context.DrawText(formatted, new Point(x, y));
    }

    private static void DrawTextRight(
        DrawingContext context,
        string text,
        double right,
        double y,
        double size,
        IBrush brush)
    {
        FormattedText formatted = CreateText(text, size, brush, false);
        context.DrawText(formatted, new Point(right - formatted.Width, y));
    }

    private static void DrawTextCentered(
        DrawingContext context,
        string text,
        Rect bounds,
        double size,
        IBrush brush,
        bool bold)
    {
        FormattedText formatted = CreateText(text, size, brush, bold);
        context.DrawText(
            formatted,
            new Point(
                bounds.X + (bounds.Width - formatted.Width) / 2,
                bounds.Y + (bounds.Height - formatted.Height) / 2));
    }

    private static FormattedText CreateText(
        string text,
        double size,
        IBrush brush,
        bool bold) =>
        new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal,
                bold ? FontWeight.SemiBold : FontWeight.Normal),
            size,
            brush);
}
