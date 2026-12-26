using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Resolution.Internal;

/// <summary>
/// The refusal of a path whose property has no column in the table a declaration is resolved in.
/// It is the <see cref="InvalidOperationException" /> the contract says, and carries its path:
/// the planner asks a table on purpose where an entity is split over tables, and has to tell
/// this refusal from every other one.
/// </summary>
internal static class MissingColumn
{
    private const string Key = "CodoMetis.SchemaKit.PathWithoutColumn";

    public static InvalidOperationException Refusal(string message, string path)
    {
        var refusal = new InvalidOperationException(message);
        refusal.Data[Key] = path;
        return refusal;
    }

    /// <summary>The path, when the exception is this refusal; else null.</summary>
    public static string? PathOf(Exception exception) => exception.Data[Key] as string;
}


/// <summary>
/// A derived entity type named in a property path (#85, decided by the maintainer on
/// 2026-12-21): the type's full name as EF Core names it, in parentheses, before the property
/// names, <c>(Shop.Stay).GuestId</c>. A declaration sits on the type that owns the table (#82),
/// and this is how it reads a column only a derived type that shares the table has. The name is
/// the same text in a configured model and in its compiled snapshot, on every provider, where a
/// short name may be two types of one hierarchy.
/// </summary>
internal static class DerivedType
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, string> Names = new();

    /// <summary>The type and the property names of a path that names a derived type; null for any other path.</summary>
    public static (string Type, string Names)? Split(ReadOnlySpan<char> path)
    {
        // A property name holds no parenthesis, and an entity type's name none either (a tuple
        // is System.ValueTuple<…> to EF Core), so the type ends at the last ").".
        if (path.IsEmpty || path[0] != '(') return null;
        var end = path.LastIndexOf(").");
        return end < 0 ? null : (path[1..end].ToString(), path[(end + 2)..].ToString());
    }

    /// <summary>
    /// The name EF Core gives an entity type of this CLR type, which a model and its snapshot
    /// share: asked of a model builder with no conventions, so that the rule is EF Core's own.
    /// A lambda that reads a derived type's property becomes a path where it is written, before
    /// any model exists.
    /// </summary>
    public static string NameOf(Type type)
        => Names.GetOrAdd(type, static clr => new ModelBuilder().Entity(clr).Metadata.Name);

    /// <summary>
    /// The derived type a path names, matched whole against the entity type's derived types:
    /// one that shares its table. Anything else is refused with both types named.
    /// </summary>
    public static IReadOnlyEntityType Find(IReadOnlyEntityType entityType, string path, string name)
    {
        if (name == entityType.Name)
            throw new InvalidOperationException(SchemaKitStrings.PathNamesTheDeclaringType(entityType.ShortName(), path, name));

        var derived = entityType.GetDerivedTypes().FirstOrDefault(type => type.Name == name)
                      ?? throw new InvalidOperationException(SchemaKitStrings.PathNamesNoDerivedType(entityType.ShortName(), path, name));

        // Where a derived type has a table of its own (TPT, TPC), its property's column is in that
        // table and not in the one a declaration on this type lands on.
        if (derived.GetTableName() is not { } table || table != entityType.GetTableName() || derived.GetSchema() != entityType.GetSchema())
            throw new InvalidOperationException(SchemaKitStrings.PathNamesATypeOfAnotherTable(entityType.ShortName(), path, derived.ShortName()));

        return derived;
    }
}

/// <summary>
/// The kernel's resolver: one declaration's paths and templates, turned into the SQL of one table.
/// </summary>
/// <remarks>
/// <para>
/// It reads metadata only: properties, complex properties and the column a property has in the
/// table. That is what a configured model and a model snapshot have in common, and the reason both
/// sides of a diff get the same answer from the same code. A snapshot rebuilds every type as a
/// property bag and keeps no converter, so the one rule that asks a CLR type has a second form for
/// it (<see cref="PropertyPaths" />).
/// </para>
/// <para>
/// How a path becomes SQL is the resolution epoch <see cref="ResolutionEpoch.Current" />. A change
/// to what any method here returns for an input it accepted before is a new epoch, not a fix.
/// </para>
/// </remarks>
internal sealed class ModelSchemaResolver : TableResolver
{
    private readonly IReadOnlyEntityType _entityType;
    private readonly StoreObjectIdentifier _storeObject;
    private readonly ISchemaRenames? _renames;
    private readonly TableRef _ownTable;
    private readonly bool _suffixed;
    private readonly IRelationalTypeMappingSource _mappings;

