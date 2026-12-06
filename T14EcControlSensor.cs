using FanControl.Plugins;
using System;

namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// ThinkPad fan control. FanControl values 0-100 map to EC fan level
    /// register values. Measured equilibrium targets (~65C): 0x01=2900 RPM,
    /// 0x02=3100, 0x03=3300, 0x04-0x07=3600 (the firmware clamps the top of
    /// the ladder to one target), 0x40=7000 (full speed), 0x80=auto/BIOS.
    /// Mapping: 0-9% -> 0x01, 10-19% -> 0x02, 20-32% -> 0x03, 33-84% -> 0x04,
    /// 85-100% -> 0x40. Level 0x00 is the fan-OFF sentinel (never emitted).
    /// Reset returns BIOS/auto (0x80).
    /// </summary>
    public sealed class T14EcControlSensor : IPluginControlSensor, IPluginControlSensor2
    {
        private readonly T14EcAccess _ec;

        public T14EcControlSensor(T14EcAccess ec)
        {
            _ec = ec ?? throw new ArgumentNullException(nameof(ec));
        }

        public string Id => "LenovoFanControl";

        public string Name => "Fan Control";

        public string PairedFanSensorId => "LenovoFanRPM";

        public float? Value { get; private set; }

        public void Set(float val)
        {
            float pct = Math.Max(0f, Math.Min(100f, val));

            // Measured equilibrium targets (~65C): 0x01=2900, 0x02=3100,
            // 0x03=3300, 0x04-0x07=3600 (firmware clamps the ladder top),
            // 0x40=7000 (full speed). 0-9% -> 0x01, 10-19% -> 0x02,
            // 20-32% -> 0x03, 33-84% -> 0x04, 85-100% -> 0x40.
            // Never emit 0x00 (fan-off sentinel).
            byte raw;
            if (pct >= 85f)
                raw = T14EcAccess.FanFullSpeed;
            else if (pct >= 33f)
                raw = T14EcAccess.FanMidLevel;
            else if (pct >= 20f)
                raw = T14EcAccess.FanLevel3;
            else if (pct >= 10f)
                raw = T14EcAccess.FanLevel2;
            else
                raw = T14EcAccess.FanMinLevel;

            if (_ec.WriteFanLevel(raw))
                Value = pct;
        }

        public void Update()
        {
            // Value stays at the last commanded level.
        }

        public void Reset()
        {
            if (_ec.WriteFanLevel(T14EcAccess.FanAuto))
                Value = null;
        }
    }
}
