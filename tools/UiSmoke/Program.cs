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
            string fixtures = Path.Combine(Path.GetTempPath(), "Kebimsky-UI-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(fixtures);
            // Never read or overwrite the user's saved window layout.
            RevitCsvBridgeView.LayoutPath = Path.Combine(fixtures, "layout", "parametros-csv.txt");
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
            var csvPath = Path.Combine(fixtures, "demo.csv"); ExchangeService.Save(csvPath, bundle);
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
            var warningsOption = Find<CheckBox>(content, checkbox =>
                BindingOperations.GetBinding(checkbox, CheckBox.IsCheckedProperty)?.Path.Path == nameof(vm.AcceptRevitWarnings));
            Check(warningsOption?.IsChecked == false && !vm.AcceptRevitWarnings, "Accept-warnings option is bound and disabled by default");
            warningsOption!.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Check(vm.AcceptRevitWarnings && vm.CanApply && vm.Changes.Count == 1, "Accept-warnings option is apply-only and keeps the preview");
            warningsOption.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            Check(!vm.AcceptRevitWarnings && vm.CanApply, "Accept-warnings option can be cleared");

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
            CheckExportListsAndPreview(output);
            CheckLongExport(output, fixtures);
            CheckDeferredRevitRequests(output);
            CheckSourceUnitsAndColumnPreset(output, fixtures);
            CheckElementSelector(output, fixtures);
            Check(string.IsNullOrWhiteSpace(trace.ToString()), "WPF binding errors: " + trace);
            File.WriteAllText(Path.Combine(output, "ui-check.txt"), "PASS: export preview, host/link source selection, unloaded source disabled, source/category refresh and invalidation, combined per-source preview and link-only preview, cross-document UniqueId isolation, source-specific numeric units and magnitudes, column-only preset adapting to source units, CSV import preview, policy invalidation, validation switch default/binding/invalidation, stale model validation on/off/on, current old value and apply-time expectations, file invalidation, selector category search and tag shortcut, selected view scope, grouped filters, deduplicated counts and selection, selector JSON export/import bindings and round-trip, rejected import preserves groups, empty selection preserves the current selection, WPF binding trace. Normal and minimum-size screenshots saved. No Revit API calls.\n", Encoding.UTF8);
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
        var previewWindow = window.ShowPreviewWindow(vm);
        var previewContent = (FrameworkElement)previewWindow.Content;
        Render(previewContent, Path.Combine(output, "exportar-origenes-preview.png"), 1120, 660);
        Render(previewContent, Path.Combine(output, "exportar-origenes-preview-minimo.png"), (int)previewWindow.MinWidth - 32, (int)previewWindow.MinHeight - 40);
        previewWindow.Close();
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
    private static void CheckDeferredRevitRequests(string output)
    {
        // Simulates the modeless window: Revit runs each request later, when it is idle.
        var revit = new DeferredDispatcher();
        var vm = new RevitCsvBridgeViewModel(new DemoGateway(), Path.Combine(output, "presets-diferido"), revit);
        var window = new RevitCsvBridgeView(vm);
        Check(vm.IsBusy && vm.Sources.Count == 0 && !vm.RefreshSourcesCommand.CanExecute(null), "The window waits for Revit and disables commands");
        Render((FrameworkElement)window.Content, Path.Combine(output, "esperando-revit.png"));
        revit.RunAll();
        Check(!vm.IsBusy && vm.Sources.Count == 3 && vm.Categories.Count == 1 && vm.RefreshSourcesCommand.CanExecute(null),
            $"Requests complete after Revit processes them: busy={vm.IsBusy} sources={vm.Sources.Count} categories={vm.Categories.Count} status={vm.Status}");
        vm.Categories[0].IsSelected = true;
        vm.AnalyzeCommand.Execute(null);
        Check(vm.IsBusy && !vm.CatalogReady, "Analysis waits for Revit");
        revit.RunAll();
        Check(!vm.IsBusy && vm.CatalogReady && vm.Parameters.Count > 0, "Analysis completes after Revit processes it");
        window.Close();
    }
    private static void CheckExportListsAndPreview(string output)
    {
        var gateway = new DemoGateway();
        gateway.ExtraCategories.Add(new CategoryInfo { Key = "-2000280", Name = "Áreas", IsModel = true });
        gateway.ExtraCategories.Add(new CategoryInfo { Key = "-2000530", Name = "Etiquetas de puerta", IsModel = false });
        gateway.ExtraCategories.Add(new CategoryInfo { Key = "-2000279", Name = "Vistas", IsModel = false, BuiltInName = "OST_Views" });
        gateway.ExtraCategories.Add(new CategoryInfo { Key = "-2000500", Name = "Cámaras", IsModel = true, IsSchedulable = false });
        gateway.ExtraCategories.Add(new CategoryInfo { Key = "-2000345", Name = "Vistas", IsModel = false, BuiltInName = "OST_Viewers" });
        foreach (var element in gateway.Snapshot.Elements)
        {
            element.Parameters.Add(new ParameterValue { Definition = new ParameterDefinition { Key = "$category", Name = "Categoría", Kind = ValueKind.Text },
                OwnerUniqueId = element.UniqueId, RawValue = "Puertas", ExportValue = "Puertas", HasValue = true });
            foreach (var key in new[] { "builtin:-1140362", "builtin:-1140363" })
                element.Parameters.Add(new ParameterValue { Definition = new ParameterDefinition { Key = key, Name = "Categoría", Kind = ValueKind.ElementReference },
                    OwnerUniqueId = element.UniqueId, RawValue = "-2000014", ExportValue = "-2000014", HasValue = true });
        }
        var vm = new RevitCsvBridgeViewModel(gateway, Path.Combine(output, "presets-listas"));
        var window = new RevitCsvBridgeView(vm);
        var content = (FrameworkElement)window.Content;

        // Origen de datos: hiding links hides and deselects them.
        Check(vm.ShowLinks && vm.SourceView.Count == 3, "Links are shown by default");
        vm.Sources.Single(s => s.Source.Id == DemoGateway.LinkedSourceId).IsSelected = true;
        vm.ShowLinks = false;
        Check(vm.SourceView.Count == 1 && vm.Sources.Where(s => !s.IsHost).All(s => !s.IsSelected), "Hiding links hides and deselects them");
        vm.ClearSourcesCommand.Execute(null); vm.SelectAllSourcesCommand.Execute(null);
        Check(vm.Sources.Single(s => s.IsHost).IsSelected && vm.Sources.Where(s => !s.IsHost).All(s => !s.IsSelected), "Todos only selects visible sources");
        vm.ShowLinks = true;
        Check(vm.SourceView.Count == 3, "Showing links restores the list");

        // Categorías: model filter, accent-insensitive search, visible-only Todas, only-checked view.
        Check(vm.Categories.Count == 6 && vm.CategoryView.Count == 2, "Non-model and non-schedulable categories are hidden by default");
        vm.OnlySchedulableCategories = false;
        Check(vm.CategoryView.Count == 3 && vm.CategoryView.Cast<CategoryChoice>().Any(c => c.Name == "Cámaras"), "Non-schedulable categories can be shown");
        vm.OnlySchedulableCategories = true;
        vm.OnlyModelCategories = false;
        Check(vm.CategoryView.Count == 5, "Non-model categories can be shown");
        var views = vm.Categories.Where(c => c.Category.Name == "Vistas").Select(c => c.Name).ToList();
        Check(views.Count == 2 && views.Contains("Vistas — vistas del proyecto") && views.Contains("Vistas — marcas de sección, alzado y llamada"),
            "Categories with the same Revit name are told apart: " + string.Join(" | ", views));
        Check(vm.Categories.Single(c => c.Category.Key == "-2000280").Name == "Áreas", "Unique category names are unchanged");
        vm.OnlyModelCategories = true;
        vm.CategorySearch = "AREAS";
        Check(vm.CategoryView.Count == 1 && ((CategoryChoice)vm.CategoryView.GetItemAt(0)).Name == "Áreas", "Category search ignores case and accents");
        vm.SelectAllCategoriesCommand.Execute(null);
        Check(vm.Categories.Count(c => c.IsSelected) == 1, "Todas selects only the visible categories");
        vm.CategorySearch = "";
        vm.OnlyCheckedCategories = true;
        Check(vm.CategoryView.Count == 1 && vm.CategorySummary.StartsWith("1 marcadas", StringComparison.Ordinal), "Only-checked view and summary");
        vm.Categories.Single(c => c.Category.Key == "-2000280").IsSelected = false;
        DeferredDispatcher.DoEvents();
        Check(vm.CategoryView.Count == 0, "Unchecking a category hides it while «Ver solo marcadas» is on");
        vm.OnlyCheckedCategories = false;
        vm.ClearCategoriesCommand.Execute(null);
        vm.Categories.Single(c => c.Category.Key == "-2000014").IsSelected = true;
        vm.AnalyzeCommand.Execute(null);

        // Parámetros: ID references hidden by default; same-name parameters get distinct labels.
        var namesakes = vm.Parameters.Where(p => p.Definition.Name == "Categoría").ToList();
        Check(namesakes.Count == 3 && namesakes.Select(p => p.Label).Distinct().Count() == 3, "Same-name parameters have distinct labels: " + string.Join(" | ", namesakes.Select(p => p.Label)));
        Check(namesakes.Single(p => p.Definition.Kind == ValueKind.Text).Label == "Categoría [Instancia] — texto", "Text namesake is labelled by data type");
        Check(namesakes.All(p => !p.Label.Contains("Modelo de prueba")), "Labels do not repeat the file name when all namesakes come from the same file");
        Check(vm.ParameterView.Cast<ParameterChoice>().Count(p => p.Definition.Name == "Categoría") == 1, "ID parameters are hidden by default");
        vm.ShowIdParameters = true;
        Check(vm.ParameterView.Cast<ParameterChoice>().Count(p => p.Definition.Name == "Categoría") == 3, "ID parameters can be shown");
        vm.ShowIdParameters = false;
        // One-row preset bar, draggable dividers and text size.
        Render(content, Path.Combine(output, "exportar-listas.png"));
        var presetBar = Find<WrapPanel>(content, panel => panel.Children.OfType<TextBlock>().Any(text => text.Text == "Presets"))!;
        Check(presetBar.ActualHeight < 50, "Preset bar fits in one row at the default width; height=" + presetBar.ActualHeight);
        Check(FindAll<GridSplitter>(content).Count == 4, "The export tab has four draggable dividers");
        Check(vm.TextScale == 1.0, "Text size starts at 100%");
        vm.StepTextScale(1); vm.StepTextScale(1);
        Check(vm.TextScale == 1.25, "Text size steps through the options");
        Render(content, Path.Combine(output, "exportar-125.png"), 1480, 975);
        vm.TextScale = 3; Check(vm.TextScale == 1.6, "Text size is limited to the options");
        vm.TextScale = 1.0;
        Render(content, Path.Combine(output, "exportar-listas-minimo.png"), (int)window.MinWidth - 36, (int)window.MinHeight - 70);

        // Re-analysis keeps columns and filters that still resolve.
        vm.Parameters.Single(p => p.Definition.Name == "Marca").IsSelected = true;
        vm.Parameters.Single(p => p.Definition.Name == "Sector").IsSelected = true;
        vm.AddColumnsCommand.Execute(null);
        vm.Columns[0].Header = "Marca editada";
        var condition = vm.Filters.AddCondition(vm.Parameters.Single(p => p.Definition.Name == "Sector"));
        condition.Value = "A";
        vm.Categories.Single(c => c.Category.Key == "-2000280").IsSelected = true;
        Check(!vm.CatalogReady, "Changing categories invalidates the catalog");
        vm.AnalyzeCommand.Execute(null);
        Check(vm.CatalogReady && vm.Columns.Count == 2 && vm.Columns[0].Header == "Marca editada" && vm.Filters.Children.Count == 1 &&
            ((ConditionEditor)vm.Filters.Children[0]).Value == "A" && vm.Status.Contains("Se conservaron 2 columnas"),
            "Re-analysis keeps columns, headers and filters: " + vm.Status);

        // Preview window: user columns first, readable technical headers hidden by default, search across columns.
        vm.Filters.Children.Clear();
        vm.PreviewExportCommand.Execute(null);
        var preview = window.ShowPreviewWindow(vm);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var grid = Find<DataGrid>((DependencyObject)preview.Content)!;
        var headers = grid.Columns.Select(c => ((TextBlock)c.Header).Text).ToList();
        Check(headers.First() == "Archivo de origen" && headers.Skip(headers.Count - 3).SequenceEqual(new[] { "__UniqueId", "__ModelKey", "__ExportId" }),
            "Technical columns go last with both underscores: " + string.Join(", ", headers));
        Check(grid.Columns.Where(c => ((TextBlock)c.Header).Text.StartsWith("__", StringComparison.Ordinal)).All(c => c.Visibility == Visibility.Collapsed),
            "Technical columns are hidden by default");
        vm.ShowTechnicalColumns = true;
        Check(grid.Columns.All(c => c.Visibility == Visibility.Visible), "Technical columns can be shown");
        vm.ShowTechnicalColumns = false;
        Check(vm.ExportPreview.Count == 2, "Preview shows both rows");
        vm.PreviewFilter = "p-02";
        Check(vm.ExportPreview.Count == 1 && vm.ExportPreviewSummary.StartsWith("1 de 2 filas", StringComparison.Ordinal), "Preview search filters rows: " + vm.ExportPreviewSummary);
        Render((FrameworkElement)preview.Content, Path.Combine(output, "vista-previa-ventana.png"), 1120, 660);
        vm.PreviewFilter = "[x]' %*";
        Check(vm.ExportPreview.Count == 0, "Preview search escapes special characters");
        vm.PreviewFilter = "";
        Check(ReferenceEquals(window.ShowPreviewWindow(vm), preview), "A second preview request reuses the open window");

        // Coverage per category, lock, parameter list buttons and «no aplica» in the preview.
        var marca = gateway.Snapshot.Elements[0].Parameters.Single(p => p.Definition.Name == "Marca").Definition;
        var area = new ElementRecord { UniqueId = "demo-area-1", Id = "200001", CategoryKey = "-2000280", CategoryName = "Áreas" };
        area.Parameters.Add(new ParameterValue { Definition = marca, OwnerUniqueId = area.UniqueId, RawValue = "AR-01", ExportValue = "AR-01", HasValue = true, CanWrite = false });
        gateway.Snapshot.Elements.Add(area);
        vm.AnalyzeCommand.Execute(null);
        var marcaChoice = vm.Parameters.Single(p => p.Definition.Name == "Marca");
        var sectorChoice = vm.Parameters.Single(p => p.Definition.Name == "Sector");
        var idChoice = vm.Parameters.Single(p => p.Definition.Name == "ID");
        Check(marcaChoice.CoverageText == "2/2 categorías" && marcaChoice.IsCommon && !marcaChoice.IsPartialCoverage, "Coverage of a common parameter: " + marcaChoice.CoverageText);
        Check(sectorChoice.CoverageText == "1/2 categorías" && sectorChoice.IsPartialCoverage && sectorChoice.ToolTipText.Contains("Áreas: 0/1 (no lo tiene)") &&
            sectorChoice.ToolTipText.Contains("Puertas: 2/2"), "Coverage of a partial parameter: " + sectorChoice.ToolTipText);
        Check(marcaChoice.WriteState == ParameterWriteState.Partial && marcaChoice.LockReason.Contains("2 de 3"), "Partially writable parameter: " + marcaChoice.LockReason);
        Check(sectorChoice.WriteState == ParameterWriteState.Editable && !sectorChoice.IsLocked, "Editable parameter has no lock");
        Check(idChoice.WriteState == ParameterWriteState.ReadOnly && idChoice.LockReason.Contains("identificación"), "Read-only parameter explains why: " + idChoice.LockReason);
        Check(marcaChoice.IsColumn && sectorChoice.IsColumn && !idChoice.IsColumn, "Parameters already used as columns are marked");
        int all = vm.ParameterView.Cast<object>().Count();
        vm.OnlyCommonParameters = true;
        Check(vm.ParameterView.Contains(marcaChoice) && !vm.ParameterView.Contains(sectorChoice), "«Solo comunes a todas» hides partial parameters");
        vm.OnlyCommonParameters = false;
        vm.HideReadOnlyParameters = true;
        Check(!vm.ParameterView.Contains(idChoice) && vm.ParameterView.Contains(marcaChoice), "«Ocultar solo lectura» hides fully read-only parameters only");
        vm.HideReadOnlyParameters = false;
        vm.Search = "obser";
        vm.SelectVisibleParametersCommand.Execute(null);
        Check(vm.Parameters.Count(p => p.IsSelected) == 1 && vm.Parameters.Single(p => p.IsSelected).Definition.Name == "Observaciones", "«Marcar visibles» only marks what the search shows");
        vm.Search = "";
        Check(vm.ParameterSummary.StartsWith("1 marcados · " + all + " visibles", StringComparison.Ordinal), "Parameter summary: " + vm.ParameterSummary);
        vm.OnlyCheckedParameters = true;
        Check(vm.ParameterView.Cast<object>().Count() == 1, "«Ver solo marcados» shows the checked parameters");
        vm.Parameters.Single(p => p.IsSelected).IsSelected = false;
        DeferredDispatcher.DoEvents();
        Check(vm.ParameterView.Cast<object>().Count() == 0, "Unchecking a parameter hides it while «Ver solo marcados» is on");
        vm.OnlyCheckedParameters = false;
        vm.SelectVisibleParametersCommand.Execute(null);
        vm.ClearVisibleParametersCommand.Execute(null);
        Check(vm.Parameters.All(p => !p.IsSelected), "«Ninguno» clears the visible parameters");
        Render(content, Path.Combine(output, "exportar-cobertura.png"));

        // Columnas del CSV: several rows move and are removed together.
        vm.Parameters.Single(p => p.Definition.Name == "Observaciones").IsSelected = true;
        vm.Parameters.Single(p => p.Definition.Name == "ID").IsSelected = true;
        vm.AddColumnsCommand.Execute(null);
        var columnsGrid = Find<DataGrid>(content, g => g.Name == "ColumnsGrid")!;
        Check(columnsGrid.SelectionMode == DataGridSelectionMode.Extended, "The columns grid allows selecting several rows");
        string Order() => string.Join(",", vm.Columns.Select(c => c.Parameter.Definition.Name));
        Check(Order() == "Marca,Sector,ID,Observaciones", "Column order before moving: " + Order());
        columnsGrid.SelectedItems.Clear();
        columnsGrid.SelectedItems.Add(vm.Columns[2]); columnsGrid.SelectedItems.Add(vm.Columns[3]);
        Check(vm.SelectedColumns.Count == 2 && !vm.MoveColumnDownCommand.CanExecute(null) && vm.MoveColumnUpCommand.CanExecute(null), "Grid selection reaches the view model; a block at the bottom cannot go down");
        vm.MoveColumnUpCommand.Execute(null); vm.MoveColumnUpCommand.Execute(null);
        Check(Order() == "ID,Observaciones,Marca,Sector" && !vm.MoveColumnUpCommand.CanExecute(null), "Two columns move up together: " + Order());
        Check(columnsGrid.SelectedItems.Count == 2 && columnsGrid.SelectedItems.Contains(vm.Columns[0]) && columnsGrid.SelectedItems.Contains(vm.Columns[1]), "The moved columns stay selected in the grid");
        columnsGrid.SelectedItems.Clear();
        columnsGrid.SelectedItems.Add(vm.Columns[0]); columnsGrid.SelectedItems.Add(vm.Columns[2]);
        vm.MoveColumnDownCommand.Execute(null);
        Check(Order() == "Observaciones,ID,Sector,Marca", "Separate columns move down keeping their order: " + Order());
        columnsGrid.SelectedItems.Clear();
        columnsGrid.SelectedItems.Add(vm.Columns[0]); columnsGrid.SelectedItems.Add(vm.Columns[1]);
        vm.RemoveColumnCommand.Execute(null);
        Check(Order() == "Sector,Marca" && vm.SelectedColumns.Count == 0 && !vm.RemoveColumnCommand.CanExecute(null), "Several columns are removed together: " + Order());
        vm.SelectedColumn = vm.Columns[1]; vm.MoveColumnUpCommand.Execute(null);
        Check(Order() == "Marca,Sector", "A single column still moves: " + Order());

        // Presets: a saved preset can be deleted after confirming.
        vm.PresetName = "Preset para borrar";
        RevitCsvBridgeViewModel.ConfirmOverride = _ => true;
        vm.SavePresetCommand.Execute(null);
        var saved = vm.SelectedPreset;
        Check(saved != null && File.Exists(saved!.Path), "Preset saved for the delete check");
        RevitCsvBridgeViewModel.ConfirmOverride = _ => false;
        vm.DeletePresetCommand.Execute(null);
        Check(File.Exists(saved!.Path) && vm.Presets.Count == 1, "Declining the confirmation keeps the preset");
        RevitCsvBridgeViewModel.ConfirmOverride = _ => true;
        vm.DeletePresetCommand.Execute(null);
        Check(!File.Exists(saved.Path) && vm.Presets.Count == 0 && vm.SelectedPreset == null && vm.Columns.Count == 2 && !vm.DeletePresetCommand.CanExecute(null),
            "Deleting a preset removes its file and keeps the current columns: " + vm.Status);
        RevitCsvBridgeViewModel.ConfirmOverride = null;
        Check(presetBar.ActualHeight < 50, "Preset bar still fits in one row with «Eliminar»; height=" + presetBar.ActualHeight);
        vm.PreviewExportCommand.Execute(null);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var areaRow = vm.ExportPreview.Cast<System.Data.DataRowView>().Single(r => (string)r["Marca editada"] == "AR-01");
        Check(vm.ExportPreview.Count == 3 && (string)areaRow["Sector"] == RevitCsvBridgeViewModel.NotApplicableText && vm.ExportPreviewSummary.Contains("no aplica"),
            "Preview marks cells of elements without the parameter: " + vm.ExportPreviewSummary);
        Check(vm.ExportPreview.Cast<System.Data.DataRowView>().Where(r => !ReferenceEquals(r, areaRow)).All(r => (string)r["Sector"] != RevitCsvBridgeViewModel.NotApplicableText),
            "Cells of elements that have the parameter are unchanged");
        Render((FrameworkElement)preview.Content, Path.Combine(output, "vista-previa-no-aplica.png"), 1120, 660);
        window.Close();
    }
    private static void CheckLongExport(string output, string fixtures)
    {
        var gateway = new DemoGateway();
        var vm = new RevitCsvBridgeViewModel(gateway, Path.Combine(output, "presets-largo"));
        var window = new RevitCsvBridgeView(vm);
        Check(vm.LongExportCommand.CanExecute(null) && !vm.CatalogReady, "The long export button works without analyzing categories");
        string path = Path.Combine(fixtures, "largo", "csrt-cobie.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        RevitCsvBridgeViewModel.LongExportPathOverride = () => path;
        string asked = "";
        RevitCsvBridgeViewModel.ConfirmOverride = message => { asked = message; return false; };
        vm.LongExportCommand.Execute(null);
        Check(asked.Contains("2 filas") && asked.Contains("no modifica el modelo") && !File.Exists(path) && vm.Status.Contains("cancelada"), "Declining the estimate writes nothing: " + asked);
        RevitCsvBridgeViewModel.ConfirmOverride = _ => true;
        vm.LongExportSelectionOnly = true;
        vm.LongExportCommand.Execute(null);
        Check(gateway.LastLongExportSelectionOnly && File.Exists(path) && File.Exists(Path.ChangeExtension(path, ".resumen.json")) && vm.Status.Contains("2 filas"),
            "Long export writes the CSV and its summary: " + vm.Status);
        Check(!vm.IsLongExportRunning && vm.LongExportProgress == 100 && !vm.CancelLongExportCommand.CanExecute(null) && vm.IsIdle, "The progress ends at 100 % and the window is idle again");
        Check(File.ReadAllText(Path.ChangeExtension(path, ".resumen.json")).Contains("VinculosDeParametros") && File.ReadAllText(Path.ChangeExtension(path, ".resumen.json")).Contains("Muros"), "The summary carries the binding catalog");
        // Cancelling between slices: nothing is written and the previous export is kept.
        byte[] before = File.ReadAllBytes(path);
        string beforeSummary = File.ReadAllText(Path.ChangeExtension(path, ".resumen.json"));
        RevitCsvBridgeViewModel.LongExportSliceMilliseconds = 0;
        bool cancelWasAvailable = false, cancelButtonShown = false, othersWaited = false; string progressText = "";
        System.ComponentModel.PropertyChangedEventHandler cancel = (_, e) =>
        {
            if (e.PropertyName != nameof(vm.LongExportProgressText) || !vm.IsLongExportRunning || !vm.CancelLongExportCommand.CanExecute(null)) return;
            cancelWasAvailable = true; progressText = vm.LongExportProgressText;
            // The window as the user sees it mid-export: determinate bar and Cancel, with the tabs disabled.
            Render((FrameworkElement)window.Content, Path.Combine(output, "exportar-largo-progreso.png"));
            cancelButtonShown = Find<Button>((FrameworkElement)window.Content, b => Equals(b.Content, "Cancelar") && b.IsEnabled) != null;
            othersWaited = !vm.LongExportCommand.CanExecute(null) && vm.IsBusy && !vm.IsBusyWithoutProgress;
            vm.CancelLongExportCommand.Execute(null);
        };
        vm.PropertyChanged += cancel;
        vm.LongExportCommand.Execute(null);
        vm.PropertyChanged -= cancel;
        RevitCsvBridgeViewModel.LongExportSliceMilliseconds = 150;
        Check(cancelWasAvailable && cancelButtonShown && othersWaited, "Cancel is enabled and other commands wait while exporting: " + cancelWasAvailable + cancelButtonShown + othersWaited);
        Check(progressText.Contains("Leyendo el modelo") && progressText.Contains("1 filas"), "Progress is reported between slices: " + progressText);
        Check(vm.Status.Contains("cancelada") && vm.Status.Contains("No se escribió") && !vm.IsLongExportRunning && vm.IsIdle, "Cancelling stops the export: " + vm.Status);
        Check(File.ReadAllBytes(path).SequenceEqual(before) && File.ReadAllText(Path.ChangeExtension(path, ".resumen.json")) == beforeSummary
            && Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length == 0, "A cancelled export keeps the previous files and leaves no temporary file");
        Render((FrameworkElement)window.Content, Path.Combine(output, "exportar-largo.png"));
        Check(Find<Button>((FrameworkElement)window.Content, b => Equals(b.Content, "Exportar CSRT/COBie…")) != null, "The export tab shows the long export button");
        RevitCsvBridgeViewModel.ConfirmOverride = null; RevitCsvBridgeViewModel.LongExportPathOverride = null;
        window.Close();
    }
    private static void CheckSourceUnitsAndColumnPreset(string output, string fixtures)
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
        var previewWindow = window.ShowPreviewWindow(vm);
        Render((FrameworkElement)previewWindow.Content, Path.Combine(output, "exportar-unidades-preview.png"), 1120, 660);
        window.Close();
        Check(!previewWindow.IsVisible, "Closing the main window closes the preview window");

        string presetFolder = Path.Combine(fixtures, "presets-unidades");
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
    private static void CheckElementSelector(string output, string fixtures)
    {
        var service = new DemoElementSelectorService();
        var vm = new ElementSelectorViewModel(service);
        var window = new ElementSelectorView(vm);
        var content = (FrameworkElement)window.Content;
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        Render(content, Path.Combine(output, "selector-inicial.png"), 1074, 630);
        var importButton = window.FindName("ImportConfigurationButton") as Button;
        var exportButton = window.FindName("ExportConfigurationButton") as Button;
        Check(ReferenceEquals(importButton?.Command, vm.ImportConfigurationCommand) &&
            ReferenceEquals(exportButton?.Command, vm.ExportConfigurationCommand),
            "Selector binds the visible import and export buttons to their commands");
        Check(ReferenceEquals((window.FindName("ExampleButton") as Button)?.Command, vm.ExampleCommand) &&
            ReferenceEquals((window.FindName("PreviewButton") as Button)?.Command, vm.PreviewCommand),
            "Selector binds the element example and results preview actions");

        var first = vm.Groups.Single();
        first.Name = "Etiquetas de la planta";
        Check(first.Scope.Value == SelectionScope.ActiveView && !vm.CountCommand.CanExecute(null),
            "Selector starts with the active view and waits for a category");
        var search = (TextBox)window.FindName("CategorySearch");
        search.SetCurrentValue(TextBox.TextProperty, "muros");
        Check(first.CategorySearch == "muros" &&
            first.Categories.Cast<SelectionChecklistItem<SelectionCategory>>().Single().Item.Key == DemoElementSelectorService.WallKey,
            "The category search binding narrows the checklist");
        RunButton("Marcar lista");
        search.SetCurrentValue(TextBox.TextProperty, "");
        Check(Marked(first).SequenceEqual(new[] { DemoElementSelectorService.WallKey }), "Mark visible only marks search results");
        first.ClearCategoriesCommand.Execute(null);
        search.SetCurrentValue(TextBox.TextProperty, "habitaciones");
        RunButton("Marcar etiquetas");
        search.SetCurrentValue(TextBox.TextProperty, "");
        Check(new HashSet<string>(Marked(first)).SetEquals(new[] { DemoElementSelectorService.DoorTagKey, DemoElementSelectorService.RoomTagKey }),
            "The tag shortcut includes all tag categories, including categories outside the search");

        vm.AddGroupCommand.Execute(null);
        var second = vm.SelectedGroup!;
        second.Name = "Ambientes de las vistas marcadas";
        Check(second != first && second.CategorySearch == "" && !vm.SelectCommand.CanExecute(null),
            "A new group keeps its own categories and scope and must be completed before selection");
        second.Scope = second.Scopes.Single(choice => choice.Value == SelectionScope.SelectedViews);
        Check(second.Views.Cast<SelectionChecklistItem<SelectionView>>().Where(view => view.IsSelected)
            .Select(view => view.Item.Id).SequenceEqual(new[] { 100L }) && service.LastViews.SequenceEqual(new[] { 100L }),
            "Views already selected in Revit are checked and supplied to the chosen scope");
        second.Categories.Cast<SelectionChecklistItem<SelectionCategory>>()
            .Single(choice => choice.Item.Key == DemoElementSelectorService.RoomTagKey).IsSelected = true;
        second.AnalyzeCommand.Execute(null);
        var sector = second.Filters.AddCondition();
        sector.Parameter = sector.Parameters.Cast<ParameterChoice>().Single(choice => choice.Definition.Name == "Sector");
        sector.Operator = FilterOperator.NotEqual;
        sector.Value = "C";
        var alternativeMarks = second.Filters.AddGroup();
        alternativeMarks.MatchAll = false;
        var north = alternativeMarks.AddCondition();
        var mark = north.Parameters.Cast<ParameterChoice>().Single(choice => choice.Definition.Name == "Marca");
        north.Parameter = mark;
        north.Value = "Norte";
        north.CaseSensitive = true;
        alternativeMarks.AddCondition(mark).Value = "Sur";

        Render(content, Path.Combine(output, "selector-grupos.png"), 1074, 630);
        Check(Find<CheckBox>(content, box => box.DataContext == alternativeMarks && box.IsChecked == false) != null,
            "The nested OR group is rendered in the selector's filter editor");
        RunButton("Contar coincidencias");
        Check(first.MatchCountLabel.StartsWith("2 ", StringComparison.Ordinal) && second.MatchCountLabel.StartsWith("2 ", StringComparison.Ordinal) &&
            vm.Status.Contains("3") && service.ApplyCalls == 0, "The two groups match 2 + 2, with 3 unique IDs and no application on count");
        Render(content, Path.Combine(output, "selector-coincidencias.png"), 1074, 630);
        Render(content, Path.Combine(output, "selector-coincidencias-minimo.png"), (int)window.MinWidth - 20, (int)window.MinHeight - 40);
        var categoryList = Find<ListBox>(content, list => ReferenceEquals(list.ItemsSource, second.Categories));
        Check(categoryList?.ActualHeight >= 48,
            $"Categories remain usable at minimum size with the view picker expanded (height: {categoryList?.ActualHeight})");
        Check(importButton?.ActualWidth > 0 && exportButton?.ActualWidth > 0,
            "Configuration actions remain visible at minimum window size");
        CheckSelectorConfigurationRoundTrip(vm, fixtures);
        RunButton("Seleccionar en Revit");
        Check(service.ApplyCalls == 1 && new HashSet<long>(service.CurrentSelection).SetEquals(new[] { 11L, 12L, 15L }) && closed,
            "Apply passes the deduplicated union to native selection and closes the modal window");

        var emptyVm = new ElementSelectorViewModel(service);
        var emptyWindow = new ElementSelectorView(emptyVm);
        bool emptyClosed = false;
        emptyWindow.Closed += (_, _) => emptyClosed = true;
        var emptyGroup = emptyVm.Groups.Single();
        emptyGroup.Scope = emptyGroup.Scopes.Single(choice => choice.Value == SelectionScope.Project);
        emptyGroup.Categories.Cast<SelectionChecklistItem<SelectionCategory>>()
            .Single(choice => choice.Item.Key == DemoElementSelectorService.RoomTagKey).IsSelected = true;
        emptyGroup.AnalyzeCommand.Execute(null);
        emptyGroup.Filters.AddCondition().Value = "Sin coincidencia";
        emptyVm.SelectCommand.Execute(null);
        Check(!emptyClosed && emptyVm.Status.Contains("Ningún elemento") && service.ApplyCalls == 1 &&
            new HashSet<long>(service.CurrentSelection).SetEquals(new[] { 11L, 12L, 15L }),
            "An empty result keeps the selector open and preserves the previous Revit selection");
        emptyWindow.Close();
        CheckSelectorModesAndExample(fixtures);

        void RunButton(string label)
        {
            var button = Find<Button>(content, item => string.Equals(item.Content as string, label, StringComparison.Ordinal));
            Check(button?.Command?.CanExecute(null) == true, $"Selector button {label} is bound and enabled");
            button!.Command.Execute(null);
        }
    }

    private static void CheckSelectorModesAndExample(string fixtures)
    {
        var service = new DemoElementSelectorService();
        var vm = new ElementSelectorViewModel(service);
        var exclusion = vm.Groups.Single();
        exclusion.Mode = SelectionGroupMode.Exclude;
        exclusion.Categories.Cast<SelectionChecklistItem<SelectionCategory>>()
            .Single(category => category.Item.Key == DemoElementSelectorService.DoorTagKey).IsSelected = true;
        vm.AddGroupCommand.Execute(null);
        vm.SelectedGroup!.MarkTagsCommand.Execute(null);

        vm.AddGroupCommand.Execute(null);
        vm.SelectedGroup!.MarkTagsCommand.Execute(null);
        vm.AddGroupCommand.Execute(null);
        vm.SelectedGroup!.Mode = SelectionGroupMode.Disabled;
        IReadOnlyList<SelectionPreviewRow> rows = Array.Empty<SelectionPreviewRow>();
        int total = 0;
        vm.PreviewRequested += (result, count) => { rows = result; total = count; };
        Check(vm.PreviewCommand.CanExecute(null), "An incomplete disabled group does not block preview");
        vm.PreviewCommand.Execute(null);
        Check(total == 1 && rows.Count == 1 && rows[0].ViewId == 10 && rows[0].Count == 1 &&
            rows[0].Category == "Etiquetas de habitaciones" && service.FindCalls == 3 && service.ApplyCalls == 0,
            "Preview excludes door tags regardless of group order and deduplicates repeated occurrences within a view");
        bool navigationRequested = false;
        vm.NavigationRequested += () => navigationRequested = true;
        vm.OpenPreviewView(rows[0].ViewId!.Value);
        Check(navigationRequested && vm.RequestedViewId == 10, "Preview navigation requests the associated Revit view");

        vm.ApplicationMode = SelectionApplicationMode.Add;
        vm.SelectCommand.Execute(null);
        Check(new HashSet<long>(service.CurrentSelection).SetEquals(new[] { 11L, 99L }), "Add preserves the starting selection");
        vm.ApplicationMode = SelectionApplicationMode.Remove;
        vm.SelectCommand.Execute(null);
        Check(service.CurrentSelection.SequenceEqual(new[] { 99L }), "Remove preserves unrelated starting selection");
        vm.ApplicationMode = SelectionApplicationMode.Replace;
        vm.SelectCommand.Execute(null);
        bool selectionApplied = false;
        vm.SelectionApplied += () => selectionApplied = true;
        vm.ApplicationMode = SelectionApplicationMode.Remove;
        vm.SelectCommand.Execute(null);
        Check(service.CurrentSelection.Count == 0 && selectionApplied, "Explicit Remove can clear the entire previous selection");

        string path = Path.Combine(fixtures, "selector-modos.json");
        vm.SaveConfiguration(path);
        var imported = new ElementSelectorViewModel(service);
        imported.LoadConfiguration(path);
        Check(imported.ApplicationMode == SelectionApplicationMode.Remove &&
            imported.Groups.Select(group => group.Mode).SequenceEqual(vm.Groups.Select(group => group.Mode)),
            "The saved Revit action and all group modes survive an export and import");

        var exampleVm = new ElementSelectorViewModel(service) { ExampleMode = SelectionExampleMode.Type };
        bool exampleRequested = false;
        exampleVm.ExampleRequested += () => exampleRequested = true;
        exampleVm.ExampleCommand.Execute(null);
        Check(exampleRequested && exampleVm.HasRequestedExample && service.PickCalls == 0,
            "Element picking is deferred until the dialog closes");
        exampleVm.CompleteExampleRequest();
        var example = exampleVm.Groups.Single();
        var filters = example.Filters.Children.OfType<ConditionEditor>().ToDictionary(condition => condition.Parameter!.Definition.Key);
        Check(Marked(example).SequenceEqual(new[] { DemoElementSelectorService.RoomTagKey }) &&
            filters["$family"].Value == "Etiqueta de ambiente" && filters["$type"].Value == "2.5 mm",
            "A picked type seeds the category, family and type filters");
        exampleVm.CountCommand.Execute(null);
        Check(example.MatchCountLabel.StartsWith("1 ", StringComparison.Ordinal), "The example filters match the picked type");
    }

    private static void CheckSelectorConfigurationRoundTrip(ElementSelectorViewModel original, string fixtures)
    {
        string path = Path.Combine(fixtures, "selector.json");
        original.SaveConfiguration(path);
        var service = new DemoElementSelectorService(initiallySelectedView: 200, firstViewName: "Planta 02 renombrada");
        var imported = new ElementSelectorViewModel(service);
        imported.LoadConfiguration(path);

        var groups = imported.Groups.ToArray();
        Check(groups.Select(group => group.Name).SequenceEqual(original.Groups.Select(group => group.Name)) &&
            groups.Select(group => group.Scope.Value).SequenceEqual(new[] { SelectionScope.ActiveView, SelectionScope.SelectedViews }),
            "Selector import restores group names, order and scopes");
        Check(new HashSet<string>(Marked(groups[0])).SetEquals(Marked(original.Groups[0])) &&
            Marked(groups[1]).SequenceEqual(new[] { DemoElementSelectorService.RoomTagKey }),
            "Selector import restores category checks per group");
        var views = groups[1].Views.Cast<SelectionChecklistItem<SelectionView>>().Where(view => view.IsSelected).ToList();
        Check(views.Count == 1 && views[0].Item.Id == 100 && views[0].Label == "Planta 02 renombrada",
            "Selector import matches a renamed view by stable identity and replaces the preselection");
        var filters = groups[1].Filters;
        var sector = filters.Children.OfType<ConditionEditor>().Single();
        var alternatives = filters.Children.OfType<GroupEditor>().Single();
        var marks = alternatives.Children.OfType<ConditionEditor>().ToList();
        Check(filters.MatchAll && sector.Parameter?.Definition.Name == "Sector" && sector.Operator == FilterOperator.NotEqual &&
            sector.Value == "C" && !alternatives.MatchAll && marks.Count == 2 &&
            marks.All(mark => mark.Parameter?.Definition.Name == "Marca") && marks[0].CaseSensitive &&
            marks.Select(mark => mark.Value).SequenceEqual(new[] { "Norte", "Sur" }),
            "Selector import restores nested AND/OR, parameter identities, operators, values and case sensitivity");
        imported.CountCommand.Execute(null);
        Check(groups.All(group => group.MatchCountLabel.StartsWith("2 ", StringComparison.Ordinal)) && imported.Status.Contains("3") &&
            service.ApplyCalls == 0 && service.CurrentSelection.SequenceEqual(new[] { 99L }),
            "Exported configuration counts the same unique elements without changing the native selection");
        imported.PreviewRequested += (rows, total) =>
        {
            Check(total == 3 && rows.Sum(row => row.Count) == 4 && rows.Any(row => row.ViewId == 100 && row.Count == 2),
                "Preview keeps view occurrences while reporting a unique total across views");
        };
        imported.PreviewCommand.Execute(null);

        var invalid = SelectionConfigurationStore.Load(path);
        invalid.Groups[1].Views[0] = new SelectionViewReference { UniqueId = "vista-no-disponible", Name = "Vista inexistente" };
        string invalidPath = Path.Combine(fixtures, "selector-vista-inexistente.json");
        SelectionConfigurationStore.Save(invalidPath, invalid);
        var selectedGroup = imported.SelectedGroup;
        bool rejected = false;
        try { imported.LoadConfiguration(invalidPath); }
        catch (FormatException error) { rejected = error.Message.Contains("Vista inexistente"); }
        Check(rejected && imported.Groups.SequenceEqual(groups) && ReferenceEquals(imported.SelectedGroup, selectedGroup) &&
            service.ApplyCalls == 0,
            "Unresolved import preserves all current groups and leaves native selection untouched");

        imported.SelectCommand.Execute(null);
        Check(service.ApplyCalls == 1 && new HashSet<long>(service.CurrentSelection).SetEquals(new[] { 11L, 12L, 15L }),
            "Restored groups pass the same deduplicated IDs to native selection on request");

        imported.ResolveImportReference = _ => null;
        bool canceled = false;
        try { imported.LoadConfiguration(invalidPath); }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled && imported.Groups.SequenceEqual(groups), "Canceling reference reassignment preserves the previous configuration");

        imported.ResolveImportReference = _ => new SelectionReferenceResolution(null);
        imported.LoadConfiguration(invalidPath);
        var disabled = imported.Groups[1];
        Check(disabled.Mode == SelectionGroupMode.Disabled && disabled.ReferenceIssue?.Contains("Vista inexistente") == true,
            "Skipping one missing view disables only the affected group");
        imported.CountCommand.Execute(null);
        Check(disabled.MatchCountLabel == "" && imported.Groups[0].MatchCountLabel.StartsWith("2 ", StringComparison.Ordinal),
            "Groups with valid references can still be used after skipping a group");
        string skippedPath = Path.Combine(fixtures, "selector-grupo-omitido.json");
        imported.SaveConfiguration(skippedPath);
        Check(SelectionConfigurationStore.Load(skippedPath).Groups[1].Views.Single().UniqueId == "vista-no-disponible",
            "A skipped group keeps its unresolved original reference for later reassignment");

        imported.SelectedGroup = disabled;
        imported.ResolveImportReference = request =>
            new SelectionReferenceResolution(request.Choices.Single(choice => choice.Label == "Plano A101").Key);
        imported.ResolveGroupCommand.Execute(null);
        var reassigned = imported.Groups[1];
        Check(reassigned.ReferenceIssue == null && reassigned.Mode == SelectionGroupMode.Disabled &&
            reassigned.Views.Cast<SelectionChecklistItem<SelectionView>>().Single(view => view.IsSelected).Item.Id == 200,
            "A skipped group can be reassigned to another view and activated when ready");
    }

    private static IEnumerable<string> Marked(ElementSelectionGroup group) => group.Categories.Cast<SelectionChecklistItem<SelectionCategory>>()
        .Where(category => category.IsSelected).Select(category => category.Item.Key);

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
    private static List<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
    {
        var result = new List<T>();
        if (parent is T match) result.Add(match);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) result.AddRange(FindAll<T>(VisualTreeHelper.GetChild(parent, i)));
        return result;
    }
    private static T? Find<T>(DependencyObject parent, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        if (parent is T match && (predicate == null || predicate(match))) return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        { var result = Find(VisualTreeHelper.GetChild(parent, i), predicate); if (result != null) return result; }
        return null;
    }
}

