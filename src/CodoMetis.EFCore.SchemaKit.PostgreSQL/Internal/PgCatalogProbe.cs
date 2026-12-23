using System.Runtime.ExceptionServices;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// Compares what the model declares with what the catalog states, for an index and for an
/// exclusion constraint: the verifier's probe of this package's two kinds.
/// </summary>
/// <remarks>
/// <para>
/// It compares what the catalog states in columns of its own: whether the object is there, on
/// which table, its access method, uniqueness, each key that is a column with its order, its
/// operator class and its collation (each the one the search path finds under its name), the
/// parameters of a class, which no declaration states, the included columns, the storage
/// parameters, a condition where none is declared, a constraint's operators (each the one the
/// search path finds), when it is checked and whether the triggers it is checked through are
/// enabled, and whether the server maintains the index and checks rows by it. The last is a
/// handful of columns no statement changes by itself (<see cref="PgCatalogFlag" />), and of a
/// partitioned table it is read for each partition, whose rows its own copy holds (#593).
/// </para>
/// <para>
/// Which column of the catalog is compared, and why another is not, is a table the tests hold
/// (<c>CatalogColumns</c>): a column a new major of PostgreSQL brings fails it.
/// </para>
/// <para>
/// An expression and a condition are text in the catalog, written by the server in its own
/// form. An object that has one and agrees in everything else is compared through a shadow
/// (<see cref="PgShadow" />): the server writes the declared object too, and the two texts are
/// compared. Where no shadow can be made the object is <see cref="CatalogFinding.Unverifiable" />
/// with the reason: reported as present, a condition altered by hand would pass.
/// </para>
/// </remarks>
internal static class PgCatalogProbe
{
    /// <param name="indexes">The declared indexes.</param>
    /// <param name="context">The connection.</param>
    /// <param name="onTheShadow">The statements that create an index on the shadow of its table.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static Task<IReadOnlyList<CatalogFinding>> IndexesAsync(
        IReadOnlyList<PgIndexDescriptor> indexes, CatalogProbeContext context, Func<PgIndexDescriptor, IReadOnlyList<string>> onTheShadow, CancellationToken cancellationToken)
        => ProbeAsync(indexes, index => (index.Table.Schema?.Name, index.Table.Name.Name, index.Name.Name.Name), constraints: false, Compare, onTheShadow, context, cancellationToken);

    /// <inheritdoc cref="IndexesAsync" />
    public static Task<IReadOnlyList<CatalogFinding>> ExclusionsAsync(
        IReadOnlyList<PgExclusionDescriptor> constraints, CatalogProbeContext context, Func<PgExclusionDescriptor, IReadOnlyList<string>> onTheShadow, CancellationToken cancellationToken)
        => ProbeAsync(constraints, constraint => (constraint.Table.Schema?.Name, constraint.Table.Name.Name, constraint.Name.Name.Name), constraints: true, Compare, onTheShadow, context, cancellationToken);

    /// <summary>What comparing an object with the catalog's columns came to.</summary>
    /// <param name="Decided">The finding, where the columns decide it: missing, different, or present with nothing left to compare.</param>
    /// <param name="Found">The object as the catalog states it, where its text is still to compare.</param>
    /// <param name="Text">What is still to compare, in words: <c>its condition</c>.</param>
    /// <param name="NotRead">Why the object is not known to be the declared one although nothing differs, or null.</param>
    /// <param name="Judged">For each key, whether the columns decided it: a declared column's, which the text is not asked about again.</param>
    private sealed record Compared(CatalogFinding? Decided, PgCatalogIndex? Found, IReadOnlyList<string> Text, string? NotRead = null, IReadOnlyList<bool>? Judged = null);

    private static Task<IReadOnlyList<CatalogFinding>> ProbeAsync<TDescriptor>(
        IReadOnlyList<TDescriptor> declared,
        Func<TDescriptor, (string? Schema, string Table, string Name)> named,
        bool constraints,
        Func<TDescriptor, PgCatalogAnswer, Compared> compare,
        Func<TDescriptor, IReadOnlyList<string>> onTheShadow,
        CatalogProbeContext context,
        CancellationToken cancellationToken)
        => PgSession.InAsync((NpgsqlConnection)context.Connection, (NpgsqlTransaction?)context.Transaction, session => ProbeAsync(declared, named, constraints, compare, onTheShadow, session, context.MayWrite, cancellationToken), cancellationToken);

    private static async Task<IReadOnlyList<CatalogFinding>> ProbeAsync<TDescriptor>(
        IReadOnlyList<TDescriptor> declared,
        Func<TDescriptor, (string? Schema, string Table, string Name)> named,
        bool constraints,
        Func<TDescriptor, PgCatalogAnswer, Compared> compare,
        Func<TDescriptor, IReadOnlyList<string>> onTheShadow,
        PgSession session,
        bool mayWrite,
        CancellationToken cancellationToken)
    {
        var answers = await ReadAsync(session, [.. declared.Select(named)], constraints, cancellationToken).ConfigureAwait(false);
        if (answers.Denied is { } reason) return [.. declared.Select(CatalogFinding (_) => new CatalogFinding.Unverifiable(reason))];

        List<Compared> compared = [.. declared.Select((item, at) => compare(item, answers.Read[at]))];
        var findings = compared.Select(item => item.Decided).ToArray();

        // What is left is text: an expression or a condition of an object that agrees in
        // everything else. The server is asked what the declared one is, unless the caller
        // forbade the write that takes.
        List<int> open = [.. Enumerable.Range(0, declared.Count).Where(at => findings[at] is null)];
        if (open.Count == 0) return Known();

        if (!mayWrite)
        {
            foreach (var at in open) findings[at] = new CatalogFinding.Unverifiable(PgStrings.ShadowForbidden(Parts(compared[at].Text)));
            return Known();
        }

        var shadows = await PgShadow.ReadAsync(
            session,
            [.. open.Select(at => { var (schema, table, name) = named(declared[at]); return (schema, table, name, onTheShadow(declared[at])); })],
            constraints,
            cancellationToken).ConfigureAwait(false);

        for (var index = 0; index < open.Count; index++)
        {
            var (at, shadow) = (open[index], shadows[index]);
            findings[at] = shadow.Written is { } written
                ? Text(written, compared[at].Found!, compared[at].Judged!)
                : new CatalogFinding.Unverifiable(PgStrings.ShadowRefused(Parts(compared[at].Text), shadow.Step, shadow.SqlState ?? "", shadow.Refusal ?? ""));
        }

        return Known();

        // Present is said only of what was compared in full. An object that differs in nothing
        // and has a part nothing here could read is not known to be the declared one.
        CatalogFinding[] Known()
            => [.. findings.Select((finding, at) => finding is CatalogFinding.Present && compared[at].NotRead is { } reason ? new CatalogFinding.Unverifiable(reason) : finding!)];

        static string Parts(IReadOnlyList<string> text) => string.Join(" and ", text.Distinct());
    }

    /// <summary>
    /// The declared object as the server wrote it on the shadow, against the real one: each key,
    /// as a column or as the server's text, with its operator class and its collation, and the
    /// condition. Both are the server's own, read in one session, so equal objects are equal.
    /// A key the columns decided is passed over: the shadow has the collation the database's column
    /// has now, and the key is held to the one it has in the model (#594).
    /// </summary>
    private static CatalogFinding Text(PgCatalogIndex declared, PgCatalogIndex found, IReadOnlyList<bool> judged)
    {
        List<CatalogDifference> differences = [];

        var same = declared.Keys.Count == found.Keys.Count;
        for (var at = 0; same && at < found.Keys.Count; at++)
        {
            if (judged[at]) continue;
            var (written, held) = (declared.Keys[at], found.Keys[at]);

            same = string.Equals(written.Column, held.Column, StringComparison.Ordinal)
                   && string.Equals(written.Text, held.Text, StringComparison.Ordinal)
                   && string.Equals(written.OpClass, held.OpClass, StringComparison.Ordinal)
                   && string.Equals(written.OpClassSchema, held.OpClassSchema, StringComparison.Ordinal)
                   && string.Equals(written.Collation, held.Collation, StringComparison.Ordinal)
                   && string.Equals(written.CollationSchema, held.CollationSchema, StringComparison.Ordinal);
        }

        if (!same)
            differences.Add(new CatalogDifference("keys", List(declared.Keys.Select((key, at) => InFull(judged.ElementAtOrDefault(at) ? found.Keys[at] : key))), List(found.Keys.Select(InFull))));

        if (!string.Equals(declared.Condition, found.Condition, StringComparison.Ordinal))
            differences.Add(new CatalogDifference("condition", declared.Condition ?? "none", found.Condition ?? "none"));

        return differences.Count > 0 ? new CatalogFinding.Different([.. differences]) : new CatalogFinding.Present();

        // An expression with everything the catalog says of it: for one, nothing says which
        // class and which collation it has unasked, so both sides state theirs.
        static string InFull(PgCatalogKey key)
            => key.Column is not null
                ? Written(key)
                : $"({key.Text})" + (key.CollationText is { } collation and not "default" ? $" COLLATE {collation}" : "") + $" {key.OpClassText}" + Order(key.Descending, key.NullsFirst);
    }

    /// <summary>
    /// The catalog's answers, or why the role got none. Inside a transaction of the caller's the
    /// reading is a savepoint: a statement that fails ends a PostgreSQL transaction, and the
    /// caller's work must not go with it. That holds for every failure and not for the refusal
    /// alone: a timeout or a cancelled command the caller catches would leave the transaction
    /// answering 25P02 to whatever the caller does next. In a transaction of the reading's own
    /// there is nothing to go back to: it is rolled back as a whole.
    /// </summary>
    private static async Task<(IReadOnlyList<PgCatalogAnswer> Read, string? Denied)> ReadAsync(
        PgSession session, IReadOnlyList<(string? Schema, string Table, string Name)> asked, bool constraints, CancellationToken cancellationToken)
    {
        IReadOnlyList<PgCatalogAnswer> read = [];
        async Task Read() => read = await PgCatalog.ReadAsync(session.Connection, session.Transaction, asked, constraints, cancellationToken).ConfigureAwait(false);

        PostgresException? refused = null;
        if (session.InTheCallers)
        {
            refused = await PgSavepoint.UndoneAsync(session, "schemakit_verify", Read, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            try
            {
                await Read().ConfigureAwait(false);
            }
            catch (PostgresException thrown) when (thrown.SqlState == PgCatalog.InsufficientPrivilege)
            {
                refused = thrown;
            }
        }

        switch (refused)
        {
            case null:                                             return (read, null);
            case { SqlState: PgCatalog.InsufficientPrivilege }:    return ([], PgStrings.CatalogNotReadable(refused.MessageText));
            default:                                               ExceptionDispatchInfo.Throw(refused); return default;
        }
    }

    // What both kinds have in common, so that a key is compared one way.
    private readonly record struct DeclaredKey(
        SqlFragment Target, string? Collation, string? OpClass, bool Descending, bool NullsFirst, string? Operator, string? CollationSchema = null, string? OpClassSchema = null,
        // The collation the key has without a statement naming it: its column's own in the model (#594).
        string? CollationInTheModel = null);

    private static Compared Compare(PgIndexDescriptor declared, PgCatalogAnswer answer)
    {
        if (answer.Index is not { } found) return new Compared(new CatalogFinding.Missing(), null, []);

        List<CatalogDifference> differences = [];
        List<string> notCompared = [];

        // A name is taken once in a schema: an index of this name on another table is what
        // stands where the declared one would.
        if (!found.IsOnTheTable) differences.Add(new CatalogDifference("table", declared.Table.ToString(), found.Table));

        // A constraint's own index has the columns of the declared one and is another object:
        // DROP INDEX is refused for it.
        if (found.ConstraintType is { } type) differences.Add(new CatalogDifference("kind", "an index", $"the index of {ConstraintWord(type)}"));

        Shared(
            constraint: null,
            declared.Method.Name,
            [.. declared.Keys.Select(key => new DeclaredKey(
                key.Target, key.Collation?.Name, key.OpClass?.Name, key.Descending, key.NullsFirst, null, key.CollationSchema?.Name, key.OpClassSchema?.Name, key.CollationInTheModel.Value?.Name))],
            declared.Where,
            found,
            differences,
            notCompared);

        if (declared.IsUnique != found.IsUnique)
            differences.Add(new CatalogDifference("uniqueness", Unique(declared.IsUnique), Unique(found.IsUnique)));
        if (declared.NullsNotDistinct != found.NullsNotDistinct)
            differences.Add(new CatalogDifference("nulls", Nulls(declared.NullsNotDistinct), Nulls(found.NullsNotDistinct)));

        List<string> include = [.. declared.Include.Select(ColumnOf)];
        if (!include.SequenceEqual(found.Included, StringComparer.Ordinal))
            differences.Add(new CatalogDifference("included columns", List(include), List(found.Included)));

        var notRead = StorageParameters(declared.Parameters.ToDictionary(parameter => parameter.Name.Name, parameter => parameter.Value.ToString(), StringComparer.Ordinal), found, differences);

        return Finding(differences, notCompared, found, declared.Keys.Select(key => key.Target), notRead);

        static string Unique(bool unique) => unique ? "unique" : "not unique";
        static string Nulls(bool notDistinct) => notDistinct ? "not distinct" : "distinct";
    }

    private static Compared Compare(PgExclusionDescriptor declared, PgCatalogAnswer answer)
    {
        if (answer.ConstraintWithoutIndex is { } other)
            return new Compared(new CatalogFinding.Different([new CatalogDifference("kind", "an exclusion constraint", ConstraintWord(other))]), null, []);
        if (answer.Index is not { } found) return new Compared(new CatalogFinding.Missing(), null, []);

        List<CatalogDifference> differences = [];
        List<string> notCompared = [];

        if (found.ConstraintType != "x")
            differences.Add(new CatalogDifference("kind", "an exclusion constraint", ConstraintWord(found.ConstraintType ?? "")));

        Shared(
            constraint: "x",
            declared.Method.Name,
            [.. declared.Elements.Select(element => new DeclaredKey(
                element.Target, null, null, false, false, element.Operator.Token, CollationInTheModel: element.CollationInTheModel.Value?.Name))],
            declared.Where,
            found,
            differences,
            notCompared);

        // A declaration states neither for a constraint, so its index has none: one that has
        // is not the constraint a new database gets.
        if (found.Included.Count > 0)
            differences.Add(new CatalogDifference("included columns", "none", List(found.Included)));
        StorageParameters([], found, differences);

        var (deferrable, deferred) = (declared.Deferral.IsDeferrable, declared.Deferral.IsInitiallyDeferred);
        if (deferrable != found.IsDeferrable || deferred != found.IsDeferred)
            differences.Add(new CatalogDifference("deferral", Deferral(deferrable, deferred), Deferral(found.IsDeferrable, found.IsDeferred)));

        // A deferrable constraint is checked through triggers of its own. One a restore with
        // --disable-triggers or ALTER TABLE … DISABLE TRIGGER ALL left disabled checks nothing,
        // while every column above says what it said (issue 293). A trigger that fires on a
        // replica alone does not fire in a session as it is. Always and on the origin are both
        // what a new database has.
        foreach (var off in found.Flags.Where(flag => flag.Column == "tgenabled").DistinctBy(flag => (flag.Partition, flag.Held)))
            differences.Add(new CatalogDifference("trigger", "enabled", off.On(off.Held switch
            {
                "R"    => "enabled on a replica only",
                "none" => "not there",
                _      => "disabled",
            })));

        return Finding(differences, notCompared, found, declared.Elements.Select(element => element.Target));

        static string Deferral(bool deferrable, bool deferred) => (deferrable, deferred) switch
        {
            (_, true)     => "deferrable, initially deferred",
            (true, false) => "deferrable",
            _             => "not deferrable",
        };
    }

    /// <summary>
    /// The storage parameters of the index and of each partition's copy, whose own the server does
    /// not compare when it takes an index of the partition's for one. The answer is why some of them
    /// were not compared, or null.
    /// </summary>
    /// <remarks>
    /// A parameter is compared by what the server reads its text as, which is not always what the
    /// text looks like: fillfactor=070 is 56 (issue 295). A text the server took and nothing here
    /// reads is no difference and no agreement.
    /// </remarks>
    private static string? StorageParameters(Dictionary<string, string> declared, PgCatalogIndex found, List<CatalogDifference> differences)
    {
        List<string> notRead = [];
        Compare(found.Options, on: null);
        foreach (var copy in found.Flags.Where(flag => flag.Column == "reloptions"))
            Compare(copy.Held.Split(',', StringSplitOptions.RemoveEmptyEntries), copy);

        return notRead.Count > 0 ? PgStrings.StorageParameterNotRead(List(notRead.Distinct().Order(StringComparer.Ordinal))) : null;

        void Compare(IEnumerable<string> written, PgCatalogFlag? on)
        {
            var options = written.Select(Option).ToDictionary(option => option.Name, option => option.Value, StringComparer.Ordinal);
            var differ = declared.Count != options.Count
                         || declared.Any(parameter => !options.TryGetValue(parameter.Key, out var held)
                                                      || (PgStorageParameters.Read(parameter.Key, held) is { } read && read != PgStorageParameters.Read(parameter.Key, parameter.Value)));
            if (differ)
                differences.Add(new CatalogDifference("storage parameters", Parameters(declared), on is null ? Parameters(options) : on.On(Parameters(options))));

            notRead.AddRange(options.Where(option => PgStorageParameters.Read(option.Key, option.Value) is null).Select(option => $"{option.Key}={option.Value}"));
        }
    }

    private static void Shared(
        string? constraint, string method, List<DeclaredKey> keys, SqlFragment where, PgCatalogIndex found, List<CatalogDifference> differences, List<string> notCompared)
    {
        if (!string.Equals(method, found.Method, StringComparison.Ordinal))
            differences.Add(new CatalogDifference("access method", method, found.Method));

        // A key is the same when it reads the same column in the same order, under the operator
        // class and the collation it states, or, stating none, under the ones PostgreSQL takes
        // unasked. A declared column is a column to the server too. What a declared expression
        // is, only the server says: SQL written by hand that is one column in parentheses is a
        // column in the catalog, as 5.x's indexes on such SQL are. So an expression is left to
        // the comparison of text, whatever the catalog has in its place.
        //
        // An index takes its column's collation unasked, and follows the column when that is
        // altered by hand. So a key that names none is held to the collation its column has in the
        // model, where the model says one, and not to the column the database has (#594).
        var same = keys.Count == found.Keys.Count;
        var otherCollation = -1;
        for (var at = 0; same && at < keys.Count; at++)
        {
            var (key, held) = (keys[at], found.Keys[at]);
            if (key.Target.IsColumn && !string.Equals(ColumnOf(key.Target), held.Column, StringComparison.Ordinal)) same = false;
            else if (key.Descending != held.Descending || key.NullsFirst != held.NullsFirst) same = false;
            else if (key.Operator is not null && !(held.OperatorIsVisible && string.Equals(key.Operator, held.Operator, StringComparison.Ordinal))) same = false;
            else if (key.Target.IsColumn)
            {
                // A class or a collation the declaration names with its schema is the one in that
                // schema, and one it names without is the one the search path finds (#212).
                if (key.OpClass is { } opClass ? !held.IsOpClass(opClass, key.OpClassSchema) : held.OpClassIsDefault != true) same = false;
                else if (key.Collation is { } collation) same = held.IsCollation(collation, key.CollationSchema);
                else if (key.CollationInTheModel is { } own) (same, otherCollation) = held.IsCollation(own, null) ? (true, -1) : (false, at);
                else same = held.CollationIsTheColumns == true;
            }
            else
            {
                notCompared.Add(keys.Count == 1 ? "its expression" : $"the expression of its key {at + 1}");
            }
        }

        if (!same)
            differences.Add(new CatalogDifference(
                "keys",
                List(keys.Select((key, at) => Written(at == otherCollation ? key with { Collation = key.CollationInTheModel } : key))),
                List(found.Keys.Select((key, at) => Written(at == otherCollation ? key with { CollationIsTheColumns = false } : key)))));

        // A declaration states no parameter of an operator class, so one that is there was set by
        // hand: gist_trgm_ops (siglen = 64) is another index than the one a new database gets
        // (issue 293). The catalog keeps them on the index's own columns, apart from its classes.
        if (found.Keys.Any(key => key.OpClassOptions is not null))
            differences.Add(new CatalogDifference(
                "operator class parameters",
                "none",
                List(found.Keys.Select((key, at) => (key, at)).Where(item => item.key.OpClassOptions is not null)
                    .Select(item => found.Keys.Count == 1 ? item.key.OpClassOptions! : $"key {item.at + 1}: {item.key.OpClassOptions}"))));

        // A condition nobody declared is a difference. A declared one is text, and so is the
        // absence of one: the server keeps no condition that is always true, so whether the
        // declared one leaves any is its to say (#595).
        if (!where.IsEmpty)
            notCompared.Add("its condition");
        else if (found.Condition is not null)
            differences.Add(new CatalogDifference("condition", "none", found.Condition));

        // An index a concurrent build left unfinished: no query uses it, and a unique one checks
        // nothing. What else such an index is not says no more, nor what the index of another kind
        // of object is not.
        if (!found.IsValid)
            differences.Add(new CatalogDifference("validity", "valid", "invalid"));
        else if (found.ConstraintType == constraint)
            Flags([.. found.Flags.Where(flag => flag.Column is not ("tgenabled" or "reloptions"))], differences);
    }

    /// <summary>
    /// The columns of the catalog that are not what the server creates, as one difference: each
    /// under its own name, since nothing but an <c>UPDATE</c> of the catalog changes most of them.
    /// </summary>
    internal static void Flags(IReadOnlyList<PgCatalogFlag> flags, List<CatalogDifference> differences)
    {
        if (flags.Count > 0)
            differences.Add(new CatalogDifference(
                "catalog",
                List(flags.Select(flag => $"{flag.Column}={flag.Created}").Distinct()),
                List(flags.Select(flag => flag.On($"{flag.Column}={flag.Held}")).Distinct())));
    }

    // A difference in a column of the catalog decides, whatever the text says: no shadow is
    // made for an object that is known to be another one.
    private static Compared Finding(List<CatalogDifference> differences, List<string> notCompared, PgCatalogIndex found, IEnumerable<SqlFragment> keys, string? notRead = null)
        => differences.Count > 0 ? new Compared(new CatalogFinding.Different([.. differences]), null, [])
            : notCompared.Count > 0 ? new Compared(null, found, notCompared, notRead, [.. keys.Select(key => key.IsColumn)])
            : new Compared(new CatalogFinding.Present(), null, [], notRead);

    /// <summary>The name of the column a fragment is, as the catalog has it: without delimiters.</summary>
    private static string ColumnOf(SqlFragment column)
        => column.Dependencies.OfType<Dependency.Column>().Single().Name.Name;

    // Each side in one form, so that the two can be read against each other: the key, then its
    // collation, its class and its order where they are not what PostgreSQL has anyway.
    private static string Written(DeclaredKey key)
        => (key.Target.IsColumn ? ColumnOf(key.Target) : $"({key.Target})")
           + (key.Collation is { } collation ? $" COLLATE {Qualified(key.CollationSchema, collation)}" : "")
           + (key.OpClass is { } opClass ? $" {Qualified(key.OpClassSchema, opClass)}" : "")
           + Order(key.Descending, key.NullsFirst)
           + (key.Operator is { } op ? $" WITH {op}" : "");

    private static string Written(PgCatalogKey key)
        => (key.Column ?? $"({key.Text})")
           + (key.CollationIsTheColumns == false && key.CollationText is { } collation ? $" COLLATE {collation}" : "")
           + (key.OpClassWritten is { } opClass ? $" {opClass}" : "")
           + Order(key.Descending, key.NullsFirst)
           + (key.OperatorText is { } op ? $" WITH {op}" : "");

    private static string Qualified(string? schema, string name) => schema is null ? name : $"{schema}.{name}";

    private static string Order(bool descending, bool nullsFirst) => (descending, nullsFirst) switch
    {
        (false, false) => "",
        (false, true)  => " NULLS FIRST",
        (true, true)   => " DESC",
        (true, false)  => " DESC NULLS LAST",
    };

    private static string List(IEnumerable<string> items) => string.Join(", ", items) is { Length: > 0 } list ? list : "none";

    private static string Parameters(Dictionary<string, string> parameters)
        => List(parameters.OrderBy(parameter => parameter.Key, StringComparer.Ordinal).Select(parameter => PgStorageParameters.Shown(parameter.Key, parameter.Value)));

    private static (string Name, string Value) Option(string option)
    {
        var equals = option.IndexOf('=');
        return equals < 0 ? (option, "") : (option[..equals], option[(equals + 1)..]);
    }

    private static string ConstraintWord(string type) => type switch
    {
        "p" => "a primary key",
        "u" => "a unique constraint",
        "x" => "an exclusion constraint",
        "c" => "a check constraint",
        "f" => "a foreign key",
        "n" => "a not-null constraint",
        _   => $"a constraint of type '{type}'",
    };
}
