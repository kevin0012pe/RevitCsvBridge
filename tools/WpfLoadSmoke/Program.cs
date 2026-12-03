using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using System.Windows;
using RevitCsvBridge.Core;

internal static class Program
{
    private static readonly (string TypeName, string Path, string? ControlName)[] Windows =
    {
        ("Kebimsky.Views.TypeChangeWindow", "views/typechangewindow.xaml", "CategoryBox"),
        ("Kebimsky.Views.RoomTagCleanupWindow", "views/roomtagcleanupwindow.xaml", "PreviewGrid"),
        ("Kebimsky.Views.MoveElementsWindow", "views/moveelementswindow.xaml", "PresetList"),
        ("Kebimsky.Views.RevitCsvBridgeView", "views/revitcsvbridgeview.xaml", null),
        ("Kebimsky.Views.ExportPreviewWindow", "views/exportpreviewwindow.xaml", "PreviewGrid"),
        ("Kebimsky.Views.ElementSelectorView", "views/elementselectorview.xaml", "GroupName"),
        ("Kebimsky.TitleBlocks.Views.TargetPickerWindow", "titleblocks/views/targetpickerwindow.xaml", "SearchBox")
    };

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Uso: WpfLoadSmoke <directorio de Kebimsky.dll> <directorio de API de Revit>");
            return 1;
        }
        var package = Path.GetFullPath(args[0]);
        var revit = Path.GetFullPath(args[1]);
        var assemblyPath = Path.Combine(package, "Kebimsky.dll");
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var assemblyA = new PluginContext("startup", package, revit).LoadFromAssemblyPath(assemblyPath);
        // Prime the URI cache at startup, as the ribbon does before a user opens any window.
        using var icon = Application.GetResourceStream(new Uri("pack://application:,,,/Kebimsky;component/Resources/Icons/RibbonIcon16.png")).Stream;
        var assemblyB = new PluginContext("command", package, revit).LoadFromAssemblyPath(assemblyPath);
        var failures = 0;
        foreach (var info in Windows)
        {
            var uri = new Uri("pack://application:,,,/Kebimsky;component/" + info.Path);
            using var baml = Application.GetResourceStream(uri).Stream;
            var streamInfo = baml.GetType().GetInterfaces().FirstOrDefault(type => type.Name == "IStreamInfo");
            var source = (Assembly?)streamInfo?.GetProperty("Assembly")?.GetValue(baml);
            if (source != assemblyA && source != assemblyB)
                throw new InvalidOperationException("La prueba no logró reproducir la resolución de recursos de WPF.");
            var target = source == assemblyA ? assemblyB : assemblyA;
            try
            {
                var type = target.GetType(info.TypeName, throwOnError: true)!;
                object? argument = info.TypeName switch
                {
                    "Kebimsky.Views.TypeChangeWindow" => new Session(),
                    "Kebimsky.Views.RoomTagCleanupWindow" => new CleanupSession(),
                    "Kebimsky.Views.MoveElementsWindow" => new MoveSession(),
                    "Kebimsky.Views.ElementSelectorView" => CreateSelectorViewModel(target),
                    _ => null
                };
                var window = (Window)type.GetConstructors().Single().Invoke(new[] { argument });
                if (window.Content is not FrameworkElement ||
                    (info.ControlName != null && window.FindName(info.ControlName) is null))
                    throw new InvalidOperationException("No se montó la interfaz de la ventana.");
                if (info.TypeName is "Kebimsky.Views.RevitCsvBridgeView" or "Kebimsky.Views.ElementSelectorView")
                {
                    foreach (string editor in new[] { "GroupEditor", "ConditionEditor" })
                    {
                        var editorType = target.GetType("Kebimsky.ViewModels." + editor, throwOnError: true)!;
                        if (window.Resources[new DataTemplateKey(editorType)] is not DataTemplate)
                            throw new InvalidOperationException("Falta la plantilla del contexto local para " + editor);
                    }
                }
                window.Close();
                Console.WriteLine($"PASS {info.TypeName} (recurso global: {ContextName(source)}, ventana: {ContextName(target)})");
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine($"{info.TypeName}: {error.GetBaseException()}");
            }
        }
        application.Shutdown();
        return failures > 0 ? 1 : 0;
    }

    private static string ContextName(Assembly? assembly) => assembly == null ? "-" : AssemblyLoadContext.GetLoadContext(assembly)?.Name ?? "?";

    private static object CreateSelectorViewModel(Assembly target)
    {
        var service = target.GetType("Kebimsky.ViewModels.IElementSelectorService", throwOnError: true)!;
        var viewModel = target.GetType("Kebimsky.ViewModels.ElementSelectorViewModel", throwOnError: true)!;
        // Instantiate the stub in the same context as the interface and its return types.
        using var context = AssemblyLoadContext.EnterContextualReflection(target);
        var stub = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SelectorWpfSmokeStub"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Smoke").DefineType("SelectorServiceStub", TypeAttributes.Public | TypeAttributes.Sealed);
        stub.AddInterfaceImplementation(service);

        foreach (var method in service.GetMethods())
        {
            var implementation = stub.DefineMethod(method.Name, MethodAttributes.Public | MethodAttributes.Virtual,
                method.ReturnType, method.GetParameters().Select(parameter => parameter.ParameterType).ToArray());
            var code = implementation.GetILGenerator();
            if (method.Name == "get_ActiveViewName")
                code.Emit(OpCodes.Ldstr, "Vista de prueba");
            else if (method.ReturnType == typeof(int))
                code.Emit(OpCodes.Ldc_I4_0);
            else if (method.ReturnType.IsGenericType)
            {
                code.Emit(OpCodes.Ldc_I4_0);
                code.Emit(OpCodes.Newarr, method.ReturnType.GenericTypeArguments.Single());
            }
            else if (method.ReturnType != typeof(void))
                code.Emit(OpCodes.Ldnull);
            code.Emit(OpCodes.Ret);
            stub.DefineMethodOverride(implementation, method);
        }

        return Activator.CreateInstance(viewModel, Activator.CreateInstance(stub.CreateType()!))!;
    }

    private sealed class PluginContext : AssemblyLoadContext
    {
        private readonly string _package;
        private readonly string _revit;
        public PluginContext(string name, string package, string revit) : base(name)
        {
            _package = package;
            _revit = revit;
        }
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == "RevitCsvBridge.Core") return typeof(ITypeChangeSession).Assembly;
            if (name.Name is "RevitAPI" or "RevitAPIUI")
                return Default.LoadFromAssemblyPath(Path.Combine(_revit, name.Name + ".dll"));
            string path = Path.Combine(_package, name.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }

    private sealed class Session : ITypeChangeSession
    {
        public string DocumentTitle => "Prueba";
        public bool IsAvailable => true;
        public event EventHandler ContextChanged { add { } remove { } }
        public event EventHandler PreviewInvalidated { add { } remove { } }
        public Task<List<ElementTypeChoice>> GetTypesAsync() => Task.FromResult(new List<ElementTypeChoice>());
        public Task<List<TypeChangeViewChoice>> GetViewsAsync() => Task.FromResult(new List<TypeChangeViewChoice>());
        public Task<List<ElementOperationRow>> PreviewAsync(TypeChangeConfiguration configuration) => throw new NotSupportedException();
        public Task<int> ApplyAsync(TypeChangeConfiguration configuration, IList<ElementOperationRow> rows) => throw new NotSupportedException();
        public Task<ElementTypeChoice> PickTypeAsync() => throw new NotSupportedException();
        public Task LocateAsync(string uniqueId) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class MoveSession : IMoveSession
    {
        public string DocumentTitle => "Prueba";
        public bool IsAvailable => true;
        public event EventHandler ContextChanged { add { } remove { } }
        public Task<MoveResult> MoveAsync(double horizontalMeters, double verticalMeters) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class CleanupSession : ITagCleanupSession
    {
        public string DocumentTitle => "Prueba";
        public bool IsAvailable => true;
        public event EventHandler ContextChanged { add { } remove { } }
        public event EventHandler PreviewInvalidated { add { } remove { } }
        public Task<List<ElementTypeChoice>> GetTypesAsync() => Task.FromResult(new List<ElementTypeChoice>());
        public Task<List<TagCleanupRow>> PreviewAsync(CleanupRuleConfiguration configuration) => throw new NotSupportedException();
        public Task<int> ApplyAsync(CleanupRuleConfiguration configuration, IList<TagCleanupRow> rows) => throw new NotSupportedException();
        public Task LocateAsync(string uniqueId) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
