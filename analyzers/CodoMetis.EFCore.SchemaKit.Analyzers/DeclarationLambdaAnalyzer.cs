using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// What the lambda translator refuses where a declaration's lambda is written, reported where the
/// lambda is compiled. The translator's refusal stays: this is absent under an older compiler, a
/// disabled diagnostic, or a declaration built outside a lambda.
/// </summary>
/// <remarks>
/// A lambda is a declaration's when it is the argument of a parameter marked with an attribute named
/// <c>DeclarationLambdaAttribute</c> in a namespace of SchemaKit's. Each package defines that
/// attribute internally, so nothing is added to the public surface. The rules mirror
/// <c>Conversions</c> and the translator's <c>ConversionCheck</c> over <see cref="IOperation" />,
/// and the kernel's tests hold them to the translator over every row of the parity sweep.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DeclarationLambdaAnalyzer : DiagnosticAnalyzer
{
    private const string MarkerName = "DeclarationLambdaAttribute";
    private const string Namespace = "CodoMetis.EFCore.SchemaKit";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Descriptors.Conversion, Descriptors.EnumConversion, Descriptors.EnumValue, Descriptors.EnumCompared];

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterOperationAction(AnalyzeArgument, OperationKind.Argument);
    }

    private static void AnalyzeArgument(OperationAnalysisContext context)
    {
        var argument = (IArgumentOperation)context.Operation;
        if (argument.Parameter is not { } parameter || !IsMarked(parameter))
            return;

        foreach (var lambda in Lambdas(argument.Value))
        {
            if (lambda.Symbol.Parameters.Length != 1)
                continue;

            var body = lambda.Body.Operations.OfType<IReturnOperation>().FirstOrDefault()?.ReturnedValue;
            if (body is null)
                continue;

            new Check(lambda.Symbol.Parameters[0], context.Compilation, context.ReportDiagnostic).Visit(body);
        }
    }

    private static bool IsMarked(IParameterSymbol parameter)
        => parameter.GetAttributes().Any(a => a.AttributeClass is { Name: MarkerName } marker
                                              && marker.ContainingNamespace.ToDisplayString().StartsWith(Namespace, System.StringComparison.Ordinal));

    // A lambda, or each lambda of a list written in place: `include: [x => x.A, x => x.B]`.
    private static IEnumerable<IAnonymousFunctionOperation> Lambdas(IOperation value) => value switch
    {
        IAnonymousFunctionOperation lambda                       => [lambda],
        IConversionOperation conversion                          => Lambdas(conversion.Operand),
        IDelegateCreationOperation { Target: var target }        => Lambdas(target),
        ICollectionExpressionOperation collection                => collection.Elements.SelectMany(Lambdas),
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues.SelectMany(Lambdas),
        _                                                        => [],
    };

    /// <summary>The translator's check of the conversions in a lambda, over the operations the compiler made of it.</summary>
    private sealed class Check(IParameterSymbol entity, Compilation compilation, System.Action<Diagnostic> report)
    {
        public void Visit(IOperation? node)
        {
            if (node is null || !Reads(node))
                return;

            switch (node)
            {
                case IBinaryOperation comparison when IsComparison(comparison.OperatorKind):
                    // An enum compared with a value is written by the property's mapping, which
                    // knows how the enum is stored. Only a conversion that keeps its value is taken.
                    if (ValueComparison(comparison) is var (side, value) && TypeRules.IsEnum(Operations.Unconverted(side).Type))
                    {
                        var peeled = Operations.Peel(side);
                        foreach (var conversion in peeled.Conversions)
                            if (!TypeRules.KeepsEnum(conversion.Operand.Type!, conversion.Type!))
                                Report(Descriptors.EnumConversion, conversion, conversion.Operand.Type!, conversion.Type!);

                        if (value.ConstantValue is { HasValue: true, Value: { } number }
                            && TypeRules.Underlying(Operations.Unconverted(side).Type!) is INamedTypeSymbol { EnumUnderlyingType: { } underlying } enumType
                            && !TypeRules.EnumHolds(underlying, number, Operations.Unconverted(value).Type, enumType))
                            report(Diagnostic.Create(Descriptors.EnumValue, comparison.Syntax.GetLocation(), enumType.Name, number, underlying.Name));

                        Visit(ReferenceEquals(side, comparison.LeftOperand) ? comparison.RightOperand : comparison.LeftOperand);
                        return;
                    }

                    RefuseEnum(comparison.LeftOperand);
                    RefuseEnum(comparison.RightOperand);
                    break;

                case IConversionOperation conversion when conversion.Operand.Type is { } from && conversion.Type is { } to
                                                          && !TypeRules.IsSilentConversion(from, to, compilation):
                    Report(Descriptors.Conversion, conversion, from, to);
                    break;

                // `x.Score ?? x.Price` converts its left side without a conversion of its own in
                // the operations: the compiler keeps it on the coalesce.
                case ICoalesceOperation coalesce when coalesce.Value.Type is { } left && coalesce.Type is { } result
                                                      && !coalesce.ValueConversion.IsIdentity
                                                      && !TypeRules.IsSilentConversion(TypeRules.Underlying(left), result, compilation):
                    Report(Descriptors.Conversion, coalesce.Value, TypeRules.Underlying(left), result);
                    break;
            }

            foreach (var child in node.ChildOperations)
                Visit(child);
        }

        private void RefuseEnum(IOperation side)
        {
            if (TypeRules.IsEnum(Operations.Unconverted(side).Type))
                report(Diagnostic.Create(Descriptors.EnumCompared, side.Parent!.Syntax.GetLocation()));
        }

        private void Report(DiagnosticDescriptor descriptor, IOperation node, ITypeSymbol from, ITypeSymbol to)
            => report(Diagnostic.Create(descriptor, node.Syntax.GetLocation(),
                                        from.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                        to.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));

        // One side a property path under conversions and Nullable<T>.Value, the other a value.
        private (IOperation Side, IOperation Value)? ValueComparison(IBinaryOperation comparison)
        {
            if (IsPath(comparison.LeftOperand) && !Reads(comparison.RightOperand) && !IsNull(comparison.RightOperand))
                return (comparison.LeftOperand, comparison.RightOperand);
            if (IsPath(comparison.RightOperand) && !Reads(comparison.LeftOperand) && !IsNull(comparison.LeftOperand))
                return (comparison.RightOperand, comparison.LeftOperand);

            return null;
        }

        private static bool IsNull(IOperation value)
            => Operations.Unconverted(value).ConstantValue is { HasValue: true, Value: null };

        private bool IsPath(IOperation node)
        {
            var core = Operations.Peel(node).Core;
            while (core is IMemberReferenceOperation { Instance: { } instance })
                core = instance;

            return core is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, entity)
                   && Operations.Peel(node).Core is IMemberReferenceOperation;
        }

        // Whether a node reads the entity: its parameter, or SQL written by hand, which reads the
        // entity's table like one.
        private bool Reads(IOperation node)
            => node switch
            {
                IParameterReferenceOperation reference => SymbolEqualityComparer.Default.Equals(reference.Parameter, entity),
                IInvocationOperation { TargetMethod: { Name: "Raw", ContainingType: { Name: "Sql" } sql } } when sql.ContainingNamespace.ToDisplayString() == Namespace => true,
                _ => node.ChildOperations.Any(Reads),
            };

        private static bool IsComparison(BinaryOperatorKind kind)
            => kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThan
                    or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual;
    }
}

/// <summary>The walks of <c>Conversions</c>, over operations.</summary>
internal static class Operations
{
    public static IOperation Unconverted(IOperation node)
    {
        while (node is IConversionOperation conversion)
            node = conversion.Operand;

        return node;
    }

    /// <summary>The node under the conversions and the <c>Nullable&lt;T&gt;.Value</c> around it, and the conversions, outermost first.</summary>
    public static (IOperation Core, IReadOnlyList<IConversionOperation> Conversions) Peel(IOperation node)
    {
        var conversions = new List<IConversionOperation>();
        while (true)
        {
            if (node is IConversionOperation conversion)
            {
                conversions.Add(conversion);
                node = conversion.Operand;
            }
            else if (node is IPropertyReferenceOperation { Property.Name: "Value", Instance: { } target } value
                     && TypeRules.IsNullable(value.Property.ContainingType))
                node = target;
            else
                return (node, conversions);
        }
    }
}
