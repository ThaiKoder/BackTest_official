using Avalonia;
using Avalonia.Media;
using BacktestApp.Controls;
using System.Collections.Immutable;
using System.Text.Json;

namespace DatasetToolTest.BackTestApp.Controls;

/// <summary>Fibonacci Retracement : modèle, contrôleur et sérialisation, sans interface.</summary>
public sealed class ManualFibonacciTests
{
    private const long F = 1_000_000_000L;
    private static ChartPoint P(long seconds, decimal price) => new(seconds * F, (long)(price * F));

    /// <summary>Repère simple : x = secondes, y = 1000 − prix.</summary>
    private static Point ToPixel(ChartPoint p) => new(p.TimestampNs / (double)F, 1000 - p.PriceFixed / (double)F);

    private static ManualFibonacci Fib(decimal first, decimal second) =>
        new(Guid.NewGuid(), "nq", P(100, first), P(200, second), 0);

    private static ManualDrawingController NewController()
    {
        var c = new ManualDrawingController();
        c.SetContext("nq");
        c.CreationSettings = new ManualCreationSettings(FuturesInstrument.Nq, 100 * F);
        return c;
    }

    private static ManualFibonacci Draw(ManualDrawingController c, ChartPoint first, ChartPoint second)
    {
        c.ActivateTool(ManualDrawingKind.Fibonacci);
        Assert.Null(c.CommitPoint(first, 0));
        return Assert.IsType<ManualFibonacci>(c.CommitPoint(second, 0));
    }

    // ------------------------------------------------------------------ niveaux
    [Fact]
    public void Default_Levels_Are_The_Requested_Ratios_All_Enabled()
    {
        Assert.Equal([0, 0.236, 0.382, 0.5, 0.618, 0.705, 0.786, 1],
            FibonacciStyle.Default.Levels.Select(l => l.Ratio));
        Assert.All(FibonacciStyle.Default.Levels, l => Assert.True(l.Enabled && l.ShowRatio && l.ShowPrice && l.Opacity == 1));
        Assert.Equal(ManualDrawingKind.Fibonacci, Fib(100, 200).Kind);
        Assert.Equal(2, ManualObjectFactory.PointsRequired(ManualDrawingKind.Fibonacci));
    }

    [Theory]
    // Haussier : du bas (premier point) vers le haut (second) ; 0 en haut, 1 en bas.
    [InlineData(100, 200, 0, 200)]
    [InlineData(100, 200, 1, 100)]
    [InlineData(100, 200, 0.5, 150)]
    [InlineData(100, 200, 0.618, 138.2)]
    [InlineData(100, 200, 0.786, 121.4)]
    [InlineData(100, 200, 1.618, 38.2)]
    [InlineData(100, 200, -0.27, 227)]
    // Baissier : du haut vers le bas ; 0 en bas, 1 en haut.
    [InlineData(200, 100, 0, 100)]
    [InlineData(200, 100, 1, 200)]
    [InlineData(200, 100, 0.382, 138.2)]
    [InlineData(200, 100, 0.705, 170.5)]
    [InlineData(200, 100, 2.618, 361.8)]
    [InlineData(200, 100, -0.618, 38.2)]
    public void Level_Prices_Follow_The_Anchors_In_Both_Orientations(
        double first, double second, double ratio, double expected)
    {
        ManualFibonacci fib = Fib((decimal)first, (decimal)second);
        Assert.Equal((long)((decimal)expected * F), fib.PriceFixedAt(ratio));
        Assert.Equal(second > first, fib.IsBullish);
    }

    [Fact]
    public void Reversing_Swaps_The_Zero_And_One_References()
    {
        ManualFibonacci fib = Fib(100, 200);
        fib.Style = fib.Style with { Reversed = true };
        Assert.Equal(100 * F, fib.PriceFixedAt(0));
        Assert.Equal(200 * F, fib.PriceFixedAt(1));
        Assert.Equal(161_800_000_000L, fib.PriceFixedAt(0.618));
    }

    [Fact]
    public void Moving_An_Anchor_Recomputes_Every_Level_And_Its_Label()
    {
        var c = NewController();
        ManualFibonacci fib = Draw(c, P(100, 100), P(200, 200));
        string before = fib.LevelLabel(3);
        Assert.Equal("0.5 (150.00)", before);

        Assert.True(c.BeginDrag(fib, ManualFibonacci.SecondAnchor));
        c.UpdateDrag(P(250, 300));
        Assert.True(c.EndDrag());

        Assert.Equal(P(250, 300), fib.Second);
        Assert.Equal(P(100, 100), fib.First);
        Assert.Equal(200 * F, fib.PriceFixedAt(0.5));
        Assert.Equal("0.5 (200.00)", fib.LevelLabel(3));
    }

