using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Kebimsky.Services;
using Microsoft.Win32;
using RevitCsvBridge.Core;

namespace Kebimsky.Views;

public partial class TypeChangeWindow : Window
{
    private readonly ElementToolsService _service;
    private TypeChangeConfiguration _configuration;
    private readonly List<RuleListItem> _ruleItems = new();
    private List<ElementOperationRow> _rows = new();
    private TypeChangeRule? _current;
    private bool _loading = true;
    private bool _previewValid;
    private List<ElementTypeChoice> _types = new();
    private string? _sourceFamilyForTypes;
    private string? _targetFamilyForTypes;

    public TypeChangeWindow(ElementToolsService service)
    {
        _service = service;
        _configuration = new TypeChangeConfiguration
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
        InitializeComponent();
        ScopeBox.ItemsSource = new[]
        {
            new Choice<ElementToolScope>(ElementToolScope.ActiveView, "Vista activa"),
            new Choice<ElementToolScope>(ElementToolScope.Selection, "Selección actual"),
            new Choice<ElementToolScope>(ElementToolScope.Project, "Proyecto completo")
        };
        FieldBox.ItemsSource = new[]
        {
            new Choice<RuleField>(RuleField.RoomName, "Nombre de habitación"),
            new Choice<RuleField>(RuleField.RoomNumber, "Número de habitación"),
            new Choice<RuleField>(RuleField.RoomDepartment, "Departamento de habitación"),
            new Choice<RuleField>(RuleField.ElementName, "Nombre del elemento"),
            new Choice<RuleField>(RuleField.InstanceParameter, "Parámetro de instancia"),
            new Choice<RuleField>(RuleField.TypeParameter, "Parámetro de tipo")
        };
        var types = _types = _service.GetTypes();
        var families = types.Select(t => t.Family).Distinct(StringComparer.Ordinal).OrderBy(t => t).ToList();
        var names = types.Select(t => t.Type).Distinct(StringComparer.Ordinal).OrderBy(t => t).ToList();
        SourceFamilyBox.ItemsSource = families;
        TargetFamilyBox.ItemsSource = families;
        SourceTypeBox.ItemsSource = names;
        TargetTypeBox.ItemsSource = names;
        TargetChoiceBox.ItemsSource = types;
        EditorPanel.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(EditorTextChanged));
        ScopeBox.SelectedValue = _configuration.Scope;
        _loading = false;
        RebuildRuleList(0);
    }

    private void RebuildRuleList(int index)
    {
        _loading = true;
        _ruleItems.Clear();
        for (var i = 0; i < _configuration.Rules.Count; i++)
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
        _current = rule;
        EditorPanel.IsEnabled = rule != null;
        RuleNameBox.Text = rule?.Name ?? "";
        EnabledBox.IsChecked = rule?.Enabled ?? false;
        SourceFamilyBox.Text = rule?.SourceFamily ?? "";
        SourceTypeBox.Text = rule?.SourceType ?? "";
        FieldBox.SelectedValue = rule?.Field ?? RuleField.RoomName;
        ParameterBox.Text = rule?.ParameterName ?? "";
        IncludeBox.Text = rule?.IncludeText ?? "";
        ExcludeBox.Text = rule?.ExcludeText ?? "";
        MatchAllBox.IsChecked = rule?.MatchAll ?? false;
        TargetChoiceBox.SelectedIndex = -1;
        TargetFamilyBox.Text = rule?.TargetFamily ?? "";
        TargetTypeBox.Text = rule?.TargetType ?? "";
        UpdateParameterEnabled();
        _loading = false;
        ConditionsExpander.IsExpanded = !string.IsNullOrWhiteSpace(rule?.IncludeText) || !string.IsNullOrWhiteSpace(rule?.ExcludeText);
        UpdateTypeChoices();
        UpdateSummary();
    }

    private void ReadEditor()
    {
        if (_loading || _current == null) return;
        _current.Name = RuleNameBox.Text;
        _current.Enabled = EnabledBox.IsChecked == true;
        _current.SourceFamily = SourceFamilyBox.Text;
        _current.SourceType = SourceTypeBox.Text;
        _current.Field = FieldBox.SelectedValue is RuleField field ? field : RuleField.RoomName;
        _current.ParameterName = ParameterBox.Text;
        _current.IncludeText = IncludeBox.Text;
        _current.ExcludeText = ExcludeBox.Text;
        _current.MatchAll = MatchAllBox.IsChecked == true;
        _current.TargetFamily = TargetFamilyBox.Text;
        _current.TargetType = TargetTypeBox.Text;
        foreach (var item in _ruleItems) item.Refresh();
        UpdateParameterEnabled();
        UpdateTypeChoices();
        UpdateSummary();
    }

    private void UpdateTypeChoices()
    {
        _loading = true;
        try
        {
            FilterTypes(SourceFamilyBox, SourceTypeBox, ref _sourceFamilyForTypes);
            FilterTypes(TargetFamilyBox, TargetTypeBox, ref _targetFamilyForTypes);
        }
        finally { _loading = false; }
    }

    private void FilterTypes(ComboBox familyBox, ComboBox typeBox, ref string? previousFamily)
    {
        string family = familyBox.Text;
        if (family == previousFamily) return;
        previousFamily = family;
        string current = typeBox.Text;
        typeBox.ItemsSource = _types.Where(t => string.IsNullOrWhiteSpace(family) ||
            TypeRuleEngine.Normalize(t.Family) == TypeRuleEngine.Normalize(family))
            .Select(t => t.Type).Distinct(StringComparer.Ordinal).OrderBy(t => t).ToList();
        typeBox.Text = current;
    }

    private void UpdateSummary()
    {
        if (_current == null) { ChangeSummaryText.Text = "Añade un cambio para empezar."; return; }
        string origin = (string.IsNullOrWhiteSpace(_current.SourceFamily) ? "Cualquier familia" : _current.SourceFamily) +
            " : " + (string.IsNullOrWhiteSpace(_current.SourceType) ? "cualquier tipo" : _current.SourceType);
        string target = string.IsNullOrWhiteSpace(_current.TargetFamily) || string.IsNullOrWhiteSpace(_current.TargetType)
            ? "elige la nueva familia y el nuevo tipo" : _current.TargetFamily + " : " + _current.TargetType;
        bool conditional = !string.IsNullOrWhiteSpace(_current.IncludeText) || !string.IsNullOrWhiteSpace(_current.ExcludeText);
        string conditionSummary = "";
        if (conditional)
        {
            string fieldLabel = (FieldBox.SelectedItem as Choice<RuleField>)?.Label ?? "Dato";
            if (!string.IsNullOrWhiteSpace(_current.IncludeText))
                conditionSummary += fieldLabel + " contiene " + (_current.MatchAll ? "todos" : "alguno") + ": " + _current.IncludeText.Replace('\n', ' ');
            if (!string.IsNullOrWhiteSpace(_current.ExcludeText))
                conditionSummary += (conditionSummary.Length > 0 ? ". Excepto: " : fieldLabel + " no contiene: ") + _current.ExcludeText.Replace('\n', ' ');
        }
        ChangeSummaryText.Text = origin + "  →  " + target + "\n" +
            (!_current.Enabled ? "Este cambio está desactivado." : conditional
                ? conditionSummary
                : "Se aplicará a todos los elementos de este origen dentro del alcance elegido.");
    }

    private void UpdateParameterEnabled() => ParameterBox.IsEnabled =
        FieldBox.SelectedValue is RuleField field &&
        (field == RuleField.InstanceParameter || field == RuleField.TypeParameter);

    private void InvalidatePreview()
    {
        if (_loading) return;
        _previewValid = false;
        ApplyButton.IsEnabled = false;
        _rows = new List<ElementOperationRow>();
        PreviewGrid.ItemsSource = null;
        StatusText.Text = "Pulsa Revisar cambios para comprobar qué elementos se reemplazarán.";
    }

    private void EditorTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        ReadEditor();
        InvalidatePreview();
    }

    private void EditorCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        ReadEditor();
        InvalidatePreview();
    }

    private void EditorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ReadEditor();
        InvalidatePreview();
    }

    private void TargetChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TargetChoiceBox.SelectedItem is not ElementTypeChoice choice) return;
        _loading = true;
        TargetFamilyBox.Text = choice.Family;
        TargetTypeBox.Text = choice.Type;
        _loading = false;
        ReadEditor();
        InvalidatePreview();
    }

    private void ScopeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _configuration.Scope = ScopeBox.SelectedValue is ElementToolScope scope ? scope : ElementToolScope.ActiveView;
        InvalidatePreview();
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
        _configuration.Rules.Add(new TypeChangeRule { Name = "Regla " + (_configuration.Rules.Count + 1) });
        RebuildRuleList(_configuration.Rules.Count - 1);
        InvalidatePreview();
    }

    private void RemoveRuleClick(object sender, RoutedEventArgs e)
    {
        var index = RulesList.SelectedIndex;
        if (index < 0) return;
        _configuration.Rules.RemoveAt(index);
        RebuildRuleList(index);
        InvalidatePreview();
    }

    private void MoveRule(int direction)
    {
        ReadEditor();
        var index = RulesList.SelectedIndex;
        var next = index + direction;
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
        var dialog = new OpenFileDialog { Title = "Importar reglas de cambio de tipo", Filter = "Configuración JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var loaded = TypeChangeStore.Load(dialog.FileName);
            _configuration = loaded;
            _loading = true;
            ScopeBox.SelectedValue = loaded.Scope;
            _loading = false;
            RebuildRuleList(0);
            InvalidatePreview();
            StatusText.Text = "Configuración importada. Revisa las reglas y genera la vista previa en este modelo.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ExportClick(object sender, RoutedEventArgs e)
    {
        ReadEditor();
        try
        {
            TypeChangeStore.Validate(_configuration);
            var dialog = new SaveFileDialog { Title = "Exportar reglas de cambio de tipo", Filter = "Configuración JSON (*.json)|*.json", FileName = "Kebimsky-reglas-tipos.json", AddExtension = true, DefaultExt = ".json", OverwritePrompt = true };
            if (dialog.ShowDialog(this) != true) return;
            TypeChangeStore.Save(dialog.FileName, _configuration);
            StatusText.Text = "Configuración exportada: " + dialog.FileName;
        }
        catch (Exception error) { ShowError(error); }
    }

    private void PreviewClick(object sender, RoutedEventArgs e)
    {
        ReadEditor();
        InvalidatePreview();
        try
        {
            _rows = _service.PreviewChanges(_configuration);
            PreviewGrid.ItemsSource = _rows;
            _previewValid = true;
            ApplyButton.IsEnabled = _rows.Any(row => row.Status == "Por cambiar");
            Tabs.SelectedItem = PreviewTab;
            int pending = _rows.Count(row => row.Status == "Por cambiar");
            StatusText.Text = $"{_rows.Count} elementos revisados · {pending} por cambiar · {_rows.Count(row => row.Status == "Error")} con error.";
            if (pending == 0)
                StatusText.Text += _rows.Count == 0 ? " No se encontraron elementos con tipo en el alcance elegido. Prueba otra vista o selección." :
                    " No hay cambios aplicables. Motivos: " + string.Join(" · ", _rows.GroupBy(row => row.Reason)
                        .OrderByDescending(group => group.Count()).Take(3).Select(group => group.Count() + ": " + group.Key));
            else StatusText.Text += " Revisa las filas marcadas y pulsa Aplicar cambios marcados.";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!_previewValid) return;
        var count = _rows.Count(row => row.Selected && row.Status == "Por cambiar");
        if (count == 0) { StatusText.Text = "Marca al menos una fila con estado «Por cambiar»."; return; }
        if (MessageBox.Show(this, $"Se cambiará la familia y el tipo de {count} elementos revisados.\n\n¿Aplicar los cambios seleccionados?", "Kebimsky · Confirmar cambios", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            var changed = _service.ApplyChanges(_configuration, _rows);
            _previewValid = false;
            ApplyButton.IsEnabled = false;
            PreviewGrid.Items.Refresh();
            StatusText.Text = $"Se cambiaron {changed} elementos. Puedes deshacer la operación desde Revit. Analiza de nuevo para continuar.";
        }
        catch (Exception error)
        {
            _previewValid = false;
            ApplyButton.IsEnabled = false;
            ShowError(error);
        }
    }

    private void SelectAllClick(object sender, RoutedEventArgs e) => SelectRows(true);
    private void SelectNoneClick(object sender, RoutedEventArgs e) => SelectRows(false);
    private void SelectRows(bool selected)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var row in _rows) row.Selected = selected && row.Status == "Por cambiar";
        PreviewGrid.Items.Refresh();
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
        public string Label => Number + ". " + (Rule.Enabled ? "" : "[Inactiva] ") + (string.IsNullOrWhiteSpace(Rule.Name) ? "Sin nombre" : Rule.Name);
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
    }
}
