using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;

namespace Kebimsky.ViewModels;

public sealed class ModelSourceChoice : ObservableObject
{
    private bool _isSelected;
    public ModelSourceChoice(ModelSourceInfo source) => Source = source;
    public ModelSourceInfo Source { get; }
    public bool IsHost => Source.IsHost;
    public string Name => Source.Name;
    public string Details => Source.Details;
    public bool IsAvailable => Source.IsAvailable;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value && IsAvailable); }
}

public sealed class CategoryChoice : ObservableObject
{
    private bool _isSelected;
    public CategoryChoice(CategoryInfo category, string? displayName = null) { Category = category; Name = displayName ?? category.Name; }
    public CategoryInfo Category { get; }
    /// <summary>Shown name; categories that Revit names the same get a short explanation.</summary>
    public string Name { get; }
    public bool IsModel => Category.IsModel;
    public bool IsSchedulable => Category.IsSchedulable;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>How many analyzed elements of one category have a parameter.</summary>
public sealed class CategoryCoverage
{
    public CategoryCoverage(string name, int with, int total) { Name = name; With = with; Total = total; }
    public string Name { get; }
    public int With { get; }
    public int Total { get; }
}

public enum ParameterWriteState { Editable, Partial, ReadOnly }

public sealed class ParameterChoice : ObservableObject
{
    private bool _isSelected;
    private bool _isColumn;
    private IReadOnlyList<CategoryCoverage> _coverage = Array.Empty<CategoryCoverage>();
    private int _elements, _writable;
    /// <summary>Records where the parameter exists and where it can be written, from the analyzed elements.</summary>
    public void SetUsage(IReadOnlyList<CategoryCoverage> coverage, int elements, int writable)
    {
        _coverage = coverage; _elements = elements; _writable = writable;
        OnPropertyChanged(string.Empty);
    }
    public IReadOnlyList<CategoryCoverage> Coverage => _coverage;
    public int CategoriesWith => _coverage.Count(c => c.With > 0);
    public int CategoriesTotal => _coverage.Count;
    /// <summary>True when every analyzed category has the parameter in at least one element.</summary>
    public bool IsCommon => CategoriesWith == CategoriesTotal;
    public bool IsPartialCoverage => CategoriesTotal > 1 && !IsCommon;
    public string CoverageText => CategoriesTotal > 1 ? CategoriesWith + "/" + CategoriesTotal + " categorías" : "";
    public ParameterWriteState WriteState => _elements == 0 || _writable == _elements ? ParameterWriteState.Editable :
        _writable == 0 ? ParameterWriteState.ReadOnly : ParameterWriteState.Partial;
    public bool IsLocked => WriteState != ParameterWriteState.Editable;
    public bool IsPartiallyLocked => WriteState == ParameterWriteState.Partial;
    public string LockReason => WriteState switch
    {
        ParameterWriteState.Editable => "",
        ParameterWriteState.Partial => "Solo lectura en parte de los elementos: se puede importar en " + _writable + " de " + _elements + ".",
        _ => Definition.Key.StartsWith("$", StringComparison.Ordinal) ? "Solo lectura: dato de identificación; se exporta pero no se importa." :
            IsElementReference ? "Solo lectura: referencia por ID; se exporta como número y no se puede importar." :
            Definition.Kind == ValueKind.Integer && Definition.Key.StartsWith("builtin:", StringComparison.Ordinal)
                ? "Solo lectura: lista interna de Revit; no se importa por seguridad."
                : "Solo lectura: Revit lo calcula o lo bloquea; se exporta pero no se puede importar."
    };
    /// <summary>Tooltip: technical detail plus coverage per category and the write state.</summary>
    public string ToolTipText
    {
        get
        {
            string text = Detail;
            if (LockReason.Length > 0 && !(IsElementReference && WriteState == ParameterWriteState.ReadOnly)) text += "\n" + LockReason;
            if (_coverage.Count > 0)
                text += "\nElementos que lo tienen, por categoría:" + string.Concat(_coverage.Select(c =>
                    "\n   " + c.Name + ": " + c.With + "/" + c.Total + (c.With == 0 ? " (no lo tiene)" : c.With < c.Total ? " (solo algunos)" : "")));
            return text;
        }
    }
    /// <summary>True while the parameter is already a CSV column.</summary>
    public bool IsColumn { get => _isColumn; set => SetProperty(ref _isColumn, value); }
    public ParameterChoice(ParameterDefinition definition, string sourceNames, bool distinguishSource, bool isAvailableInHost, string? qualifier = null)
    {
        Definition = definition; SourceNames = sourceNames; DistinguishSource = distinguishSource; IsAvailableInHost = isAvailableInHost;
        // An explicit qualifier (CSV tool) replaces the source-name suffix used by other tools.
        Qualifier = qualifier ?? (distinguishSource ? sourceNames : "");
    }
    public ParameterDefinition Definition { get; }
    public string SourceNames { get; }
    public bool DistinguishSource { get; }
    public bool IsAvailableInHost { get; }
    /// <summary>Text that tells apart parameters sharing name and scope, for example "texto" or "ID de elemento".</summary>
    public string Qualifier { get; }
    public bool IsElementReference => Definition.Kind == ValueKind.ElementReference;
    public string Label => Definition.Name + (Definition.Scope == ParameterScope.Type ? " [Tipo]" : " [Instancia]") +
        (string.IsNullOrEmpty(Definition.UnitLabel) ? "" : " · " + Definition.UnitLabel) + (Qualifier.Length > 0 ? " — " + Qualifier : "");
    public string Detail => KindLabel(Definition.Kind) + (string.IsNullOrEmpty(Definition.UnitLabel) ? "" : " · " + Definition.UnitLabel) + " · " + OriginLabel(Definition.Key) +
        " · " + Definition.Key + (SourceNames.Length == 0 ? "" : "\nOrigen: " + SourceNames) +
        (IsElementReference ? "\nReferencia por ID: se exporta como número y no se puede importar." : "");
    public static string KindLabel(ValueKind kind) => kind switch
    {
        ValueKind.Text => "texto",
        ValueKind.Integer => "entero",
        ValueKind.Number => "número",
        ValueKind.Boolean => "sí/no",
        ValueKind.ElementReference => "ID de elemento",
        _ => kind.ToString()
    };
    public static string OriginLabel(string key) =>
        key.StartsWith("builtin:", StringComparison.Ordinal) ? "integrado de Revit" :
        key.StartsWith("shared:", StringComparison.Ordinal) ? "compartido" :
        key.StartsWith("project:", StringComparison.Ordinal) ? "de proyecto" :
        key.StartsWith("family:", StringComparison.Ordinal) ? "de familia" :
        key.StartsWith("$", StringComparison.Ordinal) ? "dato de Kebimsky" : "otro";
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class ColumnEditor : ObservableObject
{
    private string _header;
    public ColumnEditor(ParameterChoice parameter, string header) { Parameter = parameter; _header = header; }
    public ParameterChoice Parameter { get; }
    public string Header { get => _header; set => SetProperty(ref _header, value ?? ""); }
}

public sealed class SavedPreset
{
    public SavedPreset(string name, string path) { Name = name; Path = path; }
    public string Name { get; }
    public string Path { get; }
}

public sealed class OperatorChoice
{
    public OperatorChoice(FilterOperator value, string label) { Value = value; Label = label; }
    public FilterOperator Value { get; }
    public string Label { get; }
}

public abstract class FilterEditor : ObservableObject
{
    public abstract FilterNode ToNode();
}

public sealed class ConditionEditor : FilterEditor
{
    private ParameterChoice? _parameter;
    private FilterOperator _operator;
    private string _value = "";
    private bool _caseSensitive;
    private double _numericTolerance = 0.000000001;
    private readonly Action _changed;
    internal ConditionEditor(List<ParameterChoice> parameters, bool onlyHost, ParameterChoice? selected, Action remove, Action changed)
    {
        Parameters = new ListCollectionView(parameters);
        _changed = changed;
        RemoveCommand = new RelayCommand(remove);
        _parameter = selected ?? parameters.FirstOrDefault(choice => !onlyHost || choice.IsAvailableInHost);
        SetHostParametersOnly(onlyHost);
    }
    public ListCollectionView Parameters { get; }
    public ParameterChoice? Parameter
    {
        get => _parameter;
        set
        {
            bool hadLinkedSelection = _parameter?.IsAvailableInHost == false;
            if (!SetProperty(ref _parameter, value)) return;
            // Refresh after the ComboBox finishes changing its selection.
            if (hadLinkedSelection && Parameters.Filter != null)
                Parameters.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, new Action(Parameters.Refresh));
            _changed();
            OnPropertyChanged(nameof(IsNumber));
        }
    }
    internal void SetHostParametersOnly(bool onlyHost)
    {
        // Keep a saved or existing linked condition selectable until the user replaces it.
        Parameters.Filter = onlyHost ? item => item is ParameterChoice choice && (choice.IsAvailableInHost || choice == Parameter) : null;
    }
    public bool IsNumber => Parameter?.Definition.Kind == ValueKind.Number;
    public double NumericTolerance { get => _numericTolerance; set { if (SetProperty(ref _numericTolerance, value)) _changed(); } }
    public FilterOperator Operator { get => _operator; set { if (SetProperty(ref _operator, value)) _changed(); } }
    public string Value { get => _value; set { if (SetProperty(ref _value, value ?? "")) _changed(); } }
    public bool CaseSensitive { get => _caseSensitive; set { if (SetProperty(ref _caseSensitive, value)) _changed(); } }
    public ICommand RemoveCommand { get; }
    public IReadOnlyList<OperatorChoice> Operators { get; } = new[]
    {
        new OperatorChoice(FilterOperator.Equal, "Igual a"), new OperatorChoice(FilterOperator.NotEqual, "Distinto de"),
        new OperatorChoice(FilterOperator.Contains, "Contiene"), new OperatorChoice(FilterOperator.StartsWith, "Comienza por"),
        new OperatorChoice(FilterOperator.Greater, "Mayor que"), new OperatorChoice(FilterOperator.GreaterOrEqual, "Mayor o igual"),
        new OperatorChoice(FilterOperator.Less, "Menor que"), new OperatorChoice(FilterOperator.LessOrEqual, "Menor o igual"),
        new OperatorChoice(FilterOperator.IsEmpty, "Está vacío"), new OperatorChoice(FilterOperator.HasValue, "Tiene valor"),
        new OperatorChoice(FilterOperator.IsMissing, "No existe en el elemento")
    };
    public override FilterNode ToNode()
    {
        if (Parameter == null) throw new FormatException("Seleccione un parámetro para cada condición.");
        return new FilterNode { Condition = new FilterCondition { Parameter = Parameter.Definition, Operator = Operator, Value = Value, CaseSensitive = CaseSensitive, NumericTolerance = NumericTolerance } };
    }
}

public sealed class GroupEditor : FilterEditor
{
    private bool _matchAll = true;
    private readonly List<ParameterChoice> _parameters;
    private readonly Action _changed;
    private readonly int _depth;
    private bool _onlyHost;
    private readonly bool _hasHostParameters;
    public GroupEditor(List<ParameterChoice> parameters, Action changed, bool onlyHost, int depth = 0, Action? remove = null)
    {
        _parameters = parameters; _changed = changed; _depth = depth; _onlyHost = onlyHost;
        _hasHostParameters = parameters.Any(choice => choice.IsAvailableInHost);
        AddConditionCommand = new RelayCommand(() => AddCondition(), () => _depth < 8 && CanChooseParameter);
        AddGroupCommand = new RelayCommand(() => AddGroup(), () => _depth < 7 && CanChooseParameter);
        RemoveCommand = new RelayCommand(() => remove?.Invoke(), () => IsNested);
        Children.CollectionChanged += (_, _) => _changed();
    }
    public ObservableCollection<FilterEditor> Children { get; } = new();
    public bool MatchAll { get => _matchAll; set { if (SetProperty(ref _matchAll, value)) _changed(); } }
    public bool IsNested => _depth > 0;
    public IRelayCommand AddConditionCommand { get; }
    public IRelayCommand AddGroupCommand { get; }
    public ICommand RemoveCommand { get; }
    private bool CanChooseParameter => !_onlyHost || _hasHostParameters;
    internal void SetHostParametersOnly(bool onlyHost)
    {
        _onlyHost = onlyHost;
        foreach (var child in Children)
        {
            if (child is ConditionEditor condition) condition.SetHostParametersOnly(onlyHost);
            else if (child is GroupEditor group) group.SetHostParametersOnly(onlyHost);
        }
        AddConditionCommand.NotifyCanExecuteChanged();
        AddGroupCommand.NotifyCanExecuteChanged();
    }
    public ConditionEditor AddCondition(ParameterChoice? selected = null)
    {
        ConditionEditor? child = null;
        child = new ConditionEditor(_parameters, _onlyHost, selected, () => Children.Remove(child!), _changed);
        Children.Add(child); return child;
    }
    public GroupEditor AddGroup()
    {
        GroupEditor? child = null;
        child = new GroupEditor(_parameters, _changed, _onlyHost, _depth + 1, () => Children.Remove(child!));
        Children.Add(child); return child;
    }
    public override FilterNode ToNode() => new() { MatchAll = MatchAll, Children = Children.Select(c => c.ToNode()).ToList() };
}
