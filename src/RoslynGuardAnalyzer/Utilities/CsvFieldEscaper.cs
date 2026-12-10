#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

namespace RoslynGuardAnalyzer.Utilities;

/// <summary>
/// Encodes text fields for CSV output: RFC 4180 quoting plus neutralization of spreadsheet formula injection.
/// </summary>
internal static class CsvFieldEscaper
{
    private const char FormulaGuard = '\'';

    /// <summary>
    /// Returns a CSV-safe representation of <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The field value; <c>null</c> or empty produces <c>""</c>.</param>
    /// <returns>
    /// The field, prefixed with a single quote when it starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, tab or CR
    /// so spreadsheet applications do not evaluate it as a formula, then wrapped in double quotes
    /// (with embedded double quotes doubled) when it contains a comma, double quote, LF or CR.
    /// </returns>
    internal static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "\"\"";

        var value = IsFormulaTrigger(text[0]) ? FormulaGuard + text : text;

        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";

        return value;
    }

    private static bool IsFormulaTrigger(char c) =>
        c is '=' or '+' or '-' or '@' or '\t' or '\r';
}
