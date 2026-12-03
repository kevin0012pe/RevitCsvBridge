using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitCsvBridge.Core
{
    // Values are stored as numbers in JSON: append new scopes at the end.
    public enum ElementToolScope { ActiveView, Selection, Project, ActiveSheet, SelectedViews }
    public enum RuleField { RoomName, RoomNumber, RoomDepartment, ElementName, InstanceParameter, TypeParameter }

    public sealed class TypeChangeConfiguration
    {
        [JsonProperty(Required = Required.Always)]
        public string Format { get; set; } = "kebimsky.type-rules";
        [JsonProperty(Required = Required.Always)]
        public int Version { get; set; } = 2;
        [JsonProperty(Required = Required.Always)]
        public ElementToolScope Scope { get; set; } = ElementToolScope.ActiveView;
        [JsonProperty(Required = Required.Always)]
        public List<TypeChangeRule> Rules { get; set; } = new List<TypeChangeRule>();
        /// <summary>Lámina activa / vistas marcadas: Revit view kinds to include (TypeChangeViewKinds keys). Empty = all.</summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> ViewKinds { get; set; } = new List<string>();
        /// <summary>Lámina activa / vistas marcadas: only elements owned by each view (tags, text, dimensions…).</summary>
        public bool ViewOwnedOnly { get; set; } = true;
        /// <summary>Vistas y láminas marcadas: persistent view UniqueIds. A sheet includes its placed views.</summary>
        [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<string> Views { get; set; } = new List<string>();

        public static bool UsesViewList(ElementToolScope scope) =>
            scope == ElementToolScope.ActiveSheet || scope == ElementToolScope.SelectedViews;
    }

    /// <summary>View kinds keyed by Revit's ViewType names, which do not depend on the display language.</summary>
    public static class TypeChangeViewKinds
    {
        public const string Sheet = "DrawingSheet";
        public const string Other = "Other";
        public static readonly IReadOnlyList<KeyValuePair<string, string>> All = new[]
        {
            new KeyValuePair<string, string>("FloorPlan", "Plantas de piso"),
            new KeyValuePair<string, string>("CeilingPlan", "Plantas de techo"),
            new KeyValuePair<string, string>("EngineeringPlan", "Plantas estructurales"),
            new KeyValuePair<string, string>("AreaPlan", "Plantas de área"),
            new KeyValuePair<string, string>("Section", "Secciones"),
            new KeyValuePair<string, string>("Elevation", "Alzados"),
            new KeyValuePair<string, string>("Detail", "Detalles"),
            new KeyValuePair<string, string>("DraftingView", "Vistas de diseño"),
            new KeyValuePair<string, string>("Legend", "Leyendas"),
            new KeyValuePair<string, string>("ThreeD", "Vistas 3D"),
            new KeyValuePair<string, string>(Sheet, "La lámina misma"),
            new KeyValuePair<string, string>(Other, "Otras vistas")
        };

        public static bool IsKnown(string key) => All.Any(kind => kind.Key == key);
        public static string Normalize(string viewType) => IsKnown(viewType) ? viewType : Other;
        public static string Label(string key) => All.FirstOrDefault(kind => kind.Key == key).Value ?? key;
    }

    public sealed class TypeChangeViewChoice : INotifyPropertyChanged
    {
        private bool _selected;
        public string UniqueId { get; set; } = "";
        public string Label { get; set; } = "";
        public string Kind { get; set; } = TypeChangeViewKinds.Other;
        public bool IsSheet { get; set; }
        /// <summary>Views placed on a sheet; zero for other views.</summary>
        public int PlacedViews { get; set; }
        public string Details => IsSheet ? PlacedViews + (PlacedViews == 1 ? " vista colocada" : " vistas colocadas") : TypeChangeViewKinds.Label(Kind);
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    public sealed class TypeChangeRule
    {
        // Built-in category IDs travel between projects and do not depend on Revit's display language.
        public long? CategoryId { get; set; }
        public string CategoryName { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public bool Enabled { get; set; } = true;
        [JsonProperty(Required = Required.Always)]
        public string Name { get; set; } = "Regla";
        [JsonProperty(Required = Required.Always)]
        public string SourceFamily { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string SourceType { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string TargetFamily { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string TargetType { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public RuleField Field { get; set; } = RuleField.RoomName;
        [JsonProperty(Required = Required.Always)]
        public string ParameterName { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string IncludeText { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string ExcludeText { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public bool MatchAll { get; set; }
    }

    /// <summary>Ordered text rules, independent of Revit and of document identifiers.</summary>
    public static class TypeRuleEngine
    {
        public static string Normalize(string value)
        {
            if (value == null) return "";
            var result = new StringBuilder();
            bool pendingSpace = false;
            foreach (char c in value.Normalize(NormalizationForm.FormC))
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = result.Length > 0;
                    continue;
                }
                if (pendingSpace) result.Append(' ');
                pendingSpace = false;
                result.Append(c);
            }
            return result.ToString().ToUpperInvariant();
        }

        internal static string[] Terms(string text)
        {
            return (text ?? "").Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(Normalize).Where(term => term.Length > 0).ToArray();
        }

        public static TypeChangeRule SelectRule(TypeChangeConfiguration configuration, string family, string type,
            Func<TypeChangeRule, string> readValue, long? categoryId = null)
        {
            if (configuration == null) throw new ArgumentNullException(nameof(configuration));
            if (configuration.Rules == null) throw new FormatException("Falta la lista de reglas.");
            if (readValue == null) throw new ArgumentNullException(nameof(readValue));
            foreach (var rule in configuration.Rules)
            {
                if (rule == null) throw new FormatException("La lista contiene una regla nula.");
                if (!SourceMatches(rule, family, type, categoryId)) continue;
                // An unconditional source-to-target mapping must also work on elements without a room.
                bool unconditional = Terms(rule.IncludeText).Length == 0 && Terms(rule.ExcludeText).Length == 0;
                if (Matches(rule, family, type, unconditional ? null : readValue(rule), categoryId)) return rule;
            }
            return null;
        }

        public static bool Matches(TypeChangeRule rule, string family, string type, string value, long? categoryId = null)
        {
            if (rule == null) throw new ArgumentNullException(nameof(rule));
            if (!SourceMatches(rule, family, type, categoryId)) return false;
            var includes = Terms(rule.IncludeText);
            var excludes = Terms(rule.ExcludeText);
            if (includes.Length == 0 && excludes.Length == 0) return true;
            // Missing is distinct from an existing empty parameter, including for exclusion-only rules.
            if (value == null) return false;
            string normalized = Normalize(value);
            if (excludes.Any(term => normalized.IndexOf(term, StringComparison.Ordinal) >= 0)) return false;
            return includes.Length == 0 || (rule.MatchAll
                ? includes.All(term => normalized.IndexOf(term, StringComparison.Ordinal) >= 0)
                : includes.Any(term => normalized.IndexOf(term, StringComparison.Ordinal) >= 0));
        }

        private static bool SourceMatches(TypeChangeRule rule, string family, string type, long? categoryId)
        {
            if (!rule.Enabled) return false;
            if (rule.CategoryId.HasValue && rule.CategoryId != categoryId) return false;
            string expectedFamily = Normalize(rule.SourceFamily), expectedType = Normalize(rule.SourceType);
            return (expectedFamily.Length == 0 || expectedFamily == Normalize(family))
                && (expectedType.Length == 0 || expectedType == Normalize(type));
        }
    }

    public static class TypeChangeStore
    {
        public const int MaxRules = 256;
        public const int MaxTerms = 256;
        public const int MaxViews = 10000;
        public const long MaxBytes = 4 * 1024 * 1024;

        public static void Validate(TypeChangeConfiguration configuration)
        {
            Validation.Require(configuration != null, "La configuración no puede ser nula.");
            Validation.Require(configuration.Format == "kebimsky.type-rules", "El archivo no es una configuración de cambio de tipos de Kebimsky.");
            Validation.Require(configuration.Version == 1 || configuration.Version == 2,
                "Versión de configuración no compatible; se admiten las versiones 1 y 2.");
            Validation.Require(Enum.IsDefined(typeof(ElementToolScope), configuration.Scope), "Ámbito no válido.");
            Validation.Require(configuration.Rules != null && configuration.Rules.Count <= MaxRules,
                "La configuración debe contener una lista de hasta 256 reglas.");
            Validation.Require(configuration.ViewKinds != null && configuration.ViewKinds.Count <= TypeChangeViewKinds.All.Count &&
                configuration.ViewKinds.All(kind => kind != null && TypeChangeViewKinds.IsKnown(kind)) &&
                configuration.ViewKinds.Distinct(StringComparer.Ordinal).Count() == configuration.ViewKinds.Count,
                "Tipos de vista no válidos o repetidos.");
            Validation.Require(configuration.Views != null && configuration.Views.Count <= MaxViews,
                "La configuración admite hasta 10 000 vistas o láminas marcadas.");
            foreach (var view in configuration.Views) Text(view, "Identificador de vista", false);
            Validation.Require(configuration.Views.Distinct(StringComparer.Ordinal).Count() == configuration.Views.Count,
                "La lista de vistas contiene identificadores repetidos.");
            foreach (var rule in configuration.Rules)
            {
                Validation.Require(rule != null, "La configuración contiene una regla nula.");
                Text(rule.CategoryName, "Categoría", true);
                Validation.Require(!rule.CategoryId.HasValue || (rule.CategoryId.Value != 0 && rule.CategoryId.Value != -1),
                    "Identificador de categoría no válido: " + rule.Name);
                Validation.Require(configuration.Version == 1 || !rule.Enabled || rule.CategoryId.HasValue,
                    "Elige una categoría para el cambio «" + rule.Name + "».");
                Text(rule.Name, "Nombre de regla", false);
                Text(rule.SourceFamily, "Familia de origen", true);
                Text(rule.SourceType, "Tipo de origen", true);
                Text(rule.TargetFamily, "Familia de destino", false);
                Text(rule.TargetType, "Tipo de destino", false);
                Text(rule.ParameterName, "Nombre de parámetro", true);
                Validation.Require(Enum.IsDefined(typeof(RuleField), rule.Field), "Campo de condición no válido: " + rule.Name);
                ValidateTerms(rule.IncludeText, "Inclusiones");
                ValidateTerms(rule.ExcludeText, "Exclusiones");
                if ((rule.Field == RuleField.InstanceParameter || rule.Field == RuleField.TypeParameter)
                    && (TypeRuleEngine.Terms(rule.IncludeText).Length > 0 || TypeRuleEngine.Terms(rule.ExcludeText).Length > 0))
                    Text(rule.ParameterName, "Nombre del parámetro de la condición", false);
            }
        }

        public static void Save(string path, TypeChangeConfiguration configuration)
        {
            Validate(configuration);
            string json = JsonFiles.Write(configuration);
            Validation.Require(Encoding.UTF8.GetByteCount(json) <= MaxBytes, "La configuración supera 4 MiB.");
            JsonFiles.AtomicWrite(path, json);
        }

        public static TypeChangeConfiguration Load(string path)
        {
            var result = JsonFiles.Read<TypeChangeConfiguration>(path, MaxBytes, "Format", "Version", "Scope", "Rules");
            Validate(result);
            return result;
        }

        private static void Text(string value, string label, bool allowEmpty)
        {
            Validation.Text(value, label, 1024, allowEmpty);
            try { value.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException error) { throw new FormatException(label + ": Unicode no válido.", error); }
        }

        private static void ValidateTerms(string value, string label)
        {
            Validation.Text(value, label, 16384, true);
            string[] terms;
            try { terms = TypeRuleEngine.Terms(value); }
            catch (ArgumentException error) { throw new FormatException(label + ": Unicode no válido.", error); }
            Validation.Require(terms.Length <= MaxTerms && terms.All(term => term.Length <= 1024),
                label + ": se admiten hasta 256 términos de 1024 caracteres, separados por punto y coma o salto de línea.");
        }
    }

    public static class RoomTagText
    {
        public static bool IsOnlyQuestionMarks(string text)
        {
            if (text == null) return false;
            bool found = false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (c != '?') return false;
                found = true;
            }
            return found;
        }

        public static bool ContainsQuestionMark(string text) => text != null && text.IndexOf('?') >= 0;
    }

    public sealed class ElementTypeChoice
    {
        public long CategoryId { get; set; }
        public bool SupportsRoomFields { get; set; }
        public string Family { get; set; } = "";
        public string Type { get; set; } = "";
        public string Category { get; set; } = "";
        public string Label => Category + " — " + Family + " : " + Type;
    }

    public sealed class ElementOperationRow : INotifyPropertyChanged
    {
        private bool _selected;
        public bool Selected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected)));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Category { get; set; } = "";
        public string Id { get; set; } = "";
        public string UniqueId { get; set; } = "";
        public string ElementName { get; set; } = "";
        public string RoomName { get; set; } = "";
        public string Source { get; set; } = "";
        public string Rule { get; set; } = "";
        public string Destination { get; set; } = "";
        public string Status { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Warning { get; set; } = "";
        public string ViewName { get; set; } = "";
    }
}
