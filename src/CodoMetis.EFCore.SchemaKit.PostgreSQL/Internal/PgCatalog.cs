using System.Data.Common;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>One key of an index as the catalog states it.</summary>
/// <param name="Column">The column's name, or null for an expression.</param>
/// <param name="Text">The key as the server writes it: the column, or the expression.</param>
/// <param name="Descending">Whether it is ordered downwards.</param>
/// <param name="NullsFirst">Whether nulls come first.</param>
/// <param name="OpClass">Its operator class's name, without its schema.</param>
/// <param name="OpClassIsDefault">Whether that is the class PostgreSQL takes for the column's type unasked; null for an expression, whose type is not read, and for a column whose type has no default class of the index's method, as <c>text</c> under GIN.</param>
/// <param name="Collation">Its collation's name without its schema, or null where the key's type has none.</param>
/// <param name="CollationIsTheColumns">Whether that is the column's own collation; null for an expression.</param>
/// <param name="Operator">For an element of an exclusion constraint, its operator.</param>
/// <param name="OpClassOptions">The operator class's parameters, <c>siglen=64</c>, or null: a declaration states none.</param>
/// <param name="OpClassSchema">The schema the operator class is in.</param>
/// <param name="OpClassIsVisible">Whether the session's search path finds the class under its name alone (<c>pg_opclass_is_visible</c>).</param>
/// <param name="CollationSchema">The schema the collation is in, or null where there is none.</param>
/// <param name="CollationIsVisible">Whether the session's search path finds the collation under its name alone (<c>pg_collation_is_visible</c>).</param>
/// <param name="OperatorSchema">For an element of an exclusion constraint, the schema its operator is in.</param>
/// <param name="OperatorIsVisible">Whether the session's search path finds the operator under its name alone (<c>pg_operator_is_visible</c>).</param>
internal sealed record PgCatalogKey(
    string? Column,
    string Text,
    bool Descending,
    bool NullsFirst,
    string OpClass,
    bool? OpClassIsDefault,
    string? Collation,
    bool? CollationIsTheColumns,
    string? Operator,
    string? OpClassOptions = null,
    string OpClassSchema = PgOperatorClasses.Catalog,
    bool OpClassIsVisible = true,
    string? CollationSchema = null,
    bool CollationIsVisible = true,
    string? OperatorSchema = null,
    bool OperatorIsVisible = true)
{
    /// <summary>The operator as a person reads it, and as a statement names it where the search path does not find it; null where there is none.</summary>
    public string? OperatorText => Operator is null || OperatorIsVisible ? Operator : $"OPERATOR({OperatorSchema}.{Operator})";

    /// <summary>The class as a person reads it: by its name where the search path finds it under that name, which is how a declaration without a schema names it, and with its schema otherwise.</summary>
    public string OpClassText => OpClassIsVisible ? OpClass : $"{OpClassSchema}.{OpClass}";

    /// <summary>
    /// The class as the key is written for a person, or null where it is not written: where it is
    /// the one PostgreSQL takes for the column's type unasked, and for an expression. A column
    /// whose type has no default class of the method has its class written: it is one somebody
    /// named (#212), such as <c>gin_trgm_ops</c> on a column of text.
    /// </summary>
    public string? OpClassWritten => Column is not null && OpClassIsDefault != true ? OpClassText : null;

    /// <summary>The collation as a person reads it, by the same rule; null where there is none.</summary>
    public string? CollationText => Collation is null ? null : CollationIsVisible ? Collation : $"{CollationSchema}.{Collation}";

    /// <summary>
    /// Whether the class is the one a declaration names: in the schema it names, or, naming none,
    /// the one the search path finds under the name (#212).
    /// </summary>
    public bool IsOpClass(string name, string? schema)
        => string.Equals(name, OpClass, StringComparison.Ordinal)
           && (schema is null ? OpClassIsVisible : string.Equals(schema, OpClassSchema, StringComparison.Ordinal));

    /// <summary>Whether the collation is the one a declaration names, by the rule of <see cref="IsOpClass" />.</summary>
    public bool IsCollation(string name, string? schema)
        => string.Equals(name, Collation, StringComparison.Ordinal)
           && (schema is null ? CollationIsVisible : string.Equals(schema, CollationSchema, StringComparison.Ordinal));
}

