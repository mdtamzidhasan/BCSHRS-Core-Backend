using System.Text;

namespace BCSHRS.Services.Utility;

/// <summary>
/// The English "in words" of the legacy <c>BCSHRS.Utility.InWordConverter.ToInWordEN</c>, same to same (Indian grouping: Crore / Lakh / Thousand). Its quirks are kept:
/// the figures after the decimal point are read as ONE whole number (".05" and ".5" both give "and Five"), a whole part of 0 answers only "Zero", a negative amount gives no words, and a
/// number outside the Int32 range answers the text of the exception.
/// </summary>
public static class InWords
{
    private static readonly string[] Small =
    [
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen", "Twenty",
    ];
    private static readonly Dictionary<int, string> Tens = new() { [20] = "Twenty", [30] = "Thirty", [40] = "Forty", [50] = "Fifty", [60] = "Sixty", [70] = "Seventy", [80] = "Eighty", [90] = "Ninety" };
    private static readonly (int Scale, string Name)[] Scales = [(10000000, "Crore"), (100000, "Lakh"), (1000, "Thousand")];

    private static string Text(int n) => n <= 20 ? Small[n] : Tens[n];

    /// <summary>ToInWordEN(string): <paramref name="number"/> is text such as "7870629" or "1234.5" (the legacy passed <c>amount.ToString("0.##")</c>).</summary>
    public static string English(string number)
    {
        var b = new StringBuilder();
        try
        {
            int whole, fraction = 0;
            var hasFraction = false;
            if (number.Contains('.'))
            {
                hasFraction = true;
                var parts = number.Split('.');
                whole = Convert.ToInt32(parts[0]);
                fraction = !string.IsNullOrEmpty(parts[1]) ? Convert.ToInt32(parts[1]) : 0;
            }
            else whole = Convert.ToInt32(number);

            if (whole == 0) { b.Append(Small[0]); return b.ToString(); }

            whole = Scales.Aggregate(whole, (current, s) => Scale(b, current, s.Scale));
            LessThanThousand(b, whole);
            if (hasFraction && fraction > 0)
            {
                b.Append(" and ");
                fraction = Scales.Aggregate(fraction, (current, s) => Scale(b, current, s.Scale));
                LessThanThousand(b, fraction);
            }
        }
        catch (Exception ex) { b.Append(ex.Message); }
        return b.ToString().Trim();
    }

    private static int Scale(StringBuilder b, int num, int scale)
    {
        if (num > scale - 1)
        {
            var baseScale = num / scale;
            LessThanThousand(b, baseScale);
            b.Append(Scales.First(s => s.Scale == scale).Name).Append(' ');
            num -= baseScale * scale;
        }
        return num;
    }

    private static void LessThanThousand(StringBuilder b, int num)
    {
        if (num > 99)
        {
            var hundreds = num / 100;
            b.Append(Text(hundreds)).Append(" hundred ");
            num -= hundreds * 100;
        }
        if (num > 20)
        {
            var tens = num / 10 * 10;
            b.Append(Tens[tens]).Append(' ');
            num -= tens;
        }
        if (num > 0) b.Append(Text(num)).Append(' ');
    }
}
