using System;
using System.Threading;

namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// Read/write access to the ThinkPad EC memory-mapped register window
    /// (DSDT ECOR opregion at 0xFE00DA00) via the signed PawnIO driver and
    /// the ThinkPadECMMIO module. This is the HVCI-safe replacement for the
    /// CVE-2023-1679 physical-memory driver path: no service is created, no
    /// test-signing, no elevation - the module's own guards (x86-64 AMD
    /// Zen3/Zen4 + LENOVO ThinkPad SMBIOS + the ECOR window being present)
    /// decide whether it binds.
    ///
    /// Public surface mirrors T14EcAccess exactly so the sensor and plugin
    /// classes are unchanged:
    ///   Available, LastRpm, Refresh(), WriteFanLevel(raw), Reprobe(), Dispose()
    /// </summary>
    public sealed class T14EcAccess : IDisposable
    {
        // ThinkPad EC fan registers (classic thinkpad_acpi layout, verified live):
        // fan level at 0x2F (0x80=auto, 0x40=full speed, 0x01..0x07=ladder where
        // HIGHER value = FASTER, 0x04..0x07 clamp to one firmware target),
        // RPM little-endian u16 at 0x84 (lo) + 0x85 (hi). 0x00 is the fan-OFF
        // sentinel and is never emitted. 0xFFFF in the RPM registers = unavailable.
        public const byte RegFanStatus = 0x2F;
        public const byte RegFanRpmLo = 0x84;
        public const byte RegFanRpmHi = 0x85;

        public const byte FanAuto = 0x80;      // return to BIOS control
        public const byte FanFullSpeed = 0x40; // full speed (~7000 RPM) + re-engage level
        public const byte FanMidLevel = 0x04;  // top of the ladder (firmware clamps 0x04..0x07)
        public const byte FanLevel3 = 0x03;    // ~3300 RPM at equilibrium
        public const byte FanLevel2 = 0x02;    // ~3100 RPM at equilibrium
        public const byte FanMinLevel = 0x01;  // ~2900 RPM at equilibrium - slowest verified step

        private const int MaxReadRetries = 3;

        private readonly object _gate = new object();
        private PawnIoClient _pio;
        private int? _lastRpm;
        private bool _available;
        private bool _disposed;

        public T14EcAccess()
        {
            _pio = new PawnIoClient(EcModuleBlob.Data());
            _available = TryMap();
        }

        /// <summary>True when the module mapped the EC window and we are not disposed.</summary>
        public bool Available
        {
            get { return _available && !_disposed; }
        }

        /// <summary>Last successfully read fan RPM, null until the first success.</summary>
        public int? LastRpm
        {
            get { lock (_gate) { return _lastRpm; } }
        }

        /// <summary>Reads the current fan RPM into the cache. Keeps the last value on transient failures.</summary>
        public void Refresh()
        {
            if (_disposed || !_available)
                return;

            lock (_gate)
            {
                if (_pio == null || !_pio.IsLoaded)
                    return;

                try
                {
                    // One transaction for both bytes so the EC cannot split an
                    // RPM update between two separate register accesses.
                    long[] in1 = { RegFanRpmLo };
                    long[] out1 = new long[1];
                    if (_pio.Execute("ioctl_read", in1, out1))
                    {
                        int lo = (int)out1[0] & 0xFF;

                        long[] in2 = { RegFanRpmHi };
                        long[] out2 = new long[1];
                        if (_pio.Execute("ioctl_read", in2, out2))
                        {
                            int hi = (int)out2[0] & 0xFF;
                            int rpm = (hi << 8) | lo;

                            // 0xFFFF is the EC's "not available" marker; full
                            // speed measures ~7000-7100, so accept up to 7600.
                            if (rpm != 0xFFFF && rpm <= 7600)
                                _lastRpm = rpm;
                        }
                    }
                }
                catch
                {
                    // Transport can fail transiently; keep the last known RPM.
                }
            }
        }

        /// <summary>Writes the fan level register (0x01-0x04 ladder, 0x40 full speed, 0x80 auto).</summary>
        public bool WriteFanLevel(byte raw)
        {
            if (_disposed || !_available)
                return false;

            lock (_gate)
            {
                try
                {
                    return WriteFanLevelVerified(raw);
                }
                catch
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Writes the level and verifies it stuck. This EC can latch a state
        /// that rejects ladder writes (e.g. after 0x00 "off"); a 0x40 full-speed
        /// poke re-arms the level register so the retry takes effect.
        /// </summary>
        private bool WriteFanLevelVerified(byte raw)
        {
            if (!WriteByte(RegFanStatus, raw))
                return false;

            Thread.Sleep(30);
            byte readBack;
            if (ReadByte(RegFanStatus, out readBack) && readBack == raw)
                return true;

            // Write did not stick - re-engage and retry once.
            WriteByte(RegFanStatus, FanFullSpeed);
            Thread.Sleep(80);
            WriteByte(RegFanStatus, raw);
            Thread.Sleep(50);

            return ReadByte(RegFanStatus, out readBack) && readBack == raw;
        }

        /// <summary>Single-attempt probe used to recover when access was unavailable.</summary>
        public void Reprobe()
        {
            if (_available || _disposed)
                return;

            lock (_gate)
            {
                try
                {
                    // A failed module load or closed handle means the client is
                    // dead; start a fresh one (cheap when the blob is the placeholder).
                    if (_pio == null || !_pio.IsLoaded)
                    {
                        _pio.Dispose();
                        _pio = new PawnIoClient(EcModuleBlob.Data());
                    }

                    if (TryMap())
                    {
                        byte value;
                        if (ReadByte(RegFanStatus, out value))
                            _available = true;
                    }
                }
                catch
                {
                    // stay unavailable
                }
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            try
            {
                if (_available)
                {
                    // Be tidy: unmap the window before releasing the device handle.
                    _pio.Execute("ioctl_unmap", null, null);
                }
            }
            catch
            {
                // Ignore.
            }

            try
            {
                _pio.Dispose();
            }
            catch
            {
                // Dispose must never throw.
            }
        }

        // ------------------------------------------------------------------
        // Module-function wrappers
        // ------------------------------------------------------------------

        private bool TryMap()
        {
            if (_pio == null || !_pio.IsLoaded)
                return false;

            long[] out4 = new long[4];
            if (!_pio.Execute("ioctl_map", null, out4))
                return false;

            // out[0]=mapped? [1]=base [2]=size [3]=va - verify we got the window.
            // size must cover the RPM registers at 0x84/0x85 (the fixed module maps 0x100).
            return out4.Length > 0 && out4[0] != 0
                && out4[1] == 0xFE00DA00 && out4[2] >= 0x86;
        }

        private bool ReadByte(byte register, out byte value)
        {
            value = 0;

            for (int i = 0; i < MaxReadRetries; i++)
            {
                long[] out1 = new long[1];
                if (_pio.Execute("ioctl_read", new long[] { register }, out1))
                {
                    value = (byte)out1[0];
                    return true;
                }
            }

            return false;
        }

        private bool WriteByte(byte register, byte value)
        {
            return _pio.Execute("ioctl_write", new long[] { register, value }, null);
        }
    }
}