/// <summary>
/// A column of the catalog that is not what it is in an object as the server creates it, and that
/// decides whether the object does what it is there for: <c>indisready</c> false, for one, and no
/// new row reaches the index (#593).
/// </summary>
/// <param name="Column">The catalog's column.</param>
/// <param name="Created">What it is in an object as created.</param>
/// <param name="Held">What the catalog holds.</param>
/// <param name="Partition">The partition whose copy of the object it is said of, or null for the object itself.</param>
internal sealed record PgCatalogFlag(string Column, string Created, string Held, string? Partition)
{
    /// <summary>The flags a query answers with: a row of four texts for each, the last of them empty for the object itself. No text is taken apart, since a name can hold any character.</summary>
    public static IReadOnlyList<PgCatalogFlag> Of(string[,] rows)
        => [.. Enumerable.Range(0, rows.GetLength(0)).Select(row => new PgCatalogFlag(rows[row, 0], rows[row, 1], rows[row, 2], rows[row, 3].Length == 0 ? null : rows[row, 3]))];

    /// <summary>The words for a value of this flag's, with the partition it is held in.</summary>
    public string On(string held) => Partition is null ? held : $"{held} on {Partition}";
}

/// <summary>An index as the catalog states it, with the constraint it backs where it backs one.</summary>
/// <param name="Table">The table it is on, with its schema.</param>
/// <param name="IsOnTheTable">Whether that is the table it was asked for on.</param>
/// <param name="Method">The access method.</param>
/// <param name="IsUnique">Whether it is unique.</param>
/// <param name="NullsNotDistinct">Whether two nulls are one key.</param>
/// <param name="IsValid">False for an index a concurrent build left unfinished: it is in the catalog, and no query uses it and no row is checked against it.</param>
/// <param name="Keys">The keys.</param>
/// <param name="Included">The included columns, by their names.</param>
/// <param name="Condition">The condition as the server writes it, or null.</param>
/// <param name="Options">The storage parameters, each as the catalog keeps it: <c>name=value</c>.</param>
/// <param name="ConstraintType">The type of the constraint it backs (<c>p</c>, <c>u</c>, <c>x</c>), or null.</param>
/// <param name="IsDeferrable">Of the constraint: whether it can be deferred.</param>
/// <param name="IsDeferred">Of the constraint: whether it is checked at commit.</param>
/// <param name="Flags">What is not as the server created it, of the index, the constraint and the triggers a deferrable constraint is checked through, and of their copies in each partition.</param>
internal sealed record PgCatalogIndex(
    string Table,
    bool IsOnTheTable,
    string Method,
    bool IsUnique,
    bool NullsNotDistinct,
    bool IsValid,
    IReadOnlyList<PgCatalogKey> Keys,
    IReadOnlyList<string> Included,
    string? Condition,
    IReadOnlyList<string> Options,
    string? ConstraintType,
    bool IsDeferrable,
    bool IsDeferred,
    IReadOnlyList<PgCatalogFlag> Flags);

/// <summary>What the catalog answered for one name that was asked for.</summary>
/// <param name="Index">The index of that name, or the index of the constraint of that name; null when there is none.</param>
/// <param name="ConstraintWithoutIndex">The type of a constraint of that name that has no index, such as a check constraint; else null.</param>
internal sealed record PgCatalogAnswer(PgCatalogIndex? Index, string? ConstraintWithoutIndex);

