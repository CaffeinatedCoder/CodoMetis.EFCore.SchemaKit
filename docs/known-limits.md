# Known limits of 11.0.0-rc.1

A declared object is checked against what C# says for the lambdas a project writes. The lambdas on this
page are not among them. Each came out of a generator that puts every cast in every place, and no project
has reported one. For each of them the migration applies, and the object is about other rows than the
lambda says in C#, or serves no query. None is fixed in this release candidate. Where a way round one was measured, it
is named.

## A comparison with one side cast to `object`

`(object)x.Code != "A"`, where `Code` is stored through a value converter or is a `char`.

C# compares two references there and keeps every row. The declared object compares the stored values. An
index with that condition leaves rows out, and a delete guard lets them go.

Write the comparison without the cast, `x.Code != "A"`. That one is checked against C#.

The same holds for a value that is an `object` without a cast, such as a `static readonly object` field
([#798](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/798), [#801](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/801), [#806](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/806), [#807](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/807), [#808](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/808)).

## A cast to an interface around a `??`

`((IComparable?)x.Price ?? 0.1) == (IComparable)0.1`, where `Price` is a `double?` in a `numeric` column.

Without the casts this condition is refused when the model is built. Under them it is taken, and it is true
of a row whose `Price` is null, where C# finds no row. EF Core has no query for such a comparison.

Leave the casts out ([#763](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/763)).

## A key that casts two joined operands to `object` as one

`pg.Unique(x => (object)(x.Doc + x.Doc) + "1")`, where `Doc` is a `string` in a `jsonb` column.

EF Core's query casts the two as one text, `CAST("Doc" || "Doc" AS text) || '1'`. The key joins them without
that cast. It is the `jsonb` value `[1, 1, 1]` for a row whose `Doc` is `1` and for a row whose `Doc` is
`[1]`, so a unique index refuses the second. No way round it was measured ([#781](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/781)).

## A key that joins a `jsonb` text with a group in brackets

`pg.Unique(x => x.Doc + (x.Sheet + x.Nick))`, where `Doc` is a `string` in a `jsonb` column, `Sheet` a
`JsonDocument` and `Nick` a `string` that can be null.

The key is `(("Doc" || "Sheet") || coalesce("Nick", ''))`. It has one value for a row whose `Doc` is `1` and
for a row whose `Doc` is `[1]`, so a unique index refuses the second. `11.0.0-preview.7` wrote
`("Doc" || ("Sheet" || coalesce("Nick", '')))`, which kept the two rows apart. This is the one lambda on
this page that `preview.7` wrote otherwise ([#782](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/782)).

## A cast to `Array` in a joined key

`pg.BTree(x => x.Code + (Array)x.Tags)`, where `Tags` is a `string[]`.

`x.Code + x.Tags` is refused unless it stands in `Sql.Unchecked(…)`. Under the cast to `Array` the same key is
taken without it, and is written with the array's own operator. Leave the cast out ([#805](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/805)).

## Inside `Sql.Unchecked(…)`

Nothing inside the marker is checked against C#. Two measured differences from EF Core's query are
[#800](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/800) and [#804](https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit/issues/804).
