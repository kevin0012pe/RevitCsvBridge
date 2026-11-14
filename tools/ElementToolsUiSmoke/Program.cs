using System.Diagnostics;
using System.IO;
using System.Text;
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
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            string output = Path.GetFullPath(args.Length == 0 ? "artifacts/element-tools-ui" : args[0]);
            Directory.CreateDirectory(output);
            var trace = new StringWriter();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(trace));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            CheckTypeChanges(output);
            CheckCleanup(output);
            CheckTitleBlocks(output);
            Check(string.IsNullOrWhiteSpace(trace.ToString()), "Errores de binding WPF: " + trace);
            File.WriteAllText(Path.Combine(output, "ui-check.txt"),
                "PASS: ventanas reales con servicio simulado; valores iniciales, vista previa, selección y reinvalidación por edición; capturas normales y mínimas; sin errores WPF. No se cargó Revit ni se modificaron modelos.\n", Encoding.UTF8);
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
        Render(content, Path.Combine(output, "cambiar-reglas.png"), 1184, 750);
        Render(content, Path.Combine(output, "cambiar-reglas-minimo.png"), 864, 570);
        var apply = Named<Button>(window, "ApplyButton");
        var grid = Named<DataGrid>(window, "PreviewGrid");
        var scope = Named<ComboBox>(window, "ScopeBox");
        Check(!apply.IsEnabled && service.ChangePreviewCalls == 0, "No cambios automáticos al abrir");
        Check((ElementToolScope)scope.SelectedValue == ElementToolScope.ActiveView, "Alcance inicial vista activa");
        Check(!Named<Expander>(window, "ConditionsExpander").IsExpanded, "Cambio simple muestra condiciones plegadas");
        Check(Named<ComboBox>(window, "TargetTypeBox").Items.Cast<string>().SequenceEqual(new[] { "2.5mm" }), "Los tipos de destino pertenecen a la familia elegida");
        Check(Named<TextBlock>(window, "ChangeSummaryText").Text.Contains("CSRT_HabitacionStandar"), "El resumen muestra el reemplazo sin abrir condiciones");
        Click(content, "Revisar cambios →");
        Check(service.ChangePreviewCalls == 1 && apply.IsEnabled && grid.Items.Count == 2, "Vista previa habilita aplicar");
        Check(service.LastConfiguration!.Rules[0].SourceFamily == "CSRT_Habitaciongeneral" &&
            service.LastConfiguration.Rules[0].TargetType == "2.5mm", "El editor entrega origen y destino correctos");
        Render(content, Path.Combine(output, "cambiar-previa.png"), 1184, 750);
        Render(content, Path.Combine(output, "cambiar-previa-minimo.png"), 864, 570);
        Click(content, "Desmarcar todos");
        Check(grid.Items.Cast<ElementOperationRow>().All(row => !row.Selected), "Desmarcar cambios");
        Click(content, "Marcar cambios");
        Check(grid.Items.Cast<ElementOperationRow>().Count(row => row.Selected) == 1, "Solo se marcan cambios aplicables");
        scope.SelectedValue = ElementToolScope.Selection;
        Check(!apply.IsEnabled && grid.Items.Count == 0, "Cambio de alcance invalida vista previa");
        Click(content, "Revisar cambios →");
        Check(apply.IsEnabled, "Vista previa se regenera");
        Named<TabControl>(window, "Tabs").SelectedIndex = 0;
        Render(content, Path.Combine(output, "cambiar-condiciones.png"), 1184, 750);
        Named<Expander>(window, "ConditionsExpander").IsExpanded = true;
        Named<TextBox>(window, "IncludeBox").Text = "baño;accesible";
        Check(!apply.IsEnabled && grid.Items.Count == 0, "Editar inclusiones invalida vista previa");
        Click(content, "Revisar cambios →");
        Check(service.LastConfiguration!.Rules[0].IncludeText == "baño;accesible", "Se guardan las condiciones editadas");
        Render(content, Path.Combine(output, "cambiar-condiciones-abiertas.png"), 1184, 750);
        Named<CheckBox>(window, "MatchAllBox").IsChecked = true;
        Check(!apply.IsEnabled, "Cambiar operador Y/O invalida vista previa");
        Click(content, "Revisar cambios →");
        Named<TextBox>(window, "ExcludeBox").Text = "depósito";
        Check(!apply.IsEnabled, "Editar exclusiones invalida vista previa");
        Click(content, "Revisar cambios →");
        Named<ComboBox>(window, "TargetFamilyBox").Text = "Otra familia";
        Check(!apply.IsEnabled, "Editar destino invalida vista previa");
        Click(content, "Revisar cambios →");
        Check(service.LastConfiguration!.Rules[0].TargetFamily == "Otra familia", "Se lee el texto de combo editable");
        service.ReturnNoChanges = true;
        Click(content, "Revisar cambios →");
        Check(!apply.IsEnabled && Named<TextBlock>(window, "StatusText").Text.Contains("La familia o el tipo actual no coincide"), "Cero cambios explica la causa y deshabilita aplicar");
        window.Close();
    }

    private static void CheckCleanup(string output)
    {
        var service = new ElementToolsService();
        var window = new RoomTagCleanupWindow(service);
        var content = (FrameworkElement)window.Content;
        Render(content, Path.Combine(output, "limpiar-inicial.png"), 1064, 640);
        var apply = Named<Button>(window, "ApplyButton");
        var grid = Named<DataGrid>(window, "PreviewGrid");
        Check(!apply.IsEnabled && service.CleanupPreviewCalls == 0, "No borrado automático al abrir");
        Click(content, "Analizar etiquetas");
        Check(service.CleanupPreviewCalls == 1 && apply.IsEnabled && grid.Items.Count == 3, "Vista previa de limpieza");
        Render(content, Path.Combine(output, "limpiar-previa.png"), 1064, 640);
        Render(content, Path.Combine(output, "limpiar-previa-minimo.png"), 864, 510);
        Click(content, "Desmarcar todas");
        Check(grid.Items.Cast<ElementOperationRow>().All(row => !row.Selected), "Desmarcar etiquetas detectadas");
        Click(content, "Marcar detectadas");
        Check(grid.Items.Cast<ElementOperationRow>().Count(row => row.Selected) == 1, "Solo se marcan etiquetas eliminables");
        var option = Find<CheckBox>(content, item => item.Content?.ToString()?.IndexOf("Contiene", StringComparison.OrdinalIgnoreCase) >= 0);
        Check(option != null, "Existe opción contiene interrogantes");
        option!.IsChecked = true;
        Check(!apply.IsEnabled && grid.Items.Count == 0, "Cambiar criterio de limpieza invalida vista previa");
        window.Close();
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
        Console.WriteLine("PASS " + message);
    }
    private static T Named<T>(Window window, string name) where T : class
        => window.FindName(name) as T ?? throw new InvalidOperationException("No existe control " + name);
    private static void Click(DependencyObject root, string label)
    {
        var button = Find<Button>(root, item => item.Content?.ToString() == label)
            ?? throw new InvalidOperationException("No existe botón " + label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Render);
    }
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
