using System;
using System.Globalization;

/// <summary>CSV serialization for allocation diagnostics; never uses the machine's decimal separator.</summary>
public static class NPCAllocationCsv
{
    public static string Row(params object[] values)
    {
        var cells = new string[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            object value = values[i];
            string text = value is IFormattable formatted
                ? formatted.ToString(null, CultureInfo.InvariantCulture)
                : value?.ToString() ?? string.Empty;
            cells[i] = text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
                ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
        }
        return string.Join(",", cells);
    }
}
