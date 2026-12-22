# The row guard

The design of `pg.DeleteGuard(…)`, a declared trigger that refuses the delete of a row while a
condition over that row holds (#47). It replaces the design written for the 5.x line, which never
shipped a guard, so no snapshot of 5.x holds one and there is nothing to read from it.

What was decided is on #47 and #446. Everything said here of PostgreSQL was asked of 16 and 18, and
`PgDeleteGuardLiveTests` holds it.

## What is declared, and what is created

```csharp
modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);

modelBuilder.Entity<Invoice>().DeclarePostgres(pg =>
[
    pg.DeleteGuard("rc_invoices_finalized", when: x => x.FinalizedAt != null),
]);
```

```sql
CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger …;
CREATE TRIGGER rc_invoices_finalized BEFORE DELETE ON "Invoices" FOR EACH ROW
    WHEN (OLD."FinalizedAt" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint();
```

Two objects, two owners. The function is an object of the model (`Pg.RowConstraintFunction`,
#446), and a guard is an object of its table (`Pg.RowConstraint`) that depends on it. A guard
brings nothing in passing: in a model that does not declare the function the guard calls, the diff
is refused with the line to write. The refusal is the kernel's `SK1005`, something needed that the
model does not have, and the guard hands it the line with its dependency (#44). The package has no id
of its own for it.

## What is permanent

| | Value | Why |
|---|---|---|
| Owner and kind | `Pg.RowConstraint`, `delete` | In every snapshot. The owner leaves room for the kinds of 11.x: update, truncate, immutable columns |
| Stored form | `when`, segments as any condition; `functionSchema`; each only where given | In every snapshot |
| Name | Stated on every guard. There is no default | The application reads it from the error, so nobody should meet a name they did not write |
| Trigger | `BEFORE DELETE … FOR EACH ROW [WHEN (…)] EXECUTE FUNCTION …()`, no arguments | Another shape is a rebuild of every guard |
| Error | SQLSTATE 23514 with the guard's name as `ConstraintName`, and the table and schema of the row | Applications are written against it |

The base record `PgRowConstraint` is not a closed union, unlike `PgIndex` and `PgExclusion`: a
kind added in 11.x would break a consumer's switch.

## Which function a guard calls

The one in the model's default schema, and failing that in `public`, whatever schema the guarded
table is in. That is where `pg.RowConstraintFunction()` puts it, so one declaration serves every
guard of the model, the copies of a TPC hierarchy in other schemas among them. `functionSchema:`
names another.

## The condition

- **It is a lambda like any other condition,** translated by the package's spelling and bound when
  the model is finalized. The null compensation matters more here than in an index:
  `x => x.Status != "Draft"` written as `"Status" <> 'Draft'` is NULL for a row without a status,
  a trigger does not fire for NULL, and the row is deleted.
- **Every column is read as `OLD."Column"`.** A bare column in a trigger's `WHEN` is refused by the
  server (42702), and so is one qualified by its table (42P01). The guard's contributor writes the
  qualifier itself: the contract's resolver answers a column and not a column of a row. A member of
  a JSON document is qualified at its container. A form of a member the contributor does not know is
  refused, never written without the qualifier.
- **SQL written by hand** (`Sql.Raw<bool>("{Status} = 'final'")`) names a column by its property.
  A column it names directly is the server's to refuse when the migration is applied.

## What a migration does

- **Name changed:** `ALTER TRIGGER … RENAME TO`, in place. The function reads the name from
  `TG_NAME`, so the error has the new one.
- **Anything else changed:** drop and create.
- **A renamed column or table, and a table moved to another schema:** the trigger follows. A guard
  with SQL written by hand is rebuilt around it, as every object with such SQL is.
- **An altered or a dropped column the condition reads:** the guard is dropped before and created
  after. PostgreSQL refuses a change of the type or the collation (0A000) and the drop (2BP01)
  while the trigger is there. It takes a change of the default or of the nullability; the guard is
  rebuilt around those too, which costs two statements over the catalog.

## Names

A trigger is named within its table. A guard claims its name among the table's constraints as well:
the server lets a CHECK constraint and a trigger share a name, and both raise 23514, so the
application could not tell which of the two refused its row. Two guards, or a guard and a
constraint, of one name on one table are `SK1001`.

## The verifier

`VerifySchemaKitAsync()` reads the trigger from `pg_trigger`: what fires it, that it is enabled as a
new trigger is, the function it calls, its arguments, and its condition. The condition is the
server's own text, so the declared one is created on a temporary table and the two texts are
compared, as for an index. A guard that is disabled, enabled on a replica alone or enabled always
is reported as different.

## What a guard does not hold

It protects against the application, not against the table's owner.

- `TRUNCATE` fires no row trigger.
- With `session_replication_role = replica`, which logical replication and some restores use, the
  trigger does not fire.
- The table's owner can disable the trigger.

A cascade does fire it: deleting a parent is refused when a child row is guarded, and the error has
the child's table and the child's guard.

## What comes later

Guards on update and on truncate, immutable columns and a message of the consumer's own, all in
11.x on PostgreSQL; the delete guard on SQL Server and on SQLite with slice D of #115.
