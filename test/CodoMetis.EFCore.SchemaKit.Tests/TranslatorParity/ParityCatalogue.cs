using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using ConversionRules = CodoMetis.EFCore.SchemaKit.Translation.Internal.Conversions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// Builds the sweep's catalogue: every construct <see cref="LambdaTranslator"/> accepts, read
/// from its own tables, applied to every operand shape <see cref="ParityRow"/> has, plus the
/// constructs EF Core translates that the translator does not claim, which must be refused at the
/// declaration. Rows are C# source text; the compiler drops the ones that are not C#
/// (<c>x.Bool &lt; true</c>) and the rest are compiled into the exact trees a consumer's lambda has.
/// </summary>
internal static class ParityCatalogue
{
    /// <summary>
    /// Whether members of the JSON document (<see cref="ParityRow.Doc" />) are operands. On since
    /// the PostgreSQL package's dialect writes a member (issue 208); the switch stays for a
    /// provider whose dialect does not.
    /// </summary>
    public static readonly bool JsonMembers = true;

    private sealed record Operand(string Path, Type Type, bool Nullable, string Shape);

    private sealed record Value(string Text, Type Type, bool Nullable, string Captures, IReadOnlySet<string> Constructs, bool Identity);

    // C# spellings of the translator's operators. A new operator in its tables fails here, loudly,
    // until it has a spelling, rather than going unswept.
    private static readonly Dictionary<ExpressionType, string> CSharpOperators = new()
    {
        [ExpressionType.Equal]              = "==",
        [ExpressionType.NotEqual]           = "!=",
        [ExpressionType.LessThan]           = "<",
        [ExpressionType.LessThanOrEqual]    = "<=",
        [ExpressionType.GreaterThan]        = ">",
        [ExpressionType.GreaterThanOrEqual] = ">=",
        [ExpressionType.AndAlso]            = "&&",
        [ExpressionType.OrElse]             = "||",
        [ExpressionType.Not]                = "!",
        [ExpressionType.Add]                = "+",
        [ExpressionType.Coalesce]           = "??",
    };

    // A sample of each type, in C#. Every literal type the translator accepts needs one; Guid and
    // DateTime are here so the sweep shows they are refused at the declaration. The string has a
    // brace and a quote, which 5.x escaped in a template and the resolver leaves as it is.
    private static readonly Dictionary<Type, string> Samples = new()
    {
        [typeof(string)]   = "\"{it's}\"",
        [typeof(bool)]     = "true",
        [typeof(char)]     = "'A'",
        [typeof(int)]      = "5",
        [typeof(long)]     = "5L",
        [typeof(short)]    = "(short)5",
        [typeof(byte)]     = "(byte)5",
        [typeof(sbyte)]    = "(sbyte)5",
        [typeof(uint)]     = "5u",
        [typeof(ulong)]    = "5ul",
        [typeof(ushort)]   = "(ushort)5",
        [typeof(decimal)]  = "5.5m",
        [typeof(double)]   = "5.5",
        [typeof(float)]    = "5.5f",
        [typeof(Guid)]     = "new Guid(\"00000000-0000-0000-0000-000000000005\")",
        [typeof(DateTime)] = "new DateTime(2026, 1, 1)",
        [typeof(ParityState)] = "ParityState.Closed",
    };

