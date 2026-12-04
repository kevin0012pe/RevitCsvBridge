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
    private readonly List<(PushButton Button, string Icon)> _buttons = new();

    /// <inheritdoc />
    public override void OnStartup()
    {
        Diagnostics.Write("Inicio del complemento");
        try
        {
            CreateRibbon();
#if !REVIT2023
            // Revit 2024+ can switch between a light and a dark ribbon while it runs.
            Application.ThemeChanged += (_, _) => ApplyIcons();
#endif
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
            _buttons.Add((button, "Csv"));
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
        ApplyIcons();
    }

    private void ApplyIcons()
    {
#if REVIT2023
        const bool dark = false;
#else
        bool dark = UIThemeManager.CurrentTheme == UITheme.Dark;
#endif
        foreach (var (button, icon) in _buttons)
        {
            button.Image = RibbonIcons.Get(icon, large: false, dark: dark);
            button.LargeImage = RibbonIcons.Get(icon, dark: dark);
        }
    }

    private void AddElementButton<T>(RibbonPanel panel, string text, string description, string icon)
        where T : IExternalCommand
    {
        var name = typeof(T).FullName!;
        if (panel.GetItems().Any(item => item.Name == name)) return;
        var button = (PushButton)panel.AddItem(new PushButtonData(name, text, typeof(Application).Assembly.Location, name));
        button.ToolTip = description;
        _buttons.Add((button, icon));
    }
}
