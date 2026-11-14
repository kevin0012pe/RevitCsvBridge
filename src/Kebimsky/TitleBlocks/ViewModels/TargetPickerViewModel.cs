using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using Kebimsky.TitleBlocks.Models;

namespace Kebimsky.TitleBlocks.ViewModels;

public sealed class TargetOption
{
    public TargetOption(long typeId, string family, string type)
    {
        TypeId = typeId;
        Family = family;
        Type = type;
    }

    public long TypeId { get; }
    public string Family { get; }
    public string Type { get; }
    public string DisplayName => $"{Family}  |  {Type}";
}

public sealed class TargetPickerViewModel : INotifyPropertyChanged
{
    private string _searchText = string.Empty;
    private TargetOption? _selectedTarget;

    public TargetPickerViewModel(TitleBlockSnapshot snapshot, IEnumerable<TargetOption> options)
    {
        SourceDescription = $"{snapshot.SourceFamily}  |  {snapshot.SourceType}";
        SheetDescription = $"{snapshot.SheetNumber} — {snapshot.SheetName}";
        ScopeDescription = $"Conjunto: {GetCount(snapshot, "Conjunto")} casillas   ·   " +
                           $"Datos: {GetCount(snapshot, "Datos")} casillas";
        var ordered = options.OrderBy(item => !string.Equals(item.Family,
                "MEMBRETE HAL A0-AS BUILT", StringComparison.OrdinalIgnoreCase))
            .ThenBy(item => item.Family, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.Type, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.TypeId).ToList();
        Targets = CollectionViewSource.GetDefaultView(ordered);
        Targets.Filter = MatchesSearch;
        SelectedTarget = ordered.FirstOrDefault();
    }

    public string SourceDescription { get; }
    public string SheetDescription { get; }
    public string ScopeDescription { get; }
    public ICollectionView Targets { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (_searchText == value) return;
            _searchText = value ?? string.Empty;
            OnPropertyChanged();
            Targets.Refresh();
            if (_selectedTarget is null || !Targets.Contains(_selectedTarget))
                SelectedTarget = Targets.Cast<TargetOption>().FirstOrDefault();
            OnPropertyChanged(nameof(CanSubmit));
        }
    }

    public TargetOption? SelectedTarget
    {
        get => _selectedTarget;
        set
        {
            if (ReferenceEquals(_selectedTarget, value)) return;
            _selectedTarget = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanSubmit));
            OnPropertyChanged(nameof(DestinationDescription));
        }
    }

    public bool CanSubmit => SelectedTarget is not null && Targets.Contains(SelectedTarget);
    public string DestinationDescription => SelectedTarget?.DisplayName ?? "Ningún destino seleccionado";

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool MatchesSearch(object value)
    {
        return value is TargetOption option && (string.IsNullOrWhiteSpace(_searchText)
            || option.DisplayName.IndexOf(_searchText.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0);
    }

    private static int GetCount(TitleBlockSnapshot snapshot, string group)
    {
        return snapshot.Counts.TryGetValue(group, out var count) ? count : 0;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
