using System.Globalization;

namespace LastBreath.Web;

public static class Format
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    public static string Credits(decimal credits) => credits.ToString("N2", Culture);

    public static string Percent(double share, int digits = 2) => (share * 100).ToString("F" + digits, Culture) + "%";

    public static string Number(double value, int digits = 2) => value.ToString("F" + digits, Culture);

    // A change with its sign, for a value that can fall below zero: +0.374 and −0.229, with a true minus sign.
    public static string Signed(double value, int digits = 3)
    {
        var rounded = Math.Round(value, digits);
        return (rounded < 0 ? "−" : "+") + Math.Abs(rounded).ToString("F" + digits, Culture);
    }

    public static string Whole(long value) => value.ToString("N0", Culture);

    // A value in units as a multiple of the bet: 250 units is 0.25, 100,000 is 100.
    public static string Multiple(int units) => Times(units / 1000m);

    public static string Times(decimal multiple) => multiple.ToString("#,0.##", Culture);

    // A multiple of the bet to the cent, as the daily gives its award: 3.20.
    public static string Bets(decimal multiple) => multiple.ToString("N2", Culture);

    // A share of a box for a CSS length: 0.2685 is 26.9%.
    public static string Share(double fraction) => (fraction * 100).ToString("0.0", Culture) + "%";
}
