using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace RevitCsvBridge.Core
{
    /// <summary>Moves the current Revit selection in the plane of the active view.</summary>
    public interface IMoveSession : IDisposable
    {
        string DocumentTitle { get; }
        bool IsAvailable { get; }
        event EventHandler ContextChanged;
        /// <summary>Meters on screen: positive horizontal is right, positive vertical is up.</summary>
        Task<MoveResult> MoveAsync(double horizontalMeters, double verticalMeters);
    }

    public sealed class MoveResult
    {
        public int Moved { get; set; }
        public string View { get; set; } = "";
        /// <summary>Selected elements that were left in place, with the reason.</summary>
        public List<string> Skipped { get; set; } = new List<string>();
    }

    /// <summary>A named displacement in meters as seen on screen: + right / − left, + up / − down.</summary>
    public sealed class MoveOffsetPreset
    {
        public string Name { get; set; } = "";
        public double Horizontal { get; set; }
        public double Vertical { get; set; }
    }

    public sealed class MoveOffsetConfiguration
    {
        public string Format { get; set; } = MoveOffsetStore.FormatName;
        public int Version { get; set; } = 1;
        /// <summary>Last displacement used; loaded as the default the next time the tool opens.</summary>
        public double Horizontal { get; set; } = -0.26;
        public double Vertical { get; set; } = -0.209;
        public List<MoveOffsetPreset> Presets { get; set; } = new List<MoveOffsetPreset>();
    }

    public static class MoveOffsetStore
    {
        public const string FormatName = "kebimsky.move-offsets";
        public const int MaxPresets = 200;
        public const int MaxNameLength = 80;
        public const double MaxMeters = 1000;
        public const long MaxBytes = 1024 * 1024;
        private static readonly string[] RequiredKeys = { "Format", "Version", "Horizontal", "Vertical", "Presets" };

        /// <summary>Reads meters typed by a person: «-0.209», «0,26» or «+1». No thousands separators.</summary>
        public static double ParseMeters(string text, string label)
        {
            string value = (text ?? "").Trim().Replace('−', '-');
            if (value.IndexOf(',') >= 0 && value.IndexOf('.') < 0) value = value.Replace(',', '.');
            double meters;
            Validation.Require(value.Length > 0, label + ": escribe una distancia en metros, por ejemplo -0.209.");
            Validation.Require(double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out meters)
                && !double.IsNaN(meters) && !double.IsInfinity(meters), label + ": «" + text.Trim() + "» no es un número. Usa solo dígitos, signo y un separador decimal.");
            Validation.Require(Math.Abs(meters) <= MaxMeters, label + ": la distancia no puede superar " + MaxMeters.ToString(CultureInfo.InvariantCulture) + " m.");
            return meters == 0 ? 0 : meters;
        }

        public static string FormatMeters(double meters) => InvariantNumber.FormatDisplay(meters);

        /// <summary>«0.26 m a la izquierda y 0.209 m hacia abajo».</summary>
        public static string Describe(double horizontal, double vertical)
        {
            var parts = new List<string>();
            if (horizontal != 0) parts.Add(FormatMeters(Math.Abs(horizontal)) + " m a la " + (horizontal > 0 ? "derecha" : "izquierda"));
            if (vertical != 0) parts.Add(FormatMeters(Math.Abs(vertical)) + " m hacia " + (vertical > 0 ? "arriba" : "abajo"));
            return parts.Count == 0 ? "Sin desplazamiento" : string.Join(" y ", parts);
        }

        public static void ValidateOffset(double horizontal, double vertical)
        {
            Validation.Require(IsDistance(horizontal) && IsDistance(vertical), "Las distancias deben ser números de hasta " + MaxMeters.ToString(CultureInfo.InvariantCulture) + " m.");
            Validation.Require(horizontal != 0 || vertical != 0, "Indica una distancia horizontal o vertical distinta de 0.");
        }

        public static void Validate(MoveOffsetConfiguration configuration)
        {
            Validation.Require(configuration != null, "La configuración de mover no puede ser nula.");
            Validation.Require(configuration.Format == FormatName, "El archivo no es una configuración de mover elementos de Kebimsky.");
            Validation.Require(configuration.Version == 1, "La versión de la configuración de mover no es compatible.");
            Validation.Require(IsDistance(configuration.Horizontal) && IsDistance(configuration.Vertical), "Las distancias guardadas no son válidas.");
            Validation.Require(configuration.Presets != null && configuration.Presets.Count <= MaxPresets, "La configuración admite hasta " + MaxPresets + " desplazamientos guardados.");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < configuration.Presets.Count; index++)
            {
                var preset = configuration.Presets[index];
                string label = "El desplazamiento guardado " + (index + 1);
                Validation.Require(preset != null, label + " está vacío.");
                ValidateName(preset.Name);
                Validation.Require(IsDistance(preset.Horizontal) && IsDistance(preset.Vertical), label + " tiene distancias no válidas.");
                Validation.Require(names.Add(preset.Name), "Hay dos desplazamientos guardados con el nombre «" + preset.Name + "».");
            }
        }

        public static void ValidateName(string name)
        {
            Validation.Require(!string.IsNullOrWhiteSpace(name), "Escribe un nombre para el desplazamiento.");
            Validation.Require(name == name.Trim() && name.Length <= MaxNameLength && !name.Any(char.IsControl),
                "El nombre debe tener hasta " + MaxNameLength + " caracteres, sin espacios al inicio o al final ni saltos de línea.");
        }

        /// <summary>Adds or replaces (by name, ignoring case) a saved displacement and returns it.</summary>
        public static MoveOffsetPreset Put(MoveOffsetConfiguration configuration, string name, double horizontal, double vertical)
        {
            name = (name ?? "").Trim();
            ValidateName(name);
            Validation.Require(IsDistance(horizontal) && IsDistance(vertical), "Las distancias no son válidas.");
            var preset = configuration.Presets.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (preset == null)
            {
                Validation.Require(configuration.Presets.Count < MaxPresets, "Ya hay " + MaxPresets + " desplazamientos guardados. Elimina alguno primero.");
                configuration.Presets.Add(preset = new MoveOffsetPreset());
            }
            preset.Name = name; preset.Horizontal = horizontal; preset.Vertical = vertical;
            return preset;
        }

        /// <summary>Imports another file: its saved displacements are added (same names are replaced) and its values become current.</summary>
        public static int Merge(MoveOffsetConfiguration target, MoveOffsetConfiguration imported)
        {
            Validate(imported);
            var copy = Deserialize(Serialize(target));
            foreach (var preset in imported.Presets) Put(copy, preset.Name, preset.Horizontal, preset.Vertical);
            copy.Horizontal = imported.Horizontal; copy.Vertical = imported.Vertical;
            Validate(copy);
            target.Presets = copy.Presets; target.Horizontal = copy.Horizontal; target.Vertical = copy.Vertical;
            return imported.Presets.Count;
        }

        public static string Serialize(MoveOffsetConfiguration configuration)
        {
            Validate(configuration);
            string json = JsonFiles.Write(configuration);
            Validation.Require(System.Text.Encoding.UTF8.GetByteCount(json) <= MaxBytes, "La configuración de mover supera el tamaño permitido.");
            return json;
        }

        public static MoveOffsetConfiguration Deserialize(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            Validation.Require(System.Text.Encoding.UTF8.GetByteCount(json) <= MaxBytes, "La configuración de mover supera el tamaño permitido.");
            using (var reader = new StringReader(json))
            {
                var configuration = JsonFiles.Read<MoveOffsetConfiguration>(reader, ValidateJson, RequiredKeys);
                Validate(configuration);
                return configuration;
            }
        }

        public static void Save(string path, MoveOffsetConfiguration configuration) => JsonFiles.AtomicWrite(path, Serialize(configuration));

        public static MoveOffsetConfiguration Load(string path)
        {
            var configuration = JsonFiles.Read<MoveOffsetConfiguration>(path, MaxBytes, ValidateJson, RequiredKeys);
            Validate(configuration);
            return configuration;
        }

        private static bool IsDistance(double value) => !double.IsNaN(value) && !double.IsInfinity(value) && Math.Abs(value) <= MaxMeters;

        private static bool IsNumber(JToken token) => token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer);

        private static void ValidateJson(JObject json)
        {
            var presets = json["Presets"] as JArray;
            Validation.Require(json.Count == RequiredKeys.Length && json["Format"].Type == JTokenType.String && json["Version"].Type == JTokenType.Integer
                && IsNumber(json["Horizontal"]) && IsNumber(json["Vertical"]) && presets != null, "La estructura del JSON de mover no es válida.");
            for (int index = 0; index < presets.Count; index++)
            {
                var preset = presets[index] as JObject;
                Validation.Require(preset != null && preset.Count == 3 && preset["Name"] != null && preset["Name"].Type == JTokenType.String
                    && IsNumber(preset["Horizontal"]) && IsNumber(preset["Vertical"]),
                    "El desplazamiento guardado " + (index + 1) + " tiene campos desconocidos, incompletos o de tipo incorrecto.");
            }
        }
    }
}
