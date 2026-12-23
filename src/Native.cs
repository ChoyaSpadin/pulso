// Chamadas ao Windows e ao driver da AMD. Nada aqui grava no sistema.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Pulso
{
    static class Native
    {
        // ---------- CPU ----------
        [StructLayout(LayoutKind.Sequential)]
        public struct CpuTimes
        {
            public long Idle, Kernel, User, Dpc, Interrupt;
            public uint InterruptCount;
        }

        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformation(int cls, [Out] CpuTimes[] info, int len, out int ret);

        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformation(int cls, IntPtr info, int len, out int ret);

        public static CpuTimes[] ReadCpuTimes()
        {
            var t = new CpuTimes[Environment.ProcessorCount];
            int ret;
            int size = Marshal.SizeOf(typeof(CpuTimes)) * t.Length;
            return NtQuerySystemInformation(8, t, size, out ret) == 0 ? t : null;
        }

        // ---------- Processos (mesma memoria que o Gerenciador de Tarefas mostra) ----------
        public struct ProcInfo
        {
            public long Pid;
            public string Name;
            public long CpuTime;
            public long PrivateWs;
        }

        static IntPtr procBuf = IntPtr.Zero;
        static int procLen = 512 * 1024;

        public static List<ProcInfo> ReadProcesses()
        {
            var list = new List<ProcInfo>(256);
            if (IntPtr.Size != 8) return list;
            for (int tries = 0; tries < 4; tries++)
            {
                if (procBuf == IntPtr.Zero) procBuf = Marshal.AllocHGlobal(procLen);
                int need;
                int st = NtQuerySystemInformation(5, procBuf, procLen, out need);
                if (st == unchecked((int)0xC0000004))
                {
                    Marshal.FreeHGlobal(procBuf);
                    procBuf = IntPtr.Zero;
                    procLen = Math.Max(need + 64 * 1024, procLen * 2);
                    continue;
                }
                if (st != 0) return list;
                long off = 0;
                while (true)
                {
                    IntPtr p = new IntPtr(procBuf.ToInt64() + off);
                    int next = Marshal.ReadInt32(p, 0);
                    var pi = new ProcInfo();
                    pi.PrivateWs = Marshal.ReadInt64(p, 8);
                    pi.CpuTime = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
                    int nameLen = (ushort)Marshal.ReadInt16(p, 56);
                    IntPtr namePtr = Marshal.ReadIntPtr(p, 64);
                    pi.Pid = Marshal.ReadInt64(p, 80);
                    pi.Name = namePtr != IntPtr.Zero ? Marshal.PtrToStringUni(namePtr, nameLen / 2) : "";
                    if (pi.Pid != 0) list.Add(pi);
                    if (next == 0) break;
                    off += next;
                }
                return list;
            }
            return list;
        }

        // ---------- Memoria ----------
        [StructLayout(LayoutKind.Sequential)]
        public struct MemStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtended;
        }

        [DllImport("kernel32.dll")]
        public static extern bool GlobalMemoryStatusEx(ref MemStatus s);

        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();

        // ---------- Contadores de desempenho (nomes em ingles funcionam no Windows em portugues) ----------
        [DllImport("pdh.dll")]
        static extern int PdhOpenQuery(IntPtr source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhAddEnglishCounterW(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")]
        static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out PdhValue value);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref int size, out int count, IntPtr buffer);

        [StructLayout(LayoutKind.Sequential)]
        struct PdhValue { public uint Status; public double Value; }

        const uint PDH_FMT_DOUBLE = 0x200;
        const uint PDH_FMT_NOCAP100 = 0x8000;

        public class Pdh
        {
            IntPtr query;
            public Pdh() { if (PdhOpenQuery(IntPtr.Zero, IntPtr.Zero, out query) != 0) query = IntPtr.Zero; }
            public IntPtr Add(string path)
            {
                IntPtr c;
                if (query == IntPtr.Zero) return IntPtr.Zero;
                return PdhAddEnglishCounterW(query, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero;
            }
            public void Collect() { if (query != IntPtr.Zero) PdhCollectQueryData(query); }

            public double? Value(IntPtr counter)
            {
                PdhValue v;
                if (counter == IntPtr.Zero) return null;
                if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE | PDH_FMT_NOCAP100, IntPtr.Zero, out v) != 0 || v.Status > 1) return null;
                return v.Value;
            }

            // Retorna pares (instancia, valor) de um contador com curinga.
            public List<KeyValuePair<string, double>> Values(IntPtr counter)
            {
                var result = new List<KeyValuePair<string, double>>();
                if (counter == IntPtr.Zero) return result;
                int size = 0, count;
                PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
                if (size <= 0) return result;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, ref size, out count, buf) != 0) return result;
                    // item: ponteiro do nome (8) + status (4) + alinhamento (4) + double (8)
                    for (int i = 0; i < count; i++)
                    {
                        IntPtr p = new IntPtr(buf.ToInt64() + i * 24L);
                        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(p));
                        if ((uint)Marshal.ReadInt32(p, 8) > 1) continue;
                        double val = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16));
                        result.Add(new KeyValuePair<string, double>(name, val));
                    }
                }
                finally { Marshal.FreeHGlobal(buf); }
                return result;
            }
        }

        // ---------- Placa de video AMD (ADL, ja vem com o driver) ----------
        delegate IntPtr AdlAlloc(int size);
        static readonly AdlAlloc adlAlloc = delegate(int size) { return Marshal.AllocCoTaskMem(size); };

        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ADL2_Main_Control_Create(AdlAlloc cb, int connectedOnly, out IntPtr context);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr context, out int count);
        [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ADL2_New_QueryPMLogData_Get(IntPtr context, int adapter, IntPtr output);

        public class AmdGpu
        {
            const int Sensors = 256;
            const int OutputSize = 4 + Sensors * 8;
            IntPtr context, buffer;
            int adapter = -1;

            public bool Open()
            {
                try
                {
                    if (ADL2_Main_Control_Create(adlAlloc, 1, out context) != 0) return false;
                    int n;
                    if (ADL2_Adapter_NumberOfAdapters_Get(context, out n) != 0) return false;
                    buffer = Marshal.AllocHGlobal(OutputSize);
                    for (int i = 0; i < n; i++)
                    {
                        var r = Query(i);
                        if (r != null && r.ContainsKey(8)) { adapter = i; return true; }
                    }
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
                catch (BadImageFormatException) { }
                return false;
            }

            Dictionary<int, int> Query(int index)
            {
                for (int i = 0; i < OutputSize; i += 4) Marshal.WriteInt32(buffer, i, 0);
                Marshal.WriteInt32(buffer, 0, OutputSize);
                if (ADL2_New_QueryPMLogData_Get(context, index, buffer) != 0) return null;
                var d = new Dictionary<int, int>();
                for (int s = 0; s < Sensors; s++)
                    if (Marshal.ReadInt32(buffer, 4 + s * 8) != 0) d[s] = Marshal.ReadInt32(buffer, 8 + s * 8);
                return d;
            }

            public Dictionary<int, int> Read() { return adapter < 0 ? null : Query(adapter); }
        }

        // ---------- Discos ----------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte[] inBuf, int inSize, byte[] outBuf, int outSize, out int returned, IntPtr overlapped);

        public static SafeFileHandle OpenDevice(string path, bool readWrite)
        {
            uint access = readWrite ? 0xC0000000u : 0u;
            return CreateFileW(path, access, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        }

        static byte[] Ioctl(SafeFileHandle h, uint code, byte[] input, int outSize)
        {
            var o = new byte[outSize];
            int ret;
            if (!DeviceIoControl(h, code, input, input == null ? 0 : input.Length, o, outSize, out ret, IntPtr.Zero)) return null;
            return o;
        }

        static byte[] StorageQuery(SafeFileHandle h, int property, int outSize)
        {
            var q = new byte[12];
            BitConverter.GetBytes(property).CopyTo(q, 0);
            return Ioctl(h, 0x002D1400, q, outSize);
        }

        static string Ascii(byte[] d, int off)
        {
            if (off <= 0 || off >= d.Length) return "";
            int end = off;
            while (end < d.Length && d[end] != 0) end++;
            return System.Text.Encoding.ASCII.GetString(d, off, end - off).Trim();
        }

        public static bool DiskIdentity(SafeFileHandle h, out string model, out string serial, out int bus)
        {
            model = ""; serial = ""; bus = 0;
            var d = StorageQuery(h, 0, 1024);
            if (d == null) return false;
            model = (Ascii(d, BitConverter.ToInt32(d, 12)) + " " + Ascii(d, BitConverter.ToInt32(d, 16))).Trim();
            serial = Ascii(d, BitConverter.ToInt32(d, 24));
            bus = BitConverter.ToInt32(d, 28);
            return true;
        }

        public static bool? DiskHasSeekPenalty(SafeFileHandle h)
        {
            var d = StorageQuery(h, 7, 12);
            if (d == null) return null;
            return d[8] != 0;
        }

        public static int? DiskTemperature(SafeFileHandle h)
        {
            var d = StorageQuery(h, 52, 512);
            if (d == null || BitConverter.ToInt16(d, 12) < 1) return null;
            // cabecalho de 24 bytes, depois o primeiro sensor: indice (2) e temperatura (2)
            int t = BitConverter.ToInt16(d, 26);
            return t > 0 && t < 120 ? (int?)t : null;
        }

        public static long DiskSize(SafeFileHandle h)
        {
            var d = Ioctl(h, 0x000700A0, null, 256);
            return d == null ? 0 : BitConverter.ToInt64(d, 24);
        }

        // Numero do disco fisico onde fica um volume (ex.: "C"). -1 se nao der para saber.
        public static int VolumeDisk(char letter)
        {
            using (var h = OpenDevice("\\\\.\\" + letter + ":", false))
            {
                if (h.IsInvalid) return -1;
                var d = Ioctl(h, 0x00560000, null, 256);
                if (d == null || BitConverter.ToInt32(d, 0) < 1) return -1;
                return BitConverter.ToInt32(d, 8);
            }
        }

        // SMART por SATA: precisa de administrador. feature 0xD0 = atributos.
        public static byte[] SmartAttributes(int disk)
        {
            using (var h = OpenDevice("\\\\.\\PhysicalDrive" + disk, true))
            {
                if (h.IsInvalid) return null;
                var cmd = new byte[33];
                BitConverter.GetBytes(512).CopyTo(cmd, 0);
                cmd[4] = 0xD0; cmd[5] = 1; cmd[6] = 1; cmd[7] = 0x4F; cmd[8] = 0xC2; cmd[9] = 0xA0; cmd[10] = 0xB0;
                cmd[12] = (byte)disk;
                var o = Ioctl(h, 0x0007C088, cmd, 16 + 512);
                if (o == null || o[4] != 0) return null;
                var data = new byte[512];
                Array.Copy(o, 16, data, 0, 512);
                return data;
            }
        }
    }
}
