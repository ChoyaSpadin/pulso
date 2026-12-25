// Coleta: uma leitura rapida por segundo e uma lenta (discos, eventos) de tempos em tempos.
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Security.Principal;
using Microsoft.Win32;

namespace Pulso
{
    public class Volume
    {
        public string Letter, Label;
        public long Total, Free;
        public bool System;
        public double FreePct { get { return Total > 0 ? Free * 100.0 / Total : 0; } }
    }

    public class Disk
    {
        public int Number;
        public string Model = "", Serial = "";
        public long Size;
        public bool? Rotational;
        public int Bus;
        public int? Temp;
        public int? WindowsHealth;          // 0 = saudavel, 1 = aviso, 2 = com problema
        public bool SmartRead;
        public long? Reallocated, Pending, Uncorrectable, CrcErrors, PowerOnHours;
        public int? LifeLeft;
        public long? ReallocatedBefore, PendingBefore, CrcBefore;   // primeira leitura guardada
        public List<Volume> Volumes = new List<Volume>();

        public string Kind { get { return Bus == 17 ? "SSD NVMe" : Bus == 7 ? "USB" : Rotational == true ? "HD" : Rotational == false ? "SSD" : "Disco"; } }
    }

    public class TopProc
    {
        public string Name;
        public double Cpu;
        public long Memory;
    }

    public class Gpu
    {
        public string Name = "", Driver = "", DriverDate = "";
        public bool Sensors;
        public int? Edge, Hotspot, FanRpm, FanPct, Power, Load, CoreMhz, MemMhz;
        public long VramTotal, VramUsed;
    }

    public class RamModule
    {
        public string Slot, Maker, Part;
        public long Size;
        public int Speed;
    }

    public class SystemEvents
    {
        public bool Read;
        public int UnexpectedShutdowns, BlueScreens, HardwareCorrected, HardwareFatal, DiskErrors, FileSystemErrors;
        public DateTime? LastShutdown, LastBlueScreen, LastHardware, LastDiskError;
    }

    public class Snapshot
    {
        public DateTime Time;
        public bool Elevated;

        public string CpuName = "", BoardName = "", BiosVersion = "", OsName = "";
        public int Cores, Threads, BaseMhz;
        public double CpuLoad;
        public double[] ThreadLoad = new double[0];
        public double? CpuMhz;
        public int? CpuTemp, CpuPower;      // so com driver de sensores; sem ele fica vazio
        public List<Fan> Fans = new List<Fan>();
        public bool DriverInstalled;

        public long RamTotal, RamUsed, CommitUsed, CommitLimit;
        public List<RamModule> RamModules = new List<RamModule>();
        public int RamSlots;

        public Gpu Gpu = new Gpu();
        public List<Disk> Disks = new List<Disk>();
        public Dictionary<int, double> DiskActivity = new Dictionary<int, double>();
        public double NetDown, NetUp;
        public string NetName = "";
        public TimeSpan Uptime;
        public DateTime? LastUpdate;
        public SystemEvents Events = new SystemEvents();

        public List<TopProc> TopCpu = new List<TopProc>();
        public List<TopProc> TopMemory = new List<TopProc>();

        public double SelfCpu;
        public long SelfMemory;
        public bool SlowReady;
    }

    class Sampler
    {
        readonly Snapshot fixedInfo = new Snapshot();
        readonly Native.Pdh pdh = new Native.Pdh();
        IntPtr cPerf, cDisk, cVram, cGpuLoad;
        readonly Native.AmdGpu amd = new Native.AmdGpu();
        bool amdOk;
        Native.CpuTimes[] lastCpu;
        Dictionary<long, long> lastProc = new Dictionary<long, long>();
        DateTime lastProcTime, lastNetTime;
        long lastRx, lastTx;
        string lastNetId = "";
        readonly object slowLock = new object();
        List<Disk> disks = new List<Disk>();
        SystemEvents events = new SystemEvents();
        DateTime? lastUpdate;
        volatile bool slowReady;
        readonly int selfPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        List<TopProc> topCpu = new List<TopProc>(), topMem = new List<TopProc>();
        double selfCpu;
        long selfMem;

        public static bool IsElevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        SensorDriver driver;
        DriverReading lastDriver = new DriverReading();
        bool shown = true;
        bool driverInstalled;
        int driverTick;

