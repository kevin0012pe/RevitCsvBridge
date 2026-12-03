using RevitCsvBridge.Core;
using Newtonsoft.Json;

// Dependency-light regression runner: exits nonzero for any failed assertion.
var tests = new (string Name, Action Run)[]
{
    ("Type rules preserve order, exclusions fall through and no match preserves", ElementToolsTests.OrderedRules),
    ("Type rules enforce source family/type and unconditional mappings avoid field reads", ElementToolsTests.OriginAndUnconditional),
    ("Type rules implement any/all inclusion and exclusion veto", ElementToolsTests.IncludesAndExcludes),
    ("Type rules distinguish missing fields from empty values", ElementToolsTests.MissingVsEmpty),
    ("Type rules normalize NFC, whitespace and case while preserving accents", ElementToolsTests.UnicodeAndWhitespace),
    ("Room tag question mark detection distinguishes pure and mixed text", ElementToolsTests.QuestionMarkDetection),
    ("Cleanup rules combine criteria and restrict category, family and type", ElementToolsTests.CleanupRuleMatches),
    ("Cleanup rule files preserve stacked rules and survive failed saves", ElementToolsTests.CleanupRuleConfigRoundTrip),
    ("Cleanup rule files reject unsupported, incomplete and empty rules", ElementToolsTests.CleanupRuleConfigValidation),
    ("Selector JSON preserves groups, views, 64-bit categories and nested filters", SelectionConfigurationTests.RoundTrip),
    ("Selector JSON rejects invalid schemas, identities and filter nodes", SelectionConfigurationTests.InvalidFiles),
    ("A failed selector export preserves the existing configuration", SelectionConfigurationTests.InvalidSavePreservesFile),
    ("Type rule configurations round trip all fields and preserve order", ElementToolsTests.ConfigRoundTrip),
    ("Type rule configurations reject invalid identities, enums, nulls and resource limits", ElementToolsTests.ConfigValidation),
    ("Type rule JSON rejects missing, unknown, duplicate, malformed and oversized data", ElementToolsTests.MalformedConfigFiles),
    ("Invalid type rule save preserves the existing configuration", ElementToolsTests.InvalidSavePreservesFile),
    ("Long export keeps empty apart from 0, escapes text and repeats byte for byte", LongExportTests.RoundTripAndSummary),
    ("Long export rejects unordered, duplicated or inconsistent rows and keeps the old file", LongExportTests.RejectsInconsistentRows),
    ("Long export advances in slices, cancels cleanly and saves the binding catalog", LongExportTests.SlicedProgressCancelAndBindings),
    ("Move distances parse dot, comma and sign, and describe the screen direction", MoveOffsetTests.ParseAndDescribe),
    ("Move configurations round trip, merge by name and keep the file on a failed save", MoveOffsetTests.RoundTripAndMerge),
    ("Move configurations reject foreign, malformed and out-of-range files", MoveOffsetTests.InvalidFiles),
    ("CSV quoted delimiter, multiline, quotes, Unicode and whitespace round trip", CsvRoundTrip),
    ("CSV BOM, LF, trailing empty fields and final newline", CsvVariants),
    ("CSV malformed quotes rejected", CsvInvalid),
    ("Unedited export import has zero changes", NoOpRoundTrip),
    ("Typed invariant values normalized; text whitespace preserved", TypedImport),
    ("Numeric filter tolerance respects units and zero exactness", NumericTolerance),
    ("Invalid nonfinite, locale decimal, overflow and boolean rejected", InvalidTypes),
    ("Missing and empty values have distinct filtering semantics", MissingVsEmpty),
    ("Nested AND OR groups, numeric and case-sensitive filters", NestedFilters),
    ("Malformed nested or oversized filter trees rejected", InvalidFilters),
    ("Category selection and header-only empty export", CategorySelection),
    ("Missing cell remains absent in sidecar; assigning rejected", MissingImport),
    ("Empty keep preserves value; clear only clears text", EmptyPolicies),
    ("Unchanged read-only values allowed; edits rejected", ReadOnly),
    ("Reserved and case-ambiguous headers rejected", HeaderValidation),
    ("Unknown headers rejected; reordered or omitted columns allowed", ReorderedColumns),
    ("Duplicate row identifiers rejected", DuplicateRows),
    ("Rows from another model or export rejected", WrongProvenance),
    ("Deleted, unknown and stale elements rejected", StaleElements),
    ("Model change validation remains strict by default and when enabled", StrictModelChanges),
    ("Disabled model validation applies CSV values including unchanged exported values", OverwriteModelChanges),
    ("Disabled model validation skips values already equal to current model", CurrentValueNoOp),
    ("Disabled model validation keeps current empty-policy values or clears text", CurrentEmptyPolicies),
    ("Disabled model validation captures the latest preview values for apply", LatestExpectedValues),
    ("Disabled model validation preserves read-only metadata but rejects CSV edits", CurrentReadOnly),
    ("Disabled model validation retains identity definition and owner protection", CurrentProtection),
    ("Disabled model validation retains type conflicts and aggregation", CurrentTypeConflicts),
    ("Changed parameter definition and type owner rejected", ChangedDefinition),
    ("Type proposals conflicting with unchanged rows rejected in either order", TypeConflicts),
    ("Equal repeated type assignments become exactly one change", TypeAggregation),
    ("Omitted rows do not introduce type conflicts", SubsetRows),
    ("Duplicate parameter and element identities rejected", DuplicateIdentities),
    ("Presets serialize safely and round trip", PresetRoundTrip),
    ("32-bit and 64-bit parameter identities survive presets and CSV imports", ParameterIdentityWidths),
    ("Invalid future null and malformed presets rejected", InvalidPresets),
    ("JSON duplicate properties, metadata and missing schema rejected", InvalidJson),
    ("Manifest save load and UTF-8 BOM", ManifestRoundTrip),
    ("Pair save failure restores existing CSV and retains sidecar destination", PairRollback),
    ("Manifest corrupt duplicate ownership and future schema rejected", InvalidManifest),
    ("CSV field and column resource bounds enforced", CsvLimits),
    ("Invalid edited numeric blocks entire otherwise-valid plan", AtomicPlan),
    ("Unchanged typed values after JSON sidecar load have zero changes", TypedSidecarRoundTrip),
    ("Source exports keep colliding element IDs and provenance in separate models", SourceSeparation),
    ("Source exports use only supplied sources and deduplicate models by identity", SourceSelectionAndDeduplication),
    ("Empty source models retain a header-only CSV and their own manifest", SourceEmptyModels),
    ("Source export columns preserve each model's local numeric units", SourceLocalUnits),
    ("Source export never resolves by name and rejects incompatible definitions", SourceDefinitions),
    ("Source filters preserve semantics and reject incompatible numeric units", SourceFilters),
    ("Source export validates identities and unavailable models", SourceIdentities),
    ("Source export can be edited and imported only in its source model", SourceOriginImport),
    ("Numbers use the shortest exact text and hide unit-conversion noise", CleanNumbers),
    ("Readable numeric exports round trip without changes; edits keep typed precision", CleanNumberImport)
};
int failures = 0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception ex) { failures++; Console.Error.WriteLine("FAIL " + test.Name + "\n" + ex); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed.");
return failures == 0 ? 0 : 1;

static void Check(bool value, string message = "Assertion failed") { if (!value) throw new Exception(message); }
static void NumericTolerance()
{
    var f = Fixture(Val(Def("Longitud", ValueKind.Number), "999.9999999999999"));
    var condition = new FilterCondition { Parameter = f.Preset.Columns[0].Parameter, Operator = FilterOperator.Equal, Value = "1000" };
    var node = new FilterNode { Condition = condition };
    Check(FilterEngine.Matches(f.Snapshot.Elements[0], node));
    condition.NumericTolerance = 0;
    Check(!FilterEngine.Matches(f.Snapshot.Elements[0], node));
    condition.NumericTolerance = double.NaN;
    Throws<FormatException>(() => FilterEngine.Matches(f.Snapshot.Elements[0], node));
}
static void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}
static T Copy<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));
static ParameterDefinition Def(string name, ValueKind kind = ValueKind.Text, ParameterScope scope = ParameterScope.Instance)
    => new ParameterDefinition { Key = "project:" + name, Name = name, Kind = kind, Scope = scope };
