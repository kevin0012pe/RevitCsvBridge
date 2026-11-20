using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace RevitCsvBridge.Core
{
    public enum SelectionGroupMode { Include = 0, Exclude = 1, Disabled = 2 }
    public enum SelectionApplicationMode { Replace = 0, Add = 1, Remove = 2 }

    public sealed class SelectionConfiguration
    {
        public string Format { get; set; } = "kebimsky.element-selection";
        public int Version { get; set; } = SelectionConfigurationStore.CurrentVersion;
        public SelectionApplicationMode ApplicationMode { get; set; } = SelectionApplicationMode.Replace;
        public List<SelectionGroupConfiguration> Groups { get; set; } = new List<SelectionGroupConfiguration>();
    }

    public sealed class SelectionGroupConfiguration
    {
        public string Name { get; set; } = "";
        public string Scope { get; set; } = "ActiveView";
        public SelectionGroupMode Mode { get; set; } = SelectionGroupMode.Include;
        public List<SelectionViewReference> Views { get; set; } = new List<SelectionViewReference>();
        public List<SelectionCategoryReference> Categories { get; set; } = new List<SelectionCategoryReference>();
        public FilterNode Filter { get; set; } = new FilterNode();
    }

    public sealed class SelectionViewReference
    {
        public string UniqueId { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public sealed class SelectionCategoryReference
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public static class SelectionConfigurationStore
    {
        public const int CurrentVersion = 2;
        public const int MaxGroups = 256;
        public const long MaxBytes = 4 * 1024 * 1024;
        private const int MaxViewsPerGroup = 10000;
        private const int MaxCategoriesPerGroup = 1024;
        private static readonly string[] RequiredKeys = { "Format", "Version", "Groups" };
        private static readonly HashSet<string> Scopes = new HashSet<string>(StringComparer.Ordinal)
        {
            "ActiveView", "ActiveSheet", "SelectedViews", "Project"
        };

        public static void Validate(SelectionConfiguration configuration)
        {
            Validation.Require(configuration != null && configuration.Format == "kebimsky.element-selection",
                "El archivo debe contener una configuración del selector de Kebimsky.");
            Validation.Require(configuration.Version == 1 || configuration.Version == CurrentVersion,
                "La versión de la configuración del selector no es compatible.");
            Validation.Require(Enum.IsDefined(typeof(SelectionApplicationMode), configuration.ApplicationMode),
                "La acción de selección no es válida.");
            Validation.Require(configuration.Groups != null && configuration.Groups.Count > 0 &&
                configuration.Groups.Count <= MaxGroups, "La configuración del selector debe contener entre 1 y 256 grupos.");
            for (int index = 0; index < configuration.Groups.Count; index++)
            {
                try { ValidateGroup(configuration.Groups[index], configuration.Version >= CurrentVersion); }
                catch (FormatException error)
                {
                    throw new FormatException($"Grupo {index + 1} · {error.Message}", error);
                }
            }
        }

        public static string Serialize(SelectionConfiguration configuration)
        {
            Validate(configuration);
            string json = JsonFiles.Write(new SelectionConfiguration
            {
                ApplicationMode = configuration.ApplicationMode,
                Groups = configuration.Groups
            });
            ValidateSize(json);
            return json;
        }

        public static SelectionConfiguration Deserialize(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            ValidateSize(json);
            using (var reader = new StringReader(json))
            {
                var configuration = JsonFiles.Read<SelectionConfiguration>(reader, ValidateJson, RequiredKeys);
                Validate(configuration);
                return configuration;
            }
        }

        public static void Save(string path, SelectionConfiguration configuration) =>
            JsonFiles.AtomicWrite(path, Serialize(configuration));

        public static SelectionConfiguration Load(string path)
        {
            var configuration = JsonFiles.Read<SelectionConfiguration>(path, MaxBytes, ValidateJson, RequiredKeys);
            Validate(configuration);
            return configuration;
        }

        private static void ValidateGroup(SelectionGroupConfiguration group, bool permitTaggedParameters)
        {
            Validation.Require(group != null, "Falta la configuración del grupo.");
            ValidateText(group.Name, "Nombre del grupo", 256, allowEmpty: true);
            Validation.Require(Scopes.Contains(group.Scope), "El alcance del grupo no es válido.");
            Validation.Require(Enum.IsDefined(typeof(SelectionGroupMode), group.Mode), "El modo del grupo no es válido.");
            Validation.Require(group.Views != null && group.Views.Count <= MaxViewsPerGroup,
                "La lista de vistas debe existir y contener hasta 10 000 referencias.");
            Validation.Require(group.Scope == "SelectedViews" || group.Views.Count == 0,
                "Las vistas marcadas requieren el alcance de vistas y láminas seleccionadas.");
            Validation.Require(group.Categories != null && group.Categories.Count <= MaxCategoriesPerGroup,
                "La lista de categorías debe existir y contener hasta 1 024 referencias.");

            var viewIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var viewFallbackNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var view in group.Views)
            {
                Validation.Require(view != null, "Falta una referencia de vista.");
                ValidateText(view.Name, "Nombre de la vista", 1024);
                ValidateText(view.UniqueId, "Identificador de la vista", 256, allowEmpty: true);
                bool added = view.UniqueId.Length == 0 ? viewFallbackNames.Add(view.Name) : viewIds.Add(view.UniqueId);
                Validation.Require(added, "Vista repetida en la configuración · " + view.Name);
            }

            var categoryIds = new HashSet<long>();
            foreach (var category in group.Categories)
            {
                Validation.Require(category != null, "Falta una referencia de categoría.");
                ValidateText(category.Name, "Nombre de la categoría", 1024);
                long id;
                Validation.Require(long.TryParse(category.Key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out id) &&
                    id != 0 && id != -1 && category.Key == id.ToString(CultureInfo.InvariantCulture),
                    "Identificador de categoría no válido · " + category.Name);
                Validation.Require(categoryIds.Add(id), "Categoría repetida en la configuración · " + category.Name);
            }

            Validation.Require(group.Filter != null && group.Filter.Condition == null, "El filtro debe comenzar con un grupo Y/O.");
            FilterEngine.Validate(group.Filter, permitTaggedParameters);
        }

        private static void ValidateText(string text, string label, int maxLength, bool allowEmpty = false)
        {
            Validation.Text(text, label, maxLength, allowEmpty);
            try { text.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException error) { throw new FormatException(label + " contiene Unicode no válido.", error); }
        }

        private static void ValidateJson(JObject json)
        {
            var version = json["Version"];
            Validation.Require(version?.Type == JTokenType.Integer, "La versión debe ser un número entero.");
            bool legacy = JToken.DeepEquals(version, new JValue(1));
            Validation.Require(legacy || JToken.DeepEquals(version, new JValue(CurrentVersion)),
                "La versión de la configuración del selector no es compatible.");
            var groups = json["Groups"] as JArray;
            var applicationMode = json["ApplicationMode"];
            Validation.Require(json.Count == RequiredKeys.Length + (applicationMode == null ? 0 : 1) &&
                (applicationMode == null || (!legacy && applicationMode.Type == JTokenType.Integer)) &&
                json["Format"].Type == JTokenType.String && groups != null && groups.Count <= MaxGroups,
                "La estructura JSON de la configuración del selector no es válida.");
            foreach (var token in groups)
            {
                var group = token as JObject;
                var mode = group?["Mode"];
                Validation.Require(group != null && group.Count == 5 + (mode == null ? 0 : 1) &&
                    (mode == null || (!legacy && mode.Type == JTokenType.Integer)) && group["Name"]?.Type == JTokenType.String &&
                    group["Scope"]?.Type == JTokenType.String && group["Views"] is JArray && group["Categories"] is JArray,
                    "La estructura JSON de un grupo de selección no es válida.");
                ValidateReferences((JArray)group["Views"], "UniqueId", MaxViewsPerGroup);
                ValidateReferences((JArray)group["Categories"], "Key", MaxCategoriesPerGroup);
                ValidateFilterJson(group["Filter"]);
            }
        }

        private static void ValidateReferences(JArray references, string identifier, int maxCount)
        {
            Validation.Require(references.Count <= maxCount, "La lista de referencias supera el límite permitido.");
            foreach (var token in references)
            {
                var reference = token as JObject;
                Validation.Require(reference != null && reference.Count == 2 &&
                    reference[identifier]?.Type == JTokenType.String && reference["Name"]?.Type == JTokenType.String,
                    "Una referencia de vista o categoría tiene campos no válidos.");
            }
        }

        private static void ValidateFilterJson(JToken token)
        {
            const string message = "La estructura JSON de un filtro no es válida.";
            var filter = token as JObject;
            Validation.Require(filter != null && filter.Count == 3 && filter["MatchAll"]?.Type == JTokenType.Boolean &&
                filter["Children"] is JArray && filter["Condition"] != null, message);
            if (filter["Condition"].Type != JTokenType.Null)
            {
                var condition = filter["Condition"] as JObject;
                Validation.Require(condition != null && condition.Count == 5 && condition["Operator"]?.Type == JTokenType.Integer &&
                    condition["Value"]?.Type == JTokenType.String && condition["CaseSensitive"]?.Type == JTokenType.Boolean &&
                    (condition["NumericTolerance"]?.Type == JTokenType.Float || condition["NumericTolerance"]?.Type == JTokenType.Integer), message);
                var parameter = condition["Parameter"] as JObject;
                Validation.Require(parameter != null && (parameter.Count == 7 ||
                    (parameter.Count == 8 && parameter["Identity"]?.Type == JTokenType.String)) &&
                    parameter["Key"]?.Type == JTokenType.String && parameter["Name"]?.Type == JTokenType.String &&
                    parameter["Scope"]?.Type == JTokenType.Integer && parameter["Kind"]?.Type == JTokenType.Integer &&
                    parameter["SpecId"]?.Type == JTokenType.String && parameter["UnitId"]?.Type == JTokenType.String &&
                    parameter["UnitLabel"]?.Type == JTokenType.String, message);
            }
            foreach (var child in (JArray)filter["Children"]) ValidateFilterJson(child);
        }

        private static void ValidateSize(string json) =>
            Validation.Require(Encoding.UTF8.GetByteCount(json) <= MaxBytes, "La configuración del selector supera 4 MiB.");
    }
}