    /// <param name="entityType">The entity type the declaration is on.</param>
    /// <param name="table">The table, as the entity type's own model names it.</param>
    /// <param name="dialect">The dialect.</param>
    /// <param name="mappings">The provider's type mappings, for a member of a JSON document in a model that holds none yet.</param>
    /// <param name="renames">
    /// For the source side of a diff whose objects follow EF Core's renames: the table and its
    /// columns are answered as the target model names them. Null to resolve a model as it is.
    /// </param>
    /// <param name="suffixed">
    /// For a copy of a declaration on a table of a derived type, when its name is taken beyond the
    /// table: a name the declaration states gets the table's name behind it.
    /// </param>
    public ModelSchemaResolver(
        IReadOnlyEntityType entityType,
        StoreObjectIdentifier table,
        ISchemaDialect dialect,
        IRelationalTypeMappingSource mappings,
        ISchemaRenames? renames = null,
        bool suffixed = false)
    {
        _mappings = mappings;
        _entityType = entityType;
        _storeObject = table;
        _renames = renames;
        _suffixed = suffixed;
        Dialect = dialect;
        _ownTable = new TableRef(table.Schema is null ? null : dialect.Identifier(table.Schema), dialect.Identifier(table.Name));
        Table = renames?.Forward(_ownTable) ?? _ownTable;
        DefaultSchema = DefaultSchemas.Of(entityType.Model, dialect);
    }

    public override TableRef Table { get; }

    public override Identifier? DefaultSchema { get; }

    // A default name is built from what the model itself calls its table and its columns. Under a
    // rename the object's SQL takes the new names and its name does not, so that it differs from
    // the target's in the name alone: a rename of the object, not another object.
    private protected override TableRef NamedAfter => _ownTable;

    // One declaration on a TPC type is an object in each table of the hierarchy below it, and a
    // name that is taken in the schema can be only one of them. The declaring type's own table
    // keeps the name, and a derived type's copy has its table's name behind it, as 5.x named it.
    private protected override string Declared(string name) => _suffixed ? $"{name}_{_ownTable.Name.Name}" : name;

    public override ISchemaDialect Dialect { get; }

    public override SqlFragment Column(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!IsPropertyPath(path))
            throw new InvalidOperationException(SchemaKitStrings.NotAPropertyPath(_entityType.ShortName(), path));