static ParameterValue Val(ParameterDefinition def, string value, string uid = "e1", bool writable = true, bool has = true)
    => new ParameterValue { Definition = def, ExportValue = value, RawValue = value, OwnerUniqueId = def.Scope == ParameterScope.Type ? "t1" : uid, CanWrite = writable, HasValue = has };
static (ModelSnapshot Snapshot, Preset Preset, ExportBundle Bundle) Fixture(params ParameterValue[] parameters)
{
    if (parameters.Length == 0) parameters = new[] { Val(Def("Marca"), "P-01") };
    var snapshot = new ModelSnapshot { ModelKey = "model-guid|C:/model.rvt", ModelTitle = "Modelo", Elements = new List<ElementRecord>
    { new ElementRecord { UniqueId = "e1", Id = "101", CategoryKey = "-2000014", TypeUniqueId = "t1", Parameters = parameters.ToList() } } };
    var preset = new Preset { Name = "Puertas", Columns = parameters.Select(p => new ExportColumn { Header = p.Definition.Name, Parameter = Copy(p.Definition) }).ToList() };
    return (snapshot, preset, ExchangeService.CreateExport(snapshot, preset));
}
static string Edit(ExportBundle bundle, string header, string value, int row = 1)
{
    var table = CsvCodec.Parse(bundle.Csv, bundle.Manifest.Delimiter[0]);
    table[row][table[0].IndexOf(header)] = value;
    return CsvCodec.Write(table, bundle.Manifest.Delimiter[0]);
}
static ImportPlan Plan((ModelSnapshot Snapshot, Preset Preset, ExportBundle Bundle) fixture, string csv = null, EmptyCellPolicy policy = EmptyCellPolicy.Keep, bool validateModelChanges = true)
    => ImportPlanner.Create(csv ?? fixture.Bundle.Csv, fixture.Bundle.Manifest, fixture.Snapshot, policy, validateModelChanges);
static void Blocked(ImportPlan plan) => Check(plan.Issues.Count > 0 && !plan.CanApply, "Expected a blocking issue.");
static void Clean(ImportPlan plan, int changes) => Check(plan.Issues.Count == 0 && plan.Changes.Count == changes,
    $"Expected {changes} changes; got {plan.Changes.Count}, issues: " + string.Join("; ", plan.Issues.Select(i => i.Message)));
static void CsvRoundTrip()
{
    var fields = new List<List<string>> { new() { "A", "B", "C", "D", "E" }, new() { "ñ中文😀", " a ", "uno,dos", "primera\r\nsegunda", "comillas \"dobles\"" }, new() { "", "", "x", "", "" } };
    string csv = CsvCodec.Write(fields, ',');
    Check(JsonConvert.SerializeObject(fields) == JsonConvert.SerializeObject(CsvCodec.Parse(csv, ',')));
}
static void CsvVariants()
{
    var rows = CsvCodec.Parse("\uFEFFA;B;C\n1;2;\n", ';');
    Check(rows.Count == 2 && rows[1].Count == 3 && rows[1][2] == "");
    Check(CsvCodec.Parse("", ',').Count == 0);
    Check(CsvCodec.Parse("\"\"", ',')[0][0] == "");
}
static void CsvInvalid()
{
    foreach (var csv in new[] { "a,\"unterminated", "ab\"c,d", "\"a\"x,b", "\"a\" \n", "a\rb", "a\0b" }) Throws<FormatException>(() => CsvCodec.Parse(csv, ','));
}
static void NoOpRoundTrip() { var f = Fixture(); Clean(Plan(f), 0); Check(Plan(f).UnchangedCells == 1); }
static void TypedImport()
{
    var f = Fixture(Val(Def("Texto"), "X"), Val(Def("Numero", ValueKind.Number), "1.25"), Val(Def("Entero", ValueKind.Integer), "12"), Val(Def("Booleano", ValueKind.Boolean), "true"));
    var table = CsvCodec.Parse(f.Bundle.Csv, ',');
    table[1][3] = "  á  "; table[1][4] = "2.500"; table[1][5] = "+13"; table[1][6] = "FALSE";
    var plan = Plan(f, CsvCodec.Write(table, ',')); Clean(plan, 4);
    Check(plan.Changes.Single(c => c.Header == "Texto").NewValue == "  á  ");
    Check(plan.Changes.Single(c => c.Header == "Numero").NewValue == "2.5");
    Check(plan.Changes.Single(c => c.Header == "Entero").NewValue == "13");
    Check(plan.Changes.Single(c => c.Header == "Booleano").NewValue == "false");
    Clean(Plan(f, Edit(f.Bundle, "Numero", "1.25000")), 0);
}
static void InvalidTypes()
{
    foreach (var value in new[] { "NaN", "Infinity", "1,25", "1e9999", "1 000", "abc" })
    { var f = Fixture(Val(Def("N", ValueKind.Number), "1")); Blocked(Plan(f, Edit(f.Bundle, "N", value))); }
    var integer = Fixture(Val(Def("N", ValueKind.Integer), "1")); Blocked(Plan(integer, Edit(integer.Bundle, "N", "2147483648")));
    var boolean = Fixture(Val(Def("N", ValueKind.Boolean), "true")); Blocked(Plan(boolean, Edit(boolean.Bundle, "N", "sí")));
}
static FilterNode Condition(ParameterDefinition def, FilterOperator op, string value = "", bool sensitive = false)
    => new() { Condition = new FilterCondition { Parameter = def, Operator = op, Value = value, CaseSensitive = sensitive } };
