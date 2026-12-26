using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// SQL Server's dialect: where the server keeps a name, which schema a table without one is in,
/// and what the provider's generator writes for an operation otherwise than the kernel says for
/// EF Core Relational's.
/// </summary>
/// <remarks>
/// Each rule is the server's or the provider's own and is held against it: the scopes and the
/// limit on SQL Server 2022 (<c>SqlServerDialectLiveTests</c>), the operations against the
/// provider's generator (<c>SqlServerOperationEffectTests</c>). What the second provider's probe
/// measured first (issue 119) is repeated there, on this dialect.
/// </remarks>
internal sealed partial class SqlServerSchemaDialect(SchemaDialectDependencies dependencies, int maxIdentifierLength)
    : SchemaDialect(dependencies, maxIdentifierLength > 0 ? Math.Min(maxIdentifierLength, DefaultMaxIdentifierLength) : DefaultMaxIdentifierLength)
{
    /// <summary>
    /// The length of <c>sysname</c>: the limit for a model that states none, and the most a model
    /// can state. The server refuses a longer name (Msg 103), so a model that says more would
    /// pass the diff and fail where the migration is applied.
    /// </summary>
    /// <remarks>
    /// Counted as the kernel counts, in UTF-16 code units, which is what <c>nvarchar(128)</c>
    /// holds: a character outside the Basic Multilingual Plane is two of them here and on the
    /// server.
    /// </remarks>
    public const int DefaultMaxIdentifierLength = 128;

    // A table without a schema is created in the default schema of the user that runs the
    // migration, which is dbo for the owner of a database. A user with another default schema is
    // a database the model does not describe, as a search_path is on PostgreSQL.
    public override Identifier? DefaultSchema => field ??= Identifier("dbo");

    // A name the database defines is a sysname, and the limit is the server's and not the
    // model's, which may state a shorter one for its own names. It is written in brackets, in
    // any case, by the provider's helper, which doubles a closing bracket: a filegroup named
    // primary, which every database has, is the keyword when it is written bare, and the
    // statement is refused (Msg 156). In brackets every name that is an identifier is taken.
    public override SqlName Name(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (Measure(name) is var length && length > DefaultMaxIdentifierLength)
            return WithFinding(DelimitedName(name), TooLong(name, length, DefaultMaxIdentifierLength, SqlServerStrings.NameTooLong(name, length, DefaultMaxIdentifierLength)));

        return DelimitedName(name);
    }

    // A collation is no identifier: in brackets the server refuses it (Msg 102), so it is
    // written bare, as the provider's generator writes a column's
    // (A_collation_is_written_as_the_providers_generator_writes_one), and that is why it has a
    // member of its own (issue 397, decided with issue 200). The kernel's dialect makes it a
    // name like any other, as EF Core Relational's generator does. A bare name is letters,
    // digits and underscores, which every collation of the server is
    // (Every_collation_of_the_server_is_a_name_the_dialect_writes_bare), and anything else is
    // refused where the name is made. It is a sysname like every other name.
    public override SqlName Collation(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (Measure(name) is var length && length > DefaultMaxIdentifierLength)
            return WithFinding(BareName(name), TooLong(name, length, DefaultMaxIdentifierLength, SqlServerStrings.NameTooLong(name, length, DefaultMaxIdentifierLength)));

        return BareName(name);
    }

    // Nothing this package declares reads a member of a JSON document: a key and an included
    // column of an index are columns, and the server has no other kind for either. The kernel's
    // own refusal says that no package writes a member for this provider, which is no longer
    // the reason. How SQL Server's queries write a member is the filter's to bring (issue 379),
    // and this refusal is then the index's own, for its keys.
    public override SqlFragment JsonMember(JsonMember member, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(sql);

        // As the provider's queries take a value out of a document. No statement of this
        // package's reaches the server with it: the own model is refused for it, and no version
        // scaffolded one.
        return sql.Fragment($"JSON_VALUE({member.Container}, {Literal("$." + string.Join(".", member.Path), unicode: false)})")
            .WithFinding(new MemberNotIndexed(member.Container.Name, string.Join(".", member.Path)));
    }

    // A statement as one constant of nvarchar, N'…', with each quote doubled, which is the only
    // character that ends one. A line break stays inside it, and the server runs what EXEC is
    // handed as it was written, from every script and by the migrator's commands (issue 156;
    // A_statement_written_as_one_constant_is_the_one_EXEC_runs), also one longer than 4000
    // characters, which the server types as nvarchar(max). For a text without a line break the
    // provider's literal is this constant, character for character
    // (Where_the_literal_is_one_constant_the_constant_is_the_literal); for one with a line break
    // it is a CONCAT, which EXEC refuses (Msg 102).
    //
    // Two things of a text are read before it is a statement, and the constant could not carry
    // them as they are, so they are refused of the own model (AgainstAConstant). A backslash at the end of
    // a line continues the line: the server takes it and the line break out of a constant, and
    // EF Core's generator takes them out of the migration's text before it runs it
    // (A_backslash_at_the_end_of_a_line_is_taken_out_of_a_constant). And a line that is GO ends
    // a batch where a script is cut into batches by its lines: EF Core's generator passes over
    // such a line inside a string when it runs a migration by commands, and writes it into a
    // script as it is (A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands).
    // sqlcmd did not cut inside a constant when that was measured by hand (issue 540), which no
    // test repeats, so the finding does not say it. What other tools do is not measured, so the
    // answer is the cautious one. A line break inside a string or a delimited name is a third: EF
    // Core's generator writes every line break of a migration's text anew when it runs the migration by commands, as the runtime's own, and as it is into a script
    // (A_line_break_is_written_anew_by_EF_Cores_commands), and an idempotent script indents
    // every line of it, inside the constant too
    // (The_idempotent_script_indents_the_lines_inside_the_constant, measured in CI's first run of
    // the trigger), so the value or the name would not be the same on every way
    // (A_text_the_constant_cannot_carry_on_every_way_has_a_finding_and_is_written). A line break between the words of
    // the statement is no part of it, and neither is the indent.
    public override string StatementConstant(string statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return "N'" + statement.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    // The three texts above, of the own model alone (issue 540). A snapshot's is written as it is:
    // through sqlcmd the constant builds the index the plain statement of 5.x's migration built,
    // for each of them (measured on SQL Server 2022), and refused here, the way back to such an
    // index could not be scaffolded, nor the migration that leaves it.
    //
    // The line break in a quote is asked first: with a backslash ahead of it or GO behind it, a
    // string or a name on one line has neither of the other two, and what those say to do would
    // leave the line break (A_line_break_in_a_quote_is_the_reason_that_is_said).
    public override SchemaDiagnostic? AgainstAConstant(string statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        return BreaksALineInAQuote(statement)     ? new TextNotCarried(statement, SqlServerStrings.ConstantBreaksALineInAQuote, SqlServerStrings.WayOutOfALineBreakInAQuote)
            : ContinuedLine().IsMatch(statement)  ? new TextNotCarried(statement, SqlServerStrings.ConstantContinuesALine, SqlServerStrings.WayOutOfAContinuedLine)
            : BatchSeparator().IsMatch(statement) ? new TextNotCarried(statement, SqlServerStrings.ConstantSeparatesABatch, SqlServerStrings.WayOutOfABatchSeparator)
            : null;
    }

    // A backslash before a line break, in either form.
    [GeneratedRegex(@"\\[\r\n]", RegexOptions.CultureInvariant)]
    private static partial Regex ContinuedLine();

    // A line that is GO, or GO and a count, as EF Core's generator reads one: at the start of a
    // line, past blanks, in any case, and followed by a blank or the line's end.
    [GeneratedRegex(@"(?:\A|[\r\n])\s*GO(?:\s|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BatchSeparator();

    // Whether a line break stands inside a string, a name in brackets or one in double quotes of
    // the statement, which is where it is part of a value or a name. A comment, to the end
    // of its line or to its end, holds nothing.
    private static bool BreaksALineInAQuote(string statement)
    {
        char? closing = null;
        var comment = Comment.None;
        var depth = 0;
        for (var i = 0; i < statement.Length; i++)
        {
            var c = statement[i];
            var next = i + 1 < statement.Length ? statement[i + 1] : '\0';
            if (comment == Comment.Line)
            {
                if (c is '\r' or '\n') comment = Comment.None;
                continue;
            }

            if (comment == Comment.Block)
            {
                // One inside another, as the server reads them: the first end is the inner one's
                // (What_a_line_break_cannot_end_is_refused_by_the_server).
                if (c == '/' && next == '*') (depth, i) = (depth + 1, i + 1);
                else if (c == '*' && next == '/') (depth, i) = (depth - 1, i + 1);
                if (depth == 0) comment = Comment.None;
                continue;
            }

            if (closing is { } end)
            {
                if (c is '\r' or '\n') return true;
                if (c != end) continue;
                if (next == end) i++;
                else closing = null;
                continue;
            }

            switch (c)
            {
                case '\'': closing = '\''; break;
                case '"': closing = '"'; break;
                case '[': closing = ']'; break;
                case '-' when next == '-': (comment, i) = (Comment.Line, i + 1); break;
                case '/' when next == '*': (comment, depth, i) = (Comment.Block, 1, i + 1); break;
            }
        }

        return false;
    }

    private enum Comment
    {
        None,
        Line,
        Block,
    }

    // Every way of applying a migration carries such a statement on SQL Server: ALTER DATABASE …
    // SET ALLOW_SNAPSHOT_ISOLATION ON, which the server refuses in a transaction (Msg 226),
    // applies from the migrator's plain script, from its idempotent one, a second time too, and
    // by its commands (A_script_carries_a_statement_outside_a_transaction and the two tests
    // beside it; spike D measured the same with the tools, a bundle among them). So nothing is
    // refused, on any path.
    //
    // What a script does not carry on SQL Server is a statement that has to begin its batch,
    // such as CREATE TRIGGER. That is the statement's form and not its transaction, and no
    // answer of this method.
    public override string? WhyNotOutsideTransaction(MigrationsSqlGenerationOptions options) => null;

    // An index is named within its table, and nothing else is. A table, a sequence and every
    // constraint are objects of the schema: one name, one object, whatever its kind and whatever
    // table it is on (Msg 2714). A primary key and a unique constraint are built on an index of
    // their name, so they take that name among their table's indexes as well (Msg 1913). The
    // kinds are this package's own (SqlServerNameKinds), and each row is held against the server
    // (SqlServerDialectLiveTests).
    public override IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(name);

        NameClaim ofTheSchema = new(SqlServerNameKinds.SchemaObject, new SchemaScope.Schema(table.Schema), name);
        NameClaim ofTheTable = new(SqlServerNameKinds.Index, new SchemaScope.Table(table), name);

        return kind switch
        {
            SchemaModelObject.Index                                            => [ofTheTable],
            SchemaModelObject.PrimaryKey or SchemaModelObject.UniqueConstraint => [ofTheSchema, ofTheTable],
            _                                                                  => [ofTheSchema],
        };
    }

    // A default with a constraint name (issue 392), which EF Core 11 gives every default under
    // UseNamedDefaultConstraints() and one whose HasDefaultValue states it. It is an object of
    // the schema like every constraint (Msg 2714), and no index. Read from the column's
    // annotation, which is what the generator writes the name from: a default without one is
    // named by the server, in a form no model takes.
    public override IEnumerable<ProviderNameClaim> ProviderClaims(IRelationalModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        return from table in model.Tables
               from column in table.Columns
               let name = column[RelationalAnnotationNames.DefaultConstraintName] as string
               where name is not null
               let reference = TableOf(table.Schema, table.Name)
               select new ProviderNameClaim(
                   new NameClaim(SqlServerNameKinds.SchemaObject, new SchemaScope.Schema(reference.Schema), Identifier(name)),
                   $"the default constraint '{name}' of '{reference}'");
    }

    // SQL Server compares two names by the collation of the database, or on Azure SQL Database by
    // a catalog collation of its own, and the model says neither: UseCollation states the
    // collation of a database EF Core creates, and nothing says it of the one a migration is
    // applied to. So three answers (issue 200, decided 2026-12-04; issue 396):
    //
    // - one name, for two that are equal code unit by code unit once trailing blanks are off. A
    //   trailing blank is passed over under every collation asked, the binary one too.
    // - two names, for two that differ under the strictest reading, which is the kernel's: once
    //   case, accents, the width of a character and the kana type are off them, a soft hyphen
    //   is passed over and an ideographic space is a blank, by the kernel's own table and no
    //   culture's comparison.
    // - not decided, for the rest: one name under one collation and two under another.
    //
    // Held against SQL Server 2022 under five collations by the 35 rows of
    // SqlServerNameComparisonLiveTests: no row the server takes for one name is answered "two".
    // That is a claim about those rows. The strictest reading is inherited and not repeated
    // here; the rows are asked of this dialect, so a kernel that changes its reading fails them.
    //
    // Its limit is a sequence of letters a collation reads as another, which a reading that goes
    // a character at a time cannot see: ccs and cscs under Hungarian_CI_AS, ae and ä under
    // German_PhoneBook_CI_AS. Each is answered "two" and is one name to the server under that
    // collation, which refuses the second when the migration is applied (Msg 1913). The same
    // test class holds both as records.
    public override NameComparison Compare(Identifier first, Identifier second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        return first.Name.AsSpan().TrimEnd(' ').SequenceEqual(second.Name.AsSpan().TrimEnd(' '))
            ? NameComparison.OneName
            : base.Compare(first, second);
    }

    // The schema's namespace in SQL Server's words: what a consumer who named an index's
    // constraint like a table reads.
    public override string Describe(NameClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);

        return ReferenceEquals(claim.Kind, SqlServerNameKinds.SchemaObject)
            ? $"{base.Describe(claim)} (tables, sequences and constraints)"
            : base.Describe(claim);
    }

    // What SQL Server's generator does otherwise than the kernel says for EF Core Relational's
    // operations, and its own operation types (issue 116). Each rule is held against the
    // generator itself in SqlServerOperationEffectTests: a patch of the provider that changes
    // the SQL fails there.
    /// <inheritdoc />
    public override OperationEffect EffectOf(MigrationOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);

        switch (operation)
        {
            // SQL Server alters no computation and does not make a computed column a stored one:
            // the generator writes DROP COLUMN and ADD for either. The server refuses the drop
            // under an index that reads the column (Msg 5074), so an object that reads it has to
            // hear of a dropped column and not of an altered one.
            case AlterColumnOperation alter when DroppedAndAdded(alter):
                return new OperationEffect.Changes([new BaseChange.ColumnDropped(TableOf(alter.Schema, alter.Table), Identifier(alter.Name))]);

            // Databases are no object a declaration is attached to.
            case SqlServerCreateDatabaseOperation or SqlServerDropDatabaseOperation:
                return new OperationEffect.Changes([]);

            default:
                return base.EffectOf(operation);
        }
    }

    /// <summary>
    /// Whether the generator writes the alter as a dropped column and an added one. Two rules,
    /// both read from <c>SqlServerMigrationsSqlGenerator</c> of 11.0.0 and held against it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A computation that changes, and a computed column that becomes persisted or stops being
    /// it: <c>DROP COLUMN</c>, then <c>ADD</c>.
    /// </para>
    /// <para>
    /// A column of the type <c>json</c> that becomes another type: the generator renames the
    /// column, adds one of the new type under its name, copies the values and drops the renamed
    /// one; its source says the server converts no <c>json</c> column in place (EF Core's issue
    /// 38364). SQL Server 2022 has no such type, so the generator was asked and no server. The
    /// types are the operation's own: EF Core's differ states both, and a type left unsaid is
    /// taken for another type than <c>json</c>. A computed column whose computation stays is
    /// not altered by the generator at all, so it is not asked.
    /// </para>
    /// <para>
    /// The kernel's own dialect reads a changed computation as a dropped column too, as its
    /// guess for a provider nobody measured. This package's answer does not rest on that guess:
    /// the whole rule is here and is asked of the generator by itself, so the kernel may change
    /// its reading without a word here.
    /// </para>
    /// </remarks>
    internal static bool DroppedAndAdded(AlterColumnOperation alter)
    {
        var old = alter.OldColumn;
        if (alter.ComputedColumnSql != old.ComputedColumnSql || alter.IsStored != old.IsStored) return true;

        return alter.ComputedColumnSql is null && IsJson(old.ColumnType) && !IsJson(alter.ColumnType);

        static bool IsJson(string? type) => string.Equals(type, "json", StringComparison.OrdinalIgnoreCase);
    }
}