        return Resolve(path, ColumnRole.Key).Fragment;
    }

    public override string StoreType(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!IsPropertyPath(path))
            throw new InvalidOperationException(SchemaKitStrings.NotAPropertyPath(_entityType.ShortName(), path));

        var walked = PropertyPaths.Walk(_entityType, path);
        if (walked.Document is not null) return JsonStoreType(walked, path);

        // Asked of the declared property in this table, as its column is. A snapshot holds the type
        // as an annotation and a configured model computes it from the mapping: one answer.
        return walked.Property!.GetColumnType(_storeObject)
               ?? throw MissingColumn.Refusal(SchemaKitStrings.PathHasNoColumn(_entityType.ShortName(), path, _ownTable.ToString()), path);
    }

    public override string? Collation(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!IsPropertyPath(path))
            throw new InvalidOperationException(SchemaKitStrings.NotAPropertyPath(_entityType.ShortName(), path));

        // A member of a JSON document, and the document itself, are no column of their own: the
        // database holds no collation for either, and nothing states one. A member the model
        // gives a collation anyway is refused, on the model and on its snapshot, which keeps
        // the annotation: answered null, the model would say one thing and the answer another.
        // The path is walked either way, so a path that names nothing is refused.
        var walked = PropertyPaths.Walk(_entityType, path);
        if (walked.Document is not null)
        {
            return walked.Property?.FindAnnotation(RelationalAnnotationNames.Collation)?.Value is string stated
                ? throw new InvalidOperationException(SchemaKitStrings.JsonMemberStatesACollation(_entityType.ShortName(), path, stated))
                : null;
        }

        // Asked of the declared property in this table, as its type is. Only what the property
        // states: a collation the model states for the database is the database's, which a
        // column without one of its own does not name (Relational:Collation on the model). A
        // snapshot holds the property's annotation as the model has it: one answer.
        var property = walked.Property!;
        if (property.GetColumnName(_storeObject) is null)
            throw MissingColumn.Refusal(SchemaKitStrings.PathHasNoColumn(_entityType.ShortName(), path, _ownTable.ToString()), path);

        return property.GetCollation(_storeObject);
    }

    public override SqlFragment Template(SqlTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);

        SqlText sql = new();
        StringBuilder token = new();
        List<Dependency> reads = [];
        List<SchemaDiagnostic> findings = [];

        // What a package wrote of it, for the checks of a statement (SqlFragment.Own).
        StringBuilder written = new();
        var byHand = false;

        foreach (var segment in WithoutTerminators(template.Segments, Dialect.StatementTerminator))
        {
            switch (segment)
            {
                // What the kernel or a package wrote behind SQL written by hand, a parenthesis
                // that closes it, is not to be in a comment that SQL ends with (#546).
                case SqlSegment.Text text:
                    sql.Append(text.Sql);
                    written.Append(text.Sql);
                    token.Append(text.Sql);
                    break;

                case SqlSegment.Raw raw:
                    sql.AppendByHand(raw.Sql);
                    written.Append('?');
                    token.Append(raw.Sql);
                    byHand = true;
                    break;

                case SqlSegment.Column path:
                    var (fragment, own) = Resolve(path.Path, ColumnRole.Expression);

                    // A member of a JSON document is an expression, and what stands around a
                    // placeholder was written for a column: in parentheses it is one operand
                    // whatever the operators beside it bind to. A column right behind SQL
                    // written by hand is that SQL's own, in a comment of it too.
                    sql.AppendWithin(fragment.IsColumn ? fragment.Text : $"({fragment.Text})");
                    token.Append(own);
                    findings.AddRange(fragment.Findings);
                    written.Append('?');
                    foreach (var read in fragment.Dependencies)
                    {
                        if (!reads.Contains(read)) reads.Add(read);
                    }

                    break;
            }
        }

        // A column named in SQL written by hand is invisible here, and no scan of SQL can prove
        // there is none. So such SQL is taken to read every column, beside the ones it names by a path.
        if (byHand) reads.Add(new Dependency.WholeTable(Table));

        return new SqlFragment(sql.ToString(), [.. reads], NameTokens.Of(token.ToString()), comment: sql.Comment, findings: [.. findings], own: written.ToString());
    }

    /// <summary>
    /// The segments without a statement terminator at the end of SQL written by hand, wherever in
    /// the template that SQL stands (<see cref="SqlComments.Terminators" />). A server that is
    /// handed such SQL within a statement of its own took one there, so snapshots hold it, and the
    /// kernel takes no statement that brings its own: left on, neither the object nor the way back
    /// to it could be scaffolded (#511, #545).
    /// </summary>
    /// <remarks>
    /// The declaration keeps what was written. SQL that is nothing but terminators is left as it
    /// is, for <see cref="SchemaSql" /> or the server to refuse: without it a condition would be
    /// none, and its index one over every row, in a migration that applies.
    /// </remarks>
    private static List<SqlSegment> WithoutTerminators(IReadOnlyList<SqlSegment> template, string terminator)
    {
        List<SqlSegment> segments = [];
        for (var at = 0; at < template.Count;)
        {
            if (template[at] is SqlSegment.Text)
            {
                segments.Add(template[at++]);
                continue;
            }

            // SQL written by hand is one text with the columns it names by a path, up to a
            // package's text or the end: a comment may hold a column.
            var byHand = template.Skip(at).TakeWhile(segment => segment is not SqlSegment.Text).ToList();
            at += byHand.Count;

            var whole = string.Concat(byHand.Select(segment => segment is SqlSegment.Raw raw ? raw.Sql : "?"));
            var ranges = SqlComments.Terminators(whole, terminator);
            var start = 0;
            foreach (var segment in byHand)
            {
                if (segment is not SqlSegment.Raw raw)
                {
                    segments.Add(segment);
                    start++;
                    continue;
                }

                var end = start + raw.Sql.Length;
                List<(int, int)> own = [.. ranges.Where(range => range.Start < end && range.End > start).Select(range => (Math.Max(range.Start, start) - start, Math.Min(range.End, end) - start))];
                var kept = SqlComments.Cut(raw.Sql, own);

                // A column and nothing but a terminator behind it is the column.
                if (own.Count == 0 || !string.IsNullOrWhiteSpace(kept)) segments.Add(new SqlSegment.Raw(kept));
                start = end;
            }
        }

        return segments;
    }

    /// <summary>
    /// A path as SQL, and what a default name takes for it. A property with a column is that
    /// column; a complex property mapped to JSON is the column that holds the document; anything
    /// inside a document is what the dialect writes for a member, and reads the document's column.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="role">How a plain column is read: by itself, or within a template.</param>
    private (SqlFragment Fragment, string Own) Resolve(string path, ColumnRole role)
    {
        var walked = PropertyPaths.Walk(_entityType, path);
        if (walked.Document is null)
        {
            var own = walked.Property!.GetColumnName(_storeObject)
                      ?? throw MissingColumn.Refusal(SchemaKitStrings.PathHasNoColumn(_entityType.ShortName(), path, _ownTable.ToString()), path);
            var column = Forwarded(own);
            return (new SqlFragment(Dialect.Delimit(column), [new Dependency.Column(Table, column, role)], own, isColumn: true, findings: Of(column)), own);
        }

        // The document is in the tables it is mapped to and no other. Asked only of its container
        // column, a member had a column in every table of a split entity, and an index that also
        // read the second table's column landed there, where the document is not (#243).
        var ownContainer = (walked.Document.GetMappedStoreObjects(StoreObjectType.Table).Contains(_storeObject)
                               ? walked.Document.ComplexType.GetContainerColumnName()
                               : null)
                           ?? throw MissingColumn.Refusal(SchemaKitStrings.PathHasNoColumn(_entityType.ShortName(), path, _ownTable.ToString()), path);
        var container = Forwarded(ownContainer);

        // The document itself: a column like any other, of the document's type.
        if (walked.JsonNames.Count == 0)
            return (new SqlFragment(Dialect.Delimit(container), [new Dependency.Column(Table, container, role)], ownContainer, isColumn: true, findings: Of(container)), ownContainer);

        var member = new JsonMember(container, [.. walked.JsonNames], KindOf(walked), JsonStoreType(walked, path), MappingOf(walked, path));
        var written = Dialect.JsonMember(member, Sql);
        if (TypeOfTheSnapshot(walked, member, written) is { } snapshotType)
            written = written.WithFinding(new SchemaDiagnostic.JsonMemberTypeNotKept(_entityType.Name, path, member.StoreType, snapshotType, usedBy: []));

        // The document's column and the names, never the SQL: a member rendered differently is
        // still the same name. It is read as an expression wherever it stands, since that is what
        // it is to the database: a document's column that is dropped takes an index with it, and
        // is held by a constraint, as any expression's column is.
        var token = ownContainer + string.Concat(walked.JsonNames);
        return (new SqlFragment(written.Text, [new Dependency.Column(Table, container, ColumnRole.Expression)], token, findings: written.Findings), token);
    }

    private static ValueList<SchemaDiagnostic> Of(Identifier name) => name.Finding is { } finding ? [finding] : [];

    private Identifier Forwarded(string own)
    {
        var column = Dialect.Identifier(own);
        return _renames?.Forward(_ownTable, column) ?? column;
    }

    private static JsonMemberKind KindOf(PropertyPaths.Walked walked) => walked.Property switch
    {
        { IsPrimitiveCollection: true } => JsonMemberKind.Collection,
        not null                        => JsonMemberKind.Scalar,
        null                            => walked.Through[^1].IsCollection ? JsonMemberKind.Collection : JsonMemberKind.Document,
    };

    // A member's own type for a scalar, as its mapping states it. A nested document and a
    // collection are of the document's type: what is taken out of one is one. A type stated for a
    // collection is the one it would have as a column, and never reaches the SQL.
    private string JsonStoreType(PropertyPaths.Walked walked, string path)
        => MappingOf(walked, path)?.StoreType
           ?? walked.Document!.ComplexType.GetContainerColumnType()
           ?? _mappings.FindMapping(typeof(JsonTypePlaceholder))?.StoreType
           ?? throw new InvalidOperationException(SchemaKitStrings.JsonMemberWithoutAMapping(_entityType.ShortName(), path));

    // The type a member has to the snapshot of this model, where the dialect writes another member of
    // it than of the model's own; null where the two are one. A snapshot has no converters: it holds
    // a converted member in the type the converter writes, with the type that was stated and without
    // what the converter adds to it, numeric(20,0) for a long stored as a numeric. And it holds no
    // scale of 0, with a converter or without: EF Core writes HasPrecision(12, 0) as
    // HasPrecision(12). The model would then differ from its own snapshot in every migration
    // (issue 553). A snapshot itself holds what it was read from, and answers null.
    private string? TypeOfTheSnapshot(PropertyPaths.Walked walked, JsonMember member, SqlFragment written)
    {
        if (walked.Property is not { } property || member.Mapping is not { } mapping) return null;

        var held = mapping.Converter?.ProviderClrType ?? property.ClrType;
        var type = Nullable.GetUnderlyingType(held) ?? held;
        var scale = property.GetScale() is 0 ? null : property.GetScale();
        var stated = property.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value as string;
        var kept = Mapped(() => _mappings.FindMapping(
            type, stated, keyOrIndex: false, property.IsUnicode(), property.GetMaxLength(), rowVersion: false, property.IsFixedLength(), property.GetPrecision(), scale));

        // None at all is a snapshot nothing can be resolved from.
        if (kept is null) return stated ?? type.Name;
        if (kept.StoreType == member.StoreType) return null;

        try
        {
            return Dialect.JsonMember(member with { StoreType = kept.StoreType, Mapping = kept }, Sql).Equals(written) ? null : kept.StoreType;
        }
        catch (InvalidOperationException)
        {
            // A type the dialect writes into no statement: the snapshot could not be read.
            return kept.StoreType;
        }
    }

    // Npgsql's mapping source throws out of a constructor it calls by reflection for a type it cannot
    // make a mapping of, bytes as an integer[]: none, as any other provider answers.
    private static RelationalTypeMapping? Mapped(Func<RelationalTypeMapping?> find)
    {
        try
        {
            return find();
        }
        catch (System.Reflection.TargetInvocationException)
        {
            return null;
        }
    }

    // The mapping of a scalar. A collection has none here: its type as a column is asked of the
    // provider for a list, and a snapshot holds the member as a string, which Npgsql's
    // mapping source throws for (issue 553).
    private RelationalTypeMapping? MappingOf(PropertyPaths.Walked walked, string path)
    {
        if (walked.Property is not { IsPrimitiveCollection: false } property) return null;

        // A member's type is its mapping's, which is of the column type where one was stated: a
        // snapshot keeps that annotation as it keeps the facets (issue 553), so both sides of a
        // diff answer alike, and the provider's queries cast to it. A model that was never
        // initialized, a snapshot as it is compiled, holds no mapping yet, and the provider's
        // mapping source is asked for the one it would get.
        return property.FindRelationalTypeMapping() ?? Mapped(() => _mappings.FindMapping((IProperty)property))
               ?? throw new InvalidOperationException(SchemaKitStrings.JsonMemberWithoutAMapping(_entityType.ShortName(), path));
    }

    /// <summary>
    /// Dotted segments, each a letter or an underscore followed by letters, digits and underscores;
    /// or such segments behind a derived entity type's full name in parentheses,
    /// <c>(Shop.Stay).GuestId</c> (#85). A segment holds no parenthesis, so the type ends at the
    /// last <c>).</c>. No name EF Core gives an entity type holds a parenthesis (a tuple is
    /// <c>System.ValueTuple&lt;…&gt;</c>), a brace, a quote or a line break.
    /// </summary>
    internal static bool IsPropertyPath(ReadOnlySpan<char> text)
    {
        if (DerivedType.Split(text) is var (type, rest))
            return type.Length > 0 && type.AsSpan().IndexOfAny("(){}'\"\n\r") < 0 && IsPlainPath(rest);

        return IsPlainPath(text);
    }

    private static bool IsPlainPath(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return false;

        var start = true;
        foreach (var ch in text)
        {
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
}

/// <summary>
/// A property path against an entity type: what the resolver resolves a column from, and what the
/// binder reads a column's facts from. One walk, so that the two cannot disagree on what a path names.
/// </summary>
internal static class PropertyPaths
{
    /// <summary>
    /// What a path names: a scalar property, or a complex property mapped to a JSON document, and
    /// the way there.
    /// </summary>
    /// <param name="Property">The scalar property the path ends at; null when it ends at a document or a collection.</param>
    /// <param name="Through">The complex properties on the path, the last one included when the path ends at one.</param>
    /// <param name="Document">The complex property mapped to a JSON column that the path enters or ends at; null for a path outside any.</param>
    /// <param name="JsonNames">The names below the document, as the JSON has them; empty when the path is the document itself.</param>
    /// <param name="Stored">
    /// Where the path ends one step past the property, at the member its converter stores
    /// (<c>Email.Value</c>): that member, as the converter has it. Null for a path that ends at
    /// the property, and on a snapshot, which has no converter.
    /// </param>
    public sealed record Walked(
        IReadOnlyProperty? Property,
        IReadOnlyList<IReadOnlyComplexProperty> Through,
        IReadOnlyComplexProperty? Document,
        IReadOnlyList<string> JsonNames,
        StoredMember? Stored = null)
    {
        /// <summary>
        /// The derived entity type the path names its property on (#85), which shares the
        /// declaring type's table: its column is NULL for the rows of every other type there.
        /// Null for a path on the declaring type's own properties.
        /// </summary>
        public IReadOnlyEntityType? Derived { get; init; }
    }

    /// <summary>The member a converter stores and nothing else, as its own expression has it.</summary>
    /// <param name="Conversion">The converter's expression: the member, under the conversions that keep it one.</param>
    /// <param name="Access">The member in that expression.</param>
    public sealed record StoredMember(LambdaExpression Conversion, MemberExpression Access)
    {
        /// <summary>The member's type, which is what a lambda compares when it reads the member.</summary>
        public Type Type => Access.Type;

        /// <summary>
        /// What the converter stores for a value of the member: the conversions it has around the
        /// member, done to the value. An enum behind a converter to the enum is stored as its
        /// number, by a conversion EF Core adds; the member's value is the enum.
        /// </summary>
        public object? Of(object value)
            => Expression.Lambda(new InPlaceOf(Access, Expression.Constant(value, Access.Type)).Visit(Conversion.Body)!).Compile().DynamicInvoke();

        private sealed class InPlaceOf(Expression access, Expression value) : ExpressionVisitor
        {
            public override Expression? Visit(Expression? node) => ReferenceEquals(node, access) ? value : base.Visit(node);
        }
    }

    /// <summary>
    /// Walks the path through complex properties to a scalar property. The property that is found is
    /// the declared one, and its column is asked of it: a column looked up by name in the table
    /// could be another property's.
    /// </summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <param name="mapping">Where a property's mapping comes from; null to ask the property.</param>
    /// <returns>The property, and the complex properties the path goes through.</returns>
    public static (IReadOnlyProperty Property, IReadOnlyList<IReadOnlyComplexProperty> Through) Find(
        IReadOnlyEntityType entityType, string path, Func<IReadOnlyProperty, CoreTypeMapping?>? mapping = null)
    {
        var walked = Walk(entityType, path, mapping);
        return walked.Property is { } property
            ? (property, walked.Through)
            : throw new InvalidOperationException(SchemaKitStrings.PathEndsOnDocument(entityType.ShortName(), path));
    }

    /// <summary>
    /// The same walk, for a path that may go into a JSON document or end at one. A complex
    /// property mapped to a JSON column starts a document, and what is below it is named as the
    /// JSON names it.
    /// </summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <param name="mapping">Where a property's mapping comes from; null to ask the property.</param>
    public static Walked Walk(IReadOnlyEntityType entityType, string path, Func<IReadOnlyProperty, CoreTypeMapping?>? mapping = null)
    {
        if (DerivedType.Split(path) is not var (type, rest))
            return Walk(entityType, entityType, path, "", path, mapping);

        var derived = DerivedType.Find(entityType, path, type);
        return Walk(entityType, derived, rest, path[..(path.Length - rest.Length)], path, mapping) with { Derived = derived };
    }

    /// <param name="entityType">The entity type the declaration is on, which messages name.</param>
    /// <param name="start">Where the property names start: the entity type, or a derived type the path names.</param>
    /// <param name="propertyNames">The property names.</param>
    /// <param name="prefix">What stands before the names in the path: the derived type in parentheses and a dot, or nothing.</param>
    /// <param name="path">The whole path, as messages name it.</param>
    /// <param name="mapping">Where a property's mapping comes from; null to ask the property.</param>
    private static Walked Walk(
        IReadOnlyEntityType entityType, IReadOnlyEntityType start, string propertyNames, string prefix, string path, Func<IReadOnlyProperty, CoreTypeMapping?>? mapping)
    {
        var segments = propertyNames.Split('.');
        IReadOnlyTypeBase current = start;
        List<IReadOnlyComplexProperty> through = [];
        IReadOnlyComplexProperty? document = null;
        List<string> names = [];

        Walked Scalar(IReadOnlyProperty property, StoredMember? stored = null)
        {
            if (document is not null) names.Add(property.GetJsonPropertyName() ?? property.Name);
            return new Walked(property, through, document, names, stored);
        }

        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var complex = current.FindComplexProperty(segment);

            if (i == segments.Length - 1)
            {
                if (current.FindProperty(segment) is { } property) return Scalar(property);

                // A document as a whole, or a document or a collection inside one. A complex
                // property that is spread over columns of its own has no one column to be.
                if (complex is not null && (document is not null || IsJson(complex)))
                {
                    through.Add(complex);
                    if (document is null) document = complex;
                    else names.Add(complex.GetJsonPropertyName() ?? complex.Name);
                    return new Walked(null, through, document, names);
                }

                throw new InvalidOperationException(complex is not null
                    ? SchemaKitStrings.PathEndsOnComplexProperty(entityType.ShortName(), path, NullTest([.. through, complex], prefix, ReferenceEquals(start, entityType) ? null : start))
                    : SchemaKitStrings.PathNotFound(entityType.ShortName(), path, segment, current.ShortName()));
            }

            if (complex is not null)
            {
                // An element of a collection has no one value in a row. A snapshot, whose complex
                // types are property bags, is read: 5.x wrote such a path of a filter's as it writes
                // any member, "Doc" #>> '{Pages,No}', which is null in every row, and the server
                // took the index (issue 545).
                if (complex.IsCollection && !complex.ComplexType.IsPropertyBag)
                    throw new InvalidOperationException(SchemaKitStrings.PathThroughCollection(entityType.ShortName(), path, segment));

                if (document is not null) names.Add(complex.GetJsonPropertyName() ?? complex.Name);
                else if (IsJson(complex)) document = complex;

                through.Add(complex);
                current = complex.ComplexType;
                continue;
            }

            // Whether the property has a converter that names no member at all. Only the last step
            // of a path is asked: anything longer is refused whatever the converter is.
            var unnamed = false;
            UnaryExpression? changed = null;
            if (i == segments.Length - 2 && current.FindProperty(segment) is { } scalar && ConvertedMember(current, scalar, segments[i + 1], mapping, out unnamed, out changed, out var stored))
                return Scalar(scalar, stored);

            throw new InvalidOperationException(current.FindProperty(segment) is null
                ? SchemaKitStrings.PathNotFound(entityType.ShortName(), path, segment, current.ShortName())
                : unnamed
                    ? SchemaKitStrings.PathPastConverterWithoutMember(entityType.ShortName(), path, segment, segments[i + 1], prefix + string.Join('.', segments[..(i + 1)]))
                    : changed is not null
                        ? SchemaKitStrings.PathPastConvertedMember(entityType.ShortName(), path, segment, segments[i + 1], prefix + string.Join('.', segments[..(i + 1)]), changed.Operand.Type, changed.Type)
                        : SchemaKitStrings.PathPastScalar(entityType.ShortName(), path, segment, segments[i + 1]));
        }

        throw new InvalidOperationException(SchemaKitStrings.NotAPropertyPath(entityType.ShortName(), path));

        static bool IsJson(IReadOnlyComplexProperty complex) => complex.IsCollection || complex.ComplexType.GetContainerColumnName() is not null;
    }

    /// <summary>
    /// What a consumer writes to ask whether a complex property spread over columns of its own
    /// is null (#279): what EF Core's own query tests for <c>x.Place.HasValue</c> and
    /// <c>x.Place != null</c>. That is the complex type's discriminator where it has one, which
    /// no lambda names and SQL with its path does, and otherwise the first of its properties
    /// that has to have a value, in the order the model keeps them, which is by name: a member
    /// that can itself be null selects other rows, and another required one the same rows under
    /// a condition no query has. Null where the property cannot be null. EF Core refuses an
    /// optional complex property that has neither, so there is always one.
    /// </summary>
    /// <param name="chain">The complex properties of the path, the one it ends on last.</param>
    /// <param name="prefix">The derived type the path names, in parentheses and with a dot, or nothing (#85).</param>
    /// <param name="derived">That derived type, which a lambda reaches by a cast; null where the path names none.</param>
    internal static NullTestAdvice? NullTest(IReadOnlyList<IReadOnlyComplexProperty> chain, string prefix = "", IReadOnlyEntityType? derived = null)
    {
        var complex = chain[^1];
        if (!complex.IsNullable)
            return null;

        var path = prefix + string.Join('.', chain.Select(step => step.Name));
        if (complex.ComplexType.FindDiscriminatorProperty() is { } discriminator)
            return new NullTestAdvice.Discriminator($"{path}.{discriminator.Name}");

        if (complex.ComplexType.GetProperties().FirstOrDefault(p => !p.IsNullable && !p.IsShadowProperty()) is not { } member)
            return null;

        // The member as C# reaches it: past a struct that can be null through its Value, past a
        // class that can be null with the operator that says it is not.
        var access = string.Join('.', chain.Select(step => step.Name + (!step.IsNullable ? ""
            : Nullable.GetUnderlyingType(step.ClrType) is not null ? "!.Value" : "!")));
        return new NullTestAdvice.Member($"{(derived is null ? "x" : $"(({derived.ShortName()})x)")}.{access}.{member.Name}");
    }

    /// <summary>What a refusal names for a null test on a complex property.</summary>
    internal abstract record NullTestAdvice
    {
        /// <summary>The member to test with <c>!= null</c> and <c>== null</c>, as C# reaches it.</summary>
        public sealed record Member(string Access) : NullTestAdvice;

        /// <summary>The path of the discriminator, which SQL tests.</summary>
        public sealed record Discriminator(string Path) : NullTestAdvice;
    }

    /// <summary>
    /// Whether <c>Property.Member</c> is the property's whole column: the property has a converter
    /// that stores that member and nothing else, as <c>Email.Value</c> is with
    /// <c>HasConversion(e => e.Value, …)</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The converter's own expression is asked. The member's type alone was the rule once, and
    /// <c>Email.Domain</c>, a string like <c>Email.Value</c>, named the whole address: a unique
    /// index declared on the domain was built on the column and let two addresses of one domain
    /// in (issue 222). A converter that computes what it stores, or calls a method for it, names
    /// no member, and a path through it is refused. That is how a library writes one it
    /// generates, so the refusal then says what a consumer who cannot rewrite the converter does
    /// (issue 248): <paramref name="unnamed" /> tells the two refusals apart.
    /// </para>
    /// <para>
    /// A snapshot has neither the CLR type nor the converter: it keeps the property as an indexer
    /// property of the stored type. There the member is taken as it is, since the path was checked
    /// against the configured model when the snapshot was written. Refusing it would let the first
    /// <c>migrations add</c> pass and fail every diff after it.
    /// </para>
    /// <para>
    /// A conversion around the member was taken off whatever it was, and
    /// <c>r => (int)r.Value</c> over a decimal counted as a converter written as <c>Value</c>.
    /// A value compared with the member is written as it is, so <c>x.Rating.Value == 2.5m</c>
    /// was stored as <c>{Rating.Value} = 2.5</c> against a column that holds 2, which is true of
    /// no row where the lambda is true of every rating of 2.5 (issue 272). Such a converter is
    /// one that is written otherwise: <paramref name="changed" /> is its conversion, and the
    /// refusal names the comparison on the property, which the mapping writes as the column
    /// stores it. <see cref="Conversions.KeepsTheMember" /> says which conversions leave the member the
    /// column's value. An enum is not asked: the model writes a value compared with it through
    /// the same conversions (issue 262), and EF Core puts one to the column's number there
    /// itself, a narrower one for a <c>smallint</c>.
    /// </para>
    /// </remarks>
    private static bool ConvertedMember(
        IReadOnlyTypeBase declaring, IReadOnlyProperty property, string member, Func<IReadOnlyProperty, CoreTypeMapping?>? mapping,
        out bool unnamed, out UnaryExpression? changed, out StoredMember? found)
    {
        unnamed = false;
        changed = null;
        found = null;

        var converter = (mapping?.Invoke(property) ?? property.FindTypeMapping())?.Converter ?? property.GetValueConverter();
        if (converter is null)
            return declaring.IsPropertyBag && property.IsIndexerProperty();

        // e => e.Value, under the conversions the compiler, EF Core or the provider put around
        // it: for a nullable, for a wider type, for the number an enum is stored as.
        var (stored, around) = Conversions.Around(converter.ConvertToProviderExpression.Body);

        // On a nullable struct a converter written on the property takes the Nullable<T>, and
        // reaches the member through its Value: v => v.Value.Value. That is the member as well,
        // and was refused as a converter that names none, with the advice to write the one form
        // such a property has no way to write (#261).
        if (stored is MemberExpression access && ReadFrom(access) is ParameterExpression)
        {
            if (access.Member.Name != member) return false;

            // From the member outwards: the first conversion that changes a value is the one named.
            if (!(Nullable.GetUnderlyingType(access.Type) ?? access.Type).IsEnum)
                changed = around.LastOrDefault(conversion => !Conversions.KeepsTheMember(conversion.Operand.Type, conversion.Type));
            if (changed is not null) return false;

            found = new StoredMember(converter.ConvertToProviderExpression, access);
            return true;
        }

        unnamed = true;
        return false;

        static Expression? ReadFrom(MemberExpression access)
            => access.Expression is MemberExpression { Expression: { } nullable } value && Conversions.IsValueOfNullable(value)
                   ? nullable
                   : access.Expression;
    }
}

