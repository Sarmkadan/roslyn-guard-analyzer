#nullable enable
// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =====================================================================

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System;
using System.IO;
using System.Threading;

using Microsoft.Extensions.Logging;

using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Exceptions;

namespace RoslynGuardAnalyzer.Services;

/// <summary>
/// Configuration for parallel analysis
/// </summary>
public static class ParallelAnalysisConfig
{
    private const int MaxFileParallelismCap = 8;
    private const int MaxRuleParallelismCap = 4;

    /// <summary>
    /// Maximum degree of parallelism for file processing
    /// </summary>
    public static int MaxDegreeOfParallelism { get; set; } = Math.Min(Environment.ProcessorCount, MaxFileParallelismCap);

    /// <summary>
    /// Maximum degree of parallelism for rule execution
    /// </summary>
    public static int MaxRuleParallelism { get; set; } = Math.Min(Environment.ProcessorCount, MaxRuleParallelismCap);
}

/// <summary>
/// Orchestrates the complete analysis workflow for projects and files.
/// </summary>
public sealed class AnalysisService : IAnalysisService
{
    private const string DefaultTargetFramework = "net10.0";
    private const string CSharpFileExtension = ".cs";
    private const string CSharpSearchPattern = "*" + CSharpFileExtension;

    private const string ProjectPathRequiredMessage = "Project path cannot be null or empty.";
    private const string FilePathRequiredMessage = "File path cannot be null or empty.";
    private const string InvalidProjectPathMessage = "Invalid project path";
    private const string FileNotFoundPrefix = "File not found: ";
    private const string UnsupportedFileTypeMessage = "Only C# files (" + CSharpFileExtension + ") are supported";
    private const string AnalysisFailedPrefix = "Analysis failed: ";
    private const string FileAnalysisFailedPrefix = "File analysis failed: ";
    private const string ProjectAnalysisErrorPrefix = "Failed to analyze project at ";
    private const string FileAnalysisErrorPrefix = "Failed to analyze file ";
    private const string ParseErrorPrefix = "Error parsing file: ";
    private const string ParseWarningPrefix = "Warning: Could not parse ";

    private readonly IRuleEngine _ruleEngine;
    private readonly IValidationService _validationService;

    public AnalysisService(IRuleEngine ruleEngine, IValidationService validationService)
    {
        _ruleEngine = ruleEngine ?? throw new ArgumentNullException(nameof(ruleEngine));
        _validationService = validationService ?? throw new ArgumentNullException(nameof(validationService));
    }

    /// <summary>
    /// Analyzes a project asynchronously and returns the analysis result.
    /// </summary>
    public async Task<AnalysisResult> AnalyzeProjectAsync(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            throw new ArgumentException(ProjectPathRequiredMessage, nameof(projectPath));

        var validation = _validationService.ValidateProjectPath(projectPath);
        if (!validation.IsValid)
            throw new ConfigurationException(validation.Error ?? InvalidProjectPathMessage);

        var result = new AnalysisResult(
            Path.GetFileNameWithoutExtension(projectPath),
            projectPath);

        try
        {
            var project = LoadProjectMetadata(projectPath);
            result.TotalFilesAnalyzed = project.SourceFiles.Count;

            var codeElements = await ExtractCodeElementsAsync(project);
            result.TotalElementsAnalyzed = codeElements.Count;

            foreach (var element in codeElements)
            {
                result.AddAnalyzedElement(element);
            }

            var violations = await _ruleEngine.ExecuteAllRulesAsync(codeElements);
            result.AddViolations(violations);

            result.MarkAsCompleted();

            Console.WriteLine(AnalyzerConstants.Messages.AnalysisCompleted);
        }
        catch (Exception ex)
        {
            result.MarkAsFailed($"{AnalysisFailedPrefix}{ex.Message}");
            throw new AnalysisException($"{ProjectAnalysisErrorPrefix}{projectPath}", ex);
        }

        return result;
    }

