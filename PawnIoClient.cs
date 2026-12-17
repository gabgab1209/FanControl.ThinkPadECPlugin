using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// User-mode client for the PawnIO driver, following the documented
    /// integration path (PawnIO.Modules wiki, "Using PawnIO Modules"):
    /// locate PawnIO via the registry uninstall key (fallback
    /// %ProgramFiles%\PawnIO), load PawnIOLib.dll and call its
    /// pawnio_open / pawnio_load / pawnio_execute / pawnio_close API.
    /// </summary>
    internal sealed class PawnIoClient : IDisposable
    {
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

        // HRESULT STDMETHODCALLTYPE, matching STDAPICALLTYPE in PawnIOLib.h.
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PawnIoOpen(out IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PawnIoLoad(IntPtr handle, byte[] blob, UIntPtr size);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PawnIoExecute(
            IntPtr handle,
            [MarshalAs(UnmanagedType.LPStr)] string name,
            [In] long[] inValues,
            UIntPtr inSize,
            [Out] long[] outValues,
            UIntPtr outSize,
            out UIntPtr returnSize);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PawnIoClose(IntPtr handle);

        private readonly object _gate = new object();
        private IntPtr _lib;
        private IntPtr _handle;
        private PawnIoExecute _execute;
        private PawnIoClose _close;
        private bool _disposed;

        public PawnIoClient(byte[] moduleBlob)
        {
            if (moduleBlob == null || moduleBlob.Length == 0)
                return;

            string dir = FindInstallDir();
            if (dir == null)
                return;

            _lib = LoadLibraryW(Path.Combine(dir, "PawnIOLib.dll"));
            if (_lib == IntPtr.Zero)
                return;

            PawnIoOpen open = (PawnIoOpen)Bind(_lib, "pawnio_open", typeof(PawnIoOpen));
            PawnIoLoad load = (PawnIoLoad)Bind(_lib, "pawnio_load", typeof(PawnIoLoad));
            _execute = (PawnIoExecute)Bind(_lib, "pawnio_execute", typeof(PawnIoExecute));
            _close = (PawnIoClose)Bind(_lib, "pawnio_close", typeof(PawnIoClose));

            if (open == null || load == null || _execute == null || _close == null)
            {
                Cleanup();
                return;
            }

            IntPtr handle;
            if (open(out handle) < 0 || handle == IntPtr.Zero)
            {
                Cleanup();
                return;
            }
            _handle = handle;

            if (load(_handle, moduleBlob, (UIntPtr)moduleBlob.Length) < 0)
            {
                Cleanup();
                return;
            }
        }

        /// <summary>True when PawnIOLib opened the driver and loaded the module.</summary>
        public bool IsLoaded => _handle != IntPtr.Zero && _lib != IntPtr.Zero && !_disposed;

        /// <summary>
        /// Executes a named module function. inValues/outValues are 64-bit slots.
        /// Returns false on transport failure.
        /// </summary>
        public bool Execute(string functionName, long[] inValues, long[] outValues)
        {
            if (!IsLoaded)
                return false;

            lock (_gate)
            {
                if (!IsLoaded)
                    return false;

                try
                {
                    UIntPtr written;
                    int hr = _execute(
                        _handle,
                        functionName,
                        inValues,
                        (UIntPtr)(inValues != null ? inValues.Length : 0),
                        outValues,
                        (UIntPtr)(outValues != null ? outValues.Length : 0),
                        out written);
                    return hr >= 0;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Cleanup();
        }

        private void Cleanup()
        {
            if (_handle != IntPtr.Zero)
            {
                try
                {
                    if (_close != null)
                        _close(_handle);
                }
                catch
                {
                    // Ignore close failures.
                }
                _handle = IntPtr.Zero;
            }

            if (_lib != IntPtr.Zero)
            {
                FreeLibrary(_lib);
                _lib = IntPtr.Zero;
            }

            _execute = null;
            _close = null;
        }

        private static string FindInstallDir()
        {
            string dir = null;
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey key = baseKey.OpenSubKey(UninstallKey))
                {
                    if (key != null)
                        dir = key.GetValue("InstallLocation") as string;
                }
            }
            catch
            {
                // Fall through to the default location.
            }

            if (string.IsNullOrEmpty(dir))
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO");

            dir = dir.Trim().Trim('"');
            return Directory.Exists(dir) ? dir : null;
        }

        private static Delegate Bind(IntPtr lib, string name, Type delegateType)
        {
            IntPtr proc = GetProcAddress(lib, name);
            return proc == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer(proc, delegateType);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr module);
    }
}
