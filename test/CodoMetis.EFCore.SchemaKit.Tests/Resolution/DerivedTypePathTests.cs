using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.Tests.Resolution;

// This project has a namespace `Sql`, which is nearer than the kernel's class of that name.
using Sql = CodoMetis.EFCore.SchemaKit.Sql;

public interface IInnGuest
{
    int GuestId { get; }
}

public abstract class Inn
{
    public int Id { get; set; }
    public int RoomId { get; set; }
}

public class InnStay : Inn, IInnGuest
{
    public int GuestId { get; set; }
    public InnAddress Home { get; set; } = new();
    public InnSpot? Spot { get; set; }
    public InnOpen? Open { get; set; }
}

public struct InnSpot
{
    public string Code { get; set; }
}

/// <summary>No member has to have a value: EF Core needs a discriminator, and tests it.</summary>
public struct InnOpen
{
    public string? Note { get; set; }
}

public sealed class InnStay2 : Inn
{
    public int GuestId { get; set; }
}

public sealed class InnHold : Inn
{
    public int GuestId { get; set; }
}

public sealed class InnLongStay : InnStay
{
    public int Floor { get; set; }
}

public static class InnOuter
{
    public sealed class Nested : Inn
    {
        public int Code { get; set; }
    }
}

public sealed class InnGen<T> : Inn
{
    public int Gval { get; set; }
}

public sealed class InnAddress
{
    public string City { get; set; } = "";
}

public sealed class InnGuest
{
    public int Id { get; set; }
    public int GuestId { get; set; }
}

/// <summary>A hierarchy with a table of its own for each type, by TPT.</summary>
public abstract class Desk
{
    public int Id { get; set; }
}

public sealed class DeskTpt : Desk
{
    public int Seat { get; set; }
}

/// <summary>A hierarchy with a table for each concrete type, by TPC.</summary>
public class Car
{
    public int Id { get; set; }
}

public sealed class CarTpc : Car
{
    public int Seat { get; set; }
}

public sealed class InnContext(DbContextOptions<InnContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Inn>().ToTable("inns");
        modelBuilder.Entity<InnStay>().ComplexProperty(x => x.Home);
        modelBuilder.Entity<InnStay>().ComplexProperty(x => x.Spot);
        modelBuilder.Entity<InnStay>().ComplexProperty<InnOpen>(x => x.Open, open => open.HasDiscriminator());
        modelBuilder.Entity<InnStay2>();
        modelBuilder.Entity<InnHold>();
        modelBuilder.Entity<InnLongStay>();
        modelBuilder.Entity<InnOuter.Nested>();
        modelBuilder.Entity<InnGen<int>>();
        modelBuilder.Entity<InnGuest>();
        modelBuilder.Entity<Desk>().UseTptMappingStrategy();
        modelBuilder.Entity<DeskTpt>();
        modelBuilder.Entity<Car>().UseTpcMappingStrategy();
        modelBuilder.Entity<CarTpc>();
    }
}

/// <summary>
/// A property path that names a derived type that shares the declaring type's table (#85,
/// decided by the maintainer on 2026-12-21): the type's full name as EF Core names it, in
/// parentheses, then the property names. Held on the three providers, on a configured model and
/// on its compiled snapshot, which name an entity type alike.
/// </summary>
[TestClass]
public sealed class DerivedTypePathTests
{
    private static readonly ISchemaObject Declaration = new TestGuard.Trigger("Id");

    private static IEnumerable<object[]> Providers() => [[Provider.Npgsql], [Provider.SqlServer], [Provider.Sqlite]];

    private static InnContext Context(Provider provider)
        => new(new DbContextOptionsBuilder<InnContext>().UseProvider(provider).UseSchemaKit().Options);

    private static string P<T>(string names) => $"({DerivedType.NameOf(typeof(T))}).{names}";

    private sealed record Sides(InnContext Context, IModel Snapshot) : IDisposable
    {
        public IEnumerable<(string Side, TableResolver Resolver)> For<T>()
        {
            var factory = Context.GetService<SchemaResolverFactory>();
            yield return ("model", factory.Create(Context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!, Declaration));
            yield return ("snapshot", factory.Create(Snapshot.FindEntityType(typeof(T).FullName!)!, Declaration));
        }

        public void Dispose() => Context.Dispose();
    }

    private static Sides Both(Provider provider)
    {
        var context = Context(provider);
        return new Sides(context, Snapshots.Of(context).Model);
    }

