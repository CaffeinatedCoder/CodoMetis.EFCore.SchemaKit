# CodoMetis.EFCore.SchemaKit.PostgreSQL

Schema objects of PostgreSQL that EF Core 11 and Npgsql 11 have no API for, declared in the model
and carried by every migration path: `migrations add`, `EnsureCreated()`, `GenerateCreateScript()`
and the pending-changes check. In this preview: exclusion constraints, indexes of every access
method with expressions as keys, and guards that stop the delete of a row, on PostgreSQL 16 and
18.

```csharp
services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString, o => o.UseSchemaKit()));
```

```csharp
modelBuilder.Entity<RoleGrant>().DeclarePostgres(pg =>
[
    pg.Exclusion(
        pg.Equal(x => x.GranteeId).Equal(x => x.RoleId).Overlaps(x => x.Period),
        where: x => x.RevokedOn == null,
        deferral: Deferral.InitiallyDeferred,
        name: "ex_role_grant_active_period"),
]);
```

The migration adds `btree_gist` when an element needs it, then the constraint, as SQL. If your
database gets its extensions some other way, call `modelBuilder.SuppressExtensionCreation()`:
no migration then creates an extension, and each one has to be there before the migration runs.

PostgreSQL does not check a row that has a null in an element compared with `Equal`. With
`pg.Equal(x => x.RoomId).Overlaps(x => x.Period)`, two bookings without a room may overlap. To have
them checked, put a value in place of the null, one that no room has: `pg.Equal(x => x.RoomId ?? 0)`.

An index goes into the same list:

```csharp
modelBuilder.Entity<RoleGrant>().DeclarePostgres(pg =>
[
    pg.Unique(
        [pg.Key(x => x.GranteeId), pg.Key(x => x.RoleId)],
        where: x => x.RevokedOn == null,
        name: "ux_role_grant_active"),
    pg.BTree([pg.Key(x => x.Note!.ToLower()), pg.Key(x => x.RevokedOn).Desc().NullsLast()]),
]);
```

`pg.Hash`, `pg.Gist`, `pg.SpGist`, `pg.Gin` and `pg.Brin` declare the other access methods, each
with the options PostgreSQL has for it.

An extension created in a schema of its own, such as
`CREATE EXTENSION pg_trgm WITH SCHEMA extensions`, puts its operator classes in that schema. If
the search path does not include it, name the schema beside the class. A collation works the same
way:

```csharp
modelBuilder.Entity<RoleGrant>().DeclarePostgres(pg =>
[
    pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops") { Schema = "extensions" })], name: "ix_note_trgm"),
    pg.BTree([pg.Key(x => x.Note!).Collate("note_c", schema: "extensions")], name: "ix_note_c"),
]);
```

The migration writes `extensions.gin_trgm_ops` and `COLLATE extensions.note_c`. Give the schema
and the name separately: `new GinOpClass("extensions.gin_trgm_ops")` is one name with a dot in
it, and the migration fails when it runs (42704).

A key or a condition can read a member of a JSON document, `pg.BTree(x => x.Prefs.Rank)` for a
complex property mapped with `ToJson()`. It is written as Npgsql writes the member in a query, so
PostgreSQL can use the index for that query.

Where no lambda says what you need, write the SQL into the lambda:
`pg.BTree(x => Sql.Raw<string>("upper({Note})"))`, `where: x => Sql.Raw<bool>("{RoleId} % 2 = 0")`.
`{Note}` stands for the column of the property `Note`. The
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#sql-you-write-yourself)
says what to know about it.

A condition means what C# says about your lambda, for the column types we checked with their C# types on
PostgreSQL 16 and 18. For any other pair your model fails to build when you put a value beside the
column: a domain, a type of NodaTime or PostGIS, an array of JSON, or a `double` with
`HasColumnType("real")`. Put `Sql.Unchecked(…)` around
that part, `where: x => Sql.Unchecked(x.Zone == "north") && x.Open`. It then means what the same lambda
means in an EF Core query on your database. The
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#a-column-type-nobody-has-measured)
says more.

A column type is known by its bare name: `ext.ltree` and `"ltree"` are `ltree`. So a type of your own that has
the name of a built-in type or an extension's, in a schema of its own, is read as that type.

