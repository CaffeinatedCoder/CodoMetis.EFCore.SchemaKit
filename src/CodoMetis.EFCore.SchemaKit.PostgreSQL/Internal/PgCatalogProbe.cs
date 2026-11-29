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
/// operator class and its collation, the included columns, the storage parameters, whether a
/// condition is there at all, a constraint's operators and when it is checked, and whether the
/// index is valid.
/// </para>
/// <para>
/// An expression and a condition are text in the catalog, written by the server in its own
/// form, and that text is not compared here (issue 255). An object that has one and agrees in
/// everything else is <see cref="CatalogFinding.Unverifiable" /> with the part named: reported
/// as present, a condition altered by hand would pass.
/// </para>
/// </remarks>
internal static class PgCatalogProbe
{
    public static async Task<IReadOnlyList<CatalogFinding>> IndexesAsync(IReadOnlyList<PgIndexDescriptor> indexes, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        var answers = await ReadAsync(context, [.. indexes.Select(index => (index.Table.Schema?.Name, index.Table.Name.Name, index.Name.Name.Name))], constraints: false, cancellationToken).ConfigureAwait(false);
        return answers.Denied is { } reason
            ? [.. indexes.Select(CatalogFinding (_) => new CatalogFinding.Unverifiable(reason))]
            : [.. indexes.Select((index, at) => Compare(index, answers.Read[at]))];
    }

    public static async Task<IReadOnlyList<CatalogFinding>> ExclusionsAsync(IReadOnlyList<PgExclusionDescriptor> constraints, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        var answers = await ReadAsync(context, [.. constraints.Select(constraint => (constraint.Table.Schema?.Name, constraint.Table.Name.Name, constraint.Name.Name.Name))], constraints: true, cancellationToken).ConfigureAwait(false);
        return answers.Denied is { } reason
            ? [.. constraints.Select(CatalogFinding (_) => new CatalogFinding.Unverifiable(reason))]
            : [.. constraints.Select((constraint, at) => Compare(constraint, answers.Read[at]))];
    }

    /// <summary>
    /// The catalog's answers, or why the role got none. Inside a transaction of the caller's the
    /// reading is a savepoint: a statement that fails ends a PostgreSQL transaction, and the
    /// caller's work must not go with it. That holds for every failure and not for the refusal
    /// alone: a timeout or a cancelled command the caller catches would leave the transaction
    /// answering 25P02 to whatever the caller does next.
    /// </summary>
    private static async Task<(IReadOnlyList<PgCatalogAnswer> Read, string? Denied)> ReadAsync(
        CatalogProbeContext context, IReadOnlyList<(string? Schema, string Table, string Name)> asked, bool constraints, CancellationToken cancellationToken)
    {
        const string savepoint = "schemakit_verify";
        var transaction = (NpgsqlTransaction?)context.Transaction;
        if (transaction is not null) await transaction.SaveAsync(savepoint, cancellationToken).ConfigureAwait(false);

        try
        {
            var read = await PgCatalog.ReadAsync(context.Connection, transaction, asked, constraints, cancellationToken).ConfigureAwait(false);
            if (transaction is not null) await transaction.ReleaseAsync(savepoint, cancellationToken).ConfigureAwait(false);
            return (read, null);
        }
        catch (Exception failure)
        {
            // Not with the caller's token: it may be what failed the read, and the transaction
            // is to be left usable all the same.
            if (transaction is not null)
            {
                await transaction.RollbackAsync(savepoint, CancellationToken.None).ConfigureAwait(false);
                await transaction.ReleaseAsync(savepoint, CancellationToken.None).ConfigureAwait(false);
            }

            if (failure is PostgresException { SqlState: PgCatalog.InsufficientPrivilege } refused)
                return ([], PgStrings.CatalogNotReadable(refused.MessageText));

            throw;
        }
    }

    // What both kinds have in common, so that a key is compared one way.
    private readonly record struct DeclaredKey(SqlFragment Target, string? Collation, string? OpClass, bool Descending, bool NullsFirst, string? Operator);

