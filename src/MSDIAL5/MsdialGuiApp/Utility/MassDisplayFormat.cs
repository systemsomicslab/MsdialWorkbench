using System;
using System.Globalization;

namespace CompMs.App.Msdial.Utility;

internal static class MassDisplayFormat
{
    public static string Format(double mass, bool? nominal, string accurateFormat, IFormatProvider? culture = null) {
        var provider = culture ?? CultureInfo.CurrentCulture;
        if (nominal == true) {
            var rounded = Math.Round(mass, 1);
            if (rounded == 0d) {
                rounded = 0d;
            }
            return rounded.ToString("0.#", provider);
        }
        return mass.ToString(accurateFormat, provider);
    }
}
