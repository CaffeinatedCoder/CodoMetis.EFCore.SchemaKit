using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class ErrandDoc
{
    public DateTime Zoned { get; set; }
    public DateTime Local { get; set; }
}

/// <summary>A moment in each type of column that holds one, by each name of the type, and in a document.</summary>
public sealed class Errand
{
    public int Id { get; set; }
    public DateTime Due { get; set; }
    public DateTime Alias { get; set; }
    public DateTime Millis { get; set; }
    public DateTimeOffset Offset { get; set; }
    public DateTime Closed { get; set; }
    public DateTime Short { get; set; }
    public DateTime Coarse { get; set; }
    public DateTime Day { get; set; }
    public DateOnly Only { get; set; }
    public DateTime? Moved { get; set; }
    public DateTime? Later { get; set; }
    public DateTime? MovedShort { get; set; }
    public DateTime? MovedCoarse { get; set; }
    public DateTime? MovedDay { get; set; }

    /// <summary>In domains, which no model says what they are over: one over <c>timestamp</c>, and one over <c>timestamptz</c>.</summary>
    public DateTime Dom { get; set; }
    public DateTime? MovedDom { get; set; }
    public DateTime? LaterDom { get; set; }

    /// <summary>In types under another name than Npgsql knows them by.</summary>
    public DateTime Cat { get; set; }
    public DateTime? MovedCat { get; set; }
    public DateTime CatDay { get; set; }
    public DateTime CatDue { get; set; }
    public NpgsqlRange<int> During { get; set; } = new(1, 5);
    public ErrandDoc Doc { get; set; } = new();
}

/// <summary>
/// Two columns of which one is a <c>timestamp with time zone</c> and one a <c>timestamp without time zone</c> or a <c>date</c>
/// (#731, #742, decided by the maintainer on 2026-12-27). PostgreSQL reads the second in the time zone of the session, so a
/// guard kept another row for another client. EF Core has no query that compares the first two, and has one for a
/// <c>date</c>, which answers as the guard does. Refused when the model is built, by the store types, which no C# type
/// says: each is a <c>DateTime</c>.
/// </summary>
[TestClass]
public sealed class ComparedMomentsTests
{
    private const string Reason = "in the time zone of the session there: the declaration would hold for other rows in another session";

