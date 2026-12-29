# Where the database answers otherwise than C#

A lambda you declare means what C# says about it, for each column type we checked with its C# type. This
page lists the values for which the database has the last word.

For any other pair of a column type and a C# type, such as a domain or a type of NodaTime, your model
fails to build until you put that part of the lambda into `Sql.Unchecked(…)`. There a lambda means what
the same lambda means in an EF Core query on your database, and this page is not complete.
[A column type nobody has measured](../README.md#a-column-type-nobody-has-measured) shows how.

For most rows the two agree. SchemaKit takes care of nulls, for example: `x => x.Status != "Draft"`
also covers a row without a status, as in C#. For a few values the database has rules of its own, and
your queries follow the same ones.

For two kinds of value EF Core's query on PostgreSQL has another one than you wrote: a `float` such as
`0.1f`, and a negative `TimeSpan` of more than a day. SchemaKit writes the value your lambda has. Put
it in a variable, and your query has it too.

It matters most where the condition decides what your database keeps:

```csharp
modelBuilder.Entity<Invoice>().DeclareSqlServer(ss =>
[
    ss.Nonclustered(x => x.Number, unique: true, where: x => x.Reference == "Active", name: "UX_invoices_active"),
]);
```

On a SQL Server with its default collation this index also covers a row whose `Reference` is `ACTIVE`.
A [row guard](row-guards.md) works the same way: it keeps the rows the database finds the condition
true for.

## On PostgreSQL and on SQL Server

- **On a table you exclude from migrations, your condition is written for the column your model
  describes.** Over a `citext` column that is a plain `string` in your model, `==` passes over case, and
  over a column with nulls under a required property, `!=` leaves out the rows with null. Describe the
  column as it is, with `HasColumnType` and a nullable property, and look for its type on this page.
- **If your value converter converts nulls, `== null` is true for no row** and `!= null` for every row.
  A converter with `convertsNulls: true` saves something else for a null, such as an empty text. Compare
  with that, as SQL: `Sql.Raw<bool>("{Nick} = ''")`.
- **A `decimal` you store with `HasConversion<double>()` is read back with more digits.** You save `0.1m`,
  and EF Core on .NET 11 reads `0.1000000000000000055511151231m`. `x => x.Price == 0.1m` is true for that
  row in the database and in your query, and false for the object you read. Round the value after you read
  it, or leave the conversion out: a `decimal` keeps its digits in a column of its own type. On SQL Server the
  same goes for `HasConversion<float>()`.
- **A value that a converter of your own rounds covers the row with the rounded one.** With
  `HasConversion(v => (float)v, v => v)` a `double` of 16777217 is saved as 16777216, and
  `x => x.Ratio == 16777217` is true for that row, in your query as well. Compare with a value a `float`
  holds, or write `HasConversion<float>()`: then your model fails to build for such a value and tells you.
- **A `double` or a `float` you store with `HasConversion<decimal>()` is compared with more digits than its
  column has.** For `x => x.Ratio == 0.1` the database compares with `0.1000000000000000055511151231`, and a
  column with two decimal places holds `0.10`. The condition is false for that row, and `x.Ratio != 0.1` is true
  for it. Your query answers the same way. On SQL Server it finds the row only if you put the value in a
  variable. A value that a `double` holds exactly and that fits the column, such as `0.5`, works. For any other
  value, make the property a `decimal`.
- **A `char` you store as a `byte` and a `string` you store as a number are compared as that number.** With
  `HasConversion<byte>()` both `ł` and `B` are 66. So `x => x.Grade == 'ł'` is true for a row with `B`, and a row
  guard on PostgreSQL with `x.Grade != 'ł'` lets you delete that row. With `HasConversion<int>()` on a `string`,
  `x => x.Code == "007"` is true for a row with `7`. Your query answers the same way. Leave the conversion out if
  you need C#'s answer.

## On PostgreSQL

- **`Trim()` removes four characters,** a blank, a tab, a line feed and a carriage return. C# removes
  every character it calls white space, such as a no-break space or a vertical tab. If your data may
  hold those, trim the value in your application before you save it.
- **`Length` counts an emoji as one character.** C# counts two for one such as U+1F600.
- **`ToLower()` and `ToUpper()` follow the locale of your database.** In a database with the locale `C`
  they change the letters A to Z alone. A unique index over `x.Name.ToLower()` then accepts both `ÄRZTE`
  and `ärzte`. Give the column a collation that knows your letters: `UseCollation("und-x-icu")` on the
  property. With that one, `ToUpper()` makes `SS` of a `ß`, which C# leaves as it is.
- **A `char` is ordered by the column's collation.** In C#, `'B' < 'a'` is true. Under an English
  collation it is false.
- **`==` on text can pass over case,** if you give the column a collation that is not deterministic.
  Under any other collation two texts are equal when they have the same characters, as in C#.
- **Under a collation that is not deterministic, `Replace` passes over case too** on PostgreSQL 18:
  `x.Code.Replace("A", "b")` also replaces an `a`. On PostgreSQL 16 an index with such
  a condition fails (0A000): the migration if the table has rows, and otherwise the first row you save.
  To replace the capital letter alone on both, write
  `Sql.Raw<string>("{Code} COLLATE \"C\"").Replace("A", "b")`.
- **`==` on a `citext` column passes over case.** `x.Handle == "abc"` is also true for `ABC`. `Replace`
  does the same: `x.Handle.Replace("a", "z")` also replaces an `A`. To replace the small letter alone,
  write `Sql.Raw<string>("{Handle}::text").Replace("a", "z")`.
- **A `character(n)` column fills a text up with blanks.** You save `abc` in a `character(5)` and EF Core
  reads `abc` with two blanks behind it. `==` passes over those blanks. When you join the property to a
  text, the blanks are gone, and `Length`, `ToLower()`, `ToUpper()`, `Substring` and `Replace` work without
  them too: `x.Code.Length == 5` is false for that row. Call `Trim()` first to get C#'s answer:
  `x.Code.Trim().Length == 3`.
- **A `string` in a `jsonb` column has its own blanks.** You save `{"a":1}` and
  read `{"a": 1}`. `==` compares the JSON, so it is true for both.
- **A `string` in a `jsonpath` column gets quotes around its names.** You save `$.a` and read `$."a"`. When you
  join the property to a text, the quotes are there: `x.Route + x.Code == "$.az"` is false for that row and a
  `Code` of `z`. PostgreSQL rejects a condition that compares the property by itself (42883).
- **A `uint` in an `xid` or a `cid` column cannot be compared with a `long` or a `ulong`.** C#
  compares the two as the wider number, and PostgreSQL has no cast from the column to it (42846). The
  migration fails when it runs, and so does your query. Compare the property with a `uint`: `uint version = 5;` and
  `x => x.Version == version`. The same goes for an `oid` column and a `ulong`.
- **A range of whole numbers or days has one form.** You save 1 to 5 with both ends included, and you read
  1 to 6 without the 6. `==` is true for both. PostgreSQL also joins the ranges of a multirange where
  they meet or overlap, so you may read one range where you saved two.
- **A `macaddr8` column makes eight bytes of an address with six.** `==` with the six bytes is true for
  the row, and in C# the two are different.
- **A `time with time zone` keeps its zone when it is compared.** `02:03:04+02` and `00:03:04+00` are one
  moment, and `==` is true for them in C#. PostgreSQL calls them two values.
- **A domain over a `timestamp` beside a `timestamp with time zone` is compared in the time zone of the session.**
  Your model does not say what type a domain is over, so `Sql.Unchecked(x.LocalNote > x.Due)` builds. PostgreSQL then
  reads `LocalNote` in the time zone of the client. A row guard keeps a row for a client in UTC and lets it go for one
  in Tokyo, and your query answers the same way. Name the zone of the column that has none, here the one in the domain:
  `Sql.Raw<bool>("{LocalNote} AT TIME ZONE 'UTC' > {Due}")`. Over a `timestamp with time zone` it is the other way round. Beside a
  `DueNote` in such a domain the plain `timestamp` is read in the client's time zone, and EF Core has no query for the two. Write
  `Sql.Raw<bool>("{Local} AT TIME ZONE 'UTC' > {DueNote}")`. In both cases you can also give the two properties one column type
  in place of the domain, `HasColumnType("timestamp with time zone")`. The same happens when you compare two such columns
  under an interface inside `Sql.Unchecked`, `(IComparable)x.Closed == (IComparable)x.Due`. Take the casts off, and your model
  fails to build and tells you.
- **A `DateOnly` beside a `DateTime` is compared as the midnight of its day.** C# compares the two only if you cast
  both to `object`, and then they are never equal. PostgreSQL calls them equal at midnight. So
  `(object)x.Day == (object)x.Closed` is true for a `Closed` of 2 January, 00:00 in a `timestamp without time zone`
  column, and false for one at 03:00. In a `date` column `Closed` has no time, so the two are equal on the same
  day. Your query answers the same way. To compare the days of the two, write
  `Sql.Raw<bool>("{Closed}::date = {Day}")`.
- **`NaN` is equal to itself and above every number.** In C# every comparison with it except `!=` is
  false. `x => x.Ratio > 5` covers a row with `NaN`. Write `x => x.Ratio > 5 && x.Ratio != double.NaN`
  to leave it out.
- **A blank `char` disappears when you join it to a text.** `x.Code + x.Grade` is `a` and not `a `
  for a `Grade` that is a blank.
- **A negative `TimeSpan` of more than a day is another one inside a JSON document.** Npgsql stores
  minus one day and two hours as `-1 02:00:00`, and PostgreSQL reads that as one day back and two
  hours forward, which is minus 22 hours. `==` with that value finds the row, and also one that holds
  minus 22 hours. `<` and `>` compare it as minus 22 hours. If you need such a value in a condition,
  keep it in a column of its own.
- **A member of a JSON document is compared as the type you give it.** EF Core saves a `Cash` of `1.234`
  with all its digits, also if you wrote `HasPrecision(10, 2)`, and PostgreSQL reads it as `1.23`. So
  `x.Doc.Cash == 1.23m` is true for that row, and a unique index over `x.Doc.Cash` rejects `1.234` beside
  `1.231` (23505). Leave the precision out, or round the value before you save it. Do that for a
  `TimeOnly` as well: the document has seven digits of a second, and PostgreSQL compares six.
- **A value beside such a member is cut to the member's type.** In a row guard, noon on 2 January beside a
  member with the type `date` is true for the whole day, and `1.234m` beside one with the type `money` is
  true for `1.23`. Compare with a value the type can hold. The same goes for a member with
  `HasConversion<short>()`: `x.Doc.Rank == 70000` is true for `4464`, in your query as well.
- **If you set `Npgsql.EnableLegacyTimestampBehavior`, a `DateTime` without a kind is written as UTC**
  beside a `timestamp with time zone`, and EF Core reads your rows in local time. Give the value its kind:
  `new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local)`. The migration then has the offset of the
  machine you run `migrations add` on.

## On SQL Server

The condition of an index can only compare a column with a value, so the first five points are the ones
you meet there. The others matter if you write a package of your own that uses
`SqlServerSchema.Spelling`.

- **`==` on text follows the collation.** Under the one a server has by default,
  `x.Reference == "Active"` is also true for `ACTIVE`. Give the column a collation that tells case
  apart if you need C#'s answer: `UseCollation("Latin1_General_100_CS_AS")` on the property.
- **`==` passes over blanks at the end of a text,** under every collation. `Active` followed by a
  blank is equal to `Active`.
- **A `varchar` holds the letters of its code page,** which comes with the collation. SQL Server stores
  another letter for one it does not have: `ł` is `l` under the default collation. In your condition it
  does the same, so `x.Code == "ł"` is also true for `l`. Use an `nvarchar`, which is what a `string`
  gets unless you say otherwise.
- **`==` passes over zeros at the end of bytes.** In a `binary` or a `varbinary` column, `0x0100` is equal
  to `0x01`.
- **`<` and `>` order a `Guid` from its last group.** C# compares the first group first. So
  `00000001-0000-0000-0000-000000000000` is below `00000000-0000-0000-0000-000000000001` on SQL Server and
  above it in C#. `==` and `!=` are the same in both.
- **`Trim()` removes blanks alone.** A tab stays, for example.
- **`Length` does not count blanks at the end.**
- **`Replace` follows the collation too.** Under one that passes over case, `Replace("A", "b")` also
  replaces an `a`.
- **`ToLower()` and `ToUpper()` follow the collation.** Under a Turkish one, the small letter of `I` is `ı`,
  so `x.Code.ToLower() == "title"` is false for `TITLE`.
- **The text of a `Guid` has capital letters.** C# writes small ones. Under a collation that tells case
  apart, `x.Code + x.Key` is then another text than in C#.

SQL Server has no `NaN`. A lambda that compares with `double.NaN` throws in `OnModelCreating`
(`NotSupportedException`).

## What is rejected instead

Where the database would answer otherwise and you can write the condition in another way, your model
is rejected with a message that says how:

- **A `bool`, an enum, a date or a fraction joined to a text,** as in `x.Code + x.Final == "a/True"`.
  PostgreSQL writes `true` where C# writes `True`. Your build fails (`SK2018`). Compare the property by
  itself. You can also write its text as SQL, `x.Code + Sql.Raw<string>("{Final}::text") == "a/true"`.
  In an index or an exclusion constraint, that does not work for a date, a timestamp, an interval or
  an enum mapped with `MapEnum`: the migration fails when it runs (42P17). A row guard can use all of them.
- **A `string` in a `jsonb`, `ltree`, `vector` or `halfvec` column joined to a text,** as in `x.Doc + x.Other + x.Code == "…"`.
  PostgreSQL merges two `jsonb` values, reads a text you wrote beside one as JSON, and puts a dot
  between an `ltree` and a text. pgvector makes one vector of two. Your model fails to build (`NotSupportedException`). Write the text of
  each such property as SQL: `Sql.Raw<string>("{Doc}::text") + Sql.Raw<string>("{Other}::text") + x.Code == "…"`.
  A `jsonb` or a vector next to a text column is joined as text, as in C#, and works without it. A
  column with a domain over one of these types is one nobody has measured, so your model fails to build too.
  Write the text as SQL there as well: inside `Sql.Unchecked(…)` PostgreSQL joins the values as it does for the type.
  An index key that casts two joined `jsonb` or `ltree` columns to `object` as one,
  `Sql.Unchecked((object)(x.Doc + x.Other) + "1")`, is not what your query is either: the query makes a text of the
  two, and the index joins the `"1"` as one more JSON value or label. PostgreSQL does not use it for that query. Write
  that key as SQL. A cast to `IEnumerable<char>` or `IList<string>` around what you join, as in
  `Sql.Unchecked(x.Code + (IEnumerable<char>)x.Path == "a.b")`, does the same in a condition too: over an `ltree` your
  query joins the text, and PostgreSQL puts a dot in between for the index or the row guard. Take that cast off.
- **A `string` in a JSON document whose column type you state as `json` or `jsonb`, joined to a text,** as in
  `x.Code + x.Papers.Slip == "…"`. PostgreSQL reads it as JSON, with quotes around the text. Your model
  fails to build (`NotSupportedException`). Read the member as a text:
  `x.Code + Sql.Raw<string>("{Papers} ->> 'Slip'") == "…"`. A cast to `text` keeps the quotes.
- **An enum mapped with `MapEnum`, compared by `<`, `<=`, `>` or `>=` on PostgreSQL.** PostgreSQL orders an
  enum by its labels in the order they were created, and `MapEnum` creates them in alphabetical order. With
  `Low`, `Medium` and `High` that is `high`, `low`, `medium`, so `x.Priority > ShipmentPriority.Low` would leave
  out `High`, in your query as well. Your model fails to build (`NotSupportedException`). Compare by `==`, which always works:
  `x.Priority == ShipmentPriority.Medium || x.Priority == ShipmentPriority.High`.

  If your database has the labels in the order you want, put the comparison into `Sql.Unchecked(…)`. This
  shows the order it has:

  ```sql
  SELECT enum_range(NULL::priority);
  ```

  Your model fails to build even if it declares the labels in the order of your enum. For a type your database already
  has, the migration for another order is empty and the database keeps the order it had.
- **A value beside a column type nobody has measured.** A NodaTime `Instant` keeps nanoseconds, and a column of
  PostgreSQL's keeps microseconds, so a condition with a finer value is about the row next to it. An
  `int` you store as `money` is `$5.00` in a text. Your model fails to build (`NotSupportedException`)
  until you put that part into `Sql.Unchecked(…)`.
  On PostgreSQL that is also so for some arrays and lists: of JSON, `cidr`, `macaddr`, `NpgsqlInet`, `pg_lsn`, bits,
  `hstore`, `tsvector` and the geometric types, but for a `point[]` without nulls, and of `ltree` with nulls. It
  is so for a `HashSet<T>`, a `SortedSet<T>`, a `Queue<T>`, a `Stack<T>`, a `LinkedList<T>`, an `IImmutableList<T>`
  and the immutable sets, queues and stacks too. EF Core throws when you save one, so use a `List<T>`. The next point has the
  `ImmutableDictionary`.
- **A set or a dictionary that may be in another order each time your application starts.** An `ImmutableDictionary`, an
  `ImmutableHashSet` and a `FrozenSet` are in the order of their hash codes, and .NET makes those of a string anew in
  each process. A condition with one could be another text in each build. `migrations add` would drop the index and create it
  again, and `Migrate()` would throw on some starts and not on others. Your model fails to build
  (`NotSupportedException`), inside `Sql.Unchecked(…)` too. So it does for a set inside a list, for a set's builder, for a
  `ReadOnlySet<T>` around one, and for the `Keys` and `Values` of an `ImmutableDictionary`. Use a `Dictionary<string, string>` or a
  `List<T>`, and fill it in an order of your own:

  ```csharp
  string[] tags = ["cold", "fragile"];   // and not [.. anImmutableHashSet]
  ```

  Some sets always have the same order and work: one of numbers, dates, `Guid`s or an enum, one with a single
  element, and a `FrozenSet<string>` without a null that you made with an ordinal comparer. If that comparer ignores case, the set may hold only ASCII.
  A set of a type of your own is rejected even if its order never changes, since SchemaKit cannot tell.

  SchemaKit does not notice the order in these places, so put the parts in order yourself:
  - in a copy, such as a `List<T>` you filled from such a set, or the keys of a `ConcurrentDictionary` with a `Uri` as its key
  - in a query over such a set, such as `tags.Where(…)`, and in the keys of an `ImmutableDictionary` you hold as an `IDictionary`
  - in what a value converter of yours writes, as JSON for example
  - in a `jsonb` column inside `Sql.Unchecked(…)`: a set or a dictionary in a property of your class or in a
    `Dictionary<TKey, TValue>`, and a `ReadOnlyDictionary`, a `FrozenDictionary` or a `ConcurrentDictionary`
- **A value your column cuts.** A `date` column holds no time, so a condition with noon on 2 January would
  be about the whole day. Your model fails to build (`NotSupportedException`), and the message says what
  the column holds of the value and how to keep the rows you mean. For the rows before that noon, for
  example, compare with 2 January by `<=`, and for the rows from that noon on, by `>`.
  On PostgreSQL this happens for a time beside a `date`, for a fraction finer than a microsecond, for a
  third decimal of `money`, and for a text longer than 63 bytes beside a `name`. On SQL Server it
  happens for a time beside a `date`, for a fraction a `datetime` rounds, for seconds beside a
  `smalldatetime`, and for more digits than a `datetime2(3)`, `datetimeoffset(3)` or `time(3)` has.
  Two values you may use on purpose are among them: `TimeOnly.MaxValue` beside PostgreSQL's `time`,
  and `DateTime.MaxValue` beside SQL Server's `date`. A value beside a member of a
  JSON document is not rejected. [On PostgreSQL](#on-postgresql) says what happens to it.
- **A value your column cannot hold,** such as `DateTime.MinValue` beside SQL Server's `datetime`, which
  begins in 1753, 25 hours beside a `time`, or a `DateTimeOffset` with a date beside PostgreSQL's
  `timetz`. Your model fails to build in the same way. So does a `double` nearer to zero than
  `2.2250738585072014E-308` on SQL Server, which reads such a number as 0.
- **A `circle`, a `box` or a `path` compared with a value on PostgreSQL.** `==` would compare the area
  of two circles or boxes, and the number of points of two paths. Your model fails to build
  (`NotSupportedException`). For a circle and a box, write PostgreSQL's operator for the same shape as
  SQL: `Sql.Raw<bool>("{Zone} ~= CIRCLE '<(0,0),1>'")`. A path has no such operator, so write what you
  need to know about it, for example `Sql.Raw<bool>("npoints({Route}) = 2")`. Two such columns compared with
  each other are not rejected and have the same `=`.
- **A property that can be null, passed to `Replace`.** The result would be null in the database. Your
  build fails (`SK2017`).
- **A property with a value converter inside an expression.** The database would compute with what is
  stored. Your model fails to build (`NotSupportedException`).

Each point on this page is a live test, on PostgreSQL 16 and 18 and on SQL Server 2022:
`LambdaOverARowLiveTests`, `ConcatenationStoreTypeLiveTests` for `jsonb`, `ltree`,
`vector`, `halfvec` and a domain over one, `OwnOperatorKeyLiveTests` for a member stated `json`,
`TransactionIdLiteralTests` for `xid`, `cid` and `oid`, and `CutValueTests`, `SqlServerCutValueTests` and `ValueGridLiveTests` for the values a column cuts or
cannot hold. `HashOrderTests` has the sets and dictionaries.