    [Fact]
    public void Labels_Respect_The_Per_Level_Options_And_Are_Cached_While_Nothing_Changes()
    {
        ManualFibonacci fib = Fib(100, 200);
        Assert.Equal("0.618 (138.20)", fib.LevelLabel(4));
        Assert.Same(fib.LevelLabel(4), fib.LevelLabel(4));   // aucune reconstruction sans changement

        fib.Style = fib.Style with
        {
            Levels = fib.Style.Levels
                .SetItem(4, fib.Style.Levels[4] with { ShowPrice = false })
                .SetItem(5, fib.Style.Levels[5] with { ShowRatio = false })
                .SetItem(6, fib.Style.Levels[6] with { ShowRatio = false, ShowPrice = false })
        };
        Assert.Equal("0.618", fib.LevelLabel(4));
        Assert.Equal("129.50", fib.LevelLabel(5));
        Assert.Equal(string.Empty, fib.LevelLabel(6));
    }

    [Fact]
    public void Price_Labels_Use_The_Instrument_Decimals()
    {
        var c = NewController();
        ManualFibonacci fib = Draw(c, P(100, 100), P(200, 100.25m));
        Assert.Equal(2, fib.PriceDecimals);
        Assert.Equal("1 (100.00)", fib.LevelLabel(7));
        Assert.Equal("0.5 (100.13)", fib.LevelLabel(3));   // non aligné sur le tick, arrondi à l'affichage
    }

    [Fact]
    public void Enabled_Level_Order_Is_Sorted_By_Ratio_Skips_Hidden_Levels_And_Follows_Style_Changes()
    {
        ManualFibonacci fib = Fib(100, 200);
        fib.Style = fib.Style with
        {
            Levels = ImmutableArray.Create(
                new FibonacciLevel(1.618, true, ManualStroke.Default),
                new FibonacciLevel(0.5, false, ManualStroke.Default),
                new FibonacciLevel(-0.27, true, ManualStroke.Default),
                new FibonacciLevel(0, true, ManualStroke.Default))
        };
        Assert.Equal([2, 3, 0], fib.EnabledLevelOrder.ToArray());

        fib.Style = fib.Style with { Levels = fib.Style.Levels.SetItem(1, fib.Style.Levels[1] with { Enabled = true }) };
        Assert.Equal([2, 3, 1, 0], fib.EnabledLevelOrder.ToArray());
    }

