using RevitCsvBridge.Core;

namespace Kebimsky.ViewModels;

public enum SelectionScope { ActiveView, ActiveSheet, SelectedViews, Project }
public enum SelectionExampleMode { Category, Family, Type }

public sealed class SelectionOption<T>
{
    public SelectionOption(T value, string label)
    {
        Value = value;
        Label = label;
    }

    public T Value { get; }
    public string Label { get; }
}

public sealed class SelectionMatch
{
    public SelectionMatch(long id, string category, long? viewId, string viewName)
    {
        Id = id;
        Category = category;
        ViewId = viewId;
        ViewName = viewName;
    }

    public long Id { get; }
    public string Category { get; }
    public long? ViewId { get; }
    public string ViewName { get; }
}

public sealed class SelectionPreviewRow
{
    internal SelectionPreviewRow(long? viewId, string viewName, string category, int count)
    {
        ViewId = viewId;
        ViewName = viewName;
        Category = category;
        Count = count;
    }

    public long? ViewId { get; }
    public string ViewName { get; }
    public string Category { get; }
    public int Count { get; }
}

public sealed class SelectionExample
{
    public SelectionExample(string categoryKey, string family, string type)
    {
        CategoryKey = categoryKey;
        Family = family;
        Type = type;
    }

    public string CategoryKey { get; }
    public string Family { get; }
    public string Type { get; }
}

public sealed class SelectionReferenceChoice
{
    public SelectionReferenceChoice(string key, string label)
    {
        Key = key;
        Label = label;
    }

    public string Key { get; }
    public string Label { get; }
}

public sealed class SelectionReferenceRequest
{
    public SelectionReferenceRequest(string groupName, string description, IReadOnlyList<SelectionReferenceChoice> choices)
    {
        GroupName = groupName;
        Description = description;
        Choices = choices;
    }

    public string GroupName { get; }
    public string Description { get; }
    public IReadOnlyList<SelectionReferenceChoice> Choices { get; }
}

public sealed class SelectionReferenceResolution
{
    public SelectionReferenceResolution(string? replacementKey) => ReplacementKey = replacementKey;
    public string? ReplacementKey { get; }
}

public sealed class SelectionCategory
{
    public SelectionCategory(string key, string name, bool isTag)
    {
        Key = key;
        Name = name;
        IsTag = isTag;
    }

    public string Key { get; }
    public string Name { get; }
    public bool IsTag { get; }
}

public sealed class SelectionView
{
    public SelectionView(long id, string name, bool isInitiallySelected, string uniqueId = "")
    {
        Id = id;
        Name = name;
        IsInitiallySelected = isInitiallySelected;
        UniqueId = uniqueId;
    }

    public long Id { get; }
    public string Name { get; }
    public bool IsInitiallySelected { get; }
    public string UniqueId { get; }
}

public interface IElementSelectorService
{
    string ActiveViewName { get; }
    string? ActiveSheetName { get; }
    IReadOnlyList<SelectionView> Views { get; }
    IReadOnlyList<SelectionCategory> GetCategories(SelectionScope scope, IReadOnlyCollection<long> viewIds);
    IReadOnlyList<ParameterDefinition> GetParameters(SelectionScope scope, IReadOnlyCollection<long> viewIds,
        IReadOnlyCollection<string> categoryKeys);
    IReadOnlyList<SelectionMatch> FindMatches(SelectionScope scope, IReadOnlyCollection<long> viewIds,
        IReadOnlyCollection<string> categoryKeys, FilterNode filter);
    int ApplySelection(IReadOnlyCollection<long> ids, SelectionApplicationMode mode);
    SelectionExample? PickExample();
    void OpenView(long viewId);
}