        void SampleDriver(Snapshot s)
        {
            s.DriverInstalled = driverInstalled;
            if (driver == null) return;
            if (driverTick++ % 2 == 0 || !shown) lastDriver = driver.Read();
            s.CpuTemp = lastDriver.CpuTemp;
            s.CpuPower = lastDriver.CpuPower;
            s.Fans = lastDriver.Fans;
        }

        // separado para a biblioteca so ser carregada quando for usada
        void OpenDriver()
        {
            var d = new SensorDriver();
            d.Open();
            driver = d;
        }

        public void Start()
        {
            fixedInfo.Elevated = IsElevated();
            fixedInfo.Threads = Environment.ProcessorCount;
            ReadFixedInfo();
            cPerf = pdh.Add("\\Processor Information(_Total)\\% Processor Performance");
            cDisk = pdh.Add("\\PhysicalDisk(*)\\% Idle Time");
            cVram = pdh.Add("\\GPU Adapter Memory(*)\\Dedicated Usage");
            cGpuLoad = pdh.Add("\\GPU Engine(*engtype_3D)\\Utilization Percentage");
            amdOk = amd.Open();
            driverInstalled = DriverCheck.Installed();
            if (driverInstalled && fixedInfo.Elevated)
            {
                try { OpenDriver(); }
                catch (Exception e) { Program.Log(e); }     // segue sem temperatura da CPU
            }
            pdh.Collect();
            lastCpu = Native.ReadCpuTimes();
        }

