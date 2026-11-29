using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What <see cref="PgSession" /> takes Npgsql's refusal to begin a transaction for. The refusal
/// inside a transaction has no type of its own, so the connection's state is what tells it from
/// the two others of the same type. The one that needs no server is here; the reader's and the
/// transactions themselves are in <c>PgShadowLiveTests</c>.
/// </summary>
[TestClass]
public sealed class PgSessionTests
{
    /// <summary>
    /// A connection that is not open is in no transaction: Npgsql's refusal leaves as it is,
    /// and nothing is done as if the caller had a transaction there.
    /// </summary>
    [TestMethod]
    public async Task A_closed_connection_is_not_taken_to_be_in_a_transaction()
    {
        await using var connection = new NpgsqlConnection("Host=localhost;Database=never_opened");
        var worked = false;

        var refused = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => PgSession.InAsync(connection, null, _ => { worked = true; return Task.FromResult(0); }, CancellationToken.None));

        StringAssert.Contains(refused.Message, "not open");
        Assert.IsFalse(worked);
    }
}