    private static CatalogFinding Compare(PgIndexDescriptor declared, PgCatalogAnswer answer)
    {
        if (answer.Index is not { } found) return new CatalogFinding.Missing();

        List<CatalogDifference> differences = [];
        List<string> notCompared = [];

        // A name is taken once in a schema: an index of this name on another table is what
        // stands where the declared one would.
        if (!found.IsOnTheTable) differences.Add(new CatalogDifference("table", declared.Table.ToString(), found.Table));

        // A constraint's own index has the columns of the declared one and is another object:
        // DROP INDEX is refused for it.
        if (found.ConstraintType is { } type) differences.Add(new CatalogDifference("kind", "an index", $"the index of {ConstraintWord(type)}"));

        Shared(
            declared.Method.Name,
            [.. declared.Keys.Select(key => new DeclaredKey(key.Target, key.Collation?.Name, key.OpClass?.Name, key.Descending, key.NullsFirst, null))],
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

        var parameters = declared.Parameters.ToDictionary(parameter => parameter.Name.Name, parameter => Meaning(parameter.Name.Name, parameter.Value.ToString()), StringComparer.Ordinal);
        var options = found.Options.Select(Option).ToDictionary(option => option.Name, option => Meaning(option.Name, option.Value), StringComparer.Ordinal);
        if (parameters.Count != options.Count || parameters.Any(parameter => !options.TryGetValue(parameter.Key, out var value) || value != parameter.Value))
            differences.Add(new CatalogDifference("storage parameters", Parameters(parameters), Parameters(options)));

        return Finding(differences, notCompared);

        static string Unique(bool unique) => unique ? "unique" : "not unique";
        static string Nulls(bool notDistinct) => notDistinct ? "not distinct" : "distinct";
    }

    private static CatalogFinding Compare(PgExclusionDescriptor declared, PgCatalogAnswer answer)
    {
        if (answer.ConstraintWithoutIndex is { } other)
            return new CatalogFinding.Different([new CatalogDifference("kind", "an exclusion constraint", ConstraintWord(other))]);
        if (answer.Index is not { } found) return new CatalogFinding.Missing();

        List<CatalogDifference> differences = [];
        List<string> notCompared = [];

        if (found.ConstraintType != "x")
            differences.Add(new CatalogDifference("kind", "an exclusion constraint", ConstraintWord(found.ConstraintType ?? "")));

        Shared(
            declared.Method.Name,
            [.. declared.Elements.Select(element => new DeclaredKey(element.Target, null, null, false, false, element.Operator.Token))],
            declared.Where,
            found,
            differences,
            notCompared);

        // A declaration states neither for a constraint, so its index has none: one that has
        // is not the constraint a new database gets.
        if (found.Included.Count > 0)
            differences.Add(new CatalogDifference("included columns", "none", List(found.Included)));
        if (found.Options.Count > 0)
            differences.Add(new CatalogDifference("storage parameters", "none", Parameters(found.Options.Select(Option).ToDictionary(option => option.Name, option => Meaning(option.Name, option.Value), StringComparer.Ordinal))));

        var (deferrable, deferred) = (declared.Deferral.IsDeferrable, declared.Deferral.IsInitiallyDeferred);
        if (deferrable != found.IsDeferrable || deferred != found.IsDeferred)
            differences.Add(new CatalogDifference("deferral", Deferral(deferrable, deferred), Deferral(found.IsDeferrable, found.IsDeferred)));

        return Finding(differences, notCompared);

        static string Deferral(bool deferrable, bool deferred) => (deferrable, deferred) switch
        {
            (_, true)     => "deferrable, initially deferred",
            (true, false) => "deferrable",
            _             => "not deferrable",
        };
    }

    private static void Shared(
        string method, List<DeclaredKey> keys, SqlFragment where, PgCatalogIndex found, List<CatalogDifference> differences, List<string> notCompared)
    {
        if (!string.Equals(method, found.Method, StringComparison.Ordinal))
            differences.Add(new CatalogDifference("access method", method, found.Method));

        // A key is the same when it reads the same column in the same order, under the operator
        // class and the collation it states, or, stating none, under the ones PostgreSQL takes
        // unasked. A declared column is a column to the server too. What a declared expression
        // is, only the server says: SQL written by hand that is one column in parentheses is a
        // column in the catalog, as 5.x's indexes on such SQL are. So an expression is left
        // uncompared, whatever the catalog has in its place, and never taken for a difference.
        var same = keys.Count == found.Keys.Count;
        for (var at = 0; same && at < keys.Count; at++)
        {
            var (key, held) = (keys[at], found.Keys[at]);
            if (key.Target.IsColumn && !string.Equals(ColumnOf(key.Target), held.Column, StringComparison.Ordinal)) same = false;
            else if (key.Descending != held.Descending || key.NullsFirst != held.NullsFirst) same = false;
            else if (key.Operator is not null && !string.Equals(key.Operator, held.Operator, StringComparison.Ordinal)) same = false;
            else if (key.Target.IsColumn)
            {
                if (key.OpClass is { } opClass ? !string.Equals(opClass, held.OpClass, StringComparison.Ordinal) : held.OpClassIsDefault != true) same = false;
                else if (key.Collation is { } collation ? !string.Equals(collation, held.Collation, StringComparison.Ordinal) : held.CollationIsTheColumns != true) same = false;
            }
            else
            {
                notCompared.Add(keys.Count == 1 ? "its expression" : $"the expression of its key {at + 1}");
            }
        }

        if (!same)
            differences.Add(new CatalogDifference("keys", List(keys.Select(Written)), List(found.Keys.Select(Written))));

        // Whether there is a condition is a column of the catalog; what it says is text.
        if (where.IsEmpty != found.Condition is null)
            differences.Add(new CatalogDifference("condition", where.IsEmpty ? "none" : where.ToString(), found.Condition ?? "none"));
        else if (found.Condition is not null)
            notCompared.Add("its condition");

        // An index a concurrent build left unfinished: no query uses it, and a unique one checks nothing.
        if (!found.IsValid)
            differences.Add(new CatalogDifference("validity", "valid", "invalid"));
    }

    private static CatalogFinding Finding(List<CatalogDifference> differences, List<string> notCompared)
        => differences.Count > 0 ? new CatalogFinding.Different([.. differences])
            : notCompared.Count > 0 ? new CatalogFinding.Unverifiable(PgStrings.TextNotCompared(string.Join(" and ", notCompared.Distinct())))
            : new CatalogFinding.Present();

    /// <summary>The name of the column a fragment is, as the catalog has it: without delimiters.</summary>
    private static string ColumnOf(SqlFragment column)
        => column.Dependencies.OfType<Dependency.Column>().Single().Name.Name;

    // Each side in one form, so that the two can be read against each other: the key, then its
    // collation, its class and its order where they are not what PostgreSQL has anyway.
    private static string Written(DeclaredKey key)
        => (key.Target.IsColumn ? ColumnOf(key.Target) : $"({key.Target})")
           + (key.Collation is { } collation ? $" COLLATE {collation}" : "")
           + (key.OpClass is { } opClass ? $" {opClass}" : "")
           + Order(key.Descending, key.NullsFirst)
           + (key.Operator is { } op ? $" WITH {op}" : "");

    private static string Written(PgCatalogKey key)
        => (key.Column ?? $"({key.Text})")
           + (key.CollationIsTheColumns == false && key.Collation is { } collation ? $" COLLATE {collation}" : "")
           + (key.OpClassIsDefault == false ? $" {key.OpClass}" : "")
           + Order(key.Descending, key.NullsFirst)
           + (key.Operator is { } op ? $" WITH {op}" : "");

    private static string Order(bool descending, bool nullsFirst) => (descending, nullsFirst) switch
    {
        (false, false) => "",
        (false, true)  => " NULLS FIRST",
        (true, true)   => " DESC",
        (true, false)  => " DESC NULLS LAST",
    };

    private static string List(IEnumerable<string> items) => string.Join(", ", items) is { Length: > 0 } list ? list : "none";

    private static string Parameters(Dictionary<string, string> parameters)
        => List(parameters.OrderBy(parameter => parameter.Key, StringComparer.Ordinal).Select(parameter => $"{parameter.Key}={parameter.Value}"));

    private static (string Name, string Value) Option(string option)
    {
        var equals = option.IndexOf('=');
        return equals < 0 ? (option, "") : (option[..equals], option[(equals + 1)..]);
    }

    // The parameters PostgreSQL reads as a boolean, which the catalog keeps as they were
    // written: 5.x wrote deduplicate_items=false where this package writes off.
    private static readonly HashSet<string> Flags = ["deduplicate_items", "fastupdate", "autosummarize"];

    private static string Meaning(string name, string value)
    {
        var text = value.Trim().ToLowerInvariant();
        if (Flags.Contains(name))
        {
            return text switch
            {
                "on" or "true" or "yes" or "1"  => "on",
                "off" or "false" or "no" or "0" => "off",
                _                               => text,
            };
        }

        return long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : text;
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