        // ---------- informacoes que nao mudam ----------
        static void Wmi(string scope, string query, Action<ManagementObject> each)
        {
            try
            {
                using (var s = new ManagementObjectSearcher(scope, query))
                using (var col = s.Get())
                    foreach (ManagementObject o in col) using (o) each(o);
            }
            catch (ManagementException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string S(ManagementObject o, string p) { var v = o[p]; return v == null ? "" : v.ToString().Trim(); }
        static long L(ManagementObject o, string p) { var v = o[p]; return v == null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture); }

        void ReadFixedInfo()
        {
            var f = fixedInfo;
            const string cim = "root\\cimv2";
            Wmi(cim, "SELECT Name,NumberOfCores,MaxClockSpeed FROM Win32_Processor", delegate(ManagementObject o)
            {
                f.CpuName = S(o, "Name").Replace("(R)", "").Replace("(TM)", "").Replace(" CPU", "");
                f.Cores = (int)L(o, "NumberOfCores");
                f.BaseMhz = (int)L(o, "MaxClockSpeed");
            });
            Wmi(cim, "SELECT Manufacturer,Product FROM Win32_BaseBoard", delegate(ManagementObject o)
            {
                f.BoardName = (S(o, "Manufacturer").Replace("ASUSTeK COMPUTER INC.", "ASUS") + " " + S(o, "Product")).Trim();
            });
            Wmi(cim, "SELECT SMBIOSBIOSVersion,ReleaseDate FROM Win32_BIOS", delegate(ManagementObject o)
            {
                var d = S(o, "ReleaseDate");
                f.BiosVersion = S(o, "SMBIOSBIOSVersion") + (d.Length >= 8 ? " (" + d.Substring(0, 4) + ")" : "");
            });
            Wmi(cim, "SELECT Caption,BuildNumber FROM Win32_OperatingSystem", delegate(ManagementObject o)
            {
                f.OsName = S(o, "Caption").Replace("Microsoft ", "") + " (" + S(o, "BuildNumber") + ")";
            });
            Wmi(cim, "SELECT BankLabel,DeviceLocator,Manufacturer,PartNumber,Capacity,Speed,ConfiguredClockSpeed FROM Win32_PhysicalMemory", delegate(ManagementObject o)
            {
                var m = new RamModule();
                m.Slot = S(o, "DeviceLocator");
                m.Maker = S(o, "Manufacturer");
                m.Part = S(o, "PartNumber");
                m.Size = L(o, "Capacity");
                m.Speed = (int)L(o, "ConfiguredClockSpeed");
                if (m.Speed == 0) m.Speed = (int)L(o, "Speed");
                f.RamModules.Add(m);
            });
            Wmi(cim, "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray", delegate(ManagementObject o) { f.RamSlots += (int)L(o, "MemoryDevices"); });
            Wmi(cim, "SELECT Name,DriverVersion,DriverDate FROM Win32_VideoController", delegate(ManagementObject o)
            {
                if (f.Gpu.Name.Length > 0 && S(o, "Name").IndexOf("Basic", StringComparison.OrdinalIgnoreCase) >= 0) return;
                f.Gpu.Name = S(o, "Name");
                f.Gpu.Driver = S(o, "DriverVersion");
                var d = S(o, "DriverDate");
                f.Gpu.DriverDate = d.Length >= 8 ? d.Substring(6, 2) + "/" + d.Substring(4, 2) + "/" + d.Substring(0, 4) : "";
            });
            f.Gpu.VramTotal = ReadVramTotal();
        }

        static long ReadVramTotal()
        {
            long best = 0;
            using (var cls = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\Class\\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            {
                if (cls == null) return 0;
                foreach (var name in cls.GetSubKeyNames())
                {
                    if (name.Length != 4) continue;
                    try
                    {
                        using (var k = cls.OpenSubKey(name))
                        {
                            if (k == null) continue;
                            var v = k.GetValue("HardwareInformation.qwMemorySize");
                            if (v is long) best = Math.Max(best, (long)v);
                        }
                    }
                    catch (System.Security.SecurityException) { }
                }
            }
            return best;
        }

        // ---------- leitura lenta: discos, atualizacoes, registro de eventos ----------
        public void RefreshSlow()
        {
            var found = ReadDisks();
            var ev = ReadEvents();
            DateTime? update = lastUpdate ?? ReadLastUpdate();
            lock (slowLock)
            {
                disks = found;
                events = ev;
                lastUpdate = update;
                slowReady = true;
            }
        }

        static DateTime? ReadLastUpdate()
        {
            DateTime? last = null;
            Wmi("root\\cimv2", "SELECT InstalledOn FROM Win32_QuickFixEngineering", delegate(ManagementObject o)
            {
                DateTime d;
                if (DateTime.TryParse(S(o, "InstalledOn"), CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                    if (last == null || d > last) last = d;
            });
            return last;
        }

        static List<Disk> ReadDisks()
        {
            var list = new List<Disk>();
            var health = new Dictionary<int, int>();
            Wmi("root\\Microsoft\\Windows\\Storage", "SELECT DeviceId,HealthStatus FROM MSFT_PhysicalDisk", delegate(ManagementObject o)
            {
                int n;
                if (int.TryParse(S(o, "DeviceId"), out n)) health[n] = (int)L(o, "HealthStatus");
            });

            for (int i = 0; i < 16; i++)
            {
                using (var h = Native.OpenDevice("\\\\.\\PhysicalDrive" + i, false))
                {
                    if (h.IsInvalid) continue;
                    var d = new Disk();
                    d.Number = i;
                    if (!Native.DiskIdentity(h, out d.Model, out d.Serial, out d.Bus)) continue;
                    d.Size = Native.DiskSize(h);
                    if (d.Size == 0) continue;
                    d.Rotational = Native.DiskHasSeekPenalty(h);
                    d.Temp = Native.DiskTemperature(h);
                    int hs;
                    if (health.TryGetValue(i, out hs)) d.WindowsHealth = hs;
                    var smart = Native.SmartAttributes(i);
                    if (smart != null) ApplySmart(d, smart);
                    list.Add(d);
                }
            }

            foreach (var di in DriveInfo.GetDrives())
            {
                try
                {
                    if (di.DriveType != DriveType.Fixed || !di.IsReady) continue;
                    var v = new Volume();
                    v.Letter = di.Name.Substring(0, 1);
                    v.Label = di.VolumeLabel;
                    v.Total = di.TotalSize;
                    v.Free = di.TotalFreeSpace;
                    v.System = Environment.SystemDirectory.StartsWith(di.Name, StringComparison.OrdinalIgnoreCase);
                    int n = Native.VolumeDisk(v.Letter[0]);
                    foreach (var d in list) if (d.Number == n) d.Volumes.Add(v);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            History(list);
            return list;
        }

        public static void ApplySmart(Disk d, byte[] data)
        {
            var life = new Dictionary<int, int>();
            for (int i = 0; i < 30; i++)
            {
                int o = 2 + i * 12;
                int id = data[o];
                if (id == 0) continue;
                d.SmartRead = true;     // so vale se veio pelo menos um atributo
                int current = data[o + 3];
                long raw = 0;
                for (int b = 5; b >= 0; b--) raw = (raw << 8) | data[o + 5 + b];
                switch (id)
                {
                    case 5: d.Reallocated = raw & 0xFFFFFFFF; break;
                    case 9: d.PowerOnHours = raw & 0xFFFFFF; break;
                    case 197: d.Pending = raw & 0xFFFFFFFF; break;
                    case 198: d.Uncorrectable = raw & 0xFFFFFFFF; break;
                    case 199: d.CrcErrors = raw & 0xFFFFFFFF; break;
                    case 190: if (d.Temp == null && (raw & 0xFF) > 0 && (raw & 0xFF) < 120) d.Temp = (int)(raw & 0xFF); break;
                    case 194: if ((raw & 0xFF) > 0 && (raw & 0xFF) < 120) d.Temp = (int)(raw & 0xFF); break;
                    case 231:
                        // Kingston SA400: a vida restante esta no valor bruto; o outro numero e o quanto ja gastou
                        if (d.Model.IndexOf("KINGSTON SA400", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if ((raw & 0xFF) <= 100) life[id] = (int)(raw & 0xFF);
                        }
                        else life[id] = current;
                        break;
                    case 233: case 177: case 202: life[id] = current; break;
                }
            }
            if (d.Rotational != true)
            {
                // cada fabricante usa um numero diferente para "vida restante"
                foreach (var id in new int[] { 231, 177, 202, 233 })
                {
                    int v;
                    if (life.TryGetValue(id, out v) && v >= (id == 231 || id == 177 ? 0 : 1) && v <= 100) { d.LifeLeft = v; break; }
                }
            }
        }

        // Guarda a primeira leitura de cada disco para dizer se um numero esta crescendo.
        static void History(List<Disk> list)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulso");
                var file = Path.Combine(dir, "discos.txt");
                var known = new Dictionary<string, string[]>();
                if (File.Exists(file))
                    foreach (var line in File.ReadAllLines(file))
                    {
                        var p = line.Split(';');
                        if (p.Length == 5) known[p[0]] = p;
                    }
                bool changed = false;
                foreach (var d in list)
                {
                    if (!d.SmartRead || d.Serial.Length == 0) continue;
                    var key = d.Serial.Replace(";", "");
                    string[] p;
                    if (!known.TryGetValue(key, out p))
                    {
                        p = new string[] { key, DateTime.Now.ToString("yyyy-MM-dd"), (d.Reallocated ?? 0).ToString(), (d.Pending ?? 0).ToString(), (d.CrcErrors ?? 0).ToString() };
                        known[key] = p;
                        changed = true;
                    }
                    long v;
                    if (long.TryParse(p[2], out v)) d.ReallocatedBefore = v;
                    if (long.TryParse(p[3], out v)) d.PendingBefore = v;
                    if (long.TryParse(p[4], out v)) d.CrcBefore = v;
                }
                if (changed)
                {
                    Directory.CreateDirectory(dir);
                    var lines = new List<string>();
                    foreach (var p in known.Values) lines.Add(string.Join(";", p));
                    File.WriteAllLines(file, lines.ToArray());
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static SystemEvents ReadEvents()
        {
            var e = new SystemEvents();
            const string q = "*[System[TimeCreated[timediff(@SystemTime) <= 2592000000] and " +
                "(Provider[@Name='Microsoft-Windows-Kernel-Power' or @Name='Microsoft-Windows-WHEA-Logger' or @Name='disk' or @Name='Ntfs' or @Name='Microsoft-Windows-Ntfs' or @Name='Microsoft-Windows-WER-SystemErrorReporting']) and " +
                "(EventID=41 or EventID=1 or EventID=7 or EventID=17 or EventID=18 or EventID=19 or EventID=20 or EventID=46 or EventID=47 or EventID=51 or EventID=55 or EventID=1001)]]";
            try
            {
                var query = new EventLogQuery("System", PathType.LogName, q);
                using (var reader = new EventLogReader(query))
                {
                    EventRecord r;
                    while ((r = reader.ReadEvent()) != null)
                        using (r) Count(e, r.ProviderName, r.Id, r.TimeCreated);
                }
                e.Read = true;
            }
            catch (EventLogException) { }
            catch (UnauthorizedAccessException) { }
            return e;
        }

        static void Count(SystemEvents e, string provider, int id, DateTime? when)
        {
            if (provider == "Microsoft-Windows-Kernel-Power" && id == 41)
            {
                e.UnexpectedShutdowns++;
                if (when != null && (e.LastShutdown == null || when > e.LastShutdown)) e.LastShutdown = when;
            }
            else if (provider == "Microsoft-Windows-WER-SystemErrorReporting" && id == 1001) { e.BlueScreens++; e.LastBlueScreen = Latest(e.LastBlueScreen, when); }
            else if (provider == "Microsoft-Windows-WHEA-Logger")
            {
                e.LastHardware = Latest(e.LastHardware, when);
                if (id == 18 || id == 20 || id == 46) e.HardwareFatal++;
                else if (id == 17 || id == 19 || id == 47) e.HardwareCorrected++;
            }
            else if (provider == "disk" && (id == 7 || id == 51)) { e.DiskErrors++; e.LastDiskError = Latest(e.LastDiskError, when); }
            else if ((provider == "Ntfs" || provider == "Microsoft-Windows-Ntfs") && id == 55) { e.FileSystemErrors++; e.LastDiskError = Latest(e.LastDiskError, when); }
        }

        static DateTime? Latest(DateTime? a, DateTime? b) { return a == null || b > a ? b ?? a : a; }

        // ---------- leitura rapida ----------
        public Snapshot Sample(bool visible)
        {
            shown = visible;
            var s = new Snapshot();
            var f = fixedInfo;
            s.Time = DateTime.Now;
            s.Elevated = f.Elevated;
            s.CpuName = f.CpuName; s.BoardName = f.BoardName; s.BiosVersion = f.BiosVersion; s.OsName = f.OsName;
            s.Cores = f.Cores; s.Threads = f.Threads; s.BaseMhz = f.BaseMhz;
            s.RamModules = f.RamModules; s.RamSlots = f.RamSlots;
            s.Uptime = TimeSpan.FromMilliseconds(Native.GetTickCount64());

            pdh.Collect();
            SampleCpu(s);
            var perf = pdh.Value(cPerf);
            if (perf != null && perf > 0 && s.BaseMhz > 0) s.CpuMhz = s.BaseMhz * perf.Value / 100.0;

            var m = new Native.MemStatus();
            m.Length = 64;
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                s.RamTotal = (long)m.TotalPhys;
                s.RamUsed = (long)(m.TotalPhys - m.AvailPhys);
                s.CommitLimit = (long)m.TotalPageFile;
                s.CommitUsed = (long)(m.TotalPageFile - m.AvailPageFile);
            }

            SampleGpu(s);
            try { SampleDriver(s); }
            catch (Exception e) { driver = null; Program.Log(e); }
            SampleNet(s);
            SampleProcesses(s, visible);

            lock (slowLock)
            {
                s.Disks = disks;
                s.Events = events;
                s.LastUpdate = lastUpdate;
                s.SlowReady = slowReady;
            }
            if (visible)
            {
                var idle = pdh.Values(cDisk);
                foreach (var d in s.Disks)
                    foreach (var kv in idle)
                        if (kv.Key != null && (kv.Key == d.Number.ToString() || kv.Key.StartsWith(d.Number + " ")))
                            s.DiskActivity[d.Number] = Math.Max(0, Math.Min(100, 100 - kv.Value));
            }
            return s;
        }

        void SampleCpu(Snapshot s)
        {
            var now = Native.ReadCpuTimes();
            if (now == null || lastCpu == null) { lastCpu = now; return; }
            s.ThreadLoad = new double[now.Length];
            double sum = 0;
            for (int i = 0; i < now.Length; i++)
            {
                double total = (now[i].Kernel - lastCpu[i].Kernel) + (now[i].User - lastCpu[i].User);
                double idle = now[i].Idle - lastCpu[i].Idle;
                s.ThreadLoad[i] = total > 0 ? Math.Max(0, Math.Min(100, (total - idle) * 100 / total)) : 0;
                sum += s.ThreadLoad[i];
            }
            s.CpuLoad = sum / Math.Max(1, now.Length);
            lastCpu = now;
        }

        void SampleGpu(Snapshot s)
        {
            var g = s.Gpu;
            var f = fixedInfo.Gpu;
            g.Name = f.Name; g.Driver = f.Driver; g.DriverDate = f.DriverDate; g.VramTotal = f.VramTotal;

            double used = 0;
            foreach (var kv in pdh.Values(cVram)) used = Math.Max(used, kv.Value);
            g.VramUsed = (long)used;

            var d = amdOk ? amd.Read() : null;
            if (d != null)
            {
                g.Sensors = true;
                g.Edge = Get(d, 8);
                g.Hotspot = Get(d, 27);
                g.FanRpm = Get(d, 14);
                g.FanPct = Get(d, 15);
                g.Power = Get(d, 23);
                g.Load = Get(d, 19);
                g.CoreMhz = Get(d, 1);
                g.MemMhz = Get(d, 2);
            }
            if (g.Load == null)
            {
                double load = 0;
                foreach (var kv in pdh.Values(cGpuLoad)) load += kv.Value;
                g.Load = (int)Math.Min(100, load);
            }
        }

        static int? Get(Dictionary<int, int> d, int key)
        {
            int v;
            return d.TryGetValue(key, out v) ? (int?)v : null;
        }

        void SampleNet(Snapshot s)
        {
            try
            {
                NetworkInterface best = null;
                IPInterfaceStatistics bestStats = null;
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up) continue;
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                    best = n;
                    bestStats = n.GetIPStatistics();
                    break;
                }
                if (best == null) { s.NetName = "sem conexão"; lastNetId = ""; return; }
                s.NetName = best.Name;
                var now = DateTime.UtcNow;
                double sec = (now - lastNetTime).TotalSeconds;
                if (best.Id == lastNetId && sec > 0.2)
                {
                    s.NetDown = Math.Max(0, (bestStats.BytesReceived - lastRx) / sec);
                    s.NetUp = Math.Max(0, (bestStats.BytesSent - lastTx) / sec);
                }
                lastNetId = best.Id;
                lastNetTime = now;
                lastRx = bestStats.BytesReceived;
                lastTx = bestStats.BytesSent;
            }
            catch (NetworkInformationException) { }
        }

        int procTick;
        void SampleProcesses(Snapshot s, bool visible)
        {
            // a lista de programas e o item mais caro: so a cada 3 segundos e com a janela aberta
            if (visible && procTick++ % 3 == 0)
            {
                var now = DateTime.UtcNow;
                double window = (now - lastProcTime).TotalMilliseconds * 10000 * Environment.ProcessorCount;
                var current = new Dictionary<long, long>();
                var byName = new Dictionary<string, TopProc>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in Native.ReadProcesses())
                {
                    current[p.Pid] = p.CpuTime;
                    long before;
                    double cpu = lastProc.TryGetValue(p.Pid, out before) && window > 0 ? Math.Max(0, (p.CpuTime - before) * 100.0 / window) : 0;
                    if (p.Pid == selfPid) { selfCpu = cpu; selfMem = p.PrivateWs; }
                    var name = p.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p.Name.Substring(0, p.Name.Length - 4) : p.Name;
                    TopProc t;
                    if (!byName.TryGetValue(name, out t)) { t = new TopProc(); t.Name = name; byName[name] = t; }
                    t.Cpu += cpu;
                    t.Memory += p.PrivateWs;
                }
                lastProc = current;
                lastProcTime = now;
                var all = new List<TopProc>(byName.Values);
                all.Sort(delegate(TopProc a, TopProc b) { return b.Cpu.CompareTo(a.Cpu); });
                topCpu = all.GetRange(0, Math.Min(5, all.Count));
                all.Sort(delegate(TopProc a, TopProc b) { return b.Memory.CompareTo(a.Memory); });
                topMem = all.GetRange(0, Math.Min(5, all.Count));
            }
            s.TopCpu = topCpu;
            s.TopMemory = topMem;
            s.SelfCpu = selfCpu;
            s.SelfMemory = selfMem;
        }
    }
}
