using System.Text;
using RevitCsvBridge.Core;

internal static class RoomFinishCsvTests
{
    internal static void CommaBomKeepsFloorAndIgnoresCeilingColumns()
    {
        var table = RoomFinishCsv.Parse("\uFEFFnumero_room,tipo_piso,tipo_cielo,altura_m,nota\n101,Piso vinílico,Cielo,2.70,extra\n");
        Check(table.Delimiter == ',');
        Check(table.HasFloorTypeColumn && table.HasCeilingTypeColumn && table.HasHeightColumn);
        string floor;
        Check(table.TryGetFloor("101", out floor) && floor == "Piso vinílico");
        string ceiling;
        double height;
        Check(table.TryGetCeiling("101", out ceiling, out height) && ceiling == "Cielo" && Math.Abs(height - 2.70) < 1e-9);
        Check(table.Issues.Count == 0);
    }

    internal static void SemicolonHeightAcceptsDecimalComma()
    {
        var table = RoomFinishCsv.Parse("numero_room;tipo_cielo;altura_m;tipo_piso\n101;Cielo acústico;2,70;Piso, clínico\n");
        Check(table.Delimiter == ';');
        string floor;
        Check(table.TryGetFloor("101", out floor) && floor == "Piso, clínico");
        string ceiling;
        double height;
        Check(table.TryGetCeiling("101", out ceiling, out height) && ceiling == "Cielo acústico" && Math.Abs(height - 2.70) < 1e-9);
    }

    internal static void QuotedDecimalCommaSurvivesCommaSeparator()
    {
        var table = RoomFinishCsv.Parse("numero_room,tipo_cielo,altura_m\n101,Cielo,\"2,70\"\n");
        string ceiling;
        double height;
        Check(table.TryGetCeiling("101", out ceiling, out height) && Math.Abs(height - 2.70) < 1e-9);
        Check(RoomFinishCsv.DetectDelimiter("numero_room,tipo_piso\n1,A\n") == ',');
        Check(RoomFinishCsv.DetectDelimiter("numero_room;tipo_piso\n1;A,B\n") == ';');
    }

    internal static void EmptyHeightOrTypeIsARowProblemAndDoesNotBlockTheOtherFinish()
    {
        var table = RoomFinishCsv.Parse("numero_room,tipo_piso,tipo_cielo,altura_m\n101,Piso A,Cielo,\n102,Piso B,,2.5\n103,,Cielo,alto\n104,Piso D,,\n");
        string floor;
        Check(table.TryGetFloor("101", out floor) && floor == "Piso A");
        Check(table.CeilingProblem("101") == "altura_m vacía");
        Check(!table.TryGetCeiling("101", out floor, out _));
        Check(table.CeilingProblem("102") == "tipo_cielo vacío");
        Check(table.TryGetFloor("102", out floor) && floor == "Piso B");
        Check(table.CeilingProblem("103") == "altura_m inválida");
        Check(table.TryGetFloor("104", out floor) && floor == "Piso D");
        Check(table.CeilingProblem("104") == null);
        Check(!table.TryGetCeiling("104", out floor, out _));
    }

    internal static void ConflictsStayOnTheirOwnFinish()
    {
        var table = RoomFinishCsv.Parse("Numero_Room;Tipo_Piso;Tipo_Cielo;Altura_m\n101;Piso A;Cielo;2.70\n101;Piso B;Cielo;2.70\n102;Piso;Cielo X;2,80\n102;Piso;Cielo Y;2.90\n");
        string floor;
        Check(!table.TryGetFloor("101", out floor));
        Check(table.FloorProblem("101") == "el CSV asigna más de un tipo de piso a este room");
        string ceiling;
        double height;
        Check(table.TryGetCeiling("101", out ceiling, out height) && ceiling == "Cielo");
        Check(table.TryGetFloor("102", out floor) && floor == "Piso");
        Check(table.CeilingProblem("102") == "el CSV asigna más de un falso cielo raso a este room");
        Check(table.Issues.Count == 2);
    }

    internal static void RepeatedIdenticalRowsCollapseAndBlankRowsAreIgnored()
    {
        var table = RoomFinishCsv.Parse("numero_room,tipo_piso,tipo_cielo,altura_m\n101, Piso , Cielo ,\"2,70\"\n\n101,Piso,Cielo,\"2,70\"\n,,,\n");
        string floor;
        Check(table.TryGetFloor("101", out floor) && floor == "Piso");
        string ceiling;
        double height;
        Check(table.TryGetCeiling("101", out ceiling, out height) && Math.Abs(height - 2.70) < 1e-9);
        Check(table.Issues.Count == 0);
        Check(table.FloorProblem("101") == null && table.CeilingProblem("101") == null);
    }