/// <summary>
/// Reads indexes and the constraints they back out of PostgreSQL's catalog: what the columns of
/// <c>pg_index</c>, <c>pg_class</c> and <c>pg_constraint</c> state, and the server's own text for
/// what they hold as a tree.
/// </summary>
/// <remarks>
/// <para>
/// A table without a schema is the one the session's search path finds, which is the table the
/// statements SchemaKit writes for it name. A name is compared as it is: SchemaKit delimits
/// every name that is not lower case, so the database has it as the model does.
/// </para>
/// <para>
/// Whether an operator class is the one PostgreSQL takes unasked is the server's rule
/// (<c>GetDefaultOpClass</c>), and no function of the server answers it, so the query repeats
/// it: the class marked as default for the column's type, a domain taken for its base type, and
/// failing that the one such class whose type the column's can be read as without a
/// conversion. <c>PgCatalogProbeLiveTests</c> holds it against what <c>pg_get_indexdef</c>
/// writes for every type the package knows.
/// </para>
/// <para>
/// Every table, function and type of the statements is named with <c>pg_catalog</c> (issue
/// 292). Without it PostgreSQL looks in the session's temporary schema first, for a relation
/// and for a type: a temporary table named <c>pg_constraint</c> was read in the catalog's
/// place, and one named <c>text</c> was what a cast to <c>text</c> went to. A function is
/// found by the search path, where a schema can stand ahead of the catalog's. A name inside
/// a <c>regtype</c> or <c>regproc</c> literal is looked up the same way and carries the
/// schema too. <c>unnest</c> over several arrays is syntax of the unqualified name alone, so
/// it is written as the <c>ROWS FROM</c> it stands for. Left to the search path are the
/// operators, <c>=</c> and <c>||</c> among them: a session that has its own ahead of the
/// catalog's has them for every statement it sends. <c>PgCatalogStatementTests</c> reads
/// the statements for a name without its schema.
/// </para>
/// </remarks>
internal static class PgCatalog
{
    /// <summary>The SQLSTATE of a refusal for want of a privilege.</summary>
    public const string InsufficientPrivilege = "42501";

    /// <summary>The session's settings a statement of the reader's is not run under, and what it is run under.</summary>
    private static readonly (string Name, string Value)[] Settings = [("jit", "off"), ("extra_float_digits", "1"), ("datestyle", "ISO"), ("standard_conforming_strings", "on")];

    /// <summary>
    /// A statement of the reader's under settings of its own, for it alone: the session's are put
    /// aside before it, in the statement's own transaction, and put back after.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The server's JIT compilation is off.
    /// The reader's query is one row for each object and a handful of sub-queries for each key,
    /// which the planner prices far above <c>jit_above_cost</c>. On a server as it is installed
    /// PostgreSQL then compiles some 260 functions for a query that runs in three milliseconds,
    /// and takes 0.7 seconds for it, for every call (measured on 16 and 18). Nothing in a
    /// statement can say that it is not worth compiling, so the session's setting is changed
    /// around it: <c>set_config</c> with <c>is_local</c>, which ends with the transaction the
    /// three statements share, and is put back by the third where that transaction is the
    /// caller's and goes on.
    /// </para>
    /// <para>
    /// Two more are how the server writes a constant of an expression or a condition, which
    /// is all there is to compare one by (#596). Two of the session's ways leave out what tells two
    /// constants apart: under <c>extra_float_digits = 0</c> a <c>real</c> has six digits, so
    /// <c>0.1234567</c> and <c>0.1234568</c> are one text, and under a <c>DateStyle</c> other than
    /// ISO a <c>timestamptz</c> has its zone's abbreviation in place of the offset, which is one for
    /// both sides of a change where the zone kept its name. At the server's own defaults each
    /// constant has a text of its own.
    /// </para>
    /// <para>
    /// The last is how it writes a backslash, doubled where <c>standard_conforming_strings</c> is
    /// off. What the shadow is created with has to be read with it on (<see cref="PgShadow.PlainLiterals" />),
    /// so the real object is too, or a backslash in both was a difference (#659). A setting is added here
    /// with its line in <c>PgSettingsLiveTests</c>.
    /// </para>
    /// </remarks>
    internal static string UnderItsOwnSettings(string statement)
        => $"SELECT {string.Join(", ", Settings.Select(s => $"pg_catalog.set_config('schemakit.{s.Name}', pg_catalog.current_setting('{s.Name}'), true), pg_catalog.set_config('{s.Name}', '{s.Value}', true)"))}; "
           + statement
           + $"; SELECT {string.Join(", ", Settings.Select(s => $"pg_catalog.set_config('{s.Name}', pg_catalog.current_setting('schemakit.{s.Name}'), true)"))}";

