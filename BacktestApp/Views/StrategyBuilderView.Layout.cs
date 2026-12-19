using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using BacktestApp.Controls;
using BacktestApp.Strategy;
using LucideAvalonia;
using LucideAvalonia.Enum;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BacktestApp.Views;

/// <summary>
/// Shell of the Strategy Builder: one compact top bar (strategy selector, Graphique / Manuel switch,
/// undo, redo, run menu, save, anomalies, « ⋯ »), a workspace showing either the scenario chart or the
/// step cards, a temporary side panel for the editors, a retractable journal and a one-line status bar.
/// Every command keeps the handler it had before; only where it is shown changes. Both modes show the
/// same <see cref="StrategyDocument"/>, the same selection and the same undo history.
/// </summary>
internal sealed partial class StrategyBuilderView
{
    // ───────────── shell controls ─────────────

    private readonly Border _topBar = new() { Name = "StrategyTopBar" };
    private readonly Grid _topBarContent = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(6, 0, 4, 0) };
    private readonly TextBlock _message = new() { Name = "StrategyMessage" };
    private readonly Button _graphButton = new() { Name = "GraphModeButton" };
    private readonly Button _manualButton = new() { Name = "ManualModeButton" };
    private readonly Grid _workspace = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,0") };
    private readonly Grid _center = new() { RowDefinitions = new RowDefinitions("*,Auto,0") };
    private readonly ScrollViewer _manualView = new() { Name = "ManualView", HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private Control _graphView = null!;

    // Editors: temporary side panel.
    private readonly Border _editorPanel = new() { Name = "EditorPanel", BorderThickness = new Thickness(1, 0, 0, 0), IsVisible = false };
    private readonly GridSplitter _editorSplitter = new() { Width = 4, ResizeDirection = GridResizeDirection.Columns, IsVisible = false, Background = Brushes.Transparent };
    private readonly TextBlock _editorTitle = new() { Name = "EditorTitle", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _editorBody = new() { Name = "EditorBody", Spacing = 8, Margin = new Thickness(12, 10, 12, 16) };
    private Action? _editorCancel;
    private double _editorWidth = 440;

    // Journal: retractable bottom panel.
    private readonly Border _journalPanel = new() { Name = "JournalPanel", BorderThickness = new Thickness(0, 1, 0, 0), IsVisible = false };
    private readonly GridSplitter _journalSplitter = new() { Height = 4, ResizeDirection = GridResizeDirection.Rows, IsVisible = false, Background = Brushes.Transparent };
    private readonly Decorator _journalHost = new() { Name = "JournalHost" };
    private double _journalHeight = 280;

    // Top bar menus and indicators.
    private MenuButton _picker = null!;
    private readonly TextBlock _selectorName = new() { Name = "StrategySelectorName", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _selectorKind = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _dirtyMark = new() { Name = "DirtyIndicator", Text = "●", FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private readonly TextBox _search = new() { Name = "StrategySearchInput", Watermark = "Rechercher une stratégie…", Margin = new Thickness(4, 2, 4, 4) };
    private readonly TextBlock _pickerHint = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(8, 2), IsVisible = false, MaxWidth = 320 };
    private readonly TextBlock _guardText = new() { Name = "UnsavedGuardText", TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(8, 4), MaxWidth = 320 };
    private readonly StackPanel _guard = new() { Name = "UnsavedGuard", IsVisible = false };
    private Action? _pendingPick;
    private readonly Popup _properties = new() { Name = "StrategyPropertiesPopup", IsLightDismissEnabled = true, Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 4 };
    private MenuButton _runMenu = null!;
    private readonly Decorator _runHost = new() { Name = "RunHost" };
    private readonly StackPanel _runIndicator = new() { Name = "RunIndicator", Orientation = Orientation.Horizontal, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _runIndicatorText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
    private MenuButton _anomalies = null!;
    private readonly StackPanel _anomalyList = new() { Name = "AnomalyList", Spacing = 2, MaxWidth = 460 };
    private MenuButton _more = null!;

    /// <summary>Commands of the top bar; the window moves them into its title bar (one bar only).</summary>
    internal Control TopBar => _topBarContent;

    internal bool IsGraphMode { get; private set; } = true;

    internal bool IsEditorOpen => _editorPanel.IsVisible;

    internal bool IsJournalOpen => _journalPanel.IsVisible;

    internal int AnomalyCount { get; private set; }

    /// <summary>Last message shown in the status bar (strategy or scenario).</summary>
    internal string Message => _message.Text ?? "";

    /// <summary>The window takes the commands into its title bar.</summary>
    internal Control DetachTopBar()
    {
        CloseMenus();
        _topBar.Child = null;
        _topBar.IsVisible = false;
        return _topBarContent;
    }

    /// <summary>The commands come back to the view (window closed).</summary>
    internal void AttachTopBar()
    {
        CloseMenus();
        if (_topBarContent.Parent is ContentPresenter presenter) presenter.Content = null;
        _topBar.Child = _topBarContent;
        _topBar.IsVisible = true;
    }

    /// <summary>Closes every open panel of the bar and of the toolbar (window closing, mode change).</summary>
    internal void CloseMenus()
    {
        foreach (var menu in _topBarContent.GetLogicalDescendants().OfType<MenuButton>()
                     .Concat(_graphView?.GetLogicalDescendants().OfType<MenuButton>() ?? []))
            menu.IsOpen = false;
        _properties.IsOpen = false;
    }

    // ───────────── building ─────────────

    private void BuildShell()
    {
        _topBar.Classes.Add("sb-topbar");
        _topBar.Child = _topBarContent;
        BuildTopBar();

        _graphView = ScenarioPanel();
        _manualView.Content = _body;
        _body.MaxWidth = 980;
        _body.HorizontalAlignment = HorizontalAlignment.Stretch;
        _manualView.IsVisible = false;

        // Workspace: the chart or the cards, then the editor panel on the right when an editor is open.
        var modes = new Panel { Children = { _graphView, _manualView } };
        _center.Children.Add(modes);
        Grid.SetRow(_journalSplitter, 1);
        Grid.SetRow(_journalPanel, 2);
        _journalSplitter.HorizontalAlignment = HorizontalAlignment.Stretch;
        _center.Children.Add(_journalSplitter);
        _center.Children.Add(_journalPanel);
        _journalPanel.Classes.Add("sb-panel");
        _journalPanel.Child = new DockPanel
        {
            Children =
            {
                PanelHeader("Journal et statistiques", () => ShowJournal(false), "CloseJournalButton"),
                new ScrollViewer { Content = new Border { Padding = new Thickness(12, 8), Child = _journalHost } }
            }
        };

        _workspace.Children.Add(_center);
        Grid.SetColumn(_editorSplitter, 1);
        Grid.SetColumn(_editorPanel, 2);
        _editorSplitter.VerticalAlignment = VerticalAlignment.Stretch;
        _workspace.Children.Add(_editorSplitter);
        _workspace.Children.Add(_editorPanel);
        _editorPanel.Classes.Add("sb-panel");
        _editorPanel.Child = new DockPanel
        {
            Children =
            {
                PanelHeader(_editorTitle, () => _editorCancel?.Invoke(), "CloseEditorButton"),
                new ScrollViewer { Content = _editorBody, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
            }
        };

        // Status bar: the last message; the strategy and scenario messages are kept as before.
        _message.Classes.Add("sb-status");
        _status.IsVisible = false;
        _scenarioStatus.IsVisible = false;
        var statusBar = new Border { Child = new Panel { Children = { _message, _status, _scenarioStatus } } };
        statusBar.Classes.Add("sb-statusbar");

        DockPanel.SetDock(_topBar, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(statusBar, Avalonia.Controls.Dock.Bottom);
        var question = QuestionPanel();
        DockPanel.SetDock(question, Avalonia.Controls.Dock.Top);
        Content = new DockPanel { Children = { _topBar, question, statusBar, _workspace } };
        RefreshModeButtons();

        AddHandler(KeyDownEvent, ShellKeyDown);
    }

    private void BuildTopBar()
    {
        // Left: strategy selector, then the mode switch.
        var selectorContent = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        selectorContent.Children.Add(_selectorName);
        Grid.SetColumn(_selectorKind, 1);
        Grid.SetColumn(_dirtyMark, 2);
        _dirtyMark[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("Color.Accent");
        _selectorKind[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("Color.Text.Secondary");
        ToolTip.SetTip(_dirtyMark, "Modifications non enregistrées");
        var chevron = Icon(LucideIconNames.ChevronDown, 13);
        chevron.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(chevron, 3);
        selectorContent.Children.Add(_selectorKind);
        selectorContent.Children.Add(_dirtyMark);
        selectorContent.Children.Add(chevron);
        _picker = new MenuButton("Stratégies : rechercher, ouvrir, créer, dupliquer, supprimer", selectorContent, PickerPanel(),
            name: "StrategySelectorButton");
        _picker.Trigger.Classes.Add("sb-selector");
        _picker.Opened += () =>
        {
            _pickerHint.IsVisible = false;
            CancelPick();
            Dispatcher.UIThread.Post(() => _search.Focus());
        };
        _properties.PlacementTarget = _picker.Trigger;
        _properties.Child = PropertiesPanel();

        foreach (var (button, graph, icon, label, tip) in new[]
                 {
                     (_graphButton, true, LucideIconNames.ChartCandlestick, "Graphique", "Mode graphique : construire sur le graphique scénario"),
                     (_manualButton, false, LucideIconNames.List, "Manuel", "Mode manuel : étapes sous forme de liste")
                 })
        {
            button.Classes.Add("sb-segment");
            var lucide = Icon(icon, 13);
            lucide[!Lucide.StrokeBrushProperty] = button[!ForegroundProperty];
            button.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { lucide, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } } };
            ToolTip.SetTip(button, tip);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => SetMode(graph);
        }
        var segments = new Border { Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _graphButton, _manualButton } } };
        segments.Classes.Add("sb-segments");
        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { new Panel { Children = { _picker, _properties } }, Separator(), segments }
        };

        // Right: history, run, save, anomalies, more.
        _undo = IconButton("Annuler (Ctrl+Z)", LucideIconNames.Undo2, Undo, "ScenarioUndoButton");
        _redo = IconButton("Rétablir (Ctrl+Y)", LucideIconNames.Redo2, Redo, "ScenarioRedoButton");
        _undo.Classes.Add("sb-icon");
        _redo.Classes.Add("sb-icon");
        _runMenu = new MenuButton("Exécution : simuler, Replay, backtest rapide", Icon(LucideIconNames.Play, 15), RunPanel(), PlacementMode.BottomEdgeAlignedRight, "RunMenuButton");
        Style(_runMenu.Trigger, "sb-icon");
        _runMenu.Opened += () => RefreshRun();
        var stop = IconButton("Arrêter l'exécution", LucideIconNames.CircleStop, StopRun, "RunIndicatorStopButton");
        stop.Classes.Add("sb-icon");
        _runIndicatorText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("Color.Accent");
        _runIndicator.Children.Add(_runIndicatorText);
        _runIndicator.Children.Add(stop);
        _save.Classes.Add("sb-icon");
        _anomalies = new MenuButton("Anomalies", new TextBlock(), new ScrollViewer { MaxHeight = 420, Content = _anomalyList },
            PlacementMode.BottomEdgeAlignedRight, "AnomalyButton");
        Style(_anomalies.Trigger, "sb-icon");
        _more = new MenuButton("Plus de commandes", Icon(LucideIconNames.Ellipsis, 15), MorePanel(), PlacementMode.BottomEdgeAlignedRight, "MoreMenuButton");
        Style(_more.Trigger, "sb-icon");
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
            Children = { _runIndicator, _undo, _redo, Separator(), _runMenu, _save, _anomalies, Separator(), _more }
        };
        Grid.SetColumn(right, 2);
        _topBarContent.Children.Add(left);
        _topBarContent.Children.Add(right);
    }

    private static void Style(Button button, string style)
    {
        button.Classes.Add(style);
        if (button.Content is Lucide lucide) lucide[!Lucide.StrokeBrushProperty] = button[!ForegroundProperty];
    }

    private static Border Separator()
    {
        var border = new Border();
        border.Classes.Add("sb-separator");
        return border;
    }

    private static Border MenuSeparator()
    {
        var border = new Border();
        border.Classes.Add("menu-separator");
        return border;
    }

    private static TextBlock MenuTitle(string text)
    {
        var block = new TextBlock { Text = text };
        block.Classes.Add("menu-title");
        return block;
    }

    /// <summary>An entry of a menu panel; it closes the panel when clicked unless <paramref name="closes"/> is false.</summary>
    private static Button MenuItem(string label, Action click, string? name = null, bool closes = true)
    {
        var button = AsItem(ButtonFor(label, click, name));
        if (!closes) button.Classes.Add(MenuButton.KeepOpenClass);
        return button;
    }

    private static Lucide Icon(LucideIconNames icon, double size) => new()
    {
        Icon = icon, Width = size, Height = size, StrokeThickness = 1.6, StrokeBrush = new SolidColorBrush(ChartPalette.Text)
    };

    private Control PanelHeader(object title, Action close, string closeName)
    {
        var text = title as Control ?? new TextBlock { Text = (string)title, VerticalAlignment = VerticalAlignment.Center };
        if (text is TextBlock block)
        {
            block.FontWeight = FontWeight.SemiBold;
            block.FontSize = 11;
        }
        var closeButton = IconButton("Fermer", LucideIconNames.X, close, closeName);
        closeButton.Classes.Add("sb-icon");
        Grid.SetColumn(closeButton, 1);
        var header = new Border { Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { text, closeButton } } };
        header.Classes.Add("sb-panel-header");
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        return header;
    }

    // ───────────── strategy selector and properties ─────────────

    private Control PickerPanel()
    {
        _list.MaxHeight = 380;
        _list.MinHeight = 0;
        _list.Width = 320;
        _list.Background = Brushes.Transparent;
        _search.TextChanged += (_, _) => RefreshList();
        AsItem(_duplicate);
        // A first click asks for confirmation: the panel stays open for the second one.
        AsItem(_delete).Classes.AddRange(["danger", MenuButton.KeepOpenClass]);
        _pickerHint.Classes.Add("popup-error");
        var properties = MenuItem("Propriétés…", OpenProperties, "StrategyPropertiesButton");
        _guardText.Classes.Add("popup-error");
        _guard.Children.Add(_guardText);
        _guard.Children.Add(MenuItem("Enregistrer puis continuer", () => ResolvePick(save: true), "GuardSaveButton", closes: false));
        _guard.Children.Add(MenuItem("Abandonner les modifications et continuer", () => ResolvePick(save: false), "GuardDiscardButton", closes: false));
        _guard.Children.Add(MenuItem("Annuler", CancelPick, "GuardCancelButton", closes: false));
        _guard.Children.Add(MenuSeparator());
        return new StackPanel
        {
            Children =
            {
                _search, _pickerHint, _guard, _list, MenuSeparator(),
                MenuItem("Nouvelle construction", () => GuardUnsaved("commencer une construction", () => { NewConstruction(); _picker.IsOpen = false; }),
                    "NewConstructionButton", closes: false),
                _duplicate, properties, MenuSeparator(), _delete
            }
        };
    }

    /// <summary>
    /// Runs a selector command that replaces the current strategy. Unsaved changes are never lost silently, and the
    /// command is not refused silently either: the selector stays open and asks to save, discard or cancel.
    /// </summary>
    private void GuardUnsaved(string action, Action proceed)
    {
        _pickerHint.IsVisible = false;
        if (Busy())
        {
            _pickerHint.Text = _status.Text;
            _pickerHint.IsVisible = true;
            return;
        }
        if (!_dirty)
        {
            CancelPick();
            proceed();
            return;
        }
        _pendingPick = proceed;
        SetStatus($"Enregistrez ou annulez les modifications avant de {action}.");
        _guardText.Text = $"« {_current?.Name} » a des modifications non enregistrées. Pour {action} :";
        _guard.IsVisible = true;
    }

    private void ResolvePick(bool save)
    {
        if (_pendingPick is not { } proceed) return;
        if (save)
        {
            Save();
            if (_dirty) return;                                   // Not saved: the reason is in the status, the choice stays.
        }
        else
        {
            _dirty = false;
            _step = null;
        }
        CancelPick();
        proceed();
    }

    private void CancelPick()
    {
        _pendingPick = null;
        _guard.IsVisible = false;
    }

    private static Button AsItem(Button button)
    {
        button.Margin = new Thickness(0);
        button.Classes.Add(MenuButton.ItemClass);
        return button;
    }

    private Control PropertiesPanel()
    {
        _name.MinWidth = 320;
        _description.MinWidth = 320;
        _description.AcceptsReturn = true;
        _description.TextWrapping = TextWrapping.Wrap;
        _description.Height = 72;
        var close = ButtonFor("Fermer", () => _properties.IsOpen = false, "CloseStrategyPropertiesButton");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        var surface = new Border
        {
            Child = new StackPanel
            {
                Spacing = 6, Width = 340,
                Children = { MenuTitle("PROPRIÉTÉS"), Muted("Nom"), _name, Muted("Description"), _description, close }
            }
        };
        surface.Classes.Add("menu-surface");
        surface.Padding = new Thickness(10);
        return surface;
    }

    internal void OpenProperties()
    {
        if (_current == null) { SetStatus("Aucune construction : créez-en une depuis le sélecteur."); return; }
        _picker.IsOpen = false;
        _more.IsOpen = false;
        if (TopLevel.GetTopLevel(_picker.Trigger) != null) _properties.IsOpen = true;
    }

    /// <summary>Selector text: name, kind, unsaved marker.</summary>
    private void RefreshSelector()
    {
        _selectorName.Text = _current?.Name is { Length: > 0 } name ? name : _current == null ? "Aucune construction" : "(sans nom)";
        bool saved = _current != null && _saved.Any(s => s.Id == _current.Id);
        _selectorKind.Text = _current == null || saved ? "" : "non enregistrée";
        _dirtyMark.IsVisible = _dirty;
        ToolTip.SetTip(_picker.Trigger, _current == null ? "Constructions : ouvrir ou créer"
            : $"{_current.Name}{(_dirty ? " · modifications non enregistrées" : "")}");
    }

    // ───────────── modes ─────────────

    /// <summary>Graphique shows the scenario chart, Manuel the step cards; the strategy, selection and history are shared.</summary>
    internal void SetMode(bool graph)
    {
        if (IsGraphMode == graph) return;
        CloseDrawingPanel();
        CancelReferencePick();
        CloseMenus();
        IsGraphMode = graph;
        _graphView.IsVisible = graph;
        _manualView.IsVisible = !graph;
        RefreshModeButtons();
        if (!graph && _selectedStep is Guid id) Dispatcher.UIThread.Post(() => SelectStep(id, true), DispatcherPriority.Loaded);
    }

    private void RefreshModeButtons()
    {
        _graphButton.Classes.Set("active", IsGraphMode);
        _manualButton.Classes.Set("active", !IsGraphMode);
    }

    /// <summary>« Voir sur le graphique » from a card: graph mode, the step selected and framed.</summary>
    private void ShowStepOnChart(Guid stepId)
    {
        SelectStep(stepId, true);
        SetMode(true);
        UpdateLayout();
        _chart.FitStep(stepId);
        if (Selection(stepId) is { } summary) SetScenarioStatus(summary);
    }

    // ───────────── editor panel ─────────────

    /// <summary>Opens the side panel for an editor; <paramref name="cancel"/> is what its « × » does.</summary>
    private StackPanel OpenEditor(string title, Action cancel)
    {
        CloseDrawingPanel();
        CloseMenus();
        _editorTitle.Text = title;
        _editorCancel = cancel;
        _editorBody.Children.Clear();
        _save.IsEnabled = true;                                   // Saving applies the edit first.
        if (!_editorPanel.IsVisible)
        {
            _editorPanel.IsVisible = _editorSplitter.IsVisible = true;
            _workspace.ColumnDefinitions[2].Width = new GridLength(_editorWidth);
            _workspace.ColumnDefinitions[2].MinWidth = 320;
        }
        return _editorBody;
    }

    /// <summary>Closes the side panel: the workspace takes the whole width again.</summary>
    private void CloseEditorPanel()
    {
        if (!_editorPanel.IsVisible) return;
        _editorWidth = Math.Max(320, _workspace.ColumnDefinitions[2].ActualWidth > 0 ? _workspace.ColumnDefinitions[2].ActualWidth : _editorWidth);
        _editorPanel.IsVisible = _editorSplitter.IsVisible = false;
        _workspace.ColumnDefinitions[2].MinWidth = 0;
        _workspace.ColumnDefinitions[2].Width = new GridLength(0);
        _editorBody.Children.Clear();
        _editorCancel = null;
    }

    // ───────────── journal panel ─────────────

    /// <summary>Shows or hides the journal under the workspace; closed, the workspace takes its height back.</summary>
    internal void ShowJournal(bool show)
    {
        CloseMenus();
        if (show == _journalPanel.IsVisible) return;
        if (!show) _journalHeight = Math.Max(140, _center.RowDefinitions[2].ActualHeight > 0 ? _center.RowDefinitions[2].ActualHeight : _journalHeight);
        _journalPanel.IsVisible = _journalSplitter.IsVisible = show;
        _center.RowDefinitions[2].Height = new GridLength(show ? _journalHeight : 0);
        _center.RowDefinitions[2].MinHeight = show ? 120 : 0;
        if (show) RefreshJournalHost();
    }

    private void RefreshJournalHost()
    {
        _journal = null;
        _journalHost.Child = JournalCard() ?? Muted("Aucun résultat : exécutez la stratégie sur le Replay ou lancez un backtest rapide (menu ▷).");
    }

    // ───────────── run menu and indicator ─────────────

    private Control RunPanel() => new StackPanel
    {
        Width = 340,
        Children =
        {
            MenuTitle("SCÉNARIO"),
            AsItem(ButtonFor("Simuler sur le scénario", Simulate, "ScenarioSimulateButton")),
            AsItem(ButtonFor("Revenir en mode construction", () => { _simulated = false; RefreshScenario(); }, "ScenarioConstructionButton")),
            MenuSeparator(),
            MenuTitle("DONNÉES DU GRAPHIQUE PRINCIPAL"),
            _runHost,
            MenuSeparator(),
            AsItem(ButtonFor("Journal et statistiques", () => ShowJournal(!IsJournalOpen), "RunJournalButton"))
        }
    };

    /// <summary>Discreet state of a run in the top bar, with its stop command.</summary>
    private void RefreshRunIndicator()
    {
        bool replay = Session != null, fast = IsFastRunning;
        _runIndicator.IsVisible = replay || fast;
        if (!_runIndicator.IsVisible) return;
        _runIndicatorText.Text = replay ? $"● Replay · {Session!.Runner.Attempts.Count} tentative(s)" : "● Backtest rapide…";
        ToolTip.SetTip(_runIndicator, replay ? RunSummary() : "Backtest rapide en cours");
        _runIndicator.Children[^1].IsVisible = replay;
    }

    // ───────────── anomalies ─────────────

    /// <summary>Count in the top bar; the list (with « Localiser ») opens from it. Nothing is corrected.</summary>
    private void RefreshAnomalies(IReadOnlyList<StrategyDiagnostic> diagnostics)
    {
        AnomalyCount = diagnostics.Count;
        var trigger = _anomalies.Trigger;
        trigger.IsVisible = _current != null;
        trigger.Classes.Set("warning", diagnostics.Count > 0);
        var icon = Icon(diagnostics.Count > 0 ? LucideIconNames.TriangleAlert : LucideIconNames.CircleCheck, 15);
        icon[!Lucide.StrokeBrushProperty] = trigger[!ForegroundProperty];
        trigger.Content = diagnostics.Count == 0 ? icon
            : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { icon, new TextBlock { Text = diagnostics.Count.ToString(), VerticalAlignment = VerticalAlignment.Center } } };
        string tip = diagnostics.Count == 0 ? "Aucune anomalie : la stratégie peut être exécutée."
            : $"{diagnostics.Count} anomalie(s) : la stratégie ne pourra pas être exécutée en l'état.";
        ToolTip.SetTip(trigger, tip);
        AutomationProperties.SetName(trigger, tip);

        _anomalyList.Children.Clear();
        _anomalyList.Children.Add(MenuTitle(diagnostics.Count == 0 ? "AUCUNE ANOMALIE" : $"{diagnostics.Count} ANOMALIE(S)"));
        if (diagnostics.Count == 0) _anomalyList.Children.Add(new Border { Padding = new Thickness(8, 2), Child = Muted(tip) });
        foreach (var diagnostic in diagnostics)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 2, 2, 2) };
            row.Children.Add(Problem(diagnostic.Message));
            if (diagnostic.StepId is Guid stepId)
            {
                var locate = MenuItem("Localiser", () => LocateStep(stepId));
                locate.Width = 80;
                Grid.SetColumn(locate, 1);
                row.Children.Add(locate);
            }
            _anomalyList.Children.Add(row);
        }
        if (_invalidPatterns > 0)
            _anomalyList.Children.Add(new Border { Padding = new Thickness(8, 2), Child = Muted($"{_invalidPatterns} pattern(s) enregistré(s) illisible(s) ignoré(s).") });
    }

    /// <summary>The step of an anomaly: framed on the chart, or its card opened in the list.</summary>
    private void LocateStep(Guid stepId)
    {
        if (IsGraphMode) ShowStepOnChart(stepId);
        else
        {
            _expandedSteps.Add(stepId);
            ShowFlow();
            SelectStep(stepId, true);
        }
    }

    // ───────────── « ⋯ » menu ─────────────

    private Control MorePanel()
    {
        foreach (var button in new[] { _publishStrategy, _addIndicator, _revert }) AsItem(button);
        _revert.Classes.Add("danger");
        return new StackPanel
        {
            Width = 300,
            Children =
            {
                AsItem(ButtonFor("Propriétés de la construction…", OpenProperties, "MorePropertiesButton")),
                AsItem(ButtonFor("Journal et statistiques", () => ShowJournal(!IsJournalOpen), "JournalToggleButton")),
                AsItem(ButtonFor("Anomalies…", () => Dispatcher.UIThread.Post(() => _anomalies.IsOpen = true), "MoreAnomaliesButton")),
                AsItem(ButtonFor("Paramètres d'affichage…", OpenDisplaySettings, "MoreDisplayButton")),
                MenuSeparator(),
                MenuTitle("PRESETS"),
                _publishStrategy, _addIndicator,
                MenuSeparator(),
                _revert
            }
        };
    }

    // ───────────── status and keyboard ─────────────

    private void ShowMessage(string text)
    {
        _message.Text = text;
        ToolTip.SetTip(_message, string.IsNullOrEmpty(text) ? null : text);
    }

    private void ShellKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        bool control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (control && e.Key == Key.S) { Save(); e.Handled = true; }
        else if (control && e.Key == Key.Z) { Undo(); e.Handled = true; }
        else if (control && e.Key == Key.Y) { Redo(); e.Handled = true; }
        else if (e.Key == Key.Escape && _drawingPanel.IsVisible) { CloseDrawingPanel(); e.Handled = true; }
        else if (e.Key == Key.Escape && CancelReferencePick()) e.Handled = true;
        else if (e.Key == Key.Escape && _editorCancel is { } cancel) { cancel(); e.Handled = true; }
        else if (e.Key == Key.Escape && IsGraphMode && (_selectTool.IsChecked == true || !_selection.IsEmpty || _creationPanel.IsVisible))
        {
            ExitSelection();
            e.Handled = true;
        }
    }
}
