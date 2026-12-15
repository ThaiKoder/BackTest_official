using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using BacktestApp.Controls;

namespace DatasetToolTest.BackTestApp.Controls;

public sealed class ManualRiskRewardTests
{
    private const long F = 1_000_000_000L;
    private const long WidthNs = 100 * F;

    private static readonly FuturesInstrument Nq = FuturesInstrument.Nq;
    private static readonly FuturesInstrument Mnq = new("MNQ", F / 4, 0.5m, "USD");
    private static readonly FuturesInstrument Es = new("ES", F / 4, 12.5m, "USD");
    private static readonly FuturesInstrument Gc = new("GC", F / 10, 10m, "USD");

    private static ChartPoint P(long seconds, decimal price) => new(seconds * F, (long)(price * F));
    private static long Fx(decimal price) => (long)(price * F);

    // Pixel = (secondes * 10, 2000 - prix * 10)
    private static Point ToPixel(ChartPoint p) => new(p.TimestampNs / 1e8, 2000 - p.PriceFixed / 1e8);

    private static ManualDrawingController NewController(FuturesInstrument? instrument = null,
        RiskRewardDirection direction = RiskRewardDirection.Long, int quantity = 1)
    {
        var c = new ManualDrawingController();
        c.SetContext("nq");
        c.CreationSettings = new ManualCreationSettings(instrument ?? Nq, WidthNs, quantity, direction);
        return c;
    }

    private static ManualRiskReward Create(ManualDrawingController c, decimal entry = 100, long second = 10)
    {
        c.ActivateTool(ManualDrawingKind.RiskReward);
        return Assert.IsType<ManualRiskReward>(c.CommitPoint(P(second, entry), 42));
    }

    private static ManualRiskReward CreateWith(FuturesInstrument instrument, decimal entry,
        RiskRewardDirection direction = RiskRewardDirection.Long, int quantity = 1) =>
        Create(NewController(instrument, direction, quantity), entry);

    /// <summary>Place le stop et l'objectif en ticks de l'entrée sans verrouillage.</summary>
    private static void SetLevels(ManualDrawingController c, ManualRiskReward rr, decimal riskTicks, decimal rewardTicks)
    {
        decimal tick = rr.Instrument.TickSize;
        decimal entry = rr.EntryFixed / (decimal)F;
        int sign = rr.Direction == RiskRewardDirection.Long ? 1 : -1;
        MoveCorner(c, rr, SlCorner(rr), P(0, entry - sign * riskTicks * tick));
        MoveCorner(c, rr, TpCorner(rr), P(0, entry + sign * rewardTicks * tick));
    }

    private static int TpCorner(ManualRiskReward rr) =>
        rr.Direction == RiskRewardDirection.Long ? ManualRiskReward.TopRight : ManualRiskReward.BottomRight;

    private static int SlCorner(ManualRiskReward rr) =>
        rr.Direction == RiskRewardDirection.Long ? ManualRiskReward.BottomRight : ManualRiskReward.TopRight;

    /// <summary>Glisse un coin vers le prix cible en conservant sa position horizontale (temps 0).</summary>
    private static void MoveCorner(ManualDrawingController c, ManualRiskReward rr, int corner, ChartPoint target)
    {
        ChartPoint current = rr.ControlPoint(corner);
        var destination = new ChartPoint(target.TimestampNs == 0 ? current.TimestampNs : target.TimestampNs, target.PriceFixed);
        Assert.True(c.BeginDrag(rr, corner));
        c.UpdateDrag(destination);
        Assert.True(c.EndDrag());
    }

    private static void Drag(ManualDrawingController c, ManualRiskReward rr, int handle, ChartPoint target)
    {
        // Temps 0 = « conserver la position horizontale actuelle du point saisi ».
        if (target.TimestampNs == 0 && handle < ManualRiskReward.EntryHandle)
            target = target with { TimestampNs = rr.ControlPoint(handle).TimestampNs };
        Assert.True(c.BeginDrag(rr, handle));
        c.UpdateDrag(target);
        c.EndDrag();
    }

