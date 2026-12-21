# Moving from EFCore.ComplexIndexes 5.x

For a project on `EFCore.ComplexIndexes` 5.x and EF Core 10 that moves to EF Core 11. SchemaKit is
a new package with a new API: nothing of 5.x is kept as `[Obsolete]`, so the compiler names every
call that has to change, and this page says what each one becomes.

**This covers `11.0.0-preview.3`.** That preview declares exclusion constraints and indexes on
PostgreSQL. A project can move when its 5.x model declares those and no temporal constraints, and
runs on PostgreSQL. From `11.0.0-preview.6` a project with indexes on SQL Server can move too
([Indexes on SQL Server](#indexes-on-sql-server)). From `11.0.0-preview.7` a temporal constraint
moves to Npgsql's own key ([below](#a-temporal-constraint-on-npgsqls-withoutoverlaps)). A project
with temporal foreign keys, or on SQLite, keeps 5.x for now: SchemaKit rejects its model snapshot
([below](#what-cannot-move-yet)). From this preview the
[migrations 5.x scaffolded](#migrations-5x-scaffolded) apply to a new database, and you can
[check the database after the move](#check-the-database-after-the-move). Each later preview fills in
the entries of what it adds ([#73](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/73)).

A preview's snapshot carries no promise yet: the stored form of a declaration may change in a later
preview, which may then ask you to scaffold your migrations again. That does not change a database
you already built, so try a preview on a copy of your database, or one you can build again, and
keep 5.x on the rest. The permanent promise starts at `11.0.0`.

## Before you start

- **Move from 5.6.x.** 5.5 began to refuse a default name over PostgreSQL's 63 bytes. A snapshot
  from an earlier version can hold a declaration whose default name PostgreSQL cut short, and
  SchemaKit refuses a name over the limit in the snapshot too, so that diff fails. Measured with a
  long name written into a snapshot; not run against a snapshot an earlier 5.x scaffolded.
- **Apply every migration 5.x scaffolded,** with 5.x, to every database you keep. See
  [Migrations 5.x scaffolded](#migrations-5x-scaffolded) for what SchemaKit does with them later.

## The packages

Remove the 5.x package references and add SchemaKit's PostgreSQL package. It brings the kernel,
`CodoMetis.EFCore.SchemaKit`, at exactly its own version.

| Remove | Add |
|---|---|
| `EFCore.ComplexIndexes`, `EFCore.ComplexIndexes.PostgreSQL` | `CodoMetis.EFCore.SchemaKit.PostgreSQL` `11.0.0-preview.3` |

5.x put a `DesignTimeServicesReference` for its own differ into your assembly through a `.targets`
file. SchemaKit has none: EF Core hands the context's own services to design time. When the
reference is still there, because a 5.x package is still referenced, the first model built is
refused:

> '…' still references the EFCore.ComplexIndexes packages: it carries a design-time services
> reference to '…'. At design time that would put the 5.x differ in front of SchemaKit's, and
> SchemaKit declarations would be left out of migrations without an error. …

## The wiring

5.x was registered after `UseNpgsql`. SchemaKit is registered inside it:

```csharp 5.x
options.UseNpgsql(connectionString).UseNpgsqlComplexIndexes();
```

```csharp
options.UseNpgsql(connectionString, o => o.UseSchemaKit());
```

That is the whole registration, at runtime and at design time. It goes wherever the context's
options are built, an `IDesignTimeDbContextFactory` included.

With a service provider of your own, add `AddEntityFrameworkSchemaKitNpgsql()` after
`AddEntityFrameworkNpgsql()` to its collection, in place of 5.x's `AddNpgsqlComplexIndexes()`, and
call `UseInternalServiceProvider` **before** `UseNpgsql`:

```csharp
var provider = new ServiceCollection()
    .AddEntityFrameworkNpgsql()
    .AddEntityFrameworkSchemaKitNpgsql()
    .BuildServiceProvider();

options.UseInternalServiceProvider(provider)
       .UseNpgsql(connectionString, o => o.UseSchemaKit());
```

What happens when a step is missed, as this preview has it:

| Missed | What you get |
|---|---|
| `UseSchemaKit()` | `DeclarePostgres` throws in `OnModelCreating`: "… declares a SchemaKit object, but UseSchemaKit() is not on this context's options." |
| `UseSchemaKit()`, with a 5.x snapshot that holds exclusion constraints and a model that declares none | Nothing refuses it: no SchemaKit service reads the snapshot, so the next `migrations add` does not see the constraints. Wire it before the first `migrations add` |
| `UseSchemaKit()` written after `UseNpgsql(…)` instead of inside it | It compiles: that is the kernel's own `UseSchemaKit()`, without the PostgreSQL package's services. `DeclarePostgres` throws in `OnModelCreating`: "… declares a 'Pg.Exclusion' object (…), and this context's options do not register what renders it: UseSchemaKit() is there, the registration of CodoMetis.EFCore.SchemaKit.PostgreSQL is not." A model that declares nothing over a 5.x snapshot is refused at the first diff, with "call UseSchemaKit() on the options builder of UseNpgsql" |
| A direct reference to `CodoMetis.EFCore.SchemaKit` at another version than the PostgreSQL package's | NuGet builds it with the warning NU1608. `UseSchemaKit()` throws: "CodoMetis.EFCore.SchemaKit.PostgreSQL … is loaded beside CodoMetis.EFCore.SchemaKit …" Reference the PostgreSQL package alone; it brings the kernel |
| `UseInternalServiceProvider(…)` written after `UseNpgsql(…, o => o.UseSchemaKit())` | The context fails when it is constructed, with EF Core's own message: "A call was made to 'ReplaceService', but Entity Framework is not building its own internal service provider." `UseSchemaKit()` saw no provider of yours yet and replaced EF Core's migration services in the options. Call `UseInternalServiceProvider(…)` first, as [above](#the-wiring). `NpgsqlWiringTests` holds both orders ([#365](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/365)) |
| `ReplaceService` of the differ or the SQL generator after `UseSchemaKit()` | The first model built is refused, and the message says to call `UseSchemaKit()` last |

Each row but the second is a row of the consumer smoke test (`test/ConsumerSmokeTest/run.sh`), on
the packed packages.

## Exclusion constraints

### The model, before and after

The 5.x model below holds every way 5.x stored an exclusion constraint. It is the model of the
fixture the tests read: `test/Fixtures/ComplexIndexes5x` holds what the published 5.6.0 scaffolded
for it.

```csharp 5.x
modelBuilder.Entity<Booking>().HasExclusionConstraint(x => x.RoomId, x => x.During);

modelBuilder.Entity<Shift>(shift =>
{
    shift.ToTable("shifts", "ops");

    shift.HasExclusionConstraint(c => c
        .WithEquality(x => x.WorkerId)
        .WithOverlaps(x => x.During)
        .HasFilter(x => x.CancelledOn == null)
        .HasName("ex_shift_active")
        .IsDeferrable(initiallyDeferred: true));

    shift.HasExclusionConstraint(
        x => new { x.WorkerId, x.SiteId },
        x => x.During,
        filter: "{Kind} <> 'draft'",
        name: "ex_shift_site");
});

modelBuilder.Entity<Lease>(lease =>
{
    lease.ComplexProperty(x => x.Term);
    lease.HasExclusionConstraint(c => c
        .WithExpression("lower(\"Code\")", "=")
        .WithOverlaps(x => x.Term.Span)
        .IsDeferrable());
});

modelBuilder.Entity<Slot>().HasExclusionConstraint(c => c
    .WithOverlaps(x => x.During)
    .UseMethod("spgist"));
```

The same model declared with SchemaKit:

```csharp
modelBuilder.Entity<Booking>().DeclarePostgres(pg =>
[
    pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.During)),
]);

modelBuilder.Entity<Shift>(shift =>
{
    shift.ToTable("shifts", "ops");

    shift.DeclarePostgres(pg =>
    [
        pg.Exclusion(
            pg.Equal(x => x.WorkerId).Overlaps(x => x.During),
            where: x => x.CancelledOn == null,
            deferral: Deferral.InitiallyDeferred,
            name: "ex_shift_active"),

        pg.Exclusion(
            pg.Equal(x => x.WorkerId).Equal(x => x.SiteId).Overlaps(x => x.During),
            where: x => x.Kind != "draft",
            name: "ex_shift_site"),
    ]);
});

modelBuilder.Entity<Lease>(lease =>
{
    lease.ComplexProperty(x => x.Term);
    lease.DeclarePostgres(pg =>
    [
        pg.Exclusion(pg.Equal(x => x.Code.ToLower()).Overlaps(x => x.Term.Span), deferral: Deferral.InitiallyImmediate),
    ]);
});

modelBuilder.Entity<Slot>().DeclarePostgres(pg =>
[
    pg.SpGistExclusion(x => x.During),
]);
```

**What the next `migrations add` produces: a migration with no operations.** The snapshot 5.x wrote
is read, and its constraints are the ones the model declares, under the same names, default names
included. `LegacyHandoverTests` diffs the fixture's snapshot against this model and gets nothing,
and the snapshot against itself, which is what `migrations remove` asks of the last 5.x migration,
gets nothing too. `LegacyHandoverLiveTests` applies 5.x's migration as it was scaffolded, on
PostgreSQL 16 and 18, and compares the catalog with what `EnsureCreated()` builds for this model.

The first migration after the move may hold changes of its own; it scaffolds both ways, Up and Down
([#98](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/98), fixed).

A constraint you leave undeclared is dropped by that migration, under the name 5.x gave it. One you
give another name is renamed in place. One whose condition or elements you change is dropped and
created again.

### Call by call

| 5.x | SchemaKit | Measured |
|---|---|---|
| `HasExclusionConstraint(x => x.A, x => x.Period)` | `pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.Period))` | No operations |
| `HasExclusionConstraint(x => new { x.A, x.B }, x => x.Period, filter, name)` | `pg.Exclusion(pg.Equal(x => x.A).Equal(x => x.B).Overlaps(x => x.Period), where: x => …, name: "…")` | No operations |
| `filter: "{Kind} <> 'draft'"`, a string with placeholders | `where: x => x.Kind != "draft"`, when the lambda renders the same text. See [Conditions](#conditions) | No operations, for a column that is not nullable |
| `HasExclusionConstraint(c => c.WithEquality(…).WithOverlaps(…))` | `pg.Equal(…).Overlaps(…)`, in the order written | No operations |
| `HasFilter(x => …)` on the builder | `where: x => …` | No operations |
| `HasName("…")` | `name: "…"` | No operations |
| No name | No `name:`: the default is `EX_{table}_{elements}`, as 5.x built it | No operations |
| `IsDeferrable(initiallyDeferred: true)` | `deferral: Deferral.InitiallyDeferred` | No operations |
| `IsDeferrable()` | `deferral: Deferral.InitiallyImmediate` | No operations |
| Not deferrable | No `deferral:`, which is `Deferral.NotDeferrable` | No operations |
| `WithExpression("lower(\"Code\")", "=")` | The SQL as it was, `pg.Equal(x => Sql.Raw<string>("lower(\"Code\")"))`, or a lambda, `pg.Equal(x => x.Code.ToLower())`. See [Expressions](#expressions) | No operations with the SQL as it was. With a lambda, when the text is the same |
| An element or a condition on a member of a value object, `x => x.Email.Value` | The same lambda when the converter is written as that member. With a converter a library generated, the property: `pg.Equal(x => x.Email)`. See [a member of a value object](#a-member-of-a-value-object) | No operations (`LegacyValueObjectHandoverTests`), with a snapshot written in the test in 5.x's form, not scaffolded by 5.x |
| `WithColumn("Column", "-\|-")`, any other operator | `.WithUncheckedOperator(x => x.Column, "-|-")` after another element, `pg.WithUncheckedOperator(x => x.Column, "-|-")` as the first. The database checks the operator when the migration is applied | Not in the fixture |
| `WithOverlaps(x => x.Period)`, or `x => x.Period` as the range, over a range of CodoMetis.ValueRanges | `.WithUncheckedOperator(x => x.Period, "&&")` after another element, `pg.WithUncheckedOperator(x => x.Period, "&&")` as the first: `pg.Overlaps` takes Npgsql's own ranges. See [the README](../README.md#ranges-of-codometisvalueranges) | No operations (`A_5x_snapshot_against_the_same_constraint_over_a_DateRange_is_no_operations`, `A_5x_snapshot_with_the_range_alone_or_first_against_the_starting_form_is_no_operations`), with snapshots written in the tests in 5.x's form, not scaffolded by 5.x |
| `UseMethod("spgist")`, one element | `pg.SpGistExclusion(x => x.Period)`, with `where:`, `deferral:` and `name:` as on `pg.Exclusion`. It takes one of Npgsql's ranges. For any other operand, such as a range of CodoMetis.ValueRanges, write the value with `DeclarePostgresUnchecked`: `new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps))` | No operations, both ways (`The_SP_GiST_constraint_of_5x_declared_with_the_factory_is_no_operations_both_ways`) |
| `UseMethod("gist")` | `pg.Exclusion(…)`, which is GiST | No operations |
| `UseMethod("btree")`, `"hash"`, `"gin"`, `"brin"`, or SP-GiST with more than one element | Refused: the snapshot is not read. PostgreSQL cannot back an exclusion constraint with these, or it is a unique constraint. Remove it in the 5.x project first, apply that migration, and keep it by hand-written SQL afterwards | Refused |
| Every element compared by `=` | Refused, in the snapshot and in the model: that is a unique constraint. Replace it with a unique index in the 5.x project first | Refused |
| On a type of a TPC hierarchy that has derived types | Declare it on the same type: SchemaKit creates it in that type's table and in the table of every derived type, under the names 5.x gave the copies (`ex_rental`, `ex_rental_car_rentals`). A snapshot scaffolded before 5.5.0 is refused: update to 5.6 first, add a migration, which creates the copies, and apply it | No operations |
| On a derived type that shares its table with its base type | Declare it on the base type: the same constraint, and no operations. Where it reads a column only the derived type has, name that column through the derived type: `pg.Equal(x => ((Stay)x).GuestId)`, or `(x as Stay)!.GuestId` | Refused on the derived type. On the base type, no operations, both ways (`A_5x_snapshot_with_the_objects_on_the_derived_type_is_the_model_on_the_base_type_both_ways`), with a snapshot written in the test in 5.x's form, not scaffolded by 5.x |
| A filter that reads binary data or a collection in a JSON document, `{Details.Seal} = '…'` | Refused: 5.x compared the member's text, and a declaration reads the member as Npgsql's queries do. Remove the constraint in the 5.x project first; declare it afterwards with the condition as SQL, `where: x => Sql.Raw<bool>("…")` | Refused |
| An element on a member of a JSON document, in a snapshot scaffolded before 5.4.0 | Refused: update to 5.6 first and apply the migration it scaffolds | Refused |
| `UseBtreeGist()` | `modelBuilder.HasPostgresExtension("btree_gist")`, EF Core's own. Without it, the migration that first needs `btree_gist` writes `CREATE EXTENSION IF NOT EXISTS btree_gist` | |
| `SuppressTemporalExtensionAutoInjection()` | `modelBuilder.SuppressExtensionCreation()`, which sets the same annotation | |
| `GetDeclaredExclusionConstraints()`, `GetExclusionConstraints()` | `entityType.GetDeclarations<PgExclusion>()`, on the declaring type | |
| `FindExclusionConstraint(name)` | `entityType.FindDeclaration<PgExclusion>(name)` | |
| `AddExclusionConstraintFilter(…)` | `entityType.Redeclare<PgExclusion>(ex => ex.AndWhereUnchecked(…))`, with the condition as a value from `PgSchema.Where`: [a condition a convention adds](#a-condition-a-convention-adds) | No operations |
| `ExclusionConstraintDeclaration`, `ExclusionPartDefinition`, `ExclusionConstraintDefinition` | `PgExclusion`, `ExclusionElement` | |
| `NpgsqlExclusionAnnotations.Constraints` | Not public. The snapshot's `CustomExclusion:Constraints` is read; in the context's own model it is refused | |

### Expressions

5.x had no lambda for an element: an expression was SQL text, written by hand. You have two ways
to move one.

**Keep the SQL.** Put the text into `Sql.Raw<T>` inside the lambda, as it was:
`pg.Equal(x => Sql.Raw<string>("lower(\"Code\")"))`. The migration has no operations
(`An_expression_of_5x_kept_as_SQL_is_no_operations`), whatever the SQL is. `T` is what the expression evaluates to. The
[README](../README.md#sql-you-write-yourself) has the details.

**Write a lambda.** SchemaKit writes the expression as Npgsql's queries spell it, so PostgreSQL
can use the constraint's index for the same expression in a query. It is the same constraint as
5.x's, but the diff compares what is stored, so the two diff to nothing only when the text is the
same:

- `WithExpression("lower(\"Code\")", "=")` against `pg.Equal(x => x.Code.ToLower())`: the column
  `Code` has a capital, Npgsql quotes it, the text is `lower("Code")` on both sides, and the
  migration has no operations. That is the fixture's case.
- `WithExpression("lower(\"code\")", "=")` against `pg.Equal(x => x.Code.ToLower())` on a column
  named `code`: Npgsql writes a lower-case name bare, so the lambda renders `lower(code)`, and the
  migration drops the constraint and creates it again. Written as `lower(code)` in 5.x, it moves
  with no operations.

## Indexes

### The model, before and after

Every index 5.x declared has a declaration here that is the same index in the database. The 5.x
calls below are taken from the fixture's model, `test/Fixtures/ComplexIndexes5x/Generator/Indexes.cs`,
which holds 32 indexes of every kind; the published 5.6.0 scaffolded its snapshot.

```csharp 5.x
account.ComplexProperty(x => x.Contact, contact =>
{
    contact.Property(x => x.City).HasComplexIndex();
    contact.Property(x => x.Phone).HasComplexIndex(isUnique: true, filter: "{DeletedOn} IS NULL", indexName: "ux_account_phone");
});

account.HasComplexIndex(x => x.Email, isUnique: true, filter: "\"DeletedOn\" IS NULL", indexName: "ux_account_email_active");
account.HasComplexCompositeIndex(x => new { x.Kind, Rank = DbOrder.Desc(x.Rank), Score = DbOrder.NullsFirst(x.Score) });
account.HasComplexCompositeIndex(x => new { x.Title, x.Nick }, idx => idx
    .UseCollation("C", "")
    .HasStorageParameter("fillfactor", 70)
    .IncludeProperties("Rank", "Contact.City"));
account.HasComplexIndex(x => x.Nick, idx => idx.IsUnique().AreNullsDistinct(false).HasOperators("text_pattern_ops").HasName("ux_account_nick"));
account.HasComplexIndex(x => x.Tags, idx => idx.UseGin());

account.HasExpressionIndex("lower(\"Email\")");
account.HasExpressionIndex(x => x.Title.ToLower(), isUnique: true);
account.HasComplexIndex(x => x.Kind, x => x.DeletedOn == null, indexName: "ix_account_kind_live");

account.HasComplexIndex(x => x.Prefs.Level, isUnique: true, indexName: "ux_account_level");
account.HasComplexIndex(x => x.Payload, idx => idx.UseGin().HasOperators("jsonb_path_ops"));
```

```csharp
modelBuilder.Entity<Account>().DeclarePostgres(pg =>
[
    pg.BTree(x => x.Contact.City),
    pg.Unique(x => x.Contact.Phone, where: x => x.DeletedOn == null, name: "ux_account_phone"),

    pg.Unique(x => x.Email, where: x => Sql.Raw<bool>("\"DeletedOn\" IS NULL"), name: "ux_account_email_active"),
    pg.BTree([pg.Key(x => x.Kind), pg.Key(x => x.Rank).Desc(), pg.Key(x => x.Score).NullsFirst()]),
    pg.BTree(
        [pg.Key(x => x.Title).Collate("C"), pg.Key(x => x.Nick)],
        include: [x => x.Rank, x => x.Contact.City],
        fillFactor: 70),
    pg.Unique([pg.Key(x => x.Nick).Ops(BTreeOpClass.TextPatternOps)], nullsDistinct: false, name: "ux_account_nick"),
    pg.Gin(x => x.Tags),

    pg.BTree(x => Sql.Raw<string>("lower(\"Email\")")),
    pg.Unique(x => x.Title.ToLower()),
    pg.BTree(x => x.Kind, where: x => x.DeletedOn == null, name: "ix_account_kind_live"),

    pg.Unique(x => x.Prefs.Level, name: "ux_account_level"),
    pg.Gin(x => x.Payload, GinOpClass.JsonbPathOps),
]);
```

With the model declared this way, `migrations add` scaffolds an empty migration and the snapshot
changes to SchemaKit's format. `LegacyIndexHandoverTests` holds that for all 32 indexes of the
fixture, in both directions. `LegacyIndexHandoverLiveTests` builds a database with the SQL that
5.6.0 itself wrote and compares its indexes with what `EnsureCreated()` creates for the model above.

### Call by call

| 5.x | SchemaKit |
|---|---|
| `HasComplexIndex()` on a property of a complex type | `pg.BTree(x => x.Contact.City)` on the entity type: every index is declared there |
| `HasComplexIndex(x => x.A, isUnique: true, …)` | `pg.Unique(x => x.A, …)` |
| `HasComplexCompositeIndex(x => new { x.A, x.B })` | `pg.BTree([pg.Key(x => x.A), pg.Key(x => x.B)])` |
| `DbOrder.Desc(x.A)`, `DbOrder.NullsFirst(x.A)`, `DbOrder.NullsLast(x.A)` | `pg.Key(x => x.A).Desc()`, `.NullsFirst()`, `.NullsLast()` |
| `indexName:`, `HasName(…)` | `name:` |
| `filter:` with SQL, `HasFilter(string)` | `where: x => Sql.Raw<bool>("…")` with the SQL as it was, or the condition as a lambda |
| a filter as a lambda, `HasFilter<TEntity>(…)` | `where:` |
| `UseGin()`, `UseGist()`, `UseBrin()`, `UseHash()`, `UseSpGist()` | `pg.Gin(…)`, `pg.Gist(…)`, `pg.Brin(…)`, `pg.Hash(…)`, `pg.SpGist(…)` |
| `HasOperators("text_pattern_ops")` | `pg.Key(…).Ops(BTreeOpClass.TextPatternOps)`, or `new BTreeOpClass("…")` for a class of an extension, with `{ Schema = "…" }` where the extension is in a schema of its own: for `"extensions.gin_trgm_ops"`, `new GinOpClass("gin_trgm_ops") { Schema = "extensions" }` |
| `UseCollation("C", "")` | `pg.Key(…).Collate("C")` on the key it belongs to |
| `IncludeProperties("Rank")` | `include: [x => x.Rank]` |
| `AreNullsDistinct(false)` | `nullsDistinct: false` on `pg.Unique` |
| `IsCreatedConcurrently()` | `concurrently: true` |
| `HasStorageParameter("fillfactor", 70)` | the method's own parameter: `fillFactor: 70`, `deduplicateItems:`, `buffering:`, `fastUpdate:`, `pendingListLimit:`, `pagesPerRange:`, `autosummarize:` |
| `HasExpressionIndex("lower(\"Email\")")` | `pg.BTree(x => Sql.Raw<string>("lower(\"Email\")"))` with the SQL as it was, or the expression as a lambda: `pg.BTree(x => x.Email.ToLower())` |
| `HasExpressionIndex(x => x.Title.ToLower())` | `pg.BTree(x => x.Title.ToLower())` |
| `HasComplexIndex(x => x.Prefs.Level)` on a member of a JSON document | `pg.BTree(x => x.Prefs.Level)` |
| `HasExpressionIndex(x => x.Email.Value.ToLower())` on a member of a value object | The same lambda when the converter is written as that member. With a converter a library generated, `pg.BTree(x => Sql.Raw<string>("lower({Email})"))`: [a member of a value object](#a-member-of-a-value-object) |

### Good to know

- **Declare each index before you run `migrations add`.** An index the snapshot holds and the
  model does not declare is dropped by the next migration, by its name. That is the same for any
  index you remove.
- **A name you did not state stays the same.** 5.x named an index `IX_{table}_{parts}`, and a
  declaration here gets the same default name, for a column, an expression and a member of a JSON
  document alike. The live test compares the names in the catalog.
- **SQL you gave 5.x stays SQL.** Put it into `Sql.Raw<T>` inside the lambda, as it was:
  `filter: "\"DeletedOn\" IS NULL"` becomes `where: x => Sql.Raw<bool>("\"DeletedOn\" IS NULL")`,
  and `HasExpressionIndex("lower(\"Email\")")` becomes
  `pg.BTree(x => Sql.Raw<string>("lower(\"Email\")"))`. The migration stays empty, whatever the
  SQL is: the sample above is written that way. A `{Property}` in a 5.x filter stays as it is. The
  [README](../README.md#sql-you-write-yourself) says what `T` is for.
- **You can write a lambda instead.** `where: x => x.DeletedOn == null` and
  `pg.BTree(x => x.Email.ToLower())` are the same two indexes, and PostgreSQL can use an index on a
  lambda for the same expression in a query. When the lambda becomes the SQL you wrote, the
  migration stays empty (`SQL_of_5x_declared_as_the_lambda_that_becomes_it_is_no_operations`).
  When it becomes other SQL for the same thing, the next migration rebuilds that index once.
- **Applying 5.x's migrations to a new database** works for an index on columns, and from
  `preview.3` for an index on an expression or with `NULLS FIRST` or `NULLS LAST` too. SchemaKit
  creates such an index with the statement 5.x's own SQL generator wrote for it, and you change
  nothing in the migration (`LegacyIndexReplayLiveTests`).
  [Migrations 5.x scaffolded](#migrations-5x-scaffolded) says what is still rejected, such as an
  index built `CONCURRENTLY` in an idempotent script.

### What a declaration here cannot say

`migrations add` fails and names the index when the snapshot holds one of these. Unless another
way is given, remove the index from the model and add a migration while the project is still on
5.x, then declare its replacement here.

- **A date or a time in a JSON document.** 5.x indexed such a member as text. A declaration reads
  it through the cast a query uses, which PostgreSQL does not take in an index.
- **`AreNullsDistinct(false)` on an index that is not unique.** PostgreSQL keeps the setting, and
  only `pg.Unique` has it here.
- **A storage parameter the access method does not have,** or an option that is none of Npgsql's.
- **An order on a key of an index that is not a B-tree.**
- **A snapshot from before 5.4.0 with an index on a member of a JSON document, or on an
  expression without a name.** 5.x wrote both differently then. Move to 5.6.0 first and apply the
  migration it scaffolds.
- **A snapshot from before 5.5.0 with an index on a TPC type that has derived types.** The index
  was in that type's table alone. Move to 5.6.0 first, as above.

## Indexes on SQL Server

A project on `EFCore.ComplexIndexes.SqlServer` moves to the SQL Server package. Swap the packages
and the registration:

| Remove | Add |
|---|---|
| `EFCore.ComplexIndexes`, `EFCore.ComplexIndexes.SqlServer` | `CodoMetis.EFCore.SchemaKit.SqlServer` `11.0.0-preview.6` |

```csharp 5.x
options.UseSqlServer(connectionString).UseSqlServerComplexIndexes();
```

```csharp
options.UseSqlServer(connectionString, o => o.UseSchemaKit());
```

With a service provider of your own, add `AddEntityFrameworkSchemaKitSqlServer()` after
`AddEntityFrameworkSqlServer()`, in place of `AddSqlServerComplexIndexes()`, and call
`UseInternalServiceProvider` before `UseSqlServer`.

### Each index, before and after

The 5.x calls below come from the fixture's model,
`test/Fixtures/ComplexIndexes5xSqlServer/Generator/Indexes.cs`, which holds 29 indexes. The
published 5.6.0 scaffolded its model snapshot and its migration. A clustered index there,
`cx_ledger`, becomes `ss.Clustered(…)` with the same options.

```csharp 5.x
account.ComplexProperty(x => x.Contact, contact =>
{
    contact.Property(x => x.City).HasComplexIndex();
    contact.Property(x => x.Phone).HasComplexIndex(isUnique: true, filter: "{DeletedOn} IS NULL", indexName: "ux_account_phone");
});

account.HasComplexIndex(x => x.Email, isUnique: true, filter: "[DeletedOn] IS NULL", indexName: "ux_account_email_active");
account.HasComplexCompositeIndex(x => new { x.Kind, Rank = DbOrder.Desc(x.Rank) });
account.HasComplexIndex(x => x.Nick, isUnique: true, indexName: "ux_account_nick");
account.HasComplexCompositeIndex(x => new { x.Kind, x.Nick, x.Score }, isUnique: true);
account.HasComplexCompositeIndex(x => new { x.Title, x.Nick }, idx => idx
    .IncludeProperties("Rank", "Contact.City")
    .HasFillFactor(70)
    .UseDataCompression(DataCompressionType.Page)
    .IsCreatedOnline()
    .SortInTempDb());
```

```csharp
modelBuilder.Entity<Account>().DeclareSqlServer(ss =>
[
    ss.Nonclustered(x => x.Contact.City),
    ss.Nonclustered(x => x.Contact.Phone, unique: true, where: x => Sql.Raw<bool>("{DeletedOn} IS NULL"), name: "ux_account_phone"),

    ss.Nonclustered(x => x.Email, unique: true, where: x => Sql.Raw<bool>("[DeletedOn] IS NULL"), name: "ux_account_email_active"),
    ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Rank).Desc()]),
    ss.Nonclustered(x => x.Nick, unique: true, where: x => x.Nick != null, name: "ux_account_nick"),
    ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Nick), ss.Key(x => x.Score)], unique: true, where: x => x.Nick != null && x.Score != null),
    ss.Nonclustered(
        [ss.Key(x => x.Title), ss.Key(x => x.Nick)],
        include: [x => x.Rank, x => x.Contact.City],
        fillFactor: 70,
        compression: Compression.Page,
        online: true,
        sortInTempDb: true),
]);
```

With the model declared this way, `migrations add` writes a migration with no operations, and the
model snapshot changes to SchemaKit's format. `LegacyIndexHandoverTests` of the SQL Server package
holds that for all 29 indexes of the fixture, in both directions. `LegacyIndexHandoverLiveTests`
builds one database with the script 5.6.0 scaffolded and one with `EnsureCreated()` for the model
above, on SQL Server 2022, and compares their indexes.

### The condition 5.x added for you

From 5.5.0 on, 5.x gave a unique, nonclustered index without a condition of its own one more
condition: `IS NOT NULL` for each key whose column can be null. SQL Server then compares only the
rows that have a value, as EF Core does for its own unique indexes. The SQL Server package adds
no condition, so declare it:

- **One key:** `where: x => x.Nick != null`.
- **Several keys:** join them with `&&`, in the order of the keys: `where: x => x.Nick != null && x.Score != null`.
- **No key that can be null, a condition of its own, or a clustered index:** no condition. 5.x
  gave none either.

Without the condition, the first migration after the move drops each such index and creates it
again without the condition (`Without_the_filter_IS_NOT_NULL_the_indexes_5x_gave_it_are_rebuilt`),
and then two rows with the same value in a nullable key collide. A model snapshot from before
5.5.0 has indexes without the condition, and SchemaKit reads them that way.

### Call by call, on SQL Server

| 5.x | SchemaKit |
|---|---|
| `HasComplexIndex(…)`, `HasComplexCompositeIndex(…)` | `ss.Nonclustered(…)`, or `ss.Clustered(…)` with `IsClustered()` |
| `isUnique: true`, `IsUnique()` | `unique: true` |
| `DbOrder.Desc(x.A)` | `ss.Key(x => x.A).Desc()` |
| `indexName:`, `HasName(…)` | `name:` |
| `filter:` with SQL, `HasFilter(string)` | `where: x => Sql.Raw<bool>("…")` with the SQL as it was, or the condition as a lambda the package takes |
| `IncludeProperties("Rank")` | `include: [x => x.Rank]`, on a nonclustered index |
| `HasFillFactor(70)` | `fillFactor: 70` |
| `UseDataCompression(DataCompressionType.Page)` | `compression: Compression.Page` |
| `IsCreatedOnline()`, `SortInTempDb()` | `online: true`, `sortInTempDb: true` |
| `AddComplexIndexFilter("{LeftOn} IS NULL", index => index.IsUnique)` | `Redeclare<SqlServerIndex>` with `AndWhereUnchecked(SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{LeftOn} IS NULL")).Predicate)`, as in [a condition a convention adds](#a-condition-a-convention-adds) |

### Good to know on SQL Server

- **The migrations 5.x scaffolded stay as they are.** 5.x wrote EF Core's own `CreateIndex` with
  SQL Server's annotations, so EF Core's SQL generator applies them with SchemaKit too
  (`The_migration_5x_scaffolded_applies_through_SchemaKit_as_5xs_script_does`).
- **A default name stays the same.** 5.x named an index `IX_{table}_{columns}`, and so does the
  SQL Server package. An index on a TPC type keeps its stated name in each table, as with 5.x.
- **5.x's SQL stays SQL.** A filter of 5.x goes into `Sql.Raw<bool>` as it was. A lambda that
  SQL Server writes the same way is the same index, since SQL Server keeps a filter in one form.

`migrations add` fails and names the index when the model snapshot holds one of these. Remove the
index from the model and add a migration while the project is still on 5.x, then declare its
replacement here.

- **An index on an expression.** SQL Server indexes no expression. Index a computed column that
  is persisted instead.
- **A null order** (`DbOrder.NullsFirst`, `DbOrder.NullsLast`). SQL Server has none.
- **An option that is not SQL Server's,** or one of Npgsql's.
- **A fill factor outside 1 to 100, or a compression other than none, row and page.**
- **An included entry that is no property and no column.**
- **A clustered index with included columns or a condition.**
- **A property named twice:** as two keys, or as a key that is also included.
- **A snapshot from before 5.5.0 with an index on a TPC type that has derived types.** 5.x had
  the index in that type's table alone. Move to 5.6.0 first and apply the migration it writes.

## Conditions

A condition is a lambda over the entity, translated where it is written: a lambda with no
translation throws in `OnModelCreating`. The translator is 5.x's, ported with its rules.

Translated: comparisons (`==`, `!=`, `<`, `<=`, `>`, `>=`), `== null` and `!= null` as `IS NULL` and
`IS NOT NULL`, `&&`, `||`, `!`, boolean properties, `HasValue` and `Value` of a nullable, and on the
operands property paths, `ToLower`, `ToUpper`, `Trim`, `TrimStart`, `TrimEnd`, `Substring`,
`Replace`, `Length`, `+` on strings, `??`, and constants of strings, booleans, characters and
numbers.

A comparison that can be null is written as EF Core writes it, so that the constraint holds for the
rows C# says: `x.Tag != "blocked"` on a nullable column is
`("Tag" <> 'blocked' OR "Tag" IS NULL)`. A 5.x string filter `{Tag} <> 'blocked'` leaves those rows
out. The two are different conditions, and the first migration after the move drops the
constraint and creates it again. `x.Tag != null && x.Tag != "blocked"` covers the rows 5.x's
condition covered, and is rebuilt too, since its text is not 5.x's.

A property compared with a value is written as the column stores that value, which the model
says: an enum as its number or, with `HasConversion<string>()`, its name; a property with a value
converter through the converter; a `bool` stored as text as that text; a `DateTime` and a `Guid` as
the provider writes them. Whether a column can be null is the model's answer too, so `IsRequired()`
and `IsRequired(false)` count, not only the `?` in C#. The model is asked when it is finalized, so
it does not matter whether a property is configured before or after the declaration.

A `float` is written as the double it is: `x.Ratio == 0.1f` is `"Ratio" = 0.10000000149011612`.
5.x wrote `0.1`, which PostgreSQL compares with a `real` column as double precision, and which
no row that holds `0.1f` meets. The first migration after the move drops such an object and
creates it again. A float that its shortest digits hold exactly, such as `5.5f`, is written as
5.x wrote it ([#127](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/127)).

An integer column compared with a wider integer type is cast as EF Core's query casts it:
`x.Count == 5L` on an `int` casts `"Count"` to `bigint` before it compares, where 5.x wrote
`"Count" = 5`. Both
select the same rows, but PostgreSQL uses a partial index only for a query whose condition it can
prove from the index's, and it does not look through the cast EF Core's query has. The first
migration after the move drops such an object and creates it again. Where the two types have one
store type, as `byte` and `short` on PostgreSQL, nothing changes
([#125](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/125)).

You can also compare [the member a converter stores](#a-member-of-a-value-object) with a value.

Refused when the model is finalized, since only the model knows:

- `<`, `<=`, `>` or `>=` on a property with a value converter that may store values in another
  order: one that stores text, and one written by hand that computes what it stores, such as
  `HasConversion(v => -v, v => -v)`, where `x.Score > 5` would be `"Score" > -5`. Compare it with
  `==` or `!=`, or write the order of what is stored as SQL, `Sql.Raw<bool>("{Score} < -5")`. A
  converter that stores the property as a wider number, `HasConversion<long>()`, keeps the order
  ([#315](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/315));
- a value the column's type cannot hold, such as a `DateTime` that is not UTC for a
  `timestamp with time zone`.

Refused where the lambda is written, each with a message that says why:

- a comparison of two enum properties;
- a `DateTime`, a `Guid` or any other value without a literal of its own anywhere but in a
  comparison with a property;
- a member of a scalar that the model does not map, such as `x.Start.Year`;
- a conversion that changes the value, such as `(int)x.Amount == 2`, or `x.Count > 2.5` on an
  integer, where the compiler converts the property
  ([#103](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/103)). Compare the
  property with a value of its own type, `x.Amount == 2m`. 5.x left such a conversion out and stored
  `{Amount} = 2`;
- a method outside the list above.

### A condition a convention adds

In 5.x a loop could give the indexes and constraints of an entity type one more condition after
they were declared, for entity types it knew only when it ran:

```csharp 5.x
foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("DeletedOn") is not null))
{
    entityType.AddComplexIndexFilter("{DeletedOn} IS NULL", index => index.IsUnique);
    entityType.AddExclusionConstraintFilter("{DeletedOn} IS NULL");
}
```

Here the condition is a value, and `Redeclare` adds it to each declaration:

```csharp
var live = PgSchema.Where<object>(x => Sql.Raw<bool>("{DeletedOn} IS NULL")).Predicate;
foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("DeletedOn") is not null))
{
    entityType.Redeclare<PgIndex>(index => index is PgIndex.BTree { Unique: not null } ? index.AndWhereUnchecked(live) : index);
    entityType.Redeclare<PgExclusion>(exclusion => exclusion.AndWhereUnchecked(live));
}
```

- The condition is written once, for no entity type in particular: `object` is enough, since the
  SQL names the property by its path. `{DeletedOn}` is the column of that property on each entity
  type the condition is added to, and the property can be a shadow property.
- `PgSchema.Where` returns a condition that knows its entity type. The loop knows none when you
  compile it, and `Redeclare` hands you each declaration as it is stored. So the loop takes the
  stored condition, `.Predicate`, and adds it with `AndWhereUnchecked`. The name says what you
  give up: nothing checks at compile time that the condition fits the entity type. Where you
  know the entity type, write `pg.BTree(…).AndWhere(…)` in `DeclarePostgres`. A condition
  written for another entity type does not compile there
  (`A_condition_made_for_another_entity_type_does_not_compile`).
- A condition you already hold as a `Predicate`, like `live`, also goes onto what `pg` hands
  out: `pg.BTree(x => x.Number, where: x => x.PaidOn == null).AndWhereUnchecked(live)`. It
  joins `live` to the index's own condition, as `AndWhere` does, and you get the index back in
  its own type. `Map(d => d with { Where = live })` replaces the index's own condition instead,
  so the index covers other rows
  (`A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it`).
- Run the loop after the declarations it is for. It changes what is declared when it runs.
- `Redeclare` returns how many declarations it changed, as 5.x's two calls did.
- `AndWhereUnchecked` does not add a condition that is the declaration's last one already, so a
  loop that runs twice changes nothing the second time.
- The first migration after the move has no operations, for a declaration without a condition of
  its own and for one that has one, written as SQL or as a lambda. 5.x stored
  `(its own) AND (the convention's)`, and `AndWhereUnchecked` writes the same. `LegacyConventionHandoverTests`
  holds it against a snapshot 5.6.0 scaffolded, and `LegacyConventionLiveTests` compares the catalog
  with the database 5.6.0's script builds, on both servers.

## A member of a value object

In 5.x a lambda could go one step past a property with a value converter, to a member of the value
object. `x.Email.Value` was the `Email` column whenever the converter stored a value of the
member's type:

```csharp 5.x
member.HasExpressionIndex(x => x.Email.Value.ToLower(), isUnique: true, indexName: "ux_member_email");
member.HasComplexIndex(x => x.Email.Value, isUnique: true);
member.HasComplexIndex(x => x.Kind, x => x.Email.Value != "nobody@example.org", indexName: "ix_member_kind");
member.HasExclusionConstraint(x => x.Email.Value, x => x.During);
```

**When you wrote the converter as that member,** `HasConversion(x => x.Value, …)`, every lambda
above stays as it is: `pg.Unique(x => x.Email.Value.ToLower(), name: "ux_member_email")`.

**When a library generated the converter,** it often calls a method to read the value, and you
cannot write it another way. SchemaKit then has nothing that says which member the column holds,
and the lambda through `Value` throws (`InvalidOperationException`): "The path 'Email.Value' on
Member goes past the property 'Email' to 'Value'. …" Name the property in place of its member:

```csharp
modelBuilder.Entity<Member>().DeclarePostgres(pg =>
[
    // An expression over the member: SQL with the property's path.
    pg.Unique(x => Sql.Raw<string>("lower({Email})"), name: "ux_member_email"),

    // The member by itself: the property.
    pg.Unique(x => x.Email),

    // The member compared with a text: the property compared with a value of its own type.
    pg.BTree(x => x.Kind, where: x => x.Email != new EmailAddress("nobody@example.org"), name: "ix_member_kind"),

    pg.Exclusion(pg.Equal(x => x.Email).Overlaps(x => x.During)),
]);
```

Each of the four is the object 5.x created, and the first migration after the move has no
operations for it. `LegacyValueObjectHandoverTests` holds that in both directions, against a
snapshot written in the test in 5.x's form, not one 5.x scaffolded.

Good to know:

- **Do this only when the column holds exactly that member.** SchemaKit cannot check it for a
  converter that calls a method. `x.Email.Domain` is a part of the column, and an index on
  `{Email}` would be an index on the whole address. 5.x went by the member's type alone and built
  that index without an error
  ([#222](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/222)).
- **`{Email}` is the property, not a column name.** SchemaKit writes the column for it. The
  [README](../README.md#sql-you-write-yourself) says what `T` is for, and what SQL you write
  yourself costs: SchemaKit does not check it, and a renamed column rebuilds the index.
- **A condition stays a lambda.** The property's converter writes the value you compare with, so
  the condition is the text 5.x stored.
- **A name you did not state stays the same.** The default name is built from the column, for
  `lower({Email})` as it was for `lower({Email.Value})`.
- **Where it fails.** A condition through the member fails when your model is built, so the
  application fails too. A key or an element through the member fails in `migrations add`.
- **A value object that can be null.** When the value object is a struct and the property is
  nullable, C# reads the member through the nullable's own `Value`: `x.Nick!.Value.Value`. That
  is the `Nick` column, in a key and in a condition. A comparison also keeps the rows where the
  property is null: `x.Nick!.Value.Value != "none"` is `("Nick" <> 'none' OR "Nick" IS NULL)`.
  EF Core writes the same SQL when your query compares the property with a value of its own
  type. On such a property, write the converter as `HasConversion(x => x!.Value.Value, …)`, or
  pass a `ValueConverter` over the struct (`ModelFactsBindingTests`).
- **A member that is an enum.** You can compare it with an enum value, with `==`, `!=`, `<`,
  `<=`, `>` or `>=`. SchemaKit writes the value as the column stores it: the enum's number.
  When a library generated the converter, or the column stores the enum's name, your model
  fails to build (`InvalidOperationException`). For `==` and `!=`, compare the property with a
  value of its own type, as in the sample above (`ModelFactsBindingTests`). An order has no
  lambda on the property: write it as SQL with the property's path, such as
  `Sql.Raw<bool>("{Grade} > 0")` (`RefusalAdviceTests`).
- **A converter that changes the member.** `HasConversion(x => (int)x.Value, …)` over a
  `decimal` stores another value than the member, so the column does not hold it. Your model
  fails to build when a condition reads the member (`InvalidOperationException`), and
  `migrations add` fails for a key. Name the property, as in the sample above. The property's
  converter then writes the value you compare with: a rating of 2.5 is `"Rating" = 2`, which
  is what EF Core's query writes. A converter that keeps every value keeps the lambda: to
  `Nullable<T>`, from an integer type to a wider one or to `decimal`, and of an enum to the
  number its column holds (`ConvertedMemberTests`).
- **A lambda for an expression over the property** is not there yet:
  [#266](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/266).

## Migrations 5.x scaffolded

They stay, and SchemaKit's SQL generator applies them to a new database:

- **Exclusion constraints** are SQL operations in a migration 5.x scaffolded, and apply as they are.
  `LegacyHandoverLiveTests` applies the fixture's migration, as 5.6.0 scaffolded it, on both
  servers.
- **An index with an expression, or with `NULLS FIRST`/`LAST`,** is a `CreateIndex` with the
  annotation `CustomIndex:IndexParts` in a migration 5.x scaffolded, whichever 5.x version
  scaffolded it, and only 5.x's own SQL generator wrote it. From `11.0.0-preview.3` it is applied
  as the statement that generator wrote; `preview.2` refuses it. You change nothing in the
  migration. `LegacyIndexReplayTests` holds the script of two such migrations against the script
  the published 5.6.0 wrote for them, up and down, and `LegacyIndexReplayLiveTests` the catalog
  on both servers. The statement is 5.6.0's. 5.x versions before 5.0.0 wrote such an index
  without `DESC` and without a null order, so a database you applied back then has it without
  them, and one built from the same migration now has them, as it would with 5.6.0.
  One more thing differs: `migrations script --idempotent` is refused for a
  migration with such an index built `CONCURRENTLY`. 5.6.0 wrote the statement into a `DO`
  block of that script, where PostgreSQL refuses it (25001).
- **A temporal constraint as 5.0.1 and earlier scaffolded it is refused, not replayed** as
  something else ([#110](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/110)):
  a temporal unique constraint and a temporal foreign key with its period annotations. Npgsql's
  generator would write a plain unique constraint under the temporal one's name, and the
  migration would apply. The message names the operation and what 5.x wrote for it; apply such a
  migration with 5.x, or replace the operation in the migration with `migrationBuilder.Sql(…)`
  of that statement. Replaying them is
  [#28](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/28).

## Check the database after the move

Your model now declares with SchemaKit what 5.x created. `VerifySchemaKitAsync` tells you whether
the database 5.x migrated holds exactly that:

```csharp
using CodoMetis.EFCore.SchemaKit;
using Microsoft.EntityFrameworkCore;

public static class AfterTheMove
{
    public static async Task<bool> HoldsWhatTheModelDeclaresAsync(DbContext context)
    {
        var report = await context.Database.VerifySchemaKitAsync();
        foreach (var verified in report.NotPresent)
            Console.WriteLine(verified);

        return report.IsClean;
    }
}
```

It reads the database's catalog, so it does not depend on the snapshot or on the migrations
history. Run it against a copy of each database you keep. The
[README](../README.md#check-what-the-database-holds) says what each finding means and what the
check needs on the server.

`PgShadowLiveTests` runs it on databases that 5.x built, on PostgreSQL 16 and 18:

- **The 32 indexes** that the script of the published 5.6.0 creates: every one is `Present` for
  the model declared here.
- **The five exclusion constraints** of the migration 5.6.0 scaffolded: every one is `Present`.
- **A condition a convention added:** with the loop of
  [A condition a convention adds](#a-condition-a-convention-adds) the database is clean. Without
  the loop, nine indexes and constraints are `Different`, each in its condition.

## What cannot move yet

A model snapshot that holds a 5.x annotation nothing in `preview.3` reads is refused at the first
diff, whatever the model declares
([#93](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/93)). Passed over, its
objects would be created a second time, or never dropped. Such a project stays on 5.x until the
preview that reads it:

| The snapshot holds | Comes with |
|---|---|
| Indexes, on SQLite: `CustomIndex:CompositeIndexes`, or `CustomIndex:IsIndexed` on a property | No SchemaKit package for SQLite yet |
| Indexes on SQL Server, with a context wired without the SQL Server package | Wire it as [above](#indexes-on-sql-server) |
| Temporal constraints, with a context wired without the PostgreSQL package: `CustomTemporal:Constraints` | Wire it as [above](#the-wiring) |
| Temporal foreign keys: `CustomTemporal:ForeignKeys` | [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478) |
| Exclusion constraints, with a context wired without the PostgreSQL package | Wire it as [above](#the-wiring) |

## Every other 5.x entry point

Where each goes: **native**, the EF Core 11 or Npgsql 11 API named; **later**, a SchemaKit form in
a later preview, with its issue; **dropped**, no replacement on purpose.

### An index on EF Core's own `HasIndex`

You can also move a 5.x index to EF Core's and Npgsql's own index API instead of SchemaKit. For
an index that API can say, you get the same DDL and the same name as 5.x, a default name
included:

```csharp
var account = modelBuilder.Entity<Account>();
account.HasIndex(x => x.Email, "ux_account_email_active").IsUnique().HasFilter("\"Nick\" IS NOT NULL");
account.HasIndex(x => new { x.Kind, x.Rank }).IsUnique();            // EF Core's default name, which is 5.x's
account.HasIndex(x => x.Nick, "ux_account_nick").IsUnique().HasOperators("text_pattern_ops").AreNullsDistinct(false);
account.HasIndex(x => x.Kind, "ix_account_kind_hash").HasMethod("hash");
```

The first migration after the move still drops each moved index and creates it again. SchemaKit
reads the 5.x index out of your model snapshot and drops it, and EF Core creates its own, which it
does not know is there already. The new index is the same as the old one. The table is locked
against writes while it is built, so for a large table run that migration when you can afford the
wait, or keep the index on SchemaKit. `NativeIndexHandoverTests` holds both: the operations in each
direction, and that EF Core's statements are the ones 5.x's indexes have
([#346](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/346)).

An index on an expression, or on a member of a complex property or a JSON document, has no form
in that API: keep it on SchemaKit.

### A temporal constraint on Npgsql's `WithoutOverlaps()`

SchemaKit has no temporal constraint of its own. You move a 5.x temporal constraint to Npgsql's
key:

```csharp 5.x
modelBuilder.Entity<Tariff>().HasTemporalConstraint(x => x.ProductId, x => x.Valid);
```

```csharp
options.UseNpgsql(connectionString, o => o.UseSchemaKit().SetPostgresVersion(18, 0));

modelBuilder.Entity<Tariff>().HasAlternateKey(x => new { x.ProductId, x.Valid }).WithoutOverlaps();
```

The first migration after the move drops 5.x's constraint and creates Npgsql's under the same
name:

```sql
ALTER TABLE "Tariff" DROP CONSTRAINT "AK_Tariff_ProductId_Valid";
CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE;
ALTER TABLE "Tariff" ADD CONSTRAINT "AK_Tariff_ProductId_Valid" UNIQUE ("ProductId", "Valid" WITHOUT OVERLAPS);
```

SchemaKit reads 5.x's constraint out of your model snapshot and drops it. EF Core then creates its
own key, which it does not know is there already. The statement is the one 5.x wrote, and the
default name is the one 5.x gave. Npgsql adds `btree_gist` to your model for the key, and 5.x's
snapshot does not have it, so EF Core writes it too. A database 5.x built has the extension
already. Down drops EF Core's key and creates 5.x's constraint again as 5.x wrote it.
`TemporalHandoverTests` holds the statements in both directions. On PostgreSQL 18,
`TemporalHandoverLiveTests` builds a database with the migration the published 5.6.0 scaffolded
and applies the move to it. The catalog is then the one `EnsureCreated()` builds, and the table
rejects an overlapping period before and after. Down leaves the catalog 5.x built.

The table is locked against writes while the constraint is built again, so for a large table run
that migration when you can afford the wait.

With the native key, the period and the keys can no longer change on a row (below). For a period
that has to change, declare an exclusion constraint instead:

```csharp
modelBuilder.Entity<Tariff>().DeclarePostgres(pg =>
[
    pg.Exclusion(pg.Equal(x => x.ProductId).Overlaps(x => x.Valid), name: "AK_Tariff_ProductId_Valid"),
]);
```

The first migration then drops 5.x's constraint and adds
`EXCLUDE USING gist ("ProductId" WITH =, "Valid" WITH &&)` under the same name. The table rejects
the same overlaps. `TemporalHandoverTests` and `TemporalHandoverLiveTests` hold both.

**Good to know**

- **Npgsql needs `SetPostgresVersion(18, 0)`.** Without it, Npgsql throws when it builds the model
  and says that `WITHOUT OVERLAPS` requires PostgreSQL 18.
- **The period and the keys can no longer change.** They are now an EF Core key, and EF Core
  throws on `SaveChanges` when a key property of a tracked row changes ("The property
  'Tariff.Valid' is part of a key and so cannot be modified"). 5.x's period was an ordinary
  column. The exclusion constraint above keeps it one.
- **A multirange period has no native key.** Npgsql throws when it builds the model. An exclusion
  constraint takes a multirange.
- **Read the first migration.** If you delete `HasTemporalConstraint` and declare nothing in its
  place, the migration only drops the constraint, and the table accepts overlapping periods from
  then on. Whether `migrations add` should reject that is
  [#479](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/479).
- **A temporal constraint on a TPC type with derived types is rejected.** The message says how to
  move it with 5.x first.
- **A temporal foreign key keeps the project on 5.x** for now:
  [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478).

### `EFCore.ComplexIndexes`

| 5.x | Goes to |
|---|---|
| `HasComplexIndex(…)`, every overload, on a complex property or on the entity type | SchemaKit, [above](#indexes) |
| `HasComplexCompositeIndex(…)`, both overloads | SchemaKit, above |
| `ComplexIndexBuilder.IsUnique()`, `HasFilter(string)`, `HasName(string)` | `pg.Unique(…)`, `Where` and `name:`, above |
| `DbOrder.Asc`, `DbOrder.Desc` | `pg.Key(…)`, `pg.Key(…).Desc()` |
| `DbOrder.NullsFirst`, `DbOrder.NullsLast`, `DbNullSort` | `pg.Key(…).NullsFirst()`, `pg.Key(…).NullsLast()` |
| `IIndexExpression`, `SqlIndexExpression` | `Sql.Raw<T>("…")` inside the key's lambda, or a key that is a lambda, above |
| `GetDeclaredComplexIndexes()`, `GetComplexIndexes()`, `FindComplexIndex(name)` | `GetDeclarations<PgIndex>()` and `FindDeclaration<PgIndex>(name)` |
| `IMutableEntityType.AddComplexIndex(…)`, `AddComplexIndexFilter(…)` | `Declare` and `Redeclare` on the entity type, with `AndWhereUnchecked` on the declaration: [a condition a convention adds](#a-condition-a-convention-adds) |
| `UseComplexIndexes()`, `UseComplexIndexes<TContext>()`, `AddComplexIndexes()` | `UseSchemaKit()` on the options builder, `AddEntityFrameworkSchemaKit()`: the kernel alone, for a provider without a SchemaKit package. It declares nothing by itself |
| `IndexNameScope` | Dropped: a property of the provider's dialect |
| `CompositeIndexDefinition`, `IndexPartDefinition`, `ResolvedIndexPart`, `CompositeIndexSerializer`, `IndexPartsSerializer`, `ComplexIndexDeclaration` | Dropped: declarations are values, and their stored form is SchemaKit's |
| `CustomDesignTimeServices` | Dropped: there is no design-time reference |
| `CustomMigrationsModelDiffer` and its virtual methods | Dropped: a package adds objects through SchemaKit's contributor contract, which is experimental (`SK9001`) and stays so in `11.0.0` |
| `CustomMigrationsModelDiffer.RuntimeWiringSentinel` | Dropped |
| `ComplexIndexAnnotations.*` | Dropped as public API |

### `EFCore.ComplexIndexes.PostgreSQL`

| 5.x | Goes to |
|---|---|
| `HasExclusionConstraint(…)` and its builder | SchemaKit, [above](#exclusion-constraints) |
| `UseNpgsqlComplexIndexes()`, `UseNpgsqlComplexIndexes<TContext>()`, `AddNpgsqlComplexIndexes()` | `UseNpgsql(…, o => o.UseSchemaKit())`, `AddEntityFrameworkSchemaKitNpgsql()`, [above](#the-wiring) |
| `UseGin()`, `UseGist()`, `UseBrin()`, `UseHash()`, `UseSpGist()` | `pg.Gin(…)`, `pg.Gist(…)`, `pg.Brin(…)`, `pg.Hash(…)`, `pg.SpGist(…)`, [above](#indexes) |
| `HasOperators(…)` | `pg.Key(…).Ops(…)` |
| `IncludeProperties(…)` | `include:` |
| `IsCreatedConcurrently()` | `concurrently: true` |
| `AreNullsDistinct(false)` | `nullsDistinct: false` on `pg.Unique` |
| `UseCollation(…)` | `pg.Key(…).Collate(…)` |
| `HasStorageParameter(name, value)` | the method's own parameter, above |
| `HasExpressionIndex(…)`, every overload, and `ExpressionIndexBuilder` | `Sql.Raw<T>("…")` inside the key's lambda, or a key that is a lambda, above |
| `HasFilter<TEntity>(predicate)` on an index builder, `AddComplexIndexFilter<TEntity>(…)` | `where:`, and `AndWhere` on what the factory returns, with a lambda or with a value from `PgSchema.Where<TEntity>(…)`: [a condition a convention adds](#a-condition-a-convention-adds) |
| `HasTemporalConstraint(…)` | Native: `HasAlternateKey(…).WithoutOverlaps()` or `HasKey(…).WithoutOverlaps()`, [above](#a-temporal-constraint-on-npgsqls-withoutoverlaps) |
| `HasTemporalForeignKey(…)` | Native: `HasForeignKey(…).WithPeriod()`. Its snapshot is rejected until [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478) |
| `UseBtreeGist()`, `SuppressTemporalExtensionAutoInjection()` | [Above](#call-by-call) |
| `NpgsqlComplexIndexSqlGenerator`, `NpgsqlComplexIndexMigrationsModelDiffer`, `NpgsqlComplexIndexDesignTimeServices` | Dropped: SchemaKit's services are internal |

### `EFCore.ComplexIndexes.SqlServer`

| 5.x | Goes to |
|---|---|
| `IsClustered()` | `ss.Clustered(…)`, [above](#call-by-call-on-sql-server) |
| `IncludeProperties(…)` | `include:` |
| `IsCreatedOnline()` | `online: true` |
| `HasFillFactor(int)` | `fillFactor:` |
| `SortInTempDb()` | `sortInTempDb: true` |
| `UseDataCompression(…)` | `compression:` |
| `UseSqlServerComplexIndexes()`, `<TContext>`, `AddSqlServerComplexIndexes()` | `UseSqlServer(…, o => o.UseSchemaKit())`, `AddEntityFrameworkSchemaKitSqlServer()`, [above](#indexes-on-sql-server) |
| `SqlServerComplexIndexMigrationsModelDiffer`, `SqlServerComplexIndexDesignTimeServices` | Dropped |

## Known limits of this preview

Measured in the review of 2026-11-14 and checked again since.

- **A table moved back to the default schema is rejected when it has a declaration**
  ([#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105)).
  Npgsql writes `SET SCHEMA` only when the new schema is not null, so for
  `ToTable("role_grants", "grants")` becoming `ToTable("role_grants")` it writes nothing and the
  table would stay in `grants`. `migrations add` fails and says so. Name the schema,
  `ToTable("role_grants", "public")`, and the move is written
  (`Moving_the_table_back_with_the_default_schema_named`). This is also the Down of every move
  into a schema. It is Npgsql's to fix; #105 tracks the report upstream.
- **A `TimeRange` column of CodoMetis.ValueRanges `11.0.0-preview.1` needs
  `MapRange<TimeOnly>("timerange")` beside `UseValueRanges()`.** Without it, EF Core throws
  (`NullReferenceException`) when the model snapshot is the target of a diff, with or without
  SchemaKit. From ValueRanges `11.0.0-preview.2` on, the line is not needed. The
  [README](../README.md#ranges-of-codometisvalueranges) says more, and names the tests.
- **On `11.0.0-preview.1`, Npgsql's rc.3 is restored.** That preview was built against
  `Npgsql.EntityFrameworkCore.PostgreSQL` `11.0.0-rc.3`, which depends on EF Core
  `11.0.0-rc.3.26522.148` exactly. Reference `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 in the
  project as well: it then restores EF Core 11.0.0 and Npgsql 11.0.0 without a warning. The
  packages after `preview.1` reference 11.0.0 themselves.
