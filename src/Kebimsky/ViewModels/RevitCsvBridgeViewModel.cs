using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;
using MessageBox = System.Windows.MessageBox;

namespace Kebimsky.ViewModels;

/// <summary>Modal command UI: all model operations use the command-thread gateway.</summary>
public sealed class RevitCsvBridgeViewModel : ObservableObject
{
    private const long MaxCsvBytes = 64L * 1024 * 1024;
    private readonly IModelGateway _gateway;
    private readonly IGatewayDispatcher _dispatcher;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private int _busy;
    private readonly string _presetFolder;
    private readonly List<RelayCommand> _commands = new();
    private IReadOnlyList<SourceSnapshot>? _snapshots;
    private ImportPlan? _plan;
    private bool _suppressCategoryEvents;
    private bool _suppressSourceEvents;
    private bool _sourcesInitialized;
    private bool _catalogReady;
    private bool _onlyHostFilterParameters;
    private bool _clearEmptyText;
    private bool _validateModelChanges = true;
    private bool _acceptRevitWarnings;
    private IReadOnlyList<string> _acceptedWarnings = Array.Empty<string>();
    private string _search = "";
    private bool _showLinks = true;
    private string _categorySearch = "";
    private bool _onlyCheckedCategories;
    private bool _onlyModelCategories = true;
    private bool _onlySchedulableCategories = true;
    private bool _onlyCommonParameters;
    private bool _hideReadOnlyParameters;
    private bool _onlyCheckedParameters;
    private bool _suppressParameterEvents;
    private bool _previewHasNotApplicable;
    /// <summary>Preview-only text for a cell whose element does not have the parameter; the CSV keeps it empty.</summary>
    public const string NotApplicableText = "— no aplica —";
    // Same limit as the CSV contract (Validation.MaxColumns).
    private const int MaxCsvColumns = 256;
    private bool _showIdParameters;
    private string _previewFilter = "";
    private bool _showTechnicalColumns;
    private string _exportPreviewSummary = "Pulse Vista previa para generar la muestra.";
    private int _exportPreviewTotal;
    private string _presetName = "Nuevo preset";
    private string _presetId = Guid.NewGuid().ToString("D");
    private string _delimiter = ",";
    private string _status = "Seleccione los archivos de origen, las categorías y pulse Analizar parámetros.";
    private string _importPath = "";
    private string _importSummary = "Seleccione el CSV junto a su archivo .revitcsv.json y genere la vista previa.";
    private string _reportStatus = "Sin previsualizar";
    private SavedPreset? _selectedPreset;
    private ColumnEditor? _selectedColumn;
    private GroupEditor _filters;
    private DataView _exportPreview = new DataTable().DefaultView;
    private IReadOnlyList<ParameterChange> _changes = Array.Empty<ParameterChange>();
    private IReadOnlyList<ImportIssue> _issues = Array.Empty<ImportIssue>();