    internal const string Query =
        """
        SELECT c.oid IS NOT NULL,
               (SELECT n2.nspname || '.' || t2.relname FROM pg_catalog.pg_class t2 JOIN pg_catalog.pg_namespace n2 ON n2.oid = t2.relnamespace WHERE t2.oid = i.indrelid),
               i.indrelid = t.oid,
               am.amname::pg_catalog.text, i.indisunique, i.indnullsnotdistinct, i.indisvalid, i.indnkeyatts::pg_catalog.int4,
               ARRAY(SELECT coalesce(a.attname::pg_catalog.text, '')
                     FROM pg_catalog.generate_series(1, i.indnatts) k
                     LEFT JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[k - 1] AND a.attnum <> 0
                     ORDER BY k),
               ARRAY(SELECT pg_catalog.pg_get_indexdef(i.indexrelid, k, false) FROM pg_catalog.generate_series(1, i.indnatts) k ORDER BY k),
               ARRAY(SELECT i.indoption[k - 1]::pg_catalog.int4 FROM pg_catalog.generate_series(1, i.indnkeyatts) k ORDER BY k),
               ARRAY(SELECT o.opcname::pg_catalog.text
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     JOIN pg_catalog.pg_opclass o ON o.oid = i.indclass[k - 1]
                     JOIN pg_catalog.pg_namespace m ON m.oid = o.opcnamespace
                     ORDER BY k),
               ARRAY(SELECT (SELECT i.indclass[k - 1] = CASE
                                 WHEN pg_catalog.count(*) FILTER (WHERE d.exact) = 1 THEN (pg_catalog.array_agg(d.oid) FILTER (WHERE d.exact))[1]
                                 WHEN pg_catalog.count(*) FILTER (WHERE d.exact) = 0 AND pg_catalog.count(*) FILTER (WHERE d.preferred) = 1 THEN (pg_catalog.array_agg(d.oid) FILTER (WHERE d.preferred))[1]
                                 WHEN pg_catalog.count(*) FILTER (WHERE d.exact) = 0 AND pg_catalog.count(*) FILTER (WHERE d.preferred) = 0 AND pg_catalog.count(*) FILTER (WHERE d.compatible) = 1 THEN (pg_catalog.array_agg(d.oid) FILTER (WHERE d.compatible))[1]
                             END
                             FROM (SELECT o.oid, o.opcintype = b.oid AS exact,
                                          o.opcintype <> b.oid AND w.coercible AND p.typispreferred AND p.typcategory = b.typcategory AS preferred,
                                          o.opcintype <> b.oid AND w.coercible AND NOT (p.typispreferred AND p.typcategory = b.typcategory) AS compatible
                                   FROM pg_catalog.pg_opclass o
                                   JOIN pg_catalog.pg_type p ON p.oid = o.opcintype
                                   CROSS JOIN LATERAL (SELECT
                                       o.opcintype IN ('pg_catalog."any"'::pg_catalog.regtype, 'pg_catalog.anyelement'::pg_catalog.regtype, 'pg_catalog.anycompatible'::pg_catalog.regtype)
                                       OR (o.opcintype IN ('pg_catalog.anyarray'::pg_catalog.regtype, 'pg_catalog.anycompatiblearray'::pg_catalog.regtype) AND b.typelem <> 0 AND b.typsubscript = 'pg_catalog.array_subscript_handler'::pg_catalog.regproc)
                                       OR (o.opcintype IN ('pg_catalog.anynonarray'::pg_catalog.regtype, 'pg_catalog.anycompatiblenonarray'::pg_catalog.regtype) AND NOT (b.typelem <> 0 AND b.typsubscript = 'pg_catalog.array_subscript_handler'::pg_catalog.regproc))
                                       OR (o.opcintype = 'pg_catalog.anyenum'::pg_catalog.regtype AND b.typtype = 'e')
                                       OR (o.opcintype IN ('pg_catalog.anyrange'::pg_catalog.regtype, 'pg_catalog.anycompatiblerange'::pg_catalog.regtype) AND b.typtype = 'r')
                                       OR (o.opcintype IN ('pg_catalog.anymultirange'::pg_catalog.regtype, 'pg_catalog.anycompatiblemultirange'::pg_catalog.regtype) AND b.typtype = 'm')
                                       OR (o.opcintype = 'pg_catalog.record'::pg_catalog.regtype AND b.typtype = 'c')
                                       OR EXISTS (SELECT 1 FROM pg_catalog.pg_cast s WHERE s.castsource = b.oid AND s.casttarget = o.opcintype AND s.castmethod = 'b' AND s.castcontext = 'i') AS coercible) w
                                   WHERE o.opcmethod = c.relam AND o.opcdefault) d)
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[k - 1] AND a.attnum <> 0
                     LEFT JOIN LATERAL (WITH RECURSIVE base(oid, depth) AS (
                                            SELECT a.atttypid, 0
                                            UNION ALL
                                            SELECT y.typbasetype, base.depth + 1 FROM base JOIN pg_catalog.pg_type y ON y.oid = base.oid WHERE y.typtype = 'd')
                                        SELECT y.* FROM base JOIN pg_catalog.pg_type y ON y.oid = base.oid ORDER BY base.depth DESC LIMIT 1) b ON a.attnum IS NOT NULL
                     ORDER BY k),
               ARRAY(SELECT coalesce(l.collname::pg_catalog.text, '')
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_collation l ON l.oid = i.indcollation[k - 1]
                     ORDER BY k),
               ARRAY(SELECT i.indcollation[k - 1] = a.attcollation
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = i.indkey[k - 1] AND a.attnum <> 0
                     ORDER BY k),
               pg_catalog.pg_get_expr(i.indpred, i.indrelid),
               coalesce(c.reloptions, '{}'),
               own.contype::pg_catalog.text, coalesce(own.condeferrable, false), coalesce(own.condeferred, false),
               ARRAY(SELECT o.oprname::pg_catalog.text FROM pg_catalog.unnest(own.conexclop) WITH ORDINALITY e(op, ord) JOIN pg_catalog.pg_operator o ON o.oid = e.op ORDER BY e.ord),
               ARRAY(SELECT coalesce(pg_catalog.array_to_string(a.attoptions, ', '), '')
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_attribute a ON a.attrelid = i.indexrelid AND a.attnum = k
                     ORDER BY k),
               ARRAY(WITH RECURSIVE tree(oid) AS (
                         SELECT c.oid
                         UNION ALL
                         SELECT h.inhrelid FROM tree JOIN pg_catalog.pg_inherits h ON h.inhparent = tree.oid)
                     SELECT ARRAY[f.flag, f.created, f.held, CASE WHEN x.indexrelid = c.oid THEN '' ELSE x.indrelid::pg_catalog.regclass::pg_catalog.text END]
                     FROM tree
                     JOIN pg_catalog.pg_index x ON x.indexrelid = tree.oid
                     JOIN pg_catalog.pg_class o ON o.oid = tree.oid
                     JOIN pg_catalog.pg_class r ON r.oid = x.indrelid
                     LEFT JOIN pg_catalog.pg_constraint k ON k.conrelid = x.indrelid AND k.conindid = x.indexrelid AND k.contype = 'x'
                     LEFT JOIN pg_catalog.pg_trigger g ON k.condeferrable AND g.tgconstraint = k.oid
                     CROSS JOIN LATERAL (VALUES
                         (1, true, 'indisready', 'true', x.indisready::pg_catalog.text),
                         (2, true, 'indislive', 'true', x.indislive::pg_catalog.text),
                         (3, true, 'indimmediate', (NOT coalesce(k.condeferrable, false))::pg_catalog.text, x.indimmediate::pg_catalog.text),
                         (4, true, 'indisexclusion', (k.oid IS NOT NULL)::pg_catalog.text, x.indisexclusion::pg_catalog.text),
                         (5, x.indexrelid = c.oid, 'indisprimary', 'false', x.indisprimary::pg_catalog.text),
                         (6, true, 'relhasindex', 'true', r.relhasindex::pg_catalog.text),
                         (7, x.indexrelid <> c.oid, 'indisvalid', 'true', x.indisvalid::pg_catalog.text),
                         (8, x.indexrelid <> c.oid, 'indisunique', i.indisunique::pg_catalog.text, x.indisunique::pg_catalog.text),
                         (9, x.indexrelid <> c.oid, 'indnullsnotdistinct', i.indnullsnotdistinct::pg_catalog.text, x.indnullsnotdistinct::pg_catalog.text),
                         (10, own.contype = 'x', 'condeferrable', own.condeferrable::pg_catalog.text, coalesce(k.condeferrable::pg_catalog.text, 'none')),
                         (11, own.contype = 'x', 'condeferred', own.condeferred::pg_catalog.text, coalesce(k.condeferred::pg_catalog.text, 'none')),
                         (12, own.contype = 'x', 'conexclop', own.conexclop::pg_catalog.text, coalesce(k.conexclop::pg_catalog.text, 'none')),
                         (13, k.condeferrable, 'relhastriggers', 'true', r.relhastriggers::pg_catalog.text),
                         (14, k.condeferrable, 'tgenabled', 'O', coalesce(pg_catalog.replace(g.tgenabled::pg_catalog.text, 'A', 'O'), 'none')),
                         (15, k.condeferrable, 'tgtype', '21', coalesce(g.tgtype, 21)::pg_catalog.text),
                         (16, k.condeferrable, 'tgfoid', 'pg_catalog.unique_key_recheck'::pg_catalog.regproc::pg_catalog.text, coalesce(g.tgfoid, 'pg_catalog.unique_key_recheck'::pg_catalog.regproc)::pg_catalog.regproc::pg_catalog.text),
                         (17, k.condeferrable, 'tgdeferrable', 'true', coalesce(g.tgdeferrable, true)::pg_catalog.text),
                         (18, k.condeferrable, 'tginitdeferred', k.condeferred::pg_catalog.text, coalesce(g.tginitdeferred, k.condeferred)::pg_catalog.text),
                         (19, k.condeferrable, 'tgconstrindid', x.indexrelid::pg_catalog.regclass::pg_catalog.text, coalesce(g.tgconstrindid, x.indexrelid)::pg_catalog.regclass::pg_catalog.text),
                         (20, k.condeferrable, 'tgattr', '', coalesce(g.tgattr::pg_catalog.text, '')),
                         (21, k.condeferrable, 'tgqual', 'none', CASE WHEN g.tgqual IS NULL THEN 'none' ELSE 'a condition' END),
                         (22, x.indexrelid <> c.oid, 'indoption', i.indoption::pg_catalog.text, x.indoption::pg_catalog.text),
                         (23, x.indexrelid <> c.oid, 'attoptions', 'none', (SELECT coalesce(pg_catalog.string_agg(pg_catalog.array_to_string(a.attoptions, ', '), ', ' ORDER BY a.attnum), 'none') FROM pg_catalog.pg_attribute a WHERE a.attrelid = x.indexrelid AND a.attoptions IS NOT NULL)),
                         (24, x.indexrelid <> c.oid, 'reloptions', coalesce(pg_catalog.array_to_string(c.reloptions, ','), ''), coalesce(pg_catalog.array_to_string(o.reloptions, ','), ''))) f(at, asked, flag, created, held)
                     WHERE f.asked AND f.held <> f.created
                     ORDER BY x.indexrelid <> c.oid, x.indrelid::pg_catalog.regclass::pg_catalog.text, f.at),
               ARRAY(SELECT m.nspname::pg_catalog.text
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     JOIN pg_catalog.pg_opclass o ON o.oid = i.indclass[k - 1]
                     JOIN pg_catalog.pg_namespace m ON m.oid = o.opcnamespace
                     ORDER BY k),
               ARRAY(SELECT pg_catalog.pg_opclass_is_visible(o.oid)
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     JOIN pg_catalog.pg_opclass o ON o.oid = i.indclass[k - 1]
                     ORDER BY k),
               ARRAY(SELECT coalesce(m.nspname::pg_catalog.text, '')
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_collation l ON l.oid = i.indcollation[k - 1]
                     LEFT JOIN pg_catalog.pg_namespace m ON m.oid = l.collnamespace
                     ORDER BY k),
               ARRAY(SELECT coalesce(pg_catalog.pg_collation_is_visible(l.oid), true)
                     FROM pg_catalog.generate_series(1, i.indnkeyatts) k
                     LEFT JOIN pg_catalog.pg_collation l ON l.oid = i.indcollation[k - 1]
                     ORDER BY k),
               ARRAY(SELECT m.nspname::pg_catalog.text
                     FROM pg_catalog.unnest(own.conexclop) WITH ORDINALITY e(op, ord)
                     JOIN pg_catalog.pg_operator o ON o.oid = e.op
                     JOIN pg_catalog.pg_namespace m ON m.oid = o.oprnamespace
                     ORDER BY e.ord),
               ARRAY(SELECT pg_catalog.pg_operator_is_visible(e.op) FROM pg_catalog.unnest(own.conexclop) WITH ORDINALITY e(op, ord) ORDER BY e.ord)
        FROM ROWS FROM (pg_catalog.unnest(@schemas), pg_catalog.unnest(@tables), pg_catalog.unnest(@names)) WITH ORDINALITY AS q(schema, tbl, name, ord)
        LEFT JOIN pg_catalog.pg_class t ON t.relname = q.tbl AND t.relkind IN ('r', 'p')
             AND CASE WHEN q.schema IS NULL THEN pg_catalog.pg_table_is_visible(t.oid) ELSE t.relnamespace = (SELECT n.oid FROM pg_catalog.pg_namespace n WHERE n.nspname = q.schema) END
        LEFT JOIN pg_catalog.pg_constraint named ON @constraints AND named.conrelid = t.oid AND named.conname = q.name
        LEFT JOIN pg_catalog.pg_class c ON c.relkind IN ('i', 'I')
             AND CASE WHEN @constraints THEN c.oid = named.conindid ELSE c.relname = q.name AND c.relnamespace = t.relnamespace END
        LEFT JOIN pg_catalog.pg_index i ON i.indexrelid = c.oid
        LEFT JOIN pg_catalog.pg_am am ON am.oid = c.relam
        LEFT JOIN pg_catalog.pg_constraint own
             ON CASE WHEN @constraints THEN own.oid = named.oid ELSE own.conindid = c.oid AND own.conrelid = i.indrelid AND own.contype IN ('p', 'u', 'x') END
        ORDER BY q.ord
        """;

