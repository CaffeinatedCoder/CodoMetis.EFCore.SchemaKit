using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// The translator's dispatch over operations, as a closed list (#604): what reads the entity and is
/// not in it has no translation, and is <c>SK2019</c>. A node a rule with an id of its own refuses,
/// a method, an operator, a member of a scalar, is left to that rule.
/// </summary>
/// <remarks>
/// There are two positions, as there are two walks in <c>LambdaTranslator</c>: where a condition
/// stands (<c>VisitPredicate</c>) and where a value does (<c>Visit</c>). A comparison is a condition
/// and no value, <c>x.Paid == (x.Kind &gt; 1)</c>, and a property is either, a condition only
/// when it is a <c>bool</c>.
/// </remarks>
internal sealed class Translated(IParameterSymbol entity, Spelling? spelling, Func<IOperation, bool> reads, Func<IOperation, bool> isRefused, Action<IOperation, bool> refuse)
{
    /// <summary>What <c>VisitPredicate</c> takes.</summary>
    public void Condition(IOperation node)
    {
        node = Operations.Unconverted(node);
        if (!reads(node))
            return;

        switch (node)
        {
            case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not:
                Condition(not.Operand);
                break;

            case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical:
                Condition(logical.LeftOperand);
                Condition(logical.RightOperand);
                break;

            case IBinaryOperation comparison when Operations.IsComparison(comparison.OperatorKind):
                Value(comparison.LeftOperand);
                Value(comparison.RightOperand);
                break;

            // The Value of a bool? is a bool, and the bool? itself is none, (bool)x.Sent.
            case IMemberReferenceOperation { Type.SpecialType: not SpecialType.System_Boolean }:
                refuse(node, true);
                break;

            // SQL written by hand, and a ??, which is SK2011 where a condition stands.
            case ICoalesceOperation:
                break;

            default:
                Value(node, condition: true);
                break;
        }
    }

    /// <summary>What <c>Visit</c> takes.</summary>
    public void Value(IOperation node, bool condition = false)
    {
        while (true)
        {
            node = Operations.AsCompiled(node);

            // Said already, by SK2001 or SK2002.
            if (isRefused(node))
                return;

            // `x.Code as object` is no conversion to an expression tree, but a test.
            if (node is not IConversionOperation { IsTryCast: false } conversion)
                break;

            node = conversion.Operand;
        }

        if (!reads(node))
            return;

        switch (node)
        {
            case IInvocationOperation call:
                // One that is not of the table is SK2005; SQL written by hand is not looked into.
                if (!Operations.IsRaw(call) && call.Instance is { } target && spelling is not null && spelling.Methods.Contains(Spelling.Id(call.TargetMethod)))
                {
                    Value(target);
                    foreach (var argument in call.Arguments)
                        Value(argument.Value);
                }

                break;

            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } concatenation:
                Value(concatenation.LeftOperand);
                Value(concatenation.RightOperand);
                break;

            case ICoalesceOperation coalesce:
                Value(coalesce.Value);
                Value(coalesce.WhenNull);
                break;

            // A comparison, && and || are conditions; every other operator is SK2006.
            case IBinaryOperation binary:
                if (Operations.IsComparison(binary.OperatorKind) || binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr)
                    refuse(node, condition);
                break;

            case IUnaryOperation unary:
                if (unary.OperatorKind == UnaryOperatorKind.Not)
                    refuse(node, condition);
                break;

            case IConditionalOperation:
                break;

            case IMemberReferenceOperation { Instance: { } instance }:
                // A member of a scalar is computed from it; one outside the tables is SK2007.
                if (Operations.IsScalarMember(node))
                    Value(instance);
                else if (IsPath(node))
                    break;

                // An indexer is a call, and one a spelling without a table may have, as it may have a
                // member of what the indexer returns. What either is read of has to be translated.
                else if (spelling is null)
                    Value(instance);
                else
                    refuse(node, condition);
                break;

            default:
                refuse(node, condition);
                break;
        }
    }

    // TryGetPath: a chain of properties and fields from the entity, with nothing between them but
    // the Value of a nullable, and a cast to a derived type in front (#85). An indexer is a call.
    private bool IsPath(IOperation node)
    {
        while (node is IPropertyReferenceOperation { Arguments.Length: 0 } or IFieldReferenceOperation && Operations.Target((IMemberReferenceOperation)node) is { } instance)
        {
            if (instance is IConversionOperation step)
                return Operations.IsDerivedStep(step, entity);

            node = instance;
        }

        return node is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, entity);
    }
}
