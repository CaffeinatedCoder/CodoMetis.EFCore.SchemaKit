using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;

/// <summary>
/// SQL Server's dialect, as far as a package outside the repository can write one: by deriving
/// from <see cref="SchemaDialect" />, since none of the values a dialect returns can be made
/// anywhere else.
/// </summary>
internal sealed class ProbeSqlServerDialect(SchemaDialectDependencies dependencies, int maxIdentifierLength)
    : SchemaDialect(dependencies, maxIdentifierLength)
{
    /// <summary>Every kind and name the kernel asked about, for the tests of what it does not ask.</summary>
    public List<(SchemaModelObject Kind, string Name)> Asked { get; } = [];

    // A member of a JSON document as SQL Server's queries write it at the compatibility level EF
    // Core assumes by default: JSON_VALUE with a path, cast to the member's store type unless it
    // is a text (JsonMemberParityTests). The contract's shape for it is the one PostgreSQL's
    // package fills: a container, the names, a kind, a store type.
    //
    // The path is a literal of the non-Unicode string type, '$.Rank', as the query writes it
    // (#343): the contract's only literal was the Unicode one, N'$.Rank'. A name that is not an
    // identifier is written "…" with JSON's escapes, which this probe does not do.
    public override SqlFragment JsonMember(JsonMember member, SchemaSql sql)
    {
        var path = Literal("$." + string.Join(".", member.Path), unicode: false);
        if (member.Kind != JsonMemberKind.Scalar) return sql.Fragment($"JSON_QUERY({member.Container}, {path})");

        var value = sql.Fragment($"JSON_VALUE({member.Container}, {path})");
        return member.Mapping is null or StringTypeMapping ? value : sql.Fragment($"CAST({value} AS {TypeName(member.StoreType)})");
    }

    // A statement as one constant of nvarchar, which EXEC runs (issue 156): the contract has a
    // member for it, and this is what a package outside the repository writes for SQL Server
    // with it. A quote is doubled and a line break stays inside. It is written whatever it holds,
    // since a snapshot's index is written the same way back (issue 540): what the constant cannot
    // carry on every way is said below, of the context's own model alone.
    //
    // Audit: a terminator of SQL written by hand may stand ahead of its last comment, where the
    // kernel leaves it when another database could read it into a value (issue 670), and SQL Server
    // refuses the parenthesis behind it. This member and Carried are where a dialect takes it out,
    // and both are the contract's to override, so a package outside the repository can do what
    // SQL Server's does. What it does not get is a reading of its SQL: it is handed text, brings a
    // lexer of its own, and is not told where SQL written by hand ends, so it goes by what may
    // stand behind a terminator. The probe does without.
    public override string StatementConstant(string statement) => "N'" + statement.Replace("'", "''", StringComparison.Ordinal) + "'";

    // A backslash at the end of a line, which the server and EF Core's generator take out with the
    // line break, and a line that is GO, at which a script is cut into batches
    // (A_dialect_of_ones_own_writes_a_statement_as_one_constant). The package refuses a line
    // break inside a string or a delimited name as well, which EF Core writes anew by commands;
    // no statement of this probe's has one, and the probe does not read its strings.
    public override SchemaDiagnostic? AgainstAConstant(string statement)
        => statement.Contains("\\\n", StringComparison.Ordinal) || statement.Contains("\\\r", StringComparison.Ordinal)
            ? new ProbeTextNotCarried(statement, "a backslash ends a line, and SQL Server would take it and the line break out of the constant")
            : statement.Split('\n').Any(line => line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase) || line.TrimStart().StartsWith("GO ", StringComparison.OrdinalIgnoreCase))
                ? new ProbeTextNotCarried(statement, "a line is GO, at which a script is cut into batches")
                : null;

    // A collation is no identifier on SQL Server: in brackets, which is how the kernel's own
    // dialect writes it, the server refuses it (Msg 102). The contract has a member for it and
    // a bare name a derived dialect can make (issue 397), so a package outside the repository
    // says its server's rule here (A_name_the_database_defines_is_taken_as_a_dialect_can_say_it).
    public override SqlName Collation(string name) => BareName(name);

    // A table without a schema is created in the default schema of the user that runs the
    // migration, which is dbo for the owner of a database. A user with another default schema is
    // a database the model does not describe, as a search_path is on PostgreSQL.
    public override Identifier? DefaultSchema => field ??= Identifier("dbo");

    /// <summary>
    /// The kind of name SQL Server keeps once in a schema: a table, a sequence and every
    /// constraint. A kind of this dialect's own, made once and handed out, as a package's is
    /// (#396): the kernel has no kind for it, and needs none.
    /// </summary>
    public static NameClaimKind SchemaObjects { get; } = new("objects");

    // An index is named within its table, and nothing else is. A table, a sequence and every
    // constraint are objects of the schema: one name, one object, whatever its kind. A primary key
    // and a unique constraint are built on an index of their name, so they take that name among
    // their table's indexes as well.
    //
    // An index within its table is the kernel's own kind for one, which this dialect keeps: the
    // probe's contributor claims under it, and so collides with what the kernel's own dialect
    // claims for an index where that one is asked. An object of the schema is a kind of this
    // dialect's. The audit of #119 found neither sayable: the union had PostgreSQL's cases alone.
    public override IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name)
    {
        Asked.Add((kind, name.Name));

        NameClaim ofTheSchema = new(SchemaObjects, new SchemaScope.Schema(table.Schema), name);
        NameClaim ofTheTable = new(DefaultNameKinds.Index, new SchemaScope.Table(table), name);

        return kind switch
        {
            SchemaModelObject.Index                                            => [ofTheTable],
            SchemaModelObject.PrimaryKey or SchemaModelObject.UniqueConstraint => [ofTheSchema, ofTheTable],
            _                                                                  => [ofTheSchema],
        };
    }

    // A default with a constraint name is an object of the schema as well, and the kernel has no
    // word for one: what the provider's model takes beyond the kernel's list is the dialect's to
    // say (issue 392), read here through EF Core's public metadata.
    public override IEnumerable<ProviderNameClaim> ProviderClaims(IRelationalModel model)
        => from table in model.Tables
           from column in table.Columns
           let name = column.FindAnnotation(RelationalAnnotationNames.DefaultConstraintName)?.Value as string
           where name is not null
           let reference = TableOf(table.Schema, table.Name)
           select new ProviderNameClaim(new NameClaim(SchemaObjects, new SchemaScope.Schema(reference.Schema), Identifier(name)), $"the default '{name}' of '{reference}'");

    // The schema's namespace in SQL Server's words. A kind this dialect does not describe is
    // described by its own words, by the kernel.
    public override string Describe(NameClaim claim)
        => ReferenceEquals(claim.Kind, SchemaObjects)
            ? $"{base.Describe(claim)} (tables, sequences and constraints)"
            : base.Describe(claim);

    // How two names compare is not overridden: the kernel's own answer for a provider nobody
    // measured is the one for a database that compares by a collation the model does not state.
    // Two names that differ in case, or as a sharp s and two s do, are not decided, and are
    // refused at the diff as names that may be one (SqlServerNameLiveTests has the server's word
    // under two collations). The package's dialect adds what was measured for SQL Server alone:
    // a trailing blank is passed over under every collation.
}