An enum mapped with `MapEnum` works by `==` and `!=`. By `<` or `>` your model fails to build, since PostgreSQL
has an order of its own for it. Put the comparison into `Sql.Unchecked(…)` if that order is the one you want.

For a few values PostgreSQL answers otherwise than C#: `Trim()` removes four characters and not every
white space, and `NaN` is above every number. The
[page on such values](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/where-the-database-answers-otherwise.md#on-postgresql)
lists them.

A key is written so that PostgreSQL can use the index for the query EF Core writes with the same
lambda. For a few keys EF Core's query is another expression and does not use the index, for example
`x.Address + x.Code` with an `IPAddress` that can be null, or a `string` stored as `ltree` joined to a
number. Such an index holds the text your lambda joins, with nothing in place of a null. A unique
one works as you wrote it, but the index does not speed up a query.

The same goes for a `??` whose right side is the `Value` of another `??`, in a key and in a condition.
PostgreSQL does not use an index over `x.First ?? (x.Second ?? x.Third)!.Value` for the query with the
same lambda. Write `x.First ?? x.Second ?? x.Third`: it covers the same rows, and PostgreSQL uses
the index.

A key that joins a `byte[]`, as in `x.Data + x.Code`, holds the bytes as PostgreSQL writes them under the
session's setting `bytea_output`. A session with another setting writes another text, so a unique
index accepts the same bytes a second time from there. EF Core's query depends on the setting in the
same way. Use one setting for every connection that writes to the table.

Brackets matter in a key when they begin with a `byte[]`, a `JsonDocument` or another class and hold a value that can be null. In
`x.Code + (x.Data + x.Nick)` everything in the brackets is empty for a row without a `Nick`, as in EF Core's
query. A unique index then takes two such rows with the same `Code` and different `Data` for the same. C# may tell
such rows apart. In `x.Code + (x.Ip + x.Nick)`, C# has the address in its text and the index does not, so the
second address of a `Code` without a `Nick` is rejected. The same goes for a `string` in a `varchar(20)` column
beside a `byte[]` that is null, `x.Code + (x.Short + x.MaybeData)`. Leave out the brackets to keep the value in
the key: `x.Code + x.Data + x.Nick`, `x.Code + x.Ip + x.Nick`. Each of the two serves the query with the same
brackets and not the other. A few keys are joined without their brackets all the same, and PostgreSQL does
not use their index for the query with the same lambda: with two classes in the brackets, for example, or with
an `ltree` in the key.

Know what this means if you join strings that are stored as `jsonb`, `ltree`, `vector` or `halfvec`.
PostgreSQL merges two `jsonb` values, so a unique index over `x.Doc + x.Other` compares the merged
documents, as your query does. pgvector makes one vector of two in the same way. Between an `ltree`
and a text PostgreSQL puts a dot. To compare the texts, write
`pg.Unique(x => Sql.Raw<string>("{Doc}::text || {Other}::text"))`. In a condition such a `+` is
rejected when your model is built, and the message says what to write.

If a key joins an array with `+`, your model fails to build (`NotSupportedException`). For `x.Title + x.Tags` with a
`string[]`, C# writes `System.String[]` for the array, and PostgreSQL makes one longer array,
`{title,first,second}`. In most cases you want a key for each property:
`pg.BTree([pg.Key(x => x.Title), pg.Key(x => x.Tags)])`.

If you want the longer array, put the key into `Sql.Unchecked(…)`:
`pg.BTree(x => Sql.Unchecked(x.Title + x.Tags))`. The key is then what the same lambda is in an EF Core
query, so PostgreSQL uses the index when a query sorts by it. Good to know:

- **It is for sorting.** A query that compares the joined value with a variable fails in PostgreSQL (42883),
  with an index or without one.
- **Some keys have no query to follow.** Your model fails to build for these inside `Sql.Unchecked(…)` too. EF Core
  cannot translate an array beside a text you wrote, `x.Tags + "a"`. SchemaKit knows of no query for
  `x.Data + x.Title + x.Tags` with a `byte[]`, for a value of yours that is null, or for a cast around a part of the
  key, `(object)(x.Tags + x.Title) + x.Title`. Nor for some keys with two arrays: `x.Tags + x.Title + x.Labels` fails,
  and `x.Title + x.Tags + x.Labels` works. Write the ones that fail as SQL:
  `pg.BTree(x => Sql.Raw<string>("{Data}::text || {Title} || {Tags}"))`.
- **PostgreSQL can still reject the key.** `Sql.Unchecked(…)` gives you the text of EF Core's query. It does not
  promise that PostgreSQL accepts that text. The migration then fails when it runs, as the query does (42883): for
  `x.Doc + x.Tags` with a `string` stored as `jsonb`, or for an `int[]` beside a text. It also fails if the key holds
  the text of an array, as `x.Title + (object)x.Tags` does, which no index accepts (42P17). SQL of your own is the
  way there too.

A text with a line break is fine in a condition or a key. The migration has it on one line, as
`E'first line\nsecond line'`, so `migrations script --idempotent`, which indents every line, does
not change it. SQL of your own is written the same way, except in a few forms such as `N'…'`, for
which `migrations add` fails (`SK4001`) and says what to write.

`migrations add` also fails for a key whose column has a type PostgreSQL does not take there, such as
`json` in a B-tree index (`SK4006`), and for an index or a constraint that reads a generated column
without `stored: true` (`SK4007`). Each message says what to write instead. If you made an operator
class for such a type yourself, name it with `Ops(…)`.

A column that [CodoMetis.ValueRanges](https://www.nuget.org/packages/CodoMetis.ValueRanges.EFCore.PostgreSQL)
maps is an element of a constraint with `WithUncheckedOperator(x => x.Period, "&&")`, as the
first element or after another, and a key of `pg.Gist`. The
[page on these ranges](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/value-ranges.md)
says what to know.

`concurrently: true` on any of them builds the index with `CREATE INDEX CONCURRENTLY`, outside the
migration's transaction. `migrations script --idempotent` fails for a migration with such an
index and names it, since PostgreSQL rejects the statement in that script (25001).

When a migration changes the type or the collation of a column that an index or a constraint reads in
an expression or in its condition, it drops the index or constraint first and creates it again
afterwards. For one with SQL of your own, any column of its table counts. An index built with `concurrently:` is missing until its build has finished. The
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#indexes)
says what else to know.

A row guard stops the delete of a row you want to keep. Declare the function every guard calls on
the model, once, and the guard on the entity:

```csharp
modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);

modelBuilder.Entity<RoleGrant>().DeclarePostgres(pg =>
[
    pg.DeleteGuard("rc_role_grants_revoked", when: x => x.RevokedOn != null),
]);
```

The delete then fails as a broken check constraint does, with SQLSTATE 23514 and the guard's name
as `ConstraintName`: from `SaveChanges`, from `ExecuteDelete` and from the cascade of a parent's
delete. `TRUNCATE` is not stopped.

A guard also stops EF Core's own delete of a `HasData` row you take out of the model, when its
condition holds for that row: the migration fails when it runs. Change the row in an earlier
migration so that the condition no longer holds, or
[drop the guard around the delete](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/row-guards.md#take-a-seeded-row-out-of-the-model)
with SQL of your own. The
[page on row guards](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/row-guards.md)
shows how to catch it and says what else to know.

`VerifySchemaKitAsync()`, which you call on your context's `Database`, asks the database whether
it has what you declared. It reads the catalog, so it finds an index someone dropped or changed by
hand, a trigger a restore left disabled, also on a single partition, and a database that was
migrated without SchemaKit. Each index, constraint and row guard is `Present`, `Missing`,
`Different` or `Unverifiable`. The
[page on the check](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/check-the-database.md)
says what it compares and what it needs on the server.

The package depends on
[CodoMetis.EFCore.SchemaKit](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit) at exactly
its own version; update the two together. It is built against EF Core 11 and
`Npgsql.EntityFrameworkCore.PostgreSQL` 11, from 11.0.0 of both.

This is a preview. Any API may change between previews, and so may the stored form of a
declaration in the model snapshot: a later preview may ask for the migrations to be scaffolded
again. That does not change a database already built, so try a preview on a database you can
build again. The permanent promise starts at `11.0.0`. What the preview does not do yet is listed in the
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#what-it-does-not-do-yet).

Coming from `EFCore.ComplexIndexes` 5.x:
[the guide](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/moving-from-complexindexes-5x.md).
Documentation, the design and the issues are in the
[repository](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit).
