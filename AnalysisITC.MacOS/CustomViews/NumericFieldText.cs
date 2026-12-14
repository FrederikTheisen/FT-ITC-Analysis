using System.Globalization;
using AnalysisITC.Core.Numerics;
using Foundation;

namespace AnalysisITC
{
    internal static class NumericFieldText
    {
        public static bool TryParse(string text, out double value)
        {
            // The app can use a different decimal separator from the macOS keyboard.
            var separator = NSLocale.CurrentLocale.DecimalSeparator;
            if (!string.IsNullOrEmpty(separator) && separator != ".")
                text = text?.Replace(separator, ".");

            return (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                && FWEMath.IsFinite(value);
        }
    }
}
