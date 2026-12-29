using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Wiring;

/// <summary>
/// Every way of building a context ends in the declared object, in the diff and in the create
/// script, or in a refusal whose message is true (#599, #600, #601). A cell that ends in neither is the
/// defect the wiring's guards exist for, and one that ends in the other of the two is a guard that
/// refuses what works or lets pass what does not.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class WiringGridTests
{
    /// <summary>A pull request runs the grid on Npgsql, and the other two are the nightly run's (#814).</summary>
    private static IEnumerable<TestDataRow<Provider>> Providers =>
        [new(Provider.Npgsql), new(Provider.SqlServer) { TestCategories = ["Nightly"] }, new(Provider.Sqlite) { TestCategories = ["Nightly"] }];

    [TestMethod]
    [DynamicData(nameof(Providers))]
    public void Every_way_of_building_a_context_ends_in_the_object_or_in_a_refusal_that_is_true(Provider provider)
    {
        var cells = WiringGrid.Cells(provider).ToList();
        var wrong = cells.AsParallel().Select(cell => (cell, answer: Judge(cell))).Where(x => x.answer is not null)
                         .Select(x => $"{x.cell}: {x.answer}").Order(StringComparer.Ordinal).ToList();

        Console.WriteLine($"{provider}: {cells.Count} cells, {cells.Count(c => WiringGrid.Expected(c) is null)} of them end in the object.");
        if (wrong.Count > 0) Assert.Fail($"{wrong.Count} of {cells.Count} cells end otherwise:\n{string.Join("\n", wrong)}");
    }

    /// <summary>Null when the cell ends as it is to, twice over: the second context meets the caches the first one filled.</summary>
    private static string? Judge(WiringCell cell)
    {
        Func<WiredContext> contexts;
        try { contexts = WiringGrid.Contexts(cell); }
        catch (InvalidOperationException e) when (WiringGrid.IsRefusedAtTheRegistration(cell) && e.Message.Contains(WiringGrid.Expected(cell)!)) { return null; }
        catch (Exception e) { return $"no context: {e.GetType().Name}: {e.Message}"; }
        if (WiringGrid.IsRefusedAtTheRegistration(cell)) return $"the services were registered, and a refusal was expected there: {WiringGrid.Expected(cell)}";

        return Once(cell, contexts) is { } first ? first : Once(cell, contexts) is { } second ? $"the second context: {second}" : null;
    }

    private static string? Once(WiringCell cell, Func<WiredContext> contexts)
    {
        var expected = WiringGrid.Expected(cell);
        WiredContext? context = null;
        var refused = false;
        var queried = false;
        try
        {
            context = contexts();
            _ = context.Set<Ware>().ToQueryString();
            queried = true;

            // As `migrations add` asks: the design-time model, then the context's differ.
            var model      = context.GetService<IDesignTimeModel>().Model.GetRelationalModel();
            var differ     = context.GetService<IMigrationsModelDiffer>();
            var operations = differ.GetDifferences(null, model);
            var script     = context.Database.GenerateCreateScript();

            var inDiff   = operations.OfType<SqlOperation>().Any(o => o.Sql.Contains(WiringGrid.Name));
            var inScript = script.Contains(WiringGrid.Name);
            if (!inDiff || !inScript) return $"neither the object nor a refusal: diff {inDiff}, script {inScript}, differ {differ.GetType().Name}";
            if (expected is not null) return $"the object, and a refusal was expected: {expected}";
            return Kept(cell, context, script);
        }
        catch (InvalidOperationException e) when (expected is not null && e.Message.Contains(expected))
        {
            refused = true;
            if (queried != WiringGrid.QueriesBeforeTheRefusal(cell)) return queried ? "a query ran, and the refusal came later" : "a query was refused, and only a diff was to be";
            return IsTrue(cell, context);
        }
        catch (Exception e)
        {
            refused = true;
            return $"{e.GetType().Name}: {e.Message.Split('\n')[0]}{(expected is null ? "" : $" (expected: {expected})")}";
        }
        finally
        {
            // EF Core reads the model where a pooled context is given back, so a context whose model
            // is refused throws there again, which is not to take the place of the cell's answer.
            try { context?.Dispose(); }
            catch (Exception) when (refused || expected is not null) { }
        }
    }

    /// <summary>SchemaKit's two decorators are outermost, and what the other package brought is inside and was asked.</summary>
    private static string? Kept(WiringCell cell, WiredContext context, string script)
    {
        if (context.GetService<IMigrationsModelDiffer>() is not SchemaKitModelDiffer differ) return "the differ is not SchemaKit's";
        if (context.GetService<IMigrationsSqlGenerator>() is not SchemaKitSqlGenerator generator) return "the generator is not SchemaKit's";
        if (cell.Displacement is Displacement.None) return null;

        object inner = cell.Service is Decorated.Differ ? differ.Inner : generator.Inner;
        if (WiringGrid.IsKeyed(cell.Displacement)) return inner.GetType() == WiringGrid.EfCoresType(WiringGrid.NameOf(cell.Provider), cell.Service) ? null : $"the inner is {inner.GetType().Name}";

        var other    = WiringGrid.OtherType(cell.Service, cell.Displacement);
        if (inner.GetType() != other) return $"the other package's service is lost: the inner is {inner.GetType().Name}";
        return script.Contains(cell.Service is Decorated.Differ ? OtherDiffer.Marker : OtherGenerator.Marker) ? null : "the other package's service was not asked";
    }

    /// <summary>
    /// The refusal names the service that is in front, and the context is asked what it has. A
    /// replacement made after SchemaKit's is an entry of the options, and the message names the
    /// call that made it: such a context answers nothing.
    /// </summary>
    private static string? IsTrue(WiringCell cell, WiredContext? context)
    {
        if (cell.Displacement is Displacement.ReplacedAfter) return null;
        if (WiringGrid.IsUnwired(cell.Way))
            return context!.GetService<IDbContextOptions>().FindExtension<SchemaKitOptionsExtension>() is null ? null : "the options have UseSchemaKit()";
        if (WiringGrid.Expected(cell) is { } message && message.Contains("runs when the model is finalized"))
            return WiringGrid.IsRefusedBehindTheBinding(cell.Site) ? null : "no convention of this model declares or changes a lambda";
        if (context is null) return "the context could not be made, and the message is about what it has";

        // The service in front is SchemaKit's own, made for no context, or there is none to wrap (C28).
        if (cell.Displacement is Displacement.AsASingletonAfter or Displacement.KeyedSingletonAfter && !WiringGrid.IsOwnProvider(cell.Way))
            return (cell.Service is Decorated.Differ ? (object)context.GetService<IMigrationsModelDiffer>() : context.GetService<IMigrationsSqlGenerator>()) is IDecorator { HasContext: false } ? null : "SchemaKit's has a context";
        if (WiringGrid.IsKeyed(cell.Displacement)) return null;

        var other     = WiringGrid.OtherType(cell.Service, cell.Displacement);
        object actual = cell.Service is Decorated.Differ ? context.GetService<IMigrationsModelDiffer>() : context.GetService<IMigrationsSqlGenerator>();
        return actual.GetType() == other ? null : $"the message names {other.Name}, and the context has {actual.GetType().Name}";
    }
}
