using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BacktestApp.Controls;
using System;
using System.Linq;

namespace BacktestApp.Views;

internal sealed partial class IndicatorSettingsWindow
{
    private FootprintOptions? _footprint;

    private Control FootprintEditor(FootprintOptions current)
    {
        var o = _footprint = current with { Detection = current.Detection with { } };
        var d = o.Detection;
        var panel = new StackPanel { Spacing = 6 };
        string[] names = ["Bid × Ask", "Volume", "Delta", "Volume Profile", "Bid × Ask + Imbalances",
            o.CanAbsorb ? "Bid × Ask + Absorption" : "Absorption · transactions requises",
            o.CanDetectIcebergs ? "Bid × Ask + Icebergs" : "Icebergs · MBO requis"];
        var mode = new ComboBox
        {
            ItemsSource = names.Select((name, i) => new ComboBoxItem
            {
                Content = name, IsEnabled = (FootprintMode)i switch
                {
                    FootprintMode.Absorption => o.CanAbsorb,
                    FootprintMode.Icebergs => o.CanDetectIcebergs,
                    _ => true
                }
            }).ToArray(),
            SelectedIndex = (int)o.Mode, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        mode.SelectionChanged += (_, _) => o.Mode = (FootprintMode)Math.Max(0, mode.SelectedIndex);
        panel.Children.Add(mode);
        var tick = new NumericUpDown
        {
            Minimum = .000000001m, Maximum = 100000m, Value = o.Tick,
            Increment = .01m, FormatString = "0.#########"
        };
        tick.ValueChanged += (_, _) => o.Tick = decimal.Round(tick.Value ?? o.Tick, 9);
        Field("Pas de cotation", tick);
        Number("Ticks par niveau", o.Group, 1, 1000, v => o.Group = v);
        Number("Volume minimal", o.Minimum, 0, int.MaxValue, v => o.Minimum = v);
        Number("Imbalance (%)", o.Ratio, 100, 100000, v => o.Ratio = v);
        Number("Niveaux consécutifs", o.Stack, 2, 100, v => o.Stack = v);
        Number("Opacité (%)", o.Opacity, 0, 100, v => o.Opacity = v);
        Number("Police (px)", o.Font, 7, 30, v => o.Font = v);
        Number("Largeur colonne (px)", o.Width, 10, 125, v => o.Width = v);
        Palette("Bid · ventes", o.Bid, v => o.Bid = v);
        Palette("Ask · achats", o.Ask, v => o.Ask = v);
        Palette("Absorption", o.Absorption, v => o.Absorption = v);
        Palette("Icebergs", o.Iceberg, v => o.Iceberg = v);
        Toggle("Échelle logarithmique par bougie", o.LogScale, v => o.LogScale = v);
        Toggle("Imbalances empilées", o.Stacked, v => o.Stacked = v);
        Toggle("Point de contrôle (POC)", o.Poc, v => o.Poc = v);
        Toggle("Delta sous la bougie", o.Delta, v => o.Delta = v);
        Toggle("Volume sous la bougie", o.Volume, v => o.Volume = v);
        Toggle("Valeurs numériques", o.Numbers, v => o.Numbers = v);
        Toggle("Valeurs nulles", o.Zeros, v => o.Zeros = v);
        Toggle("Corps", o.Body, v => o.Body = v);
        Toggle("Mèches", o.Wicks, v => o.Wicks = v);
        if (o.CanAbsorb)
        {
            panel.Children.Add(new TextBlock { Text = "Absorption estimée", FontWeight = FontWeight.Bold });
            Number("Volume agressif min.", d.Volume, 1, int.MaxValue, v => d.Volume = v);
            Number("Dominance (%)", d.Dominance, 100, 100000, v => d.Dominance = v);
            Number("Tolérance (ticks)", d.BreakTicks, 0, 1000, v => d.BreakTicks = v);
            Number("Rejet (ticks)", d.RejectTicks, 1, 1000, v => d.RejectTicks = v);
            Number("Fenêtre (ms)", d.WindowMs, 1, 600000, v => d.WindowMs = v);
            Number("Score min. / 100", d.Score, 0, 100, v => d.Score = v);
            Toggle("Seuil adaptatif au volume", d.Adaptive, v => d.Adaptive = v);
        }
        if (o.CanDetectIcebergs || string.Equals(o.Schema, "mbp-10", StringComparison.OrdinalIgnoreCase))
            Number("Recharge max. (ms)", d.DelayMs, 1, 60000, v => d.DelayMs = v);
        if (o.CanDetectIcebergs)
        {
            panel.Children.Add(new TextBlock { Text = "Icebergs potentiels · MBO", FontWeight = FontWeight.Bold });
            Toggle("Même identifiant (natif)", d.Native, v => d.Native = v);
            Toggle("Identifiants successifs (synthétique)", d.Synthetic, v => d.Synthetic = v);
            Number("Recharges min.", d.Refills, 1, 1000, v => d.Refills = v);
            Number("Volume exécuté min.", d.IceVolume, 1, int.MaxValue, v => d.IceVolume = v);
            Number("Tolérance taille (%)", d.Tolerance, 0, 100, v => d.Tolerance = v);
            Number("Exécuté / affiché (%)", d.Multiple, 100, 100000, v => d.Multiple = v);
            Number("Score min. / 100", d.IceScore, 0, 100, v => d.IceScore = v);
        }
        return new ScrollViewer { Content = panel, MaxHeight = 390 };

        void Field(string name, Control input)
        {
            input.Width = 150;
            var row = new DockPanel();
            DockPanel.SetDock(input, Avalonia.Controls.Dock.Right);
            row.Children.Add(input);
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(row);
        }
        void Number(string name, int value, int min, int max, Action<int> set)
        {
            var input = new NumericUpDown { Minimum = min, Maximum = max, Value = value, FormatString = "0" };
            input.ValueChanged += (_, _) => set((int)(input.Value ?? value));
            Field(name, input);
        }
        void Palette(string name, string value, Action<string> set)
        {
            var input = new ColorPicker { Color = Color.Parse(value), IsAlphaEnabled = false };
            input.ColorChanged += (_, e) => set(e.NewColor.ToString());
            Field(name, input);
        }
        void Toggle(string name, bool value, Action<bool> set)
        {
            var input = new CheckBox { Content = name, IsChecked = value };
            input.IsCheckedChanged += (_, _) => set(input.IsChecked == true);
            panel.Children.Add(input);
        }
    }
}
