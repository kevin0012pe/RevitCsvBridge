using System;
using System.Collections.Generic;
using System.Text;

namespace RevitCsvBridge.Core
{
    /// <summary>Bounded RFC 4180 field quoting; accepts CRLF and LF record endings.</summary>
    public static class CsvCodec
    {
        public static List<List<string>> Parse(string csv, char delimiter)
        {
            Validation.Delimiter(delimiter.ToString());
            Validation.Require(csv != null && csv.Length <= Validation.MaxCsvLength, "El CSV supera el límite de 64 MiB o es nulo.");
            Validation.Require(Encoding.UTF8.GetByteCount(csv) <= Validation.MaxCsvLength, "El CSV supera el límite de 64 MiB UTF-8.");
            var rows = new List<List<string>>();
            var row = new List<string>();
            var value = new StringBuilder();
            bool quoted = false, closed = false, started = false, pendingRow = false;
            int fieldCount = 0;
            int begin = csv.Length > 0 && csv[0] == '\uFEFF' ? 1 : 0;
            Action addField = () =>
            {
                Validation.Require(row.Count < Validation.MaxColumns + 3, "El CSV contiene demasiadas columnas.");
                Validation.Require(++fieldCount <= 2000000, "El CSV supera el límite de dos millones de celdas; divida la exportación.");
                row.Add(value.ToString()); value.Clear(); closed = false; started = false;
            };
            Action addRow = () =>
            {
                addField();
                Validation.Require(rows.Count < Validation.MaxRows + 1, "El CSV contiene demasiadas filas.");
                rows.Add(row); row = new List<string>(); pendingRow = false;
            };
            for (int i = begin; i < csv.Length; i++)
            {
                char c = csv[i];
                Validation.Require(c != '\0', "El CSV contiene un carácter nulo.");
                pendingRow = true;
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < csv.Length && csv[i + 1] == '"') { value.Append('"'); i++; }
                        else { quoted = false; closed = true; }
                    }
                    else value.Append(c);
                }
                else if (c == delimiter) addField();
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r')
                    {
                        Validation.Require(i + 1 < csv.Length && csv[i + 1] == '\n', "Un retorno de carro fuera de comillas debe ir seguido de un salto de línea.");
                        i++;
                    }
                    addRow();
                }
                else if (c == '"')
                {
                    Validation.Require(!started && !closed && value.Length == 0, "Comillas dentro de un campo sin escapar.");
                    quoted = true; started = true;
                }
                else
                {
                    Validation.Require(!closed, "Contenido después del cierre de comillas.");
                    value.Append(c); started = true;
                }
                Validation.Require(value.Length <= Validation.MaxFieldLength, "Un campo supera el límite de 256 KiB.");
            }
            Validation.Require(!quoted, "Campo entre comillas sin cierre.");
            if (pendingRow || row.Count > 0 || started || closed) addRow();
            return rows;
        }

        public static string Write(IEnumerable<IEnumerable<string>> rows, char delimiter)
        {
            Validation.Delimiter(delimiter.ToString());
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            var output = new StringBuilder();
            int rowCount = 0;
            int fieldCount = 0;
            foreach (var row in rows)
            {
                Validation.Require(row != null && ++rowCount <= Validation.MaxRows + 1, "Fila nula o demasiadas filas.");
                int columns = 0;
                foreach (var value in row)
                {
                    Validation.Require(++columns <= Validation.MaxColumns + 3, "Demasiadas columnas.");
                    Validation.Require(++fieldCount <= 2000000, "El CSV supera el límite de dos millones de celdas; divida la exportación.");
                    Validation.Text(value, "Campo CSV", Validation.MaxFieldLength, true);
                    if (columns > 1) output.Append(delimiter);
                    if (value.IndexOfAny(new[] { delimiter, '"', '\r', '\n' }) >= 0) output.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
                    else output.Append(value);
                    Validation.Require(output.Length <= Validation.MaxCsvLength, "El CSV supera el límite de 64 MiB.");
                }
                Validation.Require(columns > 0, "Una fila debe tener al menos un campo.");
                output.Append("\r\n");
            }
            Validation.Require(output.Length <= Validation.MaxCsvLength, "El CSV supera el límite de 64 MiB.");
            var result = output.ToString();
            Validation.Require(Encoding.UTF8.GetByteCount(result) <= Validation.MaxCsvLength, "El CSV supera el límite de 64 MiB UTF-8.");
            return result;
        }
    }
}
