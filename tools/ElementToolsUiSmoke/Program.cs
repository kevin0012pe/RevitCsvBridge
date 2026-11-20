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
        internal static void Write(string text, Exception? error = null)
        {
            if (error != null) Console.Error.WriteLine(text + ": " + error);
        }
    }
}
