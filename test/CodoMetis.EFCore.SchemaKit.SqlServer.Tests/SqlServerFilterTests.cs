using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The condition of a nonclustered index (#379): what the factory takes for <c>where:</c>, what
/// is stored of it, and what is refused before a migration exists because SQL Server takes no
/// such filter. Without a server; <c>SqlServerFilterLiveTests</c> holds every form here against
/// SQL Server 2022, the taken ones and the refused ones alike.
/// </summary>
[TestClass]
public sealed class SqlServerFilterTests
{
    private static readonly SqlServerSchema<Ticket> Ss = Tickets.Ss;

    private static List<IAnnotation> Stored(IEntityType entity)
        => [.. entity.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:SqlServer.Index:", StringComparison.Ordinal)).OrderBy(a => a.Name, StringComparer.Ordinal)];

    private static IAnnotation StoredOf(Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>> declare)
    {
        using var context = Tickets.Declaring(ss => [declare(ss)]);
        return Stored(context.Entity()).Single();
    }

    /// <summary>The filter of the one index a model declares, as its first migration writes it.</summary>
    private static string FilterOf(Expression<Func<Ticket, bool>> where, Action<Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<Ticket>>? configure = null)
    {
        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: where, name: "IX_filtered")], configure);
        var statement = Tickets.Unwrapped(context.First().Sql().Single());

        const string prefix = "CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE ";
        StringAssert.StartsWith(statement, prefix);
        return statement[prefix.Length..];
    }

    // ── What the factory builds ──

    [TestMethod]
    public void A_condition_is_held_as_it_was_written_until_the_model_is_built()
    {
        var index = Ss.Nonclustered(x => x.QueueId, where: x => x.Open && x.ClosedOn == null).Declaration;

        Assert.IsNotNull(index.Where);
        Assert.IsFalse(index.Where.Template.IsBound);
        StringAssert.Contains(index.Where.ToString(), "x.Open");

        Assert.IsNull(Ss.Nonclustered(x => x.QueueId).Declaration.Where);
        Assert.IsNull(Ss.Nonclustered([Ss.Key(x => x.QueueId)], where: null).Declaration.Where);
        Assert.AreEqual(index, Ss.Nonclustered([Ss.Key(x => x.QueueId)], where: x => x.Open && x.ClosedOn == null).Declaration);

        // The condition is part of what the index is: with it, another value.
        Assert.AreNotEqual(Ss.Nonclustered(x => x.QueueId).Declaration, index);
    }

    // ── What is stored ──

    /// <summary>
    /// The key and the value as they are written into a snapshot: the condition as segments,
    /// between the compression and how the index is built. A change that moves either is a
    /// change of the format.
    /// </summary>
    [TestMethod]
    public void A_named_index_with_a_condition_is_stored_as_this()
    {
        var annotation = StoredOf(ss => ss.Nonclustered(x => x.QueueId, unique: true, where: x => x.Open && x.ClosedOn == null, include: [x => x.Title], name: "UX_tickets_open"));

        Assert.AreEqual("CodoMetis:SqlServer.Index:d5e89191a568b1bf", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"name":"UX_tickets_open","keys":[{"column":"QueueId","desc":false}],"unique":true,"include":["Title"],"where":["(",{"col":"Open"}," = CAST(1 AS bit) AND ",{"col":"ClosedOn"}," IS NULL)"],"online":false,"sortInTempDb":false}""",
            annotation.Value);
    }

    /// <summary>SQL written by hand is another kind of segment, and a column it names by a path is a column.</summary>
    [TestMethod]
    public void An_index_without_a_name_and_with_a_condition_by_hand_is_stored_as_this()
    {
        var annotation = StoredOf(ss => ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), compression: Compression.Row));

        Assert.AreEqual("CodoMetis:SqlServer.Index:9beecac37227479e", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"QueueId","desc":false}],"unique":false,"include":[],"compression":"row","where":[{"col":"Rank"},{"raw":" IN (1, 2)"}],"online":false,"sortInTempDb":false}""",
            annotation.Value);
    }

    /// <summary>
    /// What slice B stored for an index without a condition has not moved. The key and the
    /// value below are the ones <c>A_named_nonclustered_index_is_stored_as_this</c> has held
    /// since #378 (<c>SqlServerIndexDeclarationTests</c>, which passes as it was written), and
    /// here they are also what <c>where: null</c> and a record that says it has no condition
    /// store: the property is left out, as every null is, and is in no key.
    /// </summary>
    [TestMethod]
    public void An_index_without_a_condition_is_stored_as_it_was_before_an_index_had_one()
    {
        const string key = "CodoMetis:SqlServer.Index:150b0198382481cf";
        const string value = """{"$kind":"nonclustered","v":3,"r":1,"name":"IX_invoices_number","keys":[{"column":"Number","desc":false}],"unique":false,"include":["Total"],"online":false,"sortInTempDb":false}""";

        ISqlServerDeclaration<Invoice>[] ways =
        [
            IndexModels.ByNumber,
            IndexModels.Ss.Nonclustered(x => x.Number, where: null, include: [x => x.Total], name: IndexModels.ByNumberName),
            IndexModels.ByNumber.Map(index => index with { Where = null }),
        ];

        foreach (var way in ways)
        {
            using var context = Tickets.Of(modelBuilder => IndexModels.Invoices(modelBuilder).DeclareSqlServer(_ => [way]));
            var annotation = Stored(context.DesignTimeModel().FindEntityType(typeof(Invoice))!).Single();

            Assert.AreEqual(key, annotation.Name);
            Assert.AreEqual(value, annotation.Value);
        }
    }

    /// <summary>The condition is what the index is: without a name, an index with one has another key, and each condition its own.</summary>
    [TestMethod]
    public void Of_an_index_without_a_name_the_key_holds_the_condition()
    {
        var plain = StoredOf(ss => ss.Nonclustered(x => x.QueueId)).Name;
        var open = StoredOf(ss => ss.Nonclustered(x => x.QueueId, where: x => x.Open)).Name;
        var closed = StoredOf(ss => ss.Nonclustered(x => x.QueueId, where: x => !x.Open)).Name;

        Assert.AreNotEqual(plain, open);
        Assert.AreNotEqual(open, closed);
        Assert.AreEqual(open, StoredOf(ss => ss.Nonclustered(x => x.QueueId, where: x => x.Open == true)).Name, "Two lambdas that become one condition are one index.");
    }

    [TestMethod]
    public void The_stored_condition_is_read_back_as_the_declaration()
    {
        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Open && x.ClosedOn == null, name: "IX_open")]);
        var read = context.Entity().GetDeclarations<SqlServerIndex>().OfType<SqlServerIndex.Nonclustered>().Single();

        Assert.IsTrue(read.Where!.Template.IsBound);
        Assert.AreEqual("({Open} = CAST(1 AS bit) AND {ClosedOn} IS NULL)", read.Where.Template.ToString());
        Assert.AreEqual(read, context.Entity().FindDeclaration<SqlServerIndex>("IX_open"));
    }

    // ── A condition several declarations share ──

    public static readonly SqlServerPredicate<IArchived> NotDeleted = SqlServerSchema.Where<IArchived>(x => x.DeletedOn == null);

    /// <summary>
    /// The route a convention's loop takes (decided with #29): a condition made once, over an
    /// interface, and added to the record of each index with <c>AndWhereUnchecked</c> through
    /// <c>Redeclare</c>. Added to an index that has none it is the condition; added to one that
    /// has one it is joined to it; added a second time it changes nothing.
    /// </summary>
    [TestMethod]
    public void A_condition_added_to_the_record_is_joined_to_the_one_it_has()
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.DeclareSqlServer(ss =>
            [
                ss.Nonclustered(x => x.QueueId, name: "IX_queue"),
                ss.Nonclustered(x => x.Rank, where: x => x.Open, name: "IX_rank"),
            ]);

            // The loop of a convention, over the entity types of a model: here the one, twice.
            for (var pass = 0; pass < 2; pass++)
                tickets.Metadata.Redeclare<SqlServerIndex>(index => index is SqlServerIndex.Nonclustered nonclustered ? nonclustered.AndWhereUnchecked(NotDeleted.Predicate) : index);
        });

        CollectionAssert.AreEqual(
            new[]
            {
                "EXEC(N'CREATE NONCLUSTERED INDEX [IX_queue] ON [Tickets] ([QueueId]) WHERE [DeletedOn] IS NULL');",
                "EXEC(N'CREATE NONCLUSTERED INDEX [IX_rank] ON [Tickets] ([Rank]) WHERE ([Open] = CAST(1 AS bit)) AND ([DeletedOn] IS NULL)');",
            },
            context.First().Sql().Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Issue 385: the same on what the factory hands out, where the condition carries its entity
    /// type. Written as a lambda, as a value over the entity type and as one over an interface
    /// it implements, the index is the one the record's route makes, and the one <c>where:</c>
    /// makes where it is the only condition: the key and the value are the same, so nothing of
    /// the typed route is stored. Added a second time it changes nothing.
    /// </summary>
    [TestMethod]
    public void A_condition_added_to_what_the_factory_hands_out_is_the_one_the_record_gets()
    {
        var open = SqlServerSchema.Where<Ticket>(x => x.Open);
        var plain = Ss.Nonclustered(x => x.QueueId, name: "IX_queue");
        var ranked = Ss.Nonclustered(x => x.Rank, where: x => x.Open, name: "IX_rank");

        // The only condition: what where: makes of the same lambda.
        Assert.AreEqual(Ss.Nonclustered(x => x.QueueId, where: x => x.Open, name: "IX_queue"), plain.AndWhere(x => x.Open));
        Assert.AreEqual(plain.AndWhere(x => x.Open), plain.AndWhere(open));

        // Joined to the one the index has: what the record's route makes.
        SqlServerDeclaration<Ticket, SqlServerIndex.Nonclustered> narrowed = ranked.AndWhere(NotDeleted);
        Assert.AreEqual(ranked.Declaration.AndWhereUnchecked(NotDeleted.Predicate), narrowed.Declaration);
        Assert.AreEqual(narrowed, narrowed.AndWhere(NotDeleted));
        Assert.AreNotEqual(ranked, narrowed);

        var typed = StoredOf(_ => ranked.AndWhere(NotDeleted));
        var asARecord = StoredOf(_ => ranked.Map(index => index.AndWhereUnchecked(NotDeleted.Predicate)));
        Assert.AreEqual(asARecord.Name, typed.Name);
        Assert.AreEqual(asARecord.Value, typed.Value);
        StringAssert.Contains((string)typed.Value!, """
            "where":["(",{"col":"Open"}," = CAST(1 AS bit)) AND (",{"col":"DeletedOn"}," IS NULL)"]
            """.Trim());

        // The typed condition is a value, and holds what SqlServerSchema.Where made and nothing else.
        Assert.AreEqual(open, SqlServerSchema.Where<Ticket>(x => x.Open));
        Assert.AreNotEqual(open, SqlServerSchema.Where<Ticket>(x => x.ClosedOn == null));

        Assert.ThrowsExactly<ArgumentNullException>(() => plain.AndWhere((ISqlServerPredicate<Ticket>)null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => plain.AndWhere((Expression<Func<Ticket, bool>>)null!));
    }

    // ── A lambda written for another entity type (#452) ──

    /// <summary>An entity type with columns of <see cref="Ticket" />'s names, which no model here maps.</summary>
    public sealed class Incident
    {
        public int Id { get; set; }
        public bool Open { get; set; }
        public DateTime? DeletedOn { get; set; }
    }

    /// <summary>A consumer's own condition type, which can hand back any condition: the interface is public.</summary>
    private sealed class Handed<TEntity>(Predicate predicate) : ISqlServerPredicate<TEntity>
        where TEntity : class
    {
        public Predicate Predicate => predicate;
    }

    private static readonly SqlServerPredicate<Incident> IncidentOpen = SqlServerSchema.Where<Incident>(i => i.Open);

    private static SqlServerIndex.Nonclustered QueueIndex => new([new SqlServerKey("QueueId")]) { Name = "IX_queue" };

    /// <summary>
    /// Issue 452, as on PostgreSQL: a condition written for <see cref="Incident" /> and put on
    /// <see cref="Ticket" /> was bound to <c>Ticket</c>'s own <c>Open</c>, in a migration that
    /// scaffolded and applied. Refused when the model is built, with the lambda and both types
    /// named, through every route that takes a condition without its entity type: <c>Map</c>
    /// with <c>Where</c>, a record's <c>Where</c>, a condition type of the consumer's own,
    /// <c>AndWhereUnchecked</c> through <c>Map</c>, on a record and on what the factory hands
    /// out (#457), and
    /// <c>DeclareSqlServerUnchecked</c>. The control is the same condition written for
    /// <c>Ticket</c>, which is stored.
    /// </summary>
    [TestMethod]
    public void A_lambda_written_for_another_entity_type_is_refused_on_every_route()
    {
        List<string> bound = [];
        foreach (var (route, declare) in new (string, Action<EntityTypeBuilder<Ticket>>)[]
        {
            ("Map with Where", tickets => tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, name: "IX_queue").Map(d => d with { Where = IncidentOpen.Predicate })])),
            ("a condition type of the consumer's own", tickets => tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, name: "IX_queue").AndWhere(new Handed<Ticket>(IncidentOpen.Predicate))])),
            ("AndWhereUnchecked through Map", tickets => tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 0, name: "IX_queue").Map(d => d.AndWhereUnchecked(IncidentOpen.Predicate))])),
            ("a record's Where", tickets => tickets.DeclareSqlServerUnchecked([QueueIndex with { Where = IncidentOpen.Predicate }])),
            ("AndWhereUnchecked on a record", tickets => tickets.DeclareSqlServerUnchecked([QueueIndex.AndWhereUnchecked(IncidentOpen.Predicate)])),
            ("AndWhereUnchecked on the factory's index", tickets => tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, name: "IX_queue").AndWhereUnchecked(IncidentOpen.Predicate)])),
        })
        {
            using var context = Tickets.Of(modelBuilder => declare(Tickets.Table(modelBuilder)));

            try
            {
                _ = context.Model;
                bound.Add(route);
            }
            catch (InvalidOperationException refusal)
            {
                StringAssert.Contains(refusal.Message, $"The lambda 'i => i.Open' is written for {typeof(Incident).FullName}, and its declaration is on Ticket, which is no {typeof(Incident).FullName}", route);
            }
        }

        Assert.AreEqual(0, bound.Count, $"Bound on Ticket without a refusal: {string.Join("; ", bound)}");

        using var control = Tickets.Of(modelBuilder => Tickets.Table(modelBuilder).DeclareSqlServerUnchecked([QueueIndex with { Where = SqlServerSchema.Where<Ticket>(x => x.Open).Predicate }]));
        StringAssert.Contains((string)Stored(control.Entity()).Single().Value!, """
            "where":[{"col":"Open"}," = CAST(1 AS bit)"]
            """.Trim());
    }

    /// <summary>
    /// What the entity type is passes as before: a lambda over an interface it implements and
    /// over <see cref="object" /> is stored with the key and the value of the same lambda over
    /// <see cref="Ticket" /> itself.
    /// </summary>
    [TestMethod]
    public void A_lambda_over_an_interface_or_object_is_bound_as_over_the_entity_type()
    {
        foreach (var (over, itself) in new (Predicate, Predicate)[]
        {
            (NotDeleted.Predicate, SqlServerSchema.Where<Ticket>(x => x.DeletedOn == null).Predicate),
            (SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{DeletedOn} IS NULL")).Predicate, SqlServerSchema.Where<Ticket>(x => Sql.Raw<bool>("{DeletedOn} IS NULL")).Predicate),
        })
        {
            var stored = StoredOf(_ => Ss.Nonclustered(x => x.QueueId, name: "IX_queue").Map(d => d with { Where = over }));
            var control = StoredOf(_ => Ss.Nonclustered(x => x.QueueId, name: "IX_queue").Map(d => d with { Where = itself }));
            Assert.AreEqual(control.Name, stored.Name);
            Assert.AreEqual(control.Value, stored.Value);
        }
    }

    /// <summary>
    /// Issue 457: a bare <c>Predicate</c>, as a convention or another package holds one, goes
    /// onto what the factory hands out by <c>AndWhereUnchecked</c>, with no cast and in the
    /// declaration's own type. It joins the condition to the one the index has, as the typed
    /// <c>AndWhere</c> and the record's <c>AndWhereUnchecked</c> do, and the key and the value
    /// are theirs. <c>with { Where = … }</c>, the form that needs no method, replaces the
    /// index's own condition: made to do that, the method fails here.
    /// </summary>
    [TestMethod]
    public void A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it()
    {
        var plain = Ss.Nonclustered(x => x.QueueId, name: "IX_queue");
        var ranked = Ss.Nonclustered(x => x.Rank, where: x => x.Open, name: "IX_rank");

        // In the declaration's own type, and the record with the condition joined.
        SqlServerDeclaration<Ticket, SqlServerIndex.Nonclustered> narrowed = ranked.AndWhereUnchecked(NotDeleted.Predicate);
        Assert.AreEqual(ranked.Declaration.AndWhereUnchecked(NotDeleted.Predicate), narrowed.Declaration);
        Assert.AreEqual(ranked.AndWhere(NotDeleted), narrowed);
        Assert.AreEqual(Ss.Nonclustered(x => x.Rank, where: x => x.Open, name: "IX_rank").Declaration.Where!.And(NotDeleted.Predicate), narrowed.Declaration.Where);
        Assert.AreEqual(narrowed, narrowed.AndWhereUnchecked(NotDeleted.Predicate));
        Assert.AreNotEqual(ranked.Map(index => index with { Where = NotDeleted.Predicate }), narrowed);

        // On an index without a condition it is the condition.
        Assert.AreEqual(plain.AndWhere(x => x.Open), plain.AndWhereUnchecked(SqlServerSchema.Where<Ticket>(x => x.Open).Predicate));

        var untyped = StoredOf(_ => ranked.AndWhereUnchecked(NotDeleted.Predicate));
        var typed = StoredOf(_ => ranked.AndWhere(NotDeleted));
        var asARecord = StoredOf(_ => ranked.Map(index => index.AndWhereUnchecked(NotDeleted.Predicate)));
        Assert.AreEqual(asARecord.Name, untyped.Name);
        Assert.AreEqual(asARecord.Value, untyped.Value);
        Assert.AreEqual(typed.Name, untyped.Name);
        Assert.AreEqual(typed.Value, untyped.Value);
        StringAssert.Contains((string)untyped.Value!, """
            "where":["(",{"col":"Open"}," = CAST(1 AS bit)) AND (",{"col":"DeletedOn"}," IS NULL)"]
            """.Trim());

        Assert.ThrowsExactly<ArgumentNullException>(() => plain.AndWhereUnchecked(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => ((SqlServerDeclaration<Ticket, SqlServerIndex.Nonclustered>)null!).AndWhereUnchecked(NotDeleted.Predicate));
    }

    // ── What a filter of SQL Server takes ──

    /// <summary>
    /// Each condition as the first migration writes it: the text EF Core's query has for the
    /// same lambda (<c>SqlServerSpellingParityTests</c>), in the forms SQL Server takes in a
    /// filter (<c>SqlServerFilterLiveTests</c> creates each on the server).
    /// </summary>
    [TestMethod]
    public void A_condition_SQL_Server_takes_is_written_as_the_providers_query_writes_it()
    {
        foreach (var (where, sql, _) in SqlServerFilterForms.Taken)
            Assert.AreEqual(sql, FilterOf(where), where.ToString());
    }

    /// <summary>
    /// What no model can make a filter of is refused where the lambda is written, by the
    /// factory, by <c>SqlServerSchema.Where</c> and by <c>AndWhere</c> on what the factory hands
    /// out, with the part named: on the consumer's line.
    /// </summary>
    [TestMethod]
    public void A_form_no_model_makes_a_filter_of_is_refused_where_it_is_written()
    {
        foreach (var (where, expected, _, _) in SqlServerFilterForms.RefusedWhereWritten)
        {
            var byTheFactory = Assert.ThrowsExactly<NotSupportedException>(() => Ss.Nonclustered(x => x.QueueId, where: where), where.ToString());
            StringAssert.Contains(byTheFactory.Message, expected, where.ToString());
            StringAssert.Contains(byTheFactory.Message, where.ToString());

            var asAValue = Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Where(where), where.ToString());
            Assert.AreEqual(byTheFactory.Message, asAValue.Message);

            var added = Assert.ThrowsExactly<NotSupportedException>(() => Ss.Nonclustered(x => x.QueueId).AndWhere(where), where.ToString());
            Assert.AreEqual(byTheFactory.Message, added.Message);
        }
    }

    /// <summary>
    /// A value is the one the lambda compares with (#764): what an operator of the consumer's own makes, and
    /// not what it is handed. A null made of a text is a null test with the value on either side, and
    /// a value made of a null comes first where it is written first.
    /// </summary>
    [TestMethod]
    public void A_value_an_operator_makes_is_what_the_filter_asks()
    {
        var empty = "";
        string? none = null;

        foreach (var where in new Expression<Func<Parcel, bool>>[] { x => empty == x.Code, x => x.Code == empty, x => Sql.Unchecked(empty) == x.Code })
        {
            using var context = Tickets.Parcels(where);
            StringAssert.EndsWith(Tickets.Unwrapped(context.First().Sql().Single()), " WHERE [Code] IS NULL", where.ToString());
        }

        using (var turned = Tickets.Parcels(x => x.Mail == none))
            StringAssert.EndsWith(Tickets.Unwrapped(turned.First().Sql().Single()), " WHERE [Mail] = N'nobody'");

        foreach (var where in new Expression<Func<Parcel, bool>>[] { x => none == x.Mail, x => Sql.Unchecked(none) == x.Mail })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Where(where)).Message, "has the value first");
    }

    /// <summary>
    /// What an operator of the consumer's own throws where the filter asks it is what arrives, and no
    /// verdict on the form: here from the second call on, since the translator asks it first (#648, #764).
    /// </summary>
    [TestMethod]
    public void What_an_operator_throws_while_the_filter_asks_it_is_not_swallowed()
    {
        var once = new Once();
        Expression<Func<Ticket, bool>> where = x => once == x.Tag;

        var thrown = Assert.ThrowsExactly<System.Reflection.TargetInvocationException>(() => SqlServerSchema.Where(where));
        Assert.AreEqual("asked again", Assert.IsInstanceOfType<FormatException>(thrown.InnerException).Message);

        // The premise: the translator alone asks it once, and takes the lambda.
        _ = Predicate.Of((Expression<Func<Ticket, bool>>)(x => new Once() == x.Tag), SqlServerSchema.Spelling);
    }

    private sealed class Once
    {
        private bool _asked;

        public static implicit operator string(Once once)
        {
            if (once._asked) throw new FormatException("asked again");
            once._asked = true;
            return "a";
        }
    }

    /// <summary>
    /// What only the model says is refused at the diff, of the context's own model, on either
    /// side of it (#411): a comparison that keeps its null rows with an <c>OR</c>, a column cast
    /// to a wider type, a negation that becomes an <c>OR</c> or a <c>CASE</c>. The model
    /// itself builds, so an application that only builds it hears nothing; the first
    /// <c>migrations add</c>, <c>EnsureCreated()</c> and the verifier refuse it.
    /// </summary>
    [TestMethod]
    public void A_form_only_the_model_knows_is_refused_at_the_diff()
    {
        foreach (var (where, expected, _, _) in SqlServerFilterForms.RefusedAtTheDiff)
        {
            using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: where, name: "IX_filtered")]);

            _ = context.Model;
            var finding = (FilterNotTaken)context.RefusedBothWays().Diagnostics.Single();
            Assert.AreEqual("SK3002", finding.Id, where.ToString());
            Assert.AreEqual("Tickets", finding.Table, where.ToString());
            Assert.AreEqual("SqlServer.Index nonclustered 'IX_filtered' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket", finding.Object, where.ToString());
            StringAssert.Contains(finding.Reason, expected, where.ToString());
            StringAssert.Contains(finding.Message, "and SQL Server takes no such filter", where.ToString());
            StringAssert.EndsWith(finding.Message, $"{finding.Reason} {finding.WayOut}", where.ToString());
            StringAssert.EndsWith(finding.WayOut, "with a column as {Property}.", where.ToString());
        }
    }

    /// <summary>
    /// The second line: what is refused where it is written is refused at the diff too, for a
    /// condition that reaches a record around the factory, through <c>Predicate.Of</c>. So the
    /// rule is the stored condition's, and the refusal at the call is the same rule earlier.
    /// </summary>
    [TestMethod]
    public void What_is_refused_where_it_is_written_is_refused_at_the_diff_too()
    {
        foreach (var (where, _, _, _) in SqlServerFilterForms.RefusedWhereWritten)
        {
            using var context = Tickets.Of(modelBuilder => Tickets.Table(modelBuilder).DeclareSqlServerUnchecked(
            [
                new SqlServerIndex.Nonclustered([new SqlServerKey("QueueId")]) { Name = "IX_filtered", Where = Predicate.Of(where, SqlServerSchema.Spelling) },
            ]));

            var finding = context.RefusedBothWays().Diagnostics.Single();
            Assert.IsInstanceOfType<FilterNotTaken>(finding, where.ToString());
        }
    }

    /// <summary>
    /// Every finding at once: two indexes whose conditions the server takes in no form, on one
    /// table, are two findings in one exception, in the order of the model.
    /// </summary>
    [TestMethod]
    public void Two_conditions_the_server_takes_no_filter_of_are_two_findings_at_once()
    {
        using var context = Tickets.Declaring(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => x.Tag != "spam", name: "IX_first"),
            ss.Nonclustered(x => x.Rank, where: x => x.Rank == 5L, name: "IX_second"),
        ]);

        CollectionAssert.AreEqual(
            new[] { "SqlServer.Index nonclustered 'IX_first' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket", "SqlServer.Index nonclustered 'IX_second' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket" },
            context.RefusedBothWays().Diagnostics.Select(finding => finding.Details["object"]).ToList());
    }

    /// <summary>
    /// The package's reading of the server's grammar, form by form, without a server: each row
    /// of the table is read as the table says, and no row the package takes is one the server
    /// refuses. <c>The_servers_grammar_for_a_filter_and_the_packages_reading_of_it</c> holds the
    /// same rows to SQL Server 2022.
    /// </summary>
    [TestMethod]
    public void What_the_package_reads_as_a_filter_is_one_the_server_takes()
    {
        Assert.IsGreaterThan(30, SqlServerFilterForms.Grammar.Length);

        foreach (var (filter, message, taken, shows) in SqlServerFilterForms.Grammar)
        {
            var reason = Internal.SqlServerFilters.RequireTaken(SqlTemplate.FromPlaceholders(filter));

            Assert.AreEqual(taken, reason is null, $"{shows}: {filter}: {reason}");
            if (taken) Assert.AreEqual(0, message, $"{shows}: the package takes {filter}, and the server refuses it.");
        }

        // The rows the server takes and the package does not read: written by hand.
        CollectionAssert.AreEqual(
            new[] { "{Rank} IN (1, 2)" },
            SqlServerFilterForms.Grammar.Where(row => row is { Message: 0, Taken: false }).Select(row => row.Filter).ToList());
    }

    /// <summary>
    /// The same lambda is a filter on one model and none on another: a property the model says
    /// is required keeps no null rows, so its comparison has no <c>OR</c>.
    /// </summary>
    [TestMethod]
    public void The_models_facts_decide_and_not_the_annotations()
    {
        Assert.AreEqual("[Tag] <> N'spam'", FilterOf(x => x.Tag != "spam", tickets => tickets.Property(x => x.Tag).IsRequired()));

        using var optional = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Title != "spam", name: "IX_filtered")], tickets => tickets.Property(x => x.Title).IsRequired(false));
        StringAssert.Contains(optional.RefusedBothWays().Message, "it has an OR (Msg 156)");

        // A negation is the comparison that holds instead only where the model says that no side
        // can be null, whatever the property's type says (#412).
        Assert.AreEqual("[Tag] <> N'spam'", FilterOf(x => !(x.Tag == "spam"), tickets => tickets.Property(x => x.Tag).IsRequired()));
        Assert.AreEqual("[Score] <= 5", FilterOf(x => !(x.Score > 5), tickets => tickets.Property(x => x.Score).IsRequired()));

        using var negated = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => !(x.Title == "spam"), name: "IX_filtered")], tickets => tickets.Property(x => x.Title).IsRequired(false));
        StringAssert.Contains(negated.RefusedBothWays().Message, "it has an OR (Msg 156)");

        // An int compared with a long is cast to bigint, unless its column is one.
        Assert.AreEqual("[Rank] = CAST(5 AS bigint)", FilterOf(x => x.Rank == 5L, tickets => tickets.Property(x => x.Rank).HasColumnType("bigint")));
    }

    // ── SQL written by hand ──

    /// <summary>
    /// SQL written by hand is the consumer's own and the server's to judge: alone, as a part,
    /// and with the columns it names by a path. Nothing in it is read.
    /// </summary>
    [TestMethod]
    public void SQL_written_by_hand_is_not_judged()
    {
        Assert.AreEqual("[Rank] IN (1, 2)", FilterOf(x => Sql.Raw<bool>("{Rank} IN (1, 2)")));
        Assert.AreEqual("[Tag] <> N'spam' OR [Tag] LIKE N'a%'", FilterOf(x => Sql.Raw<bool>("[Tag] <> N'spam' OR [Tag] LIKE N'a%'")));
        Assert.AreEqual("([Open] = CAST(1 AS bit) AND ([Rank] IN (1, 2)))", FilterOf(x => x.Open && Sql.Raw<bool>("{Rank} IN (1, 2)")));
        Assert.AreEqual("([Rank]) > 5", FilterOf(x => Sql.Raw<int>("{Rank}") > 5));
    }

    /// <summary>
    /// A filtered index is created inside <c>EXEC</c>, as one string constant, and the constant
    /// is the dialect's (issue 156): a line break of SQL written by hand stays inside it. Until
    /// then the way to it was the provider's literal, a <c>CONCAT</c> for such a text, which
    /// <c>EXEC</c> refuses (Msg 102, <c>EXEC_takes_a_constant_and_no_CONCAT</c>), and the index
    /// was refused at the diff. On one line the statement is the one it was.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_with_a_line_break_is_written_into_one_constant()
    {
        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1\n AND {Tag} <> N'it''s'"), name: "IX_filtered")]);
        Assert.AreEqual("EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Rank] > 1\n AND [Tag] <> N''it''''s''');", context.First().Sql().Single());

        using var oneLine = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 AND {Tag} IS NOT NULL"), name: "IX_filtered")]);
        Assert.AreEqual("EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Rank] > 1 AND [Tag] IS NOT NULL');", oneLine.First().Sql().Single());
    }

    /// <summary>
    /// What one constant cannot carry as it is, SQL written by hand is refused for at the diff,
    /// in the dialect's words: a backslash at the end of a line, and a line break inside a string,
    /// which EF Core writes anew by commands and as it is into a script. A terminator at the end
    /// is no such thing: it is left off
    /// (<c>A_condition_by_hand_that_ends_with_a_terminator_is_written_without_it</c>).
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_the_constant_cannot_carry_is_refused_at_the_diff()
    {
        using var continued = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 \\\n AND {Tag} IS NOT NULL"), name: "IX_filtered")]);
        StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(() => continued.First()).Message, "backslash at the end of a line");

        using var broken = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Tag} <> N'a\r\nb'"), name: "IX_filtered")]);
        StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(() => broken.First()).Message, "line break inside a string");
    }

    // ── A terminator at the end of SQL written by hand (#511) ──

    private const string DropFiltered = "DROP INDEX [IX_filtered] ON [Tickets];";

    private const string CreateFiltered = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Rank] > 1');";

    private static TicketDb ByHand(string where, string? name = "IX_filtered", int? fillFactor = null)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>(where), fillFactor: fillFactor, name: name)]);

    /// <summary>
    /// The context's own model: the condition is stored as it was written, under the key and with
    /// the value the published <c>preview.6</c> stored (read from that package), and the first
    /// migration writes it without the terminator.
    /// </summary>
    [TestMethod]
    [DataRow(
        "IX_filtered", "CodoMetis:SqlServer.Index:e44c1bbbc1fd2263",
        """{"$kind":"nonclustered","v":3,"r":1,"name":"IX_filtered","keys":[{"column":"QueueId","desc":false}],"unique":false,"include":[],"where":[{"col":"Rank"},{"raw":" > 1;"}],"online":false,"sortInTempDb":false}""",
        DisplayName = "With a name")]
    [DataRow(
        null, "CodoMetis:SqlServer.Index:05072daa7f64d21b",
        """{"$kind":"nonclustered","v":3,"r":1,"keys":[{"column":"QueueId","desc":false}],"unique":false,"include":[],"where":[{"col":"Rank"},{"raw":" > 1;"}],"online":false,"sortInTempDb":false}""",
        DisplayName = "Without one")]
    public void A_condition_by_hand_that_ends_with_a_terminator_is_written_without_it(string? name, string key, string value)
    {
        using var context = ByHand("{Rank} > 1;", name);
        var annotation = Stored(context.Entity()).Single();

        Assert.AreEqual(key, annotation.Name);
        Assert.AreEqual(value, annotation.Value);
        CollectionAssert.AreEqual(
            new[] { CreateFiltered.Replace("IX_filtered", name ?? "IX_Tickets_QueueId", StringComparison.Ordinal) },
            context.First().Sql());
        CollectionAssert.AreEqual(
            new[] { DropFiltered.Replace("IX_filtered", name ?? "IX_Tickets_QueueId", StringComparison.Ordinal) },
            context.Last().Sql());
    }

    /// <summary>
    /// What the end of a condition becomes. Blanks and line breaks behind the terminator go with
    /// it, and so does every further one. What stands before it stays as written: the line break
    /// that ends a comment has to, or the comment would take in the options behind the condition.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1;", "[Rank] > 1", DisplayName = "One")]
    [DataRow("{Rank} > 1; \t", "[Rank] > 1", DisplayName = "Blanks behind it")]
    [DataRow("{Rank} > 1;\r\n", "[Rank] > 1", DisplayName = "A line break behind it")]
    [DataRow("{Rank} > 1;;", "[Rank] > 1", DisplayName = "Two")]
    [DataRow("{Rank} > 1; ;\n; ", "[Rank] > 1", DisplayName = "Three, with blanks between")]
    [DataRow("{Rank} > 1 AND {Tag} = N'a;'", "[Rank] > 1 AND [Tag] = N''a;''", DisplayName = "One in a string, which is no end")]
    [DataRow("{Rank} > 1 -- urgent\n;", "[Rank] > 1 -- urgent\n", DisplayName = "One behind a comment's line")]
    public void What_a_terminator_at_the_end_of_a_condition_by_hand_becomes(string where, string written)
    {
        // With an option behind the condition, so that the end of it shows.
        using var context = ByHand(where, fillFactor: 80);

        Assert.AreEqual(
            $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE {written} WITH (FILLFACTOR = 80)');",
            context.First().Sql().Single());
    }

    /// <summary>
    /// A record: a terminator that is not at the end is the consumer's own, as it was, and the
    /// server's to refuse. Ahead of a comment (#557), and at the end of SQL that is a part of a
    /// lambda, it is at the end, and goes (#546): the server refused the second, ahead of the
    /// parenthesis (Msg 102).
    /// </summary>
    [TestMethod]
    public void A_terminator_inside_a_condition_by_hand_stays()
    {
        Assert.AreEqual("[Rank] > 1; AND [Rank] < 9", FilterOf(x => Sql.Raw<bool>("{Rank} > 1; AND {Rank} < 9")));
        Assert.AreEqual("[Rank] > 1 -- urgent", FilterOf(x => Sql.Raw<bool>("{Rank} > 1; -- urgent")));
        Assert.AreEqual("([Open] = CAST(1 AS bit) AND ([Rank] > 1))", FilterOf(x => x.Open && Sql.Raw<bool>("{Rank} > 1;")));
    }

    /// <summary>
    /// A condition that is a terminator and nothing else is no condition, and is refused: written
    /// without it, the index would be one over every row.
    /// </summary>
    [TestMethod]
    public void A_condition_that_is_a_terminator_alone_is_no_index_without_a_condition()
    {
        using var context = ByHand(" ; ;");

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => context.First()).Message, "appends the provider's statement terminator");
    }

    /// <summary>
    /// A snapshot that holds such a condition, as <c>preview.6</c> scaffolded it, against the
    /// model that takes the index out: EF Core asks for the way back with the snapshot as its
    /// target, and that creates the snapshot's index.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1;")]
    [DataRow("{Rank} > 1;;\n")]
    public void A_snapshot_whose_condition_ends_with_a_terminator_is_left_and_gone_back_to(string where)
    {
        using var was = ByHand(where);
        using var now = Tickets.Bare();
        var snapshot = was.WrittenSnapshot();
        var differ = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();

        CollectionAssert.AreEqual(new[] { DropFiltered }, differ.GetDifferences(snapshot, now.Relational()).Sql());
        CollectionAssert.AreEqual(new[] { CreateFiltered }, differ.GetDifferences(now.Relational(), snapshot).Sql());
    }

    /// <summary>
    /// The model that takes the terminator off, or puts one there, declares the index the
    /// database has: nothing to do, up and down, with a name and without one, where the two are
    /// two keys. The control is another condition, which is a rebuild both ways.
    /// </summary>
    [TestMethod]
    [DataRow("IX_filtered", DisplayName = "With a name")]
    [DataRow(null, DisplayName = "Without one")]
    public void A_terminator_taken_off_or_put_at_the_end_of_a_condition_is_no_migration(string? name)
    {
        foreach (var (before, after) in new[] { ("{Rank} > 1;", "{Rank} > 1"), ("{Rank} > 1", "{Rank} > 1;") })
        {
            using var was = ByHand(before, name);
            using var now = ByHand(after, name);
            var snapshot = was.WrittenSnapshot();
            var differ = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();

            Assert.AreEqual("", string.Join("\n", differ.GetDifferences(snapshot, now.Relational()).Sql()), $"{before} to {after}, up");
            Assert.AreEqual("", string.Join("\n", differ.GetDifferences(now.Relational(), snapshot).Sql()), $"{before} to {after}, down");
            Assert.IsFalse(differ.HasDifferences(snapshot, now.Relational()));
        }

        using var ended = ByHand("{Rank} > 1;", name);
        using var other = ByHand("{Rank} > 2;", name);
        var index = name ?? "IX_Tickets_QueueId";
        var control = other.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(
            new[] { $"DROP INDEX [{index}] ON [Tickets];", $"EXEC(N'CREATE NONCLUSTERED INDEX [{index}] ON [Tickets] ([QueueId]) WHERE [Rank] > 2');" },
            control.GetDifferences(ended.WrittenSnapshot(), other.Relational()).Sql());
        CollectionAssert.AreEqual(
            new[] { $"DROP INDEX [{index}] ON [Tickets];", $"EXEC(N'CREATE NONCLUSTERED INDEX [{index}] ON [Tickets] ([QueueId]) WHERE [Rank] > 1');" },
            control.GetDifferences(other.Relational(), ended.WrittenSnapshot()).Sql());
    }

    /// <summary>
    /// A terminator ahead of a last comment that another database could read as part of a value or a
    /// name: the kernel leaves it, and SQL Server's dialect takes it out where an option or a
    /// parenthesis stands behind it, which the server refused (Msg 102, #670). With nothing behind
    /// it the server took it, and the statement is the one it was. The server's word is
    /// <c>HostileTextTests</c>'.
    /// </summary>
    [TestMethod]
    [DataRow("[Tag] <> N'c:\\'; -- it's the root", "[Tag] <> N''c:\\'' -- it''s the root", DisplayName = "Behind a backslash at a string's end")]
    [DataRow("[it's] <> N'a'; -- it's", "[it''s] <> N''a'' -- it''s", DisplayName = "Behind a name with an apostrophe")]
    [DataRow("[Tag] <> N'c:\\'; /* one /* in '' */ '' */ ; -- it's", "[Tag] <> N''c:\\'' /* one /* in '''' */ '''' */  -- it''s", DisplayName = "Two, with a comment in another between them")]
    public void A_terminator_only_SQL_Servers_reading_knows_is_taken_out_ahead_of_what_the_package_writes(string where, string written)
    {
        const string start = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE ";

        Assert.AreEqual($"{start}{written} \n {EveryOption}');", EveryOptionBehind(x => Sql.Raw<bool>(where)));
        Assert.AreEqual($"{start}(({written} \n) AND [Open] = CAST(1 AS bit)) {EveryOption}');", EveryOptionBehind(x => Sql.Raw<bool>(where) && x.Open));
        Assert.AreEqual(where, FilterOf(x => Sql.Raw<bool>(where)));

        // What is stored is what was written, and a model against its own snapshot is nothing to do;
        // the way back from one without the index creates it.
        using var context = ByHand(where, fillFactor: 80);
        using var bare = Tickets.Bare();
        var snapshot = context.WrittenSnapshot();
        StringAssert.Contains(Stored(context.Entity()).Single().Value!.ToString()!, "; ");
        Assert.IsFalse(context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().HasDifferences(snapshot, context.Relational()));
        CollectionAssert.AreEqual(
            new[] { $"{start}{written} \n WITH (FILLFACTOR = 80)');" },
            bare.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(bare.Relational(), snapshot).Sql());
    }

    /// <summary>
    /// A record: it is taken out of the statement and not of the descriptor, which is the kernel's
    /// reading. So the model that takes it off rebuilds the index, which was not needed.
    /// </summary>
    [TestMethod]
    public void One_only_SQL_Servers_reading_knows_is_still_another_index_without_it()
    {
        using var was = ByHand("[Tag] <> N'c:\\'; -- it's the root", fillFactor: 80);
        using var now = ByHand("[Tag] <> N'c:\\' -- it's the root", fillFactor: 80);

        var rebuilt = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(was.WrittenSnapshot(), now.Relational()).Sql();

        CollectionAssert.AreEqual(new[] { DropFiltered, was.First().Sql().Single() }, rebuilt);
    }

    // ── A comment at the end of SQL written by hand (#521, #546) ──

    private const string EveryOption = "WITH (FILLFACTOR = 70, ONLINE = ON, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE)";

    private static string EveryOptionBehind(Expression<Func<Ticket, bool>> where)
    {
        using var context = Tickets.Declaring(ss =>
            [ss.Nonclustered(x => x.QueueId, where: where, fillFactor: 70, compression: Compression.Page, online: true, sortInTempDb: true, name: "IX_filtered")]);
        return context.First().Sql().Single();
    }

    /// <summary>
    /// The options are behind a line break where the last line of a condition by hand holds a line
    /// comment: on that line the comment took them in, and the index was built with none. That is
    /// the kernel's rule for whatever is written behind such SQL, and every other condition's
    /// statement is the text it was. The blank ahead of the line break is there for a condition
    /// that ends with a backslash, which the constant would take out together with the break. A
    /// quote in a comment opens no string, in one that holds another comment neither, so the break
    /// is not read as one inside a string.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1", "[Rank] > 1", DisplayName = "No comment")]
    [DataRow("{Rank} > 1 -- urgent", "[Rank] > 1 -- urgent \n", DisplayName = "A line comment")]
    [DataRow("{Rank} > 1 -- urgent\n", "[Rank] > 1 -- urgent\n", DisplayName = "One that ends its line")]
    [DataRow("{Rank} > 1 -- urgent;", "[Rank] > 1 -- urgent \n", DisplayName = "A terminator in a line comment")]
    [DataRow("{Rank} > 1; -- urgent", "[Rank] > 1 -- urgent \n", DisplayName = "A terminator, and a line comment")]
    [DataRow("{Rank} > 1\n-- done;", "[Rank] > 1\n-- done \n", DisplayName = "A last line that is a comment and a terminator")]
    [DataRow("{Rank} > 1 -- it's urgent", "[Rank] > 1 -- it''s urgent \n", DisplayName = "A quote in a line comment")]
    [DataRow("{Rank} > 1 -- kept in c:\\", "[Rank] > 1 -- kept in c:\\ \n", DisplayName = "A backslash at the end")]
    [DataRow("{Rank} > 1 /* it's urgent */", "[Rank] > 1 /* it''s urgent */", DisplayName = "A quote in a block comment")]
    [DataRow("{Rank} > 1 /* one /* in */ it's */", "[Rank] > 1 /* one /* in */ it''s */", DisplayName = "A quote behind an inner comment")]
    [DataRow("{Rank} > 1 /* one /* in */ it's */ -- urgent", "[Rank] > 1 /* one /* in */ it''s */ -- urgent \n", DisplayName = "A quote behind an inner comment, and a line comment")]
    public void The_options_behind_a_condition_by_hand_are_in_no_comment(string where, string written)
    {
        Assert.AreEqual(
            $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE {written} {EveryOption}');",
            EveryOptionBehind(x => Sql.Raw<bool>(where)));
    }

    /// <summary>
    /// SQL written by hand that is a part of a lambda, or a value in one, ends its comment ahead of
    /// the parenthesis it stands in.
    /// </summary>
    [TestMethod]
    public void A_comment_in_a_part_of_a_lambda_ends_ahead_of_its_parenthesis()
    {
        StringAssert.EndsWith(EveryOptionBehind(x => x.Open && Sql.Raw<bool>("{Rank} IN (1, 2) -- urgent")), $"AND ([Rank] IN (1, 2) -- urgent \n)) {EveryOption}');");
        StringAssert.EndsWith(EveryOptionBehind(x => Sql.Raw<int>("{Rank} -- urgent") > 5), $"WHERE ([Rank] -- urgent \n) > 5 {EveryOption}');");
    }

    /// <summary>
    /// The statement for a condition that is a lambda alone is the text it was, two dashes in a
    /// value of it too, and so is the one for a condition by hand with nothing behind it, whose
    /// comment ends with the constant. Records: each held before #521 too.
    /// </summary>
    [TestMethod]
    public void A_statement_with_no_comment_by_hand_or_nothing_behind_it_has_not_moved()
    {
        Assert.AreEqual(
            $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Rank] > 1 {EveryOption}');",
            EveryOptionBehind(x => x.Rank > 1));
        Assert.AreEqual(
            $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Title] = N''a -- b'' {EveryOption}');",
            EveryOptionBehind(x => x.Title == "a -- b"));
        Assert.AreEqual("[Rank] > 1 -- urgent", FilterOf(x => Sql.Raw<bool>("{Rank} > 1 -- urgent")));
    }

    /// <summary>
    /// SQL that ends inside a string or a delimited name with two dashes in it is refused at the
    /// diff with options behind it, since the line break would be a part of the value or the name.
    /// No database holds such an index: the options were in the string, and the server refused it.
    /// One without the dashes is the server's to refuse, as it was
    /// (<c>What_a_line_break_cannot_end_is_refused_by_the_server</c>).
    /// </summary>
    [TestMethod]
    [DataRow("{Tag} = N'urgent -- c")]
    [DataRow("{Rank} > 1 AND [Tag -- c = N")]
    [DataRow("{Rank} > 1 AND \"Tag -- c")]
    public void A_condition_by_hand_that_ends_inside_a_string_or_a_name_is_refused_at_the_diff(string where)
    {
        using var context = ByHand(where, fillFactor: 80);

        StringAssert.Contains(Assert.ThrowsExactly<SchemaValidationException>(() => context.First()).Message, "a string or a name in the statement is not closed");
    }

    /// <summary>
    /// An ending a line break does not help, and the server refuses
    /// (<c>What_a_line_break_cannot_end_is_refused_by_the_server</c>): a block comment that is not
    /// closed, with a line comment in it too.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1 /* urgent", "[Rank] > 1 /* urgent")]
    [DataRow("{Rank} > 1 /* urgent -- c", "[Rank] > 1 /* urgent -- c \n")]
    public void A_condition_by_hand_that_ends_its_statement_is_the_servers_to_refuse(string where, string written)
    {
        using var context = ByHand(where, fillFactor: 80);

        Assert.AreEqual(
            $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE {written} WITH (FILLFACTOR = 80)');",
            context.First().Sql().Single());
    }

    /// <summary>
    /// A model with such a condition against its own snapshot is nothing to do, up and down: what
    /// is stored and what is compared hold no options' line. The way back from a model without the
    /// index creates it with its options, from the snapshot.
    /// </summary>
    [TestMethod]
    [DataRow("{Rank} > 1 -- urgent")]
    [DataRow("{Rank} > 1 -- urgent\n;")]
    public void A_condition_that_ends_with_a_comment_is_no_migration_against_its_own_snapshot(string where)
    {
        using var context = ByHand(where, fillFactor: 80);
        var snapshot = context.WrittenSnapshot();
        var differ = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();

        Assert.AreEqual("", string.Join("\n", differ.GetDifferences(snapshot, context.Relational()).Sql()), "Up.");
        Assert.AreEqual("", string.Join("\n", differ.GetDifferences(context.Relational(), snapshot).Sql()), "Down.");
        Assert.IsFalse(differ.HasDifferences(snapshot, context.Relational()));

        using var bare = Tickets.Bare();
        CollectionAssert.AreEqual(
            context.First().Sql(),
            bare.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>().GetDifferences(bare.Relational(), snapshot).Sql());
    }

    // ── What the column is ──

    /// <summary>
    /// SQL Server takes no computed column in a filter, persisted or not (Msg 10609), and no
    /// member of a JSON document, which is a function of its column (Msg 10735). Both are the
    /// model's facts, and both are refused at the diff: the computed column by the contributor's
    /// check, from the relational model's column, on either side of the diff; the member by the
    /// dialect, which writes no member wherever an index reads one, before anything is checked.
    /// No resolver says that a column is computed: the relational model the check is handed does.
    /// </summary>
    [TestMethod]
    public void A_computed_column_and_a_member_of_a_document_are_refused_at_the_diff()
    {
        using var computed = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Doubled > 4, name: "IX_filtered")], computed: true);
        _ = computed.Model;
        var finding = (FilterNotTaken)computed.RefusedBothWays().Diagnostics.Single();
        Assert.AreEqual("SqlServer.Index nonclustered 'IX_filtered' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket", finding.Object);
        StringAssert.Contains(finding.Reason, "it reads the column 'Doubled', which is computed");
        StringAssert.Contains(finding.Reason, "(Msg 10609)");

        // No other form of the condition is taken of such a column, so the way out names none: written
        // by hand, as the forms' way out says, it is refused in the same words.
        Assert.AreEqual("Filter by another column, such as a flag your application sets, or declare the index without a condition.", finding.WayOut);
        StringAssert.EndsWith(finding.Message, $"{finding.Reason} {finding.WayOut}");

        // The control: the same column, not computed.
        using var stored = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Doubled > 4, name: "IX_filtered")]);
        Assert.AreEqual("EXEC(N'CREATE NONCLUSTERED INDEX [IX_filtered] ON [Tickets] ([QueueId]) WHERE [Doubled] > 4');", stored.First().Sql().Single());

        // SQL written by hand that names the computed column by its path reads it too.
        using var byHand = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Doubled} > 4"), name: "IX_filtered")], computed: true);
        var written = (FilterNotTaken)byHand.RefusedBothWays().Diagnostics.Single();
        StringAssert.Contains(written.Reason, "it reads the column 'Doubled', which is computed");
        Assert.AreEqual(finding.WayOut, written.WayOut);

        using var member = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Settings.Level > 4, name: "IX_filtered")], document: true);
        _ = member.Model;
        foreach (var diff in new Func<IReadOnlyList<Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation>>[] { () => member.First(), () => member.Last() })
        {
            var refusal = Assert.ThrowsExactly<SchemaValidationException>(diff);
            Assert.AreEqual("SK3004", refusal.Diagnostics.Single().Id);
            StringAssert.Contains(refusal.Message, "SqlServer.Index nonclustered 'IX_filtered' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket on the table 'Tickets' reads 'Level', a member of the JSON document in the column 'Settings'");
        }
    }

    /// <summary>
    /// A column of a CLR type is read in no filter, a test for null included (Msg 10619), and a
    /// <c>text</c>, an <c>ntext</c>, an <c>image</c> and an <c>xml</c> are compared with no value and
    /// tested for null (Msg 402, #559). The column is named, under its own name and wherever in the
    /// condition it stands; what SQL written by hand does with one is not read, and a table the model
    /// does not create may have the column as another type. <c>TakenGridTests</c> has every type.
    /// </summary>
    [TestMethod]
    public void A_column_of_a_type_no_filter_reads_is_refused_at_the_diff()
    {
        static TicketDb Where(string type, Expression<Func<Ticket, bool>> where, bool excluded = false)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: where, name: "IX_filtered")], tickets =>
            {
                if (excluded) tickets.ToTable("Tickets", table => table.ExcludeFromMigrations());
                tickets.Property(x => x.Tag).HasColumnName("Label").HasColumnType(type);
            });

        // The way out is what works, and it names no form of the condition: every other one is
        // refused as this is.
        static string Reason(TicketDb context)
        {
            using (context)
            {
                var finding = (FilterNotTaken)context.RefusedBothWays().Diagnostics.Single();
                StringAssert.EndsWith(finding.Message, $"{finding.Reason} {finding.WayOut}");
                Assert.AreEqual("Filter by another column, such as a flag your application sets, or declare the index without a condition.", finding.WayOut);
                return finding.Reason;
            }
        }

        static void Taken(TicketDb context)
        {
            using (context) Assert.HasCount(1, context.First().Sql());
        }

        StringAssert.Contains(Reason(Where("hierarchyid", x => x.Tag != null)), "it reads the column 'Label' of the type 'hierarchyid'");
        StringAssert.Contains(Reason(Where("geography", x => Sql.Raw<bool>("{Tag} IS NOT NULL"))), "(Msg 10619)");
        Taken(Where("hierarchyid", x => x.Tag != null, excluded: true));

        StringAssert.Contains(Reason(Where("xml", x => x.Tag == "a")), "it compares the column 'Label' of the type 'xml' with a value");
        StringAssert.Contains(Reason(Where("NTEXT", x => x.Title != null && x.Rank > 1 && x.Tag == "a")), "it compares the column 'Label' of the type 'NTEXT'");
        StringAssert.Contains(Reason(Where("national text", x => x.Tag == "a")), "of the type 'national text'");
        Taken(Where("xml", x => x.Tag != null));

        // What it says to do.
        Taken(Where("geography", x => x.Open));
        Taken(Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, name: "IX_filtered")], tickets => tickets.Property(x => x.Tag).HasColumnType("geography")));
        Taken(Where("xml", x => x.Tag != null && x.Rank > 1 && x.Title == "a"));
        Taken(Where("xml", x => Sql.Raw<bool>("{Tag} = 'a'")));
        Taken(Where("xml", x => x.Tag == "a", excluded: true));
    }

    private class Paper
    {
        public int Id { get; set; }
        public string? Body { get; set; }
    }

    private sealed class Letter : Paper
    {
        public string? Note { get; set; }
    }

    private sealed class Memo : Paper
    {
        public string? Note { get; set; }
    }

    /// <summary>
    /// Two types that share a table may share a column, which the condition then names by two paths.
    /// Which path is which column is not told apart there, and the column behind them is not taken
    /// for the one that is compared: <c>Body</c> is an <c>xml</c> and is only tested for null.
    /// </summary>
    [TestMethod]
    public void A_column_two_types_share_is_not_taken_for_the_one_behind_it()
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var papers = modelBuilder.Entity<Paper>().ToTable("Papers");
            papers.Property(x => x.Body).HasColumnType("xml");
            modelBuilder.Entity<Letter>().Property(x => x.Note).HasColumnName("Note").HasMaxLength(50);
            modelBuilder.Entity<Memo>().Property(x => x.Note).HasColumnName("Note").HasMaxLength(50);
            papers.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: x => ((Letter)x).Note != null && ((Memo)x).Note == "a" && x.Body != null, name: "IX_filtered")]);
        });

        StringAssert.Contains(context.First().Sql().Single(), "WHERE (([Note] IS NOT NULL AND [Note] = N''a'') AND [Body] IS NOT NULL)");
    }

    // ── A snapshot ──

    /// <summary>
    /// A snapshot is read as it is: a condition in it that no lambda could be now describes an
    /// index that exists, and the migration away from it drops that index. Only the context's
    /// own model is held to the forms.
    /// </summary>
    [TestMethod]
    public void A_snapshot_that_holds_a_condition_no_lambda_is_now_is_read_and_not_judged()
    {
        var entity = (IMutableEntityType)new ModelBuilder().Entity<Ticket>().Metadata;
        entity.SetAnnotation(
            "CodoMetis:SqlServer.Index:0000000000000000",
            """{"$kind":"nonclustered","v":3,"r":1,"name":"IX_old","keys":[{"column":"QueueId","desc":false}],"unique":false,"include":[],"where":["(",{"col":"Tag"}," <> N'spam' OR ",{"col":"Tag"}," IS NULL)"],"online":false,"sortInTempDb":false}""");

        var read = entity.GetDeclarations<SqlServerIndex>().OfType<SqlServerIndex.Nonclustered>().Single();

        Assert.AreEqual("({Tag} <> N'spam' OR {Tag} IS NULL)", read.Where!.Template.ToString());
        Assert.IsNotNull(Internal.SqlServerFilters.RequireTaken(read.Where.Template), "The premise: the condition is one the package refuses in a model of its own.");
    }

    /// <summary>
    /// A snapshot that holds a condition the server takes no filter of, as one scaffolded before
    /// the check could be, is read on either side of a diff: the way off it is a migration that
    /// drops that index and creates the one the model declares, and back. Only the context's own
    /// model is checked (#411).
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_condition_the_server_takes_no_filter_of_is_read_both_ways()
    {
        using var before = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != "spam", name: "IX_old")]);
        using var now = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, name: "IX_old")]);
        _ = before.RefusedBothWays();

        // Written by EF Core's snapshot generator alone: scaffolded as a migration, the model is
        // refused first, as it is now.
        var snapshot = before.WrittenSnapshot();

        var differ = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [IX_old] ON [Tickets];", "EXEC(N'CREATE NONCLUSTERED INDEX [IX_old] ON [Tickets] ([QueueId]) WHERE [Tag] IS NOT NULL');" },
            differ.GetDifferences(snapshot, now.Relational()).Sql());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [IX_old] ON [Tickets];", "EXEC(N'CREATE NONCLUSTERED INDEX [IX_old] ON [Tickets] ([QueueId]) WHERE ([Tag] <> N''spam'' OR [Tag] IS NULL)');" },
            differ.GetDifferences(now.Relational(), snapshot).Sql());
    }

    /// <summary>
    /// The text the spelling had for a negation before #412, <c>NOT ({Rank} &gt; 1)</c>, in a
    /// snapshot. No published version could scaffold it: <c>preview.6</c> refused such a lambda
    /// when the model was built, and what came after it at the diff. Read all the same it is an
    /// index of another condition, dropped and created with the one that holds, with a name and
    /// without; and once the snapshot has the new text there is nothing to do.
    /// </summary>
    [TestMethod]
    [DataRow("IX_ranked", DisplayName = "With a name")]
    [DataRow(null, DisplayName = "Without one")]
    public void A_snapshot_with_the_negation_as_it_was_written_before_is_rebuilt_as_the_complement(string? name)
    {
        using var now = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => !(x.Rank > 1), name: name)]);
        using var before = Tickets.Of(modelBuilder => Tickets.Table(modelBuilder).DeclareSqlServerUnchecked(
        [
            new SqlServerIndex.Nonclustered([new SqlServerKey("QueueId")]) { Name = name, Where = Predicate.Of<Ticket>(x => !(x.Rank > 1), KeepsNot.Instance) },
        ]));

        // The premise: the snapshot holds the former text, as the package's own segments.
        var snapshot = before.WrittenSnapshot();
        Assert.AreEqual(
            "NOT ({Rank} > 1)",
            snapshot.Model.GetEntityTypes().Single().GetDeclarations<SqlServerIndex>().OfType<SqlServerIndex.Nonclustered>().Single().Where!.Template.ToString());

        var index = name ?? "IX_Tickets_QueueId";
        var differ = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(
            new[] { $"DROP INDEX [{index}] ON [Tickets];", $"EXEC(N'CREATE NONCLUSTERED INDEX [{index}] ON [Tickets] ([QueueId]) WHERE [Rank] <= 1');" },
            differ.GetDifferences(snapshot, now.Relational()).Sql());

        Assert.IsEmpty(differ.GetDifferences(now.WrittenSnapshot(), now.Relational()));
        Assert.IsEmpty(differ.GetDifferences(now.Relational(), now.WrittenSnapshot()));
    }

    // The package's spelling with the answer it gave before #412.
    private sealed class KeepsNot : SqlSpelling
    {
        private static readonly SqlSpelling Package = SqlServerSchema.Spelling;

        private KeepsNot() : base(Package.Provider) { }

        public static KeepsNot Instance { get; } = new();

        public override IReadOnlyDictionary<System.Reflection.MethodInfo, SpelledCall> Methods => Package.Methods;

        public override IReadOnlyDictionary<System.Reflection.MemberInfo, Func<string, string>> Members => Package.Members;

        public override IReadOnlySet<Type> LiteralTypes => Package.LiteralTypes;

        public override string Literal(object value) => Package.Literal(value);

        public override string ConcatenationOperand(SpelledOperand operand) => Package.ConcatenationOperand(operand);

        public override string Concatenation(string left, string right) => Package.Concatenation(left, right);

        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Package.Coalesce(operands);

        public override string Condition(string value, bool negated) => Package.Condition(value, negated);

        public override string UnlessTrue(string comparison) => Package.UnlessTrue(comparison);
    }
}
