using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Wiring;

/// <summary>
/// A convention added in <c>ConfigureConventions</c> that runs when the model is finalized runs
/// behind SchemaKit's binding (#600). What it declares or changes with a lambda is refused where it
/// does so, and each way the two messages name is followed here to the statement it writes.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LateConventionTests
{
    private sealed class Conventional(DbContextOptions<Conventional> options, Action<ConventionSetBuilder> conventions, Action<ModelBuilder> model) : DbContext(options)
    {
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => conventions(configurationBuilder.Conventions);
        protected override void OnModelCreating(ModelBuilder modelBuilder) => model(modelBuilder);
    }

    private sealed class PerInstance : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    private sealed class Finalizing(Action<IMutableEntityType> act) : IModelFinalizingConvention
    {
        public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
            => Loop((IMutableModel)modelBuilder.Metadata, act);
    }

    private sealed class Added(Action<IMutableEntityType> act) : IEntityTypeAddedConvention
    {
        public void ProcessEntityTypeAdded(IConventionEntityTypeBuilder entityTypeBuilder, IConventionContext<IConventionEntityTypeBuilder> context)
            => act((IMutableEntityType)entityTypeBuilder.Metadata);
    }

    private static void Loop(IMutableModel model, Action<IMutableEntityType> act)
    {
        foreach (var entityType in model.GetEntityTypes().ToList()) act(entityType);
    }

    private static Conventional Context(Provider provider, Action<ConventionSetBuilder> conventions, Action<ModelBuilder> model)
    {
        var options = new DbContextOptionsBuilder<Conventional>();
        options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        WiringGrid.Wire(options, provider);
        options.ReplaceService<IModelCacheKeyFactory, PerInstance>();
        return new Conventional(options.Options, conventions, model);
    }

    private static string Index(Conventional context)
        => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.GetService<IDesignTimeModel>().Model.GetRelationalModel())
                  .OfType<SqlOperation>().Single().Sql;

    private static string Refusal(Conventional context) => Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model).Message;

    private static void Mapped(ModelBuilder modelBuilder) => WiringGrid.Map(modelBuilder.Entity<Ware>());

    private static Action<IMutableEntityType> Declares(Provider provider) => entityType => WiringGrid.Declare(new EntityTypeBuilder<Ware>(entityType), provider);

    /// <summary>With the condition of a lambda, as both ways out have to write it.</summary>
    private static string WithTheCondition(Provider provider) => provider is Provider.Npgsql
        ? "CREATE INDEX ix_wired ON wares (\"Name\") WHERE \"Tag\" IS NOT NULL;"
        : "EXEC(N'CREATE NONCLUSTERED INDEX [ix_wired] ON [wares] ([Name]) WHERE [Tag] IS NOT NULL');";

    // ---- a new declaration ------------------------------------------------------------------------

    /// <summary>The model was built, and every diff threw that the SQL "is not there yet".</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void What_a_late_convention_declares_with_a_lambda_is_refused_where_the_model_is_built_and_the_way_out_works(Provider provider)
    {
        using var refused = Context(provider, c => c.Add(_ => new Finalizing(Declares(provider))), Mapped);
        var message = Refusal(refused);
        StringAssert.Contains(message, "'ix_wired' on 'Ware' has a lambda, and the convention that declares it runs when the model is finalized");
        StringAssert.Contains(message, "Declare it at the end of OnModelCreating, in a loop over the entity types.");
        Assert.IsFalse(message.Contains("IEntityTypeAddedConvention"), "It takes an EntityTypeBuilder of EF Core's internals (EF1001).");

        using var inALoop = Context(provider, _ => { }, m => { Mapped(m); Loop(m.Model, Declares(provider)); });
        Assert.AreEqual(WithTheCondition(provider), Index(inALoop));
    }

    /// <summary>A convention that runs when an entity type is added still declares with a lambda, for one the model has before it is finalized.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void What_is_declared_where_an_entity_type_is_added_is_bound(Provider provider)
    {
        using var whenAdded = Context(provider, c => c.Add(_ => new Added(Declares(provider))), Mapped);
        Assert.AreEqual(WithTheCondition(provider), Index(whenAdded));
    }

    /// <summary>
    /// An entity type a late convention adds is not there for the loop, and the convention that runs
    /// where it is added runs behind the binding with it (review of #608). Added in
    /// <c>OnModelCreating</c> as well, as the message says, the loop has it.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void An_entity_type_that_only_a_late_convention_adds_goes_into_the_model_first(Provider provider)
    {
        void Conventions(ConventionSetBuilder c) => c.Add(_ => new Adding());

        using var refused = Context(provider, c => { Conventions(c); c.Add(_ => new Added(Declares(provider))); }, _ => { });
        StringAssert.Contains(Refusal(refused), "An entity type that only a convention adds is not in the model by then: add it in OnModelCreating as well.");

        using var followed = Context(provider, Conventions, m => { Mapped(m); Loop(m.Model, Declares(provider)); });
        Assert.AreEqual(WithTheCondition(provider), Index(followed));
    }

    private sealed class Adding : IModelFinalizingConvention
    {
        public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
            => modelBuilder.Entity(typeof(Ware));
    }

    // ---- a changed one ----------------------------------------------------------------------------

    /// <summary>
    /// A condition added to a declaration without a lambda left one, and any change to a declaration
    /// that has one was refused for a column's nullability or a conversion that nobody changed.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, false, true), DataRow(Provider.SqlServer, false, true)]
    [DataRow(Provider.Npgsql, true, true), DataRow(Provider.SqlServer, true, true)]
    [DataRow(Provider.Npgsql, true, false), DataRow(Provider.SqlServer, true, false)]
    public void What_a_late_convention_changes_with_a_lambda_is_refused_and_the_way_out_works(Provider provider, bool declaredWithOne, bool condition)
    {
        void Declared(ModelBuilder m)
        {
            if (declaredWithOne) WiringGrid.Declare(m.Entity<Ware>(), provider);
            else WiringGrid.DeclareWithout(m.Entity<Ware>(), provider);
        }
        void Change(IMutableEntityType entityType) => WiringGrid.Change(entityType, provider, condition);

        using var refused = Context(provider, c => c.Add(_ => new Finalizing(Change)), Declared);
        var message = Refusal(refused);
        StringAssert.Contains(message, "'ix_wired' on 'Ware' was declared with a lambda or gets one here");
        StringAssert.Contains(message, "Change it at the end of OnModelCreating, in a loop over the entity types.");

        using var followed = Context(provider, _ => { }, m => { Declared(m); Loop(m.Model, Change); });
        var written = Index(followed);
        StringAssert.Contains(written, provider is Provider.Npgsql ? "\"Tag\" IS NOT NULL" : "[Tag] IS NOT NULL");
        if (!condition) StringAssert.Contains(written, provider is Provider.Npgsql ? "CONCURRENTLY" : "ONLINE = ON");
    }

    /// <summary>
    /// Why the second message does not name the convention that runs when an entity type is added:
    /// nothing is declared by then, and the change is lost without a word. A record.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Where_an_entity_type_is_added_there_is_nothing_to_change_yet(Provider provider)
    {
        var changed = 0;
        using var context = Context(provider, c => c.Add(_ => new Added(entityType => changed += provider is Provider.Npgsql
                ? entityType.Redeclare<PgIndex>(index => index with { Name = "ix_other" })
                : entityType.Redeclare<SqlServerIndex>(index => index with { Name = "ix_other" }))),
            m => WiringGrid.DeclareWithout(m.Entity<Ware>(), provider));

        StringAssert.Contains(Index(context), "ix_wired");
        Assert.AreEqual(0, changed);
    }

    // ---- what goes on working ---------------------------------------------------------------------

    /// <summary>A loop that hands back what it is given changes nothing, whatever the declaration was written with.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_late_convention_that_leaves_a_declaration_as_it_is_is_no_change(Provider provider)
    {
        using var context = Context(provider, c => c.Add(_ => new Finalizing(entityType =>
            {
                Assert.AreEqual(0, provider is Provider.Npgsql ? entityType.Redeclare<PgIndex>(index => index) : entityType.Redeclare<SqlServerIndex>(index => index));
            })),
            m => WiringGrid.Declare(m.Entity<Ware>(), provider));

        Assert.AreEqual(WithTheCondition(provider), Index(context));
    }

    /// <summary>Beside one with a lambda, a declaration without one may still be renamed there.</summary>
    [TestMethod]
    public void A_late_convention_changes_what_has_no_lambda_beside_one_that_has()
    {
        using var context = Context(Provider.Npgsql, c => c.Add(_ => new Finalizing(entityType =>
                entityType.Redeclare<PgIndex>(index => index.Name == "ix_plain" ? index with { Name = "ix_renamed" } : index))),
            m => { WiringGrid.Declare(m.Entity<Ware>(), Provider.Npgsql); m.Entity<Ware>().DeclarePostgres(pg => [pg.Hash(x => x.Name, name: "ix_plain")]); });

        var script = context.Database.GenerateCreateScript();
        StringAssert.Contains(script, "ix_renamed");
        StringAssert.Contains(script, "CREATE INDEX ix_wired");
        Assert.IsFalse(script.Contains("ix_plain"), script);
    }

    /// <summary>
    /// One name on two entity types, with a lambda on the one and without on the other: the two are
    /// stored under one key, and what was bound on the one says nothing of the other.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_late_convention_changes_what_has_no_lambda_beside_one_of_its_name_on_another_entity_type(Provider provider)
    {
        void Both(ModelBuilder m)
        {
            WiringGrid.Declare(m.Entity<Ware>(), provider);
            m.Entity<Crate>().ToTable("crates", "depot").Property(x => x.Name).HasMaxLength(50);
            if (provider is Provider.Npgsql) m.Entity<Crate>().DeclarePostgres(pg => [pg.BTree(x => x.Name, name: WiringGrid.Name)]);
            else m.Entity<Crate>().DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name)], name: WiringGrid.Name)]);
        }
        Conventional Changing(Type changed) => Context(provider, c => c.Add(_ => new Finalizing(entityType =>
        {
            if (entityType.ClrType == changed) WiringGrid.Change(entityType, provider, condition: false);
        })), Both);

        using var other = Changing(typeof(Crate));
        var statements = other.GetService<IMigrationsModelDiffer>().GetDifferences(null, other.GetService<IDesignTimeModel>().Model.GetRelationalModel())
                              .OfType<SqlOperation>().Select(o => o.Sql).ToList();
        Assert.HasCount(2, statements);
        Assert.HasCount(1, statements.Where(s => s.Contains("crates") && s.Contains(provider is Provider.Npgsql ? "CONCURRENTLY" : "ONLINE = ON")).ToList());

        using var same = Changing(typeof(Ware));
        StringAssert.Contains(Refusal(same), "'ix_wired' on 'Ware' was declared with a lambda");
    }

    private sealed class Crate
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>The message about a changed column is for a changed column, and still says so.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_late_convention_that_changes_a_columns_nullability_is_refused_for_that(Provider provider)
    {
        using var context = Context(provider,
            c => c.Add(_ => new Finalizing(entityType => entityType.FindProperty(nameof(Ware.Tag))!.IsNullable = true)),
            m =>
            {
                WiringGrid.Map(m.Entity<Ware>());
                m.Entity<Ware>().Property(x => x.Tag).IsRequired();
                if (provider is Provider.Npgsql) m.Entity<Ware>().DeclarePostgres(pg => [pg.BTree(x => x.Name, where: x => !(x.Tag == "a"), name: "ix_wired")]);
                else m.Entity<Ware>().DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name)], where: x => x.Tag != "a", name: "ix_wired")]);
            });

        StringAssert.Contains(Refusal(context), "changed a column's nullability or a property's conversion");
    }
}
