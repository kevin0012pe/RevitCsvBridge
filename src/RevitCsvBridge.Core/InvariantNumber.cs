using System;
using System.Globalization;

namespace RevitCsvBridge.Core
{
    /// <summary>Culture-independent number text for CSV cells.</summary>
    public static class InvariantNumber
    {
        /// <summary>Significant digits shown for values converted from Revit internal units.</summary>
        public const int DisplayDigits = 12;

        /// <summary>Shortest text that parses back to exactly the same double (0.1 instead of 0.10000000000000001).</summary>
        public static string Format(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new FormatException("Se esperaba un número finito.");
            if (value == 0) return "0"; // Also normalizes negative zero.
            for (int precision = 15; precision < 17; precision++)
            {
                string text = value.ToString("G" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                if (double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) == value) return text;
            }
            return value.ToString("G17", CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Text for a value read from Revit: rounded to <see cref="DisplayDigits" /> significant digits to hide
        ///     unit-conversion noise (3000 instead of 3000.0000000000005). Exact internal values are kept separately,
        ///     and unchanged cells are never written back.
        /// </summary>
        public static string FormatDisplay(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new FormatException("Se esperaba un número finito.");
            string rounded = value.ToString("G" + DisplayDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return Format(double.Parse(rounded, NumberStyles.Float, CultureInfo.InvariantCulture));
        }
    }
}
