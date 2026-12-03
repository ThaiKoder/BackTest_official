using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using DatasetToolTest.TestInfrastructure;

namespace DatasetToolTest.BackTestApp.Controls;

[Collection(CandleChartTestCollection.Name)]
public sealed class OrderTicketControlTests
{
    [AvaloniaFact]
    public void Open_Reuses_The_Ticket_And_Preselects_The_Requested_Side()
    {
        var ticket = new OrderTicketControl
        {
            Width = 390,
            Height = 620
        };

        ticket.Open(
            SimulatedOrderSide.Sell,
            "NQ / NQZ26",
            27_627_000_000_000L);

        Assert.True(ticket.IsVisible);
        Assert.Equal(SimulatedOrderSide.Sell, ticket.SelectedSide);
        Assert.Equal(OrderTicketType.Market, ticket.SelectedType);
        Assert.Equal("SELL 1 MARKET", ticket.ActionLabel);

        ticket.Open(
            SimulatedOrderSide.Buy,
            "NQ / NQZ26",
            27_627_500_000_000L);

        Assert.True(ticket.IsVisible);
        Assert.Equal(SimulatedOrderSide.Buy, ticket.SelectedSide);
        Assert.Equal("BUY 1 MARKET", ticket.ActionLabel);
        Assert.Equal(27_627_500_000_000L, ticket.ReferencePriceFixed);
    }

    [AvaloniaFact]
    public void Drawn_Hit_Targets_Select_Side_Type_Exits_And_Close()
    {
        var ticket = new OrderTicketControl
        {
            Width = 390,
            Height = 620
        };
        var window = new Window
        {
            Width = 500,
            Height = 700,
            Content = ticket
        };

        try
        {
            window.Show();
            ticket.Open(
                SimulatedOrderSide.Sell,
                "NQ / NQZ26",
                27_627_000_000_000L);
            Dispatcher.UIThread.RunJobs();

            Click(window, ticket, ticket.Test_BuyTarget);
            Assert.Equal(SimulatedOrderSide.Buy, ticket.SelectedSide);

            Click(window, ticket, ticket.Test_LimitTarget);
            Assert.Equal(OrderTicketType.Limit, ticket.SelectedType);
            Assert.Equal("BUY 1 LIMIT", ticket.ActionLabel);

            Click(window, ticket, ticket.Test_TakeProfitTarget);
            Click(window, ticket, ticket.Test_StopLossTarget);
            Assert.True(ticket.IsTakeProfitEnabled);
            Assert.True(ticket.IsStopLossEnabled);

            Click(window, ticket, ticket.Test_CloseTarget);
            Assert.False(ticket.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Header_Drag_Moves_The_Ticket_And_Hit_Targets_Use_Adapted_Cursors()
    {
        var ticket = new OrderTicketControl
        {
            Width = 390,
            Height = 620
        };
        var window = new Window
        {
            Width = 800,
            Height = 700,
            Content = ticket
        };

        try
        {
            window.Show();
            ticket.Open(SimulatedOrderSide.Buy, "NQ / NQZ26", 100);
            Dispatcher.UIThread.RunJobs();

            Move(window, ticket, ticket.Test_HeaderTarget);
            Assert.Equal(StandardCursorType.SizeAll, ticket.Test_CursorType);
            Move(window, ticket, ticket.Test_TakeProfitValueTarget);
            Assert.Equal(StandardCursorType.Ibeam, ticket.Test_CursorType);
            Move(window, ticket, ticket.Test_BuyTarget);
            Assert.Equal(StandardCursorType.Hand, ticket.Test_CursorType);

            Point start = ToWindow(window, ticket, ticket.Test_HeaderTarget);
            var end = new Point(start.X + 55, start.Y + 35);
            window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            var transform = Assert.IsType<TranslateTransform>(ticket.RenderTransform);
            Assert.Equal(55, transform.X);
            Assert.Equal(35, transform.Y);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Market_Action_Raises_Submit_With_Enabled_Exit_Ticks_Only()
    {
        var ticket = new OrderTicketControl
        {
            Width = 390,
            Height = 620
        };
        var window = new Window
        {
            Width = 500,
            Height = 700,
            Content = ticket
        };
        int submissions = 0;
        ticket.SubmitRequested += (_, _) => submissions++;

        try
        {
            window.Show();
            ticket.Open(SimulatedOrderSide.Sell, "NQ / NQZ26", 100);
            Dispatcher.UIThread.RunJobs();

            Assert.Null(ticket.EnabledTakeProfitTicks);
            Assert.Null(ticket.EnabledStopLossTicks);
            Click(window, ticket, ticket.Test_TakeProfitValueTarget);
            window.KeyTextInput("125");
            Click(window, ticket, ticket.Test_StopLossValueTarget);
            window.KeyTextInput("18");
            Click(window, ticket, ticket.Test_TakeProfitTarget);
            Click(window, ticket, ticket.Test_StopLossTarget);
            Click(window, ticket, ticket.Test_ActionTarget);

            Assert.Equal(1, submissions);
            Assert.Equal(125, ticket.EnabledTakeProfitTicks);
            Assert.Equal(18, ticket.EnabledStopLossTicks);

            ticket.Open(SimulatedOrderSide.Sell, "NQ / NQZ26", 100);
            Dispatcher.UIThread.RunJobs();
            Click(window, ticket, ticket.Test_StopTarget);
            Click(window, ticket, ticket.Test_ActionTarget);
            Assert.Equal(1, submissions);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Limit_Tab_Shows_Editable_Entry_And_Allows_Submission()
    {
        var ticket = new OrderTicketControl
        {
            Width = 390,
            Height = 675
        };
        var window = new Window
        {
            Width = 500,
            Height = 760,
            Content = ticket
        };
        int changes = 0;
        int submissions = 0;
        ticket.ConfigurationChanged += (_, _) => changes++;
        ticket.SubmitRequested += (_, _) => submissions++;

        try
        {
            window.Show();
            ticket.Open(
                SimulatedOrderSide.Buy,
                "NQ / NQZ26",
                26_750_000_000_000L);
            Dispatcher.UIThread.RunJobs();

            Click(window, ticket, ticket.Test_LimitTarget);
            Assert.Equal(OrderTicketType.Limit, ticket.SelectedType);
            Assert.Equal(26_750_000_000_000L, ticket.EntryPriceFixed);
            Assert.True(ticket.IsActionEnabled);

            Click(window, ticket, ticket.Test_EntryPriceTarget);
            window.KeyTextInput("26752.25");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(26_752_250_000_000L, ticket.EntryPriceFixed);
            Assert.True(changes >= 2);
            Click(window, ticket, ticket.Test_ActionTarget);
            Assert.Equal(1, submissions);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Click(Window window, Control control, Point localPoint)
    {
        Point point = ToWindow(window, control, localPoint);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Move(Window window, Control control, Point localPoint)
    {
        window.MouseMove(ToWindow(window, control, localPoint), RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Point ToWindow(Window window, Control control, Point localPoint) =>
        control.TranslatePoint(localPoint, window)!.Value;
}