/// <summary>
/// The renames EF Core applies between the two models of a diff. The source side is resolved under
/// them when its objects follow: the database renames an index's column along, so the object the
/// source model describes is, after EF Core's operations, the one under the new names.
/// </summary>
internal interface ISchemaRenames
{
    /// <summary>A table of the source model as the target model names it.</summary>
    TableRef Forward(TableRef table);

    /// <summary>A column of the source model, its table as the source names it, as the target model names the column.</summary>
    Identifier Forward(TableRef table, Identifier column);
}

/// <summary>What a default name takes from SQL that is not a column.</summary>
internal static class NameTokens
{
    /// <summary>The letters and digits of the text, or <c>expr</c> when it has none.</summary>
    public static string Of(string text)
        => string.Concat(text.Where(char.IsLetterOrDigit)) is { Length: > 0 } letters ? letters : "expr";
}

/// <summary>The resolution epochs this version of SchemaKit resolves under.</summary>
internal static class ResolutionEpoch
{
    /// <summary>The epoch a declaration written by this version carries.</summary>
    public const int Current = 1;
}

/// <summary>
/// The kernel's resolver for a declaration of the model (#444): the dialect and the schema an
/// object without one is in, and no table.
/// </summary>
internal sealed class ModelDeclarationResolver(ISchemaDialect dialect, Identifier? defaultSchema) : SchemaResolver
{
    public override ISchemaDialect Dialect { get; } = dialect;