    // Constructs EF Core translates that the translator does not claim. Each must be refused at the
    // declaration, or render as EF renders it; failing only at `migrations add` is the bug.
    private static readonly (string Name, Func<Type, bool> AppliesTo, string Template, Func<Type, Type> Result)[] NearMisses =
    [
        ("HasValue",           IsNullableValue,                     "{0}.HasValue",               _ => typeof(bool)),
        ("Value",              IsNullableValue,                     "{0}.Value",                  Underlying),
        ("GetValueOrDefault",  IsNullableValue,                     "{0}.GetValueOrDefault()",    Underlying),
        ("StartsWith",         t => t == typeof(string),            "{0}.StartsWith(\"a\")",      _ => typeof(bool)),
        ("EndsWith",           t => t == typeof(string),            "{0}.EndsWith(\"a\")",        _ => typeof(bool)),
        ("Contains",           t => t == typeof(string),            "{0}.Contains(\"a\")",        _ => typeof(bool)),
        ("IndexOf",            t => t == typeof(string),            "{0}.IndexOf(\"a\")",         _ => typeof(int)),
        ("PadLeft",            t => t == typeof(string),            "{0}.PadLeft(4)",             _ => typeof(string)),
        ("Trim(char)",         t => t == typeof(string),            "{0}.Trim('x')",              _ => typeof(string)),
        ("Replace(char,char)", t => t == typeof(string),            "{0}.Replace('a', 'b')",      _ => typeof(string)),
        ("ToLowerInvariant",   t => t == typeof(string),            "{0}.ToLowerInvariant()",     _ => typeof(string)),
        ("IsNullOrEmpty",      t => t == typeof(string),            "string.IsNullOrEmpty({0})",  _ => typeof(bool)),
        ("ToString",           t => t != typeof(string),            "{0}.ToString()",             _ => typeof(string)),
        ("arithmetic",         IsNumeric,                           "{0} + 1",                    Promoted),
        ("negation",           IsNumeric,                           "-{0}",                       Promoted),
        ("Math.Abs",           t => t == typeof(int) || t == typeof(decimal), "Math.Abs({0})",    Underlying),
        ("conditional",        t => t == typeof(bool),              "({0} ? \"y\" : \"n\")",      _ => typeof(string)),
        ("DateTime.Year",      t => t == typeof(DateTime),          "{0}.Year",                   _ => typeof(int)),
    ];

    public static IReadOnlyList<ParityCase> Build()
    {
        var operands = Operands().ToList();
        var cases    = new List<ParityCase>();

        // Every value construct over every operand it applies to, as an expression index.
        var values = operands.SelectMany(operand => Values(operand, operands)).ToList();
        foreach (var value in values)
            cases.Add(new ParityCase(ParityKind.Expression, "x => " + value.Text, value.Captures, value.Constructs));

        // Every literal type the translator inlines, as a captured value in a concatenation, and a
        // captured null, which C# concatenates as an empty string.
        foreach (var type in Shipped.Spelling.LiteralTypes)
            cases.Add(new ParityCase(ParityKind.Expression, "x => x.Str + c", $"{Name(type)} c = {Sample(type)};",
                                     Set($"literal:{type.Name}", $"operator:{ExpressionType.Add}")));
        cases.Add(new ParityCase(ParityKind.Expression, "x => x.Str + c", "string? c = null;", Set($"operator:{ExpressionType.Add}")));

        // Every comparison over every operand, against each kind of right-hand side.
        var atoms = new List<ParityCase>();
        foreach (var value in values)
            atoms.AddRange(Comparisons(value, operands));
        cases.AddRange(atoms);

        // Every conversion the translator leaves out of a template, as the compiler writes it for a
        // comparison of two types and as a cast, which is the same node.
        atoms.AddRange(Conversions(operands));

        // Negation over each comparison with a constant, which is where null compensation moves.
        foreach (var atom in atoms.Where(a => a.Captures.Length == 0 && !a.Lambda.Contains(" null")))
            cases.Add(Negate(atom));

        // Boolean operands and boolean constructs as predicates on their own.
        foreach (var value in values.Where(v => v.Type == typeof(bool)))
        {
            cases.Add(new ParityCase(ParityKind.Filter, "x => " + value.Text, value.Captures, value.Constructs));
            cases.Add(new ParityCase(ParityKind.Filter, $"x => !{Parenthesize(value.Text)}", value.Captures,
                                     Union(value.Constructs, Set($"operator:{ExpressionType.Not}"))));
        }

        // Boolean structure over a few atoms with and without nullable operands.
        string[] logicalAtoms =
        [
            "x.Int == 5", "x.NInt == 5", "x.NStr != \"a\"", "x.Bool", "x.NBool == true", .. JsonMembers ? ["x.Doc.NInt > 5"] : Array.Empty<string>(),
            "x.Str.Trim() == \"a\"",
        ];

        foreach (var left in logicalAtoms)
        foreach (var right in logicalAtoms.Where(r => r != left))
        foreach (var op in LambdaTranslator.LogicalOperators.Where(o => o != ExpressionType.Not))
        {
            var lambda = $"{left} {CSharp(op)} {right}";
            cases.Add(new ParityCase(ParityKind.Filter, "x => " + lambda, "", Set($"operator:{op}")));
            cases.Add(new ParityCase(ParityKind.Filter, $"x => !({lambda})", "", Set($"operator:{op}", $"operator:{ExpressionType.Not}")));
        }

        return cases.DistinctBy(c => c.Id).ToList();
    }

