using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// PostgreSQL's dialect. It differs from the kernel's first in one rule: a name's length is
/// counted in bytes. And an operator is named as the server keeps it.
/// </summary>
/// <remarks>
/// PostgreSQL keeps 63 bytes of an identifier and shortens a longer one without an error. A name
/// of 40 two-byte characters is 40 characters and 80 bytes: counted in characters it passes, the
/// server creates the object under the first 31 of them, and the next diff looks for a name that
/// is not there.
/// </remarks>
internal sealed partial class NpgsqlSchemaDialect(SchemaDialectDependencies dependencies, int maxIdentifierLength)
    : SchemaDialect(dependencies, maxIdentifierLength > 0 ? Math.Min(maxIdentifierLength, DefaultMaxIdentifierLength) : DefaultMaxIdentifierLength)
{
    /// <summary>
    /// NAMEDATALEN - 1 of a stock server: the limit for a model that states none, and the most a
    /// model can state. A model that says more is not believed: the server would shorten the
    /// name without an error, and the model and its snapshot would go on agreeing on a name the
    /// database does not have (issue 223).
    /// </summary>
    public const int DefaultMaxIdentifierLength = 63;

    /// <summary>
    /// The model annotation that says the extensions are installed some other way. 5.x's key, so
    /// that a model which set it there still says it here.
    /// </summary>
    public const string SuppressExtensions = "CustomTemporal:SuppressAutoExtension";

    protected override int Measure(string name) => Encoding.UTF8.GetByteCount(name);

    // An identifier is delimited by Npgsql's helper, which writes a lower-case name bare unless
    // it is on a list of reserved words of its own. That list (11.0.0) lacks three the server
    // reserves, collation, system_user and tablesample: CREATE INDEX collation ON … is a syntax
    // error (issue 304). A word of PgReservedWords is delimited here, in the form the helper
    // writes the other ninety-eight in; every other identifier is the helper's text. The name
    // does not change with the quotes: a lower-case name delimited is the name it was, so a
    // statement of the provider's own that names the same table or column names the same one.
    // What the provider writes for such a name is not touched, and is refused by the server.
    public override string Delimit(Identifier identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return PgReservedWords.Contains(identifier.Name) ? $"\"{identifier.Name}\"" : base.Delimit(identifier);
    }

    // A name the database defines is written bare when it is lower-case letters, digits and
    // underscores, in quotes when it is a word the server reserves, and through Npgsql's helper
    // otherwise. A collation named default, which every database has, was written COLLATE
    // default, a syntax error; an operator class named desc was the key's order to the server,
    // and the index was built without a word of it (issue 284). So a word the server reserves
    // is delimited, and every other name is written as it was: no statement PostgreSQL took
    // before has another text. The quotes are written here and not by Npgsql's helper, which
    // knows three of the words as none (PgReservedWords). A word of the list is lower-case
    // letters and underscores, so there is no quote in it to double.
    //
    // The whole rule is here since the kernel's dialect stopped writing a lower-case name bare
    // (issue 397): it hands every name that is not bare to the helper, which delimits a
    // lower-case word of a list of its own, and a statement written before would be another
    // text.
    //
    // This dialect makes no bare name. One that another dialect made is written as it says, a
    // word the server reserves too (decided with issue 397): bare is the word of whoever made
    // the name that it must not be delimited, and the rule for the reserved words is for a name
    // made with Name (A_bare_name_is_written_as_it_says_also_when_the_server_reserves_the_word).
    public override string Delimit(SqlName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.IsBare) return base.Delimit(name);

        return PgReservedWords.Contains(name.Name) ? $"\"{name.Name}\""
            : LowerCaseName().IsMatch(name.Name)  ? name.Name
            : base.Delimit(name);
    }

    // A collation or an operator class is shortened like any identifier: 64 bytes become 63 with
    // a notice and no error, and the index takes the collation of the shortened name where
    // there is one (issue 210). Held to the server's own limit and not to the model's: a model
    // may state a shorter one for its own names, and PostgreSQL's names are not the model's.
    public override SqlName Name(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (Measure(name) is var length && length > DefaultMaxIdentifierLength)
            return WithFinding(DelimitedName(name), TooLong(name, length, DefaultMaxIdentifierLength, PgStrings.NameTooLong(name, length, DefaultMaxIdentifierLength)));

        return DelimitedName(name);
    }

    // A collation is a name like any other to PostgreSQL: an identifier, in quotes where it is
    // not lower case ("C", "en-US-x-icu"), shortened at 63 bytes, and refused bare where it is
    // a reserved word (default). So it is made as Name makes one, with its limit, and written
    // by the same rule, which is how Npgsql's generator writes a column's collation but for the
    // three words its helper does not know (A_collation_is_written_as_Npgsqls_generator_writes_one).
    // Stated here although the kernel's dialect says the same: that one repeats EF Core
    // Relational's rule, and this package's answer does not rest on it.
    public override SqlName Collation(string name) => Name(name);

    // PostgreSQL's lexer reads != as <>, and the catalog holds the operator under that name
    // alone: there is no operator !=. Kept as written, the two spellings were two operators to
    // the planner, which rebuilt a constraint that stays the same, and to the verifier, which
    // called the constraint the declaration built different (issue 291). The declaration keeps
    // the token it was written with; what is made of it here is the operator the server has. It
    // is the one token the server stores under another name, of every one of up to three
    // characters, which The_dialect_names_an_operator_as_the_server_stores_it asks the server.
    public override SqlOperator Operator(string token) => base.Operator(token is "!=" ? "<>" : token);

    // A text EF Core's code generator or Npgsql's idempotent script does not hand on as it was, in
    // the form both do (#514, #541): an escape string, a name with its code points.
    public override string Carried(string statement) => PgCarried.Statement(statement);

    // A table without a schema, in a model without a default schema, is created where the
    // search_path's first schema is, which on a stock database is public. A search_path that
    // points elsewhere makes a database the model does not describe: its ToTable("x", "public")
    // and its ToTable("x") are then two tables, where the model says one schema (#100).
    public override Identifier? DefaultSchema => field ??= Identifier("public");

    // A member of a JSON document, written as Npgsql's queries write it (its VisitJsonScalar and
    // GenerateJsonPath), case for case and in their order: PostgreSQL uses an expression index
    // only for a query whose expression is the index's own. A value that is JSON itself, a
    // collection or a nested document, is taken out as jsonb; a text is the text; bytea is
    // decoded; everything else is the text cast to the member's store type. Each row is compared
    // with ToQueryString() in PgJsonMemberTests.
    public override SqlFragment JsonMember(JsonMember member, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(sql);

        if (member.Kind != JsonMemberKind.Scalar || IsReadAsJson(member.Mapping?.StoreTypeNameBase))
            return Extraction(member, sql, asText: false);

        var text = Extraction(member, sql, asText: true);
        return member.Mapping switch
        {
            null or StringTypeMapping                  => text,
            // By what the provider hands over, as its queries judge it: bytes under any stated type.
            { StoreTypeNameBase: "bytea" }             => sql.Fragment($"decode({text}, {Literal("base64")})"),
            { } mapping when (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(byte[])
                                                       => sql.Fragment($"decode({text}, {Literal("base64")})"),
            _                                          => sql.Fragment($"CAST({text} AS {TypeName(member.StoreType)})"),
        };
    }

    /// <summary>Whether a scalar member is read as JSON and not as a text, by the store type the model states for it. Under another name of the type it is a text.</summary>
    internal static bool IsReadAsJson(string? storeType) => storeType is "jsonb" or "json";

    // One step is -> or ->>; more are #> or #>> with the path as an array literal when every
    // name is ASCII letters and digits, and as ARRAY[...]::text[] otherwise.
    private SqlFragment Extraction(JsonMember member, SchemaSql sql, bool asText)
    {
        if (member.Path.Count == 1)
        {
            var name = Literal(member.Path[0]);
            return asText ? sql.Fragment($"{member.Container} ->> {name}") : sql.Fragment($"{member.Container} -> {name}");
        }

        var asArrayLiteral = member.Path.All(name => name.All(char.IsAsciiLetterOrDigit));

        var path = asArrayLiteral
            ? Literal("{" + string.Join(",", member.Path) + "}")
            : sql.Fragment($"ARRAY[{sql.List(member.Path.Select(Literal))}]::text[]");

        // In the array literal an unquoted null, in any case, is a NULL element and #>> answers
        // NULL for it, and an empty name is a syntax error. Npgsql's queries write the same text,
        // so another form would be an index no query uses: a unique index on the member took two
        // equal rows, since every key was NULL (#235). It is a finding of the own model, and
        // written as the queries write it: 5.x built such an index, and a snapshot holds it (#545).
        if (asArrayLiteral && member.Path.FirstOrDefault(name => name.Length == 0 || name.Equals("null", StringComparison.OrdinalIgnoreCase)) is { } unreadable)
            path = path.WithFinding(new JsonMemberReadAsNull(member.Container.Name, string.Join(".", member.Path), unreadable));

        return asText ? sql.Fragment($"{member.Container} #>> {path}") : sql.Fragment($"{member.Container} #> {path}");
    }

    // A statement as a string constant (StatementConstant, issue 156) is the kernel's refusal
    // here, and that is a decision and no gap: PostgreSQL has no statement that has to begin its
    // batch, and a function's body is a dollar-quoted constant a statement writes for itself, which
    // applies on every path (spike D). Where PostgreSQL would run a constant, EXECUTE in a DO
    // block, Npgsql's idempotent script puts the statement into a DO block of its own, and how
    // the two meet nobody measured (PostgreSQL_writes_no_statement_as_a_constant).
    //
    // Npgsql writes every statement of an idempotent script into a DO block, and PostgreSQL runs
    // nothing there that cannot run in a transaction (25001). psql goes on after the error and
    // the next block records the migration, so the database counts it as applied without the
    // object (#155, spike D). A plain script and the migrator's commands carry the statement.
    public override string? WhyNotOutsideTransaction(Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions options)
        => options.HasFlag(Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions.Idempotent)
            ? PgStrings.NotInAnIdempotentScript
            : null;

    // An extension the model declares is Npgsql's to create, and Npgsql does. It never drops one:
    // for a model that stops declaring it the generator writes nothing, so there is no change of
    // an extension to hear of.
    /// <inheritdoc />
    public override BaseObjectSource SourceOf(BaseObject needed, IRelationalModel model)
    {
        ArgumentNullException.ThrowIfNull(needed);
        ArgumentNullException.ThrowIfNull(model);

        return ReferenceEquals(needed.Kind, PgBaseObjectKinds.Extension) && needed.Scope is SchemaScope.Database
            ? Declares(model.Model, needed.Name) ? BaseObjectSource.Model : BaseObjectSource.Ensured
            : base.SourceOf(needed, model);
    }

    private static bool Declares(IReadOnlyModel model, Identifier extension)
        => model.GetPostgresExtensions().Any(declared => string.Equals(declared.Name, extension.Name, StringComparison.Ordinal));

    /// <inheritdoc />
    public override void Ensure(BaseObject needed, IReadOnlyModel model, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(needed);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(sql);

        if (!ReferenceEquals(needed.Kind, PgBaseObjectKinds.Extension))
        {
            base.Ensure(needed, model, sql);
            return;
        }

        // Every extension, whatever its name: SuppressExtensionCreation() says so (#388).
        if (model.FindAnnotation(SuppressExtensions)?.Value is true) return;

        // Declared with HasPostgresExtension, it is Npgsql's to create.
        if (Declares(model, needed.Name)) return;

        // IF NOT EXISTS, unlike everything SchemaKit creates: the extension is not the model's
        // object. Another migration, another context or the operator may have installed it, and
        // none of them would be wrong.
        sql.Statement($"CREATE EXTENSION IF NOT EXISTS {needed.Name}");
    }

    /// <summary>
    /// Whether Npgsql's generator writes the alter as <c>DROP COLUMN</c> and <c>ADD COLUMN</c>.
    /// PostgreSQL alters no computation, so the generator writes a change of one that way, and
    /// a change of whether it is stored. It computes a generated <c>tsvector</c> column from two
    /// annotations, and writes a change of either the same way.
    /// </summary>
    /// <remarks>
    /// The whole rule is here, and is asked of the generator by itself in
    /// <c>NpgsqlOperationEffectTests</c>. The kernel's own dialect reads a changed computation as
    /// a dropped column too, as its guess for a provider nobody measured; this package's answer
    /// does not rest on that guess, so the kernel may change it without a word here.
    /// </remarks>
    internal static bool DroppedAndAdded(AlterColumnOperation alter)
        => alter.ComputedColumnSql != alter.OldColumn.ComputedColumnSql
           || alter.IsStored != alter.OldColumn.IsStored
           || !Equals(alter[TsVectorConfig], alter.OldColumn[TsVectorConfig])
           || !(alter[TsVectorProperties] as string[] ?? []).SequenceEqual(alter.OldColumn[TsVectorProperties] as string[] ?? [], StringComparer.Ordinal);

    private const string TsVectorConfig = "Npgsql:TsVectorConfig";

    private const string TsVectorProperties = "Npgsql:TsVectorProperties";

    // What Npgsql's generator does otherwise than the kernel says for EF Core Relational's
    // operations, and its own operation types (issue 116). Each rule is held against the generator
    // itself in NpgsqlOperationEffectTests: a patch of the provider that changes the SQL fails there.
    /// <inheritdoc />
    public override OperationEffect EffectOf(MigrationOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        switch (operation)
        {
            // PostgreSQL drops an index and an exclusion constraint with a column without a
            // word: taken for an alteration, such an operation applied cleanly and left the
            // database without the constraint, and no later diff saw it missing (issue 80; 5.x's
            // issue 184).
            case AlterColumnOperation alter when DroppedAndAdded(alter):
                return new OperationEffect.Changes([new BaseChange.ColumnDropped(TableOf(alter.Schema, alter.Table), Identifier(alter.Name))]);

            // Databases are no object a declaration is attached to.
            case NpgsqlCreateDatabaseOperation or NpgsqlDropDatabaseOperation:
                return new OperationEffect.Changes([]);

            default:
                return base.EffectOf(operation);
        }
    }

    // The generator writes SET SCHEMA only for a schema that is named. For a table or a sequence
    // that moves back to the default schema, which the operation says as no schema, it writes the
    // new name if there is one and nothing else, and what moved stays where it was (issues 105 and
    // 383; measured on 11.0.0, and held against the generator in NpgsqlOperationEffectTests and
    // SequenceDependencyTests: these go when it writes the move). EF Core scaffolds a migration's
    // Down with it, and the Down of a move into a schema is this one (issue 544).
    //
    // IF EXISTS, since the statement stays in the migration: a generator that writes the move
    // itself has made it by then, and there is nothing under the old schema any more.
    // What that costs: a table that is in neither place, moved to a third schema by hand, is passed
    // over and stays there. The next statement that names it fails, and the verifier says that what
    // is declared on it is missing (PgExclusionLiveTests).
    /// <inheritdoc />
    public override void Complete(MigrationOperation operation, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(sql);

        switch (operation)
        {
            case RenameTableOperation { Schema: { } schema, NewSchema: null } rename when !Identifier(schema).Equals(DefaultSchema):
                sql.Statement($"ALTER TABLE IF EXISTS {TableOf(schema, rename.NewName ?? rename.Name)} SET SCHEMA {DefaultSchema!}");
                break;

            case RenameSequenceOperation { Schema: { } schema, NewSchema: null } rename when !Identifier(schema).Equals(DefaultSchema):
                sql.Statement($"ALTER SEQUENCE IF EXISTS {TableOf(schema, rename.NewName ?? rename.Name)} SET SCHEMA {DefaultSchema!}");
                break;
        }
    }

    // A table, a sequence and an index are relations: their names are taken in the schema, among
    // views and each other. Every constraint is named within its table. A primary key and a
    // unique constraint are built on an index of the same name, so they take both; a foreign key
    // and a check constraint have no index. The kinds are this package's own, and each row is
    // held against the server (NameClaimLiveTests).
    public override IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(name);

        NameClaim relation = new(PgNameKinds.Relation, new SchemaScope.Schema(table.Schema), name);
        NameClaim constraint = new(PgNameKinds.Constraint, new SchemaScope.Table(table), name);

        return kind switch
        {
            SchemaModelObject.Table or SchemaModelObject.Sequence or SchemaModelObject.Index => [relation],
            SchemaModelObject.PrimaryKey or SchemaModelObject.UniqueConstraint               => [constraint, relation],
            _                                                                                => [constraint],
        };
    }

    // Every name SchemaKit and EF Core write is delimited, and PostgreSQL compares a delimited
    // name as it is, whatever the database's collation: two names are one when they are equal
    // code point by code point, and two otherwise (the rows of NameClaimLiveTests that differ in
    // case). Every pair is decided.
    public override NameComparison Compare(Identifier first, Identifier second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        return string.Equals(first.Name, second.Name, StringComparison.Ordinal) ? NameComparison.OneName : NameComparison.TwoNames;
    }

    // What shares a schema's namespace on PostgreSQL is said with it: a consumer who named an
    // index like a table reads why the two collide.
    public override string Describe(NameClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);

        if (ReferenceEquals(claim.Kind, PgNameKinds.Relation))
            return $"{base.Describe(claim)} (tables, indexes, sequences, and the indexes behind constraints)";

        return ReferenceEquals(claim.Kind, PgNameKinds.Routine)
            ? $"{base.Describe(claim)} (functions, procedures and aggregates)"
            : base.Describe(claim);
    }

    // What the kernel's dialect wrote bare until issue 397, and what this one goes on writing so.
    // To the end of the text, \z (issue 401): with a dollar sign, `c\n` was written bare, line
    // break and all, and the server read the name `c`.
    [GeneratedRegex(@"\A[a-z_][a-z0-9_$]*\z")]
    private static partial Regex LowerCaseName();
}
