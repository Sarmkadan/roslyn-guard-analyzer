#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using Microsoft.Extensions.Logging;

namespace RoslynGuardAnalyzer.Utilities;

/// <summary>
/// Emits opt-in structured trace records for named areas of the analyzer.
/// Tracing is off unless the <c>RGA_TRACE</c> environment variable lists the area.
/// </summary>
/// <remarks>
/// <para>
/// <c>RGA_TRACE</c> accepts a comma-separated list of area names (case-insensitive), for example
/// <c>RGA_TRACE=codefix</c> or <c>RGA_TRACE=codefix,baseline</c>. The value <c>all</c> or <c>*</c>
/// enables every area. The variable is read on each call, so changes take effect without a restart.
/// </para>
/// <para>
/// Records are written at <see cref="LogLevel.Information"/> with the <see cref="EventId"/> set to the
/// area name and a <c>TraceArea</c> property, so they can be filtered from ordinary log output.
/// Callers should check <see cref="IsEnabled"/> before computing expensive trace values.
/// </para>
/// </remarks>
public static class GatedTrace
{
    /// <summary>The environment variable that selects the enabled trace areas.</summary>
    public const string EnvironmentVariable = "RGA_TRACE";

    private const string MessagePrefix = "[trace:{TraceArea}] ";

    /// <summary>
    /// Determines whether trace output is enabled for the specified area.
    /// </summary>
    /// <param name="area">The trace area name, such as <c>codefix</c>.</param>
    /// <returns><see langword="true"/> when the area is listed in <c>RGA_TRACE</c> or the value is <c>all</c>/<c>*</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="area"/> is null, empty, or white-space.</exception>
    public static bool IsEnabled(string area)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(area);

        var setting = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(setting))
        {
            return false;
        }

        foreach (var token in setting.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Equals("all", StringComparison.OrdinalIgnoreCase)
                || token == "*"
                || token.Equals(area, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Writes a structured trace record when the area is enabled; otherwise does nothing.
    /// </summary>
    /// <param name="logger">The logger that receives the record.</param>
    /// <param name="area">The trace area name, such as <c>codefix</c>.</param>
    /// <param name="messageTemplate">A message template using named placeholders, for example <c>"Fix registered: {RuleId}"</c>.</param>
    /// <param name="args">Values for the placeholders in <paramref name="messageTemplate"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="logger"/> is <see langword="null"/>.</exception>
    public static void Write(ILogger logger, string area, string messageTemplate, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageTemplate);

        if (!IsEnabled(area))
        {
            return;
        }

        var allArgs = new object?[args.Length + 1];
        allArgs[0] = area;
        Array.Copy(args, 0, allArgs, 1, args.Length);

        logger.Log(LogLevel.Information, new EventId(0, area), MessagePrefix + messageTemplate, allArgs);
    }
}
