using Avalonia.Controls;
using Avalonia.Interactivity;
using BacktestApp.Controls;
using BacktestApp.Indicators;
using MarketData.Core.PriceAction;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BacktestApp.Views;

internal sealed partial class PriceActionManagerWindow : Window
{
    private const string NamedMathematicalPresetId = "preset.numeric.named";
    private const string NamedBooleanFilterId = "preset.boolean.named";
    private readonly PriceActionConfigurationStore _store;
    private readonly IReadOnlyList<PriceActionCatalogEntry> _catalog;
    private readonly Dictionary<string, ParameterEditor> _parameterEditors =
        new(StringComparer.Ordinal);
    private PriceActionCatalogEntry? _selectedEntry;
    private readonly Func<PriceActionWorkspacePreview>? _previewProvider;
    private readonly PriceActionWorkspacePersistence? _persistence;
    private static readonly JsonSerializerOptions StructuredJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    internal PriceActionManagerWindow(
        PriceActionConfigurationStore store,
        Func<PriceActionWorkspacePreview>? previewProvider = null,
        PriceActionWorkspacePersistence? persistence = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _previewProvider = previewProvider;
        _persistence = persistence;
        _catalog = PriceActionWorkspaceCatalog.CreateDefault();
        InitializeComponent();
        DisplayKindCombo.ItemsSource = Enum.GetValues<IndicatorDisplayKind>();
        DisplayStyleCombo.ItemsSource = Enum.GetValues<IndicatorLineStyle>();
        DisplayPositionCombo.ItemsSource = Enum.GetValues<IndicatorLabelPosition>();
        CommonMathPresetTemplateCombo.ItemsSource = Enum.GetValues<CommonMathematicalPreset>();
        CommonMathPresetTemplateCombo.SelectedIndex = 0;
        CategoryFilter.ItemsSource = new[] { "All" }
            .Concat(Enum.GetValues<PriceActionCatalogFamily>().Select(FamilyLabel))
            .ToArray();
        CategoryFilter.SelectedIndex = 0;
        _store.Changed += Store_Changed;
        VisualNodeCanvas.Initialize(_store, _catalog);
        VisualNodeCanvas.StatusChanged += SetStatus;
        VisualNodeCanvas.SelectedNodeChanged += VisualNodeCanvas_SelectedNodeChanged;
        Closed += (_, _) =>
        {
            _store.Changed -= Store_Changed;
            VisualNodeCanvas.StatusChanged -= SetStatus;
            VisualNodeCanvas.SelectedNodeChanged -= VisualNodeCanvas_SelectedNodeChanged;
        };
        RefreshCatalog();
        RefreshActiveConfigurations();
        WorkspaceNameBox.Text = _store.DocumentName;
        WorkspaceDescriptionBox.Text = _store.DocumentDescription;
        WorkspaceJsonBox.Text = _store.SavedDocumentJson ?? string.Empty;
        if (_catalog.Count > 0)
        {
            SelectCatalogEntry(_catalog[0]);
        }
    }

    internal IReadOnlyList<PriceActionCatalogEntry> Test_Catalog => _catalog;
    internal IReadOnlyList<PriceActionCatalogEntry> Test_VisibleCatalogEntries =>
        _catalog.Where(item => item.IsVisibleInCatalog).ToArray();
    internal PriceActionConfigurationStore Test_Store => _store;
    internal string Test_ExportJson() => ExportWorkspaceJson();
    internal void Test_ImportJson(string json) => ImportWorkspaceJson(json);
    internal void Test_SelectCatalogEntry(string id) =>
        SelectCatalogEntry(_catalog.Single(item => item.Id == id));
    internal IReadOnlyList<PriceActionCatalogFamily> Test_VisibleCatalogFamilies =>
        CatalogGroupPanel.Children.OfType<TextBlock>()
            .Select(header => Enum.GetValues<PriceActionCatalogFamily>()
                .Single(family => FamilyLabel(family) == header.Text))
            .ToArray();
    internal event Action<SavedPriceActionWorkspace>? WorkspaceSaved;
    internal event Action? WorkspaceReset;

    private void VisualNodeCanvas_SelectedNodeChanged(Guid? id)
    {
        ActiveConfigurationList.SelectedItem = id.HasValue
            ? _store.Items.FirstOrDefault(item => item.Id == id.Value)
            : null;
    }

    private void CatalogSearchBox_TextChanged(object? sender, TextChangedEventArgs e) =>
        RefreshCatalog();

