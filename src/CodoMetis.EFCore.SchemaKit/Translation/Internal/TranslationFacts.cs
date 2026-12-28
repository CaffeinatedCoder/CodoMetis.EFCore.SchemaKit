using System.Globalization;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// What a lambda cannot say of the properties it reads: whether a column can be null, and how a
/// value compared with a column is written. A lambda is translated twice (issue 114): where it is
/// written, from what the C# types say, to refuse what has no SQL; and when its model is
/// finalized, from the model, for the SQL that is stored.
/// </summary>
internal abstract class TranslationFacts
{
    /// <summary>
    /// What the C# types say, for the translation at the call. It answers nothing itself: the
    /// translator falls back to the nullability annotations, and writes a value it has no literal
    /// for as a mark, since the model may have a mapping that does.
    /// </summary>
    public static TranslationFacts OfTheTypes { get; } = new Types();

    /// <summary>Whether the model's answers are used. False where the lambda is written.</summary>
    public abstract bool OfTheModel { get; }

    /// <summary>What a message calls the entity type the declaration is on; empty where the lambda is written.</summary>
    public virtual string EntityType => "";

    /// <summary>Whether the column of a property path can be null; null to ask the C# annotations.</summary>
    public abstract bool? CanBeNull(string path);

    /// <summary>
    /// Whether a row of the table can hold a null in the column of a property path. More than
    /// <see cref="CanBeNull" /> says: where another entity type shares the table, a row may hold
    /// none of this one, and a column of a required property is null there. Null where the lambda
    /// is written.
    /// </summary>
    public virtual bool? CanBeNullInTheTable(string path) => null;

    /// <summary>
    /// Whether a property path is a column of the table by itself, and not a member of a JSON
    /// document or the document. True where the lambda is written.
    /// </summary>
    public virtual bool IsColumn(string path) => true;

    /// <summary>
    /// Whether a path ends at the member its property's converter stores, which is the whole
    /// column. False where the lambda is written, where nothing knows a converter.
    /// </summary>
    public virtual bool IsStoredMember(string path) => false;

    /// <summary>
    /// Whether a property is stored as the provider stores its C# type where a model says nothing.
    /// True where the lambda is written, where nothing says otherwise.
    /// </summary>
    public virtual bool HasDefaultStoreType(string path) => true;

    /// <summary>
    /// The store type of a property's column. Null for a member of a JSON document, whose SQL is the dialect's to write
    /// and whose type is that SQL's: a string stated <c>xml</c> is read as a text. Null where the lambda is written.
    /// </summary>
    public virtual string? StoreType(string path) => null;

    /// <summary>The store type the model has for a member of a JSON document. Null for a column, and where the lambda is written.</summary>
    public virtual string? MemberStoreType(string path) => null;

    /// <summary>
    /// The C# type of the values the column of a property holds, for the question whether its package has measured the pair
    /// with the store type (<see cref="SqlSpelling.IsMeasured" />). Null where the lambda is written.
    /// </summary>
    public virtual Type? StoredAs(string path) => null;

    /// <summary>
    /// What becomes of a value in the column of a property, where it does not come back as it was: with <c>HasConversion&lt;short&gt;()</c> the <c>int</c> 70000 is 4464. Null for a
    /// value that comes back, for a column no number is converted for, and where the lambda is written.
    /// </summary>
    public virtual Cut? CutOf(string path, object value) => null;

    /// <summary>A value that does not come back from its column.</summary>
    /// <param name="Held">The value, or what stands for it: the number in a value object, the element of a list.</param>
    /// <param name="To">The type it is converted to.</param>
    /// <param name="Back">What a row saved with it is read back with; null where reading it back throws.</param>
    /// <param name="Reason">What was thrown.</param>
    public sealed record Cut(object Held, Type To, object? Back, string? Reason);

    /// <summary>Why the order a database has for an enum it has a type for may be another than C#'s, by the provider's word; null for any other property.</summary>
    public virtual string? WhyNotOrdered(string path, SqlSpelling spelling) => null;

    /// <summary>
    /// The store type of a property that is an integer to C# and whose column writes it otherwise, as
    /// <c>numeric(18,2)</c> writes 5 as 5.00; null for any other property, and where the lambda is written.
    /// </summary>
    public virtual string? StoreTypeWithAnotherText(string path) => null;