    /// <summary>The column EF Core maps the property to, in the table the hierarchy shares, delimited as the provider delimits it.</summary>
    private static string ColumnOf<T>(InnContext context, string property)
    {
        var entity = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T))!;
        var column = entity.FindProperty(property)!.GetColumnName(StoreObjectIdentifier.Table("inns"))!;
        return context.GetService<ISqlGenerationHelper>().DelimitIdentifier(column);
    }

    [TestMethod]
    public void The_name_in_a_path_is_the_one_EF_Core_gives_the_entity_type()
    {
        Assert.AreEqual("CodoMetis.EFCore.SchemaKit.Tests.Resolution.InnStay", DerivedType.NameOf(typeof(InnStay)));
        Assert.AreEqual("CodoMetis.EFCore.SchemaKit.Tests.Resolution.InnOuter+Nested", DerivedType.NameOf(typeof(InnOuter.Nested)));
        Assert.AreEqual("CodoMetis.EFCore.SchemaKit.Tests.Resolution.InnGen<int>", DerivedType.NameOf(typeof(InnGen<int>)));

        using var context = Context(Provider.Sqlite);
        foreach (var type in new[] { typeof(InnStay), typeof(InnOuter.Nested), typeof(InnGen<int>), typeof(InnLongStay) })
            Assert.AreEqual(context.GetService<IDesignTimeModel>().Model.FindEntityType(type)!.Name, DerivedType.NameOf(type));
    }

    /// <summary>
    /// Each path reads its own type's column: three siblings each have a GuestId, which EF Core
    /// maps to three columns, and a name that begins like another (InnStay, InnStay2) is matched
    /// whole. A type derived from a derived type, a nested class, a generic one and a complex
    /// property of a derived type resolve the same way.
    /// </summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void A_path_reads_the_column_of_the_derived_type_it_names_on_the_model_and_on_its_snapshot(Provider provider)
    {
        using var sides = Both(provider);
        var context = sides.Context;
        var expected = new Dictionary<string, string>
        {
            [P<InnStay>("GuestId")] = ColumnOf<InnStay>(context, "GuestId"),
            [P<InnStay2>("GuestId")] = ColumnOf<InnStay2>(context, "GuestId"),
            [P<InnHold>("GuestId")] = ColumnOf<InnHold>(context, "GuestId"),
            [P<InnLongStay>("Floor")] = ColumnOf<InnLongStay>(context, "Floor"),
            [P<InnOuter.Nested>("Code")] = ColumnOf<InnOuter.Nested>(context, "Code"),
            [P<InnGen<int>>("Gval")] = ColumnOf<InnGen<int>>(context, "Gval"),
            [P<InnStay>("Home.City")] = context.GetService<ISqlGenerationHelper>().DelimitIdentifier("Home_City"),
        };
        Assert.AreEqual(3, expected.Values.Take(3).Distinct().Count(), "The premise: the three siblings' GuestId are three columns.");

        foreach (var (side, resolver) in sides.For<Inn>())
            foreach (var (path, column) in expected)
                Assert.AreEqual(column, resolver.Column(path).ToString(), $"{path} on the {side}");
    }

    /// <summary>A type a path may not name is refused on either side, with both types named.</summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void A_type_that_is_no_derived_type_sharing_the_table_is_refused_with_both_types_named(Provider provider)
    {
        using var sides = Both(provider);

        void Refused<TDeclaring>(string path, params string[] words)
        {
            foreach (var (side, resolver) in sides.For<TDeclaring>())
            {
                var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => resolver.Column(path), $"{path} on the {side}").Message;
                foreach (var word in words)
                    StringAssert.Contains(refusal, word, $"{path} on the {side}");
            }
        }

        // The declaring type itself: one spelling for a path, the one without the type.
        Refused<Inn>(P<Inn>("RoomId"), "Inn", "is the entity type the declaration is on");
        // A type outside the hierarchy, and a sibling of the declaring type.
        Refused<Inn>(P<InnGuest>("GuestId"), "InnGuest", "no entity type derived from Inn");
        Refused<InnStay>(P<InnHold>("GuestId"), "InnHold", "no entity type derived from InnStay");
        // A derived type with a table of its own, by TPT and by TPC.
        Refused<Desk>(P<DeskTpt>("Seat"), "DeskTpt", "has a table of its own", "of Desk");
        Refused<Car>(P<CarTpc>("Seat"), "CarTpc", "has a table of its own", "of Car");
        // A property the derived type does not have is the walk's refusal, against that type.
        Refused<Inn>(P<InnHold>("Floor"), "'InnHold' has no property 'Floor'");
    }

    /// <summary>
    /// The column is NULL in the rows of every other type, whatever the property says, and the
    /// model's facts say so: a comparison is written with EF Core's null test, as the query EF
    /// Core writes for the same lambda.
    /// </summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void A_comparison_on_a_derived_types_property_is_the_condition_EF_Cores_query_writes(Provider provider)
    {
        using var sides = Both(provider);
        var context = sides.Context;
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Inn))!, mappings: null);
        var alias = provider switch { Provider.SqlServer => "[i].", Provider.Sqlite => "\"i\".", _ => "i." };

        foreach (var condition in new Expression<Func<Inn, bool>>[] { x => ((InnStay)x).GuestId != 5, x => (x as InnHold)!.GuestId == 5, x => ((InnLongStay)x).Floor > 2 })
        {
            Assert.IsTrue(facts.CanBeNull(new Translation(condition).Path) ?? false, condition.ToString());

            var template = SqlTemplate.FromPlaceholders(LambdaTranslator.Predicate(condition, Shipped.Spelling, facts));
            var query = context.Set<Inn>().Where(condition).Select(x => x.Id).ToQueryString();
            var meant = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + "WHERE ".Length)..].Trim().Replace(alias, "");

            foreach (var (side, resolver) in sides.For<Inn>())
            {
                var written = resolver.Template(template).ToString();
                Assert.AreEqual(meant, written.StartsWith('(') && written.EndsWith(')') ? written[1..^1] : written, $"{condition} on the {side}");
            }
        }
    }

    /// <summary>The path a lambda's one comparison reads, for the facts.</summary>
    private sealed class Translation(LambdaExpression lambda)
    {
        public string Path => LambdaTranslator.Expression(Expression.Lambda(((BinaryExpression)lambda.Body).Left is var left && left is UnaryExpression u ? u.Operand : left, lambda.Parameters), Shipped.Spelling)[1..^1];
    }

    /// <summary>
    /// Where a path through a derived type ends on a complex property that can be null, the
    /// refusal of #279 names what to write through the same type (#85, with #279): the member
    /// read on the cast, and the discriminator's path with the type in it. Each form it names
    /// resolves, on the model and on its snapshot; the snapshot has no CLR type to say that the
    /// struct is a Nullable&lt;T&gt;, so its advice goes past it without the Value.
    /// </summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void The_null_test_a_refusal_names_through_a_derived_type_names_that_type(Provider provider)
    {
        using var sides = Both(provider);

        foreach (var (side, resolver) in sides.For<Inn>())
        {
            var member = Assert.ThrowsExactly<InvalidOperationException>(() => resolver.Column(P<InnStay>("Spot")), side).Message;
            // A snapshot has no CLR type for the struct, so the way past its Nullable<T> is the
            // model's alone to say; a snapshot holds such a path only by an edit by hand.
            StringAssert.Contains(member, side == "model" ? "((InnStay)x).Spot!.Value.Code != null" : "((InnStay)x).Spot!", side);
            Assert.IsNotNull(resolver.Column(P<InnStay>("Spot.Code")), side);

            var discriminator = Assert.ThrowsExactly<InvalidOperationException>(() => resolver.Column(P<InnStay>("Open")), side).Message;
            StringAssert.Contains(discriminator, "Sql.Raw<bool>(\"{" + P<InnStay>("Open.Discriminator") + "} IS NOT NULL\")", side);
            Assert.IsNotNull(resolver.Column(P<InnStay>("Open.Discriminator")), side);
        }
    }

    // ── The lambda ──

    /// <summary>
    /// A cast to a derived class and <c>as</c> are one path, as EF Core's query writes the two
    /// alike. A cast to an interface and a cast that is no member's target are no path: refused
    /// where the lambda is written, as before.
    /// </summary>
    [TestMethod]
    public void A_cast_to_a_derived_type_is_a_step_of_the_path()
    {
        Assert.AreEqual("{" + P<InnStay>("GuestId") + "}", LambdaTranslator.Expression((Expression<Func<Inn, int>>)(x => ((InnStay)x).GuestId), Shipped.Spelling));
        Assert.AreEqual("{" + P<InnStay>("GuestId") + "}", LambdaTranslator.Expression((Expression<Func<Inn, int>>)(x => (x as InnStay)!.GuestId), Shipped.Spelling));
        Assert.AreEqual("{" + P<InnStay>("Home.City") + "}", LambdaTranslator.Expression((Expression<Func<Inn, string>>)(x => ((InnStay)x).Home.City), Shipped.Spelling));
        Assert.AreEqual("{" + P<InnLongStay>("Floor") + "}", LambdaTranslator.Expression((Expression<Func<Inn, int>>)(x => ((InnLongStay)x).Floor), Shipped.Spelling));
        Assert.AreEqual(new KeyTarget.Column(P<InnStay>("GuestId")), KeyTarget.Of((Expression<Func<Inn, int>>)(x => ((InnStay)x).GuestId), Shipped.Spelling));

        Assert.ThrowsExactly<NotSupportedException>(() => LambdaTranslator.Expression((Expression<Func<Inn, int>>)(x => ((IInnGuest)x).GuestId), Shipped.Spelling));
        Assert.ThrowsExactly<NotSupportedException>(() => LambdaTranslator.Predicate((Expression<Func<Inn, bool>>)(x => (InnStay)x == null), Shipped.Spelling));
    }

    // ── The text ──

    [TestMethod]
    [DataRow("(A.B).C", true), DataRow("(A.B).C.D", true), DataRow("(Ns.Gen<int, Ns.X+Y>).C", true), DataRow("(Ns.Gen<int[]>).C", true)]
    [DataRow("(A).", false), DataRow("().C", false), DataRow("(A)C", false), DataRow("(A).1C", false), DataRow("(A{B).C", false)]
    [DataRow("(A'B).C", false), DataRow("A.(B).C", false), DataRow("(A).(B).C", false)]
    public void A_path_with_a_type_is_the_type_in_parentheses_then_property_names(string path, bool isPath)
        => Assert.AreEqual(isPath, ModelSchemaResolver.IsPropertyPath(path), path);

    /// <summary>
    /// A placeholder with a type in it is a column, in a package's own text and in SQL written by
    /// hand (<c>Sql.Raw</c>), so the SQL a consumer writes can name what a lambda names.
    /// </summary>
    [TestMethod]
    public void A_placeholder_with_a_type_in_it_is_a_column()
    {
        var path = P<InnStay>("GuestId");

#pragma warning disable SK9001 // The segments are the contract's; the test reads what a template holds.
        CollectionAssert.AreEqual(
            new SqlSegment[] { new SqlSegment.Column(path), new SqlSegment.Text(" > 1") },
            SqlTemplate.FromPlaceholders("{" + path + "} > 1").Segments.ToList());

        var byHand = RawSql.Template(LambdaTranslator.Predicate((Expression<Func<Inn, bool>>)(x => Sql.Raw<bool>("{" + DerivedTypeLiterals.StayGuest + "} > 1")), Shipped.Spelling));
        Assert.IsTrue(byHand.Segments.OfType<SqlSegment.Column>().Single().Path == path, byHand.ToString());
#pragma warning restore SK9001
    }

    /// <summary>
    /// A record of what the form changes in text read from 5.x (#85). 5.x took <c>{…}</c> for a
    /// placeholder only when it held dotted identifiers (its <c>PlaceholderPattern</c>), so a
    /// filter of 5.x with <c>{(Ns.Type).Name}</c> in it was text to 5.x; the readers hand a filter
    /// to <c>SqlTemplate.Raw</c>, which takes it for a column now. Such text is no SQL outside a
    /// literal, so no filter 5.x applied holds it. This fails when the readers read it as 5.x did.
    /// </summary>
    [TestMethod]
    public void A_5x_filter_with_a_type_in_braces_is_a_column_now_where_5x_took_it_for_text()
    {
#pragma warning disable SK9001
        var segments = SqlTemplate.Raw("{(Ns.Stay).GuestId} IS NOT NULL").Segments.ToList();
        Assert.AreEqual(new SqlSegment.Column("(Ns.Stay).GuestId"), segments[0]);
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch("{(Ns.Stay).GuestId}", @"\{([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*)\}"), "5.x's placeholder");
#pragma warning restore SK9001
    }
}

/// <summary>The path's text where a constant is needed: Sql.Raw takes a constant.</summary>
internal static class DerivedTypeLiterals
{
    public const string StayGuest = "(CodoMetis.EFCore.SchemaKit.Tests.Resolution.InnStay).GuestId";
}
