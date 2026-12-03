using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using RevitCsvBridge.Core;
using Color = System.Windows.Media.Color;

namespace Kebimsky.Views;

public partial class TypeChangeWindow : Window
{
    private readonly ITypeChangeSession _session;
    private TypeChangeConfiguration _configuration = new()
    {
        Rules = new List<TypeChangeRule>
        {
            new()
            {
                Name = "Ejemplo · etiquetas de habitación",
                SourceFamily = "CSRT_Habitaciongeneral", SourceType = "2mm",
                TargetFamily = "CSRT_HabitacionStandar", TargetType = "2.5mm"
            }
        }
    };
    private readonly List<RuleListItem> _ruleItems = new();
    private List<ElementOperationRow> _rows = new();
    private List<ElementTypeChoice> _types = new();
    private List<Choice<long>> _categories = new();
    private List<TypeChangeViewChoice> _views = new();
    private ICollectionView? _viewView;
    private readonly List<CheckBox> _kindBoxes = new();
    private ICollectionView? _resultView;
    private TypeChangeRule? _current;
    private bool _loading = true;
    private bool _initialized;
    private bool _busy;
    private bool _closed;
    private bool _previewValid;
    private bool _filterRefreshQueued;
    private bool _bulkSelection;
    private int _revision;
    private string? _sourceFamilyForTypes;
    private string? _targetFamilyForTypes;
    private long? _categoryForTypes;

