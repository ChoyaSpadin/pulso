// Temperatura da CPU e ventoinhas: precisam do driver PawnIO e do programa como administrador.
// So este arquivo usa a LibreHardwareMonitorLib; ele nunca e chamado sem as duas condicoes.
using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace Pulso
{
    public class Fan
    {
        public string Name;
        public int Rpm;
    }

    class DriverReading
    {
        public int? CpuTemp, CpuPower;
        public List<Fan> Fans = new List<Fan>();
    }

    static class DriverCheck
    {
        public static bool Installed()
        {
            using (var hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var k = hk.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PawnIO"))
                return k != null;
        }
    }

    class SensorDriver
    {
        Computer computer;

        public void Open()
        {
            computer = new Computer();
            computer.IsCpuEnabled = true;
            computer.IsMotherboardEnabled = true;
            computer.Open();
        }

        public DriverReading Read()
        {
            var r = new DriverReading();
            foreach (var h in computer.Hardware) Visit(h, r);
            return r;
        }

        static void Visit(IHardware h, DriverReading r)
        {
            h.Update();
            int? max = null, package = null;
            foreach (var s in h.Sensors)
            {
                if (s.Value == null) continue;
                float v = s.Value.Value;
                if (h.HardwareType == HardwareType.Cpu && s.SensorType == SensorType.Temperature && v > 0 && v < 125)
                {
                    if (s.Name.Contains("Distance")) continue;      // distancia ate o limite, nao e temperatura
                    if (s.Name.Contains("Package")) package = (int)Math.Round(v);
                    else if (max == null || v > max) max = (int)Math.Round(v);
                }
                else if (h.HardwareType == HardwareType.Cpu && s.SensorType == SensorType.Power && s.Name.Contains("Package"))
                    r.CpuPower = (int)Math.Round(v);
                else if (s.SensorType == SensorType.Fan && v > 0)
                {
                    var f = new Fan();
                    f.Name = s.Name.Replace("Fan #", "Ventoinha ");
                    f.Rpm = (int)Math.Round(v);
                    r.Fans.Add(f);
                }
            }
            if (h.HardwareType == HardwareType.Cpu) r.CpuTemp = package ?? max;
            foreach (var sub in h.SubHardware) Visit(sub, r);
        }
    }
}
