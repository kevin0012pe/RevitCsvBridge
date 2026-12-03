using Newtonsoft.Json.Linq;
using RevitCsvBridge.Core;

internal static class ElementToolsTests
{
    internal static void OrderedRules()
    {
        var specific = Rule("Accesible", "baño", "accesible");
        var general = Rule("Baño", "baño");
        var fallback = Rule("Resto");
        var configuration = Config(specific, general, fallback);
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(configuration, "Origen", "2mm", _ => "Baño general"), specific));
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(configuration, "Origen", "2mm", _ => "Baño accesible"), general));
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(configuration, "Origen", "2mm", _ => "Almacén"), fallback));
        specific.Enabled = false;
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(configuration, "Origen", "2mm", _ => "Baño"), general));
        configuration.Rules.Remove(fallback);
        Check(TypeRuleEngine.SelectRule(configuration, "Origen", "2mm", _ => "Almacén") == null);
    }

    internal static void OriginAndUnconditional()
    {
        var rule = Rule("Directa");
        rule.SourceFamily = "CSRT_Habitaciongeneral";
        rule.SourceType = "2mm";
        var config = Config(rule);
        Check(TypeRuleEngine.SelectRule(config, "Otra familia", "2mm", _ => throw new Exception("Unneeded field read")) == null);
        Check(TypeRuleEngine.SelectRule(config, "CSRT_Habitaciongeneral", "3mm", _ => throw new Exception("Unneeded field read")) == null);
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(config, " csrt_habitaciongeneral ", " 2MM ",
            _ => throw new Exception("Unconditional rule must not read fields")), rule));
        rule.SourceType = "";
        Check(TypeRuleEngine.Matches(rule, "CSRT_Habitaciongeneral", "Otro tipo", null));
        rule.SourceFamily = "";
        Check(TypeRuleEngine.Matches(rule, null, null, null));
        rule.Enabled = false;
        Check(!TypeRuleEngine.Matches(rule, null, null, null));
        rule.Enabled = true;
        rule.CategoryId = -2000480;
        Check(TypeRuleEngine.Matches(rule, "", "", null, -2000480));
        Check(!TypeRuleEngine.Matches(rule, "", "", null, -2005020), "Same names in another category must not match");
        Check(!TypeRuleEngine.Matches(rule, "", "", null), "An explicit category cannot match an unknown category");
        var otherCategory = Rule("Otra categoría");
        otherCategory.CategoryId = -2005020;
        Check(ReferenceEquals(TypeRuleEngine.SelectRule(Config(rule, otherCategory), "", "",
            _ => throw new Exception("Unconditional category match must not read fields"), -2005020), otherCategory));
        var row = new ElementOperationRow();
        int notifications = 0;
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ElementOperationRow.Selected)) notifications++; };
        row.Selected = true;
        row.Selected = true;
        row.Selected = false;
        Check(notifications == 2, "Selection filters must be notified only when the check changes");
    }

    internal static void IncludesAndExcludes()
    {
        var rule = Rule("Prueba", "baño; accesible\nprimer piso", "personal; restringido");
        Check(TypeRuleEngine.Matches(rule, "", "", "Baño público"));
        Check(TypeRuleEngine.Matches(rule, "", "", "Vestíbulo accesible"));
        Check(!TypeRuleEngine.Matches(rule, "", "", "Baño personal"));
        Check(!TypeRuleEngine.Matches(rule, "", "", "Baño accesible restringido"));
        rule.MatchAll = true;
        Check(!TypeRuleEngine.Matches(rule, "", "", "Baño accesible"));
        Check(TypeRuleEngine.Matches(rule, "", "", "Baño accesible - primer piso"));
        rule.IncludeText = "baño,accesible";
        Check(!TypeRuleEngine.Matches(rule, "", "", "Baño accesible"), "Comma must remain literal, not an implicit OR");
        Check(TypeRuleEngine.Matches(rule, "", "", "Baño,accesible"));
    }

    internal static void MissingVsEmpty()
    {
        var rule = Rule("Solo exclusión", "", "privado");
        Check(!TypeRuleEngine.Matches(rule, "", "", null), "Missing fields must not match exclusion-only rules");
        Check(TypeRuleEngine.Matches(rule, "", "", ""));
        Check(TypeRuleEngine.Matches(rule, "", "", "Público"));
        Check(!TypeRuleEngine.Matches(rule, "", "", "Privado"));
        rule.IncludeText = "baño";
        Check(!TypeRuleEngine.Matches(rule, "", "", ""));
        Check(!TypeRuleEngine.Matches(rule, "", "", null));
        rule.IncludeText = "";
        rule.ExcludeText = " ; \r\n ; ";
        Check(TypeRuleEngine.Matches(rule, "", "", null));
    }

    internal static void UnicodeAndWhitespace()
    {
        Check(TypeRuleEngine.Normalize("  Habitación\t  estándar\r\n ") == "HABITACIÓN ESTÁNDAR");
        Check(TypeRuleEngine.Normalize("ban\u0303o") == "BAÑO");
        var rule = Rule("NFC", "BAÑO\u00a0\u00a0ACCESIBLE");
        Check(TypeRuleEngine.Matches(rule, "", "", "ban\u0303o  accesible"));
        Check(!TypeRuleEngine.Matches(rule, "", "", "bano accesible"), "Accents are preserved");
        Check(TypeRuleEngine.Normalize(null) == "");
    }

    internal static void QuestionMarkDetection()
    {
        foreach (var text in new[] { "?", " ?? \r\n?", "\u00a0?\u00a0" })
        {
            Check(RoomTagText.IsOnlyQuestionMarks(text));
            Check(RoomTagText.ContainsQuestionMark(text));
        }
        foreach (var text in new[] { null, "", " \t\r\n", "Habitación", "¿" })
        {
            Check(!RoomTagText.IsOnlyQuestionMarks(text));
            Check(!RoomTagText.ContainsQuestionMark(text));
        }
        foreach (var text in new[] { "101 ?", "Nombre?", "¿?" })
        {
            Check(!RoomTagText.IsOnlyQuestionMarks(text));
            Check(RoomTagText.ContainsQuestionMark(text));
        }
    }

    internal static void CleanupRuleMatches()
    {
        const long doorTags = -2000460;
        const long roomTags = -2000480;
        var defaults = new CleanupRuleConfiguration().Rules.Single();
        Check(defaults.Match(doorTags, "Puerta", "Etiqueta", " ?\r\n?", false) == CleanupCriterion.OnlyQuestionMarks);
        Check(defaults.Match(roomTags, "Ambiente", "Etiqueta", "?", true) == CleanupCriterion.OnlyQuestionMarks);
        Check(defaults.Match(doorTags, "Puerta", "Etiqueta", "101 ?", true) == CleanupCriterion.None);

        var rule = new CleanupRule
        {
            CategoryId = doorTags, Family = "Puerta", Type = "Etiqueta",
            OnlyQuestionMarks = false, ContainsQuestionMark = true, Orphaned = true
        };
        Check(rule.Match(doorTags, "Puerta", "Etiqueta", "?", false) == CleanupCriterion.ContainsQuestionMark);
        Check(rule.Match(doorTags, "Puerta", "Etiqueta", "101 ?", false) == CleanupCriterion.ContainsQuestionMark);
        Check(rule.Match(doorTags, "Puerta", "Etiqueta", null, true) == CleanupCriterion.Orphaned);
        Check(rule.Match(doorTags, "Puerta", "Etiqueta", "101 ?", true) == (CleanupCriterion.ContainsQuestionMark | CleanupCriterion.Orphaned));
        Check(rule.Match(roomTags, "Puerta", "Etiqueta", "101 ?", true) == CleanupCriterion.None);
        Check(rule.Match(doorTags, "Puerta", "Otro tipo", "101 ?", true) == CleanupCriterion.None);
        Check(rule.Match(doorTags, "Otra familia", "Etiqueta", "101 ?", true) == CleanupCriterion.None);
        Check(rule.Match(doorTags, "Puerta", "Etiqueta", "¿", false) == CleanupCriterion.None);
    }

    internal static void CleanupRuleConfigRoundTrip()
    {
        WithPath(path =>
        {
            var configuration = new CleanupRuleConfiguration();
            configuration.Rules.Add(new CleanupRule
            {
                CategoryId = -2000480, Family = "Habitación", Type = "Número",
                OnlyQuestionMarks = false, Orphaned = true
            });
            configuration.Rules.Add(new CleanupRule { Family = "Puerta", OnlyQuestionMarks = false, ContainsQuestionMark = true });
            CleanupRuleStore.Save(path, configuration);
            string original = File.ReadAllText(path);
            var restored = CleanupRuleStore.Load(path);
            Check(CleanupRuleStore.Serialize(restored) == original);
            Check(CleanupRuleStore.Serialize(CleanupRuleStore.Deserialize(original)) == original);
            Check(restored.Rules.Count == 3);
            Check(restored.Rules[0].CategoryId == null && restored.Rules[0].OnlyQuestionMarks);
            Check(restored.Rules[1].CategoryId == -2000480 && restored.Rules[1].Family == "Habitación" && restored.Rules[1].Type == "Número" && restored.Rules[1].Orphaned);
            Check(restored.Rules[2].Family == "Puerta" && restored.Rules[2].ContainsQuestionMark);

            configuration.Rules[0].OnlyQuestionMarks = false;
            Throws<FormatException>(() => CleanupRuleStore.Save(path, configuration));
            Check(File.ReadAllText(path) == original);
        });
    }

    internal static void CleanupRuleConfigValidation()
    {
        string original = CleanupRuleStore.Serialize(new CleanupRuleConfiguration());
        Action<Action<JObject>> reject = mutate =>
        {
            var json = JObject.Parse(original);
            mutate(json);
            Throws<FormatException>(() => CleanupRuleStore.Deserialize(json.ToString()));
        };
        reject(json => json["Format"] = "kebimsky.type-rules");
        reject(json => json["Version"] = 2);
        reject(json => json["Rules"] = new JArray());
        reject(json => json["Rules"][0] = JValue.CreateNull());
        reject(json => json["Rules"][0]["CategoryId"] = -1);
        reject(json => json["Rules"][0]["CategoryId"] = "");
        reject(json => json["Rules"][0]["categoryId"] = -2000460);
        reject(json => json["Rules"][0]["Family"] = " ");
        reject(json => json["Rules"][0]["Type"] = JValue.CreateNull());
        reject(json => json["Rules"][0]["OnlyQuestionMarks"] = false);
        reject(json => json["Rules"][0]["OnlyQuestionMarks"] = "true");
        reject(json => ((JObject)json["Rules"][0]).Remove("Orphaned"));
        reject(json => json["Rules"][0]["Unexpected"] = true);
        Throws<FormatException>(() => CleanupRuleStore.Deserialize(original.Replace("\"Version\": 1", "\"Version\": 1, \"Version\": 1")));
    }

    internal static void ConfigRoundTrip()
    {
        WithPath(path =>
        {
            var rule = Rule("Público", "baño; hall\nvestíbulo", "personal");
            rule.Field = RuleField.InstanceParameter;
            rule.ParameterName = "Departamento";
            rule.MatchAll = true;
            rule.SourceFamily = "CSRT_Habitaciongeneral";
            rule.SourceType = "2mm";
            rule.TargetFamily = "CSRT_HabitacionStandar";
            rule.TargetType = "2.5mm";
            var config = Config(rule, Rule("Alternativa"));
            config.Scope = ElementToolScope.Selection;
            TypeChangeStore.Save(path, config);
            var read = TypeChangeStore.Load(path);
            Check(read.Format == "kebimsky.type-rules" && read.Version == 1 && read.Scope == ElementToolScope.Selection);
            Check(read.Rules.Count == 2 && read.Rules[0].IncludeText == rule.IncludeText && read.Rules[0].ExcludeText == rule.ExcludeText);
            Check(read.Rules[0].SourceFamily == rule.SourceFamily && read.Rules[0].SourceType == "2mm");
            Check(read.Rules[0].TargetFamily == rule.TargetFamily && read.Rules[0].TargetType == "2.5mm");
            Check(read.Rules[0].Field == RuleField.InstanceParameter && read.Rules[0].ParameterName == "Departamento" && read.Rules[0].MatchAll);
            // New files carry category identity; old v1 files without category members remain readable.
            var legacyJson = JObject.Parse(File.ReadAllText(path));
            foreach (var entry in legacyJson["Rules"].Cast<JObject>())
            {
                entry.Remove("CategoryId");
                entry.Remove("CategoryName");
            }
            File.WriteAllText(path, legacyJson.ToString());
            Check(TypeChangeStore.Load(path).Rules.All(entry => !entry.CategoryId.HasValue));
            config.Version = 2;
            foreach (var entry in config.Rules) { entry.CategoryId = -2000480; entry.CategoryName = "Etiquetas de habitación"; }
            TypeChangeStore.Save(path, config);
            read = TypeChangeStore.Load(path);
            Check(read.Version == 2 && read.Rules.All(entry => entry.CategoryId == -2000480));
            Check(read.Rules[0].CategoryName == "Etiquetas de habitación");
            // Files written before the sheet scopes have no view members: all kinds, view-owned only, no views.
            Check(read.Views.Count == 0 && read.ViewKinds.Count == 0 && read.ViewOwnedOnly);
            var oldJson = JObject.Parse(File.ReadAllText(path));
            Check(oldJson.Remove("Views") && oldJson.Remove("ViewKinds") && oldJson.Remove("ViewOwnedOnly"));
            File.WriteAllText(path, oldJson.ToString());
            read = TypeChangeStore.Load(path);
            Check(read.Views.Count == 0 && read.ViewKinds.Count == 0 && read.ViewOwnedOnly && read.Scope == ElementToolScope.Selection);
            // Existing scopes keep their stored numbers; the sheet scopes are appended.
            Check((int)ElementToolScope.ActiveView == 0 && (int)ElementToolScope.Selection == 1 && (int)ElementToolScope.Project == 2);
            config.Scope = ElementToolScope.SelectedViews;
            config.Views = new List<string> { "sheet-a101", "legend-1" };
            config.ViewKinds = new List<string> { "FloorPlan", TypeChangeViewKinds.Sheet };
            config.ViewOwnedOnly = false;
            TypeChangeStore.Save(path, config);
            read = TypeChangeStore.Load(path);
            Check(read.Scope == ElementToolScope.SelectedViews && read.Views.SequenceEqual(config.Views) &&
                read.ViewKinds.SequenceEqual(config.ViewKinds) && !read.ViewOwnedOnly);
            Check(TypeChangeConfiguration.UsesViewList(ElementToolScope.ActiveSheet) && TypeChangeConfiguration.UsesViewList(ElementToolScope.SelectedViews) &&
                !TypeChangeConfiguration.UsesViewList(ElementToolScope.ActiveView) && !TypeChangeConfiguration.UsesViewList(ElementToolScope.Selection));
            Check(TypeChangeViewKinds.Normalize("Walkthrough") == TypeChangeViewKinds.Other && TypeChangeViewKinds.Normalize("FloorPlan") == "FloorPlan");
            config.Rules.Clear();
            TypeChangeStore.Save(path, config);
            Check(TypeChangeStore.Load(path).Rules.Count == 0);
        });
    }

    internal static void ConfigValidation()
    {
        Throws<FormatException>(() => TypeChangeStore.Validate(null));
        Action<Action<TypeChangeConfiguration>> reject = mutate =>
        {
            var config = Config(Rule("Válida"));
            mutate(config);
            Throws<FormatException>(() => TypeChangeStore.Validate(config));
        };
        reject(c => c.Format = "another-tool");
        reject(c => c.Version = 3);
        reject(c => c.Version = 2); // A v2 enabled rule must specify its category.
        reject(c => c.Rules[0].CategoryId = 0);
        reject(c => c.Rules[0].CategoryId = -1);
        reject(c => c.Rules[0].CategoryName = null);
        reject(c => c.Scope = (ElementToolScope)99);
        reject(c => c.Rules = null);
        reject(c => c.Rules.Add(null));
        reject(c => c.Rules[0].Field = (RuleField)99);
        reject(c => c.Rules[0].Name = null);
        reject(c => c.Rules[0].SourceFamily = null);
        reject(c => c.Rules[0].TargetFamily = " ");
        reject(c => c.Rules[0].TargetType = "");
        reject(c => c.Rules[0].IncludeText = null);
        reject(c => c.Rules[0].ExcludeText = "\0");
        reject(c => c.Rules[0].TargetType = new string('a', 1025));
        reject(c => c.Rules[0].IncludeText = new string('a', 16385));
        reject(c => c.Rules[0].IncludeText = string.Join(";", Enumerable.Repeat("x", 257)));
        reject(c => c.Rules = Enumerable.Range(0, 257).Select(i => Rule("R" + i)).ToList());
        reject(c => { c.Rules[0].Field = RuleField.TypeParameter; c.Rules[0].IncludeText = "x"; c.Rules[0].ParameterName = " "; });
        reject(c => c.ViewKinds = null);
        reject(c => c.ViewKinds.Add("Schedule"));
        reject(c => c.ViewKinds.AddRange(new[] { "FloorPlan", "FloorPlan" }));
        reject(c => c.Views = null);
        reject(c => c.Views.Add(" "));
        reject(c => c.Views.AddRange(new[] { "a", "a" }));
        reject(c => c.Views = Enumerable.Range(0, TypeChangeStore.MaxViews + 1).Select(i => "v" + i).ToList());
        var sheetScope = Config(Rule("Lámina"));
        sheetScope.Scope = ElementToolScope.ActiveSheet;
        sheetScope.ViewKinds.Add(TypeChangeViewKinds.Other);
        TypeChangeStore.Validate(sheetScope);
        var unconditional = Config(Rule("Sin campo"));
        unconditional.Rules[0].Field = RuleField.TypeParameter;
        TypeChangeStore.Validate(unconditional);
        unconditional.Version = 2;
        unconditional.Rules[0].CategoryId = -2000480;
        TypeChangeStore.Validate(unconditional);
        unconditional.Rules[0].CategoryId = null;
        unconditional.Rules[0].Enabled = false;
        TypeChangeStore.Validate(unconditional);
        Check(new TypeChangeConfiguration().Version == 2);
    }

    internal static void MalformedConfigFiles()
    {
        WithPath(path =>
        {
            TypeChangeStore.Save(path, Config(Rule("Válida")));
            string original = File.ReadAllText(path);
            Action<Action<JObject>> reject = mutate =>
            {
                var json = JObject.Parse(original);
                mutate(json);
                File.WriteAllText(path, json.ToString());
                Throws<FormatException>(() => TypeChangeStore.Load(path));
            };
            reject(j => j.Remove("Format"));
            reject(j => j["Version"] = 42);
            reject(j => j["Scope"] = "UnknownScope");
            reject(j => j["Rules"] = JValue.CreateNull());
            reject(j => j["Unexpected"] = true);
            reject(j => ((JObject)j["Rules"][0]).Remove("Enabled"));
            reject(j => j["Rules"][0]["Enabled"] = JValue.CreateNull());
            reject(j => j["Rules"][0]["SourceType"] = JValue.CreateNull());
            reject(j => j["Rules"][0]["Unexpected"] = 1);
            reject(j => j["Views"] = JValue.CreateNull());
            reject(j => j["ViewKinds"] = new JArray("NoSuchKind"));
            foreach (var text in new[] { "{", "null", original + "{}", original.Replace("\"Version\": 1", "\"Version\": 1, \"Version\": 1") })
            {
                File.WriteAllText(path, text);
                Throws<FormatException>(() => TypeChangeStore.Load(path));
            }
            File.WriteAllText(path, new string(' ', checked((int)TypeChangeStore.MaxBytes + 1)));
            Throws<FormatException>(() => TypeChangeStore.Load(path));
        });
    }

    internal static void InvalidSavePreservesFile()
    {
        WithPath(path =>
        {
            var config = Config(Rule("Conservar"));
            TypeChangeStore.Save(path, config);
            string original = File.ReadAllText(path);
            config.Rules[0].TargetType = "";
            Throws<FormatException>(() => TypeChangeStore.Save(path, config));
            Check(File.ReadAllText(path) == original);
            Check(TypeChangeStore.Load(path).Rules[0].Name == "Conservar");
        });
    }

    private static TypeChangeRule Rule(string name, string include = "", string exclude = "") => new TypeChangeRule
    {
        Name = name, TargetFamily = "Destino", TargetType = "2.5mm", IncludeText = include, ExcludeText = exclude
    };
    private static TypeChangeConfiguration Config(params TypeChangeRule[] rules) => new TypeChangeConfiguration { Version = 1, Rules = rules.ToList() };
    private static void Check(bool value, string message = "Assertion failed") { if (!value) throw new Exception(message); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static void WithPath(Action<string> action)
    {
        string path = Path.Combine(Path.GetTempPath(), "kebimsky-rules-" + Guid.NewGuid().ToString("N") + ".json");
        try { action(path); }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
