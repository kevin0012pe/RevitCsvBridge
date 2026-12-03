using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kebimsky.Services;
using Kebimsky.Views;
using RevitCsvBridge.Core;

internal static class Program
{
    private static int _checks;
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string output = Path.GetFullPath(args.Length == 0 ? "artifacts/element-tools-ui" : args[0]);
            Directory.CreateDirectory(output);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var trace = new StringWriter();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(trace));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            CheckTypeChanges(output);
            CheckCleanup(output);
            CheckTitleBlocks(output);
            CheckMove(output);
            Check(string.IsNullOrWhiteSpace(trace.ToString()), "Errores de binding WPF: " + trace);
            File.WriteAllText(Path.Combine(output, "ui-check.txt"),
                $"PASS: {_checks} comprobaciones de ventanas reales con servicio simulado; categorías, selección coherente, filtros, marcas, contexto, solicitudes pendientes y limpieza/membretes; capturas normales y mínimas; sin errores WPF. No se cargó Revit ni se modificaron modelos.\n", Encoding.UTF8);
            Console.WriteLine("PASS ElementTools UI smoke: " + output);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private static void CheckTypeChanges(string output)
    {
        var service = new ElementToolsService();
        var window = new TypeChangeWindow(service);
        var content = (FrameworkElement)window.Content;
        window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Pump();
        Render(content, Path.Combine(output, "cambiar-reglas.png"), 1184, 750);
        Render(content, Path.Combine(output, "cambiar-reglas-minimo.png"), 964, 650);
        var apply = Named<Button>(window, "ApplyButton");
        var preview = Named<Button>(window, "PreviewButton");
        var grid = Named<DataGrid>(window, "PreviewGrid");
        var scope = Named<ComboBox>(window, "ScopeBox");
        var category = Named<ComboBox>(window, "CategoryBox");
        var sourceFamily = Named<ComboBox>(window, "SourceFamilyBox");
        var sourceType = Named<ComboBox>(window, "SourceTypeBox");
        var targetFamily = Named<ComboBox>(window, "TargetFamilyBox");
        var targetType = Named<ComboBox>(window, "TargetTypeBox");
        var onlySelected = Named<CheckBox>(window, "OnlySelectedBox");
        var search = Named<TextBox>(window, "SearchBox");
        var state = Named<ComboBox>(window, "ResultStateBox");
        var tabs = Named<TabControl>(window, "Tabs");
        Check(!apply.IsEnabled && service.ChangePreviewCalls == 0, "No cambios automáticos al abrir");
        Check(service.GetTypesCalls == 1, "El catálogo se carga una vez desde la sesión");
        Check((ElementToolScope)scope.SelectedValue == ElementToolScope.ActiveView, "Alcance inicial vista activa");
        Check((long)category.SelectedValue == ElementToolsService.RoomTags, "El ejemplo reconoce la categoría de habitaciones");
        Check(sourceFamily.Items.Cast<string>().Contains("CSRT_Habitaciongeneral") &&
            !sourceFamily.Items.Cast<string>().Contains("Puerta simple") &&
            !targetFamily.Items.Cast<string>().Contains("Etiqueta multi"), "Las familias de origen y destino pertenecen a la categoría elegida");
        Check(!Named<Expander>(window, "ConditionsExpander").IsExpanded, "Cambio simple muestra condiciones plegadas");
        Check(targetType.Items.Cast<string>().SequenceEqual(new[] { "2.5mm" }), "Los tipos de destino pertenecen a la familia elegida");
        Check(Named<TextBlock>(window, "ChangeSummaryText").Text.Contains("CSRT_HabitacionStandar"), "El resumen muestra el reemplazo sin abrir condiciones");

        sourceFamily.SelectedItem = "Compartida";
        targetFamily.SelectedItem = "Compartida";
        Pump();
        Check(sourceType.Items.Cast<string>().Contains("Solo habitación") &&
            !sourceType.Items.Cast<string>().Contains("Solo multicategoría"), "Nombres de familia repetidos no mezclan tipos entre categorías");
        category.SelectedValue = ElementToolsService.MultiCategoryTags;
        Pump();
        Check(!sourceFamily.Items.Cast<string>().Contains("CSRT_Habitaciongeneral") &&
            sourceFamily.Items.Cast<string>().Contains("Etiqueta multi"), "Cambiar categoría actualiza las familias disponibles");
        sourceFamily.SelectedItem = "Compartida";
        targetFamily.SelectedItem = "Compartida";
        Pump();
        Check(sourceType.Items.Cast<string>().Contains("Común") && sourceType.Items.Cast<string>().Contains("Solo multicategoría") &&
            !sourceType.Items.Cast<string>().Contains("Solo habitación"), "Los tipos siguen la categoría incluso cuando coinciden familia y tipo");
        Check(Named<ComboBox>(window, "TargetChoiceBox").Items.Cast<ElementTypeChoice>()
            .All(item => item.CategoryId == ElementToolsService.MultiCategoryTags), "La lista completa de destinos también respeta la categoría");
        Check(Named<ComboBox>(window, "FieldBox").Items.Cast<object>().All(item =>
        {
            var value = (RuleField)item.GetType().GetProperty("Value")!.GetValue(item)!;
            return value != RuleField.RoomName && value != RuleField.RoomNumber && value != RuleField.RoomDepartment;
        }), "Las condiciones de habitación no se ofrecen en otras categorías");
        Render(content, Path.Combine(output, "cambiar-multicategoria.png"), 1184, 750);
        category.SelectedValue = ElementToolsService.Doors;
        Pump();
        Check(sourceFamily.Items.Cast<string>().Contains("Puerta simple") &&
            !targetFamily.Items.Cast<string>().Contains("Etiqueta multi"), "El selector admite una tercera categoría sin mezclar etiquetas");

        service.PickResult = service.GetTypes().First(item => item.Family == "CSRT_Habitaciongeneral");
        Click(Named<Button>(window, "PickSourceButton"));
        Check((long)category.SelectedValue == ElementToolsService.RoomTags && sourceFamily.Text == "CSRT_Habitaciongeneral" && sourceType.Text == "2mm",
            "Tomar origen completa categoría, familia y tipo desde el elemento");
        service.PickResult = service.GetTypes().First(item => item.Family == "CSRT_HabitacionStandar");
        Click(Named<Button>(window, "PickTargetButton"));
        Check(targetFamily.Text == "CSRT_HabitacionStandar" && targetType.Text == "2.5mm", "Tomar reemplazo completa la familia y el tipo compatibles");
        service.PickResult = null;
        Click(Named<Button>(window, "PickSourceButton"));
        Check(sourceFamily.Text == "CSRT_Habitaciongeneral" && targetFamily.Text == "CSRT_HabitacionStandar",
            "Cancelar la selección en Revit conserva la configuración");

        category.SelectedValue = ElementToolsService.RoomTags;
        sourceFamily.SelectedItem = "CSRT_Habitaciongeneral";
        sourceType.SelectedItem = "2mm";
        targetFamily.SelectedItem = "CSRT_HabitacionStandar";
        targetType.SelectedItem = "2.5mm";
        Named<ComboBox>(window, "FieldBox").SelectedValue = RuleField.RoomName;
        Pump();
        Click(preview);
        Check(service.ChangePreviewCalls == 1 && apply.IsEnabled && grid.Items.Count == 5, "Vista previa habilita aplicar y conserva filas no aplicables para revisión");
        Check(service.LastConfiguration!.Rules[0].SourceFamily == "CSRT_Habitaciongeneral" &&
            service.LastConfiguration.Rules[0].TargetType == "2.5mm" &&
            service.LastConfiguration.Rules[0].CategoryId == ElementToolsService.RoomTags, "El editor entrega categoría, origen y destino correctos");
        var rows = grid.Items.Cast<ElementOperationRow>().ToList();
        var first = rows.Single(row => row.Id == "123456");
        var second = rows.Single(row => row.Id == "123458");
        Render(content, Path.Combine(output, "cambiar-previa.png"), 1184, 750);
        Render(content, Path.Combine(output, "cambiar-previa-minimo.png"), 964, 650);
        onlySelected.IsChecked = true;
        Pump();
        Check(grid.Items.Count == 2, "Solo marcados oculta filas sin check");
        first.Selected = false;
        Pump();
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], second), "Desmarcar actualiza el filtro dinámico sin regenerar análisis");
        first.Selected = true;
        onlySelected.IsChecked = false;
        search.Text = "123456";
        Pump();
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], first), "La búsqueda encuentra el ID del elemento");
        Click(content, "Desmarcar visibles");
        Check(!first.Selected && second.Selected, "Desmarcar visibles conserva los checks ocultos");
        Click(content, "Marcar visibles");
        Check(first.Selected && second.Selected, "Marcar visibles no altera filas ocultas");
        search.Text = "cocina";
        Pump();
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], second), "La búsqueda encuentra habitaciones sin distinguir mayúsculas");
        search.Text = "";
        state.SelectedItem = "Error";
        Pump();
        Check(grid.Items.Count == 1 && ((ElementOperationRow)grid.Items[0]).Status == "Error", "El estado filtra los resultados");
        Click(content, "Marcar visibles");
        Check(!((ElementOperationRow)grid.Items[0]).Selected && first.Selected && second.Selected,
            "Marcar visibles nunca marca errores ni desmarca pendientes ocultos");
        state.SelectedItem = "Por cambiar";
        search.Text = "baño";
        onlySelected.IsChecked = true;
        Pump();
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], first), "Búsqueda, estado y solo marcados se combinan");
        Render(content, Path.Combine(output, "cambiar-filtrado.png"), 1184, 750);
        onlySelected.IsChecked = false;
        search.Text = "";
        state.SelectedItem = "Todos";
        Pump();
        Check(grid.Items.Count == 5 && service.ChangePreviewCalls == 1, "Cambiar filtros conserva el análisis original");

        grid.SelectedItem = first;
        Click(Named<Button>(window, "LocateButton"));
        Check(service.LocatedUniqueId == "tag-1" && first.Selected && second.Selected && apply.IsEnabled,
            "Localizar una fila conserva el lote y sus checks");
        service.SetAvailable(false);
        Pump();
        Check(!apply.IsEnabled && !preview.IsEnabled && grid.Items.Count == 5 && first.Selected && second.Selected,
            "Cambiar de documento pausa la sesión sin perder resultados ni checks");
        service.SetAvailable(true);
        Pump();
        Check(preview.IsEnabled && apply.IsEnabled && first.Selected && second.Selected,
            "Volver al documento recupera una revisión vigente");
        service.InvalidatePreview();
        Pump();
        Check(!apply.IsEnabled && grid.Items.Count == 5 && first.Selected && second.Selected,
            "Un modelo modificado exige nuevo análisis conservando la revisión anterior");
        Render(content, Path.Combine(output, "cambiar-desactualizado.png"), 1184, 750);

        service.DelayNextPreview = true;
        var completedBefore = service.ChangePreviewCalls;
        Click(preview);
        Check(!preview.IsEnabled && !tabs.IsEnabled && !apply.IsEnabled && service.ChangePreviewCalls == completedBefore,
            "Una solicitud pendiente bloquea edición y solicitudes duplicadas");
        service.CompletePendingPreview();
        Pump();
        Check(preview.IsEnabled && tabs.IsEnabled && apply.IsEnabled && service.ChangePreviewCalls == completedBefore + 1,
            "Completar el análisis restaura los controles y publica resultados");

        scope.SelectedValue = ElementToolScope.Selection;
        Check(!apply.IsEnabled && grid.Items.Count == 5, "Cambio de alcance invalida aplicar y conserva la revisión anterior");
        Click(preview);
        Check(apply.IsEnabled, "Vista previa se regenera");

        // Lámina activa y vistas marcadas: tipos de vista, solo anotaciones y lista de vistas.
        var viewPanel = Named<Border>(window, "ViewScopePanel");
        var viewList = Named<ListBox>(window, "ViewList");
        var onlySheets = Named<CheckBox>(window, "OnlySheetsBox");
        var ownedOnly = Named<CheckBox>(window, "OwnedOnlyBox");
        var viewSearch = Named<TextBox>(window, "ViewSearchBox");
        var kinds = Named<WrapPanel>(window, "ViewKindsPanel").Children.Cast<CheckBox>().ToList();
        Check(service.GetViewsCalls == 1 && viewPanel.Visibility == Visibility.Collapsed && kinds.Count == TypeChangeViewKinds.All.Count &&
            kinds.All(box => box.IsChecked == true) && ownedOnly.IsChecked == true,
            "Las vistas se leen una vez; panel oculto fuera de láminas; todos los tipos y solo anotaciones por defecto");
        scope.SelectedValue = ElementToolScope.ActiveSheet;
        Pump();
        Check(viewPanel.Visibility == Visibility.Visible && Named<DockPanel>(window, "ViewListPanel").Visibility == Visibility.Collapsed && !apply.IsEnabled,
            "Lámina activa muestra los tipos de vista sin la lista e invalida aplicar");
        foreach (var box in kinds) box.IsChecked = (string)box.Tag == "FloorPlan";
        Click(preview);
        Check(service.LastConfiguration!.Scope == ElementToolScope.ActiveSheet && service.LastConfiguration.ViewOwnedOnly &&
            service.LastConfiguration.ViewKinds.SequenceEqual(new[] { "FloorPlan" }) && apply.IsEnabled,
            "Lámina activa envía el filtro de tipos de vista y solo anotaciones");
        tabs.SelectedIndex = 0;
        Render(content, Path.Combine(output, "cambiar-lamina-activa.png"), 1184, 750);
        scope.SelectedValue = ElementToolScope.SelectedViews;
        Pump();
        var views = viewList.ItemsSource.Cast<TypeChangeViewChoice>().ToList();
        Check(viewList.Items.Count == 2 && onlySheets.IsChecked == true && views.Single(view => view.Selected).UniqueId == "sheet-a101",
            "La lista muestra solo láminas y marca la lámina seleccionada en Revit");
        onlySheets.IsChecked = false;
        Check(viewList.Items.Count == 5, "Desmarcar «Solo láminas» muestra todas las vistas");
        viewSearch.Text = "leyenda";
        Check(viewList.Items.Count == 1, "El buscador filtra la lista de vistas");
        ((TypeChangeViewChoice)viewList.Items[0]).Selected = true;
        viewSearch.Text = "";
        Check(!apply.IsEnabled && Named<TextBlock>(window, "ViewCountText").Text.StartsWith("2 marcadas"), "Marcar una vista invalida aplicar y actualiza el contador");
        ownedOnly.IsChecked = false;
        Check(Named<TextBlock>(window, "OwnedOnlyHintText").Text.Contains("todo el proyecto"), "Sin «solo anotaciones» avisa que los elementos de modelo cambian en todo el proyecto");
        Click(preview);
        Check(service.LastConfiguration!.Scope == ElementToolScope.SelectedViews && !service.LastConfiguration.ViewOwnedOnly &&
            service.LastConfiguration.Views.SequenceEqual(new[] { "sheet-a101", "legend-1" }),
            "Vistas marcadas envía los identificadores persistentes de láminas y vistas");
        tabs.SelectedIndex = 0;
        Render(content, Path.Combine(output, "cambiar-vistas-marcadas.png"), 1184, 750);
        Render(content, Path.Combine(output, "cambiar-vistas-marcadas-minimo.png"), 964, 650);
        foreach (var box in kinds) box.IsChecked = true;
        ownedOnly.IsChecked = true;
        Click(preview);
        Check(service.LastConfiguration!.ViewKinds.Count == 0 && service.LastConfiguration.ViewOwnedOnly, "Todos los tipos marcados se guardan como sin filtro");
        onlySelected.IsChecked = false;
        state.SelectedIndex = 0;
        search.Text = "A101";
        Check(grid.Items.Count == 1 && ((ElementOperationRow)grid.Items[0]).UniqueId == "tag-1", "La búsqueda de resultados incluye la vista del elemento");
        search.Text = "";
        string json = Path.Combine(output, "vistas-marcadas.json");
        TypeChangeStore.Save(json, service.LastConfiguration);
        var reloaded = TypeChangeStore.Load(json);
        Check(reloaded.Scope == ElementToolScope.SelectedViews && reloaded.Views.SequenceEqual(new[] { "sheet-a101", "legend-1" }),
            "El JSON conserva el alcance y las vistas marcadas");
        scope.SelectedValue = ElementToolScope.Selection;
        Click(preview);
        Check(viewPanel.Visibility == Visibility.Collapsed && apply.IsEnabled, "Volver a la selección oculta el panel de vistas");
        tabs.SelectedIndex = 0;
        Render(content, Path.Combine(output, "cambiar-condiciones.png"), 1184, 750);
        Named<Expander>(window, "ConditionsExpander").IsExpanded = true;
        Named<TextBox>(window, "IncludeBox").Text = "baño;accesible";
        Check(!apply.IsEnabled && grid.Items.Count == 5, "Editar inclusiones invalida aplicar y conserva la revisión anterior");
        Click(preview);
        Check(service.LastConfiguration!.Rules[0].IncludeText == "baño;accesible", "Se guardan las condiciones editadas");
        tabs.SelectedIndex = 0;
        Render(content, Path.Combine(output, "cambiar-condiciones-abiertas.png"), 1184, 750);
        Named<CheckBox>(window, "MatchAllBox").IsChecked = true;
        Check(!apply.IsEnabled, "Cambiar operador Y/O invalida vista previa");
        Click(preview);
        Named<TextBox>(window, "ExcludeBox").Text = "depósito";
        Check(!apply.IsEnabled, "Editar exclusiones invalida vista previa");
        Click(preview);
        targetFamily.SelectedItem = "Compartida";
        Check(!apply.IsEnabled, "Editar destino invalida vista previa");
        targetType.SelectedItem = "Común";
        Click(preview);
        Check(service.LastConfiguration!.Rules[0].TargetFamily == "Compartida", "Se lee el destino elegido en el combo");
        service.ReturnNoChanges = true;
        Click(preview);
        Check(!apply.IsEnabled && grid.Items.Cast<ElementOperationRow>().All(row => !row.Selected), "Cero cambios deshabilita aplicar");
        window.Close();
        Check(service.IsDisposed, "Cerrar la ventana libera su sesión");
    }

    private static void CheckCleanup(string output)
    {
        var service = new ElementToolsService();
        var window = new RoomTagCleanupWindow(service);
        var content = (FrameworkElement)window.Content;
        window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Pump();
        Render(content, Path.Combine(output, "limpiar-inicial.png"), 1064, 640);
        var apply = Named<Button>(window, "ApplyButton");
        var preview = Named<Button>(window, "PreviewButton");
        var markSafe = Named<Button>(window, "MarkSafeButton");
        var unmark = Named<Button>(window, "UnmarkButton");
        var locate = Named<Button>(window, "LocateButton");
        var grid = Named<DataGrid>(window, "PreviewGrid");
        var search = Named<TextBox>(window, "SearchBox");
        var reason = Named<TextBox>(window, "ReasonFilterBox");
        var count = Named<TextBlock>(window, "CountText");
        var rules = Named<ListBox>(window, "RulesList");
        var category = Named<ComboBox>(window, "CategoryBox");
        var family = Named<ComboBox>(window, "FamilyBox");
        var type = Named<ComboBox>(window, "TypeBox");
        var tabs = Named<TabControl>(window, "Tabs");
        var contains = Named<CheckBox>(window, "ContainsQuestionBox");
        var orphaned = Named<CheckBox>(window, "OrphanedBox");
        var onlyQuestion = Named<CheckBox>(window, "OnlyQuestionBox");
        Check(!apply.IsEnabled && service.CleanupPreviewCalls == 0 && rules.Items.Count == 1, "Una regla de limpieza y ningún borrado al abrir");
        Check(onlyQuestion.IsChecked == true && contains.IsChecked == false && orphaned.IsChecked == false,
            "La regla inicial solo busca interrogantes puros");
        Check(category.Items.Cast<object>().Select(Label).Contains("Etiquetas de puerta") &&
            category.Items.Cast<object>().Select(Label).Contains("Etiquetas de baranda"), "El catálogo de limpieza incluye etiquetas de puerta y baranda");
        Click(preview);
        Check(service.CleanupPreviewCalls == 1 && apply.IsEnabled && grid.Items.Count == 4 && tabs.SelectedIndex == 1,
            "Vista previa de limpieza cambia a resultados");
        Render(content, Path.Combine(output, "limpiar-previa.png"), 1064, 640);
        Render(content, Path.Combine(output, "limpiar-previa-minimo.png"), 844, 510);
        Click(unmark);
        Check(!apply.IsEnabled && grid.Items.Cast<TagCleanupRow>().All(row => !row.Selected),
            "Desmarcar visibles deshabilita el borrado sin marcas");
        Click(markSafe);
        Check(grid.Items.Cast<TagCleanupRow>().Count(row => row.Selected) == 1 &&
            grid.Items.Cast<TagCleanupRow>().First(row => row.Selected).UniqueId == "room-tag-1",
            "La selección masiva se limita a las coincidencias seguras");
        var manual = grid.Items.Cast<TagCleanupRow>().Single(row => row.UniqueId == "door-tag-1");
        var unavailable = grid.Items.Cast<TagCleanupRow>().Single(row => row.UniqueId == "room-tag-2");
        var manualBox = Find<CheckBox>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(manual));
        var unavailableBox = Find<CheckBox>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(unavailable));
        Check(manualBox?.IsEnabled == true && unavailableBox?.IsEnabled == false, "El check permite revisar una puerta y protege la referencia no comprobable");
        manualBox!.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Pump();
        Check(manual.Selected, "El check actualiza la marca de la etiqueta en revisión");
        grid.SelectedItem = manual;
        Click(locate);
        Check(service.LocatedUniqueId == "door-tag-1" && manual.Selected, "Localizar conserva las marcas y usa el ID único");
        search.Text = "baranda";
        Check(grid.Items.Count == 1 && apply.IsEnabled && count.Text.Contains("2 fuera del filtro"),
            "La búsqueda conserva y muestra el recuento de marcas ocultas");
        search.Text = "";
        reason.Text = "vinculo";
        Check(grid.Items.Count == 1 && ReferenceEquals(grid.Items[0], unavailable), "Filtrar por motivo admite texto sin acento");
        reason.Text = "";
        tabs.SelectedIndex = 0;
        Click(Named<Button>(window, "AddRuleButton"));
        Check(!apply.IsEnabled && grid.Items.Count == 0 && rules.Items.Count == 2, "Añadir una regla invalida la revisión anterior");
        category.SelectedItem = category.Items.Cast<object>().Single(choice => Label(choice) == "Etiquetas de baranda");
        family.SelectedItem = family.Items.Cast<object>().Single(choice => Label(choice) == "Etiqueta de baranda");
        type.SelectedItem = type.Items.Cast<object>().Single(choice => Label(choice) == "Marca");
        onlyQuestion.IsChecked = false;
        contains.IsChecked = true;
        orphaned.IsChecked = true;
        Render(content, Path.Combine(output, "limpiar-reglas-configuradas.png"), 1064, 640);
        Click(preview);
        var configuration = service.LastCleanupConfiguration!;
        Check(configuration.Rules.Count == 2 && configuration.Rules[0].CategoryId == null &&
            configuration.Rules[1].CategoryId == ElementToolsService.RailingTags &&
            configuration.Rules[1].Family == "Etiqueta de baranda" && configuration.Rules[1].Type == "Marca" &&
            configuration.Rules[1].ContainsQuestionMark && configuration.Rules[1].Orphaned,
            "El análisis recibe reglas apiladas con categoría, familia, tipo y motivos");
        var mixed = grid.Items.Cast<TagCleanupRow>().Single(row => row.UniqueId == "railing-tag-1");
        Check(mixed.CanDelete && !mixed.Selected, "El texto mixto queda disponible para revisión manual");
        service.InvalidatePreview();
        Check(grid.Items.Count == 4 && !apply.IsEnabled, "Cambiar el modelo conserva las filas e invalida el borrado");
        window.Close();
        Check(service.IsDisposed, "Cerrar la limpieza libera su sesión");

        static string Label(object choice) => (string)choice.GetType().GetProperty("Label")!.GetValue(choice)!;
    }

    private static void CheckTitleBlocks(string output)
    {
        var snapshot = new Kebimsky.TitleBlocks.Models.TitleBlockSnapshot
        {
            SourceId = 5000000001L, SourceTypeId = 5000000002L, OwnerViewId = 5000000003L,
            SourceFamily = "MEMBRETE HAL", SourceType = "A0", SheetNumber = "A-101", SheetName = "Planta general",
            Counts = new() { ["Conjunto"] = 1, ["Datos"] = 1 },
            Parameters = new()
            {
                new() { Name = "Casilla marcada", Group = "Conjunto", Value = 1 },
                new() { Name = "Casilla desmarcada", Group = "Datos", Value = 0 }
            }
        };
        var vm = new Kebimsky.TitleBlocks.ViewModels.TargetPickerViewModel(snapshot, new[]
        {
            new Kebimsky.TitleBlocks.ViewModels.TargetOption(5000000010L, "MEMBRETE HAL A0-AS BUILT", "A0"),
            new Kebimsky.TitleBlocks.ViewModels.TargetOption(5000000011L, "Otra familia", "A1")
        });
        Check(vm.CanSubmit && vm.SelectedTarget!.TypeId == 5000000010L, "Destino de membrete conserva identificadores de 64 bits");
        var window = new Kebimsky.TitleBlocks.Views.TargetPickerWindow(vm);
        Render((FrameworkElement)window.Content, Path.Combine(output, "cambiar-membrete.png"), 784, 630);
        Render((FrameworkElement)window.Content, Path.Combine(output, "cambiar-membrete-minimo.png"), 644, 570);
        vm.SearchText = "Otra familia";
        Check(vm.CanSubmit && vm.SelectedTarget!.TypeId == 5000000011L, "Búsqueda de membrete selecciona un destino visible");
        vm.SearchText = "No existe";
        Check(!vm.CanSubmit, "Sin destino de membrete se deshabilita cambiar");
        var path = new Kebimsky.TitleBlocks.Services.BackupService(Path.Combine(output, "respaldos"))
            .Save(snapshot, 5000000010L, "MEMBRETE HAL A0-AS BUILT", "A0");
        var json = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
        Check((long)json["Snapshot"]!["SourceId"]! == 5000000001L &&
            (long)json["Target"]!["TypeId"]! == 5000000010L, "Respaldo JSON de membrete conserva identificadores de 64 bits");
        Check((int)json["Snapshot"]!["Parameters"]![0]!["Value"]! == 1 &&
            (int)json["Snapshot"]!["Parameters"]![1]!["Value"]! == 0, "Respaldo de membrete incluye casillas marcadas y desmarcadas");
        window.Close();
    }

    private static void CheckMove(string output)
    {
        string folder = Path.Combine(Path.GetTempPath(), "kebimsky-mover-" + Guid.NewGuid().ToString("N"));
        string store = Path.Combine(folder, "datos", "desplazamientos.json");
        MoveElementsWindow.SkipQuestions = true;
        try
        {
            var session = new MoveSession();
            var window = new MoveElementsWindow(session, store);
            var content = (FrameworkElement)window.Content;
            var horizontal = Named<TextBox>(window, "HorizontalBox");
            var vertical = Named<TextBox>(window, "VerticalBox");
            var name = Named<TextBox>(window, "NameBox");
            var move = Named<Button>(window, "MoveButton");
            var save = Named<Button>(window, "SaveButton");
            var delete = Named<Button>(window, "DeleteButton");
            var list = Named<ListBox>(window, "PresetList");
            var summary = Named<TextBlock>(window, "SummaryText");
            var status = Named<TextBlock>(window, "StatusText");
            Pump();
            Check(horizontal.Text == "-0.26" && vertical.Text == "-0.209" && move.IsEnabled && !File.Exists(store), "Mover: sin configuración previa propone 0.26 a la izquierda y 0.209 abajo, sin escribir nada");
            Check(summary.Text.Contains("0.26 m a la izquierda y 0.209 m hacia abajo"), "Mover: el resumen describe el desplazamiento: " + summary.Text);
            Check(!save.IsEnabled && !delete.IsEnabled, "Mover: Guardar y Eliminar esperan un nombre o una selección");
            Render(content, Path.Combine(output, "mover-inicial.png"), 444, 600);

            horizontal.Text = "abc"; Pump();
            Check(!move.IsEnabled && summary.Text.Contains("no es un número"), "Mover: un texto no numérico bloquea el botón: " + summary.Text);
            horizontal.Text = "0"; vertical.Text = "0"; Pump();
            Check(!move.IsEnabled && summary.Text.Contains("distinta de 0"), "Mover: 0; 0 no mueve nada");
            horizontal.Text = "0,5"; vertical.Text = "-1.25"; Pump();
            Check(move.IsEnabled && summary.Text.Contains("0.5 m a la derecha y 1.25 m hacia abajo"), "Mover: acepta coma decimal y signo: " + summary.Text);

            session.Skipped.Add("2 bloqueados con chincheta");
            Click(move);
            Check(session.Calls == 1 && session.LastHorizontal == 0.5 && session.LastVertical == -1.25, "Mover: envía a Revit los metros de pantalla");
            Check(status.Text.Contains("Se movieron 3 elementos") && status.Text.Contains("Planta de prueba") && status.Text.Contains("chincheta") && status.Text.Contains("Ctrl+Z"), "Mover: informa lo movido y lo omitido: " + status.Text);
            Check(MoveOffsetStore.Load(store).Horizontal == 0.5 && MoveOffsetStore.Load(store).Vertical == -1.25, "Mover: el último desplazamiento usado queda guardado");
            session.Skipped.Clear();

            name.Text = "Cota NPT"; Pump();
            Check(save.IsEnabled, "Mover: con nombre se puede guardar");
            Click(save);
            horizontal.Text = "-0.26"; vertical.Text = "-0.209"; name.Text = "Etiqueta"; Pump();
            Click(save);
            Check(list.Items.Count == 2 && MoveOffsetStore.Load(store).Presets.Count == 2, "Mover: los desplazamientos con nombre se guardan en disco");
            list.SelectedIndex = 0; Pump();
            Check(horizontal.Text == "0.5" && vertical.Text == "-1.25" && name.Text == "Cota NPT" && delete.IsEnabled, "Mover: elegir uno guardado carga sus valores");
            Check(MoveOffsetStore.Load(store).Horizontal == 0.5, "Mover: el último cargado pasa a ser el valor por defecto");
            Render(content, Path.Combine(output, "mover-guardados.png"), 444, 600);

            string exported = Path.Combine(folder, "exportado.json");
            window.ExportTo(exported);
            Check(File.Exists(exported) && MoveOffsetStore.Load(exported).Presets.Count == 2 && status.Text.Contains("Exportado"), "Mover: exporta valores y lista a JSON");
            Click(delete);
            Check(list.Items.Count == 1 && MoveOffsetStore.Load(store).Presets.Single().Name == "Etiqueta" && horizontal.Text == "0.5", "Mover: eliminar quita solo el guardado elegido");
            window.ImportFrom(exported);
            Check(list.Items.Count == 2 && status.Text.Contains("Importado"), "Mover: importar recupera la lista: " + status.Text);
            File.WriteAllText(Path.Combine(folder, "malo.json"), "{\"Format\":\"otro\"}");
            Kebimsky.Diagnostics.ExpectErrors = true;
            window.ImportFrom(Path.Combine(folder, "malo.json"));
            Check(list.Items.Count == 2 && status.Text.Length > 0 && !status.Text.Contains("Importado"), "Mover: un JSON ajeno se rechaza sin cambiar la lista: " + status.Text);

            session.Fail = "Selecciona en Revit los elementos que quieres mover.";
            Click(move);
            Check(status.Text.Contains("Selecciona en Revit") && move.IsEnabled, "Mover: los errores de Revit se muestran y la ventana sigue disponible");
            session.Fail = null;
            Kebimsky.Diagnostics.ExpectErrors = false;
            Check(Kebimsky.Diagnostics.Expected == 2, "Mover: los dos errores provocados quedaron registrados en el diagnóstico");
            session.SetAvailable(false); Pump();
            Check(!move.IsEnabled && Named<TextBlock>(window, "ContextText").Text.Contains("Activa el proyecto"), "Mover: se bloquea si el proyecto deja de estar activo");
            session.SetAvailable(true); Pump();
            horizontal.Text = "0.3"; vertical.Text = "0"; Pump();
            window.Close();
            Check(session.IsDisposed && MoveOffsetStore.Load(store).Horizontal == 0.3 && MoveOffsetStore.Load(store).Vertical == 0, "Mover: al cerrar se recuerdan los valores escritos");

            var reopened = new MoveElementsWindow(new MoveSession(), store);
            Check(Named<TextBox>(reopened, "HorizontalBox").Text == "0.3" && Named<TextBox>(reopened, "VerticalBox").Text == "0" && Named<ListBox>(reopened, "PresetList").Items.Count == 2,
                "Mover: al abrir de nuevo aparecen los últimos valores y la lista");
            Check(Named<Button>(reopened, "MoveButton").IsEnabled, "Mover: un solo eje distinto de 0 basta para mover");
            reopened.Close();
        }
        finally
        {
            MoveElementsWindow.SkipQuestions = false;
            Kebimsky.Diagnostics.ExpectErrors = false;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private sealed class MoveSession : IMoveSession
    {
        public string DocumentTitle => "Modelo de prueba · sin conexión con Revit";
        public bool IsAvailable { get; private set; } = true;
        public event EventHandler? ContextChanged;
        public int Calls; public double LastHorizontal, LastVertical; public string? Fail; public bool IsDisposed;
        public List<string> Skipped = new();
        public void SetAvailable(bool value) { IsAvailable = value; ContextChanged?.Invoke(this, EventArgs.Empty); }
        public Task<MoveResult> MoveAsync(double horizontalMeters, double verticalMeters)
        {
            if (Fail != null) return Task.FromException<MoveResult>(new InvalidOperationException(Fail));
            Calls++; LastHorizontal = horizontalMeters; LastVertical = verticalMeters;
            return Task.FromResult(new MoveResult { Moved = 3, View = "Planta de prueba", Skipped = Skipped.ToList() });
        }
        public void Dispose() => IsDisposed = true;
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        _checks++;
        Console.WriteLine("PASS " + message);
    }
    private static T Named<T>(Window window, string name) where T : class
        => window.FindName(name) as T ?? throw new InvalidOperationException("No existe control " + name);
    private static void Click(DependencyObject root, string label)
    {
        var button = Find<Button>(root, item => item.Content?.ToString() == label)
            ?? throw new InvalidOperationException("No existe botón " + label);
        Click(button);
    }
    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    private static void Render(FrameworkElement content, string path, int width, int height)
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

namespace Kebimsky
{
    internal static class Diagnostics
    {
        internal static bool ExpectErrors;
        internal static int Expected;
        internal static void Write(string text, Exception? error = null)
        {
            if (error == null) return;
            // Checks that provoke an error on purpose count it instead of failing the run through stderr.
            if (ExpectErrors) { Expected++; return; }
            Console.Error.WriteLine(text + ": " + error);
        }
    }
}
