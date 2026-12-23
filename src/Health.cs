// Regras de saude. Funcoes sobre uma leitura; o que nao foi medido nunca conta como "bom".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Pulso
{
    public enum Level { Unknown = 0, Ok = 1, Warn = 2, Critical = 3 }

    public class Finding
    {
        public string Part;     // cpu, ram, gpu, disk0.., board
        public Level Level;
        public string Title, Detail;
        public string Key;      // identifica o fato; vazio = nao da para marcar como visto
        public Finding(string part, Level level, string title, string detail) { Part = part; Level = level; Title = title; Detail = detail; }
    }

    public class Report
    {
        public List<Finding> Findings = new List<Finding>();
        public List<string> NotChecked = new List<string>();
        public List<Finding> Seen = new List<Finding>();        // marcados como "ja vi"
        public HashSet<string> SeenKeys = new HashSet<string>();
        public Dictionary<string, Level> Parts = new Dictionary<string, Level>();
        public int Checked;
        public Level Worst = Level.Ok;

        public Level Part(string key)
        {
            Level l;
            return Parts.TryGetValue(key, out l) ? l : Level.Unknown;
        }
    }

    // Faixas usadas nas cores. O vermelho comeca no mesmo ponto em que os avisos de saude comecam.
    public class Range
    {
        public double Min, Mid, High, Max;    // verde abaixo de Mid, amarelo ate High, vermelho acima
        Range(double min, double mid, double high, double max) { Min = min; Mid = mid; High = high; Max = max; }

        public static readonly Range Cpu = new Range(30, 70, 86, 100);
        public static readonly Range Gpu = new Range(30, 70, 86, 100);
        public static readonly Range Hotspot = new Range(30, 85, 101, 110);
        public static readonly Range Ssd = new Range(20, 51, 61, 75);
        public static readonly Range Hdd = new Range(20, 41, 46, 60);
        public static readonly Range Memory = new Range(0, 75, 91, 100);   // % em uso

        public static Range Disk(bool rotational) { return rotational ? Hdd : Ssd; }

        public Level Of(double v) { return v >= High ? Level.Critical : v >= Mid ? Level.Warn : Level.Ok; }

        // espaco livre (%): pouco e que e ruim
        public static Level Space(double freePct) { return freePct < 5 ? Level.Critical : freePct < 15 ? Level.Warn : Level.Ok; }

        // vida restante do SSD (%)
        public static Level Life(int pct) { return pct <= 10 ? Level.Critical : pct <= 20 ? Level.Warn : Level.Ok; }
    }

    // O que a pessoa marcou como "ja vi". A chave leva a data ou a contagem: se acontecer de novo, o aviso volta.
    static class SeenFile
    {
        static string Path_
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulso", "vistos.txt"); }
        }

        public static void Load(HashSet<string> keys)
        {
            try { if (File.Exists(Path_)) foreach (var line in File.ReadAllLines(Path_)) keys.Add(line); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static void Save(HashSet<string> keys)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path_));
                File.WriteAllLines(Path_, new List<string>(keys).ToArray());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public class Health
    {
        public readonly HashSet<string> Seen = new HashSet<string>();
        // quando cada condicao comecou (para so avisar do que dura)
        readonly Dictionary<string, DateTime> since = new Dictionary<string, DateTime>();

        bool Sustained(string key, bool condition, DateTime now, int seconds)
        {
            if (!condition) { since.Remove(key); return false; }
            DateTime start;
            if (!since.TryGetValue(key, out start)) { since[key] = now; start = now; }
            return (now - start).TotalSeconds >= seconds;
        }

        static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

        public Report Evaluate(Snapshot s)
        {
            var r = new Report();
            r.SeenKeys = Seen;
            Cpu(s, r);
            Ram(s, r);
            GpuCheck(s, r);
            if (s.SlowReady)
            {
                foreach (var d in s.Disks) DiskCheck(d, r);
                Events(s, r);
                System(s, r);
            }
            r.Findings.Sort(delegate(Finding a, Finding b) { return b.Level.CompareTo(a.Level); });
            return r;
        }

        static void Mark(Report r, string part, Level level)
        {
            Level cur;
            if (!r.Parts.TryGetValue(part, out cur) || level > cur) r.Parts[part] = level;
        }

        static void Pass(Report r, string part) { r.Checked++; Mark(r, part, Level.Ok); }

        static string Stamp(DateTime? d) { return d == null ? "" : d.Value.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture); }

        static void Flag(Report r, string part, Level level, string title, string detail, string key = null)
        {
            r.Checked++;
            var finding = new Finding(part, level, title, detail);
            finding.Key = key;
            if (key != null && r.SeenKeys.Contains(key))
            {
                r.Seen.Add(finding);
                Mark(r, part, Level.Ok);
                return;
            }
            r.Findings.Add(finding);
            Mark(r, part, level);
            if (level > r.Worst) r.Worst = level;
        }

        void Cpu(Snapshot s, Report r)
        {
            if (s.CpuTemp == null)
            {
                r.NotChecked.Add(s.DriverInstalled ? "Temperatura do processador (precisa do modo completo)" : "Temperatura do processador (precisa do driver de sensores, não instalado)");
                return;
            }
            int t = s.CpuTemp.Value;
            if (Sustained("cpuHot", t >= 95, s.Time, 15))
                Flag(r, "cpu", Level.Critical, "Processador superaquecendo: " + t + " °C", "Feche o que estiver pesado e verifique o cooler e a pasta térmica.");
            else if (Sustained("cpuWarm", t > 85, s.Time, 60))
                Flag(r, "cpu", Level.Warn, "Processador quente: " + t + " °C", "Limpe a poeira do cooler e confira se ele está girando.");
            else if (t <= 85) Pass(r, "cpu");    // acima disso, esperando para ver se dura
        }

        void Ram(Snapshot s, Report r)
        {
            if (s.RamTotal == 0) { r.NotChecked.Add("Memória"); return; }
            double free = (s.RamTotal - s.RamUsed) * 100.0 / s.RamTotal;
            double commit = s.CommitLimit > 0 ? s.CommitUsed * 100.0 / s.CommitLimit : 0;
            if (Sustained("commit", commit > 95, s.Time, 30))
                Flag(r, "ram", Level.Critical, "Memória quase esgotada", "Programas podem travar ou fechar. Feche os que mais usam memória.");
            else if (Sustained("ramLow", free < 10, s.Time, 120))
                Flag(r, "ram", Level.Warn, "Pouca memória livre há mais de 2 minutos", "Feche programas ou abas que você não está usando.");
            else if (commit <= 95 && free >= 10) Pass(r, "ram");
        }

        void GpuCheck(Snapshot s, Report r)
        {
            var g = s.Gpu;
            if (!g.Sensors || g.Edge == null)
            {
                r.NotChecked.Add("Temperatura da placa de vídeo");
                return;
            }
            int edge = g.Edge.Value, hot = g.Hotspot ?? edge;
            if (Sustained("gpuCrit", hot >= 108, s.Time, 10))
                Flag(r, "gpu", Level.Critical, "Placa de vídeo superaquecendo: " + hot + " °C", "Feche o jogo e verifique as ventoinhas e a poeira da placa.");
            else if (Sustained("gpuWarm", edge > 85 || hot > 100, s.Time, 60))
                Flag(r, "gpu", Level.Warn, "Placa de vídeo quente: " + edge + " °C", "Melhore a ventilação do gabinete e limpe a poeira.");
            else if (edge <= 85 && hot <= 100) Pass(r, "gpu");
        }

        static void DiskCheck(Disk d, Report r)
        {
            string part = "disk" + d.Number;
            string name = d.Model;

            if (d.WindowsHealth == 2) Flag(r, part, Level.Critical, name + ": o Windows marcou o disco com problema", "Faça backup dos seus arquivos agora e planeje a troca.");
            else if (d.WindowsHealth == 1) Flag(r, part, Level.Warn, name + ": o Windows emitiu um aviso", "Faça backup e acompanhe este disco.");
            else if (d.WindowsHealth == 0) Pass(r, part);
            else r.NotChecked.Add("Estado de " + name);

            if (d.Temp == null) r.NotChecked.Add("Temperatura de " + name);
            else
            {
                bool hdd = d.Rotational == true;
                int warn = hdd ? 46 : 61, crit = hdd ? 55 : 70;
                if (d.Temp >= crit) Flag(r, part, Level.Critical, name + " muito quente: " + d.Temp + " °C", "Melhore a ventilação perto dos discos.");
                else if (d.Temp >= warn) Flag(r, part, Level.Warn, name + " quente: " + d.Temp + " °C", "Confira a ventilação do gabinete.");
                else Pass(r, part);
            }

            if (!d.SmartRead) r.NotChecked.Add("SMART de " + name + (d.Bus == 17 ? " (NVMe ainda não é lido)" : " (precisa do modo completo)"));
            else
            {
                long bad = (d.Pending ?? 0) + (d.Uncorrectable ?? 0);
                long re = d.Reallocated ?? 0;
                bool growing = (d.ReallocatedBefore != null && re > d.ReallocatedBefore) || (d.PendingBefore != null && (d.Pending ?? 0) > d.PendingBefore);
                if (growing) Flag(r, part, Level.Critical, name + ": setores defeituosos aumentando", "Faça backup agora. O disco está piorando.");
                else if (bad > 0) Flag(r, part, Level.Warn, name + ": " + bad + " setor(es) que não puderam ser lidos", "Faça backup e acompanhe se o número cresce.", "setores:" + d.Serial + ":" + bad);
                else if (re > 0) Flag(r, part, Level.Warn, name + ": " + re + " setor(es) substituído(s)", "Faça backup e acompanhe se o número cresce.", "trocados:" + d.Serial + ":" + re);
                else Pass(r, part);

                if (d.CrcBefore != null && (d.CrcErrors ?? 0) > d.CrcBefore)
                    Flag(r, part, Level.Warn, name + ": erros de comunicação aumentando", "Costuma ser o cabo SATA. Troque o cabo ou a porta.", "crc:" + d.Serial + ":" + d.CrcErrors);

                if (d.LifeLeft != null)
                {
                    if (d.LifeLeft <= 10) Flag(r, part, Level.Critical, name + ": SSD com " + d.LifeLeft + "% de vida útil", "Faça backup e troque o SSD.");
                    else if (d.LifeLeft <= 20) Flag(r, part, Level.Warn, name + ": SSD com " + d.LifeLeft + "% de vida útil", "Comece a planejar a troca.", "vida:" + d.Serial + ":" + (d.LifeLeft / 5));
                    else Pass(r, part);
                }
            }

            foreach (var v in d.Volumes)
            {
                if (v.System && v.FreePct < 5) Flag(r, part, Level.Critical, "Disco " + v.Letter + ": quase cheio (" + v.FreePct.ToString("0", Br) + "% livre)", "Libere espaço: o Windows precisa dele para atualizar e funcionar.");
                else if (v.FreePct < (v.System ? 15 : 5)) Flag(r, part, Level.Warn, "Disco " + v.Letter + ": com pouco espaço (" + v.FreePct.ToString("0", Br) + "% livre)", "Apague ou mova arquivos grandes.", "espaco:" + v.Letter);
                else Pass(r, part);
            }
        }

        static void Events(Snapshot s, Report r)
        {
            var e = s.Events;
            if (!e.Read) { r.NotChecked.Add("Histórico de erros do Windows"); return; }

            if (e.HardwareFatal > 0) Flag(r, "board", Level.Critical, e.HardwareFatal + " erro(s) grave(s) de hardware em 30 dias", "Desfaça overclock, confira temperaturas e fonte; se repetir, leve a um técnico.", "hwgrave:" + Stamp(e.LastHardware));
            else if (e.HardwareCorrected > 0) Flag(r, "board", Level.Warn, e.HardwareCorrected + " erro(s) de hardware corrigido(s) em 30 dias", "Não derrubou o PC, mas vale acompanhar.", "hw:" + Stamp(e.LastHardware));
            else Pass(r, "board");

            if (e.BlueScreens > 0) Flag(r, "board", Level.Warn, e.BlueScreens + " tela(s) azul(is) em 30 dias", "Atualize drivers; se repetir, rode o Diagnóstico de Memória do Windows.", "azul:" + Stamp(e.LastBlueScreen));
            else Pass(r, "board");

            if (e.UnexpectedShutdowns > 0)
            {
                var when = e.LastShutdown == null ? "" : " (última em " + e.LastShutdown.Value.ToString("dd/MM", Br) + ")";
                Flag(r, "board", Level.Warn, e.UnexpectedShutdowns + " desligamento(s) inesperado(s) em 30 dias" + when, "Queda de luz, botão segurado, travamento ou fonte. Se você sabe o motivo, marque Já vi.", "desligou:" + Stamp(e.LastShutdown));
            }
            else Pass(r, "board");

            if (e.DiskErrors + e.FileSystemErrors > 0) Flag(r, "board", Level.Warn, (e.DiskErrors + e.FileSystemErrors) + " erro(s) de disco registrados em 30 dias", "Faça backup e rode \"chkdsk /scan\" no Prompt de Comando como administrador.", "errodisco:" + Stamp(e.LastDiskError));
            else Pass(r, "board");
        }

        static void System(Snapshot s, Report r)
        {
            if (s.LastUpdate == null) { r.NotChecked.Add("Atualizações do Windows"); return; }
            int days = (int)(s.Time - s.LastUpdate.Value).TotalDays;
            if (days > 60)
            {
                var hint = s.OsName.Contains("Windows 10")
                    ? "O Windows 10 só recebe correções de segurança com o programa ESU (até 10/2027). Veja em Configurações > Windows Update."
                    : "Abra Configurações > Windows Update e instale o que houver.";
                Flag(r, "board", Level.Warn, "Nenhuma atualização do Windows há " + days + " dias", hint, "atualizacao:" + Stamp(s.LastUpdate));
            }
            else Pass(r, "board");
        }
    }
}
