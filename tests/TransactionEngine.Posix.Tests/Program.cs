using QuickSave.Transaction;

string root = Path.Combine(Path.GetTempPath(), "quicksave-posix-probe-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    TransactionCapabilities capabilities = PosixStorageCapabilityProbe.Probe(root);
    Console.WriteLine($"AtomicSameVolumeMoves={capabilities.AtomicSameVolumeMoves}");
    Console.WriteLine($"DurableFileWrites={capabilities.DurableFileWrites}");
    Console.WriteLine($"DurableDirectoryMetadata={capabilities.DurableDirectoryMetadata}");
    Console.WriteLine($"ExclusiveWriterLock={capabilities.ExclusiveWriterLock}");
    Console.WriteLine($"NoFollowPathResolution={capabilities.NoFollowPathResolution}");
    if (!capabilities.IsSufficient)
    {
        Console.Error.WriteLine("POSIX capability probe did not establish all required primitives.");
        Environment.ExitCode = 1;
    }
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}