    /// <summary>Every construct the translator's tables accept, by the key the cases record.</summary>
    public static IEnumerable<string> AcceptedConstructs()
        => Shipped.Spelling.Methods.Keys.Select(MethodKey)
                                    .Concat(Shipped.ValueMembers.Select(k => MemberKey(k.DeclaringType, k.Name)))
                                    .Concat(LambdaTranslator.ValueOperators.Select(o => $"operator:{o}"))
                                    .Concat(LambdaTranslator.ComparisonOperators.Keys.Select(o => $"operator:{o}"))
                                    .Concat(LambdaTranslator.LogicalOperators.Select(o => $"operator:{o}"))
                                    .Concat(Shipped.Spelling.LiteralTypes.Select(t => $"literal:{t.Name}"))
                                    .Concat(ConversionRules.SilentConversions.Select(c => ConversionKey(c.From, c.To)));

    /// <summary>
    /// The conversions of <see cref="Conversions.SilentConversions" /> in a row's tree, of what
    /// it reads from the entity. Read from the tree the compiler built, not from the row's text:
    /// which conversion a comparison carries is the compiler's rule, and most rows that have one
    /// were not written for it (<c>x.Short == (short)5</c> compares two ints).
    /// </summary>
    public static IReadOnlySet<string> ConversionsIn(LambdaExpression lambda)
    {
        var finder = new ConversionFinder();
        finder.Visit(lambda.Body);
        return finder.Found;
    }

    private sealed class ConversionFinder : ExpressionVisitor
    {
        public HashSet<string> Found { get; } = [];

        private bool _parameter;

        protected override Expression VisitParameter(ParameterExpression node)
        {
            _parameter = true;
            return node;
        }

        protected override Expression VisitUnary(UnaryExpression node)
        {
            var outer = _parameter;
            _parameter = false;
            base.VisitUnary(node);

            var (from, to) = (Underlying(node.Operand.Type), Underlying(node.Type));
            if (node.NodeType == ExpressionType.Convert && _parameter && ConversionRules.SilentConversions.Contains((from, to)))
                Found.Add(ConversionKey(from, to));

            _parameter |= outer;
            return node;
        }
    }

    // ── Operands ──

    private static IEnumerable<Operand> Operands()
    {
        var nullability = new NullabilityInfoContext();

        // A column stored through a converter is an operand of the catalogue at depth two, whose
        // rows are chosen for it: a flag stored as a letter is no boolean to stand beside one.
        string[] elsewhere = [nameof(ParityRow.Id), nameof(ParityRow.Flag), nameof(ParityRow.NFlag), nameof(ParityRow.Cents), nameof(ParityRow.NULong)];
        foreach (var property in typeof(ParityRow).GetProperties().Where(p => IsScalar(p.PropertyType) && !elsewhere.Contains(p.Name)))
            yield return new Operand($"x.{property.Name}", property.PropertyType, IsNullable(property), IsNullable(property) ? "nullable" : "column");

        if (JsonMembers)
        {
            foreach (var property in typeof(ParityDoc).GetProperties().Where(p => p.Name is not (nameof(ParityDoc.Flag) or nameof(ParityDoc.NFlag))))
                yield return new Operand($"x.Doc.{property.Name}", property.PropertyType, IsNullable(property), IsNullable(property) ? "json nullable" : "json");
        }

        yield return new Operand("x.Email.Value", typeof(string), false, "converter");

        // Null when the struct is, whatever the member's own type says.
        yield return new Operand("x.Place!.Value.City", typeof(string), true, "nullable struct");

        bool IsNullable(PropertyInfo property)
            => nullability.Create(property).ReadState != NullabilityState.NotNull;
    }

