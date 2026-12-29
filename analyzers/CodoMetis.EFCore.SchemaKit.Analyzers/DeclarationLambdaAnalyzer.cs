using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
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
/// <c>DeclarationLambdaAttribute</c>, in any namespace (#426), whose one constructor argument is a
/// string: the <c>SqlSpelling.Provider</c> of the spelling the lambda is translated with. Each
/// package defines that attribute internally, a package outside this repository in a namespace of
/// its own, so nothing is added to the public surface. The rules mirror
/// <c>Conversions</c> and the translator's <c>ConversionCheck</c> over <see cref="IOperation" />,
/// and the kernel's tests hold them to the translator over every row of the parity sweep. A
/// marker may also state a role, the named argument <c>Role</c>: what the parameter takes beyond
/// what the translator takes, whose rules are <see cref="RoleRules" /> (#409).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DeclarationLambdaAnalyzer : DiagnosticAnalyzer
{
    private const string MarkerName = "DeclarationLambdaAttribute";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Descriptors.Conversion, Descriptors.CodeOfAChar, Descriptors.TwoKinds, Descriptors.TextBesideAnotherType, Descriptors.CastToAnInterface, Descriptors.CastToObjectInAConcatenation, Descriptors.OwnOperator, Descriptors.EnumConversion, Descriptors.EnumValue, Descriptors.EnumCompared,
         Descriptors.Method, Descriptors.Operator, Descriptors.ScalarMember, Descriptors.RawText, Descriptors.CharCode, Descriptors.Literal, Descriptors.Condition, Descriptors.NullInput, Descriptors.Text, Descriptors.NotTranslated, Descriptors.KeyReadsNothing,
         Descriptors.PathAlone, Descriptors.FilterOr, Descriptors.FilterComputed, Descriptors.FilterTwoProperties, Descriptors.FilterValueFirst];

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
        if (argument.Parameter is not { } parameter || Marker(parameter) is not { } marker)
            return;

        // The spelling the marker names; the rules that read a spelling's tables pass over a
        // lambda whose spelling the analyzer has no table of.
        var spelling = Spelling.Of(marker.ConstructorArguments[0].Value as string);

        // What the parameter takes beyond what the translator takes, if the marker says (#409).
        var role = RoleRules.Of(marker);

        // A condition's parameter is declared over Func<TEntity, bool>, a key's over a type
        // parameter: pg.Key(x => x.Flag) is a key, not a condition.
        var condition = parameter.OriginalDefinition.Type is INamedTypeSymbol { Name: "Expression", TypeArguments.Length: 1 } expression
                        && expression.TypeArguments[0] is INamedTypeSymbol { TypeArguments.Length: 2 } function
                        && function.TypeArguments[1].SpecialType == SpecialType.System_Boolean;

        foreach (var lambda in Lambdas(argument.Value))
        {
            if (lambda.Symbol.Parameters.Length != 1)
                continue;

            var body = lambda.Body.Operations.OfType<IReturnOperation>().FirstOrDefault()?.ReturnedValue;
            if (body is null)
                continue;

            var isReported = false;
            var check = new Check(lambda.Symbol.Parameters[0], spelling, context.Compilation, Report);
            if (condition)
            {
                check.Condition(body);
                check.Texts(body);
            }

            check.Visit(body);

            // A lambda that is more than one property is said once: where the parameter takes a
            // property alone, that is what to say of it.
            if (!RoleRules.Check(role, lambda.Symbol.Parameters[0], body, context.ReportDiagnostic))
            {
                // Said only where nothing else is, as the translator asks it last (#763).
                if (!isReported)
                    check.Casts(body);

                check.Translated(body, condition);

                // A key that is a value alone is written as a literal too (#752); under a role that takes
                // a property, it is refused above for being none.
                if (!condition)
                    check.Literal(body);

                // Said only where nothing else is: a lambda with a method outside the tables is refused for that,
                // and what is left of it is read once that is gone (#755).
                if (!condition && !isReported)
                    check.KeyReadsTheRow(body);
            }

            void Report(Diagnostic diagnostic)
            {
                isReported = true;
                context.ReportDiagnostic(diagnostic);
            }
        }
    }

    // The marker is taken by its name from any namespace (#426, decided 2026-12-21), so a package
    // outside this repository marks its lambdas with an attribute of its own. Only the shape the
    // shipped packages' markers have is one: a single constructor argument, a string, which names
    // the spelling. An attribute of the name in any other shape, without an argument, with an
    // argument that is no string, with more than one, is no marker, and the lambda is passed over
    // as one nobody declared: whatever it says is not known here. What the parameter takes beyond
    // that is a named argument, Role, which leaves the constructor's shape as it is (#409): a
    // marker without it, a third party's of #426's shape among them, means what it meant. The
    // value of a string constant is never asked of an array, which throws.
    private static AttributeData? Marker(IParameterSymbol parameter)
    {
        foreach (var attribute in parameter.GetAttributes())
            if (attribute.AttributeClass is { Name: MarkerName }
                && attribute.ConstructorArguments.Length == 1
                && attribute.ConstructorArguments[0] is { Kind: TypedConstantKind.Primitive, Type.SpecialType: SpecialType.System_String })
                return attribute;

        return null;
    }

    // A lambda, or each lambda of a list written in place: `include: [x => x.A, x => x.B]`.
    private static IEnumerable<IAnonymousFunctionOperation> Lambdas(IOperation value) => value switch
    {
        IAnonymousFunctionOperation lambda                       => [lambda],
        IConversionOperation conversion                          => Lambdas(conversion.Operand),
        IConditionalOperation { WhenFalse: { } otherwise } either => Lambdas(either.WhenTrue).Concat(Lambdas(otherwise)),
        ISwitchExpressionOperation choice                        => choice.Arms.SelectMany(arm => Lambdas(arm.Value)),
        IDelegateCreationOperation { Target: var target }        => Lambdas(target),
        ICollectionExpressionOperation collection                => collection.Elements.SelectMany(Lambdas),
        IArrayCreationOperation { Initializer: { } initializer } => initializer.ElementValues.SelectMany(Lambdas),
        _                                                        => [],
    };

    /// <summary>The translator's check of the conversions in a lambda, over the operations the compiler made of it.</summary>
    private sealed class Check(IParameterSymbol entity, Spelling? spelling, Compilation compilation, System.Action<Diagnostic> report)
    {
        public void Translated(IOperation body, bool condition)
        {
            var translated = new Translated(entity, spelling, Reads, _refused.Contains,
                (node, where) => report(Diagnostic.Create(Descriptors.NotTranslated, node.Syntax.GetLocation(), node.Syntax.ToString(), where ? Descriptors.WhereAConditionStands : Descriptors.WhereAValueStands)));
            if (condition)
                translated.Condition(body);
            else
                translated.Value(body);
        }

        public void KeyReadsTheRow(IOperation body)
        {
            // One that names no entity is a value on purpose, x => 1 under a unique index with a condition.
            if (Reads(body) && !ReadsTheRow(body))
                report(Diagnostic.Create(Descriptors.KeyReadsNothing, body.Syntax.GetLocation(), body.Syntax.ToString()));
        }

        // The translator's ReadsTheRow (#662), for what the code decides. A variable in front of a ??
        // may hold a null, and what is behind it is then the key.
        private bool ReadsTheRow(IOperation node)
        {
            node = Operations.Peel(node).Core;
            return Reads(node) && node switch
            {
                IParameterReferenceOperation => true,
                IInvocationOperation call when Operations.IsRaw(call) => true,
                ICoalesceOperation coalesce => ReadsTheRow(coalesce.Value) || (!Reads(coalesce.Value) && ValueRules.Of(coalesce.Value).CanBeNull && ReadsTheRow(coalesce.WhenNull)),
                _ => node.ChildOperations.Any(child => ReadsTheRow(child is IArgumentOperation argument ? argument.Value : child)),
            };
        }

        public void Visit(IOperation? node)
        {
            if (node is null || !Reads(node = Operations.AsCompiled(node)))
                return;

            if (node is IInvocationOperation raw && Operations.IsRaw(raw))
            {
                RawText(raw);
                return;
            }

            Shape(node);

            switch (node)
            {
                case IBinaryOperation comparison when Operations.IsComparison(comparison.OperatorKind):
                    // An enum compared with a value is written by the property's mapping, which
                    // knows how the enum is stored. Only a conversion that keeps its value is taken.
                    if (ValueComparison(comparison) is var (side, value) && TypeRules.IsEnum(Operations.Unconverted(side).Type))
                    {
                        KeepsEnum(side);

                        if (ValueRules.Constant(value) is { } number
                            && TypeRules.Underlying(Operations.Unconverted(side).Type!) is INamedTypeSymbol { EnumUnderlyingType: { } underlying } enumType
                            && !TypeRules.EnumHolds(underlying, number))
                            report(Diagnostic.Create(Descriptors.EnumValue, comparison.Syntax.GetLocation(), enumType.Name, number, underlying.Name));

                        Visit(ReferenceEquals(side, comparison.LeftOperand) ? comparison.RightOperand : comparison.LeftOperand);
                        return;
                    }

                    // A null test is IS NULL however the enum is stored (#605), and a comparison with
                    // what can be null may be one. What is under the conversions is asked by itself.
                    if (comparison.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals && NullTested(comparison) is { } tested && TypeRules.IsEnum(Operations.Unconverted(tested).Type))
                    {
                        KeepsEnum(tested);
                        Visit(Operations.Unconverted(tested));
                        return;
                    }

                    RefuseEnum(comparison.LeftOperand);
                    RefuseEnum(comparison.RightOperand);
                    CharCode(comparison.LeftOperand, comparison.RightOperand);
                    CharCode(comparison.RightOperand, comparison.LeftOperand);
                    CharBesideANumber(comparison.LeftOperand, comparison.RightOperand);
                    CharBesideANumber(comparison.RightOperand, comparison.LeftOperand);
                    OwnOperator(comparison);
                    TwoKinds(comparison.LeftOperand, comparison.RightOperand);
                    if (comparison.OperatorMethod is null)
                        TextBesideAnotherType(comparison.LeftOperand, comparison.RightOperand);
                    MadeAnother(comparison.LeftOperand, comparison.RightOperand);
                    MadeAnother(comparison.RightOperand, comparison.LeftOperand);
                    break;

                // The code of a char anywhere but in a comparison, which is asked above, in a ?? that is
                // a number, below, and around the whole lambda, where it is no part of anything.
                case IConversionOperation { Operand.Type: { } character, Type: { } number } code when TypeRules.IsCharacter(character) && TypeRules.IsNumber(number)
                                                                                                      && TypeRules.IsSilentConversion(character, number, compilation) && !IsAskedAbove(code) && !IsByHand(code.Operand):
                    Report(Descriptors.CodeOfAChar, code);
                    break;

                // ((Stay)x).GuestId and (x as Stay)!.GuestId: a step of a path to a property of a
                // derived type that shares the table, which the translator takes (#85).
                case IConversionOperation conversion when conversion.Operand.Type is { } from && conversion.Type is { } to
                                                          && !TypeRules.IsTypeParameter(from) && !TypeRules.IsTypeParameter(to)
                                                          && !TypeRules.IsSilentConversion(from, to, compilation)
                                                          && !Operations.IsDerivedStep(conversion, entity):
                    Report(Descriptors.Conversion, conversion, from, to);
                    break;

                case ICoalesceOperation { Type: { } result } coalesce:
                    // The code of a char, which no database makes a number of beside one, on either
                    // side and under a cast to the number too.
                    var characters = new[] { coalesce.Value, coalesce.WhenNull }
                        .Where(operand => TypeRules.IsNumber(result) && ReadsAChar(operand)).ToList();
                    foreach (var operand in characters)
                        Report(Descriptors.CodeOfAChar, operand);

                    if (characters.Count == 0)
                    {
                        TwoKinds(coalesce.Value, coalesce.WhenNull);
                        TextBesideAnotherType(coalesce.Value, coalesce.WhenNull);
                    }

                    // `x.Score ?? x.Price` converts its left side without a conversion of its own in
                    // the operations: the compiler keeps it on the coalesce. Of a value C# does it,
                    // unless it is a method's to do, as a decimal's, which the tree then holds.
                    if (characters.Count == 0 && coalesce.Value.Type is { } left && !coalesce.ValueConversion.IsIdentity
                        && (Reads(coalesce.Value) || coalesce.ValueConversion.IsUserDefined || TypeRules.Underlying(result).SpecialType == SpecialType.System_Decimal)
                        && !TypeRules.IsKeptByCoalesce(left, result, compilation))
                        Report(Descriptors.Conversion, coalesce.Value, TypeRules.Underlying(left), result);

                    if (IsNotFiniteBesideAnInteger(coalesce))
                        report(Diagnostic.Create(Descriptors.Literal, coalesce.WhenNull.Syntax.GetLocation(), TypeRules.Underlying(result).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                                 " beside an integer where it is NaN or an infinity"));
                    break;
            }

            foreach (var child in node.ChildOperations)
                Visit(child);
        }

        // The shape of what reads the entity, which the translator's dispatch takes or refuses: a
        // method of the spelling's table, an operator of the kernel's sets, a member of a scalar
        // the spelling or Nullable<T> has, and a value it can write a literal of.
        private void Shape(IOperation node)
        {
            switch (node)
            {
                case IInvocationOperation call when spelling is not null
                                                    && (call.Instance is null || !spelling.Methods.Contains(Spelling.Id(call.TargetMethod))):
                    report(Diagnostic.Create(Descriptors.Method, call.Syntax.GetLocation(),
                                             call.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat), spelling.Provider, spelling.Translated));
                    break;

                case IBinaryOperation binary when !Operations.IsComparison(binary.OperatorKind)
                                                  && binary.OperatorKind is not (BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr)
                                                  && !(binary.OperatorKind == BinaryOperatorKind.Add && binary.Type?.SpecialType == SpecialType.System_String):
                    report(Diagnostic.Create(Descriptors.Operator, binary.Syntax.GetLocation(), binary.OperatorKind.ToString()));
                    break;

                case IUnaryOperation unary when unary.OperatorKind != UnaryOperatorKind.Not:
                    report(Diagnostic.Create(Descriptors.Operator, unary.Syntax.GetLocation(), unary.OperatorKind.ToString()));
                    break;

                case IConditionalOperation conditional:
                    report(Diagnostic.Create(Descriptors.Operator, conditional.Syntax.GetLocation(), "?:"));
                    break;

                case IMemberReferenceOperation { Instance: { Type: { } owner } instance } member
                    when spelling is not null && Reads(instance) && TypeRules.IsScalar(owner)
                         && !(TypeRules.IsNullable(owner) ? Spelling.NullableMembers.Contains(member.Member.Name) : spelling.Members.Contains(Spelling.Id(member.Member))):
                    report(Diagnostic.Create(Descriptors.ScalarMember, member.Syntax.GetLocation(), member.Member.Name,
                                             TypeRules.Underlying(owner).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), spelling.Provider));
                    break;
            }

            if (spelling is null)
                return;

            // The translator's NullInputCheck: an input of a function of the spelling that reads
            // nothing from the entity and is null (#228). Only what the code decides: a captured
            // variable that may be null at run time is the translator's to refuse.
            if (node is IInvocationOperation { Instance: { } target } spelled && spelling.Methods.Contains(Spelling.Id(spelled.TargetMethod)))
            {
                NullInput(spelled, target, parameter: null);
                foreach (var input in spelled.Arguments)
                {
                    NullInput(spelled, input.Value, input.Parameter?.Name);
                    NullableInput(spelled, input);
                }
            }

            // A value beside what reads the entity is written as a literal, unless it is compared
            // with a property, whose mapping writes it.
            var compared = node is IBinaryOperation comparison && Operations.IsComparison(comparison.OperatorKind) ? ValueComparison(comparison)?.Value : null;
            foreach (var child in node.ChildOperations)
            {
                var value = child is IArgumentOperation argument ? argument.Value : child;
                if (node is not ICoalesceOperation fallback || !IsNotFiniteBesideAnInteger(fallback))
                    Literal(value, isCompared: ReferenceEquals(child, compared));
            }
        }

        // The translator's Literal: a value the spelling has to write, beside what reads the entity or a
        // key by itself (#752).
        public void Literal(IOperation value, bool isCompared = false)
        {
            if (spelling is null || Reads(value) || IsNull(value))
                return;

            // A database whose numbers are finite has no literal of another, also where the
            // number is compared with a property.
            if (ValueRules.Constants(value).ToList() is var numbers && numbers.TrueForAll(one => one is not null && HasNoLiteral(one, value)))
            {
                var number = numbers[0];
                report(Diagnostic.Create(Descriptors.Literal, value.Syntax.GetLocation(), number is double ? "double" : "float",
                                         $" for {spelling.Provider} where it is NaN or an infinity"));
                return;
            }

            // Judged as it is written, without the box around it (ValueRules): a struct in a
            // concatenation, `x.Str + c`, is the struct to the translator, which evaluates the
            // box and writes what is in it. What can hold null can be one, which every spelling
            // writes. An enum too: no spelling has a literal of one, and where it is compared
            // with a property the mapping writes it and it is passed over (#410).
            if (!isCompared && ValueRules.Of(value) is ({ } type, CanBeNull: false) && !spelling.LiteralTypes.Contains(Spelling.Id(type)))
                report(Diagnostic.Create(Descriptors.Literal, value.Syntax.GetLocation(), type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), ""));
        }

        private static bool IsNotFinite(object number)
            => number is double wide && (double.IsNaN(wide) || double.IsInfinity(wide)) || number is float narrow && (float.IsNaN(narrow) || float.IsInfinity(narrow));

        // A column of an integer type has no NaN and no infinity, and a database reads the literal as
        // that type: said once, whatever the spelling has a literal of.
        private bool IsNotFiniteBesideAnInteger(ICoalesceOperation coalesce)
            => !Reads(coalesce.WhenNull) && ValueRules.Constants(coalesce.WhenNull).All(fallback => fallback is not null && IsNotFinite(fallback)) && IntegerOf(coalesce.Value) is not null;

        // The translator's IntegerOf: the type a side has before C# made an object of it, and of a ?? that
        // is an object that of its operands, when every one is an integer (#643).
        private ITypeSymbol? IntegerOf(IOperation side)
        {
            var core = IsByHand(side) ? side : Operations.Unconverted(side);
            if (core.Type is not { } type) return null;
            if (TypeRules.IsInteger(type) || TypeRules.IsEnum(type)) return type;
            if (core is not ICoalesceOperation coalesce || TypeRules.Kind(type) is not null) return null;

            ITypeSymbol? integer = null;
            foreach (var operand in new[] { coalesce.Value, coalesce.WhenNull })
            {
                if (!Reads(operand))
                {
                    // A null is of the other operand's type, and a variable is whatever it holds.
                    if (!ValueRules.IsDecidedNull(operand) && !(ValueRules.Constant(operand) is { } constant ? TypeRules.IsWrittenAsAnInteger(constant)
                                                                                                          : ValueRules.Of(operand).Type is { } held && TypeRules.IsInteger(held)))
                        return null;
                    continue;
                }

                if (IntegerOf(operand) is not { } found) return null;
                integer ??= found;
            }

            return integer;
        }

        private void NullInput(IInvocationOperation call, IOperation input, string? parameter)
        {
            if (!Reads(input) && ValueRules.IsDecidedNull(input))
                report(Diagnostic.Create(Descriptors.NullInput, input.Syntax.GetLocation(),
                                         call.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat),
                                         parameter is null ? "the value it is called on" : $"its argument '{parameter}'", "null", Descriptors.WriteTheValue));
        }

        // The translator's RequireNeverNull (#550): what reads the entity and can be null, by what
        // the C# types say, handed to a parameter whose type can hold null, unless a null test in
        // front has settled it. Code without annotations says nothing, and the model decides.
        private void NullableInput(IInvocationOperation call, IArgumentOperation input)
        {
            if (input.Parameter is not { Type: var type } parameter || (type.IsValueType && !TypeRules.IsNullable(type)) || !Reads(input.Value)
                || Operations.Unconverted(input.Value) is IInvocationOperation raw && Operations.IsRaw(raw)
                || !Nullability.CanBeNull(input.Value, Nullability.Settled(call, entity), Reads))
                return;

            report(Diagnostic.Create(Descriptors.NullInput, input.Value.Syntax.GetLocation(),
                                     call.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat), $"its argument '{parameter.Name}'",
                                     $"'{input.Value.Syntax}', which can be null,", Descriptors.SayWhatANullIs));
        }

        // The translator's TextCheck (#518): an operand of a concatenation that is no string, no
        // integer, no Guid and no char.
        public void Texts(IOperation node)
        {
            node = Operations.AsCompiled(node);
            if (!Reads(node) || node is IInvocationOperation raw && Operations.IsRaw(raw))
                return;

            if (node is IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } concatenation)
                foreach (var operand in new[] { concatenation.LeftOperand, concatenation.RightOperand })
                {
                    // What reads the entity has the type of the property or of what is computed,
                    // under any conversion; a value is the object C# makes of it, which may be null
                    // and then has no text. A type parameter says neither.
                    var core = Reads(operand) ? Operations.Unconverted(operand) : operand;
                    List<(ITypeSymbol? Type, bool CanBeNull)> held = Reads(operand) ? [(core.Type, false)] : [.. ValueRules.Choices(operand)];
                    if (held.Exists(one => one.Type is null || one.CanBeNull || TypeRules.IsTypeParameter(one.Type) || TypeRules.IsWrittenAsCSharpWritesIt(one.Type)) || held[0].Type is not { } type)
                        continue;

                    report(Diagnostic.Create(Descriptors.Text, core.Syntax.GetLocation(), TypeRules.Underlying(type).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
                }

            foreach (var child in node.ChildOperations)
                Texts(child);
        }

        // The translator's CastCheck (#763). What is inside Sql.Unchecked is not looked into, and one around the marker is.
        public void Casts(IOperation node)
        {
            if (Operations.IsUnchecked(node) || !Reads(node) || node is IInvocationOperation raw && Operations.IsRaw(raw))
                return;
            if (!ReferenceEquals(Operations.Compiled(node), node))
            {
                Casts(Operations.Compiled(node));
                return;
            }

            switch (node)
            {
                // From one reference to another the compiler writes a conversion only where the code has one.
                case IConversionOperation { Operand.Type: { } from, Type: { } to } conversion when TypeRules.IsAnInterface(to) && IsInTheTree(conversion):
                    Report(Descriptors.CastToAnInterface, conversion, from, to);
                    return;

                case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String } concatenation:
                    foreach (var operand in new[] { concatenation.LeftOperand, concatenation.RightOperand })
                        if (Reads(operand) && ByHand(operand) is { } cast)
                            Report(Descriptors.CastToObjectInAConcatenation, cast, cast.Syntax.ToString());
                    break;
            }

            // A member or a method of the interface itself has no translation, which is another rule's to say.
            var target = node is IMemberReferenceOperation member ? member.Instance : (node as IInvocationOperation)?.Instance;
            foreach (var child in node.ChildOperations)
                Casts(ReferenceEquals(child, target) ? ReadOn(child) : child);
        }

        private static bool IsInTheTree(IConversionOperation conversion) => !conversion.IsImplicit || conversion.Conversion is { IsReference: false, IsIdentity: false };

        // A conversion to object that the compiler did not add: of a class. A value it joins is made an object by itself, and so is what is
        // declared as a type parameter, of which the translator cannot tell the two apart.
        private IConversionOperation? ByHand(IOperation operand)
        {
            while (!Operations.IsUnchecked(operand) && Operations.Compiled(operand) is IConversionOperation conversion)
            {
                if (conversion is { Type.SpecialType: SpecialType.System_Object, Operand.Type.IsReferenceType: true } && IsInTheTree(conversion) && !IsOfATypeParameter(conversion.Operand))
                    return conversion;

                operand = conversion.Operand;
            }

            return null;
        }

        private bool IsOfATypeParameter(IOperation node) => Operations.AsCompiled(node) switch
        {
            IPropertyReferenceOperation property => TypeRules.IsTypeParameter(property.Property.OriginalDefinition.Type),
            IFieldReferenceOperation field       => TypeRules.IsTypeParameter(field.Field.OriginalDefinition.Type),
            IInvocationOperation call            => TypeRules.IsTypeParameter(call.TargetMethod.OriginalDefinition.ReturnType),
            IConversionOperation { Conversion.IsIdentity: true } same => IsOfATypeParameter(same.Operand),
            ICoalesceOperation coalesce          => new[] { coalesce.Value, coalesce.WhenNull }.Where(Reads).All(IsOfATypeParameter),
            _                                    => false,
        };

        private static IOperation ReadOn(IOperation target)
            => Operations.Compiled(target) is IConversionOperation { Type: { } to } conversion && TypeRules.IsAnInterface(to) ? conversion.Operand : target;

        // VisitPredicate: where a condition stands, under &&, || and !, a ?? is no condition. What
        // else it refuses there (a method, an operator) is refused as itself, by Shape.
        public void Condition(IOperation node)
        {
            node = Operations.Unconverted(node);
            switch (node)
            {
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not:
                    Condition(not.Operand);
                    break;
                case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical:
                    Condition(logical.LeftOperand);
                    Condition(logical.RightOperand);
                    break;
                case ICoalesceOperation coalesce when Reads(coalesce):
                    report(Diagnostic.Create(Descriptors.Condition, coalesce.Syntax.GetLocation()));
                    break;
            }
        }

        // RawSql.Mark: the SQL is a value the scan can read.
        private void RawText(IInvocationOperation raw)
        {
            var argument = raw.Arguments.FirstOrDefault()?.Value;
            string? message = null;
            if (argument is not null && Reads(argument))
                message = "The SQL of Sql.Raw is read from the entity. Sql.Raw<T> takes text: a column is written into it as its property path in braces, {Name}.";
            else if (argument is not null && Folding.IsDecided(argument, out var value))
            {
                var sql = value as string;
                if (sql is null || sql.Trim().Length == 0)
                    message = "Sql.Raw holds no SQL.";
                else if (sql.IndexOf('\uFDD0') >= 0 || sql.IndexOf('\uFDD1') >= 0)
                    message = "The SQL of Sql.Raw holds U+FDD0 or U+FDD1, which are no characters and which SchemaKit keeps for itself.";
                else if (sql.IndexOf('{') >= 0 && SqlComments.HasALiteralNotRead(sql))
                    message = "The SQL of Sql.Raw holds braces and a literal that is not read: a backslash before a quote, or a dollar quote. "
                              + "A {Property} is told from text in a literal by single quotes alone. Write the literal with plain quotes, a quote in it doubled.";
                else if (sql.IndexOf('{') >= 0 && SqlComments.IsAmbiguous(sql))
                    message = "The SQL of Sql.Raw holds braces and can be read in two ways: brackets or backticks with a quote or a comment sign in them, or a comment inside another. "
                              + "By one of the two a {Property} is a column and by the other it is text. Write the name in double quotes, or take the inner comment out.";
            }

            if (message is not null)
                report(Diagnostic.Create(Descriptors.RawText, raw.Syntax.GetLocation(), message));
        }

        // The translator's CharCode: a char compared with a number, which C# compares as one.
        private void CharCode(IOperation side, IOperation other)
        {
            if (!Reads(other) && ValueRules.Constants(other).ToList() is var codes
                && codes.TrueForAll(code => code is not null && TypeRules.IsNumber(code) && IsConvertedChar(side, code) && !TypeRules.IsACharacter(code)))
                report(Diagnostic.Create(Descriptors.CharCode, other.Syntax.GetLocation(), codes[0]));
        }

        // The translator's ComparesACharWithANumber (#619), said once: where a conversion on either side
        // is refused by itself, char to long among them, the comparison is reported by that. Under
        // (int)x.Grade == x.Total every one is left out, and only the two types say it.
        private void CharBesideANumber(IOperation side, IOperation other)
        {
            if (!Reads(side) || !Reads(other) || IsConvertedOtherwise(side) || IsConvertedOtherwise(other))
                return;

            // Or behind object, where the type says nothing and the operands of a ?? do (#643).
            if (ReadsAChar(side) && !ReadsAChar(other) && !IsByHand(other)
                && (Operations.Peel(other).Core.Type is { } with && TypeRules.IsNumber(with) || KindOf(other) == "number"))
                Report(Descriptors.CodeOfAChar, Operations.AsCompiled(side));
        }

        // Conversions.ReadsAChar: under conversions and the Value of a nullable, and no SQL written by hand.
        private bool ReadsAChar(IOperation node)
            => Reads(node) && Operations.Peel(node).Core is { Type: { } type } core && TypeRules.IsCharacter(type) && !IsByHand(core);

        // The translator's CharCode: whether a value beside the side is the code of a char. Beside SQL
        // written by hand it is one where C# compares the two as ints, in one conversion of the tree.
        private bool IsConvertedChar(IOperation side, object code)
        {
            var compiled = Operations.AsCompiled(side);
            if (ReadsAChar(side))
                return !(compiled.Type is { } type && TypeRules.IsCharacter(type));

            // From one reference to another the tree has no conversion: (IComparable)raw == (object)65 has one.
            while (compiled is IConversionOperation { Conversion: { IsImplicit: true, IsReference: true } } upcast)
                compiled = Operations.AsCompiled(upcast.Operand);

            return code is int && Reads(side) && compiled is IConversionOperation { Operand.Type: { } from, Type: { } to } && TypeRules.IsCharacter(from)
                   && !(TypeRules.IsNullable(to) && !TypeRules.IsNullable(from));
        }

        private static bool IsByHand(IOperation node) => Operations.Peel(node).Core is IInvocationOperation call && Operations.IsRaw(call);

        // A number under object that is none the integer beside it can be, the translator's
        // NumberMadeAnother (#625): a fraction beside a property, whose mapping would round it, and a NaN
        // or an infinity beside anything of an integer type. Said once where the spelling has no NaN at all.
        private void MadeAnother(IOperation side, IOperation other)
        {
            if (!Reads(side) || Reads(other) || IsByHand(side) || IsConvertedOtherwise(side)
                || (IsPath(side) ? Operations.Peel(side).Core.Type : IntegerOf(side)) is not { } type || !(TypeRules.IsInteger(type) || (!IsPath(side) && TypeRules.IsEnum(type))))
                return;

            // One of two values is none the integer can be where neither is: flag ? 65.5 : 66.5.
            var numbers = ValueRules.Constants(other).ToList();
            if (numbers.Exists(one => one is null || (IsPath(side) ? TypeRules.IsWhole(one) : !IsNotFinite(one))) || HasNoLiteral(numbers[0]!, other))
                return;

            var number = numbers[0]!;
            report(Diagnostic.Create(Descriptors.Literal, other.Syntax.GetLocation(), number.GetType().Name,
                                     $" beside a value of type {TypeRules.Underlying(type).ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}, which is never {System.Convert.ToString(number, System.Globalization.CultureInfo.InvariantCulture)}"));
        }

        // A number that is not finite, of a type the spelling's database has only finite ones of.
        private bool HasNoLiteral(object number, IOperation value)
            => IsNotFinite(number) && !Reads(value) && spelling is not null && spelling.FiniteTypes.Contains("F:" + number.GetType().FullName);

        private bool IsAskedAbove(IOperation conversion)
        {
            var parent = conversion.Parent;
            while (parent is IConversionOperation || OfANullable(parent, "Value") || (parent is not null && !ReferenceEquals(Operations.AsCompiled(parent), parent)))
                parent = parent!.Parent;

            return parent switch
            {
                _ when OfANullable(parent, "HasValue")         => true,
                IBinaryOperation binary                        => Operations.IsComparison(binary.OperatorKind),
                ICoalesceOperation { Type: { } result }        => TypeRules.IsNumber(result),
                null or IReturnOperation or IBlockOperation    => true,
                _                                              => false,
            };
        }

        private static bool OfANullable(IOperation? node, string member)
            => node is IPropertyReferenceOperation property && property.Property.Name == member && TypeRules.IsNullable(property.Property.ContainingType);

        // The translator's RequireOneKind (#623): a text and a number beside each other, which C# takes
        // under object alone. Said on the side that is converted to it, and not where a conversion on
        // either side is reported by itself, or the two are a char and a number.
        private void TwoKinds(IOperation left, IOperation right)
        {
            if (_refused.Contains(Operations.AsCompiled(left)) || _refused.Contains(Operations.AsCompiled(right)))
                return;
            if (IsConvertedOtherwise(left) || IsConvertedOtherwise(right))
                return;

            // One of two values is refused where the database keeps each of them apart from the other side.
            var (ones, others) = (KindsOf(left), KindsOf(right));
            if (ones.Concat(others).Contains(null) || ones.Intersect(others).Any() || (ones[0], others[0]) is not ({ } one, { } other))
                return;

            var side = Operations.AsCompiled(left) is IConversionOperation && Reads(left) || !Reads(right) ? left : right;
            Report(Descriptors.TwoKinds, Operations.AsCompiled(side), one, other);
        }

        // The translator's RequireAnObjectOfItsOwn (#649): a type's own == for another type, beside a value
        // that is none of the type. One that can be null may be a null test, and what a variable of
        // object holds the code does not say.
        private void OwnOperator(IBinaryOperation comparison)
        {
            if (comparison.OperatorMethod is not { Parameters.Length: 2 } method || comparison.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals) || ValueComparison(comparison) is not var (side, value)
                || Operations.Peel(side).Core.Type is not { } property)
                return;

            var type = TypeRules.Underlying(property);
            var parameter = TypeRules.Underlying(method.Parameters[ReferenceEquals(side, comparison.LeftOperand) ? 0 : 1].Type);
            var values = ValueRules.Choices(value).ToList();

            // new Shape() is a Shape and no Round, and what Shape(string) hands out may be a Round.
            var mayBeDerived = ValueRules.IsMadeByAnOperator(value);
            if (!TypeRules.IsA(type, parameter, compilation) || TypeRules.FullName(type) == "System.Numerics.BigInteger"
                || values.Exists(one => one.Type is null || one.CanBeNull || TypeRules.IsA(one.Type, type, compilation) || (mayBeDerived && TypeRules.IsA(type, one.Type, compilation))))
                return;

            report(Diagnostic.Create(Descriptors.OwnOperator, comparison.Syntax.GetLocation(), type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                     values[0].Type!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                     method.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }

        // The translator's RequireNoTextBesideAnotherType (#636), said where no conversion on either side is
        // reported by itself.
        private void TextBesideAnotherType(IOperation left, IOperation right)
        {
            if (IsConvertedOtherwise(left) || IsConvertedOtherwise(right))
                return;

            foreach (var (value, other) in new[] { (left, right), (right, left) })
                if (!Reads(value) && Reads(other) && OtherTypeOf(other) is { } type
                    && ValueRules.Choices(value).All(one => one is { Type: { } said, CanBeNull: false } && TypeRules.Kind(said) == "text"))
                    Report(Descriptors.TextBesideAnotherType, Operations.AsCompiled(other), type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        }

        // The type a side is of where it has no kind, and of a ?? that of its first operand which has one,
        // unless one of them is a text.
        private ITypeSymbol? OtherTypeOf(IOperation node)
        {
            while ((node = Operations.AsCompiled(node)) is IConversionOperation conversion && conversion.Type is { } outer && TypeRules.Kind(outer) is null)
                node = conversion.Operand;

            if (IsByHand(node) || !Reads(node) || node.Type is not { } type || KindOf(node) is not null)
                return null;
            if (node is ICoalesceOperation coalesce)
                return OtherTypeOf(coalesce.Value) ?? OtherTypeOf(coalesce.WhenNull);

            return type.SpecialType == SpecialType.System_Object || type.TypeKind is TypeKind.TypeParameter or TypeKind.Dynamic ? null : TypeRules.Underlying(type);
        }

        // The kinds a side can be of: of flag ? (object)"a" : 5 both, and of any other side the one it has.
        private List<string?> KindsOf(IOperation node)
            => Reads(node) ? [KindOf(node)] : [.. ValueRules.Choices(node).Select(value => value.Type is null || value.CanBeNull ? null : KindOfAValue(value.Type))];

        // A value of an enum is its number; how a property stores one, only its converter says.
        private static string? KindOfAValue(ITypeSymbol type) => TypeRules.IsEnum(type) ? "number" : TypeRules.Kind(type);

        private string? KindOf(IOperation node)
        {
            if (IsByHand(node))
                return null;

            if (!Reads(node))
                return ValueRules.Of(node) is ({ } type, CanBeNull: false) ? KindOfAValue(type) : null;

            while ((node = Operations.AsCompiled(node)).Type is { } outer)
            {
                if (TypeRules.Kind(outer) is { } kind)
                    return kind;
                if (node is not IConversionOperation conversion)
                    break;

                node = conversion.Operand;
            }

            return node is ICoalesceOperation coalesce ? KindOf(coalesce.Value) ?? KindOf(coalesce.WhenNull) : null;
        }

        // Of a value the conversion is C#'s to do, and none is reported.
        private bool IsConvertedOtherwise(IOperation node)
        {
            if (!Reads(node))
                return false;

            return Operations.Peel(node).Conversions.Any(conversion => conversion.Operand.Type is { } from && conversion.Type is { } to && !TypeRules.IsSilentConversion(from, to, compilation));
        }

        // The enum under a cast is the column's where the side reads the entity. A value under one
        // is the number C# makes of it, (int)Kind.Final, and is compared as that.
        private void KeepsEnum(IOperation side)
        {
            foreach (var conversion in Operations.Peel(side).Conversions)
                if (!TypeRules.KeepsEnum(conversion.Operand.Type!, conversion.Type!))
                    Report(Descriptors.EnumConversion, conversion, conversion.Operand.Type!, conversion.Type!);
        }

        // The side of == or != whose other side is a null, or a value that can be one.
        private IOperation? NullTested(IBinaryOperation comparison)
            => !Reads(comparison.RightOperand) && ValueRules.Of(comparison.RightOperand).CanBeNull ? comparison.LeftOperand
             : !Reads(comparison.LeftOperand) && ValueRules.Of(comparison.LeftOperand).CanBeNull   ? comparison.RightOperand
             :                                                                                       null;

        private void RefuseEnum(IOperation side)
        {
            if (TypeRules.IsEnum((Reads(side) ? Operations.Unconverted(side) : side).Type))
                report(Diagnostic.Create(Descriptors.EnumCompared, side.Parent!.Syntax.GetLocation()));
        }

        // The conversions reported, so that what is under one is not reported for what it is there.
        private readonly HashSet<IOperation> _refused = [];

        private void Report(DiagnosticDescriptor descriptor, IOperation node, params object[] arguments)
        {
            _refused.Add(node);
            report(Diagnostic.Create(descriptor, node.Syntax.GetLocation(), arguments));
        }

        private void Report(DiagnosticDescriptor descriptor, IOperation node, ITypeSymbol from, ITypeSymbol to)
        {
            _refused.Add(node);
            report(Diagnostic.Create(descriptor, node.Syntax.GetLocation(),
                                     from.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                                     to.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }

        // One side a property path under conversions and Nullable<T>.Value, the other a value.
        private (IOperation Side, IOperation Value)? ValueComparison(IBinaryOperation comparison)
        {
            if (IsPath(comparison.LeftOperand) && !Reads(comparison.RightOperand) && !IsNull(comparison.RightOperand))
                return (comparison.LeftOperand, comparison.RightOperand);
            if (IsPath(comparison.RightOperand) && !Reads(comparison.LeftOperand) && !IsNull(comparison.LeftOperand))
                return (comparison.RightOperand, comparison.LeftOperand);

            return null;
        }

        private static bool IsNull(IOperation value) => ValueRules.IsDecidedNull(value);

        private bool IsPath(IOperation node)
        {
            // A string's Length is computed from the property and is none.
            var core = Operations.Peel(node).Core;
            if (Operations.IsScalarMember(core))
                return false;

            while (core is IMemberReferenceOperation member && Operations.Target(member) is { } target)
                core = target;

            if (core is IConversionOperation step && Operations.IsDerivedStep(step, entity))
                core = Operations.AsCompiled(step.Operand);

            return core is IParameterReferenceOperation reference && SymbolEqualityComparer.Default.Equals(reference.Parameter, entity)
                   && Operations.Peel(node).Core is IMemberReferenceOperation;
        }

        private bool Reads(IOperation node) => Operations.Reads(node, entity);
    }
}

/// <summary>The walks of <c>Conversions</c>, over operations.</summary>
internal static class Operations
{
    // The kernel's namespace, where Sql.Raw is. The marker is looked for in any namespace.
    private const string Namespace = "CodoMetis.EFCore.SchemaKit";

    /// <summary>Whether a call is the kernel's <c>Sql.Raw</c>, SQL written by hand.</summary>
    public static bool IsRaw(IInvocationOperation call)
        => call.TargetMethod is { Name: "Raw", ContainingType: { Name: "Sql" } sql } && sql.ContainingNamespace.ToDisplayString() == Namespace;

    /// <summary>
    /// Whether a call is the kernel's <c>Sql.Unchecked</c>, which the translator takes out of the lambda before it reads it
    /// (#715): <see cref="AsCompiled" /> goes through it.
    /// </summary>
    public static bool IsUnchecked(IOperation node) => node is IInvocationOperation call && IsUnchecked(call);

    private static bool IsUnchecked(IInvocationOperation call)
        => call.TargetMethod is { Name: "Unchecked", ContainingType: { Name: "Sql" } sql } && call.Arguments.Length == 1 && sql.ContainingNamespace.ToDisplayString() == Namespace;

    /// <summary>
    /// Whether a node reads the entity: its parameter, or SQL written by hand, which reads the
    /// entity's table like one. The one answer every rule asks. A constant reads nothing, whatever it
    /// is written with: <c>nameof(x.Code)</c> is the text "Code" in the lambda the compiler makes.
    /// </summary>
    public static bool Reads(IOperation node, IParameterSymbol entity)
    {
        node = AsCompiled(node);
        return !node.ConstantValue.HasValue && node switch
        {
            IParameterReferenceOperation reference     => SymbolEqualityComparer.Default.Equals(reference.Parameter, entity),
            IInvocationOperation call when IsRaw(call) => true,
            _                                          => node.ChildOperations.Any(child => Reads(child, entity)),
        };
    }

    /// <summary>
    /// A cast of the entity parameter to a class derived from its type, by <c>(Stay)x</c> or
    /// <c>x as Stay</c>, that a member is read on: a step of a path to a property of a derived
    /// type (#85), which the translator's <c>Conversions.DerivedStep</c> takes.
    /// </summary>
    public static bool IsDerivedStep(IConversionOperation conversion, IParameterSymbol entity)
    {
        if (AsCompiled(conversion.Operand) is not IParameterReferenceOperation reference || !SymbolEqualityComparer.Default.Equals(reference.Parameter, entity)
            || conversion.Operand.Type is not { } from || conversion.Type is not { } to || !IsClass(from) || !IsClass(to)
            || SymbolEqualityComparer.Default.Equals(from, to)
            || ReadOn(conversion) is not IMemberReferenceOperation member || member.Instance is null || !ReferenceEquals(Target(member), conversion))
            return false;

        // A type parameter is a class its constraint says, or one derived from it: (x as Rush)!.Hours
        // with T : Order is the step for T = Order. One without a class for a constraint may be any.
        if (Class(from) is not { } declared || Class(to) is not { } derived)
            return true;
        if (to.TypeKind == TypeKind.TypeParameter && SymbolEqualityComparer.Default.Equals(declared, derived))
            return true;

        for (var type = derived.BaseType; type is not null; type = type.BaseType)
            if (SymbolEqualityComparer.Default.Equals(type, declared))
                return true;

        return false;

        // What the cast is read by, past a ?: the compiler has taken out around it.
        static IOperation? ReadOn(IOperation node)
        {
            var parent = node.Parent;
            while (parent is not null && ReferenceEquals(AsCompiled(parent), node))
                parent = parent.Parent;

            return parent;
        }

        static bool IsClass(ITypeSymbol type) => type is INamedTypeSymbol { TypeKind: TypeKind.Class } or ITypeParameterSymbol { IsValueType: false };

        static INamedTypeSymbol? Class(ITypeSymbol type)
            => type is ITypeParameterSymbol parameter
                   ? parameter.ConstraintTypes.Where(IsClass).Select(Class).FirstOrDefault(constraint => constraint is not null)
                   : (INamedTypeSymbol)type;
    }

    /// <summary>
    /// What a member is read of, as the compiler writes it into the tree: <c>(true ? x : other).Code</c>
    /// is <c>x.Code</c> (#620). Every walk from a member down its path goes through here.
    /// </summary>
    public static IOperation? Target(IMemberReferenceOperation member) => member.Instance is { } instance ? AsCompiled(instance) : null;

    /// <summary>A member read of a scalar value, which is no property the model maps.</summary>
    public static bool IsScalarMember(IOperation node)
        => node is IMemberReferenceOperation { Instance.Type: { } owner } && TypeRules.IsScalar(owner);

    public static bool IsComparison(BinaryOperatorKind kind)
        => kind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals or BinaryOperatorKind.LessThan
                or BinaryOperatorKind.LessThanOrEqual or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual;

    /// <summary>
    /// The node the compiler writes into an expression tree for one it writes nothing for: what is
    /// behind the plus of C# itself in front of a number, and the chosen side of a <c>?:</c> whose
    /// condition is a constant. And what is inside <c>Sql.Unchecked</c>, for which the translator reads nothing. An operator + of a type of the consumer's is a call like any other,
    /// and an AND or an OR with a constant stays one.
    /// </summary>
    public static IOperation AsCompiled(IOperation node)
    {
        while (true)
            switch (node = Compiled(node))
            {
                case IInvocationOperation call when IsUnchecked(call):
                    node = call.Arguments[0].Value;
                    break;
                // The argument itself, which a walk from the inside out meets.
                case IArgumentOperation { Parent: IInvocationOperation call } part when IsUnchecked(call):
                    node = part.Value;
                    break;
                default:
                    return node;
            }
    }

    /// <summary>The same with <c>Sql.Unchecked</c> left where it stands, for the rule that asks what is inside it (#763).</summary>
    public static IOperation Compiled(IOperation node)
    {
        while (true)
            switch (node)
            {
                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Plus, OperatorMethod: null } plus:
                    node = plus.Operand;
                    break;
                case IConditionalOperation { Condition.ConstantValue: { HasValue: true, Value: bool chosen }, WhenFalse: { } otherwise } choice:
                    node = chosen ? choice.WhenTrue : otherwise;
                    break;
                default:
                    return node;
            }
    }

    public static IOperation Unconverted(IOperation node)
    {
        while ((node = AsCompiled(node)) is IConversionOperation conversion)
            node = conversion.Operand;

        return node;
    }

    /// <summary>The node under the conversions and the <c>Nullable&lt;T&gt;.Value</c> around it, and the conversions, outermost first.</summary>
    public static (IOperation Core, IReadOnlyList<IConversionOperation> Conversions) Peel(IOperation node)
    {
        var conversions = new List<IConversionOperation>();
        while (true)
        {
            node = AsCompiled(node);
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
