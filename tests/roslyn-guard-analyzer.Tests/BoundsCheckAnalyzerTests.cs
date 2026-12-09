#nullable enable

using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using RoslynGuardAnalyzer.Rules;
using Xunit;

namespace RoslynGuardAnalyzer.Tests;

/// <summary>
/// Integration tests for <see cref="BoundsCheckAnalyzer"/> using the Roslyn analyzer testing framework.
/// </summary>
public sealed class BoundsCheckAnalyzerTests
{
    static BoundsCheckAnalyzerTests()
    {
        // ReferenceAssemblies.Net.Net80 restores reference packages through NuGet, which throws
        // when HOME is unset (e.g. minimal CI or service environments). Fall back to the user profile.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HOME")))
        {
            Environment.SetEnvironmentVariable("HOME", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
    }

    private static CSharpAnalyzerTest<BoundsCheckAnalyzer, DefaultVerifier> CreateTest(string source)
    {
        var test = new CSharpAnalyzerTest<BoundsCheckAnalyzer, DefaultVerifier>
        {
            TestCode = source,
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };
        return test;
    }

    // ==================== Positive tests (should report diagnostics) ====================

    [Fact]
    public async Task ArrayAccess_WithParameterIndex_ReportsDiagnostic()
    {
        // Arrange
        var source = """
            using System;
            class C
            {
                void M(int[] arr, int index)
                {
                    var x = {|#0:arr[index]|};
                }
            }
            """;

        var test = CreateTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        // Act & Assert
        await test.RunAsync();
    }

    [Fact]
    public async Task ListAccess_WithParameterIndex_ReportsDiagnostic()
    {
        // Arrange
        var source = """
            using System;
            using System.Collections.Generic;
            class C
            {
                void M(List<string> list, int index)
                {
                    var x = {|#0:list[index]|};
                }
            }
            """;

        var test = CreateTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("list"));

        await test.RunAsync();
    }

    [Fact]
    public async Task SpanAccess_WithParameterIndex_ReportsDiagnostic()
    {
        // Arrange
        var source = """
            using System;
            class C
            {
                void M(Span<int> span, int index)
                {
                    var x = {|#0:span[index]|};
                }
            }
            """;

        var test = CreateTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("span"));

        await test.RunAsync();
    }

    [Fact]
    public async Task ReadOnlySpanAccess_WithParameterIndex_ReportsDiagnostic()
    {
        // Arrange
        var source = """
            using System;
            class C
            {
                void M(ReadOnlySpan<byte> span, int i)
                {
                    var x = {|#0:span[i]|};
                }
            }
            """;

        var test = CreateTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("span"));

        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_UnboundedForLoop_ReportsDiagnostic()
    {
        // A for loop that does NOT compare against the array's Length
        var source = """
            using System;
            class C
            {
                void M(int[] arr, int max)
                {
                    for (int i = 0; i < max; i++)
                    {
                        var x = {|#0:arr[i]|};
                    }
                }
            }
            """;

        var test = CreateTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        await test.RunAsync();
    }

    // ==================== Negative tests (no diagnostics expected) ====================

