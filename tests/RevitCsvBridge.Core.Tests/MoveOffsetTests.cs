using RevitCsvBridge.Core;

internal static class MoveOffsetTests
{
    private static void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new InvalidOperationException(message); }

    private static void Rejected(Action action, string what)
    {
        try { action(); }
        catch (Exception error) when (error is FormatException || error is InvalidOperationException || error is ArgumentException) { return; }
        throw new InvalidOperationException(what + " was not rejected");
    }

    public static void ParseAndDescribe()
    {
        Check(MoveOffsetStore.ParseMeters("-0.209", "V") == -0.209 && MoveOffsetStore.ParseMeters(" 0,26 ", "H") == 0.26, "Dot and comma decimals");
        Check(MoveOffsetStore.ParseMeters("+1", "H") == 1 && MoveOffsetStore.ParseMeters("−0.5", "H") == -0.5 && MoveOffsetStore.ParseMeters(".5", "H") == 0.5, "Signs, typographic minus and bare decimals");
        Check(MoveOffsetStore.ParseMeters("-0", "H") == 0 && 1 / MoveOffsetStore.ParseMeters("-0", "H") > 0, "Negative zero is plain zero");
        foreach (string bad in new[] { "", "  ", "abc", "1.000,5", "1,000.5", "1e3", "0.2 m", "NaN", "Infinity", "1 2", "1001", "-1000.01", "--1" })
            Rejected(() => MoveOffsetStore.ParseMeters(bad, "H"), "Distance «" + bad + "»");
        Check(MoveOffsetStore.ParseMeters("1000", "H") == 1000, "The limit itself is allowed");
        Check(MoveOffsetStore.Describe(-0.26, -0.209) == "0.26 m a la izquierda y 0.209 m hacia abajo", MoveOffsetStore.Describe(-0.26, -0.209));
        Check(MoveOffsetStore.Describe(0.26, 0.209) == "0.26 m a la derecha y 0.209 m hacia arriba", "Positive is right and up");
        Check(MoveOffsetStore.Describe(0, 2) == "2 m hacia arriba" && MoveOffsetStore.Describe(-3, 0) == "3 m a la izquierda" && MoveOffsetStore.Describe(0, 0) == "Sin desplazamiento", "Single axis and none");
        Check(MoveOffsetStore.FormatMeters(0.1 + 0.2) == "0.3", "Display hides floating noise");
        Rejected(() => MoveOffsetStore.ValidateOffset(0, 0), "A zero move");
        Rejected(() => MoveOffsetStore.ValidateOffset(double.NaN, 1), "A NaN move");
        MoveOffsetStore.ValidateOffset(0, -0.209);
        var defaults = new MoveOffsetConfiguration();
        Check(defaults.Horizontal == -0.26 && defaults.Vertical == -0.209 && defaults.Presets.Count == 0, "First-run defaults: 0.26 left and 0.209 down");
    }

    public static void RoundTripAndMerge()
    {
        string folder = Path.Combine(Path.GetTempPath(), "kebimsky-move-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var configuration = new MoveOffsetConfiguration { Horizontal = 1.5, Vertical = -2 };
            MoveOffsetStore.Put(configuration, " Cota NPT ", -0.26, -0.209);
            MoveOffsetStore.Put(configuration, "Ñandú 中", 0, 3);
            Check(configuration.Presets[0].Name == "Cota NPT", "Names are trimmed");
            MoveOffsetStore.Put(configuration, "cota npt", 0.1, 0.2);
            Check(configuration.Presets.Count == 2 && configuration.Presets[0].Name == "cota npt" && configuration.Presets[0].Horizontal == 0.1, "Same name, ignoring case, replaces");
            string path = Path.Combine(folder, "mover.json");
            MoveOffsetStore.Save(path, configuration);
            var loaded = MoveOffsetStore.Load(path);
            Check(loaded.Horizontal == 1.5 && loaded.Vertical == -2 && loaded.Presets.Count == 2 && loaded.Presets[1].Name == "Ñandú 中" && loaded.Presets[1].Vertical == 3, "Round trip");
            Check(MoveOffsetStore.Serialize(loaded) == MoveOffsetStore.Serialize(configuration), "Stable serialization");

            var other = new MoveOffsetConfiguration { Horizontal = 7, Vertical = 8 };
            MoveOffsetStore.Put(other, "COTA NPT", 9, 9);
            MoveOffsetStore.Put(other, "Nuevo", 4, 5);
            Check(MoveOffsetStore.Merge(loaded, other) == 2, "Merge reports the imported count");
            Check(loaded.Presets.Count == 3 && loaded.Horizontal == 7 && loaded.Vertical == 8, "Merge adds new names and takes the imported current values");
            Check(loaded.Presets.Single(p => p.Name == "COTA NPT").Horizontal == 9 && loaded.Presets.Any(p => p.Name == "Ñandú 中"), "Merge replaces equal names and keeps the rest");

            // A failed save keeps the previous file and leaves no temporary file.
            configuration.Presets.Add(new MoveOffsetPreset { Name = "", Horizontal = 1 });
            Rejected(() => MoveOffsetStore.Save(path, configuration), "An unnamed displacement");
            Check(MoveOffsetStore.Load(path).Presets.Count == 2 && Directory.GetFiles(folder).Length == 1, "The existing file survives a failed save");
            // A failed merge leaves the target untouched.
            var broken = new MoveOffsetConfiguration { Horizontal = 5000 };
            Rejected(() => MoveOffsetStore.Merge(loaded, broken), "An out-of-range import");
            Check(loaded.Presets.Count == 3 && loaded.Horizontal == 7, "A rejected import changes nothing");
        }
        finally { Directory.Delete(folder, true); }
    }

    public static void InvalidFiles()
    {
        const string good = "{\"Format\":\"kebimsky.move-offsets\",\"Version\":1,\"Horizontal\":-0.26,\"Vertical\":-0.209,\"Presets\":[{\"Name\":\"A\",\"Horizontal\":1,\"Vertical\":2}]}";
        Check(MoveOffsetStore.Deserialize(good).Presets.Single().Vertical == 2, "The reference file loads");
        string[] bad =
        {
            good.Replace("kebimsky.move-offsets", "kebimsky.type-rules"),
            good.Replace("\"Version\":1", "\"Version\":2"),
            good.Replace("\"Horizontal\":-0.26,", ""),
            good.Replace("\"Horizontal\":-0.26", "\"Horizontal\":\"-0.26\""),
            good.Replace("\"Vertical\":-0.209", "\"Vertical\":1e9"),
            good.Replace("\"Vertical\":2", "\"Vertical\":2,\"Extra\":1"),
            good.Replace("\"Name\":\"A\"", "\"Name\":\" A\""),
            good.Replace("\"Name\":\"A\"", "\"Name\":\"\""),
            good.Replace("\"Name\":\"A\"", "\"Name\":null"),
            good.Replace("[{\"Name\":\"A\",\"Horizontal\":1,\"Vertical\":2}]", "[{\"Name\":\"A\",\"Horizontal\":1,\"Vertical\":2},{\"Name\":\"a\",\"Horizontal\":1,\"Vertical\":2}]"),
            good.Replace("[{\"Name\":\"A\",\"Horizontal\":1,\"Vertical\":2}]", "null"),
            good.Replace("\"Presets\"", "\"Otros\":1,\"Presets\""),
            good + "{}",
            "[]",
            "",
        };
        for (int index = 0; index < bad.Length; index++)
        {
            int captured = index;
            Rejected(() => MoveOffsetStore.Deserialize(bad[captured]), "Invalid file " + captured);
        }
        Rejected(() => MoveOffsetStore.ValidateName(new string('x', 81)), "A long name");
        Rejected(() => MoveOffsetStore.ValidateName("a\nb"), "A name with a line break");
        var full = new MoveOffsetConfiguration();
        for (int index = 0; index < MoveOffsetStore.MaxPresets; index++) MoveOffsetStore.Put(full, "P" + index, 1, 1);
        Rejected(() => MoveOffsetStore.Put(full, "Otro", 1, 1), "More saved displacements than the limit");
        MoveOffsetStore.Put(full, "p0", 2, 2);
    }
}
