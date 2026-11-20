using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Win32;
using RevitCsvBridge.Core;

namespace Kebimsky.Views;

public partial class RoomTagCleanupWindow : Window
{
    private readonly ITagCleanupSession _session;
    private CleanupRuleConfiguration _configuration = new();
    private List<ElementTypeChoice> _catalog = new();
    private List<TagCleanupRow> _rows = new();
    private ListCollectionView? _results;
    private HashSet<TagCleanupRow> _safeRows = new();
    private bool _updatingEditor = true;
    private bool _updatingMarks;
    private bool _busy;
    private bool _closed;
    private bool _previewValid;
    private int _previewRevision;

    public RoomTagCleanupWindow(ITagCleanupSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        WpfWindowResources.Initialize(this, InitializeComponent, "views/roomtagcleanupwindow.xaml");
        RebuildRuleList(0);
        _session.ContextChanged += SessionContextChanged;
        _session.PreviewInvalidated += SessionPreviewInvalidated;
        Loaded += WindowLoaded;
        Closed += WindowClosed;
        RefreshControls();
    }

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= WindowLoaded;
        if (!_session.IsAvailable) return;
        SetBusy(true);
        try
        {
            var catalog = await _session.GetTypesAsync();
            if (_closed) return;
            _catalog = catalog;
            RebuildRuleList(RulesList.SelectedIndex);
        }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { if (!_closed) SetBusy(false); }
    }

    private CleanupRule? ActiveRule => (RulesList.SelectedItem as RuleItem)?.Rule;

    private void RebuildRuleList(int selectedIndex)
    {
        _updatingEditor = true;
        RulesList.ItemsSource = _configuration.Rules
            .Select((rule, index) => new RuleItem(rule, index + 1, RuleSummary(rule)))
            .ToList();
        RulesList.SelectedIndex = selectedIndex;
        LoadRuleEditor();
    }

    private void LoadRuleEditor()
    {
        _updatingEditor = true;
        try
        {
            var rule = ActiveRule;
            RuleEditor.IsEnabled = rule != null;
            if (rule == null) return;

            var categories = _catalog.GroupBy(choice => choice.CategoryId)
                .Select(group => new CategoryChoice(group.Key, group.First().Category))
                .OrderBy(choice => choice.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (rule.CategoryId is long categoryId && !categories.Any(choice => choice.Id == categoryId))
                categories.Add(new CategoryChoice(categoryId, CategoryLabel(categoryId)));
            categories.Insert(0, new CategoryChoice(null, "Todas las categorías"));
            CategoryBox.ItemsSource = categories;
            CategoryBox.SelectedItem = categories.First(choice => choice.Id == rule.CategoryId);

            LoadFamilyAndType(rule);
            OnlyQuestionBox.IsChecked = rule.OnlyQuestionMarks;
            ContainsQuestionBox.IsChecked = rule.ContainsQuestionMark;
            OrphanedBox.IsChecked = rule.Orphaned;
        }
        finally { _updatingEditor = false; }
    }

    private void LoadFamilyAndType(CleanupRule rule)
    {
        var matchingCategory = MatchCategory(rule);
        FillNames(FamilyBox, matchingCategory.Select(choice => choice.Family), rule.Family, "Cualquier familia");
        LoadTypes(rule, matchingCategory);
    }

    private IEnumerable<ElementTypeChoice> MatchCategory(CleanupRule rule) =>
        _catalog.Where(choice => rule.CategoryId == null || choice.CategoryId == rule.CategoryId);

    private void LoadTypes(CleanupRule rule, IEnumerable<ElementTypeChoice> matchingCategory) =>
        FillNames(TypeBox, matchingCategory.Where(choice => rule.Family.Length == 0 || choice.Family == rule.Family)
            .Select(choice => choice.Type), rule.Type, "Cualquier tipo");

    private static void FillNames(ComboBox box, IEnumerable<string> names, string selected, string anyLabel)
    {
        var options = names.Where(name => name.Length > 0).Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .Select(name => new NameChoice(name, name)).ToList();
        if (selected.Length > 0 && !options.Any(option => option.Name == selected))
            options.Add(new NameChoice(selected, selected + " (no cargado)"));
        options.Insert(0, new NameChoice("", anyLabel));
        box.ItemsSource = options;
        box.SelectedItem = options.First(option => option.Name == selected);
    }

    private string CategoryLabel(long categoryId) =>
        _catalog.FirstOrDefault(choice => choice.CategoryId == categoryId)?.Category ??
        $"Categoría {categoryId.ToString(CultureInfo.InvariantCulture)} (no cargada)";

    private string RuleSummary(CleanupRule rule)
    {
        var scope = new List<string> { rule.CategoryId is long id ? CategoryLabel(id) : "Todas las categorías" };
        if (rule.Family.Length > 0) scope.Add(rule.Family);
        if (rule.Type.Length > 0) scope.Add(rule.Type);
        var reasons = new List<string>();
        if (rule.OnlyQuestionMarks) reasons.Add("solo ?");
        if (rule.ContainsQuestionMark) reasons.Add("contiene ?");
        if (rule.Orphaned) reasons.Add("huérfanas");
        return string.Join(" · ", scope) + " — " + (reasons.Count > 0 ? string.Join(" o ", reasons) : "Elige un motivo");
    }

    private void RuleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingEditor) return;
        LoadRuleEditor();
        RefreshControls();
    }

    private void AddRuleClick(object sender, RoutedEventArgs e)
    {
        if (_configuration.Rules.Count >= CleanupRuleStore.MaxRules) return;
        _configuration.Rules.Add(new CleanupRule());
        RebuildRuleList(_configuration.Rules.Count - 1);
        InvalidateForRules();
    }

    private void RemoveRuleClick(object sender, RoutedEventArgs e)
    {
        int index = RulesList.SelectedIndex;
        if (index < 0 || _configuration.Rules.Count == 1) return;
        _configuration.Rules.RemoveAt(index);
        RebuildRuleList(Math.Min(index, _configuration.Rules.Count - 1));
        InvalidateForRules();
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingEditor || ActiveRule is not { } rule || CategoryBox.SelectedItem is not CategoryChoice choice) return;
        rule.CategoryId = choice.Id;
        rule.Family = "";
        rule.Type = "";
        _updatingEditor = true;
        try { LoadFamilyAndType(rule); }
        finally { _updatingEditor = false; }
        RuleEdited();
    }

    private void FamilyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingEditor || ActiveRule is not { } rule || FamilyBox.SelectedItem is not NameChoice choice) return;
        rule.Family = choice.Name;
        rule.Type = "";
        _updatingEditor = true;
        try { LoadTypes(rule, MatchCategory(rule)); }
        finally { _updatingEditor = false; }
        RuleEdited();
    }

    private void TypeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingEditor || ActiveRule is not { } rule || TypeBox.SelectedItem is not NameChoice choice) return;
        rule.Type = choice.Name;
        RuleEdited();
    }

    private void CriteriaChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingEditor || ActiveRule is not { } rule) return;
        rule.OnlyQuestionMarks = OnlyQuestionBox.IsChecked == true;
        rule.ContainsQuestionMark = ContainsQuestionBox.IsChecked == true;
        rule.Orphaned = OrphanedBox.IsChecked == true;
        RuleEdited();
    }

    private void RuleEdited()
    {
        if (RulesList.SelectedItem is RuleItem item) item.UpdateSummary(RuleSummary(item.Rule));
        InvalidateForRules();
    }

    private void InvalidateForRules()
    {
        _previewValid = false;
        _previewRevision++;
        SetRows(new List<TagCleanupRow>());
        StatusText.Text = "Las reglas cambiaron. Analiza de nuevo las etiquetas de la vista activa.";
        RefreshControls();
    }

    private void ImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importar reglas de limpieza",
            Filter = "Configuración JSON (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _configuration = CleanupRuleStore.Load(dialog.FileName);
            RebuildRuleList(0);
            InvalidateForRules();
            StatusText.Text = $"Se importaron {_configuration.Rules.Count} reglas. Analiza las etiquetas para ver las coincidencias.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            CleanupRuleStore.Validate(_configuration);
            var dialog = new SaveFileDialog
            {
                Title = "Exportar reglas de limpieza",
                Filter = "Configuración JSON (*.json)|*.json",
                FileName = "Kebimsky-reglas-limpieza.json",
                AddExtension = true,
                DefaultExt = ".json",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != true) return;
            CleanupRuleStore.Save(dialog.FileName, _configuration);
            StatusText.Text = $"Se exportaron {_configuration.Rules.Count} reglas.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private async void PreviewClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !_session.IsAvailable) return;
        _previewValid = false;
        var revision = ++_previewRevision;
        SetRows(new List<TagCleanupRow>());
        SetBusy(true);
        StatusText.Text = "Analizando las etiquetas de la vista activa…";
        try
        {
            CleanupRuleStore.Validate(_configuration);
            var rows = await _session.PreviewAsync(_configuration);
            if (_closed || revision != _previewRevision) return;
            SetRows(rows);
            _previewValid = true;
            Tabs.SelectedItem = ResultsTab;
            StatusText.Text = rows.Count == 0
                ? "No se encontraron etiquetas en la vista activa."
                : "Revisa los motivos y las marcas antes de eliminar.";
        }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { if (!_closed) SetBusy(false); }
    }

    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !_previewValid || !_session.IsAvailable) return;
        int count = _rows.Count(IsMarked);
        if (count == 0) return;
        int hidden = count - VisibleMarkedCount();
        string hiddenMessage = hidden > 0 ? $" El filtro oculta {hidden} de esas etiquetas." : "";
        var revision = _previewRevision;
        if (MessageBox.Show(this,
                $"Se eliminarán {count} etiquetas marcadas de la vista activa.{hiddenMessage}\n\n" +
                "Las vistas dependientes pueden compartir estas anotaciones con otras vistas.\n\n¿Eliminar las etiquetas marcadas?",
                "Kebimsky · Confirmar eliminación", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes ||
            revision != _previewRevision || !_session.IsAvailable)
            return;

        SetBusy(true);
        try
        {
            int deleted = await _session.ApplyAsync(_configuration, _rows);
            if (_closed) return;
            _previewValid = false;
            _results?.Refresh();
            StatusText.Text = $"Se eliminaron {deleted} etiquetas. Puedes deshacer la operación en Revit.";
        }
        catch (Exception error)
        {
            if (_closed) return;
            _previewValid = false;
            ShowError(error);
        }
        finally { if (!_closed) SetBusy(false); }
    }

    private async void LocateClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !_session.IsAvailable || PreviewGrid.SelectedItem is not TagCleanupRow row || !CanLocate(row)) return;
        SetBusy(true);
        try { await _session.LocateAsync(row.UniqueId); }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { if (!_closed) SetBusy(false); }
    }

    private void SetRows(List<TagCleanupRow> rows)
    {
        foreach (var row in _rows) row.PropertyChanged -= RowChanged;
        _rows = rows;
        _safeRows = new HashSet<TagCleanupRow>(rows.Where(IsMarked));
        foreach (var row in rows) row.PropertyChanged += RowChanged;
        _results = new ListCollectionView(rows);
        _results.Filter = MatchesFilter;
        PreviewGrid.ItemsSource = _results;
    }

    private static bool IsMarked(TagCleanupRow row) => row.CanDelete && row.Selected;

    private static bool CanLocate(TagCleanupRow row) => row.UniqueId.Length > 0 && row.Status != "Eliminada";

    private bool MatchesFilter(object item)
    {
        if (item is not TagCleanupRow row || (OnlySelectedBox.IsChecked == true && !IsMarked(row))) return false;
        var reason = ReasonFilterBox.Text.Trim();
        if (reason.Length > 0 && !Contains(row.Reason, reason)) return false;

        var search = SearchBox.Text.Trim();
        return search.Length == 0 || Contains(row.Id, search) || Contains(row.ElementName, search) ||
            Contains(row.Category, search) || Contains(row.Source, search) || Contains(row.Target, search) ||
            Contains(row.Origin, search);
    }

    private static bool Contains(string value, string term) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(value, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void FilterChanged(object sender, RoutedEventArgs e)
    {
        if (_results == null) return;
        _results.Refresh();
        RefreshControls();
    }

    private void ResultSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingEditor && _results != null) RefreshControls();
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_updatingMarks || _busy || e.PropertyName != nameof(TagCleanupRow.Selected)) return;
        if (OnlySelectedBox.IsChecked == true) _results?.Refresh();
        RefreshControls();
    }

    private void MarkSafeClick(object sender, RoutedEventArgs e) => SetVisibleMarks(true);
    private void UnmarkClick(object sender, RoutedEventArgs e) => SetVisibleMarks(false);

    private void SetVisibleMarks(bool selected)
    {
        if (_results == null || _busy || !_previewValid || !_session.IsAvailable) return;
        _updatingMarks = true;
        try
        {
            foreach (var row in _results.Cast<TagCleanupRow>())
            {
                if (!selected || _safeRows.Contains(row)) row.Selected = selected;
            }
        }
        finally { _updatingMarks = false; }
        if (OnlySelectedBox.IsChecked == true) _results.Refresh();
        RefreshControls();
    }

    private int VisibleMarkedCount() => _results?.Cast<TagCleanupRow>().Count(IsMarked) ?? 0;

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshControls();
    }

    private void RefreshControls()
    {
        bool available = _session.IsAvailable;
        ContextText.Text = available
            ? "Vista activa · " + _session.DocumentTitle
            : "Activa el proyecto «" + _session.DocumentTitle + "» para revisar sus etiquetas.";
        bool allowMark = !_busy && _previewValid && available;
        int marked = _rows.Count(IsMarked);
        int visibleMarked = VisibleMarkedCount();
        int visibleCount = _results?.Count ?? 0;
        string hidden = marked > visibleMarked ? $" ({marked - visibleMarked} fuera del filtro)" : "";
        CountText.Text = $"{visibleCount} visibles de {_rows.Count} analizadas · {marked} marcadas{hidden}";
        RulesPanel.IsEnabled = !_busy;
        RemoveRuleButton.IsEnabled = _configuration.Rules.Count > 1 && RulesList.SelectedIndex >= 0;
        AddRuleButton.IsEnabled = _configuration.Rules.Count < CleanupRuleStore.MaxRules;
        PreviewGrid.Tag = allowMark;
        PreviewButton.IsEnabled = !_busy && available;
        ApplyButton.IsEnabled = allowMark && marked > 0;
        MarkSafeButton.IsEnabled = allowMark && _results?.Cast<TagCleanupRow>().Any(row => _safeRows.Contains(row) && !row.Selected) == true;
        UnmarkButton.IsEnabled = allowMark && visibleMarked > 0;
        LocateButton.IsEnabled = !_busy && available && PreviewGrid.SelectedItem is TagCleanupRow row && CanLocate(row);
    }

    private void SessionContextChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SessionContextChanged(sender, e)));
            return;
        }
        if (!_closed) RefreshControls();
    }

    private void SessionPreviewInvalidated(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => SessionPreviewInvalidated(sender, e)));
            return;
        }
        if (_closed) return;
        _previewValid = false;
        _previewRevision++;
        StatusText.Text = "Cambió el modelo o la vista. Analiza de nuevo para eliminar etiquetas.";
        RefreshControls();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();

    private void WindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _session.ContextChanged -= SessionContextChanged;
        _session.PreviewInvalidated -= SessionPreviewInvalidated;
        foreach (var row in _rows) row.PropertyChanged -= RowChanged;
        _session.Dispose();
    }

    private void ShowError(Exception error)
    {
        Diagnostics.Write("Limpieza de etiquetas", error);
        StatusText.Text = error.Message;
        MessageBox.Show(this, error.Message, "Kebimsky · Revisar etiquetas", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private sealed class CategoryChoice
    {
        public CategoryChoice(long? id, string label) { Id = id; Label = label; }
        public long? Id { get; }
        public string Label { get; }
    }

    private sealed class NameChoice
    {
        public NameChoice(string name, string label) { Name = name; Label = label; }
        public string Name { get; }
        public string Label { get; }
    }

    private sealed class RuleItem : INotifyPropertyChanged
    {
        private readonly int _number;
        private string _summary;

        public RuleItem(CleanupRule rule, int number, string summary)
        {
            Rule = rule;
            _number = number;
            _summary = summary;
        }

        public CleanupRule Rule { get; }
        public string Label => $"{_number}. {_summary}";
        public event PropertyChangedEventHandler? PropertyChanged;

        public void UpdateSummary(string summary)
        {
            _summary = summary;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
        }
    }
}
