using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>A rewriter of another package's operation, written against the public contract: two statements for one index.</summary>
public sealed class ReplaysMarked : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Marked";

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation)
    {
        Assert.IsNotNull(operation.FindAnnotation(Mark), "A rewriter is asked for an operation that carries its annotation, and for no other.");
        var name = ((CreateIndexOperation)operation).Name;
        return [new SqlOperation { Sql = $"SELECT 'first of {name}'" }, new SqlOperation { Sql = $"SELECT 'second of {name}'" }];
    }
}

/// <summary>A second class for the same annotation.</summary>
public sealed class ReplaysMarkedToo : LegacyOperationRewriter
{
    public override IReadOnlyList<string> Annotations => [ReplaysMarked.Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'too'" }];
}

/// <summary>A rewriter of another annotation, which says which of the two it was.</summary>
public sealed class ReplaysOther : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Other";

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'other'" }];
}

/// <summary>A rewriter of one of the two annotations 5.x stamped on a temporal foreign key, which says which of the two it was.</summary>
public sealed class ReplaysTheDependentPeriod : LegacyOperationRewriter
{
    public const string Mark = "CustomTemporal:ForeignKeyDependentPeriod";

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'dependent period'" }];
}

/// <summary>A rewriter of the other one.</summary>
public sealed class ReplaysThePrincipalPeriod : LegacyOperationRewriter
{
    public const string Mark = "CustomTemporal:ForeignKeyPrincipalPeriod";

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'principal period'" }];
}

/// <summary>A name a test rewriter is given by its type, since a rewriter is registered by its type.</summary>
public interface IAnnotationName
{
    static abstract string Name { get; }
}

public sealed class TheDependentPeriod : IAnnotationName
{
    public static string Name => ReplaysTheDependentPeriod.Mark;
}

public sealed class ThePrincipalPeriod : IAnnotationName
{
    public static string Name => ReplaysThePrincipalPeriod.Mark;
}

/// <summary>
/// One rewriter for the two annotations 5.x stamped on a temporal foreign key (#311), which names
/// them in the order of its type arguments and writes what both hold. 5.x rendered the temporal
/// one only with both, so an operation with one of them is thrown.
/// </summary>
public sealed class ReplaysATemporalForeignKey<TFirst, TSecond> : LegacyOperationRewriter
    where TFirst : IAnnotationName
    where TSecond : IAnnotationName
{
    public override IReadOnlyList<string> Annotations => [TFirst.Name, TSecond.Name];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation)
    {
        if (operation[TheDependentPeriod.Name] is not string dependent || operation[ThePrincipalPeriod.Name] is not string principal)
            throw new NotSupportedException("5.x wrote a temporal foreign key for an operation with both periods alone.");

        return [new SqlOperation { Sql = $"SELECT 'FOREIGN KEY (PERIOD {dependent}) REFERENCES (PERIOD {principal})'" }];
    }
}

/// <summary>One package's rewriter, for the one annotation its type argument names.</summary>
public sealed class OnePackages<TName> : LegacyOperationRewriter
    where TName : IAnnotationName
{
    public override IReadOnlyList<string> Annotations => [TName.Name];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'one package'" }];
}

/// <summary>Another package's, which took another annotation of the same operation for its own.</summary>
public sealed class AnotherPackages<TName> : LegacyOperationRewriter
    where TName : IAnnotationName
{
    public override IReadOnlyList<string> Annotations => [TName.Name];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'another package'" }];
}

/// <summary>What a test rewriter answers for its annotations, by its type, as its name is.</summary>
public interface IAnnotationNames
{
    static abstract IReadOnlyList<string>? Names { get; }
}

public sealed class NoList : IAnnotationNames
{
    public static IReadOnlyList<string>? Names => null;
}

public sealed class AnEmptyList : IAnnotationNames
{
    public static IReadOnlyList<string>? Names => [];
}

public sealed class ANullName : IAnnotationNames
{
    public static IReadOnlyList<string>? Names => [ReplaysMarked.Mark, null!];
}

public sealed class AnEmptyName : IAnnotationNames
{
    public static IReadOnlyList<string>? Names => [ReplaysMarked.Mark, ""];
}

public sealed class MarkedOtherAndMarkedAgain : IAnnotationNames
{
    public static IReadOnlyList<string>? Names => [ReplaysMarked.Mark, ReplaysOther.Mark, ReplaysMarked.Mark];
}

/// <summary>A rewriter that answers whatever its type argument says for its annotations, and counts how often it was asked.</summary>
public sealed class Names<TNames> : LegacyOperationRewriter
    where TNames : IAnnotationNames
{
    public static int Asked { get; set; }

    public override IReadOnlyList<string> Annotations
    {
        get
        {
            Asked++;
            return TNames.Names!;
        }
    }

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => [new SqlOperation { Sql = "SELECT 'named'" }];
}

/// <summary>What a rewriter of two annotations must not do with the second, each in turn, by the value of the first.</summary>
public sealed class AnswersWronglyForTwo : LegacyOperationRewriter
{
    public const string First = "Earlier:Two:First";
    public const string Second = "Earlier:Two:Second";

    public override IReadOnlyList<string> Annotations => [First, Second];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => operation[First] switch
    {
        "stripped"            => [new SqlOperation { Sql = "SELECT 'extra'" }, Stripped(operation)],
        "stripped and thrown" => throw new NotSupportedException($"Nothing for {Stripped(operation).GetType().Name}."),
        "passed on"           => [Marked(new DropIndexOperation { Name = "IX" })],
        _                     => throw new ArgumentOutOfRangeException(nameof(operation)),
    };

    private static MigrationOperation Stripped(MigrationOperation operation)
    {
        operation.RemoveAnnotation(Second);
        return operation;
    }

    private static MigrationOperation Marked(MigrationOperation operation)
    {
        operation.AddAnnotation(Second, "passed on");
        return operation;
    }
}

/// <summary>What a rewriter must not answer, each in turn, by the value of the operation's annotation.</summary>
public sealed class AnswersWrongly : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Wrong";

    /// <summary>An annotation beside the rewriter's, which it does not name.</summary>
    public const string Beside = "Earlier:Wrong:Beside";

    /// <summary>One beside it that has no value.</summary>
    public const string Nothing = "Earlier:Wrong:Nothing";

    /// <summary>One the operation does not come with.</summary>
    public const string Added = "Earlier:Wrong:Added";

    /// <summary>What a rewriter must not do to the operation it was asked for, by what the test calls it.</summary>
    private static readonly Dictionary<string, Action<MigrationOperation>> Changes = new()
    {
        ["revalued"]           = o => o.SetAnnotation(Mark, "another value"),
        ["another revalued"]   = o => o.SetAnnotation(Beside, "another value"),
        ["revalued to null"]   = o => o.SetAnnotation(Beside, null),
        ["a null revalued"]    = o => o.SetAnnotation(Nothing, 1),
        ["another taken off"]  = o => o.RemoveAnnotation(Beside),
        ["one added"]          = o => o.AddAnnotation(Added, true),
        ["everything at once"] = o =>
        {
            o.AddAnnotation(Added, true);
            o.SetAnnotation(Nothing, 1);
            o.RemoveAnnotation(Beside);
        },
        ["renamed"]            = o => ((CreateIndexOperation)o).Name = "IX_Renamed",
    };

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) => operation[Mark] switch
    {
        "null"       => null!,
        "nothing"    => [],
        "a null"     => [new SqlOperation { Sql = "SELECT 1" }, null!],
        "itself"     => [operation],
        "another"    => [Marked(new DropIndexOperation { Name = "IX" })],
        "another behind a statement" => [new SqlOperation { Sql = "SELECT 1" }, Marked(new DropIndexOperation { Name = "IX" })],
        "stripped"   => [new SqlOperation { Sql = "SELECT 'extra'" }, Stripped(operation)],
        "stripped and thrown" => throw new NotSupportedException($"Nothing for {Stripped(operation).GetType().Name}."),
        string answer when Changes.TryGetValue(answer.Replace(" and thrown", ""), out var change) => Changed(operation, change, answer.EndsWith(" and thrown", StringComparison.Ordinal)),
        _            => throw new ArgumentOutOfRangeException(nameof(operation), operation[Mark], "No such answer."),
    };

    private static IReadOnlyList<MigrationOperation> Changed(MigrationOperation operation, Action<MigrationOperation> change, bool thrown)
    {
        change(operation);
        return thrown ? throw new NotSupportedException("Nothing for it.") : [new SqlOperation { Sql = "SELECT 'replayed'" }];
    }

    private static MigrationOperation Stripped(MigrationOperation operation)
    {
        operation.RemoveAnnotation(Mark);
        return operation;
    }

    private static MigrationOperation Marked(MigrationOperation operation)
    {
        operation.AddAnnotation(Mark, "itself");
        return operation;
    }
}

