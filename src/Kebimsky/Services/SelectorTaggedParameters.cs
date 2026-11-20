using Autodesk.Revit.DB;
using RevitCsvBridge.Core;
using ParameterDefinition = RevitCsvBridge.Core.ParameterDefinition;
using ParameterValue = RevitCsvBridge.Core.ParameterValue;

namespace Kebimsky.Services;

/// <summary>Reads the parameters of each tagged element in the document that owns it.</summary>
internal sealed class SelectorTaggedParameters
{
    private readonly Dictionary<Document, (RevitModelService Service, Dictionary<long, List<ParameterValue>> TypeCache)> _documents = new();
    private readonly Dictionary<string, ParameterDefinition>? _definitions;
    private readonly HashSet<string>? _identities;

    internal SelectorTaggedParameters(IEnumerable<ParameterDefinition>? filterDefinitions = null)
    {
        if (filterDefinitions == null) return;
        _definitions = filterDefinitions
            .Select(definition => CopyDefinition(definition, definition.Key.Substring(FilterEngine.TaggedParameterPrefix.Length)))
            .GroupBy(definition => definition.Identity, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        _identities = new HashSet<string>(_definitions.Keys, StringComparer.Ordinal);
    }

    internal List<ParameterValue> Read(Element target)
    {
        var document = target.Document;
        if (!_documents.TryGetValue(document, out var state))
        {
            state = (new RevitModelService(document, allowLinkedRead: true), new Dictionary<long, List<ParameterValue>>());
            _documents.Add(document, state);
        }

        // The filter's saved units govern comparison regardless of the linked document's display units.
        // The type cache is shared among tags, so use a distinct object for each decorated value.
        return state.Service.CaptureElement(target, _definitions, state.TypeCache, _identities).Parameters
            .Select(Decorate).ToList();
    }

    internal static bool IsTagged(ParameterDefinition definition) =>
        definition.Key.StartsWith(FilterEngine.TaggedParameterPrefix, StringComparison.Ordinal);

    private static ParameterValue Decorate(ParameterValue parameter) => new()
    {
        Definition = TaggedDefinition(parameter.Definition),
        OwnerUniqueId = parameter.OwnerUniqueId,
        RawValue = parameter.RawValue,
        ExportValue = parameter.ExportValue,
        HasValue = parameter.HasValue
    };

    private static ParameterDefinition TaggedDefinition(ParameterDefinition definition) =>
        CopyDefinition(definition, FilterEngine.TaggedParameterPrefix + definition.Key);

    private static ParameterDefinition CopyDefinition(ParameterDefinition definition, string key) => new()
    {
        Key = key,
        Name = definition.Name,
        Scope = definition.Scope,
        Kind = definition.Kind,
        SpecId = definition.SpecId,
        UnitId = definition.UnitId,
        UnitLabel = definition.UnitLabel
    };
}
