# Ranges of CodoMetis.ValueRanges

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
  [guide](moving-from-complexindexes-5x.md#call-by-call) has the row.
