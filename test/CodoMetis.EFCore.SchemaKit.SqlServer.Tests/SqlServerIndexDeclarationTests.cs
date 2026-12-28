using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The index as a value (#378): what the factory builds from lambdas, what it refuses where it
/// is written, and what is stored of it. The stored form is in consumers' snapshots, so it is
/// held here to the character.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerIndexDeclarationTests
{
    private static readonly SqlServerSchema<Invoice> Ss = IndexModels.Ss;

    private static SqlServerKey Column(string path) => new(path);

    // ── What the factory builds ──

    [TestMethod]
    public void One_lambda_is_one_ascending_key()
    {
        var nonclustered = Ss.Nonclustered(x => x.Number).Declaration;

        CollectionAssert.AreEqual(new[] { Column("Number") }, nonclustered.Keys.ToList());
        Assert.AreEqual("nonclustered", nonclustered.Kind);
        Assert.AreEqual(0, nonclustered.Include.Count);
        Assert.IsNull(nonclustered.Name);
        Assert.IsFalse(nonclustered.Unique);
        Assert.IsNull(nonclustered.FillFactor);
        Assert.IsNull(nonclustered.Compression);
        Assert.IsFalse(nonclustered.Online);
        Assert.IsFalse(nonclustered.SortInTempDb);

        var clustered = Ss.Clustered(x => x.IssuedOn).Declaration;

        CollectionAssert.AreEqual(new[] { Column("IssuedOn") }, clustered.Keys.ToList());
        Assert.AreEqual("clustered", clustered.Kind);
        Assert.AreEqual("SqlServer.Index", clustered.Owner);
    }

    [TestMethod]
    public void A_list_keeps_the_keys_in_their_order_with_the_order_of_each()
    {
        CollectionAssert.AreEqual(
            new[] { Column("IssuedOn") with { Descending = true }, Column("Id") },
            IndexModels.ByIssued.Declaration.Keys.ToList());
        CollectionAssert.AreEqual(
            new[] { Column("CustomerId"), Column("Number") with { Descending = true } },
            IndexModels.OneNumber.Declaration.Keys.ToList());

        // Said twice it is still descending, and a record's key has the same method.
        Assert.AreEqual(Column("Number").Desc(), Ss.Key(x => x.Number).Desc().Desc().Key);
    }

    [TestMethod]
    public void Every_option_reaches_the_declaration()
    {
        var index = IndexModels.OneNumber.Declaration;

        Assert.IsTrue(index.Unique);
        CollectionAssert.AreEqual(new[] { "Total", "Note" }, index.Include.ToList());
        Assert.AreEqual(80, index.FillFactor);
        Assert.IsTrue(index.Online);
        Assert.IsTrue(index.SortInTempDb);
        Assert.AreEqual(Compression.Page, index.Compression);
        Assert.AreEqual(IndexModels.OneNumberName, index.Name);

        var clustered = Ss.Clustered(x => x.IssuedOn, unique: true, fillFactor: 100, online: true, sortInTempDb: true, compression: Compression.None, name: "CX").Declaration;

        Assert.AreEqual(
            new SqlServerIndex.Clustered([Column("IssuedOn")]) { Unique = true, FillFactor = 100, Online = true, SortInTempDb = true, Compression = Compression.None, Name = "CX" },
            clustered);
    }

    /// <summary>
    /// A path is what it is for every other declaration: through a complex property, and a
    /// lambda over <c>object</c> boxes a value type, which is no conversion of the column.
    /// </summary>
    [TestMethod]
    public void A_key_and_an_included_column_are_each_the_path_of_a_property()
    {
        var index = Ss.Nonclustered([Ss.Key(x => x.Billing.City), Ss.Key(x => x.Number).Desc()], include: [x => x.Total, x => x.Note, x => x.Billing.Zip]).Declaration;

        CollectionAssert.AreEqual(new[] { Column("Billing.City"), Column("Number").Desc() }, index.Keys.ToList());
        CollectionAssert.AreEqual(new[] { "Total", "Note", "Billing.Zip" }, index.Include.ToList());
    }

    /// <summary>
    /// SQL Server takes a column once in an index, as a key or as a column the index carries
    /// (Msg 1909, <c>A_column_named_twice_in_an_index_is_refused_by_the_server</c>). A property
    /// named twice is refused where it is written, with the property named: by the factory, by
    /// a record's constructor and by a <c>with</c>, since the record checks in <c>init</c>.
    /// </summary>
    [TestMethod]
    public void A_property_named_twice_in_an_index_is_refused_where_it_is_written()
    {
        var number = new SqlServerIndex.Nonclustered([Column("Number")]) { Include = ["Total"] };

        (string Expected, Action Write)[] refused =
        [
            // The factory.
            ("'Number' is a key of the index twice", () => Ss.Nonclustered([Ss.Key(x => x.Number), Ss.Key(x => x.Number).Desc()])),
            ("'IssuedOn' is a key of the index twice", () => Ss.Clustered([Ss.Key(x => x.IssuedOn), Ss.Key(x => x.Id), Ss.Key(x => x.IssuedOn)])),
            ("'Billing.Zip' is a key of the index twice", () => Ss.Nonclustered([Ss.Key(x => x.Billing.Zip), Ss.Key(x => x.Billing.Zip)])),
            ("'Number' is a key of the index and is also a column it carries", () => Ss.Nonclustered(x => x.Number, include: [x => x.Number])),
            ("'Total' is a key of the index and is also a column it carries", () => Ss.Nonclustered([Ss.Key(x => x.Number), Ss.Key(x => x.Total).Desc()], include: [x => x.Note, x => x.Total])),
            ("'Total' is carried by the index twice", () => Ss.Nonclustered(x => x.Number, include: [x => x.Total, x => x.Note, x => x.Total])),

            // A record.
            ("'Number' is a key of the index twice", () => _ = new SqlServerIndex.Nonclustered([Column("Number"), Column("Number").Desc()])),
            ("'Number' is a key of the index twice", () => _ = new SqlServerIndex.Clustered([Column("Number"), Column("Number")])),
            ("'Number' is a key of the index and is also a column it carries", () => _ = new SqlServerIndex.Nonclustered([Column("Number")]) { Include = ["Number"] }),
            ("'Total' is carried by the index twice", () => _ = new SqlServerIndex.Nonclustered([Column("Number")]) { Include = ["Total", "Total"] }),

            // A changed copy.
            ("'Note' is a key of the index twice", () => _ = number with { Keys = [Column("Note"), Column("Number"), Column("Note")] }),
            ("'Note' is a key of the index twice", () => _ = new SqlServerIndex.Clustered([Column("Number")]) with { Keys = [Column("Note"), Column("Note")] }),
            ("'Total' is a key of the index and is also a column it carries", () => _ = number with { Keys = [Column("Number"), Column("Total")] }),
            ("'Number' is a key of the index and is also a column it carries", () => _ = number with { Include = ["Total", "Number"] }),
            ("'Note' is carried by the index twice", () => _ = number with { Include = ["Note", "Note"] }),
            ("'Number' is a key of the index and is also a column it carries", () => Ss.Nonclustered(x => x.Number).Map(index => index with { Include = ["Number"] })),
        ];

        foreach (var (expected, write) in refused)
        {
            var refusal = Assert.ThrowsExactly<ArgumentException>(write, expected);
            StringAssert.Contains(refusal.Message, expected);
            StringAssert.Contains(refusal.Message, "Msg 1909");
        }

        // The premise: each property once is taken, also two members of one complex property,
        // and a path is compared as it is written.
        _ = Ss.Nonclustered([Ss.Key(x => x.Billing.City), Ss.Key(x => x.Billing.Zip)], include: [x => x.Total, x => x.Note]);
        _ = number with { Keys = [Column("Number"), Column("Note")] };
        _ = number with { Include = ["Total", "Note"] };
        _ = new SqlServerIndex.Nonclustered([Column("Number"), Column("number")]) { Include = ["NUMBER"] };
    }

    /// <summary>
    /// A record of what <c>init</c> costs. A key that is also carried is the one rule that reads
    /// two properties of the record, and a <c>with</c> sets them one after the other: each is
    /// checked as it is set, against the other as it is then. So a property that moves from the
    /// carried columns to the keys moves in a <c>with</c> that gives it up first, and the other
    /// order is refused, though what it ends in is an index SQL Server takes. The message says so.
    /// </summary>
    [TestMethod]
    public void A_property_that_moves_between_the_keys_and_the_carried_columns_is_given_up_first()
    {
        var index = new SqlServerIndex.Nonclustered([Column("Number")]) { Include = ["Total"] };
        var moved = new SqlServerIndex.Nonclustered([Column("Number"), Column("Total")]);

        Assert.AreEqual(moved, index with { Include = [], Keys = [Column("Number"), Column("Total")] });

        var refusal = Assert.ThrowsExactly<ArgumentException>(() => _ = index with { Keys = [Column("Number"), Column("Total")], Include = [] });
        StringAssert.Contains(refusal.Message, "set first the list that gives the property up");
    }

    /// <summary>
    /// SQL Server indexes no expression. A key that is more than one property is refused where
    /// it is written, in <c>OnModelCreating</c>, and the message says what SQL Server has in its
    /// place: a computed column that is persisted, as 5.x's message did.
    /// </summary>
    [TestMethod]
    public void A_key_that_is_more_than_one_property_is_refused_where_it_is_written()
    {
        (string Lambda, Action Declare)[] refused =
        [
            ("x => x.Number.ToLower()", () => Ss.Key(x => x.Number.ToLower())),
            ("x => (x.Total + 1)", () => Ss.Key(x => x.Total + 1)),
            ("""x => (x.Number + "-")""", () => Ss.Key(x => x.Number + "-")),
            ("""x => (x.Note ?? "")""", () => Ss.Key(x => x.Note ?? "")),
            ("""x => Raw("lower([Number])")""", () => Ss.Key(x => Sql.Raw<string>("lower([Number])"))),
            ("x => x.Number.Length", () => Ss.Nonclustered(x => x.Number.Length)),
            ("x => x.Number.Trim()", () => Ss.Clustered(x => x.Number.Trim())),
            ("x => x.Number.ToUpper()", () => Ss.Clustered([Ss.Key(x => x.Id), Ss.Key(x => x.Number.ToUpper())])),
        ];

        foreach (var (lambda, declare) in refused)
        {
            var refusal = Assert.ThrowsExactly<NotSupportedException>(declare, lambda);

            StringAssert.Contains(refusal.Message, $"'{lambda}'");
            StringAssert.Contains(refusal.Message, "SQL Server has no index on an expression");
            StringAssert.Contains(refusal.Message, "computed column that is persisted");
        }
    }

    [TestMethod]
    public void An_included_column_is_a_property_and_nothing_more()
    {
        var refusal = Assert.ThrowsExactly<ArgumentException>(() => Ss.Nonclustered(x => x.Id, include: [x => x.Total, x => x.Number.Trim()]));

        StringAssert.Contains(refusal.Message, "'x => x.Number.Trim()'");
        Assert.AreEqual("include", refusal.ParamName);
    }

    /// <summary>What goes around the factory meets its rules at run time: <c>with</c>, a constructor call.</summary>
    [TestMethod]
    public void No_way_around_the_factory_builds_an_index_SQL_Server_has_no_statement_for()
    {
        Assert.ThrowsExactly<ArgumentException>(() => new SqlServerIndex.Nonclustered([]));
        Assert.ThrowsExactly<ArgumentException>(() => new SqlServerIndex.Clustered([]));
        Assert.ThrowsExactly<ArgumentException>(() => Ss.Nonclustered([]));
        Assert.ThrowsExactly<ArgumentException>(() => IndexModels.ByNumber.Map(index => index with { Keys = [] }));
        Assert.ThrowsExactly<ArgumentException>(() => IndexModels.ByIssued.Map(index => index with { Keys = [] }));
        Assert.ThrowsExactly<ArgumentException>(() => new SqlServerIndex.Nonclustered([null!]));
        Assert.ThrowsExactly<ArgumentNullException>(() => new SqlServerIndex.Clustered(null!));
        Assert.ThrowsExactly<ArgumentException>(() => IndexModels.ByNumber.Map(index => index with { Include = [" "] }));
        Assert.ThrowsExactly<ArgumentException>(() => new SqlServerKey(" "));
        Assert.ThrowsExactly<ArgumentNullException>(() => new SqlServerKey(null!));
        Assert.ThrowsExactly<ArgumentException>(() => Column("Number") with { Path = "" });
    }

    /// <summary>The bounds are the server's (<c>The_bounds_of_a_fill_factor_are_the_servers</c>): refused here, where it is written.</summary>
    [TestMethod]
    [DataRow(0), DataRow(101), DataRow(-1)]
    public void A_fill_factor_outside_the_servers_bounds_is_refused(int fillFactor)
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Ss.Nonclustered(x => x.Number, fillFactor: fillFactor));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Ss.Clustered(x => x.Number, fillFactor: fillFactor));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => IndexModels.ByNumber.Map(index => index with { FillFactor = fillFactor }));

        Assert.AreEqual(1, Ss.Nonclustered(x => x.Number, fillFactor: 1).Declaration.FillFactor);
        Assert.AreEqual(100, Ss.Clustered(x => x.Number, fillFactor: 100).Declaration.FillFactor);
    }

    [TestMethod]
    public void A_declaration_compares_by_value()
    {
        var again = Ss.Nonclustered(
            [Ss.Key(x => x.CustomerId), Ss.Key(x => x.Number).Desc()],
            unique: true, include: [x => x.Total, x => x.Note], fillFactor: 80, online: true, sortInTempDb: true, compression: Compression.Page,
            name: IndexModels.OneNumberName);

        Assert.AreEqual(IndexModels.OneNumber, again);
        Assert.AreEqual(IndexModels.OneNumber.Declaration, again.Declaration);
        Assert.AreNotEqual(IndexModels.OneNumber.Declaration, again.Declaration with { Unique = false });
        Assert.AreNotEqual(IndexModels.OneNumber.Declaration, again.Declaration with { Include = ["Total"] });
        Assert.AreNotEqual(IndexModels.OneNumber.Declaration, again.Declaration with { Keys = [again.Declaration.Keys[0].Desc(), again.Declaration.Keys[1]] });
        Assert.AreNotEqual(IndexModels.OneNumber.Declaration, again.Declaration with { Compression = Compression.Row });
        Assert.AreNotEqual(IndexModels.OneNumber.Declaration, again.Declaration with { FillFactor = null });

        // The two cases are two indexes, whatever else they share.
        Assert.AreNotEqual<SqlServerIndex>(new SqlServerIndex.Clustered([Column("Number")]), new SqlServerIndex.Nonclustered([Column("Number")]));
    }

    // ── Over an interface ──

    /// <summary>
    /// A declaration made over an interface goes onto a type that implements it, and reads the
    /// member by its name. Where the type implements the member explicitly, the name is another
    /// property or none, so it is refused (issue 316): <c>Invoice</c>'s column <c>Note</c> is
    /// its public property's, which is not <c>INoted</c>'s member.
    /// </summary>
    [TestMethod]
    public void A_member_implemented_explicitly_is_refused_through_an_interface()
    {
        using (var context = Contexts.Of<IndexModels.ByIssuedThroughAnInterface>())
            Assert.AreEqual("IssuedOn", context.DesignTimeModel().FindEntityType(typeof(Invoice))!.GetDeclarations<SqlServerIndex>().Single().KeyList.Single().Path);

        var noted = SqlServerSchema.For<INoted>();
        ISqlServerDeclaration<Invoice>[] refused =
        [
            noted.Nonclustered(x => x.Note),
            noted.Clustered(x => x.Note),
            noted.Nonclustered([noted.Key(x => x.Id), noted.Key(x => x.Note).Desc()]),

            // An included column is a name too.
            noted.Nonclustered(x => x.Id, include: [x => x.Note]),
        ];

        foreach (var declaration in refused)
        {
            DeclaredWith.Declaration = declaration;
            using var context = Contexts.Uncached<DeclaredWith>();

            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel());

            StringAssert.Contains(refusal.Message, "INoted.Note");
            StringAssert.Contains(refusal.Message, "implements explicitly");
        }

        // The control: the same declarations made over the entity type itself name its own property.
        DeclaredWith.Declaration = Ss.Nonclustered(x => x.Id, include: [x => x.Note]);
        using (var context = Contexts.Uncached<DeclaredWith>())
            Assert.AreEqual(1, context.DesignTimeModel().FindEntityType(typeof(Invoice))!.GetDeclarations<SqlServerIndex>().Count);
    }

    /// <summary><c>Sql.Unchecked</c> lifts no question of whose member is read (#715): around the entity it hid the member from the check, and the filter read the other property's column.</summary>
    [TestMethod]
    public void The_marker_does_not_hide_a_member_implemented_explicitly()
    {
        foreach (var where in new System.Linq.Expressions.Expression<Func<INoted, bool>>[] { x => x.Note == "a", x => Sql.Unchecked(x).Note == "a", x => Sql.Unchecked(x.Note) == "a" })
        {
            DeclaredWith.Declaration = Ss.Nonclustered(x => x.Id).AndWhere(SqlServerSchema.Where(where));
            using var context = Contexts.Uncached<DeclaredWith>();
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel(), where.ToString()).Message, "reads INoted.Note, which Invoice implements otherwise");
        }
    }

    /// <summary>
    /// A declaration of a kind this package does not know, as an index of another package
    /// beside <see cref="SqlServerIndex" /> is: it keeps a path, and nothing here knows where.
    /// </summary>
    private sealed record Foreign(string Path) : ISqlServerObject
    {
        public string Owner => "Test.Foreign";
        public string Kind => "foreign";
        public string? Name => "FX_foreign";
        public int Epoch => 1;
        public void Write(SchemaJsonWriter writer) => writer.String("path", Path);
    }

    /// <summary>What another package hands out in a type of its own.</summary>
    private sealed record Wrapped<TEntity>(ISqlServerObject Declaration) : ISqlServerDeclaration<TEntity>
        where TEntity : class;

    /// <summary>
    /// Issue 441, and 424 for the PostgreSQL package. Which members a declaration reads is known
    /// for this package's own index alone, so one of another package made over an interface
    /// cannot be checked, and is refused: passed through, its path was resolved by the member's
    /// name, to another column, with no error. Refused whether the entity type implements the
    /// member explicitly (<c>Note</c>) or not (<c>Id</c>), since nothing says which members are
    /// read, and in the factory's own type as in a type of the other package's.
    /// </summary>
    [TestMethod]
    public void A_declaration_of_another_package_made_over_an_interface_is_refused()
    {
        ISqlServerDeclaration<Invoice>[] refused =
        [
            new Wrapped<INoted>(new Foreign("Note")),
            new Wrapped<INoted>(new Foreign("Id")),
            new SqlServerDeclaration<INoted, Foreign>(new Foreign("Note")),
        ];

        foreach (var declaration in refused)
        {
            DeclaredWith.Declaration = declaration;
            using var context = Contexts.Uncached<DeclaredWith>();

            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel());

            StringAssert.Contains(refusal.Message, "The Foreign was made over the interface 'INoted' and is a declaration of another package");
            StringAssert.Contains(refusal.Message, "Make the declaration over 'Invoice' itself");
        }

        // The control: made for the entity type itself it is not asked about an interface. It
        // reaches the store, which refuses it for its owner, since no contributor is registered.
        DeclaredWith.Declaration = new Wrapped<Invoice>(new Foreign("Note"));
        using (var context = Contexts.Uncached<DeclaredWith>())
        {
            var message = Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel()).Message;

            StringAssert.Contains(message, "Test.Foreign");
            Assert.IsFalse(message.Contains("was made over the interface", StringComparison.Ordinal), message);
        }
    }

    /// <summary>
    /// This package's own index in a type of another package's is checked as the factory's own
    /// result is: what it was made over is read from what the type implements, and its paths
    /// are known. It went through unchecked, onto <c>Invoice</c>'s other property named
    /// <c>Note</c>.
    /// </summary>
    [TestMethod]
    public void This_packages_index_in_another_packages_type_is_checked_as_the_factorys_own()
    {
        var noted = SqlServerSchema.For<INoted>();

        DeclaredWith.Declaration = new Wrapped<INoted>(noted.Nonclustered(x => x.Note).Declaration);
        using (var context = Contexts.Uncached<DeclaredWith>())
        {
            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel());

            StringAssert.Contains(refusal.Message, "INoted.Note");
            StringAssert.Contains(refusal.Message, "implements explicitly");
        }

        // A member that is the entity type's own property is taken, as from the factory.
        DeclaredWith.Declaration = new Wrapped<INoted>(noted.Nonclustered(x => x.Id).Declaration);
        using (var context = Contexts.Uncached<DeclaredWith>())
            Assert.AreEqual("Id", context.DesignTimeModel().FindEntityType(typeof(Invoice))!.GetDeclarations<SqlServerIndex>().Single().KeyList.Single().Path);
    }

    /// <summary>A model whose one declaration a test sets.</summary>
    private sealed class DeclaredWith : ITestModel
    {
        public static ISqlServerDeclaration<Invoice>? Declaration { get; set; }

        public static void Build(ModelBuilder modelBuilder) => IndexModels.Invoices(modelBuilder).DeclareSqlServer(_ => [Declaration!]);
    }

    // ── What is stored ──

    private static IEntityType Entity<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.DesignTimeModel().FindEntityType(typeof(Invoice))!;
    }

    private static List<IAnnotation> Stored(IEntityType entity)
        => [.. entity.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:SqlServer.Index:", StringComparison.Ordinal)).OrderBy(a => a.Name, StringComparer.Ordinal)];

    /// <summary>
    /// The key and the value as they are written into a snapshot. A change that moves either is a
    /// change of the format: every consumer's next diff would see another declaration.
    /// </summary>
    [TestMethod]
    public void A_named_nonclustered_index_is_stored_as_this()
    {
        var annotation = Stored(Entity<IndexModels.Indexed>()).Single();

        Assert.AreEqual("CodoMetis:SqlServer.Index:150b0198382481cf", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"name":"IX_invoices_number","keys":[{"column":"Number","desc":false}],"unique":false,"include":["Total"],"online":false,"sortInTempDb":false}""",
            annotation.Value);
    }

    /// <summary>A clustered index has no included columns, and stores none: not an empty list either.</summary>
    [TestMethod]
    public void A_named_clustered_index_is_stored_as_this()
    {
        var annotation = Stored(Entity<IndexModels.Clustered>()).Single();

        Assert.AreEqual("CodoMetis:SqlServer.Index:59d0c6adf9114ae7", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"clustered","v":3,"r":1,"name":"CX_invoices_issued","keys":[{"column":"IssuedOn","desc":true},{"column":"Id","desc":false}],"unique":false,"online":false,"sortInTempDb":false}""",
            annotation.Value);
    }

    [TestMethod]
    public void Every_option_is_stored_as_this()
    {
        var annotation = Stored(Entity<IndexModels.WithEveryOption>()).Single();

        Assert.AreEqual("CodoMetis:SqlServer.Index:76e0d96c33de0d47", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"name":"UX_invoices_customer_number","keys":[{"column":"CustomerId","desc":false},{"column":"Number","desc":true}],"unique":true,"include":["Total","Note"],"fillFactor":80,"compression":"page","online":true,"sortInTempDb":true}""",
            annotation.Value);
    }

    /// <summary>Without a name the key is over what the index is, and the two cases have two keys.</summary>
    [TestMethod]
    public void Two_indexes_without_a_name_are_stored_as_this()
    {
        var annotations = Stored(Entity<IndexModels.Unnamed>());

        CollectionAssert.AreEqual(
            new[] { "CodoMetis:SqlServer.Index:3241102f3e1eb7f5", "CodoMetis:SqlServer.Index:47d0f36e45f7022f" },
            annotations.Select(annotation => annotation.Name).ToList());
        Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"CustomerId","desc":false},{"column":"Number","desc":false}],"unique":false,"include":[],"online":false,"sortInTempDb":false}""",
            annotations[0].Value);
        Assert.AreEqual(
            """{"$kind":"clustered","v":3,"r":1,"keys":[{"column":"IssuedOn","desc":false}],"unique":false,"online":false,"sortInTempDb":false}""",
            annotations[1].Value);
    }

    /// <summary>Neither route moves what is stored: a record through the unchecked one is the annotation the factory's value is.</summary>
    [TestMethod]
    public void A_record_is_stored_as_the_factorys_value_is()
    {
        var typed = Stored(Entity<IndexModels.Unnamed>());
        var records = Stored(Entity<IndexModels.UnnamedAsRecords>());

        CollectionAssert.AreEqual(typed.Select(a => a.Name).ToList(), records.Select(a => a.Name).ToList());
        CollectionAssert.AreEqual(typed.Select(a => a.Value).ToList(), records.Select(a => a.Value).ToList());
    }

    /// <summary>A path through a complex property is stored as the path, never as the column.</summary>
    [TestMethod]
    public void A_path_through_a_complex_property_is_stored_as_the_path()
        => Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Billing.City","desc":false},{"column":"Billing.Zip","desc":true}],"unique":false,"include":["Number"],"online":false,"sortInTempDb":false}""",
            Stored(Entity<IndexModels.ByCityAndZip>()).Single().Value);

    /// <summary>
    /// How an index is built is stored and is no part of what the index is (decided with #29):
    /// the value says it, the key is the one of the same index built the plain way.
    /// </summary>
    [TestMethod]
    public void Online_and_the_sort_in_tempdb_are_stored_and_are_not_in_the_key()
    {
        var plain = Stored(Entity<IndexModels.Indexed>()).Single();
        var online = Stored(Entity<IndexModels.IndexedBuiltOnline>()).Single();

        Assert.AreEqual(plain.Name, online.Name);
        Assert.AreEqual(
            ((string)plain.Value!).Replace("\"online\":false,\"sortInTempDb\":false", "\"online\":true,\"sortInTempDb\":true"),
            online.Value);

        var read = Entity<IndexModels.IndexedBuiltOnline>().GetDeclarations<SqlServerIndex>().Single();
        Assert.IsTrue(read.Online);
        Assert.IsTrue(read.SortInTempDb);
    }

    /// <summary>
    /// Without a name the key is a hash of what the index is. Each of the two build options
    /// leaves it where it was, and a fill factor and a compression, which are in the catalog,
    /// each move it.
    /// </summary>
    [TestMethod]
    public void Of_an_index_without_a_name_the_key_holds_what_the_index_is_and_not_how_it_is_built()
    {
        var plain = new SqlServerIndex.Nonclustered([Column("Number")]);

        var key = KeyOf(plain);
        Assert.AreEqual(key, KeyOf(plain with { Online = true }));
        Assert.AreEqual(key, KeyOf(plain with { SortInTempDb = true }));
        Assert.AreNotEqual(key, KeyOf(plain with { FillFactor = 90 }));
        Assert.AreNotEqual(key, KeyOf(plain with { Compression = Compression.Page }));
        Assert.AreNotEqual(key, KeyOf(plain with { Unique = true }));
        Assert.AreNotEqual(key, KeyOf(plain with { Include = ["Total"] }));
        Assert.AreNotEqual(key, KeyOf(plain with { Keys = [Column("Number").Desc()] }));
        Assert.AreNotEqual(key, KeyOf(new SqlServerIndex.Clustered([Column("Number")])));

        static string KeyOf(SqlServerIndex index)
        {
            Held.Declaration = index;
            using var context = Contexts.Uncached<Held>();
            return Stored(context.DesignTimeModel().FindEntityType(typeof(Invoice))!).Single().Name;
        }
    }

    /// <summary>A model whose one record a test sets, for the keys of records that differ in one thing.</summary>
    private sealed class Held : ITestModel
    {
        public static SqlServerIndex? Declaration { get; set; }

        public static void Build(ModelBuilder modelBuilder) => IndexModels.Invoices(modelBuilder, heap: true).DeclareSqlServerUnchecked([Declaration!]);
    }

    private sealed class EveryCase : ITestModel
    {
        public static readonly SqlServerIndex[] Declared =
        [
            IndexModels.ByIssued.Declaration,
            IndexModels.OneNumber.Declaration,
            IndexModels.ByNumber.Declaration,
            new SqlServerIndex.Nonclustered([new SqlServerKey("Billing.City").Desc()]) { Compression = Compression.None, FillFactor = 1 },
            new SqlServerIndex.Nonclustered([new SqlServerKey("Total")]) { Compression = Compression.Row, Unique = true, SortInTempDb = true, Name = "ux_total" },
        ];

        public static void Build(ModelBuilder modelBuilder) => IndexModels.Invoices(modelBuilder, heap: true).DeclareSqlServerUnchecked(Declared);
    }

    /// <summary>Every option comes back from the read model as the value that was declared.</summary>
    [TestMethod]
    public void The_read_model_returns_the_values_that_were_declared()
    {
        var entity = Entity<EveryCase>();

        CollectionAssert.AreEquivalent(EveryCase.Declared, entity.GetDeclarations<SqlServerIndex>().ToList());
        Assert.AreEqual(IndexModels.OneNumber.Declaration, entity.FindDeclaration<SqlServerIndex>(IndexModels.OneNumberName));
        Assert.IsNull(entity.FindDeclaration<SqlServerIndex>("IX_none"));
    }

    private static SqlServerIndex ReadBack(string value)
    {
        var entity = (IMutableEntityType)new ModelBuilder().Entity<Invoice>().Metadata;
        entity.SetAnnotation("CodoMetis:SqlServer.Index:0000000000000000", value);
        return entity.GetDeclarations<SqlServerIndex>().Single();
    }

    /// <summary>
    /// What a newer version wrote and this one does not know is refused, never read as something
    /// else: a declaration that comes out of a snapshot as another one is a migration nobody asked
    /// for. Nothing has a default: a flag that is not there is not false. The last four rows are
    /// an index no version writes and SQL Server builds for nobody, a column named twice: the
    /// reader makes a record, and the record refuses it as it does where it is written.
    /// </summary>
    [TestMethod]
    [DataRow("""{"$kind":"columnstore","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"online":false,"sortInTempDb":false}""", "kind 'columnstore'")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number"}],"unique":false,"include":[],"online":false,"sortInTempDb":false}""", "desc")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"desc":false}],"unique":false,"include":[],"online":false,"sortInTempDb":false}""", "column")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false,"nulls":"last"}],"unique":false,"include":[],"online":false,"sortInTempDb":false}""", "nulls")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"include":[],"online":false,"sortInTempDb":false}""", "unique")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"online":false,"sortInTempDb":false}""", "include")]
    [DataRow("""{"$kind":"clustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":["Total"],"online":false,"sortInTempDb":false}""", "include")]
    [DataRow("""{"$kind":"clustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"where":[{"col":"Note"}," IS NULL"],"online":false,"sortInTempDb":false}""", "where")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"sortInTempDb":false}""", "online")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"online":false}""", "sortInTempDb")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"fillFactor":0,"online":false,"sortInTempDb":false}""", "from 1 to 100")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"compression":"columnstore","online":false,"sortInTempDb":false}""", "'columnstore'")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[],"unique":false,"include":[],"online":false,"sortInTempDb":false}""", "at least one key")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false},{"column":"Number","desc":true}],"unique":false,"include":[],"online":false,"sortInTempDb":false}""", "'Number' is a key of the index twice")]
    [DataRow("""{"$kind":"clustered","v":3,"r":1,"keys":[{"column":"Number","desc":false},{"column":"Number","desc":false}],"unique":false,"online":false,"sortInTempDb":false}""", "'Number' is a key of the index twice")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":["Number"],"online":false,"sortInTempDb":false}""", "'Number' is a key of the index and is also a column it carries")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":["Total","Total"],"online":false,"sortInTempDb":false}""", "'Total' is carried by the index twice")]
    [DataRow("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"online":false,"sortInTempDb":false,"padIndex":true}""", "padIndex")]
    public void A_stored_form_this_version_does_not_know_is_refused(string value, string expected)
    {
        var refusal = Assert.Throws<Exception>(() => ReadBack(value));
        StringAssert.Contains(refusal.Message, expected);
    }

    /// <summary>The premise of the rows above: the form each of them departs from is read.</summary>
    [TestMethod]
    public void The_stored_form_is_read_back_as_the_declaration()
    {
        Assert.AreEqual(
            new SqlServerIndex.Nonclustered([Column("Number")]),
            ReadBack("""{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"Number","desc":false}],"unique":false,"include":[],"online":false,"sortInTempDb":false}"""));
        Assert.AreEqual(
            new SqlServerIndex.Clustered([Column("Number").Desc()]) { Unique = true, FillFactor = 90, Compression = Compression.Row, Online = true },
            ReadBack("""{"$kind":"clustered","v":3,"r":1,"keys":[{"column":"Number","desc":true}],"unique":true,"fillFactor":90,"compression":"row","online":true,"sortInTempDb":false}"""));
    }
}
