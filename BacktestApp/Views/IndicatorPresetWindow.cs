using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.IndicatorPresets;
using BacktestApp.Windowing;
using DatasetTool;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BacktestApp.Views;

/// <summary>
/// Candles shown by the Indicator Preset preview, taken from the main chart (loaded contract file and
/// timeframe), with the dataset they come from so the trades can be read from its trades, MBO or MBP-10 stores.
/// </summary>
internal sealed record IndicatorPreviewSource(
    string Label,
    IReadOnlyList<IndicatorCandle> Candles,
    long CandleDurationNs,
    string? DatasetDirectory = null,
    string? SourceSchema = null);

/// <summary>
/// Indicator Preset editor. Top: management of the library (select, new, duplicate, rename through the name,
/// delete, save, restore, re-add missing built-in presets). Centre: <see cref="IndicatorPreviewChart"/> with the
/// candles of the main chart, the overlay outputs and one synchronised panel per output pane, plus the trade
/// source. Bottom: the multiline formula (<see cref="ExpressionTextEditor"/>, shared with the Math Preset) next
/// to the catalogue grid (<see cref="IndicatorCatalogGallery"/>), the generated parameter controls and their
/// declarations, and the outputs with their representation. Every edit recompiles the draft; a valid draft is
/// evaluated on a background thread and replaces the preview, an invalid one keeps the last valid result.
/// </summary>
internal sealed class IndicatorPresetWindow : PopupWindow
{
    private static readonly string[] PlotKinds = Enum.GetNames<IndicatorPlotKind>();
    private static readonly string[] LineStyles = Enum.GetNames<IndicatorLineStyle>();
    private static readonly string[] ParameterTypes = Enum.GetNames<IndicatorParameterType>();
    private const string FrontContract = "Contrat principal (plus échangé par jour)";

    private readonly IndicatorPresetLibrary _library;
    private readonly IndicatorPresetStore? _store;
    private readonly Func<IndicatorPreviewSource?> _sourceProvider;
    private readonly IndicatorSyntax _syntax;
    private readonly ComboBox _presets;
    private readonly TextBox _name;
    private readonly TextBox _category;
    private readonly TextBox _description;
    private readonly TextBlock _state;
    private readonly TextBlock _error;
    private readonly WrapPanel _actions;
    private readonly StackPanel _parameterRows;
    private readonly StackPanel _outputRows;
    private readonly TextBlock _sourceLabel;
    private readonly TextBlock _tradeStatus;
    private readonly TextBlock _warnings;
    private readonly ComboBox _symbol;
    private readonly NumericUpDown _tradeDays;
    private readonly Button _loadTrades;
    private readonly DispatcherTimer _debounce;
    private readonly List<(DateOnly Date, TradeTape Tape)> _tradeFiles = [];
    private IndicatorPresetDefinition _saved;
    private List<IndicatorParameter> _parameters = [];
    private List<IndicatorOutput> _outputs = [];
    private bool _isNew;
    private bool _loading;
    private IndicatorPreviewSource? _source;
    private CancellationTokenSource? _evaluation;
    private CancellationTokenSource? _tradeLoading;
    private int _evaluationVersion;
    private IndicatorProgram? _program;

    /// <summary>Raised after a change was applied to the library (and written to the store).</summary>
    internal event Action? Changed;

    /// <summary>« Ajouter au graphique principal » on a saved preset.</summary>
    internal event Action<IndicatorPresetDefinition>? AddToChartRequested;