    [Theory]
    [InlineData("1.618", 1.618)]
    [InlineData("1,618", 1.618)]
    [InlineData(" -0.27 ", -0.27)]
    [InlineData("4.236", 4.236)]
    public void Custom_Ratios_Accept_Negative_And_Above_One_Values(string text, double expected)
    {
        Assert.True(FibonacciLevel.TryParseRatio(text, out double ratio));
        Assert.Equal(expected, ratio, 12);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e9")]
    public void Invalid_Ratios_Are_Refused(string text) =>
        Assert.False(FibonacciLevel.TryParseRatio(text, out _));

    // ------------------------------------------------------------------ sélection
    [Fact]
    public void Hit_Test_Touches_Levels_Within_Their_Span_And_The_Extension_Widens_It()
    {
        ManualFibonacci fib = Fib(100, 200);   // x 100..200 ; niveau 0.5 à y = 850
        fib.Style = fib.Style with { FillBetweenLevels = false, ShowTrendLine = false };

        Assert.Equal(ManualHitKind.Stroke, fib.HitTest(new Point(150, 853), ToPixel));
        Assert.Equal(ManualHitKind.None, fib.HitTest(new Point(150, 812), ToPixel));   // entre 0 (y 800) et 0.236 (y 823.6), sans fond
        Assert.Equal(ManualHitKind.None, fib.HitTest(new Point(400, 850), ToPixel));

        fib.Style = fib.Style with { Extension = FibonacciExtension.Right };
        Assert.Equal(ManualHitKind.Stroke, fib.HitTest(new Point(400, 850), ToPixel));
        Assert.Equal(ManualHitKind.None, fib.HitTest(new Point(20, 850), ToPixel));

        fib.Style = fib.Style with { Extension = FibonacciExtension.Both };
        Assert.Equal(ManualHitKind.Stroke, fib.HitTest(new Point(20, 850), ToPixel));
    }

    [Fact]
    public void Hidden_Levels_Are_Not_Hit_The_Fill_Is_Interior_And_The_Trend_Line_Is_A_Stroke()
    {
        ManualFibonacci fib = Fib(100, 200);
        fib.Style = fib.Style with
        {
            ShowTrendLine = false,
            Levels = fib.Style.Levels.SetItem(3, fib.Style.Levels[3] with { Enabled = false })
        };
        Assert.Equal(ManualHitKind.Interior, fib.HitTest(new Point(150, 812), ToPixel));   // entre deux niveaux : fond
        Assert.Equal(ManualHitKind.None, fib.HitTest(new Point(150, 750), ToPixel));       // au-dessus du niveau 0

        fib.Style = fib.Style with { FillBetweenLevels = false };
        Assert.Equal(ManualHitKind.None, fib.HitTest(new Point(150, 850), ToPixel));       // niveau 0.5 masqué

        fib.Style = fib.Style with { ShowTrendLine = true };
        // Ligne de tendance du premier ancrage (100, y 900) au second (200, y 800) : (130, 870).
        Assert.Equal(ManualHitKind.Stroke, fib.HitTest(new Point(130, 868), ToPixel));
    }

    [Fact]
    public void Several_Fibonacci_Objects_Are_Hit_Independently()
    {
        var c = NewController();
        ManualFibonacci a = Draw(c, P(100, 100), P(200, 200));
        ManualFibonacci b = Draw(c, P(300, 100), P(400, 300));
        Assert.Same(a, c.HitTest(new Point(150, 850), ToPixel).Object);
        Assert.Same(b, c.HitTest(new Point(350, 800), ToPixel).Object);
        Assert.Equal(2, c.Objects.Count);
    }

    // ------------------------------------------------------------------ contrôleur
    [Fact]
    public void Two_Points_Create_It_With_A_Live_Preview_And_A_Flat_Range_Is_Refused()
    {
        var c = NewController();
        c.ActivateTool(ManualDrawingKind.Fibonacci);
        c.CommitPoint(P(100, 100), 0);
        c.SetPreview(P(180, 150));
        var preview = Assert.IsType<ManualFibonacci>(c.PreviewObject);
        Assert.Equal(125 * F, preview.PriceFixedAt(0.5));
        c.SetPreview(P(160, 80));
        Assert.Equal(90 * F, preview.PriceFixedAt(0.5));   // l'aperçu est recalculé à chaque position
        Assert.Empty(c.Objects);

        Assert.Null(c.CommitPoint(P(150, 100), 0));        // même prix : aucune plage
        Assert.Null(c.CommitPoint(P(100, 150), 0));        // même instant : aucune durée
        ManualObject created = c.CommitPoint(P(200, 200), 0)!;
        Assert.Same(preview, created);
        Assert.Same(created, c.Selected);
        Assert.Equal(ManualDrawingState.Idle, c.State);
    }

    [Fact]
    public void A_Locked_Fibonacci_Can_Be_Selected_And_Deleted_But_Not_Moved()
    {
        var c = NewController();
        ManualFibonacci fib = Draw(c, P(100, 100), P(200, 200));
        Assert.True(c.ToggleLock(fib));
        Assert.True(fib.IsLocked);

        Assert.False(c.BeginDrag(fib, ManualFibonacci.FirstAnchor));
        Assert.False(c.BeginMove(fib, P(150, 150)));
        Assert.Equal(ManualDrawingState.Idle, c.State);
        Assert.Equal((P(100, 100), P(200, 200)), (fib.First, fib.Second));

        Assert.True(c.ToggleLock(fib));
        Assert.True(c.BeginMove(fib, P(150, 150)));
        c.UpdateDrag(P(160, 140));
        c.EndDrag();
        Assert.Equal((P(110, 90), P(210, 190)), (fib.First, fib.Second));

        c.ToggleLock(fib);
        Assert.True(c.Delete(fib));
        Assert.Empty(c.Objects);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Every_Object_Type_Can_Be_Locked_Which_Blocks_Moves_And_Anchor_Drags(int toolIndex)
    {
        var kind = (ManualDrawingKind)toolIndex;
        var c = NewController();
        c.ActivateTool(kind);
        c.CommitPoint(P(10, 100), 0);
        ManualObject obj = kind == ManualDrawingKind.RiskReward ? c.Objects[^1] : c.CommitPoint(P(30, 120), 0)!;
        (long, long)[] Geometry() =>
            Enumerable.Range(0, obj.ControlPointCount).Select(i => (obj.ControlPoint(i).TimestampNs, obj.ControlPoint(i).PriceFixed)).ToArray();
        (long, long)[] before = Geometry();

        Assert.True(c.ToggleLock(obj));
        Assert.True(obj.IsLocked);
        Assert.False(c.BeginMove(obj, P(20, 110)));
        Assert.False(c.BeginDrag(obj, 0));
        Assert.Equal(before, Geometry());

        Assert.True(c.ToggleLock(obj));
        Assert.True(c.BeginMove(obj, P(20, 110)));
        c.CancelDrag();
        Assert.True(c.ToggleLock(obj));
        Assert.True(c.Delete(obj));   // un objet verrouillé reste supprimable
    }

    [Fact]
    public void Lock_Is_Refused_Outside_The_Active_Context()
    {
        var c = NewController();
        Assert.False(c.ToggleLock(Fib(100, 200)));
    }

    [Fact]
    public void A_Degenerate_Anchor_Drag_Is_Restored_When_Released()
    {
        var c = NewController();
        ManualFibonacci fib = Draw(c, P(100, 100), P(200, 200));
        c.BeginDrag(fib, ManualFibonacci.SecondAnchor);
        c.UpdateDrag(P(200, 100));   // plage de prix nulle, tolérée pendant le geste
        Assert.False(fib.IsGeometryValid);
        c.EndDrag();
        Assert.Equal(P(200, 200), fib.Second);
    }

    [Fact]
    public void Style_Changes_Go_Through_The_Controller_And_Only_Touch_The_Target()
    {
        var c = NewController();
        ManualFibonacci a = Draw(c, P(100, 100), P(200, 200));
        ManualFibonacci b = Draw(c, P(300, 100), P(400, 200));
        int changes = 0;
        c.Changed += () => changes++;

        Assert.True(c.Update(a, f => f.Style = f.Style with { Reversed = true, Extension = FibonacciExtension.Both }));
        Assert.Equal(1, changes);
        Assert.True(a.Style.Reversed);
        Assert.Same(FibonacciStyle.Default, b.Style);
    }

    // ------------------------------------------------------------------ sérialisation
    [Fact]
    public void Serialization_Round_Trips_Anchors_Lock_And_Every_Setting()
    {
        ManualFibonacci fib = Fib(100, 200);
        fib.CreatedAtDataTimestampNs = 42;
        fib.IsLocked = true;
        fib.Style = fib.Style with
        {
            Levels = fib.Style.Levels
                .SetItem(2, new FibonacciLevel(0.382, false, new ManualStroke(Color.FromRgb(1, 2, 3), 3, StrokePattern.Dotted),
                    0.5, ShowRatio: false, ShowPrice: true))
                .Add(new FibonacciLevel(-0.27, true, ManualStroke.Default, 0.75, true, false)),
            Extension = FibonacciExtension.Left,
            FillBetweenLevels = false,
            FillOpacity = 0.25,
            LabelHorizontal = FibonacciLabelHorizontal.Right,
            LabelVertical = FibonacciLabelVertical.Below,
            ShowTrendLine = false,
            TrendLineStroke = new ManualStroke(Colors.Orange, 2, StrokePattern.Solid),
            Reversed = true
        };

        string json = ManualFibonacciSerialization.Serialize(fib);
        ManualFibonacci restored = ManualFibonacciSerialization.Deserialize(json);

        Assert.Equal((fib.Id, fib.ContextKey, fib.First, fib.Second, fib.CreatedAtDataTimestampNs, fib.PriceDecimals, true),
            (restored.Id, restored.ContextKey, restored.First, restored.Second, restored.CreatedAtDataTimestampNs,
             restored.PriceDecimals, restored.IsLocked));
        Assert.Equal(fib.Style.Levels, restored.Style.Levels);
        Assert.Equal(fib.Style with { Levels = default }, restored.Style with { Levels = default });
        Assert.Equal(json, ManualFibonacciSerialization.Serialize(restored));
        Assert.Contains("\"extension\":\"Left\"", json);
    }

    [Fact]
    public void Style_Serialization_Round_Trips_The_Defaults()
    {
        FibonacciStyle restored = ManualFibonacciSerialization.DeserializeStyle(
            ManualFibonacciSerialization.SerializeStyle(FibonacciStyle.Default));
        Assert.Equal(FibonacciStyle.Default.Levels, restored.Levels);
        Assert.Equal(FibonacciStyle.Default with { Levels = default }, restored with { Levels = default });
    }

    [Fact]
    public void Deserialization_Rejects_Unknown_Versions_Invalid_Ratios_And_Unknown_Members()
    {
        string json = ManualFibonacciSerialization.Serialize(Fib(100, 200));
        Assert.Throws<JsonException>(() => ManualFibonacciSerialization.Deserialize(json.Replace("\"version\":1", "\"version\":9")));
        Assert.Throws<JsonException>(() => ManualFibonacciSerialization.Deserialize(json.Replace("\"ratio\":0.5", "\"ratio\":1000")));
        Assert.Throws<JsonException>(() => ManualFibonacciSerialization.Deserialize(json.Replace("{\"version\"", "{\"extra\":1,\"version\"")));
    }
}
