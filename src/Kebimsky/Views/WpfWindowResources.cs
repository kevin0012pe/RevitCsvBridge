using System;
using System.Windows;
#if NET8_0_OR_GREATER
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Runtime.Loader;
using System.Windows.Markup;
#endif

namespace Kebimsky.Views;

internal static class WpfWindowResources
{
    internal static void Initialize(Window window, Action initializeComponent, string xamlPath)
    {
#if NET8_0_OR_GREATER
        var assembly = window.GetType().Assembly;
        var name = assembly.GetName().Name!;
        if (AppDomain.CurrentDomain.GetAssemblies().Any(candidate =>
                !ReferenceEquals(candidate, assembly) &&
                string.Equals(candidate.GetName().Name, name, StringComparison.OrdinalIgnoreCase)) &&
            DirectBaml.StreamConstructor is { } wrap && DirectBaml.Load is { } load)
        {
            // WPF pack URIs do not distinguish different load contexts for the same assembly.
            // Keep the original WPF markup loader, but pass it the stream from the window's own assembly.
            var resources = new ResourceManager(name + ".g", assembly);
            using var stream = resources.GetStream(Path.ChangeExtension(xamlPath, ".baml"), CultureInfo.InvariantCulture)
                ?? throw new InvalidOperationException("No se encontró el diseño de la ventana: " + xamlPath);
            var baseUri = new Uri($"pack://application:,,,/{name};component/{xamlPath}");
            using var context = AssemblyLoadContext.EnterContextualReflection(assembly);
            using var baml = (Stream)wrap.Invoke(new object[] { stream, assembly });
            load(baml, new ParserContext { BaseUri = baseUri }, window, false);
            return;
        }
#endif
        initializeComponent();
    }

#if NET8_0_OR_GREATER
    private static class DirectBaml
    {
        // Application.LoadComponent is the only public WPF entry point for loading BAML
        // into an existing window, and it resolves the assembly from the URI. Its internal
        // loader supports an assembly-bound stream and preserves generated event handlers.
        internal static readonly ConstructorInfo? StreamConstructor = typeof(XamlReader).Assembly
            .GetType("MS.Internal.AppModel.BamlStream")?
            .GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new[] { typeof(Stream), typeof(Assembly) }, null);

        internal static readonly Func<Stream, ParserContext, object, bool, object>? Load = typeof(XamlReader)
            .GetMethod("LoadBaml", BindingFlags.Static | BindingFlags.NonPublic,
                null, new[] { typeof(Stream), typeof(ParserContext), typeof(object), typeof(bool) }, null)?
            .CreateDelegate<Func<Stream, ParserContext, object, bool, object>>();
    }
#endif
}
