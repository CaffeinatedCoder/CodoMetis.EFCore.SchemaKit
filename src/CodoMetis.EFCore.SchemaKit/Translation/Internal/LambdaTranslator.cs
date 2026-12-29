using System.Collections.Immutable;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// Translates a deliberately small subset of C# expressions into a SQL template with
/// <c>{Property.Path}</c> placeholders, where the lambda is written. Property paths stay symbolic:
/// the resolver turns them into columns for each side of a diff.
/// </summary>
/// <remarks>
/// <para>
/// Ported from 5.x's <c>NpgsqlLinqIndexTranslator</c> with its rules unchanged; each comment below
/// that names a failure records one that happened there. What is here is the walk over the lambda
/// and the rules that are C#'s. A function, a literal and each form that differs between
/// databases is the provider's <see cref="SqlSpelling" /> to write, as that provider's query
/// translation writes it: an index serves only a query whose expression matches it.
/// </para>
/// <para>
/// Supported in an expression: property paths (through complex properties), the methods and
/// members of the spelling, concatenation (<c>+</c>), null coalescing (<c>??</c>), and constants:
/// a captured variable is evaluated and written as a literal. Anything else throws
/// <see cref="NotSupportedException" /> at the declaration.
/// </para>
/// <para>
/// The output is in the resolver's grammar: a placeholder is <c>{Path}</c> outside a single-quoted
/// literal. 5.x escaped a brace inside a literal as <c>{{</c> for a second grammar it had; here a
/// literal is written as it is, and the resolver leaves what is inside quotes alone.
/// </para>
/// </remarks>
internal static partial class LambdaTranslator
{
    // ── The accepted constructs, as data ──
    // The dispatch below reads these tables and the spelling's, and so do the parity sweep, which
    // compares every construct with what the provider's query translation renders for the same
    // lambda, and the analyzer. A construct added to a table is swept with no edit there; one
    // added to the dispatch without a table entry is not, so keep new constructs in the tables.

    /// <summary>
    /// The members of <c>Nullable&lt;T&gt;</c>, which are C#'s and the same on every database, keyed
    /// by name. Every other member rendered from its target is the spelling's.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, Func<string, string>> NullableMembers = new Dictionary<string, Func<string, string>>
    {
        // Nullable<T>.Value is the column itself, as in EF Core's queries; HasValue is its null
        // check (a filter writes it bare, and pushes a negation into IS NULL; where a value stands
        // the spelling makes one of it).
        [nameof(Nullable<int>.Value)]    = target => target,
        [nameof(Nullable<int>.HasValue)] = target => $"{target} IS NOT NULL",
    };

    /// <summary>The operators an operand may use besides calls and members: concatenation of strings and <c>??</c>.</summary>
    internal static readonly IReadOnlySet<ExpressionType> ValueOperators
        = new HashSet<ExpressionType> { ExpressionType.Add, ExpressionType.Coalesce };

    /// <summary>The comparisons a filter may make. Equality carries EF Core's null compensation.</summary>
    internal static readonly IReadOnlyDictionary<ExpressionType, string> ComparisonOperators = new Dictionary<ExpressionType, string>
    {
        [ExpressionType.Equal]              = "=",
        [ExpressionType.NotEqual]           = "<>",
        [ExpressionType.LessThan]           = "<",
        [ExpressionType.LessThanOrEqual]    = "<=",
        [ExpressionType.GreaterThan]        = ">",
        [ExpressionType.GreaterThanOrEqual] = ">=",
    };

    /// <summary>The boolean structure a filter may have.</summary>
    internal static readonly IReadOnlySet<ExpressionType> LogicalOperators
        = new HashSet<ExpressionType> { ExpressionType.AndAlso, ExpressionType.OrElse, ExpressionType.Not };

    private static bool TryGetValueMember(MemberExpression member, Scope root, out Func<string, string> render)
    {
        if (Nullable.GetUnderlyingType(member.Member.DeclaringType!) is not null)
            return NullableMembers.TryGetValue(member.Member.Name, out render!);

        return root.Spelling.Members.TryGetValue(member.Member, out render!);
    }

    /// <summary>Translates a lambda into an expression template: a key of an index, an element of a constraint.</summary>
    /// <param name="lambda">The lambda.</param>
    /// <param name="spelling">The spelling of the provider the SQL is for.</param>
    /// <param name="facts">What the model says of the properties the lambda reads; null for what their C# types say.</param>
    public static string Expression(LambdaExpression lambda, SqlSpelling spelling, TranslationFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(lambda);
        ArgumentNullException.ThrowIfNull(spelling);
        var (body, root) = Root(lambda, spelling, facts);
        new ConversionCheck(root).Check(body);
        new NullInputCheck(root).Visit(body);
        RequireKeyReadAsStored(body, root);
        System.Linq.Expressions.Expression? endedBy = null;
        if (DependsOnParameter(body, root) && !ReadsTheRow(body, root, ref endedBy))
            throw new NotSupportedException(SchemaKitStrings.KeyReadsNothing(lambda, Conversions.Unconverted(endedBy!)));

        return ByHandAlone(body, root) ?? Visit(body, root with { HoldsSqlByHand = RawSql.IsIn(body) });
    }

