using System.Collections.Concurrent;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What of the grid (<see cref="ImpactGrid" />, issue 552) needs no server: that every kind of
/// object is in it, that the package's table says something of every way a column is read, that
/// a migration of two changes asks for no more than the two of them, and that each model is its
/// own snapshot's.
/// </summary>
[TestClass]
public sealed class ImpactGridTests
{
    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// A kind of object the package gains fails here until it has a line in the grid. The guard's
    /// function is the model's and on no table: every side of the grid declares it.
    /// </summary>
    [TestMethod]
    public void Every_kind_of_object_the_package_declares_stands_in_the_grid()
    {
        var kinds = typeof(IPostgresObject).Assembly.GetTypes().Where(type => type is { IsAbstract: false, IsInterface: false } && type.IsAssignableTo(typeof(IPostgresObject)))
            .Where(type => type.IsVisible && !type.IsAssignableTo(typeof(IModelSchemaObject))).ToHashSet();
        var there = ImpactGrid.Objects.Select(declared => declared.Declare(new ImpactGrid.Side())!.Declaration.GetType()).ToHashSet();

        Assert.IsGreaterThan(1, kinds.Count, "The premise: the package's kinds are found.");
        Assert.AreEqual("", string.Join(", ", kinds.Except(there).Select(kind => kind.FullName)));
    }

    /// <summary>
    /// The package's table has a row for each kind of object, each way the kind can read a column
    /// and each change of a column, and none that answers an altered or a dropped column whatever
    /// way it is read. A row for any way answers a column that was not found among what the object
    /// reads as well, and one that says nothing happens made a failed lookup a silent one.
    /// </summary>
    [TestMethod]
    public void The_table_has_a_row_for_each_way_a_column_is_read_and_each_change_of_it()
    {
        Type[] changes = [typeof(BaseChange.ColumnRenamed), typeof(BaseChange.ColumnAltered), typeof(BaseChange.ColumnDropped)];

        var missing = from kind in Enum.GetValues<PgObjectKind>()
                      from role in Roles(kind)
                      from change in changes
                      where !PgImpact.Answered.Any(row => row.Kind == kind && row.Change == change && (row.Role == role || row.Role is null && change == typeof(BaseChange.ColumnRenamed)))
                      select $"{kind}, {role}, {change.Name}";
        Assert.AreEqual("", string.Join("\n", missing));

        var anyWay = PgImpact.Answered.Where(row => row.Role is null && (row.Change == typeof(BaseChange.ColumnAltered) || row.Change == typeof(BaseChange.ColumnDropped)));
        Assert.AreEqual("", string.Join("\n", anyWay.Select(row => $"{row.Kind}, {row.Change.Name}")));
    }

    // How an object of a kind can read a column: an exclusion constraint carries none, and a guard
    // has a condition and nothing else.
    private static IEnumerable<ColumnRole> Roles(PgObjectKind kind) => Enum.GetValues<ColumnRole>().Where(role => kind switch
    {
        PgObjectKind.Index               => true,
        PgObjectKind.ExclusionConstraint => role is not ColumnRole.Included,
        PgObjectKind.RowConstraint       => role is ColumnRole.Condition,
        _                                => throw new AssertFailedException($"How does {kind} read a column?"),
    });

