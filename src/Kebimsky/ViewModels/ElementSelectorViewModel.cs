using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using RevitCsvBridge.Core;

namespace Kebimsky.ViewModels;

public sealed class ElementSelectorViewModel : ObservableObject
{
    private const string ConfigurationDialogFilter = "Configuración JSON (*.json)|*.json";
    private readonly IElementSelectorService _service;
    private ElementSelectionGroup? _selectedGroup;
    private ElementSelectionGroup? _exampleGroup;
    private SelectionApplicationMode _applicationMode;
    private int _nextGroup = 1;
    private string _status = "Marca las categorías que quieres seleccionar.";

    public ElementSelectorViewModel(IElementSelectorService service)
    {
        _service = service;
        AddGroupCommand = new RelayCommand(AddGroup);
        RemoveGroupCommand = new RelayCommand(RemoveGroup, () => Groups.Count > 1 && SelectedGroup != null);
        CountCommand = new RelayCommand(() => Run(() => FindMatches()), CanEvaluate);
        SelectCommand = new RelayCommand(() => Run(ApplySelection), CanEvaluate);
        PreviewCommand = new RelayCommand(() => Run(ShowPreview), CanEvaluate);
        ExampleCommand = new RelayCommand(RequestExample, () => SelectedGroup?.CanEdit == true);
        ResolveGroupCommand = new RelayCommand(() => Run(ResolveGroup), () => SelectedGroup?.ReferenceIssue != null);
        ImportConfigurationCommand = new RelayCommand(() => Run(ImportConfiguration));
        ExportConfigurationCommand = new RelayCommand(() => Run(ExportConfiguration));
        AddGroup();
    }

