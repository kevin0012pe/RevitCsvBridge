using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace RevitCsvBridge.Core
{
    /// <summary>Read-only source of the long-format (one row per element or type and parameter) export.</summary>
    public interface ILongExportSource
    {
        /// <summary>Counts what would be exported without writing any file.</summary>
        LongExportEstimate EstimateLongExport(bool selectionOnly);
        /// <summary>Prepares the export. Nothing is written to the final path until the session is completed. Never modifies the model.</summary>
        ILongExportSession BeginLongExport(bool selectionOnly, string csvPath);
    }

    /// <summary>An export advanced in short slices so the caller can show progress and cancel between them.</summary>
    public interface ILongExportSession : IDisposable
    {
        /// <summary>Overall progress from 0 to 1.</summary>
        double Fraction { get; }
        string Stage { get; }
        long RowsWritten { get; }
        /// <summary>Works for about the given time. Returns true when the file is written and verified and <see cref="Complete"/> can be called.</summary>
        bool Step(int maxMilliseconds);
        /// <summary>Moves the verified CSV to its final path and writes the summary JSON.</summary>
        LongExportSummary Complete();
    }

    public sealed class LongExportBindingCategory
    {
        public string Id { get; set; } = "";
        public string Nombre { get; set; } = "";
    }

    /// <summary>A project or shared parameter and the categories it is bound to in the model.</summary>
    public sealed class LongExportBinding
    {
        public string Parametro { get; set; } = "";
        /// <summary>Same key as the ParametroClave column of the CSV.</summary>
        public string ParametroClave { get; set; } = "";
        public string ParametroGUID { get; set; } = "";
        public bool EsCompartido { get; set; }
        /// <summary>"ejemplar" or "tipo".</summary>
        public string Ambito { get; set; } = "";
        public string TipoDato { get; set; } = "";
        public bool? VariaEnGrupos { get; set; }
        public List<LongExportBindingCategory> Categorias { get; set; } = new List<LongExportBindingCategory>();
    }

    public sealed class LongExportUnboundParameter
    {
        public string Parametro { get; set; } = "";
        public string ParametroClave { get; set; } = "";
    }

    public sealed class LongExportEstimate
    {
        public int Instances { get; set; }
        public int Types { get; set; }
        public long Rows { get; set; }
        public int SelectedElements { get; set; }
    }

    /// <summary>One CSV row. Field names match the CSV headers.</summary>
    public sealed class LongExportRow
    {
        public string UniqueId = "", ElementId = "", EsTipo = "", TipoUniqueId = "", TipoElementId = "";
        public string CategoriaId = "", CategoriaNombre = "", Familia = "", NombreTipo = "";
        public string FaseCreacionId = "", FaseCreacionNombre = "", FaseDemolicionNombre = "";
        public string GrupoId = "", Workset = "", PropietarioActual = "", EditablePorMi = "";
        public string ModeloArchivo = "", Seleccionado = "", EjemplaresDelTipo = "";
        public string Parametro = "", ParametroClave = "", ParametroGUID = "", EsCompartido = "", Origen = "";
        public string StorageType = "", TipoDato = "", EsSiNo = "", SoloLectura = "", VariaEnGrupos = "", TieneValor = "";
        public string ValorCrudo = "", ValorMostrado = "", UnidadProyecto = "", ValorEnUnidadProyecto = "";

        internal string[] Fields() => new[]
        {
            UniqueId, ElementId, EsTipo, TipoUniqueId, TipoElementId, CategoriaId, CategoriaNombre, Familia, NombreTipo,
            FaseCreacionId, FaseCreacionNombre, FaseDemolicionNombre, GrupoId, Workset, PropietarioActual, EditablePorMi,
            ModeloArchivo, Seleccionado, EjemplaresDelTipo, Parametro, ParametroClave, ParametroGUID, EsCompartido, Origen,
            StorageType, TipoDato, EsSiNo, SoloLectura, VariaEnGrupos, TieneValor, ValorCrudo, ValorMostrado, UnidadProyecto, ValorEnUnidadProyecto
        };
    }

    /// <summary>Facts the model reader collects while it produces rows; read after the rows are consumed.</summary>
    public sealed class LongExportContext
    {
        public string RevitVersion { get; set; } = "";
        public string KebimskyVersion { get; set; } = "";
        public string ModelFile { get; set; } = "";
        public string ModelPath { get; set; } = "";
        public string Scope { get; set; } = "";
        public bool IsWorkshared { get; set; }
        public int ElementsScanned { get; set; }
        public int WarningCount { get; private set; }
        public List<string> Warnings { get; } = new List<string>();
        public const int MaxListedWarnings = 500;
        public void Warn(string message)
        {
            WarningCount++;
            if (Warnings.Count < MaxListedWarnings) Warnings.Add(message);
        }
        /// <summary>Project bindings of the exported parameters, read from the model before the rows.</summary>
        public List<LongExportBinding> Bindings { get; } = new List<LongExportBinding>();
        /// <summary>ParametroClave and name of every parameter that produced at least one row.</summary>
        public SortedDictionary<string, string> SeenParameters { get; } = new SortedDictionary<string, string>(StringComparer.Ordinal);
        public void Seen(string key, string name) { if (!SeenParameters.ContainsKey(key)) SeenParameters[key] = name; }
    }

    public sealed class LongExportSummary
    {
        public string Formato { get; set; } = "Kebimsky.ExportacionLarga/1";
        public string ExportId { get; set; } = "";
        public string FechaExportacion { get; set; } = "";
        public string VersionRevit { get; set; } = "";
        public string VersionKebimsky { get; set; } = "";
        public string ModeloArchivo { get; set; } = "";
        public string ModeloRuta { get; set; } = "";
        public string Alcance { get; set; } = "";
        public bool ModeloCompartido { get; set; }
        public string ArchivoCsv { get; set; } = "";
        public string Separador { get; set; } = ";";
        public string Codificacion { get; set; } = "UTF-8 con BOM";
        public string Sha256Csv { get; set; } = "";
        public long BytesCsv { get; set; }
        public List<string> Columnas { get; set; } = new List<string>();
        public int ElementosRevisados { get; set; }
        public int Ejemplares { get; set; }
        public int Tipos { get; set; }
        public long Filas { get; set; }
        public long FilasSinValor { get; set; }
        public long FilasSoloLectura { get; set; }
        public SortedDictionary<string, long> FilasPorStorageType { get; set; } = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public List<string> Comprobaciones { get; set; } = new List<string>();
        public int TotalAdvertencias { get; set; }
        public List<string> Advertencias { get; set; } = new List<string>();
        /// <summary>Which categories each exported project or shared parameter is bound to, and whether per instance or per type.</summary>
        public List<LongExportBinding> VinculosDeParametros { get; set; } = new List<LongExportBinding>();
        /// <summary>Parameters with rows in the CSV that are not project bindings: they come from the family or are built in.</summary>
        public List<LongExportUnboundParameter> ParametrosSinVinculoDeProyecto { get; set; } = new List<LongExportUnboundParameter>();
        [JsonIgnore] public string CsvPath { get; set; } = "";
        [JsonIgnore] public string SummaryPath { get; set; } = "";
    }

    /// <summary>Streams the long-format CSV to disk, re-reads it to verify it, and writes the summary JSON.</summary>
    public static class LongExportWriter
    {
        public const char Delimiter = ';';
        public const string TypeLabel = "tipo";
        public const string InstanceLabel = "ejemplar";
        /// <summary>ParametroClave of the single row written for an instance whose exported parameters all live in its type.</summary>
        public const string NoInstanceParametersKey = "(sin parametros de ejemplar)";

        public static readonly IReadOnlyList<string> Headers = new[]
        {
            "UniqueId", "ElementId", "EsTipo", "TipoUniqueId", "TipoElementId", "CategoriaId", "CategoriaNombre", "Familia", "NombreTipo",
            "FaseCreacionId", "FaseCreacionNombre", "FaseDemolicionNombre", "GrupoId", "Workset", "PropietarioActual", "EditablePorMi",
            "ModeloArchivo", "Seleccionado", "EjemplaresDelTipo", "Parametro", "ParametroClave", "ParametroGUID", "EsCompartido", "Origen",
            "StorageType", "TipoDato", "EsSiNo", "SoloLectura", "VariaEnGrupos", "TieneValor", "ValorCrudo", "ValorMostrado", "UnidadProyecto", "ValorEnUnidadProyecto"
        };
        public static string SummaryPathFor(string csvPath) => Path.ChangeExtension(Path.GetFullPath(csvPath), ".resumen.json");

        /// <param name="rows">Rows already ordered by UniqueId and then by parameter. Consumed once, lazily.</param>
        public static LongExportSummary Write(string csvPath, IEnumerable<LongExportRow> rows, LongExportContext context)
        {
            using (var job = new LongExportJob(csvPath, rows, context, 0))
            {
                while (!job.Step(int.MaxValue)) { }
                return job.Complete();
            }
        }

        internal static void WriteRecord(TextWriter writer, IReadOnlyList<string> fields)
        {
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) writer.Write(Delimiter);
                string value = fields[i] ?? "";
                // RFC 4180 quoting; leading or trailing whitespace is quoted too so no reader trims it.
                bool quote = value.IndexOfAny(new[] { Delimiter, '"', '\r', '\n' }) >= 0 ||
                    (value.Length > 0 && (char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[value.Length - 1])));
                if (quote) { writer.Write('"'); writer.Write(value.Replace("\"", "\"\"")); writer.Write('"'); }
                else writer.Write(value);
            }
            writer.Write("\r\n");
        }

        /// <summary>Streaming RFC 4180 reader for the fixed delimiter.</summary>
        public static IEnumerable<List<string>> ReadRecords(TextReader reader)
        {
            var record = new List<string>(); var field = new StringBuilder();
            bool quoted = false, any = false;
            int next;
            while ((next = reader.Read()) >= 0)
            {
                char c = (char)next;
                if (quoted)
                {
                    if (c != '"') { field.Append(c); continue; }
                    if (reader.Peek() == '"') { reader.Read(); field.Append('"'); }
                    else quoted = false;
                    continue;
                }
                any = true;
                if (c == '"' && field.Length == 0) quoted = true;
                else if (c == Delimiter) { record.Add(field.ToString()); field.Clear(); }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && reader.Peek() == '\n') reader.Read();
                    record.Add(field.ToString()); field.Clear();
                    yield return record;
                    record = new List<string>(); any = false;
                }
                else field.Append(c);
            }
            Validation.Require(!quoted, "Comprobación: campo entre comillas sin cierre.");
            if (any) { record.Add(field.ToString()); yield return record; }
        }
    }

    /// <summary>
    ///     Writes the long-format CSV to a temporary file in slices, re-reads it to verify it and, on completion,
    ///     moves it to its final path and writes the summary JSON. Disposing before completion leaves no file behind.
    /// </summary>
    public sealed class LongExportJob : ILongExportSession
    {
        private enum Phase { Writing, Hashing, Verifying, Ready, Completed }
        private static readonly IReadOnlyList<string> Headers = LongExportWriter.Headers;
        private static readonly int UniqueIdIndex = IndexOf("UniqueId"), IsTypeIndex = IndexOf("EsTipo"), TypeUniqueIdIndex = IndexOf("TipoUniqueId"),
            KeyIndex = IndexOf("ParametroClave"), OriginIndex = IndexOf("Origen"), StorageIndex = IndexOf("StorageType"),
            ReadOnlyIndex = IndexOf("SoloLectura"), HasValueIndex = IndexOf("TieneValor"), RawIndex = IndexOf("ValorCrudo");
        private static int IndexOf(string header) => Headers.ToList().IndexOf(header);

        private readonly string _csv, _summaryPath, _temporary;
        private readonly LongExportContext _context;
        private readonly long _expectedRows;
        private readonly LongExportSummary _summary = new LongExportSummary();
        private Phase _phase = Phase.Writing;
        private IEnumerator<LongExportRow> _rows;
        private StreamWriter _writer;
        private SHA256 _sha;
        private FileStream _hashStream;
        private byte[] _buffer;
        private StreamReader _reader;
        private IEnumerator<List<string>> _records;
        private long _written, _bytes, _hashed, _line;
        // Verification state.
        private readonly HashSet<string> _typesWithRows = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _referencedTypes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _currentKeys = new HashSet<string>(StringComparer.Ordinal);
        private string _currentId;
        private int _instances;

        /// <param name="rows">Rows already ordered by UniqueId and then by parameter. Consumed once, lazily, inside <see cref="Step"/>.</param>
        /// <param name="expectedRows">Estimated row count, used only for the progress fraction; 0 when unknown.</param>
        public LongExportJob(string csvPath, IEnumerable<LongExportRow> rows, LongExportContext context, long expectedRows)
        {
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _csv = Path.GetFullPath(csvPath); _summaryPath = LongExportWriter.SummaryPathFor(_csv);
            Validation.Require(!string.Equals(_csv, _summaryPath, StringComparison.OrdinalIgnoreCase), "Seleccione un nombre con extensión .csv.");
            _expectedRows = expectedRows;
            _temporary = _csv + "." + Guid.NewGuid().ToString("N") + ".tmp";
            _writer = new StreamWriter(new FileStream(_temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16), new UTF8Encoding(true), 1 << 16);
            try
            {
                LongExportWriter.WriteRecord(_writer, Headers);
                _rows = rows.GetEnumerator();
            }
            catch { Dispose(); throw; }
        }

        public long RowsWritten => _written;
        /// <summary>True while rows are still being pulled from the model reader.</summary>
        public bool ReadingModel => _phase == Phase.Writing;

        public string Stage
        {
            get
            {
                switch (_phase)
                {
                    case Phase.Writing: return "Leyendo el modelo";
                    case Phase.Hashing: return "Calculando la huella del archivo";
                    case Phase.Verifying: return "Comprobando el archivo";
                    default: return "Finalizando";
                }
            }
        }

        private double _reached;
        /// <summary>Never decreases, also across the rounding at stage boundaries.</summary>
        public double Fraction => _reached = Math.Max(_reached, CurrentFraction);

        private double CurrentFraction
        {
            get
            {
                switch (_phase)
                {
                    case Phase.Writing: return _expectedRows <= 0 ? 0 : 0.80 * Math.Min(1.0, (double)_written / _expectedRows);
                    case Phase.Hashing: return 0.80 + 0.05 * (_bytes <= 0 ? 1.0 : Math.Min(1.0, (double)_hashed / _bytes));
                    case Phase.Verifying: return 0.85 + 0.15 * (_written <= 0 ? 1.0 : Math.Min(1.0, (double)_summary.Filas / _written));
                    default: return 1.0;
                }
            }
        }

        public bool Step(int maxMilliseconds)
        {
            if (_phase == Phase.Completed) throw new InvalidOperationException("La exportación ya terminó.");
            var watch = Stopwatch.StartNew();
            while (_phase != Phase.Ready)
            {
                switch (_phase)
                {
                    case Phase.Writing: WriteNext(); break;
                    case Phase.Hashing: HashNext(); break;
                    case Phase.Verifying: VerifyNext(); break;
                }
                if (watch.ElapsedMilliseconds >= maxMilliseconds) break;
            }
            return _phase == Phase.Ready;
        }

        private void WriteNext()
        {
            if (_rows.MoveNext())
            {
                var row = _rows.Current;
                if (row == null) throw new InvalidOperationException("La lectura del modelo produjo una fila nula.");
                LongExportWriter.WriteRecord(_writer, row.Fields());
                _written++;
                return;
            }
            _rows.Dispose(); _rows = null;
            _writer.Dispose(); _writer = null;
            _hashStream = new FileStream(_temporary, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            _bytes = _hashStream.Length; _summary.BytesCsv = _bytes;
            _sha = SHA256.Create(); _buffer = new byte[1 << 20];
            _phase = Phase.Hashing;
        }

        private void HashNext()
        {
            int read = _hashStream.Read(_buffer, 0, _buffer.Length);
            if (read > 0) { _sha.TransformBlock(_buffer, 0, read, null, 0); _hashed += read; return; }
            _sha.TransformFinalBlock(_buffer, 0, 0);
            _summary.Sha256Csv = BitConverter.ToString(_sha.Hash).Replace("-", "").ToLowerInvariant();
            _sha.Dispose(); _sha = null; _hashStream.Dispose(); _hashStream = null; _buffer = null;
            _reader = new StreamReader(_temporary, new UTF8Encoding(false, true), true, 1 << 16);
            _records = LongExportWriter.ReadRecords(_reader).GetEnumerator();
            _phase = Phase.Verifying;
        }

        /// <summary>Re-reads the written file: structure, counts, ordering, duplicate keys and internal consistency.</summary>
        private void VerifyNext()
        {
            if (!_records.MoveNext()) { FinishVerification(); return; }
            var record = _records.Current;
            _line++;
            Validation.Require(record.Count == Headers.Count, "Comprobación: el registro " + _line + " tiene " + record.Count + " campos y se esperaban " + Headers.Count + ".");
            if (_line == 1)
            {
                Validation.Require(record.SequenceEqual(Headers), "Comprobación: la cabecera escrita no coincide.");
                return;
            }
            string id = record[UniqueIdIndex];
            Validation.Require(id.Length > 0, "Comprobación: registro " + _line + " sin UniqueId.");
            if (!string.Equals(id, _currentId, StringComparison.Ordinal))
            {
                Validation.Require(_currentId == null || string.CompareOrdinal(_currentId, id) < 0, "Comprobación: las filas no están ordenadas por UniqueId (registro " + _line + ").");
                _currentId = id; _currentKeys.Clear();
                if (record[IsTypeIndex] == LongExportWriter.TypeLabel) _typesWithRows.Add(id); else _instances++;
            }
            Validation.Require(_currentKeys.Add(record[OriginIndex] + "|" + record[KeyIndex]), "Comprobación: clave repetida en el registro " + _line + " (" + id + ", " + record[KeyIndex] + ").");
            if (record[IsTypeIndex] != LongExportWriter.TypeLabel && record[TypeUniqueIdIndex].Length > 0) _referencedTypes.Add(record[TypeUniqueIdIndex]);
            bool hasValue = record[HasValueIndex] == "true";
            Validation.Require(hasValue || record[HasValueIndex] == "false", "Comprobación: TieneValor no válido en el registro " + _line + ".");
            Validation.Require(hasValue || record[RawIndex].Length == 0, "Comprobación: registro " + _line + " sin valor pero con ValorCrudo.");
            if (!hasValue) _summary.FilasSinValor++;
            if (record[ReadOnlyIndex] == "true") _summary.FilasSoloLectura++;
            _summary.FilasPorStorageType.TryGetValue(record[StorageIndex], out long count);
            _summary.FilasPorStorageType[record[StorageIndex]] = count + 1;
            _summary.Filas++;
        }

        private void FinishVerification()
        {
            _records.Dispose(); _records = null; _reader.Dispose(); _reader = null;
            Validation.Require(_line >= 1, "Comprobación: el archivo escrito no tiene cabecera.");
            Validation.Require(_summary.Filas == _written, "Comprobación: se escribieron " + _written + " filas y se releyeron " + _summary.Filas + ".");
            _summary.Ejemplares = _instances; _summary.Tipos = _typesWithRows.Count;
            _summary.Comprobaciones.Add("Filas releídas del archivo = filas escritas (" + _written.ToString(CultureInfo.InvariantCulture) + ").");
            _summary.Comprobaciones.Add("Todos los registros tienen " + Headers.Count + " campos.");
            _summary.Comprobaciones.Add("Filas ordenadas por UniqueId y sin claves repetidas (UniqueId + Origen + ParametroClave).");
            _summary.Comprobaciones.Add("Ninguna fila sin valor tiene ValorCrudo.");
            int typesWithoutRows = _referencedTypes.Count(type => !_typesWithRows.Contains(type));
            _summary.Comprobaciones.Add(typesWithoutRows == 0
                ? "Todos los tipos referenciados por ejemplares tienen filas propias o no tienen parámetros CSRT/COBie."
                : typesWithoutRows.ToString(CultureInfo.InvariantCulture) + " tipos referenciados no tienen filas porque no tienen parámetros CSRT/COBie.");
            _phase = Phase.Ready;
        }

        public LongExportSummary Complete()
        {
            if (_phase != Phase.Ready) throw new InvalidOperationException("La exportación no ha terminado de escribirse y comprobarse.");
            var summary = _summary;
            summary.ExportId = Guid.NewGuid().ToString("D");
            summary.FechaExportacion = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
            summary.VersionRevit = _context.RevitVersion; summary.VersionKebimsky = _context.KebimskyVersion;
            summary.ModeloArchivo = _context.ModelFile; summary.ModeloRuta = _context.ModelPath;
            summary.Alcance = _context.Scope; summary.ModeloCompartido = _context.IsWorkshared;
            summary.ArchivoCsv = Path.GetFileName(_csv); summary.Columnas = Headers.ToList();
            summary.ElementosRevisados = _context.ElementsScanned;
            summary.TotalAdvertencias = _context.WarningCount; summary.Advertencias = _context.Warnings.ToList();
            if (_context.WarningCount > _context.Warnings.Count)
                summary.Advertencias.Add("… y " + (_context.WarningCount - _context.Warnings.Count).ToString(CultureInfo.InvariantCulture) + " advertencias más.");
            summary.VinculosDeParametros = _context.Bindings
                .OrderBy(b => b.Parametro, StringComparer.Ordinal).ThenBy(b => b.ParametroClave, StringComparer.Ordinal).ToList();
            var bound = new HashSet<string>(_context.Bindings.Select(b => b.ParametroClave), StringComparer.Ordinal);
            summary.ParametrosSinVinculoDeProyecto = _context.SeenParameters.Where(p => !bound.Contains(p.Key))
                .Select(p => new LongExportUnboundParameter { Parametro = p.Value, ParametroClave = p.Key })
                .OrderBy(p => p.Parametro, StringComparer.Ordinal).ThenBy(p => p.ParametroClave, StringComparer.Ordinal).ToList();
            if (File.Exists(_csv)) File.Delete(_csv);
            File.Move(_temporary, _csv);
            File.WriteAllText(_summaryPath, JsonConvert.SerializeObject(summary, Formatting.Indented), new UTF8Encoding(false));
            summary.CsvPath = _csv; summary.SummaryPath = _summaryPath;
            _phase = Phase.Completed;
            return summary;
        }

        public void Dispose()
        {
            try
            {
                _rows?.Dispose(); _rows = null;
                _writer?.Dispose(); _writer = null;
                _sha?.Dispose(); _sha = null;
                _hashStream?.Dispose(); _hashStream = null;
                _records?.Dispose(); _records = null;
                _reader?.Dispose(); _reader = null;
                if (File.Exists(_temporary)) File.Delete(_temporary);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }
    }
}
