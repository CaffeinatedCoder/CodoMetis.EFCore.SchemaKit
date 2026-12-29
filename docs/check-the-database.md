# Check what the database holds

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

Each index, constraint and row guard you declare gets one finding, and so does the function the
guards call:

- **`Present`**: it is there, and it is the one you declared.
- **`Missing`**: the table has nothing of that kind under that name.
- **`Different`**: one of that name is there, and something about it is not what you declared.
  `Facets` lists each such thing, with what you declared and what the database has.
- **`Unverifiable`**: nothing could tell. `Reason` says why.

`IsClean` is true only when every finding is `Present`. One `Unverifiable` makes it false.

On PostgreSQL the check compares:

- **For an index:** the table, the access method, uniqueness and `NULLS NOT DISTINCT`, each key with
  its order, operator class and collation, the included columns, the storage parameters and the
  condition. A parameter someone set on an operator class by hand, such as `siglen`, is `Different`.
- **For a constraint:** also its operators, its deferral, and that the triggers are enabled through
  which PostgreSQL checks a deferrable one. A restore with `--disable-triggers` can leave them off.
- **For a row guard:** what the trigger fires on, whether it is enabled, the function it calls and
  the condition.
- **For all of them, whether PostgreSQL still uses the object.** The catalog has flags for that,
  such as `indisready`, which decides whether a new row reaches the index. If someone changed one by
  hand, the report says `Different` and names it: `catalog is indisready=false, declared
  indisready=true`.

An operator class or a collation you wrote without a schema is the one your database finds under
that name, and so is the operator of a constraint. One of that name in another schema is
`Different`. A class or a collation you wrote with its schema is the
one in that schema. An index that a failed `CREATE INDEX CONCURRENTLY` left behind is invalid, and the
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
- **On a partitioned table each partition is checked too.** PostgreSQL checks a partition's rows
  with the partition's own copy of the index or the trigger. If one of those is off, the report
  names the partition: `enabled is disabled on dossiers_2026, declared enabled`. PostgreSQL also
  takes an index the partition already had as its copy, if it is over the same keys. A primary key
  of the partition is fine there if your index states no `fillfactor` and no `Desc()`. An index with
  another order or another `fillfactor` is `Different`, although it rejects the same duplicates. The
  indexes PostgreSQL makes on the partitions itself have the order and the `fillfactor` you declared.
- **A table that inherits from yours with `INHERITS` is not checked.** PostgreSQL gives it no copy
  of an index, a constraint or a trigger, so its rows are not held to any of them. The report is
  about your table alone.
- **A key's collation is compared with your model's.** If your model gives a column a collation with
  `UseCollation` and someone changed it in the database, an index on that column is `Different`.
  If neither the key nor the column has one in your model, the index only has to match the column
  in the database. An expression and a condition are compared over the columns as the database has
  them. The database's own collation by its name, `en_US.utf8`, is not the same as `default`: if your
  model names it and the column in the database has `default`, the index is `Different`.
- **A condition that is always true is not in the database.** PostgreSQL creates such an index or
  constraint without a condition. The check knows that from the temporary table, so the object is
  `Present`, and `Unverifiable` with `ReadOnly`. The same goes the other way: with `ReadOnly`, an
  object whose condition someone removed is `Unverifiable` and not `Different`.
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

`PgCatalogProbeLiveTests`, `PgCatalogStateLiveTests` and `PgShadowLiveTests` hold each of these on
PostgreSQL 16 and 18. `CatalogColumnsLiveTests` goes through every column of the catalog's tables
that hold your objects.
The consumer smoke test calls the check from the packed packages after every way of applying a
migration.

## Create an object with a text of several lines again

On PostgreSQL, `migrations script --idempotent` indents every line of a statement. Versions before
`11.0.0-preview.8` wrote a text with a line break, `where: x => x.Note == "first line\nsecond line"`, into
the migration over several lines. If you applied such a migration from an idempotent script, the
index, constraint or row guard compares with an indented text. The check says `Different` for its
condition, and `migrations add` writes an empty migration, because your model has not changed.

Create the object again with two migrations:

1. Take the declaration out of your model and run `dotnet ef migrations add`. The migration drops the
   object.
2. Put the declaration back and run `dotnet ef migrations add` again. The migration creates it, with
   the text on one line.

Apply both together, in any way you like. The check then says `Present`
(`Two_migrations_put_right_what_the_idempotent_script_built_before`).

The same two migrations put right an object with a backslash in its text, such as
`where: x => x.Path == @"c:\temp"`, that was created while `standard_conforming_strings` was off. Versions
before `11.0.0-preview.8` left it to that setting whether PostgreSQL read a backslash or a tab. A migration
you have already scaffolded keeps its old text
(`An_object_built_with_a_backslash_taken_for_an_escape_is_different_and_two_migrations_put_it_right`).

Good to know:

- **Look for rows the object should have rejected.** A unique index with the wrong text let
  duplicates in. The second migration fails while they are there (23505, or 23P01 for an
  exclusion constraint).
- **Leave the old migration as it is.** On a new database an idempotent script still creates the
  object with the indented text, and your two migrations put it right.
- **Rename an object whose own name has a line break.** Its name in the database has four blanks more
  in front of every line after the first. The check says `Missing`, and the migration of step 1 fails
  (42704). Rename it by hand, with `\000A` for the line break. Name the schema of the table, here
  `grants`, or PostgreSQL finds the object only on the search path:

  ```sql
  ALTER INDEX grants.U&"ix\000A    name" RENAME TO U&"ix\000Aname";
  ALTER TABLE grants.role_grants RENAME CONSTRAINT U&"ex\000A    name" TO U&"ex\000Aname";
  ALTER TRIGGER U&"rc\000A    name" ON grants.role_grants RENAME TO U&"rc\000Aname";
  ```

  Then run the check again. If it now says `Different`, the object has an indented text too, and the
  two migrations are next (`An_object_the_idempotent_script_built_under_an_indented_name_is_renamed_by_hand`).
