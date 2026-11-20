using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RevitCsvBridge.Core
{
    public static class RoomFinishActions
    {
        public const string Created = "creado";
        public const string Skipped = "saltado";
        public const string Error = "error";
    }

    public enum RoomFinishReportKind
    {
        Floor,
        Ceiling
    }

    public sealed class RoomFinishCsvIssue
    {
        public int RecordNumber { get; set; }
        public string RoomNumber { get; set; }
        public string Message { get; set; }
    }

    public sealed class RoomFinishReportRow
    {
        public string RoomNumber { get; set; }
        public string RoomName { get; set; }
        public string Action { get; set; }
        public string Reason { get; set; }
        public string HostId { get; set; }
        public string RoomAreaSquareMeters { get; set; }
        public string HostAreaSquareMeters { get; set; }
        public string HeightMeters { get; set; }
    }

    /// <summary>
    /// CSV de acabados por room. La columna numero_room es obligatoria.
    /// tipo_piso, tipo_cielo y altura_m son opcionales: cada comando exige las suyas
    /// y deja en paz las columnas del otro.
    /// </summary>
    public sealed class RoomFinishCsvTable
    {
        private readonly Dictionary<string, string> _floors = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _floorProblems = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, CeilingAssignment> _ceilings = new Dictionary<string, CeilingAssignment>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _ceilingProblems = new Dictionary<string, string>(StringComparer.Ordinal);

        public char Delimiter { get; internal set; }
        public bool HasFloorTypeColumn { get; internal set; }
        public bool HasCeilingTypeColumn { get; internal set; }
        public bool HasHeightColumn { get; internal set; }
        public List<RoomFinishCsvIssue> Issues { get; internal set; }

        public bool TryGetFloor(string roomNumber, out string floorTypeName)
        {
            floorTypeName = null;
            if (string.IsNullOrEmpty(roomNumber)) return false;
            return _floors.TryGetValue(roomNumber, out floorTypeName);
        }

        public string FloorProblem(string roomNumber)
        {
            string message;
            if (string.IsNullOrEmpty(roomNumber) || !_floorProblems.TryGetValue(roomNumber, out message)) return null;
            return message;
        }

        public bool TryGetCeiling(string roomNumber, out string ceilingTypeName, out double heightMeters)
        {
            ceilingTypeName = null;
            heightMeters = 0;
            CeilingAssignment assignment;
            if (string.IsNullOrEmpty(roomNumber) || !_ceilings.TryGetValue(roomNumber, out assignment)) return false;
            ceilingTypeName = assignment.TypeName;
            heightMeters = assignment.HeightMeters;
            return true;
        }

        public string CeilingProblem(string roomNumber)
        {
            string message;
            if (string.IsNullOrEmpty(roomNumber) || !_ceilingProblems.TryGetValue(roomNumber, out message)) return null;
            return message;
        }

        internal void RememberFloor(string roomNumber, string floorTypeName)
        {
            _floors[roomNumber] = floorTypeName;
        }

        internal void ForgetFloor(string roomNumber)
        {
            _floors.Remove(roomNumber);
            _floorProblems[roomNumber] = "el CSV asigna más de un tipo de piso a este room";
        }

        internal void RememberCeiling(string roomNumber, string ceilingTypeName, double heightMeters)
        {
            _ceilings[roomNumber] = new CeilingAssignment { TypeName = ceilingTypeName, HeightMeters = heightMeters };
        }

        internal void ForgetCeiling(string roomNumber, string message)
        {
            _ceilings.Remove(roomNumber);
            _ceilingProblems[roomNumber] = message;
        }

        internal bool HasFloor(string roomNumber)
        {
            return _floors.ContainsKey(roomNumber);
        }

        internal bool HasCeiling(string roomNumber)
        {
            return _ceilings.ContainsKey(roomNumber);
        }

        internal CeilingAssignment Ceiling(string roomNumber)
        {
            return _ceilings[roomNumber];
        }

        internal sealed class CeilingAssignment
        {
            public string TypeName;
            public double HeightMeters;
        }
    }

    public static class RoomFinishCsv
    {
        public const string RoomNumberColumn = "numero_room";
        public const string FloorTypeColumn = "tipo_piso";
        public const string CeilingTypeColumn = "tipo_cielo";
        public const string HeightColumn = "altura_m";

        public static string ReadUtf8(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Falta la ruta del CSV.", "path");
            var encoding = new UTF8Encoding(true, true);
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(stream, encoding, true))
                return reader.ReadToEnd();
        }

        public static char DetectDelimiter(string csv)
        {
            if (csv == null) throw new ArgumentNullException("csv");
            int start = csv.Length > 0 && csv[0] == '\uFEFF' ? 1 : 0;
            int commas = 0, semicolons = 0;
            bool quoted = false;
            for (int i = start; i < csv.Length; i++)
            {
                char c = csv[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < csv.Length && csv[i + 1] == '"') i++;
                        else quoted = false;
                    }
                    continue;
                }
                if (c == '"') { quoted = true; continue; }
                if (c == '\n' || c == '\r') break;
                if (c == ',') commas++;
                else if (c == ';') semicolons++;
            }
            if (semicolons > commas) return ';';
            if (commas > semicolons) return ',';
            bool semicolonFits = HeaderHasRoomNumber(csv, ';');
            bool commaFits = HeaderHasRoomNumber(csv, ',');
            if (semicolonFits && !commaFits) return ';';
            return ',';
        }

        /// <summary>
        /// Acepta 2.70 y 2,70. Más de un separador decimal se rechaza.
        /// Con separador de columnas ';', la coma decimal queda dentro del campo.
        /// Con separador ',', la coma decimal tiene que ir entre comillas.
        /// </summary>
        public static bool TryParseHeightMeters(string text, out double meters)
        {
            meters = 0;
            if (text == null) return false;
            text = text.Trim();
            if (text.Length == 0) return false;
            int commas = 0, dots = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ',') commas++;
                else if (text[i] == '.') dots++;
            }
            if (commas + dots > 1) return false;
            double value;
            if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) return false;
            meters = value;
            return true;
        }

        public static RoomFinishCsvTable Parse(string csv)
        {
            if (csv == null) throw new ArgumentNullException("csv");
            char delimiter = DetectDelimiter(csv);
            var records = CsvCodec.Parse(csv, delimiter);
            if (records.Count == 0) throw new FormatException("El CSV no tiene encabezados.");
            var header = records[0];
            int roomCol = FindColumn(header, RoomNumberColumn);
            int floorCol = FindColumn(header, FloorTypeColumn);
            int ceilingCol = FindColumn(header, CeilingTypeColumn);
            int heightCol = FindColumn(header, HeightColumn);
            if (roomCol < 0) throw new FormatException("El CSV debe incluir la columna numero_room.");
            if (CountColumn(header, RoomNumberColumn) != 1
                || (floorCol >= 0 && CountColumn(header, FloorTypeColumn) != 1)
                || (ceilingCol >= 0 && CountColumn(header, CeilingTypeColumn) != 1)
                || (heightCol >= 0 && CountColumn(header, HeightColumn) != 1))
                throw new FormatException("Hay una columna numero_room, tipo_piso, tipo_cielo o altura_m repetida.");

            var table = new RoomFinishCsvTable
            {
                Delimiter = delimiter,
                HasFloorTypeColumn = floorCol >= 0,
                HasCeilingTypeColumn = ceilingCol >= 0,
                HasHeightColumn = heightCol >= 0,
                Issues = new List<RoomFinishCsvIssue>()
            };
            for (int i = 1; i < records.Count; i++)
            {
                var record = records[i];
                if (IsBlank(record)) continue;
                int recordNumber = i + 1;
                string roomNumber = Cell(record, roomCol).Trim();
                if (roomNumber.Length == 0)
                {
                    table.Issues.Add(Issue(recordNumber, "", "La fila no tiene numero_room."));
                    continue;
                }
                if (floorCol >= 0) ReadFloor(table, record, floorCol, recordNumber, roomNumber);
                if (ceilingCol >= 0 || heightCol >= 0) ReadCeiling(table, record, ceilingCol, heightCol, recordNumber, roomNumber);
            }
            return table;
        }

        public static string WriteReport(IEnumerable<RoomFinishReportRow> rows, RoomFinishReportKind kind)
        {
            if (rows == null) throw new ArgumentNullException("rows");
            bool ceiling = kind == RoomFinishReportKind.Ceiling;
            var table = new List<List<string>>();
            var header = new List<string>
            {
                "numero_room", "nombre", "accion", "motivo",
                ceiling ? "id_cielo" : "id_piso",
                "area_room_m2",
                ceiling ? "area_cielo_m2" : "area_piso_m2"
            };
            if (ceiling) header.Add("altura_m");
            table.Add(header);
            foreach (var row in rows)
            {
                if (row == null) throw new ArgumentNullException("rows");
                var line = new List<string>
                {
                    row.RoomNumber ?? "",
                    row.RoomName ?? "",
                    row.Action ?? "",
                    row.Reason ?? "",
                    row.HostId ?? "",
                    row.RoomAreaSquareMeters ?? "",
                    row.HostAreaSquareMeters ?? ""
                };
                if (ceiling) line.Add(row.HeightMeters ?? "");
                table.Add(line);
            }
            return CsvCodec.Write(table, ',');
        }

        public static void SaveReport(string path, IEnumerable<RoomFinishReportRow> rows, RoomFinishReportKind kind)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Falta la ruta del reporte.", "path");
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, WriteReport(rows, kind), new UTF8Encoding(true));
        }

        private static void ReadFloor(RoomFinishCsvTable table, List<string> record, int floorCol, int recordNumber, string roomNumber)
        {
            string floorType = Cell(record, floorCol).Trim();
            if (floorType.Length == 0) return;
            if (table.FloorProblem(roomNumber) != null) return;
            string current;
            if (!table.TryGetFloor(roomNumber, out current))
            {
                table.RememberFloor(roomNumber, floorType);
                return;
            }
            if (string.Equals(current, floorType, StringComparison.Ordinal)) return;
            table.ForgetFloor(roomNumber);
            table.Issues.Add(Issue(recordNumber, roomNumber, "El room " + roomNumber + " tiene más de un tipo_piso."));
        }

        private static void ReadCeiling(RoomFinishCsvTable table, List<string> record, int ceilingCol, int heightCol, int recordNumber, string roomNumber)
        {
            string ceilingType = ceilingCol >= 0 ? Cell(record, ceilingCol).Trim() : "";
            string heightText = heightCol >= 0 ? Cell(record, heightCol).Trim() : "";
            if (ceilingType.Length == 0 && heightText.Length == 0) return;
            if (table.CeilingProblem(roomNumber) != null) return;

            string problem = null;
            double height = 0;
            if (ceilingType.Length == 0) problem = "tipo_cielo vacío";
            else if (heightText.Length == 0) problem = "altura_m vacía";
            else if (!TryParseHeightMeters(heightText, out height)) problem = "altura_m inválida";
            if (problem != null)
            {
                table.ForgetCeiling(roomNumber, problem);
                table.Issues.Add(Issue(recordNumber, roomNumber, "Room " + roomNumber + ": " + problem + "."));
                return;
            }
            if (!table.HasCeiling(roomNumber))
            {
                table.RememberCeiling(roomNumber, ceilingType, height);
                return;
            }
            var current = table.Ceiling(roomNumber);
            if (string.Equals(current.TypeName, ceilingType, StringComparison.Ordinal) && Math.Abs(current.HeightMeters - height) <= 1e-6) return;
            table.ForgetCeiling(roomNumber, "el CSV asigna más de un falso cielo raso a este room");
            table.Issues.Add(Issue(recordNumber, roomNumber, "El room " + roomNumber + " tiene más de un tipo_cielo o altura_m."));
        }

        private static bool HeaderHasRoomNumber(string csv, char delimiter)
        {
            try
            {
                var records = CsvCodec.Parse(csv, delimiter);
                return records.Count > 0 && FindColumn(records[0], RoomNumberColumn) >= 0;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static int FindColumn(List<string> header, string name)
        {
            for (int i = 0; i < header.Count; i++)
                if (string.Equals(header[i].Trim(), name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static int CountColumn(List<string> header, string name)
        {
            int count = 0;
            for (int i = 0; i < header.Count; i++)
                if (string.Equals(header[i].Trim(), name, StringComparison.OrdinalIgnoreCase)) count++;
            return count;
        }

        private static string Cell(List<string> record, int index)
        {
            return index >= 0 && index < record.Count && record[index] != null ? record[index] : "";
        }

        private static bool IsBlank(List<string> record)
        {
            for (int i = 0; i < record.Count; i++)
                if (!string.IsNullOrWhiteSpace(record[i])) return false;
            return true;
        }

        private static RoomFinishCsvIssue Issue(int recordNumber, string roomNumber, string message)
        {
            return new RoomFinishCsvIssue { RecordNumber = recordNumber, RoomNumber = roomNumber, Message = message };
        }
    }
}
