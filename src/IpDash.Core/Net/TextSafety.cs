using System.Text;

namespace IpDash.Core.Net;

/// <summary>Cleans text that comes from the network (host names, vendor names) before it is shown or saved.</summary>
public static class TextSafety
{
    /// <summary>Keeps letters, digits, '-', '_' and '.', up to <paramref name="maxLength"/> characters.</summary>
    public static string HostName(string? value, int maxLength = 63)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var c in value)
        {
            if (sb.Length >= maxLength) break;
            if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_' or '.')
                sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Removes control characters and trims to a maximum length.</summary>
    public static string Printable(string? value, int maxLength = 200)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // Also drops invisible format characters (bidi overrides, zero-width) that can disguise text.
        var clean = new string(value.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)
            .Take(maxLength).ToArray());
        return clean.Trim();
    }

    /// <summary>
    /// Quotes a CSV field and neutralizes formula injection: spreadsheets run cells that start with = + - @,
    /// and those values can come from other devices on the network.
    /// </summary>
    public static string CsvField(string? value)
    {
        var v = Printable(value, 1000);
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return "\"" + v.Replace("\"", "\"\"") + "\"";
    }
}