/// <summary>
/// A rewriter that answers with an index which carries the annotation of <see cref="ReplaysOther" />
/// (#453), by itself or behind a statement of its own, by the value of its annotation.
/// </summary>
public sealed class AnswersWithAnothersAnnotation : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Answers";

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation)
    {
        var index = new CreateIndexOperation { Table = "Thing", Name = "IX_Thing_Answer", Columns = ["Name"] };
        index.AddAnnotation(ReplaysOther.Mark, null);
        return operation[Mark] is "behind a statement" ? [new SqlOperation { Sql = "SELECT 'answer'" }, index] : [index];
    }
}

/// <summary>
/// A rewriter whose answer is a created table that holds a foreign key (#454), which carries the
/// annotation the value of the operation's says: the rewriter's own, another rewriter's, one of
/// 5.x's that nobody names, or none. It counts how often it was asked.
/// </summary>
public sealed class AnswersWithATable : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Table";

    public static int Asked { get; set; }

    public override IReadOnlyList<string> Annotations => [Mark];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation)
    {
        Asked++;
        var table = new CreateTableOperation { Name = "Answer" };
        table.Columns.Add(new AddColumnOperation { Table = "Answer", Name = "Id", ClrType = typeof(int), ColumnType = "integer" });
        table.Columns.Add(new AddColumnOperation { Table = "Answer", Name = "ThingId", ClrType = typeof(int), ColumnType = "integer" });
        table.PrimaryKey = new AddPrimaryKeyOperation { Table = "Answer", Name = "PK_Answer", Columns = ["Id"] };
        var foreignKey = new AddForeignKeyOperation
        {
            Table = "Answer", Name = "FK_Answer_Thing", Columns = ["ThingId"], PrincipalTable = "Thing", PrincipalColumns = ["Id"],
        };
        table.ForeignKeys.Add(foreignKey);

        switch (operation[Mark])
        {
            case "its own":   foreignKey.AddAnnotation(Mark, "inside"); break;
            case "another's": foreignKey.AddAnnotation(ReplaysOther.Mark, null); break;
            case "5.x's":     foreignKey.AddAnnotation("CustomTemporal:ForeignKeyDependentPeriod", "During"); break;
            case "plain":     break;
            default:          throw new ArgumentOutOfRangeException(nameof(operation), operation[Mark], "No such answer.");
        }

        return [new SqlOperation { Sql = "SELECT 'table'" }, table];
    }
}

/// <summary>A rewriter whose statement runs outside the migration's transaction.</summary>
public sealed class ReplaysOutside : LegacyOperationRewriter
{
    public const string Mark = "Earlier:Outside";
    public const string Beside = "Earlier:Outside:Beside";

    public override IReadOnlyList<string> Annotations => [Mark, Beside];

    protected override IReadOnlyList<MigrationOperation> Rewrite(MigrationOperation operation) =>
    [
        new SqlOperation { Sql = "SELECT 'inside'" },
        new SqlOperation { Sql = "SELECT 'outside'", SuppressTransaction = true },
    ];
}