    /// <summary>
    /// A value that stands beside no column, as the mapping of its type writes it, where that is
    /// what a query has and the spelling's literal is another; null for the spelling's.
    /// </summary>
    public virtual string? LiteralOf(object value) => null;

    /// <summary>
    /// A value as the column of a property path stores it, as a literal; null for a value the
    /// property's type cannot hold. A finite float is asked of <see cref="FloatOf" /> first.
    /// </summary>
    /// <exception cref="NotSupportedException">The property has no mapping that writes a literal.</exception>
    public abstract MappedLiteral? Literal(string path, object value);

    /// <summary>What a property's mapping wrote for a value: the literal, the value as the column stores it, behind any converter, and the column's store type.</summary>
    internal readonly record struct MappedLiteral(string Sql, object? Stored, string StoreType);

    /// <summary>What to say where the provider's spelling refuses a value beside the column of a property path, from its reason.</summary>
    public virtual string Refused(string path, string reason) => reason;

    /// <summary>
    /// The finite float the column of a property path holds for a value, which is the spelling's to write (#127, #664); null for anything
    /// else, and where C# reads that float back as another value (#761).
    /// </summary>
    public virtual float? FloatOf(string path, object value) => null;

    /// <summary>
    /// A value compared with a member that is its property's whole column, as the column stores
    /// it: <c>Grade.Value</c>, where the converter of <c>Grade</c> stores exactly <c>Value</c>.
    /// The value is the member's and not the property's, so <see cref="Literal" /> has none for
    /// it. Null for a path that ends at a property, for a value the member's type cannot hold,
    /// and where the lambda is written.
    /// </summary>
    /// <exception cref="NotSupportedException">The property has no mapping that writes a literal.</exception>
    public abstract MappedLiteral? StoredLiteral(string path, object value);

    /// <summary>
    /// Whether the column of a property path orders its values as C# orders the property's:
    /// false for a property stored through a converter, whose text or number may order otherwise.
    /// A member that is its property's whole column is asked as the member.
    /// </summary>
    public abstract bool KeepsOrder(string path);

    /// <summary>Whether the column of a boolean property is a boolean, so that it can stand as a condition by itself.</summary>
    public abstract bool IsBooleanColumn(string path);

    /// <summary>
    /// Whether the column of a property path holds the property's value as it is, so that a value
    /// the spelling writes beside it means what it says: no converter, one that keeps every value,
    /// or the member a converter stores. True where the lambda is written.
    /// </summary>
    public virtual bool StoresAsIs(string path) => true;

    /// <summary>Whether the model states the converter of a property; false for one a provider or a library has for its type.</summary>
    public virtual bool StatesAConverter(string path) => true;

    /// <summary>
    /// Whether the columns of two property paths hold equal values for equal properties, so that
    /// <c>==</c> between them is <c>=</c> between the columns: both hold the value as it is, or
    /// both through one converter to one type. True where the lambda is written.
    /// </summary>
    public virtual bool StoredAlike(string left, string right) => true;

    /// <summary>
    /// How the column of a property path is written where the compiler widened it to another
    /// integer type: the store type of that type, and its literals, where the two store types
    /// differ. Null where they do not, for a property with a converter, and where the lambda is
    /// written.
    /// </summary>
    public virtual Widening? Widened(string path, Type to) => null;

    /// <summary>
    /// The same for what is computed from columns, which has the store type of its C# type: a
    /// string's length, a <c>??</c>. Null for types that are no two integers.
    /// </summary>
    public virtual Widening? Widened(Type from, Type to) => null;

    /// <summary>A column cast to the store type of the type the compiler widened it to, and how a value of that type is written.</summary>
    internal sealed record Widening(string StoreType, Func<object, string> Literal);

    private sealed class Types : TranslationFacts
    {
        public override bool OfTheModel => false;
        public override bool? CanBeNull(string path) => null;
        public override MappedLiteral? Literal(string path, object value) => null;
        public override MappedLiteral? StoredLiteral(string path, object value) => null;
        public override bool KeepsOrder(string path) => true;
        public override bool IsBooleanColumn(string path) => true;
    }
}

