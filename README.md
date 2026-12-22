# CodoMetis.EFCore.SchemaKit

[![NuGet](https://img.shields.io/nuget/vpre/CodoMetis.EFCore.SchemaKit)](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit)
[![Build & Tests](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/actions/workflows/dotnet.yml/badge.svg)](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/actions/workflows/dotnet.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](https://dotnet.microsoft.com)

Schema objects EF Core 11 has no API for, declared in your model and carried by your migrations.
A declaration reaches the database through every path EF Core turns a model into DDL:
`migrations add`, `EnsureCreated()`, `GenerateCreateScript()` and the pending-changes check.
The successor of `EFCore.ComplexIndexes` 5.x, with a new API.

> **`11.0.0-preview.6` is a preview.** It declares two kinds of object on PostgreSQL, exclusion
> constraints and indexes, and checks whether a database has them. On SQL Server it declares
> clustered and nonclustered indexes. Any API may change before `11.0.0`. The stored form of a declaration, which lands in
> your model snapshot, is not final either: a later preview may ask you to scaffold your migrations
> again. Scaffolding again does not change a database you already built, so try a preview on a
> database you can build again. The permanent promise for the snapshot starts at `11.0.0`.

```csharp
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;

public sealed class RoleGrant
{
    public int Id { get; set; }
    public int GranteeId { get; set; }
    public int RoleId { get; set; }
    public NpgsqlRange<DateOnly> Period { get; set; }
    public DateOnly? RevokedOn { get; set; }
    public string? Note { get; set; }
}

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            // No two grants of one role to one grantee overlap in time, among those not revoked.
            pg.Exclusion(
                pg.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period),
                where: x => x.RevokedOn == null,
                deferral: Deferral.InitiallyDeferred,
                name: "ex_role_grant_active_period"),
        ]);
}
```

The wiring is one call, inside `UseNpgsql`:

```csharp
services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString, o => o.UseSchemaKit()));
```

`migrations add` writes the constraint as SQL into the migration, and the extension that `=` on an
integer needs under GiST before it:

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_active_period EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL) DEFERRABLE INITIALLY DEFERRED;
```

A constraint of equality elements only does not compile: `pg.Equal(…)` alone is a draft that
`pg.Exclusion` does not take, since such a constraint is a unique constraint. A condition is a
lambda over the entity being configured, translated where it is written; one the translator has no
SQL for fails in `OnModelCreating`, not in a migration.

## Indexes

You declare an index in the same list. `pg.BTree` is a B-tree index and `pg.Unique` a unique one.
A key is a property or an expression, and `pg.Key` gives a key an order:

```csharp
modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
[
    // One grant per grantee and role among those not revoked.
    pg.Unique(
        [pg.Key(x => x.GranteeId), pg.Key(x => x.RoleId)],
        where: x => x.RevokedOn == null,
        include: [x => x.Note],
        nullsDistinct: false,
        name: "ux_role_grant_active"),

    pg.BTree(
        [pg.Key(x => x.Note!.ToLower()), pg.Key(x => x.RevokedOn).Desc().NullsLast()],
        name: "ix_role_grant_note"),
]);
```

`migrations add` writes one statement for each:

```sql
CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NULL;
CREATE INDEX ix_role_grant_note ON role_grants ((lower("Note")), "RevokedOn" DESC NULLS LAST);
```

An expression is spelled as Npgsql spells the same lambda in a query, so PostgreSQL can use the
index for `Where(x => x.Note!.ToLower() == "a")`. A test asks the server's planner for that, with
sequential scans switched off: on a small table the planner may still prefer one.

The other access methods have a method each, with the options PostgreSQL has for them:

```csharp
modelBuilder.Entity<Document>().ToTable("documents").DeclarePostgres(pg =>
[
    pg.Gin(x => x.Tags, name: "ix_doc_tags"),
    pg.Gist([pg.Key(x => x.Rank), pg.Key(x => x.Period)], include: [x => x.Title], name: "ix_doc_rank_period"),
    pg.Hash(x => x.Title, fillFactor: 80, name: "ix_doc_title_hash"),
    pg.Brin(x => x.Rank, pagesPerRange: 16, name: "ix_doc_rank_brin"),
    pg.BTree([pg.Key(x => x.Title).Collate("C").Ops(BTreeOpClass.TextPatternOps)], name: "ix_doc_title"),
]);
```

```sql
CREATE INDEX ix_doc_tags ON documents USING gin ("Tags");
CREATE INDEX ix_doc_rank_period ON documents USING gist ("Rank", "Period") INCLUDE ("Title");
CREATE INDEX ix_doc_title_hash ON documents USING hash ("Title") WITH (fillfactor = 80);
CREATE INDEX ix_doc_rank_brin ON documents USING brin ("Rank") WITH (pages_per_range = 16);
CREATE INDEX ix_doc_title ON documents ("Title" COLLATE "C" text_pattern_ops);
```

What PostgreSQL has no statement for does not compile. `pg.Gin(…)` has no `include:`, a key with
`Desc()` does not go into `pg.Gist([…])`, and a GIN operator class such as
`GinOpClass.JsonbPathOps` does not go onto a B-tree key. `Collate` exists on a key of text only.

`concurrently: true` builds an index without locking the table against writes. Every method
takes it:

```csharp
modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
[
    pg.BTree(x => x.RoleId, concurrently: true, name: "ix_role_grant_role"),
]);
```

```sql
CREATE INDEX CONCURRENTLY ix_role_grant_role ON role_grants ("RoleId");
```

PostgreSQL does not run this statement in a transaction, so the migration runs it outside its own
(`suppressTransaction: true`). Beside the statement, the migration notes which index it is for, in
an annotation named `CodoMetis:SchemaKit:Object`.

- **`migrations script --idempotent` fails for such a migration** (`InvalidOperationException`)
  and names the index. An idempotent script holds every statement in a `DO` block, where
  PostgreSQL rejects this one (25001). `migrations script`, a bundle, `dotnet ef database update`
  and `Migrate()` all run it.
- **The migration is not applied as one.** What stands before the statement is committed when the
  statement starts. If the build then fails, for example a unique index on rows that are not
  unique (23505), PostgreSQL keeps an invalid index under the name. Applied again, the migration
  starts from its first statement, and one that cannot run twice fails there, such as an added
  column (42701).
- **Give such an index a migration of its own.** Then a failed build is mended by dropping the
  invalid index, fixing the rows and applying the migration again.
- **A changed index keeps the old one until the new one is built.** The migration builds the new
  index beside the old one as `{name}_ccnew`, the name PostgreSQL itself uses in
  `REINDEX CONCURRENTLY`. Then it drops the old index and renames the new one, in one
  transaction. A unique index holds the whole time. If the build fails, the old index is still
  there and valid, and an invalid `{name}_ccnew` is left: fix the rows, drop that index and apply
  the migration again. A name too long for the suffix is cut to the 63 bytes PostgreSQL keeps.
- **A new name and a change at once are two indexes.** The migration drops the old index and
  then builds the new one, so the table is without either during the build. Change the index in
  one migration and rename it in another to avoid that. The same holds where a renamed column or
  table rebuilds an index with SQL of your own.
- **A drop and a rename are written as for any index.**
  Adding `concurrently:` to an index you already declared, or taking it away, is no migration.

A key or a condition can read a member of a JSON document, which is a complex property mapped
with `ToJson()`. The document itself can be a key too:

```csharp
modelBuilder.Entity<Customer>(customer =>
{
    customer.ToTable("customers");
    customer.ComplexProperty(x => x.Prefs, prefs => prefs.ToJson("prefs"));
    customer.DeclarePostgres(pg =>
    [
        pg.BTree(x => x.Prefs.Rank, name: "ix_customer_rank"),
        pg.BTree(x => x.Name, where: x => x.Prefs.Active, name: "ix_customer_active"),
        pg.Gin(x => x.Prefs, GinOpClass.JsonbPathOps, name: "ix_customer_prefs"),
    ]);
});
```

```sql
CREATE INDEX ix_customer_rank ON customers ((CAST(prefs ->> 'Rank' AS integer)));
CREATE INDEX ix_customer_active ON customers ("Name") WHERE (CAST(prefs ->> 'Active' AS boolean));
CREATE INDEX ix_customer_prefs ON customers USING gin (prefs jsonb_path_ops);
```

A member is written as Npgsql writes it in a query, so PostgreSQL uses `ix_customer_rank` for
`Where(x => x.Prefs.Rank == 5)`. A test asks the server's planner for that, for each kind of
member.

- **A date or a time in the document cannot be a key or stand in a condition.** `migrations add`
  fails and names the member (`InvalidOperationException`). A query reads such a member through
  a cast that PostgreSQL rejects in an index (42P17). Keep the value in a column of its own.
- **`HasColumnType` on a member you index fails in `migrations add`.** The model snapshot does
  not keep it for a member, so every later migration would rebuild the index. `HasPrecision`,
  `HasMaxLength` and a value converter are kept.
- **`include:` takes columns.** The document's column is one; a member of it is not.
- **Not yet:** a member of an element of a collection in the document, and an owned type mapped
  with `ToJson()`. Both fail in `migrations add`.

Good to know:

- **A storage parameter out of PostgreSQL's range throws where you write it**
  (`ArgumentOutOfRangeException`): `fillFactor:` is 10 to 100, `pagesPerRange:` 1 to 131072,
  `pendingListLimit:` 64 or more.
- **A changed storage parameter is a drop and a create.** PostgreSQL can set one in place, which
  leaves the pages that exist as they were.
- **One of PostgreSQL's own operator classes on a column whose type does not take it fails in
  `migrations add`,** such as `GinOpClass.JsonbPathOps` on a `text[]` column. A class an extension
  brings, `new GinOpClass("gin_trgm_ops")`, is written as you give it.
- **A class or a collation in a schema the search path does not include takes that schema.** An
  extension created with `CREATE EXTENSION pg_trgm WITH SCHEMA extensions` has its classes there:
  write `new GinOpClass("gin_trgm_ops") { Schema = "extensions" }`, and the migration writes
  `extensions.gin_trgm_ops`. For a collation, write `.Collate("note_c", schema: "extensions")`.
  Give the schema and the name separately. `new GinOpClass("extensions.gin_trgm_ops")` is one
  name with a dot in it, and the migration fails when it runs (42704).
- **A class or a collation written with its schema is another index than the same one without
  it,** even where both name one object: `pg_catalog.text_pattern_ops` and `text_pattern_ops`,
  for one. A model that changes from one to the other drops and creates the index.
  `VerifySchemaKitAsync()` calls the index present against either.
- **A GiST key on a scalar column needs `btree_gist`,** and the migration installs it, as for an
  exclusion constraint. A key that names an operator class, `.Ops(new GistOpClass("gist_int4_ops"))`,
  gets no extension from the migration: declare it with `HasPostgresExtension("btree_gist")`.
- **`nullsDistinct:` is a parameter of `pg.Unique` only.** PostgreSQL has `NULLS NOT DISTINCT` for
  a unique index and for no other.
- **`include:` takes properties.** An expression there throws in `OnModelCreating`
  (`ArgumentException`).
- **The default name is EF Core's,** `IX_{table}_{keys}`. If you declare the same index with
  `HasIndex` as well, the model is rejected (`SK1001`): keep one of the two.
- **EF Core's own index metadata does not hold the index.** `GetIndexes()` does not list it;
  `GetDeclarations<PgIndex>()` does.

## SQL you write yourself

Where no lambda says what you need, write the SQL into the lambda with `Sql.Raw<T>`. It goes
wherever a lambda goes: a key, an element of an exclusion constraint, a condition. `{Note}` stands
for the column of the property `Note`:

```csharp
modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
[
    pg.BTree(
        [pg.Key(x => Sql.Raw<string>("upper({Note})")).Desc(), pg.Key(x => x.RoleId)],
        where: x => x.GranteeId > 0 && Sql.Raw<bool>("{RoleId} % 2 = 0 OR {Note} ~ '^x'"),
        name: "ix_role_grant_mixed"),
]);
```

```sql
CREATE INDEX ix_role_grant_mixed ON role_grants ((upper("Note")) DESC, "RoleId") WHERE ("GranteeId" > 0 AND ("RoleId" % 2 = 0 OR "Note" ~ '^x'));
```

`T` is what the SQL evaluates to. It decides which options the key has, as a property's type
does: `Collate` for a `string`, `Overlaps` for a range.

Good to know:

- **Your SQL reaches the database as you wrote it.** SchemaKit does not check it and does not
  quote a name in it. Alone in a lambda it is written as it is, and as a part of a larger
  expression it gets parentheses around it.
- **Name a column with `{Property}` where you can.** The placeholder becomes the column's name,
  quoted where PostgreSQL needs it, and keeps up with a renamed column. A path through a complex
  property works too: `{Address.City}`. A placeholder that names no property makes the model
  fail when it is built (`InvalidOperationException`), not only in `migrations add`. The one
  exception is SQL that is a placeholder and nothing else, `Sql.Raw<int>("{Rank}")` as a key: that
  is the column, and a wrong name fails in `migrations add`.
- **Braces do not go together with an escape string or a dollar-quoted literal.** A `{…}`
  inside a plain `'…'` literal is left alone. SchemaKit does not read PostgreSQL's other two
  kinds of literal, so SQL that has braces and a backslash before a quote, or a dollar quote,
  throws in `OnModelCreating` (`NotSupportedException`). Write the literal with plain quotes, or
  the column names without braces.
- **A renamed column or table rebuilds the object.** SchemaKit cannot see which columns your SQL
  reads outside the placeholders, so the migration drops the index or constraint before the
  rename and creates it again after it.
- **`T` says whether the SQL can be NULL.** `Sql.Raw<int>` never is, `Sql.Raw<int?>` can be, and
  so can a reference type such as `string`. A comparison with SQL that can be NULL gets the same
  `OR … IS NULL` a nullable property gets, so `Sql.Raw<string>("…") != "a"` keeps the rows C#
  keeps.
- **Text from a variable is read once.** `Sql.Raw<bool>(sql)` takes what `sql` holds when
  `OnModelCreating` reaches the line.
- **A namespace named `Sql` in your project hides the class.** Add
  `using Sql = CodoMetis.EFCore.SchemaKit.Sql;` inside your namespace.

## Ranges of CodoMetis.ValueRanges

[CodoMetis.ValueRanges](https://www.nuget.org/packages/CodoMetis.ValueRanges.EFCore.PostgreSQL)
stores its range types in PostgreSQL's range and multirange columns. You declare a constraint or
an index over such a column like over any other. For `&&` in a constraint, use
`WithUncheckedOperator`:

```csharp
modelBuilder.Entity<Booking>().ToTable("bookings").DeclarePostgres(pg =>
[
    // During is a DateRange of ValueRanges here, which is a daterange column.
    pg.Exclusion(pg.Equal(x => x.RoomId).WithUncheckedOperator(x => x.During, "&&"), name: "ex_booking_room_during"),
    pg.Gist(x => x.During, name: "ix_booking_during"),
]);
```

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE INDEX ix_booking_during ON bookings USING gist ("During");
ALTER TABLE bookings ADD CONSTRAINT ex_booking_room_during EXCLUDE USING gist ("RoomId" WITH =, "During" WITH &&);
```

