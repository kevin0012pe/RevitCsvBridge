using Nice3point.Revit.Toolkit.External;
using RevitCsvBridge.Commands;
using Autodesk.Revit.UI;
using System.Windows.Media.Imaging;

namespace RevitCsvBridge;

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
            Diagnostics.Write("Cinta registrada");
        }
        catch (Exception error)
        {
            Diagnostics.Write("Error al registrar la cinta", error);
            throw;
        }
    }

    private void CreateRibbon()
    {
        const string tabName = "Revit CSV";
        const string panelName = "Intercambio de datos";
        try { Application.CreateRibbonTab(tabName); }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            // Reuse an existing tab when another application has already created it.
        }
        var panel = Application.GetRibbonPanels(tabName).FirstOrDefault(item => item.Name == panelName)
            ?? Application.CreateRibbonPanel(tabName, panelName);
        var commandName = typeof(StartupCommand).FullName!;
        if (panel.GetItems().Any(item => item.Name == commandName)) return;
        var data = new PushButtonData(commandName, "Parámetros\nCSV", typeof(Application).Assembly.Location, commandName);
        var button = (PushButton)panel.AddItem(data);
        button.ToolTip = "Exportar e importar parámetros mediante CSV y configuraciones JSON.";
        button.Image = new BitmapImage(new Uri("pack://application:,,,/RevitCsvBridge;component/Resources/Icons/RibbonIcon16.png", UriKind.Absolute));
        button.LargeImage = new BitmapImage(new Uri("pack://application:,,,/RevitCsvBridge;component/Resources/Icons/RibbonIcon32.png", UriKind.Absolute));
    }
}