    internal static void HeightParserRejectsEmptyNegativeAndMixedSeparators()
    {
        double meters;
        Check(RoomFinishCsv.TryParseHeightMeters("0", out meters) && meters == 0);
        Check(RoomFinishCsv.TryParseHeightMeters("2.5", out meters) && meters == 2.5);
        Check(RoomFinishCsv.TryParseHeightMeters("2,5", out meters) && meters == 2.5);
        Check(!RoomFinishCsv.TryParseHeightMeters("", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("  ", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("-0.1", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("1.2.3", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("1,2,3", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("2,70 m", out meters));
        Check(!RoomFinishCsv.TryParseHeightMeters("alto", out meters));
    }

    internal static void MissingRoomColumnAndDuplicateHeadersThrow()
    {
        Throws<FormatException>(() => RoomFinishCsv.Parse("tipo_piso,tipo_cielo\nA,B\n"));
        Throws<FormatException>(() => RoomFinishCsv.Parse(""));
        Throws<FormatException>(() => RoomFinishCsv.Parse("numero_room,numero_room\n1,1\n"));
        Throws<FormatException>(() => RoomFinishCsv.Parse("numero_room,altura_m,altura_m\n1,2,3\n"));
    }

    internal static void FloorsOnlyFileHasNoCeilingAssignment()
    {
        var table = RoomFinishCsv.Parse("numero_room,tipo_piso\nA-01,Piso hospitalario\n,sin numero\n");
        Check(!table.HasCeilingTypeColumn && !table.HasHeightColumn && table.HasFloorTypeColumn);
        string floor;
        Check(table.TryGetFloor("A-01", out floor) && floor == "Piso hospitalario");
        Check(table.CeilingProblem("A-01") == null);
        Check(table.Issues.Count == 1 && table.Issues[0].RecordNumber == 3);
    }

    internal static void ReportColumnsDifferByFinishAndRoundTrip()
    {
        var rows = new[]
        {
            new RoomFinishReportRow
            {
                RoomNumber = "101", RoomName = "Sala, norte", Action = RoomFinishActions.Created,
                Reason = "", HostId = "10;11", RoomAreaSquareMeters = "12.50", HostAreaSquareMeters = "12.25",
                HeightMeters = "2.7"
            }
        };
        string floors = RoomFinishCsv.WriteReport(rows, RoomFinishReportKind.Floor);
        var floorRows = CsvCodec.Parse(floors, ',');
        Check(string.Join("|", floorRows[0]) == "numero_room|nombre|accion|motivo|id_piso|area_room_m2|area_piso_m2");
        Check(floorRows[1][1] == "Sala, norte" && floorRows[1][4] == "10;11" && floorRows[1].Count == 7);

        string ceilings = RoomFinishCsv.WriteReport(rows, RoomFinishReportKind.Ceiling);
        var ceilingRows = CsvCodec.Parse(ceilings, ',');
        Check(ceilingRows[0][4] == "id_cielo" && ceilingRows[0][6] == "area_cielo_m2" && ceilingRows[0][7] == "altura_m");
        Check(ceilingRows[1][7] == "2.7");
    }

    internal static void SaveReportWritesUtf8Bom()
    {
        string path = Path.Combine(Path.GetTempPath(), "kebimsky-reporte-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            RoomFinishCsv.SaveReport(path, new[] { new RoomFinishReportRow { RoomNumber = "1", Action = RoomFinishActions.Skipped, Reason = "sin fila en el CSV" } }, RoomFinishReportKind.Floor);
            byte[] bytes = File.ReadAllBytes(path);
            Check(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            string text = File.ReadAllText(path, Encoding.UTF8);
            Check(text.Contains("sin fila en el CSV"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    internal static void ReadUtf8RejectsInvalidBytes()
    {
        string path = Path.Combine(Path.GetTempPath(), "kebimsky-csv-" + Guid.NewGuid().ToString("N") + ".csv");
        try
        {
            File.WriteAllBytes(path, new byte[] { 0x61, 0xFF });
            Throws<DecoderFallbackException>(() => RoomFinishCsv.ReadUtf8(path));
            File.WriteAllBytes(path, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("numero_room,tipo_piso\n1,A\n")).ToArray());
            Check(RoomFinishCsv.Parse(RoomFinishCsv.ReadUtf8(path)).TryGetFloor("1", out _));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void Check(bool value, string message = "Assertion failed")
    {
        if (!value) throw new Exception(message);
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
