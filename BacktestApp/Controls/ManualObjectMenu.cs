using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System;

namespace BacktestApp.Controls;

/// <summary>
/// Construit le menu contextuel d'un objet manuel selon ses capacités
/// (trait, remplissage, texte) ; seule la suppression est commune à tous.
/// Chaque commande ne modifie que l'objet ciblé, via le contrôleur.
/// </summary>
internal sealed class ManualObjectMenu(ManualDrawingController manual, Control anchor, Action<ManualObject> delete)
{
    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x4D, 0xA3, 0xFF), Color.FromRgb(0xFF, 0xFF, 0xFF),
        Color.FromRgb(0xF5, 0xC5, 0x42), Color.FromRgb(0xFF, 0x8A, 0x3D),
        Color.FromRgb(0xFF, 0x5C, 0x5C), Color.FromRgb(0x3D, 0xD6, 0x8C),
        Color.FromRgb(0xB3, 0x7B, 0xFF), Color.FromRgb(0x9A, 0xA5, 0xB1)
    };

    public ContextMenu Build(ManualObject obj)
    {
        var menu = new ContextMenu();
        menu.Classes.Add("chart-context");
        bool outlined = obj is ManualRectangle;

        if (obj is ManualRiskReward rr) AddRiskRewardSettings(menu, rr);
        if (obj is ManualFibonacci fib) AddFibonacciSettings(menu, fib);

        if (obj is IManualStroked stroked)
        {
            AddStrokeItems(menu, outlined ? "Outline style" : "Line style", outlined ? "Outline color" : "Color",
                outlined ? "Outline thickness" : "Thickness",
                () => stroked.Stroke, stroke => manual.SetStroke(obj, stroke));
        }
        if (obj is IManualFilled filled)
        {
            menu.Items.Add(ColorItem("Fill color", filled.Fill.Color,
                color => manual.SetFill(obj, filled.Fill with { Color = color })));
            menu.Items.Add(OpacityItem("Fill opacity", () => filled.Fill.Opacity,
                opacity => manual.SetFill(obj, filled.Fill with { Opacity = opacity })));
        }
        if (obj is ManualRiskReward zones)
        {
            menu.Items.Add(ColorItem("Gain zone color", zones.GainFill.Color,
                color => manual.Update(zones, r => r.GainFill = r.GainFill with { Color = color })));
            menu.Items.Add(OpacityItem("Gain zone opacity", () => zones.GainFill.Opacity,
                opacity => manual.Update(zones, r => r.GainFill = r.GainFill with { Opacity = opacity })));
            menu.Items.Add(ColorItem("Loss zone color", zones.LossFill.Color,
                color => manual.Update(zones, r => r.LossFill = r.LossFill with { Color = color })));
            menu.Items.Add(OpacityItem("Loss zone opacity", () => zones.LossFill.Opacity,
                opacity => manual.Update(zones, r => r.LossFill = r.LossFill with { Opacity = opacity })));
            AddStrokeItems(menu, "Entry line style", "Entry line color", "Entry line thickness",
                () => zones.EntryStroke, stroke => manual.Update(zones, r => r.EntryStroke = stroke));
            menu.Items.Add(ColorItem("Label color", zones.LabelColor,
                color => manual.Update(zones, r => r.LabelColor = color)));
        }
        if (obj is IManualLabeled labeled)
        {
            var edit = new MenuItem { Header = labeled.Text.HasContent ? "Edit text…" : "Add text…" };
            edit.Click += (_, _) => ShowTextEditor(obj, labeled);
            menu.Items.Add(edit);
            menu.Items.Add(ColorItem("Text color", labeled.Text.Color,
                color => manual.SetText(obj, labeled.Text with { Color = color })));
        }

        menu.Items.Add(new Separator());
        if (obj is IManualLockable lockable)
        {
            var toggle = new MenuItem { Header = lockable.IsLocked ? "Unlock" : "Lock" };
            toggle.Click += (_, _) => manual.ToggleLock(obj);
            menu.Items.Add(toggle);
        }
        var remove = new MenuItem { Header = "Delete" };
        remove.Click += (_, _) => delete(obj);
        menu.Items.Add(remove);
        return menu;
    }

    /// <summary>Direction et quantité : propriétés métier du RR, sans effet sur les niveaux (quantité) ni le ratio.</summary>
    private void AddRiskRewardSettings(ContextMenu menu, ManualRiskReward rr)
    {
        var direction = new MenuItem { Header = "Direction" };
        foreach (RiskRewardDirection value in Enum.GetValues<RiskRewardDirection>())
        {
            RiskRewardDirection chosen = value;
            var entry = new MenuItem { Header = rr.Direction == chosen ? $"{chosen}  ✓" : chosen.ToString() };
            entry.Click += (_, _) => manual.Update(rr, r => r.ChangeDirection(chosen));
            direction.Items.Add(entry);
        }
        menu.Items.Add(direction);

        var quantity = new MenuItem { Header = "Quantity" };
        foreach (int value in new[] { 1, 2, 3, 5, 10 })
        {
            int chosen = value;
            var entry = new MenuItem { Header = rr.Quantity == chosen ? $"{chosen}  ✓" : chosen.ToString() };
            entry.Click += (_, _) => manual.Update(rr, r => r.Quantity = chosen);
            quantity.Items.Add(entry);
        }
        menu.Items.Add(quantity);
    }

    /// <summary>
    /// Niveaux (chacun : visibilité, ratio, trait, opacité, ratio et prix affichés) et réglages
    /// globaux du Fibonacci. Chaque commande remplace le style immuable via le contrôleur.
    /// </summary>
    private void AddFibonacciSettings(ContextMenu menu, ManualFibonacci fib)
    {
        void Set(Func<FibonacciStyle, FibonacciStyle> change) => manual.Update(fib, f => f.Style = change(f.Style));
        FibonacciStyle style = fib.Style;

        var levels = new MenuItem { Header = "Levels" };
        for (int i = 0; i < style.Levels.Length; i++) levels.Items.Add(LevelItem(fib, i, Set));
        levels.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add level…" };
        add.Click += (_, _) => ShowRatioEditor(string.Empty, ratio => Set(s => s with
        {
            Levels = s.Levels.Add(new FibonacciLevel(ratio, true,
                new ManualStroke(FibonacciStyle.ColorForNewLevel(s.Levels.Length), 1, StrokePattern.Solid)))
        }));
        levels.Items.Add(add);
        var reset = new MenuItem { Header = "Reset default levels" };
        reset.Click += (_, _) => Set(s => s with { Levels = FibonacciStyle.DefaultLevels });
        levels.Items.Add(reset);
        menu.Items.Add(levels);

        var extend = new MenuItem { Header = "Extend lines" };
        foreach (FibonacciExtension value in Enum.GetValues<FibonacciExtension>())
        {
            FibonacciExtension chosen = value;
            extend.Items.Add(Choice(chosen.ToString(), style.Extension == chosen, () => Set(s => s with { Extension = chosen })));
        }
        menu.Items.Add(extend);

        menu.Items.Add(Check("Reverse", style.Reversed, v => Set(s => s with { Reversed = v })));
        menu.Items.Add(Check("Fill between levels", style.FillBetweenLevels, v => Set(s => s with { FillBetweenLevels = v })));
        menu.Items.Add(OpacityItem("Fill opacity", () => fib.Style.FillOpacity, v => Set(s => s with { FillOpacity = v })));

        var labels = new MenuItem { Header = "Labels position" };
        foreach (FibonacciLabelHorizontal value in Enum.GetValues<FibonacciLabelHorizontal>())
        {
            FibonacciLabelHorizontal chosen = value;
            labels.Items.Add(Choice(chosen.ToString(), style.LabelHorizontal == chosen,
                () => Set(s => s with { LabelHorizontal = chosen })));
        }
        labels.Items.Add(new Separator());
        foreach (FibonacciLabelVertical value in Enum.GetValues<FibonacciLabelVertical>())
        {
            FibonacciLabelVertical chosen = value;
            labels.Items.Add(Choice(chosen.ToString(), style.LabelVertical == chosen,
                () => Set(s => s with { LabelVertical = chosen })));
        }
        menu.Items.Add(labels);

        var trend = new MenuItem { Header = "Trend line" };
        trend.Items.Add(Check("Visible", style.ShowTrendLine, v => Set(s => s with { ShowTrendLine = v })));
        AddStrokeItems(trend, "Style", "Color", "Thickness",
            () => fib.Style.TrendLineStroke, stroke => Set(s => s with { TrendLineStroke = stroke }));
        menu.Items.Add(trend);
    }

    private MenuItem LevelItem(ManualFibonacci fib, int index, Action<Func<FibonacciStyle, FibonacciStyle>> set)
    {
        FibonacciLevel level = fib.Style.Levels[index];
        void SetLevel(Func<FibonacciLevel, FibonacciLevel> change) => set(s => index < s.Levels.Length
            ? s with { Levels = s.Levels.SetItem(index, change(s.Levels[index])) }
            : s);
        FibonacciLevel Current() => index < fib.Style.Levels.Length ? fib.Style.Levels[index] : level;

        var item = new MenuItem
        {
            Header = Preview(level.Stroke.Color, 2, level.Stroke.Pattern,
                FibonacciLevel.FormatRatio(level.Ratio) + (level.Enabled ? string.Empty : "  (hidden)"), false)
        };
        item.Items.Add(Check("Visible", level.Enabled, v => SetLevel(l => l with { Enabled = v })));
        var ratio = new MenuItem { Header = "Ratio…" };
        ratio.Click += (_, _) => ShowRatioEditor(FibonacciLevel.FormatRatio(Current().Ratio),
            value => SetLevel(l => l with { Ratio = value }));
        item.Items.Add(ratio);
        AddStrokeItems(item, "Line style", "Color", "Thickness",
            () => Current().Stroke, stroke => SetLevel(l => l with { Stroke = stroke }));
        item.Items.Add(OpacityItem("Opacity", () => Current().Opacity, v => SetLevel(l => l with { Opacity = v })));
        item.Items.Add(Check("Show ratio", level.ShowRatio, v => SetLevel(l => l with { ShowRatio = v })));
        item.Items.Add(Check("Show price", level.ShowPrice, v => SetLevel(l => l with { ShowPrice = v })));
        item.Items.Add(new Separator());
        var remove = new MenuItem { Header = "Remove level" };
        remove.Click += (_, _) => set(s => index < s.Levels.Length ? s with { Levels = s.Levels.RemoveAt(index) } : s);
        item.Items.Add(remove);
        return item;
    }

    private static MenuItem Check(string header, bool value, Action<bool> set)
    {
        var item = new MenuItem { Header = value ? $"{header}  ✓" : header };
        item.Click += (_, _) => set(!value);
        return item;
    }

    private static MenuItem Choice(string header, bool current, Action apply)
    {
        var item = new MenuItem { Header = current ? $"{header}  ✓" : header };
        item.Click += (_, _) => apply();
        return item;
    }

    /// <summary>Saisie d'un ratio (négatif ou supérieur à 1 accepté), validée par Entrée ; une saisie invalide est signalée.</summary>
    private void ShowRatioEditor(string initial, Action<double> apply)
    {
        var box = new TextBox { Text = initial, Width = 160, Watermark = "Ratio, e.g. 1.618 or -0.27" };
        var flyout = new Flyout { Content = box, Placement = PlacementMode.Pointer };
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (FibonacciLevel.TryParseRatio(box.Text, out double ratio))
            {
                apply(ratio);
                flyout.Hide();
            }
            else box.BorderBrush = Brushes.OrangeRed;
        };
        flyout.Opened += (_, _) => box.Focus();
        flyout.ShowAt(anchor);
    }

    private void AddStrokeItems(
        ItemsControl menu, string styleHeader, string colorHeader, string thicknessHeader,
        Func<ManualStroke> get, Action<ManualStroke> set)
    {
        menu.Items.Add(PatternItem(styleHeader, get, set));
        menu.Items.Add(ColorItem(colorHeader, get().Color, color => set(get() with { Color = color })));
        menu.Items.Add(ThicknessItem(thicknessHeader, get, set));
    }

    private static MenuItem PatternItem(string header, Func<ManualStroke> get, Action<ManualStroke> set)
    {
        var item = new MenuItem { Header = header };
        foreach (StrokePattern pattern in Enum.GetValues<StrokePattern>())
        {
            StrokePattern value = pattern;
            var entry = new MenuItem
            {
                Header = Preview(get().Color, 2, value, value.ToString(), get().Pattern == value)
            };
            entry.Click += (_, _) => set(get() with { Pattern = value });
            item.Items.Add(entry);
        }
        return item;
    }

    private static MenuItem ThicknessItem(string header, Func<ManualStroke> get, Action<ManualStroke> set)
    {
        var item = new MenuItem { Header = header };
        foreach (double thickness in ManualStroke.Thicknesses)
        {
            double value = thickness;
            var entry = new MenuItem
            {
                Header = Preview(get().Color, value, StrokePattern.Solid, $"{value:0} px",
                    Math.Abs(get().Thickness - value) < 1e-9)
            };
            entry.Click += (_, _) => set(get() with { Thickness = value });
            item.Items.Add(entry);
        }
        return item;
    }

    private static MenuItem OpacityItem(string header, Func<double> get, Action<double> set)
    {
        var item = new MenuItem { Header = header };
        foreach (double opacity in ManualFill.Opacities)
        {
            double value = opacity;
            bool current = Math.Abs(get() - value) < 1e-9;
            var entry = new MenuItem { Header = current ? $"{value:P0}  ✓" : $"{value:P0}" };
            entry.Click += (_, _) => set(value);
            item.Items.Add(entry);
        }
        return item;
    }

    /// <summary>Palette + sélecteur personnalisé : même composant pour trait, fond et texte.</summary>
    private MenuItem ColorItem(string header, Color current, Action<Color> apply)
    {
        var item = new MenuItem { Header = header };
        foreach (Color color in Palette)
        {
            Color value = color;
            var swatch = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(value),
                BorderThickness = new Thickness(current == value ? 2 : 0),
                BorderBrush = Brushes.White
            };
            var entry = new MenuItem { Header = swatch };
            entry.Click += (_, _) => apply(value);
            item.Items.Add(entry);
        }
        var custom = new MenuItem { Header = "Custom…" };
        custom.Click += (_, _) => ShowColorPicker(current, apply);
        item.Items.Add(custom);
        return item;
    }

    private void ShowColorPicker(Color current, Action<Color> apply)
    {
        var view = new ColorView { Color = current, IsAlphaVisible = false, Width = 280 };
        view.ColorChanged += (_, args) =>
            apply(Color.FromRgb(args.NewColor.R, args.NewColor.G, args.NewColor.B));
        new Flyout { Content = view, Placement = PlacementMode.Pointer }.ShowAt(anchor);
    }

    /// <summary>Saisie libre ; le contenu est appliqué à chaque frappe, vider le champ supprime le texte.</summary>
    private void ShowTextEditor(ManualObject obj, IManualLabeled labeled)
    {
        var box = new TextBox { Text = labeled.Text.Content, Width = 240, Watermark = "Text under the object" };
        box.TextChanged += (_, _) =>
            manual.SetText(obj, labeled.Text with { Content = box.Text ?? string.Empty });
        var flyout = new Flyout { Content = box, Placement = PlacementMode.Pointer };
        flyout.Opened += (_, _) => box.Focus();
        flyout.ShowAt(anchor);
    }

    private static Control Preview(Color color, double thickness, StrokePattern pattern, string text, bool current)
    {
        var line = new Line
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(34, 0),
            Stroke = new SolidColorBrush(color), StrokeThickness = thickness,
            StrokeDashArray = pattern switch
            {
                StrokePattern.Dashed => new Avalonia.Collections.AvaloniaList<double> { 4, 3 },
                StrokePattern.Dotted => new Avalonia.Collections.AvaloniaList<double> { 1, 2 },
                _ => null
            },
            VerticalAlignment = VerticalAlignment.Center
        };
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children =
            {
                line,
                new TextBlock { Text = current ? $"{text}  ✓" : text, VerticalAlignment = VerticalAlignment.Center }
            }
        };
    }
}
