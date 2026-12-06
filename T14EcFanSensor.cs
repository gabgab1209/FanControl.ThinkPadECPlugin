using FanControl.Plugins;
using System;

namespace FanControl.T14AMDPlugin
{
    /// <summary>ThinkPad fan RPM sensor read from the embedded controller.</summary>
    public sealed class T14EcFanSensor : IPluginSensor
    {
        private readonly T14EcAccess _ec;

        public T14EcFanSensor(T14EcAccess ec)
        {
            _ec = ec ?? throw new ArgumentNullException(nameof(ec));
        }

        public string Id => "LenovoFanRPM";

        public string Name => "Fan";

        public float? Value { get; private set; }

        public void Update()
        {
            int? rpm = _ec.LastRpm;
            Value = rpm.HasValue ? (float)rpm.Value : (float?)null;
        }
    }
}