    [Fact]
    public async Task ArrayAccess_ConstantIndex_NoDiagnostic()
    {
        // Arrange - constant index should not trigger
        var source = """
            using System;
            class C
            {
                void M(int[] arr)
                {
                    var x = arr[0];
                    var y = arr[1];
                }
            }
            """;

        var test = CreateTest(source);
        // No expected diagnostics
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_InsideBoundedForLoop_NoDiagnostic()
    {
        // Arrange - for loop bounded by arr.Length
        var source = """
            using System;
            class C
            {
                void M(int[] arr)
                {
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var x = arr[i];
                    }
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ListAccess_InsideBoundedForLoop_NoDiagnostic()
    {
        // Arrange - for loop bounded by list.Count
        var source = """
            using System;
            using System.Collections.Generic;
            class C
            {
                void M(List<int> list)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var x = list[i];
                    }
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_InsideForeachLoop_NoDiagnostic()
    {
        // Arrange - foreach iteration implies bounds
        var source = """
            using System;
            using System.Linq;
            class C
            {
                void M(int[] arr)
                {
                    foreach (var item in arr)
                    {
                        var x = arr[0];
                    }
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_GuardedByIfLengthCheck_NoDiagnostic()
    {
        // Arrange - if (i < arr.Length) guards the access
        var source = """
            using System;
            class C
            {
                void M(int[] arr, int i)
                {
                    if (i < arr.Length)
                    {
                        var x = arr[i];
                    }
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_GuardedByPrecedingIfWithReturn_NoDiagnostic()
    {
        // Arrange - a preceding if check with early return guards the access
        var source = """
            using System;
            class C
            {
                void M(int[] arr, int i)
                {
                    if (i >= arr.Length)
                        return;
                    var x = arr[i];
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_GuardedByPrecedingIfWithThrow_NoDiagnostic()
    {
        // Arrange - a preceding if check with throw guards the access
        var source = """
            using System;
            class C
            {
                void M(int[] arr, int i)
                {
                    if (i >= arr.Length)
                        throw new ArgumentOutOfRangeException(nameof(i));
                    var x = arr[i];
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task IndexExpression_HatOperator_NoDiagnostic()
    {
        // Arrange - ^1 index expressions are runtime-bounded
        var source = """
            using System;
            class C
            {
                void M(int[] arr)
                {
                    var last = arr[^1];
                    var secondLast = arr[^2];
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task RangeExpression_NoDiagnostic()
    {
        // Arrange - range expressions are bounded by runtime
        var source = """
            using System;
            class C
            {
                void M(int[] arr)
                {
                    var slice = arr[1..3];
                    var fromEnd = arr[..^1];
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task DictionaryAccess_NotIndexable_NoDiagnostic()
    {
        // Arrange - Dictionary is not in the indexable type list
        var source = """
            using System;
            using System.Collections.Generic;
            class C
            {
                void M(Dictionary<string, int> dict, string key)
                {
                    var x = dict[key];
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    [Fact]
    public async Task ArrayAccess_PatternMatchedLength_NoDiagnostic()
    {
        // Arrange - length comparison in enclosing if guards the access
        var source = """
            using System;
            class C
            {
                void M(int[] arr)
                {
                    if (arr.Length > 3)
                    {
                        var x = arr[3];
                    }
                }
            }
            """;

        var test = CreateTest(source);
        await test.RunAsync();
    }

    // ==================== Malformed / incomplete syntax (must never throw, must skip) ====================
    // Broken sources intentionally produce compiler errors, so compiler diagnostics are not verified.
    // Any exception inside the analyzer surfaces as an AD0001 diagnostic, which fails these tests.

    private static CSharpAnalyzerTest<BoundsCheckAnalyzer, DefaultVerifier> CreateBrokenSourceTest(string source)
    {
        var test = CreateTest(source);
        test.CompilerDiagnostics = CompilerDiagnostics.None;
        return test;
    }

    [Fact]
    public async Task BrokenSyntax_UnterminatedIndexer_NoDiagnosticAndNoException()
    {
        // Arrange - the argument list and closing bracket are missing entirely
        var source = """
            class C
            {
                void M(int[] arr)
                {
                    var x = arr[
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_MissingCloseBracket_NoDiagnostic()
    {
        // Arrange - element access node is present but its ']' token is missing (ContainsDiagnostics)
        var source = """
            class C
            {
                void M(int[] arr, int i)
                {
                    var x = arr[i;
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_EmptyIndexerArgument_NoDiagnosticAndNoException()
    {
        // Arrange - an argument with no expression
        var source = """
            class C
            {
                void M(int[] arr)
                {
                    var x = arr[,];
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_UnresolvedArrayName_NoDiagnosticForErrorType()
    {
        // Arrange - 'missing' is undefined, so its type is an error type that must not be treated as checked
        var source = """
            class C
            {
                void M(int i)
                {
                    var x = missing[i];
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_UnresolvedMemberChainTarget_NoDiagnostic()
    {
        // Arrange - the indexed expression is a member access on an unknown type
        var source = """
            class C
            {
                void M(int i)
                {
                    var x = Unknown.Items[i];
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_UnresolvedGenericTarget_NoDiagnostic()
    {
        // Arrange - an unresolved generic type used as an indexing target
        var source = """
            class C
            {
                void M(int i)
                {
                    var x = Missing<int>.Value[i];
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_PartialForLoopHeader_DoesNotThrowAndKeepsBodyAnalysis()
    {
        // Arrange - the for header is missing its ')'. The body access is complete, and the header's
        // broken condition does not name 'arr' as a bounded length check, so it is still reported.
        var source = """
            class C
            {
                void M(int[] arr)
                {
                    for (int i = 0; arr.Length
                    {
                        var x = {|#0:arr[i]|};
                    }
                }
            }
            """;

        var test = CreateBrokenSourceTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        // Act & Assert
        await test.RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_IfWithoutStatement_NoDiagnosticAndNoException()
    {
        // Arrange - the if statement has a condition but its body is missing
        var source = """
            class C
            {
                void M(int[] arr, int i)
                {
                    if (i < arr.Length)
                }
            }
            """;

        // Act & Assert
        await CreateBrokenSourceTest(source).RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_LengthCheckWithEmptyCondition_DoesNotSuppressOrThrow()
    {
        // Arrange - the condition has no target before '.Length', so it must not act as a guard for arr
        var source = """
            class C
            {
                void M(int[] arr, int i)
                {
                    if (.Length > 0)
                    {
                        var x = {|#0:arr[i]|};
                    }
                }
            }
            """;

        var test = CreateBrokenSourceTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        // Act & Assert
        await test.RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_InOneMethod_StillReportsValidAccessInAnother()
    {
        // Arrange - a broken method must not stop analysis of a well-formed method in the same file
        var source = """
            class C
            {
                void Broken(int[] arr)
                {
                    var x = arr[
                }

                void Valid(int[] arr, int index)
                {
                    var y = {|#0:arr[index]|};
                }
            }
            """;

        var test = CreateBrokenSourceTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        // Act & Assert
        await test.RunAsync();
    }

    [Fact]
    public async Task BrokenSyntax_TruncatedFile_ReportsCompleteAccessWithoutThrowing()
    {
        // Arrange - the file ends in the middle of a class body; the access itself is complete
        // (only the trailing ';' is missing), so it is still reported
        var source = """
            class C
            {
                void M(int[] arr, int i)
                {
                    var x = {|#0:arr[i]|}
            """;

        var test = CreateBrokenSourceTest(source);
        test.ExpectedDiagnostics.Add(
            new DiagnosticResult(BoundsCheckAnalyzer.Rule)
                .WithLocation(0)
                .WithArguments("arr"));

        // Act & Assert
        await test.RunAsync();
    }

    // ==================== Diagnostic descriptor validation ====================

    [Fact]
    public void Rule_HasExpectedProperties()
    {
        BoundsCheckAnalyzer.Rule.Id.Should().Be("BND001");
        BoundsCheckAnalyzer.Rule.DefaultSeverity.Should().Be(DiagnosticSeverity.Warning);
        BoundsCheckAnalyzer.Rule.IsEnabledByDefault.Should().BeTrue();
        BoundsCheckAnalyzer.Rule.Category.Should().Be("RoslynGuardAnalyzer.BoundsCheck");
    }

    [Fact]
    public void Analyzer_SupportsBND001()
    {
        var analyzer = new BoundsCheckAnalyzer();
        analyzer.SupportedDiagnostics.Select(d => d.Id).Should().Contain("BND001");
    }

    [Fact]
    public void Analyzer_SupportsGRD001ConfigurationError()
    {
        var analyzer = new BoundsCheckAnalyzer();
        analyzer.SupportedDiagnostics.Select(d => d.Id).Should().Contain("GRD001");
    }
}