    public RevitCsvBridgeViewModel(IModelGateway gateway, string? presetFolder = null, IGatewayDispatcher? dispatcher = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _dispatcher = dispatcher ?? ImmediateGatewayDispatcher.Instance;
        _presetFolder = presetFolder ?? ResolvePresetFolder();
        _filters = CreateFilterEditor();
        ParameterView = CollectionViewSource.GetDefaultView(Parameters);
        ParameterView.Filter = item => item is ParameterChoice choice && IsParameterVisible(choice);
        SourceView = new ListCollectionView(Sources) { Filter = item => item is ModelSourceChoice source && IsSourceVisible(source) };
        CategoryView = new ListCollectionView(Categories) { Filter = item => item is CategoryChoice category && IsCategoryVisible(category) };
        Categories.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CategorySummary));
        Columns.CollectionChanged += (_, _) => { InvalidateExportPreview(); MarkColumnParameters(); RefreshCommands(); };
        SelectVisibleParametersCommand = Command(() => SetParameters(true), () => CatalogReady);
        ClearVisibleParametersCommand = Command(() => SetParameters(false), () => CatalogReady);
        AnalyzeCommand = CommandAsync(AnalyzeAsync, () => Sources.Any(s => s.IsSelected && s.IsAvailable) && Categories.Any(c => c.IsSelected));
        RefreshSourcesCommand = CommandAsync(RefreshSourcesAsync);
        SelectAllSourcesCommand = CommandAsync(() => SetSourcesAsync(true));
        ClearSourcesCommand = CommandAsync(() => SetSourcesAsync(false));
        SelectAllCategoriesCommand = Command(() => SetCategories(true));
        ClearCategoriesCommand = Command(() => SetCategories(false));
        AddColumnsCommand = Command(AddColumns, () => CatalogReady);
        RemoveColumnCommand = Command(RemoveColumns, () => SelectedColumns.Count > 0);
        MoveColumnUpCommand = Command(() => MoveColumn(-1), () => CanMoveColumns(-1));
        MoveColumnDownCommand = Command(() => MoveColumn(1), () => CanMoveColumns(1));
        DeletePresetCommand = Command(DeletePreset, () => SelectedPreset != null);
        LongExportCommand = CommandAsync(LongExportAsync, () => _gateway is ILongExportSource);
        // Stays enabled while the export is running; every other command waits for it.
        var cancelLongExport = new RelayCommand(CancelLongExport, () => IsLongExportRunning && !_cancelLongExport);
        _commands.Add(cancelLongExport); CancelLongExportCommand = cancelLongExport;
        PreviewExportCommand = CommandAsync(PreviewExportAsync, () => CatalogReady && Columns.Count > 0);
        ExportCommand = CommandAsync(ExportAsync, () => CatalogReady && Columns.Count > 0);
        NewPresetCommand = Command(NewPreset);
        SavePresetCommand = Command(SavePreset, () => CatalogReady && Columns.Count > 0);
        LoadPresetCommand = CommandAsync(() => SelectedPreset != null ? LoadPresetAsync(SelectedPreset.Path) : Task.CompletedTask, () => SelectedPreset != null);
        ExportPresetCommand = Command(ExportPreset, () => CatalogReady && Columns.Count > 0);
        ImportPresetCommand = Command(ImportPreset);
        BrowseImportCommand = Command(BrowseImport);
        PreviewImportCommand = CommandAsync(PreviewImportAsync, () => !string.IsNullOrWhiteSpace(ImportPath));
        ApplyCommand = CommandAsync(ApplyAsync, () => CanApply);
        SaveReportCommand = Command(SaveReport, () => Changes.Count > 0 || Issues.Count > 0 || _reportStatus != "Sin previsualizar");
        TryRun(RefreshPresets);
        _ = TryRunAsync(RefreshSourcesAsync);
    }

    public ObservableCollection<ModelSourceChoice> Sources { get; } = new();
    public ObservableCollection<CategoryChoice> Categories { get; } = new();
    public ObservableCollection<ParameterChoice> Parameters { get; } = new();
    public ICollectionView ParameterView { get; }
    public ListCollectionView SourceView { get; }
    public ListCollectionView CategoryView { get; }
    /// <summary>Raised by Vista previa so the view can show the preview window; Exportar refreshes the data without opening it.</summary>
    public event EventHandler? ExportPreviewRequested;
    public bool ShowLinks
    {
        get => _showLinks;
        set
        {
            if (!SetProperty(ref _showLinks, value)) return;
            SourceView.Refresh();
            if (value || !Sources.Any(s => !s.IsHost && s.IsSelected)) return;
            // Hidden links must not be exported by accident.
            _suppressSourceEvents = true;
            try { foreach (var source in Sources.Where(s => !s.IsHost)) source.IsSelected = false; }
            finally { _suppressSourceEvents = false; }
            _ = TryRunAsync(SourcesChangedAsync);
        }
    }
    public string CategorySearch { get => _categorySearch; set { if (SetProperty(ref _categorySearch, value ?? "")) RefreshCategoryView(); } }
    public bool OnlyCheckedCategories { get => _onlyCheckedCategories; set { if (SetProperty(ref _onlyCheckedCategories, value)) RefreshCategoryView(); } }
    public bool OnlyModelCategories { get => _onlyModelCategories; set { if (SetProperty(ref _onlyModelCategories, value)) RefreshCategoryView(); } }
    public bool OnlySchedulableCategories { get => _onlySchedulableCategories; set { if (SetProperty(ref _onlySchedulableCategories, value)) RefreshCategoryView(); } }
    public bool OnlyCommonParameters { get => _onlyCommonParameters; set { if (SetProperty(ref _onlyCommonParameters, value)) RefreshParameterView(); } }
    public bool HideReadOnlyParameters { get => _hideReadOnlyParameters; set { if (SetProperty(ref _hideReadOnlyParameters, value)) RefreshParameterView(); } }
    public bool OnlyCheckedParameters { get => _onlyCheckedParameters; set { if (SetProperty(ref _onlyCheckedParameters, value)) RefreshParameterView(); } }
    public string ParameterSummary
    {
        get
        {
            if (Parameters.Count == 0) return "";
            int visible = ParameterView.Cast<object>().Count();
            int hidden = Parameters.Count(p => p.IsSelected && !IsParameterVisible(p));
            return $"{Parameters.Count(p => p.IsSelected)} marcados · {visible} visibles de {Parameters.Count}" + (hidden > 0 ? $" · {hidden} marcados ocultos" : "");
        }
    }
    public ICommand SelectVisibleParametersCommand { get; }
    public ICommand ClearVisibleParametersCommand { get; }
    public string CategorySummary
    {
        get
        {
            int visible = CategoryView?.Count ?? Categories.Count;
            int hidden = Categories.Count(c => c.IsSelected && !IsCategoryVisible(c));
            return $"{Categories.Count(c => c.IsSelected)} marcadas · {visible} visibles de {Categories.Count}" + (hidden > 0 ? $" · {hidden} marcadas ocultas" : "");
        }
    }
    public IReadOnlyList<double> TextScaleOptions { get; } = new[] { 0.9, 1.0, 1.1, 1.25, 1.4, 1.6 };
    private double _textScale = 1.0;
    /// <summary>Zoom applied to the whole window (text and controls).</summary>
    public double TextScale
    {
        get => _textScale;
        set => SetProperty(ref _textScale, TextScaleOptions.OrderBy(option => Math.Abs(option - value)).First());
    }
    public void StepTextScale(int direction)
    {
        int index = Array.IndexOf(TextScaleOptions.ToArray(), TextScale);
        TextScale = TextScaleOptions[Math.Max(0, Math.Min(TextScaleOptions.Count - 1, index + Math.Sign(direction)))];
    }
    public bool ShowIdParameters { get => _showIdParameters; set { if (SetProperty(ref _showIdParameters, value)) RefreshParameterView(); } }
    public string PreviewFilter { get => _previewFilter; set { if (SetProperty(ref _previewFilter, value ?? "")) ApplyPreviewFilter(); } }
    public bool ShowTechnicalColumns { get => _showTechnicalColumns; set => SetProperty(ref _showTechnicalColumns, value); }
    public string ExportPreviewSummary { get => _exportPreviewSummary; private set => SetProperty(ref _exportPreviewSummary, value); }
    public ObservableCollection<ColumnEditor> Columns { get; } = new();
    public ObservableCollection<SavedPreset> Presets { get; } = new();
    private IReadOnlyList<ColumnEditor> _selectedColumns = Array.Empty<ColumnEditor>();
    /// <summary>First selected column; setting it selects that single column.</summary>
    public ColumnEditor? SelectedColumn
    {
        get => _selectedColumn;
        set { SetSelectedColumns(value == null ? Array.Empty<ColumnEditor>() : new[] { value }); ColumnSelectionRequested?.Invoke(this, EventArgs.Empty); }
    }
    /// <summary>Columns selected in the grid (Shift or Ctrl for several), in grid order.</summary>
    public IReadOnlyList<ColumnEditor> SelectedColumns => _selectedColumns;
    /// <summary>Asks the view to show <see cref="SelectedColumns" /> as its selection, for example after moving rows.</summary>
    public event EventHandler? ColumnSelectionRequested;
    /// <summary>Called by the view when the grid selection changes.</summary>
    public void SetSelectedColumns(IEnumerable<ColumnEditor> columns)
    {
        var chosen = new HashSet<ColumnEditor>(columns);
        _selectedColumns = Columns.Where(chosen.Contains).ToList();
        SetProperty(ref _selectedColumn, _selectedColumns.FirstOrDefault(), nameof(SelectedColumn));
        OnPropertyChanged(nameof(SelectedColumns));
        RefreshCommands();
    }
    public ICommand DeletePresetCommand { get; }
    public ICommand LongExportCommand { get; }
    public ICommand CancelLongExportCommand { get; }
    private bool _longExportRunning, _cancelLongExport;
    private double _longExportProgress;
    private string _longExportProgressText = "";
    /// <summary>True from the moment the CSRT/COBie export starts reading the model until its file is written or discarded.</summary>
    public bool IsLongExportRunning
    {
        get => _longExportRunning;
        private set { if (SetProperty(ref _longExportRunning, value)) { OnPropertyChanged(nameof(IsBusyWithoutProgress)); RefreshCommands(); } }
    }
    /// <summary>Busy with a request that reports no progress.</summary>
    public bool IsBusyWithoutProgress => IsBusy && !IsLongExportRunning;
    /// <summary>0 to 100.</summary>
    public double LongExportProgress { get => _longExportProgress; private set => SetProperty(ref _longExportProgress, value); }
    public string LongExportProgressText { get => _longExportProgressText; private set => SetProperty(ref _longExportProgressText, value); }
    /// <summary>How long each slice of the export keeps Revit before the window refreshes. Lowered in automated checks.</summary>
    internal static int LongExportSliceMilliseconds = 150;
    private void CancelLongExport()
    {
        _cancelLongExport = true;
        LongExportProgressText = "Cancelando…";
        RefreshCommands();
    }
    private bool _longExportSelectionOnly;
    /// <summary>Limits the CSRT/COBie long export to the elements selected in Revit when the button is pressed.</summary>
    public bool LongExportSelectionOnly { get => _longExportSelectionOnly; set => SetProperty(ref _longExportSelectionOnly, value); }
    /// <summary>Replaces the save dialog in automated checks.</summary>
    internal static Func<string?>? LongExportPathOverride;
    /// <summary>Read-only export of every CSRT-* and COBie* parameter, one row per element or type and parameter.</summary>
    private async Task LongExportAsync()
    {
        var source = _gateway as ILongExportSource ?? throw new InvalidOperationException("Esta exportación no está disponible.");
        bool selectionOnly = LongExportSelectionOnly;
        Status = "Contando elementos y parámetros CSRT/COBie…";
        var estimate = await _dispatcher.RunAsync(() => source.EstimateLongExport(selectionOnly));
        if (estimate.Rows == 0)
        {
            Status = selectionOnly ? "La selección no tiene parámetros CSRT-* ni COBie*. No se exportó nada." : "El modelo no tiene parámetros CSRT-* ni COBie*. No se exportó nada.";
            return;
        }
        // About 300 bytes per row in practice; shown only as an order of magnitude.
        double megabytes = estimate.Rows * 300.0 / (1024 * 1024);
        if (!Confirm($"Se exportarán {estimate.Rows:N0} filas: {estimate.Instances:N0} ejemplares y {estimate.Types:N0} tipos" +
            (selectionOnly ? $" de los {estimate.SelectedElements:N0} elementos seleccionados" : " de todo el modelo") +
            $".\nTamaño aproximado: {megabytes:N0} MB.\n\nLa exportación solo lee; no modifica el modelo. Verá el avance y podrá cancelarla. No edite el modelo mientras tanto: si cambia, la exportación se detiene sin escribir el archivo. ¿Continuar?"))
        { Status = "Exportación CSRT/COBie cancelada."; return; }
        string? path = LongExportPathOverride != null ? LongExportPathOverride() : AskLongExportPath();
        if (string.IsNullOrWhiteSpace(path)) { Status = "Exportación CSRT/COBie cancelada."; return; }
        Status = "Exportando parámetros CSRT/COBie…";
        _cancelLongExport = false; LongExportProgress = 0; LongExportProgressText = "Preparando la exportación…";
        IsLongExportRunning = true;
        ILongExportSession? session = null;
        LongExportSummary summary;
        try
        {
            session = await _dispatcher.RunAsync(() => source.BeginLongExport(selectionOnly, path!));
            var running = session;
            while (true)
            {
                int slice = LongExportSliceMilliseconds;
                bool ready = await _dispatcher.RunAsync(() => running.Step(slice));
                LongExportProgress = running.Fraction * 100;
                if (!_cancelLongExport) LongExportProgressText = $"{running.Stage}: {running.Fraction:P0} · {running.RowsWritten:N0} filas";
                if (_cancelLongExport)
                {
                    Status = "Exportación CSRT/COBie cancelada. No se escribió ningún archivo.";
                    return;
                }
                if (ready) break;
                // Lets the window repaint and receive the Cancel click before Revit takes the next slice.
                if (!(_dispatcher is ImmediateGatewayDispatcher)) await _ui.InvokeAsync(() => { }, DispatcherPriority.Background);
            }
            summary = await _dispatcher.RunAsync(running.Complete);
        }
        finally
        {
            if (session != null)
            {
                var finished = session;
                try { await _dispatcher.RunAsync(() => { finished.Dispose(); return true; }); }
                catch (Exception ex) { Log(ex); }
            }
            IsLongExportRunning = false; _cancelLongExport = false;
        }
        Status = $"Exportadas {summary.Filas:N0} filas ({summary.Ejemplares:N0} ejemplares, {summary.Tipos:N0} tipos; {summary.FilasSinValor:N0} sin valor) en {summary.CsvPath}. " +
            $"Resumen y comprobaciones: {Path.GetFileName(summary.SummaryPath)}." +
            (summary.TotalAdvertencias > 0 ? $" {summary.TotalAdvertencias:N0} advertencias; revise el resumen." : "");
    }
    private static string? AskLongExportPath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar parámetros CSRT/COBie (formato largo)", Filter = "CSV separado por punto y coma (*.csv)|*.csv",
            FileName = "CSRT-COBie-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".csv", AddExtension = true, DefaultExt = ".csv", OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    /// <summary>Replaces the confirmation dialog in automated checks.</summary>
    internal static Func<string, bool>? ConfirmOverride;
    public SavedPreset? SelectedPreset { get => _selectedPreset; set { if (SetProperty(ref _selectedPreset, value)) RefreshCommands(); } }
    public string Search { get => _search; set { if (SetProperty(ref _search, value ?? "")) RefreshParameterView(); } }
    public string PresetName { get => _presetName; set => SetProperty(ref _presetName, value ?? ""); }
    public string Delimiter { get => _delimiter; set { if (SetProperty(ref _delimiter, value ?? ",")) InvalidateExportPreview(); } }
    public bool ClearEmptyText { get => _clearEmptyText; set { if (SetProperty(ref _clearEmptyText, value)) InvalidateImport("Cambió la política de celdas vacías. Genere nuevamente la vista previa."); } }
    public bool ValidateModelChanges { get => _validateModelChanges; set { if (SetProperty(ref _validateModelChanges, value)) InvalidateImport("Cambió la validación desde la exportación. Genere nuevamente la vista previa."); } }
    /// <summary>Apply-time option only; the preview is unchanged, so toggling it does not invalidate the plan.</summary>
    public bool AcceptRevitWarnings { get => _acceptRevitWarnings; set => SetProperty(ref _acceptRevitWarnings, value); }
    public bool CatalogReady { get => _catalogReady; private set { if (SetProperty(ref _catalogReady, value)) RefreshCommands(); } }
    public bool OnlyHostFilterParameters
    {
        get => _onlyHostFilterParameters;
        set { if (SetProperty(ref _onlyHostFilterParameters, value)) Filters.SetHostParametersOnly(value); }
    }
    public GroupEditor Filters { get => _filters; private set => SetProperty(ref _filters, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string ImportPath { get => _importPath; set { if (SetProperty(ref _importPath, value ?? "")) { InvalidateImport("Archivo cambiado. Genere la vista previa antes de aplicar."); RefreshCommands(); } } }
    public DataView ExportPreview { get => _exportPreview; private set => SetProperty(ref _exportPreview, value); }
    public IReadOnlyList<ParameterChange> Changes { get => _changes; private set => SetProperty(ref _changes, value); }
    public IReadOnlyList<ImportIssue> Issues { get => _issues; private set => SetProperty(ref _issues, value); }
    public bool CanApply => _plan?.CanApply == true;
    /// <summary>True while Revit is processing a request; the window disables its inputs meanwhile.</summary>
    public bool IsBusy => _busy > 0;
    public bool IsIdle => _busy == 0;
    public string ImportSummary { get => _importSummary; private set => SetProperty(ref _importSummary, value); }
    public ICommand AnalyzeCommand { get; }
    public ICommand RefreshSourcesCommand { get; }
    public ICommand SelectAllSourcesCommand { get; }
    public ICommand ClearSourcesCommand { get; }
    public ICommand SelectAllCategoriesCommand { get; }
    public ICommand ClearCategoriesCommand { get; }
    public ICommand AddColumnsCommand { get; }
    public ICommand RemoveColumnCommand { get; }
    public ICommand MoveColumnUpCommand { get; }
    public ICommand MoveColumnDownCommand { get; }
    public ICommand PreviewExportCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand NewPresetCommand { get; }
    public ICommand SavePresetCommand { get; }
    public ICommand LoadPresetCommand { get; }
    public ICommand ExportPresetCommand { get; }
    public ICommand ImportPresetCommand { get; }
    public ICommand BrowseImportCommand { get; }
    public ICommand PreviewImportCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand SaveReportCommand { get; }

    private ICommand Command(Action execute, Func<bool>? canExecute = null)
    {
        var command = new RelayCommand(() => TryRun(execute), () => IsIdle && (canExecute?.Invoke() ?? true));
        _commands.Add(command); return command;
    }
    private ICommand CommandAsync(Func<Task> execute, Func<bool>? canExecute = null)
    {
        // With the immediate dispatcher the whole operation completes before Execute returns.
        var command = new RelayCommand(() => _ = TryRunAsync(execute), () => IsIdle && (canExecute?.Invoke() ?? true));
        _commands.Add(command); return command;
    }
    /// <summary>Runs model work through the dispatcher (an ExternalEvent in Revit).</summary>
    private Task<T> Revit<T>(Func<IModelGateway, T> work) => _dispatcher.RunAsync(() => work(_gateway));
    private void RefreshCommands() { foreach (var command in _commands) command.NotifyCanExecuteChanged(); OnPropertyChanged(nameof(CanApply)); }
    private async Task RefreshSourcesAsync()
    {
        InvalidateCatalog();
        var selected = new HashSet<string>(Sources.Where(s => s.IsSelected).Select(s => s.Source.Id), StringComparer.Ordinal);
        Status = "Leyendo el modelo activo y sus vínculos…";
        var sources = await Revit(g => g.GetSources());
        _suppressSourceEvents = true;
        try
        {
            Sources.Clear();
            foreach (var source in sources)
            {
                var choice = new ModelSourceChoice(source) { IsSelected = !_sourcesInitialized ? source.IsHost : selected.Contains(source.Id) };
                choice.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ModelSourceChoice.IsSelected) && !_suppressSourceEvents) _ = TryRunAsync(SourcesChangedAsync); };
                Sources.Add(choice);
            }
            _sourcesInitialized = true;
        }
        finally { _suppressSourceEvents = false; }
        await SourcesChangedAsync();
    }
    private Task SetSourcesAsync(bool selected)
    {
        _suppressSourceEvents = true;
        try { foreach (var source in Sources.Where(IsSourceVisible)) source.IsSelected = selected; }
        finally { _suppressSourceEvents = false; }
        return SourcesChangedAsync();
    }
    private async Task SourcesChangedAsync()
    {
        InvalidateCatalog();
        var selectedCategories = new HashSet<string>(Categories.Where(c => c.IsSelected).Select(c => c.Category.Key), StringComparer.Ordinal);
        var sourceIds = SelectedSourceIds();
        var categories = sourceIds.Count == 0 ? new List<CategoryInfo>() : await Revit(g => g.GetCategoriesForSources(sourceIds));
        Categories.Clear();
        var repeatedNames = new HashSet<string>(categories.GroupBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.CurrentCultureIgnoreCase);
        foreach (var category in categories.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.BuiltInName, StringComparer.Ordinal))
        {
            string? displayName = repeatedNames.Contains(category.Name) ? category.Name + " — " + CategoryHint(category) : null;
            var choice = new CategoryChoice(category, displayName) { IsSelected = selectedCategories.Contains(category.Key) };
            choice.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(CategoryChoice.IsSelected)) return;
                OnPropertyChanged(nameof(CategorySummary));
                // With "Ver solo marcadas", hide an unchecked category once the click has finished.
                if (OnlyCheckedCategories && !choice.IsSelected)
                    _ui.BeginInvoke(DispatcherPriority.Background, new Action(RefreshCategoryView));
                if (!_suppressCategoryEvents) InvalidateCatalog();
            };
            Categories.Add(choice);
        }
        RefreshCategoryView();
        Status = sourceIds.Count == 0 ? "Marque al menos un archivo de origen." : $"{sourceIds.Count} archivos seleccionados. Elija categorías y analice los parámetros. Los vínculos se exportan por archivo.";
        RefreshCommands();
    }
    private List<string> SelectedSourceIds() => Sources.Where(s => s.IsSelected && s.IsAvailable).Select(s => s.Source.Id).ToList();
    private void SetCategories(bool selected)
    {
        // Todas/Ninguna act on the visible (searched or filtered) categories only.
        var visible = CategoryView.Cast<CategoryChoice>().ToList();
        _suppressCategoryEvents = true;
        try { foreach (var category in visible) category.IsSelected = selected; }
        finally { _suppressCategoryEvents = false; }
        InvalidateCatalog();
        OnPropertyChanged(nameof(CategorySummary));
    }
    /// <summary>Explains categories that Revit names the same, such as the two «Vistas».</summary>
    internal static string CategoryHint(CategoryInfo category) => category.BuiltInName switch
    {
        "OST_Views" => "vistas del proyecto",
        "OST_Viewers" => "marcas de sección, alzado y llamada",
        "" => "categoría local (" + category.Key + ")",
        _ => category.BuiltInName
    };
    private bool IsSourceVisible(ModelSourceChoice source) => ShowLinks || source.IsHost;
    private bool IsCategoryVisible(CategoryChoice category)
    {
        if (CategorySearch.Length > 0 && !ContainsText(category.Name, CategorySearch)) return false;
        if (OnlyCheckedCategories) return category.IsSelected;
        // A checked category stays visible so a selection never disappears silently.
        return category.IsSelected || ((!OnlyModelCategories || category.IsModel) && (!OnlySchedulableCategories || category.IsSchedulable));
    }
    private bool IsParameterVisible(ParameterChoice choice) =>
        (ShowIdParameters || !choice.IsElementReference) &&
        (!OnlyCommonParameters || choice.IsCommon) &&
        (!HideReadOnlyParameters || choice.WriteState != ParameterWriteState.ReadOnly) &&
        (!OnlyCheckedParameters || choice.IsSelected) &&
        (Search.Length == 0 || ContainsText(choice.Label, Search) || choice.Detail.IndexOf(Search, StringComparison.OrdinalIgnoreCase) >= 0);
    private void RefreshParameterView() { ParameterView.Refresh(); OnPropertyChanged(nameof(ParameterSummary)); }
    private void SetParameters(bool selected)
    {
        // Act on the visible (searched or filtered) parameters only.
        var visible = ParameterView.Cast<ParameterChoice>().ToList();
        _suppressParameterEvents = true;
        try { foreach (var parameter in visible) parameter.IsSelected = selected; }
        finally { _suppressParameterEvents = false; }
        RefreshParameterView();
    }
    private void MarkColumnParameters()
    {
        var identities = new HashSet<string>(Columns.Select(c => c.Parameter.Definition.Identity), StringComparer.Ordinal);
        foreach (var parameter in Parameters) parameter.IsColumn = identities.Contains(parameter.Definition.Identity);
    }
    private void OnParameterChanged(ParameterChoice choice, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ParameterChoice.IsSelected) || _suppressParameterEvents) return;
        OnPropertyChanged(nameof(ParameterSummary));
        // With "Ver solo marcados", hide an unchecked parameter once the click has finished.
        if (OnlyCheckedParameters && !choice.IsSelected)
            _ui.BeginInvoke(DispatcherPriority.Background, new Action(RefreshParameterView));
    }
    private void RefreshCategoryView() { CategoryView?.Refresh(); OnPropertyChanged(nameof(CategorySummary)); }
    private static bool ContainsText(string text, string search) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    private void InvalidateCatalog()
    {
        CatalogReady = false; _snapshots = null; InvalidateExportPreview();
        Status = "Cambió la selección. Analice nuevamente; se conservarán las columnas y filtros que sigan disponibles.";
        RefreshCommands();
    }
    private void InvalidateExportPreview()
    {
        ExportPreview = new DataTable().DefaultView; _exportPreviewTotal = 0; _previewHasNotApplicable = false;
        ExportPreviewSummary = "La vista previa no está actualizada. Pulse Actualizar para generarla de nuevo.";
    }
    private async Task AnalyzeAsync()
    {
        string kept = await CaptureCatalogAsync(preserveSelection: true);
        var snapshots = _snapshots ?? throw new InvalidOperationException("No se pudieron analizar los archivos de origen.");
        Status = $"{snapshots.Sum(s => s.Snapshot.Elements.Count)} elementos en {snapshots.Count} archivos; {Parameters.Count} parámetros disponibles." +
            (kept.Length == 0 ? " Seleccione los parámetros y añada columnas." : " " + kept);
    }
    /// <summary>Loads the parameter catalog. With <paramref name="preserveSelection" />, keeps columns and filters that still resolve exactly.</summary>
    private async Task<string> CaptureCatalogAsync(bool preserveSelection = false)
    {
        var keptColumns = preserveSelection ? Columns.Select(c => (c.Parameter.Definition, c.Header)).ToList() : new List<(ParameterDefinition, string)>();
        FilterNode? keptFilter = null;
        bool filterIncomplete = false;
        if (preserveSelection && Filters.Children.Count > 0)
        {
            try { keptFilter = Filters.ToNode(); }
            catch (FormatException) { filterIncomplete = true; }
        }
        var keys = Categories.Where(c => c.IsSelected).Select(c => c.Category.Key).ToList();
        if (keys.Count == 0) throw new InvalidOperationException("Seleccione al menos una categoría.");
        CatalogReady = false; _snapshots = null;
        var sourceIds = SelectedSourceIds();
        var snapshots = await Revit(g => g.CaptureSources(sourceIds, keys));
        var definitions = snapshots.SelectMany(s => s.Snapshot.Elements.SelectMany(e => e.Parameters)
            .Select(p => new { Definition = p.Definition, SourceName = s.Source.Name, s.Source.IsHost }))
            .GroupBy(p => p.Definition.Identity, StringComparer.Ordinal)
            .OrderBy(g => g.First().Definition.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(g => g.First().Definition.Scope).ToList();
        // Coverage and write state come from the elements already captured; no extra Revit request.
        var categoryNames = Categories.GroupBy(c => c.Category.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal);
        var categoryTotals = new Dictionary<string, int>(StringComparer.Ordinal);
        var withByParameter = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var writableByParameter = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var element in snapshots.SelectMany(s => s.Snapshot.Elements))
        {
            categoryTotals.TryGetValue(element.CategoryKey, out int total);
            categoryTotals[element.CategoryKey] = total + 1;
            foreach (var parameter in element.Parameters)
            {
                string identity = parameter.Definition.Identity;
                if (!withByParameter.TryGetValue(identity, out var perCategory))
                    withByParameter[identity] = perCategory = new Dictionary<string, int>(StringComparer.Ordinal);
                perCategory.TryGetValue(element.CategoryKey, out int with);
                perCategory[element.CategoryKey] = with + 1;
                if (!parameter.CanWrite) continue;
                writableByParameter.TryGetValue(identity, out int writable);
                writableByParameter[identity] = writable + 1;
            }
        }
        var categoryOrder = categoryTotals.Select(t => (t.Key, Name: categoryNames.TryGetValue(t.Key, out var name) ? name : t.Key, Total: t.Value))
            .OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Parameters.Clear();
        foreach (var group in definitions)
        {
            var definition = group.First().Definition;
            if (group.Any(p => p.Definition.Kind != definition.Kind || p.Definition.SpecId != definition.SpecId))
                throw new FormatException("El parámetro «" + definition.Name + "» tiene tipos de datos diferentes entre archivos. Exporte esos archivos por separado.");
            string sourceNames = string.Join(", ", group.Select(p => p.SourceName).Distinct());
            var namesakes = definitions.Where(g => g.First().Definition.Name == definition.Name && g.First().Definition.Scope == definition.Scope)
                .Select(g => (Definition: g.First().Definition, Sources: string.Join(", ", g.Select(p => p.SourceName).Distinct()))).ToList();
            var choice = new ParameterChoice(definition, sourceNames, namesakes.Count > 1, group.Any(p => p.IsHost),
                Qualify(definition, sourceNames, namesakes));
            withByParameter.TryGetValue(definition.Identity, out var counts);
            writableByParameter.TryGetValue(definition.Identity, out int writableCount);
            choice.SetUsage(categoryOrder.Select(c => new CategoryCoverage(c.Name, counts != null && counts.TryGetValue(c.Key, out int n) ? n : 0, c.Total)).ToList(),
                counts?.Values.Sum() ?? 0, writableCount);
            choice.PropertyChanged += (_, e) => OnParameterChanged(choice, e);
            Parameters.Add(choice);
        }
        RefreshParameterView();
        Columns.Clear(); SelectedColumn = null;
        Filters = CreateFilterEditor();
        _snapshots = snapshots; CatalogReady = true;
        if (!preserveSelection) return "";

        var removed = new List<string>();
        foreach (var (definition, header) in keptColumns)
        {
            var match = Parameters.FirstOrDefault(p => p.Definition.Identity == definition.Identity && SameDataType(p.Definition, definition, false));
            if (match == null) removed.Add(header); else AddColumn(match, header);
        }
        bool filterRemoved = filterIncomplete;
        if (keptFilter != null)
        {
            var resolved = new Dictionary<string, ParameterChoice>(StringComparer.Ordinal);
            foreach (var definition in FilterDefinitions(keptFilter))
            {
                var match = Parameters.FirstOrDefault(p => p.Definition.Identity == definition.Identity && SameDataType(p.Definition, definition, true));
                if (match == null) { filterRemoved = true; break; }
                resolved[definition.Identity] = match;
            }
            if (!filterRemoved) PopulateGroup(Filters, keptFilter, resolved);
        }
        var notes = new List<string>();
        if (Columns.Count > 0) notes.Add($"Se conservaron {Columns.Count} columnas.");
        if (removed.Count > 0) notes.Add("Se quitaron columnas que ya no existen en la selección: " + string.Join(", ", removed) + ".");
        if (keptFilter != null && !filterRemoved) notes.Add("Se conservaron los filtros.");
        if (filterRemoved) notes.Add("Se quitaron los filtros porque usan parámetros que ya no están disponibles o una condición estaba incompleta.");
        return string.Join(" ", notes);
    }
    /// <summary>Distinguishes parameters that share name and scope: by data type, then by file, then by origin and technical key.</summary>
    private static string Qualify(ParameterDefinition definition, string sourceNames, List<(ParameterDefinition Definition, string Sources)> namesakes)
    {
        if (namesakes.Count <= 1) return "";
        var parts = new List<string>();
        var rivals = namesakes;
        if (rivals.Any(n => n.Definition.Kind != definition.Kind))
        {
            parts.Add(ParameterChoice.KindLabel(definition.Kind));
            rivals = rivals.Where(n => n.Definition.Kind == definition.Kind).ToList();
        }
        if (rivals.Count > 1 && rivals.Any(n => n.Sources != sourceNames))
        {
            parts.Add(sourceNames);
            rivals = rivals.Where(n => n.Sources == sourceNames).ToList();
        }
        if (rivals.Count > 1)
        {
            string origin = ParameterChoice.OriginLabel(definition.Key);
            bool sameOrigin = rivals.Count(n => ParameterChoice.OriginLabel(n.Definition.Key) == origin) > 1;
            parts.Add(sameOrigin ? origin + " " + definition.Key : origin);
        }
        return string.Join(" · ", parts);
    }
    private GroupEditor CreateFilterEditor() => new(Parameters.ToList(), InvalidateExportPreview, OnlyHostFilterParameters);
    private void AddColumns()
    {
        var pending = Parameters.Where(p => p.IsSelected && !p.IsColumn).ToList();
        if (Columns.Count + pending.Count > MaxCsvColumns)
            throw new InvalidOperationException($"El CSV admite como máximo {MaxCsvColumns} columnas. Ya hay {Columns.Count} y marcó {pending.Count} más; desmarque algunos parámetros.");
        int hiddenAdded = pending.Count(p => !IsParameterVisible(p));
        _suppressParameterEvents = true;
        try { AddSelectedColumns(); }
        finally { _suppressParameterEvents = false; }
        RefreshParameterView();
        Status = $"{Columns.Count} columnas seleccionadas. Puede cambiar sus encabezados y orden." +
            (hiddenAdded > 0 ? $" Se incluyeron {hiddenAdded} parámetros marcados que estaban ocultos por la búsqueda o los filtros." : "");
    }
    private void AddSelectedColumns()
    {
        foreach (var parameter in Parameters.Where(p => p.IsSelected).ToList())
        {
            if (Columns.Any(c => c.Parameter.Definition.Identity == parameter.Definition.Identity)) { parameter.IsSelected = false; continue; }
            string root = parameter.Definition.Name + (parameter.Definition.Scope == ParameterScope.Type ? " [Tipo]" : "");
            string header = root; int suffix = 2;
            while (Columns.Any(c => c.Header.Equals(header, StringComparison.OrdinalIgnoreCase)) || header.StartsWith("__", StringComparison.Ordinal)) header = root.TrimStart('_') + " (" + suffix++ + ")";
            AddColumn(parameter, header);
            parameter.IsSelected = false;
        }
    }
    private void AddColumn(ParameterChoice choice, string header)
    {
        var column = new ColumnEditor(choice, header);
        column.PropertyChanged += (_, _) => InvalidateExportPreview();
        Columns.Add(column);
    }
    private bool CanMoveColumns(int offset)
    {
        var indexes = _selectedColumns.Select(c => Columns.IndexOf(c)).Where(i => i >= 0).OrderBy(i => i).ToList();
        if (indexes.Count == 0) return false;
        // A block already packed against the edge cannot move further.
        return offset < 0 ? indexes[indexes.Count - 1] >= indexes.Count : indexes[0] < Columns.Count - indexes.Count;
    }
    /// <summary>Moves every selected column one place, keeping their relative order.</summary>
    private void MoveColumn(int offset)
    {
        var selected = new HashSet<ColumnEditor>(_selectedColumns);
        if (selected.Count == 0) return;
        var kept = _selectedColumns.ToList();
        if (offset < 0)
        {
            for (int i = 1; i < Columns.Count; i++)
                if (selected.Contains(Columns[i]) && !selected.Contains(Columns[i - 1])) Columns.Move(i, i - 1);
        }
        else
        {
            for (int i = Columns.Count - 2; i >= 0; i--)
                if (selected.Contains(Columns[i]) && !selected.Contains(Columns[i + 1])) Columns.Move(i, i + 1);
        }
        SetSelectedColumns(kept);
        ColumnSelectionRequested?.Invoke(this, EventArgs.Empty);
    }
    private void RemoveColumns()
    {
        var selected = _selectedColumns.ToList();
        foreach (var column in selected) Columns.Remove(column);
        SetSelectedColumns(Array.Empty<ColumnEditor>());
        ColumnSelectionRequested?.Invoke(this, EventArgs.Empty);
        Status = selected.Count == 1 ? "Se quitó 1 columna." : $"Se quitaron {selected.Count} columnas.";
    }
    private void DeletePreset()
    {
        var preset = SelectedPreset;
        if (preset == null) return;
        if (!Confirm("Se eliminará el preset guardado «" + preset.Name + "» de esta PC. No se puede deshacer.\n\nLas columnas y filtros que tiene ahora en la ventana no cambian. ¿Eliminar?")) return;
        // Only files of the preset folder listed by RefreshPresets are ever deleted.
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(preset.Path)), Path.GetFullPath(_presetFolder).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El preset no está en la carpeta de presets de Kebimsky. No se eliminó.");
        File.Delete(preset.Path);
        SelectedPreset = null;
        RefreshPresets();
        Status = "Preset eliminado: " + preset.Name + ". La configuración actual de la ventana no cambió.";
    }
    private Preset CurrentPreset()
    {
        if (!CatalogReady || _snapshots == null) throw new InvalidOperationException("Analice las categorías antes de continuar.");
        var preset = new Preset
        {
            Id = _presetId, Name = PresetName.Trim(), CategoryKeys = Categories.Where(c => c.IsSelected).Select(c => c.Category.Key).ToList(),
            Delimiter = Delimiter, EmptyCellPolicy = ClearEmptyText ? EmptyCellPolicy.ClearText : EmptyCellPolicy.Keep,
            Filter = Filters.ToNode(), Columns = Columns.Select(c => new ExportColumn { Header = c.Header, Parameter = c.Parameter.Definition }).ToList()
        };
        PresetStore.Validate(preset); return preset;
    }
    private async Task<List<SourceExport>> CreateExportsAsync()
    {
        var preset = CurrentPreset();
        var sourceIds = SelectedSourceIds();
        // Recapture before every export. The adapter and core reject changed definitions.
        var current = await Revit(g => g.CaptureSources(sourceIds, preset.CategoryKeys));
        var exports = SourceExportService.CreateExports(current, preset);
        if (exports.Count == 0) throw new InvalidOperationException("Seleccione al menos un archivo de origen y vuelva a analizar.");
        return exports;
    }
    private void ShowExportPreview(IReadOnlyList<SourceExport> exports)
    {
        var table = new DataTable { Locale = CultureInfo.InvariantCulture };
        var headers = CsvCodec.Parse(exports[0].Bundle.Csv, exports[0].Bundle.Manifest.Delimiter[0])[0];
        string sourceHeader = "Archivo de origen";
        while (headers.Contains(sourceHeader)) sourceHeader += " (origen)";
        table.Columns.Add(sourceHeader, typeof(string));
        var mixedUnits = new HashSet<string>(exports.SelectMany(e => e.Bundle.Manifest.Columns)
            .GroupBy(c => c.Parameter.Identity, StringComparer.Ordinal)
            .Where(g => g.Select(c => c.Parameter.UnitId).Distinct(StringComparer.Ordinal).Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
        string unitsHeader = "Unidades del archivo";
        if (mixedUnits.Count > 0)
        {
            while (headers.Contains(unitsHeader) || unitsHeader == sourceHeader) unitsHeader += " (origen)";
            table.Columns.Add(unitsHeader, typeof(string));
        }
        // User columns first; the reserved identity columns go last (hidden by default in the preview window).
        var order = Enumerable.Range(0, headers.Count).Where(i => !headers[i].StartsWith("__", StringComparison.Ordinal))
            .Concat(Enumerable.Range(0, headers.Count).Where(i => headers[i].StartsWith("__", StringComparison.Ordinal))).ToList();
        foreach (var index in order) table.Columns.Add(headers[index], typeof(string));
        bool notApplicable = false;
        foreach (var export in exports)
        {
            var manifest = export.Bundle.Manifest;
            int reserved = headers.Count - manifest.Columns.Count, rowIndex = 0;
            var rows = CsvCodec.Parse(export.Bundle.Csv, export.Bundle.Manifest.Delimiter[0]);
            var origin = new List<object> { export.Source.Name };
            if (mixedUnits.Count > 0) origin.Add(string.Join("; ", export.Bundle.Manifest.Columns.Where(c => mixedUnits.Contains(c.Parameter.Identity))
                .Select(c => c.Header + ": " + (c.Parameter.UnitLabel.Length > 0 ? c.Parameter.UnitLabel : c.Parameter.UnitId))));
            foreach (var row in rows.Skip(1).Take(MaxPreviewRows - table.Rows.Count))
            {
                // The manifest has a cell only where the element really has the parameter.
                var present = new HashSet<string>(manifest.Rows[rowIndex++].Cells.Select(c => c.ColumnIdentity), StringComparer.Ordinal);
                var values = new List<object>(origin);
                foreach (int i in order)
                {
                    bool missing = i >= reserved && !present.Contains(manifest.Columns[i - reserved].Parameter.Identity);
                    notApplicable |= missing;
                    values.Add(missing ? NotApplicableText : row[i]);
                }
                table.Rows.Add(values.ToArray());
            }
        }
        _previewHasNotApplicable = notApplicable;
        ExportPreview = table.DefaultView;
        _exportPreviewTotal = exports.Sum(e => e.Bundle.Manifest.Rows.Count);
        ApplyPreviewFilter();
        Status = $"{_exportPreviewTotal} elementos en {exports.Count} archivos. Vista previa: {table.Rows.Count} filas. Se exportará un CSV y un JSON por archivo de origen.";
    }
    private const int MaxPreviewRows = 1000;
    private void ApplyPreviewFilter()
    {
        var view = ExportPreview;
        if (view.Table == null || view.Table.Columns.Count == 0) return;
        string text = PreviewFilter.Trim();
        try { view.RowFilter = text.Length == 0 ? "" : PreviewRowFilter(view.Table, text); }
        catch (Exception ex) when (ex is EvaluateException || ex is SyntaxErrorException) { view.RowFilter = ""; }
        int shown = view.Count, sampled = view.Table.Rows.Count;
        ExportPreviewSummary = (text.Length == 0 ? $"{sampled} filas" : $"{shown} de {sampled} filas coinciden con «{text}»") +
            (_exportPreviewTotal > sampled ? $" · muestra de las primeras {sampled} de {_exportPreviewTotal} filas que se exportarán" : $" · se exportarán {_exportPreviewTotal} filas") +
            (_previewHasNotApplicable ? $" · «{NotApplicableText}»: el elemento no tiene ese parámetro; en el CSV la celda queda vacía" : "");
    }
    /// <summary>Case-insensitive "contains" across every preview column, with DataView expression escaping.</summary>
    internal static string PreviewRowFilter(DataTable table, string text)
    {
        var literal = new StringBuilder();
        foreach (char c in text)
        {
            if (c == '[' || c == ']' || c == '*' || c == '%') literal.Append('[').Append(c).Append(']');
            else if (c == '\'') literal.Append("''");
            else literal.Append(c);
        }
        return string.Join(" OR ", table.Columns.Cast<DataColumn>().Select(column =>
            "[" + column.ColumnName.Replace("\\", "\\\\").Replace("]", "\\]") + "] LIKE '%" + literal + "%'"));
    }
    private async Task PreviewExportAsync()
    {
        ShowExportPreview(await CreateExportsAsync());
        ExportPreviewRequested?.Invoke(this, EventArgs.Empty);
    }
    private async Task ExportAsync()
    {
        var exports = await CreateExportsAsync(); ShowExportPreview(exports);
        var dialog = CsvSaveDialog(exports.Count == 1 ? "Exportar valores de parámetros" : $"Exportar {exports.Count} archivos: elija carpeta y nombre base", SafeFileName(PresetName) + ".csv");
        if (exports.Count > 1) dialog.OverwritePrompt = false;
        if (dialog.ShowDialog() != true) return;
        string directory = Path.GetDirectoryName(dialog.FileName)!;
        string basename = Path.GetFileNameWithoutExtension(dialog.FileName);
        var paths = exports.Select((e, i) => exports.Count == 1 ? dialog.FileName : BatchCsvPath(directory, basename, e.Bundle.Manifest.ModelTitle, i + 1)).ToList();
        var overwritten = paths.SelectMany(p => new[] { p, Path.ChangeExtension(p, ".revitcsv.json") }).Where(File.Exists).ToList();
        if (overwritten.Count > 0 && !Confirm("Se reemplazarán estos archivos:\n" + string.Join("\n", overwritten) + "\n\n¿Continuar?")) return;
        int saved = 0;
        try { for (; saved < exports.Count; saved++) ExchangeService.Save(paths[saved], exports[saved].Bundle); }
        catch (Exception ex)
        {
            throw new IOException($"Se guardaron {saved} de {exports.Count} pares CSV/JSON en {directory}. Falló el archivo {Path.GetFileName(paths[saved])}. " + ex.Message, ex);
        }
        Status = $"Exportados {exports.Sum(e => e.Bundle.Manifest.Rows.Count)} elementos en {exports.Count} pares CSV/JSON: {directory}. Para importar, abra el RVT de origen correspondiente.";
    }
    private static string BatchCsvPath(string directory, string basename, string modelTitle, int index)
    {
        // Reserve room for the longer sidecar extension and ExchangeService's temporary/backup suffix.
        int stemBudget = Math.Min(205, 259 - directory.Length - 1 - ".revitcsv.json".Length - 37);
        string separator = " - " + index.ToString("00", CultureInfo.InvariantCulture) + " - ";
        if (stemBudget < separator.Length + 12) throw new IOException("La carpeta de exportación tiene una ruta demasiado larga. Elija una carpeta con una ruta más corta.");
        string title = SafeFileName(modelTitle);
        int titleBudget = Math.Min(80, (stemBudget - separator.Length) / 2);
        int baseBudget = stemBudget - separator.Length - Math.Min(title.Length, titleBudget);
        string stem = basename.Substring(0, Math.Min(basename.Length, baseBudget)).TrimEnd('.', ' ') + separator +
            title.Substring(0, Math.Min(title.Length, titleBudget)).TrimEnd('.', ' ');
        return Path.Combine(directory, stem + ".csv");
    }

    private void NewPreset()
    {
        _presetId = Guid.NewGuid().ToString("D"); PresetName = "Nuevo preset"; SelectedPreset = null;
        Columns.Clear(); Filters = CreateFilterEditor(); Delimiter = ","; ClearEmptyText = false;
        foreach (var parameter in Parameters) parameter.IsSelected = false;
        Status = "Nuevo preset. Las categorías actuales se conservan; elija columnas y filtros.";
    }
    private void RefreshPresets()
    {
        Directory.CreateDirectory(_presetFolder);
        var selectedPath = SelectedPreset?.Path;
        Presets.Clear(); int invalid = 0;
        foreach (var path in Directory.EnumerateFiles(_presetFolder, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try { var preset = PresetStore.Load(path); Presets.Add(new SavedPreset(preset.Name, path)); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { invalid++; Log(ex); }
        }
        SelectedPreset = Presets.FirstOrDefault(p => p.Path == selectedPath);
        if (invalid > 0) Status = $"Se omitieron {invalid} presets no válidos. Revise el registro local de Kebimsky.";
    }
    private void SavePreset()
    {
        var preset = CurrentPreset(); Directory.CreateDirectory(_presetFolder);
        string path = Path.Combine(_presetFolder, preset.Id + ".json");
        if (File.Exists(path) && !Confirm("Ya existe una versión local de este preset. ¿Reemplazarla con la configuración actual?")) return;
        PresetStore.Save(path, preset); RefreshPresets(); SelectedPreset = Presets.FirstOrDefault(p => p.Path == path);
        Status = "Preset guardado: " + preset.Name;
    }
    private void ExportPreset()
    {
        var preset = CurrentPreset();
        var dialog = new SaveFileDialog { Title = "Exportar preset", Filter = "Configuración JSON (*.json)|*.json", DefaultExt = ".json", AddExtension = true, OverwritePrompt = true, FileName = SafeFileName(preset.Name) + ".json" };
        if (dialog.ShowDialog() != true) return;
        PresetStore.Save(dialog.FileName, preset); Status = "Configuración exportada: " + dialog.FileName;
    }
    private void ImportPreset()
    {
        var dialog = new OpenFileDialog { Title = "Importar preset como copia", Filter = "Configuración JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        var preset = PresetStore.Load(dialog.FileName);
        preset.Id = Guid.NewGuid().ToString("D");
        preset.Name = preset.Name.Length > 247 ? preset.Name.Substring(0, 247) + " (copia)" : preset.Name + " (copia)";
        Directory.CreateDirectory(_presetFolder);
        var path = Path.Combine(_presetFolder, preset.Id + ".json");
        PresetStore.Save(path, preset); RefreshPresets(); SelectedPreset = Presets.FirstOrDefault(p => p.Path == path);
        Status = "Preset importado como copia. Pulse Cargar para validarlo contra el modelo actual.";
    }
    private async Task LoadPresetAsync(string path)
    {
        var preset = PresetStore.Load(path);
        if (preset.CategoryKeys.Count == 0) throw new FormatException("El preset no contiene categorías explícitas. Selecciónelas antes de exportar.");
        var unknown = preset.CategoryKeys.Where(k => !Categories.Any(c => c.Category.Key == k)).ToList();
        if (unknown.Count > 0) throw new FormatException("El modelo no contiene algunas categorías del preset: " + string.Join(", ", unknown) + ". No se aplicó el preset.");
        if ((Columns.Count > 0 || Filters.Children.Count > 0) && !Confirm("Cargar el preset reemplazará las categorías, columnas y filtros actuales. ¿Continuar?")) return;
        _suppressCategoryEvents = true;
        try { foreach (var category in Categories) category.IsSelected = preset.CategoryKeys.Contains(category.Category.Key); }
        finally { _suppressCategoryEvents = false; }
        await CaptureCatalogAsync(preserveSelection: false);
        // Filter values use their saved units; column-only units may adapt to the chosen source.
        var definitions = FilterDefinitions(preset.Filter).Concat(preset.Columns.Select(c => c.Parameter)).GroupBy(d => d.Identity, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var filterIdentities = new HashSet<string>(FilterDefinitions(preset.Filter).Select(d => d.Identity), StringComparer.Ordinal);
        var resolved = new Dictionary<string, ParameterChoice>(StringComparer.Ordinal);
        var suggestions = new List<string>();
        foreach (var definition in definitions)
        {
            bool requireSameUnit = filterIdentities.Contains(definition.Identity);
            var exact = Parameters.SingleOrDefault(p => p.Definition.Identity == definition.Identity);
            if (exact != null)
            {
                if (!SameDataType(exact.Definition, definition, requireSameUnit)) throw new FormatException("Cambió el tipo de dato o la unidad del filtro: " + definition.Name + ". Revise el preset.");
                resolved.Add(definition.Identity, exact); continue;
            }
            bool local = IsLocal(definition.Key);
            var matches = Parameters.Where(p => IsLocal(p.Definition.Key) && p.Definition.Name == definition.Name && SameDataType(p.Definition, definition, requireSameUnit)).ToList();
            if (!local || matches.Count != 1) throw new FormatException("No se pudo resolver de forma inequívoca el parámetro: " + definition.Name + " [" + definition.Scope + "] (" + definition.Key + "). Revise las categorías o recree esta columna/filtro.");
            resolved.Add(definition.Identity, matches[0]);
            suggestions.Add(definition.Name + " [" + definition.Scope + "]\n" + definition.Key + " → " + matches[0].Definition.Key);
        }
        if (suggestions.Count > 0 && !Confirm("Este preset procede de otras definiciones locales. Se proponen estas correspondencias únicas por nombre, ámbito, tipo y unidad:\n\n" + string.Join("\n\n", suggestions) + "\n\n¿Aceptar estas correspondencias?"))
        { Status = "Carga cancelada. Categorías analizadas; columnas y filtros vacíos."; return; }
        foreach (var column in preset.Columns) AddColumn(resolved[column.Parameter.Identity], column.Header);
        PopulateGroup(Filters, preset.Filter, resolved);
        _presetId = preset.Id; PresetName = preset.Name; Delimiter = preset.Delimiter; ClearEmptyText = preset.EmptyCellPolicy == EmptyCellPolicy.ClearText;
        Status = "Preset cargado y validado contra el modelo: " + preset.Name;
    }
    private static bool IsLocal(string key) => key.StartsWith("project:", StringComparison.Ordinal) || key.StartsWith("family:", StringComparison.Ordinal);
    private static bool SameDataType(ParameterDefinition a, ParameterDefinition b, bool requireSameUnit = true) => a.Scope == b.Scope && a.Kind == b.Kind && a.SpecId == b.SpecId && (!requireSameUnit || a.UnitId == b.UnitId);
    private static IEnumerable<ParameterDefinition> FilterDefinitions(FilterNode node)
    {
        if (node.Condition != null) yield return node.Condition.Parameter;
        foreach (var child in node.Children) foreach (var definition in FilterDefinitions(child)) yield return definition;
    }
    private static void PopulateGroup(GroupEditor group, FilterNode node, IReadOnlyDictionary<string, ParameterChoice> resolved)
    {
        group.MatchAll = node.MatchAll;
        if (node.Condition != null)
        {
            var condition = group.AddCondition(resolved[node.Condition.Parameter.Identity]); condition.Operator = node.Condition.Operator;
            condition.Value = node.Condition.Value; condition.CaseSensitive = node.Condition.CaseSensitive; condition.NumericTolerance = node.Condition.NumericTolerance; return;
        }
        foreach (var child in node.Children)
        {
            if (child.Condition == null) PopulateGroup(group.AddGroup(), child, resolved);
            else
            {
                var condition = group.AddCondition(resolved[child.Condition.Parameter.Identity]); condition.Operator = child.Condition.Operator;
                condition.Value = child.Condition.Value; condition.CaseSensitive = child.Condition.CaseSensitive; condition.NumericTolerance = child.Condition.NumericTolerance;
            }
        }
    }

    private void BrowseImport()
    {
        var dialog = new OpenFileDialog { Title = "Seleccionar CSV (requiere .revitcsv.json en la misma carpeta)", Filter = "Valores CSV (*.csv)|*.csv", CheckFileExists = true };
        if (dialog.ShowDialog() == true) ImportPath = dialog.FileName;
    }
    private void InvalidateImport(string message)
    {
        _plan = null; Changes = Array.Empty<ParameterChange>(); Issues = Array.Empty<ImportIssue>(); _acceptedWarnings = Array.Empty<string>();
        _reportStatus = "Sin previsualizar"; ImportSummary = message; RefreshCommands();
    }
    private async Task PreviewImportAsync()
    {
        InvalidateImport("Validando archivo y modelo…");
        var manifest = ExchangeService.LoadManifest(ImportPath);
        string csv = ReadCsv(ImportPath);
        var policy = ClearEmptyText ? EmptyCellPolicy.ClearText : EmptyCellPolicy.Keep;
        bool validate = ValidateModelChanges;
        // Capture, plan and type impact run in one Revit request so the model cannot change in between.
        var plan = await Revit(g =>
        {
            var result = ImportPlanner.Create(csv, manifest, g.CaptureForImport(manifest), policy, validate);
            g.EnrichTypeImpact(result);
            return result;
        });
        _plan = plan; Changes = plan.Changes; Issues = plan.Issues;
        _reportStatus = plan.Issues.Count > 0 ? "Bloqueado; no aplicado" : "Pendiente; no aplicado";
        int types = plan.Changes.Count(c => c.Parameter.Scope == ParameterScope.Type);
        ImportSummary = $"{plan.Changes.Count} cambios propuestos ({types} de tipo); {plan.UnchangedCells} celdas sin cambio; {plan.Issues.Count} errores. " +
            (plan.Issues.Count > 0 ? "Corrija todos los errores y genere otra vista previa." : plan.Changes.Count == 0 ? "No hay cambios que aplicar." : "Revise los cambios y el alcance de los parámetros de tipo antes de aplicar.");
        Status = plan.Issues.Count > 0 ? "La importación está bloqueada por los errores indicados." : "Vista previa de importación actualizada. El modelo todavía no se ha modificado.";
        RefreshCommands();
    }
    private static string ReadCsv(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxCsvBytes) throw new FormatException("El CSV supera 64 MB. Divida la exportación mediante categorías o filtros.");
        var bytes = new byte[(int)stream.Length]; int count = 0;
        while (count < bytes.Length)
        {
            int read = stream.Read(bytes, count, bytes.Length - count);
            if (read == 0) throw new IOException("No se pudo leer el CSV completo.");
            count += read;
        }
        return new UTF8Encoding(false, true).GetString(bytes);
    }
    private async Task ApplyAsync()
    {
        var plan = _plan;
        if (plan?.CanApply != true) throw new InvalidOperationException("No existe una vista previa válida con cambios aplicables.");
        int typeChanges = plan.Changes.Count(c => c.Parameter.Scope == ParameterScope.Type);
        int maxImpact = plan.Changes.Where(c => c.Parameter.Scope == ParameterScope.Type).Select(c => c.AffectedInstances).DefaultIfEmpty(0).Max();
        string typeMessage = typeChanges == 0 ? "" : $"\nIncluye {typeChanges} parámetros de tipo; el tipo de mayor alcance afecta a {maxImpact} instancias. Las instancias fuera del CSV también pueden verse afectadas.";
        string validationMessage = ValidateModelChanges ? "" : "\nLa validación desde la exportación está desactivada. Se reemplazarán los valores actuales por los propuestos en la vista previa.";
        string warningMessage = AcceptRevitWarnings
            ? "\nSe aceptarán los avisos nuevos de Revit (por ejemplo, Marcas duplicadas) y se listarán en el informe. Los errores siguen cancelando toda la importación."
            : "\nCualquier aviso nuevo de Revit cancelará toda la importación.";
        if (!Confirm($"Se aplicarán {plan.Changes.Count} cambios en una única transacción.{typeMessage}{validationMessage}{warningMessage}\n\nSe comprobará que el modelo no haya cambiado desde esta vista previa. Si hay un conflicto, se revertirá la operación. ¿Aplicar?")) return;
        try
        {
            plan.AcceptWarnings = AcceptRevitWarnings;
            int applied = await Revit(g => g.Apply(plan));
            _acceptedWarnings = plan.AcceptedWarnings ?? new List<string>();
            _reportStatus = "Aplicado";
            ImportSummary = $"Importación completada: {applied} cambios aplicados en una transacción." +
                (_acceptedWarnings.Count == 0 ? "" : $" Se aceptaron {_acceptedWarnings.Count} avisos de Revit; guarde el informe para revisarlos.") +
                " Genere una nueva exportación para el siguiente ciclo.";
            CatalogReady = false; _snapshots = null; InvalidateExportPreview();
            Status = "El modelo cambió. Analice nuevamente las categorías antes de exportar.";
        }
        catch
        {
            _reportStatus = "Falló; revisar estado del documento";
            ImportSummary = "La aplicación falló. Revise el error para confirmar la reversión y genere otra vista previa.";
            throw;
        }
        finally { _plan = null; RefreshCommands(); }
    }
    private void SaveReport()
    {
        var dialog = CsvSaveDialog("Guardar informe de importación", "informe-importacion.csv");
        if (dialog.ShowDialog() != true) return;
        var rows = new List<IEnumerable<string>> { new[] { "Estado", "Fila", "Elemento", "Columna", "Ambito", "Anterior", "Nuevo", "InstanciasAfectadas", "Mensaje" } };
        foreach (var change in Changes) rows.Add(new[] { _reportStatus, "", change.ElementId, change.Header, change.Parameter.Scope.ToString(), change.OldValue, change.NewValue, change.AffectedInstances.ToString(CultureInfo.InvariantCulture), "" });
        foreach (var issue in Issues) rows.Add(new[] { "Error; no aplicado", issue.Row.ToString(CultureInfo.InvariantCulture), issue.ElementId, issue.Column, "", "", "", "", issue.Message });
        foreach (var warning in _acceptedWarnings) rows.Add(new[] { "Aviso de Revit aceptado", "", "", "", "", "", "", "", warning });
        if (Changes.Count == 0 && Issues.Count == 0 && _acceptedWarnings.Count == 0) rows.Add(new[] { _reportStatus, "", "", "", "", "", "", "", ImportSummary });
        File.WriteAllText(dialog.FileName, CsvCodec.Write(rows, ','), new UTF8Encoding(true));
        Status = "Informe guardado: " + dialog.FileName;
    }
    private static SaveFileDialog CsvSaveDialog(string title, string name) => new() { Title = title, FileName = name, Filter = "Archivo CSV UTF-8 (*.csv)|*.csv", DefaultExt = ".csv", AddExtension = true, OverwritePrompt = true };
    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(value.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).TrimEnd('.', ' ');
        return string.IsNullOrWhiteSpace(name) ? "parametros" : name;
    }
    private static string ResolvePresetFolder()
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var current = Path.Combine(localData, "Kebimsky", "Presets");
        var previous = Path.Combine(localData, "RevitCsvBridge", "Presets");
        var marker = Path.Combine(localData, "Kebimsky", ".legacy-presets-migrated");
        if (!File.Exists(marker) && Directory.Exists(previous))
        {
            try
            {
                Directory.CreateDirectory(current);
                foreach (var path in Directory.EnumerateFiles(previous, "*.json"))
                {
                    var target = Path.Combine(current, Path.GetFileName(path));
                    if (!File.Exists(target)) File.Copy(path, target);
                }
                File.WriteAllText(marker, "", new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log(ex);
            }
        }
        return current;
    }
    private static bool Confirm(string message) => ConfirmOverride != null ? ConfirmOverride(message) : MessageBox.Show(message, "Kebimsky", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    /// <summary>
    ///     Starts an operation that may wait for Revit. Revit external commands run without a WPF synchronization
    ///     context, so one is installed while the operation starts: every continuation then resumes on this window's thread.
    /// </summary>
    private Task TryRunAsync(Func<Task> action)
    {
        bool install = SynchronizationContext.Current == null;
        if (install) SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_ui));
        try { return TryRunCoreAsync(action); }
        finally { if (install) SynchronizationContext.SetSynchronizationContext(null); }
    }
    private async Task TryRunCoreAsync(Func<Task> action)
    {
        SetBusy(+1);
        try { await action(); }
        catch (Exception ex) { ReportError(ex); }
        finally { SetBusy(-1); }
    }
    private void SetBusy(int delta)
    {
        _busy = Math.Max(0, _busy + delta);
        OnPropertyChanged(nameof(IsBusy)); OnPropertyChanged(nameof(IsIdle)); OnPropertyChanged(nameof(IsBusyWithoutProgress));
        RefreshCommands();
    }
    private void ReportError(Exception ex)
    {
        string log = Log(ex);
        Status = "No se pudo completar la operación: " + ex.Message;
        MessageBox.Show(Status + (log.Length == 0 ? "" : "\n\nRegistro: " + log), "Kebimsky", MessageBoxButton.OK, MessageBoxImage.Error);
    }
    private void TryRun(Action action)
    {
        try { action(); }
        catch (Exception ex) { ReportError(ex); }
        finally { RefreshCommands(); }
    }
    private static string Log(Exception exception)
    {
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kebimsky", "Logs");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "errors-" + DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
            File.AppendAllText(path, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture) + Environment.NewLine + exception + Environment.NewLine + Environment.NewLine, new UTF8Encoding(false));
            return path;
        }
        catch { return ""; }
    }
}
