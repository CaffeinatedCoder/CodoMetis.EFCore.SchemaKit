# Keep rows from being deleted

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
- **PostgreSQL decides whether the condition holds.** For a few values, such as `NaN` or a text with a
  no-break space, it answers otherwise than C#
  ([the list](where-the-database-answers-otherwise.md#on-postgresql)).
- **`TRUNCATE` is not stopped.** PostgreSQL runs no such trigger for it. The same holds for a
  session with `session_replication_role = replica`, which logical replication uses, and for a
  table whose owner disabled the trigger.
- **A table that inherits from yours with `INHERITS` is not guarded.** PostgreSQL gives such a table
  no trigger of its parent's, so `DELETE FROM dossiers` also deletes the guarded rows it holds. The
  partitions of a partitioned table are guarded.
- **A new name is a rename,** and the error has the new name from then on. Any other change drops
  the guard and creates it again.
- **Renamed columns and tables are followed.** When a migration changes or drops a column the
  condition reads, it drops the guard first and creates it again afterwards. PostgreSQL would
  reject the change of the column otherwise.
- **SQL of your own** goes into the lambda, `when: x => Sql.Raw<bool>("{Reference} LIKE 'A-%'")`.
  Write each column as its property in braces. A column you name yourself makes the migration
  fail when it runs (42702).
- **Compare a `bool`, an enum or a date by itself.** `x.Code + "/" + x.Final == "a/True"` does not
  compile, because PostgreSQL writes `true` where C# writes `True`, and the guard would stop nothing.
  Write `x.Code == "a" && x.Final`.
- **Compare two moments of one column type.** A `timestamp with time zone` beside a `timestamp without
  time zone` or a `date` fails when your model is built, because PostgreSQL reads the second in the time
  zone of the session that deletes. Name the zone in SQL instead,
  `Sql.Raw<bool>("{Due} > {Closed} AT TIME ZONE 'UTC'")`. Cast a `date` first,
  `{Day}::timestamp AT TIME ZONE 'UTC'`
  (`A_guard_over_the_two_answers_by_the_sessions_time_zone_and_the_way_out_does_not`). If one of the columns has a
  domain, look at [what PostgreSQL does with it](where-the-database-answers-otherwise.md#on-postgresql).
- **A condition can hold a text with a line break.** The migration has it on one line, as
  `E'first line\nsecond line'`, so the guard stops the same rows however you apply the migration
  (`A_text_of_several_lines_guards_after_every_way`).
- **On a type of a TPC hierarchy** the guard is created in the table of every type below it,
  under the one name. All of them call the one function.
- **`VerifySchemaKitAsync()` checks each guard.** A trigger that someone disabled, or changed in
  any way that matters, is `Different`. One with a condition needs a temporary table, as
  [the check's page](check-the-database.md) describes.

`PgDeleteGuardTests` holds what `migrations add` writes and rejects, and `PgDeleteGuardLiveTests`
the rest on PostgreSQL 16 and 18. The consumer smoke test declares a guard from the packed
package and tries to delete a guarded row after every path it drives.

## Take a seeded row out of the model

A guard also stops the deletes EF Core writes into your migrations. When you remove a row from
`HasData`, `migrations add` writes a delete for it. If the guard's condition holds for that row, the
migration fails when it runs (23514, with the guard's name) and changes nothing. Reverting the
migration that added the row fails the same way.

`migrations add` does not warn you, because only the database knows whether the condition holds for
the row. There are two ways to delete it.

**Change the row first.** Give it values the condition does not hold for, such as `PaidOn = null`,
and add a migration. Then remove the row from `HasData` and add a second one.

**Or drop the guard around the delete.** Add two statements of your own to the migration. Copy the
second from the migration that created the guard:

```csharp
using Microsoft.EntityFrameworkCore.Migrations;

public partial class RemoveSampleInvoice : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER rc_invoices_paid ON invoices;");

        migrationBuilder.DeleteData(table: "invoices", keyColumn: "Id", keyValue: 1);

        migrationBuilder.Sql("""CREATE TRIGGER rc_invoices_paid BEFORE DELETE ON invoices FOR EACH ROW WHEN (OLD."PaidOn" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint();""");
    }
}
```

The guard is then the one you declared, and `VerifySchemaKitAsync()` reports it as `Present`.

Good to know:

- **A guard without `when:` keeps every row,** so only the second way works for it.
- **A migration that also drops the guard deletes the row.** It drops the guard before the delete.
  So you can revert a migration that added the guard and the row together.

`PgDeleteGuardLiveTests` holds this on PostgreSQL 16 and 18:
`A_migration_that_deletes_a_seeded_row_the_guard_keeps_is_refused_by_the_server` the failure in both
directions, `A_seeded_row_the_guard_no_longer_keeps_is_deleted_by_the_next_migration` and
`A_seeded_row_is_deleted_with_the_guard_dropped_around_the_delete` the two ways, and
`A_seeded_row_is_deleted_by_the_migration_that_drops_its_guard` the last point.

## The row guard's function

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
  that call it again. Reverting the migration moves the function and each guarded table back
  (`A_table_leaves_the_default_schema_and_comes_back`). A table with nothing declared on it stays
  in the schema, since Npgsql writes no statement for a move back to the default one
  ([#105](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/105)).
- **Dropping it fails while a trigger of your own calls it** (2BP01). The migration keeps both.
  Drop the trigger first.
- **`VerifySchemaKitAsync()` checks it.** It reports the function as an object of the model, with
  no entity type. A function of the name with another body, return type, language, volatility,
  security or settings is `Different`, with what differs named.

`PgRowConstraintFunctionLiveTests` holds each of these on PostgreSQL 16 and 18, after the
migration's commands, the plain script and the idempotent script applied twice.