    /// <summary>
    /// Analyzes a single file asynchronously.
    /// </summary>
    public async Task<AnalysisResult> AnalyzeFileAsync(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException(FilePathRequiredMessage, nameof(filePath));

        if (!File.Exists(filePath))
            throw new FileAccessException(filePath, $"{FileNotFoundPrefix}{filePath}");

        if (!filePath.EndsWith(CSharpFileExtension, StringComparison.OrdinalIgnoreCase))
            throw new FileAccessException(filePath, UnsupportedFileTypeMessage);

        var result = new AnalysisResult(
            Path.GetFileNameWithoutExtension(filePath),
            filePath);

        try
        {
            var codeElements = await ExtractCodeElementsFromFileAsync(filePath);
            result.TotalElementsAnalyzed = codeElements.Count;
            result.TotalFilesAnalyzed = 1;

            foreach (var element in codeElements)
            {
                result.AddAnalyzedElement(element);
            }

            var violations = await _ruleEngine.ExecuteAllRulesAsync(codeElements);
            result.AddViolations(violations);

            result.MarkAsCompleted();
        }
        catch (Exception ex)
        {
            result.MarkAsFailed($"{FileAnalysisFailedPrefix}{ex.Message}");
            throw new AnalysisException($"{FileAnalysisErrorPrefix}{filePath}", ex);
        }

        return result;
    }

    /// <summary>
    /// Loads project metadata from the project file.
    /// </summary>
    private AnalysisProject LoadProjectMetadata(string projectPath)
    {
        var project = new AnalysisProject(
            Path.GetFileNameWithoutExtension(projectPath),
            projectPath);

        var projectDir = Path.GetDirectoryName(projectPath) ?? Directory.GetCurrentDirectory();

        var csFiles = Directory.GetFiles(projectDir, CSharpSearchPattern, SearchOption.AllDirectories);
        foreach (var file in csFiles)
        {
            // Skip build output and VCS directories. Match whole path segments only,
            // so files like "Binding.cs" or folders like "Turbine/" are not excluded.
            if (IsInExcludedDirectory(file))
                continue;

            project.AddSourceFile(file);
        }

        // Set .NET 10 as default
        project.TargetFramework = DefaultTargetFramework;
        project.SetProperty("TargetFramework", DefaultTargetFramework);

        return project;
    }

    private static readonly HashSet<string> ExcludedDirectoryNames =
        new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git" };

    /// <summary>
    /// Returns true when any directory segment of the path is a build-output
    /// or VCS directory (bin, obj, .git). Compares whole segments, not substrings.
    /// </summary>
    private static bool IsInExcludedDirectory(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        while (!string.IsNullOrEmpty(dir))
        {
            var segment = Path.GetFileName(dir);
            if (ExcludedDirectoryNames.Contains(segment))
                return true;
            dir = Path.GetDirectoryName(dir);
        }
        return false;
    }

    /// <summary>
    /// Extracts code elements from all files in a project using parallel processing.
    /// </summary>
    private async Task<List<CodeElement>> ExtractCodeElementsAsync(AnalysisProject project)
    {
        var allFiles = project.GetCSharpFiles().ToList();
        var elements = new ConcurrentBag<CodeElement>();
        var parseExceptions = new ConcurrentBag<Exception>();

        // Process files in parallel with bounded degree of parallelism
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = ParallelAnalysisConfig.MaxDegreeOfParallelism
        };

        await Parallel.ForEachAsync(allFiles, parallelOptions, async (file, cancellationToken) =>
        {
            try
            {
                var fileElements = await ExtractCodeElementsFromFileAsync(file);
                foreach (var element in fileElements)
                {
                    elements.Add(element);
                }
            }
            catch (ParseException ex)
            {
                parseExceptions.Add(ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                parseExceptions.Add(new ParseException(file, $"{ParseErrorPrefix}{ex.Message}", ex));
            }
        });

        // Log parse exceptions
        foreach (var ex in parseExceptions)
        {
            Console.WriteLine($"{ParseWarningPrefix}{ex.Message}");
        }

        // Merge partial classes across multiple files
        var mergedElements = new List<CodeElement>();
        var groupedClasses = elements
            .Where(e => e.ElementType == CodeElementType.Class)
            .GroupBy(e => new { e.Namespace, e.Name })
            .ToList();

        foreach (var group in groupedClasses)
        {
            var first = group.First();
            if (group.Count() > 1)
            {
                // Merge attributes and dependencies
                foreach (var other in group.Skip(1))
                {
                    first.Attributes.AddRange(other.Attributes);
                    first.Dependencies.AddRange(other.Dependencies);
                    first.Attributes = first.Attributes.Distinct().ToList();
                    first.Dependencies = first.Dependencies.Distinct().ToList();
                }
            }
            mergedElements.Add(first);
        }

        // Add non-class elements
        mergedElements.AddRange(elements.Where(e => e.ElementType != CodeElementType.Class));

        return mergedElements;
    }

