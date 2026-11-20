using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using WixSharp;
using WixSharp.CommonTasks;
using WixSharp.Controls;
using IoFile = System.IO.File;
using WixFile = WixSharp.File;

namespace Kebimsky.Installer;

internal static class Program
{
    // Keep this identity for every single-user release for Revit 2023.
    internal static readonly Guid UpgradeCode = new("8AB449E1-4419-4E66-9E35-CC586C404709");
    private static readonly Guid CombinedUpgradeCode = new("6E7EBE17-9CAF-4C9D-B8D0-66CB061518EE");
    private static readonly Guid LegacySuiteUpgradeCode = new("A09D5595-B2E4-4BE1-ABBE-5EC32C2DDD2B");
    private static Guid GetUpgradeCode(int revitVersion) => revitVersion switch
    {
        2023 => UpgradeCode,
        2025 => new Guid("4B041202-B4A0-46C0-9D7D-0B799FBB1305"),
        2027 => new Guid("A3259033-83D9-4E33-8841-2E38D39933C7"),
        _ => throw new InvalidDataException("Versión de Revit no admitida.")
    };
    internal const string ManifestFileId = "KebimskyManifest";
    private static readonly Regex ReleasePattern = new(@"^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$", RegexOptions.CultureInvariant);

    public static int Main(string[] args)
    {
        string? temporaryStaging = null;
        try
        {
            var options = Options.Parse(args);
            var package = Package.Read(options.PackageDirectory);
            var packages = new List<Package> { package };
            if (options.Revit2025PackageDirectory != null)
            {
                var revit2025 = Package.Read(options.Revit2025PackageDirectory);
                if (package.RevitVersion != 2023 || revit2025.RevitVersion != 2025 || package.Version != revit2025.Version)
                    throw new InvalidDataException("El MSI combinado requiere paquetes de la misma versión de Kebimsky para Revit 2023 y 2025.");
                packages.Add(revit2025);
            }

            var combined = packages.Count == 2;
            var upgradeCode = combined ? CombinedUpgradeCode : GetUpgradeCode(package.RevitVersion);
            if (IoFile.Exists(options.OutputFile))
                throw new IOException("El MSI de destino ya existe. Use otra versión o una ruta nueva.");

            Directory.CreateDirectory(Path.GetDirectoryName(options.OutputFile)!);
            var staging = Path.Combine(AppContext.BaseDirectory, "staging", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            if (combined) temporaryStaging = staging;
            // Resolve only the pinned, local .NET tool manifest copied next to this authoring application.
            Environment.CurrentDirectory = AppContext.BaseDirectory;
            WixExtension.UI.PreferredVersion = "4.0.6";

            var targetFiles = new Dictionary<string, string>(StringComparer.Ordinal);
            var yearDirectories = packages.Select(item => CreateYearDirectory(item, targetFiles, staging, combined)).ToArray();
            var root = combined
                ? new Dir(new Id("RevitAddins"), @"%AppDataFolder%\Autodesk\Revit\Addins", yearDirectories)
                : yearDirectories[0];
            var years = combined ? "2023 y 2025" : package.RevitVersion.ToString();
            var project = new Project($"Kebimsky Tools para Revit {years}",
                root,
                new Property("MSIRESTARTMANAGERCONTROL", "DisableShutdown"),
                new Property("WIXUI_EXITDIALOGOPTIONALTEXT", $"El complemento se cargará al abrir Revit {years}. Guarde su trabajo y reinicie Revit manualmente cuando esté listo."),
                new Property("ARPCOMMENTS", "Instalación para el usuario actual. Cierre Revit antes de actualizar, reparar o desinstalar."))
            {
                GUID = upgradeCode,
                UpgradeCode = upgradeCode,
                Version = options.MsiVersion,
                Scope = InstallScope.perUser,
                Platform = Platform.x64,
                Language = "es-ES",
                UI = WUI.WixUI_FeatureTree,
                RebootSupressing = RebootSupressing.ReallySuppress,
                MajorUpgrade = new MajorUpgrade
                {
                    Schedule = UpgradeSchedule.afterInstallInitialize,
                    DowngradeErrorMessage = "Ya hay una versión más reciente de Kebimsky Tools instalada para este usuario.",
                    AllowDowngrades = false,
                    AllowSameVersionUpgrades = false,
                    IgnoreRemoveFailure = false
                },
                OutDir = Path.GetDirectoryName(options.OutputFile),
                OutFileName = Path.GetFileNameWithoutExtension(options.OutputFile),
                PreserveTempFiles = !combined,
                ControlPanelInfo = { Manufacturer = "Kebimsky Tools" }
            };

            // Keep native Windows Installer dialogs and omit the default WiX sample license.
            project.RemoveDialogsBetween(NativeDialogs.WelcomeDlg, NativeDialogs.CustomizeDlg);
            project.WixSourceGenerated += document =>
            {
                var packageNode = document.Descendants().Single(element => element.Name.LocalName == "Package");
                ConfigureComponents(packageNode, targetFiles, options.MsiVersion, packages.Select(item => item.RevitVersion).ToArray(), upgradeCode);
                if (combined) ConfigureCombinedUpgrade(packageNode, options.MsiVersion);
            };
            var built = project.BuildMsi();
            if (!IoFile.Exists(built) || !Path.GetFullPath(built).Equals(options.OutputFile, StringComparison.OrdinalIgnoreCase))
                throw new IOException("WiX no generó el MSI solicitado.");
            Console.WriteLine($"MSI SingleUser: {built}");
            Console.WriteLine($"Versión del paquete: {package.Version}; versión MSI: {options.MsiVersion}");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("No se pudo crear el MSI: " + error);
            return 1;
        }
        finally
        {
            if (temporaryStaging != null)
            {
                try { Directory.Delete(temporaryStaging, recursive: true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("No se pudo limpiar la carpeta temporal del MSI: " + error.Message);
                }
            }
        }
    }

    private static string ManifestId(int year, bool combined) => combined ? ManifestFileId + year : ManifestFileId;

    private static Dir CreateYearDirectory(Package package, Dictionary<string, string> targets, string staging, bool combined)
    {
        var year = package.RevitVersion;
        var scope = combined ? $"Revit{year}/" : "";
        var target = scope + $"Kebimsky/{package.Version}";
        var payload = package.Files.Select(file => (WixEntity)CreateFile(file.Path, $"{target}/{file.Name}", targets, staging)).ToList();
        var documents = package.Documentation.Select(file => new ContentFile(file, $"Documentation/{Path.GetFileName(file)}")).ToList();
        documents.AddRange(Directory.EnumerateFiles(package.LicensesDirectory, "*", SearchOption.AllDirectories)
            .Select(file => new ContentFile(file, "Documentation/licenses/" + Path.GetRelativePath(package.LicensesDirectory, file).Replace('\\', '/'))));
        payload.AddRange(CreateContentDirectories(documents, target, targets, staging));

        var manifestId = ManifestId(year, combined);
        var manifestPath = Path.Combine(staging, manifestId + ".addin");
        package.Manifest.Root!.Element("AddIn")!.Element("Assembly")!.Value = $"Kebimsky/{package.Version}/Kebimsky.dll";
        using (var writer = XmlWriter.Create(manifestPath, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            package.Manifest.Save(writer);
        targets.Add(manifestId, scope + "Kebimsky.addin");
        var suffix = combined ? year.ToString() : "";
        return new Dir(new Id($"Revit{year}Addins"), combined ? year.ToString() : $@"%AppDataFolder%\Autodesk\Revit\Addins\{year}",
            new WixFile(new Id(manifestId), manifestPath),
            new Dir(new Id("ProductDirectory" + suffix), "Kebimsky",
                new Dir(new Id("PayloadVersionDirectory" + suffix), package.Version, payload.ToArray())));
    }

    private static WixFile CreateFile(string source, string relativeTarget, Dictionary<string, string> targets, string staging)
    {
        var id = "File_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relativeTarget)))[..24];
        targets.Add(id, relativeTarget);
        // Native cabinet creation still encounters MAX_PATH for deeply nested license filenames.
        // Use compact build-only sources; ConfigureComponents restores the real installed filename.
        var staged = Path.Combine(staging, id + Path.GetExtension(source));
        IoFile.Copy(source, staged, true);
        return new WixFile(new Id(id), staged);
    }

    private static IEnumerable<WixEntity> CreateContentDirectories(IReadOnlyList<ContentFile> content, string parentTarget,
        Dictionary<string, string> targets, string staging)
    {
        foreach (var file in content.Where(file => !file.Target.Contains('/')))
            yield return CreateFile(file.Source, parentTarget + "/" + file.Target, targets, staging);
        foreach (var directory in content.Where(file => file.Target.Contains('/')).GroupBy(file => file.Target.Split('/')[0]))
        {
            var relativeTarget = parentTarget + "/" + directory.Key;
            var id = "Directory_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relativeTarget)))[..24];
            var nested = directory.Select(file => file with { Target = file.Target[(directory.Key.Length + 1)..] }).ToArray();
            yield return new Dir(new Id(id), directory.Key, CreateContentDirectories(nested, relativeTarget, targets, staging).ToArray());
        }
    }

    private static void ConfigureComponents(XElement package, IReadOnlyDictionary<string, string> targetFiles, Version msiVersion,
        int[] years, Guid upgradeCode)
    {
        var ns = package.Name.Namespace;
        var combined = years.Length == 2;
        var yearRoots = years.ToDictionary(
            year => package.Descendants(ns + "Directory").Single(element => (string?)element.Attribute("Id") == $"Revit{year}Addins"),
            year => year);
        var sharedDirectories = yearRoots.Keys.SelectMany(directory => directory.AncestorsAndSelf()).ToHashSet();
        foreach (var component in package.Descendants(ns + "Component").ToArray())
        {
            var file = component.Elements(ns + "File").SingleOrDefault();
            if (file == null && sharedDirectories.Contains(component.Parent!))
            {
                var componentId = component.Attribute("Id")!.Value;
                package.Descendants(ns + "ComponentRef").Where(element => (string?)element.Attribute("Id") == componentId).Remove();
                component.Remove();
                continue;
            }
            var year = yearRoots[component.Ancestors(ns + "Directory").First(yearRoots.ContainsKey)];
            var registryKey = combined
                ? $@"Software\Kebimsky\Installer\Combined\Revit{year}\Components"
                : year == 2023 ? @"Software\Kebimsky\Installer\Components" : $@"Software\Kebimsky\Installer\Revit{year}\Components";
            var id = file?.Attribute("Id")?.Value;
            var identity = id != null ? targetFiles[id] : "directory:" + component.Parent!.Attribute("Id")!.Value;
            component.SetAttributeValue("Guid", StableGuid(upgradeCode, "component:" + identity).ToString("B").ToUpperInvariant());
            file?.Attribute("KeyPath")?.Remove();
            file?.SetAttributeValue("Name", Path.GetFileName(identity));
            component.Elements(ns + "RegistryKey").Remove();
            component.Elements(ns + "RegistryValue").Remove();
            // A versioned manifest replaces an older manual (unversioned) registration on the first MSI install.
            if (id == ManifestId(year, combined) && file != null)
                file.SetAttributeValue("DefaultVersion", msiVersion + ".0");
            component.Add(new XElement(ns + "RegistryValue",
                new XAttribute("Root", "HKCU"),
                new XAttribute("Key", registryKey),
                new XAttribute("Name", component.Attribute("Id")!.Value),
                new XAttribute("Type", "integer"),
                new XAttribute("Value", "1"),
                new XAttribute("KeyPath", "yes")));
        }
        // Fail authoring if a later change accidentally introduces machine-wide destinations or executable actions.
        if (package.Descendants(ns + "CustomAction").Any(element => element.Attribute("ExeCommand") != null || element.Attribute("BinaryRef") != null))
            throw new InvalidDataException("El MSI no debe ejecutar acciones personalizadas.");
    }

    private static void ConfigureCombinedUpgrade(XElement package, Version version)
    {
        var ns = package.Name.Namespace;
        var feature = package.Elements(ns + "Feature").Single();
        feature.SetAttributeValue("Title", "Kebimsky para Revit 2023 y 2025");
        feature.SetAttributeValue("AllowAbsent", "no");
        feature.SetAttributeValue("AllowAdvertise", "no");

        package.Add(new XElement(ns + "Launch",
            new XAttribute("Condition", "NOT ALLUSERS"),
            new XAttribute("Message", "Este instalador es para el usuario actual.")));

        foreach (var year in new[] { 2023, 2025 })
        {
            package.Add(new XElement(ns + "Upgrade", new XAttribute("Id", GetUpgradeCode(year).ToString("B")),
                new XElement(ns + "UpgradeVersion",
                    new XAttribute("Minimum", "0.0.0"), new XAttribute("IncludeMinimum", "yes"),
                    new XAttribute("Maximum", version), new XAttribute("IncludeMaximum", "yes"),
                    new XAttribute("MigrateFeatures", "no"), new XAttribute("Property", $"KEBIMSKY{year}OLD")),
                new XElement(ns + "UpgradeVersion",
                    new XAttribute("Minimum", version), new XAttribute("IncludeMinimum", "no"),
                    new XAttribute("OnlyDetect", "yes"), new XAttribute("Property", $"KEBIMSKY{year}NEW"))));
            package.Add(new XElement(ns + "Launch",
                new XAttribute("Condition", $"Installed OR NOT KEBIMSKY{year}NEW"),
                new XAttribute("Message", $"Existe una versión más reciente de Kebimsky para Revit {year}.")));
        }

        // The older suite also owns Ocultar niveles vinculados. It must not be removed by this MSI.
        package.Add(new XElement(ns + "Upgrade", new XAttribute("Id", LegacySuiteUpgradeCode.ToString("B")),
            new XElement(ns + "UpgradeVersion",
                new XAttribute("Minimum", "0.0.0"), new XAttribute("IncludeMinimum", "yes"),
                new XAttribute("OnlyDetect", "yes"), new XAttribute("Property", "KEBIMSKYOLDSUITE"))));
        package.Add(new XElement(ns + "Launch",
            new XAttribute("Condition", "Installed OR NOT KEBIMSKYOLDSUITE"),
            new XAttribute("Message", "Está instalada la suite anterior de Kebimsky con Ocultar niveles vinculados. Este MSI no puede compartir sus manifiestos.")));
    }

    private static Guid StableGuid(Guid upgradeCode, string name)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(upgradeCode + ":" + name))[..16];
        return new Guid(bytes);
    }

    private sealed record ContentFile(string Source, string Target);

    private sealed record Options(string PackageDirectory, string OutputFile, Version MsiVersion, string? Revit2025PackageDirectory)
    {
        public static Options Parse(string[] args)
        {
            if (args.Length is not (6 or 8))
                throw new ArgumentException("Uso: --package <carpeta> --output <archivo.msi> --msi-version <mayor.menor.compilación> [--revit2025-package <carpeta>]");
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var index = 0; index < args.Length; index += 2)
                if (!values.TryAdd(args[index], args[index + 1]))
                    throw new ArgumentException("Argumento duplicado: " + args[index]);
            if (!values.TryGetValue("--package", out var package) || !values.TryGetValue("--output", out var output) ||
                !values.TryGetValue("--msi-version", out var version) || !Regex.IsMatch(version, @"^\d+\.\d+\.\d+$") ||
                !System.Version.TryParse(version, out var numeric) || numeric.Major > 255 || numeric.Minor > 255 || numeric.Build > 65535)
                throw new ArgumentException("Se requiere una versión MSI numérica de tres campos, con máximos 255.255.65535.");
            if (!values.TryGetValue("--revit2025-package", out var revit2025Package) && args.Length == 8)
                throw new ArgumentException("Argumento opcional no admitido. Utilice --revit2025-package.");
            var outputPath = Path.GetFullPath(output);
            if (!Path.GetExtension(outputPath).Equals(".msi", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("El archivo de destino debe tener extensión .msi.");
            return new Options(Path.GetFullPath(package), outputPath, numeric,
                revit2025Package == null ? null : Path.GetFullPath(revit2025Package));
        }
    }

    private sealed record PayloadFile(string Name, string Path, string Sha256);

    private sealed record Package(string Version, int RevitVersion, XDocument Manifest, IReadOnlyList<PayloadFile> Files,
        IReadOnlyList<string> Documentation, string LicensesDirectory)
    {
        public static Package Read(string directory)
        {
            var infoPath = Path.Combine(directory, "package.json");
            using var json = JsonDocument.Parse(IoFile.ReadAllText(infoPath));
            var info = json.RootElement;
            var version = info.GetProperty("version").GetString() ?? "";
            var revitVersion = info.GetProperty("revit").GetInt32();
            if (info.GetProperty("name").GetString() != "Kebimsky" || revitVersion is not (2023 or 2025 or 2027) ||
                !ReleasePattern.IsMatch(version))
                throw new InvalidDataException("El paquete no es una versión válida de Kebimsky para Revit 2023, 2025 o 2027.");
            var payloadDirectory = Path.Combine(directory, "payload");
            var payload = new List<PayloadFile>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in info.GetProperty("files").EnumerateArray())
            {
                var name = entry.GetProperty("name").GetString() ?? "";
                var hash = entry.GetProperty("sha256").GetString() ?? "";
                var allowedFile = Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._-]*\.dll$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
                    (revitVersion >= 2025 && name.Equals("Kebimsky.deps.json", StringComparison.OrdinalIgnoreCase));
                if (!allowedFile ||
                    !names.Add(name) || !Regex.IsMatch(hash, @"^[0-9A-Fa-f]{64}$") ||
                    Regex.IsMatch(name, @"^RevitAPI(UI)?\.dll$", RegexOptions.IgnoreCase) ||
                    name.Equals("Nice3point.Revit.Extensions.dll", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("El inventario contiene un archivo no permitido o repetido: " + name);
                var path = Path.Combine(payloadDirectory, name);
                using var stream = IoFile.OpenRead(path);
                if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("La huella SHA-256 no coincide: " + name);
                payload.Add(new PayloadFile(name, path, hash));
            }
            if (!names.Contains("Kebimsky.dll") || payload.Count != Directory.GetFileSystemEntries(payloadDirectory).Length)
                throw new InvalidDataException("El contenido de payload no coincide con su inventario.");
            if (revitVersion >= 2025 && !names.Contains("Kebimsky.deps.json"))
                throw new InvalidDataException("El paquete debe incluir Kebimsky.deps.json para resolver las dependencias de .NET.");
            var manifestPath = Path.Combine(directory, "Kebimsky.addin");
            using var reader = XmlReader.Create(manifestPath, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var manifest = XDocument.Load(reader);
            var addin = manifest.Root?.Elements("AddIn").SingleOrDefault();
            if (manifest.Root?.Name != "RevitAddIns" || manifest.Root.Elements().Count() != 1 || addin == null ||
                (string?)addin.Attribute("Type") != "Application" || (string?)addin.Element("Name") != "Kebimsky" ||
                !Guid.TryParse((string?)addin.Element("AddInId"), out var addinId) ||
                addinId != new Guid("39F68C95-83D0-4DDE-A845-9B75CE4A6143") ||
                (string?)addin.Element("FullClassName") != "Kebimsky.Application" || addin.Element("Assembly") == null)
                throw new InvalidDataException("El manifiesto no corresponde a Kebimsky.");
            var documentation = new[] { "README.md", "TESTING.md", "LICENSE-TEMPLATE.md", "THIRD-PARTY-NOTICES.md", "package.json", "packages.lock.json" }
                .Select(name => Path.Combine(directory, name)).ToArray();
            if (documentation.Any(path => !IoFile.Exists(path)))
                throw new InvalidDataException("Faltan los documentos o avisos de licencia del paquete.");
            documentation = documentation.Concat(new[] { "ELEMENTOS.md", "MEMBRETES.md" }
                .Select(name => Path.Combine(directory, name)).Where(IoFile.Exists)).ToArray();
            var licenses = Path.Combine(directory, "licenses");
            if (!Directory.Exists(licenses) || !Directory.EnumerateFiles(licenses, "*", SearchOption.AllDirectories).Any())
                throw new InvalidDataException("El paquete no contiene los avisos de terceros.");
            return new Package(version, revitVersion, manifest, payload, documentation, licenses);
        }
    }
}
