using System;
using System.Runtime.InteropServices;

namespace JellyPanel
{
    // Cumulative byte counts. A nullable pair represents an unavailable counter or baseline.
    struct TransferBytes
    {
        public readonly long Read, Write;
        public TransferBytes(long read, long write) { Read = read; Write = write; }

        public static TransferBytes? Delta(TransferBytes? current, TransferBytes? previous)
        {
            if (!current.HasValue || !previous.HasValue) return null;
            var a = current.Value;
            var b = previous.Value;
            if (a.Read < b.Read || a.Write < b.Write) return null;
            return new TransferBytes(a.Read - b.Read, a.Write - b.Write);
        }

        public static TransferBytes operator +(TransferBytes a, TransferBytes b)
        {
            return new TransferBytes(a.Read + b.Read, a.Write + b.Write);
        }

        // x64 SystemProcessInformation on Windows 10 RS3+: PROCESS_DISK_COUNTERS starts
        // immediately after the threads. Both the extension and name live in this record.
        public static TransferBytes? FromDiskExtension(IntPtr record, int length, int threads, IntPtr imageName)
        {
            const int headerSize = 0x100, threadSize = 0x50, countersSize = 5 * sizeof(long);
            if (IntPtr.Size != 8 || threads < 0 || length < headerSize + countersSize ||
                threads > (length - headerSize - countersSize) / threadSize) return null;
            int offset = headerSize + threads * threadSize;
            long nameOffset = imageName.ToInt64() - record.ToInt64();
            if (imageName != IntPtr.Zero && (nameOffset < offset + countersSize || nameOffset >= length)) return null;
            long read = Marshal.ReadInt64(record, offset), write = Marshal.ReadInt64(record, offset + sizeof(long));
            return read < 0 || write < 0 ? (TransferBytes?)null : new TransferBytes(read, write);
        }
    }
}