internal sealed class DemoElementSelectorService : IElementSelectorService
{
    internal const string RoomTagKey = "-2000480";
    internal const string DoorTagKey = "-2000460";
    internal const string WallKey = "-2000011";
    private static readonly SelectionCategory RoomTag = new(RoomTagKey, "Etiquetas de habitaciones", true);
    private static readonly SelectionCategory DoorTag = new(DoorTagKey, "Etiquetas de puertas", true);
    private static readonly SelectionCategory Walls = new(WallKey, "Muros", false);
    private static readonly ParameterDefinition Sector = new() { Key = "project:sector", Name = "Sector", Kind = ValueKind.Text };
    private static readonly ParameterDefinition Mark = new() { Key = "project:mark", Name = "Marca", Kind = ValueKind.Text };
    private static readonly ParameterDefinition Family = new() { Key = "$family", Name = "Familia", Kind = ValueKind.Text };
    private static readonly ParameterDefinition Type = new() { Key = "$type", Name = "Tipo", Kind = ValueKind.Text };
    private static readonly IReadOnlyDictionary<long, ElementRecord> Records = new Dictionary<long, ElementRecord>
    {
        [11] = Record(11, RoomTag, "A", "Norte"),
        [12] = Record(12, DoorTag, "A", "P-01"),
        [13] = Record(13, Walls, "A", "M-01"),
        [15] = Record(15, RoomTag, "B", "Sur"),
        [16] = Record(16, RoomTag, "C", "Sur"),
        [17] = Record(17, RoomTag, "A", "Techo"),
        [18] = Record(18, RoomTag, "A", "Sur")
    };