    // The value constructs over one operand: the operand itself, every table entry that applies to
    // its type, and the near misses. Str2 and NStr2 exist as right-hand sides only.
    private static IEnumerable<Value> Values(Operand operand, IReadOnlyList<Operand> operands)
    {
        var identity = new Value(operand.Path, operand.Type, operand.Nullable, "", Set($"shape:{operand.Shape}"), Identity: true);
        yield return identity;

        if (operand.Path.EndsWith('2'))
            yield break;

        foreach (var (method, _) in Shipped.Spelling.Methods)
        {
            if (method.DeclaringType != operand.Type)
                continue;

            var arguments = method.GetParameters().Select((p, i) => ArgumentSample(p.ParameterType, i)).ToList();
            yield return Call(arguments, "");

            // A captured argument is inlined as a literal; a computed start becomes (start + 1).
            if (method.GetParameters().FirstOrDefault()?.ParameterType == typeof(int))
                yield return Call(["c", .. arguments.Skip(1)], "int c = 1;");

            Value Call(IEnumerable<string> args, string captures)
                => new($"{operand.Path}.{method.Name}({string.Join(", ", args)})", method.ReturnType, operand.Nullable, captures,
                       Set($"shape:{operand.Shape}", MethodKey(method)), Identity: false);
        }

        foreach (var (declaringType, name) in Shipped.ValueMembers)
        {
            var closed = declaringType.IsGenericTypeDefinition && operand.Type.IsConstructedGenericType
                      && operand.Type.GetGenericTypeDefinition() == declaringType
                             ? operand.Type
                             : declaringType;
            if (closed != operand.Type)
                continue;

            var member = closed.GetProperty(name)!;
            yield return new Value($"{operand.Path}.{name}", member.PropertyType, operand.Nullable && !IsNullableValue(operand.Type), "",
                                   Set($"shape:{operand.Shape}", MemberKey(declaringType, name)), Identity: false);
        }

        foreach (var op in LambdaTranslator.ValueOperators)
        {
            switch (op)
            {
                case ExpressionType.Add when operand.Type == typeof(string):
                    (string Text, bool Nullable)[] concatenations =
                    [
                        ($"{operand.Path} + \"x\"", operand.Nullable),
                        ($"\"x\" + {operand.Path}", operand.Nullable),
                        ($"{operand.Path} + x.Str2", operand.Nullable),
                        ($"{operand.Path} + x.NStr2", true),
                        ($"{operand.Path} + x.Int", operand.Nullable),
                        ($"{operand.Path} + x.NInt", true),
                        ($"{operand.Path} + x.Chr", operand.Nullable),
                    ];

                    foreach (var (text, nullable) in concatenations)
                        yield return new Value(text, typeof(string), nullable, "", Set($"shape:{operand.Shape}", $"operator:{op}"), Identity: false);

                    // A concatenation inside a concatenation, on the right, where C# has none
                    // unless it is written, and on both sides (#519). A query joins the operands
                    // from left to right whatever the grouping. Not over the member of a
                    // converted value object, which EF Core has no query for: the rows above
                    // hold that the member is the column.
                    if (operand.Shape == "converter")
                        break;

                    foreach (var text in new[] { $"{operand.Path} + (x.Str2 + x.NStr2)", $"({operand.Path} + x.Str2) + (x.NStr2 + \"x\")" })
                        yield return new Value(text, typeof(string), true, "", Set($"shape:{operand.Shape}", $"operator:{op}", InsideItself(op)), Identity: false);

                    break;

                case ExpressionType.Coalesce when operand.Nullable:
                    var underlying = Nullable.GetUnderlyingType(operand.Type) ?? operand.Type;
                    yield return new Value($"({operand.Path} ?? {Sample(underlying)})", underlying, false, "",
                                           Set($"shape:{operand.Shape}", $"operator:{op}"), Identity: false);
                    if (underlying == typeof(string))
                        yield return new Value($"({operand.Path} ?? x.NStr2)", typeof(string), true, "",
                                               Set($"shape:{operand.Shape}", $"operator:{op}"), Identity: false);

                    // A ?? inside a ??: on the right, which is how C# reads a ?? b ?? c, on the
                    // left, and on both sides (#519). A query has one COALESCE for each. The
                    // operands are the other columns of the type that can be null.
                    var others = operands.Where(o => o.Nullable && (Nullable.GetUnderlyingType(o.Type) ?? o.Type) == underlying && o.Path != operand.Path)
                                         .Select(o => o.Path)
                                         .ToList();

                    if (others.Count >= 1)
                    {
                        yield return Chain($"({operand.Path} ?? {others[0]} ?? {Sample(underlying)})", nullable: false);
                        yield return Chain($"(({operand.Path} ?? {others[0]}) ?? {Sample(underlying)})", nullable: false);
                    }

                    if (others.Count >= 2)
                    {
                        yield return Chain($"({operand.Path} ?? {others[0]} ?? {others[1]})", nullable: true);
                        yield return Chain($"(({operand.Path} ?? {others[0]}) ?? ({others[1]} ?? {Sample(underlying)}))", nullable: false);
                    }

                    break;

                    Value Chain(string text, bool nullable)
                        => new(text, underlying, nullable, "", Set($"shape:{operand.Shape}", $"operator:{op}", InsideItself(op)), Identity: false);
            }
        }

        foreach (var (name, _, template, result) in NearMisses.Where(n => n.AppliesTo(operand.Type)))
            yield return new Value(string.Format(CultureInfo.InvariantCulture, template, operand.Path), result(operand.Type), false, "",
                                   Set($"shape:{operand.Shape}", $"near-miss:{name}"), Identity: false);
    }

