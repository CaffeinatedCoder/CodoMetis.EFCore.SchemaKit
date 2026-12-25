using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// <c>UseNpgsql(…, o => o.UseSchemaKit())</c> is the whole registration: the kernel's decorators
/// outermost, PostgreSQL's dialect in place of the kernel's, and the contributor.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class NpgsqlWiringTests
{
    private static string Script(DbContext context) => context.Database.GenerateCreateScript();

    [TestMethod]
    public void The_provider_builders_call_wires_the_kernel_and_the_contributor()
    {
        using var context = Contexts.Of<Models.Scheduling>();

        Assert.AreEqual("SchemaKitModelDiffer", context.GetService<IMigrationsModelDiffer>().GetType().Name);
        Assert.AreEqual("SchemaKitSqlGenerator", context.GetService<IMigrationsSqlGenerator>().GetType().Name);
        StringAssert.Contains(Script(context), $"ADD CONSTRAINT {Models.Name} EXCLUDE");
    }

    // 40 characters and 80 bytes: PostgreSQL keeps 63 bytes and cuts the rest off without an error.
    private static readonly string FortyTwoByteCharacters = new('ä', 40);

    [TestMethod]
    public void The_dialect_counts_a_names_bytes()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();

        Assert.AreEqual("NpgsqlSchemaDialect", dialect.GetType().Name);
        Assert.AreEqual(new string('a', 63), dialect.Identifier(new string('a', 63)).Name);
        Assert.IsNull(dialect.Identifier(new string('a', 63)).Finding);
        Assert.AreEqual("SK1010", dialect.Identifier(new string('a', 64)).Finding?.Id);

        // 31 two-byte characters and one of one byte are 63 bytes; one more two-byte character is 65.
        Assert.AreEqual(32, dialect.Identifier(new string('ä', 31) + "a").Name.Length);
        Assert.IsNull(dialect.Identifier(new string('ä', 31) + "a").Finding);
        Assert.IsNotNull(dialect.Identifier(new string('ä', 32)).Finding);
        StringAssert.Contains(dialect.Identifier(FortyTwoByteCharacters).Finding!.Message, "80");
    }

    private sealed class ALongerLimitOfItsOwn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(128);
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => x.RoleId, name: new string('a', 64))]);
        }
    }

    private sealed class ALongerLimitAndANameThatFits : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(128);
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => x.RoleId, name: new string('a', 63))]);
        }
    }

    /// <summary>
    /// A model can state a shorter limit than the server's and not a longer one: what the server
    /// keeps is not the model's to say. Believed, a name of 64 bytes was written whole, the
    /// server shortened it, and the model went on naming an index that is not there (issue 223).
    /// </summary>
    /// <summary>
    /// PostgreSQL's dialect writes no statement as a string constant (issue 156): it keeps the
    /// kernel's refusal. No statement of PostgreSQL's has to begin its batch, so nothing of the
    /// package needs one, and where the server would run one, <c>EXECUTE</c> in a <c>DO</c>
    /// block, nobody measured it beside the <c>DO</c> block Npgsql's idempotent script puts
    /// every statement into. An answer is added with the server's word.
    /// </summary>
    [TestMethod]
    public void PostgreSQL_writes_no_statement_as_a_constant()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        Assert.AreEqual("NpgsqlSchemaDialect", dialect.GetType().Name);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => dialect.StatementConstant("CREATE INDEX x ON t (a)"));
        StringAssert.Contains(refused.Message, "No SchemaKit package for this provider says how its database reads a statement written as a string constant");
    }

    [TestMethod]
    public void A_model_that_states_a_longer_limit_than_PostgreSQL_keeps_is_not_believed()
    {
        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, ALongerLimitOfItsOwn>());
        StringAssert.Contains(refusal.Message, "is 64 long and this database keeps 63");

        Assert.HasCount(1, Contexts.Diff<Models.Bare, ALongerLimitAndANameThatFits>().Sql());
    }

    /// <summary>A collation and an operator class are counted the same way, and refused where the index is declared in the model.</summary>
    [TestMethod]
    public void A_collation_or_an_operator_class_longer_than_PostgreSQL_keeps_is_refused()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();

        Assert.AreEqual(63, dialect.Name(new string('c', 63)).Name.Length);
        Assert.IsNull(dialect.Name(new string('c', 63)).Finding);
        Assert.IsNotNull(dialect.Name(new string('c', 64)).Finding);
        Assert.IsNotNull(dialect.Name(new string('ä', 32)).Finding);

        var collated = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, LongCollation>());
        StringAssert.Contains(collated.Message, "is 64 bytes long and PostgreSQL keeps 63");
        var classed = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, LongOperatorClass>());
        StringAssert.Contains(classed.Message, "is 64 bytes long and PostgreSQL keeps 63");

        // The limit is the server's, not the model's: a model that states a shorter one for its
        // own names still writes PostgreSQL's.
        Assert.AreEqual(2, Contexts.Diff<Models.Bare, AShortLimitOfItsOwn>().Sql().Count);
    }

    /// <summary>
    /// Issue 284: the kernel's dialect writes a name the database defines bare when it is lower
    /// case, and knows no database's reserved words. PostgreSQL's delimits the words its server
    /// reserves and no other name: every statement a test held before is the text it was. The
    /// list itself is held to the server by
    /// <c>The_words_the_dialect_delimits_are_the_ones_the_server_reserves</c>.
    /// </summary>
    [TestMethod]
    public void A_name_that_is_a_reserved_word_is_delimited_and_no_other_name_is()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        string Written(string name) => dialect.Delimit(dialect.Name(name));

        Assert.AreEqual("\"default\"", Written("default"));
        Assert.AreEqual("\"desc\"", Written("desc"));
        Assert.AreEqual(101, Internal.PgReservedWords.All.Count);
        Assert.AreEqual("", string.Join(" ", Internal.PgReservedWords.All.Where(word => Written(word) != $"\"{word}\"")));

        // What the package writes itself, what the tests declare, and words PostgreSQL knows and does not reserve.
        string[] bare =
        [
            "btree", "hash", "gist", "spgist", "gin", "brin", "btree_gist",
            "fillfactor", "deduplicate_items", "fastupdate", "gin_pending_list_limit", "buffering", "pages_per_range", "autosummarize",
            "text_pattern_ops", "varchar_pattern_ops", "bpchar_pattern_ops", "jsonb_path_ops", "gin_trgm_ops", "int4_minmax_multi_ops", "text_ops",
            "unicode", "ucs_basic", "between", "name", "nulls", "over", "text", "value", "defaults",
        ];
        Assert.AreEqual("", string.Join(" ", bare.Where(name => Written(name) != name)));

        // What was delimited before is delimited as before, through the provider's helper.
        Assert.AreEqual("\"C\"", Written("C"));
        Assert.AreEqual("\"en-US-x-icu\"", Written("en-US-x-icu"));
        Assert.AreEqual("\"DEFAULT\"", Written("DEFAULT"));

        // Issue 401: a name that ends with a line break is no lower-case name, and goes to the
        // helper. Written bare, the server read `c` for `c\n`.
        Assert.AreEqual("\"c\n\"", Written("c\n"));
        Assert.AreEqual("\"c\r\n\"", Written("c\r\n"));
        Assert.AreEqual("\"c\n\"", dialect.Delimit(dialect.Collation("c\n")));
    }

    /// <summary>
    /// Issue 397: a collation is asked for by a member of its own, since SQL Server writes one
    /// otherwise than its other names. PostgreSQL does not: the dialect makes a collation the
    /// name it makes of any other, with the server's limit, and writes it by the same rule,
    /// which is how Npgsql's generator writes a column's collation.
    /// </summary>
    /// <remarks>
    /// The last assertions are a record of Npgsql 11.0.0, whose helper leaves three words bare
    /// that the server reserves: for those the dialect and the generator differ, and the
    /// dialect's is the form the server takes (issue 284).
    /// </remarks>
    [TestMethod]
    public void A_collation_is_written_as_Npgsqls_generator_writes_one()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        string Generated(string collation) => context.GetService<IMigrationsSqlGenerator>().Generate(
        [
            new Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation
            {
                Table = "t", Name = "c", ClrType = typeof(string), ColumnType = "text", IsNullable = true, Collation = collation,
            },
        ]).Single().CommandText;

        foreach (var collation in new[] { "C", "POSIX", "en-US-x-icu", "und-x-icu", "default", "ucs_basic", "unicode", "pg_c_utf8" })
        {
            Assert.IsFalse(dialect.Collation(collation).IsBare, collation);
            Assert.AreEqual(dialect.Name(collation), dialect.Collation(collation));
            StringAssert.Contains(Generated(collation), $" COLLATE {dialect.Delimit(dialect.Collation(collation))}");
        }

        Assert.AreEqual("\"C\"", dialect.Delimit(dialect.Collation("C")));
        Assert.AreEqual("\"default\"", dialect.Delimit(dialect.Collation("default")));
        Assert.AreEqual("ucs_basic", dialect.Delimit(dialect.Collation("ucs_basic")));
        Assert.AreEqual(63, dialect.Collation(new string('c', 63)).Name.Length);
        Assert.IsNotNull(dialect.Collation(new string('c', 64)).Finding);

        foreach (var word in new[] { "collation", "system_user", "tablesample" })
        {
            Assert.AreEqual($"\"{word}\"", dialect.Delimit(dialect.Collation(word)));
            StringAssert.Contains(Generated(word), $" COLLATE {word}");
        }
    }

    /// <summary>
    /// Decided with issue 397: a name that was made bare is written bare by PostgreSQL's
    /// dialect too, also when it is a word the server reserves. Bare is the word of the
    /// dialect that made the name that it must not be delimited, and the rule for the
    /// reserved words is for a name made with <c>Name</c>. PostgreSQL's dialect makes no bare
    /// name, so the names here are made by another dialect, and nothing the package writes
    /// is one of them.
    /// </summary>
    [TestMethod]
    public void A_bare_name_is_written_as_it_says_also_when_the_server_reserves_the_word()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        var other = new BareCollations(new SchemaDialectDependencies(
            context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
            context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>()));
        string Bare(string name) => dialect.Delimit(other.Collation(name));
        string Named(string name) => dialect.Delimit(dialect.Name(name));

        Assert.AreEqual("NpgsqlSchemaDialect", dialect.GetType().Name, "The premise: the dialect that writes is PostgreSQL's.");
        Assert.IsTrue(other.Collation("C").IsBare && other.Collation("desc").IsBare, "The premise: both names are bare.");

        Assert.AreEqual("C", Bare("C"));
        Assert.AreEqual("desc", Bare("desc"));
        Assert.AreEqual("", string.Join(" ", Internal.PgReservedWords.All.Where(word => Bare(word) != word).Order(StringComparer.Ordinal)));

        // Nor is it handed to Npgsql's helper, which delimits a word of its own list and a name with an upper-case letter.
        Assert.AreEqual("over", Bare("over"));
        Assert.AreEqual("Latin1_General_100_CI_AS", Bare("Latin1_General_100_CI_AS"));

        // The control: the same words made with Name, which is what this dialect makes of every name.
        Assert.AreEqual("\"C\"", Named("C"));
        Assert.AreEqual("\"desc\"", Named("desc"));
        Assert.IsFalse(dialect.Name("desc").IsBare || dialect.Collation("desc").IsBare);
    }

    /// <summary>
    /// Issue 304: an identifier goes through the provider's helper, and Npgsql's delimits a
    /// reserved word by a list of its own. Three words the server reserves are not on it, so
    /// the dialect delimits every word of <see cref="Internal.PgReservedWords" /> itself, in
    /// the form the helper writes the others in. Every other identifier is the helper's text.
    /// </summary>
    /// <remarks>
    /// The second assertion is a record of Npgsql 11.0.0: it fails when the helper learns the
    /// three words, or forgets another, and the override is then to be read again.
    /// </remarks>
    [TestMethod]
    public void An_identifier_that_is_a_reserved_word_is_delimited_also_where_Npgsqls_helper_does_not()
    {
        using var context = Contexts.Of<Models.Bare>();
        var (dialect, helper) = (context.GetService<ISchemaDialect>(), context.GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>());
        string Written(string name) => dialect.Delimit(dialect.Identifier(name));

        Assert.AreEqual("", string.Join(" ", Internal.PgReservedWords.All.Where(word => Written(word) != $"\"{word}\"").Order(StringComparer.Ordinal)));
        Assert.AreEqual(
            "collation system_user tablesample",
            string.Join(" ", Internal.PgReservedWords.All.Where(word => helper.DelimitIdentifier(word) == word).Order(StringComparer.Ordinal)));

        string[] others = ["role_grants", "RoleId", "ix_plain", "over", "between", "name", "a b", "with\"quote", "COLLATION"];
        Assert.AreEqual("", string.Join(" ", others.Where(name => Written(name) != helper.DelimitIdentifier(name))));
        Assert.AreEqual("role_grants", Written("role_grants"));
    }

    private sealed class AShortLimitOfItsOwn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(12);
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
            [
                pg.BTree([pg.Key(x => x.Note!).Ops(BTreeOpClass.VarcharPatternOps)], deduplicateItems: true, name: "ix_a"),
                pg.Gin(x => x.Note!, new GinOpClass("gin_trgm_ops_x"), name: "ix_b"),
            ]);
        }
    }

    private sealed class CollatedAndClassed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
            .DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate("C").Ops(BTreeOpClass.TextPatternOps)], name: "ix_collated")]);
    }

    private sealed class ScalarUnderGist : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
            .DeclarePostgres(pg => [pg.Gist([pg.Key(x => x.GranteeId)], fillFactor: 90, name: "gx_grantee")]);
    }

    /// <summary>A dialect whose collation is written otherwise than its other names, as SQL Server's is, and that says what it was asked for.</summary>
    private sealed class BareCollations(SchemaDialectDependencies dependencies) : SchemaDialect(dependencies)
    {
        public List<string> Collations { get; } = [];

        public List<string> Names { get; } = [];

        public List<string> Extensions { get; } = [];

        public override SqlName Collation(string name)
        {
            Collations.Add(name);
            return BareName(name);
        }

        public override SqlName Name(string name)
        {
            Names.Add(name);
            return base.Name(name);
        }

        // The kernel's dialect refuses an extension; this one says which it was asked for.
        public override BaseObjectSource SourceOf(BaseObject needed, Microsoft.EntityFrameworkCore.Metadata.IRelationalModel model)
            => ReferenceEquals(needed.Kind, PgBaseObjectKinds.Extension) ? BaseObjectSource.Ensured : base.SourceOf(needed, model);

        public override void Ensure(BaseObject needed, Microsoft.EntityFrameworkCore.Metadata.IReadOnlyModel model, SchemaSql sql)
            => Extensions.Add(needed.Name.Name);
    }

    /// <summary>What a migration from the bare model to this one is with that dialect in PostgreSQL's place, and what the dialect was asked for.</summary>
    private static (List<string> Statements, BareCollations Dialect) WithBareCollations<TModel>()
        where TModel : ITestModel
    {
        BareCollations? dialect = null;
        var provider = new ServiceCollection().AddEntityFrameworkNpgsql().AddEntityFrameworkSchemaKitNpgsql()
            .AddScoped<ISchemaDialect>(services => dialect = new BareCollations(new SchemaDialectDependencies(
                services.GetRequiredService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>(),
                services.GetRequiredService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>())))
            .BuildServiceProvider();
        Db<T> Context<T>() where T : ITestModel => new(new DbContextOptionsBuilder<Db<T>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        using var from = Context<Models.Bare>();
        using var to = Context<TModel>();
        var statements = to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), to.Relational()).Sql();

        Assert.IsNotNull(dialect);
        return (statements, dialect);
    }

    /// <summary>
    /// The index's contributor asks the dialect for a key's collation by the member for one
    /// (issue 397), and for every other name by <c>Name</c>. PostgreSQL's dialect makes the two
    /// alike, so the dialect here is one that does not: with it the statement has the
    /// collation as that dialect writes one, bare, where PostgreSQL's has <c>"C"</c>.
    /// </summary>
    [TestMethod]
    public void A_keys_collation_is_asked_of_the_dialect_as_a_collation()
    {
        var (statements, dialect) = WithBareCollations<CollatedAndClassed>();

        CollectionAssert.AreEqual(new[] { "CREATE INDEX ix_collated ON role_grants (\"Note\" COLLATE C text_pattern_ops);" }, statements);
        CollectionAssert.AreEqual(new[] { "C" }, dialect.Collations.Distinct().ToList());
        CollectionAssert.DoesNotContain(dialect.Names, "C");
        CollectionAssert.Contains(dialect.Names, "text_pattern_ops");

        // The control: PostgreSQL's own dialect, whose collation is a name like any other.
        CollectionAssert.AreEqual(
            new[] { "CREATE INDEX ix_collated ON role_grants (\"Note\" COLLATE \"C\" text_pattern_ops);" },
            Contexts.Diff<Models.Bare, CollatedAndClassed>().Sql());
    }

    /// <summary>
    /// And nothing else is asked for as a collation: an access method, a storage parameter and
    /// the extension an object needs are names like any other. Asked for as collations they
    /// would be the same text on PostgreSQL, and a bare name on a dialect that writes a
    /// collation otherwise. The same recording dialect, over an exclusion constraint and over
    /// a GiST index on a scalar column, each of which needs <c>btree_gist</c>.
    /// </summary>
    [TestMethod]
    public void Nothing_but_a_collation_is_asked_of_the_dialect_as_one()
    {
        var (constraint, asked) = WithBareCollations<Models.Scheduling>();
        StringAssert.Contains(string.Join("\n", constraint), $"ADD CONSTRAINT {Models.Name} EXCLUDE USING gist");
        Assert.AreEqual("", string.Join(", ", asked.Collations));
        CollectionAssert.Contains(asked.Names, "gist");
        CollectionAssert.AreEqual(new[] { "btree_gist" }, asked.Extensions, "The premise: the constraint needs the extension.");

        var (index, askedForTheIndex) = WithBareCollations<ScalarUnderGist>();
        CollectionAssert.AreEqual(new[] { "CREATE INDEX gx_grantee ON role_grants USING gist (\"GranteeId\") WITH (fillfactor = 90);" }, index);
        Assert.AreEqual("", string.Join(", ", askedForTheIndex.Collations));
        CollectionAssert.Contains(askedForTheIndex.Names, "gist");
        CollectionAssert.Contains(askedForTheIndex.Names, "fillfactor");
        CollectionAssert.AreEqual(new[] { "btree_gist" }, askedForTheIndex.Extensions, "The premise: the index needs the extension.");
    }

    private sealed class LongCollation : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
            .DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate(new string('c', 64))], name: "ix_long")]);
    }

    private sealed class LongOperatorClass : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
            .DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Ops(new BTreeOpClass(new string('t', 64)))], name: "ix_long")]);
    }

    private sealed class KernelOnly(DbContextOptions<KernelOnly> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>();
    }

    /// <summary>
    /// What the override is for, held as a fact about the kernel's dialect: wired without this
    /// package, the same name passes. If this stopped being true the override would guard nothing.
    /// </summary>
    [TestMethod]
    public void The_kernels_own_dialect_lets_the_same_name_through()
    {
        using var context = new KernelOnly(new DbContextOptionsBuilder<KernelOnly>().UseNpgsql(Contexts.Offline).UseSchemaKit().Options);

        Assert.AreEqual(40, context.GetService<ISchemaDialect>().Identifier(FortyTwoByteCharacters).Name.Length);
    }

    private sealed class KernelOnlyDeclaring(DbContextOptions<KernelOnlyDeclaring> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => Models.Scheduling.Build(modelBuilder);
    }

    /// <summary>
    /// <c>UseNpgsql(cs).UseSchemaKit()</c> is the kernel's method and compiles as soon as its
    /// namespace is imported. The declaration passed on the kernel's stamp, and the refusal came at
    /// the first diff, naming a package the consumer already references (#113).
    /// </summary>
    [TestMethod]
    public void The_kernels_call_alone_is_refused_where_a_PostgreSQL_object_is_declared()
    {
        using var context = new KernelOnlyDeclaring(new DbContextOptionsBuilder<KernelOnlyDeclaring>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(Contexts.Offline).UseSchemaKit().Options);

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.Model);

        StringAssert.Contains(refusal.Message, "declares a 'Pg.Exclusion' object");
        StringAssert.Contains(refusal.Message, "Call the UseSchemaKit() of CodoMetis.EFCore.SchemaKit.PostgreSQL on its provider's builder");
    }

    /// <summary>The package's two registrations ask the kernel for its version first; here the two are one build.</summary>
    [TestMethod]
    public void The_package_is_of_the_kernels_version()
        => SchemaKitPackages.RequireKernel(typeof(PgExclusion).Assembly);

    private sealed class LongName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>()
            .DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.Period), name: FortyTwoByteCharacters)]);
    }

    [TestMethod]
    public void A_constraint_name_the_server_would_shorten_is_refused_when_the_model_is_diffed()
    {
        using var context = Contexts.Of<LongName>();

        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => Script(context));
        StringAssert.Contains(refusal.Message, FortyTwoByteCharacters);
    }

    /// <summary>Either order of the two calls leaves PostgreSQL's dialect in place: the kernel's is added with TryAdd, this one replaces.</summary>
    [TestMethod]
    public void The_kernels_call_before_or_after_changes_nothing()
    {
        var before = new DbContextOptionsBuilder<Db<Models.Scheduling>>().UseSchemaKit().UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());
        var after = new DbContextOptionsBuilder<Db<Models.Scheduling>>().UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()).UseSchemaKit();

        foreach (var builder in new[] { before, after })
        {
            using var context = new Db<Models.Scheduling>(builder.Options);

            Assert.AreEqual("NpgsqlSchemaDialect", context.GetService<ISchemaDialect>().GetType().Name);
            // One for the indexes, one for the exclusion constraints, one for the row guards, one for
            // their function and one for 5.x's temporal constraints read out of a snapshot (#18), each once.
            Assert.AreEqual(5, context.GetService<IEnumerable<ISchemaContributor>>().Count());
            StringAssert.Contains(Script(context), $"ADD CONSTRAINT {Models.Name} EXCLUDE");
        }
    }

    [TestMethod]
    public void A_caller_owned_provider_takes_one_call_for_both_packages()
    {
        var provider = new ServiceCollection().AddEntityFrameworkNpgsql().AddEntityFrameworkSchemaKitNpgsql().BuildServiceProvider();
        using var context = new Db<Models.Scheduling>(new DbContextOptionsBuilder<Db<Models.Scheduling>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        Assert.AreEqual("NpgsqlSchemaDialect", context.GetService<ISchemaDialect>().GetType().Name);
        StringAssert.Contains(Script(context), $"ADD CONSTRAINT {Models.Name} EXCLUDE");
    }

    /// <summary>
    /// UseSchemaKit() inside UseNpgsql, and UseInternalServiceProvider after it, which is the order
    /// a reader wrote from the wiring before it said otherwise (#365). EF Core refuses it when the
    /// context is constructed, with its own message: UseSchemaKit() saw no provider yet and took
    /// the ReplaceService entries, and EF Core validates its own options before any extension's,
    /// so SchemaKit has no earlier word. A record of EF Core's behaviour: it fails when EF Core
    /// takes the order, and the guide's row goes then. The order the guide says is the test above.
    /// </summary>
    [TestMethod]
    public void UseSchemaKit_before_a_provider_of_ones_own_is_refused_by_EF_Core()
    {
        var provider = new ServiceCollection().AddEntityFrameworkNpgsql().AddEntityFrameworkSchemaKitNpgsql().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<Db<Models.Scheduling>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())
            .UseInternalServiceProvider(provider)
            .Options;

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() =>
        {
            using var context = new Db<Models.Scheduling>(options);
            _ = context.Model;
        });
        StringAssert.Contains(refused.Message, "A call was made to 'ReplaceService', but Entity Framework is not building its own internal service provider");
    }

    /// <summary>
    /// The kernel's call beside the package's, in either order, or the package's twice: the second
    /// captured SchemaKit's own decorators as the inner services, and the process ended with a
    /// stack overflow (#234).
    /// </summary>
    [TestMethod, DataRow("kernel, then package"), DataRow("package, then kernel"), DataRow("package twice")]
    public void A_second_registration_on_a_caller_owned_provider_changes_nothing(string calls)
    {
        var services = new ServiceCollection().AddEntityFrameworkNpgsql();
        _ = calls switch
        {
            "kernel, then package" => services.AddEntityFrameworkSchemaKit().AddEntityFrameworkSchemaKitNpgsql(),
            "package, then kernel" => services.AddEntityFrameworkSchemaKitNpgsql().AddEntityFrameworkSchemaKit(),
            _                      => services.AddEntityFrameworkSchemaKitNpgsql().AddEntityFrameworkSchemaKitNpgsql(),
        };
        using var provider = services.BuildServiceProvider();
        using var context = new Db<Models.Scheduling>(new DbContextOptionsBuilder<Db<Models.Scheduling>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        Assert.AreEqual("NpgsqlSchemaDialect", context.GetService<ISchemaDialect>().GetType().Name);
        StringAssert.Contains(Script(context), $"ADD CONSTRAINT {Models.Name} EXCLUDE");
    }

    /// <summary>
    /// The package's findings have ids of its own block, <c>SK4xxx</c> (#44, decided 2026-12-21).
    /// The kernel names no provider and cannot say which package has which block, so the package
    /// holds its own kinds to it here: each kind's <c>DiagnosticId</c> is in the block, the id a
    /// finding carries is that constant, and no two kinds share one.
    /// </summary>
    [TestMethod]
    public void Each_finding_of_the_package_has_an_id_of_its_own_block()
    {
        var kinds = typeof(PgExclusion).Assembly.GetTypes()
            .Where(type => typeof(SchemaDiagnostic).IsAssignableFrom(type) && !type.IsAbstract)
            .ToDictionary(type => type.Name, type => (string)type.GetField("DiagnosticId")!.GetValue(null)!);

        Assert.HasCount(Findings.Length, kinds);
        foreach (var (kind, id) in kinds)
            Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(id, @"\ASK4[0-9]{3}\z"), $"{kind} has the id '{id}', outside SK4xxx.");
        Assert.HasCount(kinds.Count, kinds.Values.Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// The package's kinds of findings, written out once (#654). What a row holds is permanent from
    /// 11.0.0: a consumer has the id and the names of the details in a log or a filter, and the kind
    /// and its properties in a pattern. A name that is changed before that is changed here with it.
    /// </summary>
    private static readonly FindingKind[] Findings =
    [
        new("SK4001", "LineBreakInQuotes", "Table Object Part Quoted WayOut", "table object part quoted wayOut"),
        new("SK4002", "JsonMemberNotImmutable", "Table Object Property StoreType WayOut", "table object property storeType wayOut"),
        new("SK4003", "JsonMemberReadAsNull", "Table Object Column Member Name WayOut", "table object column member name wayOut"),
        new("SK4004", "OperatorClassNotTaken", "Table Object Property OperatorClass Method StoreType WayOut", "table object property operatorClass method storeType wayOut"),
        new("SK4005", "IncludedMember", "Table Object Property WayOut", "table object property wayOut"),
        new("SK4006", "ColumnTypeNotTaken", "Table Object Property StoreType Use WayOut", "table object property storeType use wayOut"),
        new("SK4007", "VirtualColumnNotTaken", "Table Object Property WayOut", "table object property wayOut"),
    ];

    [TestMethod]
    public void Every_kind_of_finding_is_the_one_written_out()
        => FindingTable.Holds(typeof(PgExclusion).Assembly, "CodoMetis.EFCore.SchemaKit.PostgreSQL", Findings);
}
