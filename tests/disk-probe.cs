using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace JellyPanel
{
    // Use the production snapshot reader in an independent process, with no WebView or UI sampler.
    static class DiskProbe
    {
        const int MiB = 1024 * 1024;
        static readonly ProcMonitor monitor = new ProcMonitor();
        static ProcMonitor.PInfo Sample() { return monitor.Snapshot(true)[Native.GetCurrentProcessId()]; }

        static TransferBytes Result(TransferBytes? end, TransferBytes? start)
        {
            var delta = TransferBytes.Delta(end, start);
            if (!delta.HasValue) throw new Exception("Windows did not supply comparable process counters");
            return delta.Value;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle file, IntPtr buffer, int size, out int written, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle file, IntPtr buffer, int size, out int read, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFilePointerEx(SafeFileHandle file, long distance, out long position, uint method);

        static void CheckPipe()
        {
            string name = "JellyPanel-test-" + Guid.NewGuid().ToString("N");
            byte[] send = new byte[65536], receive = new byte[65536];
            using (var writer = new NamedPipeServerStream(name, PipeDirection.Out))
            using (var reader = new NamedPipeClientStream(".", name, PipeDirection.In))
            {
                var receiveTask = Task.Run(() => {
                    reader.Connect(5000);
                    int total = 0;
                    while (total < 8 * MiB)
                    {
                        int count = reader.Read(receive, 0, receive.Length);
                        if (count == 0) throw new EndOfStreamException();
                        total += count;
                    }
                });
                writer.WaitForConnection();
                var before = Sample();
                for (int n = 0; n < 8 * MiB; n += send.Length) writer.Write(send, 0, send.Length);
                receiveTask.GetAwaiter().GetResult();
                var after = Sample();
                var io = Result(after.Io, before.Io);
                var disk = Result(after.Disk, before.Disk);
                Console.WriteLine("8 MiB pipe: general I/O {0}/{1} B, attributed disk {2}/{3} B (read/write).", io.Read, io.Write, disk.Read, disk.Write);
                if (io.Read < 8 * MiB || io.Write < 8 * MiB || disk.Read >= MiB || disk.Write >= MiB)
                    throw new Exception("Pipe payload was not distinguished from disk I/O");
            }
        }

        static void CheckFile(string directory)
        {
            string path = Path.Combine(directory, "uncached-" + Guid.NewGuid().ToString("N") + ".tmp");
            // CREATE_NEW, NO_BUFFERING, WRITE_THROUGH, DELETE_ON_CLOSE. Read back the same aligned block.
            using (var file = CreateFile(path, 0xc0000000, FileShare.Delete, IntPtr.Zero, 1, 0xa4000000, IntPtr.Zero))
            {
                if (file.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                var allocation = Marshal.AllocHGlobal(MiB + 65535);
                try
                {
                    var block = new IntPtr((allocation.ToInt64() + 65535) & ~65535L);
                    var payload = new byte[MiB];
                    new Random(1).NextBytes(payload);
                    Marshal.Copy(payload, 0, block, MiB);
                    int bytes;
                    long position;
                    var before = Sample();
                    if (!WriteFile(file, block, MiB, out bytes, IntPtr.Zero) || bytes != MiB ||
                        !SetFilePointerEx(file, 0, out position, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
                    var middle = Sample();
                    if (!ReadFile(file, block, MiB, out bytes, IntPtr.Zero) || bytes != MiB)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    var after = Sample();
                    var write = Result(middle.Disk, before.Disk);
                    var read = Result(after.Disk, middle.Disk);
                    Console.WriteLine("1 MiB uncached file: attributed write {0} B, attributed read {1} B.", write.Write, read.Read);
                    if (write.Write < MiB || read.Read < MiB) throw new Exception("Real file I/O was lost");
                }
                finally { Marshal.FreeHGlobal(allocation); }
            }
        }

        static int Main(string[] args)
        {
            try { Sample(); CheckPipe(); CheckFile(args[0]); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}