    public TypeChangeWindow(ITypeChangeSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        WpfWindowResources.Initialize(this, InitializeComponent, "views/typechangewindow.xaml");
        ScopeBox.ItemsSource = new[]
        {
            new Choice<ElementToolScope>(ElementToolScope.ActiveView, "Vista activa"),
            new Choice<ElementToolScope>(ElementToolScope.Selection, "Selección actual"),
            new Choice<ElementToolScope>(ElementToolScope.ActiveSheet, "Lámina activa con sus vistas"),
            new Choice<ElementToolScope>(ElementToolScope.SelectedViews, "Vistas y láminas marcadas"),
            new Choice<ElementToolScope>(ElementToolScope.Project, "Proyecto completo")
        };
        ScopeBox.SelectedValue = _configuration.Scope;
        foreach (var kind in TypeChangeViewKinds.All)
        {
            var box = new CheckBox { Content = kind.Value, Tag = kind.Key, IsChecked = true, Margin = new Thickness(0, 2, 14, 2) };
            box.Checked += ViewScopeOptionChanged;
            box.Unchecked += ViewScopeOptionChanged;
            _kindBoxes.Add(box);
            ViewKindsPanel.Children.Add(box);
        }
        SetViews(new List<TypeChangeViewChoice>());
        ResultStateBox.ItemsSource = new[] { "Todos", "Por cambiar", "Sin cambios", "Omitido", "Error", "Cambiado" };
        ResultStateBox.SelectedIndex = 0;
        EditorPanel.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(EditorTextChanged));
        Loaded += WindowLoaded;
        Closing += WindowClosing;
        Closed += WindowClosed;
        _session.ContextChanged += SessionContextChanged;
        _session.PreviewInvalidated += SessionPreviewInvalidated;
        _loading = false;
        RebuildRuleList(0);
        LoadViewScope();
        UpdateContext();
        UpdateResultCounts();
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        await RunAsync("Cargando tipos y estilos del proyecto…", async () =>
        {
            await LoadTypesAsync();
            if (_closed) return;
            await LoadViewsAsync();
            if (_closed) return;
            InferCategories();
            if (_configuration.Rules[0].CategoryId == null)
            {
                var category = _types.FirstOrDefault(t => t.SupportsRoomFields) ?? _types.FirstOrDefault();
                _configuration.Rules[0] = new TypeChangeRule
                {
                    Name = "Cambio 1", CategoryId = category?.CategoryId,
                    CategoryName = category?.Category ?? "", Field = RuleField.ElementName
                };
            }
            RebuildRuleList(0);
            StatusText.Text = "Elige una categoría y su reemplazo, o toma los datos de un elemento en Revit.";
        });
    }

    private async Task LoadTypesAsync()
    {
        var catalog = await _session.GetTypesAsync();
        if (_closed) return;
        _types = catalog;
        _categories = _types.GroupBy(t => t.CategoryId)
            .Select(group => new Choice<long>(group.Key, group.First().Category))
            .OrderBy(category => category.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        _loading = true;
        try { CategoryBox.ItemsSource = _categories; }
        finally { _loading = false; }
        _categoryForTypes = null;
        _sourceFamilyForTypes = null;
        _targetFamilyForTypes = null;
    }

    // Infer only an unambiguous intersection; retain unresolved legacy names.
    private int InferCategories()
    {
        int unresolved = 0;
        foreach (var rule in _configuration.Rules)
        {
            if (!rule.CategoryId.HasValue)
            {
                var destinations = _types.Where(t => Same(t.Family, rule.TargetFamily) && Same(t.Type, rule.TargetType))
                    .Select(t => t.CategoryId).Distinct().ToList();
                var sources = _types.Where(t =>
                        (string.IsNullOrWhiteSpace(rule.SourceFamily) || Same(t.Family, rule.SourceFamily)) &&
                        (string.IsNullOrWhiteSpace(rule.SourceType) || Same(t.Type, rule.SourceType)))
                    .Select(t => t.CategoryId).Distinct().ToList();
                var candidates = destinations.Intersect(sources).ToList();
                if (candidates.Count == 1) rule.CategoryId = candidates[0];
            }
            var category = _categories.FirstOrDefault(c => c.Value == rule.CategoryId);
            if (category != null) rule.CategoryName = category.Label;
            else if (rule.Enabled) unresolved++;
        }
        _configuration.Version = 2;
        return unresolved;
    }

    private void RebuildRuleList(int index)
    {
        _loading = true;
        _ruleItems.Clear();
        for (int i = 0; i < _configuration.Rules.Count; i++)
            _ruleItems.Add(new RuleListItem(_configuration.Rules[i], i + 1));
        RulesList.ItemsSource = null;
        RulesList.ItemsSource = _ruleItems;
        RulesList.SelectedIndex = _ruleItems.Count == 0 ? -1 : Math.Max(0, Math.Min(index, _ruleItems.Count - 1));
        _loading = false;
        LoadEditor((RulesList.SelectedItem as RuleListItem)?.Rule);
    }

    private void LoadEditor(TypeChangeRule? rule)
    {
        _loading = true;
        try
        {
            _current = rule;
            EditorPanel.IsEnabled = rule != null;
            RuleNameBox.Text = rule?.Name ?? "";
            EnabledBox.IsChecked = rule?.Enabled ?? false;
            CategoryBox.SelectedValue = rule?.CategoryId;
            SourceFamilyBox.Text = rule?.SourceFamily ?? "";
            SourceTypeBox.Text = rule?.SourceType ?? "";
            TargetFamilyBox.Text = rule?.TargetFamily ?? "";
            TargetTypeBox.Text = rule?.TargetType ?? "";
            ParameterBox.Text = rule?.ParameterName ?? "";
            IncludeBox.Text = rule?.IncludeText ?? "";
            ExcludeBox.Text = rule?.ExcludeText ?? "";
            MatchAllBox.IsChecked = rule?.MatchAll ?? false;
            TargetChoiceBox.SelectedIndex = -1;
            _sourceFamilyForTypes = null;
            _targetFamilyForTypes = null;
            UpdateCatalogChoices(false);
            UpdateFields();
            ConditionsExpander.IsExpanded = HasConditions(rule);
        }
        finally { _loading = false; }
        UpdateSummary();
        UpdateControls();
    }

    private void ReadEditor()
    {
        if (_loading || _current == null) return;
        _current.Name = RuleNameBox.Text;
        _current.Enabled = EnabledBox.IsChecked == true;
        _current.SourceFamily = SourceFamilyBox.Text;
        _current.SourceType = SourceTypeBox.Text;
        _current.TargetFamily = TargetFamilyBox.Text;
        _current.TargetType = TargetTypeBox.Text;
        if (FieldBox.SelectedValue is RuleField field) _current.Field = field;
        _current.ParameterName = ParameterBox.Text;
        _current.IncludeText = IncludeBox.Text;
        _current.ExcludeText = ExcludeBox.Text;
        _current.MatchAll = MatchAllBox.IsChecked == true;
        _loading = true;
        try
        {
            UpdateCatalogChoices(false);
            UpdateParameterEnabled();
            _current.SourceType = SourceTypeBox.Text;
            _current.TargetType = TargetTypeBox.Text;
        }
        finally { _loading = false; }
        foreach (var item in _ruleItems) item.Refresh();
        UpdateSummary();
    }

    private List<ElementTypeChoice> CategoryTypes() => _current?.CategoryId is long category
        ? _types.Where(t => t.CategoryId == category).ToList() : new List<ElementTypeChoice>();

    private void UpdateCatalogChoices(bool clearIncompatible)
    {
        var types = CategoryTypes();
        long? category = _current?.CategoryId;
        if (_categoryForTypes != category || clearIncompatible || SourceFamilyBox.ItemsSource == null)
        {
            _categoryForTypes = category;
            _sourceFamilyForTypes = null;
            _targetFamilyForTypes = null;
            var families = types.Select(t => t.Family).Distinct(StringComparer.Ordinal).OrderBy(f => f).ToList();
            SetChoices(SourceFamilyBox, families, clearIncompatible);
            SetChoices(TargetFamilyBox, families, clearIncompatible);
            TargetChoiceBox.ItemsSource = types;
            TargetChoiceBox.SelectedIndex = -1;
        }
        FilterTypes(SourceFamilyBox, SourceTypeBox, types, ref _sourceFamilyForTypes, clearIncompatible);
        FilterTypes(TargetFamilyBox, TargetTypeBox, types, ref _targetFamilyForTypes, clearIncompatible);
        SourceFamilyBox.IsEnabled = TargetFamilyBox.IsEnabled = SourceTypeBox.IsEnabled =
            TargetTypeBox.IsEnabled = TargetChoiceBox.IsEnabled = types.Count > 0;
        CategoryHintText.Text = category == null ? "Selecciona la categoría de este cambio." :
            types.Count == 0 ? "Esta categoría no tiene tipos o estilos disponibles. Elige otra o actualiza el catálogo." :
            $"{types.Count} tipos o estilos disponibles en esta categoría.";
    }

    private static void SetChoices(ComboBox box, IList<string> choices, bool clearIncompatible)
    {
        string text = box.Text;
        box.ItemsSource = choices;
        box.Text = clearIncompatible && !choices.Any(choice => Same(choice, text)) ? "" : text;
    }

    private static void FilterTypes(ComboBox familyBox, ComboBox typeBox, List<ElementTypeChoice> types,
        ref string? previousFamily, bool clearIncompatible)
    {
        string family = familyBox.Text;
        if (previousFamily == family && !clearIncompatible) return;
        bool changed = previousFamily != null && previousFamily != family;
        previousFamily = family;
        var choices = types.Where(t => string.IsNullOrWhiteSpace(family) || Same(t.Family, family))
            .Select(t => t.Type).Distinct(StringComparer.Ordinal).OrderBy(t => t).ToList();
        SetChoices(typeBox, choices, clearIncompatible || changed);
    }

    private bool SupportsRoomFields(TypeChangeRule? rule) => rule?.CategoryId is long category &&
        _types.Any(t => t.CategoryId == category && t.SupportsRoomFields);
    private static bool IsRoomField(RuleField field) => field == RuleField.RoomName ||
        field == RuleField.RoomNumber || field == RuleField.RoomDepartment;
    private static bool HasConditions(TypeChangeRule? rule) => rule != null &&
        (!string.IsNullOrWhiteSpace(rule.IncludeText) || !string.IsNullOrWhiteSpace(rule.ExcludeText));
    private static bool Same(string a, string b) => TypeRuleEngine.Normalize(a) == TypeRuleEngine.Normalize(b);

    private void UpdateFields()
    {
        var fields = new List<Choice<RuleField>>();
        if (SupportsRoomFields(_current))
        {
            fields.Add(new Choice<RuleField>(RuleField.RoomName, "Nombre de habitación"));
            fields.Add(new Choice<RuleField>(RuleField.RoomNumber, "Número de habitación"));
            fields.Add(new Choice<RuleField>(RuleField.RoomDepartment, "Departamento de habitación"));
        }
        fields.Add(new Choice<RuleField>(RuleField.ElementName, "Nombre del elemento"));
        fields.Add(new Choice<RuleField>(RuleField.InstanceParameter, "Parámetro de instancia"));
        fields.Add(new Choice<RuleField>(RuleField.TypeParameter, "Parámetro de tipo"));
        if (_current != null && _current.CategoryId.HasValue && _types.Count > 0 &&
            !fields.Any(f => f.Value == _current.Field) && !HasConditions(_current))
            _current.Field = RuleField.ElementName;
        FieldBox.ItemsSource = fields;
        FieldBox.SelectedValue = _current?.Field ?? RuleField.ElementName;
        ConditionHintText.Text = SupportsRoomFields(_current)
            ? "Ejemplo: cambiar las etiquetas cuyo nombre de habitación contiene BAÑO."
            : "Filtra por el nombre o por parámetros del propio elemento o de su tipo.";
        if (_current != null && IsRoomField(_current.Field) && HasConditions(_current) && !SupportsRoomFields(_current))
            ConditionHintText.Text = "La condición guardada usa datos de habitación. Elige un dato compatible con esta categoría antes de revisar.";
        UpdateParameterEnabled();
    }

    private void UpdateParameterEnabled() => ParameterBox.IsEnabled =
        FieldBox.SelectedValue is RuleField field && (field == RuleField.InstanceParameter || field == RuleField.TypeParameter);

    private void UpdateSummary()
    {
        if (_current == null) { ChangeSummaryText.Text = "Añade un cambio para empezar."; return; }
        string origin = (string.IsNullOrWhiteSpace(_current.SourceFamily) ? "Cualquier familia" : _current.SourceFamily) +
            " : " + (string.IsNullOrWhiteSpace(_current.SourceType) ? "cualquier tipo" : _current.SourceType);
        string target = string.IsNullOrWhiteSpace(_current.TargetFamily) || string.IsNullOrWhiteSpace(_current.TargetType)
            ? "elige la nueva familia y el nuevo tipo" : _current.TargetFamily + " : " + _current.TargetType;
        string condition = "Todos los elementos que coincidan dentro del alcance elegido.";
        if (HasConditions(_current))
        {
            string label = (FieldBox.SelectedItem as Choice<RuleField>)?.Label ?? "Elige un dato compatible";
            condition = label;
            if (!string.IsNullOrWhiteSpace(_current.IncludeText))
                condition += " contiene " + (_current.MatchAll ? "todos: " : "alguno: ") + _current.IncludeText.Replace('\n', ' ');
            if (!string.IsNullOrWhiteSpace(_current.ExcludeText)) condition += ". Excluir: " + _current.ExcludeText.Replace('\n', ' ');
        }
        ChangeSummaryText.Text = (_current.CategoryId == null ? "Falta elegir categoría" : _current.CategoryName) +
            "\n" + origin + "  →  " + target + "\n" + (!_current.Enabled ? "Este cambio está desactivado." : condition);
    }

    private void InvalidatePreview(string message = "La configuración cambió. Pulsa Actualizar / revisar cambios antes de aplicar.")
    {
        if (_loading || _closed) return;
        _revision++;
        _previewValid = false;
        StatusText.Text = message;
        UpdateContext();
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _current == null) return;
        var category = CategoryBox.SelectedItem as Choice<long>;
        _current.CategoryId = category?.Value;
        _current.CategoryName = category?.Label ?? "";
        _loading = true;
        try { UpdateCatalogChoices(true); UpdateFields(); }
        finally { _loading = false; }
        ReadEditor();
        InvalidatePreview();
    }

    private void EditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ReadEditor();
        InvalidatePreview();
    }
    private void EditorCheckChanged(object sender, RoutedEventArgs e) { if (!_loading) { ReadEditor(); InvalidatePreview(); } }
    private void EditorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (sender is ComboBox box && box.IsEditable && box.SelectedItem is string selected)
        {
            _loading = true;
            box.Text = selected;
            _loading = false;
        }
        ReadEditor();
        InvalidatePreview();
    }
    private void TargetChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TargetChoiceBox.SelectedItem is not ElementTypeChoice choice) return;
        _loading = true;
        TargetFamilyBox.Text = choice.Family;
        TargetTypeBox.Text = choice.Type;
        _targetFamilyForTypes = null;
        _loading = false;
        ReadEditor();
        InvalidatePreview();
    }
    private void ScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _configuration.Scope = ScopeBox.SelectedValue is ElementToolScope scope ? scope : ElementToolScope.ActiveView;
        UpdateViewScopePanel();
        InvalidatePreview();
    }

    // ---- Lámina activa / vistas marcadas ----

    /// <summary>Reads views from Revit. Views selected in Revit replace the marks; otherwise the marks are kept.</summary>
    private async Task<int> LoadViewsAsync()
    {
        var catalog = await _session.GetViewsAsync();
        if (_closed) return 0;
        int fromRevit = catalog.Count(view => view.Selected);
        if (fromRevit == 0)
        {
            var kept = new HashSet<string>(_configuration.Views, StringComparer.Ordinal);
            foreach (var view in catalog) view.Selected = kept.Contains(view.UniqueId);
        }
        SetViews(catalog);
        if (catalog.Any(view => view.Selected && !view.IsSheet)) OnlySheetsBox.IsChecked = false;
        ReadViewScope();
        return fromRevit;
    }

    private void SetViews(List<TypeChangeViewChoice> views)
    {
        foreach (var view in _views) view.PropertyChanged -= ViewPropertyChanged;
        _views = views;
        foreach (var view in _views) view.PropertyChanged += ViewPropertyChanged;
        _viewView = CollectionViewSource.GetDefaultView(_views);
        _viewView.Filter = FilterView;
        ViewList.ItemsSource = _viewView;
        UpdateViewCount();
    }

    /// <summary>Marks the configured views that exist in this project; returns how many were not found.</summary>
    private int ApplyConfiguredViews()
    {
        var wanted = new HashSet<string>(_configuration.Views, StringComparer.Ordinal);
        bool loading = _loading;
        _loading = true;
        try { foreach (var view in _views) view.Selected = wanted.Contains(view.UniqueId); }
        finally { _loading = loading; }
        int missing = wanted.Count(id => !_views.Any(view => view.UniqueId == id));
        if (_views.Any(view => view.Selected && !view.IsSheet)) OnlySheetsBox.IsChecked = false;
        return _views.Count == 0 ? 0 : missing;
    }

    private void LoadViewScope()
    {
        bool loading = _loading;
        _loading = true;
        try
        {
            var kinds = new HashSet<string>(_configuration.ViewKinds, StringComparer.Ordinal);
            foreach (var box in _kindBoxes) box.IsChecked = kinds.Count == 0 || kinds.Contains((string)box.Tag);
            OwnedOnlyBox.IsChecked = _configuration.ViewOwnedOnly;
        }
        finally { _loading = loading; }
        UpdateViewScopePanel();
    }

    private void ReadViewScope()
    {
        if (_views.Count > 0) _configuration.Views = _views.Where(view => view.Selected).Select(view => view.UniqueId).ToList();
        var checkedKinds = _kindBoxes.Where(box => box.IsChecked == true).Select(box => (string)box.Tag).ToList();
        // All kinds marked is stored as "no filter", so new kinds of view are not silently excluded.
        _configuration.ViewKinds = checkedKinds.Count == _kindBoxes.Count ? new List<string>() : checkedKinds;
        _configuration.ViewOwnedOnly = OwnedOnlyBox.IsChecked == true;
        UpdateViewCount();
        UpdateViewScopePanel();
    }

    private void UpdateViewScopePanel()
    {
        if (ViewScopePanel == null) return;
        var scope = _configuration.Scope;
        bool list = scope == ElementToolScope.SelectedViews;
        ViewScopePanel.Visibility = TypeChangeConfiguration.UsesViewList(scope) ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        ViewListPanel.Visibility = list ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        ViewListColumn.Width = list ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ViewGapColumn.Width = new GridLength(list ? 16 : 0);
        int kinds = _kindBoxes.Count(box => box.IsChecked == true);
        ViewScopeHintText.Text = (list
                ? "Se revisan las vistas marcadas y las colocadas en cada lámina marcada."
                : "Se usa la lámina abierta en Revit al pulsar Actualizar, con sus vistas colocadas.") + " " +
            (kinds == 0 ? "Marca al menos un tipo de vista." :
                kinds == _kindBoxes.Count ? "Se incluyen todos los tipos de vista." : kinds == 1 ? "Solo 1 tipo de vista." : $"Solo {kinds} tipos de vista.");
        OwnedOnlyHintText.Text = OwnedOnlyBox.IsChecked == true
            ? "Solo se cambian elementos que pertenecen a esas vistas. Las puertas, muros y demás elementos de modelo no entran."
            : "También entran elementos de modelo visibles en esas vistas (puertas, muros…). Cambiar su tipo afecta a todo el proyecto, no solo a esas vistas.";
        OwnedOnlyHintText.Foreground = new SolidColorBrush(OwnedOnlyBox.IsChecked == true ? Color.FromRgb(83, 108, 124) : Color.FromRgb(156, 90, 0));
    }

    private bool FilterView(object item)
    {
        if (item is not TypeChangeViewChoice view) return false;
        if (OnlySheetsBox.IsChecked == true && !view.IsSheet) return false;
        string query = TypeRuleEngine.Normalize(ViewSearchBox.Text);
        return query.Length == 0 ||
            TypeRuleEngine.Normalize(view.Label + " " + view.Details).IndexOf(query, StringComparison.Ordinal) >= 0;
    }

    private void UpdateViewCount()
    {
        if (ViewCountText == null) return;
        int marked = _views.Count(view => view.Selected);
        int visible = _viewView?.Cast<TypeChangeViewChoice>().Count() ?? 0;
        int hidden = _views.Count(view => view.Selected && !FilterView(view));
        ViewCountText.Text = $"{marked} marcadas · {visible} de {_views.Count} en la lista" + (hidden > 0 ? $" · {hidden} marcadas ocultas" : "");
        ViewCountText.ToolTip = hidden > 0 ? "Hay vistas marcadas que el filtro de la lista no muestra; también se revisan." : null;
    }

    private void ViewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TypeChangeViewChoice.Selected) || _loading || _closed) return;
        ReadViewScope();
        InvalidatePreview();
    }
    private void ViewFilterChanged(object sender, TextChangedEventArgs e) { _viewView?.Refresh(); UpdateViewCount(); }
    private void ViewFilterCheckChanged(object sender, RoutedEventArgs e) { _viewView?.Refresh(); UpdateViewCount(); }
    private void ViewScopeOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ReadViewScope();
        InvalidatePreview();
    }
    private void MarkViewsClick(object sender, RoutedEventArgs e) => MarkViews(_viewView?.Cast<TypeChangeViewChoice>().ToList() ?? new List<TypeChangeViewChoice>(), true);
    private void ClearViewsClick(object sender, RoutedEventArgs e) => MarkViews(_views, false);
    private void MarkViews(IEnumerable<TypeChangeViewChoice> views, bool selected)
    {
        if (_busy) return;
        _loading = true;
        try { foreach (var view in views) view.Selected = selected; }
        finally { _loading = false; }
        ReadViewScope();
        InvalidatePreview();
    }
    private async void ReloadViewsClick(object sender, RoutedEventArgs e)
    {
        await RunAsync("Leyendo vistas y láminas del proyecto…", async () =>
        {
            int fromRevit = await LoadViewsAsync();
            if (_closed) return;
            InvalidatePreview(fromRevit > 0
                ? $"Se marcaron {fromRevit} vistas o láminas seleccionadas en Revit. Actualiza la revisión."
                : "No hay vistas, láminas ni ventanas gráficas seleccionadas en Revit; se conservan las marcas.");
        });
    }
    private void RuleSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ReadEditor();
        LoadEditor((RulesList.SelectedItem as RuleListItem)?.Rule);
    }
    private void AddRuleClick(object sender, RoutedEventArgs e)
    {
        ReadEditor();
        _configuration.Rules.Add(new TypeChangeRule { Name = "Cambio " + (_configuration.Rules.Count + 1), Field = RuleField.ElementName });
        RebuildRuleList(_configuration.Rules.Count - 1);
        InvalidatePreview();
    }
    private void RemoveRuleClick(object sender, RoutedEventArgs e)
    {
        int index = RulesList.SelectedIndex;
        if (index < 0) return;
        _configuration.Rules.RemoveAt(index);
        RebuildRuleList(index);
        InvalidatePreview();
    }
    private void MoveRule(int direction)
    {
        ReadEditor();
        int index = RulesList.SelectedIndex, next = index + direction;
        if (index < 0 || next < 0 || next >= _configuration.Rules.Count) return;
        var rule = _configuration.Rules[index];
        _configuration.Rules.RemoveAt(index);
        _configuration.Rules.Insert(next, rule);
        RebuildRuleList(next);
        InvalidatePreview();
    }
    private void MoveUpClick(object sender, RoutedEventArgs e) => MoveRule(-1);
    private void MoveDownClick(object sender, RoutedEventArgs e) => MoveRule(1);

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Importar reglas de cambio", Filter = "Configuración JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _configuration = TypeChangeStore.Load(dialog.FileName);
            int unresolved = InferCategories();
            _loading = true;
            ScopeBox.SelectedValue = _configuration.Scope;
            _loading = false;
            int missingViews = ApplyConfiguredViews();
            LoadViewScope();
            ReadViewScope();
            RebuildRuleList(0);
            string message = unresolved == 0
                ? "Configuración importada. Revisa las reglas y actualiza los resultados."
                : $"Configuración importada. Selecciona la categoría de {unresolved} cambios; sus nombres originales se conservaron.";
            if (missingViews > 0) message += $" {missingViews} vistas o láminas marcadas no existen en este proyecto y se quitaron de la lista.";
            InvalidatePreview(message);
        }
        catch (Exception error) { ShowError(error); }
    }
    private void ExportClick(object sender, RoutedEventArgs e)
    {
        ReadEditor();
        try
        {
            ValidateConfiguration();
            var dialog = new SaveFileDialog { Title = "Exportar reglas de cambio", Filter = "Configuración JSON (*.json)|*.json", FileName = "Kebimsky-reglas-tipos.json", AddExtension = true, DefaultExt = ".json", OverwritePrompt = true };
            if (dialog.ShowDialog(this) != true) return;
            TypeChangeStore.Save(dialog.FileName, _configuration);
            StatusText.Text = "Configuración exportada: " + dialog.FileName;
        }
        catch (Exception error) { ShowError(error); }
    }
    private void ValidateConfiguration()
    {
        _configuration.Version = 2;
        TypeChangeStore.Validate(_configuration);
        if (!_configuration.Rules.Any(rule => rule.Enabled)) throw new InvalidOperationException("Activa al menos un cambio antes de revisar.");
        if (TypeChangeConfiguration.UsesViewList(_configuration.Scope))
        {
            if (_kindBoxes.All(box => box.IsChecked != true)) throw new InvalidOperationException("Marca al menos un tipo de vista que incluir.");
            if (_configuration.Scope == ElementToolScope.SelectedViews && _configuration.Views.Count == 0)
                throw new InvalidOperationException("Marca al menos una vista o lámina en la lista.");
        }
        foreach (var rule in _configuration.Rules.Where(rule => rule.Enabled))
        {
            if (!_categories.Any(category => category.Value == rule.CategoryId))
                throw new InvalidOperationException("Selecciona una categoría disponible para «" + rule.Name + "».");
            if (IsRoomField(rule.Field) && HasConditions(rule) && !SupportsRoomFields(rule))
                throw new InvalidOperationException("Elige un dato de condición compatible con la categoría de «" + rule.Name + "».");
        }
    }
    private async void RefreshTypesClick(object sender, RoutedEventArgs e)
    {
        ReadEditor();
        InvalidatePreview();
        await RunAsync("Actualizando el catálogo de tipos y estilos…", async () =>
        {
            int index = RulesList.SelectedIndex;
            await LoadTypesAsync();
            if (_closed) return;
            InferCategories();
            RebuildRuleList(index);
            StatusText.Text = "Catálogo actualizado. Pulsa Actualizar / revisar cambios para comprobar las reglas.";
        });
    }
    private async void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ReadEditor();
        InvalidatePreview();
        await RunAsync("Revisando los elementos del alcance actual…", async () =>
        {
            ValidateConfiguration();
            int revision = _revision;
            var rows = await _session.PreviewAsync(_configuration);
            if (_closed) return;
            SetRows(rows);
            _previewValid = revision == _revision;
            Tabs.SelectedItem = PreviewTab;
            int pending = _rows.Count(row => row.Status == "Por cambiar");
            StatusText.Text = _previewValid
                ? $"{_rows.Count} elementos revisados · {pending} por cambiar · {_rows.Count(row => row.Status == "Error")} con error. " +
                    (pending == 0 ? "Revisa los motivos o cambia el alcance." : "Puedes navegar por Revit sin perder esta revisión.")
                : "El modelo cambió durante la revisión. Actualiza los resultados antes de aplicar.";
        });
    }
    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        CommitGridEdit();
        if (_busy || !_previewValid || !_session.IsAvailable) return;
        var marked = _rows.Where(row => row.Selected && row.Status == "Por cambiar").ToList();
        int count = marked.Count;
        if (count == 0) { StatusText.Text = "Marca al menos una fila con estado «Por cambiar»."; return; }
        int hidden = marked.Count(row => !FilterResult(row));
        string[] warnings = marked.Select(row => row.Warning).Where(warning => warning.Length > 0).Distinct().ToArray();
        string message = $"Se cambiará el tipo o estilo de {count} elementos revisados." +
            (hidden > 0 ? $"\n{hidden} de ellos están ocultos por los filtros actuales." : "") +
            (warnings.Length > 0 ? "\n\n" + string.Join("\n", warnings) : "") + "\n\n¿Aplicar los cambios marcados?";
        if (MessageBox.Show(this, message, "Kebimsky · Confirmar cambios", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await RunAsync("Aplicando los cambios marcados…", async () =>
        {
            try
            {
                int changed = await _session.ApplyAsync(_configuration, _rows);
                if (_closed) return;
                RefreshResults();
                StatusText.Text = $"Se cambiaron {changed} elementos. Puedes deshacer en Revit. Actualiza la revisión para continuar.";
            }
            finally { _previewValid = false; }
        });
    }

    private async void PickSourceClick(object sender, RoutedEventArgs e) => await PickAsync(false);
    private async void PickTargetClick(object sender, RoutedEventArgs e) => await PickAsync(true);
    private async Task PickAsync(bool target)
    {
        if (_busy || _current == null) return;
        ReadEditor();
        await RunAsync("Selecciona un elemento en Revit; pulsa Esc para cancelar.", async () =>
        {
            ElementTypeChoice? choice;
            bool wasVisible = IsVisible;
            if (wasVisible) Hide();
            try { choice = await _session.PickTypeAsync(); }
            finally { if (!_closed && wasVisible) { Show(); Activate(); } }
            if (_closed) return;
            if (choice == null) { StatusText.Text = "Selección cancelada. La configuración se conserva."; return; }
            if (target && _current!.CategoryId.HasValue && _current.CategoryId != choice.CategoryId)
                throw new InvalidOperationException("El reemplazo debe pertenecer a «" + _current.CategoryName + "». Selecciona un elemento de esa categoría.");
            if (!_types.Any(t => t.CategoryId == choice.CategoryId && t.Family == choice.Family && t.Type == choice.Type))
            {
                await LoadTypesAsync();
                if (_closed) return;
                if (!_types.Any(t => t.CategoryId == choice.CategoryId && t.Family == choice.Family && t.Type == choice.Type))
                    throw new InvalidOperationException("El tipo seleccionado ya no está disponible. Actualiza las familias y vuelve a seleccionarlo.");
            }
            _loading = true;
            try
            {
                bool categoryChanged = _current!.CategoryId != choice.CategoryId;
                _current.CategoryId = choice.CategoryId;
                _current.CategoryName = choice.Category;
                CategoryBox.SelectedValue = choice.CategoryId;
                UpdateCatalogChoices(categoryChanged);
                if (target) { TargetFamilyBox.Text = choice.Family; TargetTypeBox.Text = choice.Type; _targetFamilyForTypes = null; }
                else { SourceFamilyBox.Text = choice.Family; SourceTypeBox.Text = choice.Type; _sourceFamilyForTypes = null; }
                UpdateFields();
            }
            finally { _loading = false; }
            ReadEditor();
            InvalidatePreview("Datos tomados del elemento. Revisa el reemplazo y actualiza los resultados.");
        });
    }
    private async void LocateClick(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is not ElementOperationRow row || _busy) return;
        await RunAsync("Localizando el elemento " + row.Id + "…", async () =>
        {
            await _session.LocateAsync(row.UniqueId);
            if (_closed) return;
            StatusText.Text = "Elemento " + row.Id + " localizado. Se conservan el conjunto revisado y las filas marcadas.";
        });
    }

    private void SetRows(List<ElementOperationRow> rows)
    {
        foreach (var row in _rows) row.PropertyChanged -= RowPropertyChanged;
        _rows = rows;
        foreach (var row in _rows) row.PropertyChanged += RowPropertyChanged;
        _resultView = CollectionViewSource.GetDefaultView(_rows);
        _resultView.Filter = FilterResult;
        PreviewGrid.ItemsSource = _resultView;
        RefreshResults();
    }
    private bool FilterResult(object item)
    {
        if (item is not ElementOperationRow row) return false;
        if (OnlySelectedBox.IsChecked == true && !row.Selected) return false;
        string state = ResultStateBox.SelectedItem as string ?? "Todos";
        if (state != "Todos" && row.Status != state) return false;
        string query = TypeRuleEngine.Normalize(SearchBox.Text);
        if (query.Length == 0) return true;
        return TypeRuleEngine.Normalize(string.Join(" ", row.Id, row.Category, row.ViewName, row.ElementName, row.RoomName,
            row.Source, row.Destination, row.Rule, row.Status, row.Reason)).IndexOf(query, StringComparison.Ordinal) >= 0;
    }
    private void ResultFilterChanged(object sender, TextChangedEventArgs e) { if (!_loading) RefreshResults(); }
    private void ResultStateChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) RefreshResults(); }
    private void ResultCheckChanged(object sender, RoutedEventArgs e) { if (!_loading) RefreshResults(); }
    private void ResultSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateControls();
    private void RowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ElementOperationRow.Selected) || _bulkSelection || _closed || _filterRefreshQueued) return;
        _filterRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _filterRefreshQueued = false;
            if (!_closed) RefreshResults();
        }));
    }
    private void RefreshResults()
    {
        if (_closed || PreviewGrid == null) return;
        CommitGridEdit();
        _resultView?.Refresh();
        UpdateResultCounts();
        UpdateControls();
    }
    private void CommitGridEdit()
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
    }
    private void UpdateResultCounts()
    {
        if (ResultCountText == null) return;
        int visible = _resultView?.Cast<ElementOperationRow>().Count() ?? 0;
        int selected = _rows.Count(row => row.Selected && row.Status == "Por cambiar");
        ResultCountText.Text = $"{visible} visibles · {selected} marcados de {_rows.Count} revisados";
        RuleResultsText.Text = _rows.Count == 0 ? "Genera una revisión para ver el resumen." :
            string.Join("\n", _rows.GroupBy(row => string.IsNullOrWhiteSpace(row.Rule) ? "Sin regla aplicada" : row.Rule)
                .Select(group => group.Key + ": " + string.Join(" · ", group.GroupBy(row => row.Status)
                    .Select(state => state.Count() + " " + state.Key.ToLowerInvariant()))));
    }
    private void SelectAllClick(object sender, RoutedEventArgs e) => SelectRows(true);
    private void SelectNoneClick(object sender, RoutedEventArgs e) => SelectRows(false);
    private void SelectRows(bool selected)
    {
        if (_busy) return;
        CommitGridEdit();
        var visible = _resultView?.Cast<ElementOperationRow>().ToList() ?? new List<ElementOperationRow>();
        _bulkSelection = true;
        try { foreach (var row in visible) row.Selected = selected && row.Status == "Por cambiar"; }
        finally { _bulkSelection = false; }
        RefreshResults();
    }

    private async Task RunAsync(string status, Func<Task> action)
    {
        if (_busy || _closed) return;
        if (!_session.IsAvailable) { UpdateContext(); return; }
        _busy = true;
        StatusText.Text = status;
        UpdateControls();
        try { await action(); }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { _busy = false; if (!_closed) { UpdateContext(); UpdateControls(); } }
    }
    private void UpdateControls()
    {
        if (Tabs == null || ApplyButton == null) return;
        Tabs.IsEnabled = Toolbar.IsEnabled = ViewScopePanel.IsEnabled = !_busy;
        ReloadViewsButton.IsEnabled = !_busy && _session.IsAvailable;
        CloseButton.IsEnabled = !_busy;
        PreviewButton.IsEnabled = !_busy && _initialized && _session.IsAvailable;
        ApplyButton.IsEnabled = !_busy && _previewValid && _session.IsAvailable &&
            _rows.Any(row => row.Selected && row.Status == "Por cambiar");
        LocateButton.IsEnabled = !_busy && _session.IsAvailable && PreviewGrid.SelectedItem is ElementOperationRow;
        PickSourceButton.IsEnabled = PickTargetButton.IsEnabled = !_busy && _session.IsAvailable && _current != null;
    }
    private void UpdateContext()
    {
        if (_closed) return;
        bool available = _session.IsAvailable;
        ContextText.Text = "Proyecto: " + _session.DocumentTitle + (available
            ? " · Puedes seguir usando Revit. Actualizar captura la vista o selección que tengas en ese momento."
            : " · Herramienta en pausa. Vuelve a este proyecto para continuar; tus reglas y checks se conservan.");
        bool needsReview = _rows.Count > 0 && !_previewValid;
        if (needsReview) ContextText.Text += "\nResultados pendientes de actualizar. Se conservan los checks, pero Aplicar está deshabilitado.";
        ContextBanner.Background = new SolidColorBrush(available && !needsReview ? Color.FromRgb(232, 239, 246) : Color.FromRgb(255, 241, 210));
        UpdateControls();
    }
    private void SessionContextChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(UpdateContext)); return; }
        UpdateContext();
    }
    private void SessionPreviewInvalidated(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => SessionPreviewInvalidated(sender, e))); return; }
        InvalidatePreview("El modelo cambió. Tus checks se conservan, pero debes actualizar los resultados antes de aplicar.");
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (!_busy) return;
        e.Cancel = true;
        StatusText.Text = "Espera a que termine la operación; si estás seleccionando en Revit, pulsa Esc para cancelar.";
    }
    private void WindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _session.ContextChanged -= SessionContextChanged;
        _session.PreviewInvalidated -= SessionPreviewInvalidated;
        foreach (var row in _rows) row.PropertyChanged -= RowPropertyChanged;
        foreach (var view in _views) view.PropertyChanged -= ViewPropertyChanged;
        _session.Dispose();
    }
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    internal void CloseForShutdown()
    {
        if (_closed) return;
        // Revit shutdown must also dispose a session whose request is still queued.
        _busy = false;
        Close();
    }
    private void ShowError(Exception error)
    {
        Diagnostics.Write("Cambio de familia y tipo", error);
        StatusText.Text = error.Message;
        MessageBox.Show(this, error.Message, "Kebimsky · Revisar configuración", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    private sealed class Choice<T>
    {
        public Choice(T value, string label) { Value = value; Label = label; }
        public T Value { get; }
        public string Label { get; }
    }
    private sealed class RuleListItem : INotifyPropertyChanged
    {
        public RuleListItem(TypeChangeRule rule, int number) { Rule = rule; Number = number; }
        public TypeChangeRule Rule { get; }
        private int Number { get; }
        public string Label => Number + ". " + (Rule.Enabled ? "" : "[Inactivo] ") +
            (string.IsNullOrWhiteSpace(Rule.Name) ? "Sin nombre" : Rule.Name) + "\n" +
            (Rule.CategoryId.HasValue ? Rule.CategoryName : "Elegir categoría");
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
    }
}