    public DemoElementSelectorService(long initiallySelectedView = 100, string firstViewName = "Planta 02")
    {
        Views = new[]
        {
            new SelectionView(100, firstViewName, initiallySelectedView == 100, "a0dc95b1-98cb-4cf4-9b22-c2928d8fd441-00000064"),
            new SelectionView(200, "Plano A101", initiallySelectedView == 200, "a0dc95b1-98cb-4cf4-9b22-c2928d8fd441-000000c8")
        };
    }

    public string ActiveViewName => "Planta 01";
    public string? ActiveSheetName => null;
    public IReadOnlyList<SelectionView> Views { get; }
    public IReadOnlyCollection<long> LastViews { get; private set; } = Array.Empty<long>();
    public IReadOnlyCollection<long> CurrentSelection { get; private set; } = new[] { 99L };
    public int ApplyCalls { get; private set; }
    public int FindCalls { get; private set; }
    public int PickCalls { get; private set; }

    public IReadOnlyList<SelectionCategory> GetCategories(SelectionScope scope, IReadOnlyCollection<long> viewIds)
    {
        LastViews = viewIds.ToArray();
        var keys = new HashSet<string>(Ids(scope, viewIds).Select(id => Records[id].CategoryKey), StringComparer.Ordinal);
        return new[] { RoomTag, DoorTag, Walls }.Where(category => keys.Contains(category.Key)).ToList();
    }

