# Moving from EFCore.ComplexIndexes 5.x

This page takes a project from `EFCore.ComplexIndexes` 5.x on EF Core 10 to SchemaKit on EF Core 11.
SchemaKit has a new API and keeps none of 5.x's calls. Your compiler names each one you have to
change, and this page says what it becomes:

```csharp 5.x
modelBuilder.Entity<Booking>().HasExclusionConstraint(x => x.RoomId, x => x.During);
```

```csharp
modelBuilder.Entity<Booking>().DeclarePostgres(pg =>
[
    pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.During)),
]);
```

`migrations add` compares your model with the model snapshot, the file it keeps beside your
migrations. SchemaKit reads the one 5.x left there. When you declare the same objects, the first
migration after the move is empty and your database stays as it is.

## Can your project move?

| Your 5.x model has | It becomes | The first migration after the move |
|---|---|---|
| Exclusion constraints | [The same constraints on SchemaKit](#move-your-exclusion-constraints) | No operations |
| Indexes on PostgreSQL | [The same indexes on SchemaKit](#move-your-indexes-on-postgresql) | No operations |
| | or, where you prefer it, [EF Core's own `HasIndex`](#an-index-on-ef-cores-own-hasindex) | Each moved index is dropped and created again |
| Indexes on SQL Server | [The same indexes on SchemaKit](#indexes-on-sql-server) | No operations |
| Temporal constraints | [Npgsql's own key](#a-temporal-constraint-on-npgsqls-withoutoverlaps) | The constraint is dropped and created again under its name |
| Temporal foreign keys | [Npgsql's own foreign key](#a-temporal-foreign-key-on-npgsqls-withperiod), after one more migration on 5.6.0 | `migrations add` fails until 5.6.0 has taken them out |
| Indexes on SQLite | Nothing yet. Keep the project on 5.x | `migrations add` fails |

This page describes `11.0.0-preview.7`. Earlier previews can do less: SQL Server came with
`preview.6` and temporal constraints came with `preview.7`.

**Try a preview on a copy of your database, or on one you can build again.** Until `11.0.0`, a later
preview may change what SchemaKit writes into your model snapshot, and may ask you to create your
migrations again. That does not change a database you already built. The permanent promise for the
snapshot starts at `11.0.0`.

## Before you start

- **Move from 5.6.x.** Before 5.5.0, 5.x accepted a default name over the 63 bytes PostgreSQL keeps,
  and PostgreSQL cut it short. SchemaKit rejects a declaration with such a name, `SK1010`, so you
  declare the object under a shorter one, and the next migration renames it. In the snapshot the name
  is read as it is (`A_default_name_PostgreSQL_would_cut_is_dropped_by_the_name_it_was_created_by`,
  with a snapshot written in the test and not one an earlier 5.x wrote).
- **Apply every migration 5.x wrote,** with 5.x, to every database you keep.
  [Migrations 5.x wrote](#migrations-5x-wrote) says what SchemaKit does with them later.

## Swap the packages

| Your database | Remove | Add |
|---|---|---|
| PostgreSQL | `EFCore.ComplexIndexes`, `EFCore.ComplexIndexes.PostgreSQL` | `CodoMetis.EFCore.SchemaKit.PostgreSQL` `11.0.0-preview.7` |
| SQL Server | `EFCore.ComplexIndexes`, `EFCore.ComplexIndexes.SqlServer` | `CodoMetis.EFCore.SchemaKit.SqlServer` `11.0.0-preview.7` |

Each package brings the kernel, `CodoMetis.EFCore.SchemaKit`, at exactly its own version. The kernel
is the package the other two depend on.

Remove every 5.x reference. The 5.x packages add an attribute to your assembly that makes
`dotnet ef` use 5.x's services. While it is there, your model fails to build
(`LegacyPackageGuardTests`):

> '…' still references the EFCore.ComplexIndexes packages: it carries a design-time services
> reference to '…'. At design time that would put the 5.x differ in front of SchemaKit's, and
> SchemaKit declarations would be left out of migrations without an error. …

## Register SchemaKit

You called 5.x after `UseNpgsql`. Call `UseSchemaKit()` inside it:

```csharp 5.x
options.UseNpgsql(connectionString).UseNpgsqlComplexIndexes();
```

```csharp
options.UseNpgsql(connectionString, o => o.UseSchemaKit());
```

That one call covers your application and `dotnet ef`. Write it wherever you build the context's
options, in an `IDesignTimeDbContextFactory` too.

With a service provider of your own, add SchemaKit's services after the provider's. Call
`UseInternalServiceProvider` **before** `UseNpgsql`:

```csharp
var provider = new ServiceCollection()
    .AddEntityFrameworkNpgsql()
    .AddEntityFrameworkSchemaKitNpgsql()
    .BuildServiceProvider();

options.UseInternalServiceProvider(provider)
       .UseNpgsql(connectionString, o => o.UseSchemaKit());
```

| 5.x | SchemaKit | Held by |
|---|---|---|
| `UseNpgsqlComplexIndexes()`, `UseNpgsqlComplexIndexes<TContext>()` | `UseNpgsql(…, o => o.UseSchemaKit())` | `NpgsqlWiringTests` |
| `AddNpgsqlComplexIndexes()` | `AddEntityFrameworkSchemaKitNpgsql()` | `NpgsqlWiringTests` |
| `UseSqlServerComplexIndexes()`, `UseSqlServerComplexIndexes<TContext>()` | `UseSqlServer(…, o => o.UseSchemaKit())` | `SqlServerWiringTests` |
| `AddSqlServerComplexIndexes()` | `AddEntityFrameworkSchemaKitSqlServer()` | `SqlServerWiringTests` |
| `UseComplexIndexes()`, `UseComplexIndexes<TContext>()`, `AddComplexIndexes()` | The call of your provider's package, as in the rows above. The kernel has a `UseSchemaKit()` and an `AddEntityFrameworkSchemaKit()` of its own, for a provider without a SchemaKit package. They declare nothing by themselves and read no 5.x snapshot | `With_the_kernels_call_alone_5xs_snapshot_is_refused` |

### When a step is missing

| You forgot | What happens | Held by |
|---|---|---|
| `UseSchemaKit()` | `DeclarePostgres` throws in `OnModelCreating`: "… declares a SchemaKit object, but UseSchemaKit() is not on this context's options." | The consumer smoke test, `test/ConsumerSmokeTest/run.sh` |
| `UseSchemaKit()`, and your model declares nothing yet | **Nothing tells you.** SchemaKit does not run, so `migrations add` does not see the objects in 5.x's snapshot and writes nothing about them. Call `UseSchemaKit()` before the first `migrations add` | `Without_UseSchemaKit_a_model_that_declares_nothing_does_not_see_5xs_constraints` |
| To write `UseSchemaKit()` inside `UseNpgsql(…)`, and wrote it after | It compiles, because the kernel has a `UseSchemaKit()` too. `DeclarePostgres` throws in `OnModelCreating`: "… declares a 'Pg.Exclusion' object (…), and this context's options do not register what renders it: UseSchemaKit() is there, the registration of CodoMetis.EFCore.SchemaKit.PostgreSQL is not." When your model declares nothing, `migrations add` fails with "call UseSchemaKit() on the options builder of UseNpgsql" | The consumer smoke test, and `With_the_kernels_call_alone_5xs_snapshot_is_refused` |
| To keep the versions together: you reference `CodoMetis.EFCore.SchemaKit` directly, at another version | The build warns (NU1608) and `UseSchemaKit()` throws: "CodoMetis.EFCore.SchemaKit.PostgreSQL … is loaded beside CodoMetis.EFCore.SchemaKit …" Reference the PostgreSQL package alone | The consumer smoke test |
| To call `UseInternalServiceProvider(…)` first | Creating the context fails with EF Core's message: "A call was made to 'ReplaceService', but Entity Framework is not building its own internal service provider." Call it before `UseNpgsql(…, o => o.UseSchemaKit())` ([#365](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/365)) | `NpgsqlWiringTests` |
| To call `UseSchemaKit()` last, after your own `ReplaceService` of the differ or the SQL generator | Your model fails to build, and the message says to call `UseSchemaKit()` last | `C06_replace_service_after_schemakit_is_refused` |

## Read the first migration

Declare everything 5.x declared, run `migrations add`, and read what it writes before you apply it.

**`migrations add` fails when you forgot an object of 5.x.** The object is in the snapshot and not in
your model, so the migration would drop it. From `rc.1` on, the error names every such object with its
table ([#479](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/479)). Declare each one you forgot.

**Confirm the ones you no longer want.** The error prints the line for each. Paste it at the end of
`OnModelCreating`, behind everything that configures the entity type, and run `migrations add`
again. The call is in the namespace `CodoMetis.EFCore.SchemaKit`:

```csharp
modelBuilder.Entity<global::Shop.Account>().AcknowledgeLegacyDrop("ux_account_email_active");
```

The line names your class in full. So you need no `using` for the class, and two classes that are both
called `Account` have a line each (`Two_entity_types_of_one_short_name_have_a_line_each`). With
`global::` in front it means the same class in every file, also where a class or a namespace of
yours has the same name as the first part (`The_line_names_its_class_wherever_it_is_pasted`).

The migration then drops the index. You can delete the line once you have the migration: it is not
written into the snapshot, and later migrations do not need it.

| Your model has | `migrations add` | Held by |
|---|---|---|
| The object, declared with SchemaKit | writes nothing for it, or the change you made to it | `With_something_in_its_place_nothing_is_refused` |
| An index or a key of EF Core's with the same name on the same table | drops 5.x's object and creates EF Core's | `An_index_or_a_key_of_EF_Cores_with_its_name_on_its_table_is_in_its_place` |
| The same, on a table you exclude with `ExcludeFromMigrations()` | fails until you declare the object or confirm the drop, since EF Core creates nothing there | `On_a_table_excluded_from_migrations_only_a_declaration_is_in_its_place` |
| A replacement with another name, other than the same object declared with SchemaKit | fails until you give it the old name or confirm the drop | `Something_else_is_not_in_its_place` |
| Nothing in its place | fails until you confirm the drop | `With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go` |
| The table, without a column the object reads | fails until you confirm the drop | `A_dropped_column_does_not_answer_for_the_object` |
| No such table any more | drops the table | `A_dropped_table_takes_what_is_on_it_along` |
| No such table any more, and it was excluded with `ExcludeFromMigrations()` | fails, since the table stays in the database | `A_table_excluded_from_migrations_stays_when_the_model_leaves_it` |

Good to know:

- **An application that calls `Migrate()` when it starts fails with the same error.** EF Core first
  asks whether your model has changes, and `HasPendingModelChanges()` throws it too. Your database
  stays as it is (`An_application_that_migrates_at_its_start_stops_at_a_forgotten_constraint`).
- **Write the name as the error prints it.** A misspelt name confirms nothing
  (`Each_call_adds_its_names_and_a_name_that_is_not_there_lets_nothing_go`).
- **One call takes several names,** and covers every table of the entity type: the tables of the types
  derived from it with TPC, both tables of a split entity, and the table of a type it owns
  (`The_owner_speaks_for_the_table_of_an_owned_type`).
- **Take an excluded table out of your model in two migrations.** EF Core drops no table you exclude
  with `ExcludeFromMigrations()`. Leave its entity type in the model for the first migration, and
  declare the object or confirm its drop there. Take the entity type out in the second
  (`An_index_on_a_table_excluded_from_migrations_is_not_lost_with_its_entity_type`).
- **After `migrations remove` you need the line again.** The snapshot is then 5.x's once more.

## Move your exclusion constraints

### Each constraint, before and after

This model has every way 5.x stored an exclusion constraint. It is the model of
`test/Fixtures/ComplexIndexes5x`, which holds what the published 5.6.0 wrote for it:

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

The same model with SchemaKit:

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

**The next `migrations add` writes a migration with no operations.** The constraints keep their
names, default names included. `LegacyHandoverTests` compares 5.6.0's snapshot with this model and
finds no difference. `LegacyHandoverLiveTests` applies 5.x's own migration on PostgreSQL 16 and 18.
The database is then the one `EnsureCreated()` builds for this model.

What you change on the way is in the first migration too:

- **You leave a constraint out.** `migrations add` fails until you
  [confirm the drop](#read-the-first-migration). The migration then drops the constraint by the name
  5.x gave it (`Against_a_model_that_declares_nothing_every_constraint_of_the_snapshot_is_dropped`).
- **You give a constraint another name.** The migration renames it in place
  (`A_constraint_declared_under_another_name_is_renamed_in_place`).
- **You change its elements or its condition.** The migration drops it and creates it again
  (`A_constraint_declared_with_another_condition_is_rebuilt`).
- **You change something else in the model.** The migration has that change alone, and `Down`
  takes it back (`The_first_migration_after_the_move_scaffolds_with_a_change_of_its_own`,
  [#98](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/98)).
- **You remove the last 5.x migration.** `migrations remove` works
  (`The_last_migration_of_5x_can_be_removed`).

### Call by call

"None" in the third column means that the first migration after the move has no operations.

| 5.x | SchemaKit | First migration | Held by |
|---|---|---|---|
| `HasExclusionConstraint(x => x.A, x => x.Period)` | `pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.Period))` | None | `LegacyHandoverTests` |
| `HasExclusionConstraint(x => new { x.A, x.B }, x => x.Period, filter, name)` | `pg.Exclusion(pg.Equal(x => x.A).Equal(x => x.B).Overlaps(x => x.Period), where: x => …, name: "…")` | None | `LegacyHandoverTests` |
| `HasExclusionConstraint(c => …)` with an `ExclusionConstraintBuilder`: `WithEquality(…)`, `WithOverlaps(…)` | `pg.Equal(…).Overlaps(…)`, in the order you wrote them | None | `LegacyHandoverTests` |
| `HasName("…")` | `name: "…"` | None | `LegacyHandoverTests` |
| No name | No `name:`. The default is `EX_{table}_{elements}`, as in 5.x | None | `LegacyHandoverTests` |
| `HasFilter(x => …)` | `where: x => …` | None, when the lambda becomes the SQL 5.x wrote: [conditions](#conditions) | `LegacyHandoverTests` |
| `HasFilter("…")`, `filter: "{Kind} <> 'draft'"` | The SQL as it was: `where: x => Sql.Raw<bool>("{Kind} <> 'draft'")`. Or a lambda, `where: x => x.Kind != "draft"` | None with the SQL as it was. With a lambda, none when it becomes the same SQL: [conditions](#conditions) | `A_condition_of_5x_kept_as_SQL_is_no_operations`, `LegacyHandoverTests` |
| `IsDeferrable(initiallyDeferred: true)` | `deferral: Deferral.InitiallyDeferred` | None | `LegacyHandoverTests` |
| `IsDeferrable()` | `deferral: Deferral.InitiallyImmediate` | None | `LegacyHandoverTests` |
| Not deferrable | No `deferral:`, which is `Deferral.NotDeferrable` | None | `LegacyHandoverTests` |
| `WithExpression("lower(\"Code\")", "=")` | The SQL as it was, `pg.Equal(x => Sql.Raw<string>("lower(\"Code\")"))`. Or a lambda, `pg.Equal(x => x.Code.ToLower())`: [expressions](#expressions) | None with the SQL as it was. With a lambda, none when it becomes the same SQL | `An_expression_of_5x_kept_as_SQL_is_no_operations`, `LegacyHandoverTests` |
| `WithColumn(x => x.Column, "-\|-")`, any other operator | `pg.WithUncheckedOperator(x => x.Column, "-\|-")` as the first element, `.WithUncheckedOperator(…)` after another. PostgreSQL checks the operator when the migration runs | None | `An_element_with_any_other_operator_is_no_operations` ¹ |
| `UseMethod("gist")` | `pg.Exclusion(…)`, which is GiST | None | `The_same_constraint_however_5x_stored_it_is_no_operations` ¹ |
| `UseMethod("spgist")`, one element | `pg.SpGistExclusion(x => x.Period)`, with `where:`, `deferral:` and `name:` as on `pg.Exclusion`. It takes one of Npgsql's ranges. For any other operand, such as a range of CodoMetis.ValueRanges, hand the record to `DeclarePostgresUnchecked`: `new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("Period"), ExclusionOperator.Overlaps))` | None | `The_SP_GiST_constraint_of_5x_declared_with_the_factory_is_no_operations_both_ways` |
| `WithOverlaps(x => x.Period)` over a range of CodoMetis.ValueRanges | `pg.WithUncheckedOperator(x => x.Period, "&&")` as the first element, `.WithUncheckedOperator(…)` after another. `pg.Overlaps` takes Npgsql's own ranges. [The page on these ranges](value-ranges.md) says more | None | `A_5x_snapshot_against_the_same_constraint_over_a_DateRange_is_no_operations`, `A_5x_snapshot_with_the_range_alone_or_first_against_the_starting_form_is_no_operations` ¹ |
| An element or a condition on a member of a value object, `x => x.Email.Value` | The same lambda when you wrote the converter as that member. With a converter a library generated, the property, `pg.Equal(x => x.Email)`: [a member of a value object](#a-member-of-a-value-object) | None | `LegacyValueObjectHandoverTests` ¹ |
| A constraint on a type of a TPC hierarchy that has derived types | Declare it on the same type. SchemaKit creates it in that type's table and in the table of every derived type, under the names 5.x gave the copies (`ex_rental`, `ex_rental_car_rentals`) | None | `The_5x_snapshot_of_a_TPC_hierarchy_against_the_same_model_declared_here_is_no_operations` |
| A constraint on a derived type that shares its table with its base type | Declare it on the base type. On the derived type, `migrations add` fails. For a column only the derived type has, name it through that type: `pg.Equal(x => ((Stay)x).GuestId)`, or `(x as Stay)!.GuestId` | None | `A_5x_snapshot_with_the_objects_on_the_derived_type_is_the_model_on_the_base_type_both_ways` ¹, `A_constraint_on_a_derived_type_that_shares_its_table_is_refused` |
| `UseBtreeGist()` | `modelBuilder.HasPostgresExtension("btree_gist")`, which is what 5.x called | None. Without the line, one operation that has no SQL: Npgsql drops no extension | `The_extension_5x_declared_is_Npgsqls_and_left_out_it_is_not_dropped` ¹ |
| Neither `UseBtreeGist()` nor the switch below | Nothing. The migration that first needs `btree_gist` writes `CREATE EXTENSION IF NOT EXISTS btree_gist` | None | `A_new_constraint_is_one_statement_after_the_extension_it_needs` |
| `SuppressTemporalExtensionAutoInjection()` | `modelBuilder.SuppressExtensionCreation()`, which sets the same annotation | None | `The_suppress_switch_is_the_annotation_5x_wrote` |
| `AddExclusionConstraintFilter(…)` | `entityType.Redeclare<PgExclusion>(ex => ex.AndWhereUnchecked(…))`: [a condition a convention adds](#a-condition-a-convention-adds) | None | `LegacyConventionHandoverTests` |

¹ The test compares with a snapshot written in the test in 5.x's form, not with one 5.x wrote.

`migrations add` fails and names the constraint when the snapshot holds one of these:

- **`UseMethod("btree")`, `"hash"`, `"gin"` or `"brin"`, or SP-GiST with more than one element.**
  PostgreSQL cannot back an exclusion constraint with these, or it is a unique constraint. Remove it
  in the 5.x project and apply that migration. Keep it with SQL of your own in a migration if you
  need it (`What_PgExclusion_cannot_say_is_refused_by_what_it_is`).
- **Every element compared by `=`.** That is a unique constraint. Replace it with a unique index in
  the 5.x project first. Your model cannot declare one either
  (`No_way_around_the_factory_builds_a_constraint_of_equality_elements_only`).
- **A filter that reads binary data or a collection in a JSON document,**
  `{Details.Seal} = '…'`. 5.x compared the member's text, and SchemaKit reads the member as Npgsql's
  queries do. Remove the constraint in the 5.x project first. Then declare it with the condition as
  SQL, `where: x => Sql.Raw<bool>("…")`
  (`A_filter_over_a_member_5x_wrote_as_text_and_this_package_does_not_is_refused`).
- **An element on a member of a JSON document, in a snapshot from before 5.4.0.** Update to 5.6 and
  apply the migration it writes
  (`An_element_over_a_member_in_a_snapshot_from_before_5_4_is_refused`).
- **A constraint on a TPC type with derived types, in a snapshot from before 5.5.0.** Update to
  5.6, add a migration, which creates the copies in the derived types' tables, and apply it
  (`A_constraint_on_the_root_of_a_TPC_hierarchy_is_read_from_the_version_that_made_copies`).

### Expressions

In 5.x, an element that was an expression was SQL you wrote by hand. You can move it in two ways.

**Keep the SQL.** Put the text into `Sql.Raw<T>` inside the lambda, as it was:
`pg.Equal(x => Sql.Raw<string>("lower(\"Code\")"))`. The migration has no operations, whatever the
SQL is (`An_expression_of_5x_kept_as_SQL_is_no_operations`). `T` is the type the expression
evaluates to. The [README](../README.md#sql-you-write-yourself) has the details.

**Write a lambda.** SchemaKit writes the expression as Npgsql writes it in a query, so PostgreSQL
can use the constraint's index for the same expression in a query. The migration has no operations
only when the lambda becomes the text you wrote for 5.x
(`An_expression_as_a_lambda_is_no_operations_when_the_text_is_the_same`):

- **The column `Code` has a capital.** Npgsql quotes it, so `x.Code.ToLower()` becomes
  `lower("Code")`. `WithExpression("lower(\"Code\")", "=")` moves with no operations.
- **The column is named `code`.** Npgsql writes a lower-case name without quotes, so the lambda
  becomes `lower(code)`. If you wrote `lower(code)` for 5.x, the migration has no operations. If you
  wrote `lower("code")`, it drops the constraint and creates it again.

## Move your indexes on PostgreSQL

### Each index, before and after

The 5.x calls below come from `test/Fixtures/ComplexIndexes5x/Generator/Indexes.cs`, a model with 32
indexes of every kind:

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
    .HasStorageParameter("deduplicate_items", false)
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
        fillFactor: 70,
        deduplicateItems: false),
    pg.Unique([pg.Key(x => x.Nick).Ops(BTreeOpClass.TextPatternOps)], nullsDistinct: false, name: "ux_account_nick"),
    pg.Gin(x => x.Tags),

    pg.BTree(x => Sql.Raw<string>("lower(\"Email\")")),
    pg.Unique(x => x.Title.ToLower()),
    pg.BTree(x => x.Kind, where: x => x.DeletedOn == null, name: "ix_account_kind_live"),

    pg.Unique(x => x.Prefs.Level, name: "ux_account_level"),
    pg.Gin(x => x.Payload, GinOpClass.JsonbPathOps),
]);
```

**The next `migrations add` writes a migration with no operations.** `LegacyIndexHandoverTests` holds
that for all 32 indexes, in both directions. `LegacyIndexHandoverLiveTests` builds one database with
the script 5.6.0 wrote and one with `EnsureCreated()` for the SchemaKit model. Their indexes are the
same on PostgreSQL 16 and 18, names included.

### Each index call

The first migration after the move has no operations for any of these:

| 5.x | SchemaKit | Held by |
|---|---|---|
| `HasComplexIndex()` on a property of a complex type | `pg.BTree(x => x.Contact.City)` on the entity type. Every index is declared there | `LegacyIndexHandoverTests` |
| `HasComplexIndex(x => x.A, …)`, `HasComplexIndex(x => x.A, idx => …)` | `pg.BTree(x => x.A, …)` | `LegacyIndexHandoverTests` |
| `isUnique: true`, `IsUnique()` | `pg.Unique(…)` | `LegacyIndexHandoverTests` |
| `HasComplexCompositeIndex(x => new { x.A, x.B })` | `pg.BTree([pg.Key(x => x.A), pg.Key(x => x.B)])` | `LegacyIndexHandoverTests` |
| `DbOrder.Asc(x.A)`, `DbOrder.Desc(x.A)`, `DbOrder.NullsFirst(x.A)`, `DbOrder.NullsLast(x.A)`, `DbNullSort` | `pg.Key(x => x.A)`, `.Desc()`, `.NullsFirst()`, `.NullsLast()` | `LegacyIndexHandoverTests` |
| `indexName:`, `HasName(…)` | `name:` | `LegacyIndexHandoverTests` |
| No name | No `name:`. The default is `IX_{table}_{parts}`, as in 5.x, for a column, an expression and a member of a JSON document | `LegacyIndexHandoverLiveTests` |
| `filter:` with SQL, `HasFilter(string)` | `where: x => Sql.Raw<bool>("…")` with the SQL as it was. Or a lambda, when it becomes the same SQL | `LegacyIndexHandoverTests` |
| A filter as a lambda, `HasFilter<TEntity>(…)` | `where:` | `LegacyIndexHandoverTests` |
| `UseGin()`, `UseGist()`, `UseBrin()`, `UseHash()`, `UseSpGist()` | `pg.Gin(…)`, `pg.Gist(…)`, `pg.Brin(…)`, `pg.Hash(…)`, `pg.SpGist(…)` | `LegacyIndexHandoverTests` |
| `HasOperators("text_pattern_ops")` | `pg.Key(…).Ops(BTreeOpClass.TextPatternOps)`, or `new BTreeOpClass("…")` for a class of an extension | `LegacyIndexHandoverTests` |
| `HasOperators("extensions.gin_trgm_ops")` | `new GinOpClass("gin_trgm_ops") { Schema = "extensions" }` | `ComplexIndexes5xOperatorClassTests` ¹ |
| `UseCollation("C", "")` | `pg.Key(…).Collate("C")` on the key it belongs to | `LegacyIndexHandoverTests` |
| `IncludeProperties("Rank")` | `include: [x => x.Rank]` | `LegacyIndexHandoverTests` |
| `AreNullsDistinct(false)` | `nullsDistinct: false` on `pg.Unique` | `LegacyIndexHandoverTests` |
| `IsCreatedConcurrently()` | `concurrently: true` | `LegacyIndexHandoverTests` |
| `HasStorageParameter("fillfactor", 70)`, `"deduplicate_items"`, `"pages_per_range"` | `fillFactor: 70`, `deduplicateItems:`, `pagesPerRange:` | `LegacyIndexHandoverTests` |
| `HasStorageParameter("buffering", …)`, `"fastupdate"`, `"gin_pending_list_limit"`, `"autosummarize"` | `buffering:`, `fastUpdate:`, `pendingListLimit:`, `autosummarize:` | `The_storage_parameters_of_GiST_GIN_and_BRIN_are_no_operations` ¹ |
| `HasExpressionIndex("lower(\"Email\")")`, `IIndexExpression`, `SqlIndexExpression` | `pg.BTree(x => Sql.Raw<string>("lower(\"Email\")"))` with the SQL as it was. Or a lambda, `pg.BTree(x => x.Email.ToLower())`, when it becomes the same SQL | `LegacyIndexHandoverTests` |
| `HasExpressionIndex(x => x.Title.ToLower())` | `pg.BTree(x => x.Title.ToLower())` | `LegacyIndexHandoverTests` |
| `HasExpressionIndex(idx => …)` with an `ExpressionIndexBuilder`: `Expression("…")`, `Descending()`, `NullsFirst()`, `NullsLast()` | `pg.BTree([pg.Key(x => Sql.Raw<string>("…")).Desc().NullsLast(), …])` | `LegacyIndexHandoverTests` |
| `HasComplexIndex(x => x.Prefs.Level)` on a member of a JSON document | `pg.BTree(x => x.Prefs.Level)` | `LegacyIndexHandoverTests` |
| `HasExpressionIndex(x => x.Email.Value.ToLower())` on a member of a value object | The same lambda when you wrote the converter as that member. With a converter a library generated, `pg.BTree(x => Sql.Raw<string>("lower({Email})"))`: [a member of a value object](#a-member-of-a-value-object) | `LegacyValueObjectHandoverTests` ¹ |
| An index on a type of a TPC hierarchy | Declare it on the same type. It is in the table of every type below it, under the names 5.x gave the copies | `LegacyIndexHandoverTests` |
| `AddComplexIndex(…)` in a loop over the entity types | `DeclarePostgresUnchecked` in the loop: [an index a convention adds](#an-index-a-convention-adds) | `An_index_a_convention_added_is_no_operations_when_a_loop_declares_it` ¹ |
| `AddComplexIndexFilter(…)`, `AddComplexIndexFilter<TEntity>(…)` | `entityType.Redeclare<PgIndex>(index => index.AndWhereUnchecked(…))`: [a condition a convention adds](#a-condition-a-convention-adds) | `LegacyConventionHandoverTests` |

¹ The test compares with a snapshot written in the test in 5.x's form, not with one 5.x wrote.

### Good to know about your indexes

- **Declare each index before you run `migrations add`.** It fails for an index that is in the
  snapshot and not in your model, until you [confirm the drop](#read-the-first-migration). The
  migration then drops the index by the name 5.x gave it
  (`Against_a_model_that_declares_nothing_every_index_of_the_snapshot_is_dropped_by_its_name`).
- **SQL you gave 5.x stays SQL.** Put it into `Sql.Raw<T>` as it was, a `{Property}` in it included.
  The migration has no operations, whatever the SQL is. The
  [README](../README.md#sql-you-write-yourself) says what `T` is for.
- **You can write a lambda instead.** `where: x => x.DeletedOn == null` and
  `pg.BTree(x => x.Email.ToLower())` are the same two indexes as in the sample. When the lambda
  becomes the SQL you wrote, the migration has no operations
  (`SQL_of_5x_declared_as_the_lambda_that_becomes_it_is_no_operations`). When it becomes other SQL
  for the same thing, the next migration rebuilds that index once.
- **An operator class in capitals depends on the index.** For an index with an expression or a null
  order, PostgreSQL read `HasOperators("Gin_Trgm_Ops")` as `gin_trgm_ops`, so declare it in lower
  case. For any other index the capitals stay (`ComplexIndexes5xOperatorClassTests`,
  [#471](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/471)).

`migrations add` fails and names the index when the snapshot holds one of these
(`ComplexIndexes5xIndexReaderTests`). Unless the item says otherwise, remove the index from the model
while the project is still on 5.x, add a migration, and declare the replacement after the move.

- **A date or a time in a JSON document.** 5.x indexed the member as text. SchemaKit reads it
  through the cast a query uses, which PostgreSQL does not accept in an index.
- **An operator class with quotes or parameters,** on an index with an expression or a null order.
  A class in quotes is declared by its name: `HasOperators("\"Gin_Trgm_Ops\"")` becomes
  `new GinOpClass("Gin_Trgm_Ops")`. SchemaKit cannot declare the parameters of a class, such as
  `gist_trgm_ops(siglen=32)`. Create that index with `migrationBuilder.Sql(…)` in a migration of
  your own after the move. The message says what to do for each class SchemaKit cannot read
  (`The_way_off_a_refused_class_scaffolds`, `An_index_whose_class_has_parameters_is_a_statement_of_ones_own`).
- **`AreNullsDistinct(false)` on an index that is not unique.** PostgreSQL keeps the setting, and
  SchemaKit has it on `pg.Unique` only.
- **A storage parameter the access method does not have,** or an option that is none of Npgsql's.
- **An access method SchemaKit has no method for,** such as `bloom`.
- **An order on a key of an index that is not a B-tree.**
- **An included entry that is no property and no column.**
- **A snapshot from before 5.4.0 with an index on a member of a JSON document, or on an expression
  without a name.** 5.x wrote both differently then. Move to 5.6.0 first and apply the migration it
  writes.
- **A snapshot from before 5.5.0 with an index on a TPC type that has derived types.** The index was
  in that type's table alone. Move to 5.6.0 first, as above.

### An index on EF Core's own `HasIndex`

You can also move an index to EF Core's and Npgsql's own API and leave SchemaKit out of it:

```csharp
var account = modelBuilder.Entity<Account>();
account.HasIndex(x => x.Email, "ux_account_email_active").IsUnique().HasFilter("\"DeletedOn\" IS NULL");
account.HasIndex(x => new { x.GranteeId, x.Kind }).IsUnique();       // EF Core's default name, which is 5.x's
account.HasIndex(x => x.Nick, "ux_account_nick").IsUnique().HasOperators("text_pattern_ops").AreNullsDistinct(false);
account.HasIndex(x => x.Kind, "ix_account_kind_hash").HasMethod("hash");
account.HasIndex(x => x.Contact.City);                               // a member of a complex property
account.HasIndex(x => x.Prefs.Level, "ux_account_level").IsUnique(); // a member of a JSON document
```

**The first migration drops each moved index and creates it again.** SchemaKit reads the 5.x index
out of your snapshot and drops it. EF Core creates its own and does not know that one is there
already. The new index is the same as the old one. The table is locked against writes while it is
built. For a large table, run that migration when you can afford the wait, or keep the index on
SchemaKit.

`NativeIndexHandoverTests` holds the operations in both directions and EF Core's statements
([#346](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/346)).

Good to know:

- **An expression has no form in that API.** Keep an index on `x.Email.ToLower()` on SchemaKit.
- **Neither has a column beside a member of a JSON document.** EF Core throws when it builds a model
  with `HasIndex(x => new { x.Kind, x.Prefs.Active })`. SchemaKit takes both in one index
  (`A_column_beside_a_member_of_a_document_has_no_native_index`).
- **A member of a JSON document gets another default name.** EF Core names the index
  `IX_accounts_Prefs_Theme` where 5.x named it `IX_accounts_prefsTheme`. `migrations add` does not
  take the one for the other. Give the index its old name, or
  [confirm the drop](#read-the-first-migration) of the old one (`A_member_of_a_complex_property_or_a_document_has_a_native_index`).
- **The condition is SQL.** `HasFilter` takes no lambda.
- **This was measured on PostgreSQL only.**

## Indexes on SQL Server

A project on `EFCore.ComplexIndexes.SqlServer` moves to the SQL Server package. Register it inside
`UseSqlServer`:

```csharp 5.x
options.UseSqlServer(connectionString).UseSqlServerComplexIndexes();
```

```csharp
options.UseSqlServer(connectionString, o => o.UseSchemaKit());
```

With a service provider of your own, add `AddEntityFrameworkSchemaKitSqlServer()` after
`AddEntityFrameworkSqlServer()`, and call `UseInternalServiceProvider` before `UseSqlServer`.

### Each SQL Server index, before and after

The 5.x calls below come from `test/Fixtures/ComplexIndexes5xSqlServer/Generator/Indexes.cs`, a model
with 29 indexes. One of them is clustered, `cx_ledger`, and becomes `ss.Clustered(…)` with the same
options.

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

**The next `migrations add` writes a migration with no operations.** `LegacyIndexHandoverTests` of the
SQL Server package holds that for all 29 indexes, in both directions. `LegacyIndexHandoverLiveTests`
builds one database with the script 5.6.0 wrote and one with `EnsureCreated()` for the SchemaKit
model, on SQL Server 2022, and compares their indexes.

### The condition 5.x added for you

**Add `IS NOT NULL` yourself.** From 5.5.0 on, 5.x gave a unique, nonclustered index without a
condition one more: `IS NOT NULL` for each key whose column can be null. SQL Server then compares
only the rows that have a value, as it does for EF Core's own unique indexes. The SQL Server package
adds no condition, so you write it:

- **One key:** `where: x => x.Nick != null`.
- **Several keys:** join them with `&&`, in the order of the keys:
  `where: x => x.Nick != null && x.Score != null`.
- **No key that can be null, a condition of its own, or a clustered index:** nothing to add. 5.x
  added nothing either.

Without it, the first migration drops each such index and creates it again without the condition
(`Without_the_filter_IS_NOT_NULL_the_indexes_5x_gave_it_are_rebuilt`). Two rows without a value then
collide. A snapshot from before 5.5.0 has indexes without the condition, and SchemaKit reads them
that way (`Before_the_third_rendering_version_a_unique_index_has_no_filter`).

### Call by call, on SQL Server

The first migration after the move has no operations for any of these:

| 5.x | SchemaKit | Held by |
|---|---|---|
| `HasComplexIndex(…)`, `HasComplexCompositeIndex(…)` | `ss.Nonclustered(…)` | `LegacyIndexHandoverTests` |
| `IsClustered()` | `ss.Clustered(…)` | `LegacyIndexHandoverTests` |
| `isUnique: true`, `IsUnique()` | `unique: true` | `LegacyIndexHandoverTests` |
| `DbOrder.Desc(x.A)` | `ss.Key(x => x.A).Desc()` | `LegacyIndexHandoverTests` |
| `indexName:`, `HasName(…)` | `name:` | `LegacyIndexHandoverTests` |
| No name | No `name:`. The default is `IX_{table}_{columns}`, as in 5.x | `LegacyIndexHandoverLiveTests` |
| `filter:` with SQL, `HasFilter(string)` | `where: x => Sql.Raw<bool>("…")` with the SQL as it was. Or a lambda, when it becomes the same SQL | `LegacyIndexHandoverTests` |
| `IncludeProperties("Rank")` | `include: [x => x.Rank]`, on a nonclustered index | `LegacyIndexHandoverTests` |
| `HasFillFactor(70)` | `fillFactor: 70` | `LegacyIndexHandoverTests` |
| `UseDataCompression(DataCompressionType.Page)` | `compression: Compression.Page` | `LegacyIndexHandoverTests` |
| `IsCreatedOnline()`, `SortInTempDb()` | `online: true`, `sortInTempDb: true` | `LegacyIndexHandoverTests` |
| An index on a type of a TPC hierarchy | Declare it on the same type. It keeps its stated name in each table | `LegacyIndexHandoverTests` |
| `AddComplexIndexFilter("{LeftOn} IS NULL", index => index.IsUnique)` | `Redeclare<SqlServerIndex>` with `AndWhereUnchecked(SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{LeftOn} IS NULL")).Predicate)`: [a condition a convention adds](#a-condition-a-convention-adds) | `LegacyIndexHandoverTests` |

### Good to know on SQL Server

- **A condition takes few forms.** SQL Server has no `OR` and no function in a filtered index. A
  condition as a lambda is limited the same way. The
  [package's README](../src/CodoMetis.EFCore.SchemaKit.SqlServer/README.md#index-only-some-of-the-rows)
  lists the forms. A condition you keep as SQL is not checked for them.
- **A string in a condition stays on one line.** `migrations add` fails (`SK3005`) for a condition
  with a line break inside a string, a line that begins with `GO` or a backslash at the end of a
  line. An application that calls `Migrate()` when it starts fails there with the same error
  (`A_kept_filter_that_is_refused_fails_when_the_application_migrates`). Change the text, or take the index out and
  [confirm the drop](#read-the-first-migration): the next migration drops the index 5.x built
  (`What_5x_built_is_dropped_and_built_again`).
- **A clustered index needs a primary key that is not clustered.** Keep
  `HasKey(…).IsClustered(false)` in your model. Without it `migrations add` fails (`SK3001`,
  `A_second_clustered_index_is_refused_at_the_diff_both_ways`).
- **The migrations 5.x wrote stay as they are.** 5.x wrote EF Core's own `CreateIndex` with SQL
  Server's annotations, and EF Core's own SQL generator applies them
  (`The_migration_5x_scaffolded_applies_through_SchemaKit_as_5xs_script_does`).

`migrations add` fails and names the index when the snapshot holds one of these
(`What_SqlServerIndex_cannot_say_is_refused_by_name`). Remove the index from the model while the
project is still on 5.x, add a migration, and declare the replacement after the move.

- **An index on an expression.** SQL Server indexes no expression. Index a computed column that is
  persisted instead.
- **A null order** (`DbOrder.NullsFirst`, `DbOrder.NullsLast`). SQL Server has none.
- **An option that is not SQL Server's,** or one of Npgsql's.
- **A fill factor outside 1 to 100, or a compression other than none, row and page.**
- **An included entry that is no property and no column.**
- **A clustered index with included columns or a condition.**
- **A property named twice:** as two keys, or as a key that is also included.
- **A snapshot from before 5.5.0 with an index on a TPC type that has derived types.** 5.x had the
  index in that type's table alone. Move to 5.6.0 first and apply the migration it writes
  (`An_index_on_a_TPC_type_with_derived_types_before_the_third_rendering_version_is_refused`).

## A temporal constraint on Npgsql's `WithoutOverlaps()`

SchemaKit has no temporal constraint of its own, since Npgsql 11 has one. You move a 5.x temporal
constraint to Npgsql's key:

```csharp 5.x
modelBuilder.Entity<Tariff>().HasTemporalConstraint(x => x.ProductId, x => x.Valid);
```

```csharp
options.UseNpgsql(connectionString, o => o.UseSchemaKit().SetPostgresVersion(18, 0));

modelBuilder.Entity<Tariff>().HasAlternateKey(x => new { x.ProductId, x.Valid }).WithoutOverlaps();
```

The first migration after the move drops 5.x's constraint and creates Npgsql's under the same name:

```sql
ALTER TABLE "Tariff" DROP CONSTRAINT "AK_Tariff_ProductId_Valid";
CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE;
ALTER TABLE "Tariff" ADD CONSTRAINT "AK_Tariff_ProductId_Valid" UNIQUE ("ProductId", "Valid" WITHOUT OVERLAPS);
```

SchemaKit reads 5.x's constraint out of your snapshot and drops it. EF Core creates its own key and
does not know that one is there already. The new constraint is the one 5.x wrote, and its default
name is the one 5.x gave. Npgsql adds `btree_gist` to your model for the key, so the migration has
that statement too. A database 5.x built has the extension already.

**The table is locked against writes while the constraint is built.** For a large table, run that
migration when you can afford the wait.

`Down` drops EF Core's key and creates 5.x's constraint again. `TemporalHandoverTests` holds the
statements in both directions. `TemporalHandoverLiveTests` applies the move on PostgreSQL 18 to a
database built with the migration 5.6.0 wrote. The database is then the one `EnsureCreated()` builds,
and the table rejects an overlapping period before and after.

### When the period has to change

EF Core does not let you change a key on a row it tracks, and the period is now part of one. If your
application changes periods, declare an exclusion constraint instead:

```csharp
modelBuilder.Entity<Tariff>().DeclarePostgres(pg =>
[
    pg.Exclusion(pg.Equal(x => x.ProductId).Overlaps(x => x.Valid), name: "AK_Tariff_ProductId_Valid"),
]);
```

The first migration then drops 5.x's constraint and adds
`EXCLUDE USING gist ("ProductId" WITH =, "Valid" WITH &&)` under the same name. The table rejects
the same overlaps (`Moving_it_to_an_exclusion_constraint_drops_it_and_creates_the_exclusion_constraint`,
`Moved_to_an_exclusion_constraint_the_table_refuses_the_same_overlap`).

### A temporal foreign key on Npgsql's `WithPeriod()`

SchemaKit does not read a temporal foreign key of 5.x, so `migrations add` fails while your last
snapshot has one (`A_snapshot_with_the_foreign_key_is_refused_with_the_way_over_5_6_0`). You take it
out with 5.6.0 and add Npgsql's own after the move:

1. **On 5.6.0,** delete the `HasTemporalForeignKey` call and scaffold a migration. It has one
   `DropForeignKey`. Keep `HasTemporalConstraint`.
2. **Move the project** to SchemaKit, and declare the key and the foreign key:

```csharp
modelBuilder.Entity<Tariff>().HasAlternateKey(x => new { x.ProductId, x.Valid }).WithoutOverlaps();

modelBuilder.Entity<Price>().HasOne<Tariff>().WithMany()
    .HasForeignKey(x => new { x.ProductId, x.During })
    .HasPrincipalKey(x => new { x.ProductId, x.Valid })
    .WithPeriod();
```

3. **Scaffold the first migration** and apply both together.

**Between the two migrations the database does not enforce the foreign key.** Stop your application
while you apply them. If a row breaks the rule in between, the second migration fails.

The new foreign key is the statement 5.6.0 wrote, under the same default name. If you gave 5.x a name,
give it to `HasConstraintName`. EF Core also adds an index on the foreign key's columns, which 5.x did
not. `TemporalForeignKeyTests` applies all of it to PostgreSQL 18, from the migrations 5.6.0
scaffolded: the database is then the one `EnsureCreated()` builds, and it rejects a period outside the
referenced ones before and after.

A migration that reads 5.x's foreign keys by itself is [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478).

### Each temporal call

| 5.x | Now | First migration | Held by |
|---|---|---|---|
| `HasTemporalConstraint(keys, period)` | `HasAlternateKey(…).WithoutOverlaps()`, the period last | A drop and a create under the same name | `Moving_a_temporal_constraint_to_WithoutOverlaps_drops_and_creates_it_under_the_same_name` |
| `HasTemporalConstraint(keys, period, name)` | The same, with `HasName("…")` on the key | A drop and a create under the same name. On the root of a TPC hierarchy, see [below](#good-to-know-about-temporal-constraints) | `A_name_given_to_5x_is_the_keys_name` ¹ |
| `HasTemporalForeignKey(…)` | `HasForeignKey(…).WithPeriod()`, once a migration of 5.6.0 has [taken it out](#a-temporal-foreign-key-on-npgsqls-withperiod) | The foreign key is created under the same name | `Taken_out_with_5_6_0_the_project_moves_and_gets_Npgsqls_foreign_key` |

¹ The test compares with a snapshot written in the test in 5.x's form, not with one 5.x wrote.

### Good to know about temporal constraints

- **Put something in its place, under its name.** You delete `HasTemporalConstraint` when 5.x leaves
  the project. With nothing of that name on the table, `migrations add` fails until you
  [confirm the drop](#read-the-first-migration). From then on the table accepts overlapping periods
  (`With_nothing_in_its_place_the_constraint_is_dropped_only_when_the_model_lets_it_go`).
- **Npgsql needs `SetPostgresVersion(18, 0)`.** Without it your model fails to build, and Npgsql says
  that `WITHOUT OVERLAPS` requires PostgreSQL 18
  (`Without_PostgreSQL_18_stated_Npgsql_rejects_the_key`).
- **The period and the keys can no longer change.** `SaveChanges` throws when a tracked row changes
  one of them: "The property 'Tariff.Valid' is part of a key and so cannot be modified"
  (`The_native_keys_period_cannot_be_changed_on_a_tracked_entity`). In 5.x the period was an ordinary
  column.
- **On the root of a TPC hierarchy, leave the name out.** 5.x gave the constraint in a derived
  type's table a name of its own, `ak_{table}`. `HasName("ak")` gives the key that one name in every
  table, and PostgreSQL rejects the second (42P07,
  `One_name_for_the_key_in_two_tables_is_refused_by_the_server`). Without `HasName` each table's key
  has the table in its name. That is another name than 5.x's, so `migrations add` fails until you
  [confirm the drop](#read-the-first-migration) of 5.x's constraints. To keep a name of your own, declare an exclusion constraint: SchemaKit
  adds the table to its name in the derived types' tables.
- **A multirange period has no native key.** Your model fails to build
  (`A_multirange_period_has_no_native_key`). An exclusion constraint takes a multirange.
- **A temporal constraint on a TPC type is in every table of the hierarchy.** The migration drops
  each (`One_on_a_TPC_root_is_dropped_from_every_table_under_the_name_5x_gave_it`). If the last
  migration was scaffolded before 5.5.0, `migrations add` fails: move to 5.6.0 first and apply the
  migration it adds.

## Conditions

You write a condition as a lambda over the entity, or you keep 5.x's SQL in `Sql.Raw<bool>`. **With
the SQL as it was, the first migration never touches the object**
(`A_condition_of_5x_kept_as_SQL_is_no_operations`).

A lambda can use:

- **Comparisons:** `==`, `!=`, `<`, `<=`, `>`, `>=`. `== null` and `!= null` become `IS NULL` and
  `IS NOT NULL`.
- **`&&`, `||`, `!`** and boolean properties.
- **`HasValue` and `Value`** of a nullable.
- **On the operands:** property paths, `ToLower`, `ToUpper`, `Trim`, `TrimStart`, `TrimEnd`,
  `Substring`, `Replace`, `Length`, `+` on strings, `??`, and constants of strings, booleans,
  characters and numbers.

SQL Server takes fewer of these in a condition
([its README](../src/CodoMetis.EFCore.SchemaKit.SqlServer/README.md#index-only-some-of-the-rows)).

### When the same lambda is other SQL than in 5.x

SchemaKit writes a lambda as Npgsql writes it in a query, so PostgreSQL can use the index for that
query. In six known cases that is not the SQL you had. The first migration then drops the object and
creates it again, once (`A_condition_whose_lambda_is_another_text_here_is_rebuilt`,
`A_condition_that_EF_Core_shortens_is_rebuilt`):

- **You replace a string filter on a column that can be null.** `{Tag} <> 'blocked'` leaves out the
  rows without a tag. `x.Tag != "blocked"` keeps them, as C# does:
  `("Tag" <> 'blocked' OR "Tag" IS NULL)`. These are two conditions.
  `x.Tag != null && x.Tag != "blocked"` covers the rows the string covered, and is rebuilt too:
  it is `("Tag" IS NOT NULL AND "Tag" <> 'blocked')`.
- **You compare a `float`.** SchemaKit writes `x.Ratio == 0.1f` as
  `"Ratio" = 0.10000000149011612`, the value the column holds. 5.x wrote `0.1`, which PostgreSQL
  compares as double precision, so no row with `0.1f` met the condition. A float that its shortest
  digits hold exactly, such as `5.5f`, is written as before
  ([#127](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/127)).
- **You compare an integer column with a wider type.** `x.Count == 5L` on an `int` becomes
  `CAST("Count" AS bigint) = 5`, where 5.x wrote `"Count" = 5`. Both select the same rows.
  PostgreSQL uses the index for EF Core's query only when both have the cast. `byte` and `short` have
  one column type on PostgreSQL, so nothing changes between them
  ([#125](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/125)).
- **You wrote a `??` inside a `??`.** `x.Tag ?? x.Note ?? "none"` becomes
  `coalesce("Tag", "Note", 'none')`, where 5.x wrote `coalesce("Tag", coalesce("Note", 'none'))`.
  Both give the same value. PostgreSQL takes them for two expressions, and EF Core's query has the
  first, so 5.x's index served no query written with that lambda. A concatenation in parentheses of
  its own, `a + (b + c)`, is joined from the left in the same way
  ([#519](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/519)).
- **You wrote something EF Core leaves out of a query.** `x.Code ?? "none"` on a column that cannot
  be null is `"Code"`. Behind `x.Count != null &&`, a comparison of `x.Count` has no null rows left
  to keep, so `!(x.Count > 5)` is `"Count" <= 5` there. A test for null on a column that cannot be
  null is dropped when something else is left of the condition
  ([#548](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/548)).
- **You wrote a `decimal` inside an expression, or compared a length with a `long`.**
  `x.Price ?? 5m` is `coalesce("Price", 5.0)`, where 5.x wrote `5`. `x.Code.Length > 5L` is
  `CAST(length("Code") AS bigint) > 5`. PostgreSQL uses the index for EF Core's query only when both
  are written the same way
  ([#548](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/548)).

### How a value is written

SchemaKit writes a value you compare with a property the way its column stores it
(`ModelFactsBindingTests`):

- **An enum** is its number or, with `HasConversion<string>()`, its name.
- **A property with a value converter** gets the converted value. A `bool` stored as text is
  compared with that text.
- **A `DateTime` and a `Guid`** are written as the provider writes them.
- **Whether a column can be null** comes from your model. `IsRequired()` and `IsRequired(false)`
  count, and not only the `?` in C#.

You can configure the property before or after the declaration. SchemaKit reads your model when it is
complete.

You can also compare [the member a converter stores](#a-member-of-a-value-object) with a value.

### What is rejected

**Some lambdas fail in your build.** The analyzer in SchemaKit's package reports them in the editor
and in the build (`SK2001` to `SK2011` and `SK2017` to `SK2019`). Where no analyzer runs, `OnModelCreating`
throws on the same line, with a message that says why (`LambdaTranslatorTests`). It also throws for
what only shows when the code runs, such as a variable that holds null:

- **A comparison of two enum properties.**
- **A `DateTime`, a `Guid` or any other value without a literal of its own,** anywhere but in a
  comparison with a property.
- **A member of a scalar that your model does not map,** such as `x.Start.Year`.
- **A conversion that can change the value,** such as `(int)x.Amount == 2`, or `x.Count > 2.5` on an
  integer, where the compiler converts the property. Compare the property with a value of its own
  type, `x.Amount == 2m`. 5.x left the conversion out and stored `{Amount} = 2`
  ([#103](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/103)).
- **A `??` that makes another number of its left side,** where C# or the database would round:
  `x.Total ?? 0.5` over a `long?`, or a `float?` beside a `double`. Write a value of the property's
  own type, `x.Total ?? 0L`. An `int?` beside a `double` works
  (`A_widening_of_the_table_is_true_of_the_rows_CSharp_says_in_every_shape`,
  [#603](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/603)).
- **A `char` beside a number in a `??`, and a NaN for an integer,** such as `x.Grade ?? 0` and
  `x.Count ?? double.NaN`. PostgreSQL has no SQL for either
  (`What_the_server_puts_beside_no_number_is_refused_where_the_lambda_is_written`,
  [#603](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/603)).
- **A `char` property compared with a number property,** such as `x.Grade == x.Count`. C# compares the
  character's code, and PostgreSQL has no such comparison. Write the code as SQL,
  `Sql.Raw<bool>("ascii({Grade}) = {Count}")`
  (`A_char_is_compared_with_no_number_and_its_code_is_SQL_by_hand`,
  [#619](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/619)).
- **The code of a `char` anywhere else,** such as `x.Code + (int)x.Grade`, or a `char` handed to a
  method as a number. The database would join the character and not its code. Write `x.Code + x.Grade`, or the code as SQL
  (`What_is_taken_of_any_two_kinds_is_true_of_the_rows_CSharp_says_on_PostgreSQL`,
  [#623](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/623)).
- **Two kinds of value under `object`,** such as `x.Code == (object)5`, and a number that is not whole
  beside an integer property, `(object)x.Total == (object)65.5m`. Compare the property with a value of its own type
  ([#625](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/625),
  [#623](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/623)).
- **A text under `object` beside a property that is no text,** such as `(object)x.Hash == (object)"A"` over
  a `byte[]`, or the text as the fallback of a `??`. PostgreSQL would read `'A'` as the byte 65. Compare
  the property with a value of its own type
  (`A_text_under_object_beside_a_type_that_is_no_text_is_refused_where_it_is_written`,
  [#636](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/636)).
- **A cast to an interface, to `ValueType` or to `Enum`,** such as `(IComparable)x.Total == (IComparable)5`, and
  `(object)` around a text that a `+` joins, such as `(object)x.Code + "1"`. 5.x left the cast out of the SQL. Take it off
  your lambda, and you have the SQL you had. If the value is of a larger type than the property, such as `5L` beside
  an `int`, write `5`. To keep the cast, put that part into `Sql.Unchecked(…)`. A comparison under `Enum` is rejected there too
  (`Without_the_cast_and_in_the_marker_it_is_one_text`,
  [#763](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/763)).
- **An `==` you wrote on a value object, with a value of another type,** such as `x.Email == "a@b.c"`.
  Only your code knows what that `==` calls equal. If it ignores case, the index would leave out
  `A@B.C`. EF Core has no query for it either. Compare with an object of the type, `x.Email == email`
  (`A_value_of_another_type_beside_an_own_operator_is_refused_where_it_is_written`,
  [#649](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/649)).
- **An enum compared with a number its type cannot hold**
  ([#299](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/299)).
- **A null handed to a method,** such as `x.Name.Replace("x", null)`. Write `""`
  ([#228](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/228)).
- **A property that can be null, handed to `Replace`.** `x.Code.Replace("-", x.Nick)` is `NULL` in
  the database for a row without a nick, where C# takes an empty string. Write `x.Nick ?? ""`, or
  put `x.Nick != null &&` in front
  (`A_property_that_can_be_null_is_refused_where_a_null_is_no_NULL_to_CSharp`,
  [#550](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/550)).
- **A `bool`, an enum, a date, a `decimal`, a `double` or a `float` added to a string, in a
  condition.** PostgreSQL's text for `true` is `true`, and C#'s is `True`. An integer, a `Guid` and a
  `char` work, and a key takes them all
  (`A_value_whose_text_is_another_in_the_database_is_refused_in_a_condition`,
  [#518](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/518)).
- **A method that is not in the list above.**
- **A key with a value in front of a `??`,** such as `name ?? x.Nick` with a text in `name`. The `??` ends
  at that text, so the index would hold it for each row. Write `x.Nick ?? name`. If you mean one value,
  as for a unique index that allows one active row, write the value alone: `x => 1`
  (`A_key_that_reads_nothing_of_the_row_is_refused_where_it_is_written`,
  `A_unique_index_over_one_value_lets_one_row_of_its_condition_in`,
  [#662](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/662)).
- **Anything else that is no property, value or condition,** such as `new { x.Id, x.Code }`, `x is Rush`
  or `x.Tags[0]` (`SK2019`, `A_shape_is_reported_exactly_when_the_factory_refuses_it`). For a key of
  two properties, declare a list of two keys.

**Others fail when your model is built,** because only the model shows the problem
(`NotSupportedException`, `ModelFactsBindingTests`):

- **An order on a property whose converter may store another order.** That is `<`, `<=`, `>` or `>=`
  with a converter that stores text, or one that computes what it stores. With
  `HasConversion(v => -v, v => -v)`, `x.Score > 5` would be `"Score" > -5`. Compare the property with
  `==` or `!=`, or write the order of what is stored as SQL, `Sql.Raw<bool>("{Score} < -5")`. A
  converter that stores a wider number, `HasConversion<long>()`, keeps the order
  ([#315](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/315)).
- **A value beside a property with a converter,** where it is not compared with the property itself:
  a `??` fallback or a method's argument, as in `(x.Tens ?? 5) == 7`
  ([#338](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/338)).
- **A property with a converter compared with a value its type cannot hold,** such as an `int` property
  with a `long` of 5000000000, or `(object)x.Grade == (object)"65"` over a `char`. The converter cannot
  write that value, and the database would compare it with what is stored. Compare the property with a
  value of its own type
  (`What_is_taken_beside_a_converted_property_is_true_of_the_rows_CSharp_says_on_SQLite`,
  [#626](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/626)).
- **A property with a converter inside an expression.** `x.Paid == (x.Price ?? x.Amount)` over a
  `Paid` stored as cents would compare cents with units. Compare the property by itself, or write
  the SQL over what is stored, `Sql.Raw<bool>("{Paid} = coalesce({Price}, {Amount}) * 100")`
  (`A_property_stored_through_a_converter_inside_an_expression_is_refused_when_the_model_is_built`).
  A key works the same way: `x.Part ?? x.Amount` fails when `Part` alone is stored as cents
  (`A_key_over_a_converted_property_is_refused_when_the_model_is_built_unless_it_is_one_kind_of_value`,
  [#549](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/549)).
- **Two properties compared by `==` or `!=` whose columns store them differently**
  ([#335](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/335)).
- **A `timestamp with time zone` column beside a `timestamp without time zone` column,** compared or in
  one `??`. PostgreSQL reads the second in the time zone of the session, so a delete guard would keep
  other rows for a client in another zone. EF Core has no query for it either, unless Npgsql's legacy
  switch for timestamps is set. Give both properties one
  column type, or name the zone in SQL, `Sql.Raw<bool>("{Due} > {Closed} AT TIME ZONE 'UTC'")`
  (`Two_columns_are_refused_exactly_where_one_has_a_time_zone`,
  [#731](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/731)).
- **A `date` column beside a `timestamp with time zone` column.** PostgreSQL reads the day as midnight in
  the time zone of the session. EF Core's query does the same, but a guard would let rows go. In SQL,
  cast the day first: `Sql.Raw<bool>("{Due} > {Day}::timestamp AT TIME ZONE 'UTC'")`
  (`A_guard_over_a_date_answers_by_the_sessions_time_zone_and_the_way_out_does_not`,
  [#742](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/742)).
- **A value the column's type cannot hold,** such as a `DateTime` that is not UTC for a
  `timestamp with time zone`, a `TimeSpan` of 25 hours for a `time`, or a `DateTime` with a time of day for a `date`.
  The message says what to write instead
  (`The_message_has_the_value_the_column_holds_and_the_operator_that_keeps_the_rows`,
  [#696](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/696)).
- **A value beside a column type nobody has measured,** such as a domain, a type of NodaTime, or an `int` you store
  as `money`. 5.x wrote the SQL and nobody had checked what it means. Put that part of the lambda into
  `Sql.Unchecked(…)`, as in `x => Sql.Unchecked(x.Zone == "north")`. The SQL is the one you had, so the
  migration has no operations for it
  (`Inside_the_marker_each_declaration_is_the_one_preview_7_stored_without_it`,
  [#715](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/715)).
- **An enum mapped with `MapEnum`, compared by `<` or `>`.** PostgreSQL has an order of its own for it. Use
  `==`, or put the comparison into `Sql.Unchecked(…)` to keep PostgreSQL's order
  (`An_order_over_an_enum_type_is_refused_whatever_order_the_model_has_the_labels_in`,
  [#720](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/720)).
- **A key that joins an array,** `x.Title + x.Tags` with a `string[]`. PostgreSQL puts the title into the array, and
  C# has `System.String[]` there. Give each property a key of its own, or put the key into `Sql.Unchecked(…)`. For
  `x.Title + x.Tags` that keeps the index you have. With a number in the key, or for `x.Tags + x.Nick` where
  `Nick` can be null, the next migration drops the index and creates it once
  (`The_key_preview_7_stored_is_kept_in_the_marker_where_the_query_has_its_text`,
  [#756](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/756)).
- **A `circle`, a `box` or a `path` compared with a value.** PostgreSQL's `=` compares their size. Write
  `Sql.Raw<bool>("{Zone} ~= CIRCLE '<(0,0),1>'")`, or for a path what you need to know about it
  (`A_shape_is_refused_with_the_operator_that_compares_it_where_there_is_one`,
  [#700](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/700)).

## What a convention adds

### A condition a convention adds

In 5.x a loop could give the indexes and constraints of an entity type one more condition after
they were declared:

```csharp 5.x
foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("DeletedOn") is not null))
{
    entityType.AddComplexIndexFilter("{DeletedOn} IS NULL", index => index.IsUnique);
    entityType.AddExclusionConstraintFilter("{DeletedOn} IS NULL");
}
```

Now the condition is a value, and `Redeclare` adds it to each declaration:

```csharp
var live = PgSchema.Where<object>(x => Sql.Raw<bool>("{DeletedOn} IS NULL")).Predicate;
foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("DeletedOn") is not null))
{
    entityType.Redeclare<PgIndex>(index => index is PgIndex.BTree { Unique: not null } ? index.AndWhereUnchecked(live) : index);
    entityType.Redeclare<PgExclusion>(exclusion => exclusion.AndWhereUnchecked(live));
}
```

The first migration after the move has no operations. That holds for a declaration without a
condition of its own and for one that has one, as SQL or as a lambda. 5.x stored
`(its own) AND (the convention's)`, and `AndWhereUnchecked` writes the same.
`LegacyConventionHandoverTests` holds it against a snapshot 5.6.0 wrote. `LegacyConventionLiveTests`
compares the database with the one 5.6.0's script builds, on PostgreSQL 16 and 18.

Good to know:

- **You write the condition once, for no entity type in particular.** `object` is enough, since the
  SQL names the property. `{DeletedOn}` is the column of that property on each entity type the
  condition is added to. The property can be a shadow property.
- **`AndWhereUnchecked` gives up a check.** Nothing checks at compile time that the condition fits
  the entity type, because the loop knows none when you compile it. Where you know the entity type,
  write `pg.BTree(…).AndWhere(…)` in `DeclarePostgres`. A condition written for another entity type
  does not compile there (`A_condition_made_for_another_entity_type_does_not_compile`).
- **A condition you hold as a `Predicate`, like `live`, also goes onto what `pg` hands out:**
  `pg.BTree(x => x.Number, where: x => x.PaidOn == null).AndWhereUnchecked(live)`. It joins `live` to
  the index's own condition, as `AndWhere` does, and you get the index back in its own type.
  `Map(d => d with { Where = live })` replaces the index's own condition instead, so the index
  covers other rows
  (`A_bare_predicate_added_to_what_the_factory_hands_out_is_joined_as_the_record_joins_it`).
- **Run the loop after the declarations it is for.** It changes what is declared when it runs.
- **Keep the loop in `OnModelCreating`, not in an `IModelFinalizingConvention`.** Such a convention, added
  in `ConfigureConventions`, runs after SchemaKit has turned your lambdas into SQL. A `Redeclare` there
  that adds a lambda, or that changes a declaration with a lambda, throws when your model is built
  (`What_a_late_convention_changes_with_a_lambda_is_refused_and_the_way_out_works`).
- **`Redeclare` returns how many declarations it changed,** as 5.x's two calls did.
- **A loop that runs twice changes nothing the second time.** `AndWhereUnchecked` does not add a
  condition that is the declaration's last one already
  (`The_convention_run_twice_changes_nothing_the_second_time`).

### An index a convention adds

5.x's `AddComplexIndex` declared an index on an entity type a loop found. `DeclarePostgresUnchecked`
does that now:

```csharp
foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => e.FindProperty("DeletedOn") is not null).ToList())
    modelBuilder.Entity(entityType.ClrType).DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("DeletedOn"))])]);
```

You hand it the record, with each key as the path of a property. Nothing checks the path at compile
time. On SQL Server the call is `DeclareSqlServerUnchecked`. The first migration has no operations
(`An_index_a_convention_added_is_no_operations_when_a_loop_declares_it`, on PostgreSQL).

## A member of a value object

In 5.x a lambda could go one step past a property with a value converter, to a member of the value
object. `x.Email.Value` was the `Email` column whenever the converter stored a value of the member's
type:

```csharp 5.x
member.HasExpressionIndex(x => x.Email.Value.ToLower(), isUnique: true, indexName: "ux_member_email");
member.HasComplexIndex(x => x.Email.Value, isUnique: true);
member.HasComplexIndex(x => x.Kind, x => x.Email.Value != "nobody@example.org", indexName: "ix_member_kind");
member.HasExclusionConstraint(x => x.Email.Value, x => x.During);
```

**When you wrote the converter as that member,** `HasConversion(x => x.Value, …)`, every lambda
above stays as it is: `pg.Unique(x => x.Email.Value.ToLower(), name: "ux_member_email")`.

**When a library generated the converter,** it often calls a method to read the value. Nothing then
tells SchemaKit which member the column holds, and the lambda through `Value` throws
(`InvalidOperationException`): "The path 'Email.Value' on Member goes past the property 'Email' to
'Value'. …" Name the property in place of its member:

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

Each of the four is the object 5.x created, and the first migration after the move has no operations
for it. `LegacyValueObjectHandoverTests` holds that in both directions, against a snapshot written in
the test in 5.x's form, not one 5.x wrote.

Good to know:

- **Do this only when the column holds exactly that member.** SchemaKit cannot check it for a
  converter that calls a method. `x.Email.Domain` is a part of the column, and an index on `{Email}`
  would be an index on the whole address. 5.x went by the member's type alone and built that index
  without an error ([#222](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/222)).
- **`{Email}` is the property, not a column name.** SchemaKit writes the column for it. SQL you write
  yourself is not checked, and a renamed column rebuilds the index. The
  [README](../README.md#sql-you-write-yourself) says more, and what `T` is for.
- **A condition stays a lambda.** The property's converter writes the value you compare with, so the
  condition is the text 5.x stored.
- **A name you did not state stays the same.** The default name is built from the column, for
  `lower({Email})` as it was for `lower({Email.Value})`.
- **Where it fails.** A condition through the member fails when your model is built, so your
  application fails too. A key or an element through the member fails in `migrations add`.
- **A value object that can be null.** When the value object is a struct and the property is nullable,
  C# reads the member through the nullable's own `Value`: `x.Nick!.Value.Value`. That is the `Nick`
  column, in a key and in a condition. A comparison also keeps the rows where the property is null:
  `x.Nick!.Value.Value != "none"` is `("Nick" <> 'none' OR "Nick" IS NULL)`. EF Core writes the same
  SQL when your query compares the property with a value of its own type. On such a property, write
  the converter as `HasConversion(x => x!.Value.Value, …)`, or pass a `ValueConverter` over the struct
  (`ModelFactsBindingTests`).
- **A member that is an enum.** You can compare it with an enum value, with `==`, `!=`, `<`, `<=`,
  `>` or `>=`. SchemaKit writes the enum's number, as the column stores it. When a library generated
  the converter, or the column stores the enum's name, your model fails to build
  (`InvalidOperationException`). For `==` and `!=`, compare the property with a value of its own type,
  as in the sample above (`ModelFactsBindingTests`). An order has no lambda on the property: write it
  as SQL with the property's path, such as `Sql.Raw<bool>("{Grade} > 0")` (`RefusalAdviceTests`).
- **A member that is a date or a time.** An order works on it too, as in
  `x.Starts.Value >= new DateOnly(2026, 1, 1)`, when the converter stores the member as it is
  (`An_order_through_a_member_stored_as_its_own_type_is_bound_whatever_the_type`).
- **A converter that changes the member.** `HasConversion(x => (int)x.Value, …)` over a `decimal`
  stores another value than the member, so the column does not hold it. Your model fails to build when
  a condition reads the member (`InvalidOperationException`), and `migrations add` fails for a key.
  Name the property, as in the sample above. Its converter then writes the value you compare with: a
  rating of 2.5 is `"Rating" = 2`, which is what EF Core's query writes. A converter that keeps every
  value keeps the lambda: to `Nullable<T>`, from an integer type to a wider one or to `decimal`, and
  of an enum to the number its column holds (`ConvertedMemberTests`).
- **An expression over such a property has no lambda yet:**
  [#266](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/266).

## Migrations 5.x wrote

They stay in your project, and you change nothing in them. SchemaKit applies them to a new database:

| The migration has | On a new database | Held by |
|---|---|---|
| Exclusion constraints | They are SQL in the migration and run as they are | `LegacyHandoverLiveTests` |
| An index on columns | It is EF Core's own `CreateIndex` and runs as it is | `LegacyIndexReplayLiveTests` |
| An index with an expression, or with `NULLS FIRST` or `NULLS LAST` | SchemaKit creates it with the statement 5.6.0 wrote for it | `LegacyIndexReplayTests`, `LegacyIndexReplayLiveTests` |
| Any index on SQL Server | It is EF Core's own `CreateIndex` and runs as it is | `The_migration_5x_scaffolded_applies_through_SchemaKit_as_5xs_script_does` |
| A temporal constraint, written by 5.0.2 or later | It is SQL in the migration and runs as it is, on PostgreSQL 18 | `TemporalHandoverLiveTests` |
| A temporal constraint or a temporal foreign key, written by 5.0.1 or earlier | The migration fails, see below | `The_same_migration_with_the_temporal_constraint_as_5_0_1_scaffolded_it_is_refused` |

Good to know:

- **An index with an expression from before 5.0.0 may differ between databases.** Those versions of
  5.x created such an index without `DESC` and without a null order. A database you built then has it
  without them. One you build from the same migration now has them, as it would with 5.6.0.
- **`migrations script --idempotent` fails for such an index built `CONCURRENTLY`.** 5.6.0 wrote the
  statement into a `DO` block of that script, where PostgreSQL rejects it (25001). `migrations script`
  and `dotnet ef database update` run it
  (`An_idempotent_script_with_an_index_built_concurrently_is_refused`).
- **A temporal constraint from 5.0.1 or earlier needs a change by hand.** 5.x marked an operation
  that only its own SQL generator could write. Npgsql's would write a plain unique constraint under
  that name, or a plain foreign key, so the migration fails and names the operation
  ([#110](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/110),
  [#28](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/28)). Apply that
  migration with 5.x, or replace the operation with `migrationBuilder.Sql(…)` and the statement the
  message describes.

## Check the database after the move

Your model now declares with SchemaKit what 5.x created. On PostgreSQL, `VerifySchemaKitAsync` tells
you whether the database holds exactly that:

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

It reads the database's catalog, so it does not depend on the snapshot or on the migrations history.
Run it against a copy of each database you keep. The
[page on the check](check-the-database.md) says what each finding means and what the check
needs on the server.

`PgShadowLiveTests` runs it on databases that 5.x built, on PostgreSQL 16 and 18:

- **The 32 indexes** that the script of 5.6.0 creates: every one is `Present`.
- **The five exclusion constraints** of the migration 5.6.0 wrote: every one is `Present`.
- **A condition a convention added:** with the loop of
  [a condition a convention adds](#a-condition-a-convention-adds) the database is clean. Without the
  loop, nine indexes and constraints are `Different`, each in its condition.

Good to know:

- **On SQL Server every index is `Unverifiable`.** The check reads PostgreSQL's catalog in this
  release, so `IsClean` is false there.
- **It checks what you declare with SchemaKit.** A temporal constraint or an index you moved to EF
  Core's or Npgsql's own API is not in the report.

## What cannot move yet

`migrations add` fails when your snapshot holds something of 5.x that nothing registered reads,
whatever your model declares
([#93](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/93)). Otherwise the next
migration would create those objects a second time, or never drop them. The message names the
annotation (`UnreadLegacyAnnotationTests`):

| The snapshot has | What to do |
|---|---|
| Temporal foreign keys, `CustomTemporal:ForeignKeys` | Go back to 5.6.0 and [take them out there first](#a-temporal-foreign-key-on-npgsqls-withperiod) |
| Indexes, `CustomIndex:CompositeIndexes`, or `CustomIndex:IsIndexed` on a property | On PostgreSQL and SQL Server, [register the provider's package](#register-schemakit). On SQLite, keep the project on 5.x: SchemaKit has no package for SQLite yet |
| Temporal constraints, `CustomTemporal:Constraints` | [Register the PostgreSQL package](#register-schemakit) |
| Exclusion constraints, `CustomExclusion:Constraints` | [Register the PostgreSQL package](#register-schemakit) |

## Every other 5.x API

### Read what your model declares

| 5.x | SchemaKit | Held by |
|---|---|---|
| `GetDeclaredExclusionConstraints()`, `GetExclusionConstraints()` | `entityType.GetDeclarations<PgExclusion>()`, on the entity type that declares it | `PgExclusionDeclarationTests` |
| `FindExclusionConstraint(name)` | `entityType.FindDeclaration<PgExclusion>(name)` | `Names_are_compared_as_they_are_written` |
| `GetDeclaredComplexIndexes()`, `GetComplexIndexes()` | `entityType.GetDeclarations<PgIndex>()`, or with `SqlServerIndex`, on the entity type that declares it | `PgIndexDeclarationTests`, `SqlServerIndexDeclarationTests` |
| `FindComplexIndex(name)` | `entityType.FindDeclaration<PgIndex>(name)` | `Names_are_compared_as_they_are_written` |
| `ExclusionConstraintDeclaration`, `ExclusionPartDefinition` | `PgExclusion`, `ExclusionElement` | `PgExclusionDeclarationTests` |
| `ComplexIndexDeclaration`, `CompositeIndexDefinition`, `IndexPartDefinition` | `PgIndex` or `SqlServerIndex`, and the keys in it | `PgIndexDeclarationTests`, `SqlServerIndexDeclarationTests` |

`GetDeclarations` answers for one entity type. For the whole model, or for a base type's declarations
too, call it on each entity type.

### What is gone

These have no replacement, on purpose:

| 5.x | Why it is gone |
|---|---|
| `ComplexIndexBuilder`, `IIndexAnnotationBuilder` | A declaration is a value you make in one call, with named arguments |
| `ComplexIndexAnnotations`, `NpgsqlExclusionAnnotations` | What SchemaKit stores in your model has no public keys. It reads 5.x's `CustomIndex:…` and `CustomExclusion:Constraints` from a snapshot, and `migrations add` fails when your own model still has one |
| `CompositeIndexSerializer`, `IndexPartsSerializer`, `ResolvedIndexPart` | The stored form is SchemaKit's own |
| `IndexNameScope` | The provider's package knows where a name has to be unique |
| `CustomDesignTimeServices`, `NpgsqlComplexIndexDesignTimeServices`, `SqlServerComplexIndexDesignTimeServices` | `UseSchemaKit()` covers `dotnet ef` too |
| `CustomMigrationsModelDiffer`, its virtual methods and its `RuntimeWiringSentinel`, `NpgsqlComplexIndexMigrationsModelDiffer`, `SqlServerComplexIndexMigrationsModelDiffer`, `NpgsqlComplexIndexSqlGenerator` | SchemaKit's services are internal. A package of your own [adds objects through the contributor contract](write-your-own-package.md), which is experimental (`SK9001`) and stays so in `11.0.0` |

## Limits of this preview

- **A table without a declaration that moves back to the default schema.**
  `ToTable("role_grants", "grants")` becomes `ToTable("role_grants")`, and Npgsql writes no statement
  for the move, so the table stays in `grants`. The `Down` of every move into a schema is such a move
  too. When the table has a declaration, the migration moves it with a statement of its own
  (`A_table_leaves_the_default_schema_and_comes_back`). For any other table, name the schema:
  `ToTable("role_grants", "public")`. It is Npgsql's to fix
  ([#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105)).
- **A `TimeRange` column of CodoMetis.ValueRanges `11.0.0-preview.1`** needs one more line. From
  `11.0.0-preview.2` on it does not. The [page on these ranges](value-ranges.md)
  has the line and the tests.
- **`11.0.0-preview.1` of SchemaKit restores Npgsql's rc.3.** Later previews restore 11.0.0. The
  [README](../README.md#platform) says how to get 11.0.0 with `preview.1`.