    internal IndicatorPresetWindow(IndicatorPresetLibrary library, IndicatorPresetStore? store, Func<IndicatorPreviewSource?> source)
    {
        _library = library;
        _store = store;
        _sourceProvider = source;
        Title = "Indicator Preset";
        Width = 1320;
        Height = 900;
        MinWidth = 900;
        MinHeight = 640;

        _syntax = new IndicatorSyntax(Classify, Names);
        Editor = new ExpressionTextEditor(_syntax, multiline: true,
            "Une affectation par ligne, ex.\nchange = Close - PREV(Close, 1)\nvalue = SUM(change, Length)", "IndicatorScript");
        Editor.TextEdited += _ => OnEdited();
        Gallery = new IndicatorCatalogGallery(library);
        Gallery.ItemInvoked += InsertEntry;
        Gallery.CommandRequested += OnGalleryCommand;
        Chart = new IndicatorPreviewChart { MinHeight = 260 };

        _presets = new ComboBox { Name = "IndicatorPresetList", MinWidth = 220 };
        _presets.SelectionChanged += (_, _) => OnPresetSelected();
        _name = new TextBox { Name = "IndicatorPresetName", Watermark = "Nom", MinWidth = 180 };
        _category = new TextBox { Watermark = "Catégorie", MinWidth = 150 };
        _description = new TextBox { Watermark = "Description", MinWidth = 260 };
        foreach (var box in new[] { _name, _category, _description })
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty) OnEdited(recompute: box == _name);
            };
        _state = new TextBlock { Classes = { "popup-hint" }, VerticalAlignment = VerticalAlignment.Center };
        _error = new TextBlock { Name = "IndicatorPresetError", Classes = { "popup-error" }, TextWrapping = TextWrapping.Wrap };
        _actions = new WrapPanel();
        _parameterRows = new StackPanel { Spacing = 6 };
        _outputRows = new StackPanel { Spacing = 6 };
        _sourceLabel = new TextBlock { Classes = { "popup-hint" }, VerticalAlignment = VerticalAlignment.Center };
        _tradeStatus = new TextBlock { Classes = { "popup-hint" }, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _warnings = new TextBlock { Name = "IndicatorWarnings", Classes = { "popup-hint" }, TextWrapping = TextWrapping.Wrap };
        _symbol = new ComboBox { MinWidth = 200, ItemsSource = new[] { FrontContract }, SelectedIndex = 0 };
        _symbol.SelectionChanged += (_, _) =>
        {
            if (!_loading) ScheduleRecompute();
        };
        _tradeDays = new NumericUpDown { Minimum = 1, Maximum = 30, Value = 2, Increment = 1, FormatString = "0", Width = 110 };
        _loadTrades = new Button { Content = "Charger les trades" };
        _loadTrades.Click += async (_, _) => await LoadTradesAsync();

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Recompute(synchronous: false);
        };

        Content = BuildLayout();
        Closed += (_, _) =>
        {
            _evaluation?.Cancel();
            _tradeLoading?.Cancel();
        };

        _saved = library.Items.FirstOrDefault(p => p.Name == "RSI") ?? library.Items.FirstOrDefault() ?? IndicatorPresetDefinition.CreateEmpty("Nouveau preset");
        ReloadSource();
        RefreshPresetList();
        Open(_saved, isNew: library.Get(_saved.Id) == null);
        if (store == null)
            _error.Text = "Bibliothèque de presets non enregistrable (fichier illisible ou absent) : les modifications restent en mémoire pour cette session.";
    }

    internal ExpressionTextEditor Editor { get; }

    internal IndicatorCatalogGallery Gallery { get; }

    internal IndicatorPreviewChart Chart { get; }

    internal IndicatorPresetDefinition Draft => BuildDraft();

    internal string? Error => string.IsNullOrEmpty(_error.Text) ? null : _error.Text;

    internal string Warnings => _warnings.Text ?? "";

    internal bool IsDirty => _isNew || !Same(BuildDraft(), _saved);

    // Records hold lists: compare their persisted form, not their references.
    private static bool Same(IndicatorPresetDefinition a, IndicatorPresetDefinition b) =>
        System.Text.Json.JsonSerializer.Serialize(a, IndicatorPresetDocument.Options) ==
        System.Text.Json.JsonSerializer.Serialize(b, IndicatorPresetDocument.Options);

    internal IReadOnlyList<IndicatorParameter> Parameters => _parameters;

    internal IReadOnlyList<IndicatorOutput> Outputs => _outputs;

    // ----- Layout -----------------------------------------------------------------------------

    private Control BuildLayout()
    {
        var identity = new WrapPanel
        {
            Children =
            {
                Labeled("Preset", _presets),
                Labeled("Nom", _name),
                Labeled("Catégorie", _category),
                Labeled("Description", _description),
                _state
            }
        };
        var header = new StackPanel { Spacing = 4, Children = { _actions, identity, _error } };

        _sourceLabel.Margin = new Thickness(0, 0, 12, 0);
        var reload = new Button { Content = "Recharger depuis le graphique principal", Margin = new Thickness(0, 0, 8, 0) };
        reload.Click += (_, _) =>
        {
            ReloadSource();
            ScheduleRecompute();
        };
        var sourceBar = new WrapPanel
        {
            Margin = new Thickness(0, 6, 0, 4),
            Children =
            {
                _sourceLabel,
                reload,
                Labeled("Instrument", _symbol),
                Labeled("Jours de trades", _tradeDays),
                _loadTrades,
                Spaced(_tradeStatus)
            }
        };
        var preview = new DockPanel();
        DockPanel.SetDock(sourceBar, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(_warnings, Avalonia.Controls.Dock.Bottom);
        preview.Children.Add(sourceBar);
        preview.Children.Add(_warnings);
        preview.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(ChartPalette.WithAlpha(0x33, ChartPalette.Text)), Child = Chart });

        var toolbar = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        void Tool(string label, string tip, Action action)
        {
            var button = new Button { Content = label, MinWidth = 34, Margin = new Thickness(0, 0, 4, 4), Focusable = false };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => action();
            toolbar.Children.Add(button);
        }
        Tool("+", "Addition", () => Editor.InsertOperator("+"));
        Tool("−", "Soustraction", () => Editor.InsertOperator("-"));
        Tool("×", "Multiplication", () => Editor.InsertOperator("*"));
        Tool("÷", "Division", () => Editor.InsertOperator("/"));
        Tool("(", "Parenthèse ouvrante", () => Editor.Insert("("));
        Tool(")", "Parenthèse fermante", () => Editor.Insert(")"));
        Tool("PREV", "Valeur précédente : PREV(x, 1)", () => Editor.InsertFunction("PREV", 2));
        Tool("IF", "Condition : IF(c, a, b)", () => Editor.InsertFunction("IF", 3));
        Tool("SUM", "Somme glissante : SUM(x, n)", () => Editor.InsertFunction("SUM", 2));
        Tool("CUMSUM", "Somme cumulée réinitialisable : CUMSUM(x, Session)", () => Editor.InsertFunction("CUMSUM", 2));
        Tool("NZ", "Remplace une valeur invalide : NZ(x, 0)", () => Editor.InsertFunction("NZ", 2));

        var formula = new DockPanel
        {
            Children =
            {
                Docked(new TextBlock { Text = "Formule · une variable par ligne, // pour commenter, Ctrl+Espace pour l'autocomplétion", Classes = { "popup-hint" } },
                    Avalonia.Controls.Dock.Top),
                Docked(toolbar, Avalonia.Controls.Dock.Bottom),
                new ScrollViewer { Content = Editor, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            }
        };
        var formulaSplit = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,8,2*") };
        formulaSplit.ColumnDefinitions[2].MinWidth = PatternPresetGallery.TileWidth + 24;
        var splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(Gallery, 2);
        formulaSplit.Children.Add(formula);
        formulaSplit.Children.Add(splitter);
        formulaSplit.Children.Add(Gallery);

        var addParameter = new Button { Content = "Ajouter un paramètre", Name = "AddIndicatorParameter" };
        addParameter.Click += (_, _) =>
        {
            int n = 1;
            while (_parameters.Any(p => string.Equals(p.Name, "Param" + n, StringComparison.OrdinalIgnoreCase))) n++;
            _parameters.Add(new IndicatorParameter("Param" + n, IndicatorParameterType.Integer, "14", "", 1, 1000, 1));
            RebuildParameterRows();
            OnEdited();
        };
        var addOutput = new Button { Content = "Ajouter une sortie", Name = "AddIndicatorOutput" };
        addOutput.Click += (_, _) =>
        {
            int n = _outputs.Count + 1;
            while (_outputs.Any(o => string.Equals(o.Name, "Output" + n, StringComparison.OrdinalIgnoreCase))) n++;
            _outputs.Add(new IndicatorOutput("Output" + n, "Close"));
            RebuildOutputRows();
            OnEdited();
        };
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Formule et catalogue", Content = formulaSplit },
                new TabItem
                {
                    Header = "Paramètres",
                    Content = new ScrollViewer { Content = new StackPanel { Spacing = 8, Children = { _parameterRows, addParameter } } }
                },
                new TabItem
                {
                    Header = "Sorties graphiques",
                    Content = new ScrollViewer { Content = new StackPanel { Spacing = 8, Children = { _outputRows, addOutput } } }
                }
            }
        };

        var body = new Grid { RowDefinitions = new RowDefinitions("5*,8,4*") };
        body.RowDefinitions[0].MinHeight = 220;
        body.RowDefinitions[2].MinHeight = 220;
        var rowSplitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Rows };
        Grid.SetRow(rowSplitter, 1);
        Grid.SetRow(tabs, 2);
        body.Children.Add(preview);
        body.Children.Add(rowSplitter);
        body.Children.Add(tabs);

        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        return new DockPanel { Margin = new Thickness(14), Children = { header, body } };
    }

    private static Control Labeled(string label, Control control) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, 0, 12, 6),
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, control }
    };

    private static Control Spaced(Control control)
    {
        control.Margin = new Thickness(10, 0, 0, 0);
        return control;
    }

    private static Control Docked(Control control, Avalonia.Controls.Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private static Button ActionButton(string label, string name, Action action)
    {
        var button = new Button { Content = label, Name = name, Margin = new Thickness(0, 0, 6, 6) };
        button.Click += (_, _) => action();
        return button;
    }

    // ----- Library management -----------------------------------------------------------------

    private void RefreshPresetList()
    {
        _loading = true;
        try
        {
            var items = _library.Items.Select(p => p.Name).ToList();
            _presets.ItemsSource = items;
            _presets.SelectedItem = _isNew ? null : items.FirstOrDefault(n => n == _saved.Name);
        }
        finally
        {
            _loading = false;
        }
        Gallery.Refresh(_library);
        Gallery.SetCurrent(_isNew ? null : _saved.Id);
        UpdateActions();
    }

    private void UpdateActions()
    {
        _actions.Children.Clear();
        _actions.Children.Add(ActionButton("Nouveau", "IndicatorNew", () => Open(IndicatorPresetDefinition.CreateEmpty(UniqueName("Nouveau preset")), isNew: true)));
        _actions.Children.Add(ActionButton("Dupliquer", "IndicatorDuplicate", () =>
            Open(BuildDraft() with { Id = Guid.NewGuid(), Name = UniqueName(_name.Text + " copie"), Category = "Personnalisés" }, isNew: true)));
        _actions.Children.Add(ActionButton("Enregistrer", "IndicatorSave", () => Save()));
        _actions.Children.Add(ActionButton("Abandonner les modifications", "IndicatorDiscard", () => Open(_saved, _isNew)));
        if (!_isNew)
            _actions.Children.Add(ActionButton("Ajouter au graphique principal", "IndicatorAddToChart", () => AddToChart()));
        if (!_isNew)
        {
            _actions.Children.Add(ActionButton("Supprimer", "IndicatorDelete", () => Delete(_saved.Id)));
            if (_library.IsDefault(_saved.Id))
                _actions.Children.Add(ActionButton("Restaurer l'original", "IndicatorRestore", () => Apply(() => Open(_library.Restore(_saved.Id), false))));
        }
        int missing = _library.MissingDefaults.Count();
        if (missing > 0)
            _actions.Children.Add(ActionButton($"Rajouter les presets par défaut ({missing})", "IndicatorRestoreDefaults", RestoreMissingDefaults));
    }

    private string UniqueName(string name)
    {
        name = name.Trim();
        string candidate = name;
        for (int i = 2; _library.Find(candidate) != null || IndicatorCatalog.IsReserved(candidate); i++) candidate = $"{name} {i}";
        return candidate;
    }

    private void OnPresetSelected()
    {
        if (_loading || _presets.SelectedItem is not string name || _library.Find(name) is not { } preset || (!_isNew && preset.Id == _saved.Id))
            return;
        if (IsDirty)
        {
            _error.Text = "Modifications non enregistrées : enregistrez-les ou abandonnez-les avant de changer de preset.";
            _loading = true;
            _presets.SelectedItem = _isNew ? null : _saved.Name;
            _loading = false;
            return;
        }
        Open(preset, isNew: false);
    }

    /// <summary>Opens a preset of the library (or a new draft) in the editor.</summary>
    internal void Open(IndicatorPresetDefinition preset, bool isNew)
    {
        _loading = true;
        try
        {
            _saved = preset;
            _isNew = isNew;
            _name.Text = preset.Name;
            _category.Text = preset.Category;
            _description.Text = preset.Description;
            _parameters = preset.Parameters.ToList();
            _outputs = preset.Outputs.ToList();
            Editor.Load(preset.Script);
            RebuildParameterRows();
            RebuildOutputRows();
            _error.Text = "";
        }
        finally
        {
            _loading = false;
        }
        _state.Text = isNew ? "Nouveau preset, non enregistré" : _library.IsDefault(preset.Id) ? "Preset par défaut (modifiable)" : "Preset personnalisé";
        RefreshPresetList();
        Recompute(synchronous: false);
    }

    /// <summary>Opens a preset of the library by name.</summary>
    internal void Open(string name) => Open(_library.Find(name) ?? throw new InvalidOperationException("Preset introuvable : " + name), false);

    internal bool Save()
    {
        bool saved = false;
        Apply(() =>
        {
            var stored = _library.Save(BuildDraft());
            Open(stored, isNew: false);
            saved = true;
        });
        return saved;
    }

    /// <summary>Adds the saved preset to the main chart; unsaved changes must be saved first.</summary>
    internal bool AddToChart()
    {
        if (_isNew || IsDirty)
        {
            _error.Text = "Enregistrez le preset avant de l'ajouter au graphique principal.";
            return false;
        }
        if (AddToChartRequested == null)
        {
            _error.Text = "Aucun graphique principal n'est relié à cette fenêtre.";
            return false;
        }
        _error.Text = "";
        AddToChartRequested(_saved);
        return true;
    }

    internal bool Delete(Guid id)
    {
        bool removed = false;
        Apply(() =>
        {
            _library.Remove(id);
            removed = true;
            var next = _library.Items.FirstOrDefault();
            Open(next ?? IndicatorPresetDefinition.CreateEmpty(UniqueName("Nouveau preset")), isNew: next == null);
        });
        return removed;
    }

    internal void RestoreMissingDefaults()
    {
        Apply(() =>
        {
            // Dependencies first: a built-in preset is restored once the presets it calls exist.
            var pending = _library.MissingDefaults.ToList();
            while (pending.Count > 0)
            {
                var next = pending.FirstOrDefault(p => IndicatorPresetLibrary.ReferencedNames(p)
                    .All(name => pending.All(q => !string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)))) ?? pending[0];
                pending.Remove(next);
                if (_library.Find(next.Name) is { } taken && taken.Id != next.Id) _library.Save(next with { Name = UniqueName(next.Name) });
                else _library.Save(next);
            }
            RefreshPresetList();
        });
    }

    private void Apply(Action change)
    {
        try
        {
            change();
            _store?.Save(_library);
            _error.Text = "";
            Changed?.Invoke();
        }
        catch (IndicatorCompileException exception)
        {
            _error.Text = IndicatorPresetLibrary.Describe(exception);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _error.Text = exception.Message;
        }
        UpdateActions();
    }

    private void OnGalleryCommand(string command, IndicatorCatalogEntry entry)
    {
        if (entry.PresetId is not Guid id || _library.Get(id) is not { } preset) return;
        switch (command)
        {
            case "Modifier" when !IsDirty || preset.Id == _saved.Id:
                Open(preset, false);
                break;
            case "Modifier":
                _error.Text = "Modifications non enregistrées : enregistrez-les ou abandonnez-les avant d'ouvrir un autre preset.";
                break;
            case "Dupliquer":
                Open(preset with { Id = Guid.NewGuid(), Name = UniqueName(preset.Name + " copie"), Category = "Personnalisés" }, isNew: true);
                break;
            case "Restaurer":
                Apply(() =>
                {
                    var restored = _library.Restore(id);
                    if (restored.Id == _saved.Id) Open(restored, false);
                    else RefreshPresetList();
                });
                break;
            case "Supprimer":
                Delete(id);
                break;
        }
    }

    private void InsertEntry(IndicatorCatalogEntry entry)
    {
        string insert = entry.Insert;
        if (insert.EndsWith('(')) Editor.Insert(insert + ")", insert.Length);
        else Editor.Insert(insert);
    }

    // ----- Draft ------------------------------------------------------------------------------

    private IndicatorPresetDefinition BuildDraft() => _saved with
    {
        Name = (_name.Text ?? "").Trim(),
        Category = (_category.Text ?? "").Trim(),
        Description = _description.Text ?? "",
        Parameters = _parameters.ToArray(),
        Script = Editor.Text,
        Outputs = _outputs.ToArray()
    };

    private IndicatorNameKind Classify(string name)
    {
        if (_parameters.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) return IndicatorNameKind.Parameter;
        if (_library.Resolve(name) != null || string.Equals(name, _name.Text?.Trim(), StringComparison.OrdinalIgnoreCase))
            return IndicatorNameKind.Preset;
        return IndicatorCatalog.Find(name) is { } entry
            ? entry.Kind switch
            {
                IndicatorCatalogKind.Function => IndicatorNameKind.Function,
                IndicatorCatalogKind.Data => IndicatorNameKind.Data,
                _ => IndicatorNameKind.Constant
            }
            : IndicatorNameKind.Unknown;
    }

    private IEnumerable<(string Name, IndicatorNameKind Kind, string Detail)> Names() =>
        _parameters.Select(p => (p.Name, IndicatorNameKind.Parameter, "Paramètre " + p.Type))
            .Concat(IndicatorCatalog.Primitives.Select(e => (e.Name, e.Kind switch
            {
                IndicatorCatalogKind.Function => IndicatorNameKind.Function,
                IndicatorCatalogKind.Data => IndicatorNameKind.Data,
                _ => IndicatorNameKind.Constant
            }, e.Signature)))
            .Concat(_library.Items.Select(p => (p.Name, IndicatorNameKind.Preset, p.Signature)))
            .Concat(MathPresetBridge.Definitions.Select(p => (p.Name, IndicatorNameKind.Preset, "Math Preset")));

    private void OnEdited(bool recompute = true)
    {
        if (_loading) return;
        _state.Text = IsDirty ? "Modifié, non enregistré" : _library.IsDefault(_saved.Id) ? "Preset par défaut (modifiable)" : "Preset personnalisé";
        if (recompute) ScheduleRecompute();
    }

    private void ScheduleRecompute()
    {
        if (_loading) return;
        _debounce.Stop();
        _debounce.Start();
    }

    // ----- Parameters -------------------------------------------------------------------------

    private void RebuildParameterRows()
    {
        _parameterRows.Children.Clear();
        if (_parameters.Count == 0)
            _parameterRows.Children.Add(new TextBlock { Text = "Aucun paramètre. Un paramètre s'utilise par son nom dans la formule.", Classes = { "popup-hint" } });
        for (int index = 0; index < _parameters.Count; index++) _parameterRows.Children.Add(ParameterRow(index));
    }

    private Control ParameterRow(int index)
    {
        var p = _parameters[index];
        void Update(Func<IndicatorParameter, IndicatorParameter> change, bool rebuild = false)
        {
            if (_loading) return;
            _parameters[index] = change(_parameters[index]);
            if (rebuild) RebuildParameterRows();
            OnEdited();
        }
        var name = new TextBox { Text = p.Name, Width = 120, Watermark = "Nom" };
        name.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Update(x => x with { Name = (name.Text ?? "").Trim() });
        };
        var type = new ComboBox { ItemsSource = ParameterTypes, SelectedItem = p.Type.ToString(), Width = 120 };
        type.SelectionChanged += (_, _) =>
        {
            if (type.SelectedItem is string t && Enum.TryParse<IndicatorParameterType>(t, out var parsed) && parsed != _parameters[index].Type)
                Update(x => x with { Type = parsed, Default = DefaultFor(parsed, x) }, rebuild: true);
        };
        var value = ValueControl(p, text => Update(x => x with { Default = text }));
        var description = new TextBox { Text = p.Description, Width = 220, Watermark = "Description" };
        description.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) Update(x => x with { Description = description.Text ?? "" }, rebuild: false);
        };
        var remove = new Button { Content = "Supprimer" };
        remove.Click += (_, _) =>
        {
            _parameters.RemoveAt(index);
            RebuildParameterRows();
            OnEdited();
        };
        var row = new WrapPanel { Children = { Labeled("Nom", name), Labeled("Type", type), Labeled("Valeur", value) } };
        if (p.Type is IndicatorParameterType.Integer or IndicatorParameterType.Float)
        {
            row.Children.Add(Labeled("Min", NumberBox(p.Minimum, v => Update(x => x with { Minimum = v }, rebuild: true))));
            row.Children.Add(Labeled("Max", NumberBox(p.Maximum, v => Update(x => x with { Maximum = v }, rebuild: true))));
            row.Children.Add(Labeled("Pas", NumberBox(p.Step, v => Update(x => x with { Step = v }, rebuild: true))));
        }
        if (p.Type == IndicatorParameterType.Enum)
        {
            var choices = new TextBox { Text = string.Join(", ", p.Choices ?? []), Width = 200, Watermark = "Choix séparés par des virgules" };
            choices.LostFocus += (_, _) => Update(x => x with
            {
                Choices = (choices.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            }, rebuild: true);
            row.Children.Add(Labeled("Choix", choices));
        }
        row.Children.Add(Labeled("Description", description));
        row.Children.Add(remove);
        return new Border
        {
            Padding = new Thickness(8, 6, 8, 0),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(ChartPalette.Surface),
            Child = row
        };
    }

    private static string DefaultFor(IndicatorParameterType type, IndicatorParameter current) => type switch
    {
        IndicatorParameterType.Integer => "14",
        IndicatorParameterType.Float => "1",
        IndicatorParameterType.Boolean => "true",
        IndicatorParameterType.Series => "Close",
        IndicatorParameterType.Session => "Session",
        IndicatorParameterType.ResetPeriod => "Session",
        IndicatorParameterType.Enum => current.Choices?.FirstOrDefault() ?? "",
        IndicatorParameterType.Timeframe => "1m",
        IndicatorParameterType.Timestamp => "0930",
        _ => current.Default
    };

    /// <summary>Control generated from the parameter type: number, check box, list or text.</summary>
    private static Control ValueControl(IndicatorParameter parameter, Action<string> changed)
    {
        switch (parameter.Type)
        {
            case IndicatorParameterType.Integer or IndicatorParameterType.Float:
            {
                bool integer = parameter.Type == IndicatorParameterType.Integer;
                decimal.TryParse(parameter.Default, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal current);
                var box = new NumericUpDown
                {
                    Value = current,
                    Minimum = parameter.Minimum is double min ? (decimal)min : decimal.MinValue,
                    Maximum = parameter.Maximum is double max ? (decimal)max : decimal.MaxValue,
                    Increment = parameter.Step is double step && step > 0 ? (decimal)step : integer ? 1 : 0.1m,
                    FormatString = integer ? "0" : "0.######",
                    Width = 130
                };
                box.ValueChanged += (_, _) =>
                {
                    if (box.Value is decimal v)
                        changed((integer ? Math.Round(v) : v).ToString(CultureInfo.InvariantCulture));
                };
                return box;
            }
            case IndicatorParameterType.Boolean:
            {
                var check = new CheckBox { IsChecked = string.Equals(parameter.Default, "true", StringComparison.OrdinalIgnoreCase) };
                check.IsCheckedChanged += (_, _) => changed(check.IsChecked == true ? "true" : "false");
                return check;
            }
            case IndicatorParameterType.Enum or IndicatorParameterType.Session or IndicatorParameterType.ResetPeriod:
            {
                var list = new ComboBox { ItemsSource = parameter.AllowedValues, SelectedItem = parameter.AllowedValues.FirstOrDefault(v => string.Equals(v, parameter.Default, StringComparison.OrdinalIgnoreCase)), MinWidth = 130 };
                list.SelectionChanged += (_, _) =>
                {
                    if (list.SelectedItem is string v) changed(v);
                };
                return list;
            }
            default:
            {
                var text = new TextBox
                {
                    Text = parameter.Default,
                    Width = 180,
                    FontFamily = ExpressionTextEditor.Monospace,
                    Watermark = parameter.Type == IndicatorParameterType.Series ? "Série, ex. Close ou HLC3" : ""
                };
                text.PropertyChanged += (_, e) =>
                {
                    if (e.Property == TextBox.TextProperty) changed(text.Text ?? "");
                };
                return text;
            }
        }
    }

    private static TextBox NumberBox(double? value, Action<double?> changed)
    {
        var box = new TextBox { Text = value?.ToString(CultureInfo.InvariantCulture) ?? "", Width = 70, Watermark = "—" };
        box.LostFocus += (_, _) =>
        {
            string text = (box.Text ?? "").Trim();
            changed(double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) ? parsed : null);
        };
        return box;
    }

    // ----- Outputs ----------------------------------------------------------------------------

    private void RebuildOutputRows()
    {
        _outputRows.Children.Clear();
        for (int index = 0; index < _outputs.Count; index++) _outputRows.Children.Add(OutputRow(index));
    }

    private Control OutputRow(int index)
    {
        var o = _outputs[index];
        void Update(Func<IndicatorOutput, IndicatorOutput> change, bool rebuild = false)
        {
            if (_loading) return;
            _outputs[index] = change(_outputs[index]);
            if (rebuild) RebuildOutputRows();
            OnEdited();
        }
        TextBox Text(string? value, double width, string watermark, Func<IndicatorOutput, string, IndicatorOutput> apply, bool mono = false)
        {
            var box = new TextBox { Text = value ?? "", Width = width, Watermark = watermark };
            if (mono) box.FontFamily = ExpressionTextEditor.Monospace;
            box.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty) Update(x => apply(x, box.Text ?? ""));
            };
            return box;
        }
        ComboBox Choice(string[] items, string selected, Func<IndicatorOutput, string, IndicatorOutput> apply, bool rebuild = false)
        {
            var box = new ComboBox { ItemsSource = items, SelectedItem = selected, MinWidth = 110 };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is string s) Update(x => apply(x, s), rebuild);
            };
            return box;
        }
        NumericUpDown Number(double value, double min, double max, double step, Func<IndicatorOutput, double, IndicatorOutput> apply)
        {
            var box = new NumericUpDown { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = "0.##", Width = 100 };
            box.ValueChanged += (_, _) =>
            {
                if (box.Value is decimal v) Update(x => apply(x, (double)v));
            };
            return box;
        }
        var visible = new CheckBox { Content = "Visible", IsChecked = o.Visible };
        visible.IsCheckedChanged += (_, _) => Update(x => x with { Visible = visible.IsChecked == true });
        var swatch = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(IndicatorSeriesRenderer.ParseColor(o.Color, ChartPalette.Accent)) };
        var color = Text(o.Color, 90, "#RRGGBB", (x, v) => x with { Color = v.Trim() });
        color.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) swatch.Background = new SolidColorBrush(IndicatorSeriesRenderer.ParseColor(color.Text, ChartPalette.Accent));
        };
        var remove = new Button { Content = "Supprimer" };
        remove.Click += (_, _) =>
        {
            _outputs.RemoveAt(index);
            RebuildOutputRows();
            OnEdited();
        };
        var up = new Button { Content = "↑", IsEnabled = index > 0 };
        up.Click += (_, _) =>
        {
            (_outputs[index - 1], _outputs[index]) = (_outputs[index], _outputs[index - 1]);
            RebuildOutputRows();
            OnEdited();
        };
        var row = new WrapPanel
        {
            Children =
            {
                Labeled("Nom", Text(o.Name, 110, "Nom", (x, v) => x with { Name = v.Trim() })),
                Labeled("Expression", Text(o.Expression, 240, "ex. value", (x, v) => x with { Expression = v }, mono: true)),
                Labeled("Type", Choice(PlotKinds, o.Kind.ToString(), (x, v) => x with { Kind = Enum.Parse<IndicatorPlotKind>(v) }, rebuild: true)),
                Labeled("Panneau", Text(o.Pane, 110, "vide = graphique", (x, v) => x with { Pane = v.Trim() })),
                visible,
                Spaced(swatch),
                Labeled("Couleur", color),
                Labeled("Épaisseur", Number(o.Thickness, 0.5, 8, 0.5, (x, v) => x with { Thickness = v })),
                Labeled("Opacité", Number(o.Opacity, 0, 1, 0.05, (x, v) => x with { Opacity = v })),
                Labeled("Style", Choice(LineStyles, o.LineStyle.ToString(), (x, v) => x with { LineStyle = Enum.Parse<IndicatorLineStyle>(v) })),
                Labeled("Échelle min", NumberBox(o.ScaleMinimum, v => Update(x => x with { ScaleMinimum = v }))),
                Labeled("Échelle max", NumberBox(o.ScaleMaximum, v => Update(x => x with { ScaleMaximum = v }))),
                Labeled("Couleur si", Text(o.ColorCondition, 150, "condition, ex. value < 0", (x, v) => x with { ColorCondition = v }, mono: true)),
                Labeled("Couleur alt.", Text(o.AlternateColor, 90, "#RRGGBB", (x, v) => x with { AlternateColor = v.Trim() })),
                up,
                Spaced(remove)
            }
        };
        if (o.Kind == IndicatorPlotKind.FillBetween)
            row.Children.Insert(2, Labeled("Jusqu'à", Text(o.FillTo, 160, "seconde borne", (x, v) => x with { FillTo = v }, mono: true)));
        return new Border
        {
            Padding = new Thickness(8, 6, 8, 0),
            CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(ChartPalette.Surface),
            Child = row
        };
    }

    // ----- Preview source and trades ----------------------------------------------------------

    private void ReloadSource()
    {
        IndicatorPreviewSource? source;
        try { source = _sourceProvider(); }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            source = null;
            _sourceLabel.Text = "Source indisponible : " + exception.Message;
        }
        bool datasetChanged = !string.Equals(source?.DatasetDirectory, _source?.DatasetDirectory, StringComparison.OrdinalIgnoreCase);
        _source = source;
        if (datasetChanged)
        {
            _tradeFiles.Clear();
            UpdateSymbols();
        }
        Chart.SetCandles(source?.Candles ?? []);
        _sourceLabel.Text = source == null ? "Aucune bougie dans le graphique principal" : $"{source.Label} · {source.Candles.Count:N0} bougies";
        bool tradesSupported = source?.DatasetDirectory != null && TradeTapeCache.IsSupported(source.SourceSchema);
        _loadTrades.IsEnabled = tradesSupported;
        _tradeStatus.Text = tradesSupported
            ? _tradeFiles.Count > 0 ? $"{_tradeFiles.Count} jour(s) de trades chargés." : "Trades extraits des fichiers " + source!.SourceSchema!.ToUpperInvariant() + " du dataset (mis en cache)."
            : "Pas de source de trades (trades, MBO ou MBP-10) pour ce dataset : les données transactionnelles seront invalides.";
    }

    /// <summary>Source files of the trades for the shown candles: the last <c>days</c> UTC days that have candles.</summary>
    internal IReadOnlyList<string> TradeFilesToLoad()
    {
        if (_source is not { DatasetDirectory: { } directory, SourceSchema: { } schema } || _source.Candles.Count == 0) return [];
        var candleDays = _source.Candles.Select(c => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(c.TimestampNs / 1_000_000).UtcDateTime))
            .Distinct().OrderBy(d => d).ToArray();
        var wanted = candleDays.TakeLast((int)(_tradeDays.Value ?? 2)).ToHashSet();
        return TradeTapeCache.SourceFiles(directory, schema)
            .Where(path => TradeTapeCache.SourceDate(path) is DateOnly date && wanted.Contains(date))
            .ToArray();
    }

    internal async Task LoadTradesAsync()
    {
        if (_source is not { SourceSchema: { } schema }) return;
        var files = TradeFilesToLoad();
        if (files.Count == 0)
        {
            _tradeStatus.Text = "Aucun fichier " + schema.ToUpperInvariant() + " ne couvre les bougies affichées.";
            return;
        }
        _tradeLoading?.Cancel();
        var cancellation = _tradeLoading = new CancellationTokenSource();
        _loadTrades.IsEnabled = false;
        try
        {
            var loaded = new List<(DateOnly, TradeTape)>();
            for (int i = 0; i < files.Count; i++)
            {
                string file = files[i];
                int position = i;
                bool cached = TradeTapeCache.IsCached(file);
                _tradeStatus.Text = $"{(cached ? "Lecture du cache" : "Extraction")} {Path.GetFileName(file)} ({position + 1}/{files.Count})…";
                var tape = await Task.Run(() => TradeTapeCache.Load(file, schema, cancellation.Token, percent =>
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!cancellation.IsCancellationRequested)
                            _tradeStatus.Text = $"{(cached ? "Lecture du cache" : "Extraction des trades")} {Path.GetFileName(file)} ({position + 1}/{files.Count}) · {percent} %";
                    })), cancellation.Token);
                loaded.Add((TradeTapeCache.SourceDate(file)!.Value, tape));
            }
            _tradeFiles.Clear();
            _tradeFiles.AddRange(loaded);
            UpdateSymbols();
            _tradeStatus.Text = $"{_tradeFiles.Count} jour(s) de trades chargés · {_tradeFiles.Sum(t => (long)t.Tape.Count):N0} transactions.";
            ScheduleRecompute();
        }
        catch (OperationCanceledException)
        {
            _tradeStatus.Text = "Chargement des trades annulé.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            _tradeStatus.Text = "Lecture des trades impossible : " + exception.Message;
        }
        finally
        {
            _loadTrades.IsEnabled = true;
        }
    }

    private void UpdateSymbols()
    {
        _loading = true;
        try
        {
            var symbols = _tradeFiles.SelectMany(t => t.Tape.SymbolVolumes())
                .Where(s => !s.Symbol.Contains('-'))
                .GroupBy(s => s.Symbol)
                .OrderByDescending(g => g.Sum(s => (double)s.Volume))
                .Select(g => g.Key);
            string? selected = _symbol.SelectedItem as string;
            var items = new[] { FrontContract }.Concat(symbols).ToArray();
            _symbol.ItemsSource = items;
            _symbol.SelectedItem = items.Contains(selected) ? selected : FrontContract;
        }
        finally
        {
            _loading = false;
        }
    }

    // Trades of the chosen instrument: the most traded outright of each day by default (front contract).
    private TradeTape? SelectedTrades()
    {
        if (_tradeFiles.Count == 0) return null;
        string? symbol = _symbol.SelectedItem as string;
        return TradeTape.Concat(_tradeFiles.Select(file =>
        {
            string? chosen = symbol == null || symbol == FrontContract ? file.Tape.MostTradedOutright() : symbol;
            return chosen == null ? TradeTape.Empty : file.Tape.Select(chosen);
        }));
    }

    // ----- Evaluation -------------------------------------------------------------------------

    /// <summary>
    /// Compiles the draft and evaluates it on the preview candles. An invalid draft keeps the last valid result
    /// on the chart (marked as not up to date). <paramref name="synchronous"/> is used by tests.
    /// </summary>
    internal void Recompute(bool synchronous)
    {
        _debounce.Stop();
        var draft = BuildDraft();
        IndicatorProgram program;
        try
        {
            program = _library.Compile(draft);
        }
        catch (IndicatorCompileException exception)
        {
            var span = exception.Location == "script" ? new PatternExpressionDiagnostic(exception.Message, exception.Start, exception.Length) : null;
            Editor.ShowValidation(false, IndicatorPresetLibrary.Describe(exception), "", span);
            Chart.IsStale = Chart.Result != null;
            _program = null;
            return;
        }
        _program = program;
        Editor.ShowValidation(true, null, $"Formule valide · {program.NodeCount} nœud(s) de calcul", null);
        var source = _source;
        if (source == null || source.Candles.Count == 0)
        {
            Chart.SetResult(null);
            _warnings.Text = "";
            return;
        }
        var trades = program.ReadsTrades ? SelectedTrades() : null;
        var candles = source.Candles;
        if (trades != null)
        {
            // Only the days whose trades are loaded: elsewhere the trade data would be wrong, not missing.
            long from = _tradeFiles.Min(f => DayStart(f.Date)), to = _tradeFiles.Max(f => DayStart(f.Date)) + 86_400_000_000_000L;
            candles = candles.Where(c => c.TimestampNs >= from && c.TimestampNs < to).ToArray();
        }
        _evaluation?.Cancel();
        var cancellation = _evaluation = new CancellationTokenSource();
        int version = ++_evaluationVersion;
        IndicatorResult Evaluate() => IndicatorRuntime.Run(program, IndicatorSessionCalendar.CmeEquityFutures, candles, trades,
            source.CandleDurationNs, cancellation.Token);
        if (synchronous)
        {
            ShowResult(Evaluate(), candles);
            return;
        }
        Task.Run(Evaluate, cancellation.Token).ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully)
                Dispatcher.UIThread.Post(() =>
                {
                    if (version == _evaluationVersion) ShowResult(task.Result, candles);
                });
        }, TaskScheduler.Default);
    }

    private static long DayStart(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000;

    private void ShowResult(IndicatorResult result, IReadOnlyList<IndicatorCandle> candles)
    {
        if (!ReferenceEquals(candles, Chart.Candles)) Chart.SetCandles(candles);
        Chart.SetResult(result);
        var notes = new List<string>(result.Warnings);
        if (_program is { ReadsTrades: true } && result.TradesAvailable)
            notes.Insert(0, $"{result.TradeCount:N0} transactions · volume {result.TradeVolume:N0}");
        _warnings.Text = string.Join("  ·  ", notes);
        _warnings.Classes.Set("popup-error", result.Warnings.Count > 0);
        _warnings.Classes.Set("popup-hint", result.Warnings.Count == 0);
    }
}
