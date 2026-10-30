using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace RevitCsvBridge;

/// <summary>Diagnostics available before the view model can be constructed.</summary>
internal static class Diagnostics
{
    internal static void Write(string stage, Exception? error = null)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitCsvBridge", "Logs");
            Directory.CreateDirectory(folder);
            var assembly = typeof(Diagnostics).Assembly;
            var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            var entry = DateTimeOffset.Now.ToString("O") + " | " + stage + " | " + version +
                " | " + assembly.Location + Environment.NewLine;
            if (error != null) entry += error + Environment.NewLine;
            File.AppendAllText(Path.Combine(folder, "startup-" + DateTime.Now.ToString("yyyyMMdd") + ".log"), entry, new UTF8Encoding(false));
        }
        catch (Exception)
        {
            // A logging failure must not replace the original Revit exception.
        }
    }
}