/// <summary>What the probe adds to a context's services beside the kernel's.</summary>
/// <param name="dialect">Whether SQL Server's dialect replaces the kernel's own, which is what a provider without a package gets.</param>
internal sealed class ProbeSqlServerOptionsExtension(bool dialect) : IDbContextOptionsExtension
{
    public bool Dialect => dialect;

    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
        // As the PostgreSQL package does it: Replace, since EF Core does not promise which of the
        // two extensions is applied first. The identifier limit is the design-time model's, so
        // this is a diff-time service.
        if (dialect)
        {
            services.Replace(ServiceDescriptor.Scoped<ISchemaDialect>(provider => new ProbeSqlServerDialect(
                new SchemaDialectDependencies(
                    provider.GetRequiredService<ISqlGenerationHelper>(),
                    provider.GetRequiredService<IRelationalTypeMappingSource>()),
                provider.GetRequiredService<IDesignTimeModel>().Model.GetMaxIdentifierLength())));
        }

        services.AddSchemaContributor<ProbeIndexContributor>();
        services.AddSchemaContributor<ProbeTriggerContributor>();
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(ProbeSqlServerOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using SchemaKit.Probe.SqlServer ";

        public override int GetServiceProviderHashCode() => extension.Dialect ? 1 : 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
            => other is ExtensionInfo info && ((ProbeSqlServerOptionsExtension)info.Extension).Dialect == extension.Dialect;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["CodoMetis:SchemaKit:Probe:SqlServer"] = extension.Dialect ? "dialect" : "kernel's dialect";
    }
}

/// <summary>The registration a consumer would write: <c>UseSqlServer(connectionString, o => o.UseSchemaKit())</c>, in the real package.</summary>
internal static class ProbeSqlServerRegistration
{
    /// <param name="optionsBuilder">SQL Server's builder.</param>
    /// <param name="dialect">False to leave the kernel's own dialect in place, as on a provider without a package.</param>
    public static SqlServerDbContextOptionsBuilder UseSchemaKitProbe(this SqlServerDbContextOptionsBuilder optionsBuilder, bool dialect = true)
    {
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        core.UseSchemaKit();
        ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(new ProbeSqlServerOptionsExtension(dialect));
        return optionsBuilder;
    }
}

/// <summary>A finding of a package outside the repository, under a prefix of its own: a statement no constant carries on every way.</summary>
internal sealed record ProbeTextNotCarried(string Text, string Reason) : SchemaDiagnostic(ProbeTextNotCarried.DiagnosticId)
{
    public const string DiagnosticId = "PROBE1002";

    // The dialect knows the statement and not the index: the kernel says which it is, and its table.
    public string Index { get; init; } = "";

    public string Table { get; init; } = "";

    protected override SchemaDiagnostic SaidOf(string declaredObject, string table) => this with { Index = declaredObject, Table = table };

    public override string Message => $"{Id}: {Index} on '{Table}': {Reason}. The statement: '{Text}'.";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Index,
        ["text"] = Text,
        ["reason"] = Reason,
    };
}