static void MissingVsEmpty()
{
    var def = Def("Falta"); var f = Fixture(); var e = f.Snapshot.Elements[0];
    Check(FilterEngine.Matches(e, Condition(def, FilterOperator.IsMissing)));
    Check(!FilterEngine.Matches(e, Condition(def, FilterOperator.IsEmpty)));
    Check(!FilterEngine.Matches(e, Condition(def, FilterOperator.NotEqual, "A")));
    e.Parameters.Add(Val(def, "", has: false));
    Check(!FilterEngine.Matches(e, Condition(def, FilterOperator.IsMissing)));
    Check(FilterEngine.Matches(e, Condition(def, FilterOperator.IsEmpty)));
    Check(!FilterEngine.Matches(e, Condition(def, FilterOperator.NotEqual, "A")));
}
static void NestedFilters()
{
    var t = Def("Texto"); var n = Def("Numero", ValueKind.Number);
    var f = Fixture(Val(t, "Puerta Norte"), Val(n, "2.5"));
    var filter = new FilterNode { Children = new() { Condition(t, FilterOperator.Contains, "PUERTA"), new FilterNode { MatchAll = false, Children = new() { Condition(n, FilterOperator.Greater, "3"), Condition(n, FilterOperator.Equal, "2.500") } } } };
    Check(FilterEngine.Matches(f.Snapshot.Elements[0], filter));
    Check(!FilterEngine.Matches(f.Snapshot.Elements[0], Condition(t, FilterOperator.StartsWith, "puerta", true)));
    Check(FilterEngine.Matches(f.Snapshot.Elements[0], new FilterNode { MatchAll = false }));
}
static void InvalidFilters()
{
    var f = Fixture(); f.Preset.Filter.Children.Add(new FilterNode()); Throws<FormatException>(() => PresetStore.Validate(f.Preset));
    f.Preset.Filter = Condition(Def("X"), FilterOperator.Greater, "A"); Throws<FormatException>(() => PresetStore.Validate(f.Preset));
    var root = new FilterNode(); var node = root;
    for (int i = 0; i < 10; i++) { var child = new FilterNode(); node.Children.Add(child); node = child; }
    node.Children.Add(Condition(Def("X"), FilterOperator.Equal, "A")); f.Preset.Filter = root;
    Throws<FormatException>(() => PresetStore.Validate(f.Preset));
    root = new FilterNode(); root.Children.Add(root); f.Preset.Filter = root; Throws<FormatException>(() => PresetStore.Validate(f.Preset));
}
static void CategorySelection()
{
    var f = Fixture(); f.Preset.CategoryKeys.Add("absent"); var bundle = ExchangeService.CreateExport(f.Snapshot, f.Preset);
    Check(bundle.Manifest.Rows.Count == 0 && CsvCodec.Parse(bundle.Csv, ',').Count == 1);
    Clean(ImportPlanner.Create(bundle.Csv, bundle.Manifest, f.Snapshot, EmptyCellPolicy.Keep), 0);
}
static void MissingImport()
{
    var f = Fixture(); f.Preset.Columns.Add(new ExportColumn { Header = "Falta", Parameter = Def("Falta") });
    f.Bundle = ExchangeService.CreateExport(f.Snapshot, f.Preset); Check(f.Bundle.Manifest.Rows[0].Cells.Count == 1);
    Clean(Plan(f), 0); Blocked(Plan(f, Edit(f.Bundle, "Falta", "X")));
}
static void EmptyPolicies()
{
    var f = Fixture(); string csv = Edit(f.Bundle, "Marca", ""); Clean(Plan(f, csv), 0);
    var clear = Plan(f, csv, EmptyCellPolicy.ClearText); Clean(clear, 1); Check(clear.Changes[0].NewValue == "");
    var number = Fixture(Val(Def("N", ValueKind.Number), "2")); Blocked(Plan(number, Edit(number.Bundle, "N", ""), EmptyCellPolicy.ClearText));
    var unset = Fixture(Val(Def("N", ValueKind.Number), "", has: false)); Clean(Plan(unset, policy: EmptyCellPolicy.ClearText), 0);
}
static void ReadOnly()
{
    foreach (var kind in new[] { ValueKind.Text, ValueKind.ElementReference })
    {
        var f = Fixture(Val(Def("R", kind), "123", writable: false)); Clean(Plan(f), 0); Blocked(Plan(f, Edit(f.Bundle, "R", "456")));
    }
}
static void HeaderValidation()
{
    var f = Fixture(); f.Preset.Columns[0].Header = "__uniqueid"; Throws<FormatException>(() => PresetStore.Validate(f.Preset));
    f = Fixture(); f.Preset.Columns.Add(new ExportColumn { Header = "marca", Parameter = Def("Otra") }); Throws<FormatException>(() => PresetStore.Validate(f.Preset));
    f = Fixture(); var table = CsvCodec.Parse(f.Bundle.Csv, ','); table[0][3] = "__UniqueId"; Blocked(Plan(f, CsvCodec.Write(table, ',')));
}
static void ReorderedColumns()
{
    var f = Fixture(Val(Def("A"), "a"), Val(Def("B"), "b"));
    var table = CsvCodec.Parse(f.Bundle.Csv, ','); foreach (var row in table) row.Reverse(); Clean(Plan(f, CsvCodec.Write(table, ',')), 0);
    table = CsvCodec.Parse(f.Bundle.Csv, ','); foreach (var row in table) row.RemoveAt(3); table[1][3] = "new"; Clean(Plan(f, CsvCodec.Write(table, ',')), 1);
    table[0][3] = "Otro"; Blocked(Plan(f, CsvCodec.Write(table, ',')));
}
static void DuplicateRows()
{
    var f = Fixture(); var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows.Add(rows[1]); Blocked(Plan(f, CsvCodec.Write(rows, ',')));
}
static void WrongProvenance()
{
    var f = Fixture(); Blocked(Plan(f, Edit(f.Bundle, "__ModelKey", "otro"))); Blocked(Plan(f, Edit(f.Bundle, "__ExportId", Guid.NewGuid().ToString())));
    f.Snapshot.ModelKey = "otro"; Blocked(Plan(f));
}
static void StaleElements()
{
    var f = Fixture(); f.Snapshot.Elements[0].Parameters[0].RawValue = "changed"; Blocked(Plan(f));
    f = Fixture(); f.Snapshot.Elements[0].Parameters[0].HasValue = false; Blocked(Plan(f));
    f = Fixture(); f.Snapshot.Elements.Clear(); Blocked(Plan(f));
    f = Fixture(); Blocked(Plan(f, Edit(f.Bundle, "__UniqueId", "unknown")));
}
static void StrictModelChanges()
{
    var f = Fixture(); var current = f.Snapshot.Elements[0].Parameters[0];
    current.RawValue = current.ExportValue = "current";
    var defaultPlan = ImportPlanner.Create(f.Bundle.Csv, f.Bundle.Manifest, f.Snapshot, EmptyCellPolicy.Keep);
    Blocked(defaultPlan); Check(defaultPlan.Issues[0].Message.Contains("cambió desde la exportación"));
    Blocked(Plan(f, Edit(f.Bundle, "Marca", "current"), validateModelChanges: true));
    f = Fixture(); f.Snapshot.Elements[0].Parameters[0].HasValue = false;
    Blocked(Plan(f));
}
static void OverwriteModelChanges()
{
    var f = Fixture(); var current = f.Snapshot.Elements[0].Parameters[0];
    current.RawValue = current.ExportValue = "current";
    var edited = Plan(f, Edit(f.Bundle, "Marca", "desired"), validateModelChanges: false); Clean(edited, 1);
    Check(edited.Changes[0].OldValue == "current" && edited.Changes[0].NewValue == "desired");
    var unchangedCsv = Plan(f, validateModelChanges: false); Clean(unchangedCsv, 1);
    Check(unchangedCsv.Changes[0].OldValue == "current" && unchangedCsv.Changes[0].NewValue == "P-01",
        "An editable CSV value must remain the requested value even when it equals the old export.");
}
static void CurrentValueNoOp()
{
    var f = Fixture(Val(Def("N", ValueKind.Number), "1.25")); var current = f.Snapshot.Elements[0].Parameters[0];
    current.RawValue = "0.0025"; current.ExportValue = "2.5";
    var plan = Plan(f, Edit(f.Bundle, "N", "2.5000"), validateModelChanges: false); Clean(plan, 0);
    Check(plan.UnchangedCells == 1 && !plan.CanApply);
    Blocked(Plan(f, Edit(f.Bundle, "N", "2,5"), validateModelChanges: false));
}
static void CurrentEmptyPolicies()
{
    var f = Fixture(); var current = f.Snapshot.Elements[0].Parameters[0];
    current.RawValue = current.ExportValue = "current"; string blank = Edit(f.Bundle, "Marca", "");
    Clean(Plan(f, blank, EmptyCellPolicy.Keep, false), 0);
    var clear = Plan(f, blank, EmptyCellPolicy.ClearText, false); Clean(clear, 1);
    Check(clear.Changes[0].OldValue == "current" && clear.Changes[0].NewValue == "");
    var number = Fixture(Val(Def("N", ValueKind.Number), "", has: false));
    current = number.Snapshot.Elements[0].Parameters[0]; current.RawValue = current.ExportValue = "2"; current.HasValue = true;
    Clean(Plan(number, policy: EmptyCellPolicy.Keep, validateModelChanges: false), 0);
    Blocked(Plan(number, policy: EmptyCellPolicy.ClearText, validateModelChanges: false));
    current.RawValue = current.ExportValue = ""; current.HasValue = false;
    Clean(Plan(number, policy: EmptyCellPolicy.ClearText, validateModelChanges: false), 0);
}
static void LatestExpectedValues()
{
    var f = Fixture(Val(Def("N", ValueKind.Number), "1")); var current = f.Snapshot.Elements[0].Parameters[0];
    current.RawValue = "0.002"; current.ExportValue = "2";
    var first = Plan(f, validateModelChanges: false); Clean(first, 1);
    Check(first.Changes[0].ExpectedRawValue == "0.002" && first.Changes[0].ExpectedHasValue && first.Changes[0].OldValue == "2");
    current.RawValue = current.ExportValue = ""; current.HasValue = false;
    var latest = Plan(f, validateModelChanges: false); Clean(latest, 1);
    Check(latest.Changes[0].ExpectedRawValue == "" && !latest.Changes[0].ExpectedHasValue && latest.Changes[0].OldValue == "");
    Check(first.Changes[0].ExpectedRawValue == "0.002", "A previous preview must retain its own concurrency snapshot.");
}
static void CurrentReadOnly()
{
    foreach (var definition in new[] { Def("R"), Def("R", ValueKind.ElementReference), new ParameterDefinition { Key = "$family", Name = "R" } })
    {
        var f = Fixture(Val(definition, "exported", writable: false)); var current = f.Snapshot.Elements[0].Parameters[0];
        current.RawValue = current.ExportValue = "current";
        Clean(Plan(f, validateModelChanges: false), 0);
        Clean(Plan(f, Edit(f.Bundle, "R", ""), EmptyCellPolicy.Keep, false), 0);
        Blocked(Plan(f, Edit(f.Bundle, "R", "current"), validateModelChanges: false));
        Blocked(Plan(f, Edit(f.Bundle, "R", "other"), validateModelChanges: false));
        Blocked(Plan(f, Edit(f.Bundle, "R", ""), EmptyCellPolicy.ClearText, false));
    }
    var becameReadOnly = Fixture(); var value = becameReadOnly.Snapshot.Elements[0].Parameters[0];
    value.RawValue = value.ExportValue = "current"; value.CanWrite = false;
    Clean(Plan(becameReadOnly, validateModelChanges: false), 0);
    Blocked(Plan(becameReadOnly, Edit(becameReadOnly.Bundle, "Marca", "desired"), validateModelChanges: false));
    var wasReadOnly = Fixture(Val(Def("R"), "exported", writable: false));
    wasReadOnly.Snapshot.Elements[0].Parameters[0].CanWrite = true;
    Blocked(Plan(wasReadOnly, Edit(wasReadOnly.Bundle, "R", "desired"), validateModelChanges: false));
}
static void CurrentProtection()
{
    var f = Fixture();
    Blocked(Plan(f, Edit(f.Bundle, "__ModelKey", "other"), validateModelChanges: false));
    Blocked(Plan(f, Edit(f.Bundle, "__ExportId", Guid.NewGuid().ToString()), validateModelChanges: false));
    Blocked(Plan(f, Edit(f.Bundle, "__UniqueId", "unknown"), validateModelChanges: false));
    var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows.Add(rows[1]); Blocked(Plan(f, CsvCodec.Write(rows, ','), validateModelChanges: false));
    f.Snapshot.ModelKey = "other"; Blocked(Plan(f, validateModelChanges: false));
    f = Fixture(); f.Snapshot.Elements.Clear(); Blocked(Plan(f, validateModelChanges: false));
    f = Fixture(); f.Snapshot.Elements[0].Parameters.Clear(); Blocked(Plan(f, validateModelChanges: false));
    f = Fixture(); f.Snapshot.Elements[0].Parameters[0].Definition.UnitId = "changed"; Blocked(Plan(f, validateModelChanges: false));
    f = TypeFixture(); f.Snapshot.Elements[0].TypeUniqueId = "t2"; f.Snapshot.Elements[0].Parameters[0].OwnerUniqueId = "t2";
    Blocked(Plan(f, validateModelChanges: false));
    f = Fixture(); f.Preset.Columns.Add(new ExportColumn { Header = "Missing", Parameter = Def("Missing") });
    f.Bundle = ExchangeService.CreateExport(f.Snapshot, f.Preset);
    Blocked(Plan(f, Edit(f.Bundle, "Missing", "desired"), validateModelChanges: false));
}
static void CurrentTypeConflicts()
{
    var f = TypeFixture();
    foreach (var element in f.Snapshot.Elements) element.Parameters[0].RawValue = element.Parameters[0].ExportValue = "current";
    var restore = Plan(f, validateModelChanges: false); Clean(restore, 1);
    Check(restore.Changes[0].OldValue == "current" && restore.Changes[0].NewValue == "old");
    var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows[1][3] = "desired";
    Blocked(Plan(f, CsvCodec.Write(rows, ','), validateModelChanges: false));
    (rows[1], rows[2]) = (rows[2], rows[1]); Blocked(Plan(f, CsvCodec.Write(rows, ','), validateModelChanges: false));
    rows[1][3] = ""; Blocked(Plan(f, CsvCodec.Write(rows, ','), EmptyCellPolicy.Keep, false));
    rows[1][3] = "desired";
    var equal = Plan(f, CsvCodec.Write(rows, ','), validateModelChanges: false); Clean(equal, 1);
    Check(equal.Changes[0].OwnerUniqueId == "t1" && equal.Changes[0].ExpectedRawValue == "current");
}
static void ChangedDefinition()
{
    var f = Fixture(); f.Snapshot.Elements[0].Parameters[0].Definition.UnitId = "changed"; Blocked(Plan(f));
    f = TypeFixture(); f.Snapshot.Elements[0].TypeUniqueId = "t2"; f.Snapshot.Elements[0].Parameters[0].OwnerUniqueId = "t2"; Blocked(Plan(f));
}
static (ModelSnapshot Snapshot, Preset Preset, ExportBundle Bundle) TypeFixture()
{
    var f = Fixture(Val(Def("Tipo", scope: ParameterScope.Type), "old"));
    var second = Copy(f.Snapshot.Elements[0]); second.UniqueId = "e2"; second.Id = "102"; f.Snapshot.Elements.Add(second);
    f.Bundle = ExchangeService.CreateExport(f.Snapshot, f.Preset); return f;
}
static void TypeConflicts()
{
    var f = TypeFixture(); var changed = Edit(f.Bundle, "Tipo", "new"); Blocked(Plan(f, changed));
    var rows = CsvCodec.Parse(changed, ','); (rows[1], rows[2]) = (rows[2], rows[1]); Blocked(Plan(f, CsvCodec.Write(rows, ',')));
    rows[1][3] = "another"; Blocked(Plan(f, CsvCodec.Write(rows, ',')));
}
static void TypeAggregation()
{
    var f = TypeFixture(); var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows[1][3] = "new"; rows[2][3] = "new";
    var plan = Plan(f, CsvCodec.Write(rows, ',')); Clean(plan, 1); Check(plan.Changes[0].OwnerUniqueId == "t1");
}
static void SubsetRows()
{
    var f = TypeFixture(); var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows.RemoveAt(2); rows[1][3] = "new"; Clean(Plan(f, CsvCodec.Write(rows, ',')), 1);
}
static void DuplicateIdentities()
{
    var f = Fixture(); f.Snapshot.Elements[0].Parameters.Add(Copy(f.Snapshot.Elements[0].Parameters[0])); Throws<FormatException>(() => ExchangeService.CreateExport(f.Snapshot, f.Preset)); Blocked(Plan(f));
    f = Fixture(); f.Snapshot.Elements.Add(Copy(f.Snapshot.Elements[0])); Throws<FormatException>(() => ExchangeService.CreateExport(f.Snapshot, f.Preset));
}
static void InDirectory(Action<string> action)
{
    var dir = Path.Combine(Path.GetTempPath(), "RevitCsvBridge.Tests." + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
    try { action(dir); } finally { Directory.Delete(dir, true); }
}
static void PresetRoundTrip()
{
    InDirectory(dir => { var f = Fixture(); var path = Path.Combine(dir, "preset.json"); PresetStore.Save(path, f.Preset); var result = PresetStore.Load(path); Check(result.Id == f.Preset.Id && result.Columns[0].Parameter.Identity == f.Preset.Columns[0].Parameter.Identity); });
}
static void ParameterIdentityWidths()
{
    InDirectory(dir =>
    {
        foreach (var key in new[]
        {
            "builtin:-1001", "family:family-uid:42",
            "builtin:-2147483649", "builtin:-9223372036854775808",
            "family:family-uid:2147483648", "family:family-uid:9223372036854775807"
        })
        {
            var definition = Def("Identity");
            definition.Key = key;
            var fixture = Fixture(Val(definition, "original"));
            var presetPath = Path.Combine(dir, "preset.json");
            PresetStore.Save(presetPath, fixture.Preset);
            var preset = PresetStore.Load(presetPath);
            Check(preset.Columns[0].Parameter.Key == key);
            var bundle = ExchangeService.CreateExport(fixture.Snapshot, preset);
            var csvPath = Path.Combine(dir, "identities.csv");
            ExchangeService.Save(csvPath, bundle);
            var manifest = ExchangeService.LoadManifest(csvPath);
            Clean(ImportPlanner.Create(File.ReadAllText(csvPath), manifest, fixture.Snapshot, EmptyCellPolicy.Keep), 0);
            var plan = ImportPlanner.Create(Edit(bundle, "Identity", "changed"), manifest, fixture.Snapshot, EmptyCellPolicy.Keep);
            Clean(plan, 1);
            Check(plan.Changes[0].Parameter.Key == key);
        }
    });
    foreach (var key in new[]
    {
        "builtin:0", "builtin:1", "builtin:-9223372036854775809",
        "family:family-uid:9223372036854775808", "family:family-uid:-9223372036854775809"
    })
    {
        var fixture = Fixture();
        fixture.Preset.Columns[0].Parameter.Key = key;
        Throws<FormatException>(() => PresetStore.Validate(fixture.Preset));
        Throws<FormatException>(() => ExchangeService.CreateExport(fixture.Snapshot, fixture.Preset));
        fixture.Bundle.Manifest.Columns[0].Parameter.Key = key;
        Blocked(Plan(fixture));
    }
    var integerDefinition = Def("Integer", ValueKind.Integer);
    integerDefinition.Key = "family:family-uid:2147483648";
    var integerFixture = Fixture(Val(integerDefinition, "1"));
    Clean(Plan(integerFixture, Edit(integerFixture.Bundle, "Integer", "2147483647")), 1);
    Blocked(Plan(integerFixture, Edit(integerFixture.Bundle, "Integer", "2147483648")));
}
static void InvalidPresets()
{
    Throws<FormatException>(() => PresetStore.Validate(null));
    foreach (Action<Preset> mutate in new Action<Preset>[] { p => p.SchemaVersion = 2, p => p.Filter = null, p => p.Columns = null, p => p.Columns[0].Parameter.Key = "bad:name", p => p.Delimiter = "|", p => p.Id = "bad", p => p.CategoryKeys = null, p => p.EmptyCellPolicy = (EmptyCellPolicy)99 })
    { var p = Fixture().Preset; mutate(p); Throws<FormatException>(() => PresetStore.Validate(p)); }
}
static void InvalidJson()
{
    InDirectory(dir =>
    {
        var path = Path.Combine(dir, "bad.json"); var p = Fixture().Preset; var json = JsonConvert.SerializeObject(p);
        foreach (var invalid in new[] { json.Replace("\"SchemaVersion\":1", "\"SchemaVersion\":1,\"SchemaVersion\":2"), json.Replace("\"SchemaVersion\":1,", ""), "{\"$type\":\"System.IO.FileInfo, mscorlib\"," + json.Substring(1), json + " {}" })
        { File.WriteAllText(path, invalid); Throws<FormatException>(() => PresetStore.Load(path)); }
    });
}
static void ManifestRoundTrip()
{
    InDirectory(dir =>
    {
        var f = Fixture(); var path = Path.Combine(dir, "datos.csv"); ExchangeService.Save(path, f.Bundle);
        Check(File.ReadAllBytes(path).Take(3).SequenceEqual(new byte[] { 239, 187, 191 }));
        var manifest = ExchangeService.LoadManifest(path); Check(manifest.ExportId == f.Bundle.Manifest.ExportId);
        Clean(ImportPlanner.Create(File.ReadAllText(path), manifest, f.Snapshot, EmptyCellPolicy.Keep), 0);
        ExchangeService.Save(path, f.Bundle); Check(Directory.GetFiles(dir).Length == 2);
    });
}
static void PairRollback()
{
    InDirectory(dir =>
    {
        var path = Path.Combine(dir, "datos.csv"); var sidecar = Path.ChangeExtension(path, ".revitcsv.json");
        File.WriteAllText(path, "original"); Directory.CreateDirectory(sidecar); File.WriteAllText(Path.Combine(sidecar, "marker"), "keep");
        Throws<IOException>(() => ExchangeService.Save(path, Fixture().Bundle));
        Check(File.ReadAllText(path) == "original" && File.ReadAllText(Path.Combine(sidecar, "marker")) == "keep");
        Check(Directory.GetFiles(dir).Length == 1);
    });
}
static void InvalidManifest()
{
    var f = Fixture(); f.Bundle.Manifest.SchemaVersion = 2; Blocked(Plan(f));
    f = Fixture(); f.Bundle.Manifest.Rows.Add(Copy(f.Bundle.Manifest.Rows[0])); Blocked(Plan(f));
    f = Fixture(); f.Bundle.Manifest.Rows[0].Cells[0].OwnerUniqueId = "wrong"; Blocked(Plan(f));
    f = TypeFixture(); f.Bundle.Manifest.Rows[1].Cells[0].RawValue = "different"; Blocked(Plan(f));
}
static void CsvLimits()
{
    Throws<FormatException>(() => CsvCodec.Parse(new string('a', 262145), ','));
    Throws<FormatException>(() => CsvCodec.Parse(new string(',', 259), ','));
    Throws<FormatException>(() => CsvCodec.Write(new[] { new[] { new string('a', 262145) } }, ','));
}
static void AtomicPlan()
{
    var f = Fixture(Val(Def("A"), "old"), Val(Def("N", ValueKind.Integer), "1")); var rows = CsvCodec.Parse(f.Bundle.Csv, ','); rows[1][3] = "new"; rows[1][4] = "not a number";
    var plan = Plan(f, CsvCodec.Write(rows, ',')); Blocked(plan); Check(plan.Changes.Count == 1);
}
static void TypedSidecarRoundTrip()
{
    InDirectory(dir =>
    {
        var f = Fixture(Val(Def("N", ValueKind.Number), "0.30480000000000002"), Val(Def("B", ValueKind.Boolean), "false"), Val(Def("I", ValueKind.Integer), "0"), Val(Def("T"), "\"ñ\",\nsegunda"));
        var path = Path.Combine(dir, "datos.csv"); ExchangeService.Save(path, f.Bundle);
        Clean(ImportPlanner.Create(File.ReadAllText(path), ExchangeService.LoadManifest(path), f.Snapshot, EmptyCellPolicy.Keep), 0);
    });
}
static SourceSnapshot Source(ModelSnapshot snapshot, string id = "host", string name = "Modelo")
    => new() { Source = new ModelSourceInfo { Id = id, Name = name, IsHost = id == "host" }, Snapshot = snapshot };
static void SourceSeparation()
{
    var f = Fixture(); var linked = Copy(f.Snapshot); linked.ModelKey = "linked-model"; linked.ModelTitle = "Vínculo";
    linked.Elements[0].Parameters[0].RawValue = linked.Elements[0].Parameters[0].ExportValue = "L-01";
    var exports = SourceExportService.CreateExports(new[] { Source(f.Snapshot), Source(linked, "link") }, f.Preset);
    Check(exports.Count == 2 && exports.All(e => e.Bundle.Manifest.Rows.Count == 1));
    Check(exports[0].Bundle.Manifest.Rows[0].UniqueId == exports[1].Bundle.Manifest.Rows[0].UniqueId);
    Check(exports[0].Bundle.Manifest.ExportId != exports[1].Bundle.Manifest.ExportId);
    foreach (var export in exports)
    {
        var rows = CsvCodec.Parse(export.Bundle.Csv, ',');
        Check(rows.Count == 2 && rows[1][1] == export.Bundle.Manifest.ModelKey && rows[1][2] == export.Bundle.Manifest.ExportId);
        Check(rows[1][3] == (export.Source.Id == "host" ? "P-01" : "L-01"));
    }
}
static void SourceSelectionAndDeduplication()
{
    var f = Fixture(); var linked = Copy(f.Snapshot); linked.ModelKey = "linked-model";
    var onlyLink = SourceExportService.CreateExports(new[] { Source(linked, "link") }, f.Preset);
    Check(onlyLink.Count == 1 && onlyLink[0].Bundle.Manifest.ModelKey == "linked-model");
    var first = Source(f.Snapshot, "host", "Primera");
    var alias = Source(Copy(f.Snapshot), "link-alias", "Otra colocación");
    var exports = SourceExportService.CreateExports(new[] { first, alias, Source(linked, "link") }, f.Preset);
    Check(exports.Count == 2 && exports[0].Source.Id == "host" && exports[0].Source.Name == "Primera");
    first.Source.Name = "Changed after export";
    Check(exports[0].Source.Name == "Primera");
    Check(SourceExportService.CreateExports(Array.Empty<SourceSnapshot>(), f.Preset).Count == 0);
}
static void SourceEmptyModels()
{
    var f = Fixture(); var empty = Copy(f.Snapshot); empty.ModelKey = "empty-model"; empty.Elements.Clear();
    var exports = SourceExportService.CreateExports(new[] { Source(f.Snapshot), Source(empty, "empty") }, f.Preset);
    Check(exports.Count == 2 && exports[1].Bundle.Manifest.ModelKey == "empty-model");
    Check(exports[1].Bundle.Manifest.Rows.Count == 0 && CsvCodec.Parse(exports[1].Bundle.Csv, ',').Count == 1);
    Check(exports[1].Bundle.Manifest.Columns.Count == f.Preset.Columns.Count);
}
static void SourceLocalUnits()
{
    var length = Def("Longitud", ValueKind.Number); length.SpecId = "length"; length.UnitId = "millimeters"; length.UnitLabel = "mm";
    var f = Fixture(Val(length, "1000")); var meters = Copy(f.Snapshot); meters.ModelKey = "meters-model";
    var value = meters.Elements[0].Parameters[0]; value.Definition.UnitId = "meters"; value.Definition.UnitLabel = "m";
    value.ExportValue = "1";
    var exports = SourceExportService.CreateExports(new[] { Source(f.Snapshot), Source(meters, "meters") }, f.Preset);
    Check(exports[0].Bundle.Manifest.Columns[0].Parameter.UnitId == "millimeters");
    Check(exports[1].Bundle.Manifest.Columns[0].Parameter.UnitId == "meters");
    Check(CsvCodec.Parse(exports[1].Bundle.Csv, ',')[1][3] == "1");
    Check(f.Preset.Columns[0].Parameter.UnitId == "millimeters", "The shared preset must not acquire the last source's units.");
    Clean(ImportPlanner.Create(exports[1].Bundle.Csv, exports[1].Bundle.Manifest, meters, EmptyCellPolicy.Keep), 0);
}
static void SourceDefinitions()
{
    var f = Fixture(); var sameName = Copy(f.Snapshot); sameName.ModelKey = "same-name-model";
    sameName.Elements[0].Parameters[0].Definition.Key = "project:different-identity";
    var export = SourceExportService.CreateExports(new[] { Source(sameName) }, f.Preset).Single().Bundle;
    Check(CsvCodec.Parse(export.Csv, ',')[1][3] == "" && export.Manifest.Rows[0].Cells.Count == 0);
    foreach (Action<ParameterDefinition> change in new Action<ParameterDefinition>[]
        { d => d.Kind = ValueKind.Integer, d => d.SpecId = "other-spec" })
    {
        var incompatible = Copy(f.Snapshot); change(incompatible.Elements[0].Parameters[0].Definition);
        Throws<FormatException>(() => SourceExportService.CreateExports(new[] { Source(incompatible) }, f.Preset));
    }
    var typeOnly = Copy(f.Snapshot); var parameter = typeOnly.Elements[0].Parameters[0];
    parameter.Definition.Scope = ParameterScope.Type; parameter.OwnerUniqueId = "t1";
    export = SourceExportService.CreateExports(new[] { Source(typeOnly) }, f.Preset).Single().Bundle;
    Check(export.Manifest.Rows[0].Cells.Count == 0, "An instance selection must never match a type parameter by name or key alone.");
    var inconsistent = Copy(f.Snapshot); var second = Copy(inconsistent.Elements[0]); second.UniqueId = "e2"; second.Id = "102";
    second.Parameters[0].OwnerUniqueId = "e2"; second.Parameters[0].Definition.UnitId = "other-unit"; inconsistent.Elements.Add(second);
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { Source(inconsistent) }, f.Preset));
}
static void SourceFilters()
{
    var length = Def("Longitud", ValueKind.Number); length.SpecId = "length"; length.UnitId = "millimeters";
    var f = Fixture(Val(length, "1000"));
    f.Preset.Filter = new FilterNode { Children = new() { Condition(Copy(length), FilterOperator.Greater, "500") } };
    var small = Copy(f.Snapshot); small.ModelKey = "small-model";
    small.Elements[0].Parameters[0].RawValue = small.Elements[0].Parameters[0].ExportValue = "100";
    var exports = SourceExportService.CreateExports(new[] { Source(f.Snapshot), Source(small, "small") }, f.Preset);
    Check(exports[0].Bundle.Manifest.Rows.Count == 1 && exports[1].Bundle.Manifest.Rows.Count == 0);
    var meters = Copy(f.Snapshot); meters.Elements[0].Parameters[0].Definition.UnitId = "meters";
    meters.Elements[0].Parameters[0].ExportValue = "1";
    try { SourceExportService.CreateExports(new[] { Source(meters) }, f.Preset); throw new Exception("Expected a filter unit mismatch."); }
    catch (FormatException ex) { Check(ex.Message.Contains("unidad del filtro")); }
    Check(f.Preset.Filter.Children[0].Condition.Parameter.UnitId == "millimeters");
}
static void SourceIdentities()
{
    var f = Fixture();
    Throws<FormatException>(() => SourceExportService.CreateExports(null, f.Preset));
    Throws<FormatException>(() => SourceExportService.CreateExports(new SourceSnapshot[] { null }, f.Preset));
    var missing = Source(f.Snapshot); missing.Source = null;
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { missing }, f.Preset));
    missing = Source(null);
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { missing }, f.Preset));
    var invalidId = Source(f.Snapshot, " ");
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { invalidId }, f.Preset));
    var unavailable = Source(f.Snapshot); unavailable.Source.IsAvailable = false;
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { unavailable }, f.Preset));
    var other = Copy(f.Snapshot); other.ModelKey = "other-model";
    Throws<FormatException>(() => SourceExportService.CreateExports(new[] { Source(f.Snapshot), Source(other) }, f.Preset));
}
static void SourceOriginImport()
{
    var f = Fixture(); var linked = Copy(f.Snapshot); linked.ModelKey = "linked-model";
    var export = SourceExportService.CreateExports(new[] { Source(linked, "link") }, f.Preset).Single().Bundle;
    string csv = Edit(export, "Marca", "Updated in source");
    var plan = ImportPlanner.Create(csv, export.Manifest, linked, EmptyCellPolicy.Keep); Clean(plan, 1);
    Check(plan.ModelKey == "linked-model" && plan.Changes[0].ElementUniqueId == "e1" && plan.Changes[0].NewValue == "Updated in source");
    Blocked(ImportPlanner.Create(csv, export.Manifest, f.Snapshot, EmptyCellPolicy.Keep));
}
static void CleanNumbers()
{
    Check(InvariantNumber.Format(0.1) == "0.1" && InvariantNumber.Format(0.30480000000000002) == "0.3048");
    Check(InvariantNumber.Format(-0.0) == "0" && InvariantNumber.Format(2.5) == "2.5" && InvariantNumber.Format(1e300) == "1E+300");
    var random = new Random(42);
    for (int i = 0; i < 20000; i++)
    {
        double value = (random.NextDouble() - 0.5) * Math.Pow(10, random.Next(-12, 13));
        Check(double.Parse(InvariantNumber.Format(value), System.Globalization.CultureInfo.InvariantCulture) == value, "Format must round trip exactly: " + value.ToString("R"));
    }
    Check(InvariantNumber.FormatDisplay(3000.0000000000005) == "3000" && InvariantNumber.FormatDisplay(2999.9999999999995) == "3000");
    Check(InvariantNumber.FormatDisplay(0.1 + 0.2) == "0.3" && InvariantNumber.FormatDisplay(1234.56789) == "1234.56789");
    Check(InvariantNumber.FormatDisplay(9.84251968503937 * 304.8) == "3000");
    Throws<FormatException>(() => InvariantNumber.Format(double.NaN));
    Throws<FormatException>(() => InvariantNumber.FormatDisplay(double.PositiveInfinity));
}
static void CleanNumberImport()
{
    // Adapter shape: exact internal raw value, readable converted export value.
    var length = Def("Longitud", ValueKind.Number); length.SpecId = "length"; length.UnitId = "millimeters"; length.UnitLabel = "mm";
    var value = Val(length, InvariantNumber.FormatDisplay(3000.0000000000005)); value.RawValue = "9.8425196850393704";
    var f = Fixture(value);
    Check(CsvCodec.Parse(f.Bundle.Csv, ',')[1][3] == "3000", "CSV shows the readable value");
    Clean(Plan(f), 0); Clean(Plan(f, Edit(f.Bundle, "Longitud", "3000.000")), 0);
    var plan = Plan(f, Edit(f.Bundle, "Longitud", "3000.1")); Clean(plan, 1);
    Check(plan.Changes[0].OldValue == "3000" && plan.Changes[0].NewValue == "3000.1" && plan.Changes[0].ExpectedRawValue == "9.8425196850393704");
    // Exports written by earlier versions (G17 text) still import without changes.
    var legacy = Fixture(Val(Def("N", ValueKind.Number), "0.30480000000000002"));
    Clean(Plan(legacy, Edit(legacy.Bundle, "N", "0.30480000000000002")), 0);
}
