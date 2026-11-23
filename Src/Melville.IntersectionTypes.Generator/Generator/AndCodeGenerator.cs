using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net.Sockets;
using System.Text;

namespace Melville.IntersectionTypes.Generator.Generator;

internal record struct AndCodeGenerator(StructDeclarationSyntax Declaration, SemanticModel SemanticModel)
{

    public void Generate(SourceProductionContext context)
    {
        var symbol = SemanticModel.GetDeclaredSymbol(Declaration) as INamedTypeSymbol;
        if (symbol is null) throw new InvalidOperationException("Cannot find target symbol.");
        var components = symbol.GetComponentTypes(SemanticModel.Compilation).ToArray();

        if (components.Length < 2)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                            ErrorDeclarations.NeedTwoOrMoreTypes,
                            Declaration.GetLocation(),
                            symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                            ));
            return;
        }
        var engine = new InnerAndCodeGenerator(symbol, components, SemanticModel.Compilation);

        string name = engine.TargetFileName();
        string source = engine.ImplementationCode();

        context.AddSource(name, source);
    }

    private void CheckComponentTypes(
        ImmutableArray<IParameterSymbol> components, SourceProductionContext context, INamedTypeSymbol symbol)
    {
        if (components.Length < 2)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                ErrorDeclarations.NeedTwoOrMoreTypes,
                Declaration.GetLocation(),
                symbol.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                ));
        }

    }
}

internal static class GetComponentTypesImpl
{
    extension(ITypeSymbol symbol)
    {
        public IEnumerable<ITypeSymbol> GetComponentTypes(Compilation compilation)
        {
            if (compilation.GetTypeByMetadataName(SymbolNames.IIntersectionClass) is { } marker &&
                compilation.GetTypeByMetadataName(SymbolNames.IIntersection) is { } intersection)
                foreach (var parent in symbol.Interfaces)
                {
                    if (SymbolEqualityComparer.Default.Equals(parent, intersection)) continue;
                    yield return ExtractType(parent, marker);
                }
        }
    }

    private static ITypeSymbol ExtractType(ITypeSymbol symbol, ITypeSymbol marker) =>
        (symbol is INamedTypeSymbol nts &&
            SymbolEqualityComparer.Default.Equals(nts.ConstructedFrom, marker) &&
            nts.TypeArguments.Length is 1) ? nts.TypeArguments[0] : symbol;
}
