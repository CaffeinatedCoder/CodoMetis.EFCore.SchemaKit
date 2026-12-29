# The dimensions a declaration varies in, and what varies each

This is the inventory [#714](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/714)
asks for. It was read from `main` at `d683074`, 27 December 2026. It proposes nothing.

A **dimension** is anything that can differ between two uses of the packages and that a statement, a
refusal or a finding depends on. A **pair** of them is covered when a test crosses the two. **Silent** means
that the migration applies and the database holds something else than the model says, or an index that serves no
query. **Loud** means that it is refused or fails.

## One page

| | |
|---|---|
| Dimensions | 32, and the provider, which every one of them is asked for twice |
| Open-ended and taken without a check | 10: C# type, value, store type, collation of the column, rows, server version, settings of the session, database collation and encoding, plugins and provider options, scaffolding machine |
| Pairs | 500, four of them a dimension with itself |
| Pairs that can interact | 292 |
| Covered | 220: 118 by a grid, a sweep, a table or a generator, 102 by chosen examples alone |
| Not covered, or not in a part that is named | 72, in 35 groups: 58 pairs in 23 groups can be silent, 14 in 12 are loud |
| `silent` issues since 2026-12-21 | 47. Each falls into a pair. 12 are open |

**What the numbers say.** The grids stand on what the package writes: its slots, its operations, its ways of
applying, its wiring. The bursts came from the other side, from what the package is handed and believes: a store
type, a C# type, a value. All ten open dimensions are of that side. 22 of the 47 issues have a store
type, a C# type or a value in their pair.

**Where EF Core's text is the only judge.** At least nine of the 47 had the same text in EF Core's
query (#518, #550, #664, #665, #686, #696, #700, #704, #708), so a comparison with it could not see them. Today five guards ask nothing else: the parity sweep at depth one, the spelling sweep of SQL Server with
its twin at depth two, the second provider's parity, `ModelFactsBindingTests`, and the grids of JSON members. The
last matters most: a handful of members apart, no other guard asks what a member is compared as.

### The ten uncovered groups to look at first

1. **An order over an enum type of PostgreSQL's** (common). Npgsql creates the type with its labels in alphabetical order, and the package writes `>` as the server's. A guard for everything above `Low` lets `High` go.
2. **A null in an element of an exclusion constraint compared by `=`** (common). PostgreSQL does not check a row with a null element. Nothing in the documentation says so, where a unique index has `nullsDistinct:` for it.
3. **A converter or a store type that `ConfigureConventions` gives** (common). The usual way to store enums as text, and in no test. I expect it to be right, and one line would show it.
4. **Two columns whose store types differ** (plausible). The package compares converters and not store types. `timestamptz` beside `timestamp` depends on the session that deletes the row. Refused since #731, #742 and #758.
5. **A member of a JSON document beside a value** (plausible). No rule about a literal is asked for a member, and no grid holds a member to C# over a row. What judges it is EF Core's text.
6. **A string method over a column that is no `text`** (plausible). `Length`, `Replace` and the others were swept over `text` and `varchar`. `character(n)` and `citext` have functions that answer otherwise.
7. **`ToLower()` and `ToUpper()` over letters outside ASCII, by the database's locale** (plausible). In a database in `C`, `lower()` leaves `Ä` as it is. Every live test runs in the server's default, and the page of differences does not say it.
8. **The types a plugin maps** (plausible). NodaTime's types are in no grid and nothing refuses one. #712 was the first look at them.
9. **A migration that changes how a type is mapped** (plausible). The impact grid changes columns and names, and never where a property is: `ToJson()`, TPH to TPC, a split.
10. **What a migration changes, applied as a script** (plausible). The impact grid runs commands. Production is mostly migrated by a script, which SQL Server compiles as one batch.

Number 1 looks like a defect that is there today, and not like a candidate (the end of part 5 says why). So does the `int` in `money` of group
14, which is rare. The rest are candidates. I ran none of them.

### What reading alone did not tell me

- Whether SQL Server binds a column again that the same batch renamed, for an index without a filter (group 10).
- What EF Core writes into a document for a `TimeOnly` or a `DateTime` finer than a microsecond, on which the cell of
  group 5 rests. I infer it from its JSON writer.
- What PostgreSQL 17, SQL Server 2019 and 2025 and the Azure services do otherwise than the three servers that are asked.
- How often a consumer writes any of this. The likelihoods are my judgement, each with its reason.
- Whether a guard fails without its subject. I read what each asserts and broke none.

Three branches that change the spellings and the value grid were being written while I read (#690, #696, #705 and
their siblings). They will add refusals, and rules for a value beside a column, to dimensions 10 and 16.

## Part 1: the dimensions

"Closed" means that the package knows every value and refuses any other. "Open, checked" means that any value may
come and something looks at it. "Open, unchecked" is the kind the bursts came from.

### What is declared

| # | Dimension | Its values, as the code has them | Closed or open | Read in |
|---|---|---|---|---|
| 1 | Kind of object | PostgreSQL: `PgIndex` in six methods (`BTree`, `Hash`, `Gist`, `SpGist`, `Gin`, `Brin`), `PgExclusion` in two (`Gist`, `SpGist`), `PgRowConstraint.DeleteGuard`, `PgRowConstraintFunction`. SQL Server: `SqlServerIndex.Clustered`, `.Nonclustered` | closed | `PgIndex.cs`, `PgExclusion.cs`, `PgRowConstraint.cs`, `SqlServerIndex.cs` |
| 2 | Options of the object | `unique`, `nullsDistinct`, `include`, `fillFactor`, `deduplicateItems`, `buffering`, `fastUpdate`, `pendingListLimit`, `pagesPerRange`, `autosummarize`, `concurrently`, `deferral` (three), `online`, `sortInTempDb`, `compression` (three) | closed, numbers held to the server's bounds | the same |
| 3 | Order, class and collation of a key | `Desc`, `NullsFirst`, `NullsLast`; an operator class and a collation, each with a schema | order closed; the two names open, checked for PostgreSQL's own classes and the column's type (`SK4004`, `SK4006`) and left to the server otherwise | `PgKeys.cs`, `PgIndexContributor.cs` |
| 4 | Slot | A key that is a column, a key that is an expression, a carried column, an element compared by `=`, by `&&` or by an unchecked operator, the condition of an index, of a constraint, of a guard | closed; the unchecked operator is left to the server | `PgSchema.cs`, `SqlServerSchema.cs` |
| 5 | Route of the declaration | The factory, `Map`, the record with the unchecked call, `Redeclare`, `AndWhere` with a lambda or a shared condition, `AndWhereUnchecked`; a lambda over the entity type, a base type, an interface or `object`; written in `OnModelCreating`, a configuration class or a convention | closed | `PgDeclaration.cs`, `SqlServerDeclaration.cs`, `SchemaDeclarationExtensions.cs`, `LambdaParameters.cs` |
| 6 | Name | Stated or made from table and keys; length, case, characters, a name taken elsewhere; the schema of the guard's function | open, checked (`SK1001`, `SK1002`, `SK1010`) | `NameClaims.cs`, `ISchemaDialect.cs` |

### What the lambda is

| # | Dimension | Its values, as the code has them | Closed or open | Read in |
|---|---|---|---|---|
| 7 | Construct in the lambda | Seven string methods in eight forms, `Length`, `HasValue`, `Value`, `+`, `??`, six comparisons, `&&`, `\|\|`, `!`, casts that keep every value, a null test, a step to a derived type, `Sql.Raw`, each inside the others | closed: anything else is refused | `Methods` and `Members` of `NpgsqlSpelling.cs` and `SqlServerSpelling.cs`, `LambdaTranslator.cs`, `Conversions.cs` |
| 8 | C# type | A literal without a column: 14 types on PostgreSQL, 10 on SQL Server. Joined to a text in a condition: string, char, Guid, integers. Beside a column: the types the value grid has, each with its store type | open, checked beside a column since #715: a type that is not measured with the column's store type is refused, and taken inside `Sql.Unchecked` with the meaning of EF Core's query. **Still open:** a member of a JSON document (#726, #732), and a column inside a function | `LiteralTypes`, `TextCheck`, `ModelFacts.StoredAs`, `SqlSpelling.IsMeasured` |
| 9 | What stands beside the column | A value on either side, another column, the same column, a `??`, something computed, SQL by hand, nothing | closed | `LambdaTranslator.VisitOperands` |
| 10 | Value | The least, the greatest, zero, a sign, a fraction finer than the column, NaN and the infinities, a text with a quote, a blank or a line break; a constant, captured, boxed, under a cast | **open, unchecked** but for the cases a rule names (a time of day, NaN on SQL Server, the range of an enum, a whole number beside an integer) | `ModelFacts.Held`, `SqlSpelling.ColumnLiteral` |
| 11 | SQL by hand | Any text, with columns by path in braces | open, and not judged on purpose; its quotes, comments and ends are read | `SqlComments.cs`, `RawSql.cs`, `PgCarried.cs`, `SqlServerText.cs` |

### What the column is

| # | Dimension | Its values, as the code has them | Closed or open | Read in |
|---|---|---|---|---|
| 12 | Where the column is | A plain column, a shadow property, a member of a complex property that can or cannot be null, the member a converter stores, a JSON document, a member of one, a nested one, a collection in one, a column of a derived type | closed: an owned type, an element of a collection and a complex property as a whole are refused | `PropertyPaths` in `ModelSchemaResolver.cs`, `NpgsqlSchemaDialect.JsonMember` |
| 13 | Shape of the table | One table, TPH, TPT, TPC, split, shared by two types, excluded from migrations, a view or a query (refused) | closed as far as EF Core's model goes; a partitioned, inheriting or memory-optimized table is in no model and is not noticed | `Landings.cs`, `DeclaredObjects.cs` |
| 14 | Nullability | Said by the C# type, by the model, by the table (a row that holds none of its type) | closed | `ModelFacts.CanBeNull`, `CanBeNullInTheTable` |
| 15 | Converter | None; one that keeps every value; one that stores a member; one that changes the value; one the provider puts there; one that converts nulls; set on the property or by a convention of the context | open, checked: its expression is read, and one that is not known to keep the value or the order is refused in an expression or an order; a value compared with one is converted there and back, and refused where it comes back as another (#766) | `Conversions.StoresTheValue`, `ModelFacts.CutOf`, `ModelFacts.StoresAsIs`, `StoredAlike`, `KeepsOrder` |
| 16 | Store type | Any text a model states: 63 names in `PgKeyTypes.Known`, with modifiers, aliases and arrays; a domain, an enum, a composite type, an extension's type, a plugin's | open, checked beside a value since #715: a pair the value grid has not measured is refused, a domain and a pair the column cuts among them, a name with a schema is read as the bare one, and it is taken inside `Sql.Unchecked`, where `UncheckedPairsLiveTests` holds it to EF Core's query. **Still open** beside a value: a member of a JSON document (#726, #732), a column inside a function, and SQL by hand, which nothing judges. What is known is refused as a key, an element or a carried column (`SK4006`, `SK3003`, `SK3007`) and in a filter (`SK3002`) | `PgKeyTypes.cs`, `SqlServerKeyTypes.cs`, `SqlServerFilters.cs` |
| 17 | Collation of the column | None, the database's by name, another, one that is not deterministic | **open, unchecked** in a condition or an expression; compared with a key's | `TableResolver.Collation`, `PgCollations` |
| 18 | Column option | Stored and virtual computation, `SPARSE`, a default, a generated `tsvector`, a comment, a row version, identity | closed for the first four; the rest is `Other`, which asks for a rebuild | `BaseChanges.Altered`, `SK4007`, `SK3008` |

### What happens to it

| # | Dimension | Its values, as the code has them | Closed or open | Read in |
|---|---|---|---|---|
| 19 | What the migration changes | EF Core's operations: 22 that touch nothing declared, 10 that do, read as eight `BaseChange`s, and six flags of an altered column | closed: an operation of a type nobody describes is refused. `SqlOperation` passes unread | `BaseChanges.cs`, `SchemaChange.cs`, `EffectOf` |
| 20 | Source and direction of the diff | Up, Down, what `migrations remove` asks; from nothing, from the own model, its snapshot, the snapshot of a preview, of 5.x, a migration of 5.x, a model handed to the context | closed | `SchemaOperationPlanner.cs`, `LegacyFormats.cs` |
| 21 | Way of applying | The migrator's commands, a script, an idempotent script, a bundle, `EnsureCreated()`, the create script | closed, by the dialect's `Carried` and `WhyNotOutsideTransaction` | `ISchemaDialect.cs`, `StatementStamp.cs` |
| 22 | Wiring | 21 ways to build a context, 18 things another package does to the two services, 8 sources of a model, 8 places to write a declaration | closed by `WiringCheck` | `WiringGrid.cs` |
| 23 | Neighbours in the model | Other declared objects of the model, EF Core's own, two that need each other, two that are one | open, checked (`SK1003` to `SK1006`, `SK3001`) | `DeclaredObjects.RequireSound`, `PlanOrder.cs` |
| 24 | Rows | None, one that fits, one that does not, a null, the ends of the type | **open, unchecked**: what a table holds is in no model | none |

### Where it happens

| # | Dimension | Its values, as the code has them | Closed or open | Read in |
|---|---|---|---|---|
| 25 | Server version | PostgreSQL 16 and 18, SQL Server 2022 are measured | **open, unchecked**: the package asks no version | `dotnet.yml` |
| 26 | Settings of the session | PostgreSQL: time zone, date and interval style, `standard_conforming_strings`, `search_path`, `lc_monetary` and others. SQL Server: `QUOTED_IDENTIFIER`, `ANSI_NULLS`, `DATEFORMAT`, language | **open, unchecked** for the session that applies a migration or deletes a row. The verifier puts four aside for itself | `PgCatalog.UnderItsOwnSettings`, `PgShadow.PlainLiterals` |
| 27 | Database collation and encoding | Any | **open, unchecked**; names on SQL Server excepted (`SK1002`) | `NameFold.cs` |
| 28 | Extensions | `btree_gist` is brought. The rest is the model's to declare | open, left to the server | `NpgsqlSchemaDialect.Ensure`, `SourceOf` |
| 29 | Plugins and provider options | NodaTime, NetTopologySuite, pgvector, ValueRanges; `MapEnum`, `MapRange`, `SetPostgresVersion`, the compatibility level, `UseRelationalNulls`, the legacy timestamp switch | **open, unchecked**: the mapping source is asked and believed | `ModelFacts.Mapping` |
| 30 | Upstream version | EF Core and Npgsql EF from 11.0.0 to below 12 | open, checked by two lanes that find the newest | `dotnet.yml`, `newest-release.sh` |
| 31 | Scaffolding machine | The culture, the time zone, the line ends of a checkout, the .NET runtime | **open, unchecked**. Of the culture I asked the providers offline: 43 literals in 719 cultures are one text each | none |
| 32 | The verifier's circumstances | What was altered by hand, a partition's copies, the rights of the role, a transaction that is open, `ReadOnly` | open, checked: what is not compared is `Unverifiable` | `PgCatalogProbe.cs`, `PgShadow.cs`, `PgTriggerCatalog.cs` |

**The provider** is the dimension around all of these. The kernel takes any, each package is for one, and a declaration
for another provider is refused. What is said below holds for PostgreSQL and SQL Server unless one is named. The second
provider's tests ask the contract on SQL Server and SQLite with contributors nobody ships, and are no evidence about
the packages.

## Part 2: the guards that are a grid, a sweep, a table or a generator

The column that matters is **Held fixed**. A cell count is what the grid hands out, counted from the built assemblies
or taken from its own output; one that is CLAUDE.md's says so. The tests of the test projects that are single examples
are named in part 3 where a pair rests on them.

### A value, a store type, an operand

| Guard | Varies | Held fixed | Cells | Runs | Judged by |
|---|---|---|---|---|---|
| `ValueGrid` on PostgreSQL (VG)<br>`Tests/Harness/ValueGrid.cs`, `PostgreSQL.Tests/Harness/PgValueGrid.cs`, `ValueGridTests`, `Integration/ValueGridLiveTests` | 102 columns: each store type of `TakenGrid` under each C# type Npgsql maps to it without a converter. 2 to 14 values of each. Places: `==`, `!=`, `<`, `>` with a value; the same through a value object's member; `??` with a value; `+` in 11 to 14 arrangements with a text, a literal and a number. Under an index, an exclusion constraint and a guard | The column is plain, `HasColumnType` alone, once nullable and once required. No JSON member, no derived type, no shadow property, no converter but the value object's own. **No second column in a comparison, no method, no `<=`, `>=`, value first or negation, nothing boxed.** Facets: `(10,2)`, `(50)`, `(5)`, `(0)`, `(20,0)`, `(4)`. The server's default database, UTC, invariant culture, extensions in `public`. Created from nothing by one statement, through the unchecked route | 6,468 conditions under three kinds, 2,873 keys | Text offline, the rest on 16 and 18 | C# over the rows as they are read back. A key over a concatenation: the values of EF Core's query, and `EXPLAIN`. Not right today: 598 silent and 1,453 rejected on 16 (600 on 18), each with its issue or the page |
| `ValueGrid` on SQL Server (VG)<br>`SqlServer.Tests/Harness/SqlServerValueGrid.cs`, `ValueGridTests`, `Integration/ValueGridLiveTests` | 45 columns, the same places | The same. One kind, a nonclustered index on `Id`. No key is asked (`KeysOf` is empty). Every concatenation is refused as a filter. One collation, the server's | 3,800 conditions | Text offline, the rest on 2022 | C# over the rows. Not right today: 473 silent, 68 rejected |
| `ConvertedPropertyTests` (CP)<br>`Tests/Translation/ConvertedPropertyTests.cs` | 32 properties, 29 of them converted, beside 69 values: under `object` and `IComparable`, widened, by an operator of the value object's own | Default store types. One property and one value. SQL Server is not asked | 2,270 taken, 1,272 refused for the converter | SQLite offline, PostgreSQL | C# over 5 rows |
| `OwnEqualityTests` (OE)<br>`Tests/Translation/OwnEqualityTests.cs` | Value objects with operators of their own, a text that says the stored value, a float behind a converter | Chosen shapes, equality alone | Chosen, on three providers | Offline | The bound text, and the refusal |
| `KindsFamily` (KF)<br>`Tests/TranslatorParity/KindsFamily.cs`, `Translation/KindsTests` | 23 properties and expressions under 8 casts and through a nullable, beside each other and 34 values, compared, in a `??`, joined and handed to a method | Default store types; one `char` stored as its number. No `byte[]`, address, array, range or JSON | 5,361 taken, 1,658 of them under `object` | SQLite offline, PostgreSQL | C# over 6 rows, by value under `object` |
| `ExactWideningLiveTests`<br>`Tests/Integration/ExactWideningLiveTests.cs` | The ten pairs of `ExactWidenings` in every shape of a `??` | Default store types, `==` and `<` | Over 200 conditions | PostgreSQL | C# over rows |
| `ConcatenationGridLiveTests` (CG), `JoinedConditionGridLiveTests` (JC)<br>`Tests/Integration/` | Columns of nine and seven store types under `string`, joined two and three in a row, with members of a document, numbers and literals | Concatenation alone, two rows, one table | Some 33,000 and 30,000, by CLAUDE.md | 16 and 18 | C#'s text; the refusal exactly where the server joins otherwise |
| `TakenGrid` on PostgreSQL (TG)<br>`PostgreSQL.Tests/Harness/TakenGrid.cs`, `TakenGridTests`, `Integration/TakenGridLiveTests` | 77 store types, plain, stored or virtual, under 19 kinds of object | Nullable. No collation but `C`, no operator class, no option of an index, conditions `IS NULL` and `= itself`. An empty table | 4,389 | The server's word is in two files; the package offline | The server takes the statement or its error |
| `TakenGrid` on SQL Server (TG)<br>`SqlServer.Tests/Harness/TakenGrid.cs` | 35 store types, five column options, nine kinds, five options of the index | No collation, one value for each type, an empty table | 7,875 | The same, 2022 | The same |

### What a lambda becomes

| Guard | Varies | Held fixed | Cells | Runs | Judged by |
|---|---|---|---|---|---|
| The parity sweep (P1)<br>`Tests/TranslatorParity/ParityCatalogue.cs`, `ParityModel.cs`, `TranslatorParitySweepTests`, `Integration/TranslatorParityLiveTests` | Every construct of the tables over every operand: 37 columns, 13 members of a document, a converted member, a member of a struct that can be null | Default store types but for `varchar(50)`, a text that is no Unicode and `numeric(18,4)`, one construct at a time, one sample for each type. Members of a document without the flags | 7,007 rows that compile, of which 2,286 are refused | Offline; the live twin on PostgreSQL | **EF Core's text alone.** The live twin asks whether the package's text and EF Core's select the same of five rows, so a mistake both make is not seen |
| The sweep at depth two (P2)<br>`Tests/TranslatorParity/DepthTwoCatalogue.cs`, `TranslatorDepthTwoTests`, `Integration/TranslatorDepthTwoLiveTests` | Every construct in every operand slot of every construct, null tests in every place of a list | Store types: the default ones, `varchar(50)`, `numeric(18,4)`, cents. Of a document two flags. Samples of small numbers and short ASCII texts | 19,231 rows, 3,707 refused | Text offline; rows and planner on 16 and 18 | EF Core's text, then the planner, and C# over 100 rows |
| Its twin on SQL Server<br>`SqlServer.Tests/Harness/DepthTwoSweep.cs`, `SqlServerDepthTwoTests`, `Integration/SqlServerDepthTwoLiveTests` | The same catalogue | The same | The same rows | Offline, 2022 | **EF Core's text**, and whether its query is answered from the index. C# over rows is not asked |
| `SpellingSweep`<br>`SqlServer.Tests/Harness/SpellingSweep.cs`, `SqlServerSpellingParityTests` | The tables of SQL Server's spelling over a required and a nullable column | `nvarchar(max)` and four others | 225 | Offline, 2022 | **EF Core's text, and the rows of EF Core's query** |
| The second provider's parity<br>`SecondProvider.Tests/SpellingParityTests.cs`, `JsonMemberParityTests.cs` | A handful of constructs and the kinds of a member, on SQL Server and SQLite | Chosen | A handful for each | Offline | **EF Core's text alone** |
| `ModelFactsBindingTests` (MB)<br>`PostgreSQL.Tests/ModelFactsBindingTests.cs` | Enums, converters, nullability that the model says otherwise | Chosen, one constraint each | 22 conditions, and tables beside them | Offline, a few on a server | **EF Core's text alone** for most |
| `RandomConditionTests` (RC)<br>`Tests/Translation/RandomConditionTests.cs` | Conditions up to four levels deep | Eight columns: `int`, `string`, `bool`. No method, no store type, PostgreSQL's spelling on SQLite. A fixed seed | 4,000 conditions over 864 rows | SQLite, offline | C# over rows |
| `LambdaOverARowLiveTests` over `LedgerLines` (LR)<br>`PostgreSQL.Tests/Harness/LedgerLines.cs`, and one in each package's `Integration/` | Lambdas and rows that tell two readings apart; records of the page | Chosen | 31 taken on both, 22 refused, and the records of the page | 16 and 18, 2022 in three collations | C# over rows |
| JSON members (JT, JP)<br>`PostgreSQL.Tests/PgJsonMemberTypeGridTests.cs`, `PgJsonMemberStatedTypeTests.cs`, `PgJsonMemberTests.cs`, `Integration/PgJsonMemberLiveTests.cs` | 52 members by 36 stated types, 25 pairs, 26 kinds of member | A key that is the member, in a B-tree. Two conditions | 1,872, 25 and 26 | Offline; the planner and the casts on a server | **EF Core's text** and the model's own snapshot. No row says what a member is compared as |
| The analyzer (AG)<br>`Tests/Analyzers/AnalyzerGridTests.cs`, `AnalyzerGrid.cs`, `DeclarationLambdaAnalyzerTests.cs` | Values, types, casts and the two families above under six markers, with and without overflow checks | What only the model knows | 65,539 rows | Offline | The shipped factory refuses the row |
| `SqlCommentsTests` (SC)<br>`Tests/Declarations/SqlCommentsTests.cs` | Up to three pieces of SQL in a row, and random longer ones, for three databases | No server | All of up to three, and 20,000 | Offline | What each piece is known to be |

### What reaches the database

| Guard | Varies | Held fixed | Cells | Runs | Judged by |
|---|---|---|---|---|---|
| `HostileTextTests` (HT)<br>`Tests/Harness/HostileGrid.cs`, `HostileText.cs`, `HostileSlots.cs` and `Integration/HostileTextTests` in both packages | 44 texts in 76 slots on PostgreSQL and 18 on SQL Server: every parameter that takes a lambda, a value, a name (SQL Server), 5.x's snapshots and operations. Seven ways of applying | One table with columns of four types. The migration creates everything, and takes it away and back. No row | 3,344 and 792 | 16 and 18, 2022 | The control's catalog on every way, and the verifier |
| `ImpactGrid` on PostgreSQL (IG)<br>`PostgreSQL.Tests/Harness/ImpactGrid.cs`, `ImpactGridTests`, `Integration/ImpactGridLiveTests` | 45 objects; 37 changes, alone and two at once, there and back | One entity type, one declared object (and the function), seven columns: `text`, `integer`, a range, an array, a document. No operator class, deferral, `nullsDistinct` or storage parameter. An empty table. Commands alone | 22,684, 18,024 of them on a pull request | 16 and 18; two changes against each by itself offline | The catalog and the refused rows of a new database, and the verifier |
| `ImpactGrid` on SQL Server (IG)<br>`SqlServer.Tests/Harness/ImpactGrid.cs` | 20 objects, 31 changes, with a temporal table and the primary key's | Three columns, one object, no option of an index, an empty table, commands alone | 10,898, 7,774 on a pull request | 2022 | The same without a verifier |
| `WiringGrid` (WG)<br>`Tests/Harness/WiringGrid.cs`, `Wiring/WiringGridTests` | 21 ways by 18 displacements by 8 sources of a model by 8 places, as far as they fit | One entity type and one index. No server | 5,517 on Npgsql, 5,517 on SQL Server, 3,810 on SQLite | Offline | The object in the diff and the script, or the refusal `Expected` names |
| `DeclaredPairsLiveTests` (DP)<br>`PostgreSQL.Tests/Harness/DeclaredPairs.cs` | 85 indexes, 19 constraints, 16 guards, each asked for each | Two tables, default settings | 7,842 | 16 and 18 | The server's text, the verifier and the planner agree |
| `CatalogColumnsLiveTests` (CC)<br>`PostgreSQL.Tests/Harness/CatalogColumns.cs` | Every column of five catalogs, with a change by hand; three lists for a partition's copies | One table for each | Every column the server has | 16 and 18 | The server's list, and the finding |
| `PgSettingsLiveTests`<br>`PostgreSQL.Tests/Integration/PgSettingsLiveTests.cs` | 35 settings of the session that verifies | Created under none of them | 22 objects under 35, twice | 16 and 18 | The verifier is clean |
| Impact and effects, by example<br>`SqlServer.Tests/Integration/SqlServerImpactLiveTests.cs`, `Tests/Migrations/SchemaImpactTests.cs`, `NpgsqlOperationEffectTests`, `SqlServerOperationEffectTests` | Each row of the impact tables, each operation type of the providers | Chosen | One for each | Offline and on servers | The server, and the provider's generator |
| Order and neighbours<br>`Tests/Migrations/DependencyOrderTests.cs`, `StaleDependentTests.cs`, `RenameInPlaceTests.cs`, `OrderedPlanTests.cs` | What needs what, who drops first | The sample contract's objects | Chosen | Offline, three providers | The order of the operations |
| The smoke tests (SM)<br>`test/ConsumerSmokeTest/` | Every path of `dotnet ef` and the runtime, a compiled model, a project from 5.x | One model for each provider | Each path the script has | 16, 18, 2022, and the newest upstream | The catalog and a refused row |

### What is stored and read again

| Guard | Varies | Held fixed | Cells | Runs | Judged by |
|---|---|---|---|---|---|
| `GoldenCorpusTests` (GC)<br>`GoldenCorpus/epoch-1.txt` of both packages | The create statement of every declaration of 16 and 20 models | Chosen models | 184 and 140 lines | Offline | The checked-in text, from the model and its snapshot |
| `PreviewCorpusTests` (PC)<br>`test/Fixtures/Previews`, `PreviewCorpusTests` of both packages | Six published previews for PostgreSQL, two for SQL Server | One model | Eight snapshots | Offline | No operation, or the drop and this version's create |
| `RefusalTableTests` (RT), `WaysOutTests`, `FindingWordsTests`<br>`Tests/Harness/Refusals.cs`, `WaysOut.cs`, `FindingWords.cs`, and the rows in all three projects | Every message of three strings classes, each way out it names | One shape for each message | A row or a reason for each | Offline, some on servers | The model it leads to is a migration, Up, Down and as `migrations remove` asks |
| Coming from 5.x (LD)<br>`PostgreSQL.Tests/Legacy/`, `SqlServer.Tests/Legacy/`, `Tests/Harness/LegacyDropGrid.cs` | What the published 5.6.0 scaffolded, each annotation left out in turn; 112 hierarchies for the names of copies | The fixtures' models | Each annotation of each folder | Offline and on servers | 5.x's own script, the catalog |
| `HeldOperationsTests`, `MigrationCodeTests`<br>`Tests/Migrations/` | Every property of an operation that holds one; every UTF-16 code unit in a statement | One statement | 65,536 on three providers | Offline | EF Core's types, and its generated code compiled |

### Names and declarations

| Guard | Varies | Held fixed | Cells | Runs | Judged by |
|---|---|---|---|---|---|
| Names (NC, NX, NT)<br>`PostgreSQL.Tests/NameClaimTests.cs`, `NameTooLongTests.cs`, `Integration/NameClaimLiveTests.cs`, `SqlServer.Tests/Integration/SqlServerNameComparisonLiveTests.cs`, `SqlServerDialectLiveTests.cs` | Every kind of object under a name another holds; pairs of names under five collations; every place a name is written | Chosen names | 127 on SQL Server, 78 pairs, a row for each on PostgreSQL | Offline and on servers | The server refuses or takes the second |
| Types of a key and operator classes<br>`PostgreSQL.Tests/Integration/PgIndexLiveTests.cs`, `SqlServer.Tests/Harness/SqlServerKeyTypeRows.cs` | Every known class under every known type | No parameters of a class | The whole table | 16 and 18, 2022 | The server |
| The typed surface (TY)<br>`PostgreSQL.Tests/TypedDeclarationTests.cs`, `…ProbeTests`, `test/SchemaKit.ApiProbes/` | What must not compile, beside what must; each route's stored form | One entity type | One for each | Offline | The compiler; key and value |

File names are shortened: `Tests/` is `test/CodoMetis.EFCore.SchemaKit.Tests/`, `PostgreSQL.Tests/` is
`test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/`, and so on.

### Holes inside what a grid covers

A covered pair is covered for the values its grid has. These are missing from grids that would take them as a line:

- `ValueGrid`: `<=`, `>=`, a negated comparison, the value on the left, a boxed value, a second column. A facet other than
  the ones named above: `HasPrecision(3)` on a `DateTime` is common. A `List<T>` where the column is an array.
- `ImpactGrid`: an operator class, a deferral, `nullsDistinct: false`, a storage parameter, an option of a SQL Server index.
- `HostileTextTests` on PostgreSQL: the text as the name of an object. `LineBreakLiveTests` has names with a line break, SQL
  Server's grid has all 44.
- `TakenGrid` on SQL Server: `json` and `vector`, which 2022 does not have.
- `RandomConditionTests`: a method, a store type, a converter.

## Part 3: the pairs

### The pairs that are covered, and those that cannot interact

For each dimension, its pairs with the ones behind it. Together the rows hold every pair once. The abbreviations are in
part 2; those of tests that are no grid are written out.

| # | Covered by a grid | Covered by chosen examples | Not covered: group | Cannot interact |
|---|---|---|---|---|
| **1** Kind of object | **2** DP TG; **4, 5, 11, 21** HT; **8** VG TG; **10** VG; **16** TG VG; **18** TG; **19** IG; **20** PC RT GC; **24** IG VG; **32** DP CC | **3** PgIndexLiveTests; **6** NT NC; **13** PgDeleteGuardLiveTests, PgExclusionLiveTests, PgIndexLiveTests; **14** LR PgDeleteGuardLiveTests; **15** OverARowTests, VG (member); **17** PgCatalogStateLiveTests; **23** DependencyOrderTests, StaleDependentTests, HT; **28** TG, ExtensionSuppressionLiveTests; **30** SM | **7** (group 20); **9, 26** (group 4); **12** (group 5); **25** (group 26); **27** (group 7); **29** (group 8) | 22 (w); 31 (s) |
| **2** Options of the object | **2** DP; **8, 16, 18** TG; **11** HT; **20** PC DP GC; **21** HT OutsideTransactionTests; **32** DP CC PgStorageParameterTests | **3** DP; **5** TY; **6** NameClaimTests; **14** PgIndexLiveTests (nullsDistinct); **23** SqlServerIndexLiveTests (clustered first); **24** PgIndexLiveTests (concurrent unique); **25** PgIndexLiveTests (bounds on 16 and 18) | **13** (group 34); **19** (group 11) | 4, 7, 9, 10, 12, 15, 17, 26, 27, 28, 29, 30, 31 (o); 22 (w) |
| **3** Order, class and collation of a key | **11** HT; **15** TG; **16** TG PgIndexLiveTests (class table); **17** PgIndexCollationTests, PgCatalogStateLiveTests; **20** PC DP; **32** DP CC PgQualifiedNameLiveTests | **5** TY; **6** NameClaimTests; **7, 14, 24** DP; **8** PgIndexProbeTests; **12** PgJsonMemberTests; **25** PgIndexLiveTests on both majors; **26, 28** PgQualifiedNameLiveTests; **27** PgIndexCollationTests | **19** (group 32); **29** (group 21) | 4, 9, 10, 13, 18, 21, 23, 30, 31 (o); 22 (w) |
| **4** Slot | **5** HT TY; **7** P2 VG; **8** VG TG; **10** VG; **11, 21** HT; **16, 25** TG VG; **18** TG; **19** IG; **20** PC GC; **24** IG VG; **32** DP | **6** NT; **13** DeleteGuardModels, TPC and split models; **15** OverARowTests; **17** PgIndexCollationTests; **23** DeclaredTwiceTests, HT; **28** TG; **30** SM | **9, 26** (group 4); **12** (group 5); **14** (group 2); **27** (group 7); **29** (group 8) | 22 (w); 31 (s) |
| **5** Route of the declaration | **11** HT; **20** TY HT; **22** WG | **7** LambdaParameterTests, AG; **8** TypedDeclarationTests; **10** UnboundDeclarationTests; **12** TypedDeclarationTests, LambdaParameterTests; **13** LegacyConventionHandoverTests; **23** DeclaredTwiceTests | **15** (group 3) | 6, 9, 14, 16, 17, 18, 19, 21, 24, 25, 26, 27, 28, 29, 30, 31, 32 (o) |
| **6** Name | **13** LegacyCopyNamesTests; **19** IG RenameInPlaceTests; **20** LD LegacyCopyNamesTests; **23** NC; **27** NX | **7, 11** SchemaResolverTests; **12** PgJsonMemberTests; **21** HT (SQL Server), LineBreakLiveTests; **25** NT; **26, 32** PgCatalogProbeLiveTests; **31** NameComparisonTests | – | 8, 9, 10, 14, 15, 16, 17, 18, 22, 24, 28, 29, 30 (n) |
| **7** Construct in the lambda | **7** P2; **8** P1 KF AG; **9** P2 P1 RC; **10** P2 HT; **14, 24** P2 RC; **19** IG; **20** GC; **25** P2 on 16 and 18; **30** CI | **11** SqlRawTests, HT; **13** NormalizingTests; **32** PgShadowLiveTests | **12** (group 5); **15** (group 12); **16** (group 6); **17** (group 18); **27** (group 7); **29** (group 1) | 18, 28 (v); 21, 23, 26, 31 (s); 22 (w) |
| **8** C# type | **9** KF P1 CG; **14** P1 VG; **15** CP; **16, 24, 25** VG; **30** CI | **11** AG (by hand); **17** PgIndexProbeTests; **20** MB; **32** PgSettingsLiveTests | **10** (group 13); **12** (group 5); **29** (group 8) | 13, 18, 19, 26, 27, 28 (v); 21, 23, 31 (s); 22 (w) |
| **9** What stands beside the column | **12** P1; **14** P2 RC; **19** IG; **24** RC P2; **25** P2 VG | **11** SqlRawTests; **15** MB LR; **30** CI; **32** DP | **16, 26** (group 4); **17** (group 18); **29** (group 8) | 10 (o); 13, 18, 28 (v); 20, 21, 23, 27, 31 (s); 22 (w) |
| **10** Value | **14** P2; **15** CP VG OE; **16, 24, 25** VG; **19** IG AlteredColumnModels; **20** PC, IntervalLiteralTests; **21** HT MigrationCodeTests; **30** CI; **32** DP PgSettingsLiveTests | **17** LR | **12** (group 5); **26** (group 17); **27** (group 19); **29** (group 8) | 11 (o); 13, 18, 28 (v); 22 (w); 23, 31 (s) |
| **11** SQL by hand | **12** SC HT; **19** IG; **20** HT PC; **21, 23** HT | **13** RT; **14, 15** SqlRawTests; **25** HT on 16 and 18; **32** PgShadowLiveTests | **31** (group 28) | 16, 17, 18, 24, 26, 27, 28, 29, 30 (o); 22 (w) |
| **12** Where the column is | **14** P1, DocumentNullTestTests; **20** JT JP | **13** PgJsonMemberTests, DerivedTypePathTests; **17, 23** SchemaResolverTests; **21** LineBreakLiveTests; **30** CI; **32** PgDeleteGuardLiveTests | **15, 16, 24, 26** (group 5); **19** (group 9); **25** (group 30); **29** (group 8) | 18, 28 (v); 22 (w); 27, 31 (s) |
| **13** Shape of the table | **20** LD RT | **23** NC; **24** PgExclusionLiveTests, PgIndexLiveTests (TPC); **32** PgCatalogStateLiveTests (partitions) | **14, 16** (group 16); **19** (group 9) | 15, 17, 18, 25, 26, 27, 28, 29, 30 (v); 21, 31 (o); 22 (w) |
| **14** Nullability | **16** VG; **19** IG; **24** VG P2 RC | **18** TG; **20** MB | **15** (group 23); **29** (group 21) | 17, 21, 23, 25, 26, 27, 28, 30, 31, 32 (o); 22 (w) |
| **15** Converter | **20** JT MB; **24** CP | **30** CI | **16, 29** (group 14); **19** (group 9) | 17, 18, 25, 26, 27, 28, 32 (v); 21, 23, 31 (o); 22 (w) |
| **16** Store type | **18** TG; **20** JT GC; **24** VG; **25** TG VG; **30** CI | **17** IG (citext); **28** TG JC; **32** PgShadowLiveTests | **19** (group 29); **26** (group 4); **27** (group 19); **29** (group 8) | 21, 23, 31 (o); 22 (w) |
| **17** Collation of the column | **19** IG; **32** PgCatalogStateLiveTests | **20** PgIndexCollationTests; **24** LR; **27** LR (SQL Server) | **25** (group 18) | 18, 21, 23, 26, 28, 29, 30, 31 (o); 22 (w) |
| **18** Column option | **19** IG; **25** TG | **20** NpgsqlOperationEffectTests; **23** SqlServerColumnRuleTests; **32** PgShadowLiveTests | **24** (group 22) | 21, 26, 27, 28, 29, 30, 31 (o); 22 (w) |
| **19** What the migration changes | **19, 25, 32** IG; **20** IG HeldOperationsTests LD; **30** CI | **28** PgExclusionLiveTests | **21** (group 10); **23** (group 24); **24** (group 25); **29** (group 27) | 22 (w); 26, 27, 31 (s) |
| **20** Source and direction of the diff | **21** HT; **22** WG | **23** LegacyOperationRewriterTests, SchemaOperationPlannerTests; **30** PC SM | **31** (group 28) | 24, 25, 26, 27, 28, 29 (v); 32 (o) |
| **21** Way of applying | **22** WG SM; **23, 25, 32** HT | **26** SQL Server smoke test (sqlcmd); **30** SM; **31** SqlServerLineBreakLiveTests | – | 24, 27, 28, 29 (o) |
| **22** Wiring | **30** CI | **29** ValueRanges and Pgvector tests; **32** SM | – | 23, 24, 25, 26, 27, 28, 31 (v) |
| **23** Neighbours in the model | **23** NC | **28** ExtensionSuppressionTests; **32** SchemaVerifierTests | – | 24, 25, 26, 27, 29, 30, 31 (v) |
| **24** Rows | **25** VG IG | – | **26** (group 4); **27** (group 7); **29** (group 8) | 28, 30, 31, 32 (v) |
| **25** Server version | **32** CC | **28** TG | **27** (group 7); **29** (group 33); **30** (group 31) | 26, 31 (v) |
| **26** Settings of the session | **32** PgSettingsLiveTests | **28** PgQualifiedNameLiveTests | **29** (group 15) | 27, 30, 31 (v) |
| **27** Database collation and encoding | – | – | **32** (group 35) | 28, 29, 30, 31 (v) |
| **28** Extensions | – | **29** PgQualifiedNameLiveTests, Pgvector tests; **32** PgCatalogProbeLiveTests | – | 30, 31 (v) |
| **29** Plugins and provider options | – | **32** ValueRanges and Pgvector live tests | **30** (group 31); **31** (group 15) | – |
| **30** Upstream version | – | **32** SM | – | 31 (v) |
| **31** Scaffolding machine | – | – | – | 32 (v) |

Why two cannot interact:

- **(w)** wiring decides whether SchemaKit's differ is asked at all, before any of it is read.
- **(o)** the one is written by the package's own word or number and reads nothing of the other.
- **(v)** they meet only through a third dimension that has its own pair with each.
- **(s)** the one is settled when the migration is scaffolded, the other is only there on the server, or the other way round, and nothing written depends on it.
- **(n)** a name is delimited text, and is not read for what it names.

Pairs with 25 that are marked as covered are covered for PostgreSQL 16 and 18 and SQL Server 2022, and for no other
server: that is group 26.

The other abbreviations: **VG** `ValueGrid`, **TG** `TakenGrid`, **IG** `ImpactGrid`, **WG** `WiringGrid`, **HT** `HostileTextTests`, **P1** the parity sweep, **P2** the sweep at depth two, **RC** `RandomConditionTests`, **KF** `KindsFamily`, **CP** `ConvertedPropertyTests`, **OE** `OwnEqualityTests`, **MB** `ModelFactsBindingTests`, **LR** `LambdaOverARowLiveTests` over `LedgerLines`, **CG** `ConcatenationGridLiveTests`, **JC** `JoinedConditionGridLiveTests`, **JT** `PgJsonMemberTypeGridTests` and `PgJsonMemberStatedTypeTests`, **JP** `PgJsonMemberTests` and `JsonMemberParityTests`, **AG** `AnalyzerGridTests`, **DP** `DeclaredPairsLiveTests`, **CC** `CatalogColumnsLiveTests`, **PC** `PreviewCorpusTests`, **RT** `RefusalTableTests`, **GC** `GoldenCorpusTests`, **LD** `LegacyDropGridTests`, **NC** `NameClaimTests` and `NameClaimLiveTests`, **NX** `NameComparisonTests` and `SqlServerNameComparisonLiveTests`, **NT** `NameTooLongTests`, **SC** `SqlCommentsTests`, **TY** `TypedDeclarationTests` and the compile probes, **SM** the consumer smoke tests, **CI** the offline tests on the newest upstream versions.

### The pairs that are not covered

Silent first, then by how likely a consumer writes it. Each group is one question; the pairs it answers are in brackets, by the
numbers of part 1. "Cell" is the declaration to try first and "Row" what would tell. None was run:
what a server does there is what its documentation says, unless a test is named.

#### Can be silent

**1. An order over an enum type of PostgreSQL's** (7×29). Silent, common.
`MapEnum` gives the property a mapping without a converter, so `ModelFacts.KeepsOrder` (`TranslationFacts.cs`) answers yes and `<` is written. Npgsql EF 11.0.0 creates the type with its labels in alphabetical order (asked of `GenerateCreateScript()` offline), and PostgreSQL orders an enum by the order of its labels. The value grid has an enum type only as a `string` (`mood`), where C# has no `<`. A priority or a severity compared by order is what an enum with an order is for. **This one looks like a defect and not a candidate**, see the end of part 5.
- Cell: `enum Priority { Low, Medium, High }`, `o.MapEnum<Priority>("priority")`, `pg.DeleteGuard("rc_urgent", when: x => x.Priority > Priority.Low)`
- Row: A row with `High`. C# guards it. The type is `('high', 'low', 'medium')`, so `'high' > 'low'` is false and the delete goes through.

**2. A null in an element of an exclusion constraint compared by `=`** (4×14). Silent, common.
PostgreSQL does not check a row one of whose elements is null. `pg.Equal(x => x.RoomId)` over an `int?` reads as "the same room", and to C# two nulls are the same. A unique index has `nullsDistinct:` and says it; the documentation comment of `Equal`, the README and `docs/` say nothing of it for a constraint. The impact grid has such a constraint (`ex.elem(n)`) and its rows have no null. An optional foreign key beside a period is an ordinary model.
- Cell: `pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.Period))` with `int? RoomId`
- Row: Two rows with `RoomId` null and overlapping periods. Both are taken.

**3. A converter or a store type that `ConfigureConventions` gives** (5×15). Silent, common.
No test uses `Properties<T>().HaveConversion()`, `HaveColumnType()` or `DefaultTypeMapping<T>()`: every converter in the grids is set on the property. `ModelFacts` asks the property's mapping and then the mapping source, so by reading it is one route, and I expect it to be right. If it is not, a value is written as C# has it beside a column that stores something else. It is the usual way to store every enum as text.
- Cell: `configurationBuilder.Properties<Status>().HaveConversion<string>()`, `pg.BTree(x => x.Id, where: x => x.Status == Status.Closed)`
- Row: The text of the condition: `"Status" = 'Closed'`, and `= 1` if the converter was not seen.

**4. Two columns whose store types differ** (1×9, 1×26, 4×9, 4×26, 9×16, 9×26, 16×26, 24×26). Silent, plausible.
`StoredAlike` compares converters and no store types, and every grid compares a column with a value or with a column of the same store type (parity at depth one and two; `ValueGrid` has no second column in a comparison). `timestamptz` beside `timestamp` is compared in the session's time zone: an index refuses it (42P17), a row guard takes it. `citext` beside `text` passes over case, `character(n)` beside `text` over blanks. A `??` over the two has the same question. A model with one instant and one local time is ordinary, comparing them less so.
- Cell: `Due` as `timestamp with time zone`, `Closed` as `timestamp without time zone`, `pg.DeleteGuard("rc_late", when: x => x.Due > x.Closed)`
- Row: `Due` 12:00Z, `Closed` 11:30, deleted by a session in `America/New_York`. C# compares 12:00 with 11:30 and guards it; the server compares with 16:30Z and deletes it.
- Since #731, #742 and #758 (2026-12-27) the moments are held by grids: `ComparedMomentsTests` asks every two columns of nine, a `??` of two and of three beside another column, and every two under
  `object`, and under `ValueType` and three interfaces, which are refused for the cast (#763), and chosen ones of each on a server in three time zones. A `timestamptz` beside a `timestamp` or a `date` is refused. A domain over one of them by itself is
  a point of the page. **Still open:** two texts, `citext` or `character(n)` beside `text`, which are taken and answer as EF Core's query does (#729).

**5. A member of a JSON document beside a value** (1×12, 4×12, 7×12, 8×12, 10×12, 12×15, 12×16, 12×24, 12×26). Silent, plausible.
`ColumnLiteral`, and with it every rule made since #665, is not asked for a member (`OfTheMapping` in `LambdaTranslator.cs`), and `ValueGrid` has no member of a document. What judges members is EF Core's text (`PgJsonMemberTypeGridTests`, `PgJsonMemberStatedTypeTests`, parity), the planner, and rows for a handful of members (`Rank`, `Active`, the flags). So no store type of a member is held to C# over a row, nor its literal at the ends of its type, nor a member that is JSON null or missing. JSON documents are common, a condition on one is plausible.
- Cell: `x.Doc.At` a `TimeOnly`, `pg.DeleteGuard("rc_at", when: x => x.Doc.At == new TimeOnly(2, 3, 4).Add(TimeSpan.FromTicks(1234567)))`
- Row: The row with that value. The document should hold `02:03:04.1234567`, which a cast to `time` rounds to `.123457`; the literal is `TIME '02:03:04.123456'`. C# guards the row, the server does not. (What the document holds is inferred from EF Core's JSON writer.)

**6. A string method over a column that is no `text`** (7×16). Silent, plausible.
`Length`, `Replace`, `Substring`, `Trim` and the two cases are swept over `text`, `varchar(50)` and `nvarchar` alone. `length()` of a `character(n)` leaves the blanks out that EF Core reads back, and `citext` brings a `replace()` of its own that passes over case. EF Core's query has the same text, so parity says nothing. Fixed-length codes and `citext` are both used for keys.
- Cell: `Code` as `character(5)`, `pg.DeleteGuard("rc_code", when: x => x.Code.Length == 5)`
- Row: A row saved with `abc`. EF Core reads `abc` and two blanks, so C# says 5 and guards it. The server says 3.

**7. `ToLower()` and `ToUpper()` over letters outside ASCII, by the database's locale** (1×27, 4×27, 7×27, 24×27, 25×27). Silent, plausible.
`lower()` goes by the column's collation or the database's `LC_CTYPE`: in a database in `C` it leaves `Ä` as it is. Every live test takes the server's default database. `docs/where-the-database-answers-otherwise.md` has no point for it, and the comment of `TranslatorDepthTwoLiveTests` says that a letter outside ASCII is a record of `LambdaOverARowLiveTests`, where there is none. How the server was set up decides it, which a project rarely looks at, and PostgreSQL 17 brings a third provider of locales.
- Cell: `pg.DeleteGuard("rc_name", when: x => x.Name.ToLower() == "ärzte")` in a database created with `LC_CTYPE 'C'`
- Row: The row `ÄRZTE`. C# guards it, the server does not.

**8. The types a plugin maps** (1×29, 4×29, 8×29, 9×29, 10×29, 12×29, 16×29, 24×29). Silent, plausible.
`HoldToMappings` holds the value grid to the mapping source of a context without a plugin, so NodaTime's, NetTopologySuite's and pgvector's types are in no grid and nothing refuses one. #712 is the first find here. NodaTime is widely used with Npgsql. A comparison is written as `=`, whatever `=` means for the type.
- Cell: `UseNodaTime()`, `Term` a `Period` in an `interval`, `pg.DeleteGuard("rc_term", when: x => x.Term == Period.FromDays(1))`
- Row: The row with `Period.FromHours(24)`. The two are different periods to NodaTime, and one interval to PostgreSQL.

**9. A migration that changes how a type is mapped** (12×19, 13×19, 15×19). Silent, plausible.
The impact grid changes columns and a table's name. It never moves a property: a complex property that gets `ToJson()`, a hierarchy that goes from TPH to TPC, a table that is split or put together, a converter that is changed while its column stays. The planner's rules are general, and I expect a rebuild. What a grid would show is an object that is lost with the old column and not created on the new one.
- Cell: `ux_city`, `pg.Unique(x => x.Address.City)`, over a complex property spread over columns, then the same with `ToJson()`; there and back
- Row: The catalog after the migration against `EnsureCreated()`: the unique index over `("Address" ->> 'City')` is there once.

**10. What a migration changes, applied as a script** (19×21). Silent, plausible.
The impact grid applies commands alone, and `HostileTextTests` applies every way but changes nothing about a table. SQL Server gets a migration as one batch and binds what exists when it compiles it, which is why a filter is written inside `EXEC`; an index without a filter is written plainly, held by one renamed column. A production database is mostly migrated by a script. Whether the server binds a swapped name again before the statement runs I cannot say by reading.
- Cell: SQL Server, `ss.Nonclustered(x => x.A)`, columns `a` and `b` swapped in one migration (`a<->b` of the grid), through the idempotent script
- Row: `sys.index_columns`: the index is on the column that is `b` now.

**11. An option of an object, over a change after which the server rebuilds the object by itself** (2×19). Silent, plausible.
A type change under a key is `Unaffected`: PostgreSQL makes the index again from its own definition. The grid's objects have no deferral, no `nullsDistinct: false`, no fill factor and no storage parameter, so nothing asks whether they come through. By PostgreSQL's design they do.
- Cell: `pg.Exclusion(pg.Equal(x => x.A).Overlaps(x => x.R), deferral: Deferral.InitiallyDeferred)`, column `a` from `text` to `character varying(50)`
- Row: `pg_get_constraintdef`: `DEFERRABLE INITIALLY DEFERRED` is still there.

**12. An operator of a value object's own beside a value** (7×15). Silent, plausible.
Known and open: #649. `OwnEqualityTests` asks whether the operator calls equal the one object that stores the value, and no test can ask what else it calls equal.
- Cell: A `CiText` whose `==` passes over case, `x => x.Name == "a"`
- Row: The row `A`: true in C#, false on the server.

**13. A text under `object` beside a type whose kind nobody says** (8×10). Silent, exotic.
Refused since #636: a text under `object` beside a type that is no text. `KindsFamily` has a `byte[]` column beside every text since, `KindsTests` the other types, and `ConvertedPropertyTests` none; `ValueGrid` boxes nothing.
- Cell: `(object)x.Bytes == (object)"A"`, a `byte[]`
- Row: The row with the byte 65: true on the server, false in C#.

**14. A converter the provider puts between a C# type and a store type of another** (15×16, 15×29). Silent, exotic.
`ValueGrid` takes what a provider maps without a converter, and `ConvertedPropertyTests` sets converters over default store types. Between them are `HasColumnType` over a C# type that the store type is not made for: a `double` in `real` (#713), an `int` in `money`. The second is taken inside a concatenation, since the converter keeps every value and `StoreTypeWithAnotherText` looks for a scale in the type's name.
- Cell: `Fee`, an `int` with `HasColumnType("money")`, `pg.DeleteGuard("rc_fee", when: x => x.Code + x.Fee == "a5")`
- Row: `a` and 5. C# makes `a5`, PostgreSQL `a$5.00`.

**15. `Npgsql.EnableLegacyTimestampBehavior`** (26×29, 29×31). Silent, exotic.
No test sets the switch. With it the mapping takes a `DateTime` of any kind beside a `timestamptz`, where it otherwise takes one in UTC alone, and a `timestamptz` is read back in the machine's time. Many projects that came from Npgsql 5 still set it; a condition over a `DateTime` in one is rarer.
- Cell: The switch on, `At` as `timestamptz`, `x => x.At > new DateTime(2026, 1, 2)`, on a machine in Berlin
- Row: 23:30Z of 1 January. EF Core reads 00:30 of the second, so C# says yes; the literal is `'2026-01-02T00:00:00Z'`, so the server says no.

**16. A table excluded from migrations whose columns are not what the model says** (13×14, 13×16). Silent, exotic.
The checks of types leave such a table out because its columns may be others (#405, #660). The binder does not: it leaves a null test out where the model says required, and writes literals for the model's store type. The model is wrong then, and EF Core itself would fail to read the row.
- Cell: `ToTable("orders", t => t.ExcludeFromMigrations())`, a required `Code` over a column that takes NULL, `where: x => x.Code != "a"`
- Row: The row with NULL: outside the index.

**17. The settings of the session that applies a migration** (10×26). Silent, exotic.
`PgSettingsLiveTests` creates its objects in a session as it is and asks the verifier under 35 settings. No migration is applied under any. With `standard_conforming_strings = off` a backslash in a literal is an escape. For SQL Server `DATEFORMAT` and the language are set by no test; the provider's literals are of the ISO form, so I expect nothing there.
- Cell: A role with `standard_conforming_strings = off`, `where: x => x.Path != "c:\\temp"`
- Row: `pg_get_expr` of the condition: a tab where the backslash and the `t` were.

**18. A column's collation under an expression** (7×17, 9×17, 17×25). Silent on PostgreSQL 18, loud before, exotic.
The impact grid, the collation tests and the page have a stated collation under a key and under `==`. None has one under a method, a `??` or a concatenation of two columns. Under a collation that is not deterministic PostgreSQL 16 refuses `replace()` (0A000) and 18 passes over case; two columns with two collations have none together (42P22).
- Cell: `Code` with a collation that is not deterministic, `x => x.Code.Replace("A", "b") == "bb"`
- Row: The row `ab`: true on 18, false in C#.

**19. A database in another collation or encoding, beside a value** (10×27, 16×27). Silent, exotic.
`ValueGrid` runs in the server's default database on both providers, SQL Server's page has three collations with a handful of rows. A `varchar` column takes its code page from the database, so which letters are cut moves with it, and in PostgreSQL a literal the encoding has no letter for is an error (22P05).
- Cell: SQL Server, a database in `Polish_CI_AS`, `varchar(50)`, `x => x.Name == "ł"`
- Row: The rows with `ł` and with `l`.

**20. A method or a `??` inside an exclusion constraint or a row guard** (1×7). Silent, exotic.
The parity sweeps run a text as a query and as an index. `ValueGrid` holds that one condition is one text under the three kinds, for its places, none of which is a method. The guard writes `OLD.` ahead of every column of the same segments, so I expect nothing.
- Cell: `pg.DeleteGuard("rc_x", when: x => (x.Nick ?? x.Code).Substring(1) == "b")`
- Row: A row with `Nick` null and `Code` `ab` is kept.

**21. Provider options that change EF Core's query and not the declaration** (3×29, 14×29). An index that serves no query, exotic.
`UseRelationalNulls()`, `ReverseNullOrdering()`, `SetPostgresVersion()` and SQL Server's compatibility level change what a query says. The sweeps ask a context with none of them. The object holds the rows it says; at worst no query uses it.
- Cell: `o.ReverseNullOrdering()`, `pg.BTree(x => x.Nick)`, `OrderBy(x => x.Nick)`
- Row: `EXPLAIN` names the index.

**22. A virtual column in a guard, over rows** (18×24). Silent, exotic.
`TakenGrid` creates such a guard on PostgreSQL 18 and deletes nothing.
- Cell: A virtual column `Total`, `pg.DeleteGuard("rc_total", when: x => x.Total > 5)`
- Row: A row whose total is 6 is kept.

**23. A converter that converts nulls** (14×15). Silent, exotic.
The translator says that no converter is handed a null, which is so unless the converter says otherwise (`ConvertsNulls`). Then the column holds a text for a null and `IS NULL` is true of no row. EF Core's own query has the same trouble and discourages it.
- Cell: A converter that stores null as `''`, `x => x.Nick == null`
- Row: The row without a nick.

**36. A chain of three operands whose types differ** (9×16, three times). Silent, exotic. Added on 2026-12-27 with
[#727](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/727), its first entry; the counts of the first page are without it.
Every pair of the three is measured, and the three together were not: PostgreSQL joins from the left, so the type of the first two decides what the third is
joined by. The cast that makes a text of a `byte[]` beside a `jsonb` makes one element more of an array behind them. A guard for the group varies the type of
each of three operands on its own, and of the fourth where C# needs a string there to join the first two, and asks EF Core's query what the chain is.
**For an array the chain is closed by default since [#756](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/756):** a key in which `+` joins one is refused when the model is built, whatever stands beside it, and
inside `Sql.Unchecked` it is EF Core's own text or refused. `ArrayKeyGridLiveTests` asks the query for every group C# has of two and three operands of every kind, and of four of
eleven kinds, 39,040 chains, and `ArrayKeyTextTests` compares the texts without a server. For one without an array `ConcatenationGridLiveTests` and `OwnOperatorKeyGridLiveTests`
have three operands and C#'s text as the oracle. The query is asked of the chains that hold a column the lambda casts to `object` or a `string` member read as JSON
([#757](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/757), [#747](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/747)), and of a character or a second operand beside a `jsonb` ([#768](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/768)), by `CastInTheQueryKeyGridLiveTests`, two and three in a row, and of no other. Its two converted as one are a single pair,
`(object)(x.Doc + x.Doc)`, whose keys are left as they were ([#781](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/781)). A property converted to `object` by hand is a key inside `Sql.Unchecked` alone ([#763](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/763)).
- Cell: `pg.BTree(x => x.Data + x.Doc + x.Tags)`, a `byte[]`, a `string` in `jsonb` and a `string[]`, closed: refused
- Row: `pg_typeof` of the key was `text[]`, and EF Core's query is rejected (42883).

#### Loud

**24. Several declared objects on one table in one migration** (19×23). Loud, common.
The impact grid has one object on a table at a time. A table mostly has several, and a change then drops, renames and creates them together, one of them perhaps outside the transaction. #516 and #406 were of this kind. The order is tested with the sample contributors and in chosen cases.
- Cell: A clustered index on `a`, a unique one on `b` that carries `a`, one with a condition on `a`; `a` renamed and altered
- Row: The catalog against `EnsureCreated()`.

**25. Rows in the table while the migration runs** (19×24). Loud, common.
Both impact grids migrate empty tables. A unique index over rows that are there already, or a type that they do not fit, is refused by the server, as EF Core's own is.
- Cell: Two equal rows, then `pg.Unique(x => x.A)`
- Row: 23505 and Msg 1505, and the migration is rolled back.

**26. A server nobody measured** (1×25). Loud, silent not excluded, common.
PostgreSQL 16 and 18 and SQL Server 2022, Developer edition, are what every live test and every file of a server's word is about. PostgreSQL 17, SQL Server 2019 and 2025 and the Azure services run without one. 16 and 18 mostly agree, so 17 is likely between them.
- Cell: `TakenGridLiveTests` and `ValueGridLiveTests` on PostgreSQL 17
- Row: No line differs from both files.

**27. A label an enum gets in the migration that uses it** (19×29). Loud, plausible.
Npgsql writes `ALTER TYPE … ADD VALUE` inside the migration's transaction (asked offline), and PostgreSQL lets nobody use a new label in the transaction that added it (55P04). `migrations add` says nothing.
- Cell: `Escalated` added to `Priority`, and `pg.DeleteGuard("rc_escalated", when: x => x.Priority == Priority.Escalated)` in the same migration
- Row: 55P04 when it is applied.

**28. Line ends of the source file in SQL written by hand** (11×31, 20×31). Loud, plausible.
A raw string literal of several lines has the line ends of the file. Two descriptors compare by their text, so a checkout with CR LF and one with LF differ in every such object: a migration on one machine, and `Migrate()` that throws for pending changes on the other. `HostileTextTests` has a line break between two words, as LF.
- Cell: `where: x => Sql.Raw<bool>("""…two lines…""")`, scaffolded from a file with CR LF, diffed from one with LF
- Row: `HasPendingModelChanges()` is true, for nothing.

**29. Type changes beyond the grid's** (16×19). Loud, plausible.
The grids alter `text`, `varchar`, `citext`, `integer` to `bigint`, an array and `json`; `AlteredColumnModels` adds the timestamps. An object that reads the column in an expression or a condition is rebuilt whatever the change is, so what is left is a key.
- Cell: A unique key from `timestamp` to `date`
- Row: The index is over `date` afterwards, or the change fails for two rows of one day.

**30. SQL Server 2025's `json` type** (12×25). Loud, plausible.
No live test has it, and `SqlServerKeyTypes` says nothing of `json` and `vector`. EF Core stores a document in it at compatibility level 170. By reading, a clustered index with `online:` beside one would pass the diff.
- Cell: `UseCompatibilityLevel(170)`, a document, `ss.Clustered(x => x.A, online: true)`
- Row: Msg 10635, or none.

**31. The newest upstream version on a server** (25×30, 29×30). Loud, plausible.
The lanes on the newest releases run the offline tests and the smoke tests. A literal that moves is seen, since `ValueGrid.txt` has the texts. What the server makes of it is asked at the floor alone, and the two satellites are on no such lane.
- Cell: `ValueGridLiveTests` with the variables of the lane
- Row: No line moves.

**32. A key whose operator class the package does not know, and whose column changes its type** (3×19). Loud, exotic.
The impact grid's keys name no class. The change is `Unaffected`, so the index stays while the column is altered. A class of PostgreSQL's own that the new type is not of is `SK4004` at the diff; one of an extension is the server's to judge, and fails the `ALTER TABLE`.
- Cell: `pg.Gin(x => x.A, ops: new GinOpClass("gin_trgm_ops"))`, `a` from `text` to `jsonb`, the class left as it is
- Row: The migration fails when it is applied, and `migrations add` said nothing.

**33. `SetPostgresVersion` and the server's version apart** (25×29). Loud, exotic.
The option decides what Npgsql writes (a virtual column), and the package reads the model alone.
- Cell: `SetPostgresVersion(18, 0)` against 16, a computed column that is not stored
- Row: The server refuses the table.

**34. `concurrently:` on a partitioned table** (2×13). Loud, exotic.
EF Core makes no partitioned table, a project may. PostgreSQL refuses the statement.
- Cell: `pg.BTree(x => x.A, concurrently: true)` on a partitioned table
- Row: 0A000.

**35. The verifier in a database of another locale or encoding** (27×32). Loud, exotic.
It compares the server's text with the server's text, so I expect nothing.
- Cell: `PgSettingsLiveTests`' model in a database in `C`
- Row: The report is clean.

### Where a third dimension decides

- **Two columns of two store types** (group 4) are loud in an index and silent in a guard: the slot decides. And only a session in another
  time zone than UTC shows it.
- **A collation under an expression** (group 18) is loud on PostgreSQL 16 and silent on 18.
- **A member of a document** (group 5) of a date or a time is refused in an index (`SK4002`), so its literal can be wrong in a guard alone.
- **An order over an enum type** (group 1) needs a label order that is not the order of the values. `Low, High` has it too: `high` comes first.

## Part 4: the inventory against the `silent` issues since 2026-12-21

`gh issue list --state all --label silent --search "created:>=2026-12-21"` has 47. Each has one pair, the two dimensions that had to meet
for it to be wrong. Two of the dimensions were not in my first list and came from here: a dimension with itself (a construct inside
the same construct, #519; two changes in one migration, #552 and #533), and whose lambda or key it is, which is now part of the route (#452, #441).

| Issue | Title | Pair | What holds it now |
|---|---|---|---|
| [#713](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/713) open | A double beside a real column is compared as the float the provider's converter makes of it | 15×16: Converter × Store type (group 14) | None. The converter's side is `ConvertedPropertyTests`, over default store types |
| [#712](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/712) open | A NodaTime value finer than a microsecond is compared as the microsecond beside it | 10×29: Value × Plugins and provider options (group 8) | None |
| [#711](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/711) open | A TimeSpan below zero or of a day and more in the filter of a time column is compared as another time of day on SQL Server | 10×16: Value × Store type | `ValueGrid` of SQL Server, told on #696's entry |
| [#708](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/708) open | < and > over a Guid follow SQL Server's order of a uniqueidentifier and not C#'s | 7×16: Construct in the lambda × Store type (group 6) | `ValueGrid` of SQL Server, an entry |
| [#705](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/705) closed | A key that joins a byte[], a JsonElement or an array to a literal holds that type and no text | 7×16: Construct in the lambda × Store type (group 6) | `ValueGrid` of PostgreSQL, an entry |
| [#704](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/704) open | A double below the least normal one is zero in a filter on SQL Server | 10×16: Value × Store type | `ValueGrid` of SQL Server, an entry |
| [#700](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/700) open | == over a path, a circle or a box is true of every shape of the same size | 7×16: Construct in the lambda × Store type (group 6) | `ValueGrid` of PostgreSQL, an entry |
| [#697](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/697) open | A double or a float in a numeric column is compared with another number, and NaN as the name of a column | 10×16: Value × Store type | `ValueGrid` of PostgreSQL, two entries |
| [#696](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/696) open | A value the column cannot hold is compared as what the column cuts it to: a moment in a date, a tenth of a microsecond, a fraction of a cent | 10×16: Value × Store type | `ValueGrid` of both, entries |
| [#693](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/693) open | A string member of a JSON document stated json is joined with its quotes in a condition | 12×16: Where the column is × Store type (group 5) | A record in `ConcatenationGridLiveTests`; no grid has a member over rows |
| [#688](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/688) closed | A concatenation over jsonb or ltree is joined by the type's own operator, and five lambdas regressed since preview.7 | 7×16: Construct in the lambda × Store type (group 6) | `JoinedConditionGridLiveTests`, `ConcatenationStoreTypeLiveTests`, `ValueGrid` |
| [#686](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/686) closed | A TimeSpan compared with a time column loses its sign and its days: Npgsql's literal has the hours alone | 10×16: Value × Store type | `ValueGrid`, `TimeOfDayLiteralTests` |
| [#665](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/665) closed | A negative TimeSpan of more than a day is another interval in a condition: Npgsql's literal has the sign on the days alone | 10×16: Value × Store type | `ValueGrid`, `IntervalLiteralTests` |
| [#664](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/664) closed | A float that a converter writes into a real column is compared with another number | 10×15: Value × Converter | `OwnEqualityTests`, `FloatLiteralTests` |
| [#658](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/658) closed | SQL Server: an index without a condition whose name has a line break gets another name from an idempotent script | 6×21: Name × Way of applying | `HostileTextTests` of SQL Server, the slots of a name |
| [#649](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/649) open | An own == that calls more than one stored value equal is written as equality of the value | 7×15: Construct in the lambda × Converter (group 12) | None |
| [#643](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/643) closed | The code of a char compared with a number that is a ?? typed object is taken | 8×9: C# type × What stands beside the column | `KindsFamily`, `AnalyzerGridTests` |
| [#636](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/636) open | A text under object beside a byte[], an IP address or an array is read as that type | 8×10: C# type × Value (group 13) | None |
| [#626](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/626) closed | A text compared under object with a char stored as its number is read as the number | 10×15: Value × Converter | `ConvertedPropertyTests` |
| [#625](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/625) closed | A fraction beside an integer property under object is rounded, and the condition is true of other rows | 8×10: C# type × Value (group 13) | `KindsFamily`, for the kinds it has |
| [#623](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/623) closed | A char C# reads as its code is joined and compared as the character, and two kinds of value under object are taken | 7×8: Construct in the lambda × C# type | `KindsFamily`, `AnalyzerGridTests` |
| [#613](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/613) closed | With ReadOnly the verifier says Present of an index whose storage parameter it could not read | 2×32: Options of the object × The verifier's circumstances | `PgCatalogStateLiveTests` |
| [#599](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/599) closed | A differ registered behind SchemaKit's in a caller-owned provider is not noticed when the context is handed its model | 20×22: Source and direction of the diff × Wiring | `WiringGridTests` |
| [#596](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/596) closed | With extra_float_digits = 0 the verifier takes a condition on another number for the declared one | 26×32: Settings of the session × The verifier's circumstances | `PgSettingsLiveTests`, `PgCatalogStateLiveTests` |
| [#594](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/594) closed | The verifier no longer compares a key's stated collation when it is the model column's own | 17×32: Collation of the column × The verifier's circumstances | `PgCatalogStateLiveTests` |
| [#593](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/593) closed | The verifier says Present where a partition's trigger is disabled, an index is not maintained, or an operator is another schema's | 13×32: Shape of the table × The verifier's circumstances | `CatalogColumnsLiveTests`, `PgCatalogStateLiveTests` |
| [#558](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/558) closed | An apostrophe in a delimited name of SQL written by hand turns the scan for {Path} round | 11×12: SQL by hand × Where the column is | `SqlCommentsTests`, `HostileTextTests` |
| [#552](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/552) closed | Family: a change is named as the target has it and looked up by the source's name: a column renamed and altered in one migration leaves a condition of another type | 19×19: What the migration changes × What the migration changes | `ImpactGridTests`, `ImpactGridLiveTests` of both |
| [#550](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/550) closed | A column that can be null as Replace's new value is NULL where C# takes an empty string | 7×14: Construct in the lambda × Nullability | The depth-two sweep over rows, `LedgerLines` |
| [#549](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/549) closed | A column stored through a converter beside another column in an expression is read as it is stored: the condition holds for other rows | 9×15: What stands beside the column × Converter | `LedgerLines`, `OverARowTests` |
| [#548](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/548) closed | Family: the translator lacks EF Core's nullability and type-mapping pass, so an index on such a lambda serves no query written with it | 7×14: Construct in the lambda × Nullability | The depth-two sweep, `RandomConditionTests` |
| [#547](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/547) closed | An apostrophe in a comment of SQL written by hand turns the scan for {Path} round: a literal becomes a column, or a path stays text | 11×12: SQL by hand × Where the column is | `SqlCommentsTests`, `HostileTextTests` |
| [#546](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/546) closed | Family: SQL written by hand that ends in a line comment takes in what is written behind it, in every slot of every statement | 4×11: Slot × SQL by hand | `HostileTextTests` |
| [#539](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/539) closed | A 5.x index replayed with a line break inside a literal is another index in the idempotent script | 20×21: Source and direction of the diff × Way of applying | `HostileTextTests`, the slots of a 5.x migration |
| [#536](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/536) closed | A ?? with an operand that cannot be null before its end is written whole, where EF Core's query drops the rest: the index serves no such query | 7×14: Construct in the lambda × Nullability | The depth-two sweep |
| [#533](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/533) closed | On SQL Server an index is rebuilt for a key column that is renamed and becomes optional in one migration: the impact table looks the column up under its old name | 19×19: What the migration changes × What the migration changes | `ImpactGridTests` of SQL Server |
| [#532](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/532) closed | PostgreSQL: a changed column type leaves an object whose hand-written SQL names no column with another condition than the model's | 11×19: SQL by hand × What the migration changes | `ImpactGridLiveTests`, the objects with SQL by hand |
| [#521](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/521) closed | SQL Server: a filter written by hand that ends with a comment takes in the index's options, in silence | 2×11: Options of the object × SQL by hand | `HostileTextTests`, a condition ahead of every option |
| [#519](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/519) closed | An index on a ?? b ?? c is written as nested coalesce and serves no query EF Core writes with the same lambda | 7×7: Construct in the lambda × Construct in the lambda | The sweeps, a construct inside itself |
| [#518](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/518) closed | A condition that concatenates a bool, an enum or a date holds for other rows than its lambda: a delete guard lets the delete through | 7×8: Construct in the lambda × C# type | `LedgerLines`, `AnalyzerGridTests`, `ValueGrid` |
| [#515](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/515) closed | PostgreSQL: a changed column type leaves an index or exclusion constraint with another condition than the model's, or fails the migration | 16×19: Store type × What the migration changes (group 29) | `ImpactGridLiveTests`, `AlteredColumnModels` |
| [#514](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/514) closed | PostgreSQL: a condition that compares with a text of several lines is another condition in the idempotent script | 10×21: Value × Way of applying | `HostileTextTests`, `LineBreakLiveTests` |
| [#479](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/479) closed | A 5.x temporal constraint the model declares no replacement for is dropped with nothing in its place | 19×20: What the migration changes × Source and direction of the diff | `LegacyDropGridTests` |
| [#454](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/454) closed | An operation nested in another is not held to 5.x's list: a foreign key inside CreateTable with a temporal annotation is written as a plain one | 19×20: What the migration changes × Source and direction of the diff | `HeldOperationsTests`, `LegacyOperationRewriterTests` |
| [#453](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/453) closed | A legacy rewriter's answer can carry an annotation another rewriter names, and nobody replays it | 20×23: Source and direction of the diff × Neighbours in the model | `LegacyOperationRewriterTests` |
| [#452](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/452) closed | A condition's lambda written for another entity type is bound by its property names: nothing compares the lambda's type with the entity type | 5×12: Route of the declaration × Where the column is | `LambdaParameterTests` |
| [#441](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/441) closed | DeclareSqlServer does not check another package's declaration made over an interface: its key lands on another column | 5×12: Route of the declaration × Where the column is | `TypedDeclarationTests` |

An entry of `ValueGrid` for an open issue is a record: the grid says that the cell is wrong and which issue has it, and fails when
it is right.

### How many issues each dimension accounts for

Each issue counts for both dimensions of its pair, once where the two are one.

| Dimension | Issues |
|---|---|
| 16 Store type | 13 |
| 10 Value | 12 |
| 7 Construct in the lambda | 11 |
| 19 What the migration changes | 6 |
| 8 C# type | 5 |
| 11 SQL by hand | 5 |
| 12 Where the column is | 5 |
| 15 Converter | 5 |
| 20 Source and direction of the diff | 5 |
| 32 The verifier's circumstances | 4 |
| 14 Nullability | 3 |
| 21 Way of applying | 3 |
| 2 Options of the object | 2 |
| 5 Route of the declaration | 2 |
| 9 What stands beside the column | 2 |
| 4 Slot | 1 |
| 6 Name | 1 |
| 13 Shape of the table | 1 |
| 17 Collation of the column | 1 |
| 22 Wiring | 1 |
| 23 Neighbours in the model | 1 |
| 26 Settings of the session | 1 |
| 29 Plugins and provider options | 1 |

None of the 47 has 1 (kind of object), 3 (order, class and collation of a key), 18 (column option), 24 (rows), 25 (server version), 27 (database collation and encoding), 28 (extensions), 30 (upstream version), 31 (scaffolding machine). For 24, 25, 27 and 30 that is no sign of
health: no guard varies them, or only the lanes do.

## Part 5: how this was made

- **Read:** the source of the three packages for the dimensions, and the harness and the tests of every guard in part 2.
- **Run, without a server:** the solution's build; the offline tests of the grids named in part 2 for their counts, all of which passed; a scratch program that counted
  the cells of the grids from the built assemblies; and one that asked Npgsql EF and EF Core's SQL Server provider at 11.0.0, without SchemaKit, for the
  order of an enum's labels, the statement for a new label, the mapping of an `int` in `money`, the literals of a `DateTime` with and without the legacy
  switch, and 43 literals in 719 cultures.
- **Not run:** any cell of part 3, any test that needs a server.
- **Group 1 in full.** For `enum Priority { Low, Medium, High }` and `MapEnum<Priority>("priority")`, `GenerateCreateScript()` is
  `CREATE TYPE priority AS ENUM ('high', 'low', 'medium')`, and EF Core's query for `x.P > Priority.Low` is `r."P" > 'low'::priority`. With `HasPostgresEnum<Priority>()`
  alone the labels are in the order of the class. `ModelFacts.KeepsOrder` returns true where the mapping has no converter, and this one has none, so the
  package writes the same comparison. That last step is read and not run.