    internal const string ShadowQuery =
        """
        SELECT (SELECT pg_catalog.format('CREATE TEMPORARY TABLE %I (%s) ON COMMIT DROP', t.relname,
                           pg_catalog.string_agg(pg_catalog.format('%I %s%s', a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod),
                               CASE WHEN a.attcollation <> 0 AND a.attcollation <> y.typcollation THEN ' COLLATE ' || a.attcollation::pg_catalog.regcollation ELSE '' END),
                               ', ' ORDER BY a.attnum))
                FROM pg_catalog.pg_attribute a
                JOIN pg_catalog.pg_type y ON y.oid = a.atttypid
                WHERE a.attrelid = t.oid AND a.attnum > 0 AND NOT a.attisdropped)
        FROM ROWS FROM (pg_catalog.unnest(@schemas), pg_catalog.unnest(@tables)) WITH ORDINALITY AS q(schema, tbl, ord)
        LEFT JOIN pg_catalog.pg_class t ON t.relname = q.tbl AND t.relkind IN ('r', 'p')
             AND CASE WHEN q.schema IS NULL THEN pg_catalog.pg_table_is_visible(t.oid) ELSE t.relnamespace = (SELECT n.oid FROM pg_catalog.pg_namespace n WHERE n.nspname = q.schema) END
        ORDER BY q.ord
        """;