    // ------------------------------------------------------------------ création
    [Fact]
    public void One_Click_Creates_A_Long_Rr_At_250_Ticks_With_A_1_To_1_Ratio()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.RiskReward);
        Assert.Empty(c.Objects);

        ManualRiskReward rr = Assert.IsType<ManualRiskReward>(c.CommitPoint(P(10, 21000), 42));

        Assert.Same(rr, Assert.Single(c.Objects));
        Assert.Same(rr, c.Selected);
        Assert.Null(c.ActiveTool);
        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Equal(42, rr.CreatedAtDataTimestampNs);
        Assert.Equal(RiskRewardDirection.Long, rr.Direction);
        Assert.Equal(Fx(21000), rr.EntryFixed);
        Assert.Equal(Fx(20937.5m), rr.StopLossFixed);
        Assert.Equal(Fx(21062.5m), rr.TakeProfitFixed);
        Assert.Equal(250, rr.RiskTicks);
        Assert.Equal(250, rr.RewardTicks);
        Assert.Equal(1.0, rr.RiskRewardRatio);
        Assert.False(rr.IsRiskRewardLocked);
        Assert.Equal(10 * F, rr.StartTimestampNs);
        Assert.Equal(10 * F + WidthNs, rr.EndTimestampNs);
        Assert.Equal(5, rr.ControlPointCount);
        Assert.True(rr.IsGeometryValid);
    }

    [Fact]
    public void A_Short_Rr_Places_The_Stop_Above_And_The_Target_Below_The_Entry()
    {
        ManualRiskReward rr = Create(NewController(direction: RiskRewardDirection.Short), 21000);

        Assert.Equal(Fx(21062.5m), rr.StopLossFixed);
        Assert.Equal(Fx(20937.5m), rr.TakeProfitFixed);
        Assert.Equal(Fx(21062.5m), rr.HighFixed);
        Assert.True(rr.IsGeometryValid);
        Assert.Equal(1.0, rr.RiskRewardRatio);
    }

    [Fact]
    public void The_Entry_Is_Aligned_On_The_Tick_Grid()
    {
        ManualRiskReward rr = Create(NewController(), 100.13m);
        Assert.Equal(Fx(100.25m), rr.EntryFixed);
        Assert.Equal(0, rr.EntryFixed % Nq.TickSizeFixed);
    }

    [Fact]
    public void An_Invalid_Tick_Size_Refuses_Creation_Instead_Of_Using_Arbitrary_Distances()
    {
        var c = NewController(new FuturesInstrument("XX", 0, 5m, "USD"));
        c.ActivateTool(ManualDrawingKind.RiskReward);
        Assert.Contains("tick size", c.CreationRefusal);

        c.SetPreview(P(10, 100));
        Assert.Null(c.PreviewObject);
        Assert.Null(c.CommitPoint(P(10, 100), 0));
        Assert.Empty(c.Objects);
        Assert.Equal(ManualDrawingState.DrawingAwaitingFirstPoint, c.State);
    }

    [Fact]
    public void Missing_Settings_Refuse_Creation()
    {
        var c = new ManualDrawingController();
        c.SetContext("nq");
        c.ActivateTool(ManualDrawingKind.RiskReward);
        Assert.Null(c.CommitPoint(P(10, 100), 0));
        Assert.Empty(c.Objects);
    }

    [Fact]
    public void The_Preview_Is_A_Complete_Object_Following_The_Pointer_Without_Permanent_Instances()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.RiskReward);

        c.SetPreview(P(10, 100));
        var preview = Assert.IsType<ManualRiskReward>(c.PreviewObject);
        Assert.Equal(Fx(100), preview.EntryFixed);
        Assert.Equal(250, preview.RiskTicks);

        c.SetPreview(P(30, 120));
        Assert.Same(preview, c.PreviewObject);
        Assert.Equal(Fx(120), preview.EntryFixed);
        Assert.Equal(30 * F, preview.StartTimestampNs);
        Assert.Empty(c.Objects);

        c.SetPreview(null);
        Assert.Null(c.PreviewObject);

        c.SetPreview(P(30, 120));
        var previewAgain = c.PreviewObject;
        ManualObject created = c.CommitPoint(P(30, 120), 0)!;
        Assert.Same(previewAgain, created);   // l'aperçu devient l'objet définitif, aucun doublon
        Assert.Null(c.PreviewObject);
    }

    [Fact]
    public void Cancelling_Removes_The_Preview_And_Keeps_Existing_Objects()
    {
        var c = NewController();
        ManualRiskReward existing = Create(c);
        c.ActivateTool(ManualDrawingKind.RiskReward);
        c.SetPreview(P(10, 100));

        Assert.True(c.CancelInteraction());

        Assert.Null(c.PreviewObject);
        Assert.Null(c.ActiveTool);
        Assert.Same(existing, Assert.Single(c.Objects));
    }

    [Fact]
    public void Activating_Another_Tool_Drops_The_Rr_Preview_And_Line_Rectangle_Still_Need_Two_Points()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.RiskReward);
        c.SetPreview(P(10, 100));

        c.ActivateTool(ManualDrawingKind.Line);
        Assert.Null(c.PreviewObject);
        Assert.Null(c.CommitPoint(P(10, 100), 0));
        Assert.Equal(ManualDrawingState.DrawingAwaitingSecondPoint, c.State);

        c.ActivateTool(ManualDrawingKind.Rectangle);
        Assert.Null(c.CommitPoint(P(10, 100), 0));
        Assert.Empty(c.Objects);
        Assert.Equal(2, ManualObjectFactory.PointsRequired(ManualDrawingKind.Line));
        Assert.Equal(2, ManualObjectFactory.PointsRequired(ManualDrawingKind.Rectangle));
        Assert.Equal(1, ManualObjectFactory.PointsRequired(ManualDrawingKind.RiskReward));
    }

    // ------------------------------------------------------------------ coins
    [Theory]
    [InlineData(ManualRiskReward.TopLeft)]
    [InlineData(ManualRiskReward.TopRight)]
    [InlineData(ManualRiskReward.BottomLeft)]
    [InlineData(ManualRiskReward.BottomRight)]
    public void Each_Corner_Moves_Freely_Keeping_The_Opposite_Corner_Fixed_When_Unlocked(int corner)
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        ChartPoint opposite = rr.ControlPoint(3 - corner);
        long entryPrice = rr.EntryFixed;
        bool top = corner is ManualRiskReward.TopLeft or ManualRiskReward.TopRight;
        bool left = corner is ManualRiskReward.TopLeft or ManualRiskReward.BottomLeft;

        // Diagonale : plus loin horizontalement et verticalement.
        ChartPoint start = rr.ControlPoint(corner);
        var target = new ChartPoint(start.TimestampNs + (left ? -20 : 20) * F, start.PriceFixed + (top ? 1 : -1) * Fx(10));
        Drag(c, rr, corner, target);

        Assert.Equal(entryPrice, rr.EntryFixed);
        Assert.Equal(target.TimestampNs, left ? rr.StartTimestampNs : rr.EndTimestampNs);
        Assert.Equal(opposite.TimestampNs, left ? rr.EndTimestampNs : rr.StartTimestampNs);
        Assert.Equal(opposite.PriceFixed, top ? rr.LowFixed : rr.HighFixed);
        Assert.Equal(target.PriceFixed, top ? rr.HighFixed : rr.LowFixed);
        Assert.Equal(opposite, rr.ControlPoint(3 - corner));
        Assert.True(rr.IsGeometryValid);
    }

    [Fact]
    public void Horizontal_Only_And_Vertical_Only_Moves_Change_Only_The_Matching_Dimension()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        (long sl, long tp, long entry) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed);

        ChartPoint corner = rr.ControlPoint(ManualRiskReward.TopRight);
        Drag(c, rr, ManualRiskReward.TopRight, corner with { TimestampNs = corner.TimestampNs + 50 * F });
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));
        Assert.Equal(150 * F, rr.DurationNs);

        long start = rr.StartTimestampNs, end = rr.EndTimestampNs;
        corner = rr.ControlPoint(ManualRiskReward.TopRight);
        Drag(c, rr, ManualRiskReward.TopRight, corner with { PriceFixed = corner.PriceFixed + Fx(5) });
        Assert.Equal((start, end), (rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.Equal(tp + Fx(5), rr.TakeProfitFixed);
        Assert.Equal((sl, entry), (rr.StopLossFixed, rr.EntryFixed));
    }

    [Fact]
    public void Crossing_The_Opposite_Corner_Horizontally_Renormalises_Without_Negative_Width()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        long originalStart = rr.StartTimestampNs;
        Assert.True(c.BeginDrag(rr, ManualRiskReward.TopRight));

        c.UpdateDrag(new ChartPoint(originalStart - 40 * F, rr.HighFixed));
        Assert.Equal(originalStart - 40 * F, rr.StartTimestampNs);
        Assert.Equal(originalStart, rr.EndTimestampNs);
        Assert.True(rr.DurationNs > 0);

        c.UpdateDrag(new ChartPoint(originalStart + 30 * F, rr.HighFixed));
        Assert.Equal(originalStart, rr.StartTimestampNs);
        Assert.Equal(originalStart + 30 * F, rr.EndTimestampNs);
        c.EndDrag();
    }

    [Fact]
    public void A_Zero_Width_Drag_Is_Never_Validated_And_Restores_The_Previous_Geometry()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        (long start, long end) = (rr.StartTimestampNs, rr.EndTimestampNs);

        Assert.True(c.BeginDrag(rr, ManualRiskReward.TopRight));
        c.UpdateDrag(new ChartPoint(start, rr.HighFixed));
        c.EndDrag();

        Assert.Equal((start, end), (rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.True(rr.IsGeometryValid);
    }

    [Fact]
    public void Cancelling_A_Drag_Restores_Every_Level()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        (long sl, long tp, long entry, long s, long e) =
            (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed, rr.StartTimestampNs, rr.EndTimestampNs);

        c.BeginDrag(rr, ManualRiskReward.BottomLeft);
        c.UpdateDrag(P(0, 10));
        c.CancelDrag();

        Assert.Equal((sl, tp, entry, s, e),
            (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed, rr.StartTimestampNs, rr.EndTimestampNs));
    }

    // ------------------------------------------------------------------ contraintes financières
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Level_Cannot_Cross_The_Entry_And_Keeps_One_Tick(bool isLong)
    {
        RiskRewardDirection direction = isLong ? RiskRewardDirection.Long : RiskRewardDirection.Short;
        var c = NewController(direction: direction);
        ManualRiskReward rr = Create(c, 100);
        long tick = Nq.TickSizeFixed;
        int sl = SlCorner(rr);
        bool slBelow = direction == RiskRewardDirection.Long;

        Assert.True(c.BeginDrag(rr, sl));
        c.UpdateDrag(new ChartPoint(rr.EndTimestampNs, slBelow ? Fx(150) : Fx(50)));   // de l'autre côté de l'entrée

        Assert.False(c.LastDragExact);
        Assert.Equal(slBelow ? rr.EntryFixed - tick : rr.EntryFixed + tick, rr.StopLossFixed);
        Assert.Equal(direction, rr.Direction);
        Assert.True(rr.IsGeometryValid);
        c.EndDrag();
        Assert.Equal(1m, rr.RiskTicks);
        Assert.NotEqual(rr.TakeProfitFixed, rr.StopLossFixed);
    }

    [Fact]
    public void The_Entry_Slides_Between_The_Levels_Without_Touching_Them_And_Ignores_Time()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        (long sl, long tp, long s, long e) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.StartTimestampNs, rr.EndTimestampNs);

        Drag(c, rr, ManualRiskReward.EntryHandle, new ChartPoint(999 * F, Fx(110)));

        Assert.Equal(Fx(110), rr.EntryFixed);
        Assert.Equal((sl, tp, s, e), (rr.StopLossFixed, rr.TakeProfitFixed, rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.Equal(Fx(110) - sl, rr.RiskFixed);
        Assert.Equal(tp - Fx(110), rr.RewardFixed);

        // Au-delà des extrémités : bloquée à un tick.
        Drag(c, rr, ManualRiskReward.EntryHandle, P(0, 1000));
        Assert.Equal(tp - Nq.TickSizeFixed, rr.EntryFixed);
        Drag(c, rr, ManualRiskReward.EntryHandle, P(0, -1000));
        Assert.Equal(sl + Nq.TickSizeFixed, rr.EntryFixed);
        Assert.True(rr.IsGeometryValid);
    }

    // ------------------------------------------------------------------ verrouillage
    [Fact]
    public void Locking_Captures_The_Exact_Current_Ratio_Without_Moving_Levels()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 100, 250);
        (long sl, long tp, long entry) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed);
        Assert.False(rr.IsRiskRewardLocked);

        Assert.True(c.ToggleRatioLock(rr));

        Assert.True(rr.IsRiskRewardLocked);
        Assert.Equal(2.5, rr.LockedRiskRewardRatio);
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));

        Assert.True(c.ToggleRatioLock(rr));
        Assert.False(rr.IsRiskRewardLocked);
        Assert.Null(rr.LockedRiskRewardRatio);
        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));
    }

    [Fact]
    public void Each_Rr_Has_Its_Own_Lock()
    {
        var c = NewController();
        ManualRiskReward a = Create(c, 100);
        ManualRiskReward b = Create(c, 120);
        c.ToggleRatioLock(a);
        Assert.True(a.IsRiskRewardLocked);
        Assert.False(b.IsRiskRewardLocked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Locked_1_To_1_Moves_The_Opposite_Level_With_The_Dragged_One(bool isLong)
    {
        RiskRewardDirection direction = isLong ? RiskRewardDirection.Long : RiskRewardDirection.Short;
        var c = NewController(direction: direction);
        ManualRiskReward rr = Create(c, 100);
        c.ToggleRatioLock(rr);
        decimal sign = direction == RiskRewardDirection.Long ? 1 : -1;

        // Stop à 400 ticks (= 100 points) : l'objectif suit à 400 ticks.
        Drag(c, rr, SlCorner(rr), P(0, 100 - sign * 100));
        Assert.Equal(400, rr.RiskTicks);
        Assert.Equal(400, rr.RewardTicks);
        Assert.Equal(1.0, rr.RiskRewardRatio);
        Assert.Equal(Fx(100), rr.EntryFixed);

        // Objectif à 150 ticks (= 37.5 points) : le stop suit.
        Drag(c, rr, TpCorner(rr), P(0, 100 + sign * 37.5m));
        Assert.Equal(150, rr.RiskTicks);
        Assert.Equal(150, rr.RewardTicks);
        Assert.Equal(1.0, rr.RiskRewardRatio);
        Assert.Equal(Fx(100), rr.EntryFixed);
    }

    [Fact]
    public void Locked_1_To_3_Follows_Both_Directions_And_Updates_Live_During_The_Drag()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 100, 300);
        c.ToggleRatioLock(rr);
        Assert.Equal(3.0, rr.LockedRiskRewardRatio);

        Assert.True(c.BeginDrag(rr, SlCorner(rr)));
        long t = rr.EndTimestampNs;
        c.UpdateDrag(new ChartPoint(t, Fx(100 - 25)));   // 100 ticks
        Assert.Equal(100m, rr.RiskTicks);
        c.UpdateDrag(new ChartPoint(t, Fx(100 - 50)));   // 200 ticks, pendant le geste
        Assert.Equal(200m, rr.RiskTicks);
        Assert.Equal(600m, rr.RewardTicks);
        c.EndDrag();

        Drag(c, rr, TpCorner(rr), P(0, 100 + 112.5m));   // 450 ticks
        Assert.Equal(150m, rr.RiskTicks);
        Assert.Equal(450m, rr.RewardTicks);
        Assert.Equal(3.0, rr.RiskRewardRatio);
    }

    [Theory]
    [InlineData(100, 200, 2.0)]
    [InlineData(100, 250, 2.5)]
    [InlineData(200, 100, 0.5)]
    [InlineData(40, 160, 4.0)]
    public void Any_Valid_Ratio_Can_Be_Locked_Including_Fractional_And_Below_One(int risk, int reward, double ratio)
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, risk, reward);
        c.ToggleRatioLock(rr);
        Assert.Equal(ratio, rr.LockedRiskRewardRatio);

        // Doubler la distance du stop double l'objectif (distances multiples de 4 ticks : exact).
        long newRisk = rr.RiskFixed * 2;
        Drag(c, rr, SlCorner(rr), new ChartPoint(0, rr.EntryFixed - newRisk));
        Assert.Equal(ratio, rr.RiskRewardRatio, 9);
        Assert.False(rr.RatioDeviatesFromLock);
    }

    [Fact]
    public void Locked_Entry_Drag_Shifts_All_Three_Levels_By_The_Same_Delta()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 100, 250);
        c.ToggleRatioLock(rr);
        (long risk, long reward) = (rr.RiskFixed, rr.RewardFixed);
        (long s, long e) = (rr.StartTimestampNs, rr.EndTimestampNs);

        Drag(c, rr, ManualRiskReward.EntryHandle, new ChartPoint(777 * F, Fx(130)));

        Assert.Equal(Fx(130), rr.EntryFixed);
        Assert.Equal((risk, reward), (rr.RiskFixed, rr.RewardFixed));
        Assert.Equal(Fx(130) - risk, rr.StopLossFixed);
        Assert.Equal(Fx(130) + reward, rr.TakeProfitFixed);
        Assert.Equal((s, e), (rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.Equal(2.5, rr.RiskRewardRatio);
    }

    [Fact]
    public void Locked_Horizontal_Resize_Keeps_Prices_Distances_And_Ratio()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 100, 250);
        c.ToggleRatioLock(rr);
        (long sl, long tp, long entry) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed);

        foreach (int corner in new[] { ManualRiskReward.TopLeft, ManualRiskReward.BottomRight })
        {
            ChartPoint p = rr.ControlPoint(corner);
            Drag(c, rr, corner, p with { TimestampNs = p.TimestampNs + (corner == 0 ? -5 : 5) * F });
        }

        Assert.Equal((sl, tp, entry), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed));
        Assert.Equal(2.5, rr.RiskRewardRatio);
    }

    [Fact]
    public void Quote_Grid_Rounding_Keeps_The_Target_Ratio_Shows_The_Real_One_And_Never_Drifts()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 100, 250);
        c.ToggleRatioLock(rr);
        double target = rr.LockedRiskRewardRatio!.Value;

        // 3 ticks de risque -> 7.5 ticks théoriques : 8 ticks obtenus, ratio réel 2.667 distinct de la cible.
        Assert.True(c.BeginDrag(rr, SlCorner(rr)));
        long tEnd = rr.EndTimestampNs;
        c.UpdateDrag(new ChartPoint(tEnd, Fx(100 - 0.75m)));
        Assert.Equal(3m, rr.RiskTicks);
        Assert.Equal(8m, rr.RewardTicks);
        Assert.True(rr.RatioDeviatesFromLock);
        Assert.Equal(8.0 / 3.0, rr.RiskRewardRatio, 9);
        Assert.Equal(target, rr.LockedRiskRewardRatio);   // cible stable
        Assert.Contains("cible 1:2.50", RiskRewardFormatter.Lines(rr)[0]);
        Assert.Contains("RR 1:2.67", RiskRewardFormatter.Lines(rr)[0]);

        // Nombreux aller-retours : revenir à 100 ticks redonne exactement 2.5 (pas de dérive).
        for (int i = 0; i < 50; i++)
        {
            c.UpdateDrag(new ChartPoint(tEnd, Fx(100 - (0.25m * (3 + i % 7)))));
            c.UpdateDrag(new ChartPoint(tEnd, Fx(100 - 25m)));
        }
        c.EndDrag();
        Assert.Equal(100m, rr.RiskTicks);
        Assert.Equal(250m, rr.RewardTicks);
        Assert.Equal(2.5, rr.RiskRewardRatio);
        Assert.Equal(target, rr.LockedRiskRewardRatio);
        Assert.False(rr.RatioDeviatesFromLock);
    }

    [Fact]
    public void A_Tiny_Locked_Ratio_Never_Produces_A_Zero_Distance()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 400, 4);   // ratio 0.01
        c.ToggleRatioLock(rr);

        Drag(c, rr, SlCorner(rr), P(0, 100 - 1));   // 4 ticks de risque -> objectif 0.04 tick -> au moins 1
        Assert.True(rr.RewardFixed >= Nq.TickSizeFixed);
        Assert.True(rr.IsGeometryValid);
        Assert.False(double.IsNaN(rr.RiskRewardRatio) || double.IsInfinity(rr.RiskRewardRatio));
    }

    // ------------------------------------------------------------------ direction
    [Fact]
    public void Changing_Direction_Keeps_Entry_Distances_Ratio_Lock_Identity_And_Width()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        SetLevels(c, rr, 40, 120);   // SL 90, TP 130
        Assert.Equal(Fx(90), rr.StopLossFixed);
        Assert.Equal(Fx(130), rr.TakeProfitFixed);
        c.ToggleRatioLock(rr);
        Guid id = rr.Id;
        (long s, long e) = (rr.StartTimestampNs, rr.EndTimestampNs);

        Assert.True(c.Update(rr, r => r.ChangeDirection(RiskRewardDirection.Short)));

        Assert.Equal(id, rr.Id);
        Assert.Equal(RiskRewardDirection.Short, rr.Direction);
        Assert.Equal(Fx(100), rr.EntryFixed);
        Assert.Equal(Fx(110), rr.StopLossFixed);
        Assert.Equal(Fx(70), rr.TakeProfitFixed);
        Assert.Equal(3.0, rr.RiskRewardRatio);
        Assert.Equal(40m, rr.RiskTicks);
        Assert.Equal(120m, rr.RewardTicks);
        Assert.True(rr.IsRiskRewardLocked);
        Assert.Equal((s, e), (rr.StartTimestampNs, rr.EndTimestampNs));
        Assert.True(rr.IsGeometryValid);
        Assert.Same(rr, Assert.Single(c.Objects));
    }

    // ------------------------------------------------------------------ finances
    [Theory]
    [MemberData(nameof(FinancialCases))]
    public void Initial_250_Tick_Position_Is_Valued_With_The_Instrument(
        string symbol, decimal riskDistance, decimal expectedMoney)
    {
        FuturesInstrument instrument = symbol switch { "NQ" => Nq, "MNQ" => Mnq, "ES" => Es, _ => Gc };
        ManualRiskReward rr = CreateWith(instrument, 2000);

        Assert.Equal(250m, rr.RiskTicks);
        Assert.Equal(250m, rr.RewardTicks);
        Assert.Equal(riskDistance, rr.RiskDistance);
        Assert.Equal(riskDistance, rr.RewardDistance);
        Assert.Equal(expectedMoney, rr.PotentialLoss);
        Assert.Equal(expectedMoney, rr.PotentialGain);
        Assert.Equal(1.0, rr.RiskRewardRatio);
        Assert.Equal("USD", rr.Currency);
    }

    public static TheoryData<string, decimal, decimal> FinancialCases() => new()
    {
        { "NQ", 62.5m, 1250m },
        { "MNQ", 62.5m, 125m },
        { "ES", 62.5m, 3125m },
        { "GC", 25m, 2500m }
    };

    [Fact]
    public void Quantity_Scales_The_Money_And_Nothing_Else()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        (long sl, long tp, long entry, double ratio) = (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed, rr.RiskRewardRatio);
        c.ToggleRatioLock(rr);

        c.Update(rr, r => r.Quantity = 3);

        Assert.Equal(3750m, rr.PotentialLoss);
        Assert.Equal(3750m, rr.PotentialGain);
        Assert.Equal((sl, tp, entry, ratio), (rr.StopLossFixed, rr.TakeProfitFixed, rr.EntryFixed, rr.RiskRewardRatio));
        Assert.True(rr.IsRiskRewardLocked);
        Assert.Throws<ArgumentOutOfRangeException>(() => rr.Quantity = 0);
        Assert.Equal(3, rr.Quantity);
    }

    [Fact]
    public void A_Missing_Tick_Value_Keeps_Prices_Ratio_And_Ticks_But_Never_Invents_Money()
    {
        var noValue = new FuturesInstrument("NQ", F / 4, null, "USD");
        ManualRiskReward rr = CreateWith(noValue, 21000);

        Assert.Null(rr.PotentialLoss);
        Assert.Null(rr.PotentialGain);
        Assert.Equal(250m, rr.RiskTicks);
        string[] lines = RiskRewardFormatter.Lines(rr);
        Assert.Contains("montant indisponible", lines[2]);
        Assert.Contains("montant indisponible", lines[3]);
        Assert.Contains("250 ticks", lines[2]);
        Assert.Contains("RR 1:1.00", lines[0]);
    }

    [Fact]
    public void The_Financial_Label_Is_Derived_From_The_Model_And_Follows_Every_Change()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 21000);

        string[] lines = RiskRewardFormatter.Lines(rr);
        Assert.Equal("LONG — RR 1:1.00 — 1 contrat", lines[0]);
        Assert.Equal("Entrée : 21 000.00", lines[1]);
        Assert.Equal("SL : 20 937.50 | 250 ticks (62.5 pts) | -1 250 USD", lines[2]);
        Assert.Equal("TP : 21 062.50 | 250 ticks (62.5 pts) | +1 250 USD", lines[3]);

        c.Update(rr, r => { r.Quantity = 2; r.ChangeDirection(RiskRewardDirection.Short); });
        lines = RiskRewardFormatter.Lines(rr);
        Assert.Equal("SHORT — RR 1:1.00 — 2 contrats", lines[0]);
        Assert.Equal("SL : 21 062.50 | 250 ticks (62.5 pts) | -2 500 USD", lines[2]);
        Assert.Equal("TP : 20 937.50 | 250 ticks (62.5 pts) | +2 500 USD", lines[3]);

        Drag(c, rr, ManualRiskReward.EntryHandle, P(0, 21010));
        Assert.Equal("Entrée : 21 010.00", RiskRewardFormatter.Lines(rr)[1]);
    }

    [Fact]
    public void Prices_Use_The_Decimals_Of_The_Quote_Grid()
    {
        Assert.Equal(2, Nq.PriceDecimals());
        Assert.Equal(1, Gc.PriceDecimals());
        Assert.Equal(0, new FuturesInstrument("ZZ", F, 1m, "EUR").PriceDecimals());
        ManualRiskReward gc = CreateWith(Gc, 2000);
        Assert.Equal("Entrée : 2 000.0", RiskRewardFormatter.Lines(gc)[1]);
    }

    [Fact]
    public void The_Existing_Order_Valuation_Is_Unchanged_And_Shared()
    {
        Assert.Equal(40m, NqFuturesContract.CalculatePnlUsd(SimulatedOrderSide.Buy, Fx(100), Fx(101), 2));
        Assert.Equal(-40m, NqFuturesContract.CalculatePnlUsd(SimulatedOrderSide.Sell, Fx(100), Fx(101), 2));
        Assert.Equal("+1 250 USD", NqFuturesContract.FormatSignedPnlUsd(1250m));
        Assert.Equal("-12,50 USD", NqFuturesContract.FormatSignedPnlUsd(-12.5m));
    }

    // ------------------------------------------------------------------ styles, sélection, suppression
    [Fact]
    public void Styles_Are_Independent_Between_Parts_And_Between_Objects()
    {
        var c = NewController();
        ManualRiskReward a = Create(c, 100);
        ManualRiskReward b = Create(c, 120);

        Assert.Equal(Color.FromRgb(0x2E, 0xB8, 0x6B), a.GainFill.Color);
        Assert.NotEqual(a.GainFill.Color, a.LossFill.Color);
        Assert.True(a.GainFill.Opacity is > 0 and <= 0.25);
        Assert.Equal(Colors.White, a.LabelColor);
        Assert.False(a.Text.HasContent);

        c.Update(a, r => r.GainFill = r.GainFill with { Color = Colors.Yellow, Opacity = 0.5 });
        c.Update(a, r => r.EntryStroke = r.EntryStroke with { Thickness = 4 });
        c.SetStroke(a, a.Stroke with { Pattern = StrokePattern.Dashed });
        c.SetText(a, new ManualText("note", Colors.Red));

        Assert.Equal(RiskRewardDefaults.GainFill, b.GainFill);
        Assert.Equal(RiskRewardDefaults.LossFill, a.LossFill);
        Assert.Equal(RiskRewardDefaults.EntryStroke, b.EntryStroke);
        Assert.Equal(ManualStroke.Default, b.Stroke);
        Assert.Equal(ManualText.Default, b.Text);
        // La géométrie financière est inchangée par le style.
        Assert.Equal(250m, a.RiskTicks);
        Assert.Equal(1.0, a.RiskRewardRatio);
    }

    [Fact]
    public void An_Rr_Is_Not_A_Rectangle_And_Is_Deleted_As_A_Single_Object()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        c.ActivateTool(ManualDrawingKind.Line);
        c.CommitPoint(P(0, 1), 0);
        c.CommitPoint(P(5, 2), 0);
        Assert.Equal(2, c.Objects.Count);

        Assert.IsNotAssignableFrom<ManualRectangle>(rr);
        Assert.IsNotAssignableFrom<IManualFilled>(rr);
        Assert.Equal(ManualDrawingKind.RiskReward, rr.Kind);
        Assert.Equal(ChartObjectOrigin.Manual, rr.Origin);

        Assert.True(c.Delete(rr));
        Assert.DoesNotContain(rr, c.Objects);
        Assert.IsType<ManualLine>(Assert.Single(c.Objects));
        Assert.IsType<ManualLine>(c.Selected);
    }

    [Fact]
    public void Rr_Is_Isolated_Per_Context_And_Keeps_Its_Own_Instrument()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);
        c.SetContext("autre");
        Assert.Empty(c.Objects);
        c.SetContext("nq");
        Assert.Same(rr, Assert.Single(c.Objects));
        Assert.Equal("NQ", rr.Instrument.Symbol);
        Assert.Equal("nq", rr.ContextKey);
    }

    // ------------------------------------------------------------------ sélection par pixel
    [AvaloniaFact]
    public void Hit_Testing_Prioritises_Lock_Button_Then_Corners_Entry_Handle_And_Entry_Line()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);

        RiskRewardLayout layout = RiskRewardLayout.Compute(rr, ToPixel);
        ManualDrawingHit button = c.HitTest(layout.LockButton.Center, ToPixel);
        Assert.Equal(ManualObjectCommand.ToggleRatioLock, button.Command);
        Assert.Same(rr, button.Object);

        foreach (int corner in new[] { 0, 1, 2, 3, 4 })
        {
            ManualDrawingHit hit = c.HitTest(ToPixel(rr.ControlPoint(corner)), ToPixel);
            Assert.Equal(corner, hit.ControlPoint);
        }

        // Ligne d'entrée hors point central : saisie du corps (déplacement vertical de l'entrée).
        var onLine = new Point(layout.Outer.Left + layout.Outer.Width * 0.25, layout.EntryY);
        Assert.Equal(ManualRiskReward.EntryHandle, c.HitTest(onLine, ToPixel).ControlPoint);

        // Zones : sélection comme un seul objet.
        Assert.Same(rr, c.HitTest(new Point(layout.Outer.Center.X, layout.Outer.Top + 40), ToPixel).Object);
        Assert.Same(rr, c.HitTest(new Point(layout.Outer.Center.X, layout.Outer.Bottom - 40), ToPixel).Object);
        Assert.Null(c.HitTest(new Point(layout.Outer.Left - 100, layout.Outer.Top - 100), ToPixel).Object);
    }

    [AvaloniaFact]
    public void The_Label_Sits_Above_The_Entry_Line_With_The_Lock_Button_Beside_It_And_Away_From_Control_Points()
    {
        var c = NewController();
        ManualRiskReward rr = Create(c, 100);

        RiskRewardLayout layout = RiskRewardLayout.Compute(rr, ToPixel);

        Assert.True(layout.Label.Bottom < layout.EntryY);
        Assert.True(layout.LockButton.Left >= layout.Label.Right);
        Assert.Equal(layout.Label.Top, layout.LockButton.Top);
        Point center = ToPixel(rr.ControlPoint(ManualRiskReward.EntryHandle));
        double r = ChartInteractionMetrics.ControlPointDrawRadiusPx;
        Assert.False(layout.Label.Inflate(r).Contains(center));
        Assert.False(layout.LockButton.Inflate(r).Contains(center));
        Assert.Equal(layout.Outer.Center.X, (layout.Label.Left + layout.LockButton.Right) / 2, 3);
    }
}