/// <summary>The facts of one entity type in a model, mutable or finalized.</summary>
/// <param name="entityType">The entity type the declaration is on.</param>
/// <param name="mappings">
/// Where a property's mapping comes from while the model is being finalized, when no property
/// holds one yet (spike F, question 1); null for a finalized model, whose properties do.
/// </param>
/// <param name="types">Where the mapping of a CLR type comes from, for a column the compiler widened to it.</param>
internal sealed class ModelFacts(IReadOnlyEntityType entityType, IRelationalTypeMappingSource? mappings, IRelationalTypeMappingSource? types = null) : TranslationFacts
{
    public override bool OfTheModel => true;

    public override string EntityType => entityType.ShortName();

    public override bool? CanBeNull(string path)
    {
        // A path that ends at a JSON document, or at a document or a collection inside one, is
        // the document's column or a member of it (#279): null where the document is, or any
        // complex property on the way to it. A path that ends on a complex property spread over
        // columns of its own is no column, and the walk refuses it.
        var walked = PropertyPaths.Walk(entityType, path, Mapping);

        // An object or a collection inside a document is JSON as a dialect writes it, where EF
        // Core's query on PostgreSQL writes it as text (-> against ->>, measured for #279): a
        // member that holds JSON null is no SQL NULL as JSON, so the null test would hold for
        // other rows than the query's. Before #279 the path was refused here as several columns.
        if (walked.Property is null && walked.JsonNames.Count > 0)
            throw new InvalidOperationException(SchemaKitStrings.NullTestInsideDocument(entityType.ShortName(), path, walked.Document!.Name));

        // A column of a derived type that shares the table, a property's or a document's, is NULL
        // in the rows of every other type there, whatever the property says (#85): EF Core's query
        // writes x.GuestId <> 5 on such a column with its null test, and the column is nullable.
        if (walked.Derived is not null) return true;

        return (walked.Property?.IsNullable ?? false) || walked.Through.Any(complex => complex.IsNullable);
    }

    public override MappedLiteral? Literal(string path, object value)
    {
        var property = Find(path).Property;
        if (Held(value, property.ClrType) is not { } held)
            return null;

        return Written(property, path, mapping =>
        {
            var stored = mapping.Converter is { } converter ? converter.ConvertToProvider(held) : held;
            // Behind a converter the model states is what that one made, which may have put the parts in order. The provider's own writes them as it is
            // handed them, a set as its JSON: also behind the model's, and where the model states the type to convert to and no converter.
            RequireAnOrder(property, path, property.GetValueConverter() is { } own ? own.ConvertToProvider(held) : held, mapping);
            return (mapping.GenerateSqlLiteral(held), stored);
        });
    }

    // Sql.Unchecked lifts nothing here: it says what a pair of types means, and this is no question of that. No snapshot is asked, since
    // it holds the text and a lambda is bound on the context's own model alone (#771).
    // An element behind a converter the model states for the elements is that one's to order, as the whole is behind its own.
    private void RequireAnOrder(IReadOnlyProperty property, string path, object? value, CoreTypeMapping mapping)
    {
        if (HashOrder.Of(value, property.GetElementType()?.GetValueConverter() is null ? mapping : null) is var (collection, ordered))
            throw new NotSupportedException(SchemaKitStrings.NoOrderThatLasts(entityType.ShortName(), path, collection, ordered));
    }

