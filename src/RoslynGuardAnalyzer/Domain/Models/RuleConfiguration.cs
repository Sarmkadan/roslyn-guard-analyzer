#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System;

using RoslynGuardAnalyzer.Core;
namespace RoslynGuardAnalyzer.Domain.Models;

/// <summary>
/// Contains configuration settings for running analysis with specific rules.
/// </summary>
public sealed class RuleConfiguration
{
    /// <summary>
    /// Unique identifier of the configuration. The parameterless constructor assigns a new GUID string.
    /// </summary>
    public string Id { get; set; }

    /// <summary>
    /// Name of the configuration. The two-argument constructor requires a non-empty value;
    /// <see cref="IsValid"/> requires at least 3 characters.
    /// </summary>
    public string Name { get; set; }

    /// <summary>
    /// Free-text description of the configuration. The two-argument constructor requires a non-empty value.
    /// </summary>
    public string Description { get; set; }

    /// <summary>
    /// Rules to run during analysis. <see cref="AddRule"/> ignores a rule whose <see cref="AnalysisRule.Id"/> is already present.
    /// The list may contain rules whose <see cref="AnalysisRule.IsEnabled"/> is <c>false</c>; see <see cref="GetEnabledRuleCount"/>.
    /// <see cref="IsValid"/> requires at least one entry.
    /// </summary>
    public List<AnalysisRule> EnabledRules { get; set; }

    /// <summary>
    /// Namespace prefixes to skip. <see cref="ShouldAnalyzeNamespace"/> matches case-insensitively, so an entry
    /// also excludes namespaces that merely start with it (for example, <c>Foo</c> excludes <c>FooBar</c>).
    /// </summary>
    public List<string> ExcludedNamespaces { get; set; }

    /// <summary>
    /// Substrings of file paths to skip. <see cref="ShouldAnalyzeFile"/> matches case-insensitively;
    /// a file is excluded when its path contains any entry.
    /// </summary>
    public List<string> ExcludedFiles { get; set; }

    /// <summary>
    /// Maximum number of violations to include in a report. Defaults to <c>AnalyzerConstants.Analysis.DefaultMaxViolationsToReport</c>.
    /// <see cref="IsValid"/> returns <c>false</c> for values of 0 or less.
    /// </summary>
    public int MaxViolationsToReport { get; set; }

    /// <summary>
    /// Time limit for an analysis run, in seconds. Defaults to <c>AnalyzerConstants.Analysis.DefaultTimeoutSeconds</c>.
    /// <see cref="IsValid"/> returns <c>false</c> for values of 0 or less.
    /// </summary>
    public int AnalysisTimeoutSeconds { get; set; }

    /// <summary>
    /// Lowest severity included in reports. Defaults to <see cref="SeverityLevel.Warning"/>.
    /// <see cref="Validate"/> reports a value that is not a defined <see cref="SeverityLevel"/>.
    /// </summary>
    public SeverityLevel MinimumReportedSeverity { get; set; }

    /// <summary>
    /// Whether the run is treated as failed when errors are found. Defaults to <c>false</c>.
    /// </summary>
    public bool FailOnError { get; set; }

    /// <summary>
    /// Whether reports include detailed output. Defaults to <c>true</c>.
    /// </summary>
    public bool GenerateDetailedReport { get; set; }

    /// <summary>
    /// Free-form string settings. Keys are compared case-sensitively; use <see cref="SetCustomSetting"/>
    /// and <see cref="GetCustomSetting"/> rather than direct access.
    /// </summary>
    public Dictionary<string, string> CustomSettings { get; set; }

    /// <summary>
    /// UTC time at which the configuration was created. The parameterless constructor sets it to <see cref="DateTime.UtcNow"/>.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// UTC time of the most recent call to <see cref="MarkAsUpdated"/>, or <c>null</c> if the configuration has never been marked as updated.
    /// </summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>
    /// Initializes a configuration with a new <see cref="Id"/>, empty name and description, empty rule and exclusion lists,
    /// the default timeout and violation limit from <c>AnalyzerConstants.Analysis</c>, and <see cref="MinimumReportedSeverity"/>
    /// set to <see cref="SeverityLevel.Warning"/>. <see cref="IsValid"/> returns <c>false</c> until a name and a rule are set.
    /// </summary>
    public RuleConfiguration()
    {
        Id = Guid.NewGuid().ToString();
        Name = string.Empty;
        Description = string.Empty;
        EnabledRules = new List<AnalysisRule>();
        ExcludedNamespaces = new List<string>();
        ExcludedFiles = new List<string>();
        MaxViolationsToReport = AnalyzerConstants.Analysis.DefaultMaxViolationsToReport;
        AnalysisTimeoutSeconds = AnalyzerConstants.Analysis.DefaultTimeoutSeconds;
        MinimumReportedSeverity = SeverityLevel.Warning;
        FailOnError = false;
        GenerateDetailedReport = true;
        CustomSettings = new Dictionary<string, string>();
        CreatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Initializes a configuration with the given name and description and the defaults of the parameterless constructor.
    /// </summary>
    /// <param name="name">Name of the configuration.</param>
    /// <param name="description">Free-text description of the configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> or <paramref name="description"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException"><paramref name="name"/> or <paramref name="description"/> is empty.</exception>
    public RuleConfiguration(string name, string description)
        : this()
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(description);
        Name = name;
        Description = description;
    }

