using Newtonsoft.Json.Linq;
using RevitCsvBridge.Core;

internal static class SelectionConfigurationTests
{
    internal static void RoundTrip()
    {
        var configuration = Configuration();
        configuration.ApplicationMode = SelectionApplicationMode.Add;
        configuration.Groups[0].Mode = SelectionGroupMode.Exclude;
        configuration.Groups[1].Mode = SelectionGroupMode.Disabled;
        var tagged = configuration.Groups[0].Filter.Children[0].Children[0].Condition;
        tagged.Parameter.Key = FilterEngine.TaggedParameterPrefix + "builtin:-1006904";
        tagged.Parameter.Name = "Departamento";

        var json = SelectionConfigurationStore.Serialize(configuration);
        var restored = SelectionConfigurationStore.Deserialize(json);
        Check(SelectionConfigurationStore.Serialize(restored) == json);
        Check(restored.Version == SelectionConfigurationStore.CurrentVersion && restored.ApplicationMode == SelectionApplicationMode.Add);
        var marked = restored.Groups[0];
        Check(marked.Name == "Etiquetas de baños" && marked.Scope == "SelectedViews" && marked.Mode == SelectionGroupMode.Exclude);
        Check(marked.Views.Single().UniqueId == configuration.Groups[0].Views.Single().UniqueId);
        Check(marked.Categories.Select(category => category.Key).SequenceEqual(new[] { "-2005020", "4294967327" }));
        Check(marked.Filter.MatchAll && !marked.Filter.Children.Single().MatchAll);
        Check(marked.Filter.Children.Single().Children.Select(node => node.Condition.Value).SequenceEqual(new[] { "Baño", "Accesible" }));
        Check(marked.Filter.Children[0].Children[0].Condition.Parameter.Identity == tagged.Parameter.Identity);
        Check(restored.Groups[1].Scope == "Project" && restored.Groups[1].Views.Count == 0 &&
            restored.Groups[1].Categories.Count == 0 && restored.Groups[1].Mode == SelectionGroupMode.Disabled);
        ExpectFormatError(() => PresetStore.Validate(new Preset
        {
            Filter = marked.Filter,
            Columns = new List<ExportColumn>
            {
                new ExportColumn { Header = "Familia", Parameter = new ParameterDefinition { Key = "$family", Name = "Familia" } }
            }
        }));
        CheckLegacyDefaults();
        CheckTaggedMatches(marked.Filter);
    }

    internal static void InvalidFiles()
    {
        var json = SelectionConfigurationStore.Serialize(Configuration());
        RejectValue("Version", SelectionConfigurationStore.CurrentVersion + 1);
        RejectValue("Version", JToken.Parse("9223372036854775808"));
        RejectValue("ApplicationMode", 99);
        RejectValue("ApplicationMode", "Remove");
        RejectValue("Groups[0].Mode", -1);
        RejectValue("Groups[0].Mode", JValue.CreateNull());
        RejectValue("Format", "kebimsky.tag-cleanup-rules");
        RejectValue("Groups", new JArray());
        RejectValue("Groups[0].Scope", "activeView");
        RejectValue("Groups[0].Scope", "ActiveView");
        RejectValue("Groups[0].Categories[0].Key", "-0001");
        RejectValue("Groups[0].Categories[1].Key", "-2005020");
        RejectValue("Groups[0].Views[0].Name", JValue.CreateNull());
        RejectValue("Groups[0].Filter.Children[0].MatchAll", "false");
        Reject(root => ((JObject)root.SelectToken("Groups[0].Filter")!).Remove("Condition"));
        RejectValue("Groups[0].Filter.Children[0].Children[0].Condition.Operator", 99);
        RejectValue("Groups[0].Filter.Children[0].Children[0].Condition.Parameter.Key", "tagged:tagged:$family");
        RejectValue("Groups[0].Filter.Children[0].Children[0].Condition.Parameter.Key", "tagged:builtin:47");
        Reject(root => root["Unexpected"] = true);
        Reject(root => root["Version"] = 1);
        ExpectFormatError(() => SelectionConfigurationStore.Deserialize(json.Replace(
            "\"ApplicationMode\": 0,", "\"ApplicationMode\": 0, \"ApplicationMode\": 1,")));

        void RejectValue(string path, JToken value) => Reject(root => root.SelectToken(path)!.Replace(value));

        void Reject(Action<JObject> alter)
        {
            var token = JObject.Parse(json);
            alter(token);
            ExpectFormatError(() => SelectionConfigurationStore.Deserialize(token.ToString()));
        }
    }