    public ObservableCollection<ElementSelectionGroup> Groups { get; } = new();
    public ElementSelectionGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (!SetProperty(ref _selectedGroup, value)) return;
            RemoveGroupCommand.NotifyCanExecuteChanged();
            ExampleCommand.NotifyCanExecuteChanged();
            ResolveGroupCommand.NotifyCanExecuteChanged();
        }
    }

    public IReadOnlyList<SelectionOption<SelectionGroupMode>> GroupModes { get; } = new[]
    {
        new SelectionOption<SelectionGroupMode>(SelectionGroupMode.Include, "Incluir"),
        new SelectionOption<SelectionGroupMode>(SelectionGroupMode.Exclude, "Excluir"),
        new SelectionOption<SelectionGroupMode>(SelectionGroupMode.Disabled, "Desactivado")
    };

    public IReadOnlyList<SelectionOption<SelectionApplicationMode>> ApplicationModes { get; } = new[]
    {
        new SelectionOption<SelectionApplicationMode>(SelectionApplicationMode.Replace, "Reemplazar la selección"),
        new SelectionOption<SelectionApplicationMode>(SelectionApplicationMode.Add, "Sumar a la selección"),
        new SelectionOption<SelectionApplicationMode>(SelectionApplicationMode.Remove, "Quitar de la selección")
    };

    public IReadOnlyList<SelectionOption<SelectionExampleMode>> ExampleOptions { get; } = new[]
    {
        new SelectionOption<SelectionExampleMode>(SelectionExampleMode.Category, "Categoría"),
        new SelectionOption<SelectionExampleMode>(SelectionExampleMode.Family, "Familia"),
        new SelectionOption<SelectionExampleMode>(SelectionExampleMode.Type, "Tipo")
    };

    public SelectionExampleMode ExampleMode { get; set; }
    public SelectionApplicationMode ApplicationMode
    {
        get => _applicationMode;
        set => SetProperty(ref _applicationMode, value);
    }

    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public IRelayCommand AddGroupCommand { get; }
    public IRelayCommand RemoveGroupCommand { get; }
    public IRelayCommand CountCommand { get; }
    public IRelayCommand SelectCommand { get; }
    public IRelayCommand PreviewCommand { get; }
    public IRelayCommand ExampleCommand { get; }
    public IRelayCommand ResolveGroupCommand { get; }
    public IRelayCommand ImportConfigurationCommand { get; }
    public IRelayCommand ExportConfigurationCommand { get; }
    public event Action? SelectionApplied;
    public event Action? ExampleRequested;
    public event Action? NavigationRequested;
    public event Action<IReadOnlyList<SelectionPreviewRow>, int>? PreviewRequested;
    internal Func<SelectionReferenceRequest, SelectionReferenceResolution?>? ResolveImportReference { get; set; }
    internal long? RequestedViewId { get; private set; }
    internal bool HasRequestedExample => _exampleGroup != null;

    private void AddGroup()
    {
        string name;
        do { name = $"Grupo {_nextGroup++}"; }
        while (Groups.Any(group => string.Equals(group.Name, name, StringComparison.OrdinalIgnoreCase)));
        var group = NewGroup(name);
        Groups.Add(group);
        SelectedGroup = group;
        group.LoadCategories();
    }

    private ElementSelectionGroup NewGroup(string name) =>
        new(_service, name, OnGroupChanged, Run, message => Status = message);

    private void ImportConfiguration()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importar configuración del selector",
            Filter = ConfigurationDialogFilter,
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == true) LoadConfiguration(dialog.FileName);
    }

    private void ExportConfiguration()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar configuración del selector",
            Filter = ConfigurationDialogFilter,
            FileName = "Kebimsky-seleccion.json",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog() == true) SaveConfiguration(dialog.FileName);
    }

    internal void SaveConfiguration(string path)
    {
        SelectionConfigurationStore.Save(path, CaptureConfiguration());
        Status = $"Configuración exportada a «{Path.GetFileName(path)}».";
    }

    internal SelectionConfiguration CaptureConfiguration() => new()
    {
        ApplicationMode = ApplicationMode,
        Groups = Groups.Select(group => group.CaptureConfiguration()).ToList()
    };

    internal void LoadConfiguration(string path)
    {
        RestoreConfiguration(SelectionConfigurationStore.Load(path), ResolveImportReference);
        Status = $"Configuración importada de «{Path.GetFileName(path)}». {Status}";
    }

    internal void RestoreConfiguration(SelectionConfiguration configuration,
        Func<SelectionReferenceRequest, SelectionReferenceResolution?>? resolver)
    {
        var groups = new List<ElementSelectionGroup>();
        foreach (var savedGroup in configuration.Groups)
        {
            var group = NewGroup(savedGroup.Name);
            try { group.RestoreConfiguration(savedGroup, resolver); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { throw new FormatException($"«{savedGroup.Name}» · {error.Message}", error); }
            groups.Add(group);
        }

        // Replace the editor only after every group's references have been resolved.
        Groups.Clear();
        foreach (var group in groups) Groups.Add(group);
        SelectedGroup = Groups[0];
        ApplicationMode = configuration.ApplicationMode;
        _nextGroup = Groups.Count + 1;
        OnGroupChanged();
    }

    internal void RestoreReviewDraft(SelectionConfiguration configuration)
    {
        Run(() =>
        {
            RestoreConfiguration(configuration, _ => new SelectionReferenceResolution(null));
            Status = $"Selección recuperada después de abrir la vista. {Status}";
        });
    }

    private void ResolveGroup()
    {
        var current = SelectedGroup!;
        var resolved = NewGroup(current.Name);
        resolved.RestoreConfiguration(current.CaptureConfiguration(), ResolveImportReference, resolveDisabled: true);
        Groups[Groups.IndexOf(current)] = resolved;
        SelectedGroup = resolved;
        OnGroupChanged();
        Status = resolved.ReferenceIssue ?? "Referencias resueltas. Elige Incluir o Excluir para usar este grupo.";
    }

    private void RemoveGroup()
    {
        var group = SelectedGroup!;
        int index = Groups.IndexOf(group);
        Groups.RemoveAt(index);
        SelectedGroup = Groups[Math.Min(index, Groups.Count - 1)];
        OnGroupChanged();
    }

    private bool CanEvaluate() => Groups.Any(group => group.Mode == SelectionGroupMode.Include) &&
        Groups.Where(group => group.Mode != SelectionGroupMode.Disabled).All(group => group.CanMatch);

    private void OnGroupChanged()
    {
        foreach (var group in Groups) group.SetMatchCount(null);
        Status = CanEvaluate()
            ? "Puedes contar las coincidencias o aplicar la selección."
            : "Incluye al menos un grupo y completa el alcance y las categorías de los grupos activos.";
        RemoveGroupCommand.NotifyCanExecuteChanged();
        CountCommand.NotifyCanExecuteChanged();
        SelectCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
    }

    private (HashSet<long> Ids, IReadOnlyList<SelectionMatch> Occurrences) FindMatches()
    {
        var results = Groups.Where(group => group.Mode != SelectionGroupMode.Disabled)
            .Select(group => (Group: group, Matches: group.FindMatches())).ToList();
        var excluded = new HashSet<long>(results.Where(result => result.Group.Mode == SelectionGroupMode.Exclude)
            .SelectMany(result => result.Matches).Select(match => match.Id));
        var included = results.Where(result => result.Group.Mode == SelectionGroupMode.Include)
            .SelectMany(result => result.Matches).Where(match => !excluded.Contains(match.Id)).ToList();
        var ids = new HashSet<long>(included.Select(match => match.Id));

        foreach (var result in results) result.Group.SetMatchCount(result.Matches.Select(match => match.Id).Distinct().Count());
        Status = ids.Count == 0
            ? "Ningún elemento coincide con los grupos."
            : $"Total de elementos únicos: {ids.Count:N0}.";
        return (ids, included);
    }

    private void ShowPreview()
    {
        var result = FindMatches();
        var rows = result.Occurrences.GroupBy(match => (match.ViewId, match.ViewName, match.Category))
            .Select(group => new SelectionPreviewRow(group.Key.ViewId, group.Key.ViewName, group.Key.Category,
                group.Select(match => match.Id).Distinct().Count()))
            .OrderBy(row => row.ViewId == null).ThenBy(row => row.ViewName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(row => row.Category, StringComparer.CurrentCultureIgnoreCase).ToList();
        PreviewRequested?.Invoke(rows, result.Ids.Count);
    }

    public void OpenPreviewView(long viewId)
    {
        RequestedViewId = viewId;
        NavigationRequested?.Invoke();
    }

    private void RequestExample()
    {
        _exampleGroup = SelectedGroup;
        ExampleRequested?.Invoke();
    }

    internal void CompleteExampleRequest()
    {
        var source = _exampleGroup!;
        _exampleGroup = null;
        Run(() =>
        {
            var example = _service.PickExample();
            if (example == null)
            {
                Status = "Captura de ejemplo cancelada.";
                return;
            }
            bool reuse = !source.CanMatch && source.Filters.Children.Count == 0;
            var candidate = NewGroup(reuse ? source.Name : $"{source.Name} · Ejemplo");
            candidate.RestoreConfiguration(source.ConfigurationFromExample(candidate.Name, example, ExampleMode));
            if (reuse) Groups[Groups.IndexOf(source)] = candidate;
            else Groups.Add(candidate);
            SelectedGroup = candidate;
            OnGroupChanged();
            Status = "Grupo configurado con el elemento de ejemplo.";
        });
    }

    private void ApplySelection()
    {
        var ids = FindMatches().Ids;
        if (ids.Count == 0) return;

        int selected = _service.ApplySelection(ids, ApplicationMode);
        if (selected == 0 && ApplicationMode != SelectionApplicationMode.Remove)
        {
            Status = "Revit no pudo aplicar la selección de estos elementos.";
            return;
        }

        Status = $"Hay {selected:N0} elementos en la selección de Revit.";
        SelectionApplied?.Invoke();
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (OperationCanceledException) { Status = "Operación cancelada."; }
        catch (Exception error) { Status = error.Message; }
    }
}

public sealed class ElementSelectionGroup : ObservableObject
{
    private readonly IElementSelectorService _service;
    private readonly Action _changed;
    private readonly Action<Action> _run;
    private readonly Action<string> _setStatus;
    private readonly ObservableCollection<SelectionChecklistItem<SelectionCategory>> _categories = new();
    private readonly List<SelectionChecklistItem<SelectionView>> _views;
    private readonly HashSet<string> _markedCategories = new(StringComparer.Ordinal);
    private string _name;
    private string _viewSearch = "";
    private string _categorySearch = "";
    private string _matchCountLabel = "";
    private bool _restoring;
    private SelectionGroupMode _mode;
    private SelectionGroupConfiguration? _unresolved;
    private SelectionScopeChoice _scope;
    private GroupEditor _filters;

    internal ElementSelectionGroup(IElementSelectorService service, string name, Action changed,
        Action<Action> run, Action<string> setStatus)
    {
        _service = service;
        _changed = changed;
        _run = run;
        _setStatus = setStatus;
        _name = name;
        Scopes = new[]
        {
            new SelectionScopeChoice(SelectionScope.ActiveView, "Vista activa"),
            new SelectionScopeChoice(SelectionScope.ActiveSheet, "Lámina activa", service.ActiveSheetName != null),
            new SelectionScopeChoice(SelectionScope.SelectedViews, "Vistas y láminas seleccionadas", service.Views.Count > 0),
            new SelectionScopeChoice(SelectionScope.Project, "Todo el proyecto")
        };
        _scope = Scopes[0];
        _views = service.Views.Select(view => new SelectionChecklistItem<SelectionView>(
            view, view.Name, view.IsInitiallySelected, (_, _) => { if (!_restoring) LoadCategories(); })).ToList();
        Views = new ListCollectionView(_views);
        Views.Filter = item => ContainsSearch(((SelectionChecklistItem<SelectionView>)item).Label, ViewSearch);
        Categories = CollectionViewSource.GetDefaultView(_categories);
        Categories.Filter = item => ContainsSearch(((SelectionChecklistItem<SelectionCategory>)item).Label, CategorySearch);
        _filters = new GroupEditor(new List<ParameterChoice>(), FiltersChanged, onlyHost: true);

        MarkCategoriesCommand = new RelayCommand(() => UpdateCategories(Categories.Cast<SelectionChecklistItem<SelectionCategory>>().ToList(), true));
        MarkTagsCommand = new RelayCommand(() => UpdateCategories(_categories.Where(choice => choice.Item.IsTag), true));
        ClearCategoriesCommand = new RelayCommand(() =>
        {
            _markedCategories.Clear();
            UpdateCategories(_categories, false);
        });
        AnalyzeCommand = new RelayCommand(() => _run(Analyze), () => CanMatch);
        ClearFiltersCommand = new RelayCommand(() => Filters.Children.Clear(), () => Filters.Children.Count > 0);
    }

    public string Name { get => _name; set => SetProperty(ref _name, value ?? ""); }
    public SelectionGroupMode Mode
    {
        get => _mode;
        set
        {
            if (!CanEdit || !SetProperty(ref _mode, value)) return;
            OnPropertyChanged(nameof(ModeLabel));
            _changed();
        }
    }

    public string ModeLabel => Mode switch
    {
        SelectionGroupMode.Include => "Incluir",
        SelectionGroupMode.Exclude => "Excluir",
        _ => CanEdit ? "Desactivado" : "Referencias pendientes"
    };

    public bool CanEdit => _unresolved == null;
    public string? ReferenceIssue { get; private set; }
    public IReadOnlyList<SelectionScopeChoice> Scopes { get; }
    public SelectionScopeChoice Scope
    {
        get => _scope;
        set
        {
            if (value == null || !value.IsAvailable || !SetProperty(ref _scope, value)) return;
            OnPropertyChanged(nameof(ShowsViews));
            OnPropertyChanged(nameof(ScopeDetails));
            LoadCategories();
        }
    }

    public string ScopeDetails => Scope.Value switch
    {
        SelectionScope.ActiveView => _service.ActiveViewName,
        SelectionScope.ActiveSheet => _service.ActiveSheetName ?? "",
        SelectionScope.SelectedViews => "Cada lámina incluye sus vistas colocadas.",
        _ => "Elementos del modelo activo."
    };

    public bool ShowsViews => Scope.Value == SelectionScope.SelectedViews;
    public ICollectionView Views { get; }
    public ICollectionView Categories { get; }
    public string ViewSearch { get => _viewSearch; set { if (SetProperty(ref _viewSearch, value ?? "")) Views.Refresh(); } }
    public string CategorySearch { get => _categorySearch; set { if (SetProperty(ref _categorySearch, value ?? "")) Categories.Refresh(); } }
    public string CategorySummary => ShowsViews && !_views.Any(view => view.IsSelected)
        ? "Marca al menos una vista o lámina."
        : _categories.Count == 0
            ? "Sin categorías disponibles en este alcance."
            : $"{_categories.Count(category => category.IsSelected):N0} de {_categories.Count:N0} categorías marcadas";

    public string MatchCountLabel { get => _matchCountLabel; private set => SetProperty(ref _matchCountLabel, value); }
    public GroupEditor Filters { get => _filters; private set => SetProperty(ref _filters, value); }
    public IRelayCommand MarkCategoriesCommand { get; }
    public IRelayCommand MarkTagsCommand { get; }
    public IRelayCommand ClearCategoriesCommand { get; }
    public IRelayCommand AnalyzeCommand { get; }
    public IRelayCommand ClearFiltersCommand { get; }

    internal bool CanMatch => CanEdit && Scope.IsAvailable && _categories.Any(category => category.IsSelected);
    internal void SetMatchCount(int? count) => MatchCountLabel = count.HasValue ? $"{count.Value:N0} coincidencias" : "";

    internal void LoadCategories()
    {
        _categories.Clear();
        ConfigurationChanged();
        _run(() =>
        {
            PopulateCategories(_service.GetCategories(Scope.Value, GetViewIds()));
            ConfigurationChanged();
        });
    }

    private void PopulateCategories(IEnumerable<SelectionCategory> categories)
    {
        foreach (var category in categories)
            _categories.Add(new SelectionChecklistItem<SelectionCategory>(category, category.Name,
                _markedCategories.Contains(category.Key), OnCategoryChecked));
    }

    internal SelectionGroupConfiguration CaptureConfiguration()
    {
        return new SelectionGroupConfiguration
        {
            Name = Name,
            Mode = Mode,
            Scope = _unresolved?.Scope ?? Scope.Value.ToString(),
            Views = _unresolved?.Views ?? CaptureViews(),
            Categories = _unresolved?.Categories ?? _categories.Where(category => category.IsSelected).Select(category =>
                new SelectionCategoryReference { Key = category.Item.Key, Name = category.Item.Name }).ToList(),
            Filter = _unresolved?.Filter ?? GetFilter()
        };
    }

    private List<SelectionViewReference> CaptureViews() => ShowsViews
        ? _views.Where(view => view.IsSelected).Select(view =>
            new SelectionViewReference { UniqueId = view.Item.UniqueId, Name = view.Item.Name }).ToList()
        : new List<SelectionViewReference>();

    internal SelectionGroupConfiguration ConfigurationFromExample(string name, SelectionExample example, SelectionExampleMode mode)
    {
        var category = _categories.FirstOrDefault(item => item.Item.Key == example.CategoryKey)?.Item
            ?? throw new InvalidOperationException("La categoría del ejemplo no aparece en este alcance. Elige un alcance que la incluya.");
        if ((mode == SelectionExampleMode.Family && string.IsNullOrEmpty(example.Family)) ||
            (mode == SelectionExampleMode.Type && string.IsNullOrEmpty(example.Type)))
            throw new InvalidOperationException("El ejemplo no tiene familia o tipo para la opción elegida.");
        var filter = new FilterNode();
        if (mode != SelectionExampleMode.Category && !string.IsNullOrEmpty(example.Family))
            filter.Children.Add(ExampleCondition("$family", "Familia", example.Family));
        if (mode == SelectionExampleMode.Type)
            filter.Children.Add(ExampleCondition("$type", "Tipo", example.Type));
        return new SelectionGroupConfiguration
        {
            Name = name,
            Scope = Scope.Value.ToString(),
            Views = CaptureViews(),
            Categories = new List<SelectionCategoryReference> { new() { Key = category.Key, Name = category.Name } },
            Filter = filter
        };
    }

    private static FilterNode ExampleCondition(string key, string name, string value) => new()
    {
        Condition = new FilterCondition
        {
            Parameter = new ParameterDefinition { Key = key, Name = name, Scope = ParameterScope.Instance, Kind = ValueKind.Text },
            Operator = FilterOperator.Equal,
            Value = value,
            CaseSensitive = true
        }
    };

    internal void RestoreConfiguration(SelectionGroupConfiguration configuration,
        Func<SelectionReferenceRequest, SelectionReferenceResolution?>? resolver = null, bool resolveDisabled = false)
    {
        string Resolve(string message, IEnumerable<SelectionReferenceChoice> choices)
        {
            if (configuration.Mode == SelectionGroupMode.Disabled && !resolveDisabled)
                throw new UnresolvedReferenceException(message);
            if (resolver == null) throw new InvalidOperationException(message);

            var options = choices.ToList();
            var answer = resolver(new SelectionReferenceRequest(DisplayName, message, options));
            if (answer == null) throw new OperationCanceledException();
            if (answer.ReplacementKey == null) throw new UnresolvedReferenceException(message);
            if (!options.Any(option => option.Key == answer.ReplacementKey))
                throw new InvalidOperationException("La referencia de reemplazo no está disponible.");
            return answer.ReplacementKey;
        }

        _restoring = true;
        _mode = configuration.Mode;
        try
        {
            _scope = Scopes.Single(choice => choice.Value.ToString() == configuration.Scope);
            if (!Scope.IsAvailable)
            {
                var replacement = Resolve($"El alcance «{Scope.Label}» no está disponible.",
                    Scopes.Where(choice => choice.IsAvailable && choice.Value != SelectionScope.SelectedViews)
                        .Select(choice => new SelectionReferenceChoice(choice.Value.ToString(), choice.Label)));
                _scope = Scopes.Single(choice => choice.Value.ToString() == replacement);
            }

            if (ShowsViews)
            {
                var selectedViews = new HashSet<long>();
                foreach (var saved in configuration.Views)
                {
                    var match = _views.FirstOrDefault(view => saved.UniqueId.Length > 0 &&
                        string.Equals(view.Item.UniqueId, saved.UniqueId, StringComparison.OrdinalIgnoreCase));
                    if (match == null || selectedViews.Contains(match.Item.Id))
                    {
                        var named = _views.Where(view => !selectedViews.Contains(view.Item.Id) &&
                            string.Equals(view.Label, saved.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                        if (named.Count == 1) match = named[0];
                        else
                        {
                            var replacement = Resolve($"No se pudo identificar la vista o lámina «{saved.Name}» en este proyecto.",
                                _views.Where(view => !selectedViews.Contains(view.Item.Id))
                                    .Select(view => new SelectionReferenceChoice(ViewKey(view.Item.Id), view.Label)));
                            match = _views.Single(view => ViewKey(view.Item.Id) == replacement);
                        }
                    }
                    selectedViews.Add(match.Item.Id);
                }
                foreach (var view in _views) view.IsSelected = selectedViews.Contains(view.Item.Id);
            }

            var categories = _service.GetCategories(Scope.Value, GetViewIds());
            var byKey = categories.ToDictionary(category => category.Key, StringComparer.Ordinal);
            foreach (var saved in configuration.Categories)
            {
                bool builtIn = long.TryParse(saved.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id < 0;
                if (!byKey.TryGetValue(saved.Key, out var category) ||
                    (!builtIn && !string.Equals(category.Name, saved.Name, StringComparison.OrdinalIgnoreCase)))
                {
                    string replacement = Resolve($"La categoría «{saved.Name}» no está disponible en este alcance.",
                        categories.Select(item => new SelectionReferenceChoice(item.Key, item.Name)));
                    category = byKey[replacement];
                }
                _markedCategories.Add(category.Key);
            }
            PopulateCategories(categories);

            var savedParameters = FilterConditions(configuration.Filter).Select(condition => condition.Parameter).ToList();
            var definitions = savedParameters.Count > 0 && CanMatch
                ? _service.GetParameters(Scope.Value, GetViewIds(), GetCategoryKeys())
                : Array.Empty<ParameterDefinition>();
            ValidateFilterDefinitions(savedParameters, definitions);
            BuildFilters(configuration.Filter, definitions);
        }
        catch (UnresolvedReferenceException error)
        {
            _mode = SelectionGroupMode.Disabled;
            _unresolved = configuration;
            ReferenceIssue = error.Message;
        }
        finally { _restoring = false; }

        AnalyzeCommand.NotifyCanExecuteChanged();
        ClearFiltersCommand.NotifyCanExecuteChanged();
    }

    private static string ViewKey(long id) => id.ToString(CultureInfo.InvariantCulture);

    private sealed class UnresolvedReferenceException : Exception
    {
        internal UnresolvedReferenceException(string message) : base(message) { }
    }

    private static void ValidateFilterDefinitions(IEnumerable<ParameterDefinition> savedParameters,
        IEnumerable<ParameterDefinition> availableParameters)
    {
        var available = availableParameters.ToDictionary(parameter => parameter.Identity, StringComparer.Ordinal);
        foreach (var saved in savedParameters)
        {
            // Keep the archived identity of a missing parameter so IsMissing retains its behavior.
            if (available.TryGetValue(saved.Identity, out var current) &&
                (current.Kind != saved.Kind || current.SpecId != saved.SpecId || current.UnitId != saved.UnitId))
                throw new InvalidOperationException($"El parámetro «{saved.Name}» usa otro tipo de dato o unidad.");
        }
    }

    private string DisplayName => string.IsNullOrWhiteSpace(Name) ? "Grupo sin nombre" : Name.Trim();

    internal IReadOnlyList<SelectionMatch> FindMatches()
    {
        try
        {
            return _service.FindMatches(Scope.Value, GetViewIds(), GetCategoryKeys(), GetFilter());
        }
        catch (Exception error)
        {
            throw new InvalidOperationException($"«{DisplayName}» · {error.Message}", error);
        }
    }

    private FilterNode GetFilter()
    {
        var filter = Filters.ToNode();
        foreach (var condition in FilterConditions(filter))
            if (condition.Parameter.Kind != ValueKind.Number) condition.NumericTolerance = 0;
        return filter;
    }

    private IReadOnlyCollection<long> GetViewIds() => ShowsViews
        ? _views.Where(view => view.IsSelected).Select(view => view.Item.Id).ToList()
        : Array.Empty<long>();

    private List<string> GetCategoryKeys() => _categories.Where(category => category.IsSelected)
        .Select(category => category.Item.Key).ToList();

    private void OnCategoryChecked(SelectionCategory category, bool marked)
    {
        if (marked) _markedCategories.Add(category.Key);
        else _markedCategories.Remove(category.Key);
        ConfigurationChanged();
    }

    private static void UpdateCategories(IEnumerable<SelectionChecklistItem<SelectionCategory>> choices, bool marked)
    {
        foreach (var category in choices) category.IsSelected = marked;
    }

    private void ConfigurationChanged()
    {
        OnPropertyChanged(nameof(CategorySummary));
        AnalyzeCommand.NotifyCanExecuteChanged();
        _changed();
    }

    private void FiltersChanged()
    {
        if (_restoring) return;
        ClearFiltersCommand.NotifyCanExecuteChanged();
        _changed();
    }

    private void Analyze()
    {
        var previous = Filters.ToNode();
        var definitions = _service.GetParameters(Scope.Value, GetViewIds(), GetCategoryKeys());
        BuildFilters(previous, definitions);
        _setStatus($"{definitions.Count:N0} parámetros disponibles para filtrar el grupo.");
    }

    private void BuildFilters(FilterNode previous, IReadOnlyList<ParameterDefinition> definitions)
    {
        var catalog = definitions.Concat(FilterConditions(previous).Select(condition => condition.Parameter))
            .GroupBy(parameter => parameter.Identity, StringComparer.Ordinal)
            .Select(group => group.First()).OrderBy(parameter => parameter.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(parameter => parameter.Scope).ToList();
        bool IsTagged(ParameterDefinition parameter) => parameter.Key.StartsWith(FilterEngine.TaggedParameterPrefix, StringComparison.Ordinal);
        var duplicateNames = new HashSet<(string, ParameterScope, bool)>(catalog
            .GroupBy(parameter => (parameter.Name, parameter.Scope, IsTagged(parameter)))
            .Where(group => group.Count() > 1).Select(group => group.Key));
        var parameters = catalog.Select(parameter =>
        {
            bool tagged = IsTagged(parameter);
            bool ambiguous = duplicateNames.Contains((parameter.Name, parameter.Scope, tagged));
            var source = tagged ? "Elemento etiquetado" : "";
            if (ambiguous) source = tagged ? $"{source} · {parameter.Key}" : parameter.Key;
            return new ParameterChoice(parameter, source, tagged || ambiguous, true);
        }).ToList();
        var choices = parameters.ToDictionary(choice => choice.Definition.Identity, StringComparer.Ordinal);
        var filters = new GroupEditor(parameters, FiltersChanged, onlyHost: true);
        RestoreFilters(filters, previous, choices);
        Filters = filters;
        FiltersChanged();
    }

    private static IEnumerable<FilterCondition> FilterConditions(FilterNode node)
    {
        if (node.Condition != null) yield return node.Condition;
        foreach (var child in node.Children)
            foreach (var condition in FilterConditions(child)) yield return condition;
    }

    private static void RestoreFilters(GroupEditor group, FilterNode node, IReadOnlyDictionary<string, ParameterChoice> choices)
    {
        group.MatchAll = node.MatchAll;
        foreach (var child in node.Children)
        {
            if (child.Condition is not { } condition)
            {
                RestoreFilters(group.AddGroup(), child, choices);
                continue;
            }
            var editor = group.AddCondition(choices[condition.Parameter.Identity]);
            editor.Operator = condition.Operator;
            editor.Value = condition.Value;
            editor.CaseSensitive = condition.CaseSensitive;
            editor.NumericTolerance = condition.NumericTolerance;
        }
    }

    private static bool ContainsSearch(string label, string search) =>
        label.IndexOf(search.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0;
}

public sealed class SelectionScopeChoice
{
    internal SelectionScopeChoice(SelectionScope value, string label, bool isAvailable = true)
    {
        Value = value;
        Label = label;
        IsAvailable = isAvailable;
    }

    public SelectionScope Value { get; }
    public string Label { get; }
    public bool IsAvailable { get; }
}

public sealed class SelectionChecklistItem<T> : ObservableObject
{
    private readonly Action<T, bool> _changed;
    private bool _isSelected;

    internal SelectionChecklistItem(T item, string label, bool isSelected, Action<T, bool> changed)
    {
        Item = item;
        Label = label;
        _isSelected = isSelected;
        _changed = changed;
    }

    public T Item { get; }
    public string Label { get; }
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value)) _changed(Item, value);
        }
    }
}