    /// <summary>
    /// For each table, the statement that makes a temporary table of its name with its columns:
    /// their names, their types with their modifiers, and a collation of their own. Null for a
    /// table that is not there.
    /// </summary>
    /// <remarks>
    /// Written out from <c>pg_attribute</c> and not <c>LIKE</c>, which would need <c>SELECT</c> on
    /// the table and lock it (spike G). A generated column is a plain one there: what the server
    /// writes for an expression over it depends on its type alone. Ask before any such table is
    /// made: a temporary table hides the real one of its name from the session.
    /// </remarks>
    public static async Task<IReadOnlyList<string?>> ShadowTablesAsync(
        DbConnection connection, DbTransaction? transaction, IReadOnlyList<(string? Schema, string Table)> tables, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(UnderItsOwnSettings(ShadowQuery), (NpgsqlConnection)connection, (NpgsqlTransaction?)transaction);
        command.Parameters.Add(new NpgsqlParameter<string?[]>("schemas", [.. tables.Select(t => t.Schema)]));
        command.Parameters.Add(new NpgsqlParameter<string[]>("tables", [.. tables.Select(t => t.Table)]));

        List<string?> statements = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            statements.Add(reader.IsDBNull(0) ? null : reader.GetString(0));

        return statements;
    }

    /// <summary>
    /// What the catalog holds under each name: the index of that name in its table's schema, or,
    /// asked for constraints, the constraint of that name on its table with its index.
    /// </summary>
    /// <param name="connection">The connection, open.</param>
    /// <param name="transaction">The transaction the connection is in, or null.</param>
    /// <param name="asked">The table and the name of each object, in the order the answers come in.</param>
    /// <param name="constraints">True to look the names up as constraints of their tables, false as indexes.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static async Task<IReadOnlyList<PgCatalogAnswer>> ReadAsync(
        DbConnection connection,
        DbTransaction? transaction,
        IReadOnlyList<(string? Schema, string Table, string Name)> asked,
        bool constraints,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(UnderItsOwnSettings(Query), (NpgsqlConnection)connection, (NpgsqlTransaction?)transaction);
        command.Parameters.Add(new NpgsqlParameter<string?[]>("schemas", [.. asked.Select(a => a.Schema)]));
        command.Parameters.Add(new NpgsqlParameter<string[]>("tables", [.. asked.Select(a => a.Table)]));
        command.Parameters.Add(new NpgsqlParameter<string[]>("names", [.. asked.Select(a => a.Name)]));
        command.Parameters.Add(new NpgsqlParameter<bool>("constraints", constraints));

