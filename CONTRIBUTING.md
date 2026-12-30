# Contributing

SchemaKit `11.0.0` is released. The
PostgreSQL package has indexes, exclusion constraints and row guards, and the SQL Server package
has indexes. The most useful contributions are a bug report with the model you
declared and the migration you got, and a review of
[design/schemakit-api.md](design/schemakit-api.md) and
[design/schemakit-core-plan.md](design/schemakit-core-plan.md), each as an issue. The contract a
package of your own implements stays experimental in `11.0.0`, so it can still follow what you find.

## Build and test

You need the .NET SDK 11.0.100 or a later patch; `global.json` pins the feature band.

```bash
dotnet build CodoMetis.EFCore.SchemaKit.slnx
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj
dotnet test test/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests/CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.csproj
dotnet test test/SchemaKit.ApiProbes/SchemaKit.ApiProbes.csproj
```

The tests contact no database but SQLite, unless `SCHEMAKIT_TEST_PG` holds an Npgsql connection
string to a PostgreSQL server: then the tests of the category `Integration` run against it, and
each of the PostgreSQL package's creates and drops a database of its own.

A pull request leaves out the tests of the category `Nightly`, generated families that take
minutes. A push to `main`, the nightly run and a release run them. If you change the lambda
translator or the analyzer, run them yourself first, which takes a CI runner about a quarter of an hour:

```bash
dotnet test test/CodoMetis.EFCore.SchemaKit.Tests/CodoMetis.EFCore.SchemaKit.Tests.csproj --filter "TestCategory=Nightly&TestCategory!=Integration"
```

A pull request that changes pages and instructions alone runs what reads them: the documentation
tests, the convention tests and the API probes. The list of what counts as a page is in the job
`changes` of `.github/workflows/dotnet.yml`.

## Issues

Work is tracked as labelled issues. Open the issue before the work.

| Label | Use |
|---|---|
| `bug`, `enhancement`, `documentation`, `tests`, `chore` | The type. Exactly one |
| `package/core`, `package/postgresql`, `package/sqlserver`, `package/sqlite` | Every package the change affects |
| `area/indexes`, `area/expression-indexes`, `area/constraints`, `area/migrations`, `area/release` | The concern |
| `severity/critical`, `severity/high`, `severity/medium`, `severity/low` | On a bug |
| `silent` | A bug that answers wrongly without throwing: the migration scaffolds and applies, and the database differs from the model |
| `breaking` | Changes an existing answer or signature |
| `stacked` | A PR whose base is another open PR |
| `epic`, `roadmap` | A release or theme, and the pinned issue that lists them |

A finding counts when a project would write the lambda. What holds a release is a silent wrong
answer in a declaration that a model reported, in an everyday one (a sample of the pages, a model
of the 5.x fixtures, of the published previews or of the consumer smoke tests), or a regression
against the last published version in those. The maintainer may hold a release for anything else.
A finding from a lambda that only a generator wrote is one line on the tracking issue of its
family, and no issue of its own.

