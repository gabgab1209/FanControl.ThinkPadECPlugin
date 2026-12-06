using System;
using System.Runtime.InteropServices;

namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// Minimal user-mode client for the signed PawnIO driver (namazso/PawnIO,
    /// WHQL-signed, HVCI-safe). Loads a signed module blob (.bin) and executes
    /// its named functions. Mirrors the wire protocol used by LibreHardwareMonitor:
    ///
    ///   device:  \\?\GLOBALROOT\Device\PawnIO
    ///   load:    IOCTL 0x821&lt;&lt;2 | DEVICE_TYPE, input = raw signed .bin blob
    ///   execute: IOCTL 0x841&lt;&lt;2 | DEVICE_TYPE
    ///            input  = [32-byte ASCII function name][64-bit slot per value]
    ///            output   = [64-bit slot per value]
    ///
    /// No services are created and no elevation is required: the kernel driver
    /// is already installed and running, and the module's own guards
    /// (arch / CPU family / SMBIOS) decide whether it binds.
    /// </summary>
    internal sealed class PawnIoClient : IDisposable
    {
        private const uint DeviceType = 41394u << 16;
        private const int FnNameLength = 32;
        private const uint IoctlLoadBinary = 0x821 << 2;
        private const uint IoctlExecuteFn = 0x841 << 2;

        private const uint GenericReadWrite = 0xC0000000;
        private const uint ShareReadWrite = 3;
        private const uint OpenExisting = 3;
        private const uint FileNormal = 0;

        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        private readonly object _gate = new object();
        private IntPtr _device = InvalidHandle;
        private bool _disposed;

        public PawnIoClient(byte[] moduleBlob)
        {
            if (moduleBlob == null || moduleBlob.Length < 32)
                return;

            _device = CreateFileW(@"\\?\GLOBALROOT\Device\PawnIO",
                GenericReadWrite, ShareReadWrite, IntPtr.Zero,
                OpenExisting, FileNormal, IntPtr.Zero);
            if (_device == InvalidHandle || _device == IntPtr.Zero)
                return;

            uint returned;
            bool loaded = DeviceIoControl(_device, DeviceType | IoctlLoadBinary,
                moduleBlob, (uint)moduleBlob.Length,
                null, 0, out returned, IntPtr.Zero);
            if (!loaded)
            {
                CloseHandleWin(_device);
                _device = InvalidHandle;
            }
        }

        /// <summary>True when the PawnIO device was opened and the module loaded.</summary>
        public bool IsLoaded => _device != InvalidHandle && _device != IntPtr.Zero && !_disposed;

        /// <summary>
        /// Executes a named module function. inValues/outValues are 64-bit slots.
        /// Returns false (and leaves outValues zeroed) on transport failure.
        /// </summary>
        public bool Execute(string functionName, long[] inValues, long[] outValues)
        {
            if (!IsLoaded)
                return false;

            int outBytes = outValues != null ? outValues.Length * 8 : 0;
            int inSlots = inValues != null ? inValues.Length : 0;
            byte[] input = new byte[FnNameLength + inSlots * 8];
            byte[] output = new byte[outBytes];

            string name = functionName;
            int nameLen = Math.Min(FnNameLength - 1, name.Length);
            for (int i = 0; i < nameLen; i++)
                input[i] = (byte)name[i]; // module names are ASCII
            if (inValues != null)
                Buffer.BlockCopy(inValues, 0, input, FnNameLength, inSlots * 8);

            uint returned;
            lock (_gate)
            {
                if (!IsLoaded)
                    return false;

                bool ok = DeviceIoControl(_device, DeviceType | IoctlExecuteFn,
                    input, (uint)input.Length,
                    output, (uint)output.Length, out returned, IntPtr.Zero);
                if (!ok || outValues == null)
                    return false;
            }

            int n = (int)(returned / 8);
            int toCopy = Math.Min(n, outValues.Length);
            for (int i = 0; i < toCopy; i++)
                outValues[i] = BitConverter.ToInt64(output, i * 8);
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            CloseHandleWin(_device);
            _device = InvalidHandle;
        }

        private static bool CloseHandleWin(IntPtr handle)
        {
            return handle != InvalidHandle && handle != IntPtr.Zero && CloseHandle(handle);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint desiredAccess, uint shareMode,
            IntPtr secAttr, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr device, uint code, byte[] inBuffer, uint inBufferSize,
            byte[] outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