    public IReadOnlyList<ParameterDefinition> GetParameters(SelectionScope scope, IReadOnlyCollection<long> viewIds,
        IReadOnlyCollection<string> categoryKeys) => new[] { Mark, Sector, Family, Type };

    public IReadOnlyList<SelectionMatch> FindMatches(SelectionScope scope, IReadOnlyCollection<long> viewIds,
        IReadOnlyCollection<string> categoryKeys, FilterNode filter)
    {
        FindCalls++;
        var matches = FilterEngine.CreateMatcher(filter);
        if (scope == SelectionScope.SelectedViews)
            return viewIds.SelectMany(viewId => Occurrences(Ids(scope, new[] { viewId }), viewId,
                Views.Single(view => view.Id == viewId).Name)).ToList();
        return Occurrences(Ids(scope, viewIds), scope == SelectionScope.ActiveView ? 10L : null,
            scope == SelectionScope.ActiveView ? ActiveViewName : "Proyecto").ToList();

        IEnumerable<SelectionMatch> Occurrences(IEnumerable<long> ids, long? viewId, string viewName) => ids
            .Where(id => categoryKeys.Contains(Records[id].CategoryKey) && matches(Records[id]))
            .Select(id => new SelectionMatch(id, Records[id].CategoryName, viewId, viewName));
    }