        List<PgCatalogAnswer> answers = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        // The first of the three statements answers with the settings it put aside.
        await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!reader.GetBoolean(0))
            {
                answers.Add(new PgCatalogAnswer(null, reader.IsDBNull(17) ? null : reader.GetString(17)));
                continue;
            }

            var keyCount = reader.GetInt32(7);
            var columns = reader.GetFieldValue<string[]>(8);
            var texts = reader.GetFieldValue<string[]>(9);
            var options = reader.GetFieldValue<int[]>(10);
            var classes = reader.GetFieldValue<string[]>(11);
            var classIsDefault = reader.GetFieldValue<bool?[]>(12);
            var collations = reader.GetFieldValue<string[]>(13);
            var collationIsTheColumns = reader.GetFieldValue<bool?[]>(14);
            var operators = reader.GetFieldValue<string[]>(20);
            var classOptions = reader.GetFieldValue<string[]>(21);
            var classSchemas = reader.GetFieldValue<string[]>(23);
            var classIsVisible = reader.GetFieldValue<bool[]>(24);
            var collationSchemas = reader.GetFieldValue<string[]>(25);
            var collationIsVisible = reader.GetFieldValue<bool[]>(26);
            var operatorSchemas = reader.GetFieldValue<string[]>(27);
            var operatorIsVisible = reader.GetFieldValue<bool[]>(28);

            answers.Add(new PgCatalogAnswer(
                new PgCatalogIndex(
                    reader.GetString(1),
                    reader.GetBoolean(2),
                    reader.GetString(3),
                    reader.GetBoolean(4),
                    reader.GetBoolean(5),
                    reader.GetBoolean(6),
                    [.. Enumerable.Range(0, keyCount).Select(k => new PgCatalogKey(
                        columns[k].Length == 0 ? null : columns[k],
                        texts[k],
                        // pg_index.indoption: the first bit is DESC, the second NULLS FIRST.
                        Descending: (options[k] & 1) != 0,
                        NullsFirst: (options[k] & 2) != 0,
                        classes[k],
                        classIsDefault[k],
                        collations[k].Length == 0 ? null : collations[k],
                        collationIsTheColumns[k],
                        k < operators.Length ? operators[k] : null,
                        classOptions[k].Length == 0 ? null : classOptions[k],
                        classSchemas[k],
                        classIsVisible[k],
                        collations[k].Length == 0 ? null : collationSchemas[k],
                        collationIsVisible[k],
                        k < operators.Length ? operatorSchemas[k] : null,
                        k >= operators.Length || operatorIsVisible[k]))],
                    [.. columns.Skip(keyCount)],
                    reader.IsDBNull(15) ? null : reader.GetString(15),
                    reader.GetFieldValue<string[]>(16),
                    reader.IsDBNull(17) ? null : reader.GetString(17),
                    reader.GetBoolean(18),
                    reader.GetBoolean(19),
                    PgCatalogFlag.Of(reader.GetFieldValue<string[,]>(22))),
                null));
        }

        return answers;
    }
}
