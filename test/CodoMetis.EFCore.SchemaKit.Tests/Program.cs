using CodoMetis.EFCore.SchemaKit.Tests.Translation;

namespace CodoMetis.EFCore.SchemaKit.Tests;

/// <summary>What this assembly does when it is started and not loaded by a test host: a test that needs another process starts it.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args is not [HashOrderTests.InAnotherProcess]) return 1;

        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.Out.Write(HashOrderTests.AsThisProcessHasThem());
        return 0;
    }
}