    public int ApplySelection(IReadOnlyCollection<long> ids, SelectionApplicationMode mode)
    {
        ApplyCalls++;
        CurrentSelection = mode switch
        {
            SelectionApplicationMode.Add => CurrentSelection.Union(ids).ToArray(),
            SelectionApplicationMode.Remove => CurrentSelection.Except(ids).ToArray(),
            _ => ids.ToArray()
        };
        return CurrentSelection.Count;
    }

    public SelectionExample? PickExample()
    {
        PickCalls++;
        return new SelectionExample(RoomTagKey, "Etiqueta de ambiente", "2.5 mm");
    }

    public void OpenView(long viewId) { }

    private static IEnumerable<long> Ids(SelectionScope scope, IReadOnlyCollection<long> viewIds) => scope switch
    {
        SelectionScope.ActiveView => new[] { 11L, 12L, 13L },
        SelectionScope.SelectedViews => viewIds.SelectMany(id => id == 100 ? new[] { 11L, 15L, 16L, 17L } : new[] { 18L }).Distinct(),
        SelectionScope.Project => Records.Keys,
        _ => Array.Empty<long>()
    };

    private static ElementRecord Record(long id, SelectionCategory category, string sector, string mark)
    {
        string uniqueId = "selector-" + id;
        string family = category == RoomTag ? "Etiqueta de ambiente" : category.Name;
        string type = id == 11 ? "2.5 mm" : "3.5 mm";
        return new ElementRecord
        {
            Id = id.ToString(System.Globalization.CultureInfo.InvariantCulture), UniqueId = uniqueId,
            CategoryKey = category.Key, CategoryName = category.Name,
            Family = family, TypeName = type,
            Parameters = new List<ParameterValue> { Value(Sector, sector), Value(Mark, mark), Value(Family, family), Value(Type, type) }
        };

        ParameterValue Value(ParameterDefinition definition, string text) => new()
        {
            Definition = definition, OwnerUniqueId = uniqueId, HasValue = true, RawValue = text, ExportValue = text
        };
    }
}