/// <summary>
/// The contract a package replays an earlier package's operations through (#28): an operation that
/// carries a rewriter's annotation is replaced by the rewriter's answer, in its place, and nothing
/// else of the migration is touched. The same on every provider: which statement an operation
/// becomes is the package's, how the list is rewritten is the kernel's.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LegacyOperationRewriterTests
{
    private sealed class Plain(DbContextOptions<Plain> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    private static Plain Context(Provider provider, Action<IServiceCollection> rewriters)
    {
        var builder = new DbContextOptionsBuilder<Plain>().UseProvider(provider);
        ServicesExtension.Add(builder, rewriters.Method.Name, rewriters);
        return new Plain(builder.UseSchemaKit().Options);
    }

    private static void One(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysMarked>();

    private static void OneTwice(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysMarked>().AddLegacyOperationRewriter<ReplaysMarked>();

    private static void TwoForOneAnnotation(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysMarked>().AddLegacyOperationRewriter<ReplaysMarkedToo>();

    private static void Wrong(IServiceCollection services) => services.AddLegacyOperationRewriter<AnswersWrongly>();

    private static void DependentPeriod(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysTheDependentPeriod>();

    private static void PrincipalPeriod(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysThePrincipalPeriod>();

    private static void TemporalForeignKeys(IServiceCollection services)
        => services.AddLegacyOperationRewriter<ReplaysATemporalForeignKey<TheDependentPeriod, ThePrincipalPeriod>>();

    private static void TemporalForeignKeysNamedTheOtherWay(IServiceCollection services)
        => services.AddLegacyOperationRewriter<ReplaysATemporalForeignKey<ThePrincipalPeriod, TheDependentPeriod>>();

    private static void BothForThePrincipalPeriod(IServiceCollection services)
        => services.AddLegacyOperationRewriter<ReplaysATemporalForeignKey<TheDependentPeriod, ThePrincipalPeriod>>().AddLegacyOperationRewriter<ReplaysThePrincipalPeriod>();

    // Two packages that each took one annotation of a temporal foreign key for theirs: with the
    // one package's annotation the first by name and the second, each registered first and last.
    private static void OneForTheFirstByName(IServiceCollection services)
        => services.AddLegacyOperationRewriter<OnePackages<TheDependentPeriod>>().AddLegacyOperationRewriter<AnotherPackages<ThePrincipalPeriod>>();

    private static void OneForTheFirstByNameRegisteredLast(IServiceCollection services)
        => services.AddLegacyOperationRewriter<AnotherPackages<ThePrincipalPeriod>>().AddLegacyOperationRewriter<OnePackages<TheDependentPeriod>>();

    private static void OneForTheSecondByName(IServiceCollection services)
        => services.AddLegacyOperationRewriter<OnePackages<ThePrincipalPeriod>>().AddLegacyOperationRewriter<AnotherPackages<TheDependentPeriod>>();

    private static void OneForTheSecondByNameRegisteredLast(IServiceCollection services)
        => services.AddLegacyOperationRewriter<AnotherPackages<TheDependentPeriod>>().AddLegacyOperationRewriter<OnePackages<ThePrincipalPeriod>>();

    private static void Outside(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysOutside>();

    private static void MarkedAndOther(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysMarked>().AddLegacyOperationRewriter<ReplaysOther>();

    private static void OtherAndMarked(IServiceCollection services) => services.AddLegacyOperationRewriter<ReplaysOther>().AddLegacyOperationRewriter<ReplaysMarked>();

    private static void AnswersAndOther(IServiceCollection services)
        => services.AddLegacyOperationRewriter<AnswersWithAnothersAnnotation>().AddLegacyOperationRewriter<ReplaysOther>();

    private static void OtherAndAnswers(IServiceCollection services)
        => services.AddLegacyOperationRewriter<ReplaysOther>().AddLegacyOperationRewriter<AnswersWithAnothersAnnotation>();

    private static void AnswersAlone(IServiceCollection services) => services.AddLegacyOperationRewriter<AnswersWithAnothersAnnotation>();

    private static void Table(IServiceCollection services) => services.AddLegacyOperationRewriter<AnswersWithATable>();

    private static void TableAndOther(IServiceCollection services)
        => services.AddLegacyOperationRewriter<AnswersWithATable>().AddLegacyOperationRewriter<ReplaysOther>();

    private static void WrongForTwo(IServiceCollection services) => services.AddLegacyOperationRewriter<AnswersWronglyForTwo>();

    private static void NamesNoList(IServiceCollection services) => services.AddLegacyOperationRewriter<Names<NoList>>();

    private static void NamesAnEmptyList(IServiceCollection services) => services.AddLegacyOperationRewriter<Names<AnEmptyList>>();

    private static void NamesANullName(IServiceCollection services) => services.AddLegacyOperationRewriter<Names<ANullName>>();

    private static void NamesAnEmptyName(IServiceCollection services) => services.AddLegacyOperationRewriter<Names<AnEmptyName>>();

    private static void NamesMarkedOtherAndMarkedAgain(IServiceCollection services) => services.AddLegacyOperationRewriter<Names<MarkedOtherAndMarkedAgain>>();

    private static CreateIndexOperation Index(string annotation, object? value = null, string name = "IX_Thing_Name")
    {
        var index = new CreateIndexOperation { Table = "Thing", Name = name, Columns = ["Name"] };
        index.AddAnnotation(annotation, value);
        return index;
    }

    private static List<string> Sql(DbContext context, params MigrationOperation[] operations)
        => [.. context.GetService<IMigrationsSqlGenerator>().Generate(operations).Select(c => c.CommandText.Trim())];

    /// <summary>An operation's annotations as they stand, one with no value told from one that is not there.</summary>
    private static List<string> Annotations(MigrationOperation operation)
        => [.. operation.GetAnnotations().Select(a => $"{a.Name} = {a.Value ?? "no value"}")];

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_marked_operation_is_replaced_in_its_place(Provider provider)
    {
        using var context = Context(provider, One);

        var sql = Sql(context,
            new SqlOperation { Sql = "SELECT 'before'" },
            Index(ReplaysMarked.Mark),
            new SqlOperation { Sql = "SELECT 'between'" },
            Index(ReplaysMarked.Mark, name: "IX_Thing_Other"),
            new SqlOperation { Sql = "SELECT 'after'" });

        CollectionAssert.AreEqual(
            new[]
            {
                "SELECT 'before'", "SELECT 'first of IX_Thing_Name'", "SELECT 'second of IX_Thing_Name'", "SELECT 'between'",
                "SELECT 'first of IX_Thing_Other'", "SELECT 'second of IX_Thing_Other'", "SELECT 'after'",
            },
            sql);
    }

    /// <summary>The premise of the test above: without the rewriter the provider writes the index, annotation and all.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Without_the_rewriter_the_provider_writes_the_operation(Provider provider)
    {
        using var context = Context(provider, _ => { });

        StringAssert.StartsWith(Sql(context, Index(ReplaysMarked.Mark)).Single(), "CREATE INDEX");
    }

    [TestMethod]
    public void A_list_without_a_marked_operation_is_handed_on_as_it_came()
    {
        IReadOnlyList<MigrationOperation> operations = [new SqlOperation { Sql = "SELECT 1" }, Index("Another:Annotation")];

        Assert.AreSame(operations, new LegacyOperationRewriters([new ReplaysMarked()]).Rewrite(operations, model: null));
        Assert.AreSame(operations, new LegacyOperationRewriters([]).Rewrite(operations, model: null));
    }

    /// <summary>The migration's operations are compiled code that is generated from again and again.</summary>
    [TestMethod]
    public void The_operations_that_came_are_not_changed()
    {
        var marked = Index(ReplaysMarked.Mark);
        MigrationOperation[] operations = [new SqlOperation { Sql = "SELECT 1" }, marked];

        var rewritten = new LegacyOperationRewriters([new ReplaysMarked()]).Rewrite(operations, model: null);

        Assert.HasCount(3, rewritten);
        Assert.AreSame(operations[0], rewritten[0]);
        CollectionAssert.AreEqual(new MigrationOperation[] { operations[0], marked }, operations);
        Assert.IsNotNull(marked.FindAnnotation(ReplaysMarked.Mark));
    }

    [TestMethod]
    public void The_same_rewriter_added_twice_is_one()
    {
        using var context = Context(Provider.Npgsql, OneTwice);

        Assert.HasCount(2, Sql(context, Index(ReplaysMarked.Mark)));
    }

    /// <summary>
    /// Each of two would have a statement for the operation. Refused when a migration is generated,
    /// with or without such an operation in it: a rewriter says its annotation only once it is made.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_rewriters_for_one_annotation_are_refused(Provider provider)
    {
        using var context = Context(provider, TwoForOneAnnotation);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 1" }));

        StringAssert.Contains(refused.Message, "Two rewriters replay the annotation 'Earlier:Marked'");
        StringAssert.Contains(refused.Message, typeof(ReplaysMarked).FullName);
        StringAssert.Contains(refused.Message, typeof(ReplaysMarkedToo).FullName);
    }

    /// <summary>An operation stands for an object. Answered with nothing, the database does not get it, and nothing says so.</summary>
    [TestMethod, DataRow("null"), DataRow("nothing"), DataRow("a null")]
    public void An_answer_that_is_nothing_is_refused(string answer)
    {
        using var context = Context(Provider.Npgsql, Wrong);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, Index(AnswersWrongly.Mark, answer)));

        StringAssert.Contains(refused.Message, $"'{typeof(AnswersWrongly).FullName}'.Rewrite returned null, an empty list, or a list that holds a null");
    }

    /// <summary>
    /// Handed back with the annotation, by itself or on another operation, the provider would write
    /// it as if it were not there: wherever in the answer it stands, the first operation or behind one.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "itself"), DataRow(Provider.SqlServer, "itself"), DataRow(Provider.Sqlite, "itself")]
    [DataRow(Provider.Npgsql, "another"), DataRow(Provider.SqlServer, "another"), DataRow(Provider.Sqlite, "another")]
    [DataRow(Provider.Npgsql, "another behind a statement"), DataRow(Provider.SqlServer, "another behind a statement"), DataRow(Provider.Sqlite, "another behind a statement")]
    public void An_answer_that_still_carries_the_annotation_is_refused(Provider provider, string answer)
    {
        using var context = Context(provider, Wrong);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, Index(AnswersWrongly.Mark, answer)));

        StringAssert.Contains(refused.Message, "returned an operation that still carries the annotation 'Earlier:Wrong'");
    }

    /// <summary>
    /// The migration's operation is generated from again. A rewriter that took the annotation off
    /// it and handed it back beside a statement of its own was right once: generated a second time,
    /// the operation went to the provider alone and the statement was gone, without an error.
    /// </summary>
    [TestMethod]
    public void A_rewriter_that_takes_the_annotation_off_the_operation_is_refused()
    {
        using var context = Context(Provider.Npgsql, Wrong);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, Index(AnswersWrongly.Mark, "stripped")));

        StringAssert.Contains(refused.Message, $"'{typeof(AnswersWrongly).FullName}'.Rewrite took the annotation 'Earlier:Wrong' off the operation it was asked for");
    }

    /// <summary>
    /// The kernel knows nothing of these two annotations but that each has a rewriter, and that is
    /// enough (#311): the first the operation holds decided, which is the one whose name sorts
    /// first, and the other package's rewriter was passed over without a word. Refused with both
    /// named, the same whichever was registered first.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_operation_with_annotations_of_two_rewriters_is_refused_with_both_named(Provider provider)
    {
        var both = Index(ReplaysOther.Mark);
        both.AddAnnotation(ReplaysMarked.Mark, null);
        using var oneWay = Context(provider, MarkedAndOther);
        using var theOther = Context(provider, OtherAndMarked);

        var first = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(oneWay, both));
        var second = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(theOther, both));

        StringAssert.StartsWith(first.Message,
            $"Two rewriters replay CreateIndexOperation 'IX_Thing_Name' on table 'Thing': '{typeof(ReplaysMarked).FullName}' for its annotation " +
            $"'{ReplaysMarked.Mark}' and '{typeof(ReplaysOther).FullName}' for its annotation '{ReplaysOther.Mark}'.");
        Assert.AreEqual(first.Message, second.Message);
    }

    /// <summary>The premise of the test above and its control: with one of the two alone, the operation is that rewriter's.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_operation_with_one_rewriters_annotation_beside_two_rewriters_is_that_rewriters(Provider provider)
    {
        using var context = Context(provider, MarkedAndOther);

        CollectionAssert.AreEqual(new[] { "SELECT 'first of IX_Thing_Name'", "SELECT 'second of IX_Thing_Name'" }, Sql(context, Index(ReplaysMarked.Mark)));
        CollectionAssert.AreEqual(new[] { "SELECT 'other'" }, Sql(context, Index(ReplaysOther.Mark)));
    }

    /// <summary>What 5.0.1 scaffolded for a temporal foreign key: one operation, two annotations.</summary>
    private static AddForeignKeyOperation TemporalForeignKey()
    {
        var foreignKey = new AddForeignKeyOperation
        {
            Table = "Price", Name = "FK_Price_Tariff", Columns = ["ProductId", "During"], PrincipalTable = "Tariff", PrincipalColumns = ["ProductId", "Valid"],
        };
        foreignKey.AddAnnotation(ReplaysTheDependentPeriod.Mark, "During");
        foreignKey.AddAnnotation(ReplaysThePrincipalPeriod.Mark, "Valid");
        return foreignKey;
    }

    /// <summary>
    /// The issue's lines (#288). The operation is replaced, and with it goes a second annotation of
    /// 5.x that nothing replays: the guard for such an annotation reads the list the rewriters
    /// hand back and never met it. The object the annotation stood for was not written, and
    /// nothing said so.
    /// </summary>
    [TestMethod]
    [DataRow("CustomTemporal:WithoutOverlaps"), DataRow("CustomTemporal:ForeignKeyDependentPeriod"), DataRow("CustomTemporal:ForeignKeyPrincipalPeriod")]
    [DataRow("CustomIndex:IndexParts"), DataRow("CustomIndex:AfterTableRebuild")]
    public void A_second_annotation_of_5x_that_nothing_replays_is_refused_before_the_operation_is_replaced(string unreplayed)
    {
        var index = Index(unreplayed, true);

        // The premise: by itself the annotation is refused, and with a second one, of a rewriter, it still has to be.
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => LegacyFormats.RequireRewritten([index])).Message, $"with the annotation '{unreplayed}'");
        index.AddAnnotation(ReplaysMarked.Mark, null);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => new LegacyOperationRewriters([new ReplaysMarked()]).Rewrite([index], model: null));

        StringAssert.Contains(refused.Message, $"The migration holds CreateIndexOperation 'IX_Thing_Name' on table 'Thing' with the annotation '{unreplayed}' of EFCore.ComplexIndexes 5.x.");
        StringAssert.Contains(refused.Message, $"'{typeof(ReplaysMarked).FullName}' replays the operation for its annotation '{ReplaysMarked.Mark}'");
    }

    /// <summary>
    /// The same through the generator, on the operation of 5.x that has two annotations: a
    /// rewriter for one of them has not replayed the other, whichever of the two the operation
    /// holds first.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    public void A_rewriter_for_one_annotation_of_a_temporal_foreign_key_has_not_replayed_the_other(Provider provider, bool theFirst)
    {
        using var context = Context(provider, theFirst ? DependentPeriod : PrincipalPeriod);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 'before'" }, TemporalForeignKey()));

        StringAssert.Contains(refused.Message,
            $"AddForeignKeyOperation 'FK_Price_Tariff' on table 'Price' with the annotation '{(theFirst ? ReplaysThePrincipalPeriod.Mark : ReplaysTheDependentPeriod.Mark)}'");
        StringAssert.Contains(refused.Message, "a temporal foreign key (PERIOD)");
    }

    /// <summary>
    /// The operation of 5.x that has two annotations has one rewriter, which names both (#311):
    /// it is asked, handed the operation with both, and nothing is refused beside it. The same
    /// whichever of the two it names first.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    public void One_rewriter_that_names_both_annotations_of_a_temporal_foreign_key_replays_it(Provider provider, bool theDependentFirst)
    {
        using var context = Context(provider, theDependentFirst ? TemporalForeignKeys : TemporalForeignKeysNamedTheOtherWay);
        var foreignKey = TemporalForeignKey();

        var sql = Sql(context, new SqlOperation { Sql = "SELECT 'before'" }, foreignKey, new SqlOperation { Sql = "SELECT 'after'" });

        CollectionAssert.AreEqual(new[] { "SELECT 'before'", "SELECT 'FOREIGN KEY (PERIOD During) REFERENCES (PERIOD Valid)'", "SELECT 'after'" }, sql);
        Assert.AreEqual("During", foreignKey[TheDependentPeriod.Name]);
        Assert.AreEqual("Valid", foreignKey[ThePrincipalPeriod.Name]);
    }

    /// <summary>
    /// Two packages that each took one of the two annotations for theirs (#311). The first the
    /// operation holds decided, so which package wrote the database was how two names sort, and
    /// the other was passed over on every such operation without a word. The rows have the one
    /// package's annotation the first by name and the second, each registered first and last:
    /// before, the one package answered in the first two rows and the other in the last two.
    /// Refused in all four, with both named, in the same words whichever was registered first.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true, true), DataRow(Provider.SqlServer, true, true), DataRow(Provider.Sqlite, true, true)]
    [DataRow(Provider.Npgsql, true, false), DataRow(Provider.SqlServer, true, false), DataRow(Provider.Sqlite, true, false)]
    [DataRow(Provider.Npgsql, false, true), DataRow(Provider.SqlServer, false, true), DataRow(Provider.Sqlite, false, true)]
    [DataRow(Provider.Npgsql, false, false), DataRow(Provider.SqlServer, false, false), DataRow(Provider.Sqlite, false, false)]
    public void Two_rewriters_that_each_name_one_annotation_of_a_temporal_foreign_key_are_refused_with_both_named(
        Provider provider, bool oneNamesTheFirst, bool oneIsRegisteredFirst)
    {
        using var context = Context(provider, (oneNamesTheFirst, oneIsRegisteredFirst) switch
        {
            (true, true)   => OneForTheFirstByName,
            (true, false)  => OneForTheFirstByNameRegisteredLast,
            (false, true)  => OneForTheSecondByName,
            (false, false) => OneForTheSecondByNameRegisteredLast,
        });
        var (forTheDependent, forThePrincipal) = oneNamesTheFirst
            ? (typeof(OnePackages<TheDependentPeriod>), typeof(AnotherPackages<ThePrincipalPeriod>))
            : (typeof(AnotherPackages<TheDependentPeriod>), typeof(OnePackages<ThePrincipalPeriod>));

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 'before'" }, TemporalForeignKey()));

        StringAssert.StartsWith(refused.Message,
            $"Two rewriters replay AddForeignKeyOperation 'FK_Price_Tariff' on table 'Price': '{forTheDependent.FullName}' for its annotation " +
            $"'{TheDependentPeriod.Name}' and '{forThePrincipal.FullName}' for its annotation '{ThePrincipalPeriod.Name}'.");
    }

    /// <summary>The control of the test above: an operation with one of the two annotations is its package's, whatever else is registered.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void With_two_rewriters_registered_an_operation_with_one_annotation_is_its_rewriters(Provider provider)
    {
        using var context = Context(provider, OneForTheSecondByName);
        var foreignKey = new AddForeignKeyOperation { Table = "Price", Name = "FK_Price_Tariff", Columns = ["ProductId"], PrincipalTable = "Tariff", PrincipalColumns = ["ProductId"] };
        foreignKey.AddAnnotation(TheDependentPeriod.Name, "During");

        CollectionAssert.AreEqual(new[] { "SELECT 'another package'" }, Sql(context, foreignKey));
    }

    /// <summary>
    /// A rewriter that names two annotations is asked for an operation with one of them: which of
    /// them make the object 5.x wrote is the rewriter's to say, and this one throws. Passed on,
    /// the operation would be the provider's plain foreign key.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    public void A_rewriter_that_names_two_annotations_is_asked_for_an_operation_with_one_of_them(Provider provider, bool theDependent)
    {
        using var context = Context(provider, TemporalForeignKeys);
        var foreignKey = new AddForeignKeyOperation { Table = "Price", Name = "FK_Price_Tariff", Columns = ["ProductId"], PrincipalTable = "Tariff", PrincipalColumns = ["ProductId"] };
        foreignKey.AddAnnotation(theDependent ? TheDependentPeriod.Name : ThePrincipalPeriod.Name, "During");

        var refused = Assert.ThrowsExactly<NotSupportedException>(() => Sql(context, foreignKey));

        StringAssert.Contains(refused.Message, "with both periods alone");
    }

    /// <summary>
    /// A rewriter that names two annotations of 5.x has not named a third (#288, #311): the
    /// operation is refused before it is replaced, with what the rewriter does replay it for.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_of_5x_beside_the_two_a_rewriter_names_is_refused_before_the_operation_is_replaced(Provider provider)
    {
        using var context = Context(provider, TemporalForeignKeysNamedTheOtherWay);
        var foreignKey = TemporalForeignKey();
        foreignKey.AddAnnotation("CustomTemporal:WithoutOverlaps", "During");

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, foreignKey));

        StringAssert.Contains(refused.Message, "AddForeignKeyOperation 'FK_Price_Tariff' on table 'Price' with the annotation 'CustomTemporal:WithoutOverlaps' of EFCore.ComplexIndexes 5.x.");
        StringAssert.Contains(refused.Message,
            $"replays the operation for its annotations '{ThePrincipalPeriod.Name}' and '{TheDependentPeriod.Name}' and does not name 'CustomTemporal:WithoutOverlaps'");
    }

    /// <summary>
    /// One annotation has one rewriter, also where one of the two names more than that one. Refused
    /// when a migration is generated, with or without such an operation in it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Two_rewriters_that_name_one_annotation_among_others_are_refused(Provider provider)
    {
        using var context = Context(provider, BothForThePrincipalPeriod);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 1" }));

        StringAssert.Contains(refused.Message, $"Two rewriters replay the annotation '{ThePrincipalPeriod.Name}'");
        StringAssert.Contains(refused.Message, typeof(ReplaysATemporalForeignKey<TheDependentPeriod, ThePrincipalPeriod>).FullName);
        StringAssert.Contains(refused.Message, typeof(ReplaysThePrincipalPeriod).FullName);
    }

    /// <summary>
    /// A rewriter that names nothing is asked for nothing: a registration that replays no operation
    /// and says so nowhere. Refused when a migration is generated, whatever the migration holds.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "null"), DataRow(Provider.SqlServer, "null"), DataRow(Provider.Sqlite, "null")]
    [DataRow(Provider.Npgsql, "empty"), DataRow(Provider.SqlServer, "empty"), DataRow(Provider.Sqlite, "empty")]
    [DataRow(Provider.Npgsql, "a null name"), DataRow(Provider.SqlServer, "a null name"), DataRow(Provider.Sqlite, "a null name")]
    [DataRow(Provider.Npgsql, "an empty name"), DataRow(Provider.SqlServer, "an empty name"), DataRow(Provider.Sqlite, "an empty name")]
    public void A_rewriter_that_names_no_annotation_is_refused(Provider provider, string names)
    {
        var (registration, rewriter) = names switch
        {
            "null"        => ((Action<IServiceCollection>)NamesNoList, typeof(Names<NoList>)),
            "empty"       => (NamesAnEmptyList, typeof(Names<AnEmptyList>)),
            "a null name" => (NamesANullName, typeof(Names<ANullName>)),
            _             => (NamesAnEmptyName, typeof(Names<AnEmptyName>)),
        };
        using var context = Context(provider, registration);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 1" }));

        StringAssert.StartsWith(refused.Message, $"'{rewriter.FullName}'.Annotations is null or empty, or holds a name that is");
    }

    /// <summary>What a rewriter names is asked once and holds: a name said twice is one, and nothing is asked again for each operation.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_rewriters_annotations_are_asked_once(Provider provider)
    {
        Names<MarkedOtherAndMarkedAgain>.Asked = 0;
        using var context = Context(provider, NamesMarkedOtherAndMarkedAgain);
        var both = Index(ReplaysMarked.Mark);
        both.AddAnnotation(ReplaysOther.Mark, null);

        var sql = Sql(context, Index(ReplaysMarked.Mark), Index(ReplaysOther.Mark), both, Index("Another:Annotation"));
        Sql(context, both);

        Assert.HasCount(4, sql);
        CollectionAssert.AreEqual(new[] { "SELECT 'named'", "SELECT 'named'", "SELECT 'named'" }, sql[..3]);
        StringAssert.StartsWith(sql[3], "CREATE INDEX");
        Assert.AreEqual(1, Names<MarkedOtherAndMarkedAgain>.Asked);
    }

    /// <summary>
    /// What the base class holds for a rewriter's annotation it holds for each one the rewriter
    /// names (#311), since each alone has the operation replayed: the second taken off the
    /// operation is refused and put back, also when the rewriter threw, twice in a row.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "stripped"), DataRow(Provider.SqlServer, "stripped"), DataRow(Provider.Sqlite, "stripped")]
    [DataRow(Provider.Npgsql, "stripped and thrown"), DataRow(Provider.SqlServer, "stripped and thrown"), DataRow(Provider.Sqlite, "stripped and thrown")]
    public void A_rewriter_that_takes_its_second_annotation_off_the_operation_is_refused_and_the_annotation_is_put_back(Provider provider, string answer)
    {
        using var context = Context(provider, WrongForTwo);
        var index = Index(AnswersWronglyForTwo.First, answer);
        index.AddAnnotation(AnswersWronglyForTwo.Second, "as it came");

        var first = Assert.Throws<Exception>(() => Sql(context, index));
        var second = Assert.Throws<Exception>(() => Sql(context, index));

        Assert.AreEqual("as it came", index[AnswersWronglyForTwo.Second], "The operation holds its annotation, with the value it came with.");
        Assert.AreEqual(answer, index[AnswersWronglyForTwo.First]);
        Assert.AreEqual(first.Message, second.Message);
        if (answer == "stripped")
            StringAssert.Contains(second.Message, $"'{typeof(AnswersWronglyForTwo).FullName}'.Rewrite took the annotation '{AnswersWronglyForTwo.Second}' off the operation it was asked for");
        else
            Assert.IsInstanceOfType<NotSupportedException>(second);
    }

    /// <summary>
    /// And an answer that carries the second is an operation passed on, also where the operation
    /// that came carried the first alone: the rewriter says of both that only the earlier
    /// package's generator read them.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    public void An_answer_that_carries_another_annotation_the_rewriter_names_is_refused(Provider provider, bool theOperationCarriesIt)
    {
        using var context = Context(provider, WrongForTwo);
        var index = Index(AnswersWronglyForTwo.First, "passed on");
        if (theOperationCarriesIt) index.AddAnnotation(AnswersWronglyForTwo.Second, null);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, index));

        StringAssert.Contains(refused.Message, $"returned an operation that still carries the annotation '{AnswersWronglyForTwo.Second}'");
    }

    /// <summary>
    /// The issue's probe (#453): a rewriter answers with an index that carries the annotation of a
    /// second registered rewriter. The answer was generated as it was, the provider wrote a plain
    /// <c>CREATE INDEX</c> and the second rewriter was never asked: the object its annotation stands
    /// for was not built, in a migration that applied. Refused with both rewriters named, wherever
    /// in the answer the index stands and whichever was registered first. Not handed to the
    /// rewriters again either, which would be an order of rewriters nobody declared.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "alone", true), DataRow(Provider.SqlServer, "alone", true), DataRow(Provider.Sqlite, "alone", true)]
    [DataRow(Provider.Npgsql, "behind a statement", true), DataRow(Provider.SqlServer, "behind a statement", true), DataRow(Provider.Sqlite, "behind a statement", true)]
    [DataRow(Provider.Npgsql, "alone", false), DataRow(Provider.SqlServer, "alone", false), DataRow(Provider.Sqlite, "alone", false)]
    public void An_answer_that_carries_an_annotation_another_rewriter_names_is_refused_with_both_named(Provider provider, string answer, bool answeringFirst)
    {
        using var context = Context(provider, answeringFirst ? AnswersAndOther : OtherAndAnswers);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 'before'" }, Index(AnswersWithAnothersAnnotation.Mark, answer)));

        StringAssert.StartsWith(refused.Message,
            $"'{typeof(AnswersWithAnothersAnnotation).FullName}'.Rewrite answered CreateIndexOperation 'IX_Thing_Name' on table 'Thing' with " +
            $"CreateIndexOperation 'IX_Thing_Answer' on table 'Thing', which carries the annotation '{ReplaysOther.Mark}' that '{typeof(ReplaysOther).FullName}' replays.");
    }

    /// <summary>
    /// The premise of the test above and its control. With no rewriter for it the annotation on
    /// the answer is nobody's, as on any operation, and the provider writes the index; and the
    /// second rewriter answers for an operation of the migration that carries its annotation.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Without_a_rewriter_for_it_the_annotation_on_an_answer_is_nobodys_and_with_one_the_migrations_own_is_replayed(Provider provider)
    {
        using var alone = Context(provider, AnswersAlone);
        using var both = Context(provider, AnswersAndOther);

        var sql = Sql(alone, Index(AnswersWithAnothersAnnotation.Mark, "behind a statement"));

        Assert.HasCount(2, sql);
        Assert.AreEqual("SELECT 'answer'", sql[0]);
        StringAssert.StartsWith(sql[1], "CREATE INDEX");
        CollectionAssert.AreEqual(new[] { "SELECT 'other'" }, Sql(both, Index(ReplaysOther.Mark)));
    }

    /// <summary>An annotation of 5.x by itself, with its rewriter, is replayed as any other: nothing beside it, nothing to refuse.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_of_5x_alone_is_replayed_by_its_rewriter(Provider provider)
    {
        using var context = Context(provider, DependentPeriod);
        var foreignKey = new AddForeignKeyOperation { Table = "Price", Name = "FK_Price_Tariff", Columns = ["ProductId"], PrincipalTable = "Tariff", PrincipalColumns = ["ProductId"] };
        foreignKey.AddAnnotation(ReplaysTheDependentPeriod.Mark, "During");

        CollectionAssert.AreEqual(new[] { "SELECT 'dependent period'" }, Sql(context, foreignKey));
    }

    /// <summary>
    /// The refusal alone left the operation without its annotation: generated a second time in the
    /// same process, as a migrator that is asked again does, it was the provider's to write, and
    /// the refusal was not repeated (#288). The annotation is put back as it came, also where the
    /// rewriter threw something of its own after taking it off.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "stripped"), DataRow(Provider.SqlServer, "stripped"), DataRow(Provider.Sqlite, "stripped")]
    [DataRow(Provider.Npgsql, "stripped and thrown"), DataRow(Provider.SqlServer, "stripped and thrown"), DataRow(Provider.Sqlite, "stripped and thrown")]
    public void An_operation_whose_annotation_a_rewriter_took_off_is_refused_the_second_time_too(Provider provider, string answer)
    {
        using var context = Context(provider, Wrong);
        var index = Index(AnswersWrongly.Mark, answer);

        var first = Assert.Throws<Exception>(() => Sql(context, index));
        var second = Assert.Throws<Exception>(() => Sql(context, index));

        Assert.AreEqual(answer, index[AnswersWrongly.Mark], "The operation holds its annotation, with the value it came with.");
        Assert.AreEqual(first.Message, second.Message);
        Assert.AreEqual(answer == "stripped" ? typeof(InvalidOperationException) : typeof(NotSupportedException), second.GetType());
    }

    public static IEnumerable<object[]> ChangesToTheOperation =>
        from provider in new[] { Provider.Npgsql, Provider.SqlServer, Provider.Sqlite }
        from change in new[]
        {
            ("revalued", $"gave the annotation '{AnswersWrongly.Mark}' another value on"),
            ("another revalued", $"gave the annotation '{AnswersWrongly.Beside}' another value on"),
            ("revalued to null", $"gave the annotation '{AnswersWrongly.Beside}' another value on"),
            ("a null revalued", $"gave the annotation '{AnswersWrongly.Nothing}' another value on"),
            ("another taken off", $"took the annotation '{AnswersWrongly.Beside}' off"),
            ("one added", $"put the annotation '{AnswersWrongly.Added}' on"),
            ("everything at once", $"took the annotation '{AnswersWrongly.Beside}' off"),
        }
        from thrown in new[] { false, true }
        select new object[] { provider, change.Item1, change.Item2, thrown };

    /// <summary>
    /// What holds for the rewriter's own annotation taken off holds for every annotation of the
    /// operation (#311, from the review of its pull request): one that got another value, one of
    /// another package's taken off, and one that was added leave the migration's operation another
    /// one, and the next <c>Generate</c> of the same compiled migration reads it so. Each is
    /// refused, and the annotations are as they came, with their values and the one without a
    /// value, also when the rewriter threw something of its own, twice in a row.
    /// </summary>
    [TestMethod, DynamicData(nameof(ChangesToTheOperation))]
    public void A_rewriter_that_changes_an_annotation_of_the_operation_is_refused_and_the_annotations_are_put_back(
        Provider provider, string change, string says, bool thrown)
    {
        using var context = Context(provider, Wrong);
        var index = Index(AnswersWrongly.Mark, thrown ? $"{change} and thrown" : change);
        index.AddAnnotation(AnswersWrongly.Beside, "as it came");
        index.AddAnnotation(AnswersWrongly.Nothing, null);
        var came = Annotations(index);

        var first = Assert.Throws<Exception>(() => Sql(context, index));
        CollectionAssert.AreEqual(came, Annotations(index), "After the first time.");
        var second = Assert.Throws<Exception>(() => Sql(context, index));

        CollectionAssert.AreEqual(came, Annotations(index));
        Assert.AreEqual(first.Message, second.Message);
        if (thrown)
            Assert.AreEqual("Nothing for it.", Assert.IsInstanceOfType<NotSupportedException>(second).Message);
        else
            StringAssert.StartsWith(Assert.IsInstanceOfType<InvalidOperationException>(second).Message,
                $"'{typeof(AnswersWrongly).FullName}'.Rewrite {says} the operation it was asked for.");
    }

    /// <summary>
    /// A record of what the base class does not hold: anything of the operation that is no
    /// annotation. No rule says of an operation's type what it is made of, so a name a rewriter
    /// set stays set, and the next time the operation is generated the rewriter is handed it so.
    /// The test fails when the base class holds it, and the sentence in the class's remarks goes then.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_property_of_the_operation_a_rewriter_changes_is_not_put_back(Provider provider)
    {
        using var context = Context(provider, Wrong);
        var index = Index(AnswersWrongly.Mark, "renamed");

        CollectionAssert.AreEqual(new[] { "SELECT 'replayed'" }, Sql(context, index));

        Assert.AreEqual("IX_Renamed", index.Name);
    }

    /// <summary>
    /// A replayed statement that runs outside a transaction says what it is for, as SchemaKit's own
    /// does (#155), and one inside says nothing.
    /// </summary>
    [TestMethod]
    public void A_statement_outside_a_transaction_is_stamped_with_the_operation_it_replays()
    {
        var rewritten = new LegacyOperationRewriters([new ReplaysOutside()]).Rewrite([Index(ReplaysOutside.Mark)], model: null);

        Assert.IsNull(rewritten[0].FindAnnotation(StatementStamp.Annotation));
        Assert.AreEqual(
            "CreateIndexOperation 'IX_Thing_Name' on table 'Thing', which the migration holds with the annotation 'Earlier:Outside' of an earlier package",
            rewritten[1].FindAnnotation(StatementStamp.Annotation)?.Value);
    }

    /// <summary>The stamp names what the operation carries of the rewriter's annotations, in the order the rewriter names them.</summary>
    [TestMethod]
    public void A_statement_outside_a_transaction_is_stamped_with_each_annotation_the_operation_carries()
    {
        var both = Index(ReplaysOutside.Beside);
        both.AddAnnotation(ReplaysOutside.Mark, null);

        var rewritten = new LegacyOperationRewriters([new ReplaysOutside()]).Rewrite([both, Index(ReplaysOutside.Beside)], model: null);

        Assert.AreEqual(
            "CreateIndexOperation 'IX_Thing_Name' on table 'Thing', which the migration holds with the annotations 'Earlier:Outside' and 'Earlier:Outside:Beside' of an earlier package",
            rewritten[1].FindAnnotation(StatementStamp.Annotation)?.Value);
        Assert.AreEqual(
            "CreateIndexOperation 'IX_Thing_Name' on table 'Thing', which the migration holds with the annotation 'Earlier:Outside:Beside' of an earlier package",
            rewritten[3].FindAnnotation(StatementStamp.Annotation)?.Value);
    }

    /// <summary>The same where the statement is refused: the message names each annotation the operation carries.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_replayed_statement_that_is_refused_names_each_annotation_the_operation_carries(Provider provider)
    {
        using var context = Context(provider, Outside);
        var both = Index(ReplaysOutside.Beside);
        both.AddAnnotation(ReplaysOutside.Mark, null);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsSqlGenerator>()
            .Generate([both], model: null, MigrationsSqlGenerationOptions.Idempotent | MigrationsSqlGenerationOptions.Script));

        StringAssert.Contains(refused.Message,
            "The statement for CreateIndexOperation 'IX_Thing_Name' on table 'Thing', which the migration holds with the annotations 'Earlier:Outside' and 'Earlier:Outside:Beside'");
    }

    /// <summary>
    /// So that it is refused where the way the migration is applied does not carry it. The kernel's
    /// own dialect, which is every provider's here, says that of an idempotent script (#214).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_replayed_statement_outside_a_transaction_is_refused_where_nothing_carries_it(Provider provider)
    {
        using var context = Context(provider, Outside);
        var generator = context.GetService<IMigrationsSqlGenerator>();

        Assert.HasCount(2, generator.Generate([Index(ReplaysOutside.Mark)]));
        var refused = Assert.ThrowsExactly<InvalidOperationException>(()
            => generator.Generate([Index(ReplaysOutside.Mark)], model: null, MigrationsSqlGenerationOptions.Idempotent | MigrationsSqlGenerationOptions.Script));

        StringAssert.Contains(refused.Message, "The statement for CreateIndexOperation 'IX_Thing_Name' on table 'Thing', which the migration holds with the annotation 'Earlier:Outside'");
        StringAssert.Contains(refused.Message, "SELECT 'outside'");
    }

    // ---- an operation inside another (#454) ------------------------------------------------------------------

    /// <summary>A created table that holds a foreign key, as EF Core's differ writes one.</summary>
    private static CreateTableOperation Price(string? tableAnnotation = null, string? foreignKeyAnnotation = null, object? value = null)
    {
        var table = new CreateTableOperation { Name = "Price" };
        table.Columns.Add(new AddColumnOperation { Table = "Price", Name = "Id", ClrType = typeof(int), ColumnType = "integer" });
        table.Columns.Add(new AddColumnOperation { Table = "Price", Name = "ThingId", ClrType = typeof(int), ColumnType = "integer" });
        table.PrimaryKey = new AddPrimaryKeyOperation { Table = "Price", Name = "PK_Price", Columns = ["Id"] };
        var foreignKey = new AddForeignKeyOperation { Table = "Price", Name = "FK_Price_Thing", Columns = ["ThingId"], PrincipalTable = "Thing", PrincipalColumns = ["Id"] };
        table.ForeignKeys.Add(foreignKey);
        if (tableAnnotation is not null) table.AddAnnotation(tableAnnotation, value);
        if (foreignKeyAnnotation is not null) foreignKey.AddAnnotation(foreignKeyAnnotation, value);
        return table;
    }

    private const string PriceForeignKey = "AddForeignKeyOperation 'FK_Price_Thing' on table 'Price' inside CreateTableOperation on table 'Price'";

    /// <summary>
    /// A rewriter replaces an operation of the migration's list, and is not asked for one inside
    /// another: a foreign key inside a created table has no place for several operations. So one
    /// that carries an annotation a registered rewriter names is refused, with the rewriter and the
    /// place named, also when the rewriter is the one that replays the table, and the rewriter is
    /// not asked. Passed on, it was written inside <c>CREATE TABLE</c> as a plain foreign key.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "marked"), DataRow(Provider.SqlServer, "marked"), DataRow(Provider.Sqlite, "marked")]
    [DataRow(Provider.Npgsql, "temporal"), DataRow(Provider.SqlServer, "temporal"), DataRow(Provider.Sqlite, "temporal")]
    [DataRow(Provider.Npgsql, "the table's own"), DataRow(Provider.SqlServer, "the table's own"), DataRow(Provider.Sqlite, "the table's own")]
    public void An_operation_inside_another_with_a_rewriters_annotation_is_refused_and_the_rewriter_is_not_asked(Provider provider, string which)
    {
        var (registered, rewriter, annotation, table) = which switch
        {
            "marked"   => ((Action<IServiceCollection>)One, typeof(ReplaysMarked), ReplaysMarked.Mark, Price(foreignKeyAnnotation: ReplaysMarked.Mark)),
            "temporal" => (DependentPeriod, typeof(ReplaysTheDependentPeriod), ReplaysTheDependentPeriod.Mark, Price(foreignKeyAnnotation: ReplaysTheDependentPeriod.Mark, value: "During")),
            _          => (Table, typeof(AnswersWithATable), AnswersWithATable.Mark, Price(AnswersWithATable.Mark, AnswersWithATable.Mark, "plain")),
        };
        using var context = Context(provider, registered);
        AnswersWithATable.Asked = 0;

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, new SqlOperation { Sql = "SELECT 'before'" }, table));

        StringAssert.StartsWith(refused.Message,
            $"The migration holds {PriceForeignKey} with the annotation '{annotation}', which '{rewriter.FullName}' replays.");
        StringAssert.EndsWith(refused.Message, "after CreateTableOperation on table 'Price'.");
        Assert.AreEqual(0, AnswersWithATable.Asked);
    }

    /// <summary>The premise of the test above: without a rewriter the provider writes the foreign key inside the table, annotation and all.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void Without_the_rewriter_the_provider_writes_the_foreign_key_inside_the_table(Provider provider)
    {
        using var context = Context(provider, _ => { });

        var sql = Sql(context, Price(foreignKeyAnnotation: ReplaysMarked.Mark)).Single();

        StringAssert.StartsWith(sql, "CREATE TABLE");
        StringAssert.Contains(sql, "FOREIGN KEY");
    }

    /// <summary>
    /// The control: with rewriters registered, a created table whose operations carry none of
    /// their annotations is written as the provider writes it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_table_whose_operations_carry_no_rewriters_annotation_is_generated_as_before(Provider provider)
    {
        using var context = Context(provider, MarkedAndOther);
        using var without = Context(provider, _ => { });

        CollectionAssert.AreEqual(Sql(without, Price(foreignKeyAnnotation: "Another:Annotation")), Sql(context, Price(foreignKeyAnnotation: "Another:Annotation")));
    }

    /// <summary>
    /// A rewriter is asked for the table and not for the foreign key inside it, so an annotation of
    /// 5.x there, which nobody names, is refused before the table is replaced: replaced, the table
    /// would take it along, and the guard after the rewriters would never meet it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_of_5x_inside_an_operation_a_rewriter_replaces_is_refused_before_it_is_replaced(Provider provider)
    {
        using var context = Context(provider, Table);
        AnswersWithATable.Asked = 0;
        var table = Price(AnswersWithATable.Mark, "CustomTemporal:ForeignKeyPrincipalPeriod", "plain");

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, table));

        StringAssert.StartsWith(refused.Message,
            $"The migration holds {PriceForeignKey} with the annotation 'CustomTemporal:ForeignKeyPrincipalPeriod' of EFCore.ComplexIndexes 5.x.");
        StringAssert.Contains(refused.Message,
            $"'{typeof(AnswersWithATable).FullName}' replays CreateTableOperation on table 'Price' for its annotation '{AnswersWithATable.Mark}', " +
            "and is not asked for an operation inside it");
        Assert.AreEqual(0, AnswersWithATable.Asked);
    }

    /// <summary>The control: the same table without the annotation inside it is replaced by the answer.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_answer_that_holds_operations_without_such_annotations_is_generated(Provider provider)
    {
        using var context = Context(provider, Table);

        var sql = Sql(context, Price(AnswersWithATable.Mark, value: "plain"));

        Assert.HasCount(2, sql);
        Assert.AreEqual("SELECT 'table'", sql[0]);
        StringAssert.StartsWith(sql[1], "CREATE TABLE");
        StringAssert.Contains(sql[1], "FOREIGN KEY");
    }

    /// <summary>
    /// What a rewriter answers is held to its own annotations, to another rewriter's and to 5.x's
    /// list down to the operations it holds, each by the check that holds the answer's own
    /// operations: the base class, the rewriters' refusal of #453 and the guard after them.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, "its own"), DataRow(Provider.SqlServer, "its own"), DataRow(Provider.Sqlite, "its own")]
    [DataRow(Provider.Npgsql, "another's"), DataRow(Provider.SqlServer, "another's"), DataRow(Provider.Sqlite, "another's")]
    [DataRow(Provider.Npgsql, "5.x's"), DataRow(Provider.SqlServer, "5.x's"), DataRow(Provider.Sqlite, "5.x's")]
    public void An_answer_that_holds_an_operation_with_such_an_annotation_is_refused(Provider provider, string answer)
    {
        using var context = Context(provider, TableAndOther);
        const string inside = "AddForeignKeyOperation 'FK_Answer_Thing' on table 'Answer' inside CreateTableOperation on table 'Answer'";

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Sql(context, Index(AnswersWithATable.Mark, answer)));

        StringAssert.StartsWith(refused.Message, answer switch
        {
            "its own" =>
                $"'{typeof(AnswersWithATable).FullName}'.Rewrite returned an operation that holds one that still carries the annotation " +
                $"'{AnswersWithATable.Mark}': {inside}.",
            "another's" =>
                $"'{typeof(AnswersWithATable).FullName}'.Rewrite answered CreateIndexOperation 'IX_Thing_Name' on table 'Thing' with {inside}, " +
                $"which carries the annotation '{ReplaysOther.Mark}' that '{typeof(ReplaysOther).FullName}' replays.",
            _ =>
                $"The migration holds {inside} with the annotation 'CustomTemporal:ForeignKeyDependentPeriod' of EFCore.ComplexIndexes 5.x.",
        });
    }
}
