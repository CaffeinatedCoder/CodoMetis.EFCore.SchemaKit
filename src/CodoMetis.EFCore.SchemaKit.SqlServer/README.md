# CodoMetis.EFCore.SchemaKit.SqlServer

SchemaKit for EF Core 11 on SQL Server. You declare clustered and nonclustered indexes in your
model, with a typed condition where you want one, and `dotnet ef migrations add` writes them
into the migration as SQL.

```csharp
services.AddDbContext<AppDbContext>(options => options.UseSqlServer(connectionString, o => o.UseSchemaKit()));
```

That call is all you need. It puts SchemaKit into every path that turns your model into DDL:
`dotnet ef migrations add`, `EnsureCreated()`, `GenerateCreateScript()` and the pending-changes
check.

With a service provider of your own, add `AddEntityFrameworkSchemaKitSqlServer()` to its
collection after `AddEntityFrameworkSqlServer()`. Call `UseInternalServiceProvider` before
`UseSqlServer` on the options.

## Declare an index

```csharp
var invoices = modelBuilder.Entity<Invoice>().ToTable("Invoices");
invoices.HasKey(x => x.Id).IsClustered(false);

invoices.DeclareSqlServer(ss =>
[
    ss.Clustered([ss.Key(x => x.IssuedOn).Desc(), ss.Key(x => x.Id)], name: "CX_invoices_issued"),
    ss.Nonclustered(x => x.Number, unique: true, include: [x => x.Total], name: "UX_invoices_number"),
]);
```

The migration contains one statement for each index:

```sql
CREATE CLUSTERED INDEX [CX_invoices_issued] ON [Invoices] ([IssuedOn] DESC, [Id]) WITH (DATA_COMPRESSION = NONE);
CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]);
```

`ss.Clustered(…)` and `ss.Nonclustered(…)` each take one property, or a list of keys made with
`ss.Key(…)`. A key is ascending unless you call `Desc()` on it.

- **`include:` carries columns in the index without making them keys.** Only a nonclustered
  index has it. A clustered index holds every column already, so `ss.Clustered(…)` has no such
  parameter.
- **`unique: true` keeps two rows from having the same key.** SQL Server treats two nulls as the
  same value, so a unique index takes one row without a value and rejects the second (Msg 2601).
- **`name:` is the index's name.** Without it the index is named `IX_{table}_{columns}`, as EF
  Core names its own.
- **`fillFactor:` and `compression:` are part of the index.** A fill factor is from 1 to 100. A
  compression is `Compression.None`, `Compression.Row` or `Compression.Page`. Leaving
  `compression:` out is the same as `Compression.None`, and changing between the two writes no
  migration.
- **`online: true` and `sortInTempDb: true` say how SQL Server builds the index.** The statement
  gets `ONLINE = ON` and `SORT_IN_TEMPDB = ON`. Changing either later writes no migration,
  because the index in the database stays the same. Both were measured on the Developer
  edition alone.

What the factory hands out belongs to its entity type. A key or an index made for `Invoice` does
not compile in another entity's `DeclareSqlServer`. A record you build yourself, such as
`new SqlServerIndex.Nonclustered([new SqlServerKey("Number")])`, goes in through
`DeclareSqlServerUnchecked`.

## Index only some of the rows

```csharp
modelBuilder.Entity<Invoice>().DeclareSqlServer(ss =>
[
    ss.Nonclustered(x => x.CustomerId, where: x => x.PaidOn == null, include: [x => x.Total, x => x.PaidOn], name: "IX_invoices_unpaid"),
    ss.Nonclustered(x => x.Reference, unique: true, where: x => x.Reference != null, name: "UX_invoices_reference"),
]);
```

The migration contains one statement for each index:

```sql
EXEC(N'CREATE NONCLUSTERED INDEX [IX_invoices_unpaid] ON [Invoices] ([CustomerId]) INCLUDE ([Total], [PaidOn]) WHERE [PaidOn] IS NULL');
EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_reference] ON [Invoices] ([Reference]) WHERE [Reference] IS NOT NULL');
```

