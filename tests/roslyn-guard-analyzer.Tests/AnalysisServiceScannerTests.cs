#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using FluentAssertions;
using NSubstitute;
using RoslynGuardAnalyzer.Core;
using RoslynGuardAnalyzer.Domain.Models;
using RoslynGuardAnalyzer.Services;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Pins the line-based scanner in <see cref="AnalysisService"/> on tricky input: comments, string
/// literals, generic constraints, namespace forms, records, partial classes, catch clauses and
/// CRLF line endings. Cases where the scanner currently gives the wrong answer are skipped with
/// the bug named in the skip reason.
/// </summary>
public sealed class AnalysisServiceScannerTests
{
    [Fact]
    public async Task AnalyzeFileAsync_ClassKeywordInLineComment_ClassAfterCommentStillFound()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    // this class handles orders\n    public class Order\n    {\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var classes = result.AnalyzedElements.Where(e => e.ElementType == CodeElementType.Class).ToList();
            classes.Select(e => e.Name).Should().Contain("Order");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact(Skip = "Bug: the scanner matches 'class ' inside a // comment and reports the word 'handles' as a class.")]
    public async Task AnalyzeFileAsync_ClassKeywordInLineComment_ProducesNoClassElement()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync("// this class handles orders\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            result.AnalyzedElements.Where(e => e.ElementType == CodeElementType.Class).Should().BeEmpty();
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact(Skip = "Bug: the scanner matches 'class ' inside a string literal and reports 'Widget\";' as a class name.")]
    public async Task AnalyzeFileAsync_ClassKeywordInStringLiteral_ProducesNoClassElement()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public class Greeter\n    {\n        private static readonly string Label = \"class Widget\";\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            result.AnalyzedElements
                .Where(e => e.ElementType == CodeElementType.Class)
                .Select(e => e.Name)
                .Should().Equal("Greeter");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_ClassConstraintOnOwnLine_DoesNotCreateExtraClass()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public class Repo<T>\n        where T : class\n    {\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            result.AnalyzedElements.Count(e => e.ElementType == CodeElementType.Class).Should().Be(1);
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact(Skip = "Bug: type parameters are kept in the class name, so 'public class Repo<T>' yields Name 'Repo<T>'.")]
    public async Task AnalyzeFileAsync_GenericClassWithInlineClassConstraint_NameExcludesTypeParameters()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public class Repo<T> where T : class\n    {\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var repo = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Class);
            repo.Name.Should().Be("Repo");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_BlockNamespace_SetsNamespaceOnClass()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public class Order\n    {\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var order = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Class);
            order.Namespace.Should().Be("Shop");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact(Skip = "Bug: ExtractIdentifier does not stop at ';', so file-scoped 'namespace Shop;' yields Namespace 'Shop;'.")]
    public async Task AnalyzeFileAsync_FileScopedNamespace_SetsNamespaceWithoutSemicolon()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop;\n\npublic class Order\n{\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var order = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Class);
            order.Namespace.Should().Be("Shop");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact(Skip = "Bug: 'public record Order(...)' is not recognised as a type; the line falls into the method branch and is reported as a Method named 'Order'.")]
    public async Task AnalyzeFileAsync_PublicRecordDeclaration_IsNotReportedAsMethod()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop;\n\npublic record Order(string Id, decimal Total);\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            result.AnalyzedElements
                .Should().NotContain(e => e.ElementType == CodeElementType.Method && e.Name == "Order");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_SealedPartialPublicClass_SetsClassFlags()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public sealed partial class Order\n    {\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var order = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Class);
            order.Name.Should().Be("Order");
            order.IsPublic.Should().BeTrue();
            order.IsAbstract.Should().BeFalse();
            order.IsStatic.Should().BeFalse();
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeProjectAsync_PartialClassSplitAcrossFiles_MergesIntoSingleClass()
    {
        // Arrange
        var service = CreateProjectService();
        var project = await WriteProjectAsync(
            ("Order.Part1.cs", "namespace Shop\n{\n    public partial class Order\n    {\n    }\n}\n"),
            ("Order.Part2.cs", "namespace Shop\n{\n    public partial class Order\n    {\n    }\n}\n"));

        try
        {
            // Act
            var result = await service.AnalyzeProjectAsync(project.ProjectPath);

            // Assert
            var orders = result.AnalyzedElements
                .Where(e => e.ElementType == CodeElementType.Class && e.Name == "Order")
                .ToList();
            orders.Should().HaveCount(1);
            orders[0].Namespace.Should().Be("Shop");
        }
        finally
        {
            project.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_CatchWithExceptionAndWhenFilter_ExtractsExceptionVariableName()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\n{\n    public class Handler\n    {\n        public void Run()\n        {\n" +
            "            try { Work(); }\n" +
            "            catch (Exception ex) when (ex.Message.Length > 0)\n" +
            "            {\n            }\n        }\n    }\n}\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var catchBlock = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.CatchBlock);
            catchBlock.Name.Should().Be("catch (ex)");
            catchBlock.ParentName.Should().Be("Handler");
        }
        finally
        {
            file.Dispose();
        }
    }

    [Fact]
    public async Task AnalyzeFileAsync_CrlfLineEndings_ProducesCleanNamesAndLineNumbers()
    {
        // Arrange
        var service = CreateService();
        var file = await WriteSourceFileAsync(
            "namespace Shop\r\n{\r\n    public class Order\r\n    {\r\n        public void Ship(int id)\r\n        {\r\n        }\r\n    }\r\n}\r\n");

        try
        {
            // Act
            var result = await service.AnalyzeFileAsync(file.FilePath);

            // Assert
            var order = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Class);
            order.Name.Should().Be("Order");
            order.Namespace.Should().Be("Shop");
            order.StartLineNumber.Should().Be(3);

            var ship = result.AnalyzedElements.Single(e => e.ElementType == CodeElementType.Method);
            ship.Name.Should().Be("Ship");
            ship.ReturnType.Should().Be("void");
            ship.StartLineNumber.Should().Be(5);
        }
        finally
        {
            file.Dispose();
        }
    }

    private static AnalysisService CreateService()
    {
        var ruleEngine = Substitute.For<IRuleEngine>();
        ruleEngine.ExecuteAllRulesAsync(Arg.Any<List<CodeElement>>())
            .Returns(Task.FromResult(new List<RuleViolation>()));

        return new AnalysisService(ruleEngine, Substitute.For<IValidationService>());
    }

    private static AnalysisService CreateProjectService()
    {
        var ruleEngine = Substitute.For<IRuleEngine>();
        ruleEngine.ExecuteAllRulesAsync(Arg.Any<List<CodeElement>>())
            .Returns(Task.FromResult(new List<RuleViolation>()));

        var validation = Substitute.For<IValidationService>();
        validation.ValidateProjectPath(Arg.Any<string>()).Returns((true, (string?)null));

        return new AnalysisService(ruleEngine, validation);
    }

    /// <summary>
    /// Writes a single C# file into a fresh temporary directory and returns a handle that deletes
    /// the directory when disposed.
    /// </summary>
    private static async Task<TempSourceFile> WriteSourceFileAsync(string source)
    {
        var directory = CreateTempDirectory();
        var filePath = Path.Combine(directory, "Sample.cs");
        await File.WriteAllTextAsync(filePath, source);

        return new TempSourceFile(directory, filePath);
    }

    /// <summary>
    /// Writes a minimal .csproj and the given source files into a fresh temporary directory.
    /// </summary>
    private static async Task<TempProject> WriteProjectAsync(params (string FileName, string Source)[] files)
    {
        var directory = CreateTempDirectory();
        var projectPath = Path.Combine(directory, "Scanner.csproj");
        await File.WriteAllTextAsync(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        foreach (var (fileName, source) in files)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, fileName), source);
        }

        return new TempProject(directory, projectPath);
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "analysis-scanner-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class TempSourceFile : IDisposable
    {
        private readonly string _directory;

        public TempSourceFile(string directory, string filePath)
        {
            _directory = directory;
            FilePath = filePath;
        }

        public string FilePath { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class TempProject : IDisposable
    {
        private readonly string _directory;

        public TempProject(string directory, string projectPath)
        {
            _directory = directory;
            ProjectPath = projectPath;
        }

        public string ProjectPath { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }
}