For a finding that counts, ask EF Core's own query over the same rows, with the value as a
constant and as a variable. It answers as C# does and the object does not: `bug`, and `silent`
where the migration applies. It answers as the object does: `documentation`, and a point on the
[page of differences](docs/where-the-database-answers-otherwise.md) with its row. EF Core has no
query for it: `bug`, and propose a refusal. The server rejects the statement: `bug` without
`silent`. [CLAUDE.md](CLAUDE.md#what-counts-as-correct) says what the issue has to hold.

A fix is the coarsest rule that is right: refuse the construct, or say it on the page of
differences. A review is one read of the diff, with the repository's own tests and CI. It holds a
pull request for a red lane, for a regression in what holds a release, and for a false sentence in
the changelog or on a page. After one round of fixes the pull request is merged or closed.

A release is an `epic` with a milestone of the same version. Its work is attached as sub-issues
and carries the milestone.

A pull request carries its issue's labels and milestone, opens with `Closes #n`, and says what was
wrong, what changed and what proves it. `.github/workflows/pr-hygiene.yml` fails one with no type
label, a bug with no severity, or no closing reference.

## Branches and releases

- **One line, `main`, on EF Core 11.** A new major means a new EF Core major, and nothing else.
- **The EF Core 10 line is `EFCore.ComplexIndexes` 5.x,** another package in
  [its own repository](https://github.com/CaffeinatedCoder/EFCore.ComplexIndexes). Nothing is
  cherry-picked between the two. A defect both have is two issues, one in each.
- **A release is a tag `v` + the version in `Directory.Build.props`,** pushed by the maintainer.
  `release.yml` runs every lane of CI on it, packs, runs the consumer smoke test on the packed
  packages, and publishes after the `nuget` environment's approval. The version's changelog
  section has to exist first.
- **After a version is published, its snapshot is checked in,** with the pull request that opens the
  next version: add the version to `PreviewModel.Versions` in
  `test/Fixtures/Previews/PostgreSQL/Generator/Model.cs` and in the SQL Server one, with what it
  declares that the one before did not, and run `test/Fixtures/Previews/generate.sh PostgreSQL <version>`
  and `… SqlServer <version>`. Each file is what that version's own package from nuget.org scaffolds,
  and is never edited. `PreviewCorpusTests` fails while a published version has none.
- **From `11.0.0` the usual promise holds:** a patch fixes, a minor adds, and only a major breaks.
  The annotation format, the stamp and the ids of the findings are permanent (#9). The contributor
  contract is the exception: it is experimental (`SK9001`), and any version may change it (#495).
  **A version with a suffix,** `-preview.N` or `-rc.N`, promises nothing of this.
- **A silent fix,** one that changes what an existing model scaffolds, ships as a minor, never as a
  patch. Its changelog entry opens with `### Changed answers`, a row per changed answer linking the
  issue and its entry in `docs/upgrading.md`. `pr-hygiene.sh` fails a `silent` PR into a minor
  without that row.

## Changelog

One section per version, newest first, headed `## [x.y.z] — yyyy-mm-dd`. The release workflow and
`pr-hygiene.sh` find a section by that heading, so a heading in another style is no section. The
version being prepared is headed `## [x.y.z] — unreleased` until the commit that is tagged, which
puts the date there; `release.yml` refuses a tag while it stands. A new section brings its line at
the end of the file, `[x.y.z]: …/releases/tag/vx.y.z`, which makes the heading a link to the release.

Inside a section: at most one introductory line, then `### Changed answers`, `### Breaking`,
`### Added`, `### Changed`, `### Fixed`, in that order, one line per change, absolute links. What
the first `migrations add` after an upgrade does goes in `docs/upgrading.md`, not in the changelog
line. `ChangelogConsistencyTests` holds the form.

## Findings

A finding's id, its kind's name and the names of its `Details` are permanent once they ship. One
thing has one name and one format in every kind of every package, and the kind's property has the
same name:

| Detail | What it holds | Format |
|---|---|---|
| `object` | the declared object the finding is about | `Pg.Index btree 's.ix' on Shop.Cust`: a checked object's `Description` |
| `table` | the table that object is on | `s.Cust`, or `Cust` where the model states no schema; empty for an object of the model |
| `entityType`, `baseType` | an entity type, by the full name EF Core has for it | `Shop.Account`, `Shop.Outer+Nested`: the entity type's `Name` |
| `property` | a property, by its path in the model | `Rank`, `Address.City` |
| `column` | a column, by its name in the database | `Address` |
| `member` | a member of a JSON document, by its JSON names below `column` | `Inner.City` |
| `storeType` | the type of a column or a member as the model has it, and nothing else | `nvarchar(50)` |
| `reason` | why it is refused, and nothing to do | a sentence |
| `wayOut` | what to change in the model | a sentence |

A detail with several values joins them with `; `. A package's kind about one declared object has
`table` and `object` first and `wayOut` last, in its constructor and in its details. A finding that
is attached to a part of a statement, where nobody knows the object, takes the two from
`SchemaDiagnostic.SaidOf`. `FindingWordsTests` of each package holds the list on a real finding of
every kind, so a new kind needs a row in the package's table of refusals.

## What holds this page

The convention tests under `test/CodoMetis.EFCore.SchemaKit.Tests/Conventions` hold the
changelog's form, the CI gate and the SDK pin, the release workflow's jobs and steps, what a packed
package carries, SECURITY.md's supported versions, the public surface and the use of EF-internal
API. The documentation tests of the PostgreSQL test project compile every C# sample, resolve every
link, and check the API a page names and what CLAUDE.md and the skills cite. `nightly.yml` runs
every lane each night and opens an issue when one fails. The guards of `EFCore.ComplexIndexes`
whose subject is not here yet are listed in #152.
