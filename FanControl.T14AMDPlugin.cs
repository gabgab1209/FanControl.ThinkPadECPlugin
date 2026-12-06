using FanControl.Plugins;
using System;

namespace FanControl.T14AMDPlugin
{
    /// <summary>
    /// Lenovo ThinkPad fan plugin (T14 Gen 2 AMD, works on other classic-layout ThinkPads).
    ///
    /// Reads the fan RPM from the ACPI Embedded Controller and exposes a fan
    /// control that writes the fan level register (levels 0-7, full speed, auto),
    /// the same EC interface the Linux thinkpad_acpi driver and TPFanControl use.
    /// </summary>
    public class T14AMDPlugin : IPlugin, IPlugin2, IPlugin3, IDisposable
    {
        private T14EcAccess _ec;
        private T14EcFanSensor _fanSensor;
        private T14EcControlSensor _controlSensor;
        private bool _disposed;

        public string Name => "Lenovo Fan Control";

        // IPlugin3: declared but unused - FanControl polls Update() on its own tick.
        public event Action RefreshRequested;

        public void Initialize()
        {
            if (_ec == null && !_disposed)
            {
                try
                {
                    _ec = new T14EcAccess();
                }
                catch
                {
                    // PawnIO missing / module could not load: run degraded and expose nothing.
                    _ec = null;
                }
            }
        }

        public void Load(IPluginSensorsContainer container)
        {
            if (_ec == null || !_ec.Available || container == null)
                return;

            _fanSensor = new T14EcFanSensor(_ec);
            _controlSensor = new T14EcControlSensor(_ec);

            container.FanSensors.Add(_fanSensor);
            container.ControlSensors.Add(_controlSensor);
        }

        public void Update()
        {
            if (_ec == null || _disposed)
                return;

            if (!_ec.Available)
            {
                _ec.Reprobe(); // recover if the EC becomes reachable later on
                if (!_ec.Available)
                    return;
            }

            try
            {
                _ec.Refresh();
            }
            catch
            {
                // Keep last values; never throw into FanControl's refresh loop.
            }
        }

        public void Close()
        {
            try
            {
                // Hand the fan back to BIOS/auto control when FanControl shuts down.
                if (_controlSensor != null)
                    _controlSensor.Reset();
            }
            catch
            {
                // Ignore - Close must never throw (a throwing Close crashes FanControl).
            }

            try
            {
                if (_ec != null)
                    _ec.Dispose();
            }
            catch
            {
                // Ignore.
            }

            _ec = null;
            _fanSensor = null;
            _controlSensor = null;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Close();
            GC.SuppressFinalize(this);
        }
    }
}