    public override Identifier? DefaultSchema { get; } = defaultSchema;
}

/// <summary>The schema an object without one is in, for both resolvers and both sides of a diff.</summary>
internal static class DefaultSchemas
{
    /// <summary>
    /// The model's default schema, and failing that the dialect's: the rule of
    /// <see cref="Migrations.Internal.NameClaims.DefaultSchemaOf" />, asked of the model a
    /// declaration is resolved in, so that the descriptor and the claims put such an object in one
    /// schema. The model's schema goes through the dialect, as a table's does.
    /// </summary>
    public static Identifier? Of(IReadOnlyModel model, ISchemaDialect dialect)
        => model.GetDefaultSchema() is { } schema ? dialect.Identifier(schema) : dialect.DefaultSchema;
}

/// <summary>
/// Makes the resolver a contributor's <c>Resolve</c> is handed, the same way for the model and for
/// the snapshot.
/// </summary>
/// <remarks>
/// A diff-time service: it takes the dialect, which reads the design-time model, so nothing that is
/// resolved while a model is being built may take it in its constructor.
/// </remarks>
internal sealed class SchemaResolverFactory(ISchemaDialect dialect, IRelationalTypeMappingSource mappings)
{
    /// <summary>The resolver for a declaration of an entity type, in the table the type is mapped to.</summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="declaration">The declaration.</param>
    /// <param name="renames">For the source side of a diff, EF Core's renames to resolve under; null for a model as it is.</param>
    public TableResolver Create(IReadOnlyEntityType entityType, ISchemaObject declaration, ISchemaRenames? renames = null)
        => Create(
            entityType,
            StoreObjectIdentifier.Create(entityType, StoreObjectType.Table)
            ?? throw new InvalidOperationException(SchemaKitStrings.DeclaredOnUnmappedType(entityType.ShortName(), Describe(declaration))),
            declaration,
            renames);

