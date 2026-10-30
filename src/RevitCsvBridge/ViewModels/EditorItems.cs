using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;

namespace RevitCsvBridge.ViewModels;

public sealed class ModelSourceChoice : ObservableObject
{
    private bool _isSelected;
    public ModelSourceChoice(ModelSourceInfo source) => Source = source;
    public ModelSourceInfo Source { get; }
    public string Name => Source.Name;
    public string Details => Source.Details;
    public bool IsAvailable => Source.IsAvailable;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value && IsAvailable); }
}

public sealed class CategoryChoice : ObservableObject
{
    private bool _isSelected;
    public CategoryChoice(CategoryInfo category) => Category = category;
    public CategoryInfo Category { get; }
    public string Name => Category.Name;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

public sealed class ParameterChoice : ObservableObject
{
    private bool _isSelected;
    public ParameterChoice(ParameterDefinition definition, string sourceNames = "", bool distinguishSource = false)
    { Definition = definition; SourceNames = sourceNames; DistinguishSource = distinguishSource; }
    public ParameterDefinition Definition { get; }
    public string SourceNames { get; }
    public bool DistinguishSource { get; }
    public string Label => Definition.Name + (Definition.Scope == ParameterScope.Type ? " [Tipo]" : " [Instancia]") +
        (string.IsNullOrEmpty(Definition.UnitLabel) ? "" : " · " + Definition.UnitLabel) + (DistinguishSource ? " — " + SourceNames : "");
    public string Detail => Definition.Kind + (string.IsNullOrEmpty(Definition.UnitLabel) ? "" : " · " + Definition.UnitLabel) + " · " + Definition.Key +
        (SourceNames.Length == 0 ? "" : "\nOrigen: " + SourceNames);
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
    public ConditionEditor(ObservableCollection<ParameterChoice> parameters, Action remove, Action changed)
    {
        Parameters = parameters; _changed = changed;
        RemoveCommand = new RelayCommand(remove);
        _parameter = parameters.FirstOrDefault();
    }
    public ObservableCollection<ParameterChoice> Parameters { get; }
    public ParameterChoice? Parameter { get => _parameter; set { if (SetProperty(ref _parameter, value)) { _changed(); OnPropertyChanged(nameof(IsNumber)); } } }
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
    private readonly ObservableCollection<ParameterChoice> _parameters;
    private readonly Action _changed;
    private readonly int _depth;
    public GroupEditor(ObservableCollection<ParameterChoice> parameters, Action changed, int depth = 0, Action? remove = null)
    {
        _parameters = parameters; _changed = changed; _depth = depth;
        AddConditionCommand = new RelayCommand(() => AddCondition(), () => _depth < 8);
        AddGroupCommand = new RelayCommand(() => AddGroup(), () => _depth < 7);
        RemoveCommand = new RelayCommand(() => remove?.Invoke(), () => IsNested);
        Children.CollectionChanged += (_, _) => _changed();
    }
    public ObservableCollection<FilterEditor> Children { get; } = new();
    public bool MatchAll { get => _matchAll; set { if (SetProperty(ref _matchAll, value)) _changed(); } }
    public bool IsNested => _depth > 0;
    public ICommand AddConditionCommand { get; }
    public ICommand AddGroupCommand { get; }
    public ICommand RemoveCommand { get; }
    public ConditionEditor AddCondition()
    {
        ConditionEditor? child = null;
        child = new ConditionEditor(_parameters, () => Children.Remove(child!), _changed);
        Children.Add(child); return child;
    }
    public GroupEditor AddGroup()
    {
        GroupEditor? child = null;
        child = new GroupEditor(_parameters, _changed, _depth + 1, () => Children.Remove(child!));
        Children.Add(child); return child;
    }
    public override FilterNode ToNode() => new() { MatchAll = MatchAll, Children = Children.Select(c => c.ToNode()).ToList() };
}
