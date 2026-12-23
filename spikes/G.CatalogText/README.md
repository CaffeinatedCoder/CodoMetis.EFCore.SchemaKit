# Spike G: let the server say what a declared object is

For [#255](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/255), which asks
the question the catalog verifier
([#30](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/30)) needs answered
before it compares an expression key or a condition. Throwaway code: it leaves when the
PostgreSQL package's probe replaces it.

**Question.** The catalog holds the server's own text for an expression and for a condition, and a
declaration holds SQL as the package wrote it: `"Tag" <> 'blocked'` there is
`(("Tag")::text <> 'blocked'::text)` here. Can the server say what the declared object is, inside
the database a verifier reads, without touching what is there?

**Answer: yes, where the role may create a temporary table and the server takes writes.** The
declared object is created on a temporary table that has the real table's name and columns, read
from the catalog as the real one is read, and rolled back. The two texts are equal where the
objects are the same and differ where one was altered by hand. 90 tests pass, 45 on each of
PostgreSQL 16.15 and 18.1 (2026-11-28). Each mechanism was removed in turn, and the tests that
depend on it failed.

```bash
export SPIKE_G_PG16="Host=localhost;Port=54316;Username=postgres;Password=…;Database=postgres"
export SPIKE_G_PG18="Host=localhost;Port=54318;Username=postgres;Password=…;Database=postgres"
dotnet test spikes/G.CatalogText/G.CatalogText.csproj
```

A variable that is not set is read from spike E's for the same version (`SPIKE_E_PG16`,
`SPIKE_E_PG18`). Without either the tests of that server go inconclusive; when `CI` is set they
fail. Each test gets the database `spike_g`, dropped and made anew.

`ShadowKit.cs` is the probe in miniature, on Npgsql alone. A statement stands in for what a
contributor's `Create` writes: what the spike shows is what the server makes of a statement, not
how SchemaKit writes one.

## What was measured

| | Question | Answer |
|---|---|---|
| Q1 | The same object, written in two ways | One text, in 22 cases on each server: parentheses and casts the server adds, `!=` and `<>`, `IN` and `= ANY`, `BETWEEN`, `CAST` and `::`, an expression in parentheses of its own as 5.x wrote it, a default operator class stated and not, an order PostgreSQL has anyway; over a `varchar`, a domain, an enum, an array, the types of two extensions, a member of a JSON document, a generated column, a function of a schema, the row as a whole; a GIN index, `NULLS NOT DISTINCT`, an index of a partitioned table, two exclusion constraints |
| Q2 | An object altered by hand | Another text, in 15 cases, and the part that differs is the one that was altered: the condition (a value, a conjunct added, the condition gone, `IS NOT NULL` for `IS NULL`), the key (another function, another member, another cast, another operator class, collation or order), the nulls of a unique index, an operator and the condition of a constraint |
| Q2 | Two conditions that select the same rows | Another text too: `NOT (n = 1)` for `n <> 1`, and the two sides of an `AND` the other way round. The server keeps a condition as it was written, so these are two objects to it, as they are to a database `EnsureCreated()` builds |
| Q3 | The alternative, text against text | Of five conditions, the declaration's text is the catalog's for none. With parentheses and spaces taken off both, for one: the server adds a cast (`'ok'::app.mood`, `("Tag")::text`), and writes `IN` as `= ANY (ARRAY[…])` and `BETWEEN` as two comparisons |
| Q4 | What a role needs | To read the catalog, nothing on the table. For the shadow: `TEMP` on the database (it is `PUBLIC`'s unless revoked), and `USAGE` on the schema of a column's type. `LIKE` would need `SELECT` on the table, so the columns are written out from `pg_attribute` instead. Each refusal is 42501 |
| Q4 | A role the catalog's tables were taken from | Reads nothing: 42501 on `pg_index` |
| Q4 | A transaction that is read only | Reads the catalog and refuses the shadow, 25006. A standby is that for every transaction: measured by hand on both versions, on a standby made with `pg_basebackup` inside the test container |
| Q5 | The locks | With the columns written out, none on the real table. `LIKE` takes an `AccessShareLock` on it |
| Q5 | Behind a migration that holds the table exclusively | The catalog's tables are read and the shadow is made. `pg_get_indexdef`, `pg_get_expr` and `pg_get_constraintdef` of the real object wait (55P03 under a `lock_timeout`): that wait is the reading's, with a shadow or without |
| Q5 | What a rollback leaves | No relation. Two transaction ids, the transaction's and the savepoint's, counted in the shadow's own session: the server's counter moves with every other session that writes, which the question shows with a second session taking ids during it (#324). Dead rows in the catalog's own tables, 56 for a table of 14 columns with one index, which autovacuum takes away: so they are counted as they are written, a total no vacuum changes, with as many rows left to be read as before, and the question vacuums the tables itself (#581) |
| Q5 | What it costs | 3.1 ms on PostgreSQL 16 and 3.3 ms on 18 for that table and index, on a local container |
| Q6 | SQL written by hand that names its table with the schema, `app.things.n > 0` | No shadow: the statement finds no such table (42P01). Without the schema, `things.n > 0`, it is taken, since the shadow has the table's name |
| Q7 | Inside a transaction of the caller's | A savepoint. After a statement that failed, the rollback to it leaves the transaction usable, the caller's rows as they were and nothing of the shadow |
| Q7 | The session's search path | Moves both texts: `app.norm(c)` is written `norm(c)` with `app` on the path, for the real object and for the shadow, since one session reads both |

## What it takes

| Mechanism | In `ShadowKit.cs` | Without it |
|---|---|---|
| The shadow has the column's own collation | `TableOf` | 12 tests fail: every key or expression over the column with `COLLATE "C"` reads another collation |
| The shadow has the real table's name | `TableOf`, `Shadow` | 8 fail: SQL that names its table, and the row as a whole |
| A savepoint around each shadow | `Shadow` | 6 fail: after a statement the server refused, the transaction is lost, and with it the caller's |
| The column's type with its modifier | `TableOf` | Nothing fails. No case was found where `varchar(40)` and `varchar`, or `numeric(10,2)` and `numeric`, make another text. It is kept, since it costs nothing |

## What it does not show

- A contributor's own `Create` writing the statement for the shadow. It needs a member the
  contract lacks: a contributor cannot make a `SchemaSql`, nor read the statements of one.
- SQL Server and SQLite. SQL Server keeps a filter in its own text too (`sys.indexes`), and a
  temporary table there could serve the same way; SQLite keeps the statement as it was written.
  Neither was measured.
- An index that is being built, a table that is altered while it is read, and a column whose type
  the role may not name.
- What a pooler in transaction mode does with a temporary table. The shadow lives in one
  transaction, which such a pooler keeps on one server connection; not measured.

## What follows for #30

Decided by the maintainer on 2026-11-28 as the four points below say: the shadow, for the objects
that need it.

1. **Text against text is out** (Q3): it reports objects that are the same.
2. **The shadow answers what #30 asks:** a condition altered by hand is `Different`, and the same
   object under another spelling is not.
3. **It is not free:** it writes to the catalog and rolls back, so it needs a server that takes
   writes and a role with `TEMP`. Where it has neither, the answer for an object with an
   expression or a condition is `Unverifiable` with that reason, never `Present`.
4. **So the shadow is for the objects that need it,** and everything else is read from the
   catalog's own columns with no write: whether the object is there, its method, uniqueness,
   keys that are columns with their order, operator classes and collations, included columns,
   storage parameters, validity, a constraint's operators and its deferral. A model without an
   expression and without a condition never writes.
