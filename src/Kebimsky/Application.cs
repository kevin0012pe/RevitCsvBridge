using Nice3point.Revit.Toolkit.External;
using Kebimsky.Commands;
using Autodesk.Revit.UI;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;

namespace Kebimsky;

/// <summary>
///     Provides the Revit application entry point.
/// </summary>
[UsedImplicitly]
public class Application : ExternalApplication
{
    /// <inheritdoc />
    public override void OnStartup()
    {
        Diagnostics.Write("Inicio del complemento");
        try
        {
            CreateRibbon();
            ElementToolsController.Initialize(Application);
            Diagnostics.Write("Cinta registrada");
        }
        catch (Exception error)
        {
            Diagnostics.Write("Error al registrar la cinta", error);
            throw;
        }
    }

    public override void OnShutdown()
    {
        ElementToolsController.Shutdown(Application);
    }

    private void CreateRibbon()
    {
        const string tabName = "Kebimsky";
        const string panelName = "Intercambio de datos";
        try { Application.CreateRibbonTab(tabName); }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Reuse an existing tab when another application has already created it.
        }
        var panel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == panelName)
            ?? Application.CreateRibbonPanel(tabName, panelName);
        var commandName = typeof(StartupCommand).FullName!;
        if (!panel.GetItems().Any(item => item.Name == commandName))
        {
            var data = new PushButtonData(commandName, "Parámetros\nCSV", typeof(Application).Assembly.Location, commandName);
            var button = (PushButton)panel.AddItem(data);
            button.ToolTip = "Exportar e importar parámetros mediante CSV y configuraciones JSON.";
            button.Image = new BitmapImage(new Uri("pack://application:,,,/Kebimsky;component/Resources/Icons/RibbonIcon16.png", UriKind.Absolute));
            button.LargeImage = new BitmapImage(new Uri("pack://application:,,,/Kebimsky;component/Resources/Icons/RibbonIcon32.png", UriKind.Absolute));
        }

        var elementsPanel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == "Elementos")
            ?? Application.CreateRibbonPanel(tabName, "Elementos");
        AddElementButton<SelectElementsCommand>(elementsPanel, "Seleccionar\nelementos",
            "Seleccionar por alcance, categoría y parámetros. Combina grupos y aplica la selección nativa de Revit.",
            false, SelectionIcon());
        AddElementButton<ChangeElementTypeCommand>(elementsPanel, "Cambiar\nfamilia / tipo",
            "Cambiar familias y tipos por reglas, revisar la vista previa e importar o exportar configuraciones JSON.", false);
        AddElementButton<CleanRoomTagsCommand>(elementsPanel, "Limpiar\netiquetas",
            "Detectar y revisar etiquetas de cualquier categoría con interrogantes o referencias huérfanas en la vista activa.", true);
        var sheetsPanel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == "Planos")
            ?? Application.CreateRibbonPanel(tabName, "Planos");
        AddElementButton<Kebimsky.TitleBlocks.Commands.ChangeTitleBlockCommand>(sheetsPanel, "Cambiar\nmembrete",
            "Cambiar el membrete conservando las casillas Sí/No de Conjunto y Datos, con respaldo y verificación.", false);

        var roomsPanel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == "Habitaciones")
            ?? Application.CreateRibbonPanel(tabName, "Habitaciones");
        AddElementButton<CreateFloorsFromRoomsCommand>(roomsPanel, "Pisos desde\nrooms",
            "Crear pisos no estructurales, a desfase 0, en los rooms del nivel de la planta activa según un CSV.",
            false, FloorIcon());
        AddElementButton<CreateCeilingsFromRoomsCommand>(roomsPanel, "Cielo raso\ndesde rooms",
            "Crear falso cielo raso por la cara interior del muro, a la altura del CSV, en los rooms del nivel de la planta activa.",
            false, CeilingIcon());
    }

    private static void AddElementButton<T>(RibbonPanel panel, string text, string description, bool cleanup, DrawingImage? icon = null)
        where T : IExternalCommand
    {
        var name = typeof(T).FullName!;
        if (panel.GetItems().Any(item => item.Name == name)) return;
        var button = (PushButton)panel.AddItem(new PushButtonData(name, text, typeof(Application).Assembly.Location, name));
        button.ToolTip = description;
        button.Image = button.LargeImage = icon ?? ElementIcon(cleanup);
    }

    private static DrawingImage SelectionIcon()
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 108, 154)),
                null, new Rect(1, 1, 30, 30), 6, 6);
            var pen = new Pen(Brushes.White, 1.8) { DashStyle = DashStyles.Dash };
            context.DrawRoundedRectangle(null, pen, new Rect(6, 6, 18, 17), 2, 2);
            context.DrawGeometry(Brushes.White, null, Geometry.Parse("M 13,12 L 27,22 L 21,22 L 23,27 L 20,28 L 17,23 L 13,27 Z"));
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private static DrawingImage ElementIcon(bool cleanup)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            var accent = cleanup ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(165, 62, 54)) : new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 108, 154));
            context.DrawRoundedRectangle(accent, null, new Rect(1, 1, 30, 30), 6, 6);
            var pen = new Pen(Brushes.White, 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (cleanup)
            {
                context.DrawGeometry(null, pen, Geometry.Parse("M 10,11 C 10,5 22,5 22,11 C 22,15 16,15 16,20"));
                context.DrawEllipse(Brushes.White, null, new System.Windows.Point(16, 25), 1.5, 1.5);
            }
            else
            {
                context.DrawGeometry(null, pen, Geometry.Parse("M 7,11 L 25,11 M 20,6 L 25,11 L 20,16 M 25,22 L 7,22 M 12,17 L 7,22 L 12,27"));
            }
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private static DrawingImage FloorIcon()
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 108, 154)),
                null, new Rect(1, 1, 30, 30), 6, 6);
            var pen = new Pen(Brushes.White, 1.6);
            context.DrawRectangle(null, pen, new Rect(7, 9, 18, 13));
            context.DrawLine(pen, new System.Windows.Point(7, 15), new System.Windows.Point(25, 15));
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private static DrawingImage CeilingIcon()
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRoundedRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(23, 108, 154)),
                null, new Rect(1, 1, 30, 30), 6, 6);
            var pen = new Pen(Brushes.White, 1.8);
            context.DrawLine(pen, new System.Windows.Point(7, 10), new System.Windows.Point(25, 10));
            context.DrawLine(pen, new System.Windows.Point(10, 10), new System.Windows.Point(10, 16));
            context.DrawLine(pen, new System.Windows.Point(22, 10), new System.Windows.Point(22, 16));
            context.DrawRectangle(null, pen, new Rect(8, 16, 16, 6));
        }
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
