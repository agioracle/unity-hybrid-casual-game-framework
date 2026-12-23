using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Use the same bound trees as the frozen API check, including nested types and closed generics.
internal sealed class CoreInventory
{
    public sealed class Usage
    {
        public string Source { get; set; }
        public SortedSet<string> Dependencies { get; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> Callers { get; } = new SortedSet<string>(StringComparer.Ordinal);
        public SortedSet<string> SerializationCandidates { get; } = new SortedSet<string>(StringComparer.Ordinal);
    }

    public readonly SortedDictionary<string, Usage> Types = new SortedDictionary<string, Usage>(StringComparer.Ordinal);

    private Usage Find(INamedTypeSymbol symbol)
    {
        if (symbol?.ContainingAssembly?.Name != "HCGF.Core") return null;
        var key = symbol.OriginalDefinition.ToDisplayString();
        if (!Types.TryGetValue(key, out var item)) Types.Add(key, item = new Usage());
        return item;
    }

    public void Inspect(CSharpCompilation compilation)
    {
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                var type = model.GetDeclaredSymbol(declaration);
                var owner = Find(type);
                if (owner != null && type.DeclaredAccessibility == Accessibility.Public)
                    owner.Source = Path.GetFileName(tree.FilePath);
                foreach (var node in declaration.DescendantNodes(n => n == declaration || !(n is BaseTypeDeclarationSyntax))
                                                .OfType<SimpleNameSyntax>())
                {
                    var symbol = model.GetSymbolInfo(node).Symbol;
                    var dependency = symbol as INamedTypeSymbol ?? symbol?.ContainingType;
                    if (dependency == null || SymbolEqualityComparer.Default.Equals(dependency.OriginalDefinition, type)) continue;
                    var referenced = Find(dependency);
                    if (owner != null && dependency.ContainingAssembly != null)
                        owner.Dependencies.Add(referenced == null ? dependency.ContainingAssembly.Name : dependency.OriginalDefinition.ToDisplayString());
                    if (referenced == null) continue;
                    var caller = compilation.AssemblyName + "/" + type.ToDisplayString();
                    referenced.Callers.Add(caller);
                    var field = node.Ancestors().OfType<FieldDeclarationSyntax>().FirstOrDefault();
                    if (field == null || !field.Declaration.Type.Span.Contains(node.Span)) continue;
                    foreach (var variable in field.Declaration.Variables)
                    {
                        var f = model.GetDeclaredSymbol(variable) as IFieldSymbol;
                        if (f == null || f.IsConst || f.IsStatic || f.IsReadOnly) continue;
                        var attributes = f.GetAttributes().Select(a => a.AttributeClass?.ToDisplayString()).ToArray();
                        if (!attributes.Contains("System.NonSerializedAttribute") && (f.DeclaredAccessibility == Accessibility.Public ||
                            attributes.Contains("UnityEngine.SerializeField") || attributes.Contains("UnityEngine.SerializeReference")))
                            referenced.SerializationCandidates.Add(caller + "." + f.Name);
                    }
                }
            }
        }
    }
}