    // ── Comparisons ──

    private static IEnumerable<ParityCase> Comparisons(Value value, IReadOnlyList<Operand> operands)
    {
        var type = Underlying(value.Type);

        foreach (var op in LambdaTranslator.ComparisonOperators.Keys)
        {
            var constructs = Union(value.Constructs, Set($"operator:{op}"));
            var symbol     = CSharp(op);

            if (Samples.TryGetValue(type, out var sample))
            {
                yield return Case($"{value.Text} {symbol} {sample}", value.Captures);

                if (!value.Identity)
                    continue;

                yield return Case($"{sample} {symbol} {value.Text}", "");
                yield return Case($"{value.Text} {symbol} c", $"{Name(type)} c = {sample};", $"literal:{type.Name}");
            }
            else if (!value.Identity)
                continue;

            if (value.Nullable && op is ExpressionType.Equal or ExpressionType.NotEqual)
            {
                yield return Case($"{value.Text} {symbol} null", "");
                yield return Case($"{value.Text} {symbol} c", $"{Name(type)}? c = null;");
            }

            // Against another column of the same type, nullable and not.
            foreach (var other in operands.Where(o => o.Path != value.Text && !o.Path.StartsWith("x.Doc.", StringComparison.Ordinal)
                                                   && o.Shape is "column" or "nullable"
                                                   && (Nullable.GetUnderlyingType(o.Type) ?? o.Type) == type))
                yield return Case($"{value.Text} {symbol} {other.Path}", "");

            ParityCase Case(string lambda, string captures, params string[] extra)
                => new(ParityKind.Filter, "x => " + lambda, captures, Union(constructs, Set(extra)));
        }
    }

    // ── Conversions ──