    /// <summary>
    /// Extracts code elements from a single file.
    /// </summary>
    private async Task<List<CodeElement>> ExtractCodeElementsFromFileAsync(string filePath)
    {
        var elements = new List<CodeElement>();

        try
        {
            var content = await File.ReadAllTextAsync(filePath);
            if (string.IsNullOrWhiteSpace(content))
                return elements;

            // Simple parsing: extract class, interface, method declarations
            var lines = content.Split('\n');
            var currentNamespace = string.Empty;
            var currentClass = string.Empty;

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();

                if (line.StartsWith("namespace "))
                {
                    currentNamespace = ExtractIdentifier(line, "namespace ");
                }

                if (line.Contains("class "))
                {
                    var className = ExtractIdentifier(line, "class ");
                    currentClass = className;

                    var classElement = new CodeElement(className, CodeElementType.Class, filePath)
                    {
                        Namespace = currentNamespace,
                        StartLineNumber = i + 1,
                        IsPublic = line.Contains("public"),
                        IsAbstract = line.Contains("abstract"),
                        IsStatic = line.Contains("static")
                    };

                    elements.Add(classElement);
                }

                if (line.Contains("interface "))
                {
                    var interfaceName = ExtractIdentifier(line, "interface ");

                    var interfaceElement = new CodeElement(interfaceName, CodeElementType.Interface, filePath)
                    {
                        Namespace = currentNamespace,
                        StartLineNumber = i + 1,
                        IsPublic = line.Contains("public")
                    };

                    elements.Add(interfaceElement);
                }

                if (line.Contains("public ") && line.Contains("(") && !line.Contains("class ") && !line.Contains("interface "))
                {
                    var methodName = ExtractMethodName(line);
                    if (!string.IsNullOrEmpty(methodName))
                    {
                        var methodElement = new CodeElement(methodName, CodeElementType.Method, filePath)
                        {
                            Namespace = currentNamespace,
                            ParentName = currentClass,
                            StartLineNumber = i + 1,
                            IsPublic = true,
                            IsAsync = line.Contains("async"),
                            ReturnType = ExtractReturnType(line)
                        };

                        elements.Add(methodElement);
                    }
                }

                // Detect catch blocks. This must be a top-level check: catch lines
                // never contain "public ", so nesting it in the method branch above
                // would make it unreachable.
                if (line.StartsWith("catch", StringComparison.Ordinal) && line.Contains("("))
                {
                    // Extract catch block identifier (exception variable name)
                        var catchKeywordIndex = line.IndexOf("catch", StringComparison.OrdinalIgnoreCase);
                        var openParenIndex = line.IndexOf('(', catchKeywordIndex);
                        var closeParenIndex = line.IndexOf(')', openParenIndex);

                        if (openParenIndex > 0 && closeParenIndex > openParenIndex)
                        {
                            var exceptionTypePart = line.Substring(openParenIndex + 1, closeParenIndex - openParenIndex - 1).Trim();
                            var exceptionVarName = string.Empty;

                            // Extract exception variable name if present (e.g., "catch (Exception ex)")
                            if (!string.IsNullOrEmpty(exceptionTypePart))
                            {
                                var spaceIndex = exceptionTypePart.LastIndexOf(' ');
                                if (spaceIndex > 0 && spaceIndex < exceptionTypePart.Length - 1)
                                {
                                    exceptionVarName = exceptionTypePart.Substring(spaceIndex + 1).Trim();
                                }
                            }

                            var catchBlockName = string.IsNullOrEmpty(exceptionVarName)
                                ? "catch"
                                : $"catch ({exceptionVarName})" ;

                            var catchElement = new CodeElement(catchBlockName, CodeElementType.CatchBlock, filePath)
                            {
                                Namespace = currentNamespace,
                                ParentName = currentClass,
                                StartLineNumber = i + 1,
                                IsPublic = true
                            };

                            elements.Add(catchElement);
                        }
                }
            }
        }
        catch (Exception ex)
        {
            throw new ParseException(filePath, $"{ParseErrorPrefix}{ex.Message}", ex);
        }