`where:` gives a nonclustered index a condition, and the index holds only the rows that meet
it. SQL Server calls this a filtered index. A clustered index is the table's rows, so
`ss.Clustered(…)` has no `where:`.

The condition is written the way EF Core's SQL Server provider writes the same lambda in a
query. SQL Server uses the index for `Where(x => x.Reference != null)`
(`The_planner_uses_the_index_for_the_query_EF_Core_writes_with_the_same_lambda`).

SQL Server accepts few forms in such a condition, and so does `where:`:

- **A property compared with a value, with the property first.** `x.Rank > 1`,
  `x.State == State.Closed`, `x.Open` and `!x.Open` all work. A variable is read once, where the
  lambda is written.
- **A test for null.** `x.PaidOn == null`, `x.Reference != null` and `x.Score.HasValue`.
- **`!` in front of one of those.** `!(x.Rank > 1)` becomes `[Rank] <= 1`, and
  `!(x.Reference == null)` becomes `[Reference] IS NOT NULL`, as in EF Core's query for the same
  lambda.
- **Several of those joined by `&&`.** `!(x.PaidOn != null || x.Rank > 1)` works as well: both
  parts have to be false, which is an `AND`.
- **`!=` and `!` on a property that can be null, behind a test for null.**
  `x.Reference != null && x.Reference != "none"` becomes
  `[Reference] IS NOT NULL AND [Reference] <> N'none'`
  (`Every_condition_the_package_takes_is_a_filter_the_server_takes`).

Anything else is refused before a migration exists. Some forms throw in `OnModelCreating`, on
the line of the lambda (`NotSupportedException`), and your build reports them too:

- **`||`, and `!` in front of an `&&`.** SQL Server takes no `OR` in a filtered index (Msg 156).
- **Anything computed from a property.** That covers a method such as `x.Number.ToLower()`,
  `x.Number.Length`, `+` and `??` (Msg 10735).
- **Two properties compared with each other, or the value written first** (Msg 10735).

The other forms depend on your model, so `migrations add`, `EnsureCreated()` and
`VerifySchemaKitAsync()` refuse them with a `SchemaValidationException` that holds a
`FilterNotTaken`, `SK3002`. Your application builds its model as before:

- **`!=` on a property that can be null.** In C#, `x.Reference != "none"` is true for a row
  without a reference. EF Core keeps those rows with `OR [Reference] IS NULL`, and SQL Server
  takes no `OR`. To leave those rows out, put the test for null first:
  `where: x => x.Reference != null && x.Reference != "none"`. To leave out several values, write
  them right behind the test, with no other condition between them:
  `x => x.Reference != null && x.Reference != "none" && x.Reference != "n/a"`.
- **`!(…)` around a comparison of a property that can be null.** It is true for the rows where
  the property is null too: `!(x.Reference == "none")` is the `!=` above, and `!(x.Score > 5)` is
  a `CASE` in EF Core's query (Msg 10735). `x.Score <= 5` leaves the null rows out, and SQL
  Server takes it. So does `x.Score.HasValue && !(x.Score > 5)`.
- **`!` in front of SQL of your own.** `!Sql.Raw<bool>("…")` stays a `NOT` (Msg 156). Write the
  opposite into the SQL.
- **A property compared with a value of a wider type.** `x.CustomerId == 5L` casts the column
  to `bigint` (Msg 10735). Compare with a value of the property's own type.
- **A computed column, or a member of a JSON document** (Msg 10609, Msg 10735).
- **A `hierarchyid`, `geography` or `geometry` column**, even in a test for null or in SQL of your
  own (Msg 10619). Filter by another column, such as a flag your application sets.
- **A `text`, `ntext`, `image` or `xml` column compared with a value** (Msg 402). A test for null
  works.