    /// <summary>
    /// A migration that holds two changes creates an object again where one of the two does that
    /// by itself, and only there. Where it does not, a change was not heard of, and the server
    /// shows what that leaves. Where it does without need, the database is right all the same and
    /// no cell on a server shows it: an index was dropped and built again for a column that was
    /// renamed and became optional in one migration, where either alone leaves it (issue 533).
    /// </summary>
    [TestMethod]
    public void Two_changes_in_one_migration_rebuild_what_the_two_of_them_in_turn_do()
    {
        var cells = ImpactGrid.Cells().Where(cell => cell.Between is not null && cell.Declared != ImpactGrid.Nothing).ToList();
        ConcurrentBag<string> bad = [];
        var judged = 0;

        Parallel.ForEach(cells.GroupBy(cell => cell.Declared), new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) }, ofOne =>
        {
            // Most pairs of an object share a side and a change: each is a model and a diff once.
            Dictionary<ImpactGrid.Side, ImpactGrid.Context> contexts = [];
            Dictionary<(ImpactGrid.Side, ImpactGrid.Side), List<string>> shapes = [];

            foreach (var cell in ofOne)
            {
                try
                {
                    var there = Judge(cell.From, cell.Between!, cell.To);
                    var back = Judge(cell.To, cell.Between!, cell.From);

                    Interlocked.Increment(ref judged);
                    if (there is not null) bad.Add($"{there}\t{cell}\t{string.Join(" ; ", Shape(cell.From, cell.To))}");
                    if (back is not null) bad.Add($"{back}\t{cell} (back)\t{string.Join(" ; ", Shape(cell.To, cell.From))}");
                }
                catch (InvalidOperationException)
                {
                    // A side that is no model, or that the package refuses.
                }
            }

            foreach (var context in contexts.Values) context.Dispose();

            string? Judge(ImpactGrid.Side from, ImpactGrid.Side between, ImpactGrid.Side to)
            {
                var (both, first, second) = (Shape(from, to), Shape(from, between), Shape(between, to));

                // Where EF Core does something else about the two together, there is nothing to
                // compare: a column that gets another name and another type can be one it drops
                // and one it adds.
                if (!EfCores(both).ToHashSet().SetEquals(EfCores(first).Concat(EfCores(second)))) return null;

                return (Creates(both), Creates(first) || Creates(second)) switch
                {
                    (true, false)                     => "rebuilt without need",
                    (false, true) when IsDeclared(to) => "not rebuilt",
                    _                                 => null,
                };
            }

            bool IsDeclared(ImpactGrid.Side side) => side.Declared && ofOne.Key.Declare(side) is not null;

            List<string> Shape(ImpactGrid.Side from, ImpactGrid.Side to)
            {
                if (!shapes.TryGetValue((from, to), out var shape))
                    shapes[(from, to)] = shape = Of(to).GetService<IMigrationsModelDiffer>().GetDifferences(Of(from).Relational(), Of(to).Relational()).Shape();
                return shape;
            }

            ImpactGrid.Context Of(ImpactGrid.Side side)
            {
                if (!contexts.TryGetValue(side, out var context)) contexts[side] = context = ImpactGrid.Of(side, ofOne.Key);
                return context;
            }
        });

        TestContext.WriteLine($"{judged} of {cells.Count} pairs, there and back.");
        Assert.IsGreaterThan(cells.Count * 9 / 10, judged, "The premise: nearly every pair is a migration.");
        Assert.AreEqual(0, bad.Count, $"{bad.Count} migrations:\n{string.Join("\n", bad.Order(StringComparer.Ordinal).Take(40))}");
    }

    /// <summary>
    /// Each model of the grid's single changes is no migration against the snapshot EF Core
    /// scaffolds for it, compiled: up, down and as <c>migrations remove</c> asks. A declaration that
    /// comes out of its snapshot as another one is a migration nobody asked for, and the grid
    /// diffs configured models everywhere else (issue 634). The control is the same model without
    /// the object, which is a migration from every snapshot that holds one.
    /// </summary>
    [TestMethod]
    public void Each_model_of_the_grid_is_no_migration_against_its_own_compiled_snapshot()
    {
        var models = ImpactGrid.Cells().Where(cell => cell.Between is null)
            .SelectMany(cell => new[] { (cell.Declared, Side: cell.From, Name: $"{cell}, before"), (cell.Declared, Side: cell.To, Name: $"{cell}, after") })
            .DistinctBy(model => (model.Declared, model.Side)).ToList();
        ConcurrentBag<string> bad = [], refused = [];
        var holding = 0;

        Parallel.ForEach(models.GroupBy(model => model.Side), new ParallelOptions { MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8) }, onOne =>
        {
            using var bare = On(onOne.Key, ImpactGrid.Nothing);

            foreach (var (declared, side, name) in onOne)
            {
                using var context = On(side, declared);
                IModel snapshot;
                try
                {
                    snapshot = Snapshots.Of(context).Model;
                }
                catch (SchemaValidationException finding)
                {
                    // No migration can be made of the model, so no project has a snapshot of it.
                    refused.Add($"{name}: {string.Join(", ", finding.Diagnostics.Select(diagnostic => diagnostic.Id))}");
                    continue;
                }
                catch (Exception failed)
                {
                    bad.Add($"{name}\tno snapshot\t{failed.Message}");
                    continue;
                }

                foreach (var answer in Leaving.Ask(context, snapshot).Where(answer => answer.Refusal is not null || answer.Operations.Count > 0))
                    bad.Add($"{name}\t{answer.Way}\t{answer.Refusal?.Message ?? string.Join(" ; ", answer.Shape)}");

                if (!side.Declared || declared.Declare(side) is null) continue;
                Interlocked.Increment(ref holding);
                if (bare.GetService<IMigrationsModelDiffer>().GetDifferences(Leaving.Prepared(bare, snapshot), bare.Relational()).Count == 0)
                    bad.Add($"{name}\tthe control\tThe snapshot is no migration against the model without the object.");
            }
        });

        TestContext.WriteLine($"{models.Count} models, {refused.Count} of them refused; {holding} snapshots hold an object.");
        Assert.AreEqual(0, bad.Count, $"{bad.Count} answers:\n{string.Join("\n", bad.Order(StringComparer.Ordinal).Take(40))}");

        // One model, each by its name and its finding: one the package starts or stops refusing is seen here.
        string[] expected =
        [
            "ex.elem(a) x a:citext, after: SK4006",
        ];
        Assert.AreEqual(string.Join("\n", expected), string.Join("\n", refused.Order(StringComparer.Ordinal)));
        Assert.IsGreaterThan(models.Count * 3 / 4, holding, "The premise: most snapshots hold an object.");

        // Not the grid's own context: a snapshot names its context's type, which has to be one it sees.
        static ModelOf On(ImpactGrid.Side side, ImpactGrid.Declared declared)
            => Leaving.Context(options => options.UseNpgsql("Host=nowhere", o => o.UseSchemaKit()), ImpactGrid.Model(side, declared));
    }

    private static bool Creates(List<string> shape)
        => shape.Any(statement => statement.Contains("CREATE ", StringComparison.Ordinal) || statement.Contains(" ADD CONSTRAINT ", StringComparison.Ordinal));

    private static IEnumerable<string> EfCores(List<string> shape) => shape.Where(statement => statement.EndsWith("Operation", StringComparison.Ordinal));
}
