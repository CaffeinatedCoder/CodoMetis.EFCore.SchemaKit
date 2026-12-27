using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// What a package refuses where a lambda is written beyond the translator, by the role its marker
/// states (#409): the marker's named argument <c>Role</c>, a string. A marker without one is a
/// lambda the translator takes, as before; a role the analyzer does not know has no rule here.
/// </summary>
/// <remarks>
/// Each rule mirrors one refusal of a package's factory over <see cref="IOperation" />, and only
/// what the code decides: what the model decides when it is finalized is no rule of the
/// analyzer's, and SQL written by hand is not judged where the package does not judge it. The
/// tests hold each rule to the factory that enforces its role, in both directions.
/// </remarks>
internal static class RoleRules
{
    /// <summary>
    /// A parameter that takes one property and nothing else: the kernel's <c>KeyTarget.Of</c> has
    /// to make a column of it. A key or a carried column of SQL Server's index, a column an index
    /// of PostgreSQL carries, the key of pgvector's <c>hnsw</c>.
    /// </summary>
    public const string Path = "Path";

    /// <summary>
    /// The condition of a filtered index of SQL Server, which takes few forms: a property compared
    /// with a value, with the property first, a test for null, and those joined by <c>AND</c>.
    /// The forms are SQL Server's grammar and no other database's, which is why the role says so:
    /// the package's <c>SqlServerFilters.RequireForm</c>.
    /// </summary>
    public const string SqlServerFilter = "SqlServerFilter";

    /// <summary>The role a marker states, or null where it states none or one that is no string.</summary>
    public static string? Of(AttributeData marker)
    {
        foreach (var argument in marker.NamedArguments)
            if (argument.Key == "Role" && argument.Value is { Kind: TypedConstantKind.Primitive, Value: string role })
                return role;

        return null;
    }

    /// <summary>Runs the rules of <paramref name="role" /> over a lambda's body, and says whether the whole lambda is none the role takes.</summary>
    public static bool Check(string? role, IParameterSymbol entity, IOperation body, Action<Diagnostic> report)
    {
        switch (role)
        {
            case Path:
                if (PathOf(body, entity) != Verdict.No)
                    break;

                report(Diagnostic.Create(Descriptors.PathAlone, body.Syntax.GetLocation(), body.Syntax.ToString()));
                return true;

            case SqlServerFilter:
                new Filter(entity, report).Walk(body, negated: false);
                break;
        }

        return false;
    }

    private enum Verdict
    {
        Yes,
        No,
        NotDecided,
    }

