using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What PostgreSQL's dialect says of what a declared object needs (#383): a sequence, whose move
/// back to the default schema Npgsql does not write, and an extension, which the model has or a
/// migration brings. Without a server; <c>SequenceDependencyLiveTests</c> applies the migrations.
/// </summary>
[TestClass]
public sealed class SequenceDependencyTests
{
    private const string Drop = "DROP VIEW public.last_number;";

    private static string Create(string sequence) => $"CREATE VIEW public.last_number AS SELECT last_value FROM {sequence};";

    private static List<string> Diff<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
        => Contexts.Diff<TFrom, TTo>().Shape();

    [TestMethod]
    public void A_view_is_out_of_the_way_of_a_sequence_that_is_dropped_and_created_again()
    {
        foreach (var shape in new[]
                 {
                     Diff<SequenceModels.Viewed, SequenceModels.ViewedOfAnotherType>(),
                     Diff<SequenceModels.ViewedOfAnotherType, SequenceModels.Viewed>(),
                 })
        {
            Assert.AreEqual(4, shape.Count, string.Join(" | ", shape));
            Assert.AreEqual(Drop, shape[0]);
            Assert.AreEqual(Create("sales.numbers"), shape[3]);
        }

        CollectionAssert.AreEqual(new[] { nameof(AlterSequenceOperation) }, Diff<SequenceModels.Viewed, SequenceModels.ViewedInFives>());
        CollectionAssert.AreEqual(new[] { nameof(RestartSequenceOperation) }, Diff<SequenceModels.Viewed, SequenceModels.ViewedFromNine>());
    }

    /// <summary>EF Core's operation says no schema and the view says <c>public</c>: one sequence, and the drop is heard.</summary>
    [TestMethod]
    public void A_sequence_the_operation_names_without_a_schema_is_the_one_in_public()
    {
        var shape = Diff<SequenceModels.ViewSaysPublic, SequenceModels.ViewSaysPublicOfAnotherType>();
        Assert.AreEqual(4, shape.Count, string.Join(" | ", shape));
        Assert.AreEqual(Drop, shape[0]);
        Assert.AreEqual(Create("public.numbers"), shape[3]);
    }