    private static void CheckLegacyDefaults()
    {
        var token = JObject.Parse(SelectionConfigurationStore.Serialize(Configuration()));
        token.Remove("ApplicationMode");
        foreach (var group in token["Groups"].Cast<JObject>()) group.Remove("Mode");

        var current = SelectionConfigurationStore.Deserialize(token.ToString());
        Check(current.ApplicationMode == SelectionApplicationMode.Replace &&
            current.Groups.All(group => group.Mode == SelectionGroupMode.Include));

        token["Version"] = 1;
        var legacy = SelectionConfigurationStore.Deserialize(token.ToString());
        Check(legacy.Version == 1 && legacy.ApplicationMode == SelectionApplicationMode.Replace &&
            legacy.Groups.All(group => group.Mode == SelectionGroupMode.Include));
        var upgraded = SelectionConfigurationStore.Deserialize(SelectionConfigurationStore.Serialize(legacy));
        Check(upgraded.Version == SelectionConfigurationStore.CurrentVersion && upgraded.Groups.Count == legacy.Groups.Count);
    }

    private static void CheckTaggedMatches(FilterNode filter)
    {
        var tagged = filter.Children[0].Children[0].Condition;
        var direct = filter.Children[0].Children[1].Condition;
        var element = new ElementRecord();
        tagged.Operator = FilterOperator.IsMissing;
        Check(FilterEngine.CreateMatcher(filter)(element));
        Check(!FilterEngine.CreateMatcher(filter, allowTaggedConditions: false)(element));
        element.Parameters.Add(new ParameterValue { Definition = direct.Parameter, ExportValue = direct.Value, HasValue = true });
        Check(FilterEngine.CreateMatcher(filter, allowTaggedConditions: false)(element));
    }

    internal static void InvalidSavePreservesFile()
    {
        string folder = Path.Combine(Path.GetTempPath(), "selector-config-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "seleccion.json");
        try
        {
            var configuration = Configuration();
            SelectionConfigurationStore.Save(path, configuration);
            string original = File.ReadAllText(path);
            Check(SelectionConfigurationStore.Load(path).Groups.Count == 2);
            configuration.Groups.Clear();
            ExpectFormatError(() => SelectionConfigurationStore.Save(path, configuration));
            Check(File.ReadAllText(path) == original);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder);
        }
    }

    private static SelectionConfiguration Configuration() => new SelectionConfiguration
    {
        Groups = new List<SelectionGroupConfiguration>
        {
            new SelectionGroupConfiguration
            {
                Name = "Etiquetas de baños",
                Scope = "SelectedViews",
                Views = new List<SelectionViewReference>
                {
                    new SelectionViewReference { UniqueId = "8307adc2-2452-4b20-a906-d97f03ae5b31-000104ba", Name = "A101 · Planta" }
                },
                Categories = new List<SelectionCategoryReference>
                {
                    new SelectionCategoryReference { Key = "-2005020", Name = "Etiquetas de habitaciones" },
                    new SelectionCategoryReference { Key = "4294967327", Name = "Categoría local" }
                },
                Filter = new FilterNode
                {
                    Children = new List<FilterNode>
                    {
                        new FilterNode { MatchAll = false, Children = new List<FilterNode> { Contains("Baño"), Contains("Accesible") } }
                    }
                }
            },
            new SelectionGroupConfiguration { Name = "Proyecto", Scope = "Project" }
        }
    };

    private static FilterNode Contains(string text) => new FilterNode
    {
        Condition = new FilterCondition
        {
            Parameter = new ParameterDefinition { Key = "$family", Name = "Familia", Kind = ValueKind.Text },
            Operator = FilterOperator.Contains,
            Value = text
        }
    };

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Selection configuration assertion failed.");
    }

    private static void ExpectFormatError(Action action)
    {
        try { action(); }
        catch (FormatException) { return; }
        throw new InvalidOperationException("An invalid selection configuration was accepted.");
    }
}
