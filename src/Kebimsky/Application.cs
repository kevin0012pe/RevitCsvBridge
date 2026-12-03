using Nice3point.Revit.Toolkit.External;
using Kebimsky.Commands;
using Autodesk.Revit.UI;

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
            CsvToolWindow.Initialize(Application);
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
        CsvToolWindow.Shutdown(Application);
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
            button.Image = RibbonIcons.Get("Csv", large: false);
            button.LargeImage = RibbonIcons.Get("Csv");
        }

        var elementsPanel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == "Elementos")
            ?? Application.CreateRibbonPanel(tabName, "Elementos");
        AddElementButton<SelectElementsCommand>(elementsPanel, "Seleccionar\nelementos",
            "Seleccionar por alcance, categoría y parámetros. Combina grupos y aplica la selección nativa de Revit.",
            "Select");
        AddElementButton<ChangeElementTypeCommand>(elementsPanel, "Cambiar\nfamilia / tipo",
            "Cambiar familias y tipos por reglas, revisar la vista previa e importar o exportar configuraciones JSON.", "ChangeType");
        AddElementButton<CleanRoomTagsCommand>(elementsPanel, "Limpiar\netiquetas",
            "Detectar y revisar etiquetas de cualquier categoría con interrogantes o referencias huérfanas en la vista activa.", "CleanTags");
        AddElementButton<MoveElementsCommand>(elementsPanel, "Mover\nelementos",
            "Mover la selección una distancia fija en la vista activa (planta, sección o alzado): izquierda/derecha y arriba/abajo, con desplazamientos guardados.",
            "Move");
        var sheetsPanel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == "Planos")
            ?? Application.CreateRibbonPanel(tabName, "Planos");
        AddElementButton<Kebimsky.TitleBlocks.Commands.ChangeTitleBlockCommand>(sheetsPanel, "Cambiar\nmembrete",
            "Cambiar el membrete conservando las casillas Sí/No de Conjunto y Datos, con respaldo y verificación.", "TitleBlock");
    }

    private static void AddElementButton<T>(RibbonPanel panel, string text, string description, string icon)
        where T : IExternalCommand
    {
        var name = typeof(T).FullName!;
        if (panel.GetItems().Any(item => item.Name == name)) return;
        var button = (PushButton)panel.AddItem(new PushButtonData(name, text, typeof(Application).Assembly.Location, name));
        button.ToolTip = description;
        button.Image = RibbonIcons.Get(icon, large: false);
        button.LargeImage = RibbonIcons.Get(icon);
    }
}