    /// <summary>
    /// Npgsql writes nothing for a sequence moved back to the default schema, as for a table
    /// (#105): refused under an object that needs it, whichever side it is on, and passed over
    /// where nothing does. With the schema named the move is written.
    /// </summary>
    [TestMethod]
    public void A_sequence_moved_back_to_the_default_schema_is_refused_under_what_needs_it()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<SequenceModels.Viewed, SequenceModels.ViewedInTheDefaultSchema>());
        StringAssert.Contains(refused.Message, "needs the sequence 'sales.numbers', and this migration holds a RenameSequenceOperation for it");
        StringAssert.Contains(refused.Message, """HasSequence("…", "public")""");

        refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<SequenceModels.SequenceAlone, SequenceModels.ViewedInTheDefaultSchema>());
        StringAssert.Contains(refused.Message, "needs the sequence 'public.numbers', and this migration holds a RenameSequenceOperation for it");

        CollectionAssert.AreEqual(new[] { nameof(RenameSequenceOperation) }, Diff<SequenceModels.SequenceAlone, SequenceModels.SequenceAloneInTheDefaultSchema>());
        CollectionAssert.AreEqual(
            new[] { Drop, nameof(EnsureSchemaOperation), nameof(RenameSequenceOperation), Create("public.numbers") },
            Diff<SequenceModels.Viewed, SequenceModels.ViewedInPublic>());
    }

    /// <summary>The dialect's rule against the generator: it says "not written" where Npgsql writes nothing, and the way out is what is written.</summary>
    [TestMethod]
    public void The_dialect_says_a_sequences_move_is_not_written_where_the_generator_writes_none()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var dialect = context.GetService<ISchemaDialect>();

        (OperationEffect Effect, string Sql) Asked(string? from, string? to)
        {
            RenameSequenceOperation move = new() { Name = "numbers", Schema = from, NewName = "numbers", NewSchema = to };
            var effect = dialect.EffectOf(move);
            return (effect, string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
                .Generate([move], context.GetService<IDesignTimeModel>().Model).Select(command => command.CommandText)).Trim());
        }

        StringAssert.Contains(Asked(null, "sales").Sql, "ALTER SEQUENCE numbers SET SCHEMA sales;");
        Assert.IsInstanceOfType<OperationEffect.Changes>(Asked(null, "sales").Effect);
        StringAssert.Contains(Asked("sales", "public").Sql, "ALTER SEQUENCE sales.numbers SET SCHEMA public;");
        Assert.IsInstanceOfType<OperationEffect.Changes>(Asked("sales", "public").Effect);

        var back = Asked("sales", null);
        Assert.AreEqual("", back.Sql, "Npgsql writes the move back: the rule and its refusal can go.");
        var notWritten = (OperationEffect.NotWritten)back.Effect;
        Assert.AreEqual(0, notWritten.Tables.Count);
        CollectionAssert.AreEqual(new[] { "the sequence 'sales.numbers'", "the sequence 'numbers'" }, notWritten.Objects.Select(item => item.ToString()).ToList());

        // Already in the default schema under its name: no move to write.
        Assert.AreEqual("", Asked("public", null).Sql);
        Assert.IsInstanceOfType<OperationEffect.Changes>(Asked("public", null).Effect);
    }

    /// <summary>The schema a stock database has comes from the model that puts nothing in it by name; another does not.</summary>
    [TestMethod]
    public void The_schema_public_is_there_and_one_nothing_is_in_is_not()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var dialect = context.GetService<ISchemaDialect>();
        BaseObjectSource Source(string schema) => dialect.SourceOf(new BaseObject(BaseObjectKinds.Schema, new SchemaScope.Database(), dialect.Identifier(schema)), context.Relational());

        Assert.AreEqual(BaseObjectSource.Model, Source("public"));
        Assert.AreEqual(BaseObjectSource.None, Source("sales"));
    }

    // ---- an extension ----------------------------------------------------------------------------------

    /// <summary>
    /// An extension comes from the model that declares it and is ensured otherwise, also when the
    /// model says its extensions are installed some other way: <c>Ensure</c> then writes nothing.
    /// </summary>
    [TestMethod]
    public void An_extension_comes_from_the_model_that_declares_it_and_is_ensured_otherwise()
    {
        Assert.AreEqual(BaseObjectSource.Ensured, Source<Models.Scheduling>("btree_gist"));
        Assert.AreEqual(BaseObjectSource.Model, Source<Models.SchedulingWithTheExtensionDeclared>("btree_gist"));
        Assert.AreEqual(BaseObjectSource.Ensured, Source<Models.SchedulingWithTheExtensionDeclared>("pg_trgm"));
        Assert.AreEqual(BaseObjectSource.Ensured, Source<ExtensionModels.TrigramSuppressed>("pg_trgm"));

        static BaseObjectSource Source<TModel>(string extension) where TModel : ITestModel
        {
            using var context = Contexts.Of<TModel>();
            var dialect = context.GetService<ISchemaDialect>();
            return dialect.SourceOf(new BaseObject(PgBaseObjectKinds.Extension, new SchemaScope.Database(), dialect.Identifier(extension)), context.Relational());
        }
    }

    /// <summary>
    /// Npgsql writes nothing for an extension the model stops declaring, so there is no drop of
    /// one an object could hear of. When the provider writes it, the dialect has to say the change.
    /// </summary>
    [TestMethod]
    public void Npgsql_drops_no_extension_the_model_stops_declaring()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var operations = Contexts.Diff<Models.SchedulingWithTheExtensionDeclared, Models.Scheduling>();

        CollectionAssert.AreEqual(new[] { nameof(AlterDatabaseOperation) }, operations.Shape());
        Assert.AreEqual("", string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.GetService<IDesignTimeModel>().Model).Select(command => command.CommandText)).Trim());
    }

    /// <summary>What the dialect has no statement for it refuses, and does not write as an extension.</summary>
    [TestMethod]
    public void Nothing_but_an_extension_is_ensured()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var dialect = context.GetService<ISchemaDialect>();
        BaseObject sequence = new(BaseObjectKinds.Sequence, new SchemaScope.Schema(null), dialect.Identifier("numbers"));

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => dialect.Ensure(sequence, context.GetService<IDesignTimeModel>().Model, SqlFor(dialect)));
        StringAssert.Contains(refused.Message, "the sequence 'numbers'");
    }

    private static SchemaSql SqlFor(ISchemaDialect dialect)
        => (SchemaSql)Activator.CreateInstance(typeof(SchemaSql), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [dialect], null)!;
}
