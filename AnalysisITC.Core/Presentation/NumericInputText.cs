using System;
using System.Globalization;

namespace AnalysisITC.Core.Presentation
{
    // Only populate a new field or reflect an explicit change from another control.
    // Never use the compact display text to rewrite an edit in progress.
    public static class NumericInputText
    {
        public static string ToDetailInputText(this double value) =>
            Math.Abs(value) >= 1 ? value.ToString("0.###", CultureInfo.CurrentCulture)
                : value.ToInputText(significantDigits: 3);

        public static string ToInputText(this double value, CultureInfo culture = null, int significantDigits = 6)
        {
            culture = culture ?? CultureInfo.CurrentCulture;
            var format = "G" + significantDigits;
            var text = value.ToString(format, CultureInfo.InvariantCulture);
            var exponentIndex = text.IndexOf('E');
            if (exponentIndex < 0) return value.ToString(format, culture);

            // Appending a digit should never edit an automatically inserted exponent.
            var exponent = int.Parse(text.Substring(exponentIndex + 1), CultureInfo.InvariantCulture);
            if (exponent >= 0) return value.ToString("0", culture);

            var digits = text.Substring(0, exponentIndex).TrimStart('-').Replace(".", "");
            var sign = value < 0 ? culture.NumberFormat.NegativeSign : "";
            return sign + "0" + culture.NumberFormat.NumberDecimalSeparator + new string('0', -exponent - 1) + digits;
        }
    }
}
