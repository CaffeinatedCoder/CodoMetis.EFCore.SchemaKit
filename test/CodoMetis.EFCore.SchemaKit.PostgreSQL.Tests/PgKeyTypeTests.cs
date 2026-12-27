using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A key PostgreSQL does not take for its column's type, <see cref="ColumnTypeNotTaken" />, and a generated
/// column that is not stored, <see cref="VirtualColumnNotTaken" />, are refused at the diff (#560),
/// without a server. Which types those are is <see cref="TakenGridTests" />' and
/// <see cref="Integration.TakenGridLiveTests" />'s to hold.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgKeyTypeTests
{
    public sealed class Paper
    {
        public int Id { get; set; }
        public string? Text { get; set; }
        public string? Upper { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public PaperPlace Place { get; set; } = new();
        public PaperContent Content { get; set; } = new();
    }

    public sealed class PaperPlace
    {
        public string? City { get; set; }
        public string? CityUpper { get; set; }
    }

    public sealed class PaperContent
    {
        public int No { get; set; }
        public string? Kind { get; set; }
    }

    private static TakenGrid.Context Papers(string? type, Action<EntityTypeBuilder<Paper>>? configure, params Func<PgSchema<Paper>, IPgDeclaration<Paper>>[] declared)
        => TakenGrid.Context.With(modelBuilder =>
        {
            var paper = modelBuilder.Entity<Paper>().ToTable("papers");
            paper.ComplexProperty(x => x.Place);
            paper.ComplexProperty(x => x.Content, content => content.ToJson());
            if (type is not null) paper.Property(x => x.Text).HasColumnType(type);
            configure?.Invoke(paper);
            foreach (var declare in declared) paper.DeclarePostgres(pg => [declare(pg)]);
        });

    private static void Virtual(EntityTypeBuilder<Paper> paper)
    {
        paper.Property(x => x.Upper).HasComputedColumnSql("upper(\"Text\")");
        paper.ComplexProperty(x => x.Place, place => place.Property(x => x.CityUpper).HasComputedColumnSql("upper(\"Place_City\")"));
    }

    /// <summary>The findings, alike as the target of Up, as the source of Down and to the verifier, which opens no connection for them.</summary>
    private static IReadOnlyList<SchemaDiagnostic> Refused(TakenGrid.Context context)
    {
        using var bare = Papers(null, null);
        var differ = context.GetService<IMigrationsModelDiffer>();
        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(bare.Relational(), context.Relational()));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(context.Relational(), bare.Relational()));
        var verified = Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
        Assert.AreEqual(up.Message, down.Message);
        Assert.AreEqual(up.Message, verified.Message);
        return up.Diagnostics;
    }

    private static void Taken(string? type, Action<EntityTypeBuilder<Paper>>? configure, params Func<PgSchema<Paper>, IPgDeclaration<Paper>>[] declared)
    {
        using var context = Papers(type, configure, declared);
        Assert.AreEqual("", TakenGrid.Said(context));
        using var bare = Papers(type, configure);
        Assert.HasCount(declared.Length, context.GetService<IMigrationsModelDiffer>().GetDifferences(bare.Relational(), context.Relational()).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>()
            .Where(operation => !operation.Sql.Contains("EXTENSION", StringComparison.Ordinal)).ToList());
    }

    // ── A key's type ──

    /// <summary>The id, the kind's name, the names of its details and its message are permanent once they ship.</summary>
    [TestMethod]
    public void A_key_of_a_type_without_a_class_is_refused_verbatim()
    {
        using var context = Papers("json", null, pg => pg.BTree(x => x.Text, name: "ix_text"));
        var finding = Assert.IsInstanceOfType<ColumnTypeNotTaken>(Refused(context).Single());

        Assert.AreEqual("SK4006", finding.Id);
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "papers",
                ["object"] = "Pg.Index btree 'ix_text' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper",
                ["property"] = "Text",
                ["storeType"] = "json",
                ["use"] = "a key of a btree index",
                ["wayOut"] = finding.WayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            "SK4006: Pg.Index btree 'ix_text' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper on the table 'papers' has 'Text' as a key of a btree index, and PostgreSQL does not take a column of the type 'json' there. " + finding.WayOut,
            finding.Message);

        // What the message says to do.
        Taken("jsonb", null, pg => pg.BTree(x => x.Text, name: "ix_text"));
        Taken("json", null, pg => pg.BTree(x => Sql.Raw<string>("({Text} ->> 'kind')"), name: "ix_text"));
        Taken("json", null, pg => pg.BTree([pg.Key(x => x.Text!).Ops(new BTreeOpClass("json_by_text_ops"))], name: "ix_text"));
    }

    /// <summary>
    /// <c>pg.Equal</c> over a <c>citext</c>: <c>btree_gist</c> takes the type and has no <c>=</c>
    /// for it (42809). The lower case of it is a <c>text</c>, which the message says to compare.
    /// </summary>
    [TestMethod]
    public void An_element_compared_by_equality_is_refused_for_a_type_an_exclusion_constraint_has_none_for()
    {
        using var context = Papers("citext", null, pg => pg.Exclusion(pg.Equal(x => x.Text).Overlaps(x => x.During), name: "ex_text"));
        var finding = Assert.IsInstanceOfType<ColumnTypeNotTaken>(Refused(context).Single());
        Assert.AreEqual(("Text", "citext", "an element compared by ="), (finding.Property, finding.StoreType, finding.Use));
        StringAssert.Contains(finding.WayOut, "pg.Equal(x => x.Name.ToLower())");

        Taken("citext", null, pg => pg.Exclusion(pg.Equal(x => x.Text!.ToLower()).Overlaps(x => x.During), name: "ex_text"));
        Taken("text", null, pg => pg.Exclusion(pg.Equal(x => x.Text).Overlaps(x => x.During), name: "ex_text"));
        // Another operator over any type is left to the server, as its name says.
        Taken("json", null, pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Text, "&&"), name: "ex_text"));
    }

    /// <summary>A key that states a collation over a type that has none (42804), also where it names its class; a type that is no key there either is one finding.</summary>
    [TestMethod]
    public void A_collation_on_a_key_of_a_type_without_one_is_refused()
    {
        using var context = Papers("jsonb", null, pg => pg.BTree([pg.Key(x => x.Text!).Collate("C")], name: "ix_text"));
        var finding = Assert.IsInstanceOfType<ColumnTypeNotTaken>(Refused(context).Single());
        Assert.AreEqual(("Text", "jsonb", "a key with the collation 'C'"), (finding.Property, finding.StoreType, finding.Use));
        Taken("jsonb", null, pg => pg.BTree(x => x.Text, name: "ix_text"));

        using var named = Papers("jsonb", null, pg => pg.BTree([pg.Key(x => x.Text!).Collate("C").Ops(new BTreeOpClass("my_ops"))], name: "ix_text"));
        Assert.HasCount(1, Refused(named));

        using var json = Papers("json", null, pg => pg.BTree([pg.Key(x => x.Text!).Collate("C")], name: "ix_text"));
        Assert.AreEqual("a key of a btree index", Assert.IsInstanceOfType<ColumnTypeNotTaken>(Refused(json).Single()).Use);
    }

    /// <summary>Every name PostgreSQL has for a type, with its modifiers and in any case, is the type.</summary>
    [TestMethod]
    [DataRow("FLOAT8", "spgist")]
    [DataRow("numeric(10, 2)", "spgist")]
    [DataRow("char(5)", "spgist")]
    [DataRow("timestamp(3) with time zone", "spgist")]
    [DataRow("double  precision", "spgist")]
    [DataRow("varbit(8)", "hash")]
    [DataRow("varchar(20)[]", "gist")]
    public void A_type_is_known_by_each_of_its_names(string storeType, string method) => Assert.IsTrue(Internal.PgKeyTypes.HasNoClass(method, storeType));

    /// <summary>The names, held verbatim: one that stood for another type would be judged as that. <c>TakenGridLiveTests</c> asks the server for each.</summary>
    [TestMethod]
    public void Each_other_name_stands_for_the_type_PostgreSQL_has_it_for()
        => CollectionAssert.AreEqual(
            new[]
            {
                "bool = boolean", "bpchar = character", "char = character", "decimal = numeric", "float4 = real", "float8 = double precision", "int = integer",
                "int2 = smallint", "int4 = integer", "int8 = bigint", "time = time without time zone", "timestamp = timestamp without time zone",
                "timestamptz = timestamp with time zone", "timetz = time with time zone", "varbit = bit varying", "varchar = character varying",
            },
            Internal.PgKeyTypes.Aliases.Select(alias => $"{alias.Key} = {alias.Value}").Order(StringComparer.Ordinal).ToList());

    private enum Seg
    {
        Front,
        Back,
    }

    private sealed class Leg
    {
        public int Id { get; set; }
        public Seg Part { get; set; }
        public Seg[] Parts { get; set; } = [];
    }

    private sealed class Legs(bool mapped, bool elsewhere = false) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .ReplaceService<IModelCacheKeyFactory, ByMapping>()
            .UseNpgsql("Host=nowhere", o => { o.UseSchemaKit(); if (mapped) o.MapEnum<Seg>("seg"); if (elsewhere) o.MapEnum<Seg>("seg", "ext"); });

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var leg = modelBuilder.Entity<Leg>().ToTable("legs");
            if (!mapped)
            {
                leg.Property(x => x.Part).HasConversion<string>().HasColumnType("seg");
                leg.Ignore(x => x.Parts);
            }

            leg.DeclarePostgres(pg => [pg.Hash(x => x.Part, name: "ix_part")]);
            if (mapped) leg.DeclarePostgres(pg => [pg.Gin(x => x.Parts, name: "ix_parts")]);
        }

        private (bool, bool) Mapped => (mapped, elsewhere);

        private sealed class ByMapping : IModelCacheKeyFactory
        {
            public object Create(DbContext context, bool designTime) => (((Legs)context).Mapped, designTime);
        }
    }

    /// <summary>
    /// An enum the model maps under the name of a type an extension brings is the enum, which the
    /// server takes under hash where it takes no <c>seg</c> of the extension's.
    /// </summary>
    [TestMethod]
    public void An_enum_named_like_an_extensions_type_is_not_judged_as_that()
    {
        static IReadOnlyList<Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation> First(Legs context)
            => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational());

        using var own = new Legs(mapped: true);
        CollectionAssert.AreEqual(new[] { "seg", "seg[]" }, own.Relational().Tables.Single().Columns.Where(column => column.Name != "Id").Select(column => column.StoreType).ToList());
        Assert.AreEqual(2, First(own).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Count());

        using var extensions = new Legs(mapped: false);
        var finding = Assert.ThrowsExactly<SchemaValidationException>(() => First(extensions)).Diagnostics.Single();
        Assert.AreEqual("seg", Assert.IsInstanceOfType<ColumnTypeNotTaken>(finding).StoreType);

        // An enum of that name in another schema is another type, ext.seg, and says nothing of the column's (#588).
        using var beside = new Legs(mapped: false, elsewhere: true);
        Assert.AreEqual("ext", beside.Relational().Model.GetPostgresEnums().Single().Schema);
        Assert.IsInstanceOfType<ColumnTypeNotTaken>(Assert.ThrowsExactly<SchemaValidationException>(() => First(beside)).Diagnostics.Single());
    }

    // ── A virtual column ──

    /// <summary>
    /// Whatever an index or a constraint reads a virtual column for, PostgreSQL has none over it
    /// (0A000): as a key, carried, in an expression, in a condition, as an element. A column of a
    /// complex property is named by its path. A stored one is taken, and a row guard reads either.
    /// </summary>
    [TestMethod]
    public void A_virtual_column_is_refused_wherever_an_index_or_a_constraint_reads_it()
    {
        Func<PgSchema<Paper>, IPgDeclaration<Paper>>[] readers =
        [
            pg => pg.BTree(x => x.Upper, name: "key"),
            pg => pg.BTree(x => x.Id, include: [x => x.Upper], name: "carried"),
            pg => pg.BTree(x => x.Upper!.Trim(), name: "expression"),
            pg => pg.BTree(x => x.Id, where: x => x.Upper != null && x.Upper != "A", name: "condition"),
            pg => pg.Exclusion(pg.Equal(x => x.Upper).Overlaps(x => x.During), name: "element"),
            pg => pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Upper != null, name: "constraints_condition"),
        ];
        using var context = Papers(null, Virtual, readers);
        var findings = Refused(context).Select(finding => Assert.IsInstanceOfType<VirtualColumnNotTaken>(finding)).ToList();
        Assert.HasCount(readers.Length, findings);
        Assert.IsTrue(findings.All(finding => finding is { Property: "Upper", Table: "papers" }));

        var key = findings.Single(finding => finding.Object.Contains("'key'", StringComparison.Ordinal));
        Assert.AreEqual("SK4007", key.Id);
        CollectionAssert.AreEqual(
            new Dictionary<string, string> { ["table"] = "papers", ["object"] = "Pg.Index btree 'key' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper", ["property"] = "Upper", ["wayOut"] = key.WayOut }.ToList(),
            key.Details.ToList());
        Assert.AreEqual(
            "SK4007: Pg.Index btree 'key' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper on the table 'papers' reads 'Upper', a generated column that is not stored, and PostgreSQL has no index and no exclusion constraint over one (0A000). " + key.WayOut,
            key.Message);

        using var complex = Papers(null, Virtual, pg => pg.BTree(x => x.Place.CityUpper, name: "city"));
        Assert.AreEqual("Place.CityUpper", Assert.IsInstanceOfType<VirtualColumnNotTaken>(Refused(complex).Single()).Property);

        Taken(null, paper => paper.Property(x => x.Upper).HasComputedColumnSql("upper(\"Text\")", stored: true), readers);
        Taken(null, Virtual, pg => pg.BTree(x => x.Text!.ToUpper(), name: "key"));

        // Npgsql's own generated column for full text search is stored, and says so by itself.
        Taken(null, paper => paper.Property<NpgsqlTsVector>("Search").IsGeneratedTsVectorColumn("english", nameof(Paper.Text)),
            pg => pg.Gin(x => Sql.Raw<NpgsqlTsVector>("{Search}"), name: "ix_search"));

        using var guard = TakenGrid.Context.With(modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            var paper = modelBuilder.Entity<Paper>().ToTable("papers");
            paper.ComplexProperty(x => x.Place);
            paper.ComplexProperty(x => x.Content, content => content.ToJson());
            Virtual(paper);
            paper.DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => x.Upper != null)]);
        });
        Assert.AreEqual("", TakenGrid.Said(guard));
    }

    // ── What is not judged ──

    /// <summary>
    /// The server's to judge: a table the model does not create, a type nobody asked about, a
    /// class an extension may bring, an expression, SQL written by hand and a member of a JSON document.
    /// </summary>
    [TestMethod]
    public void What_the_model_does_not_know_is_left_to_the_server()
    {
        Taken("json", paper => { Virtual(paper); paper.ToTable("papers", table => table.ExcludeFromMigrations()); },
            pg => pg.BTree(x => x.Text, name: "ix_text"),
            pg => pg.BTree(x => x.Upper, name: "ix_upper"),
            pg => pg.Exclusion(pg.Equal(x => x.Text).Overlaps(x => x.During), name: "ex_text"),
            pg => pg.BTree([pg.Key(x => x.Text!).Ops(BTreeOpClass.TextPatternOps)], name: "ix_class"));
        Taken("my_note", null, pg => pg.SpGist(x => x.Text, name: "ix_text"));
        Taken("text", null, pg => pg.Gin(x => x.Text, name: "ix_text"));
        Taken("json", null, pg => pg.BTree(x => Sql.Raw<string>("\"Text\""), name: "ix_text"));
        // By its document's column it would be a jsonb, which has no collation.
        Taken(null, null, pg => pg.BTree([pg.Key(x => x.Content.Kind!).Collate("C")], name: "ix_kind"));
    }

    /// <summary>
    /// A type in quotes or with its schema is the type of its bare name (#715): an extension's is often in a schema of its own. So a type of one's
    /// own that has a built-in's name is read as the built-in, which the package's page says.
    /// </summary>
    [TestMethod]
    [DataRow("pg_catalog.json"), DataRow("\"json\""), DataRow("shop.json"), DataRow("\"shop\".\"json\""), DataRow("ext.lquery"), DataRow("pg_catalog.jsonpath")]
    public void A_type_by_another_name_is_judged_as_by_its_own(string storeType)
    {
        using var context = Papers(storeType, null, pg => pg.BTree(x => x.Text, name: "ix_text"));
        Assert.AreEqual(storeType, Refused(context).OfType<ColumnTypeNotTaken>().Single().StoreType);
    }

    /// <summary>
    /// And by every other rule that asks what type a column is: a class of PostgreSQL's own is judged, the collation a text has anyway is no
    /// other key, and a type with a GiST class of its own brings no <c>btree_gist</c>.
    /// </summary>
    [TestMethod]
    [DataRow("{0}"), DataRow("pg_catalog.{0}"), DataRow("\"{0}\""), DataRow("\"ext\".\"{0}\"")]
    public void Every_rule_reads_a_type_by_its_bare_name(string form)
    {
        string Named(string type) => form.Replace("{0}", type, StringComparison.Ordinal);

        using var withAClass = Papers(Named("jsonb"), null, pg => pg.BTree([pg.Key(x => x.Text!).Ops(BTreeOpClass.TextPatternOps)], name: "ix_class"));
        Assert.IsInstanceOfType<OperatorClassNotTaken>(Refused(withAClass).Single());

        StringAssert.EndsWith(Statements(Named("text"), pg => pg.BTree([pg.Key(x => x.Text!).Collate("default")], name: "ix_text")).Single(), "(\"Text\");");

        Func<PgSchema<Paper>, IPgDeclaration<Paper>> overlapping = pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Text, "&&"), name: "ex_text");
        Assert.HasCount(1, Statements(Named("ltree"), overlapping));
        Assert.HasCount(2, Statements(Named("citext"), overlapping));
    }

    private static List<string> Statements(string type, Func<PgSchema<Paper>, IPgDeclaration<Paper>> declared)
    {
        using var context = Papers(type, null, declared);
        using var bare = Papers(type, null);
        return [.. context.GetService<IMigrationsModelDiffer>().GetDifferences(bare.Relational(), context.Relational()).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Select(operation => operation.Sql)];
    }

    /// <summary>
    /// The control of the class above (#660): the same key on a table the model creates is
    /// <c>SK4004</c>, one finding for each index. And so is one over a member of a document on a
    /// table it does not create, whose type is the cast's.
    /// </summary>
    [TestMethod]
    public void A_class_is_judged_on_a_table_the_model_creates_and_over_a_member_on_any()
    {
        using var created = Papers("json", null, pg => pg.BTree([pg.Key(x => x.Text!).Ops(BTreeOpClass.TextPatternOps)], name: "ix_class"), pg => pg.BTree([pg.Key(x => x.Text!).Ops(BTreeOpClass.TextPatternOps)], name: "ix_other"));
        CollectionAssert.AreEquivalent(
            new[] { "Pg.Index btree 'ix_class' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper, papers, Text json", "Pg.Index btree 'ix_other' on CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.PgKeyTypeTests+Paper, papers, Text json" },
            Refused(created).OfType<OperatorClassNotTaken>().Select(f => $"{f.Object}, {f.Table}, {f.Property} {f.StoreType}").ToList());

        using var excluded = Papers(null, paper => paper.ToTable("papers", table => table.ExcludeFromMigrations()), pg => pg.BTree([pg.Key(x => x.Content.No).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix_no"));
        Assert.AreEqual("Content.No integer", Refused(excluded).OfType<OperatorClassNotTaken>().Select(f => $"{f.Property} {f.StoreType}").Single());
    }

    /// <summary>A document's own column is a <c>jsonb</c>, which has no class under GiST.</summary>
    [TestMethod]
    public void A_documents_column_is_judged_by_its_type()
    {
        using var context = Papers(null, null, pg => pg.Gist(x => x.Content, name: "ix_content"));
        var finding = Assert.IsInstanceOfType<ColumnTypeNotTaken>(Refused(context).Single());
        Assert.AreEqual(("Content", "jsonb", "a key of a gist index"), (finding.Property, finding.StoreType, finding.Use));
        Taken(null, null, pg => pg.Gin(x => x.Content, name: "ix_content"));
    }
}