    // A column of the source type against a column and a sample of the target type, and the cast
    // written out against both: the compiler widens to the wider side, so the first two carry the
    // conversion for a pair it promotes to by itself, and the cast carries it for the others
    // ((short)x.Byte, which it then promotes to int). A char is in the table for the comparison with
    // a char, which the rows above have. Against a column that is a number it is a row that has to
    // be refused: EF Core writes the comparison as the translator would, so two texts that agree
    // say nothing (#619). A number some char has is written as that char, and one no char has is
    // refused (#168); LambdaTranslatorTests holds both.
    private static IEnumerable<ParityCase> Conversions(IReadOnlyList<Operand> operands)
    {
        foreach (var (from, to) in ConversionRules.SilentConversions.Where(c => c.From != typeof(char)))
        foreach (var source in operands.Where(o => Underlying(o.Type) == from && o.Shape is "column" or "nullable"))
        foreach (var op in LambdaTranslator.ComparisonOperators.Keys)
        {
            var constructs = Set($"shape:{source.Shape}", $"operator:{op}");
            var cast       = $"({Name(to)}{(source.Nullable ? "?" : "")}){source.Path}";

            foreach (var left in new[] { source.Path, cast })
            {
                yield return new ParityCase(ParityKind.Filter, $"x => {left} {CSharp(op)} {Sample(to)}", "", constructs);

                foreach (var target in operands.Where(o => Underlying(o.Type) == to && o.Shape is "column" or "nullable"))
                    yield return new ParityCase(ParityKind.Filter, $"x => {left} {CSharp(op)} {target.Path}", "", constructs);
            }
        }

        // The integers C# compares a char with as an int; a wider number's conversion is refused itself.
        foreach (var character in operands.Where(o => Underlying(o.Type) == typeof(char)))
        foreach (var number in operands.Where(o => Underlying(o.Type) is var type && (type == typeof(int) || type == typeof(short) || type == typeof(ushort) || type == typeof(byte) || type == typeof(sbyte))))
        foreach (var op in LambdaTranslator.ComparisonOperators.Keys)
        {
            var constructs = Set($"operator:{op}", CharBesideANumber);
            yield return new ParityCase(ParityKind.Filter, $"x => {character.Path} {CSharp(op)} {number.Path}", "", constructs);
            yield return new ParityCase(ParityKind.Filter, $"x => {number.Path} {CSharp(op)} {character.Path}", "", constructs);
        }
    }

    /// <summary>The key of a row that compares a char with a number, both read from the entity.</summary>
    public const string CharBesideANumber = "char-beside-a-number";

    public static string ConversionKey(Type from, Type to) => $"conversion:{from.Name}->{to.Name}";

    /// <summary>The key of a row that has a value operator as an operand of the same operator: a <c>??</c> inside a <c>??</c>, a concatenation inside a concatenation.</summary>
    public static string InsideItself(ExpressionType op) => $"inside-itself:{op}";

    private static ParityCase Negate(ParityCase atom)
        => atom with { Lambda = $"x => !({atom.Lambda["x => ".Length..]})", Constructs = Union(atom.Constructs, Set($"operator:{ExpressionType.Not}")) };

    // ── Helpers ──

    private static string ArgumentSample(Type type, int position) => type switch
    {
        _ when type == typeof(int)    => position == 0 ? "1" : "3",
        _ when type == typeof(string) => position == 0 ? "\"-\"" : "\"\"",
        _ => throw new InvalidOperationException($"No argument sample for {type.Name}; add one so the method is swept."),
    };

    private static string Sample(Type type)
        => Samples.TryGetValue(type, out var sample)
               ? sample
               : throw new InvalidOperationException($"No sample for {type.Name}; add one so the literal type is swept.");

    private static string CSharp(ExpressionType op)
        => CSharpOperators.TryGetValue(op, out var symbol)
               ? symbol
               : throw new InvalidOperationException($"No C# spelling for ExpressionType.{op}; add one so the operator is swept.");

    private static string Name(Type type) => type.FullName!;

    private static string Parenthesize(string text) => text.Contains(' ') ? $"({text})" : text;

    public static string MethodKey(MethodInfo method)
        => $"method:{method.DeclaringType!.Name}.{method.Name}({string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name))})";

    public static string MemberKey(Type declaringType, string name) => $"member:{declaringType.Name}.{name}";

    private static bool IsScalar(Type type)
        => (Nullable.GetUnderlyingType(type) ?? type) is var t && (t.IsPrimitive || t == typeof(string) || t == typeof(decimal)
                                                                   || t == typeof(Guid) || t == typeof(DateTime) || t.IsEnum);

    private static bool IsNullableValue(Type type) => Nullable.GetUnderlyingType(type) is not null;

    private static Type Underlying(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    // C# arithmetic on a short or byte is int arithmetic.
    private static Type Promoted(Type type)
        => Underlying(type) is var t && (t == typeof(short) || t == typeof(byte)) ? typeof(int) : t;

    private static bool IsNumeric(Type type)
        => Underlying(type) is var t
        && (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(decimal) || t == typeof(double));

    private static IReadOnlySet<string> Set(params string[] items) => new HashSet<string>(items);

    private static IReadOnlySet<string> Union(IReadOnlySet<string> left, IReadOnlySet<string> right) => new HashSet<string>(left.Concat(right));
}