    private void CategoryFilter_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e) => RefreshCatalog();

    private void ActiveConfigurationList_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (ActiveConfigurationList.SelectedItem is not PriceActionWorkspaceConfiguration configuration)
        {
            return;
        }

        PriceActionCatalogEntry entry = _catalog.First(item => item.Id == configuration.CatalogId);
        SelectCatalogEntry(entry, configuration);
    }

    private void AddConfigurationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedEntry is null)
        {
            return;
        }

        try
        {
            PriceActionWorkspaceConfiguration added = _store.Add(
                _selectedEntry,
                ReadParameters(),
                ReadDisplay(),
                CalculationEnabledCheck.IsChecked != false,
                ReadNodeName());
            ActiveConfigurationList.SelectedItem = added;
            SetStatus("Configuration added.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException or InvalidOperationException or JsonException)
        {
            SetStatus(exception.Message);
        }
    }

    private void UpdateConfigurationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_selectedEntry is null ||
            ActiveConfigurationList.SelectedItem is not PriceActionWorkspaceConfiguration selected)
        {
            return;
        }

        try
        {
            VisualNodeCanvas.CaptureUndoSnapshot();
            _store.Update(selected with
            {
                CatalogId = _selectedEntry.Id,
                Name = ReadNodeName(),
                Kind = _selectedEntry.Kind,
                Parameters = ReadParameters(),
                Display = ReadDisplay(),
                CalculationEnabled = CalculationEnabledCheck.IsChecked != false
            });
            SetStatus("Configuration updated.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException or InvalidOperationException or JsonException)
        {
            SetStatus(exception.Message);
        }
    }

    private void RemoveConfigurationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveConfigurationList.SelectedItem is not PriceActionWorkspaceConfiguration selected)
        {
            return;
        }
        try
        {
            if (_store.Remove(selected.Id))
            {
                SetStatus("Configuration removed.");
            }
        }
        catch (InvalidOperationException exception)
        {
            SetStatus(exception.Message);
        }
    }

    private void DuplicateConfigurationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ActiveConfigurationList.SelectedItem is PriceActionWorkspaceConfiguration selected)
        {
            ActiveConfigurationList.SelectedItem = _store.Duplicate(selected.Id);
            SetStatus("Node duplicated.");
        }
    }

    private void ConnectionNodeCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        RefreshPortChoices();

    private void AddConnectionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (SourceNodeCombo.SelectedItem is not NodeChoice source ||
            TargetNodeCombo.SelectedItem is not NodeChoice target ||
            SourceOutputCombo.SelectedItem is not PortChoice output ||
            TargetInputCombo.SelectedItem is not PortChoice input)
        {
            SetStatus("Select a source output and a target input.");
            return;
        }
        try
        {
            _store.AddConnection(
                new PriceActionWorkspaceConnection(source.Id, output.Key, target.Id, input.Key),
                _catalog);
            SetStatus("Typed connection added.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            SetStatus(exception.Message);
        }
    }

    private void RemoveConnectionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ConnectionList.SelectedItem is ConnectionChoice selected &&
            _store.RemoveConnection(selected.Connection))
        {
            SetStatus("Connection removed.");
        }
    }

    private void ValidateWorkspaceButton_Click(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> errors = PriceActionWorkspaceValidator.Validate(
            _store.Items,
            _store.Connections,
            _catalog);
        PriceActionWorkspacePreview? preview = _previewProvider?.Invoke();
        PreviewText.Text = errors.Count == 0
            ? preview is null
                ? $"Valid graph · {_store.Items.Count} node(s) · {_store.Connections.Count} connection(s)."
                : $"Valid graph · {preview.ProcessedCandles} candle(s) · " +
                  $"{preview.PublishedItems} rendered item(s) · {preview.CurrentMatches} current match(es)." +
                  (preview.Error is null ? string.Empty : $" Runtime: {preview.Error}")
            : string.Join(Environment.NewLine, errors);
        SetStatus(errors.Count == 0 ? "Workspace valid." : $"{errors.Count} validation error(s)." );
    }

    private void ExportJsonButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            WorkspaceJsonBox.Text = ExportWorkspaceJson();
            SetStatus("Versioned JSON exported.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
            IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(exception.Message);
        }
    }

    private void ImportJsonButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            ImportWorkspaceJson(WorkspaceJsonBox.Text ?? string.Empty);
            SetStatus("Versioned JSON imported.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
            JsonException or NotSupportedException)
        {
            SetStatus(exception.Message);
        }
    }

    private void SaveWorkspaceButton_Click(object? sender, RoutedEventArgs e)
    {
        SaveWorkspace(asNew: false);
    }

    private void SaveWorkspaceAsNewButton_Click(object? sender, RoutedEventArgs e)
    {
        SaveWorkspace(asNew: true);
    }

    private void SaveWorkspace(bool asNew)
    {
        try
        {
            if (asNew)
            {
                _ = ExportWorkspaceJson();
                _store.SetDocumentMetadata(
                    Guid.NewGuid(),
                    WorkspaceNameBox.Text ?? string.Empty,
                    WorkspaceDescriptionBox.Text ?? string.Empty);
            }
            string json = ExportWorkspaceJson();
            _store.SaveDocument(json);
            SavedPriceActionWorkspace? saved = _persistence?.Save(
                _store.DocumentId,
                _store.DocumentName,
                _store.DocumentDescription,
                json);
            WorkspaceJsonBox.Text = json;
            if (saved is not null)
            {
                WorkspaceSaved?.Invoke(saved);
            }
            SetStatus(_persistence is null
                ? asNew
                    ? "New indicator saved for this application session."
                    : "Workspace saved for this application session."
                : asNew
                    ? "New indicator saved and selected for startup."
                    : "Workspace saved and selected for startup.");
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidOperationException or
            IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(exception.Message);
        }
    }

    private void WorkspaceMetadataBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        string name = WorkspaceNameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return;
        }
        _store.SetDocumentMetadata(
            _store.DocumentId,
            name,
            WorkspaceDescriptionBox.Text ?? string.Empty);
    }

    private void ResetWorkspaceButton_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            _persistence?.ClearStartup();
            _store.Reset();
            WorkspaceNameBox.Text = _store.DocumentName;
            WorkspaceDescriptionBox.Text = _store.DocumentDescription;
            WorkspaceJsonBox.Text = string.Empty;
            PreviewText.Text = string.Empty;
            WorkspaceReset?.Invoke();
            SetStatus("Workspace reset. Saved indicators remain available.");
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SetStatus(exception.Message);
        }
    }

    private void Store_Changed(object? sender, EventArgs e) => RefreshActiveConfigurations();

    private void MathPresetList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (MathPresetList.SelectedItem is not PriceActionWorkspaceConfiguration preset)
        {
            MathPresetSummaryText.Text = "Select a preset to inspect its expression source.";
            return;
        }
        PriceActionWorkspaceConnection? expression = _store.Connections.FirstOrDefault(connection =>
            connection.TargetConfigurationId == preset.Id &&
            connection.TargetInputKey == "expression");
        MathPresetSummaryText.Text = expression is null
            ? "Expression is not connected yet. Open Visual Graph and connect a Number output."
            : $"Expression: {_store.Items.First(item => item.Id == expression.SourceConfigurationId).Name}" +
              $" · {expression.SourceOutputKey}";
    }

    private void NewMathPresetButton_Click(object? sender, RoutedEventArgs e)
    {
        PriceActionCatalogEntry entry = _catalog.Single(item =>
            item.Id == NamedMathematicalPresetId);
        VisualNodeCanvas.CaptureUndoSnapshot();
        PriceActionWorkspaceConfiguration preset = _store.Add(
            entry,
            entry.Parameters.ToDictionary(
                parameter => parameter.Key,
                parameter => parameter.DefaultValue,
                StringComparer.Ordinal),
            entry.DefaultDisplay with { IsVisible = false },
            name: "New mathematical preset");
        MathPresetList.SelectedItem = preset;
        ActiveConfigurationList.SelectedItem = preset;
        LoadEntry(entry, preset);
        StudioCenterTabs.SelectedItem = PropertiesTab;
        SetStatus("Mathematical preset created. Build and connect its expression in Visual Graph.");
    }

    private void AddCommonMathPresetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (CommonMathPresetTemplateCombo.SelectedItem is not CommonMathematicalPreset template)
        {
            return;
        }
        try
        {
            VisualNodeCanvas.CaptureUndoSnapshot();
            PriceActionWorkspaceConfiguration preset =
                PriceActionMathematicalPresetTemplates.Add(_store, _catalog, template);
            MathPresetList.SelectedItem = preset;
            ActiveConfigurationList.SelectedItem = preset;
            StudioCenterTabs.SelectedItem = VisualGraphTab;
            SetStatus($"Editable {template} preset added as a typed calculation graph.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetStatus(exception.Message);
        }
    }

    private void EditMathPresetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (MathPresetList.SelectedItem is not PriceActionWorkspaceConfiguration preset)
        {
            return;
        }
        ActiveConfigurationList.SelectedItem = preset;
        LoadEntry(_catalog.Single(item => item.Id == NamedMathematicalPresetId), preset);
        StudioCenterTabs.SelectedItem = PropertiesTab;
    }

    private void DuplicateMathPresetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (MathPresetList.SelectedItem is not PriceActionWorkspaceConfiguration preset)
        {
            return;
        }
        VisualNodeCanvas.CaptureUndoSnapshot();
        PriceActionWorkspaceConfiguration duplicate = _store.Duplicate(preset.Id);
        MathPresetList.SelectedItem = duplicate;
        ActiveConfigurationList.SelectedItem = duplicate;
        SetStatus($"Mathematical preset duplicated as {duplicate.Name}.");
    }

    private void DeleteMathPresetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (MathPresetList.SelectedItem is not PriceActionWorkspaceConfiguration preset)
        {
            return;
        }
        try
        {
            _store.ValidateRemoval(preset.Id);
            VisualNodeCanvas.CaptureUndoSnapshot();
            _store.Remove(preset.Id);
            SetStatus("Mathematical preset removed.");
        }
        catch (InvalidOperationException exception)
        {
            SetStatus(exception.Message);
        }
    }

    private void FilterList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (FilterList.SelectedItem is not PriceActionWorkspaceConfiguration filter)
        {
            FilterSummaryText.Text = "Select a filter to inspect its condition source.";
            return;
        }
        PriceActionWorkspaceConnection? condition = _store.Connections.FirstOrDefault(connection =>
            connection.TargetConfigurationId == filter.Id &&
            connection.TargetInputKey == "condition");
        FilterSummaryText.Text = condition is null
            ? "Condition is not connected yet. Connect a Boolean output in Visual Graph."
            : $"Condition: {_store.Items.First(item => item.Id == condition.SourceConfigurationId).Name}" +
              $" · {condition.SourceOutputKey}";
    }

    private void NewFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        PriceActionCatalogEntry entry = _catalog.Single(item => item.Id == NamedBooleanFilterId);
        VisualNodeCanvas.CaptureUndoSnapshot();
        PriceActionWorkspaceConfiguration filter = _store.Add(
            entry,
            entry.Parameters.ToDictionary(
                parameter => parameter.Key,
                parameter => parameter.DefaultValue,
                StringComparer.Ordinal),
            entry.DefaultDisplay with { IsVisible = false },
            name: "New boolean filter");
        FilterList.SelectedItem = filter;
        ActiveConfigurationList.SelectedItem = filter;
        LoadEntry(entry, filter);
        StudioCenterTabs.SelectedItem = PropertiesTab;
        SetStatus("Boolean filter created. Build and connect its condition in Visual Graph.");
    }

    private void EditFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (FilterList.SelectedItem is not PriceActionWorkspaceConfiguration filter)
        {
            return;
        }
        ActiveConfigurationList.SelectedItem = filter;
        LoadEntry(_catalog.Single(item => item.Id == NamedBooleanFilterId), filter);
        StudioCenterTabs.SelectedItem = PropertiesTab;
    }

    private void DuplicateFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (FilterList.SelectedItem is not PriceActionWorkspaceConfiguration filter)
        {
            return;
        }
        VisualNodeCanvas.CaptureUndoSnapshot();
        PriceActionWorkspaceConfiguration duplicate = _store.Duplicate(filter.Id);
        FilterList.SelectedItem = duplicate;
        ActiveConfigurationList.SelectedItem = duplicate;
        SetStatus($"Boolean filter duplicated as {duplicate.Name}.");
    }

    private void DeleteFilterButton_Click(object? sender, RoutedEventArgs e)
    {
        if (FilterList.SelectedItem is not PriceActionWorkspaceConfiguration filter)
        {
            return;
        }
        try
        {
            _store.ValidateRemoval(filter.Id);
            VisualNodeCanvas.CaptureUndoSnapshot();
            _store.Remove(filter.Id);
            SetStatus("Boolean filter removed.");
        }
        catch (InvalidOperationException exception)
        {
            SetStatus(exception.Message);
        }
    }

    private void RefreshCatalog()
    {
        string search = CatalogSearchBox.Text?.Trim() ?? string.Empty;
        string familyFilter = CategoryFilter.SelectedItem?.ToString() ?? "All";
        PriceActionCatalogEntry[] visible = _catalog.Where(item =>
                item.IsVisibleInCatalog &&
                (familyFilter == "All" || FamilyLabel(item.Family) == familyFilter) &&
                (search.Length == 0 ||
                 item.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                 item.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                 item.Description.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(item => item.Family)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        CatalogGroupPanel.Children.Clear();
        foreach (IGrouping<PriceActionCatalogFamily, PriceActionCatalogEntry> group in
                 visible.GroupBy(item => item.Family))
        {
            var header = new TextBlock { Text = FamilyLabel(group.Key) };
            header.Classes.Add("catalog-family");
            CatalogGroupPanel.Children.Add(header);
            foreach (PriceActionCatalogEntry entry in group)
            {
                var button = new Button { Content = entry.Name, Tag = entry };
                button.Classes.Add("catalog-entry");
                ToolTip.SetTip(button, entry.Description);
                button.Click += (_, _) => SelectCatalogEntry(entry);
                button.DoubleTapped += (_, _) => AddCatalogEntryToCanvas(entry);
                button.PointerMoved += (_, args) =>
                    VisualNodeCanvas.BeginCatalogDrag(args, entry.Id);
                ToolTip.SetTip(button, $"{entry.Description}\nDouble-click to add it to the visual graph.");
                CatalogGroupPanel.Children.Add(button);
            }
        }
    }

    private void AddCatalogEntryToCanvas(PriceActionCatalogEntry entry)
    {
        try
        {
            PriceActionWorkspaceConfiguration added = _store.Add(
                entry,
                entry.Parameters.ToDictionary(
                    parameter => parameter.Key,
                    parameter => parameter.DefaultValue,
                    StringComparer.Ordinal),
                entry.DefaultDisplay,
                name: entry.Name);
            ActiveConfigurationList.SelectedItem = added;
            StudioCenterTabs.SelectedItem = VisualGraphTab;
            SetStatus($"{entry.Name} added to the visual graph.");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetStatus(exception.Message);
        }
    }

    private void SelectCatalogEntry(
        PriceActionCatalogEntry entry,
        PriceActionWorkspaceConfiguration? configuration = null)
    {
        LoadEntry(entry, configuration);
    }

    private static string FamilyLabel(PriceActionCatalogFamily family) => family switch
    {
        PriceActionCatalogFamily.MarketData => "MARKET DATA & CANDLES",
        PriceActionCatalogFamily.CandleSelection => "CANDLE SELECTION & HISTORY",
        PriceActionCatalogFamily.Mathematics => "MATH & TRANSFORMS",
        PriceActionCatalogFamily.Drawing => "DRAWING & GEOMETRY",
        PriceActionCatalogFamily.Patterns => "PATTERNS",
        PriceActionCatalogFamily.Structure => "MARKET STRUCTURE",
        PriceActionCatalogFamily.Interactions => "INTERACTIONS & SEQUENCES",
        _ => family.ToString().ToUpperInvariant()
    };

    private void RefreshActiveConfigurations()
    {
        Guid? selectedId = (ActiveConfigurationList.SelectedItem as
            PriceActionWorkspaceConfiguration)?.Id;
        ActiveConfigurationList.ItemsSource = _store.Items.ToArray();
        ActiveConfigurationList.SelectedItem = selectedId.HasValue
            ? _store.Items.FirstOrDefault(item => item.Id == selectedId)
            : null;
        RefreshGraphChoices();
        RefreshMathPresetList();
        RefreshFilterList();
    }

    private void RefreshMathPresetList()
    {
        Guid? selectedId = (MathPresetList.SelectedItem as
            PriceActionWorkspaceConfiguration)?.Id;
        PriceActionWorkspaceConfiguration[] presets = _store.Items
            .Where(item => item.CatalogId == NamedMathematicalPresetId)
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        MathPresetList.ItemsSource = presets;
        MathPresetList.SelectedItem = selectedId.HasValue
            ? presets.FirstOrDefault(item => item.Id == selectedId)
            : null;
        if (presets.Length == 0)
        {
            MathPresetSummaryText.Text = "No mathematical preset in this workspace.";
        }
    }

    private void RefreshFilterList()
    {
        Guid? selectedId = (FilterList.SelectedItem as
            PriceActionWorkspaceConfiguration)?.Id;
        PriceActionWorkspaceConfiguration[] filters = _store.Items
            .Where(item => item.CatalogId == NamedBooleanFilterId)
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        FilterList.ItemsSource = filters;
        FilterList.SelectedItem = selectedId.HasValue
            ? filters.FirstOrDefault(item => item.Id == selectedId)
            : null;
        if (filters.Length == 0)
        {
            FilterSummaryText.Text = "No named boolean filter in this workspace.";
        }
    }

    private void RefreshGraphChoices()
    {
        Guid? sourceId = (SourceNodeCombo.SelectedItem as NodeChoice)?.Id;
        Guid? targetId = (TargetNodeCombo.SelectedItem as NodeChoice)?.Id;
        NodeChoice[] nodes = _store.Items.Select(item =>
            new NodeChoice(item.Id, item.Name)).ToArray();
        SourceNodeCombo.ItemsSource = nodes;
        TargetNodeCombo.ItemsSource = nodes;
        SourceNodeCombo.SelectedItem = nodes.FirstOrDefault(item => item.Id == sourceId);
        TargetNodeCombo.SelectedItem = nodes.FirstOrDefault(item => item.Id == targetId);
        ConnectionList.ItemsSource = _store.Connections.Select(connection =>
        {
            string sourceName = _store.Items.First(item =>
                item.Id == connection.SourceConfigurationId).Name;
            string targetName = _store.Items.First(item =>
                item.Id == connection.TargetConfigurationId).Name;
            return new ConnectionChoice(
                connection,
                $"{sourceName}.{connection.SourceOutputKey} → " +
                $"{targetName}.{connection.TargetInputKey}");
        }).ToArray();
        RefreshPortChoices();
    }

    private void RefreshPortChoices()
    {
        SourceOutputCombo.ItemsSource = Ports(
            SourceNodeCombo.SelectedItem as NodeChoice,
            inputs: false);
        TargetInputCombo.ItemsSource = Ports(
            TargetNodeCombo.SelectedItem as NodeChoice,
            inputs: true);
    }

    private PortChoice[] Ports(NodeChoice? choice, bool inputs)
    {
        if (choice is null)
        {
            return [];
        }
        PriceActionWorkspaceConfiguration configuration = _store.Items.First(item =>
            item.Id == choice.Id);
        PriceActionCatalogEntry entry = _catalog.First(item =>
            item.Id == configuration.CatalogId);
        return (inputs ? entry.Inputs : entry.Outputs)
            .Select(port => new PortChoice(port.Key, port.ValueType))
            .ToArray();
    }

    private string ExportWorkspaceJson() => PriceActionWorkspaceDocumentSerializer.Export(
        _store,
        _catalog,
        WorkspaceNameBox.Text,
        WorkspaceDescriptionBox.Text);

    private void ImportWorkspaceJson(string json)
    {
        PriceActionWorkspaceDocument document = PriceActionWorkspaceDocumentSerializer.Import(
            json,
            _store,
            _catalog);
        WorkspaceNameBox.Text = document.Name;
        WorkspaceDescriptionBox.Text = document.Description;
        WorkspaceJsonBox.Text = json;
    }

    private void LoadEntry(
        PriceActionCatalogEntry entry,
        PriceActionWorkspaceConfiguration? configuration)
    {
        _selectedEntry = entry;
        SelectedNameText.Text = entry.Name;
        SelectedCategoryText.Text = $"{entry.Category} · {entry.Kind}";
        SelectedDescriptionText.Text = entry.Description;
        NodeNameBox.Text = configuration?.Name ?? entry.Name;
        BuildParameterEditors(entry, configuration?.Parameters);
        LoadDisplay(configuration?.Display ?? entry.DefaultDisplay);
        CalculationEnabledCheck.IsChecked = configuration?.CalculationEnabled ?? true;
    }

    private void BuildParameterEditors(
        PriceActionCatalogEntry entry,
        IReadOnlyDictionary<string, object?>? values)
    {
        ParameterEditorPanel.Children.Clear();
        _parameterEditors.Clear();
        if (entry.Parameters.Count == 0)
        {
            ParameterEditorPanel.Children.Add(new TextBlock
            {
                Text = "No parameters.",
                Opacity = 0.65
            });
            return;
        }

        foreach (PriceActionParameterMetadata metadata in entry.Parameters)
        {
            object? value = values is not null && values.TryGetValue(metadata.Key, out object? supplied)
                ? supplied
                : metadata.DefaultValue;
            Control editor = CreateEditor(metadata, value);
            string labelText = ParameterLabel(entry, metadata);
            string? helpText = ParameterHelp(entry, metadata);
            var label = new TextBlock
            {
                Text = labelText,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            if (helpText is not null)
            {
                ToolTip.SetTip(label, helpText);
                ToolTip.SetTip(editor, helpText);
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("180,*") };
            row.Children.Add(label);
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            ParameterEditorPanel.Children.Add(row);
            _parameterEditors.Add(metadata.Key, new ParameterEditor(metadata, editor, value));
        }
    }

    private string ReadNodeName()
    {
        string name = NodeNameBox.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            throw new ArgumentException("Graph node name is required.");
        }
        return name;
    }

    private static string ParameterLabel(
        PriceActionCatalogEntry entry,
        PriceActionParameterMetadata metadata) =>
        entry.Id == "session.metrics" && metadata.Key == "name"
            ? "Session name"
            : metadata.Key;

    private static string? ParameterHelp(
        PriceActionCatalogEntry entry,
        PriceActionParameterMetadata metadata) =>
        entry.Id == "session.metrics" && metadata.Key == "name"
            ? "Business name carried by the calculated session and its zone output."
            : null;

    private static Control CreateEditor(PriceActionParameterMetadata metadata, object? value)
    {
        Type type = Nullable.GetUnderlyingType(metadata.ValueType) ?? metadata.ValueType;
        if (type.IsEnum)
        {
            return new ComboBox
            {
                ItemsSource = Enum.GetValues(type),
                SelectedItem = value ?? Enum.GetValues(type).GetValue(0)
            };
        }

        if (type == typeof(bool))
        {
            return new CheckBox { IsChecked = value as bool? ?? false };
        }

        if (type == typeof(decimal) || type == typeof(double) || type == typeof(float) ||
            type == typeof(int) || type == typeof(long) || type == typeof(short))
        {
            return new NumericUpDown
            {
                Value = value is null ? null : Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                Minimum = metadata.Minimum ?? decimal.MinValue,
                Maximum = metadata.Maximum ?? decimal.MaxValue,
                Increment = type == typeof(int) || type == typeof(long) || type == typeof(short)
                    ? 1
                    : 0.1m
            };
        }

        if (type == typeof(string) || type == typeof(TimeSpan))
        {
            return new TextBox { Text = value?.ToString() ?? string.Empty };
        }

        var structured = new TextBox
        {
            Text = value is null
                ? "null"
                : JsonSerializer.Serialize(value, metadata.ValueType, StructuredJsonOptions),
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            MinHeight = 68
        };
        ToolTip.SetTip(
            structured,
            "Structured JSON value. It is type-checked before the configuration is applied.");
        return structured;
    }

    private IReadOnlyDictionary<string, object?> ReadParameters()
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach ((string key, ParameterEditor editor) in _parameterEditors)
        {
            values[key] = ReadEditor(editor);
        }

        return values;
    }

    private static object? ReadEditor(ParameterEditor editor)
    {
        Type target = Nullable.GetUnderlyingType(editor.Metadata.ValueType) ??
            editor.Metadata.ValueType;
        if (editor.Control is ComboBox comboBox)
        {
            return comboBox.SelectedItem;
        }

        if (editor.Control is CheckBox checkBox)
        {
            return checkBox.IsChecked == true;
        }

        if (editor.Control is NumericUpDown numeric)
        {
            if (!numeric.Value.HasValue)
            {
                return Nullable.GetUnderlyingType(editor.Metadata.ValueType) is not null
                    ? null
                    : editor.OriginalValue;
            }

            decimal value = numeric.Value.Value;
            if (target == typeof(decimal))
            {
                return value;
            }
            if (target == typeof(double))
            {
                return (double)value;
            }
            if (target == typeof(float))
            {
                return (float)value;
            }
            if (target == typeof(int))
            {
                return decimal.ToInt32(value);
            }
            if (target == typeof(long))
            {
                return decimal.ToInt64(value);
            }
            if (target == typeof(short))
            {
                return decimal.ToInt16(value);
            }
            return value;
        }

        if (editor.Control is TextBox textBox &&
            (target == typeof(string) || target == typeof(TimeSpan)))
        {
            return target == typeof(TimeSpan)
                ? TimeSpan.Parse(textBox.Text ?? string.Empty, CultureInfo.InvariantCulture)
                : textBox.Text ?? string.Empty;
        }

        if (editor.Control is TextBox structured)
        {
            return JsonSerializer.Deserialize(
                structured.Text ?? "null",
                editor.Metadata.ValueType,
                StructuredJsonOptions);
        }

        return editor.OriginalValue;
    }

    private void LoadDisplay(IndicatorDisplayConfiguration display)
    {
        PortChoice[] outputs = _selectedEntry?.Outputs
            .Select(output => new PortChoice(output.Key, output.ValueType))
            .ToArray() ?? [];
        DisplayOutputCombo.ItemsSource = outputs;
        DisplayOutputCombo.SelectedItem = outputs.FirstOrDefault(output =>
            output.Key == display.OutputKey) ?? outputs.FirstOrDefault();
        DisplayKindCombo.SelectedItem = display.Kind;
        DisplayColorBox.Text = display.Color;
        DisplayOpacityInput.Value = (decimal)display.Opacity;
        DisplayThicknessInput.Value = (decimal)display.Thickness;
        DisplaySizeInput.Value = (decimal)display.Size;
        DisplayLengthBarsInput.Value = display.LengthBars;
        DisplayHistoryLimitInput.Value = display.HistoryLimit;
        DisplayStyleCombo.SelectedItem = display.Style;
        DisplayPositionCombo.SelectedItem = display.Position;
        DisplayTextBox.Text = display.Text ?? string.Empty;
        DisplayVisibleCheck.IsChecked = display.IsVisible;
        ExtendLeftCheck.IsChecked = display.ExtendLeft;
        ExtendRightCheck.IsChecked = display.ExtendRight;
        ShowHistoryCheck.IsChecked = display.ShowHistory;
        ShowProvisionalCheck.IsChecked = display.ShowProvisional;
        ShowConfirmedCheck.IsChecked = display.ShowConfirmed;
        ShowInvalidatedCheck.IsChecked = display.ShowInvalidated;
    }

    private IndicatorDisplayConfiguration ReadDisplay()
    {
        IndicatorDisplayConfiguration basis = _selectedEntry?.DefaultDisplay ??
            throw new InvalidOperationException("No Price Action entry is selected.");
        string outputKey = DisplayOutputCombo.SelectedItem is PortChoice output
            ? output.Key
            : basis.OutputKey;
        return new IndicatorDisplayConfiguration(
            DisplayKindCombo.SelectedItem is IndicatorDisplayKind kind ? kind : basis.Kind,
            outputKey,
            DisplayColorBox.Text ?? basis.Color,
            (double)(DisplayOpacityInput.Value ?? 1),
            (double)(DisplayThicknessInput.Value ?? 1),
            DisplayVisibleCheck.IsChecked != false,
            DisplayStyleCombo.SelectedItem is IndicatorLineStyle style
                ? style
                : IndicatorLineStyle.Solid,
            (double)(DisplaySizeInput.Value ?? 6),
            string.IsNullOrWhiteSpace(DisplayTextBox.Text) ? null : DisplayTextBox.Text,
            DisplayPositionCombo.SelectedItem is IndicatorLabelPosition position
                ? position
                : IndicatorLabelPosition.Auto,
            ExtendRightCheck.IsChecked == true,
            ExtendLeftCheck.IsChecked == true,
            ShowHistoryCheck.IsChecked != false,
            ShowProvisionalCheck.IsChecked != false,
            ShowConfirmedCheck.IsChecked != false,
            ShowInvalidatedCheck.IsChecked == true,
            DisplayLengthBarsInput.Value.HasValue
                ? decimal.ToInt32(DisplayLengthBarsInput.Value.Value)
                : null,
            decimal.ToInt32(DisplayHistoryLimitInput.Value ?? basis.HistoryLimit)).Validate();
    }

    private void SetStatus(string text) => StatusText.Text = text;

    private sealed record ParameterEditor(
        PriceActionParameterMetadata Metadata,
        Control Control,
        object? OriginalValue);

    private sealed record NodeChoice(Guid Id, string Name)
    {
        public override string ToString() => Name;
    }

    private sealed record PortChoice(string Key, IndicatorValueType Type)
    {
        public override string ToString() => $"{Key} · {Type}";
    }

    private sealed record ConnectionChoice(
        PriceActionWorkspaceConnection Connection,
        string Label)
    {
        public override string ToString() => Label;
    }
}