SQL Server compares text by the column's collation. Under the one a server has by default,
`x.State == "Active"` is also true for `ACTIVE`, and under every collation for `Active` with a blank
behind it. The
[page on such values](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/where-the-database-answers-otherwise.md#on-sql-server)
lists what else differs from C#.

For what SQL Server accepts and a lambda cannot say, write the condition as SQL:
`where: x => Sql.Raw<bool>("{CustomerId} IN (1, 2)")`. `{CustomerId}` stands for the property's
column. SchemaKit does not check this SQL. SQL Server checks it when the migration runs.

A condition means what C# says about your lambda, for the column types we checked with their C# types on
SQL Server 2022. For any other pair your model fails to build when you compare the column with a value:
an alias type, a `rowversion`, or an `int` in a `smallint`. Put `Sql.Unchecked(…)` around that part,
`where: x => Sql.Unchecked(x.Zone == "north") && x.Open`. It then means what the same lambda means in an
EF Core query on your database. The
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#a-column-type-nobody-has-measured)
says more.

A built-in type is known by each of its names: `[varchar](20)` and `sys.varchar(20)` are `varchar(20)`. A type in
any other schema, such as `dbo.Code`, is an alias type of yours, and your model does not say what it is made of.

To give several indexes one more condition, make it once and add it to each index:

```csharp
var notDeleted = SqlServerSchema.Where<Invoice>(x => x.DeletedOn == null);

modelBuilder.Entity<Invoice>().DeclareSqlServer(ss =>
[
    ss.Nonclustered(x => x.CustomerId, name: "IX_invoices_customer").AndWhere(notDeleted),
    ss.Nonclustered(x => x.Number, unique: true, where: x => x.PaidOn == null, name: "UX_invoices_unpaid").AndWhere(notDeleted),
]);
```

The condition knows the entity type you wrote it for. `AndWhere` takes it on an index of that
entity type, and a condition written for another entity type does not compile there
(`A_condition_made_for_another_entity_type_does_not_compile`). The type in
`SqlServerSchema.Where<…>` can also be an interface or a base class, and then the condition
fits every entity type that implements or derives from it. Adding the same condition twice
changes nothing.

A loop over the model's entity types knows no entity type when you compile it. `Redeclare`
hands you each index as it is stored, and you add the stored condition to it:

```csharp
var notDeleted = SqlServerSchema.Where<Invoice>(x => x.DeletedOn == null);

modelBuilder.Entity<Invoice>().Metadata.Redeclare<SqlServerIndex>(
    index => index is SqlServerIndex.Nonclustered nonclustered ? nonclustered.AndWhereUnchecked(notDeleted.Predicate) : index);
```

You may also hold a condition as a `Predicate` where you know the index, say one that another
package hands you. Add it to what the factory hands out with `AndWhereUnchecked`. It joins the
condition to the index's own, as `AndWhere` does, and you get the index back in its own type:

```csharp
Predicate notDeleted = SqlServerSchema.Where<Invoice>(x => x.DeletedOn == null).Predicate;

modelBuilder.Entity<Invoice>().DeclareSqlServer(ss =>
[
    ss.Nonclustered(x => x.Number, where: x => x.PaidOn == null, name: "IX_invoices_unpaid").AndWhereUnchecked(notDeleted),
]);
```

`Map(d => d with { Where = notDeleted })` would replace the index's own condition instead, and
the index would cover other rows.

`AndWhereUnchecked` says in its name what you give up: nothing checks at compile time that the
condition was written for the entity type the index is on. SchemaKit looks up each property of
the condition by its name on that entity type when your model is built.

## What a migration does when your model changes

Each of these was applied on SQL Server 2022. The indexes afterwards were the ones
`EnsureCreated()` builds for the new model. The one exception is a table that loses a
compressed clustered index, under "Good to know":

- **You add or remove several indexes of a table.** The migration creates the clustered index
  first and drops it last. SQL Server rebuilds every other index of the table when the clustered
  one is created after it or dropped before it.
- **You rename an index.** The migration renames it in place, through `sp_rename`.
- **You change anything else about an index.** The migration drops it and creates it again. That
  covers a key, its order, an included column, `unique:`, the fill factor, the compression, and
  a change between clustered and nonclustered.
- **You rename a column, the table or its schema.** SQL Server carries the index along, and the
  migration contains nothing for it. An index without a name of its own has the column in its
  name, so it is renamed after the column.
- **You add, change or remove a condition.** The migration drops the index and creates it
  again.
- **You rename a column a condition reads.** The migration drops the index, renames the column
  and creates the index again. SQL Server rejects the rename while the index is there
  (Msg 4922). The same happens when you change the type of such a column or whether it can be
  null: SQL Server rejects every such change under a condition that reads the column.
- **You rename or change any column of a table whose index has a condition written with
  `Sql.Raw`.** The migration drops that index first and creates it again afterwards. SchemaKit
  does not read your SQL, so it treats the index as if it read every column.
- **You drop a column, change its type or make it required.** The migration drops the index
  first and creates it again afterwards. SQL Server rejects a dropped column, a column that
  becomes required and most changes of type under an index that reads the column (Msg 5074). It
  takes a wider `nvarchar`, and the migration rebuilds the index for that too.
- **You make a column optional.** The migration leaves the index in place, unless its condition
  reads the column. SQL Server may still rewrite the index itself: it does so for a nonclustered
  index in which no column could be null before.
- **You give a column a default.** The index stays as it is, also when its condition reads the
  column. A default whose constraint has a name, as in `HasDefaultValue("none", "DF_name")`,
  rebuilds the index: EF Core then alters the column as well.
- **You change something else about a column, such as `IsSparse()` or its comment.** The
  migration drops the index and creates it again, also when a default changes in the same
  migration.

## Good to know

- **A table has one clustered index, and its primary key is that index unless you say
  otherwise.** Call `HasKey(…).IsClustered(false)` on every table you declare `ss.Clustered(…)`
  for. `migrations add` refuses a second clustered index on a table with a
  `SecondClusteredIndex`, `SK3001`, that names what has the table's clustered index already
  and what to change: a primary key, a unique constraint or a `HasIndex` index of EF Core's
  with `IsClustered()`, or another `ss.Clustered(…)`
  (`A_second_clustered_index_is_refused_at_the_diff_both_ways`). SQL Server would refuse most
  of these when the migration runs (Msg 1902). Two it would take: your clustered index is
  there first, and the table then gets a primary key without `IsClustered(false)`, because you
  add a key or take `IsClustered(false)` away. SQL Server makes such a key nonclustered on its
  own, and a new database for the same model cannot be built (Msg 1902). Those two are refused
  too
  (`A_primary_key_that_says_nothing_beside_a_declared_clustered_index_is_refused_whichever_migration_leads_to_it`).
  If your database came through one of them, say `IsClustered(false)` on the key: that is what
  the database holds.
- **SQL Server checks the primary key of a table with `ExcludeFromMigrations()` itself.** Your
  model does not create such a table, so its key may be nonclustered where your model says
  nothing about it. `migrations add` writes the index you declare with `ss.Clustered(…)`. If the
  key is clustered in the database, the migration fails when you apply it (Msg 1902)
  (`A_clustered_index_on_a_table_excluded_from_migrations_is_the_servers_to_judge`). What your
  model does say still counts. `migrations add` fails with `SK3001` for a key, a unique
  constraint or a `HasIndex` index with `IsClustered()`, and for a second `ss.Clustered(…)`
  (`A_second_clustered_index_the_model_names_is_refused_on_a_table_excluded_from_migrations_too`).
- **A key is one property.** SQL Server has no index on an expression. A lambda that is more
  than a property throws in `OnModelCreating` (`NotSupportedException`). Give the expression a
  computed column that is persisted, `HasComputedColumnSql(…, stored: true)`, and name that
  column's property as the key. A member of a JSON document is no column either, and
  `migrations add` fails for one (`SK3004`).
- **A clustered index sets the compression of its table.** A clustered index is the table's
  rows, and SQL Server keeps their compression unless a statement names another. So the
  statement for `ss.Clustered(…)` always names one, and it is `DATA_COMPRESSION = NONE` when
  you state none. Taking `compression:` off a clustered index therefore decompresses it. It
  also means that a clustered index you declare without `compression:`, on a table somebody
  compressed by hand, takes that compression off
  (`A_clustered_index_that_says_no_compression_takes_off_what_a_heap_was_given_by_hand`). State
  the compression the table should have.
- **A table stays compressed when its compressed clustered index goes.** You stop declaring the
  index, or you declare a nonclustered index in its place. The migration drops the index, and
  the table keeps the compression, where `EnsureCreated()` builds the same model without one.
  The package writes no rebuild of a table. Add
  `ALTER TABLE … REBUILD WITH (DATA_COMPRESSION = NONE)` to the migration yourself to take it
  off
  (`A_clustered_index_that_stops_saying_its_compression_loses_it_and_the_heap_it_leaves_keeps_it`).
- **A nonclustered index is not compressed unless you say so.** That holds whatever compression
  its table has.
- **Name a property once in an index.** A property that is a key twice, a key and also in
  `include:`, or in `include:` twice throws in `OnModelCreating` (`ArgumentException`). SQL
  Server takes a column once in an index (Msg 1909).
- **Give a string key a length.** A string property without one is `nvarchar(max)`, which SQL
  Server rejects as a key (Msg 1919). EF Core gives the column of its own `HasIndex` index a
  length; for an index you declare here it does not. `migrations add` fails with a
  `KeyNotTaken`, `SK3003`, that names the property and its type
  (`A_string_key_without_a_length_is_refused_at_the_diff_both_ways`). Call `HasMaxLength(…)` on
  the property, or carry the column in `include:`, where SQL Server takes it. The same holds for
  `varchar(max)` and `varbinary(max)`. `xml`, `geography` and `geometry` are no keys either and
  can be carried. `text`, `ntext` and `image` can be neither
  (`What_the_server_takes_for_a_key_is_what_the_package_does_not_refuse`).
- **A clustered index cannot have a sparse column as its key.** SQL Server rejects it whatever the
  column's type is (Msg 1919), so `migrations add` fails with `SK3003`
  (`A_sparse_column_is_no_key_of_a_clustered_index`). Take `IsSparse()` off the property, or
  declare the index with `ss.Nonclustered(…)`.
- **A table with a sparse column has no compressed index.** SQL Server rejects `Compression.Row` and
  `Compression.Page` there, also for an index that does not read the column (Msg 10622).
  `migrations add` fails with an `OptionNotTaken`, `SK3008`
  (`A_compression_on_a_table_with_a_sparse_column_is_refused_at_the_diff`).
- **An index cannot carry a `text`, `ntext` or `image` column.** SQL Server rejects it (Msg 1999), so
  `migrations add` fails with a `CarriedColumnNotTaken`, `SK3007`
  (`A_text_an_index_carries_is_refused_at_the_diff`). An index can carry the column once you map the
  property to `nvarchar(max)`, `varchar(max)` or `varbinary(max)`.
- **A clustered index cannot be built with `online: true` beside a large column.** That is a column
  of a `max` type, an `xml`, `geography`, `geometry`, `text`, `ntext` or `image`, and a `string`
  property without a length is `nvarchar(max)`. `migrations add` fails with `SK3008`
  (`An_online_build_of_a_clustered_index_beside_a_large_column_is_refused_at_the_diff`). SQL Server
  never builds such an index online beside the last three (Msg 2725). Beside the others it does so
  only when the migration has written nothing before it (Msg 10635,
  `Beside_a_max_column_a_clustered_index_is_built_online_only_ahead_of_everything_else`). So
  `EnsureCreated()` fails, and so does a migration that creates the table with the index. A
  nonclustered index is not affected.
- **`SK3008` also stops an application that works today.** Your database can have such an index: a
  migration of its own added it, or the large column came later, a plain `string` without a length
  too. `Migrate()` then throws `SK3008` when the application starts
  (`Migrate_throws_for_a_model_whose_database_has_the_index`). Take `online:` out of the
  declaration. That changes how the index is built and not the index, so there is nothing to
  migrate
  (`A_model_reached_in_two_migrations_is_refused_and_the_way_out_writes_nothing_for_the_index`).
- **A migration you scaffolded before keeps its `ONLINE = ON`.** If it was never applied, it still
  fails. Scaffold it again, or take `ONLINE = ON` out of it.
- **Some large columns are SQL Server's to find.** A computed column whose result is large and a type
  you created with `CREATE TYPE` pass
  `migrations add`, and the online build beside them fails when you apply it
  (`A_large_column_the_model_does_not_show_is_the_servers_to_refuse`).
- **SQL Server checks the type of some keys itself.** A computed column has the type of its
  expression, which your model does not say
  (`A_computed_key_is_the_type_of_its_expression_to_the_server`). A table with
  `ExcludeFromMigrations()` may have another type than your model
  (`A_key_of_a_table_excluded_from_migrations_is_the_servers_to_judge`). And a type you created
  with `CREATE TYPE` does not show what it is. If SQL Server rejects such a key, the migration
  fails when you apply it.
- **Keep a key short.** The keys of a nonclustered index hold up to 1700 bytes and those of a
  clustered one up to 900. A character of `nvarchar` takes two bytes. SQL Server creates an index
  on a longer `nvarchar` column with a warning, and then rejects a row whose key is too long
  (Msg 1946). `migrations add` does not check this
  (`A_key_that_may_be_too_wide_is_taken_and_a_row_that_is_too_wide_is_refused`).
- **A unique index has no condition unless you write one.** SQL Server treats two nulls as the
  same value. EF Core's own `HasIndex(…).IsUnique()` adds `IS NOT NULL` for a column that can be
  null. Here you write it: `where: x => x.Reference != null`
  (`A_unique_filtered_index_holds_among_the_rows_it_covers_and_no_others`).
- **Carry the column of a test for null.** SQL Server uses an index whose condition is
  `IS NULL` only when the index has that column, as a key or in `include:`. Without it SQL
  Server reads the table instead
  (`A_filter_that_tests_for_null_serves_a_query_only_when_the_index_carries_the_column`). A test
  for `!= null` needs nothing.
- **Write the value into the query.** SQL Server uses an index with a condition for a query
  that has the value as a constant, as in `Where(x => x.Rank > 3)`. A value from a variable
  reaches SQL Server as a parameter, and SQL Server does not use the index for that query
  (`A_query_whose_value_is_a_parameter_is_not_served`).
- **An index with a condition is created inside `EXEC`.** SQL Server looks up the columns of a
  condition before it runs anything of a script's batch. A migration that renames such a column
  and creates the index again would fail as a script (Msg 207). Inside `EXEC` it runs as a
  script and through `Migrate()`
  (`A_filter_on_a_column_the_same_migration_renames_applies_as_a_script`).
- **Apply a script with `sqlcmd -I`.** Without `-I`, `sqlcmd` runs with `QUOTED_IDENTIFIER`
  off, and SQL Server rejects an index with a condition there (Msg 1934), EF Core's own too.
  `dotnet ef database update`, a bundle and `Migrate()` need nothing. The consumer smoke test
  applies the script both ways.
- **SQL in `Sql.Raw` may span lines, but a string in it may not.** The statement goes into
  `EXEC` as one constant, line breaks and all
  (`A_condition_by_hand_with_a_line_break_creates_the_index`). `migrations add` fails (`SK3005`)
  for a line break inside a string or a bracketed name and for a backslash at the end of a line.
  On some way to apply the migration, SQL Server would run another text than yours
  (`A_condition_by_hand_the_constant_cannot_carry_is_refused_at_the_diff`,
  `A_text_the_constant_cannot_carry_on_every_way_has_a_finding_and_is_written`). It fails for a
  line that begins with `GO` too. EF Core runs such a statement whole when it applies the migration
  itself (`A_line_that_is_GO_inside_a_constant_is_not_cut_by_EF_Cores_commands`). A tool that cuts a
  script into batches at such a line may cut inside your condition, and nobody has checked every
  tool. A `;` at the end does no harm, with a comment behind it or without. The migration is
  written without it wherever SQL Server would reject it, which is ahead of an option or a
  parenthesis (`A_condition_by_hand_that_ends_with_a_terminator_is_written_without_it`,
  `A_terminator_only_SQL_Servers_reading_knows_is_taken_out_ahead_of_what_the_package_writes`).
- **SQL in `Sql.Raw` may end with a comment.** The migration then writes `fillFactor:`,
  `compression:`, `online:` and `sortInTempDb:` on the next line
  (`A_condition_by_hand_that_ends_with_a_comment_leaves_every_option_on_every_path`). Up to
  `11.0.0-preview.7` they were on the comment's line. Behind a condition that ended with
  `-- …`, SQL Server built the index without them and reported no error. `migrations add` does
  not find such an index. Rebuild it once, for example with
  `ALTER INDEX [IX_invoices_open] ON [Invoices] REBUILD WITH (FILLFACTOR = 80)` in a
  `migrationBuilder.Sql(…)` of your own
  (`The_index_preview_7_built_without_its_options_has_them_after_a_rebuild`).
- **Your build reports what it can, and `migrations add` the rest.** The analyzer reports what
  no provider can translate (`SK2001` to `SK2011`, `SK2017` for a null handed to a method, `SK2018` for a value
  concatenated in a condition, and `SK2019` for an expression that has no translation),
  a key that is more than a property (`SK2012`) and a condition in a form SQL Server never takes
  (`SK2013` to `SK2016`)
  ([#409](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/409)).
  What depends on your model is refused when you run `migrations add`, and by
  `EnsureCreated()` and `VerifySchemaKitAsync()`, with a `SchemaValidationException`:
  - **`SK3001`, a second clustered index on a table.** The message names what has the
    table's clustered index already. Say `HasKey(…).IsClustered(false)`, take `IsClustered()`
    off the unique constraint or `HasIndex` index, or declare all but one index with
    `ss.Nonclustered(…)`. If your database already has the `HasIndex` index, remove it in one
    migration and add it back without `IsClustered()` in the next. EF Core's single step for that
    fails on SQL Server (Msg 1925,
    `EF_Core_writes_an_index_that_stops_being_clustered_as_a_statement_the_server_refuses`).
  - **`SK3002`, a condition SQL Server takes no filter of.** The message says why. It can be an OR
    that keeps the rows where a property is null, a `CASE` that does the same for `!(…)`, a cast
    of the column, or a computed column. Put a test for null in front, `x.Tag != null && …`, write
    the comparison that holds instead, or write the SQL with `Sql.Raw<bool>("…")`. If the column is
    computed, or its type is the reason, no other form works: filter by another column.
  - **`SK3003`, a key of a type SQL Server takes for none.** The message names the property and
    its column's type. Give the property a length with `HasMaxLength(…)`, or carry the column in
    `include:`. A sparse column is no key of a clustered index: use a nonclustered one.
  - **`SK3004`, a member of a JSON document in an index.** Index a computed column that is
    persisted.
  - **`SK3005`, a text that is not carried as it is on every way a migration is applied.** It is a line
    break in the name of an index, its table or a column, or, in a condition, a line break inside
    a string, a line that begins with `GO` or a backslash at the end of a line. Keep a name on one
    line: `migrations script --idempotent` indents its second line, and your database would have
    another name than your model
    (`A_line_break_in_a_name_is_another_name_on_another_way`).
  - **`SK3006`, a character no migration can hold.** U+0085, U+2028 or U+2029, three kinds of line
    end you rarely see, in the condition or in a name. EF Core's code for the migration would not
    compile. Compare with another value, or rename what has it.
  - **`SK3007`, a carried column SQL Server carries in no index.** Map the property to a type with
    `max`, or take it out of `include:`.
  - **`SK3008`, an option a column of the table rules out.** The message names the option and the
    column. Take the option out of the declaration, or change the column.
- **A project that comes from `EFCore.ComplexIndexes` 5.x can move.** The package reads the
  indexes in its model snapshot. Declare the same indexes here, with `where: x => x.Nick != null`
  where 5.x gave a unique index the condition `IS NOT NULL`, and the first migration has no
  operations. `migrations add` fails and names an index you forgot, until you declare it or confirm
  its drop with `AcknowledgeLegacyDrop("…")`. The
  [guide](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/docs/moving-from-complexindexes-5x.md#indexes-on-sql-server)
  has each 5.x call and its new form.
- **A name EF Core's own index has is taken.** An index you declare under the name of a
  `HasIndex` index or of the primary key on the same table is rejected when you run
  `migrations add` (`SK1001`). A name that differs from one of those only in its case is
  rejected too (`SK1002`); "SQL Server's rules the package follows" says why.
- **`VerifySchemaKitAsync()` does not check these indexes.** It reports each as unverifiable.
  The check reads PostgreSQL's catalog in this release.

## SQL Server's rules the package follows

Each of these was measured on SQL Server 2022:

- **A table without a schema is in `dbo`.** SQL Server puts it there for the owner of the
  database. A user with another default schema was not measured.
- **An index is named within its table.** A table, a sequence and every constraint are named
  within their schema. A primary key and a unique constraint also take their name among the
  indexes of their table.
- **A name is at most 128 characters long.** A character outside the Basic Multilingual Plane,
  such as an emoji, counts as two.
- **Two names that differ only in case may be one name.** SQL Server compares two names by the
  collation of the database, and your model does not say which collation that is. `IX_orders`
  and `IX_ORDERS` on one table are one name under the collation a server has by default. They
  are two names under a case-sensitive collation. The same holds for an accent, for `ß` and
  `ss`, and for a full-width letter. A trailing blank never makes another name. When two
  objects in one place have such names and you declared at least one of them with SchemaKit,
  `dotnet ef migrations add` fails with `SK1002` and names both. Give one of them a name that
  differs in more.
- **A soft hyphen and an ideographic space count as nothing and as a blank.** Some collations
  pass over a soft hyphen in a name, and most take an ideographic space (U+3000) for a blank.
  Two names that differ only in one of them fail with `SK1002` as well.
- **Some collations read a group of letters as another, and SchemaKit does not check that.**
  `Hungarian_CI_AS` takes `IX_ccs` and `IX_cscs` for one name, and `German_PhoneBook_CI_AS`
  takes `IX_Baer` and `IX_Bär` for one. `dotnet ef migrations add` writes the migration for
  such a pair. SQL Server rejects the second index when you apply it (Msg 1913), and nothing is
  replaced.
- **A script keeps a statement that runs outside a transaction.** That includes the script
  `dotnet ef migrations script --idempotent` writes.

## About the package

- **Call `UseSchemaKit()` inside `UseSqlServer`.** `UseAzureSql` and `UseAzureSynapse` have
  builders of their own and no `UseSchemaKit()`. Nothing of this package is measured on either
  service
  ([#393](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/393)).
- **Update this package and the kernel together.** It depends on
  [CodoMetis.EFCore.SchemaKit](https://www.nuget.org/packages/CodoMetis.EFCore.SchemaKit), the
  package the others depend on, at exactly its own version. It is built against EF Core 11 and
  `Microsoft.EntityFrameworkCore.SqlServer` 11, from 11.0.0 of both.
- **From `11.0.0` on, the API your application calls changes only with a new major version,** and
  so does what the package writes into your model snapshot
  ([what stays the same in later versions](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md#what-stays-the-same-in-later-versions)).

Documentation, the design and the issues are in the
[repository](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit). Its
[README](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/blob/main/README.md)
says what SchemaKit is.