    // Whether a key that names the entity has anything of the row in it once a ?? has ended at its first
    // operand that is no null (Alternatives): with a captured "s" in front, name ?? x.Nick is 's' for
    // every row (#662). By itself a text was rejected by PostgreSQL (42704); a number, and anything
    // made of the text, was created as an index over one value, and unique it let one row into the
    // table. EF Core's query leaves an ORDER BY of such a lambda out, so no query is served. Only a value
    // ends a ?? without a column being read, and a value is known where the lambda is written: the
    // model has nothing to add. A key that names no entity is a value on purpose, x => 1 under a unique
    // index with a condition, and a condition may be the same for every row: neither is asked.
    // Handed out is the value that ended the first ??, for the message.
    private static bool ReadsTheRow(System.Linq.Expressions.Expression node, Scope root, ref System.Linq.Expressions.Expression? endedBy)
    {
        if (!DependsOnParameter(node, root)) return false;

        node = Conversions.Peel(node).Core;
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce:
                foreach (var operand in Coalesced(coalesce, root, underAnyConversion: true))
                {
                    if (ReadsTheRow(operand, root, ref endedBy)) return true;
                    if (IsNullValue(operand, root)) continue;

                    // One that names the entity and reads nothing of it is a value too, and never null: a ?? in it has ended.
                    endedBy ??= operand;
                    return false;
                }

                return false;

            case BinaryExpression binary:
                return ReadsTheRow(binary.Left, root, ref endedBy) || ReadsTheRow(binary.Right, root, ref endedBy);

            case MethodCallExpression { Object: { } target } call when !RawSql.Is(call):
                if (ReadsTheRow(target, root, ref endedBy)) return true;
                foreach (var argument in call.Arguments)
                    if (ReadsTheRow(argument, root, ref endedBy)) return true;
                return false;

            case MemberExpression { Expression: { } owner }:
                return ReadsTheRow(owner, root, ref endedBy);

            // The entity itself, SQL written by hand, which is not judged, and what has no translation.
            default:
                return true;
        }
    }

    // The entity being configured is the one parameter. A lambda over two has no single table. Sql.Unchecked is
    // taken out here, ahead of every rule, so that the lambda is translated as if it were not there.
    private static (System.Linq.Expressions.Expression Body, Scope Root) Root(LambdaExpression lambda, SqlSpelling spelling, TranslationFacts? facts)
        => lambda.Parameters.Count == 1
            ? (UncheckedParts.Without(lambda.Body, out var inside), new Scope(lambda.Parameters[0], facts ?? TranslationFacts.OfTheTypes, spelling) { Unchecked = inside })
            : throw new NotSupportedException(SchemaKitStrings.LambdaTakesOneParameter(lambda));

    /// <summary>The entity parameter, where what the lambda cannot say comes from, and who writes what differs between databases.</summary>
    internal sealed record Scope(ParameterExpression Parameter, TranslationFacts Facts, SqlSpelling Spelling)
    {
        /// <summary>The columns, by their paths, that a null test to the left has settled: null in none of the rows that are left to ask.</summary>
        public ImmutableHashSet<string> NotNull { get; init; } = [];

        /// <summary>The members read inside <see cref="Sql.Unchecked{T}" />, by their nodes: no pair of theirs has to be measured.</summary>
        public IReadOnlySet<System.Linq.Expressions.Expression> Unchecked { get; init; } = ImmutableHashSet<System.Linq.Expressions.Expression>.Empty;

        /// <summary>
        /// Whether the column of a path is settled: a member that is its property's whole column is
        /// null where the property is. Any other member of what is settled is asked for itself:
        /// a JSON document that is there may hold no note.
        /// </summary>
        public bool IsNotNull(string path)
            => NotNull.Contains(path) || (NotNull.Any(settled => path.StartsWith(settled + ".", StringComparison.Ordinal)) && Facts.IsStoredMember(path));

        /// <summary>
        /// Whether a column's nullability is asked of the table and not of its property: what is
        /// left out of the SQL must be null in no row of the table, a row that holds none of
        /// this entity type included.
        /// </summary>
        public bool OfTheTable { get; init; }

        /// <summary>Whether a value is an operand of a concatenation, or in a condition inside one, where it is the text C# makes of it and no literal of its type: <c>5m</c> is <c>"5"</c>.</summary>
        public bool AsText { get; init; }

        /// <summary>
        /// Whether a value stands inside an operand of a key's concatenation, <c>x.Code + (x.Ratio ?? 0.1)</c>. The text of such
        /// a key is the one EF Core's query has (#518), and so is the value's.
        /// </summary>
        public bool OfAJoinedKey { get; init; }

        /// <summary>Whether the lambda is a condition, which answers as C# does, and no key, which a query has to find.</summary>
        public bool OfACondition { get; init; }

        /// <summary>Whether SQL written by hand stands anywhere in the lambda, for which EF Core has no query.</summary>
        public bool HoldsSqlByHand { get; init; }

        /// <summary>
        /// Whether a null test settles its column wherever C# says so, and not only where EF Core's
        /// query knows it: for a refusal, which asks what the lambda means and not how it is written.
        /// </summary>
        public bool AsCSharp { get; init; }

        /// <summary>
        /// Each <c>??</c> that stands in a comparison or in another <c>??</c>, which asks about its columns with what else
        /// stands there: the message then names every column of a comparison, and not the ones of one side alone.
        /// </summary>
        public ImmutableHashSet<System.Linq.Expressions.Expression> AskedAround { get; init; } = [];

        /// <summary>Whether a member without an annotation is taken for one that cannot be null: nothing says that it can.</summary>
        public bool AsSaid { get; init; }
    }

    /// <summary>
    /// Translates a boolean lambda into a predicate template: comparisons (<c>==</c> and
    /// <c>!=</c> against null become <c>IS [NOT] NULL</c>), <c>&amp;&amp;</c>, <c>||</c>, <c>!</c>,
    /// boolean members, and on the operands everything <see cref="Expression" /> supports.
    /// </summary>
    /// <param name="lambda">The lambda.</param>
    /// <param name="spelling">The spelling of the provider the SQL is for.</param>
    /// <param name="facts">What the model says of the properties the lambda reads; null for what their C# types say.</param>
    public static string Predicate(LambdaExpression lambda, SqlSpelling spelling, TranslationFacts? facts = null)
    {
        ArgumentNullException.ThrowIfNull(lambda);
        ArgumentNullException.ThrowIfNull(spelling);
        var (body, root) = Root(lambda, spelling, facts);
        new ConversionCheck(root).Check(body);
        new NullInputCheck(root).Visit(body);
        RequireReadAsStored(body, root);
        new TextCheck(root).Visit(body);
        return ByHandAlone(body, root) ?? VisitPredicate(body, root with { OfACondition = true }, negated: false);
    }

    // SQL written by hand stands in parentheses wherever it is a part of something, since nothing
    // knows what it binds as. Alone it is the whole key or the whole condition, and is written as
    // it is: that is what a 5.x filter reads as, and the two have to be one object.
    private static string? ByHandAlone(System.Linq.Expressions.Expression body, Scope root)
        => Conversions.Unconverted(body) is MethodCallExpression marker && RawSql.Is(marker) ? ByHand(marker, root) : null;

    private static string ByHand(MethodCallExpression marker, Scope root)
        => RawSql.Mark(marker, node => DependsOnParameter(node, root));

    // A value is written as a property's column stores it only where it is compared with the
    // property itself (ValueComparison): the mapping writes it there. Anywhere else, a ?? fallback,
    // a method's argument, a value compared with a call, the spelling writes the C# value, and
    // beside a property stored through a converter that compares the stored column with what was
    // never stored: (x.Price ?? 0m) > 10m over cents was coalesce("Price", 0) > 10 (#338).
    //
    // Another column beside it is the same: x.Paid == (x.Price ?? x.Amount) over a Paid stored as
    // cents compared cents with units, true of rows the lambda leaves out (#549). So a property that
    // is not stored as it is stands by itself: compared with a value, compared with a property
    // stored alike, tested for null, or in a ?? of properties stored alike that is compared with one.
    // EF Core's query writes such a lambda no better, so nothing is copied from it. Each is refused
    // when the model is finalized, with the property named; where the lambda is written nothing
    // knows a converter. A key is held to the same (RequireKeyReadAsStored).
    private static void RequireReadAsStored(System.Linq.Expressions.Expression node, Scope root)
    {
        if (!root.Facts.OfTheModel || !DependsOnParameter(node, root)) return;

        var isNullTest = NullTested(node, root, negated: false) is not null;
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } both:
                RequireReadAsStored(both.Left, root);
                RequireReadAsStored(both.Right, root);
                return;
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                RequireReadAsStored(not.Operand, root);
                return;
            case BinaryExpression comparison when ComparisonOperators.ContainsKey(comparison.NodeType)
                                                   && (ValueComparison(comparison, root) is not null
                                                       || IsBesideSqlByHand(comparison, root)
                                                       || (PathOf(comparison.Left, root) is not null && PathOf(comparison.Right, root) is not null)
                                                       || (comparison.NodeType is ExpressionType.Equal or ExpressionType.NotEqual && AllStoredAlike(comparison, root))):
                return;

            // A flag by itself is compared with what true is stored as.
            case var _ when PathOf(node, root) is not null:
                return;
        }

        var parts = new ValuesAndPaths(root);
        parts.Visit(node);

        // A null test is written over the columns, and no converter is handed a null.
        if (isNullTest && !parts.HasValue)
            return;

        if (parts.Paths.FirstOrDefault(path => !root.Facts.StoresAsIs(path)) is not { } converted)
            return;

        throw new NotSupportedException(parts.HasValue ? SchemaKitStrings.ValueBesideConverted(node, converted) : SchemaKitStrings.ConvertedInsideAnExpression(node, converted));
    }

    // A key over what is stored has another value than the lambda, and a unique index compares the
    // keys: x.Part ?? x.Amount over a Part stored as cents took two rows the lambda gives one
    // value, 5 and 5, and refused two it gives different ones, 5 and 500, in silence (#549, decided
    // by the maintainer on 2026-12-22). A property by itself is its column, whatever that stores,
    // and a ?? of properties all stored alike is the first of one kind of value.
    private static void RequireKeyReadAsStored(System.Linq.Expressions.Expression key, Scope root)
    {
        if (!root.Facts.OfTheModel || PathOf(key, root) is not null)
            return;

        if (AreStoredAlike(Properties(key, root), root))
            return;

        var parts = new ValuesAndPaths(root);
        parts.Visit(key);
        if (parts.Paths.FirstOrDefault(path => !root.Facts.StoresAsIs(path)) is { } converted)
            throw new NotSupportedException(SchemaKitStrings.ConvertedInsideAKey(key, converted));
    }

    // Whether the two sides of == are each a property or a ?? of properties, and all of them stored
    // alike: the first that is not null is then the same value in the column as in C#.
    private static bool AllStoredAlike(BinaryExpression equality, Scope root)
        => AreStoredAlike(Properties(equality.Left, root).Concat(Properties(equality.Right, root)), root);

    // SQL written by hand is not judged: beside a property it is the consumer's own word for what
    // the column stores, x.Paid == Sql.Raw<decimal>("{Amount} * 100").
    private static bool IsBesideSqlByHand(BinaryExpression comparison, Scope root)
        => (RawSql.Is(Conversions.Unconverted(comparison.Left)) && AreStoredAlike(Properties(comparison.Right, root), root))
           || (RawSql.Is(Conversions.Unconverted(comparison.Right)) && AreStoredAlike(Properties(comparison.Left, root), root));

    private static bool AreStoredAlike(IEnumerable<string?> properties, Scope root)
        => properties.ToList() is [{ } first, .. var others] && !others.Contains(null) && others.TrueForAll(path => root.Facts.StoredAlike(first, path!));

    /// <summary>The paths of a property, or of a <c>??</c>'s operands; null for an operand that is no property, and nothing for SQL written by hand.</summary>
    private static IEnumerable<string?> Properties(System.Linq.Expressions.Expression side, Scope root)
        => (Conversions.WithoutPromotion(side) is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce ? Coalesced(coalesce, root) : [side])
            .Where(operand => !RawSql.Is(Conversions.Unconverted(operand)))
            .Select(operand => PathOf(operand, root));

    /// <summary>The property paths a node reads, and whether it holds a value the spelling writes: neither looked for inside SQL written by hand.</summary>
    private sealed class ValuesAndPaths(Scope root) : ExpressionVisitor
    {
        public List<string> Paths { get; } = [];

        public bool HasValue { get; private set; }

        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
        {
            switch (node)
            {
                case null:
                case LambdaExpression:
                case MethodCallExpression marker when RawSql.Is(marker):
                    return node;
                case MemberExpression when PathOf(node, root) is { } path:
                    Paths.Add(path);
                    return node;

                // Whether a property is null, as a value: x.Part.HasValue == x.Open. The column is
                // null where the property is, whatever stores the rest.
                case MemberExpression { Expression: { } target } when IsHasValue(node, root) && PathOf(target, root) is not null:
                    return node;
            }

            if (!DependsOnParameter(node, root))
            {
                // Null is null on every side of a converter: EF Core does not hand it to one.
                HasValue |= node is not ConstantExpression { Value: null } && Evaluate(node) is not null;
                return node;
            }

            return base.Visit(node);
        }
    }

    // The dispatch below takes a conversion off wherever it meets one, in the operand of a
    // comparison, in a null test, in a concatenation, and writes what is under it. That is right
    // only for a conversion that keeps the value, so every conversion of what the lambda reads from
    // the entity is held against the table first, in one pass over the whole lambda: a place that
    // strips one cannot be the place that forgot to ask. A conversion of a value alone (a captured
    // variable, a constant) is not asked about: C# does it, and the result is written.
    private sealed class ConversionCheck(Scope root) : ExpressionVisitor
    {
        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
            => node is null || !DependsOnParameter(node, root) ? node : base.Visit(node);

        // A comparison of an enum keeps its own refusal: the compiler converts the enum to its
        // number first, and the reason that says why is the enum's, not the conversion's.
        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            if (ComparisonOperators.ContainsKey(node.NodeType))
            {
                // An enum compared with a value is written by the property's mapping, which knows
                // how the enum is stored. The compiler's conversion of the enum to its number is
                // then no conversion of a column, and neither is one to a wider number: both keep
                // the enum's value, which is what the mapping is handed.
                if (ValueComparison(node, root) is { Path: var side, Value: var value } && IsEnum(Conversions.Unconverted(side).Type))
                {
                    RequireEnumKept(side);
                    RequireEnumHolds(node, Conversions.Unconverted(side).Type, value);
                    Visit(ReferenceEquals(side, node.Left) ? node.Right : node.Left);
                    return node;
                }

                // A null test is IS NULL however the enum is stored, as HasValue is, and as EF Core's
                // query writes it (#605). What is under the conversions is asked by itself.
                if (NullTested(node, root, negated: false) is { Operand: var tested } && IsEnum(Conversions.Unconverted(tested).Type))
                {
                    RequireEnumKept(tested);
                    Visit(Conversions.Unconverted(tested));
                    return node;
                }

                RefuseEnum(node.Left);
                RefuseEnum(node.Right);

                // SQL written by hand on one side is the consumer's own word for what is compared.
                if (DependsOnParameter(node.Left, root) && DependsOnParameter(node.Right, root)
                    && (Conversions.ComparesACharWithANumber(node.Left, node.Right) || IsCodeBesideANumber(node.Left, node.Right) || IsCodeBesideANumber(node.Right, node.Left)))
                    throw new NotSupportedException(SchemaKitStrings.CharacterComparedWithANumber(node));

                RequireAnObjectOfItsOwn(node);
                RequireOneKind(node);

                // Beside a value, which is written as the character, beside another char and beside SQL
                // written by hand the code is compared as what the column stores.
                VisitCompared(node.Left);
                VisitCompared(node.Right);

                // A number no char has is refused where it is written, whoever writes the value.
                CharCode(node.Left, node.Right, root);
                CharCode(node.Right, node.Left, root);
                RequireFinite(node, node.Left, node.Right);
                RequireFinite(node, node.Right, node.Left);

                // Under object alone the two are not one type already, and the value would be made the
                // property's: 65.5 beside an int was written as 66 (#625).
                if (ValueComparison(node, root) is { Path: var compared, Value: var number } && Conversions.Peel(compared).Core.Type is var property
                    && Conversions.Integers.Contains(Nullable.GetUnderlyingType(property) ?? property) && !Conversions.IsWhole(number))
                    throw new NotSupportedException(SchemaKitStrings.NumberMadeAnother(node, number, property));

                return node;
            }

            // `x.Score ?? x.Price` converts its left side in a lambda of its own, over a parameter
            // that is not the entity: it reads the entity all the same.
            if (node.Conversion is { } conversion)
                new ConversionCheck(root with { Parameter = conversion.Parameters[0] }).Visit(conversion.Body);

            else if (node.NodeType == ExpressionType.Coalesce)
                RequireOneKindOfValue(node);

            return base.VisitBinary(node);
        }

        /// <summary>Checks a whole lambda: a conversion around it is of what the key or the condition is, and no part of it.</summary>
        public void Check(System.Linq.Expressions.Expression body) => Visit(Through(body));

        private void VisitCompared(System.Linq.Expressions.Expression side)
            => Visit(DependsOnParameter(side, root) && Conversions.ReadsAChar(side) ? Through(side) : side);

        // What is under the conversions and the Value of a nullable: each conversion has to be one that is left out.
        private System.Linq.Expressions.Expression Through(System.Linq.Expressions.Expression node)
        {
            if (!DependsOnParameter(node, root)) return node;

            var (core, conversions) = Conversions.Peel(node);
            foreach (var conversion in conversions)
                RequireSilent(conversion, conversion.Operand);

            return core;
        }

        private static void RequireSilent(System.Linq.Expressions.Expression node, System.Linq.Expressions.Expression operand)
        {
            if (!Conversions.IsSilentConversion(operand.Type, node.Type))
                throw new NotSupportedException(SchemaKitStrings.ConversionNotTranslated(node, operand.Type, node.Type));
        }

        // An operator of a value object's own beside a value of another type, x.Name == "a" over a CiText. What
        // it calls equal only its code says, and one that passes over case is true of more rows than the one
        // value it was written as; EF Core has no query for it (#649, decided by the maintainer on 2026-12-27).
        // Beside an object of its type the condition is the one of the query. A null is a null test.
        private void RequireAnObjectOfItsOwn(BinaryExpression node)
        {
            if (node.Method is not { } method || node.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual)
                || ValueComparison(node, root) is not { Path: var side, Name: var path, Value: var value })
                return;

            var type = Conversions.Peel(side).Core.Type;
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (Conversions.IsOwnOperator(method.GetParameters()[ReferenceEquals(side, node.Left) ? 0 : 1].ParameterType, type, value))
                throw new NotSupportedException(SchemaKitStrings.OwnOperatorBesideAnotherType(node, path, value, type, method.DeclaringType ?? type));
        }

        // A text and a number, which stand beside each other under object alone (#623): PostgreSQL refuses
        // the two in a comparison and in a coalesce (42883, 42804, 22P02).
        private void RequireOneKind(BinaryExpression node)
        {
            if (KindOf(node.Left) is { } left && KindOf(node.Right) is { } right && left != right)
                throw new NotSupportedException(SchemaKitStrings.TwoKindsUnderObject(node, left, right));

            RequireNoTextBesideAnotherType(node, node.Left, node.Right);
            RequireNoTextBesideAnotherType(node, node.Right, node.Left);
        }

        // A text beside a type nothing says a kind of, a byte[], an address, an array: PostgreSQL reads the literal
        // as a value of the column's type, and the condition is true of the row with the byte 65 for "A" (#636).
        // Of two columns it has no operator. An operator of the type's own is asked above.
        private void RequireNoTextBesideAnotherType(BinaryExpression node, System.Linq.Expressions.Expression value, System.Linq.Expressions.Expression other)
        {
            if (node.Method is null && !DependsOnParameter(value, root) && DependsOnParameter(other, root) && Evaluate(value) is (string or char) and var text && OtherTypeOf(other) is { } type)
                throw new NotSupportedException(SchemaKitStrings.TextBesideAnotherType(node, text, type));
        }

        // The type a side is of where it has no kind: a property's under object, and of a ?? that of its first
        // operand which has one, whatever C# made of the whole: ((IEnumerable<char>)x.Nick ?? x.Code) is a text. One
        // with a text among its operands is no other type. What SQL written by hand is, nobody says.
        private Type? OtherTypeOf(System.Linq.Expressions.Expression node)
        {
            while (Conversions.Kind(node.Type) is null && Conversions.Converted(node) is { } operand)
                node = operand;

            // A cast of SQL written by hand has the kind of its type, (int)Sql.Raw<char>(…), where KindOf says none.
            if (RawSql.Is(node) || !DependsOnParameter(node, root) || Conversions.Kind(node.Type) is not null || KindOf(node) is not null)
                return null;

            return node is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce ? OtherTypeOf(coalesce.Left) ?? OtherTypeOf(coalesce.Right)
                 : node.Type != typeof(object)                                            ? Nullable.GetUnderlyingType(node.Type) ?? node.Type
                 :                                                                          null;
        }

        // The same as ComparesACharWithANumber where the number is a ?? that is an object to C#, whose
        // type says nothing: (object)(int)x.Grade == ((object)x.Count ?? x.Small) (#643).
        private bool IsCodeBesideANumber(System.Linq.Expressions.Expression side, System.Linq.Expressions.Expression other)
            => Conversions.ReadsAChar(side) && !Conversions.ReadsAChar(other) && KindOf(other) == Conversions.Kind(typeof(int));

        // The first type on the way in that says what the value is: (object)(int)x.Grade is a number. SQL
        // written by hand is the consumer's own word, and a null is of every kind.
        private string? KindOf(System.Linq.Expressions.Expression? node)
        {
            if (node is null || RawSql.Is(Conversions.Peel(node).Core)) return null;
            // A value of an enum is its number; how a property stores one, only its converter says.
            if (!DependsOnParameter(node, root)) return Evaluate(node) is { } value ? value is Enum ? Conversions.Kind(typeof(int)) : Conversions.Kind(value.GetType()) : null;

            while (Conversions.Kind(node.Type) is null && Conversions.Converted(node) is { } operand)
                node = operand;

            return node is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce && Conversions.Kind(node.Type) is null
                       ? KindOf(coalesce.Left) ?? KindOf(coalesce.Right)
                       : Conversions.Kind(node.Type);
        }

        // What a ?? makes of its operands without a node of its own in the tree (#603).
        private void RequireOneKindOfValue(BinaryExpression coalesce)
        {
            foreach (var operand in new[] { coalesce.Left, coalesce.Right })
                if (DependsOnParameter(operand, root) && Conversions.IsCharBesideANumber(operand, coalesce.Type))
                    throw new NotSupportedException(SchemaKitStrings.CharacterBesideANumber(coalesce, coalesce.Type));

            RequireOneKind(coalesce);

            if (!DependsOnParameter(coalesce.Left, root))
                return;

            // A widening between numbers, x.Total ?? 0.5 over a long?: only the types say it.
            if (!Conversions.IsKeptByCoalesce(coalesce.Left.Type, coalesce.Type))
                throw new NotSupportedException(SchemaKitStrings.WidenedByCoalesce(coalesce, coalesce.Left.Type, coalesce.Type));

            if (!DependsOnParameter(coalesce.Right, root) && Conversions.IsNotFinite(Evaluate(coalesce.Right)) && IntegerOf(coalesce.Left) is { } integer)
                throw new NotSupportedException(SchemaKitStrings.NotFiniteBesideAnInteger(coalesce, integer));
        }

        // The integer type a side has to a database, or null where it is no integer: the type before C# made
        // an object of it, and of a ?? that is an object that of its operands, when every one is an
        // integer (#643). What SQL written by hand is, its type says.
        private Type? IntegerOf(System.Linq.Expressions.Expression side)
        {
            var core = Conversions.Unconverted(side);
            var type = RawSql.Is(core) ? side.Type : core.Type;
            if (Type.GetTypeCode(Nullable.GetUnderlyingType(type) ?? type) is >= TypeCode.SByte and <= TypeCode.UInt64) return type;
            if (core is not BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce || Conversions.Kind(type) is not null) return null;

            Type? integer = null;
            foreach (var operand in new[] { coalesce.Left, coalesce.Right })
            {
                if (!DependsOnParameter(operand, root))
                {
                    if (Evaluate(operand) is { } value && !Conversions.IsWrittenAsAnInteger(value)) return null;
                    continue;
                }

                if (IntegerOf(operand) is not { } found) return null;
                integer ??= found;
            }

            return integer;
        }

        // A NaN beside an integer that is computed, x.Code.Length, which no mapping writes: the database
        // reads the literal as an integer and refuses it (22P02), as in a ??.
        private void RequireFinite(BinaryExpression node, System.Linq.Expressions.Expression side, System.Linq.Expressions.Expression other)
        {
            if (DependsOnParameter(side, root) && !DependsOnParameter(other, root) && Evaluate(other) is { } value && Conversions.IsNotFinite(value) && IntegerOf(side) is { } integer)
                throw new NotSupportedException(SchemaKitStrings.NumberMadeAnother(node, value, integer));
        }

        // A cast of the parameter to a derived type, as what a member is read on, is a step of
        // the path and no conversion of a value (#85). A HasValue is a null test, and a char's code is
        // null where the char is.
        protected override System.Linq.Expressions.Expression VisitMember(MemberExpression node)
        {
            if (node.Expression is { } target && Conversions.DerivedStep(target, out _) is not null)
                return node;
            if (IsHasValue(node, root))
            {
                VisitCompared(node.Expression!);
                return node;
            }

            return base.VisitMember(node);
        }

        protected override System.Linq.Expressions.Expression VisitUnary(UnaryExpression node)
        {
            if (Conversions.Converted(node) is { } operand)
            {
                RequireSilent(node, operand);
                if (Conversions.MakesTheCodeOfAChar(operand.Type, node.Type) && !RawSql.Is(Conversions.Peel(operand).Core))
                    throw new NotSupportedException(SchemaKitStrings.CodeOfAChar(node));
            }

            return base.VisitUnary(node);
        }

        // The enum's side was not looked at, and what is under every conversion was taken for the
        // column: unchecked((byte)x.Status) == 1 was stored as {Status} = 1, which is false for a
        // status of 257 where the lambda is true (#287). Every conversion on the way from the
        // property to the comparison is asked, as PathOf walks them, and none is asked by its node.
        private static void RequireEnumKept(System.Linq.Expressions.Expression side)
        {
            foreach (var conversion in Conversions.Peel(side).Conversions)
                if (!Conversions.KeepsEnum(conversion.Operand.Type, conversion.Type))
                    throw new NotSupportedException(SchemaKitStrings.ConversionNotTranslated(conversion, conversion.Operand.Type, conversion.Type));
        }

        // A conversion that keeps the enum's value widens it, and the value it is then compared
        // with is one of the wider type: (long)x.State == 4294967297L. No int is that number, so
        // C# answers alike for every row, and the model, which is handed the number to write as
        // the column stores the enum, made the enum of its low bits: {State} = 1 was stored, true
        // of a row the lambda leaves out (#299). Asked here, where the lambda is written, so that
        // no translation gets as far as writing the value.
        private static void RequireEnumHolds(BinaryExpression comparison, Type type, object value)
        {
            var enumType = Nullable.GetUnderlyingType(type) ?? type;

            if (!Conversions.EnumHolds(enumType, value))
                throw new NotSupportedException(SchemaKitStrings.NotAValueOfTheEnum(comparison, enumType, value));
        }
    }

    // A function of a spelling is NULL when an input is, which the null compensation rests on
    // (NullCheck). So a null handed to one is NULL for every row: x.Name.Replace("x", null) was
    // replace("Name", 'x', NULL), and a condition over it held for no row, where C# takes a null
    // newValue for "" and throws for a null oldValue (#228). EF Core's query writes the same SQL,
    // so the parity sweep cannot see it. The inputs asked are those that read nothing from the
    // entity: the arguments, and the value the method is called on where that is one. A column
    // that can be null is another matter: it is null for some rows, and the null compensation
    // writes what C# answers there. Only an input whose type can hold null is evaluated, so an
    // int argument is evaluated where it always was, in the dispatch. A value is a constant by
    // the time the model is finalized (UnboundLambda), so that translation is refused alike, and
    // no value becomes null only there. One pass over the whole lambda, ahead of the dispatch,
    // since a null test of the call (x.Code.Replace("x", null) == null, which was NULL IS NULL,
    // true of every row) never reaches the dispatch of the call.
    private sealed class NullInputCheck(Scope root) : ExpressionVisitor
    {
        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
            => node is null || !DependsOnParameter(node, root) ? node : base.Visit(node);

        // What a null test settles is known behind it: x.Nick != null && x.Code.Replace("-", x.Nick) == "ab".
        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            if (node.NodeType is not (ExpressionType.AndAlso or ExpressionType.OrElse))
                return base.VisitBinary(node);

            Visit(node.Left);
            new NullInputCheck(Behind(node.Left, root with { AsCSharp = true }, negated: false, and: node.NodeType == ExpressionType.AndAlso)).Visit(node.Right);
            return node;
        }

        protected override System.Linq.Expressions.Expression VisitMethodCall(MethodCallExpression node)
        {
            if (node.Object is { } target && root.Spelling.Methods.ContainsKey(node.Method))
            {
                RequireNotNull(node, target, parameter: null);

                var parameters = node.Method.GetParameters();
                for (var i = 0; i < node.Arguments.Count; i++)
                {
                    RequireNotNull(node, node.Arguments[i], parameters[i].Name);
                    RequireNeverNull(node, node.Arguments[i], parameters[i]);
                }
            }

            return base.VisitMethodCall(node);
        }

        // And a column that can be null is a null for some rows: replace("Code", '-', "Nick") is
        // NULL where Nick is, and C# takes a null newValue for an empty string (#550). The null
        // compensation tests the column, which says what a function of a null is in SQL and not
        // what the method answers. Where the lambda is written it is refused when the C# types say
        // that it can be null, and by the model otherwise: code without annotations says nothing.
        // SQL written by hand is not looked into.
        private void RequireNeverNull(MethodCallExpression call, System.Linq.Expressions.Expression input, ParameterInfo parameter)
        {
            if ((!parameter.ParameterType.IsValueType || Nullable.GetUnderlyingType(parameter.ParameterType) is not null)
                && DependsOnParameter(input, root)
                && !RawSql.Is(Conversions.Unconverted(input))
                && CanBeNull(input, root with { AsSaid = true }))
                throw new NotSupportedException(SchemaKitStrings.NullableHandedToMethod(call, input, parameter.Name));
        }

        private static void RequireNotNull(MethodCallExpression call, System.Linq.Expressions.Expression input, string? parameter)
        {
            if ((!input.Type.IsValueType || Nullable.GetUnderlyingType(input.Type) is not null)
                && !new ParameterFinder(parameter: null).Search(input)
                && Evaluate(input) is null)
                throw new NotSupportedException(SchemaKitStrings.NullHandedToMethod(call, parameter));
        }
    }

    // The text a database makes of a value is C#'s for an integer, a Guid and a char, and of no other
    // type: PostgreSQL writes true for True, 1 for the name of an enum stored as its number, a date
    // in its own format and 1e+20 for 1E+20, and C# writes a decimal by the current culture. A
    // condition over such a concatenation held for other rows than its lambda, and a delete guard
    // let the delete through (#518). EF Core's query writes the same SQL, so an index's key over
    // one serves that query and is not asked.
    private sealed class TextCheck(Scope root) : ExpressionVisitor
    {
        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
            => node is null || !DependsOnParameter(node, root) ? node : base.Visit(node);

        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            if (IsConcatenation(node))
            {
                Require(node.Left);
                Require(node.Right);
            }

            return base.VisitBinary(node);
        }

        private void Require(System.Linq.Expressions.Expression operand)
        {
            var core = Conversions.Unconverted(operand);
            var type = DependsOnParameter(core, root) ? core.Type : Evaluate(core)?.GetType();
            if (type is null) return;

            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type != typeof(string) && type != typeof(char) && type != typeof(Guid) && !Conversions.Integers.Contains(type))
                throw new NotSupportedException(SchemaKitStrings.TextOfAValue(operand, type));

            // An integer in a column with a scale is written with it, 5.00, and only the model knows.
            if (PathOf(core, root) is { } path && root.Facts.StoreTypeWithAnotherText(path) is { } storeType)
                throw new NotSupportedException(SchemaKitStrings.TextOfAnIntegerStoredOtherwise(operand, storeType));
        }
    }

    // C# compares with two-valued logic: `x.Kind != "a"` is true for a null Kind. SQL's `<>` is
    // NULL there, and a partial index or constraint filter that is NULL leaves the row out, so a
    // unique index "among rows that are not federated" silently stopped covering rows whose Kind
    // is null. Comparisons with an operand that can be null are therefore written the way EF Core
    // writes the same lambda in a query (`"Kind" <> 'a' OR "Kind" IS NULL`), which keeps the index
    // usable for that query too, and a negation over such a comparison is pushed down to it rather
    // than wrapped around a value that can be NULL. Operands that cannot be null keep the plain
    // forms, so their filters, and the indexes already built from them, do not change.
    //
    // Whether a negation over what cannot be null stays a NOT is the spelling's to say (#412):
    // PostgreSQL's keeps it, for the conditions stored that way, and its planner reads the two as
    // one. SQL Server's does not, and there every negation is pushed down to what it negates.
    private static string VisitPredicate(System.Linq.Expressions.Expression node, Scope root, bool negated)
    {
        switch (node)
        {
            case var _ when Conversions.Converted(node) is { } operand:
                return VisitPredicate(operand, root, negated);

            case UnaryExpression { NodeType: ExpressionType.Not } not when LogicalOperators.Contains(not.NodeType):
                // A boolean stored as something else is compared with what false is stored as, as
                // EF Core writes it, and not wrapped: "Active" = 'N', not NOT ("Active" = 'Y').
                // A boolean value that is negated once is the spelling's to negate: a database whose
                // boolean is a number compares it with what false is, as its queries do.
                return !root.Spelling.KeepsNegation
                       || ComparesNullable(not.Operand, root with { NotNull = [] }) || IsHasValue(not.Operand, root) || IsStoredFlag(not.Operand, root)
                       || RawSql.Is(Conversions.Unconverted(not.Operand))
                       || (!negated && IsBooleanValue(not.Operand, root))
                           ? VisitPredicate(not.Operand, root, !negated)
                           : Negate($"NOT ({VisitPredicate(not.Operand, root, negated: false)})", negated);

            case BinaryExpression logical when LogicalOperators.Contains(logical.NodeType):
            {
                // De Morgan when a negation is being pushed through: NOT (a AND b) = NOT a OR NOT b.
                var and    = logical.NodeType == ExpressionType.AndAlso ^ negated;
                var behind = Behind(logical.Left, root, negated, and);
                var left   = VisitPredicate(logical.Left, InTheList(logical, logical.Left, root, negated), negated);
                var right  = VisitPredicate(logical.Right, InTheList(logical, logical.Right, behind, negated), negated);

                // A null test of what cannot be null says nothing here, and the query has no
                // word of it: x.Active && x.Code != null is x.Active (R8). One that decides the
                // whole stays as it is written, since there is nothing else to write.
                return Decided(logical.Left, root, negated) == and     ? right
                     : Decided(logical.Right, behind, negated) == and  ? left
                     :                                                   $"({left} {(and ? "AND" : "OR")} {right})";
            }

            case BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } equality
                when ComparisonOperators.ContainsKey(equality.NodeType):
            {
                var notEqual = equality.NodeType == ExpressionType.NotEqual ^ negated;

                // A captured variable that holds null is a null comparison too; inlined, it read `= NULL`.
                if (IsNullValue(equality.Right, root))
                    return NullTest(equality.Left, root, isNull: !notEqual);

                if (IsNullValue(equality.Left, root))
                    return NullTest(equality.Right, root, isNull: !notEqual);

                var (left, right) = VisitOperands(equality, root);
                RequireMeasured(equality, [equality.Left, equality.Right], root);
                var leftNull      = NullCheck(equality.Left, root, isNull: true);
                var rightNull     = NullCheck(equality.Right, root, isNull: true);

                // EF Core's own null compensation for the same comparisons, testing the operands'
                // nullable columns as EF Core does: lower("Name") is null exactly when "Name" is.
                return (notEqual, leftNull, rightNull) switch
                {
                    (false, { } l, { } r) => $"({left} = {right} OR ({l} AND {r}))",
                    (false, _, _)         => $"{left} = {right}",
                    (true, { } l, { } r)  => $"(({left} <> {right} OR {l} OR {r}) AND ({NullCheck(equality.Left, root, isNull: false)} OR {NullCheck(equality.Right, root, isNull: false)}))",
                    (true, { } l, null)   => $"({left} <> {right} OR {l})",
                    (true, null, { } r)   => $"({left} <> {right} OR {r})",
                    (true, null, null)    => $"{left} <> {right}",
                };
            }

            case BinaryExpression comparison when ComparisonOperators.ContainsKey(comparison.NodeType):
            {
                var (left, right) = VisitOperands(comparison, root);
                RequireMeasured(comparison, [comparison.Left, comparison.Right], root);
                var op            = ComparisonOperators[comparison.NodeType];

                if (!negated)
                    return $"{left} {op} {right}";

                // Negated: C#'s lifted comparison is false for a null, so its negation is true there,
                // which the complement alone would make NULL. EF Core writes that as a CASE, in
                // each provider's own words.
                if (CanBeNull(comparison.Left, root) || CanBeNull(comparison.Right, root))
                    return root.Spelling.UnlessTrue($"{left} {op} {right}");

                var complement = comparison.NodeType switch
                {
                    ExpressionType.LessThan        => ExpressionType.GreaterThanOrEqual,
                    ExpressionType.LessThanOrEqual => ExpressionType.GreaterThan,
                    ExpressionType.GreaterThan     => ExpressionType.LessThanOrEqual,
                    _                              => ExpressionType.LessThan,
                };

                return $"{left} {ComparisonOperators[complement]} {right}";
            }

            case MemberExpression hasValue when IsHasValue(hasValue, root):
                return $"{Visit(hasValue.Expression!, root)} IS {(negated ? "" : "NOT ")}NULL";

            // A condition written by hand is a condition on every database, whatever the
            // provider's boolean is: it is not the spelling's to turn into one.
            case MethodCallExpression marker when RawSql.Is(marker):
                return negated ? $"NOT ({ByHand(marker, root)})" : $"({ByHand(marker, root)})";

            // A boolean column, or a bool? column's Value, stands on its own.
            // A boolean stored as something else (a 'Y', a 1) is no condition by itself: it is
            // compared with what true is stored as, or false for a negation.
            // Without a value to compare with there is no condition: "Active" = and nothing behind
            // it was stored, and scaffolded, for a boolean member of a value object (#271).
            // Negated, a flag whose column can be null is no comparison with what false is stored
            // as: that is NULL for a null row, which C# and EF Core's query keep. EF Core takes the
            // Value of a bool? as the comparison with true and negates that with its null test,
            // and so does this (#340). A column that cannot be null keeps the comparison with false.
            // A member of a JSON document does not: EF Core negates one as "not what true is stored
            // as" whether it can be null or not, and an index with the other text served no query,
            // since no planner proves <> 1 from = 0 (#586). The rows are the same.
            case MemberExpression member when IsStoredFlag(member, root) && PathOf(member, root) is { } flag:
                RequireMeasured(member, [member], root);
                if (negated && (FlagCanBeNull(member, flag, root) || !root.Facts.IsColumn(flag)))
                {
                    var isNotTrue = $"{{{flag}}} <> {OfTheMapping(root.Facts.Literal(flag, true), flag, root) ?? throw new NotSupportedException(SchemaKitStrings.PredicateNotTranslated(node))}";
                    return !FlagCanBeNull(member, flag, root) || root.IsNotNull(flag) ? isNotTrue : $"({isNotTrue} OR {{{flag}}} IS NULL)";
                }

                return $"{{{flag}}} = {OfTheMapping(root.Facts.Literal(flag, !negated), flag, root) ?? throw new NotSupportedException(SchemaKitStrings.PredicateNotTranslated(node))}";

            // Where a boolean is no condition by itself the spelling writes a value beside the column.
            case MemberExpression member when member.Type == typeof(bool) && DependsOnParameter(member, root):
            {
                var column = Visit(member, root);
                if (root.Spelling.Condition(column, negated: false) != column) RequireMeasured(member, [member], root);
                return root.Spelling.Condition(column, negated);
            }
        }

        // A captured flag: bake it in.
        if (node.Type == typeof(bool) && !DependsOnParameter(node, root))
            return root.Spelling.Condition(Literal(Evaluate(node), root), negated);

        throw new NotSupportedException(SchemaKitStrings.PredicateNotTranslated(node));
    }

    // Enum values never reach SQL: how one is stored depends on the property's value conversion,
    // which the translator cannot see, so `Status == Status.Active` would compare against 0 on a
    // text column and fail at apply time. Refuse it here, at the declaration.
    // A column the compiler widened to an integer type with another store type is cast to it, as
    // EF Core's query writes it (#125). CAST is the same SQL on every database, and the store type
    // is the provider's mapping's.
    private static string WidenedOperand(System.Linq.Expressions.Expression node, System.Linq.Expressions.Expression? other, Scope root)
    {
        var operand = VisitOperand(node, root);
        return Widened(node, other, root) is { } widened ? Cast(operand, widened) : operand;
    }

    // A column is asked for its own store type. What is computed from columns, a length or a ??,
    // has the store type of its C# type, and EF Core's query casts it alike (R5): over
    // x.Code.Length > 5L the index on length("Code") > 5 served no query.
    private static TranslationFacts.Widening? Widened(System.Linq.Expressions.Expression node, System.Linq.Expressions.Expression? other, Scope root)
        // The code of a char is the character to a database, whatever number C# makes of it.
        => WidenedTo(node) is not { } to || !DependsOnParameter(node, root) || Conversions.ReadsAChar(node) ? null
         : PathOf(node, root) is { } path                                    ? root.Facts.Widened(path, to)
         : other is not null && ReadAs(other, root) is { } read && read != (Nullable.GetUnderlyingType(to) ?? to) ? null
         :                                                                     root.Facts.Widened(Conversions.Unconverted(node).Type, to);

    // The type a comparison's operand is widened to, as EF Core's query reads it: the promotion
    // of a narrow integer to int, which C# adds to every comparison of one, is no conversion
    // there, and neither is one to the type the operand already is (TryRemoveImplicitConvert).
    // Null where nothing is left.
    private static Type? WidenedTo(System.Linq.Expressions.Expression node)
    {
        node = Conversions.WithoutPromotion(node);
        return Conversions.Converted(node) is null ? null : node.Type;
    }

    // The integer type a query takes a ?? for: that of its first operand that has one without a
    // cast, since a query reads the whole by that operand's mapping. x.Count ?? x.Total over an
    // int and a long is an int to it, and it writes no cast for a length compared with that, as
    // the translator never did. Null for anything that is no ??.
    private static Type? ReadAs(System.Linq.Expressions.Expression node, Scope root)
    {
        if (Conversions.WithoutPromotion(node) is not BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce)
            return null;

        var first = Coalesced(coalesce, root).Select(Conversions.WithoutPromotion)
                                             .FirstOrDefault(operand => DependsOnParameter(operand, root) && Conversions.Converted(operand) is null);
        return first is null ? null : Nullable.GetUnderlyingType(first.Type) ?? first.Type;
    }

    private static string Cast(string operand, TranslationFacts.Widening widened) => $"CAST({operand} AS {widened.StoreType})";

    private static string VisitOperand(System.Linq.Expressions.Expression node, Scope root)
    {
        RefuseEnum(node);
        return Visit(node, root);
    }

    private static void RefuseEnum(System.Linq.Expressions.Expression node)
    {
        var stripped = Conversions.Unconverted(node);

        if ((Nullable.GetUnderlyingType(stripped.Type) ?? stripped.Type).IsEnum)
            throw new NotSupportedException(SchemaKitStrings.EnumNotTranslated(node));
    }

    private static bool IsEnum(Type type) => (Nullable.GetUnderlyingType(type) ?? type).IsEnum;

    /// <summary>
    /// A comparison of a property with a value: one side is a property path and nothing else, the
    /// other reads nothing from the entity. The value is then written as the property's column
    /// stores it, which only the model knows: through a converter, as an enum's name or number, as
    /// the provider writes a date.
    /// </summary>
    private static (System.Linq.Expressions.Expression Path, string Name, object Value)? ValueComparison(BinaryExpression comparison, Scope root)
    {
        if (PathOf(comparison.Left, root) is { } left && !DependsOnParameter(comparison.Right, root) && Evaluate(comparison.Right) is { } right)
            return (comparison.Left, left, right);
        if (PathOf(comparison.Right, root) is { } rightPath && !DependsOnParameter(comparison.Left, root) && Evaluate(comparison.Left) is { } leftValue)
            return (comparison.Right, rightPath, leftValue);

        return null;
    }

    /// <summary>The path of a node that is a property of the entity and nothing else, under conversions and <c>Nullable&lt;T&gt;.Value</c>; else null.</summary>
    private static string? PathOf(System.Linq.Expressions.Expression node, Scope root)
    {
        node = Conversions.Peel(node).Core;

        return node is MemberExpression member && !TryGetValueMember(member, root, out _) && IsOfEntity(member, root) && TryGetPath(member, root, out var path) ? path : null;
    }

    private static bool IsOfEntity(MemberExpression member, Scope root)
    {
        System.Linq.Expressions.Expression? current = member;
        while (current is MemberExpression m) current = m.Expression;
        if (current is not null && Conversions.DerivedStep(current, out var parameter) is not null) current = parameter;
        return ReferenceEquals(current, root.Parameter);
    }

    // C# compares chars as ints: x.Grade == 'A' arrives as Convert(x.Grade) == 65, and the constant
    // rendered as 65 met a character column, which PostgreSQL refuses at apply. The constant goes
    // back to the char it was written as, as EF Core renders it.
    private static (string Left, string Right) VisitOperands(BinaryExpression comparison, Scope root)
    {
        if (ValueComparison(comparison, root) is var (side, path, value))
        {
            var ordered = comparison.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual);
            if (ordered && !root.Facts.KeepsOrder(path))
                throw new NotSupportedException(SchemaKitStrings.OrderOfConverted(comparison, path));

            var widened = WidenedTo(side) is { } to ? root.Facts.Widened(path, to) : null;
            var literal = widened is not null ? widened.Literal(value) : root.Facts.FloatOf(path, value) is { } single ? BesideTheColumn(path, single, Literal(single, root), root) : OfTheMapping(root.Facts.Literal(path, value), path, root) ?? ValueOfTheModelAlone(side, path, value, root);
            if (literal is not null)
            {
                var column = widened is not null ? Cast("{" + path + "}", widened) : "{" + path + "}";
                return ReferenceEquals(side, comparison.Left) ? (column, literal) : (literal, column);
            }

            // Nothing has written the value as the column stores it, and beside a column that holds
            // something else the spelling's literal is read as what the converter wrote: a text of two
            // digits as the code of a char, and 5000000000 as the 500000000 an int stored as ten times
            // itself can be (#626).
            if (root.Facts.OfTheModel && !root.Facts.StoresAsIs(path))
                throw new NotSupportedException(SchemaKitStrings.NoValueOfTheConverted(comparison, path, value, Conversions.Peel(side).Core.Type, root.Facts.StatesAConverter(path)));
        }

        // Two properties compared with each other order as what is stored, as a property and a
        // value do: x.A > x.B over two ints stored as text compared '10' with '2' (#242).
        if (comparison.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual))
            foreach (var operand in (System.Linq.Expressions.Expression[])[comparison.Left, comparison.Right])
                if (PathOf(operand, root) is { } operandPath && !root.Facts.KeepsOrder(operandPath))
                    throw new NotSupportedException(SchemaKitStrings.OrderOfConverted(comparison, operandPath));

        // And compared by == or !=, they are equal as what is stored: two converters that store
        // one value two ways made a condition false of rows the lambda keeps (#335).
        if (comparison.NodeType is ExpressionType.Equal or ExpressionType.NotEqual
            && PathOf(comparison.Left, root) is { } leftPath && PathOf(comparison.Right, root) is { } rightPath
            && !root.Facts.StoredAlike(leftPath, rightPath))
            throw new NotSupportedException(SchemaKitStrings.EqualityOfDifferentlyStored(comparison, leftPath, rightPath));

        var areColumns = root.Facts.OfTheModel && DependsOnParameter(comparison.Left, root) && DependsOnParameter(comparison.Right, root);
        if (areColumns) root = AskingAround([comparison.Left, comparison.Right], root);

        var left  = Side(comparison.Left, comparison.Right);
        var right = Side(comparison.Right, comparison.Left);

        if (CharCode(comparison.Left, comparison.Right, root) is { } rightChar)
            right = BesideTheColumns(comparison.Left, rightChar, Literal(rightChar, root), root);
        else if (CharCode(comparison.Right, comparison.Left, root) is { } leftChar)
            left = BesideTheColumns(comparison.Right, leftChar, Literal(leftChar, root), root);

        if (areColumns)
            RequireComparable(comparison, [(Operand(left, Conversions.Unboxed(comparison.Left), root), comparison.Left), (Operand(right, Conversions.Unboxed(comparison.Right), root), comparison.Right)], root);
        return (left, right);

        // A value beside a computed operand is written as the operand is: by the wider type's
        // mapping where the operand is cast. One beside a column that the model has no literal
        // for (a member that is the column, a float) is the spelling's own, as it was (#272, #127).
        string Side(System.Linq.Expressions.Expression side, System.Linq.Expressions.Expression other)
        {
            if (DependsOnParameter(side, root))
                return WidenedOperand(side, other, root);

            RefuseEnum(side);
            var value = Evaluate(side);
            return PathOf(other, root) is not null                                ? BesideTheColumns(other, value, Spelled(value, root), root)
                 : value is not null && Widened(other, null, root) is { } widened ? widened.Literal(value)
                 :                                                                  BesideTheColumns(other, value, Literal(value, root), root);
        }
    }

    // What a database makes of two columns can be another comparison than C#'s by their store types, which
    // only the provider's spelling knows: PostgreSQL reads a timestamp in the session's time zone beside a
    // timestamptz (#731). Each two of the operands are asked, both read from the entity, and
    // not where the lambda is written: no operand has a store type there. An operand is asked about without the interface or the object
    // C# put around it, which hid its store type: a DateTime under IComparable is compared as the column it is (#758).
    // The spelling is told the others with each two, since advice about two of three columns is wrong for the third.
    private static void RequireComparable(System.Linq.Expressions.Expression node, IReadOnlyList<(SpelledOperand Operand, System.Linq.Expressions.Expression Node)> sides, Scope root)
    {
        List<SpelledOperand> columns = [.. sides.SelectMany(side => ColumnsOf(side.Operand, side.Node)).Select(column => column with { Sql = RawSql.Unmarked(column.Sql) })];
        for (var i = 0; i < columns.Count; i++)
        for (var j = i + 1; j < columns.Count; j++)
            if (root.Spelling.WhyNotCompared(columns[i], columns[j], [.. columns.Where((_, at) => at != i && at != j)]) is { } reason)
                throw new NotSupportedException(SchemaKitStrings.ColumnsNotCompared(node, root.Facts.EntityType, reason));

        // A ?? whose columns have several store types, two names of one type among them, has none by itself and
        // would say nothing. It is each of its columns: a database makes one type of the whole and of the other side, so whichever
        // of them is of another type is converted. Its first alone, whose type EF Core gives the whole, may be one
        // nobody can judge, a domain or SQL written by hand, with a column behind it that can be (#758).
        IEnumerable<SpelledOperand> ColumnsOf(SpelledOperand whole, System.Linq.Expressions.Expression side)
            => whole.IsValue ? []
             : whole.StoreType is null && Conversions.Peel(side).Core is BinaryExpression { NodeType: ExpressionType.Coalesce } chain
                 ? Alternatives(chain, root).SelectMany(operand => ColumnsOf(Operand(operand.Sql, Conversions.Unboxed(operand.Node), root), operand.Node))
             : [whole];
    }

    // A ?? in a comparison, or in another ??, was asked about by itself, being translated first, and its message named its own
    // columns alone: (x.Moved ?? x.Due) > x.Closed said the zone of Moved, and with it the comparison still went by the session's (#758).
    private static Scope AskingAround(IEnumerable<System.Linq.Expressions.Expression> operands, Scope root)
        => root with { AskedAround = root.AskedAround.Union(operands.Select(operand => Conversions.Peel(operand).Core).Where(core => core.NodeType is ExpressionType.Coalesce)) };

    // Where the lambda is written nothing knows how the property is stored. A value the translator
    // has no literal of its own for, or an enum, is written as a mark: the translation at the call
    // is thrown away, and the one that is stored is made from the model. With the model's facts a
    // value they do not write falls through to the translator's own rule.
    /// <summary>What stands for a value in the translation at the call, where only the model can write it. It is no SQL and is never stored.</summary>
    internal const string BoundLater = "<bound when the model is finalized>";

    // The mark at the call is a promise, and for a member that is its property's whole column
    // (x.Grade.Value, where the converter stores exactly Value) the model did not keep it: the
    // value is the member's and not the property's, the mapping was never asked, and the enum was
    // refused when the model was finalized in the words of the call (#262). There the model writes
    // the value as the column stores it. A value the translator has a literal of its own for stays
    // the translator's to write, as it was, and the spelling is told the column it stands beside
    // (BesideTheColumns): the mapping writes a decimal 5 as 5.0, and a condition that is stored must not move. The two texts are one number, and that is all they may differ
    // in: such a member is the column's own value, since the walk refuses a member whose converter
    // changes it on the way, a decimal stored as an int (#272).
    private static string? ValueOfTheModelAlone(System.Linq.Expressions.Expression side, string path, object value, Scope root)
    {
        if (!IsEnum(Conversions.Unconverted(side).Type) && root.Spelling.LiteralTypes.Contains(value.GetType()))
            return null;

        return root.Facts.OfTheModel ? OfTheMapping(root.Facts.StoredLiteral(path, value), path, root) : BoundLater;
    }

    // The provider's own mapping can write a value as a literal its database reads as another one: a
    // TimeSpan of minus one day and two hours is INTERVAL '-1 02:00:00' to Npgsql, which PostgreSQL
    // reads as a day back and two hours on (#665). Only the provider's spelling knows of one, and it
    // is handed what the literal was written from: the text may lack what is wrong with it. A
    // document holds the text the same mapping wrote, so the literal stays there: the server reads
    // the member and the value alike.
    private static string? OfTheMapping(TranslationFacts.MappedLiteral? written, string path, Scope root)
    {
        if (written is not { } literal) return null;
        return literal.Stored is null || !root.Facts.IsColumn(path) ? literal.Sql : ColumnLiteral(path, literal.Stored, literal.StoreType, literal.Sql, root);
    }

    // The spelling's own literal knows no column, and what a column holds may be compared with no such
    // literal: a plain 5.5 with no money, N'A' with no varchar in a filter of SQL Server's (#690, #701). So
    // the spelling has the last word there as it has on the mapping's. One that says nothing keeps the
    // text it wrote, 5 where the mapping has 5.0 (#272).
    private static string BesideTheColumn(string path, object value, string literal, Scope root)
        => root.Facts.StoreType(path) is { } storeType ? ColumnLiteral(path, value, storeType, literal, root) : literal;

    // The same beside what a comparison or a ?? reads: a column, or a ?? whose columns have one store type.
    // There the value has to be of the columns' own C# type: 0.5 in x.Count ?? 0.5 is no value an int's column stores.
    private static string BesideTheColumns(System.Linq.Expressions.Expression other, object? value, string literal, Scope root)
    {
        if (value is null || !root.Facts.OfTheModel || root.OfAJoinedKey) return literal;
        if (PathOf(other, root) is { } path) return BesideTheColumn(path, value, literal, root);
        if (Conversions.Peel(other).Core is not BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce || StoreType(other, root) is not { } storeType) return literal;

        List<System.Linq.Expressions.Expression> columns = [.. Columns(coalesce)];
        return columns.All(column => (Nullable.GetUnderlyingType(column.Type) ?? column.Type) == value.GetType())
            ? ColumnLiteral(PathOf(columns[0], root)!, value, storeType, literal, root)
            : literal;

        // Each is a property, since the ?? has a store type.
        IEnumerable<System.Linq.Expressions.Expression> Columns(BinaryExpression chain)
            => Alternatives(chain, root).Where(operand => DependsOnParameter(operand.Node, root)).Select(operand => Conversions.Peel(operand.Node).Core)
                .SelectMany(operand => operand is BinaryExpression { NodeType: ExpressionType.Coalesce } inner ? Columns(inner) : [operand]);
    }

    private static string ColumnLiteral(string path, object value, string storeType, string literal, Scope root)
    {
        // The spelling says why, and does not know the property.
        try
        {
            return root.Spelling.ColumnLiteral(value, storeType, literal);
        }
        catch (NotSupportedException refused)
        {
            throw new NotSupportedException(root.Facts.Refused(path, refused.Message), refused);
        }
    }

    // The character a value is compared with a char as, or null where it is written as it is. C# makes
    // something else of the char, and the value is then its code, whatever type C# compared the two
    // as, a long or an int? among them. A number no char has would wrap round to another char (65601
    // to 'A'), and the comparison C# answers alike for every row would hold for some rows only (#168).
    private static char? CharCode(System.Linq.Expressions.Expression side, System.Linq.Expressions.Expression other, Scope root)
    {
        if (!DependsOnParameter(side, root) || DependsOnParameter(other, root) || Evaluate(other) is not { } value || !Conversions.IsNumber(value.GetType()))
            return null;

        // What SQL written by hand yields is its writer's word, and the value beside it is what it was
        // before: a character where C# compares the two as ints, and otherwise the number it is.
        var isCode = Conversions.ReadsAChar(side)
            ? !Conversions.IsChar(side.Type)
            : value is int && Conversions.Converted(side) is { } operand && Conversions.IsChar(operand.Type);

        return !isCode ? null : Conversions.CharOf(value) ?? throw new NotSupportedException(SchemaKitStrings.NotACharacter(other, value));
    }

    private static bool IsHasValue(System.Linq.Expressions.Expression node, Scope root)
        => node is MemberExpression { Member.Name: nameof(Nullable<int>.HasValue), Expression: { } target }
        && Nullable.GetUnderlyingType(target.Type) is not null
        && DependsOnParameter(target, root);

    private static bool IsStoredFlag(System.Linq.Expressions.Expression node, Scope root)
        => Conversions.Unconverted(node) is MemberExpression { } member && member.Type == typeof(bool)
        && PathOf(member, root) is { } flag && !root.Facts.IsBooleanColumn(flag);

    // What VisitPredicate hands to the spelling's Condition: a boolean member that is no null
    // check, or a value that reads nothing from the entity.
    private static bool IsBooleanValue(System.Linq.Expressions.Expression node, Scope root)
        => node.Type == typeof(bool)
        && (!DependsOnParameter(node, root) || (node is MemberExpression && !IsHasValue(node, root)));

    private static string Negate(string predicate, bool negated)
        => negated ? $"NOT ({predicate})" : predicate;

    // A literal null or a captured value that evaluates to null.
    private static bool IsNullValue(System.Linq.Expressions.Expression node, Scope root)
    {
        node = Conversions.Unconverted(node);

        return node is ConstantExpression { Value: null }
            || (!DependsOnParameter(node, root) && Evaluate(node) is null);
    }

    // Whether a comparison under `node` has an operand that can be null, i.e. whether wrapping it in
    // NOT (…) could leave NULL where C# has true. Null checks themselves never produce NULL.
    private static bool ComparesNullable(System.Linq.Expressions.Expression node, Scope root) => node switch
    {
        _ when Conversions.Converted(node) is { } operand
            => ComparesNullable(operand, root),
        UnaryExpression { NodeType: ExpressionType.Not } not
            => ComparesNullable(not.Operand, root),
        BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical
            => ComparesNullable(logical.Left, root) || ComparesNullable(logical.Right, root),
        // The Value of a bool? stored as something else is its comparison with true (#340).
        MemberExpression member when IsStoredFlag(member, root) && PathOf(member, root) is { } flag
            => FlagCanBeNull(member, flag, root),
        BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } equality
            when IsNullValue(equality.Left, root) || IsNullValue(equality.Right, root)
            => false,
        BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual or ExpressionType.LessThan
                                    or ExpressionType.LessThanOrEqual or ExpressionType.GreaterThan
                                    or ExpressionType.GreaterThanOrEqual } comparison
            => CanBeNull(comparison.Left, root) || CanBeNull(comparison.Right, root),
        _ => false,
    };

    // `operand IS [NOT] NULL` as EF Core writes it: over the operand's nullable columns rather than
    // the operand itself where the two are null together, else over the operand.
    private static string NullTest(System.Linq.Expressions.Expression operand, Scope root, bool isNull)
        => NullCheck(operand, root with { NotNull = [] }, isNull) ?? $"{Visit(operand, root)} IS {(isNull ? "" : "NOT ")}NULL";

    // The test for an operand being null (or not), written over the columns it is null through, or
    // null when it cannot be null. A function of a spelling is strict: lower(x) is null
    // exactly when x is, so its test is its nullable inputs' tests ORed (ANDed for IS NOT NULL). A
    // coalesce is null when all its inputs are, a concatenation never (its operands are coalesced),
    // HasValue never.
    // The model's word where there is one, and the C# type's otherwise: x.Archived.Value reads a bool?.
    private static bool FlagCanBeNull(MemberExpression member, string flag, Scope root)
        => root.Facts.CanBeNull(flag)
           ?? Conversions.IsValueOfNullable(member);

    private static string? NullCheck(System.Linq.Expressions.Expression node, Scope root, bool isNull)
    {
        node = Conversions.Unconverted(node);

        if (!CanBeNull(node, root))
            return null;

        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce:
            {
                // Null only when every input is; an input that cannot be null makes it never null.
                // The inputs of the whole chain in one group, as EF Core writes the test:
                // (a IS NULL AND b IS NULL AND c IS NULL) for a ?? b ?? c, however it is grouped.
                // None twice, as Alternatives has no operand twice.
                var checks = Coalesced(coalesce, root, underAnyConversion: true).Select(input => NullCheck(input, root, isNull)).Distinct().ToList();
                return checks.Contains(null) ? null : Combine(checks, all: isNull);
            }

            case MemberExpression { Expression: { } target } member
                when DependsOnParameter(target, root) && TryGetValueMember(member, root, out _):
                return NullCheck(target, root, isNull);

            case MethodCallExpression { Object: { } target } call when root.Spelling.Methods.ContainsKey(call.Method):
                return Combine([NullCheck(target, root, isNull), .. call.Arguments.Select(a => NullCheck(a, root, isNull))], all: !isNull);
        }

        return $"{Visit(node, root)} IS {(isNull ? "" : "NOT ")}NULL";
    }

    // ANDs (all) or ORs the tests of the inputs that can be null; with one, it stands alone.
    private static string? Combine(IReadOnlyList<string?> checks, bool all)
    {
        var present = checks.OfType<string>().ToList();
        return present.Count switch
        {
            0 => null,
            1 => present[0],
            _ => "(" + string.Join(all ? " AND " : " OR ", present) + ")",
        };
    }

    // Whether an operand can be NULL in SQL. A captured value is known; a property path is
    // nullable when any member on it is (a Nullable<T>, or a reference type not annotated as
    // non-nullable — oblivious code counts as nullable); anything computed from paths is nullable
    // when one of them is, since lower(NULL) and length(NULL) are NULL. A coalesce is nullable
    // only when every operand is, and a concatenation never is (its operands are coalesced). A
    // column that a null test to the left has settled is not (R7).
    private static bool CanBeNull(System.Linq.Expressions.Expression node, Scope root)
    {
        node = Conversions.Unconverted(node);

        if (!DependsOnParameter(node, root))
            return Evaluate(node) is null;

        if (node is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce)
            return CanBeNull(coalesce.Left, root) && CanBeNull(coalesce.Right, root);

        // A concatenation coalesces its nullable operands, so it is never null itself.
        if (IsConcatenation(node))
            return false;

        var finder = new NullableMemberFinder(root);
        finder.Visit(node);
        return finder.Found;
    }

    private sealed class NullableMemberFinder(Scope root) : ExpressionVisitor
    {
        private readonly NullabilityInfoContext _nullability = new();

        public bool Found { get; private set; }

        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
        {
            // A captured value inside the operand (`x.Name + suffix`) is known, not declared.
            if (node is not null && !DependsOnParameter(node, root))
            {
                if (Evaluate(node) is null)
                    Found = true;
                return node;
            }

            return base.Visit(node);
        }

        protected override System.Linq.Expressions.Expression VisitMember(MemberExpression node)
        {
            // A property path the model knows: its column's nullability is the model's fact, not
            // the annotation's. IsRequired() and IsRequired(false) change one and not the other.
            if (!TryGetValueMember(node, root, out _) && IsOfEntity(node, root) && PathIfMapped(node) is { } path)
            {
                if (root.IsNotNull(path))
                    return node;

                if ((root.OfTheTable ? root.Facts.CanBeNullInTheTable(path) : root.Facts.CanBeNull(path)) is { } nullable)
                {
                    if (nullable) Found = true;
                    return node;
                }
            }

            // HasValue is never null, whatever its target is.
            if (node.Member.Name == nameof(Nullable<int>.HasValue) && Nullable.GetUnderlyingType(node.Member.DeclaringType!) is not null)
                return node;

            // A string's length and Nullable<T>.Value are members too, but not of the entity: their
            // nullability is their target's, which the base visit reaches.
            var ofEntity = !TryGetValueMember(node, root, out _);

            if (ofEntity && node.Member switch
                {
                    PropertyInfo property => CanBe(_nullability.Create(property).ReadState),
                    FieldInfo field       => CanBe(_nullability.Create(field).ReadState),
                    _                     => !node.Type.IsValueType || Nullable.GetUnderlyingType(node.Type) is not null,
                })
                Found = true;

            return base.VisitMember(node);
        }

        private bool CanBe(NullabilityState state) => state == NullabilityState.Nullable || (state == NullabilityState.Unknown && !root.AsSaid);

        // The path of a member chain, without the refusal of a member of a scalar: that is the
        // dispatch's to give, with its own message.
        private static string PathIfMapped(MemberExpression member) => PathTo(member, out _);

        // SQL written by hand is not looked into: its type is all that says whether it can be null.
        protected override System.Linq.Expressions.Expression VisitMethodCall(MethodCallExpression node)
        {
            if (!RawSql.Is(node))
                return base.VisitMethodCall(node);

            // Whether something beside it can be left out is not the type's to say: whoever wrote SQL
            // and a fallback for it meant both.
            if (root.OfTheTable || RawSql.CanBeNull(node)) Found = true;
            return node;
        }

        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            // A concatenation is never null: its nullable operands are coalesced.
            if (IsConcatenation(node))
                return node;

            // `a ?? b` is null only when both are.
            if (node.NodeType != ExpressionType.Coalesce)
                return base.VisitBinary(node);

            if (CanBeNull(node, root)) Found = true;
            return node;
        }
    }

    private static string Visit(System.Linq.Expressions.Expression node, Scope root)
    {
        switch (node)
        {
            // Of what the lambda reads from the entity, and so one of SilentConversions: the check
            // in front of the dispatch refused every other. A conversion of a value alone is C#'s
            // to do, below: (int)limit with a limit of 2.5 is 2, and was written as 2.5.
            case var _ when Conversions.Converted(node) is { } operand && DependsOnParameter(node, root):
                return Visit(operand, root);

            // A null test where a value stands: x.Open == x.Score.HasValue. How a condition is a value
            // is the spelling's to say, as how a value is a condition is: SQL Server has no boolean,
            // and [Open] = ([Score] IS NOT NULL) is no T-SQL (#565).
            case MemberExpression { Expression: { } tested } hasValue when IsHasValue(hasValue, root) && TryGetValueMember(hasValue, root, out var render):
                return root.Spelling.Value(render(Visit(tested, root)));

            case MemberExpression { Expression: { } target } member
                when DependsOnParameter(target, root) && TryGetValueMember(member, root, out var read):
                return read(Visit(target, root));

            case MemberExpression member when TryGetPath(member, root, out var path):
                return "{" + path + "}";

            case MethodCallExpression marker when RawSql.Is(marker):
                return $"({ByHand(marker, root)})";

            case MethodCallExpression call when DependsOnParameter(call, root):
                return VisitCall(call, root);

            // The operands from left to right, joined in that order, whatever groups the lambda
            // put them in: a + (b + c) is written as (a + b) + c is, which is how the providers'
            // queries write both. Joined as it was grouped, the first was a || (b || c), another
            // expression to PostgreSQL than the query's a || b || c, and its index served no
            // query written with the same lambda (#519).
            case BinaryExpression { NodeType: ExpressionType.Add } concat
                when concat.Type == typeof(string) && ValueOperators.Contains(concat.NodeType):
            {
                List<System.Linq.Expressions.Expression> nodes = [.. Concatenated(concat, root)];
                var isCastAsOne = HoldsTwoCastAsOne(concat, root);
                List<SpelledOperand> operands = [.. nodes.Zip(JoinedToAText(concat, JoinedAs.Nothing, root), (operand, isJoinedToAText) => ConcatOperand(operand, isJoinedToAText && !isCastAsOne, root))
                    .Zip(AreCoalescedInTheQuery(concat, root), (operand, isCoalesced) => operand with { IsCoalescedInTheQuery = isCoalesced && operand.CanBeNull && !root.OfACondition })];

                // A condition answers as C# does or is refused, and a key is there for EF Core's query, which has the
                // same operator (#688). Only the model knows a store type, so it is not asked where the lambda is written.
                if (root is { OfACondition: true, Facts.OfTheModel: true } && root.Spelling.JoinedAsNoText(operands) is { Count: > 0 } joined)
                    throw new NotSupportedException(string.Join(" ", joined.GroupBy(at => operands[at].MemberStoreType is not null).OrderBy(kind => kind.Key).Select(kind => kind.Key
                        ? SchemaKitStrings.MembersJoinedAsJson(concat, [.. kind.Select(at => ((object)nodes[at], operands[at].MemberStoreType))])
                        : SchemaKitStrings.JoinedAsNoText(concat, [.. kind.Select(at => ((object)nodes[at], operands[at].StoreType))]))));

                operands = RequireJoinable(concat, nodes, operands, root);
                RequireMeasured(concat, nodes, root);
                return WithTheGroupsOfTheQuery(concat, operands, root) ?? root.Spelling.Concatenation(operands);
            }

            // A chain of ?? is one list of operands, and the spelling's to write as one: a ?? b ?? c
            // was written operand by operand, coalesce(a, coalesce(b, c)), where the query is
            // COALESCE(a, b, c), and its index served no query written with the same lambda (#519).
            case BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce when ValueOperators.Contains(coalesce.NodeType):
            {
                // Beside a wider column a narrower one becomes the type of the whole by itself, and
                // stays as it is. Where nothing says the wider type, alone, beside values, whose
                // literals say none, or beside others as narrow, it has the cast the query has:
                // (long?)x.Int ?? 5L is CAST("Int" AS bigint), and (long?)x.Int ?? x.Short has two.
                // What a database makes of an operand by itself has no facets, so to a store type
                // with some, numeric(20,0), it is cast beside a wider column too.
                // One whose columns have one store type is a single operand to the node around it, so its own are asked about here.
                var isAsked  = root.Facts.OfTheModel && (!root.AskedAround.Contains(coalesce) || StoreType(coalesce, root) is not null);
                var operands = Alternatives(coalesce, root).Select(operand => (operand.Node, operand.Sql, Widened: Widened(operand.Node, null, root))).ToList();
                var said     = operands.Any(operand => operand.Widened is null && DependsOnParameter(operand.Node, root));
                //
                // The spelling is told the type the SQL has: a narrower column without the cast is
                // the narrower type. SQL Server's ISNULL([Count], [Total]) is an int, and a Total
                // that is none overflows it (#535).
                List<SpelledOperand> written = [.. operands.Select(operand =>
                    operand.Widened is { } widened && (!said || widened.StoreType.Contains('('))
                        ? Operand(Cast(operand.Sql, widened), operand.Node, root)
                        : DependsOnParameter(operand.Node, root)
                            ? Operand(operand.Sql, Conversions.Unconverted(operand.Node), root)
                            : Operand(BesideTheColumns(coalesce, Evaluate(operand.Node), operand.Sql, root), operand.Node, root))];
                if (isAsked) RequireComparable(coalesce, [.. written.Zip(operands, (operand, from) => (operand, from.Node))], root);

                // One that stands alone is a column beside nothing.
                if (written is [var only]) return only.Sql;

                RequireMeasured(coalesce, operands.Select(operand => operand.Node), root);
                return root.Spelling.Coalesce(written);
            }

            case ConstantExpression constant:
                return Literal(constant.Value, root);
        }

        // A subtree that never touches the entity parameter is a value: bake it in as a literal.
        if (!DependsOnParameter(node, root))
            return Literal(Evaluate(node), root);

        throw NotSupported(node);
    }

    // C# concatenates null as an empty string; SQL's concatenation returns NULL. An index on
    // "Code" || "Name" held NULL for every row without a Name, so it served no EF Core query (which
    // writes COALESCE("Name", '')) and, unique, checked none of those rows. An operand that can be
    // null is the spelling's to wrap as its provider's queries wrap it. A captured null is the
    // empty string C# makes of it.
    private static SpelledOperand ConcatOperand(System.Linq.Expressions.Expression node, bool isJoinedToAText, Scope root)
    {
        var canBeNull = CanBeNull(node, root);

        if (canBeNull && !DependsOnParameter(node, root))
            return new SpelledOperand(root.Spelling.Literal(""), typeof(string), CanBeNull: false, HasDefaultStoreType: true, IsValue: true);

        var stripped = canBeNull ? Conversions.Unconverted(node) : node;
        // A value inside the operand is part of its text as well, and a condition is true of the rows
        // C# says it is: written by its mapping, the 5ul of x.Code + (x.Big ?? 5ul) was 5.0 on
        // PostgreSQL, and 'a5.0' is no text C# makes. A key is there for EF Core's query, which has 5.0.
        var inside   = root with { OfAJoinedKey = !root.OfACondition };
        var sql      = Visit(stripped, root.OfACondition || !DependsOnParameter(node, root) ? inside with { AsText = true } : inside);

        // A string the lambda converts to object is the string it is, and no value to make a text of:
        // x.Str + (object)x.Str2 (#537). EF Core's query casts one in a column with a type of its
        // own, so that one stays an object.
        var type = Conversions.Unconverted(node).Type;
        var isStored = HasDefaultStoreType(node, root);
        if (type == typeof(string) && !isStored)
            type = node.Type;

        // A value C# made an object of, and a ?? of numbers that is one, are numbers all the same. What is
        // told as an object is a text with a store type of its own (#656).
        if (type == typeof(object))
            type = NoTextBehind(node, root) ?? type;

        return new SpelledOperand(sql, Nullable.GetUnderlyingType(type) ?? type, canBeNull, isStored, StoreType(node, root), IsValue: !DependsOnParameter(node, root), MemberStoreType(node, root),
            IsCastInTheQuery: isJoinedToAText && !root.OfACondition && IsConverted(node) && !(isStored && Conversions.Unconverted(node).Type == typeof(string)));
    }

    // What C# boxes, and what the lambda converts itself: a column, a value, (object)"1", or an object that holds one. The compiler writes no
    // conversion of a class to object that the lambda does not state: x.Doc + x.Sheet over a JsonDocument has none, and EF Core's query no
    // cast, where x.Doc + (object)x.Sheet has both (#757).
    private static bool IsConverted(System.Linq.Expressions.Expression node) => node.Type == typeof(object);

    // Two joined that the lambda converts as one, (object)(x.Doc + x.Doc) + x.Total, where the query casts them as one too: CAST("Doc" || "Doc" AS text).
    // The operands stand in one row here, and the cast has no place in it. With the casts of the others the server took a key it had
    // rejected, of another value than the query's, so such a key is written as it was (#781).
    private static bool HoldsTwoCastAsOne(BinaryExpression concat, Scope root)
    {
        return IsOrHolds(concat.Left) || IsOrHolds(concat.Right);

        bool IsOrHolds(System.Linq.Expressions.Expression operand)
            => IsJoined(operand, root) is { } inner
               && (IsConverted(operand) && As(inner, root) is JoinedAs.AClass or JoinedAs.AStringOfAType || HoldsTwoCastAsOne(inner, root));
    }

    // Of each operand of a concatenation, in the order of Concatenated, whether EF Core's query casts it to a text where it casts it. What C# boxes
    // and what the lambda converts itself have no type mapping, and take that of what they are joined to, in the lambda's own groups: beside a
    // string that is a text, and beside a class that is that one's type, "Total"::bytea, or no cast at all where the two are stored alike,
    // x.Sheet + x.Doc + (object)x.Doc. Beside a literal, which has none either, it is what the two are joined to, and a text where nothing says one.
    private static IEnumerable<bool> JoinedToAText(BinaryExpression concat, JoinedAs given, Scope root)
    {
        return Operands(concat.Left, As(concat.Right, root)).Concat(Operands(concat.Right, As(concat.Left, root)));

        IEnumerable<bool> Operands(System.Linq.Expressions.Expression operand, JoinedAs beside)
        {
            var taken = beside is JoinedAs.Nothing ? given : beside;
            return IsJoined(operand, root) is { } inner ? JoinedToAText(inner, taken, root) : [taken is not JoinedAs.AClass];
        }
    }

    /// <summary>What EF Core takes an operand of a concatenation for, by the type mapping it has while the lambda is translated.</summary>
    private enum JoinedAs
    {
        /// <summary>None of its own: a value, what C# boxes, what the lambda converts to <c>object</c>.</summary>
        Nothing,

        /// <summary>That of a class the lambda does not convert, a <c>byte[]</c>.</summary>
        AClass,

        /// <summary>That of a string stored as the provider stores one.</summary>
        AString,

        /// <summary>That of a string in a column with a type of its own, a <c>jsonb</c>.</summary>
        AStringOfAType,

        /// <summary>The one a string gives to what has none, <c>x.Total + x.Code</c>, which it keeps behind a class too.</summary>
        AText,
    }

    // Two joined have the first's, but for a first one of a stated length, a varchar(20) or a bit(4), beside one without: it has the second's then.
    private static JoinedAs As(System.Linq.Expressions.Expression operand, Scope root)
    {
        // Two joined that the lambda converts have none either, whatever is in them. A number is converted by the compiler.
        if (IsConverted(operand) || !DependsOnParameter(operand, root))
            return JoinedAs.Nothing;

        if (IsJoined(operand, root) is not { } inner)
        {
            return operand.Type != typeof(string)     ? JoinedAs.AClass
                 : HasDefaultStoreType(operand, root) ? JoinedAs.AString
                 :                                      JoinedAs.AStringOfAType;
        }

        return (As(inner.Left, root), As(inner.Right, root)) switch
        {
            (JoinedAs.Nothing, JoinedAs.AString or JoinedAs.AStringOfAType) or (JoinedAs.AString or JoinedAs.AStringOfAType, JoinedAs.Nothing) or (_, JoinedAs.AText)
                => JoinedAs.AText,
            (JoinedAs.Nothing, var right)                                                                   => right,
            (_, not JoinedAs.Nothing and var right) when HasALength(inner.Left) && !HasALength(inner.Right) => right,
            var (left, _)                                                                                   => left,
        };

        // A method has its column's, x.Short.ToLower(), and a ?? the first one's: neither has a store type to say so, and a citext and a varchar without
        // a length have none whatever is called on them (#782). Two joined have one where both do. The length of a varchar(20)[] is its elements'.
        bool HasALength(System.Linq.Expressions.Expression node)
        {
            if (IsJoined(node, root) is { } both) return HasALength(both.Left) && HasALength(both.Right);
            if (HasDefaultStoreType(node, root)) return false;

            return Conversions.Unconverted(node) switch
            {
                MethodCallExpression { Object: { } target } call when call.Type == target.Type => HasALength(target),
                BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce                => HasALength(Coalesced(coalesce, root).First(operand => DependsOnParameter(operand, root))),
                _ => (StoreType(node, root) ?? MemberStoreType(node, root))?.TrimEnd().EndsWith(')') is not false,
            };
        }
    }

    /// <summary>What an object is to C#, a value's own type or that of the first operand of a <c>??</c>, where it is no text; else null.</summary>
    private static Type? NoTextBehind(System.Linq.Expressions.Expression node, Scope root)
    {
        // A captured null in front of a ?? is left out of the SQL, so the operand is what stands behind it:
        // (none ?? x.Total) + (x.Id + x.Code) is "Total" in front, a number.
        var core = Conversions.Unconverted(node);
        while (DependsOnParameter(core, root) && core.Type == typeof(object) && core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce)
            core = Conversions.Unconverted(IsNullValue(coalesce.Left, root) ? coalesce.Right : coalesce.Left);

        var type = DependsOnParameter(core, root) ? core.Type : Evaluate(core)?.GetType();
        return type is null || type == typeof(object) || Conversions.Kind(type) == Conversions.Kind(typeof(string)) ? null : type;
    }

    private static SpelledOperand Operand(string sql, System.Linq.Expressions.Expression node, Scope root)
        => new(sql, Nullable.GetUnderlyingType(node.Type) ?? node.Type, CanBeNull(node, root), HasDefaultStoreType(node, root), StoreType(node, root), IsValue: !DependsOnParameter(node, root), MemberStoreType(node, root));

    /// <summary>
    /// Whether an operand is stored as the provider stores its C# type (#535). EF Core's queries carry
    /// a type mapping through every node, and this is where it comes from: a column has its own, a
    /// function its target's, a ?? its first operand's, and a concatenation has none of its own
    /// unless every operand has one: beside a value or a text without a length it has none.
    /// </summary>
    private static bool HasDefaultStoreType(System.Linq.Expressions.Expression node, Scope root)
    {
        if (!root.Facts.OfTheModel || !DependsOnParameter(node, root))
            return true;

        // Cast to another type, it is stored as that type is.
        var core = Conversions.Unconverted(node);
        if (IsCast(node, core))
            return true;

        return core switch
        {
            _ when PathOf(core, root) is { } path => root.Facts.HasDefaultStoreType(path),
            MethodCallExpression marker when RawSql.Is(marker) => false,
            MethodCallExpression { Object: { } target } call when call.Type == target.Type => HasDefaultStoreType(target, root),
            BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                => Coalesced(coalesce, root).FirstOrDefault(operand => DependsOnParameter(operand, root)) is not { } first || HasDefaultStoreType(first, root),
            BinaryExpression concat when IsConcatenation(concat)
                => Concatenated(concat, root).Any(operand => !DependsOnParameter(operand, root) || Conversions.Unconverted(operand).Type != typeof(string) || HasDefaultStoreType(operand, root)),
            _ => true,
        };
    }

    /// <summary>
    /// The store type of an operand that is a column, or a <c>??</c> whose columns all have one (#673): a string in a
    /// <c>jsonb</c> column is no text to PostgreSQL. A value in a <c>??</c> takes the columns' type. Null for anything else,
    /// a member of a JSON document among it, whose stated type is <see cref="MemberStoreType" />.
    /// </summary>
    private static string? StoreType(System.Linq.Expressions.Expression node, Scope root)
    {
        if (!root.Facts.OfTheModel || !DependsOnParameter(node, root))
            return null;

        var core = Conversions.Peel(node).Core;
        if (IsCast(node, core))
            return null;

        if (PathOf(core, root) is { } path)
            return root.Facts.StoreType(path);

        // Of the operands that are written: one behind a column that cannot be null is not.
        if (core is not BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce)
            return null;

        var types = Alternatives(coalesce, root).Where(operand => DependsOnParameter(operand.Node, root)).Select(operand => StoreType(operand.Node, root))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return types is [var one] ? one : null;
    }

    /// <summary>
    /// The store type the model has for an operand that is a member of a JSON document (#693), or for the first member in
    /// a <c>??</c>. The first alone, since a database makes one type of them all: beside a member it reads as JSON
    /// another one, or a column, is JSON as well, or is rejected.
    /// </summary>
    private static string? MemberStoreType(System.Linq.Expressions.Expression node, Scope root)
    {
        if (!root.Facts.OfTheModel || !DependsOnParameter(node, root))
            return null;

        var core = Conversions.Peel(node).Core;
        return IsCast(node, core)                      ? null
             : PathOf(core, root) is { } path          ? root.Facts.MemberStoreType(path)
             : core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                                                       ? Alternatives(coalesce, root).Select(operand => MemberStoreType(operand.Node, root)).FirstOrDefault(type => type is not null)
             :                                           null;
    }

    private static bool IsCast(System.Linq.Expressions.Expression node, System.Linq.Expressions.Expression core)
        => (Nullable.GetUnderlyingType(core.Type) ?? core.Type) != (Nullable.GetUnderlyingType(node.Type) ?? node.Type) && node.Type != typeof(object);

    private static bool IsConcatenation(System.Linq.Expressions.Expression node)
        => node is BinaryExpression { NodeType: ExpressionType.Add } add && add.Type == typeof(string);

    // The operands of a concatenation, from left to right. An operand that is a concatenation
    // itself, on either side and under a conversion to what a string already is (object), is its
    // operands: C# joins them in the same order whatever the grouping, and so do the providers'
    // queries. One that reads nothing from the entity is a value and stays the operand it was.
    private static IEnumerable<System.Linq.Expressions.Expression> Concatenated(BinaryExpression concat, Scope root)
    {
        return Operands(concat.Left).Concat(Operands(concat.Right));

        IEnumerable<System.Linq.Expressions.Expression> Operands(System.Linq.Expressions.Expression operand)
            => IsJoined(operand, root) is { } inner ? Concatenated(inner, root) : [operand];
    }

    private static BinaryExpression? IsJoined(System.Linq.Expressions.Expression operand, Scope root)
        => Conversions.Unconverted(operand) is BinaryExpression inner && IsConcatenation(inner) && DependsOnParameter(inner, root) ? inner : null;

    // The operands of a chain of ??, in the order C# asks them. An operand that is a ?? itself,
    // on either side, is its operands: (a ?? b) ?? c and a ?? (b ?? c) are both the first of a, b
    // and c that is not null, and the providers' queries write one function of the three for
    // either. Under a conversion between a type and its Nullable<T> too, for which a query writes
    // nothing; under one to another type, a widening, a query writes a cast, and what is under
    // it is one operand of the outer chain. The null test reads the inputs under any conversion,
    // since a cast is null when what it casts is. An operand that reads nothing from the entity
    // is a value and stays the operand it was.
    private static IEnumerable<System.Linq.Expressions.Expression> Coalesced(BinaryExpression coalesce, Scope root, bool underAnyConversion = false)
    {
        // A null in front of a ?? is none of it: SqlExpressionFactory.Coalesce hands on the right
        // side. One at the end stays, as the query keeps it: COALESCE("Nick", NULL).
        return root.Facts.OfTheModel && IsNullValue(coalesce.Left, root) ? Operands(coalesce.Right) : Operands(coalesce.Left).Concat(Operands(coalesce.Right));

        IEnumerable<System.Linq.Expressions.Expression> Operands(System.Linq.Expressions.Expression operand)
            => (underAnyConversion ? Conversions.Unconverted(operand) : Conversions.WithoutPromotion(operand))
                   is BinaryExpression { NodeType: ExpressionType.Coalesce } inner && DependsOnParameter(inner, root)
                   ? Coalesced(inner, root, underAnyConversion)
                   : [operand];
    }

    private static string VisitCall(MethodCallExpression call, Scope root)
    {
        if (call.Object is not null && root.Spelling.Methods.TryGetValue(call.Method, out var render))
            return render(Visit(call.Object, root), [.. call.Arguments.Select(argument => Argument(argument, root))]);

        throw NotSupported(call);
    }

    // An argument that reads no parameter at all is a value the spelling may fold, as EF Core
    // folds a substring's start: substring("Code", 2), not substring("Code", (1 + 1)).
    private static SpelledArgument Argument(System.Linq.Expressions.Expression argument, Scope root)
    {
        var sql = Visit(argument, root);
        return new ParameterFinder(parameter: null).Search(argument)
            ? new SpelledArgument(sql, IsValue: false, Value: null)
            : new SpelledArgument(sql, IsValue: true, Evaluate(argument));
    }

    private static bool TryGetPath(MemberExpression member, Scope root, out string path)
    {
        path = PathTo(member, out var current);
        if (!ReferenceEquals(current, root.Parameter))
            return false;

        // A member of a scalar type (CreatedAt.Year, RevokedAt.Value outside the table above) is no
        // property the model maps: it passed as the path {CreatedAt.Year} and failed at `migrations
        // add` with "Could not resolve property path". Refuse it here, at the declaration.
        for (System.Linq.Expressions.Expression? node = member; node is MemberExpression m; node = m.Expression)
            if (m.Expression is { } owner && IsScalar(owner.Type))
                throw new NotSupportedException(SchemaKitStrings.MemberOfScalarNotTranslated(member, m.Member.Name, owner.Type));

        return true;
    }

    // The names of a member chain, from what it starts at. Value of a Nullable<T> is C#'s way to
    // the value and no property of the model (NullableMembers: it is the column itself), so it is
    // no segment. Left in, x.Nick.Value.Value over a Tag? Nick was the path Nick.Value.Value,
    // which nothing resolves, where the converter stores exactly Tag.Value (#261); and
    // x.Spot.Value.City over a Spot? mapped as a complex property was refused, or, where the
    // struct has a member of its own that is named Value, was that member's City (#270).
    private static string PathTo(MemberExpression member, out System.Linq.Expressions.Expression? start)
    {
        var segments = new Stack<string>();

        System.Linq.Expressions.Expression? current = member;
        while (current is MemberExpression m)
        {
            if (!Conversions.IsValueOfNullable(m))
                segments.Push(m.Member.Name);
            current = m.Expression;
        }

        // ((Stay)x).GuestId and (x as Stay)!.GuestId: a property of a derived type, named by the
        // type's full name in parentheses ahead of the names (#85). EF Core's query writes the two alike.
        if (current is not null && Conversions.DerivedStep(current, out var parameter) is { } derived)
        {
            start = parameter;
            return $"({Resolution.Internal.DerivedType.NameOf(derived)})." + string.Join(".", segments);
        }

        start = current;
        return string.Join(".", segments);
    }

    private static bool IsScalar(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type.IsArray || type == typeof(string) || type == typeof(decimal)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly) || type == typeof(TimeOnly)
            || type == typeof(TimeSpan) || type == typeof(Guid);
    }

    // NULL is the same everywhere; every other value is the spelling's to write, of the types
    // it says it writes. A DateTime, Guid or enum is IFormattable too, and came out as bare text
    // that is not SQL.
    //
    // Inside an expression a value is written by the mapping of its type, as the query writes it,
    // where that is another literal than the spelling's (R6): coalesce("Price", 5) and
    // COALESCE("Price", 5.0) are two expressions to PostgreSQL, whose numeric 5 and 5.0 are two
    // constants. The spelling is asked first, and refuses what it has no literal for.
    private static string Literal(object? value, Scope root)
    {
        var spelled = Spelled(value, root);
        return value is null || root.AsText ? spelled : root.Facts.LiteralOf(value) ?? spelled;
    }

    private static string Spelled(object? value, Scope root) => value switch
    {
        null => "NULL",
        _ when root.Spelling.LiteralTypes.Contains(value.GetType()) => root.Spelling.Literal(value),
        _ => throw new NotSupportedException(SchemaKitStrings.LiteralNotTranslated(value.GetType()))
    };

    // A value is a constant by the time a declaration holds its lambda (UnboundLambda), and is not compiled.
    private static object? Evaluate(System.Linq.Expressions.Expression node)
        => node is ConstantExpression constant ? constant.Value : System.Linq.Expressions.Expression.Lambda(node).Compile().DynamicInvoke();

    // Whether a node reads the entity. SQL written by hand does, whatever it names: it is no
    // value, and must never be evaluated as one.
    private static bool DependsOnParameter(System.Linq.Expressions.Expression node, Scope root)
    {
        var finder = new ParameterFinder(root.Parameter);
        finder.Visit(node);
        return finder.Found;
    }

    private static NotSupportedException NotSupported(System.Linq.Expressions.Expression node) => new(SchemaKitStrings.ExpressionNotTranslated(node));

    // Finds the given parameter, or with none given, any parameter; and SQL written by hand,
    // which reads the entity's table like one.
    private sealed class ParameterFinder(ParameterExpression? parameter) : ExpressionVisitor
    {
        public bool Found { get; private set; }

        public bool Search(System.Linq.Expressions.Expression node)
        {
            Visit(node);
            return Found;
        }

        protected override System.Linq.Expressions.Expression VisitParameter(ParameterExpression node)
        {
            if (parameter is null || ReferenceEquals(node, parameter))
                Found = true;
            return base.VisitParameter(node);
        }

        protected override System.Linq.Expressions.Expression VisitMethodCall(MethodCallExpression node)
        {
            if (RawSql.Is(node))
                Found = true;
            return base.VisitMethodCall(node);
        }
    }
}
