using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitCsvBridge.Core
{
    internal static class Validation
    {
        internal const int MaxRows = 100000;
        internal const int MaxColumns = 256;
        internal const int MaxFieldLength = 262144;
        internal const int MaxCsvLength = 64 * 1024 * 1024;
        internal static readonly string[] ReservedHeaders = { "__UniqueId", "__ModelKey", "__ExportId" };
        internal static void Require(bool condition, string message)
        {
            if (!condition) throw new FormatException(message);
        }
        internal static void Text(string value, string label, int max = 4096, bool allowEmpty = false)
        {
            Require(value != null && value.Length <= max && (allowEmpty || !string.IsNullOrWhiteSpace(value)) && value.IndexOf('\0') < 0,
                label + ": valor vacío, nulo, demasiado largo o con caracteres no válidos.");
        }
        internal static char Delimiter(string value)
        {
            Require(value == "," || value == ";" || value == "\t", "El separador debe ser coma, punto y coma o tabulación.");
            return value[0];
        }
        internal static void Definition(ParameterDefinition p, bool permitTaggedParameters = false)
        {
            Require(p != null, "Falta la definición del parámetro.");
            Text(p.Key, "Identificador del parámetro");
            Text(p.Name, "Nombre del parámetro");
            Require(Enum.IsDefined(typeof(ParameterScope), p.Scope) && Enum.IsDefined(typeof(ValueKind), p.Kind), "Ámbito o tipo de parámetro no válido.");
            Text(p.SpecId, "Especificación", 4096, true);
            Text(p.UnitId, "Unidad", 4096, true);
            Text(p.UnitLabel, "Etiqueta de unidad", 4096, true);
            string key = permitTaggedParameters && p.Key.StartsWith(FilterEngine.TaggedParameterPrefix, StringComparison.Ordinal)
                ? p.Key.Substring(FilterEngine.TaggedParameterPrefix.Length)
                : p.Key;
            bool valid = false;
            if (key.StartsWith("builtin:", StringComparison.Ordinal))
            {
                long id;
                valid = long.TryParse(key.Substring(8), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out id) && id < 0;
            }
            else if (key.StartsWith("shared:", StringComparison.Ordinal))
            {
                Guid guid;
                valid = Guid.TryParseExact(key.Substring(7), "D", out guid) && guid != Guid.Empty;
            }
            else if (key.StartsWith("project:", StringComparison.Ordinal)) valid = !string.IsNullOrWhiteSpace(key.Substring(8));
            else if (key.StartsWith("family:", StringComparison.Ordinal))
            {
                var parts = key.Substring(7).Split(':');
                long id;
                valid = parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[0]) && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
            }
            else valid = new[] { "$id", "$uniqueId", "$family", "$type", "$category" }.Contains(key) && p.Scope == ParameterScope.Instance;
            Require(valid, "Identificador de parámetro no válido: " + p.Key);
        }
        internal static void Columns(List<ExportColumn> columns)
        {
            Require(columns != null && columns.Count > 0 && columns.Count <= MaxColumns, "Seleccione entre 1 y 256 columnas.");
            var headers = new HashSet<string>(ReservedHeaders, StringComparer.OrdinalIgnoreCase);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var column in columns)
            {
                Require(column != null, "Columna nula.");
                Text(column.Header, "Encabezado", 256);
                Require(column.Header == column.Header.Trim() && column.Header.IndexOfAny(new[] { '\r', '\n', '\t' }) < 0, "El encabezado contiene espacios exteriores o saltos de línea.");
                Require(headers.Add(column.Header), "Encabezado duplicado o reservado: " + column.Header);
                Definition(column.Parameter);
                Require(identities.Add(column.Parameter.Identity), "Parámetro repetido en las columnas: " + column.Parameter.Identity);
            }
        }
        internal static bool SameDefinition(ParameterDefinition left, ParameterDefinition right)
        {
            return left.Identity == right.Identity && left.Kind == right.Kind && left.SpecId == right.SpecId && left.UnitId == right.UnitId;
        }
        internal static string Normalize(string value, ValueKind kind)
        {
            Text(value, "Valor", MaxFieldLength, true);
            if (kind == ValueKind.Text || kind == ValueKind.ElementReference) return value;
            var trimmed = value.Trim();
            if (kind == ValueKind.Boolean)
            {
                bool parsed;
                Require(bool.TryParse(trimmed, out parsed), "Se esperaba true o false.");
                return parsed ? "true" : "false";
            }
            if (kind == ValueKind.Integer)
            {
                int parsed;
                Require(int.TryParse(trimmed, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed), "Se esperaba un entero de 32 bits, sin separador de miles.");
                return parsed.ToString(CultureInfo.InvariantCulture);
            }
            double number;
            Require(double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && !double.IsNaN(number) && !double.IsInfinity(number), "Se esperaba un número finito con punto decimal, sin separador de miles.");
            return number.ToString("G17", CultureInfo.InvariantCulture);
        }
        internal static ParameterDefinition Clone(ParameterDefinition p)
        {
            return new ParameterDefinition { Key = p.Key, Name = p.Name, Scope = p.Scope, Kind = p.Kind, SpecId = p.SpecId, UnitId = p.UnitId, UnitLabel = p.UnitLabel };
        }
        internal static ExportColumn Clone(ExportColumn c) => new ExportColumn { Header = c.Header, Parameter = Clone(c.Parameter) };
    }
}
