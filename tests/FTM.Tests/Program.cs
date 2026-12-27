using System;

namespace QuickSave.Tests;

internal static class Program
{
    private static int Main()
    {
        int passed = 0;
        int failed = 0;
        Action<string, Action> run = (name, test) =>
        {
            try
            {
                test();
                passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL " + name + ": " + ex);
            }
        };
        FtmIntegrationEngineTests.Register(run);
        FtmReflectionContractTests.Register(run);

        Console.WriteLine("FTM isolated tests: passed=" + passed + ", failed=" + failed);
        return failed == 0 ? 0 : 1;
    }
}
