# CodoMetis.EFCore.SchemaKit

[![NuGet](https://img.shields.io/nuget/vpre/CodoMetis.EFCore.SchemaKit)](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit)
[![Build & Tests](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/actions/workflows/dotnet.yml/badge.svg)](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/actions/workflows/dotnet.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](https://dotnet.microsoft.com)

Declare exclusion constraints, indexes on expressions and guards against deletes in your EF Core 11
model. EF Core has no API for these. `migrations add` writes each one into your migration, and
`EnsureCreated()`, `GenerateCreateScript()` and the pending-changes check know it too.

SchemaKit is the successor of `EFCore.ComplexIndexes` 5.x, with a new API. If you come from 5.x,
start with [the guide](docs/moving-from-complexindexes-5x.md).

> **`11.0.0` is the first release.** On PostgreSQL you can declare exclusion constraints, indexes
> and row guards, and check whether a database has them. On SQL Server you can declare clustered and
> nonclustered indexes. [What stays the same in later versions](#what-stays-the-same-in-later-versions)
> says what you can rely on from here on, and what to do when you come from a preview.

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

You register SchemaKit with one call, inside `UseNpgsql`:

```csharp
services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString, o => o.UseSchemaKit()));
```

`migrations add` writes the constraint into the migration as SQL. Before it comes the extension that
PostgreSQL needs to compare an integer by `=` in a GiST index:

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;
ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_active_period EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL) DEFERRABLE INITIALLY DEFERRED;
```

The condition is a lambda over your entity. When SchemaKit cannot write a lambda as SQL, your build
fails on that line (`SK2001` to `SK2019`), not a migration later. Where the build runs no analyzer,
`OnModelCreating` throws instead. A few lambdas fail only when your model is built, because only the
model shows the problem, or the value a variable holds.

A constraint that compares everything by `=` does not compile. That is a unique constraint, so
`pg.Exclusion` does not take `pg.Equal(…)` alone.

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

The migration contains one statement for each:

```sql
CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NULL;
CREATE INDEX ix_role_grant_note ON role_grants ((lower("Note")), "RevokedOn" DESC NULLS LAST);
```

SchemaKit writes an expression as Npgsql writes the same lambda in a query, so PostgreSQL can use the
index for `Where(x => x.Note!.ToLower() == "a")`. A test asks the server's planner for that, with
sequential scans switched off. On a small table the planner may still prefer one.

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
- **The migration does not run as one unit.** What stands before the statement is committed when the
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
  one migration and rename it in another to avoid that.
- **A changed column can leave the table without the index during the build.** That happens where a
  column in the index's expression or condition gets another type or collation. For an index with SQL
  of your own it happens where any column of the table does, and where a column or the table is
  renamed. The migration drops the index before it
  changes the column, and builds it afterwards.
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
  fails and names the member (`SK4002`). A query reads such a member through
  a cast that PostgreSQL rejects in an index (42P17). Keep the value in a column of its own.
- **An enum you map with `MapEnum` is rejected in a document for the same reason.** Call
  `HasConversion<string>()` on the member. The query then reads the enum's name as text, and
  PostgreSQL uses the index for it. Your documents stay as they are, because Npgsql writes the name
  into them either way.
- **`HasColumnType` on a member is the type the index casts to,** as it is in the query: with
  `HasColumnType("bigint")` the key above is `CAST(prefs ->> 'Rank' AS bigint)`. Changing it to
  another number type drops the index and creates it again.
- **State the whole type where EF Core stores the member as another one.** For a `long` with
  `HasColumnType("numeric")` the query casts to `numeric(20,0)`, and the model snapshot does not keep
  the `(20,0)`. Every migration would drop the index and create it again, so `migrations add` fails
  with `SK1011` and names the type to state: `HasColumnType("numeric(20,0)")`. The message comes for
  these members too:
  - a `ulong`;
  - a `long`, a `double` or a `float` with `HasConversion<decimal>()`;
  - a member with a scale of 0. EF Core writes `HasPrecision(12, 0)` into the snapshot as
    `HasPrecision(12)`, so state `HasColumnType("numeric(12,0)")`;
  - a collection of values that you configure with `Property(…)`. Call `PrimitiveCollection(…)`
    instead, or state `HasColumnType("jsonb")`.
- **`include:` takes columns.** The document's column is one; a member of it is not (`SK4005`).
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
- **`migrations add` fails for a key PostgreSQL would reject.** You get `SK4006` when a column's
  type has no default operator class for the index's access method, such as `json` in a B-tree
  index, or `integer` in an SP-GiST index. The same goes for a collation on a key whose type has
  none, and for a constraint that compares a `citext` by `=`: write
  `pg.Equal(x => x.Name.ToLower())` there. A type SchemaKit does not know, such as an enum or a
  domain, is checked by PostgreSQL when the migration runs. So is a type that an extension like
  `btree_gin` may add support for.
- **Name an operator class you made yourself,** also when it is the default for its type. Your model
  does not show what your database has, so `migrations add` fails with `SK4006` until you write
  `pg.Key(x => x.Doc).Ops(new BTreeOpClass("json_own"))`.
- **PostgreSQL has no index over a virtual generated column.** With
  `SetPostgresVersion(18, 0)`, `HasComputedColumnSql(…)` without `stored: true` makes one.
  `migrations add` fails (`SK4007`) when an index or an
  exclusion constraint reads such a column, also in `include:` or `where:`. Add `stored: true`, or
  declare the index on the expression itself.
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
- **Your SQL can hold comments.** When its last line has a line comment, the migration goes on
  with the statement on the next line
  (`What_stands_behind_SQL_by_hand_is_in_no_comment_of_it`). An apostrophe in a comment starts no
  literal, so a `{Property}` behind `-- don't …` is still the column
  (`An_apostrophe_in_a_comment_leaves_what_stands_behind_it`).
- **A `;` at the end does no harm.** The migration is written without it, also when a comment
  follows it (`A_terminator_at_the_end_of_SQL_by_hand_is_taken_off`).
- **On PostgreSQL a text can have several lines.** Your migration has
  `x => x.Note == "first line\nsecond line"` on one line, as `E'first line\nsecond line'`.
  PostgreSQL reads it as the same text, and uses the index for a query with the lambda
  (`The_index_serves_the_query_EF_Core_writes_with_the_lambda`). SQL of your own is written the
  same way. A text with a backslash, `x => x.Path == @"c:\temp"`, is `E'c:\\temp'` in the migration.
  PostgreSQL reads that alike whatever `standard_conforming_strings` is set to
  (`A_text_with_a_backslash_guards_after_every_way`). In a few forms a line break cannot be
  written on one line, such as in `N'…'`, and `migrations add` fails
  (`SK4001`). Write the text as `E'…\n…'` yourself there. If an idempotent script of an earlier
  version created an object with such a text, [create it again](docs/check-the-database.md#create-an-object-with-a-text-of-several-lines-again).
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

## A column type nobody has measured

A condition or a key means what C# says about your lambda. We checked that against PostgreSQL and SQL
Server for the column types your properties get when you state none, lists and arrays of numbers, texts, dates
and enums among them, and for the usual other pairs, such as an `int` in a `bigint` or a `Guid` in a `text`.

For any other pair your model fails to build (`NotSupportedException`) when you put a value or a second
property beside the column. The message names the property and both types. A domain is such a column
type, and so are the types of NodaTime, PostGIS and pgvector, and a few arrays, such as one of JSON or of
points. So is a column type you state that does not hold what your property does: an `int` with
`HasColumnType("smallint")`, where 65536 is stored as 0. Put `Sql.Unchecked(…)` around that part of the lambda to use
it all the same:

```csharp
modelBuilder.Entity<Shipment>().Property(x => x.Zone).HasColumnType("zone_name");
modelBuilder.Entity<Shipment>().DeclarePostgres(pg =>
[
    pg.BTree(x => x.DueOn, where: x => Sql.Unchecked(x.Zone == "north") && x.Open, name: "ix_shipment_north"),
]);
```

Inside `Sql.Unchecked` your condition means what the same lambda means in an EF Core query on your
database. Often that is what C# says too, but nobody has checked it. For example, PostgreSQL finds a
NodaTime `Period` of one month equal to one of 30 days, in your query and in your index.

Good to know:

- **Put it around the part it is for,** the comparison, the `??` or the `+` with that column. The rest of
  the lambda, `x.Open` above, keeps the meaning C# gives it.
- **It changes nothing in your migrations, but for a key that joins an array.** The SQL is the same with it and
  without it, so adding it to a lambda you already have makes no migration. A key that joins an array on PostgreSQL
  can have another text than the one an earlier version wrote. The next migration then drops the index and creates it once.
- **It is also for an enum mapped with `MapEnum`,** when you compare by `<`, `<=`, `>` or `>=`.
  PostgreSQL has an order of its own for such an enum, and inside `Sql.Unchecked` you take that order.
  [Where the database answers otherwise than C#](docs/where-the-database-answers-otherwise.md#what-is-rejected-instead)
  has the details.
- **It is also for a value your column does not give back.** With `HasConversion<short>()` on an `int`,
  70000 is saved as 4464, and your model fails to build for `x.Rank == 70000`. The message names both
  numbers. `x.Rank == 5` works without `Sql.Unchecked`. The same goes for an enum with a value that is too
  large for its column. Store the property in a larger type if you need the value. A member of a JSON
  document is not checked.
- **It is also for a key that joins an array on PostgreSQL,** `x.Title + x.Tags`. The
  [PostgreSQL package's page](src/CodoMetis.EFCore.SchemaKit.PostgreSQL/README.md)
  says what such a key is.
- **Everything else that is rejected stays rejected inside it,** such as a time of day beside a `date` column.
- **A type is known by its bare name.** `public.citext` and `"citext"` are `citext`, and `[varchar](20)` is
  `varchar(20)`. So on PostgreSQL a type of your own with the name of a built-in one or an extension's is
  taken for that one, whatever schema it is in. The provider maps a few pairs otherwise under such a
  name, such as a `DateTime` in a `pg_catalog.timestamp`, and those fail to build.
- **You need it for less than you may think.** A test for null, a key that is one property, SQL of your
  own and a member of a JSON document work without it.
- **Or write that part as SQL,** `Sql.Raw<bool>("{Zone} = 'north'")`. SchemaKit then checks nothing and
  rebuilds the object around a renamed column.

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

Call both `UseSchemaKit()` and ValueRanges' `UseValueRanges()` inside `UseNpgsql`, in either order.
Neither package references the other.

[Ranges of CodoMetis.ValueRanges](docs/value-ranges.md) has the SQL, the types this is tested with, and
what to know about a range that stands alone and about `TimeRange`.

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

Call it when your application starts, or in a pipeline step after `dotnet ef database update`. Each
index, constraint and row guard you declare is `Present`, `Missing`, `Different` or `Unverifiable`, and
so is the function the guards call. `IsClean` is true only when every one is `Present`.

- **On PostgreSQL, the check may create a temporary table,** which it rolls back. It needs one to
  compare an expression or a condition. Pass `ReadOnly` in `SchemaVerificationOptions` to write
  nothing. Those objects are then `Unverifiable`.
- **On SQL Server, every index is `Unverifiable`** in this release.

[Check what the database holds](docs/check-the-database.md) says what the check compares, what it needs
on the server, and when to pass `ReadOnly`.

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
ids and the names of the details stay the same in later versions. For a clustered index beside a
primary key, the line above starts with this:

```text
SK3001: [table, dbo.Orders], [object, SqlServer.Index clustered 'CX_orders_placed' on Shop.Order]
```

A finding of the PostgreSQL or the SQL Server package always has these three details:

- **`table`** is the table, with its schema when your model states one.
- **`object`** is what you declared: its kind, its name, and the entity type it is on, with its
  namespace.
- **`wayOut`** says what to change.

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
| `SK1010` | A name is longer than the database keeps: 63 bytes on PostgreSQL, 128 characters on SQL Server | Give the object, the column or the table a shorter name |
| `SK1011` | A member of a JSON document has another type in the model snapshot than in your model | State the type the message names with `HasColumnType(…)` |
| `SK3001` | A table on SQL Server gets a second clustered index | Make one of them nonclustered |
| `SK3002` | SQL Server cannot use a condition as an index's filter | Write the condition another way, or filter by another column where the column is the reason |
| `SK3003` | A key of an index on SQL Server has a type it takes for no key, such as a string without a length, or a clustered index has a sparse column as its key | Call `HasMaxLength(…)`, or carry the column in `include:`; for a sparse column, use a nonclustered index |
| `SK3004` | An index on SQL Server reads a member of a JSON document | Index a computed column that is persisted |
| `SK3005` | An index on SQL Server has a line break in a name, or its condition has a line break inside a string, a line that begins with `GO`, or a backslash at the end of a line | Keep the name or the string on one line; put something in front of `GO` or behind the backslash |
| `SK3006` | An index on SQL Server holds a character that EF Core cannot write into a migration: U+0085, U+2028 or U+2029 | Compare with another value, or rename what has it |
| `SK3007` | An index on SQL Server carries a `text`, `ntext` or `image` column | Map the property to `nvarchar(max)` or `varbinary(max)`, or take it out of `include:` |
| `SK3008` | An index on SQL Server has an option that a column of its table rules out, such as a compression beside a sparse column | Take the option out, or change the column |
| `SK4001` | [SQL of your own](#sql-you-write-yourself) on PostgreSQL has a line break inside quotes that SchemaKit cannot write on one line, or U+0085, U+2028 or U+2029, with which your migration would not compile | Write the text as `E'…\n…'`, or with `\u2028` for the character |
| `SK4002` | A key or a condition on PostgreSQL reads a member of a JSON document that PostgreSQL cannot cast in an index: a date, a time, an interval, money, a range or an enum mapped with `MapEnum` | Keep the value in a column of its own. For an enum, call `HasConversion<string>()` on the member |
| `SK4003` | A member of a JSON document is named `null`, or has no name, and PostgreSQL reads it as NULL | Give the member another name with `HasJsonPropertyName(…)` |
| `SK4004` | A key on PostgreSQL has an operator class that is not for its column's type | Use a class for that type, or none |
| `SK4005` | An index on PostgreSQL includes a member of a JSON document | Include the document's column, or make the member a key |
| `SK4006` | A key of an index, or a column a constraint compares by `=`, has a type PostgreSQL does not take there, such as `json` in a B-tree index | Use another type or access method, or an expression over the column. If your database has an operator class for the type, name it with `Ops(…)` |
| `SK4007` | An index or a constraint on PostgreSQL reads a generated column that is not stored | Call `HasComputedColumnSql(…, stored: true)` |

Good to know:

- **Catching `InvalidOperationException` works too.** `SchemaValidationException` derives from it.
- **Some errors come alone and have no id.** A property path that names no property is one, and so
  is a missing registration. They are plain exceptions, and you see them before the findings.
- **A finding is about your model, not about the snapshot.** A snapshot from an earlier version may
  hold what is rejected in a model. The next migration moves off it.
- **`SK2001` to `SK2019` come from the compiler.** They report a lambda that a declaration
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

The delete of a paid invoice now fails, whether it comes from `SaveChanges`, from `ExecuteDelete` or
from SQL someone typed. The error is the one a check constraint raises, SQLSTATE 23514, with the
guard's name. `TRUNCATE` is not stopped.

A migration that deletes a guarded row of `HasData` fails too.
[Take a seeded row out of the model](docs/row-guards.md#take-a-seeded-row-out-of-the-model) has the
two ways round it.

[Keep rows from being deleted](docs/row-guards.md) shows how to catch the error. It also says what a
migration writes and what to know about the guard and
[its function](docs/row-guards.md#the-row-guards-function).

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
- **`migrations add` fails where SQL Server would.** You get `SK3001` for a second clustered
  index on a table, `SK3002` for a condition SQL Server cannot use as a filter, and `SK3003` for
  a key such as a string without a length. `SK3006` is for a character no migration can hold, and `SK3007` and `SK3008` are for a column it cannot carry
  and an option it does not take on that table. Each message says what to change, and they come
  together with everything else that is wrong ([the list](#when-your-model-is-rejected)).
- **Apply a script with `sqlcmd -I`.** Without `-I`, `sqlcmd` runs with `QUOTED_IDENTIFIER`
  off, and SQL Server rejects an index with a condition there (Msg 1934). `dotnet ef database
  update`, a bundle and `Migrate()` need nothing.
- **Every migration path,** on SQL Server 2022. The consumer smoke test restores the packed
  package and checks each path against the server's catalog, and with rows the indexes have to
  reject.

## What it does

**On PostgreSQL,** with `DeclarePostgres`:

- **Exclusion constraints.** You compare elements by `=` (`Equal`), by `&&` on a range or a
  multirange (`Overlaps`), or by any other operator (`WithUncheckedOperator`, as the first element or
  after another). PostgreSQL checks such an operator when the migration runs. An element is a
  property, a path through a complex type, or an expression such as `x.Code.ToLower()`. You can add a
  condition, a deferral and a name. `pg.Exclusion` uses GiST. `pg.SpGistExclusion(x => x.Period)` uses
  SP-GiST and takes one range.
- **Indexes:** B-tree and unique ones, hash, GiST, SP-GiST, GIN and BRIN. A key is a property or an
  expression, with an operator class and, for text, a collation. A B-tree key is ascending or
  descending, with its nulls first or last. You can add a condition, included columns where the method
  has them, `NULLS NOT DISTINCT` on a unique index, the method's storage parameters and a name
  ([above](#indexes)).
- **Row guards.** `pg.DeleteGuard("rc_invoices_paid", when: x => x.PaidOn != null)` makes the delete
  of such a row fail with the guard's name, as a broken check constraint does. You declare the
  function the guards call on the model, with `pg.RowConstraintFunction()`
  ([above](#keep-rows-from-being-deleted)).
- **SQL of your own** in a key, an element or a condition, with `Sql.Raw<T>("…")` inside the lambda
  ([above](#sql-you-write-yourself)).
- **Columns of CodoMetis.ValueRanges** as elements of a constraint and as keys of a GiST index
  ([above](#ranges-of-codometisvalueranges)).
- **`btree_gist`.** The migration that first needs the extension installs it, unless your model
  declares it with `HasPostgresExtension("btree_gist")`. Call `SuppressExtensionCreation()` when no
  migration should create an extension. Install each one yourself then, before the migration runs.
- **A check of the database,** `VerifySchemaKitAsync` ([above](#check-what-the-database-holds)).

**On SQL Server,** with `DeclareSqlServer`: clustered and nonclustered indexes, with keys in either
order, included columns, a condition on a nonclustered index, a fill factor and a compression
([above](#sql-server)).

**When your model changes,** on PostgreSQL:

- **You rename an index or a constraint.** The migration renames it in place.
- **You change anything else about it.** The migration drops it and creates it again.
- **You rename a table or a column.** The index or constraint follows and stays. One with SQL of your
  own is dropped first and created again afterwards.
- **You change a column's type or its collation.** An index stays in place when the column is a key
  or an included column, and a constraint when the column is an element. One that reads the column in
  an expression or in its condition is dropped first and created again afterwards. Left in place, it
  would go on comparing the old type, or fail the migration. One with SQL of your own is created again
  around such a change of any column in its table, since SchemaKit does not read which columns the SQL
  names. A comment on a column counts as such a change too. An index built with `concurrently:` is
  missing until its build has finished.
- **You change a column's default, or whether it can be null.** The index or constraint stays in
  place.
- **You drop a column.** PostgreSQL drops an index with any column it reads, and a constraint with a
  column it compares. The migration creates what you still declare. PostgreSQL rejects the drop of a
  column that only a constraint's expression or condition reads, so the migration drops that
  constraint first and creates it again afterwards.

**With inheritance and split tables:**

- **A table per concrete type (TPC).** SchemaKit creates a constraint in the table of the type you
  declare it on and in the table of every type derived from it. The first keeps a name you give, and a
  derived type's table gets it with the table's name behind it (`ex_reservation_stays`). Each table
  rejects its own overlapping rows. A row of one table and a row of another are not compared, since no
  constraint holds across tables.
- **A column only a derived type has,** where it shares its base type's table. Declare the object on
  the base type, which owns the table, and name the column through the derived type:
  `pg.BTree(x => ((Stay)x).GuestId)`, or `(x as Stay)!.GuestId`. Each sibling's property of the same
  name is its own column. The column is NULL in the rows of the other types, so a comparison on it
  gets the null test EF Core's query has for the same lambda. A declaration on the derived type itself
  fails, since the object would cover its siblings' rows too.
- **An entity split over two tables.** SchemaKit creates a constraint in the table that has the
  columns it reads. One that reads a column of each table fails, since a constraint is in one table.

**From `EFCore.ComplexIndexes` 5.x:** SchemaKit reads the model snapshot 5.x left. When you declare the
same exclusion constraints and indexes, the first migration has no operations. `migrations add`
fails and names an object you forgot, until you declare it or confirm its drop. The migrations 5.x
wrote apply to a new database, the ones with an index on an expression included. The
[guide](docs/moving-from-complexindexes-5x.md) has each 5.x call and its new form.

**Mistakes fail early,** with a message that names the fix: a declaration on a context without
`UseSchemaKit()`, a second declaration of the same object, a name PostgreSQL would cut at 63 bytes, a
name another object of the model takes, and a 5.x package you still reference.

**Every way to apply a migration is tested,** on PostgreSQL 16 and 18 and on SQL Server 2022. The live
tests apply each change to a server in CI. They compare the catalog it leaves with what
`EnsureCreated()` builds for the same model.

## What it does not do yet

| | Issue |
|---|---|
| **Read temporal foreign keys or SQLite indexes of a 5.x project.** `migrations add` fails for its snapshot. A temporal foreign key moves after [one more migration on 5.6.0](docs/moving-from-complexindexes-5x.md#a-temporal-foreign-key-on-npgsqls-withperiod); a project with indexes on SQLite stays on 5.x for now. A temporal constraint does move by itself, to Npgsql's `WithoutOverlaps()`: one migration drops it and creates the key ([guide](docs/moving-from-complexindexes-5x.md#a-temporal-constraint-on-npgsqls-withoutoverlaps)) | [#478](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/478) |
| **Check SQL Server's indexes** with `VerifySchemaKitAsync`. Each is `Unverifiable` | [#30](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/30) |
| **Row guards** for updates or `TRUNCATE`, with a message of your own, or on SQL Server and SQLite | [#47](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/47) |
| **Objects on SQLite.** There is no package for it yet. A package of your own cannot create an object on a table the same migration rebuilds: `migrations add` fails | [#145](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/145), [#115](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/115) |
| **A cast in a lambda that changes the value,** such as `(int)x.Amount == 2`. Your build fails (`SK2001`) | [#103](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/103) |
| **A member of an element of a JSON collection, and an owned type mapped with `ToJson()`.** `migrations add` fails | [#641](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/641) |

Known limits, each with what it costs:

- **An order comparison needs a converter that keeps the order.** SchemaKit writes a lambda as EF
  Core's query writes it, and EF Core compares what is stored. That is what lets PostgreSQL use the
  index for the query. Where a value converter may store values in another order, `<`, `<=`, `>` and
  `>=` would differ from C#, so your model fails to build (`NotSupportedException`). With
  `HasConversion(v => -v, v => -v)`, `x.Score > 5` would be `"Score" > -5`. Compare the property with
  `==` or `!=`, or write the order of what is stored as SQL, `Sql.Raw<bool>("{Score} < -5")`. A
  converter that stores a wider number, such as `HasConversion<long>()`, keeps the order and works.
  The guide lists [the rest](docs/moving-from-complexindexes-5x.md#conditions)
  ([#315](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/315)).
- **A few unusual lambdas give an object that is about other rows than C# says, or one no query
  uses.** Most have a cast to `object` or to an interface. Each came out of a generator, and no
  project has reported one. [Known limits of 11.0.0](docs/known-limits.md) lists them, with a way
  round each where one was measured.
- **For a few values the database answers otherwise than C#.** On SQL Server, `x.State == "Active"` is
  also true for `ACTIVE` under the default collation. On PostgreSQL, `Trim()` removes four characters
  and not every one C# calls white space.
  [Where the database answers otherwise than C#](docs/where-the-database-answers-otherwise.md) lists
  them.
- **`DROP INDEX` and `ALTER INDEX` name the index without a schema when its table has none,** as
  Npgsql does for EF Core's own indexes. If the connection's `search_path` has another schema in front,
  with an index of the same name in it, PostgreSQL takes that one
  ([#226](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/226)). Give the table its schema, `ToTable("x", "public")`, and the statements
  name it.
- **An `IDesignTimeServices` of your own that registers a differ replaces SchemaKit's.** EF Core adds
  it last, and nothing can prevent that. `migrations add` then writes the tables without your
  declarations and reports no error. Do not register `IMigrationsModelDiffer` there.
  [`VerifySchemaKitAsync`](#check-what-the-database-holds) reports each of those declarations as
  `Missing` on a database migrated that way, which the consumer smoke test shows.
- **A context without `UseSchemaKit()` leaves your declarations out when it is handed a finished
  model.** That happens when you pass it the model of a context that has `UseSchemaKit()`, with
  `UseModel(…)`, or when both contexts share one `IMemoryCache`. Its own `OnModelCreating` does not
  run, so nothing throws, and `migrations add` and `EnsureCreated()` create the tables alone. Call
  `UseSchemaKit()` on the options of every context that creates or migrates your database.
- **A table without a declaration that moves back to the default schema stays where it was.** That
  happens when `ToTable("x", "grants")` becomes `ToTable("x")`, and when you revert a migration that
  moved the table into a schema. Npgsql writes no statement for that move
  ([#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105)).
  Name the schema, `ToTable("x", "public")`, and it does. For a table with a declaration on it, the
  migration contains the statement, `ALTER TABLE … SET SCHEMA public`.

## What stays the same in later versions

`11.0.0` is the first release. From it on, these change only with a new major version, and a new
major version comes with a new EF Core major:

- **The API your application calls.** A minor version adds to it. A fix that changes what
  `migrations add` writes for a model you already have comes in a minor version, never in a patch.
  The changelog lists it under `Changed answers`.
- **What SchemaKit writes into your model snapshot,** the file `migrations add` keeps beside your
  migrations. That is the annotation `CodoMetis:SchemaKit`, the names of the annotations that hold
  what you declare, which begin with `CodoMetis:`, and the form of their values. Every later 11.x
  version reads a snapshot that `11.0.0` wrote
  ([#9](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/9)).
- **The ids of the errors,** `SK1001` and the others, with the names of their details. A later
  version adds ids and gives none another meaning.
- **Reading a 5.x snapshot.** Every later version reads what `EFCore.ComplexIndexes` 5.x wrote into
  a snapshot, so a project can move from 5.x at any time.
  [The guide](docs/moving-from-complexindexes-5x.md) has the steps.

One part is not covered: the contract that a package of your own implements. It is marked
experimental (`SK9001`), and any new version can change it
([#495](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/495)).
[Write a package that adds a schema object](docs/write-your-own-package.md) says what that means
for such a package.

Do you come from a preview or from the release candidate?

- **From `11.0.0-rc.1` or `11.0.0-preview.8`,** change the version. The packages do what those two
  do. For a model you did not change, `migrations add` writes a migration without operations
  (`The_same_model_declared_here_is_no_operations_both_ways`, for a model with every kind of
  declaration).
- **From `preview.2` to `preview.7`,** read the sections of [the changelog](CHANGELOG.md) after your
  version first. The first `migrations add` can drop an object and create it again, where a later
  preview writes its SQL in another way. The changelog lists each such change under `Breaking` or
  `Fixed`.
- **From `preview.1`,** `migrations add` fails for its snapshot. The error says how to create those
  migrations again with this version.

## Which package for which EF Core

| EF Core | Package | Repository |
|---|---|---|
| 10 (LTS, to November 2028) | `EFCore.ComplexIndexes` 5.x | [CaffeinatedCoder/EFCore.ComplexIndexes](https://github.com/CaffeinatedCoder/EFCore.ComplexIndexes) |
| 11 | `CodoMetis.EFCore.SchemaKit.PostgreSQL` 11.x, `CodoMetis.EFCore.SchemaKit.SqlServer` 11.x | this one |

Reference the package for your database, `CodoMetis.EFCore.SchemaKit.PostgreSQL` or
`CodoMetis.EFCore.SchemaKit.SqlServer`. Each brings the kernel, `CodoMetis.EFCore.SchemaKit`, at
exactly its own version.

Do you keep your versions in `Directory.Packages.props`, with `CentralPackageTransitivePinningEnabled`?
Then raise the entries of all SchemaKit packages in one change. If you raise the kernel's entry alone,
NuGet leaves the kernel out of your project and shows no warning. Your build fails with CS0012, which
names a type such as `ValueList<>` and the assembly `CodoMetis.EFCore.SchemaKit`. A project that
declares nothing builds, and `UseSchemaKit()` throws `FileNotFoundException`
([#598](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/598)).

SchemaKit is a new package with a new API, not a rename. EF Core 11 and Npgsql 11 now do some of what
5.x was built for. SchemaKit leaves temporal keys to Npgsql's `WithoutOverlaps()`. For a plain index,
also over a member of a complex type, you can use EF Core's own `HasIndex` or SchemaKit.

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
string. Those that need SQL Server run when `SCHEMAKIT_TEST_MSSQL` holds a SqlClient one. Without
it they are inconclusive. [CONTRIBUTING.md](CONTRIBUTING.md) has the rest.

## The design

| | |
|---|---|
| The public surface and the type model | [design/schemakit-api.md](design/schemakit-api.md) |
| The plan for the core, with the decisions taken | [design/schemakit-core-plan.md](design/schemakit-core-plan.md) |
| Another kind of object, from a package of your own | [docs/write-your-own-package.md](docs/write-your-own-package.md), an API that is experimental (`SK9001`) |
| What changed in each version | [CHANGELOG.md](CHANGELOG.md) |
| Work | The [issues](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues), under the `11.0.0` milestone |

## License

MIT. See [LICENSE](LICENSE).
