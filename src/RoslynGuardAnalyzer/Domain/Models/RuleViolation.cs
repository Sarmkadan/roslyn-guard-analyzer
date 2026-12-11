#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using RoslynGuardAnalyzer.Core;
using PathNormalizer = RoslynGuardAnalyzer.Domain.Models.PathNormalizer;

namespace RoslynGuardAnalyzer.Domain.Models;

/// <summary>
/// Represents a violation of an architectural rule found during code analysis.
/// Contains location information and details about the violation.
/// </summary>
public sealed class RuleViolation
{
    /// <summary>
    /// Unique identifier of this violation instance. The parameterless constructor assigns a new GUID string;
    /// <see cref="WithSeverity"/> assigns a new one to the copy.
    /// </summary>
    public string Id { get; set; }

    /// <summary>
    /// Identifier of the rule that produced the violation (for example, <c>LYR001</c>).
    /// Empty by default; the four-argument constructor requires a non-empty value.
    /// </summary>
    public string RuleId { get; set; }

    /// <summary>
    /// Display name of the rule that produced the violation. Empty by default.
    /// </summary>
    public string RuleName { get; set; }

    /// <summary>
    /// Human-readable description of the violation. Empty by default.
    /// </summary>
    public string Message { get; set; }

    /// <summary>
    /// Severity of the violation. Defaults to <see cref="SeverityLevel.Warning"/>.
    /// <see cref="IsCritical"/> treats <see cref="SeverityLevel.Error"/> and <see cref="SeverityLevel.Critical"/> as critical.
    /// </summary>
    public SeverityLevel Severity { get; set; }

    private string _filePath = string.Empty;
    /// <summary>
    /// File path of the source file where the violation was detected.
    /// The path is always stored as a repository‑relative path.
    /// </summary>
    public string FilePath
    {
        get => _filePath;
        set => _filePath = NormalizePath(value);
    }

    /// <summary>
    /// Line number of the violation in the source file. Defaults to 0, which <see cref="IsValid"/> rejects;
    /// a valid violation has a value greater than 0.
    /// </summary>
    public int LineNumber { get; set; }

    /// <summary>
    /// Column number of the violation in the source file. Defaults to 0; <see cref="IsValid"/> accepts 0 or greater.
    /// </summary>
    public int ColumnNumber { get; set; }

    /// <summary>
    /// Source text associated with the violation, or <c>null</c> if no snippet was captured.
    /// </summary>
    public string? CodeSnippet { get; set; }

    /// <summary>
    /// Suggested remediation text, or <c>null</c> if no suggestion is available.
    /// Reports omit the suggestion when this value is <c>null</c> or empty.
    /// </summary>
    public string? SuggestedFix { get; set; }

    /// <summary>
    /// UTC time at which the violation was detected. The parameterless constructor sets it to <see cref="DateTime.UtcNow"/>.
    /// </summary>
    public DateTime DetectedAt { get; set; }

    /// <summary>
    /// Name of the project that the violation belongs to, or <c>null</c> if the project is unknown.
    /// </summary>
    public string? ProjectName { get; set; }

    /// <summary>
    /// Category of the rule that produced the violation. Defaults to <see cref="RuleCategory.CodeStructure"/>.
    /// </summary>
    public RuleCategory Category { get; set; }

    /// <summary>
    /// Additional key/value details attached to the violation. Keys are compared case-sensitively.
    /// Prefer <see cref="AddMetadata"/> and <see cref="GetMetadata"/> over direct access.
    /// </summary>
    public Dictionary<string, string> Metadata { get; set; }

    /// <summary>
    /// Initializes an empty violation with a new <see cref="Id"/>, <see cref="Severity"/> set to
    /// <see cref="SeverityLevel.Warning"/>, <see cref="Category"/> set to <see cref="RuleCategory.CodeStructure"/>,
    /// and <see cref="DetectedAt"/> set to the current UTC time. Required fields stay empty until set,
    /// so <see cref="IsValid"/> returns <c>false</c> until they are populated.
    /// </summary>
    public RuleViolation()
    {
        Id = Guid.NewGuid().ToString();
        RuleId = string.Empty;
        RuleName = string.Empty;
        Message = string.Empty;
        FilePath = string.Empty;
        Severity = SeverityLevel.Warning;
        LineNumber = 0;
        ColumnNumber = 0;
        DetectedAt = DateTime.UtcNow;
        Category = RuleCategory.CodeStructure;
        Metadata = new Dictionary<string, string>();
    }

