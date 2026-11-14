using System.Data;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RevitCsvBridge.Core;
using Kebimsky.ViewModels;
using Kebimsky.Views;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string output = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(Path.GetTempPath(), "Kebimsky-UI");
            Directory.CreateDirectory(output);
            var trace = new StringWriter();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(trace));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            var gateway = new DemoGateway();
            var vm = new RevitCsvBridgeViewModel(gateway, Path.Combine(output, "presets"));
            Check(vm.ValidateModelChanges, "Model-change validation defaults to enabled");
            vm.Categories.First(c => c.Category.Key == "-2000014").IsSelected = true; vm.AnalyzeCommand.Execute(null);
            foreach (var parameter in vm.Parameters) parameter.IsSelected = true;
            vm.AddColumnsCommand.Execute(null);
            vm.PresetName = "Puertas · Sector A";
            var condition = vm.Filters.AddCondition();
            condition.Parameter = vm.Parameters.First(p => p.Definition.Name == "Sector");
            condition.Value = "A";
            vm.PreviewExportCommand.Execute(null);
            Check(vm.CatalogReady && vm.Columns.Count == 4 && vm.ExportPreview.Count == 1, "Export preview binding/data");
            var window = new RevitCsvBridgeView(vm);
            var content = (FrameworkElement)window.Content;
            Render(content, Path.Combine(output, "exportar.png"));

            var preset = new Preset { Name = "Demo", CategoryKeys = new List<string> { "-2000014" },
                Columns = gateway.Snapshot.Elements[0].Parameters.Select(p => new ExportColumn { Header = p.Definition.Name, Parameter = p.Definition }).ToList() };
            var bundle = ExchangeService.CreateExport(gateway.Snapshot, preset);
            var csvPath = Path.Combine(output, "demo.csv"); ExchangeService.Save(csvPath, bundle);
            var table = CsvCodec.Parse(bundle.Csv, ',');
            table[1][table[0].IndexOf("Observaciones")] = "Acabado aprobado";
            File.WriteAllText(csvPath, CsvCodec.Write(table, ','), new UTF8Encoding(true));
            vm.ImportPath = csvPath; vm.PreviewImportCommand.Execute(null);
            Check(vm.CanApply && vm.Changes.Count == 1 && vm.Issues.Count == 0, "Import preview");
            Find<TabControl>(content)!.SelectedIndex = 1;
            Render(content, Path.Combine(output, "importar.png"));
            var validationSwitch = Find<CheckBox>(content, checkbox =>
                BindingOperations.GetBinding(checkbox, CheckBox.IsCheckedProperty)?.Path.Path == nameof(vm.ValidateModelChanges));
            Check(validationSwitch?.IsChecked == true, "Validation switch is bound and enabled");
            vm.ClearEmptyText = true;
            Check(!vm.CanApply && vm.Changes.Count == 0, "Policy change invalidates preview");
            vm.PreviewImportCommand.Execute(null);
            Check(vm.CanApply, "Preview can be regenerated");

            // A value changed in Revit after export: the switch controls only this conflict check.
            var currentValue = gateway.Snapshot.Elements[0].Parameters.Single(p => p.Definition.Name == "Observaciones");
            currentValue.RawValue = currentValue.ExportValue = "Acabado cambiado en Revit";
            vm.PreviewImportCommand.Execute(null);
            Check(!vm.CanApply && vm.Issues.Count == 1 && vm.Issues[0].Message.Contains("cambió desde la exportación"),
                "Validation enabled blocks a model value changed since export");
            Render(content, Path.Combine(output, "importar-validacion-on.png"));
            Render(content, Path.Combine(output, "importar-validacion-on-minimo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);

            validationSwitch!.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            Check(!vm.ValidateModelChanges && !vm.CanApply && vm.Changes.Count == 0 && vm.Issues.Count == 0 && !vm.ApplyCommand.CanExecute(null),
                "Switching validation off updates the view model and invalidates the preview");
            vm.PreviewImportCommand.Execute(null);
            Check(vm.CanApply && vm.ApplyCommand.CanExecute(null) && vm.Changes.Count == 1 && vm.Issues.Count == 0,
                "Validation disabled permits the CSV value to replace the current model value");
            Check(vm.Changes[0].OldValue == currentValue.ExportValue && vm.Changes[0].ExpectedRawValue == currentValue.RawValue &&
                vm.Changes[0].ExpectedHasValue == currentValue.HasValue && vm.Changes[0].NewValue == "Acabado aprobado",
                "Disabled validation displays and guards the current model value");
            Render(content, Path.Combine(output, "importar-validacion-off.png"));
            Render(content, Path.Combine(output, "importar-validacion-off-minimo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);

            validationSwitch.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Check(vm.ValidateModelChanges && !vm.CanApply && vm.Changes.Count == 0 && vm.Issues.Count == 0 && !vm.ApplyCommand.CanExecute(null),
                "Switching validation back on invalidates the applicable preview");
            vm.PreviewImportCommand.Execute(null);
            Check(!vm.CanApply && vm.Issues.Count == 1 && vm.Issues[0].Message.Contains("cambió desde la exportación"),
                "Re-enabled validation blocks the conflicting import again");
            vm.ImportPath = "different.csv";
            Check(!vm.CanApply && vm.Changes.Count == 0 && vm.Issues.Count == 0, "File change invalidates preview");
            window.Close();
            CheckSourceSelection(output);
            CheckHostFilterParameterSelection(output);
            CheckSourceUnitsAndColumnPreset(output);
            Check(string.IsNullOrWhiteSpace(trace.ToString()), "WPF binding errors: " + trace);
            File.WriteAllText(Path.Combine(output, "ui-check.txt"), "PASS: export preview, host/link source selection, unloaded source disabled, source/category refresh and invalidation, combined per-source preview and link-only preview, cross-document UniqueId isolation, source-specific numeric units and magnitudes, column-only preset adapting to source units, CSV import preview, policy invalidation, validation switch default/binding/invalidation, stale model validation on/off/on, current old value and apply-time expectations, file invalidation, WPF binding trace. Normal and minimum-size screenshots saved. No Revit API calls.\n", Encoding.UTF8);
            Console.WriteLine("UI smoke passed; images: " + output); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void CheckSourceSelection(string output)
    {
        var vm = new RevitCsvBridgeViewModel(new DemoGateway(), Path.Combine(output, "presets"));
        Check(vm.Sources.Count == 3 && vm.Sources.Count(s => s.IsSelected) == 1 && vm.Sources.Single(s => s.IsSelected).Source.IsHost,
            "Only the host source is selected by default");
        Check(vm.Categories.Count == 1 && vm.Categories[0].Category.Key == "-2000014", "Default categories come from the host");
        vm.ClearSourcesCommand.Execute(null);
        Check(vm.Sources.All(s => !s.IsSelected) && vm.Categories.Count == 0 && !vm.AnalyzeCommand.CanExecute(null),
            "Clearing sources clears categories and disables analysis");
        vm.SelectAllSourcesCommand.Execute(null);
        Check(vm.Sources.Count(s => s.IsSelected) == 2 && vm.Sources.All(s => !s.IsSelected || s.IsAvailable),
            "Select all includes available sources only");
        Check(vm.Categories.Select(c => c.Category.Key).OrderBy(k => k).SequenceEqual(new[] { "-2000011", "-2000014" }),
            "Host and linked model contribute their distinct categories");
        foreach (var category in vm.Categories) category.IsSelected = true;
        Check(vm.AnalyzeCommand.CanExecute(null), "Available sources and selected categories enable analysis");
        vm.AnalyzeCommand.Execute(null);
        foreach (var parameter in vm.Parameters) parameter.IsSelected = true;
        vm.AddColumnsCommand.Execute(null);
        vm.PresetName = "Puertas y muros · Modelo y vínculo";
        vm.PreviewExportCommand.Execute(null);
        Check(vm.CatalogReady && vm.ExportPreview.Count == 3 && vm.ExportPreview.Table.Columns.Contains("Archivo de origen"),
            "Combined preview contains all selected source rows and their origin");
        var previewRows = vm.ExportPreview.Table.Rows.Cast<DataRow>().ToList();
        Check(previewRows.Select(row => (string)row["Archivo de origen"]).Distinct().Count() == 2 &&
            previewRows.Select(row => (string)row["__ModelKey"]).Distinct().Count() == 2,
            "Preview preserves separate model and source identities");
        Check(previewRows.Count(row => (string)row["__UniqueId"] == "demo-123456") == 2,
            "The same UniqueId in different source documents is not merged or rejected");
        var window = new RevitCsvBridgeView(vm);
        var content = (FrameworkElement)window.Content;
        Render(content, Path.Combine(output, "exportar-origenes.png"));
        Render(content, Path.Combine(output, "exportar-origenes-minimo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);
        var previewExpander = Find<Expander>(content, expander =>
            expander.Header?.ToString()?.StartsWith("Vista previa de datos", StringComparison.Ordinal) == true);
        Check(previewExpander != null, "Source export preview expander exists");
        previewExpander!.IsExpanded = true;
        Render(content, Path.Combine(output, "exportar-origenes-preview.png"));
        Render(content, Path.Combine(output, "exportar-origenes-preview-minimo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);
        previewExpander.IsExpanded = false;
        var unavailableCheckbox = Find<CheckBox>(content, checkbox =>
            checkbox.DataContext is ModelSourceChoice choice && choice.Source.Id == DemoGateway.UnloadedSourceId &&
            BindingOperations.GetBinding(checkbox, CheckBox.IsCheckedProperty)?.Path.Path == "IsSelected");
        Check(unavailableCheckbox != null && !unavailableCheckbox.IsEnabled && unavailableCheckbox.IsChecked != true,
            "Unloaded linked source is visibly unavailable for selection");
        vm.Sources.Single(s => s.Source.Id == DemoGateway.LinkedSourceId).IsSelected = false;
        Check(!vm.CatalogReady && vm.ExportPreview.Count == 0 && !vm.PreviewExportCommand.CanExecute(null) &&
            vm.Categories.Count == 1 && vm.Categories[0].Category.Key == "-2000014",
            "Source selection invalidates catalog and preview and refreshes categories");
        vm.RefreshSourcesCommand.Execute(null);
        Check(vm.Sources.Count == 3 && vm.Sources.Count(s => s.IsAvailable) == 2,
            "Refresh retains the available and unloaded source inventory");
        window.Close();

        // Use a fresh editor to avoid the confirmation for replacing existing columns and filters.
        var linkedVm = new RevitCsvBridgeViewModel(new DemoGateway(), Path.Combine(output, "presets"));
        linkedVm.Sources.Single(s => s.Source.IsHost).IsSelected = false;
        linkedVm.Sources.Single(s => s.Source.Id == DemoGateway.LinkedSourceId).IsSelected = true;
        Check(linkedVm.Categories.Count == 1 && linkedVm.Categories[0].Category.Key == "-2000011",
            "A linked source can be selected without the host");
        linkedVm.Categories[0].IsSelected = true;
        linkedVm.AnalyzeCommand.Execute(null);
        linkedVm.OnlyHostFilterParameters = true;
        Check(!linkedVm.Filters.AddConditionCommand.CanExecute(null), "No host filter parameters are offered for link-only analysis");
        linkedVm.OnlyHostFilterParameters = false;
        Check(linkedVm.Filters.AddConditionCommand.CanExecute(null), "Unchecking restores filter choices for link-only analysis");
        foreach (var parameter in linkedVm.Parameters) parameter.IsSelected = true;
        linkedVm.AddColumnsCommand.Execute(null);
        linkedVm.PresetName = "Muros · Solo vínculo";
        linkedVm.PreviewExportCommand.Execute(null);
        Check(linkedVm.CatalogReady && linkedVm.ExportPreview.Count == 1 &&
            (string)linkedVm.ExportPreview[0]["__ModelKey"] == "demo-linked-model" &&
            (string)linkedVm.ExportPreview[0]["Marca"] == "M-01",
            "Link-only preview contains linked data and no host rows");
        var linkedWindow = new RevitCsvBridgeView(linkedVm);
        var linkedContent = (FrameworkElement)linkedWindow.Content;
        Render(linkedContent, Path.Combine(output, "exportar-solo-vinculo.png"));
        Render(linkedContent, Path.Combine(output, "exportar-solo-vinculo-minimo.png"), (int)linkedWindow.MinWidth - 36, (int)linkedWindow.MinHeight - 70);
        linkedWindow.Close();
    }
    private static void CheckHostFilterParameterSelection(string output)
    {
        var gateway = new DemoGateway();
        var linkedElement = gateway.LinkedSnapshot.Elements.Single();
        linkedElement.Parameters.Add(new ParameterValue
        {
            Definition = new ParameterDefinition { Key = "project:disciplina-vinculo", Name = "Disciplina del vínculo", Kind = ValueKind.Text },
            OwnerUniqueId = linkedElement.UniqueId, HasValue = true, RawValue = "Arquitectura", ExportValue = "Arquitectura"
        });
        var vm = new RevitCsvBridgeViewModel(gateway, Path.Combine(output, "presets"));
        vm.SelectAllSourcesCommand.Execute(null);
        vm.SelectAllCategoriesCommand.Execute(null);
        vm.AnalyzeCommand.Execute(null);
        var linked = vm.Parameters.Single(parameter => parameter.Definition.Key == "project:disciplina-vinculo");
        var shared = vm.Parameters.Single(parameter => parameter.Definition.Name == "Sector");
        var existing = vm.Filters.AddCondition(linked);
        existing.Value = "Arquitectura";
        var nested = vm.Filters.AddGroup();
        var condition = nested.AddCondition(shared);
        var window = new RevitCsvBridgeView(vm);
        var content = (FrameworkElement)window.Content;
        Render(content, Path.Combine(output, "exportar-filtros-modelos.png"));
        var hostOnly = Find<CheckBox>(content, checkbox =>
            BindingOperations.GetBinding(checkbox, CheckBox.IsCheckedProperty)?.Path.Path == nameof(vm.OnlyHostFilterParameters));
        var choices = Find<ComboBox>(content, combo => combo.DataContext == condition && combo.SelectedItem == shared);
        Check(hostOnly?.IsChecked == false && choices?.Items.Contains(linked) == true, "All parameter choices are initially available in the filter editor");
        hostOnly!.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Check(vm.OnlyHostFilterParameters && choices!.Items.Contains(shared) && !choices.Items.Contains(linked) &&
            vm.ParameterView.Contains(linked) && vm.Sources.Count(source => source.IsSelected) == 2,
            "The checkbox hides link-only filter choices in nested groups while preserving shared parameters, columns and sources");
        var existingChoices = Find<ComboBox>(content, combo => combo.DataContext == existing && combo.SelectedItem == linked);
        Check(existingChoices != null && existing.Parameter == linked && existing.Value == "Arquitectura",
            "Toggling the checkbox preserves a configured linked filter condition");
        existingChoices!.SetCurrentValue(ComboBox.SelectedItemProperty, shared);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
        Check(existing.Parameter == shared && !existingChoices.Items.Contains(linked), "Replacing a linked filter removes it from the restricted choices");
        Check(nested.AddCondition().Parameters.Cast<ParameterChoice>().All(parameter => parameter != linked),
            "New conditions inherit the host-only choices");
        Render(content, Path.Combine(output, "exportar-filtros-modelo-activo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);
        hostOnly.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(!vm.OnlyHostFilterParameters && choices!.Items.Contains(linked) && choices.SelectedItem == shared,
            "Unchecking restores linked choices and preserves the current selection");
        window.Close();
    }
    private static void CheckSourceUnitsAndColumnPreset(string output)
    {
        var gateway = new DemoGateway();
        const string lengthKey = "shared:2ca76cf8-4851-4403-9c6a-982ab0e25b0f";
        foreach (var snapshot in new[] { gateway.Snapshot, gateway.LinkedSnapshot })
        {
            bool host = snapshot == gateway.Snapshot;
            foreach (var element in snapshot.Elements) element.Parameters.Add(new ParameterValue
            {
                Definition = new ParameterDefinition
                {
                    Key = lengthKey, Name = "Longitud", Kind = ValueKind.Number, SpecId = "length",
                    UnitId = host ? "mm" : "m", UnitLabel = host ? "mm" : "m"
                },
                OwnerUniqueId = element.UniqueId, RawValue = "3.280839895013123", ExportValue = host ? "1000" : "1",
                HasValue = true, CanWrite = true
            });
        }
        var vm = new RevitCsvBridgeViewModel(gateway, Path.Combine(output, "presets"));
        vm.SelectAllSourcesCommand.Execute(null);
        foreach (var category in vm.Categories) category.IsSelected = true;
        vm.AnalyzeCommand.Execute(null);
        vm.Parameters.Single(parameter => parameter.Definition.Key == lengthKey).IsSelected = true;
        vm.AddColumnsCommand.Execute(null);
        vm.PreviewExportCommand.Execute(null);
        Check(vm.CatalogReady && vm.Columns.Count == 1 && vm.ExportPreview.Count == 3 &&
            vm.ExportPreview.Table.Columns.Contains("Unidades del archivo"),
            "Mixed-unit source preview identifies each file's numeric units");
        foreach (DataRow row in vm.ExportPreview.Table.Rows)
        {
            bool host = (string)row["__ModelKey"] == gateway.Snapshot.ModelKey;
            Check((string)row["Longitud"] == (host ? "1000" : "1") &&
                (string)row["Unidades del archivo"] == (host ? "Longitud: mm" : "Longitud: m"),
                "Each source preview preserves its numeric magnitude and unit label");
        }
        var window = new RevitCsvBridgeView(vm);
        var content = (FrameworkElement)window.Content;
        Render(content, Path.Combine(output, "exportar-unidades.png"));
        var previewExpander = Find<Expander>(content, expander =>
            expander.Header?.ToString()?.StartsWith("Vista previa de datos", StringComparison.Ordinal) == true);
        Check(previewExpander != null, "Mixed-unit source export preview expander exists");
        previewExpander!.IsExpanded = true;
        Render(content, Path.Combine(output, "exportar-unidades-preview.png"));
        window.Close();

        string presetFolder = Path.Combine(output, "presets-unidades");
        Directory.CreateDirectory(presetFolder);
        string presetPath = Path.Combine(presetFolder, "longitud-mm.json");
        var preset = new Preset
        {
            Name = "Longitud en milímetros · Solo columnas", CategoryKeys = new List<string> { "-2000011" },
            Columns = new List<ExportColumn>
            {
                new ExportColumn { Header = "Longitud", Parameter = gateway.Snapshot.Elements[0].Parameters.Single(p => p.Definition.Key == lengthKey).Definition }
            }
        };
        PresetStore.Save(presetPath, preset);
        var linkedVm = new RevitCsvBridgeViewModel(gateway, presetFolder);
        linkedVm.Sources.Single(source => source.Source.IsHost).IsSelected = false;
        linkedVm.Sources.Single(source => source.Source.Id == DemoGateway.LinkedSourceId).IsSelected = true;
        linkedVm.SelectedPreset = linkedVm.Presets.Single(saved => saved.Path == presetPath);
        Check(linkedVm.Columns.Count == 0 && linkedVm.LoadPresetCommand.CanExecute(null),
            "The column-only preset can be loaded into a fresh link-only editor without replacing columns");
        linkedVm.LoadPresetCommand.Execute(null);
        Check(linkedVm.CatalogReady && linkedVm.Columns.Count == 1 &&
            linkedVm.Columns[0].Parameter.Definition.Key == lengthKey &&
            linkedVm.Columns[0].Parameter.Definition.UnitId == "m" && linkedVm.Columns[0].Parameter.Definition.UnitLabel == "m",
            "A column-only preset saved in millimeters resolves to the linked model's meter definition");
        linkedVm.PreviewExportCommand.Execute(null);
        Check(linkedVm.ExportPreview.Count == 1 && (string)linkedVm.ExportPreview[0]["Longitud"] == "1" &&
            (string)linkedVm.ExportPreview[0]["__ModelKey"] == gateway.LinkedSnapshot.ModelKey,
            "The loaded column-only preset exports linked numeric values in their current units");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Render(FrameworkElement content, string path, int width = 1184, int height = 780)
    {
        content.Measure(new Size(width, height)); content.Arrange(new Rect(0, 0, width, height)); content.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var drawing = background.RenderOpen()) drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(243, 245, 248)), null, new Rect(0, 0, width, height));
        bitmap.Render(background); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
    private static T? Find<T>(DependencyObject parent, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        if (parent is T match && (predicate == null || predicate(match))) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        { var result = Find(VisualTreeHelper.GetChild(parent, i), predicate); if (result != null) return result; }
        return null;
    }
}

internal sealed class DemoGateway : IModelGateway
{
    public const string HostSourceId = "host";
    public const string LinkedSourceId = "linked-architecture";
    public const string UnloadedSourceId = "linked-structure";
    public ModelSnapshot Snapshot { get; } = new() { ModelKey = "demo-model", ModelTitle = "Modelo de prueba" };
    public ModelSnapshot LinkedSnapshot { get; } = new() { ModelKey = "demo-linked-model", ModelTitle = "Arquitectura vinculada" };
    public DemoGateway()
    {
        foreach (var row in new[] { new[] { "123456", "P-01", "A", "Revisar acabado" }, new[] { "123457", "P-02", "B", "Pendiente" } })
        {
            string uid = "demo-" + row[0];
            var element = new ElementRecord { UniqueId = uid, Id = row[0], CategoryKey = "-2000014", CategoryName = "Puertas", TypeUniqueId = "type-demo" };
            var names = new[] { "ID", "Marca", "Sector", "Observaciones" };
            for (int i = 0; i < names.Length; i++) element.Parameters.Add(new ParameterValue
            {
                Definition = new ParameterDefinition { Key = i == 0 ? "$id" : "project:" + names[i], Name = names[i], Kind = ValueKind.Text },
                OwnerUniqueId = uid, RawValue = row[i], ExportValue = row[i], HasValue = true, CanWrite = i != 0
            });
            Snapshot.Elements.Add(element);
        }
        var linkedElement = new ElementRecord
        {
            UniqueId = "demo-123456", Id = "123456", CategoryKey = "-2000011", CategoryName = "Muros", TypeUniqueId = "type-demo-linked"
        };
        var linkedNames = new[] { "ID", "Marca", "Sector", "Observaciones" };
        var linkedValues = new[] { "123456", "M-01", "A", "Muro del archivo vinculado" };
        for (int i = 0; i < linkedNames.Length; i++) linkedElement.Parameters.Add(new ParameterValue
        {
            Definition = new ParameterDefinition { Key = i == 0 ? "$id" : "project:" + linkedNames[i], Name = linkedNames[i], Kind = ValueKind.Text },
            OwnerUniqueId = linkedElement.UniqueId, RawValue = linkedValues[i], ExportValue = linkedValues[i], HasValue = true, CanWrite = i != 0
        });
        LinkedSnapshot.Elements.Add(linkedElement);
    }
    public List<ModelSourceInfo> GetSources() => new()
    {
        new ModelSourceInfo { Id = HostSourceId, Name = "Modelo de prueba.rvt", Details = "Modelo activo", IsHost = true, IsAvailable = true },
        new ModelSourceInfo { Id = LinkedSourceId, Name = "Arquitectura vinculada.rvt", Details = "Vínculo cargado · 1 instancia", IsAvailable = true },
        new ModelSourceInfo { Id = UnloadedSourceId, Name = "Estructuras.rvt", Details = "Vínculo descargado", IsAvailable = false }
    };
    public List<CategoryInfo> GetCategories() => GetCategoriesForSources(new[] { HostSourceId });
    public List<CategoryInfo> GetCategoriesForSources(IEnumerable<string> sourceIds)
    {
        var selected = new HashSet<string>(sourceIds, StringComparer.Ordinal);
        return GetSources().Where(source => source.IsAvailable && selected.Contains(source.Id))
            .SelectMany(source => SnapshotFor(source.Id).Elements).GroupBy(element => element.CategoryKey)
            .Select(group => new CategoryInfo { Key = group.Key, Name = group.First().CategoryName }).ToList();
    }
    public ModelSnapshot Capture(IEnumerable<string> keys) => FilterSnapshot(Snapshot, keys);
    public List<SourceSnapshot> CaptureSources(IEnumerable<string> sourceIds, IEnumerable<string> categoryKeys)
    {
        var selected = new HashSet<string>(sourceIds, StringComparer.Ordinal);
        var keys = categoryKeys.ToList();
        return GetSources().Where(source => source.IsAvailable && selected.Contains(source.Id))
            .Select(source => new SourceSnapshot { Source = source, Snapshot = FilterSnapshot(SnapshotFor(source.Id), keys) }).ToList();
    }
    private ModelSnapshot SnapshotFor(string sourceId) => sourceId == HostSourceId ? Snapshot : LinkedSnapshot;
    private static ModelSnapshot FilterSnapshot(ModelSnapshot snapshot, IEnumerable<string> categoryKeys)
    {
        var selected = new HashSet<string>(categoryKeys, StringComparer.Ordinal);
        return new ModelSnapshot
        {
            ModelKey = snapshot.ModelKey, ModelTitle = snapshot.ModelTitle,
            Elements = snapshot.Elements.Where(element => selected.Contains(element.CategoryKey)).ToList()
        };
    }
    public ModelSnapshot CaptureForImport(ExportManifest manifest) => Snapshot;
    public void EnrichTypeImpact(ImportPlan plan) { }
    public int Apply(ImportPlan plan) => throw new InvalidOperationException("The UI smoke gateway never writes to a model.");
}
