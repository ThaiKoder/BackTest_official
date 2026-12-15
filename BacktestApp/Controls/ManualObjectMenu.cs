using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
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
        bool outlined = obj is ManualRectangle or ManualRiskReward;

        if (obj is ManualRiskReward rr) AddRiskRewardSettings(menu, rr);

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
            menu.Items.Add(OpacityItem("Fill opacity", () => filled.Fill, fill => manual.SetFill(obj, fill)));
        }
        if (obj is ManualRiskReward zones)
        {
            menu.Items.Add(ColorItem("Gain zone color", zones.GainFill.Color,
                color => manual.Update(zones, r => r.GainFill = r.GainFill with { Color = color })));
            menu.Items.Add(OpacityItem("Gain zone opacity", () => zones.GainFill,
                fill => manual.Update(zones, r => r.GainFill = fill)));
            menu.Items.Add(ColorItem("Loss zone color", zones.LossFill.Color,
                color => manual.Update(zones, r => r.LossFill = r.LossFill with { Color = color })));
            menu.Items.Add(OpacityItem("Loss zone opacity", () => zones.LossFill,
                fill => manual.Update(zones, r => r.LossFill = fill)));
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

    private void AddStrokeItems(
        ContextMenu menu, string styleHeader, string colorHeader, string thicknessHeader,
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

    private static MenuItem OpacityItem(string header, Func<ManualFill> get, Action<ManualFill> set)
    {
        var item = new MenuItem { Header = header };
        foreach (double opacity in ManualFill.Opacities)
        {
            double value = opacity;
            bool current = Math.Abs(get().Opacity - value) < 1e-9;
            var entry = new MenuItem { Header = current ? $"{value:P0}  ✓" : $"{value:P0}" };
            entry.Click += (_, _) => set(get() with { Opacity = value });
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