    // KeyTarget.Of: a lambda that names a property and nothing else is a column. A conversion is
    // passed over here: one that changes the value is the translator's refusal (SK2001), and one
    // that keeps it leaves the property, `include: [x => x.Total]` over object among them. So is
    // Nullable<T>.Value, which is no segment of a path.
    private static Verdict PathOf(IOperation body, IParameterSymbol entity)
    {
        var node = Operations.Peel(body).Core;

        // A placeholder alone is the column (RawSql.Template); anything else by hand is SQL. SQL
        // that is no constant is read where the lambda is written, and not here.
        if (node is IInvocationOperation call && Operations.IsRaw(call))
            return call.Arguments.FirstOrDefault()?.Value.ConstantValue is { HasValue: true, Value: string sql }
                ? IsPlaceholder(sql) ? Verdict.Yes : Verdict.No
                : Verdict.NotDecided;

        if (node is not (IPropertyReferenceOperation or IFieldReferenceOperation))
            return Verdict.No;

        // A member of a scalar is computed from it: a string's Length, a date's Year; and of a
        // nullable, anything but its Value: HasValue.
        while (node is IMemberReferenceOperation { Instance: { } instance } and (IPropertyReferenceOperation or IFieldReferenceOperation))
        {
            if (instance.Type is null || TypeRules.IsNullable(instance.Type) || TypeRules.IsScalar(instance.Type))
                return Verdict.No;

            node = Operations.Peel(instance).Core;
        }

        return node is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, entity)
            ? Verdict.Yes
            : Verdict.No;
    }

    // SqlTemplate's placeholder: {Path}, a property path of letters, digits and underscores in
    // dotted segments, none starting with a digit (ModelSchemaResolver.IsPropertyPath).
    private static bool IsPlaceholder(string sql)
    {
        if (sql.Length < 3 || sql[0] != '{' || sql[sql.Length - 1] != '}')
            return false;

        var start = true;
        for (var i = 1; i < sql.Length - 1; i++)
        {
            var ch = sql[i];
            if (ch == '.')
            {
                if (start) return false;
                start = true;
                continue;
            }

            if (!(char.IsLetter(ch) || ch == '_' || (!start && char.IsDigit(ch)))) return false;
            start = false;
        }

        return !start;
    }

    /// <summary>
    /// <c>SqlServerFilters.RequireForm</c>, over operations: the boolean structure as the kernel's
    /// translator walks it, and each comparison by its two sides.
    /// </summary>
    private sealed class Filter(IParameterSymbol entity, Action<Diagnostic> report)
    {
        // The translator pushes every negation down to what it negates (SqlServerSpelling's
        // KeepsNegation, #412): an || that is not negated is an OR, and an && under a negation is
        // one. An || under a negation is an AND. Whether the complement of a comparison keeps
        // null rows is the model's to say, and is not judged here.
        public void Walk(IOperation node, bool negated)
        {
            node = Operations.Unconverted(node);

            // Off || true is the constant the compiler makes of it.
            if (node.ConstantValue.HasValue)
                return;

            switch (node)
            {
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not:
                    Walk(not.Operand, !negated);
                    break;

                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical:
                    if (logical.OperatorKind == BinaryOperatorKind.ConditionalOr != negated)
                        report(Diagnostic.Create(Descriptors.FilterOr, logical.Syntax.GetLocation(), logical.Syntax.ToString()));

                    Walk(logical.LeftOperand, negated);
                    Walk(logical.RightOperand, negated);
                    break;

                case IBinaryOperation comparison when Operations.IsComparison(comparison.OperatorKind):
                    Compared(comparison);
                    break;
            }
        }

        private enum Side
        {
            Property,
            Value,
            NullValue,
            ByHand,
            Computed,
        }

        private void Compared(IBinaryOperation comparison)
        {
            var (left, right) = (SideOf(comparison.LeftOperand), SideOf(comparison.RightOperand));

            // A test for null is written over the columns the operand is null through, whatever
            // the operand is. A value that may be null is known only when the lambda is run, so
            // the comparison is not judged; SQL written by hand is not judged either.
            if (left == Side.NullValue || right == Side.NullValue)
                return;

            var text = comparison.Syntax.ToString();
            if (left == Side.Computed || right == Side.Computed)
                report(Diagnostic.Create(Descriptors.FilterComputed, comparison.Syntax.GetLocation(), text));
            else if (left == Side.Property && right == Side.Property)
                report(Diagnostic.Create(Descriptors.FilterTwoProperties, comparison.Syntax.GetLocation(), text));
            else if (left == Side.Value && right == Side.Property)
                report(Diagnostic.Create(Descriptors.FilterValueFirst, comparison.Syntax.GetLocation(), text));
        }

        // A property is a chain of members from the entity, under conversions and the Value of a
        // nullable. A member of a scalar, which the spelling writes from its target (a string's
        // Length), is computed from a column, and so is a call, a concatenation and a ??.
        private Side SideOf(IOperation node)
        {
            if (HoldsRaw(node))
                return Side.ByHand;

            // The package evaluates the value where the lambda is written and passes a null over.
            // Only a value the code says is none is one here.
            if (!Operations.Reads(node, entity))
                return IsANull(node) ? Side.NullValue : Side.Value;

            for (var current = node; ;)
            {
                current = Operations.Unconverted(current);
                if (current is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, entity))
                    return Side.Property;

                if (current is not (IPropertyReferenceOperation or IFieldReferenceOperation) || current is not IMemberReferenceOperation { Instance: { Type: { } owner } target } member)
                    return Side.Computed;

                if (TypeRules.IsNullable(owner) ? member.Member.Name != "Value" : TypeRules.IsScalar(owner))
                    return Side.Computed;

                current = target;
            }
        }

        // The package's IsNull asks the value under the conversions, before an operator of the consumer's own has
        // made another of it (#743, #764). A null that C# throws for on the way out is no value.
        private static bool IsANull(IOperation node)
        {
            node = Operations.AsCompiled(node);
            if (node.ConstantValue.HasValue || node is not IConversionOperation { IsTryCast: false, Type: { } to } conversion)
                return ValueRules.Of(node).CanBeNull;

            var isAsked = conversion.Conversion is { IsUserDefined: true, MethodSymbol: { } made } && !ValueRules.IsLifted(made, conversion.Operand.Type);
            if (!isAsked && to.IsValueType && !TypeRules.IsNullable(to) && ValueRules.Of(conversion.Operand).CanBeNull)
                return false;

            return IsANull(conversion.Operand);
        }

        private static bool HoldsRaw(IOperation node)
            => ((node = Operations.AsCompiled(node)) is IInvocationOperation call && Operations.IsRaw(call)) || node.ChildOperations.Any(HoldsRaw);
    }
}
