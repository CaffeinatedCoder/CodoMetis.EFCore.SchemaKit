using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

public sealed class ShelfLabel
{
    public string Text { get; set; } = "";
}

public sealed class ShelfDoc
{
    public string Note { get; set; } = "";
    public ShelfLabel? Label { get; set; }
    public List<ShelfLabel>? Labels { get; set; }
}

public struct ShelfCard
{
    public string Code { get; set; }
}

/// <summary>An optional document of a class, one of a struct, and a required one beside them.</summary>
public sealed class Shelf
{
    public int Id { get; set; }
    public ShelfDoc? Extra { get; set; }
    public ShelfCard? Card { get; set; }
    public ShelfDoc Main { get; set; } = new();
}

public sealed class ShelfContext(DbContextOptions<ShelfContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Shelf>(shelf =>
    {
        shelf.ComplexProperty(x => x.Extra, extra =>
        {
            extra.ToJson();
            extra.ComplexProperty(x => x.Label);
            extra.ComplexCollection(x => x.Labels);
        });
        shelf.ComplexProperty<ShelfCard>(x => x.Card, card => card.ToJson());
        shelf.ComplexProperty(x => x.Main, main =>
        {
            main.ToJson();
            main.ComplexProperty(x => x.Label);
            main.ComplexCollection(x => x.Labels);
        });
    });
}

/// <summary>
/// Whether a document mapped with <c>ToJson()</c> is null is asked of its column, as EF Core's
/// query asks it (#279, decided by the maintainer on 2026-12-21 to take in preview.7). The path
/// that ends at the document is a column to the resolver already (#208); the model's facts
/// refused it as a complex property of several columns. Held on the three providers, on the
/// configured model and on its snapshot.
/// </summary>
[TestClass]
public sealed class DocumentNullTestTests
{
    private static readonly ISchemaObject Declaration = new TestGuard.Trigger("Id");

    private static IEnumerable<object[]> Providers() => [[Provider.Npgsql], [Provider.SqlServer], [Provider.Sqlite]];

    private static ShelfContext Context(Provider provider)
        => new(new DbContextOptionsBuilder<ShelfContext>().UseProvider(provider).UseSchemaKit().Options);

    private static ModelFacts Facts(DbContext context)
        => new(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Shelf))!, mappings: null);

    /// <summary>The query's condition, without its alias and the parentheses a query puts around a column by itself.</summary>
    private static string Queried(ShelfContext context, Expression<Func<Shelf, bool>> condition)
    {
        var query = context.Set<Shelf>().Where(condition).Select(x => x.Id).ToQueryString();
        var where = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + "WHERE ".Length)..].Trim();
        where = Regex.Replace(where, @"(""s""|\bs|\[s\])\.", "");
        return Regex.Replace(where, @"\((""[^""]+""|\[[^\]]+\])\)", "$1");
    }

    private static readonly Expression<Func<Shelf, bool>>[] Conditions =
    [
        x => x.Extra != null,
        x => x.Extra == null,
        x => x.Card.HasValue,
        x => !x.Card.HasValue,
        x => x.Card != null,
        x => x.Card == null,
    ];

    [TestMethod, DynamicData(nameof(Providers))]
    public void A_null_test_on_a_document_is_the_condition_EF_Cores_query_writes(Provider provider)
    {
        using var context = Context(provider);
        var factory = context.GetService<SchemaResolverFactory>();
        var model = factory.Create(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Shelf))!, Declaration);
        var snapshot = factory.Create(Snapshots.Of(context).Model.FindEntityType(typeof(Shelf).FullName!)!, Declaration);

        foreach (var condition in Conditions)
        {
            var template = SqlTemplate.FromPlaceholders(LambdaTranslator.Predicate(condition, Shipped.Spelling, Facts(context)));
            var meant = Queried(context, condition);

            foreach (var (side, resolver) in new[] { ("model", model), ("snapshot", snapshot) })
            {
                var fragment = resolver.Template(template);
                Assert.AreEqual(meant, fragment.ToString(), $"{condition} on the {side}");

                // The document's column is read as any column is: in a template, and as a condition where the contributor puts it.
                var column = resolver.Dialect.Identifier(condition.Body.ToString().Contains("Extra") ? "Extra" : "Card");
                CollectionAssert.AreEqual(
                    new Dependency[] { new Dependency.Column(resolver.Table, column, ColumnRole.Condition) },
                    fragment.As(ColumnRole.Condition).Dependencies.ToList(), $"{condition} on the {side}");
            }
        }
    }

    /// <summary>
    /// An object or a collection inside a document is refused with the reason that is true of
    /// it. EF Core's query on PostgreSQL reads it as text, <c>(s."Extra" ->> 'Label') IS NOT NULL</c>
    /// (measured for #279), and the dialect writes a member that is JSON with <c>-></c>, under
    /// which one that holds JSON null is no SQL NULL. It was refused as several columns before.
    /// </summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void A_null_test_on_an_object_inside_a_document_is_refused_with_why(Provider provider)
    {
        using var context = Context(provider);

        foreach (var condition in new Expression<Func<Shelf, bool>>[] { x => x.Extra!.Label != null, x => x.Extra!.Labels == null, x => x.Main.Label != null })
        {
            var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => LambdaTranslator.Predicate(condition, Shipped.Spelling, Facts(context)), condition.ToString());
            StringAssert.Contains(refusal.Message, "inside the JSON document", condition.ToString());
            StringAssert.Contains(refusal.Message, "'->' against '->>'", condition.ToString());
        }
    }

    /// <summary>A document compared with anything but null stays refused, with the reason that is true of a document: it is one column, not several.</summary>
    [TestMethod, DynamicData(nameof(Providers))]
    public void A_document_compared_with_another_is_refused_as_a_document(Provider provider)
    {
        using var context = Context(provider);

        Expression<Func<Shelf, bool>> condition = x => x.Extra == x.Main;
        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => LambdaTranslator.Predicate(condition, Shipped.Spelling, Facts(context)));
        StringAssert.Contains(refusal.Message, "ends on a JSON document");
        Assert.IsFalse(refusal.Message.Contains("several columns", StringComparison.Ordinal), refusal.Message);
    }
}