    /// <summary>
    /// Initializes a violation with the rule identity, message and location file.
    /// </summary>
    /// <param name="ruleId">Identifier of the rule that produced the violation.</param>
    /// <param name="ruleName">Display name of the rule.</param>
    /// <param name="message">Human-readable description of the violation.</param>
    /// <param name="filePath">Path of the source file; absolute paths are converted to paths relative to the current directory.</param>
    /// <exception cref="ArgumentNullException">Any argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">Any argument is empty.</exception>
    public RuleViolation(string ruleId, string ruleName, string message, string filePath)
        : this()
    {
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        ArgumentException.ThrowIfNullOrEmpty(ruleName);
        ArgumentException.ThrowIfNullOrEmpty(message);
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        RuleId = ruleId;
        RuleName = ruleName;
        Message = message;
        FilePath = filePath; // setter normalizes the path
    }

    /// <summary>
    /// Normalizes a file path to be repository‑relative.
    /// If the supplied path is absolute, it is converted to a path relative to the current working directory
    /// (which, in CI, is the repository root). Relative paths are left unchanged.
    /// </summary>
    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        // If the path is already relative, return it as‑is.
        if (!Path.IsPathRooted(path))
            return path;

        try
        {
            // Convert to a path relative to the current directory (repo root).
            var repoRoot = Directory.GetCurrentDirectory();
            var relative = Path.GetRelativePath(repoRoot, path);
            return relative;
        }
        catch
        {
            // If any exception occurs (e.g., invalid characters), fall back to the original path.
            return path;
        }
    }

    /// <summary>
    /// Gets a human‑readable location string for the violation.
    /// </summary>
    /// <returns>Formatted location string (e.g., "file.cs(42, 15)").</returns>
    public string GetFormattedLocation()
    {
        var fileName = PathNormalizer.GetFileName(FilePath);
        return $"{fileName}({LineNumber}, {ColumnNumber})";
    }

    /// <summary>
    /// Gets a complete description of the violation with location and message.
    /// </summary>
    /// <returns>Formatted violation description.</returns>
    public string GetFullDescription()
    {
        return $"[{RuleId}] {Severity}: {Message} at {GetFormattedLocation()}";
    }

    /// <summary>
    /// Returns a short description in the form <c>[RuleId] file(line, column): Message</c>.
    /// </summary>
    public override string ToString() => $"[{RuleId}] {GetFormattedLocation()}: {Message}";

    /// <summary>
    /// Adds or updates metadata associated with this violation.
    /// </summary>
    public void AddMetadata(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Metadata key cannot be null or empty.", nameof(key));
        ArgumentException.ThrowIfNullOrEmpty(value);

        Metadata[key] = value ?? string.Empty;
    }

    /// <summary>
    /// Gets metadata value with optional default fallback.
    /// </summary>
    public string? GetMetadata(string key, string? defaultValue = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Metadata.TryGetValue(key, out var value) ? value : defaultValue;
    }

    /// <summary>
    /// Determines if this violation is critical and must be fixed.
    /// </summary>
    /// <returns>True if severity is Critical or Error.</returns>
    public bool IsCritical()
    {
        return Severity == SeverityLevel.Critical || Severity == SeverityLevel.Error;
    }

    /// <summary>
    /// Creates a copy of this violation with updated severity.
    /// </summary>
    public RuleViolation WithSeverity(SeverityLevel newSeverity)
    {
        var copy = new RuleViolation
        {
            Id = Guid.NewGuid().ToString(),
            RuleId = RuleId,
            RuleName = RuleName,
            Message = Message,
            FilePath = FilePath, // already normalized
            LineNumber = LineNumber,
            ColumnNumber = ColumnNumber,
            CodeSnippet = CodeSnippet,
            SuggestedFix = SuggestedFix,
            ProjectName = ProjectName,
            Category = Category,
            Severity = newSeverity,
            DetectedAt = DateTime.UtcNow
        };

        foreach (var kvp in Metadata)
        {
            copy.Metadata[kvp.Key] = kvp.Value;
        }

        return copy;
    }

    /// <summary>
    /// Validates the violation has required information.
    /// </summary>
    public bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(RuleId)
            && !string.IsNullOrWhiteSpace(RuleName)
            && !string.IsNullOrWhiteSpace(Message)
            && !string.IsNullOrWhiteSpace(FilePath)
            && LineNumber > 0
            && ColumnNumber >= 0;
    }
}
