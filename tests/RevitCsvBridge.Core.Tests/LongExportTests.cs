using System.Text;
using Newtonsoft.Json;
using RevitCsvBridge.Core;

internal static class LongExportTests
{
    private static void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new InvalidOperationException(message); }

    private static LongExportRow Row(string uid, string parameter, string storage, bool hasValue, string raw, bool type = false, string typeUid = "") => new LongExportRow
    {
        UniqueId = uid, ElementId = "1", EsTipo = type ? LongExportWriter.TypeLabel : LongExportWriter.InstanceLabel, TipoUniqueId = typeUid,
        Parametro = parameter, ParametroClave = "id:" + parameter, Origen = type ? LongExportWriter.TypeLabel : LongExportWriter.InstanceLabel,
        StorageType = storage, SoloLectura = "false", TieneValor = hasValue ? "true" : "false", ValorCrudo = raw
    };

    private static List<LongExportRow> Sample() => new List<LongExportRow>
    {
        Row("a-1", "COBie", "Integer", false, "", typeUid: "t-1"),
        Row("a-1", "CSRT-Area", "Double", true, "0", typeUid: "t-1"),
        Row("a-1", "CSRT-Comentarios1", "String", true, "  ", typeUid: "t-1"),
        Row("a-1", "CSRT-Partida1", "String", true, "uno;dos \"tres\"\r\ncuatro ñ中文", typeUid: "t-1"),
        Row("a-1", "CSRT-Peso", "Double", false, "", typeUid: "t-1"),
        Row("t-1", "COBie.Type.Name", "String", true, "", type: true),
    };

    private static string NewFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "kebimsky-long-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); return folder;
    }

    public static void RoundTripAndSummary()
    {
        string folder = NewFolder();
        try
        {
            string csv = Path.Combine(folder, "export.csv");
            var context = new LongExportContext { RevitVersion = "Revit test", KebimskyVersion = "0", ModelFile = "Modelo", Scope = "Todo el modelo", ElementsScanned = 7 };
            context.Warn("aviso de prueba");
            var summary = LongExportWriter.Write(csv, Sample(), context);
            byte[] bytes = File.ReadAllBytes(csv);
            Check(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 BOM");
            List<List<string>> records;
            using (var reader = new StreamReader(csv, Encoding.UTF8)) records = LongExportWriter.ReadRecords(reader).ToList();
            Check(records.Count == 7 && records[0].SequenceEqual(LongExportWriter.Headers), "Header and six rows");
            int raw = LongExportWriter.Headers.ToList().IndexOf("ValorCrudo"), has = LongExportWriter.Headers.ToList().IndexOf("TieneValor");
            Check(records[1][has] == "false" && records[1][raw] == "", "Yes/No without value stays empty, not 0");
            Check(records[2][has] == "true" && records[2][raw] == "0", "A real 0 is kept apart from empty");
            Check(records[3][raw] == "  ", "Whitespace-only text survives");
            Check(records[4][raw] == "uno;dos \"tres\"\r\ncuatro ñ中文", "Delimiter, quotes, line break and Unicode survive");
            Check(summary.Filas == 6 && summary.Ejemplares == 1 && summary.Tipos == 1 && summary.FilasSinValor == 2 && summary.ElementosRevisados == 7, "Counts");
            Check(summary.FilasPorStorageType["Double"] == 2 && summary.FilasPorStorageType["String"] == 3 && summary.FilasPorStorageType["Integer"] == 1, "Counts by storage");
            Check(summary.TotalAdvertencias == 1 && summary.Comprobaciones.Count >= 4 && summary.Sha256Csv.Length == 64 && summary.BytesCsv == bytes.Length, "Summary facts");
            var saved = JsonConvert.DeserializeObject<LongExportSummary>(File.ReadAllText(summary.SummaryPath));
            Check(saved.Sha256Csv == summary.Sha256Csv && saved.Filas == 6 && saved.Separador == ";" && saved.ArchivoCsv == "export.csv", "Summary JSON");
            Check(summary.SummaryPath.EndsWith("export.resumen.json", StringComparison.Ordinal), "Summary file name");
            // A second export of the same data is byte-identical: the date and id live only in the JSON.
            string again = Path.Combine(folder, "again.csv");
            var second = LongExportWriter.Write(again, Sample(), new LongExportContext());
            Check(second.Sha256Csv == summary.Sha256Csv && second.ExportId != summary.ExportId, "Two exports give the same hash");
            Check(Directory.GetFiles(folder, "*.tmp").Length == 0, "No temporary file left");
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void SlicedProgressCancelAndBindings()
    {
        string folder = NewFolder();
        try
        {
            string csv = Path.Combine(folder, "sliced.csv");
            File.WriteAllText(csv, "previous");
            // Cancelling: the job is disposed part-way and neither the old file nor the folder changes.
            int pulled = 0;
            IEnumerable<LongExportRow> Counted() { foreach (var row in Sample()) { pulled++; yield return row; } }
            using (var cancelled = new LongExportJob(csv, Counted(), new LongExportContext(), 6))
            {
                Check(pulled == 0 && cancelled.Fraction == 0, "Nothing is read before the first step");
                Check(!cancelled.Step(0) && pulled == 1 && cancelled.RowsWritten == 1 && cancelled.ReadingModel, "A zero-time step reads exactly one row");
                Check(cancelled.Fraction > 0 && cancelled.Fraction < 0.8, "Progress moves while reading");
                try { cancelled.Complete(); throw new InvalidOperationException("Completing early was allowed"); }
                catch (InvalidOperationException ex) { Check(ex.Message.Contains("no ha terminado"), ex.Message); }
            }
            Check(File.ReadAllText(csv) == "previous" && Directory.GetFiles(folder).Length == 1, "A cancelled export leaves the existing file and no temporary file");

            // Stepping to the end gives the same bytes as the one-shot writer, with rising progress.
            var context = new LongExportContext();
            context.Bindings.Add(new LongExportBinding { Parametro = "CSRT-Partida1", ParametroClave = "id:CSRT-Partida1", Ambito = LongExportWriter.InstanceLabel,
                Categorias = { new LongExportBindingCategory { Id = "-2000011", Nombre = "Muros" } } });
            context.Bindings.Add(new LongExportBinding { Parametro = "COBie.Type.Name", ParametroClave = "id:COBie.Type.Name", Ambito = LongExportWriter.TypeLabel, VariaEnGrupos = false });
            foreach (var row in Sample()) context.Seen(row.ParametroClave, row.Parametro);
            LongExportSummary summary;
            using (var job = new LongExportJob(csv, Sample(), context, 6))
            {
                double last = -1; int steps = 0; var stages = new HashSet<string>();
                while (!job.Step(0))
                {
                    Check(job.Fraction >= last, "Progress never goes back"); last = job.Fraction; steps++; stages.Add(job.Stage);
                    Check(File.ReadAllText(csv) == "previous", "The final file is untouched until completion");
                }
                Check(steps > 12 && stages.Count == 3 && job.Fraction == 1 && !job.ReadingModel, "Reading, hashing and verifying all advance in slices: " + steps + " steps, " + stages.Count + " stages");
                summary = job.Complete();
            }
            string oneShot = Path.Combine(folder, "oneshot.csv");
            Check(LongExportWriter.Write(oneShot, Sample(), new LongExportContext()).Sha256Csv == summary.Sha256Csv && File.ReadAllBytes(oneShot).SequenceEqual(File.ReadAllBytes(csv)), "Sliced and one-shot exports are byte-identical");
            var saved = JsonConvert.DeserializeObject<LongExportSummary>(File.ReadAllText(summary.SummaryPath));
            Check(saved.VinculosDeParametros.Count == 2 && saved.VinculosDeParametros[0].Parametro == "COBie.Type.Name" && saved.VinculosDeParametros[0].Ambito == "tipo" && saved.VinculosDeParametros[0].VariaEnGrupos == false, "Bindings are saved ordered by name");
            Check(saved.VinculosDeParametros[1].Categorias.Single().Nombre == "Muros" && saved.VinculosDeParametros[1].VariaEnGrupos == null, "Binding categories are saved");
            Check(saved.ParametrosSinVinculoDeProyecto.Select(p => p.Parametro).SequenceEqual(new[] { "COBie", "CSRT-Area", "CSRT-Comentarios1", "CSRT-Peso" }), "Parameters with rows but no project binding are listed: " + string.Join(",", saved.ParametrosSinVinculoDeProyecto.Select(p => p.Parametro)));
            Check(Directory.GetFiles(folder, "*.tmp").Length == 0, "No temporary file left");
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void RejectsInconsistentRows()
    {
        string folder = NewFolder();
        try
        {
            string csv = Path.Combine(folder, "bad.csv");
            File.WriteAllText(csv, "previous");
            void Rejected(List<LongExportRow> rows, string what)
            {
                try { LongExportWriter.Write(csv, rows, new LongExportContext()); }
                catch (FormatException) { Check(File.ReadAllText(csv) == "previous" && Directory.GetFiles(folder).Length == 1, what + ": the existing file is kept"); return; }
                throw new InvalidOperationException(what + " was not rejected");
            }
            var unordered = Sample(); unordered.Reverse();
            Rejected(unordered, "Unordered rows");
            var duplicated = Sample(); duplicated.Insert(1, duplicated[0]);
            Rejected(duplicated, "Duplicate key");
            var emptyWithValue = Sample(); emptyWithValue[0].ValorCrudo = "0";
            Rejected(emptyWithValue, "Row without value but with raw text");
        }
        finally { Directory.Delete(folder, true); }
    }
}