        return elements;
    }

    /// <summary>
    /// Extracts an identifier from a declaration line.
    /// </summary>
    private string ExtractIdentifier(string line, string keyword)
    {
        var index = line.IndexOf(keyword) + keyword.Length;
        var endIndex = line.IndexOfAny(new[] { ' ', ':', '{', '(' }, index);
        if (endIndex == -1) endIndex = line.Length;

        return line.Substring(index, endIndex - index).Trim();
    }

    /// <summary>
    /// Keywords that can directly precede '(' in a declaration line but are not method names,
    /// e.g. the tuple return type in "public (int, int) Pair()" or "new(1, 2)".
    /// </summary>
    private static readonly HashSet<string> NonMethodKeywords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "async", "virtual", "override",
        "abstract", "sealed", "extern", "unsafe", "new", "partial", "readonly", "const"
    };

    /// <summary>
    /// Extracts the method name from a declaration line: the identifier immediately before the
    /// first parameter list, skipping whitespace and generic arguments (e.g. "Load" in
    /// "Load&lt;T&gt;(int id)"). Parentheses inside [attribute] brackets are ignored. Returns an
    /// empty string when the line has no such identifier.
    /// </summary>
    private static string ExtractMethodName(string line)
    {
        var bracketDepth = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '[')
            {
                bracketDepth++;
            }
            else if (c == ']')
            {
                bracketDepth = Math.Max(0, bracketDepth - 1);
            }
            else if (c == '(' && bracketDepth == 0)
            {
                var name = IdentifierBeforeParen(line, i);
                if (name.Length > 0 && !NonMethodKeywords.Contains(name))
                    return name;
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// Returns the identifier that ends right before the '(' at <paramref name="openParenIndex"/>,
    /// or an empty string when there is none.
    /// </summary>
    private static string IdentifierBeforeParen(string line, int openParenIndex)
    {
        var end = SkipWhitespaceBackward(line, openParenIndex);

        if (end > 0 && line[end - 1] == '>')
        {
            end = GenericArgumentsStartBackward(line, end);
            if (end < 0) return string.Empty;
            end = SkipWhitespaceBackward(line, end);
        }

        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(line[start - 1]) || line[start - 1] == '_'))
            start--;

        return start == end ? string.Empty : line.Substring(start, end - start);
    }

    private static int SkipWhitespaceBackward(string line, int index)
    {
        while (index > 0 && char.IsWhiteSpace(line[index - 1]))
            index--;
        return index;
    }

    /// <summary>
    /// Given the index just past a closing '&gt;', returns the index of the matching '&lt;',
    /// or -1 when it is unbalanced.
    /// </summary>
    private static int GenericArgumentsStartBackward(string line, int endExclusive)
    {
        var depth = 0;
        for (var j = endExclusive - 1; j >= 0; j--)
        {
            if (line[j] == '>')
            {
                depth++;
            }
            else if (line[j] == '<')
            {
                depth--;
                if (depth == 0) return j;
            }
        }

        return -1;
    }

    /// <summary>
    /// Extracts return type from a method declaration.
    /// </summary>
    private string ExtractReturnType(string line)
    {
        var words = line.Split(' ');
        // Return type is typically before the method name, after access modifier
        for (int i = 0; i < words.Length - 1; i++)
        {
            if ((words[i] == "public" || words[i] == "private" || words[i] == "protected")
                && words[i + 1] != "class" && words[i + 1] != "interface")
            {
                // Constructors have no return type: "public Foo(int x)" or "public Foo (int x)".
                if (words[i + 1].Contains('(') || (i + 2 < words.Length && words[i + 2].StartsWith('(')))
                    return string.Empty;

                if (i + 2 < words.Length && words[i + 1] != "async")
                    return words[i + 1];

                if (i + 3 < words.Length && words[i + 1] == "async")
                    return words[i + 2];
            }
        }

        return string.Empty;
    }
}
