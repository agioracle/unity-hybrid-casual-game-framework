using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Uses Unity's exact compiler inputs and bound symbols; aliases and fully qualified names are equivalent.
static class ContractCheck
{
    static readonly SymbolDisplayFormat Format = new SymbolDisplayFormat(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Omitted,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters | SymbolDisplayGenericsOptions.IncludeTypeConstraints | SymbolDisplayGenericsOptions.IncludeVariance,
        memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility | SymbolDisplayMemberOptions.IncludeModifiers | SymbolDisplayMemberOptions.IncludeType | SymbolDisplayMemberOptions.IncludeParameters | SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeConstantValue,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType | SymbolDisplayParameterOptions.IncludeName | SymbolDisplayParameterOptions.IncludeDefaultValue | SymbolDisplayParameterOptions.IncludeParamsRefOut | SymbolDisplayParameterOptions.IncludeOptionalBrackets,
        propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);
    static readonly List<object> Diagnostics = new List<object>();
    static readonly List<object> Exemptions = new List<object>();
    static void Error(string rule, SyntaxNode node, string message)
    {
        var span = node.GetLocation().GetLineSpan();
        var line = span.StartLinePosition.Line;
        var source = node.SyntaxTree.GetText();
        var comment = source.Lines[line].ToString();
        var marker = "// hcgf-allow " + rule + ": ";
        var offset = comment.IndexOf(marker, StringComparison.Ordinal);
        if (offset >= 0 && comment.Substring(offset + marker.Length).Trim().Length >= 20)
        { Exemptions.Add(new { rule, path = span.Path, line = line + 1, reason = comment.Substring(offset + marker.Length).Trim() }); return; }
        Diagnostics.Add(new { rule, path = span.Path, line = line + 1, message });
    }
    static bool Critical(ITypeSymbol type)
    {
        if (type == null) return false;
        var name = type.ToDisplayString();
        if (name == "HCGF.Core.OperationResult" || name == "HCGF.Save.SaveCommitResult") return true;
        return type is INamedTypeSymbol n && n.Name == "UniTask" && n.TypeArguments.Any(Critical);
    }
    static void Analyze(CSharpCompilation compilation, string assembly)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree); var root = tree.GetRoot();
            foreach (var node in root.DescendantNodes())
            {
                var symbol = model.GetSymbolInfo(node).Symbol;
                if (symbol is IAliasSymbol alias) symbol = alias.Target;
                if (node is InvocationExpressionSyntax || node is ObjectCreationExpressionSyntax || node is MemberAccessExpressionSyntax)
                {
                    var owner = symbol?.ContainingType?.ToDisplayString() ?? "";
                    var task = owner.StartsWith("System.Threading.Tasks.Task", StringComparison.Ordinal);
                    if ((owner == "System.Threading.Thread" && (symbol.Name == ".ctor" || symbol.Name == "Start" || symbol.Name == "Sleep")) ||
                        (task && (symbol.Name == "Run" || symbol.Name == "Wait" || symbol.Name == "WaitAll" || symbol.Name == "WaitAny" || symbol.Name == "Result")) ||
                        (symbol?.Name == "GetResult" && owner.Contains("Awaiter")))
                        // Diagnose call sites once, except property reads which have no invocation node.
                        if (!(node is MemberAccessExpressionSyntax) || symbol is IPropertySymbol) Error("HCGF001", node, "Use PlayerLoop UniTask/await; blocking and worker threads are unsupported.");
                    if (assembly.StartsWith("Game.") || assembly.StartsWith("HCGF.Template."))
                    {
                        var ns = symbol?.ContainingNamespace?.ToDisplayString() ?? "";
                        if (ns == "YooAsset" || ns.StartsWith("WeChatWASM") || ns.StartsWith("TTSDK"))
                            if (!(node is MemberAccessExpressionSyntax) || symbol is IPropertySymbol || symbol is IFieldSymbol)
                                Error("HCGF002", node, "Access assets and platform SDKs through HCGF contracts.");
                        if (owner == "HCGF.Platform.IIapService" && node is InvocationExpressionSyntax)
                            Error("HCGF006", node, "Legacy store callbacks cannot establish verified ownership. Use IPurchaseService and its recoverable ledger.");
                        if (owner == "UnityEngine.PlayerPrefs" && node is InvocationExpressionSyntax)
                            Error("HCGF003", node, "Persistent game state must use scoped Save models; direct PlayerPrefs bypasses ownership.");
                    }
                }
                if (node is InvocationExpressionSyntax && symbol?.Name == "ChangeStateAsync" && symbol.ContainingNamespace?.ToDisplayString() == "HCGF.Core.FSM")
                {
                    var method = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
                    if (method != null && (method.Identifier.Text == "EnterAsync" || method.Identifier.Text == "ExitAsync"))
                        Error("HCGF005", node, "Lifecycle navigation may wait on itself. Use DeferStateChange.");
                }
                if (node is InvocationExpressionSyntax && symbol is IMethodSymbol open && open.Name == "OpenAsync" &&
                    open.ContainingNamespace?.ToDisplayString() == "HCGF.UI" && open.TypeArguments.Length == 1 &&
                    open.TypeArguments[0] is INamedTypeSymbol presenter && presenter.AllInterfaces.Any(i =>
                        i.Name == "IPresenter" && i.Arity == 1 && i.ContainingNamespace.ToDisplayString() == "HCGF.UI"))
                    Error("HCGF007", node, "This window requires typed arguments; use OpenAsync<TPresenter, TArgs>.");
                if (node is ExpressionStatementSyntax statement)
                {
                    var expression = statement.Expression;
                    // Await alone still discards a business result; Forget on a critical generic task also loses it.
                    if (!(expression is AssignmentExpressionSyntax) && (Critical(model.GetTypeInfo(expression).Type) ||
                        expression is InvocationExpressionSyntax call && call.Expression is MemberAccessExpressionSyntax member && member.Name.Identifier.Text == "Forget" && Critical(model.GetTypeInfo(member.Expression).Type)))
                        Error("HCGF004", node, "Inspect the operation result, including PendingRecovery, before proceeding.");
                    if (expression is AssignmentExpressionSyntax assignment && assignment.Left.ToString() == "_" && Critical(model.GetTypeInfo(assignment.Right).Type))
                        Error("HCGF004", node, "Do not discard a critical operation result.");
                }
            }
        }
    }
    static bool Visible(ISymbol s) => s.DeclaredAccessibility == Accessibility.Public || s.DeclaredAccessibility == Accessibility.Protected || s.DeclaredAccessibility == Accessibility.ProtectedOrInternal;
    static void Inventory(INamespaceOrTypeSymbol scope, string assembly, SortedSet<string> api)
    {
        foreach (var symbol in scope.GetMembers())
        {
            if (symbol is INamespaceSymbol ns) { Inventory(ns, assembly, api); continue; }
            if (!Visible(symbol) || (symbol.IsImplicitlyDeclared && !(symbol is IMethodSymbol constructor && constructor.MethodKind == MethodKind.Constructor))) continue;
            if (symbol is INamedTypeSymbol type)
            {
                var bases = (type.BaseType == null ? "" : type.BaseType.ToDisplayString(Format)) + ";" + string.Join(",", type.Interfaces.Select(x => x.ToDisplayString(Format)).OrderBy(x => x));
                api.Add(assembly + "|type|" + type.TypeKind + "|" + type.DeclaredAccessibility + ":sealed=" + type.IsSealed + ":abstract=" + type.IsAbstract + ":readonly=" + type.IsReadOnly + "|" + type.ToDisplayString(Format) + "|" + bases);
                Inventory(type, assembly, api);
            }
            else if (!(symbol is IMethodSymbol method && (method.MethodKind == MethodKind.PropertyGet || method.MethodKind == MethodKind.PropertySet || method.MethodKind == MethodKind.EventAdd || method.MethodKind == MethodKind.EventRemove)))
                api.Add(assembly + "|" + symbol.Kind + "|" + (symbol.ContainingType?.TypeKind == TypeKind.Interface ? "SPI|" : "API|") + symbol.ToDisplayString(Format));
        }
    }
    static void SelfTest()
    {
        const string source = @"using Alias = System.Threading.Tasks.Task;
namespace HCGF.Core { public struct OperationResult { } }
namespace UnityEngine { public static class PlayerPrefs { public static void SetInt(string key,int value) {} } }
namespace HCGF.Platform { public interface IIapService { void PurchaseAsync(); } }
namespace HCGF.Core.FSM { public interface IGameStateMachine { void ChangeStateAsync(); } }
namespace YooAsset { public sealed class Handle { } }
namespace HCGF.UI { public interface IPresenter<T> { } public class Window : IPresenter<int> { } public class UIService { public void OpenAsync<T>() { } public void OpenAsync<T,A>(A arg) { } } }
namespace Fixture {
public class Consumer {
HCGF.Core.OperationResult Claim() => default;
void EnterAsync(HCGF.Core.FSM.IGameStateMachine state) { state.ChangeStateAsync(); }
void Store(HCGF.Platform.IIapService store) { store.PurchaseAsync(); }
void Window(HCGF.UI.UIService ui) { ui.OpenAsync<HCGF.UI.Window>(); }
void ValidWindow(HCGF.UI.UIService ui) { ui.OpenAsync<HCGF.UI.Window,int>(42); }
void Invalid() { var directSdk = new YooAsset.Handle(); Alias.FromResult(1).GetAwaiter().GetResult(); Alias.Run(() => {}); global::System.Threading.Tasks.Task.Delay(1).Wait(); var value = Alias.FromResult(1).Result; Claim(); _ = Claim(); UnityEngine.PlayerPrefs.SetInt(""coin"", 1); }
async System.Threading.Tasks.Task Valid() { await Alias.Delay(1); var result = Claim(); }
void LocalException() { Claim(); } // hcgf-allow HCGF004: Fixture exercises a reviewed local exemption only.
} }";
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator).Select(x => MetadataReference.CreateFromFile(x));
        var compilation = CSharpCompilation.Create("Game.ContractFixture", new[] { CSharpSyntaxTree.ParseText(source, path: "fixed-rule-fixture.cs") }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error)) throw new Exception("Rule fixture did not compile.");
        Analyze(compilation, "Game.ContractFixture");
        if (Diagnostics.Count != 11 || Exemptions.Count != 1) throw new Exception("Semantic rule regression: expected eleven invalid sites and one local exemption, got " + Diagnostics.Count + "/" + Exemptions.Count);
        Diagnostics.Clear(); Exemptions.Clear();
    }
    static int Main(string[] args)
    {
        try
        {
            SelfTest();
            var request = JsonDocument.Parse(File.ReadAllText(args[0])).RootElement;
            var project = request.GetProperty("project").GetString();
            var api = new SortedSet<string>(StringComparer.Ordinal); var count = 0;
            foreach (var entry in request.GetProperty("compilations").EnumerateArray())
            {
                var name = entry.GetProperty("name").GetString();
                var parsed = CSharpCommandLineParser.Default.Parse(File.ReadAllLines(entry.GetProperty("rsp").GetString()), project, null);
                var files = entry.TryGetProperty("sources", out var fixtureSources) ? fixtureSources.EnumerateArray().Select(x => x.GetString()).ToArray() : parsed.SourceFiles.Select(x => x.Path).ToArray();
                var trees = files.Select(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x), parsed.ParseOptions, x)).ToArray();
                var references = parsed.MetadataReferences.Select(x => MetadataReference.CreateFromFile(Path.GetFullPath(x.Reference, project), x.Properties)).ToList();
                if (entry.TryGetProperty("extraReferences", out var extras))
                    references.AddRange(extras.EnumerateArray().Select(x => MetadataReference.CreateFromFile(x.GetString())));
                var compilation = CSharpCompilation.Create(name, trees, references, parsed.CompilationOptions);
                var errors = compilation.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
                if (errors.Length > 0) throw new InvalidOperationException(name + ": semantic compilation failed: " + string.Join("; ", errors.Take(5).Select(x => x.ToString())));
                Analyze(compilation, name);
                if (name.StartsWith("HCGF.")) Inventory(compilation.Assembly.GlobalNamespace, name, api);
                count++;
            }
            if (count == 0 || api.Count == 0) throw new InvalidOperationException("No contract assemblies inspected.");
            File.WriteAllText(request.GetProperty("output").GetString(), JsonSerializer.Serialize(new { status = Diagnostics.Count == 0 ? "Passed" : "Failed", assemblies = count, diagnostics = Diagnostics, exemptions = Exemptions, selfTests = "Passed", api = api.ToArray() }, new JsonSerializerOptions { WriteIndented = true }));
            return Diagnostics.Count == 0 ? 0 : 1;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }
    }
}
