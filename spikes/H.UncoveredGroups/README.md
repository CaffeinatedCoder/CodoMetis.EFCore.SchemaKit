# Spike H: the first cell of each uncovered group that can be silent

For [#729](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/729). Part 3 of
`design/coverage-inventory.md` lists 23 groups of pairs that no guard covers and that can be silent. Each names one cell to try first.
These programs run it, and up to a few neighbours, on PostgreSQL 16 and 18 and on SQL Server 2022.

The packages are referenced as projects and used through their public API, with the analyzer on, as in a consumer's build.
Nothing under `src/` is changed and nothing is asserted: a program prints what C# says and what the server did. The verdicts are on #729.

## Run it

Three environment variables name the servers. The user has to be allowed to create databases. Each probe makes its own and drops it.

| Variable | What |
|---|---|
| `SPIKE_H_PG16` | an Npgsql connection string to PostgreSQL 16 |
| `SPIKE_H_PG18` | the same to PostgreSQL 18 |
| `SPIKE_H_MSSQL` | a SqlClient connection string to SQL Server 2022 |

```bash
spikes/H.UncoveredGroups/run.sh          # every group, about two minutes one after the other
spikes/H.UncoveredGroups/run.sh 1 4 17   # these groups
```

PostgreSQL needs `btree_gist` and `citext`, which its own images bring.

## Read the output

`results.txt` is the output of the run the verdicts rest on: `main` at 6d5fc4f, PostgreSQL 16.16 and 18.7, SQL Server 2022 (16.0.4305.5).

`GroupNN.cs` is the group of that number. For a condition a line says:

- `C# {2,3}`: the rows, by Id, that the compiled lambda is true of, over the objects as they were saved.
- `read back {…}`: the same over the rows as EF Core reads them again, where that differs.
- `server {2}`: the rows the object covers. For a guard each row is deleted and the refused ones are listed. For an index it is the
  rows its condition is true of, as the catalog holds the condition.
- `right`, `right over the rows read back` or `OTHER ROWS`; and `LOUD` with who refused it.

A line with `QUERY` is EF Core's own `Where` with the same lambda, over the same rows in the same database (`Queries.cs`, for the
question the amendment of #715 asks). It runs in three forms: as written, with every value a constant, which EF Core sends as a
literal, and with every value a variable, which it sends as a parameter. `AS THE OBJECT`, `AS C#` (over the rows as read back),
`ALL ALIKE`, `NEITHER`, or `NO QUERY` with who refused it. For a unique key it is a join of the rows that are equal by the key.

For a migration (groups 9 to 11) the declared objects in the catalog are compared with what `EnsureCreated()` builds for the target
model. The source of the diff is the first model's compiled snapshot, and EF Core's own migrator applies it, by commands or by its scripts.

## What is not in it

- Group 21's first cell cannot be written: `ReverseNullOrdering()` is internal in Npgsql EF 11.0.0.
- Group 8 has NodaTime's types alone: no NetTopologySuite (it needs PostGIS) and no pgvector.
