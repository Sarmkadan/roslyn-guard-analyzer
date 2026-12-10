#nullable enable

// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using RoslynGuardAnalyzer.Configuration;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Formatters;
using RoslynGuardAnalyzer.Infrastructure;
using RoslynGuardAnalyzer.Services;

namespace RoslynGuardAnalyzer;

/// <summary>
/// Main entry point for the Roslyn Guard Analyzer application.
/// Initializes the dependency injection container and orchestrates the analysis workflow.
/// </summary>
internal sealed class Program
{
    /// <summary>
    /// Application entry point. Parses arguments, configures services, and runs the analysis workflow.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        try
        {
            // Build configuration from multiple sources
            var configuration = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables("RoslynGuardAnalyzer__")
                .AddCommandLine(args, new Dictionary<string, string>())
                .Build();

            // Configure services with validation
            var services = new ServiceCollection();
            services.AddOptions<RoslynGuardAnalyzerOptions>()
                .Bind(configuration.GetSection("RoslynGuardAnalyzer"))
                .ValidateOnStart();

            services.RegisterAnalyzerServices();
            services.AddSingleton<IValidateOptions<RoslynGuardAnalyzerOptions>, RoslynGuardAnalyzerOptionsValidator>();

            var serviceProvider = services.BuildServiceProvider();

            // Resolve and validate options
            var options = serviceProvider.GetRequiredService<IOptions<RoslynGuardAnalyzerOptions>>().Value;
            var validationErrors = options.Validate();

            if (validationErrors.Count > 0)
            {
                Console.Error.WriteLine("Configuration validation errors:");
                foreach (var error in validationErrors)
                {
                    Console.Error.WriteLine($" - {error}");
                }

                return (int)Cli.ExitCode.BadArguments;
            }

            var analysisService = serviceProvider.GetRequiredService<IAnalysisService>();
            var baselineService = serviceProvider.GetRequiredService<IBaselineService>();
            var reportingService = serviceProvider.GetRequiredService<IReportingService>();

            Console.WriteLine("=== Roslyn Guard Analyzer ===");
            Console.WriteLine("Starting architecture rule analysis...\n");

            // Handle CLI-specific options
            var cliOptions = ParseCliOptions(args);
            if (cliOptions.ShowHelp)
            {
                ShowHelp();
                return (int)Cli.ExitCode.Success;
            }

            if (cliOptions.ShowVersion)
            {
                ShowVersion();
                return (int)Cli.ExitCode.Success;
            }

            // CLI options override configuration
            options.MergeWithCliOptions(cliOptions);

            // Validate after CLI merge
            validationErrors = options.Validate();
            if (validationErrors.Count > 0)
            {
                Console.Error.WriteLine("Configuration validation errors after CLI merge:");
                foreach (var error in validationErrors)
                {
                    Console.Error.WriteLine($" - {error}");
                }

                return (int)Cli.ExitCode.BadArguments;
            }

            if (options.CreateBaseline && string.IsNullOrWhiteSpace(options.OutputFile))
            {
                Console.Error.WriteLine("Error: --create-baseline requires --output <file> to write the baseline to");
                return (int)Cli.ExitCode.BadArguments;
            }

            if (string.IsNullOrWhiteSpace(options.ProjectPath))
            {
                Console.Error.WriteLine("Error: Project path must be specified");
                ShowHelp();
                return (int)Cli.ExitCode.BadArguments;
            }

            if (!Directory.Exists(options.ProjectPath) && !File.Exists(options.ProjectPath))
            {
                Console.Error.WriteLine($"Error: Project path not found: {options.ProjectPath}");
                return (int)Cli.ExitCode.BadArguments;
            }

            Console.WriteLine($"Analyzing: {options.ProjectPath}");
            Console.WriteLine($"Output format: {options.OutputFormat}");
            if (!string.IsNullOrWhiteSpace(options.OutputFile))
            {
                Console.WriteLine($"Output file: {options.OutputFile}");
            }

            Console.WriteLine();

            var result = await analysisService.AnalyzeProjectAsync(options.ProjectPath);
            if (options.RuleFilter.Count > 0)
            {
                ApplyRuleFilter(result, options.RuleFilter);
            }

            Baseline? baseline = null;
            if (!string.IsNullOrWhiteSpace(options.BaselineFile))
            {
                baseline = await baselineService.LoadBaselineAsync(options.BaselineFile);
                if (baseline != null)
                {
                    Console.WriteLine($"Loaded baseline with {baseline.ViolationCount} violations from {options.BaselineFile}");
                }
            }

            if (baseline != null)
            {
                result.Violations = baselineService.FilterNewViolations(result.Violations, baseline);
                Console.WriteLine($"Filtered to {result.ViolationCount} new violations (removed violations present in baseline)");
            }

            // Handle baseline creation
            if (options.CreateBaseline && !string.IsNullOrWhiteSpace(options.OutputFile))
            {
                var newBaseline = baselineService.CreateBaseline(options.ProjectPath ?? "unknown", result.Violations);
                await baselineService.SaveBaselineAsync(newBaseline, options.OutputFile);
                Console.WriteLine($"Created baseline with {newBaseline.ViolationCount} violations at {options.OutputFile}");
                return (int)Cli.ExitCode.Success;
            }

            var report = RenderReport(result, options.OutputFormat, reportingService);

            if (!string.IsNullOrWhiteSpace(options.OutputFile))
            {
                await File.WriteAllTextAsync(options.OutputFile, report);
                Console.WriteLine($"Report saved to: {options.OutputFile}");
            }
            else
            {
                Console.WriteLine(report);
            }

            Console.WriteLine($"\nAnalysis completed: {result.ViolationCount} violations found");

            return (int)ResolveExitCode(result.ViolationCount, options.FailOnViolations);
        }
        catch (OptionsValidationException ex)
        {
            Console.Error.WriteLine("Configuration validation failed:");
            foreach (var failure in ex.Failures)
            {
                Console.Error.WriteLine($" - {failure}");
            }

            return (int)Cli.ExitCode.BadArguments;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Fatal error: {ex.Message}");
            if (ex.StackTrace is not null)
            {
                Console.Error.WriteLine(ex.StackTrace);
            }

            return (int)Cli.ExitCode.InternalError;
        }
    }

    /// <summary>
    /// Keeps only the violations whose rule IDs are listed, matching case-insensitively.
    /// Blank entries are ignored; when no usable ID remains, the result is left unchanged.
    /// Violation statistics are rebuilt so the report summary matches the kept violations.
    /// </summary>
    /// <param name="result">The analysis result to filter in place.</param>
    /// <param name="ruleIds">The rule IDs to keep, such as "LYR001".</param>
    internal static void ApplyRuleFilter(AnalysisResult result, IEnumerable<string> ruleIds)
    {
        var allowed = new HashSet<string>(
            ruleIds.Select(id => id.Trim()).Where(id => id.Length > 0),
            StringComparer.OrdinalIgnoreCase);

        if (allowed.Count == 0)
        {
            return;
        }

        var kept = result.Violations.Where(v => allowed.Contains(v.RuleId)).ToList();

        result.Violations.Clear();
        result.ViolationsBySeverity.Clear();
        result.ViolationsByCategory.Clear();
        result.AddViolations(kept);
    }

    /// <summary>
    /// Renders the result in the requested output format. JSON, CSV, HTML, and SARIF come from the
    /// formatter registry, XML comes from the reporting service, and any other value (including "text")
    /// produces the plain-text report.
    /// </summary>
    /// <param name="result">The analysis result to render.</param>
    /// <param name="format">The format name from --format, compared case-insensitively.</param>
    /// <param name="reportingService">The reporting service used for text and XML output.</param>
    /// <returns>The rendered report.</returns>
    internal static string RenderReport(AnalysisResult result, string format, IReportingService reportingService)
    {
        var normalized = format.ToLowerInvariant();
        if (normalized == "xml")
        {
            return reportingService.GenerateFormattedReport(result, normalized);
        }

        var formatter = FormatterRegistry.CreateWithDefaults().GetFormatter(normalized);
        return formatter is not null
            ? formatter.FormatResult(result)
            : reportingService.GenerateReport(result);
    }

    /// <summary>
    /// Maps the final violation count to an exit code. Violations fail the run only when strict mode is on.
    /// </summary>
    /// <param name="violationCount">The number of violations left after filtering.</param>
    /// <param name="failOnViolations">True when --strict (or the FailOnViolations setting) is in effect.</param>
    /// <returns><see cref="Cli.ExitCode.ViolationsFound"/> when strict and violations exist; otherwise <see cref="Cli.ExitCode.Success"/>.</returns>
    internal static Cli.ExitCode ResolveExitCode(int violationCount, bool failOnViolations)
    {
        return failOnViolations && violationCount > 0
            ? Cli.ExitCode.ViolationsFound
            : Cli.ExitCode.Success;
    }

    /// <summary>
    /// Parses command-line arguments into CliOptions structure.
    /// </summary>
    internal static Cli.CliOptions ParseCliOptions(string[] args)
    {
        // Violations are reported without failing the run; --strict turns that on.
        var options = new Cli.CliOptions
        {
            FailOnViolations = false
        };

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--help" or "-h":
                    options.ShowHelp = true;
                    return options;
                case "--version":
                    options.ShowVersion = true;
                    return options;
                case "--project":
                    if (i + 1 < args.Length)
                    {
                        options.ProjectPath = args[++i];
                    }

                    break;
                case "--file":
                    if (i + 1 < args.Length)
                    {
                        options.FilePath = args[++i];
                    }

                    break;
                case "--format" or "-f":
                    if (i + 1 < args.Length)
                    {
                        options.OutputFormat = args[++i];
                    }

                    break;
                case "--output" or "-o":
                    if (i + 1 < args.Length)
                    {
                        options.OutputFile = args[++i];
                    }

                    break;
                case "--config" or "-c":
                    if (i + 1 < args.Length)
                    {
                        options.ConfigFile = args[++i];
                    }

                    break;
                case "--rules" or "-r":
                    if (i + 1 < args.Length)
                    {
                        var rules = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries);
                        options.RuleFilter.AddRange(rules);
                    }

                    break;
                case "--strict" or "-s":
                    options.FailOnViolations = true;
                    break;
                case "--verbose" or "-v":
                    options.Verbose = true;
                    break;
                case "--quiet" or "-q":
                    options.LogLevel = 0;
                    break;
                case "--baseline":
                    if (i + 1 < args.Length)
                    {
                        options.BaselineFile = args[++i];
                    }

                    break;
                case "--create-baseline":
                    options.CreateBaseline = true;
                    break;
                case var arg when arg.StartsWith("--max-threads="):
                    if (int.TryParse(arg["--max-threads=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var threads))
                    {
                        options.MaxParallelThreads = threads;
                    }

                    break;
                case var arg when arg.StartsWith("--timeout="):
                    if (int.TryParse(arg["--timeout=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout))
                    {
                        options.AnalysisTimeoutSeconds = timeout;
                    }

                    break;
                case var arg when !arg.StartsWith("-"):
                    // Positional argument - treat as project path
                    if (string.IsNullOrWhiteSpace(options.ProjectPath))
                    {
                        options.ProjectPath = arg;
                    }

                    break;
            }
        }

        return options;
    }

    /// <summary>
    /// Displays help information.
    /// </summary>
    private static void ShowHelp()
    {
        Console.WriteLine("Roslyn Guard Analyzer - Usage:");
        Console.WriteLine();
        Console.WriteLine(" roslyn-guard-analyzer <path> [options]");
        Console.WriteLine();
        Console.WriteLine("Arguments:");
        Console.WriteLine(" <path> Project file (.csproj) or directory to analyze");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine(" --project <path> Project file or directory path");
        Console.WriteLine(" --file <path> Single file to analyze");
        Console.WriteLine(" --format, -f <type> Output format: text, json, csv, html, xml");
        Console.WriteLine(" --output, -o <file> Output file path");
        Console.WriteLine(" --config, -c <file> Configuration file path");
        Console.WriteLine(" --rules, -r <ids> Comma-separated rule IDs to execute");
        Console.WriteLine(" --strict, -s Fail on any violation (exit code 1)");
        Console.WriteLine(" --verbose, -v Verbose output");
        Console.WriteLine(" --quiet, -q Suppress console output");
        Console.WriteLine(" --max-threads=N Maximum parallel threads (default: CPU count)");
        Console.WriteLine(" --baseline <file> Load baseline violations from file for comparison");
        Console.WriteLine(" --create-baseline Create baseline file with current violations (requires --output)");
        Console.WriteLine(" --timeout=N Analysis timeout in seconds (default: 600)");
        Console.WriteLine(" --help, -h Show this help message");
        Console.WriteLine(" --version Show version information");
        Console.WriteLine();
        Console.WriteLine("Examples:");
        Console.WriteLine(" roslyn-guard-analyzer ./src/MyProject.csproj");
        Console.WriteLine(" roslyn-guard-analyzer . --format json --output report.json");
        Console.WriteLine(" roslyn-guard-analyzer ./src -r LYR001,NAM001 --strict");
    }

    /// <summary>
    /// Displays version information.
    /// </summary>
    private static void ShowVersion()
    {
        Console.WriteLine("Roslyn Guard Analyzer v1.0.0");
        Console.WriteLine("Copyright (c) 2026 Vladyslav Zaiets");
    }
}
