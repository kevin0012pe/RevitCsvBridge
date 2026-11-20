using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitCsvBridge.Core
{
    [Flags]
    public enum CleanupCriterion
    {
        None = 0,
        OnlyQuestionMarks = 1,
        ContainsQuestionMark = 2,
        Orphaned = 4
    }

    public sealed class CleanupRuleConfiguration
    {
        [JsonProperty(Required = Required.Always)]
        public string Format { get; set; } = "kebimsky.tag-cleanup-rules";
        [JsonProperty(Required = Required.Always)]
        public int Version { get; set; } = 1;
        [JsonProperty(Required = Required.Always, ObjectCreationHandling = ObjectCreationHandling.Replace)]
        public List<CleanupRule> Rules { get; set; } = new List<CleanupRule> { new CleanupRule() };
    }

    public sealed class CleanupRule
    {
        // A built-in category ID works across project files and display languages.
        public long? CategoryId { get; set; }
        [JsonProperty(Required = Required.Always)]
        public string Family { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public string Type { get; set; } = "";
        [JsonProperty(Required = Required.Always)]
        public bool OnlyQuestionMarks { get; set; } = true;
        [JsonProperty(Required = Required.Always)]
        public bool ContainsQuestionMark { get; set; }
        [JsonProperty(Required = Required.Always)]
        public bool Orphaned { get; set; }

        public CleanupCriterion Match(long categoryId, string family, string type, string text, bool orphaned)
        {
            if ((CategoryId.HasValue && CategoryId.Value != categoryId) ||
                (Family.Length != 0 && !string.Equals(Family, family, StringComparison.Ordinal)) ||
                (Type.Length != 0 && !string.Equals(Type, type, StringComparison.Ordinal)))
                return CleanupCriterion.None;

            var matches = CleanupCriterion.None;
            if (OnlyQuestionMarks && RoomTagText.IsOnlyQuestionMarks(text)) matches |= CleanupCriterion.OnlyQuestionMarks;
            if (ContainsQuestionMark && RoomTagText.ContainsQuestionMark(text)) matches |= CleanupCriterion.ContainsQuestionMark;
            if (Orphaned && orphaned) matches |= CleanupCriterion.Orphaned;
            return matches;
        }
    }

    public static class CleanupRuleStore
    {
        public const int MaxRules = 256;
        public const long MaxBytes = 4 * 1024 * 1024;
        private static readonly string[] RequiredKeys = { "Format", "Version", "Rules" };

        public static void Validate(CleanupRuleConfiguration configuration)
        {
            Validation.Require(configuration != null, "La configuración de limpieza no puede ser nula.");
            Validation.Require(configuration.Format == "kebimsky.tag-cleanup-rules", "El archivo no es una configuración de limpieza de etiquetas de Kebimsky.");
            Validation.Require(configuration.Version == 1, "La versión de la configuración de limpieza no es compatible.");
            Validation.Require(configuration.Rules != null && configuration.Rules.Count > 0 && configuration.Rules.Count <= MaxRules,
                "La configuración de limpieza debe contener entre 1 y 256 reglas.");
            for (int index = 0; index < configuration.Rules.Count; index++)
            {
                var rule = configuration.Rules[index];
                string label = "La regla " + (index + 1);
                Validation.Require(rule != null, label + " está vacía.");
                Validation.Require(rule.CategoryId != 0 && rule.CategoryId != -1, label + " tiene un identificador de categoría no válido.");
                ValidateName(rule.Family, "Familia", label);
                ValidateName(rule.Type, "Tipo", label);
                Validation.Require(rule.OnlyQuestionMarks || rule.ContainsQuestionMark || rule.Orphaned, label + " debe incluir al menos un criterio.");
            }
        }

        public static string Serialize(CleanupRuleConfiguration configuration)
        {
            Validate(configuration);
            string json = JsonFiles.Write(configuration);
            ValidateSize(json);
            return json;
        }

        public static CleanupRuleConfiguration Deserialize(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            ValidateSize(json);
            using (var reader = new StringReader(json))
            {
                var configuration = JsonFiles.Read<CleanupRuleConfiguration>(reader, ValidateJson, RequiredKeys);
                Validate(configuration);
                return configuration;
            }
        }

        public static void Save(string path, CleanupRuleConfiguration configuration) => JsonFiles.AtomicWrite(path, Serialize(configuration));

        public static CleanupRuleConfiguration Load(string path)
        {
            var configuration = JsonFiles.Read<CleanupRuleConfiguration>(path, MaxBytes, ValidateJson, RequiredKeys);
            Validate(configuration);
            return configuration;
        }

        private static void ValidateJson(JObject json)
        {
            var rules = json["Rules"] as JArray;
            Validation.Require(json.Count == RequiredKeys.Length && json["Format"].Type == JTokenType.String &&
                json["Version"].Type == JTokenType.Integer && rules != null, "La estructura del JSON de limpieza no es válida.");
            for (int index = 0; index < rules.Count; index++)
            {
                var rule = rules[index] as JObject;
                string message = "La regla " + (index + 1) + " tiene campos desconocidos, incompletos o de tipo incorrecto.";
                Validation.Require(rule != null, message);
                var category = rule["CategoryId"];
                Validation.Require(rule.Count == (category == null ? 5 : 6) &&
                    (category == null || category.Type == JTokenType.Integer || category.Type == JTokenType.Null) &&
                    rule["Family"]?.Type == JTokenType.String && rule["Type"]?.Type == JTokenType.String &&
                    rule["OnlyQuestionMarks"]?.Type == JTokenType.Boolean && rule["ContainsQuestionMark"]?.Type == JTokenType.Boolean &&
                    rule["Orphaned"]?.Type == JTokenType.Boolean, message);
            }
        }

        private static void ValidateName(string name, string field, string label)
        {
            Validation.Text(name, field, 1024, true);
            Validation.Require(name.Length == 0 || !string.IsNullOrWhiteSpace(name), label + " tiene un nombre de " + field.ToLowerInvariant() + " formado solo por espacios.");
            try { name.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException error) { throw new FormatException(label + " contiene Unicode no válido.", error); }
        }

        private static void ValidateSize(string json) =>
            Validation.Require(Encoding.UTF8.GetByteCount(json) <= MaxBytes, "La configuración de limpieza supera 4 MiB.");
    }
}
