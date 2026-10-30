using System;
using System.Collections.Generic;

namespace RevitCsvBridge.Core
{
    public static class PresetStore
    {
        public static void Validate(Preset preset)
        {
            Validation.Require(preset != null && preset.SchemaVersion == 1, "Versión de preset no admitida; se requiere la versión 1.");
            Guid id;
            Validation.Require(Guid.TryParseExact(preset.Id, "D", out id) && id != Guid.Empty, "Identificador de preset no válido.");
            Validation.Text(preset.Name, "Nombre del preset", 256);
            Validation.Require(preset.CategoryKeys != null && preset.CategoryKeys.Count <= 1024, "Lista de categorías nula o demasiado grande.");
            var categories = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in preset.CategoryKeys)
            {
                Validation.Text(key, "Categoría", 256);
                Validation.Require(categories.Add(key), "Categoría repetida: " + key);
            }
            Validation.Delimiter(preset.Delimiter);
            Validation.Require(Enum.IsDefined(typeof(EmptyCellPolicy), preset.EmptyCellPolicy), "Política de celdas vacías no válida.");
            Validation.Columns(preset.Columns);
            FilterEngine.Validate(preset.Filter);
        }
        public static void Save(string path, Preset preset)
        {
            Validate(preset);
            JsonFiles.AtomicWrite(path, JsonFiles.Write(preset));
        }
        public static Preset Load(string path)
        {
            var preset = JsonFiles.Read<Preset>(path, 4 * 1024 * 1024, "SchemaVersion", "Id", "Name", "CategoryKeys", "Filter", "Columns", "Delimiter", "EmptyCellPolicy");
            Validate(preset);
            return preset;
        }
    }
}
