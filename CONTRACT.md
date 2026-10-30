# Implementation contract

Target: Revit 2023, .NET Framework 4.8. User interface Spanish. Generated Nice3point add-in with modal WPF window, CSV values and JSON presets/sidecar only. No Excel dependencies. All work in this folder.

Core public DTOs are in src/RevitCsvBridge.Core/Contracts.cs; coordinate changes before changing them. Core is netstandard2.0. EmptyCellPolicy.ClearText only clears writable text fields. Never implicitly switch instance/type scope. Missing parameter is not empty and does not satisfy NotEqual. Preserve whitespace in text; compare numbers invariantly. Revit model access remains on the Revit command thread.

Core services to implement, public static unless indicated:
- FilterEngine.Matches(ElementRecord element, FilterNode filter): bool. Empty root means no filters; malformed nested groups are rejected during validation.
- PresetStore.Validate(Preset): void throwing useful FormatException; Save(string path, Preset); Load(string path): Preset. Version 1, reject unsupported schema, null structure, invalid identities/operators/depth/size. JSON with no type-name handling.
- ExchangeService.CreateExport(ModelSnapshot snapshot, Preset preset): ExportBundle. Apply categories and filters, require columns. CSV reserved headers __UniqueId, __ModelKey, __ExportId, then chosen headers. Always headers even zero rows. Missing parameter -> blank + no cell in sidecar. CSV values are ParameterValue.ExportValue. Use invariant numbers and true/false. Reference/system values export-only. Sidecar records original raw values and owner identity.
- ExchangeService.Save(string csvPath, ExportBundle bundle): write CSV UTF8 BOM and sidecar Path.ChangeExtension(csvPath, ".revitcsv.json"); safe temp writes and restore old pair if replacement fails. No overwrites without UI save confirmation.
- ExchangeService.LoadManifest(string csvPath): ExportManifest with validation/version and size limits.
- ImportPlanner.Create(string csv, ExportManifest manifest, ModelSnapshot current, EmptyCellPolicy policy): ImportPlan. Validate strict headers, reserved IDs, row ownership, duplicates, model key, original baseline vs current values, type-owner changes, writable field types. Allow reordered/subset rows and reordered/omitted parameter columns; reject unknown headers. No writes. Normalize proposed values, aggregate same owner/parameter and reject conflicting assignments including one unchanged vs another changed. Whole plan blocks if any errors. Reordering has no semantic effect. Sidecar is required; no blind matching by names.
- CsvCodec.Parse(string csv, char delimiter): List<List<string>> and Write(IEnumerable<IEnumerable<string>>, char): string for tests (or equivalents; communicate signatures). Strict RFC4180 quoting, multiline, blanks, optional UTF8 BOM; preserve text spaces.

Adapter public sealed class RevitModelService in namespace RevitCsvBridge.Services:
- constructor(Autodesk.Revit.DB.Document document)
- List<CategoryInfo> GetCategories(): non-type local project elements with categories; no family docs/links.
- ModelSnapshot Capture(IEnumerable<string> categoryKeys): selected categories; empty = all eligible categories, caller ordinarily requires selection. Enumerate instance + type parameters separately and virtual read-only fields ($id, $uniqueId, $family, $type, $category) in Instance scope.
- ModelSnapshot CaptureForImport(ExportManifest manifest): only exported row UIDs, use column units from manifest so display/project unit changes do not corrupt imports. Include all relevant parameters with correct current owner/raw value.
- void EnrichTypeImpact(ImportPlan plan): affected count across whole active document by type.
- int Apply(ImportPlan plan): refuse issues, revalidate model/context/owner/parameter/spec/read-only/expected raw/has value and ranges, then one transaction inside a TransactionGroup; rollback on failure and check Commit status. Verify assigned values after regeneration and after Commit, before assimilating the group; no skipping errors. Revalidate type impact if changed. No automatic parameter creation or resolving missing definitions by name.

Parameter keys: builtin:<negative integer>; shared:<guid>; project:<ParameterElement.UniqueId>; family:<family uid>:<parameter id> if parameter has no project-level definition. Full identity includes scope. UnitId is Revit ForgeTypeId string; Number ExportValue uses UnitUtils.ConvertFromInternalUnits and G17 invariant, RawValue always internal units G17. Boolean true/false; references export-only. ModelKey must combine document project info UID with canonical saved project path (or central/cloud identity if feasible); do not identify by title alone. Unsaved models disallow export/import to avoid ambiguous provenance. Same-path model copies still cannot be universally distinguished; document this.

Root owns UI, application/command, add-in csproj, documentation, packaging. Core agent owns core project/services and tests; adapter agent owns Services only. Agents do not deploy or launch Revit. Build should use DeployAddin=false and Release.R23. All observed limitations must be documented, especially no live Revit validation yet.
