using System.Linq.Expressions;
using System.Net;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>A text under object beside a type whose kind nobody says (#636).</summary>
internal static class Group13
{
    private sealed class Blob : IRow
    {
        public int Id { get; set; }
        public byte[] Bytes { get; set; } = [];
    }

    private sealed class Host : IRow
    {
        public int Id { get; set; }
        public IPAddress Ip { get; set; } = IPAddress.None;
        public int[] Numbers { get; set; } = [];
    }

    public static void Run()
    {
        foreach (var server in Server.All)
            Conditions.Ask<Blob>(server, "the first cell, (object)byte[] == (object)\"A\"", (_, _) => { }, x => (object)x.Bytes == (object)"A", () => [new() { Bytes = [65] }, new() { Bytes = [66] }]);

        foreach (var server in Server.Postgres)
        {
            void Ask(string cell, Expression<Func<Host, bool>> condition)
                => Conditions.Ask<Host>(server, cell, (_, _) => { }, condition, () => [new() { Ip = IPAddress.Loopback, Numbers = [1] }, new() { Ip = IPAddress.Any, Numbers = [2] }]);

            Ask("(object)IPAddress == (object)\"127.0.0.1\"", x => (object)x.Ip == (object)"127.0.0.1");
            Ask("(object)int[] != (object)\"{1}\"", x => (object)x.Numbers != (object)"{1}");
        }
    }
}