    private static readonly HashSet<string> WithATimeZone = [nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Millis), nameof(Errand.Later), nameof(Errand.Offset), nameof(Errand.CatDue)];

    private static readonly HashSet<string> Dates = [nameof(Errand.Day), nameof(Errand.MovedDay), nameof(Errand.Only), nameof(Errand.CatDay)];

    /// <summary>Whether a column with a time zone stands among the columns beside one without.</summary>
    private static bool MixesTimeZones(params string[] columns) => columns.Any(WithATimeZone.Contains) && !columns.All(WithATimeZone.Contains);

    private static void Tables(ModelBuilder modelBuilder) => modelBuilder.Entity<Errand>(errands =>
    {
        errands.ToTable("errands").Property(x => x.Id).ValueGeneratedNever();
        errands.Property(x => x.Alias).HasColumnType("timestamptz");
        errands.Property(x => x.Millis).HasColumnType("timestamp(3) with time zone");
        errands.Property(x => x.Closed).HasColumnType("timestamp without time zone");
        errands.Property(x => x.Short).HasColumnType("timestamp");
        errands.Property(x => x.Coarse).HasColumnType("timestamp(0) without time zone");
        errands.Property(x => x.Day).HasColumnType("date");
        errands.Property(x => x.Moved).HasColumnType("timestamp without time zone");
        errands.Property(x => x.MovedShort).HasColumnType("timestamp");
        errands.Property(x => x.MovedCoarse).HasColumnType("timestamp(0)");
        errands.Property(x => x.MovedDay).HasColumnType("date");
        errands.Property(x => x.Dom).HasColumnType("local_moment");
        errands.Property(x => x.MovedDom).HasColumnType("local_moment");
        errands.Property(x => x.LaterDom).HasColumnType("zoned_moment");
        errands.Property(x => x.Cat).HasColumnType("pg_catalog.timestamp");
        errands.Property(x => x.MovedCat).HasColumnType("\"timestamp\"");
        errands.Property(x => x.CatDay).HasColumnType("pg_catalog.date");
        errands.Property(x => x.CatDue).HasColumnType("pg_catalog.timestamptz");
        errands.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Local).HasColumnType("timestamp without time zone"); });
    });

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> With(Func<PgSchema<Errand>, IPgDeclaration<Errand>> declare) => m =>
    {
        Tables(m);
        m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        m.Entity<Errand>().DeclarePostgres(pg => [declare(pg)]);
    };

    private static Action<ModelBuilder> Guard(Expression<Func<Errand, bool>> when) => With(pg => pg.DeleteGuard("rc", when: when));

    private static string? RefusalOf(Action<ModelBuilder> model)
    {
        using var context = Leaving.Context(Npgsql, model);
        try
        {
            _ = context.Model;
            return null;
        }
        catch (NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    /// <summary>
    /// Every two columns, compared: refused exactly where one has a time zone and the other has none, by whatever
    /// name of the type and whatever its precision. That is wherever EF Core has no query, and beside a <c>date</c>,
    /// where it has one.
    /// </summary>
    [TestMethod]
    public void Two_columns_are_refused_exactly_where_one_has_a_time_zone()
    {
        string[] names = [nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Millis), nameof(Errand.Later), nameof(Errand.Closed), nameof(Errand.Short), nameof(Errand.Coarse), nameof(Errand.Moved), nameof(Errand.Day)];
        var x = Expression.Parameter(typeof(Errand), "x");
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var refusals = 0;
        foreach (var left in names)
        foreach (var right in names)
        foreach (var kind in new[] { ExpressionType.Equal, ExpressionType.NotEqual, ExpressionType.GreaterThan, ExpressionType.LessThanOrEqual })
        {
            var (one, other) = (Expression.Convert(Expression.Property(x, left), typeof(DateTime?)), Expression.Convert(Expression.Property(x, right), typeof(DateTime?)));
            var lambda = Expression.Lambda<Func<Errand, bool>>(Expression.MakeBinary(kind, one, other), x);
            var refused = RefusalOf(Guard(lambda));
            var hasNoQuery = false;
            try
            {
                _ = bare.Set<Errand>().Where(lambda).ToQueryString();
            }
            catch (NotSupportedException)
            {
                hasNoQuery = true;
            }

            if (refused is not null) refusals++;
            var expected = MixesTimeZones(left, right);
            if (expected != (refused?.Contains(Reason, StringComparison.Ordinal) ?? false) || hasNoQuery != (expected && !Dates.Contains(left) && !Dates.Contains(right))) wrong.Add($"{lambda}: {(hasNoQuery ? "no query" : "a query")}, and {refused ?? "taken"}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.AreEqual(4 * 2 * 4 * 5, refusals);
    }

    /// <summary>
    /// The same in every place two of them stand: under a negation and beside another condition, in a <c>??</c> of a
    /// condition and of a key, a <c>??</c> beside a column, a <c>DateTimeOffset</c> under <c>object</c>, and members of a document.
    /// The message names both, and says the zone in the SQL it proposes.
    /// </summary>
    [TestMethod]
    public void The_two_are_refused_wherever_they_stand_beside_each_other()
    {
        (Action<ModelBuilder> Model, string Without, string With)[] rows =
        [
            (Guard(x => !(x.Due > x.Closed)), "{Closed}", "{Due}"), (Guard(x => x.Id > 1 || x.Closed != x.Due), "{Closed}", "{Due}"),
            (Guard(x => (x.Moved ?? x.Due) == x.Due), "{Moved}", "{Due}"), (Guard(x => (x.Moved ?? x.Later ?? x.Closed) == x.Closed), "{Moved}", "{Later}"),
            (Guard(x => (x.Moved ?? x.Closed) == x.Due), "coalesce({Moved}, {Closed})", "{Due}"), (Guard(x => (object)x.Offset == (object)x.Closed), "{Closed}", "{Offset}"),
            // Behind another ??, by its first column.
            (Guard(x => ((object)(x.MovedShort ?? x.Closed) ?? x.Due) == (object)x.Due), "{MovedShort}", "{Due}"),
            // Under a nullable's Value, and behind another ?? there (#754).
            (Guard(x => (x.Moved ?? x.MovedShort)!.Value > x.Due), "{Moved}", "{Due}"), (Guard(x => (x.Later ?? (x.MovedShort ?? x.Moved)!.Value) == x.Due), "{MovedShort}", "{Later}"),
            (Guard(x => x.Doc.Zoned > x.Closed), "{Closed}", "{Doc.Zoned}"), (Guard(x => x.Doc.Local < x.Due), "{Doc.Local}", "{Due}"), (Guard(x => x.Doc.Local < x.Doc.Zoned), "{Doc.Local}", "{Doc.Zoned}"),
            (With(pg => pg.BTree(x => x.Moved ?? x.Due, name: "ix")), "{Moved}", "{Due}"), (With(pg => pg.BTree(x => x.Id, where: x => x.Due > x.Closed, name: "ix")), "{Closed}", "{Due}"),
        ];
        foreach (var (model, without, with) in rows)
        {
            var refused = RefusalOf(model);
            Assert.IsNotNull(refused, $"{with} beside {without} is taken.");
            StringAssert.Contains(refused, $"{with} is a timestamp with time zone and {without} a timestamp without time zone, which PostgreSQL reads {Reason}");
            StringAssert.Contains(refused, $"{without} AT TIME ZONE 'UTC'");
            StringAssert.Contains(refused, "' on Errand puts two columns beside each other");
            StringAssert.Contains(refused, "and EF Core has no query that compares the two unless Npgsql's legacy switch for timestamps is set.");
        }
    }

    /// <summary>
    /// A <c>??</c> of every two columns, by itself and beside every column on either side: refused exactly where a
    /// column with a time zone is among the three beside one without, and so under a nullable's <c>Value</c>, which hid the two (#754). One over two names of one type, or over two types, has no store type of its own and
    /// was passed over. It is asked about as its first column, which it is to EF Core's query too: wherever that has none the
    /// lambda is refused, and where one is refused that has a query, a <c>date</c> is among them.
    /// </summary>
    [TestMethod]
    public void A_coalesce_of_two_columns_is_refused_exactly_where_one_of_the_three_has_a_time_zone()
    {
        string[] first = [nameof(Errand.Moved), nameof(Errand.MovedShort), nameof(Errand.MovedCoarse), nameof(Errand.MovedDay), nameof(Errand.Later)];
        string[] names = [.. first, nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Closed), nameof(Errand.Short), nameof(Errand.Day)];
        var x = Expression.Parameter(typeof(Errand), "x");
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var refusals = 0;
        foreach (var one in first)
        foreach (var other in names.Where(name => name != one))
        foreach (var beside in names)
        foreach (var isLeft in new[] { true, false })
        foreach (var isUnderValue in first.Contains(other) ? new[] { false, true } : [false])
        {
            Expression chain = Expression.Coalesce(Expression.Property(x, one), Column(other));
            if (isUnderValue) chain = Expression.Convert(Expression.Property(chain, nameof(Nullable<>.Value)), typeof(DateTime?));
            var lambda = Expression.Lambda<Func<Errand, bool>>(isLeft ? Expression.GreaterThan(chain, Column(beside)) : Expression.Equal(Column(beside), chain), x);
            var refused = RefusalOf(Guard(lambda))?.Contains(Reason, StringComparison.Ordinal) ?? false;
            var hasNoQuery = false;
            try
            {
                _ = bare.Set<Errand>().Where(lambda).ToQueryString();
            }
            catch (NotSupportedException)
            {
                hasNoQuery = true;
            }

            if (refused) refusals++;
            var expected = MixesTimeZones(one, other, beside);
            if (expected != refused || hasNoQuery && !expected || expected && !hasNoQuery && !new[] { one, other, beside }.Any(Dates.Contains)) wrong.Add($"{lambda}: {(hasNoQuery ? "no query" : "a query")}, and {(refused ? "refused" : "taken")}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} wrong, {refusals} refused:\n" + string.Join("\n", wrong.Take(40)));
        Assert.AreEqual(784, refusals);

        Expression Column(string name) => Expression.Property(x, name) is var column && column.Type == typeof(DateTime?) ? column : Expression.Convert(column, typeof(DateTime?));
    }

    /// <summary>
    /// Every two columns under what C# puts around them without making another value. Under <c>object</c> they are refused exactly where the two are
    /// by themselves. Under <c>ValueType</c> and each interface they share they are refused for the cast (#763), whatever the two are, and taken inside
    /// <c>Sql.Unchecked</c> with the text without it: a record, since a guard over a pair with one time zone then goes by the session's.
    /// EF Core has no query for one of them.
    /// </summary>
    [TestMethod]
    public void Under_an_interface_or_ValueType_two_columns_are_refused_for_the_cast()
    {
        string[] names = [nameof(Errand.Due), nameof(Errand.Later), nameof(Errand.Offset), nameof(Errand.Closed), nameof(Errand.Moved), nameof(Errand.Coarse), nameof(Errand.Day), nameof(Errand.Only), nameof(Errand.CatDue), nameof(Errand.Cat), nameof(Errand.CatDay)];
        Type[] around = [typeof(object), typeof(ValueType), typeof(IComparable), typeof(IFormattable), typeof(ISpanFormattable)];
        var x = Expression.Parameter(typeof(Errand), "x");
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var (refusals, casts) = (0, 0);
        foreach (var left in names)
        foreach (var right in names)
        foreach (var type in around)
        {
            var lambda = Expression.Lambda<Func<Errand, bool>>(Expression.Equal(Expression.Convert(Expression.Property(x, left), type), Expression.Convert(Expression.Property(x, right), type)), x);
            var bound = Bound(lambda.InMarker(), out var refused);
            if (type == typeof(object))
            {
                if (refused is not null) refusals++;
                if (MixesTimeZones(left, right) != (refused?.Contains(Reason, StringComparison.Ordinal) ?? false)) wrong.Add($"{lambda}: {refused ?? bound}");
                continue;
            }

            if (HasQuery(bare, lambda)) wrong.Add($"{lambda}: a query");
            if (bound is null || !bound.StartsWith($"{{{left}}} = {{{right}}}", StringComparison.Ordinal) && !bound.StartsWith($"({{{left}}} = {{{right}}}", StringComparison.Ordinal)) wrong.Add($"{lambda}: in the marker {refused ?? bound}");
            _ = Bound(lambda, out var unmarked);
            if (unmarked?.Contains(TheCast, StringComparison.Ordinal) is true) casts++;
            else wrong.Add($"{lambda}: without the marker {unmarked ?? "taken"}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} wrong:\n" + string.Join("\n", wrong.Take(40)));
        Assert.AreEqual((4 * 7 * 2, 11 * 11 * 4), (refusals, casts));
    }

    private const string TheCast = "Two values under such a cast are two references to C#, and the database compares what the columns hold. Take the cast off. ";

    /// <summary>
    /// A <c>??</c> that begins with a column nobody can judge, a domain or SQL written by hand, and has one behind it that can be (#758). It
    /// was asked about as its first column alone, which said nothing. It is refused exactly where a column with a time zone
    /// is among those that are known beside one without, inside <c>Sql.Unchecked</c> too, and is taken wherever all that is known is on one side:
    /// two with a time zone, two without, and a <c>date</c> beside a <c>timestamp</c>. EF Core has a query for none that is refused, but for the ones a <c>date</c> is in.
    /// </summary>
    [TestMethod]
    public void A_coalesce_is_asked_about_by_each_of_its_columns()
    {
        var x = Expression.Parameter(typeof(Errand), "x");
        (string Name, Expression Node)[] unknown =
        [
            (nameof(Errand.MovedDom), Expression.Property(x, nameof(Errand.MovedDom))), (nameof(Errand.LaterDom), Expression.Property(x, nameof(Errand.LaterDom))),
            ("Raw", ((Expression<Func<DateTime?>>)(() => Sql.Raw<DateTime?>("{Moved}"))).Body),
        ];
        string[] nullable = [nameof(Errand.Moved), nameof(Errand.MovedDay), nameof(Errand.Later), nameof(Errand.MovedCat), nameof(Errand.MovedDom)];
        string[] names = [.. nullable, nameof(Errand.Due), nameof(Errand.Closed), nameof(Errand.Day), nameof(Errand.Cat), nameof(Errand.CatDue), nameof(Errand.Dom)];
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var (refusals, taken) = (0, 0);

        foreach (var (first, node) in unknown)
        foreach (var second in names.Where(name => name != first))
        foreach (var third in nullable.Contains(second) ? new[] { null, nameof(Errand.Moved), nameof(Errand.Due), nameof(Errand.LaterDom) }.Where(name => name != first && name != second) : [null])
        foreach (var beside in names)
        foreach (var isLeft in new[] { true, false })
        foreach (var isUnderValue in third is null && nullable.Contains(second) ? new[] { false, true } : [false])
        {
            Expression chain = Expression.Coalesce(node, third is null ? Column(second) : Expression.Coalesce(Column(second), Column(third)));
            if (isUnderValue) chain = Expression.Convert(Expression.Property(chain, nameof(Nullable<>.Value)), typeof(DateTime?));
            var lambda = Expression.Lambda<Func<Errand, bool>>(isLeft ? Expression.GreaterThan(chain, Column(beside)) : Expression.Equal(Column(beside), chain), x);
            var bound = Bound(lambda.InMarker(), out var refused);

            string[] known = [.. new[] { second, third, beside }.OfType<string>().Where(name => !name.EndsWith("Dom", StringComparison.Ordinal))];
            if (bound is null) refusals++;
            else taken++;
            if (MixesTimeZones(known) != (refused?.Contains(Reason, StringComparison.Ordinal) ?? false) || refused is not null != MixesTimeZones(known)) wrong.Add($"{lambda}: {refused ?? bound}");
            if (refused is not null && first != "Raw" && !known.Any(Dates.Contains) && !known.Any(name => name.Contains("Cat", StringComparison.Ordinal)) && HasQuery(bare, lambda)) wrong.Add($"{lambda}: a query, and refused");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} wrong, {refusals} refused, {taken} taken:\n" + string.Join("\n", wrong.Take(40)));
        Assert.AreEqual("738 refused, 1022 taken", $"{refusals} refused, {taken} taken");

        Expression Column(string name) => Expression.Property(x, name) is var column && column.Type == typeof(DateTime?) ? column : Expression.Convert(column, typeof(DateTime?));
    }

    /// <summary>
    /// Every form of #758 on every route a lambda takes: a guard, the condition of an index and of a constraint, one that is added, and a key for
    /// a <c>??</c> that has the two in it. The message names the two columns that are the pair, and not the domain or the SQL in front.
    /// </summary>
    [TestMethod]
    public void Each_form_is_refused_on_every_route()
    {
        (Expression<Func<Errand, bool>> Lambda, string Without, string With)[] forms =
        [
            (x => (object)x.Closed == (object)x.Due, "{Closed} a timestamp", "{Due}"),
            (x => (x.MovedDom ?? x.Closed) > x.Due, "{Closed} a timestamp", "{Due}"), (x => x.Due > (x.MovedDom ?? x.Day), "{Day} a date", "{Due}"),
            (x => (x.MovedDom ?? x.Moved)!.Value > x.Due, "{Moved} a timestamp", "{Due}"), (x => (x.MovedDom ?? x.Moved ?? x.Dom) > x.Due, "{Moved} a timestamp", "{Due}"),
            (x => (x.MovedDom ?? x.Later) == (x.LaterDom ?? x.Closed), "{Closed} a timestamp", "{Later}"),
            (x => (Sql.Raw<DateTime?>("{Moved}") ?? x.Closed) > x.Due, "{Closed} a timestamp", "{Due}"), (x => (x.LaterDom ?? x.Later) > x.Closed, "{Closed} a timestamp", "{Later}"),
            (x => x.Cat > x.Due, "{Cat} a timestamp", "{Due}"), (x => x.CatDay > x.Due, "{CatDay} a date", "{Due}"), (x => x.CatDue > x.Closed, "{Closed} a timestamp", "{CatDue}"),
            (x => (x.MovedCat ?? x.Closed) > x.Due, "{MovedCat} a timestamp", "{Due}"), (x => (x.MovedDom ?? x.Cat) > x.Due, "{Cat} a timestamp", "{Due}"),
            // A ?? that ends at its column, SQL by hand in front of two, and a member of an entity inside the marker (#715).
            (x => (object)Sql.Unchecked(x).Closed == (object)x.Due, "{Closed} a timestamp", "{Due}"),
            (x => ((DateTime?)x.Closed ?? x.MovedDom) > x.Due, "{Closed} a timestamp", "{Due}"), (x => (Sql.Raw<DateTime?>("{Moved}") ?? x.MovedDom ?? x.Closed) > x.Due, "{Closed} a timestamp", "{Due}"),
        ];
        (string Name, Func<PgSchema<Errand>, Expression<Func<Errand, bool>>, IPgDeclaration<Errand>> Declare)[] routes =
        [
            ("a guard", (pg, when) => pg.DeleteGuard("rc", when: when)), ("an index", (pg, where) => pg.BTree(x => x.Id, where: where, name: "ix")), ("a unique index", (pg, where) => pg.Unique(x => x.Id, where: where, name: "ux")),
            ("a GiST index", (pg, where) => pg.Gist(x => x.During, where: where, name: "ix")), ("an exclusion constraint", (pg, where) => pg.Exclusion(pg.Overlaps(x => x.During), where: where, name: "ex")),
            ("AndWhere", (pg, where) => pg.BTree(x => x.Id, name: "ix").AndWhere(where)),
        ];

        List<string> wrong = [];
        foreach (var (lambda, without, with) in forms)
        foreach (var (name, declare) in routes)
        {
            var refused = RefusalOf(With(pg => declare(pg, lambda.InMarker())));
            if (refused?.Contains($"{with} is a timestamp with time zone and {without}", StringComparison.Ordinal) is not true || !refused.Contains(Reason, StringComparison.Ordinal)) wrong.Add($"{name}: {lambda}: {refused ?? "taken"}");

            // Without the marker a ?? with a domain or a type under another name in it is refused as one nobody has measured first, being the
            // inner node (#715). For every other form this is the only refusal there is.
            var text = lambda.ToString();
            var isUnmeasured = text.Contains("??", StringComparison.Ordinal) && (text.Contains("Dom", StringComparison.Ordinal) || text.Contains("Cat", StringComparison.Ordinal)) && !text.Contains("(Convert(x.Closed", StringComparison.Ordinal);
            var unmarked = RefusalOf(With(pg => declare(pg, lambda)));
            if (unmarked?.Contains(isUnmeasured ? "has not measured whether the database makes of the two what C# does" : Reason, StringComparison.Ordinal) is not true) wrong.Add($"{name}: {lambda}: without the marker {unmarked ?? "taken"}");
        }

        // Under an interface or ValueType a form is refused for the cast, on every route, one behind the marker included (#763).
        Expression<Func<Errand, bool>>[] casts =
        [
            x => (IComparable)x.Closed == (IComparable)x.Due, x => (ValueType)x.Due != (ValueType)x.Closed, x => (IFormattable)x.Day == (IFormattable)x.Due, x => (IComparable)x.Doc.Local == (IComparable)x.Due,
            x => ((IComparable?)x.Moved ?? (IComparable)x.Closed) == (IComparable)x.Due, x => ((IComparable?)x.Moved ?? (IComparable)x.Due) == (IComparable)x.Due, x => (IComparable)Sql.Unchecked(x).Closed == (IComparable)x.Due,
            x => (object)(IComparable)x.Due == (object)(IComparable)x.Closed, x => (IFormattable)(ISpanFormattable)x.Due == (IFormattable)(ISpanFormattable)x.Closed,
        ];
        foreach (var lambda in casts)
        foreach (var (name, declare) in routes)
            if (RefusalOf(With(pg => declare(pg, lambda))) is var refused && refused?.Contains(TheCast, StringComparison.Ordinal) is not true) wrong.Add($"{name}: {lambda}: {refused ?? "taken"}");

        foreach (var key in new Expression<Func<Errand, DateTime>>[] { x => x.MovedDom ?? x.Moved ?? x.Due, x => (x.MovedDom ?? x.Moved)!.Value, x => Sql.Raw<DateTime?>("{Moved}") ?? x.Later ?? x.Closed })
        {
            var refused = RefusalOf(With(pg => pg.BTree(key, name: "ix")));
            var mixes = key.ToString().Contains("Due", StringComparison.Ordinal) || key.ToString().Contains("Later", StringComparison.Ordinal);
            if (mixes != (refused?.Contains(Reason, StringComparison.Ordinal) ?? false)) wrong.Add($"a key: {key}: {refused ?? "taken"}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    /// <summary>The condition as it is stored, or null and the message it is refused with.</summary>
    private static string? Bound(Expression<Func<Errand, bool>> when, out string? refused, Action<ModelBuilder>? changed = null)
    {
        using var context = Leaving.Context(Npgsql, m => { Guard(when)(m); changed?.Invoke(m); });
        try
        {
            refused = null;
            return ((PgRowConstraint.DeleteGuard)context.Model.FindEntityType(typeof(Errand))!.GetDeclarations<PgRowConstraint>().Single()).When!.Template.ToString();
        }
        catch (NotSupportedException exception)
        {
            refused = exception.Message;
            return null;
        }
    }

    private static bool HasQuery(DbContext bare, Expression<Func<Errand, bool>> lambda)
    {
        try
        {
            _ = bare.Set<Errand>().Where(lambda).ToQueryString();
            return true;
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>What stays taken: two of one type, a value, a null test, a date, and SQL written by hand on one side, which nobody judges.</summary>
    [TestMethod]
    public void Two_of_one_type_a_value_and_SQL_by_hand_are_taken()
    {
        var utc = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 1, 2);
        Expression<Func<Errand, bool>>[] taken =
        [
            x => x.Due > x.Alias, x => x.Closed > x.Short, x => (x.Moved ?? x.Closed) == x.Short, x => (x.Later ?? x.Due) == x.Millis, x => (object)x.Offset == (object)x.Due, x => x.Due > utc && x.Closed > local,
            x => x.Moved == null, x => x.Day > x.Closed, x => (x.MovedDay ?? x.Closed) > x.Short, x => x.Day == local, x => x.Doc.Zoned > x.Due, x => x.Due > Sql.Raw<DateTime>("{Closed} AT TIME ZONE 'UTC'"), x => x.Moved.HasValue == x.Later.HasValue,
            // It ends at its first column, and the one behind it is never read.
            x => ((DateTime?)x.Closed ?? x.Later) > x.Short,
        ];
        foreach (var lambda in taken) Assert.IsNull(RefusalOf(Guard(lambda)), lambda.ToString());
    }

    /// <summary>
    /// A <c>date</c> beside a <c>timestamp with time zone</c> (#742) in the same places. The message says what PostgreSQL makes of
    /// the date, does not say that EF Core has no query, and casts the date before it names the zone: by itself
    /// <c>AT TIME ZONE</c> makes a <c>timestamp with time zone</c> of it, by the session's.
    /// </summary>
    [TestMethod]
    public void A_date_beside_a_timestamp_with_time_zone_is_refused_wherever_the_two_stand()
    {
        (Action<ModelBuilder> Model, string Date, string With)[] rows =
        [
            (Guard(x => x.Day > x.Due), "{Day}", "{Due}"), (Guard(x => x.Due != x.Day), "{Day}", "{Due}"), (Guard(x => (x.MovedDay ?? x.Due) == x.Due), "{MovedDay}", "{Due}"), (Guard(x => (x.Later ?? x.Day) == x.Due), "{Day}", "{Later}"),
            (Guard(x => (x.MovedDay ?? x.Day) == x.Due), "coalesce({MovedDay}, {Day})", "{Due}"), (Guard(x => (x.MovedDay ?? x.Closed) > x.Due), "{MovedDay}", "{Due}"), (Guard(x => (object)x.Offset == (object)x.Day), "{Day}", "{Offset}"),
            // A DateOnly, which C# compares with neither: the store types are the two.
            (Guard(x => (object)x.Only == (object)x.Due), "{Only}", "{Due}"),
            (Guard(x => x.Doc.Zoned > x.Day), "{Day}", "{Doc.Zoned}"), (With(pg => pg.BTree(x => x.MovedDay ?? x.Due, name: "ix")), "{MovedDay}", "{Due}"),
        ];
        foreach (var (model, date, with) in rows)
        {
            var refused = RefusalOf(model);
            Assert.IsNotNull(refused, $"{with} beside {date} is taken.");
            StringAssert.Contains(refused, $"{with} is a timestamp with time zone and {date} a date, which PostgreSQL reads as the midnight {Reason}");
            StringAssert.Contains(refused, $"{date}::timestamp AT TIME ZONE 'UTC'");
            Assert.DoesNotContain("no query", refused);
        }
    }

    private static Predicate Stored(string sql) => new(SqlTemplate.FromPlaceholders(sql));

    /// <summary>
    /// What an earlier version took and stored is text in a snapshot, and is read as it is: the object is
    /// taken out, created by the way back, and the snapshot is no other than itself. The model that follows the
    /// message is a migration. So for the other two lambdas that are refused with this one, a value object's own
    /// <c>==</c> beside a text (#649) and a text beside a <c>byte[]</c> (#636), whose texts are of the same kind.
    /// </summary>
    [TestMethod]
    [DataRow("{Due} > {Closed}", "WHEN (OLD.\"Due\" > OLD.\"Closed\")")]
    [DataRow("coalesce({Moved}, {Due}) = {Due}", "WHEN (coalesce(OLD.\"Moved\", OLD.\"Due\") = OLD.\"Due\")")]
    [DataRow("{Day} > {Due}", "WHEN (OLD.\"Day\" > OLD.\"Due\")")]
    [DataRow("{Moved} = {Due}", "WHEN (OLD.\"Moved\" = OLD.\"Due\")")]
    [DataRow("coalesce({MovedDom}, {Moved}) > {Due}", "WHEN (coalesce(OLD.\"MovedDom\", OLD.\"Moved\") > OLD.\"Due\")")]
    [DataRow("coalesce(({Moved}), {Closed}) > {Due}", "WHEN (coalesce((OLD.\"Moved\"), OLD.\"Closed\") > OLD.\"Due\")")]
    [DataRow("{Cat} > {Due}", "WHEN (OLD.\"Cat\" > OLD.\"Due\")")]
    [DataRow("{Name} = 'a'", "WHEN (OLD.\"Name\" = 'a')")]
    [DataRow("{Bytes} = 'A'", "WHEN (OLD.\"Bytes\" = 'A')")]
    public void A_snapshot_that_holds_the_text_is_read_both_ways(string stored, string written)
    {
        void Bare(ModelBuilder m)
        {
            Tables(m);
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<Errand>().Property<string>("Name");
            m.Entity<Errand>().Property<byte[]>("Bytes");
        }

        var snapshot = Leaving.Written(Npgsql, m => { Bare(m); m.Entity<Errand>().DeclarePostgresUnchecked([new PgRowConstraint.DeleteGuard("rc") { When = Stored(stored) }]); });

        using (var without = Leaving.Context(Npgsql, Bare))
        {
            var answers = Leaving.Ask(without, snapshot);
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
            StringAssert.StartsWith(answers[0].Operations.OfType<SqlOperation>().Single().Sql, "DROP TRIGGER rc");
            StringAssert.Contains(answers[1].Operations.OfType<SqlOperation>().Single().Sql, written);
        }

        using var followed = Leaving.Context(Npgsql, m => { Bare(m); m.Entity<Errand>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => Sql.Raw<bool>("{Due} > {Closed} AT TIME ZONE 'UTC'"))]); });
        foreach (var answer in Leaving.Ask(followed, snapshot)) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
    }

    // ── On a server ──

    private static readonly string[] Zones = ["UTC", "America/New_York", "Asia/Tokyo"];

    /// <summary>
    /// The premise, by the text that was stored: the row whose <c>Due</c> is after its <c>Closed</c> is kept by the guard for
    /// one session and let go for another. By the SQL the message proposes it is the row C# says in each.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_guard_over_the_two_answers_by_the_sessions_time_zone_and_the_way_out_does_not()
    {
        string[] Kept(string condition) => [.. ComparedMomentsTests.Kept(condition, [Row(1, 11, 11), Row(2, 13, null), Row(3, 14, 12)])];
        CollectionAssert.AreEqual(new[] { "1", "", "1,2,3" }, Kept("{Due} > {Closed}"));
        CollectionAssert.AreEqual(new[] { "1", "1", "1" }, Kept("{Due} > {Closed} AT TIME ZONE 'UTC'"));
        CollectionAssert.AreEqual(new[] { "2,3", "2", "2" }, Kept("coalesce({Moved}, {Due}) = {Due}"));
        CollectionAssert.AreEqual(new[] { "2,3", "2,3", "2,3" }, Kept("coalesce({Moved} AT TIME ZONE 'UTC', {Due}) = {Due}"));
    }

    /// <summary>
    /// The same of a <c>date</c>, by the rows of #742: <c>Due</c> is 10 and 3 hours before the midnight in UTC, at it, and 3
    /// and 10 hours after, and the third row alone was moved. In UTC each is what C# says. EF Core's query over the
    /// rows, in the same session, has the ones the guard keeps.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_guard_over_a_date_answers_by_the_sessions_time_zone_and_the_way_out_does_not()
    {
        string[] Of(string condition, Expression<Func<Errand, bool>>? asked = null) => [.. Kept(condition, [Due(1, -10), Due(2, -3), Due(3, 0, moved: true), Due(4, 3), Due(5, 10)], asked)];

        CollectionAssert.AreEqual(new[] { "1,2", "1,2,3,4", "1" }, Of("{Day} > {Due}", x => x.Day > x.Due));
        CollectionAssert.AreEqual(new[] { "3", "", "" }, Of("{Day} = {Due}", x => x.Day == x.Due));
        CollectionAssert.AreEqual(new[] { "1,2,3,4,5", "1,2,4,5", "1,2,4,5" }, Of("coalesce({MovedDay}, {Due}) = {Due}", x => (x.MovedDay ?? x.Due) == x.Due));

        CollectionAssert.AreEqual(new[] { "1,2", "1,2", "1,2" }, Of("{Day}::timestamp AT TIME ZONE 'UTC' > {Due}"));
        CollectionAssert.AreEqual(new[] { "3", "3", "3" }, Of("{Day}::timestamp AT TIME ZONE 'UTC' = {Due}"));
        CollectionAssert.AreEqual(new[] { "1,2,3,4,5", "1,2,3,4,5", "1,2,3,4,5" }, Of("coalesce({MovedDay}::timestamp AT TIME ZONE 'UTC', {Due}) = {Due}"));

        // Without the cast the zone is named and the session's decides all the same.
        CollectionAssert.AreNotEqual(new[] { "1,2", "1,2", "1,2" }, Of("{Day} AT TIME ZONE 'UTC' > {Due}"));

        static Errand Due(int id, int hours, bool moved = false)
        {
            var row = Row(id, 12, null);
            row.Due = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc).AddHours(hours);
            row.Day = new DateTime(2026, 1, 2);
            row.MovedDay = moved ? row.Day : null;
            return row;
        }
    }

    /// <summary>
    /// The forms of #758 by the text that was stored, over a <c>Due</c> five hours after, at and nine hours before the midnight in UTC the other
    /// columns hold: each guard goes by the session's zone, and by the SQL of the message none does. A type under another name is
    /// the one EF Core has a query for, which answers by the zone as well. A domain by itself is taken, and is a record of the page
    /// (<see cref="LambdaOverARowLiveTests.A_domain_over_a_moment_is_compared_by_the_sessions_time_zone" />).
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_other_forms_answer_by_the_sessions_time_zone_too_and_the_way_out_does_not()
    {
        string[] Of(string condition, Expression<Func<Errand, bool>>? asked = null) => [.. Kept(condition, AroundMidnight(), asked)];

        CollectionAssert.AreEqual(new[] { "2", "1", "3" }, Of("{Moved} = {Due}"));
        CollectionAssert.AreEqual(new[] { "2", "1", "3" }, Of("{Day} = {Due}"));
        CollectionAssert.AreEqual(new[] { "3", "2,3", "" }, Of("coalesce({MovedDom}, {Moved}) > {Due}"));
        CollectionAssert.AreEqual(new[] { "3", "2,3", "" }, Of("coalesce(({Moved}), {Closed}) > {Due}"));
        CollectionAssert.AreEqual(new[] { "3", "2,3", "" }, Of("{Cat} > {Due}", x => x.Cat > x.Due));

        CollectionAssert.AreEqual(new[] { "3", "3", "3" }, Of("coalesce({MovedDom}, {Moved}) AT TIME ZONE 'UTC' > {Due}"));
    }

    /// <summary>
    /// What stays taken of a <c>??</c> that begins with a domain or SQL written by hand keeps the rows C# says in each zone, over the domain that is on
    /// the side of the others. Over the other one it goes by the session's zone, which nothing in the model says: the page's point again.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_coalesce_that_stays_taken_keeps_the_rows_CSharp_says_in_each_time_zone()
    {
        (Expression<Func<Errand, bool>> Lambda, bool IsRight)[] lambdas =
        [
            (x => (x.MovedDom ?? x.Moved) > x.Closed, true), (x => (x.MovedDom ?? x.MovedDay ?? x.Moved) == x.Day, true), (x => x.Dom >= (x.MovedDom ?? x.Day), true),
            (x => (x.LaterDom ?? x.Later) > x.Due, true), (x => (Sql.Raw<DateTime?>("{Moved}") ?? x.Closed) == x.Closed, true), (x => (x.MovedCat ?? x.Moved) > x.Closed, true),
            (x => (x.LaterDom ?? x.Moved) == x.Closed, false), (x => (x.MovedDom ?? x.Later) >= x.Due, false),
        ];
        foreach (var (lambda, isRight) in lambdas)
        {
            var rows = AroundMidnight();
            // The first of each ?? is there in one row, the second in another, and none in the third.
            (rows[0].MovedDom, rows[0].LaterDom, rows[0].MovedCat) = (rows[0].Dom, rows[0].Dom, rows[0].Cat.AddHours(1));
            (rows[1].MovedDom, rows[1].LaterDom, rows[1].Moved, rows[1].Later) = (null, null, rows[1].Closed.AddHours(2), rows[1].Due.AddHours(2));
            (rows[2].MovedDom, rows[2].LaterDom, rows[2].MovedCat, rows[2].Moved, rows[2].Later) = (rows[2].Dom.AddHours(3), rows[2].Due.AddHours(3), null, null, null);

            // SQL by hand is a method that throws in C#: it is the property it names.
            var inCSharp = string.Join(",", rows.Where(((Expression<Func<Errand, bool>>)new ByHand().Visit(lambda)).Compile()).Select(row => row.Id));
            Assert.IsNotEmpty(inCSharp, lambda.ToString());
            var kept = Kept(Bound(lambda.InMarker(), out var refused) ?? throw new AssertFailedException(refused!), rows);
            if (isRight) CollectionAssert.AreEqual(new[] { inCSharp, inCSharp, inCSharp }, kept, $"{lambda}: {string.Join(" | ", kept)}");
            else Assert.AreNotEqual(1, kept.Distinct().Count(), $"{lambda}: {string.Join(" | ", kept)}");
        }
    }

    /// <summary>
    /// What the message proposes is said of every column that stands there and has no time zone, on either side and under a nullable's <c>Value</c>, each once, and
    /// asks about what nobody can judge (#758). <see cref="Both_ways_out_keep_the_rows_CSharp_says_whatever_else_stands_beside_the_two" /> follows it on a server.
    /// </summary>
    [TestMethod]
    public void The_message_says_the_zone_of_every_column_that_has_none()
    {
        const string Both = "State one column type for both properties, ", Every = "State one column type for every property there, ", Unknown = "Your model does not say what type ";
        (Expression<Func<Errand, bool>> Lambda, string Types, string Sql, string? Unknown)[] rows =
        [
            (x => x.Due > x.Closed, Both, "{Closed} AT TIME ZONE 'UTC'", null), (x => (x.Moved ?? x.Due) == x.Due, Both, "{Moved} AT TIME ZONE 'UTC'", null),
            (x => (x.Moved ?? x.MovedShort) > x.Due, Every, "{Moved} AT TIME ZONE 'UTC' … {MovedShort} AT TIME ZONE 'UTC'", null),
            (x => (x.Moved ?? x.Due) > x.Closed, Every, "{Moved} AT TIME ZONE 'UTC' … {Closed} AT TIME ZONE 'UTC'", null),
            (x => x.Short < (x.Later ?? (x.MovedDay ?? x.Moved)!.Value), Every, "{Short} AT TIME ZONE 'UTC' … {MovedDay}::timestamp AT TIME ZONE 'UTC' … {Moved} AT TIME ZONE 'UTC'", null),
            (x => (x.MovedDom ?? x.Closed) > x.Due, Every, "{Closed} AT TIME ZONE 'UTC'", "{MovedDom} has in the database. What is no timestamp with time zone there needs the same, or the comparison still goes by the session's time zone: "
                + "state that column type for its property too, or write {MovedDom}::timestamp AT TIME ZONE 'UTC' in the SQL."),
            // Each is said once, however often it stands there.
            (x => (x.MovedDom ?? x.Moved ?? x.Later) == (x.Moved ?? x.MovedDom), Every, "{Moved} AT TIME ZONE 'UTC'", "{MovedDom} has in the database. "),
            (x => (Sql.Raw<DateTime?>("{Moved}") ?? x.Closed) > x.Due, Every, "{Closed} AT TIME ZONE 'UTC'", "({Moved}) has in the database. "),
            (x => (Sql.Raw<DateTime?>("{Moved}") ?? x.Later ?? x.Moved) > x.Dom, Every, "{Moved} AT TIME ZONE 'UTC'", "({Moved}) and {Dom} have in the database. What is no timestamp with time zone there needs the same, or the comparison still goes by the session's time zone: "
                + "state that column type for its property too, or write ({Moved})::timestamp AT TIME ZONE 'UTC' and {Dom}::timestamp AT TIME ZONE 'UTC' in the SQL."),
        ];
        foreach (var (lambda, types, sql, unknown) in rows)
        {
            Assert.IsNull(Bound(lambda.InMarker(), out var refused), lambda.ToString());
            StringAssert.Contains(refused, types);
            StringAssert.Contains(refused, $"Sql.Raw<T>(\"… {sql} …\").");
            if (unknown is null) Assert.DoesNotContain(Unknown, refused!);
            else StringAssert.Contains(refused, Unknown + unknown);
        }
    }

    /// <summary>
    /// Both ways out of the message, followed as they are written, for a <c>??</c> of one to three columns beside a column, on either side (#758). The
    /// first gives every property it names the one type, and the second says the zone of every column it names in the text of the condition; what it says of a
    /// domain and of SQL written by hand is done where that is no <c>timestamp with time zone</c>. By each the rows
    /// are the ones C# says, in every zone. The message named two of the columns, and by its advice the comparison went on by the session's zone. The control is the text as it was, which goes by it.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void Both_ways_out_keep_the_rows_CSharp_says_whatever_else_stands_beside_the_two()
    {
        var x = Expression.Parameter(typeof(Errand), "x");
        (string Path, Expression Node)[] first =
        [
            .. new[] { nameof(Errand.Moved), nameof(Errand.MovedShort), nameof(Errand.MovedDay), nameof(Errand.Later), nameof(Errand.MovedDom), nameof(Errand.LaterDom) }.Select(name => (name, (Expression)Expression.Property(x, name))),
            ("({Moved})", ((Expression<Func<DateTime?>>)(() => Sql.Raw<DateTime?>("{Moved}"))).Body), ("({MovedDay})", ((Expression<Func<DateTime?>>)(() => Sql.Raw<DateTime?>("{MovedDay}"))).Body), ("({Later})", ((Expression<Func<DateTime?>>)(() => Sql.Raw<DateTime?>("{Later}"))).Body),
        ];
        string[] beside = [nameof(Errand.Due), nameof(Errand.Closed), nameof(Errand.Day), nameof(Errand.Dom)];

        var random = new Random(758);
        Errand[] rows = [.. Enumerable.Range(1, 40).Select(Any)];
        using var database = new LiveDatabase();
        using (var types = database.Open()) types.Execute("CREATE DOMAIN local_moment AS timestamp; CREATE DOMAIN zoned_moment AS timestamptz");
        using (var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString), Tables))
        {
            context.Database.EnsureCreated();
            context.AddRange(rows.AsEnumerable<object>());
            context.SaveChanges();
        }

        using var connection = database.Open();
        List<string> wrong = [];
        var (followed, byTheZone) = (0, 0);
        foreach (var one in first)
        foreach (var two in first.Append(default).Where(other => other.Path != one.Path))
        foreach (var three in two.Node is null ? [default] : new[] { default, first[0], first[3], first[4] }.Where(other => other.Node is null || other.Path != one.Path && other.Path != two.Path))
        foreach (var other in beside)
        foreach (var isLeft in new[] { true, false })
        {
            var chain = new[] { one.Node, two.Node, three.Node }.OfType<Expression>().Reverse().Aggregate((behind, before) => Expression.Coalesce(before, behind));
            var column = Expression.Convert(Expression.Property(x, other), typeof(DateTime?));
            var lambda = Expression.Lambda<Func<Errand, bool>>(isLeft ? Expression.GreaterThan(chain, column) : Expression.Equal(column, chain), x);
            if (Bound(lambda.InMarker(), out var refused) is not null) continue;

            var inUtc = Regex.Match(refused!, """Sql\.Raw<T>\("… (.*?) …"\)""").Groups[1].Value.Split(" … ").ToDictionary(sql => Regex.Replace(sql, "(::timestamp)? AT TIME ZONE 'UTC'$", ""));
            var unknown = Regex.Match(refused!, "or write (.*) in the SQL").Groups[1].Value.Split(" and ", StringSplitOptions.RemoveEmptyEntries).ToDictionary(sql => Regex.Replace(sql, "::timestamp AT TIME ZONE 'UTC'$", ""));
            foreach (var (sql, zoned) in unknown)
                if (!sql.Contains("Later", StringComparison.Ordinal)) inUtc.Add(sql, zoned);
            string[] named = [.. inUtc.Keys.Concat(unknown.Keys).SelectMany(sql => Regex.Matches(sql, @"\{(\w+)\}")).Select(match => match.Groups[1].Value).Distinct()];

            // The first way: the lambda binds, and its text is the one that was refused, over other types.
            var condition = Bound(lambda.InMarker(), out var still, m => { foreach (var name in named) m.Entity<Errand>().Property(name).HasColumnType("timestamp with time zone"); });
            if (condition is null)
            {
                wrong.Add($"{lambda}: the first way is refused: {still}");
                continue;
            }

            var retyped = string.Join(", ", typeof(Errand).GetProperties().Where(property => property.PropertyType == typeof(DateTime) || property.PropertyType == typeof(DateTime?)).Select(property =>
                !named.Contains(property.Name) || property.Name.StartsWith("Later", StringComparison.Ordinal) ? $"\"{property.Name}\"" : $"\"{property.Name}\"::timestamp AT TIME ZONE 'UTC' AS \"{property.Name}\""));
            var replaced = Regex.Replace(condition, string.Join("|", inUtc.Keys.OrderByDescending(sql => sql.Length).Select(Regex.Escape)), match => inUtc[match.Value]);

            var inCSharp = string.Join(",", rows.Where(((Expression<Func<Errand, bool>>)new ByHand().Visit(lambda)).Compile()).Select(row => row.Id));
            var ways = new[] { ("the first way", condition, $"(SELECT \"Id\", {retyped} FROM errands) AS e"), ("the second way", replaced, "errands"), ("as it was", condition, "errands") };
            foreach (var (way, sql, table) in ways)
            {
                string[] kept = [.. Zones.Select(zone =>
                {
                    connection.Execute($"SET TIME ZONE '{zone}'");
                    return string.Join(",", connection.Column($"SELECT \"Id\"::text FROM {table} WHERE {Regex.Replace(sql, @"\{(\w+)\}", "\"$1\"")} ORDER BY \"Id\" + 0"));
                })];
                if (way != "as it was" && kept.Any(ids => ids != inCSharp)) wrong.Add($"{lambda}: {way}, {sql}: {string.Join(" | ", kept)}, and C# {inCSharp}");
                if (way == "as it was" && kept.Distinct().Count() > 1) byTheZone++;
            }

            followed++;
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} wrong of {followed}:\n" + string.Join("\n", wrong.Take(20)));
        Assert.AreEqual("874 followed, 798 by the zone", $"{followed} followed, {byTheZone} by the zone");

        // Each moment is hours away from the others, so that a zone puts them in another order, and equal to one of them now and then.
        Errand Any(int id)
        {
            var row = Row(id, 0, null);
            (row.Due, row.Later, row.LaterDom) = (Moment(), OrNull(Moment()), OrNull(Moment()));
            (row.Closed, row.Dom, row.Day) = (Local(Moment()), Moment(), Local(Moment()).Date);
            (row.Moved, row.MovedShort, row.MovedDom, row.MovedDay) = (OrNull(Local(Moment())), OrNull(Local(Moment())), OrNull(Moment()), OrNull(Local(Moment()).Date));
            return row;
        }

        DateTime Moment() => new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc).AddHours(random.Next(-3, 4) * 4);
        DateTime? OrNull(DateTime moment) => random.Next(2) == 0 ? null : moment;
        static DateTime Local(DateTime moment) => DateTime.SpecifyKind(moment, DateTimeKind.Unspecified);
    }

    // SQL by hand that is one column is the property it names.
    private sealed class ByHand : ExpressionVisitor
    {
        private ParameterExpression? _errand;

        protected override Expression VisitLambda<T>(Expression<T> node)
        {
            _errand = node.Parameters[0];
            return base.VisitLambda(node);
        }

        protected override Expression VisitMethodCall(MethodCallExpression node) => node.Method.DeclaringType == typeof(Sql) ? Expression.Property(_errand!, ((string)((ConstantExpression)node.Arguments[0]).Value!).Trim('{', '}')) : base.VisitMethodCall(node);
    }

    // Due is 5 hours after, at and 9 hours before the midnight in UTC that the other columns hold.
    private static Errand[] AroundMidnight() =>
    [
        .. new[] { 5, 0, -9 }.Select((hours, at) =>
        {
            var midnight = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
            var local = DateTime.SpecifyKind(midnight, DateTimeKind.Unspecified);
            var row = Row(at + 1, 0, 0);
            (row.Due, row.Later, row.Alias) = (midnight.AddHours(hours), midnight.AddHours(hours), midnight.AddHours(hours));
            (row.Dom, row.MovedDom, row.Cat, row.MovedCat, row.CatDay) = (midnight, midnight, midnight, midnight, midnight);
            (row.Closed, row.Moved, row.Day) = (local, local, local);
            return row;
        }),
    ];

    // The rows a guard with the condition refuses to delete, in each time zone, which EF Core's query finds where one is given.
    private static List<string> Kept(string condition, Errand[] rows, Expression<Func<Errand, bool>>? asked = null)
    {
        using var database = new LiveDatabase();
        using (var types = database.Open()) types.Execute("CREATE DOMAIN local_moment AS timestamp; CREATE DOMAIN zoned_moment AS timestamptz");
        using (var context = Leaving.Context(
                   options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()),
                   m => { Tables(m); m.DeclarePostgres(pg => [pg.RowConstraintFunction()]); m.Entity<Errand>().DeclarePostgresUnchecked([new PgRowConstraint.DeleteGuard("rc") { When = Stored(condition) }]); }))
        {
            context.Database.EnsureCreated();
            context.AddRange(rows.AsEnumerable<object>());
            context.SaveChanges();
        }

        using var connection = database.Open();
        return [.. Zones.Select(zone =>
        {
            connection.Execute($"SET TIME ZONE '{zone}'");
            var kept = string.Join(",", rows.Select(row => row.Id).Where(id =>
            {
                try
                {
                    connection.Execute($"BEGIN; DELETE FROM errands WHERE \"Id\" = {id}; ROLLBACK");
                    return false;
                }
                catch (PostgresException refused) when (refused.SqlState is "23514")
                {
                    connection.Execute("ROLLBACK");
                    return true;
                }
            }));
            if (asked is not null)
            {
                using var bare = Leaving.Context(options => options.UseNpgsql(connection), Tables);
                Assert.AreEqual(kept, string.Join(",", bare.Set<Errand>().Where(asked).Select(x => x.Id).Order().ToList()), $"{asked} in {zone}");
            }

            return kept;
        })];
    }

    private static Errand Row(int id, int closed, int? moved)
    {
        var utc = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        return new Errand
        {
            Id = id, Due = utc, Alias = utc, Dom = utc, Cat = utc, CatDay = utc.Date, CatDue = utc, Millis = utc, Offset = utc, Later = utc, Day = utc.Date, Closed = At(closed), Short = At(closed), Coarse = At(closed), Moved = moved is { } hour ? At(hour) : null,
            Doc = new() { Zoned = utc, Local = At(closed) },
        };
    }

    private static DateTime At(int hour) => new(2026, 1, 2, hour, 0, 0, DateTimeKind.Unspecified);
}
