// Registro de picos: o maximo de cada dia e quantas vezes passou para o amarelo ou o vermelho.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Pulso
{
    public class Peak
    {
        public string Id, Label, Unit;
        public double Max;
        public DateTime When;
        public int Warn, High, HighSeconds;     // vezes no amarelo, vezes no vermelho, tempo no vermelho
    }

    public class PeakLog
    {
        const int KeepDays = 31;
        readonly Dictionary<DateTime, Dictionary<string, Peak>> days = new Dictionary<DateTime, Dictionary<string, Peak>>();
        readonly Dictionary<DateTime, int> watched = new Dictionary<DateTime, int>();   // segundos observados
        readonly Dictionary<string, int> state = new Dictionary<string, int>();         // 0 verde, 1 amarelo, 2 vermelho
        DateTime last = DateTime.MinValue;
        public bool Changed;

        public void Observe(Snapshot s)
        {
            double seconds = (s.Time - last).TotalSeconds;
            if (seconds > 0 && seconds < 1) return;
            // intervalo grande = computador dormiu ou programa parado: nao conta, e recomeca
            if (seconds < 0 || seconds > 30) { state.Clear(); seconds = 0; }
            else if (s.Time.Date != last.Date) state.Clear();   // no dia novo, a faixa conta de novo
            last = s.Time;
            var day = s.Time.Date;
            int total;
            watched.TryGetValue(day, out total);
            watched[day] = total + (int)Math.Round(seconds);

            if (s.CpuTemp != null) Add("cpu", "Processador", "°C", s.CpuTemp.Value, Range.Cpu, s.Time, seconds);
            if (s.Gpu.Edge != null) Add("gpu", "Placa de vídeo", "°C", s.Gpu.Edge.Value, Range.Gpu, s.Time, seconds);
            if (s.Gpu.Hotspot != null) Add("hot", "Placa: ponto mais quente", "°C", s.Gpu.Hotspot.Value, Range.Hotspot, s.Time, seconds);
            foreach (var d in s.Disks)
                if (d.Temp != null)
                    Add("disk:" + d.Model + ":" + d.Number, (d.Rotational == true ? "HD " : "SSD ") + d.Model, "°C", d.Temp.Value, Range.Disk(d.Rotational == true), s.Time, seconds);
            if (s.RamTotal > 0) Add("ram", "Memória em uso", "%", Math.Round(s.RamUsed * 100.0 / s.RamTotal), Range.Memory, s.Time, seconds);
            Changed = true;
        }

        Peak Get(DateTime day, string id)
        {
            Dictionary<string, Peak> list;
            if (!days.TryGetValue(day, out list)) days[day] = list = new Dictionary<string, Peak>();
            Peak p;
            if (!list.TryGetValue(id, out p)) { p = new Peak(); p.Id = id; p.Max = double.MinValue; list[id] = p; }
            return p;
        }

        void Add(string id, string label, string unit, double value, Range range, DateTime now, double seconds)
        {
            var p = Get(now.Date, id);
            p.Label = label; p.Unit = unit;
            if (value > p.Max) { p.Max = value; p.When = now; }

            int before;
            state.TryGetValue(id, out before);
            int level = before;
            // so desce de faixa com 3 de folga, para nao contar cada oscilacao como um pico novo
            if (level == 2 && value < range.High - 3) level = 1;
            if (level >= 1 && value < range.Mid - 3) level = 0;
            if (value >= range.Mid && level < 1) level = 1;
            if (value >= range.High) level = 2;
            if (before < 1 && level >= 1) p.Warn++;
            if (before < 2 && level == 2) p.High++;
            if (level == 2 && before == 2) p.HighSeconds += (int)Math.Round(seconds);
            state[id] = level;
        }

        // junta os ultimos "count" dias
        public List<Peak> Summary(DateTime today, int count)
        {
            var total = new Dictionary<string, Peak>();
            var order = new List<Peak>();
            for (int back = 0; back < count; back++)
            {
                Dictionary<string, Peak> list;
                if (!days.TryGetValue(today.Date.AddDays(-back), out list)) continue;
                foreach (var p in list.Values)
                {
                    Peak sum;
                    if (!total.TryGetValue(p.Id, out sum))
                    {
                        sum = new Peak(); sum.Id = p.Id; sum.Label = p.Label; sum.Unit = p.Unit; sum.Max = double.MinValue;
                        total[p.Id] = sum;
                        order.Add(sum);
                    }
                    if (p.Max > sum.Max) { sum.Max = p.Max; sum.When = p.When; }
                    sum.Warn += p.Warn; sum.High += p.High; sum.HighSeconds += p.HighSeconds;
                }
            }
            order.Sort(delegate(Peak a, Peak b) { return Rank(a.Id).CompareTo(Rank(b.Id)); });
            return order;
        }

        static string Rank(string id) { return id == "cpu" ? "0" : id == "gpu" ? "1" : id == "hot" ? "2" : id == "ram" ? "9" : "5" + id; }

        public int WatchedSeconds(DateTime today, int count)
        {
            int sum = 0, v;
            for (int back = 0; back < count; back++)
                if (watched.TryGetValue(today.Date.AddDays(-back), out v)) sum += v;
            return sum;
        }

        // ---------- arquivo ----------
        public static string DefaultPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulso", "picos.txt"); }
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string Day(DateTime d) { return d.ToString("yyyy-MM-dd", Inv); }

        public void Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                foreach (var line in File.ReadAllLines(path))
                {
                    var f = line.Split(';');
                    DateTime day;
                    if (f.Length < 3 || !DateTime.TryParseExact(f[1], "yyyy-MM-dd", Inv, DateTimeStyles.None, out day)) continue;
                    int n;
                    if (f[0] == "o") { if (int.TryParse(f[2], out n)) watched[day] = n; continue; }
                    if (f[0] != "p" || f.Length != 11) continue;
                    double max; DateTime when; int warn, high, sec;
                    if (!double.TryParse(f[5], NumberStyles.Float, Inv, out max) || !DateTime.TryParseExact(f[6], "HHmmss", Inv, DateTimeStyles.None, out when)
                        || !int.TryParse(f[7], out warn) || !int.TryParse(f[8], out high) || !int.TryParse(f[9], out sec)) continue;
                    var p = Get(day, f[2]);
                    p.Label = f[3]; p.Unit = f[4]; p.Max = max; p.When = day + when.TimeOfDay; p.Warn = warn; p.High = high; p.HighSeconds = sec;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static bool IsLink(string p)
        {
            return (File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0;
        }

        public void Save(string path, DateTime today)
        {
            var lines = new List<string>();
            var oldest = today.Date.AddDays(-KeepDays);
            foreach (var w in watched)
                if (w.Key > oldest) lines.Add("o;" + Day(w.Key) + ";" + w.Value);
            foreach (var d in days)
                if (d.Key > oldest)
                    foreach (var p in d.Value.Values)
                        lines.Add(string.Join(";", new string[] { "p", Day(d.Key), p.Id.Replace(";", " "), p.Label.Replace(";", " "), p.Unit,
                            p.Max.ToString(Inv), p.When.ToString("HHmmss", Inv), p.Warn.ToString(), p.High.ToString(), p.HighSeconds.ToString(), "" }));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (IsLink(Path.GetDirectoryName(path)) || IsLink(path) || IsLink(path + ".novo")) return;
                File.WriteAllLines(path + ".novo", lines.ToArray());
                if (File.Exists(path)) File.Replace(path + ".novo", path, null);
                else File.Move(path + ".novo", path);
                Changed = false;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
