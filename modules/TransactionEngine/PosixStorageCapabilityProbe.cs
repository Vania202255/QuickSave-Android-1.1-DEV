using System.Runtime.InteropServices;
using System.Text;

namespace QuickSave.Transaction;

/// <summary>
/// Non-destructive runtime probe for the POSIX primitives required by a durable transaction
/// store. A PASS proves only that the primitives are callable on this filesystem; it does not
/// prove power-loss behavior of the device or replace end-to-end store tests.
/// </summary>
public static class PosixStorageCapabilityProbe
{
    private const int AtFdcwd = -100;
    private const int ORdonly = 0;
    private const int OWronly = 1;
    private const int OCreat = 0x40;
    private const int OExcl = 0x80;
    private const int ODirectory = 0x10000;
    private const int ONofollow = 0x20000;
    private const int OCloexec = 0x80000;
    private const int LockExclusive = 2;
    private const int LockNonBlocking = 4;
    private const int RenameNoReplace = 1;
    private const int EExist = 17;
    private const int ELoop = 40;
    private const int EWouldBlock = 11;

    public static TransactionCapabilities Probe(string privateRoot)
    {
        if (string.IsNullOrWhiteSpace(privateRoot))
            throw new ArgumentException("Private storage root is required.", nameof(privateRoot));

        string root = Path.GetFullPath(privateRoot);
        Directory.CreateDirectory(root);
        RejectReparsePoint(root);

        int rootFd = Native.open(root, ORdonly | ODirectory | OCloexec | ONofollow);
        if (rootFd < 0)
            return MissingAll();

        string probeName = ".qst-probe-" + Guid.NewGuid().ToString("N");
        int probeFd = -1;
        bool atomicMoves = false;
        bool durableFiles = false;
        bool durableDirectories = false;
        bool exclusiveLock = false;
        bool noFollow = false;

        try
        {
            if (Native.mkdirat(rootFd, probeName, 0x1C0) != 0)
                return MissingAll();

            probeFd = Native.openat(rootFd, probeName, ORdonly | ODirectory | OCloexec | ONofollow);
            if (probeFd < 0)
                return MissingAll();

            int fileFd = Native.openat(probeFd, "durable.bin",
                OWronly | OCreat | OExcl | OCloexec | ONofollow, 0x180);
            if (fileFd >= 0)
            {
                byte[] bytes = Encoding.UTF8.GetBytes("transaction-store-probe");
                long written = Native.write(fileFd, bytes, (nuint)bytes.Length);
                durableFiles = written == bytes.Length && Native.fsync(fileFd) == 0;
                Native.close(fileFd);
            }

            durableDirectories = Native.fsync(probeFd) == 0 && Native.fsync(rootFd) == 0;

            bool fromCreated = Native.mkdirat(probeFd, "move-from", 0x1C0) == 0;
            bool toCreated = fromCreated && Native.mkdirat(probeFd, "move-to", 0x1C0) == 0;
            if (fromCreated && toCreated)
            {
                // First move must succeed. A second move onto an existing destination must fail
                // with EEXIST, proving the no-replace form rather than ordinary rename().
                Native.unlinkat(probeFd, "move-to", 0x200);
                int moved = Native.renameat2(probeFd, "move-from", probeFd, "move-to", RenameNoReplace);
                int moveError = Marshal.GetLastPInvokeError();
                atomicMoves = moved == 0 && moveError == 0;

                Native.mkdirat(probeFd, "move-from-2", 0x1C0);
                int noReplace = Native.renameat2(probeFd, "move-from-2", probeFd, "move-to", RenameNoReplace);
                int noReplaceError = Marshal.GetLastPInvokeError();
                atomicMoves &= noReplace != 0 && noReplaceError == EExist;
            }

            if (Native.symlinkat("durable.bin", probeFd, "symlink-probe") == 0)
            {
                int linkFd = Native.openat(probeFd, "symlink-probe", ORdonly | OCloexec | ONofollow);
                int linkError = Marshal.GetLastPInvokeError();
                noFollow = linkFd < 0 && linkError == ELoop;
                if (linkFd >= 0) Native.close(linkFd);
            }

            int lockFd1 = Native.openat(probeFd, "lock-probe",
                ORdonly | OCreat | OCloexec | ONofollow, 0x180);
            int lockFd2 = Native.openat(probeFd, "lock-probe",
                ORdonly | OCreat | OCloexec | ONofollow, 0x180);
            if (lockFd1 >= 0 && lockFd2 >= 0)
            {
                bool first = Native.flock(lockFd1, LockExclusive | LockNonBlocking) == 0;
                int second = Native.flock(lockFd2, LockExclusive | LockNonBlocking);
                int secondError = Marshal.GetLastPInvokeError();
                exclusiveLock = first && second != 0 && secondError == EWouldBlock;
                Native.flock(lockFd1, 8);
            }
            if (lockFd1 >= 0) Native.close(lockFd1);
            if (lockFd2 >= 0) Native.close(lockFd2);

            return new TransactionCapabilities(
                atomicMoves,
                durableFiles,
                durableDirectories,
                exclusiveLock,
                noFollow);
        }
        catch (EntryPointNotFoundException)
        {
            return MissingAll();
        }
        catch (DllNotFoundException)
        {
            return MissingAll();
        }
        finally
        {
            if (probeFd >= 0) Native.close(probeFd);
            try { Directory.Delete(Path.Combine(root, probeName), recursive: true); } catch { }
            Native.fsync(rootFd);
            Native.close(rootFd);
        }
    }

    private static void RejectReparsePoint(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Storage root must not be a symbolic link or reparse point.");
    }

    private static TransactionCapabilities MissingAll() => new(false, false, false, false, false);

    private static class Native
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        internal static extern int open(string path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        internal static extern int openat(int dirfd, string path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        internal static extern int openat(int dirfd, string path, int flags, int mode);

        [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
        internal static extern int mkdirat(int dirfd, string path, int mode);

        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        internal static extern int unlinkat(int dirfd, string path, int flags);

        [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
        internal static extern int renameat2(int olddirfd, string oldpath, int newdirfd, string newpath, uint flags);

        [DllImport("libc", EntryPoint = "symlinkat", SetLastError = true)]
        internal static extern int symlinkat(string target, int newdirfd, string linkpath);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        internal static extern int fsync(int fd);

        [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
        internal static extern int flock(int fd, int operation);

        [DllImport("libc", EntryPoint = "write", SetLastError = true)]
        internal static extern long write(int fd, byte[] buffer, nuint count);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        internal static extern int close(int fd);
    }
}