    // A finite float in a column of floats is the spelling's to write: a mapping writes it with its
    // shortest digits, 0.1f as 0.1, which PostgreSQL reads as numeric and compares with a real as double
    // precision, where the column holds 0.100000001490116. x.Ratio == 0.1f was true of no row that
    // holds 0.1f (#127), and neither was one that a converter wrote, a value object's 0.1f or a factor's
    // 3.3000002f (#664). EF Core's own query writes the same 0.1, and selects no such row either.
    // A row that reads back as another value than the lambda has is another matter: a double of 0.1 in a
    // real comes back as 0.10000000149011612, which C# says is not 0.1, and with the float's digits the row was found.
    // The mapping's literal is what the query has, and finds none (#761).
    public override float? FloatOf(string path, object value)
    {
        var property = Find(path).Property;
        var converter = Mapping(property)?.Converter;
        var stored = converter?.ProviderClrType ?? property.ClrType;
        return (Nullable.GetUnderlyingType(stored) ?? stored) == typeof(float) && Held(value, property.ClrType) is { } held
               && (converter is not null ? converter.ConvertToProvider(held) : held) is float single && float.IsFinite(single)
               && !ReadsBackAsAnother(single)
                   ? single
                   : null;

        // Two objects made of one float that are not equal have no value to compare, as a class without an Equals has none. A
        // float the property has no value for, that of decimal.MaxValue, is no row anybody reads.
        bool ReadsBackAsAnother(float written)
        {
            if (converter is null) return false;

            try
            {
                return converter.ConvertFromProvider(written) is { } back && !back.Equals(held) && back.Equals(converter.ConvertFromProvider(written));
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    // The converter stores the member and nothing else, under the conversions the compiler or EF
    // Core put around it (an enum to its number). Those are done to the value, and the mapping
    // writes the result as what the column holds: no value of the property's own type is made,
    // since nothing here could make one of a member.
    public override MappedLiteral? StoredLiteral(string path, object value)
    {
        var (property, stored) = Scalar(path);
        if (stored is null || Held(value, stored.Type) is not { } held)
            return null;

        return Written(property, path, mapping =>
        {
            var member = stored.Of(held);
            RequireAnOrder(property, path, member, mapping);
            return (mapping.GenerateProviderValueSqlLiteral(member), member);
        });
    }

    public override string Refused(string path, string reason) => SchemaKitStrings.LiteralRefusedByMapping(entityType.ShortName(), path, reason);

    // The compiler hands an enum over as its number, a char as its code, and a narrow integer
    // widened; the mapping wants the property's own type. Null for a value the type cannot hold.
    // An enum is made of a number of its own type: Enum.ToObject takes any integer and keeps its
    // low bits, so 4294967297 was the enum that 1 is (#299). The translator refuses such a
    // comparison where it is written; this is what keeps the number from being cut should one
    // arrive all the same. A float is made of a number that is one: 0.1 and 1e300, which C# puts
    // beside a float under object, came out as 0.1f and as an infinity (#626).
    private static object? Held(object value, Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value.GetType() == type || type.IsInstanceOfType(value))
            return value;

        try
        {
            return type.IsEnum ? Enum.ToObject(type, Convert.ChangeType(value, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture))
                : type == typeof(char) && Conversions.IsNumber(value.GetType()) ? Conversions.CharOf(value)
                : type == typeof(float) && !Convert.ToDouble(value, CultureInfo.InvariantCulture).Equals((double)Convert.ToSingle(value, CultureInfo.InvariantCulture)) ? null
                : Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is OverflowException or InvalidCastException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private MappedLiteral Written(IReadOnlyProperty property, string path, Func<RelationalTypeMapping, (string Sql, object? Stored)> write)
    {
        var mapping = Mapping(property) as RelationalTypeMapping
                      ?? throw new NotSupportedException(SchemaKitStrings.NoMappingForLiteral(entityType.ShortName(), path));

        // A mapping refuses what its type cannot hold in its own words and with its own exception:
        // Npgsql a DateTime that is not UTC for a timestamp with time zone.
        try
        {
            var (sql, stored) = write(mapping);
            return new MappedLiteral(sql, stored, mapping.StoreType);
        }
        catch (Exception e) when (e is not NotSupportedException)
        {
            throw new NotSupportedException(SchemaKitStrings.LiteralRefusedByMapping(entityType.ShortName(), path, e.Message), e);
        }
    }

    // A member that is the column is ordered as the member is, and the same is asked of it: of
    // x.Grade.Value over an enum stored as its number the property's own type, Grade, is no
    // number, and the comparison was refused (#262). A member that is no enum is the column's
    // own value here: the walk has refused one its converter changes (#272). A member stored as
    // its own type, with no conversion around it but to and from Nullable<T>, is the column
    // whatever the type: the rule asked for two numbers, and x.Starts.Value >= a DateOnly was
    // refused where x.Starts.Value == the same DateOnly was bound (#294).
    //
    // A converter of the property itself keeps the order only where its own expression says so:
    // the property under conversions that keep every value (Npgsql stores an sbyte as a smallint
    // that way, EF Core an enum as its number). Any two numbers was the rule, and a converter
    // written by hand, HasConversion(v => -v, v => -v), stored x.Score > 5 as "Score" > -5: a
    // row of 8 holds -8 and was outside the index the lambda puts it in (#315). One to text
    // does not keep it either.
    public override bool KeepsOrder(string path)
    {
        var (property, stored) = Scalar(path);
        if (Mapping(property)?.Converter is not { } converter)
            return true;

        return stored is not null
            ? (IsNumber(stored.Type) && IsNumber(converter.ProviderClrType)) || Conversions.StoresTheMemberAsItIs(stored.Conversion, stored.Access)
            : Conversions.StoresTheValue(converter.ConvertToProviderExpression, exactFloats: true);

        static bool IsNumber(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type.IsEnum || (type.IsPrimitive && type != typeof(bool) && type != typeof(char)) || type == typeof(decimal);
        }
    }

    public override bool StoresAsIs(string path)
    {
        var (property, stored) = Scalar(path);
        return stored is not null || Mapping(property)?.Converter is not { } converter || Conversions.StoresTheValue(converter.ConvertToProviderExpression);
    }

    public override bool StatesAConverter(string path) => Scalar(path).Property is var property && (property.GetValueConverter() is not null || property.GetProviderClrType() is not null);

    // Two properties compared by == are equal in C# where their columns hold one value for them.
    // Through two converters that store equal values otherwise, a bool as 'Y' and as '1', an int
    // as '007' and as '7', the condition {A} = {B} was false of rows the lambda keeps, and EF Core's
    // query writes the same text, so no oracle saw it (#335). A column holds the value as it is
    // with no converter, through one that keeps every value, and where the path is the member a
    // converter stores; otherwise it holds what its converter writes, and two are alike only
    // through one converter expression to one type: two value objects of one type are compared.
    public override bool StoredAlike(string left, string right)
    {
        var (a, b) = (Storage(left), Storage(right));
        return (a, b) switch
        {
            (null, null)          => true,
            // One over a Tag? and one over a Tag store one value for the values both have: no
            // converter is handed a null.
            ({ } first, { } then) => (Nullable.GetUnderlyingType(first.ProviderClrType) ?? first.ProviderClrType) == (Nullable.GetUnderlyingType(then.ProviderClrType) ?? then.ProviderClrType)
                                     && Microsoft.EntityFrameworkCore.Query.ExpressionEqualityComparer.Instance.Equals(
                                         Conversions.Unlifted(first.ConvertToProviderExpression), Conversions.Unlifted(then.ConvertToProviderExpression)),
            _                     => false,
        };

        Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter? Storage(string path)
        {
            var (property, stored) = Scalar(path);
            return stored is null && Mapping(property)?.Converter is { } converter && !Conversions.StoresTheValue(converter.ConvertToProviderExpression) ? converter : null;
        }
    }

    // A boolean member that is the column is the boolean the column holds. Asked as the property,
    // which has a converter, it was a boolean stored as something else, and the value object's
    // own type had no value to compare the column with (#271).
    public override bool IsBooleanColumn(string path)
    {
        var (property, stored) = Scalar(path);
        return Mapping(property)?.Converter is not { } converter
               || (stored is not null && (Nullable.GetUnderlyingType(converter.ProviderClrType) ?? converter.ProviderClrType) == typeof(bool));
    }

    // The compiler widens the narrower side of a comparison of two integer types: x.Int == 5L is
    // Convert(x.Int, Int64) == 5L. EF Core's query writes the conversion as a cast where the two
    // types have different store types, "Int"::bigint = 5, and PostgreSQL does not look through
    // it when it proves a query's predicate from a partial index's: "Int" = 5 served no query
    // written with the same lambda (#125). The value is written by the wider type's mapping, as
    // the query writes it: 5.0 for a numeric(20,0).
    public override Widening? Widened(string path, Type to)
    {
        var (property, stored) = Scalar(path);
        var source = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        var target = Nullable.GetUnderlyingType(to) ?? to;
        if (stored is not null || source == target || !Conversions.Integers.Contains(source) || !Conversions.Integers.Contains(target)
            || Mapping(property) is not RelationalTypeMapping column || !Plain(column)
            || MappingOf(target) is not { } wider || !Plain(wider)
            || string.Equals(wider.StoreType, column.StoreType, StringComparison.OrdinalIgnoreCase))
            return null;

        return Cast(wider, target);
    }

    public override Widening? Widened(Type from, Type to)
    {
        var source = Nullable.GetUnderlyingType(from) ?? from;
        var target = Nullable.GetUnderlyingType(to) ?? to;
        return source != target && Conversions.Integers.Contains(source) && Conversions.Integers.Contains(target)
               && MappingOf(source) is { } computed && Plain(computed)
               && MappingOf(target) is { } wider && Plain(wider)
               && !string.Equals(wider.StoreType, computed.StoreType, StringComparison.OrdinalIgnoreCase)
                   ? Cast(wider, target)
                   : null;
    }

    private static Widening Cast(RelationalTypeMapping wider, Type target)
        => new(wider.StoreType, value => wider.GenerateSqlLiteral(Convert.ChangeType(value, target, CultureInfo.InvariantCulture)));

    // Npgsql stores an unsigned integer and an sbyte through a converter that keeps the value.
    private static bool Plain(CoreTypeMapping mapping) => mapping.Converter is not { } converter || Conversions.StoresTheValue(converter.ConvertToProviderExpression);

    private RelationalTypeMapping? MappingOf(Type type) => (types ?? mappings)?.FindMapping(type);

    // EF Core's query writes a value in an expression by the mapping of its type. The spelling
    // writes the same literal but for the two types PostgreSQL keeps as a numeric: Npgsql's
    // mapping writes 5m and 5ul as 5.0 and 5.50m as 5.5, and the spelling 5 and 5.50. A float is
    // the third that differs, and stays the spelling's (#127).
    public override string? LiteralOf(object value) => value is decimal or ulong ? MappingOf(value.GetType())?.GenerateSqlLiteral(value) : null;

    public override bool IsStoredMember(string path) => PropertyPaths.Walk(entityType, path, Mapping).Stored is not null;

    // By the store type, and never through a converter: what a function makes of the column depends
    // on the two. EF Core's SQL Server provider compares the mapping objects, and a column that
    // states the store type its C# type has anyway is another object: it writes COALESCE there,
    // where a spelling that reads this writes ISNULL, and the two answer alike.
    public override bool HasDefaultStoreType(string path)
    {
        var (property, _) = Scalar(path);
        return Mapping(property) is RelationalTypeMapping { Converter: null } column
               && MappingOf(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) is { } own
               && string.Equals(column.StoreType, own.StoreType, StringComparison.OrdinalIgnoreCase);
    }

    public override string? StoreType(string path)
        => IsMember(path) ? null : (Mapping(Scalar(path).Property) as RelationalTypeMapping)?.StoreType;

    public override string? MemberStoreType(string path)
        => IsMember(path) ? (Mapping(Scalar(path).Property) as RelationalTypeMapping)?.StoreType : null;

    // What a converter writes is what the column holds, and a value is that converter's to make: one the model states, an
    // enum's, whose number or name is one value for each of its own, and the one the provider or a library has for
    // the type wherever it stands, a ushort's to an int. A converter that is there for the store type alone is none of
    // them: nobody stated it, and it may cut the value, as the one of a double in a real does (#713). There the
    // pair is the one the model says.
    public override Type? StoredAs(string path)
    {
        var (property, _) = Scalar(path);
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;

        // The converter of a list is made of its elements', where the model states none for the whole, a value object's over a list. An enum's and one the model states are looked through as a
        // scalar's are. One the type has by itself is not: a ulong[] is in a numeric(20,0)[], which cuts a decimal[]. A list
        // that is one text, as SQL Server's is, holds that text.
        if (!StatesAConverter(path) && Mapping(property) is { ElementTypeMapping: { } elements } list)
        {
            if (list.Converter?.ProviderClrType == typeof(string)) return typeof(string);
            if (ElementOf(type) is not { } element) return type;

            var held = Nullable.GetUnderlyingType(element) ?? element;
            if (elements.Converter is not { } each || !(held.IsEnum || IsStated(property.GetElementType()))) return type;

            var written = Nullable.GetUnderlyingType(each.ProviderClrType) ?? each.ProviderClrType;
            return (held != element && written.IsValueType ? typeof(Nullable<>).MakeGenericType(written) : written).MakeArrayType();
        }

        if (Mapping(property)?.Converter is not { } converter) return type;

        return type.IsEnum || StatesAConverter(path) || IsOf(MappingOf(type)?.Converter)
            ? Nullable.GetUnderlyingType(converter.ProviderClrType) ?? converter.ProviderClrType
            : type;

        bool IsOf(ValueConverter? own)
            => own is not null && own.ProviderClrType == converter.ProviderClrType
               && Microsoft.EntityFrameworkCore.Query.ExpressionEqualityComparer.Instance.Equals(own.ConvertToProviderExpression, converter.ConvertToProviderExpression);

        static bool IsStated(IReadOnlyElementType? elements) => elements is not null && (elements.GetValueConverter() is not null || elements.GetProviderClrType() is not null);

        // Of an array and of a list, by any type a List<T> is and by any that is an IList<T>. A set or a queue is neither, and stays itself.
        static Type? ElementOf(Type list)
            => list.IsArray ? list.GetElementType()
             : list.GetInterfaces().Prepend(list).FirstOrDefault(one => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEnumerable<>))?.GetGenericArguments()[0] is { } of
               && (list.IsAssignableFrom(typeof(List<>).MakeGenericType(of)) || list.IsAssignableTo(typeof(IList<>).MakeGenericType(of)) && !list.IsAssignableTo(typeof(IReadOnlySet<>).MakeGenericType(of)))
                   ? of
                   : null;
    }

    // A condition holds what C# says of a row that was read back, and such a row has what the converter made of its column. A value that does
    // not come back through it is written as another one, and the condition was true of the rows that hold that: 70000 of an int with
    // HasConversion<short>() is 4464 (#766). Both ways are the converter's own, and nothing here converts a number by itself, whose answer is the runtime's (#625).
    // Asked are EF Core's converters and the provider's between two numbers, behind a value object too; what a converter
    // somebody wrote makes of a number is its author's word. Of an enum any cast to a number is asked, theirs as well.
    public override Cut? CutOf(string path, object value)
    {
        var (property, member) = Scalar(path);

        // The value is the member's, and nothing makes a value object of it: what the column holds is made of the member, and the way back is the converter's.
        if (member is not null)
            return IsEnum(member.Type) && Held(value, member.Type) is { } own && Mapping(property)?.Converter is { } storing && IsNumber(storing.ProviderClrType)
                ? Asked(own, storing.ProviderClrType, () => member.Of(own), stored => Read(storing, storing.ConvertFromProvider(stored)))
                : null;

        if (Mapping(property) is not { } mapping) return null;

        // A converter on the property makes something else of the whole list.
        if (mapping.ElementTypeMapping?.Converter is { } each && !StatesAConverter(path) && value is System.Collections.IEnumerable elements)
            return elements.Cast<object?>().Where(element => element is not null)
                .Select(element => Of(element!, mapping.ElementTypeMapping.ClrType, each, property.GetElementType()?.GetValueConverter(), property.GetElementType()?.GetProviderClrType()))
                .FirstOrDefault(cut => cut is not null);

        return mapping.Converter is { } converter && Held(value, property.ClrType) is { } held ? Of(held, property.ClrType, converter, property.GetValueConverter(), property.GetProviderClrType()) : null;

        static Cut? Of(object held, Type type, ValueConverter converter, ValueConverter? stated, Type? provider)
        {
            if (!IsNumber(converter.ProviderClrType)) return null;

            // What HasConversion<T>() has made of the two types, and otherwise the converter somebody wrote.
            var isOfEFCore = stated is null || stated.GetType() is { IsGenericType: true } made && made.GetGenericTypeDefinition() == typeof(CastingConverter<,>);
            var to         = isOfEFCore ? stated?.ProviderClrType ?? provider ?? converter.ProviderClrType : converter.ProviderClrType;

            Func<object?, object?>? own = IsEnum(Conversions.Peel(converter.ConvertToProviderExpression.Body).Core.Type)                ? value => Read(converter, value)
                                        : isOfEFCore                                                                                  ? IsNumber(type) ? value => value : null
                                        : IsNumber(stated!.ProviderClrType) && Bare(stated.ProviderClrType) != Bare(converter.ProviderClrType) ? stated.ConvertToProvider
                                        :                                                                                               null;
            return own?.Invoke(held) is { } number ? Asked(number, to, () => converter.ConvertToProvider(held), stored => own(converter.ConvertFromProvider(stored))) : null;
        }

        static Cut? Asked(object own, Type to, Func<object?> stored, Func<object?, object?> back)
        {
            // Reading a value back runs the consumer's code, which may refuse what the column makes of it.
            try
            {
                var written = stored();
                return own is decimal exact && written is double or float && IsWrittenAs(exact, written) ? null
                     : back(written) is var read && own.Equals(read)                                    ? null
                     :                                                                                    new Cut(own, Bare(to), read, null);
            }
            catch (Exception thrown)
            {
                return new Cut(own, Bare(to), null, (thrown is TargetInvocationException { InnerException: { } inner } ? inner : thrown).Message);
            }
        }

        // A decimal in a column of floats comes back by its digits too, 0.1 for 0.1m. By the conversion back alone .NET 11 makes 0.1000000000000000055511151231 of
        // that double, where .NET 10 made 0.1, and 96 of 100 amounts of money would be refused, the pair in all but name (#766). What the conversion does give
        // back, that number itself, is found by its row as any other.
        static bool IsWrittenAs(decimal exact, object written)
            => decimal.TryParse(((IFormattable)written).ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var digits) && digits == exact;

        // The enum a converter stores, of a value of the property: the property itself, or the member of a value object.
        static object? Read(ValueConverter converter, object? value)
        {
            var conversion = converter.ConvertToProviderExpression;
            return value is null ? null : System.Linq.Expressions.Expression.Lambda(Conversions.Peel(conversion.Body).Core, conversion.Parameters).Compile().DynamicInvoke(value);
        }

        static Type Bare(Type type) => Nullable.GetUnderlyingType(type) ?? type;
        static bool IsEnum(Type type) => Bare(type).IsEnum;
        static bool IsNumber(Type type) => !IsEnum(type) && Conversions.IsNumber(type);
    }

    // C# orders an enum by its numbers. What the column holds is asked, so that the member of a value object that is
    // the whole column is asked as the enum it is; one stored as its number or its name is none there, and
    // KeepsOrder judges it.
    public override string? WhyNotOrdered(string path, SqlSpelling spelling)
        => StoredAs(path) is { IsEnum: true } && Mapping(Scalar(path).Property) is RelationalTypeMapping mapping ? spelling.WhyNotOrdered(mapping.StoreType) : null;

    private bool IsMember(string path) => PropertyPaths.Walk(entityType, path, Mapping).JsonNames.Count > 0;

    // An integer stored as a floating-point number has a converter that is not known to keep its
    // values, and is refused beside anything already (RequireReadAsStored).
    public override string? StoreTypeWithAnotherText(string path)
    {
        var (property, _) = Scalar(path);
        if (Mapping(property) is not RelationalTypeMapping column) return null;

        var stored = Nullable.GetUnderlyingType(column.Converter?.ProviderClrType ?? column.ClrType) ?? column.Converter?.ProviderClrType ?? column.ClrType;
        return stored == typeof(decimal) && HasAScale(column.StoreType) ? column.StoreType : null;

        // numeric(18,2) and not numeric(20,0), numeric or bigint.
        static bool HasAScale(string storeType)
            => storeType.IndexOf(',') is > 0 and var comma && storeType[(comma + 1)..].Trim(' ', ')') is not "0";
    }

    public override bool IsColumn(string path)
        => PropertyPaths.Walk(entityType, path, Mapping) is { Property: not null, JsonNames.Count: 0 };

    // A column of a derived type is NULL in the rows of every other type, as CanBeNull says, and
    // where the entity type is the optional end of a shared table its columns are NULL in the
    // rows that hold the other type alone. EF Core's query asks the column (ColumnExpression's
    // IsNullable), which is this rule of its own. Of a member of a JSON document no table says
    // that it is there: a document written before the class got the property lacks its key. EF
    // Core's query takes the model's word for it and drops the test; the index keeps the rows it had.
    public override bool? CanBeNullInTheTable(string path)
        => CanBeNull(path) is true
           || PropertyPaths.Walk(entityType, path, Mapping) is { Property: { } property } walked
              && (walked.JsonNames.Count > 0 || property.GetMappedStoreObjects(StoreObjectType.Table).Any(table => property.IsColumnNullable(table)));

    /// <summary>Refuses a path that names no property of the entity type, by the resolver's own walk.</summary>
    public void Require(string path) => PropertyPaths.Walk(entityType, path, Mapping);

    private CoreTypeMapping? Mapping(IReadOnlyProperty property)
        => property.FindTypeMapping() ?? mappings?.FindMapping((IProperty)property);

    private (IReadOnlyProperty Property, IReadOnlyList<IReadOnlyComplexProperty> Through) Find(string path)
        => PropertyPaths.Find(entityType, path, Mapping);

    /// <summary>The property a path ends at, and the member its converter stores where the path ends at that.</summary>
    private (IReadOnlyProperty Property, PropertyPaths.StoredMember? Stored) Scalar(string path)
    {
        var walked = PropertyPaths.Walk(entityType, path, Mapping);
        return (walked.Property ?? Find(path).Property, walked.Stored);
    }
}