    /// <summary>
    /// Adds a rule to the enabled rules list.
    /// </summary>
    public void AddRule(AnalysisRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (!EnabledRules.Any(r => r.Id == rule.Id))
        {
            EnabledRules.Add(rule);
        }
    }

    /// <summary>
    /// Removes a rule by ID.
    /// </summary>
    public bool RemoveRule(string ruleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        var rule = EnabledRules.FirstOrDefault(r => r.Id == ruleId);
        if (rule is not null)
        {
            EnabledRules.Remove(rule);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Gets a rule by ID.
    /// </summary>
    public AnalysisRule? GetRule(string ruleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        return EnabledRules.FirstOrDefault(r => r.Id == ruleId);
    }

    /// <summary>
    /// Adds a namespace to the exclusion list.
    /// </summary>
    public void ExcludeNamespace(string namespaceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(namespaceName);
        if (!ExcludedNamespaces.Contains(namespaceName))
        {
            ExcludedNamespaces.Add(namespaceName);
        }
    }

    /// <summary>
    /// Adds a file pattern to the exclusion list.
    /// </summary>
    public void ExcludeFile(string filePattern)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePattern);
        if (!ExcludedFiles.Contains(filePattern))
        {
            ExcludedFiles.Add(filePattern);
        }
    }

    /// <summary>
    /// Checks if a file should be analyzed based on exclusion rules.
    /// </summary>
    public bool ShouldAnalyzeFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(filePath);
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        foreach (var pattern in ExcludedFiles)
        {
            if (filePath.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Checks if a namespace should be analyzed.
    /// </summary>
    public bool ShouldAnalyzeNamespace(string namespaceName)
    {
        ArgumentException.ThrowIfNullOrEmpty(namespaceName);
        if (string.IsNullOrWhiteSpace(namespaceName))
            return true;

        return !ExcludedNamespaces.Any(n =>
            namespaceName.StartsWith(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Sets a custom setting value.
    /// </summary>
    public void SetCustomSetting(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Setting key cannot be null or empty.", nameof(key));

        CustomSettings[key] = value ?? string.Empty;
    }

    /// <summary>
    /// Gets a custom setting with optional default.
    /// </summary>
    public string? GetCustomSetting(string key, string? defaultValue = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return CustomSettings.TryGetValue(key, out var value) ? value : defaultValue;
    }

    /// <summary>
    /// Validates the configuration is valid and consistent.
    /// </summary>
    public bool IsValid()
    {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length < 3)
            return false;

        if (MaxViolationsToReport <= 0 || AnalysisTimeoutSeconds <= 0)
            return false;

        if (!EnabledRules.Any())
            return false;

        return true;
    }

    /// <summary>
    /// Validates the configuration and returns a list of validation errors.
    /// </summary>
    /// <returns>List of error messages, empty if valid.</returns>
    public List<string> Validate()
    {
        var errors = new List<string>();

        // Check for duplicate rule IDs
        var duplicateRuleIds = EnabledRules
            .GroupBy(r => r.Id)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        foreach (var id in duplicateRuleIds)
        {
            errors.Add($"Duplicate rule ID: {id}");
        }

        // Check for invalid glob patterns in excluded files and namespaces
        foreach (var pattern in ExcludedFiles)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                errors.Add("Excluded file pattern cannot be null, empty, or whitespace.");
            }
            // Additional glob pattern validation could be added here if needed
        }

        foreach (var pattern in ExcludedNamespaces)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                errors.Add("Excluded namespace pattern cannot be null, empty, or whitespace.");
            }
            // Additional glob pattern validation could be added here if needed
        }

        // Validate severity level (though it's an enum, ensure it's defined)
        if (!Enum.IsDefined(typeof(SeverityLevel), MinimumReportedSeverity))
        {
            errors.Add($"Invalid severity level: {MinimumReportedSeverity}");
        }

        return errors;
    }

    /// <summary>
    /// Gets the count of enabled rules.
    /// </summary>
    public int GetEnabledRuleCount()
    {
        return EnabledRules.Count(r => r.IsEnabled);
    }

    /// <summary>
    /// Creates a copy of this configuration.
    /// </summary>
    public RuleConfiguration CreateCopy()
    {
        var copy = new RuleConfiguration
        {
            Id = Guid.NewGuid().ToString(),
            Name = $"{Name} (Copy)",
            Description = Description,
            MaxViolationsToReport = MaxViolationsToReport,
            AnalysisTimeoutSeconds = AnalysisTimeoutSeconds,
            MinimumReportedSeverity = MinimumReportedSeverity,
            FailOnError = FailOnError,
            GenerateDetailedReport = GenerateDetailedReport
        };

        foreach (var rule in EnabledRules)
            copy.AddRule(rule);

        foreach (var ns in ExcludedNamespaces)
            copy.ExcludeNamespace(ns);

        foreach (var file in ExcludedFiles)
            copy.ExcludeFile(file);

        foreach (var setting in CustomSettings)
            copy.SetCustomSetting(setting.Key, setting.Value);

        return copy;
    }

    /// <summary>
    /// Marks the configuration as updated.
    /// </summary>
    public void MarkAsUpdated()
    {
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Returns a concise, human-readable representation of the configuration.
    /// </summary>
    public override string ToString()
    {
        return $"{Name} ({Id}) - {GetEnabledRuleCount()} enabled rules, min severity {MinimumReportedSeverity}";
    }
}