internal sealed class DeferredDispatcher : IGatewayDispatcher
{
    private readonly Queue<Action> _pending = new();
    public Task<T> RunAsync<T>(Func<T> work)
    {
        var completion = new TaskCompletionSource<T>();
        var ui = Dispatcher.CurrentDispatcher;
        _pending.Enqueue(() =>
        {
            Action finish;
            try { var result = work(); finish = () => completion.SetResult(result); }
            catch (Exception error) { finish = () => completion.SetException(error); }
            ui.BeginInvoke(finish);
        });
        return completion.Task;
    }
    public void RunAll()
    {
        for (int i = 0; i < 20; i++)
        {
            while (_pending.Count > 0) _pending.Dequeue()();
            DoEvents();
            if (_pending.Count == 0) return;
        }
    }
    /// <summary>Processes queued dispatcher work, as Revit's message loop does between requests.</summary>
    public static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
internal sealed class DemoGateway : IModelGateway, ILongExportSource
{
    public bool LastLongExportSelectionOnly { get; private set; }
    private static List<LongExportRow> LongRows() => new[] { "CSRT-Ambiente", "CSRT-Area" }.Select(name => new LongExportRow
    {
        UniqueId = "demo-123456", ElementId = "123456", EsTipo = LongExportWriter.InstanceLabel, Parametro = name, ParametroClave = "id:" + name,
        Origen = LongExportWriter.InstanceLabel, StorageType = "String", SoloLectura = "false", TieneValor = "false"
    }).ToList();
    public LongExportEstimate EstimateLongExport(bool selectionOnly) => new() { Instances = 1, Types = 0, Rows = 2, SelectedElements = selectionOnly ? 1 : 0 };
    public ILongExportSession BeginLongExport(bool selectionOnly, string csvPath)
    {
        LastLongExportSelectionOnly = selectionOnly;
        var context = new LongExportContext { ModelFile = "Modelo de prueba", Scope = selectionOnly ? "Solo la selección" : "Todo el modelo" };
        context.Bindings.Add(new LongExportBinding { Parametro = "CSRT-Ambiente", ParametroClave = "id:CSRT-Ambiente", Ambito = LongExportWriter.InstanceLabel,
            Categorias = { new LongExportBindingCategory { Id = "-2000011", Nombre = "Muros" } } });
        return new LongExportJob(csvPath, LongRows(), context, 2);
    }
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
    public List<CategoryInfo> ExtraCategories { get; } = new();
    public List<CategoryInfo> GetCategories() => GetCategoriesForSources(new[] { HostSourceId });
    public List<CategoryInfo> GetCategoriesForSources(IEnumerable<string> sourceIds)
    {
        var selected = new HashSet<string>(sourceIds, StringComparer.Ordinal);
        return GetSources().Where(source => source.IsAvailable && selected.Contains(source.Id))
            .SelectMany(source => SnapshotFor(source.Id).Elements).GroupBy(element => element.CategoryKey)
            .Select(group => new CategoryInfo { Key = group.Key, Name = group.First().CategoryName })
            .Concat(selected.Contains(HostSourceId) ? ExtraCategories : Enumerable.Empty<CategoryInfo>()).ToList();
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