Call both `UseSchemaKit()` and ValueRanges' `UseValueRanges()` inside `UseNpgsql`, in either
order. Neither package references the other. SchemaKit reads the column's type, `daterange`
here, and needs nothing else from ValueRanges.

This is tested against ValueRanges `11.0.0`, on PostgreSQL 16 and 18, for a
`DateRange`, a `DateRangeSet`, a `TimeRange` and the `LocalDateRange` of its
NodaTime package (`ValueRangesLiveTests`). For each of them the migration leaves the database
`EnsureCreated()` builds, PostgreSQL rejects a row that overlaps (23P01), and it accepts one that
is adjacent. PostgreSQL uses the GiST index for a query with `Overlaps`
(`The_planner_takes_the_index_for_the_overlap_query_EF_Core_writes`).

Good to know:

- **`pg.Overlaps` takes Npgsql's own ranges only.** A typed `Overlaps` for the types of
  ValueRanges comes with a package of ValueRanges
  ([CodoMetis.ValueRanges#540](https://github.com/CaffeinatedCoder/CodoMetis.ValueRanges/issues/540)).
  Until then `WithUncheckedOperator` with `&&` declares the same constraint. The migration and
  the database are the ones you get for a column of `NpgsqlRange<DateOnly>`
  (`A_column_of_ValueRanges_and_one_of_Npgsqls_own_are_the_same_database`).
- **The range can stand alone or come first.** `WithUncheckedOperator` is on `pg` too:
  `pg.Exclusion(pg.WithUncheckedOperator(x => x.During, "&&"))` is a constraint over the range
  alone, and `.Equal(x => x.RoomId)` after it adds the room as the second element
  (`A_constraint_with_the_range_first_is_migrated_to_what_EnsureCreated_builds_and_refuses_an_overlap`).
  It takes any operator but `=`. With `=` it throws in `OnModelCreating` (`ArgumentException`).
- **Elements you wrote as records stay the same constraint.** Before `pg` had
  `WithUncheckedOperator`, the range alone was
  `new PgExclusion.Gist([new ExclusionElement(new KeyTarget.Column("During"), ExclusionOperator.Overlaps)])`.
  Write it with `pg` now, and `migrations add` writes no operations
  (`Written_with_the_factory_a_constraint_is_the_declaration_a_snapshot_holds_from_the_records`).
- **A range needs no `btree_gist`.** The migration installs the extension for the `=` element. A
  constraint over the range alone installs nothing
  (`A_constraint_over_the_range_alone_applies_on_a_database_without_any_extension`).
- **A `TimeRange` column needs nothing extra from ValueRanges `11.0.0-preview.2` on.** Your
  model creates the type with `HasPostgresRange("timerange", "time")`, and the migration creates
  it before the table and the constraint. The model snapshot holds the property as
  `NpgsqlRange<TimeOnly>`, and the model and its snapshot differ in nothing, both ways
  (`The_snapshot_of_a_TimeRange_column_is_the_target_of_a_diff_with_or_without_SchemaKit`).
  With `11.0.0-preview.1`, EF Core threw (`NullReferenceException`) when computing the `Down` of
  a later migration, with or without SchemaKit, and the way round it was
  `MapRange<TimeOnly>("timerange")` beside `UseValueRanges()`
  ([CodoMetis.ValueRanges#561](https://github.com/CaffeinatedCoder/CodoMetis.ValueRanges/issues/561)).
  If your project has that line, you can keep it or take it out: with it, the migration and the
  database are the same
  (`With_timerange_mapped_to_Npgsqls_range_too_the_model_and_its_snapshot_differ_in_nothing`).
- **Coming from 5.x,** a constraint over such a column moves with no operations. The
  [guide](docs/moving-from-complexindexes-5x.md#call-by-call) has the row.

## Use one model on two databases

Your application may run on PostgreSQL and its tests on SQLite, with the same `DbContext`. SQLite
has no exclusion constraint, and `DeclarePostgres` throws there. Ask EF Core for the provider and
declare the PostgreSQL objects only on PostgreSQL:

```csharp
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;

public sealed class Order
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>();

        if (Database.IsNpgsql())
            modelBuilder.Entity<Order>().DeclarePostgres(pg => [pg.BTree(x => x.Number)]);
    }
}
```

On SQLite the context needs no `UseSchemaKit()`: `UseSqlite("…")` is enough. `EnsureCreated()`
creates the tables there, and the PostgreSQL index on PostgreSQL
(`One_model_with_a_check_of_the_provider_works_on_both`).

Good to know:

- **SQLite does not reject what PostgreSQL rejects.** A test on SQLite says nothing about a
  constraint that only PostgreSQL has. Test the constraint on PostgreSQL.
- **If you leave the check out, the model fails.** The error names your entity type and says to
  check the provider. SchemaKit never leaves a declaration out without an error.
- **Run `migrations add` with the provider the migrations are for.** With SQLite's options EF Core
  compares PostgreSQL's snapshot with a model that has no declarations. The new snapshot loses
  them, and no migration drops the objects.
- **Add `UseSchemaKit()` to SQLite's options if that could happen,** as in
  `options.UseSqlite("…").UseSchemaKit()`. `migrations add` then fails with those options, because
  the snapshot holds PostgreSQL's declarations (`The_other_providers_snapshot_is_refused`).

## Check what the database holds

`VerifySchemaKitAsync` asks the database whether it has what your model declares. It reads the
database's catalog and not the migrations history. So it finds an index someone dropped by hand,
and a database that was migrated without SchemaKit.

```csharp
using CodoMetis.EFCore.SchemaKit;
using Microsoft.EntityFrameworkCore;

public static class SchemaCheck
{
    public static async Task RunAsync(DbContext context, CancellationToken cancellationToken)
    {
        var report = await context.Database.VerifySchemaKitAsync(cancellationToken);
        if (report.IsClean) return;

        foreach (var verified in report.NotPresent)
            Console.WriteLine(verified);

        throw new InvalidOperationException("The database does not hold what the model declares.");
    }
}
```

Call it when your application starts, or in a pipeline step after
`dotnet ef database update`. A line of the report reads like this:

```text
Pg.Index 'ux_role_grant_active' on role_grants of RoleGrant: different: condition is ("RevokedOn" IS NOT NULL), declared ("RevokedOn" IS NULL)
Pg.Exclusion 'ex_role_grant_active_period' on role_grants of RoleGrant: missing
```

Each index and constraint you declare gets one finding:

- **`Present`**: it is there, and it is the one you declared.
- **`Missing`**: the table has no index or constraint of that name.
- **`Different`**: one of that name is there, and something about it is not what you declared.
  `Facets` lists each such thing, with what you declared and what the database has.
- **`Unverifiable`**: nothing could tell. `Reason` says why.

`IsClean` is true only when every finding is `Present`. One `Unverifiable` makes it false.

On PostgreSQL the check compares the table, the access method, uniqueness and
`NULLS NOT DISTINCT`, each key with its order, operator class and collation, the included columns,
the storage parameters and the condition. An operator class or a collation you wrote without a
schema is the one your database finds under that name. One of that name in another schema is
`Different`. One you wrote with its schema is the one in that schema. A parameter set on a class
by hand, such as `siglen`, is `Different` too. For a constraint it also compares the
operators and the deferral, and that the triggers PostgreSQL checks a deferrable one through are
enabled: a restore with `--disable-triggers` can leave them off. For a row guard it compares
what the trigger fires on, whether it is enabled, the function it calls and the condition. An index that a failed `CREATE INDEX CONCURRENTLY` left behind is invalid, and the
report says `Different` for it.

Good to know:

- **An expression or a condition is compared on a temporary table.** PostgreSQL keeps both in its
  own wording: `"Tag" <> 'blocked'` is stored as `(("Tag")::text <> 'blocked'::text)`. To compare
  them, the check creates your index or constraint on a temporary table that has your table's
  columns, reads it back, and rolls everything back. It takes no lock on your table and needs
  no privilege on it. No table and no savepoint is left behind. It needs a server that accepts
  writes, and the `TEMP` privilege on the database, which every role has unless someone
  revoked it.
- **Inside a transaction of yours, your work stays.** The check undoes what it did to a
  savepoint, and your transaction goes on. That also holds in a `TransactionScope`, and in a
  transaction you began on the connection itself.
- **Run it at a start or after a deploy, not every few seconds.** A check that creates a
  temporary table uses a transaction ID, and its rollback leaves dead rows in PostgreSQL's
  catalog for autovacuum to remove. For a health check that runs often, pass `ReadOnly`.
- **In a transaction you prepare for a two-phase commit, pass `ReadOnly`.** PostgreSQL does not
  prepare a transaction that created a temporary table, even after the rollback to a
  savepoint. `PREPARE TRANSACTION` fails (0A000), and your transaction is rolled back.
- **If your application sets `temp_buffers`, set it before the check, or pass `ReadOnly`.**
  After the check created a hash, GIN, SP-GiST or BRIN index on the temporary table, the
  connection rejects `SET temp_buffers` (22023). On PostgreSQL 16 that also holds after a GiST
  index and an exclusion constraint. A connection that goes back to the pool keeps this.
- **The check waits while another session holds an exclusive lock on your table,** as a
  migration that alters the table does. PostgreSQL reads the table to write out an index's
  keys and its condition.
- **To write nothing, pass the option.** With
  `VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = true })` the check only reads.
  An index or constraint with an expression or a condition is then `Unverifiable`. Everything
  else is compared as before.
- **On a server that accepts no writes those are `Unverifiable` too,** with PostgreSQL's error in
  the reason (25006). A standby is such a server, so run the check on the primary. The same
  holds for a role without `TEMP` (42501).
- **The same rows under another wording are `Different`.** PostgreSQL keeps a condition as it was
  written, so `NOT ("RevokedOn" IS NOT NULL)` in the database is not `"RevokedOn" IS NULL`.
- **SQL of your own that names its table with the schema** cannot be created on the temporary
  table (42P01), and the finding is `Unverifiable`. Write `bookings."RoomId"`, or the column
  alone, instead of `public.bookings."RoomId"`.
- **A table without a schema** is looked up where the connection's `search_path` finds it.
- **A declaration on a type of a TPC hierarchy** gets a finding for each table it is created in.
- **The role has to read the catalog.** Every role can, unless someone revoked that. Then every
  finding is `Unverifiable`.
- **It checks what you declare with SchemaKit.** It does not check tables, columns or EF Core's
  own indexes, and it does not report an index your model does not declare.

`PgCatalogProbeLiveTests` and `PgShadowLiveTests` hold each of these on PostgreSQL 16 and 18.
The consumer smoke test calls the check from the packed packages after every way of applying a
migration.

## When your model is rejected

`dotnet ef migrations add` fails when the database could not hold what your model declares, or when
no migration could create it. So do `EnsureCreated()`, the check for pending changes and
`VerifySchemaKitAsync()`. You get everything that is wrong at once, in one
`SchemaValidationException`:

```csharp
using CodoMetis.EFCore.SchemaKit;
using Microsoft.EntityFrameworkCore;

public static class DatabaseSetup
{
    public static async Task CreateAsync(DbContext context)
    {
        try
        {
            await context.Database.EnsureCreatedAsync();
        }
        catch (SchemaValidationException rejected)
        {
            foreach (var finding in rejected.Diagnostics)
                Console.WriteLine($"{finding.Id}: {string.Join(", ", finding.Details)}");
            throw;
        }
    }
}
```

Each finding has an `Id`, a `Message` that says what to do, and `Details`, its values by name. The
ids and the names of the details stay the same in later versions.

| Id | What is wrong | What to do |
|---|---|---|
| `SK1001` | Two objects have one name where the database allows it once | Rename one |
| `SK1002` | Two names may be one name to the database, for example because they differ only in case | Rename one |
| `SK1003` | One object is declared twice | Remove one of the two declarations |
| `SK1004` | Two objects of the model have one name, such as two overloads of a function | Rename one |
| `SK1005` | A declared object needs something your model does not have, such as the function a guard calls | Add it to the model |
| `SK1006` | Declared objects need each other in a circle, or one needs something that is created after it | Remove one of the needs |
| `SK1007` | A declaration on a derived type belongs on its base type, because the table or the column is the base type's | Declare it on the base type |
| `SK1008` | There is no one table for a declaration: its type has none, or is split over several | Change the mapping, or what the declaration reads |
| `SK1009` | The model still has an annotation of `EFCore.ComplexIndexes` 5.x | Remove it and declare the object |
| `SK3001` | A table on SQL Server gets a second clustered index | Make one of them nonclustered |
| `SK3002` | SQL Server cannot use a condition as an index's filter | Write the condition another way |

Good to know:

- **Catching `InvalidOperationException` works too.** `SchemaValidationException` derives from it.
- **Some errors come alone and have no id.** A property path that names no property is one, and so
  is a missing registration. They are plain exceptions, and you see them before the findings.
- **A finding is about your model, not about the snapshot.** A snapshot from an earlier version may
  hold what is rejected in a model. The next migration moves off it.
- **`SK2001` to `SK2017` come from the compiler.** They report a lambda that a declaration
  cannot use, on the line where you wrote it.

## Keep rows from being deleted

A row guard on PostgreSQL stops the delete of a row you want to keep. You say which rows with a
lambda. Declare the guard on the entity, and the function every guard calls on the model:

```csharp
modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);

modelBuilder.Entity<Invoice>().ToTable("invoices").DeclarePostgres(pg =>
[
    pg.DeleteGuard("rc_invoices_paid", when: x => x.PaidOn != null),
]);
```

`migrations add` writes the function once, and a trigger for each guard:

```sql
CREATE TRIGGER rc_invoices_paid BEFORE DELETE ON invoices FOR EACH ROW WHEN (OLD."PaidOn" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint();
```

The delete of a paid invoice now fails, whether it comes from `SaveChanges`, from
`ExecuteDelete` or from SQL someone typed. The error is the one a check constraint raises,
SQLSTATE 23514, with the guard's name. So your application catches it the same way:

```csharp
using Microsoft.EntityFrameworkCore;
using Npgsql;

public static class InvoiceDeletion
{
    /// <summary>False when the invoice is paid and stays.</summary>
    public static async Task<bool> TryDeleteAsync(DbContext context, object invoice)
    {
        context.Remove(invoice);
        try
        {
            await context.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.CheckViolation,
            ConstraintName: "rc_invoices_paid",
        })
        {
            return false;
        }
    }
}
```

Leave out `when:` to keep every row of the table.

Good to know:

- **Every guard has a name you choose.** Your application reads it from the error, so there is no
  default. A guard and a constraint of one table cannot share a name: the model is rejected
  (`SK1001`).
- **Declare the function too.** Without it `migrations add` fails, and the message has the line to
  write.
- **Null works as in C#.** `x => x.Status != "Draft"` also keeps a row without a status.
- **The delete of a parent fails when a child row is guarded.** A cascade deletes the child, so
  its guard stops the whole delete. The error names the child's table and the child's guard.
- **`TRUNCATE` is not stopped.** PostgreSQL runs no such trigger for it. The same holds for a
  session with `session_replication_role = replica`, which logical replication uses, and for a
  table whose owner disabled the trigger.
- **A new name is a rename,** and the error has the new name from then on. Any other change drops
  the guard and creates it again.
- **Renamed columns and tables are followed.** When a migration changes or drops a column the
  condition reads, it drops the guard first and creates it again afterwards. PostgreSQL would
  reject the change of the column otherwise.
- **SQL of your own** goes into the lambda, `when: x => Sql.Raw<bool>("{Reference} LIKE 'A-%'")`.
  Write each column as its property in braces. A column you name yourself makes the migration
  fail when it runs (42702).
- **On a type of a TPC hierarchy** the guard is created in the table of every type below it,
  under the one name. All of them call the one function.
- **`VerifySchemaKitAsync()` checks each guard.** A trigger that someone disabled, or changed in
  any way that matters, is `Different`. One with a condition needs the temporary table described
  [above](#check-what-the-database-holds).

`PgDeleteGuardTests` holds what `migrations add` writes and rejects, and `PgDeleteGuardLiveTests`
the rest on PostgreSQL 16 and 18. The consumer smoke test declares a guard from the packed
package and tries to delete a guarded row after every path it drives.

### The row guard's function

The function is `codometis_row_constraint()`. It is an object of its own, so you declare it on the
model's builder and not on an entity type:

```csharp
modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
```

`migrations add` writes it into the migration, after the tables:

```sql
CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = COALESCE(TG_ARGV[0], pg_catalog.format('%s on table %I violates row constraint %I', TG_OP, TG_TABLE_NAME, TG_NAME)), CONSTRAINT = TG_NAME, TABLE = TG_TABLE_NAME, SCHEMA = TG_TABLE_SCHEMA; END$$;
```

The message of the error is made from the operation, the table and the guard:
`DELETE on table invoices violates row constraint rc_invoices_paid`.

Good to know:

- **Once is enough.** `pg.RowConstraintFunction()` puts the function in the model's default
  schema, or in `public` when the model sets none. Every guard calls that one, whatever schema its
  table is in.
- **For another schema, name it in both places:** `pg.RowConstraintFunction("billing")`, and
  `functionSchema: "billing"` on each guard that calls it.
- **The function never changes.** Its name, its arguments and its body are SchemaKit's and stay
  as they are. The migration writes a plain `CREATE FUNCTION`, never `CREATE OR REPLACE`.
- **A function of that name that is there already is kept.** The migration fails when it runs
  (42723), whatever the other function's body, and nothing is replaced. So two contexts on one
  database each declare the function in a schema of their own.
- **The migration creates the schema too.** You can put the function in a schema that holds none
  of your tables. The migration that goes back drops the function and leaves the schema, as EF
  Core does with the schemas of your tables.
- **A function without a schema moves with the model's default schema.** The migration moves it
  with `ALTER FUNCTION … SET SCHEMA`, after EF Core has moved the tables, and creates the guards
  that call it again.
- **Dropping it fails while a trigger of your own calls it** (2BP01). The migration keeps both.
  Drop the trigger first.
- **`VerifySchemaKitAsync()` checks it.** It reports the function as an object of the model, with
  no entity type. A function of the name with another body, return type, language, volatility,
  security or settings is `Different`, with what differs named.

`PgRowConstraintFunctionLiveTests` holds each of these on PostgreSQL 16 and 18, after the
migration's commands, the plain script and the idempotent script applied twice.

## SQL Server

The SQL Server package declares clustered and nonclustered indexes, with a condition where you
want one. You call `UseSchemaKit()` inside `UseSqlServer`, and `DeclareSqlServer` in your model:

```csharp
services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString, o => o.UseSchemaKit()));
```

```csharp
var invoices = modelBuilder.Entity<Invoice>().ToTable("Invoices");
invoices.HasKey(x => x.Id).IsClustered(false);

invoices.DeclareSqlServer(ss =>
[
    ss.Clustered([ss.Key(x => x.IssuedOn).Desc(), ss.Key(x => x.Id)], name: "CX_invoices_issued"),
    ss.Nonclustered(x => x.CustomerId, where: x => x.PaidOn == null, include: [x => x.Total, x => x.PaidOn], name: "IX_invoices_unpaid"),
]);
```

`migrations add` writes each index into the migration as SQL. The package's
[README](src/CodoMetis.EFCore.SchemaKit.SqlServer/README.md) has every option, the forms a
condition can take, and what a migration does when your model changes.

Good to know:

- **`VerifySchemaKitAsync()` does not check SQL Server's indexes yet.** It reports each one as
  `Unverifiable` and opens no connection for it, so `IsClean` is false for a model with such an
  index. The check reads PostgreSQL's catalog in this release.
- **`migrations add` refuses what SQL Server would.** A second clustered index on a table is
  `SK3001`, with what has the table's clustered index already and what to change, and a
  condition SQL Server takes no filter of is `SK3002`, with the reason. Both arrive in one
  `SchemaValidationException` with every other finding of the model
  ([the list](#when-your-model-is-rejected)).
- **Apply a script with `sqlcmd -I`.** Without `-I`, `sqlcmd` runs with `QUOTED_IDENTIFIER`
  off, and SQL Server rejects an index with a condition there (Msg 1934). `dotnet ef database
  update`, a bundle and `Migrate()` need nothing.
- **Every migration path,** on SQL Server 2022. The consumer smoke test restores the packed
  package and checks each path against the server's catalog, and with rows the indexes have to
  reject.

## What this preview does

- **Exclusion constraints on PostgreSQL,** declared with `DeclarePostgres`: elements compared by
  `=` (`Equal`), by `&&` on a range or a multirange (`Overlaps`), or by any other operator
  (`WithUncheckedOperator`, as the first element or after another, checked by the database when
  the migration is applied); a condition;
  a deferral; a name, or a default one. An element may be a property, a path through a complex
  type, or an expression the translator renders, such as `x.Code.ToLower()`. `pg.Exclusion` is
  backed by GiST. `pg.SpGistExclusion(x => x.Period)` is backed by SP-GiST and takes one range.
- **SQL of your own** in a key, an element or a condition, with `Sql.Raw<T>("…")` inside the
  lambda ([above](#sql-you-write-yourself)).
- **Indexes on PostgreSQL,** declared with `DeclarePostgres`: B-tree and unique ones, hash, GiST,
  SP-GiST, GIN and BRIN. Keys are properties or expressions, with an operator class and, for
  text, a collation; a B-tree key is ascending or descending with its nulls first or last. A
  condition; included columns where the method has them; `NULLS NOT DISTINCT` for a unique index;
  each method's storage parameters; a name, or a default one.
  A renamed index is renamed, and anything else about it is a drop and a create. A table or column
  EF Core renames is followed, and a change of a column's type leaves the index in place.
  PostgreSQL drops an index with any column it reads, so the migration writes no drop for it and
  creates what you still declare.
- **Columns of CodoMetis.ValueRanges** as elements of a constraint and as keys of a GiST index
  ([above](#ranges-of-codometisvalueranges)).
- **Indexes on SQL Server,** declared with `DeclareSqlServer`: clustered and nonclustered, keys
  in either order, included columns, a condition on a nonclustered index, a fill factor and a
  compression ([above](#sql-server)).
- **A check of the database,** `VerifySchemaKitAsync` ([above](#check-what-the-database-holds)).
- **Row guards on PostgreSQL,** `pg.DeleteGuard("rc_invoices_paid", when: x => x.PaidOn != null)`:
  the delete of such a row fails with the guard's name, as a broken check constraint does
  ([above](#keep-rows-from-being-deleted)). The function they call is declared on the model with
  `pg.RowConstraintFunction()`.
- **Every migration path,** on PostgreSQL 16 and 18. The live tests apply each diff to a server in CI
  and compare the catalog it leaves with what `EnsureCreated()` builds for the same model.
- **Changes in place where PostgreSQL has one:** a renamed constraint is renamed. Anything else
  about a constraint is a drop and a create. A table or column EF Core renames is followed, and
  the constraint stays. A column EF Core drops is answered as the server answers it: PostgreSQL
  drops a constraint with a column it compares, and refuses to drop a column that only an
  expression or the condition reads, so there the constraint is dropped before and created after.
- **A table per concrete type (TPC):** a constraint declared on a type of such a hierarchy is
  created in that type's table and in the table of every type derived from it. The declaring
  type's table keeps a name you give, and a derived type's table gets it with the table's name
  behind it (`ex_reservation_stays`). Each table refuses its own overlapping rows; a row of one
  table and a row of another are not compared, since no constraint holds across tables.
- **A column only a derived type has,** where the derived type shares its base type's table: you
  declare the object on the base type, which owns the table, and name the column through the
  derived type, `pg.BTree(x => ((Stay)x).GuestId)` or `(x as Stay)!.GuestId`. Each sibling's
  property of the same name is its own column. The column is NULL in the rows of the other
  types, so a comparison on it gets the null test EF Core's query has for the same lambda. A
  declaration on the derived type itself is refused, since the object would cover its siblings'
  rows too.
- **An entity split over two tables:** a constraint is created in the table that has the columns
  it reads. One that reads a column of each table is refused, since a constraint is in one table.
- **`btree_gist`** is installed by the migration that first needs it, unless the model declares it
  with `HasPostgresExtension("btree_gist")` or calls `SuppressExtensionCreation()`. That call
  stops the migrations from creating any extension a declared object needs, so install each one
  yourself before the migration runs.
- **The move from `EFCore.ComplexIndexes` 5.x for exclusion constraints and indexes:** a snapshot
  5.x scaffolded is read, and a model that declares the same objects with SchemaKit scaffolds no
  operations.
  The [guide](docs/moving-from-complexindexes-5x.md) has each 5.x call and its new form.
- **Migrations 5.x scaffolded** apply to a new database, the ones with an index on an expression
  included: such an index is created by the statement 5.x wrote for it.
- **Guards** that refuse, with a message that names the fix: a declaration on a context without
  `UseSchemaKit()`, a second declaration of the same object, a name PostgreSQL would cut at 63 bytes,
  a name another object of the model takes, and a 5.x package still referenced.

## What it does not do yet

| | Issue |
|---|---|
| A 5.x project whose snapshot holds temporal foreign keys, or indexes on SQLite: the snapshot is refused, so the project stays on 5.x for now. A temporal constraint moves to Npgsql's `WithoutOverlaps()` by one migration that drops it and creates the key ([guide](docs/moving-from-complexindexes-5x.md#a-temporal-constraint-on-npgsqls-withoutoverlaps)) | [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478) |
| A check of SQL Server's indexes with `VerifySchemaKitAsync`: each is `Unverifiable` | [#30](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/30) |
| A row guard for updates or `TRUNCATE`, a message of your own on a guard, and row guards on SQL Server and SQLite | [#47](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/47) |
| SQLite: no contributor yet. A create on a table the same migration rebuilds is refused until it is placed after the rebuild | [#145](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/145), [#115](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/115) |
| A table with a constraint that moves back to the default schema, `ToTable("x", "grants")` to `ToTable("x")`: refused, since Npgsql writes no statement for that move. Name the schema, `ToTable("x", "public")`, and it is written | [#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105) |
| A cast in a lambda that changes the value, such as `(int)x.Amount == 2`: refused | [#103](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/103) |
| A member of an element of a JSON collection, and an owned type mapped with `ToJson()`: refused | [#43](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/43) |

Known limits of this preview, each with what it costs:

- **A lambda is written as EF Core's query writes it, and EF Core compares what is stored.**
  That is what lets PostgreSQL use the index for the query. Where a value converter may store
  values in another order, an order comparison would differ from C#. So `<`, `<=`, `>` and `>=`
  on such a property fail when the model is built (`NotSupportedException`). With
  `HasConversion(v => -v, v => -v)`, `x.Score > 5` would be `"Score" > -5`. Compare the property
  with `==` or `!=`, or write the order of what is stored as SQL,
  `Sql.Raw<bool>("{Score} < -5")`. A converter that stores a wider number, such as
  `HasConversion<long>()`, keeps the order and is taken. The guide lists
  [the rest](docs/moving-from-complexindexes-5x.md#conditions)
  ([#315](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/315)). `Trim()`
  trims the four characters Npgsql's query trims, not every character C# calls white space.
- **`DROP INDEX` and `ALTER INDEX` name the index without a schema when its table has none,** as
  Npgsql does for EF Core's own indexes. On a connection whose `search_path` has another schema
  in front, with an index of the same name in it, PostgreSQL takes that one
  ([#226](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/226)). Give the table its
  schema, `ToTable("x", "public")`, and the statements name it.
- **An `IDesignTimeServices` of your own that registers a differ replaces SchemaKit's.** EF Core
  adds it last, and nothing can guard that. `migrations add` then writes the tables without your
  declarations and reports no error. Do not register `IMigrationsModelDiffer` there.
  [`VerifySchemaKitAsync`](#check-what-the-database-holds) reports each of those declarations as
  `Missing` on a database migrated that way, which the consumer smoke test shows.
- **A table without a declaration that moves back to the default schema stays where it was.**
  That is Npgsql's ([#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105)); with
  a declaration on the table SchemaKit rejects the migration, as the table above says.

## Which package for which EF Core

| EF Core | Package | Repository |
|---|---|---|
| 10 (LTS, to November 2028) | `EFCore.ComplexIndexes` 5.x | [CaffeinatedCoder/EFCore.ComplexIndexes](https://github.com/CaffeinatedCoder/EFCore.ComplexIndexes) |
| 11 | `CodoMetis.EFCore.SchemaKit.PostgreSQL` 11.x, `CodoMetis.EFCore.SchemaKit.SqlServer` 11.x | this one |

Reference the package for your database, `CodoMetis.EFCore.SchemaKit.PostgreSQL` or
`CodoMetis.EFCore.SchemaKit.SqlServer`. Each brings the kernel, `CodoMetis.EFCore.SchemaKit`, at
exactly its own version.

SchemaKit is a new package with a new API, not a rename. EF Core 11 and Npgsql 11 do some of what
5.x was built for themselves (temporal keys with `WithoutOverlaps()`, indexes over complex-type
members), and SchemaKit leaves those to them.

## Platform

- .NET 11 (`net11.0`).
- EF Core 11 and `Npgsql.EntityFrameworkCore.PostgreSQL` 11, from 11.0.0 of both. The packages
  are built and tested against 11.0.0.
- `11.0.0-preview.1` was built against Npgsql's `11.0.0-rc.3`, and that is what it restores by
  itself. A project that references `Npgsql.EntityFrameworkCore.PostgreSQL` 11.0.0 beside it
  restores EF Core 11.0.0 and Npgsql 11.0.0 without a warning.
- `Microsoft.EntityFrameworkCore.SqlServer` 11, from 11.0.0, for the SQL Server package.
- PostgreSQL 16 and 18, the two versions CI runs on, and SQL Server 2022.

## Build

You need the .NET SDK 11.0.100 or a later patch (`global.json`).

```bash
dotnet build CodoMetis.EFCore.SchemaKit.slnx
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj
dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj
dotnet test test/SchemaKit.ApiProbes/SchemaKit.ApiProbes.csproj
```

The tests that need a PostgreSQL server run when `SCHEMAKIT_TEST_PG` holds an Npgsql connection
string, and those that need SQL Server when `SCHEMAKIT_TEST_MSSQL` holds a SqlClient one. Without
it they are inconclusive. [CONTRIBUTING.md](CONTRIBUTING.md) has the rest.

## The design

| | |
|---|---|
| The public surface and the type model | [design/schemakit-api.md](design/schemakit-api.md) |
| The plan for the core, with the decisions taken | [design/schemakit-core-plan.md](design/schemakit-core-plan.md) |
| What changed in each version | [CHANGELOG.md](CHANGELOG.md) |
| Work | The [issues](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues), under the `11.0.0` milestone |

## License

MIT. See [LICENSE](LICENSE).