    /// <summary>The resolver for a declaration of an entity type, in one of the tables it lands on.</summary>
    /// <param name="entityType">The entity type the declaration is on.</param>
    /// <param name="table">The table.</param>
    /// <param name="declaration">The declaration.</param>
    /// <param name="renames">For the source side of a diff, EF Core's renames to resolve under; null for a model as it is.</param>
    /// <param name="suffixed">Whether a name the declaration states gets the table's name behind it.</param>
    public TableResolver Create(IReadOnlyEntityType entityType, StoreObjectIdentifier table, ISchemaObject declaration, ISchemaRenames? renames = null, bool suffixed = false)
    {
        // An epoch this version does not know is how a later version resolves. Resolving it as
        // epoch 1 would give the source side of a diff another answer than the version that wrote it.
        if (declaration.Epoch != ResolutionEpoch.Current)
            throw new InvalidOperationException(SchemaKitStrings.UnknownEpoch(entityType.ShortName(), Describe(declaration), declaration.Epoch, ResolutionEpoch.Current));

        return new ModelSchemaResolver(entityType, table, dialect, mappings, renames, suffixed);
    }

    /// <summary>
    /// The resolver for a declaration of the model, which is on no table (#444): what its
    /// contributor is handed when the declaration is landed (#445), on either side of a diff.
    /// </summary>
    /// <param name="model">The model the declaration is on, either side of a diff.</param>
    /// <param name="declaration">The declaration.</param>
    public SchemaResolver Create(IReadOnlyModel model, ISchemaObject declaration)
    {
        if (declaration.Epoch != ResolutionEpoch.Current)
            throw new InvalidOperationException(SchemaKitStrings.UnknownEpoch("the model", Describe(declaration), declaration.Epoch, ResolutionEpoch.Current));

        return new ModelDeclarationResolver(dialect, DefaultSchemas.Of(model, dialect));
    }

    private static string Describe(ISchemaObject declaration)
        => declaration.Name is { } name ? $"{declaration.Owner} {declaration.Kind} '{name}'" : $"{declaration.Owner} {declaration.Kind}";
}
