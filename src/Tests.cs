// Testes das regras de saude com leituras inventadas: Pulso.exe --teste saida.txt
using System;
using System.IO;
using System.Text;
using System.Windows;

namespace Pulso
{
    static class Tests
    {
        static StringBuilder log;
        static int failed;

        static void Check(string name, bool ok)
        {
            log.AppendLine((ok ? "ok     " : "FALHOU ") + name);
            if (!ok) failed++;
        }

        static Snapshot Base()
        {
            var s = new Snapshot();
            s.Time = new DateTime(2026, 1, 1, 12, 0, 0);
            s.SlowReady = true;
            s.RamTotal = 16L << 30; s.RamUsed = 8L << 30; s.CommitLimit = 32L << 30; s.CommitUsed = 10L << 30;
            s.LastUpdate = s.Time.AddDays(-5);
            s.Events.Read = true;
            return s;
        }

        static Disk Healthy()
        {
            var d = new Disk();
            d.Model = "Disco teste"; d.Rotational = false; d.WindowsHealth = 0; d.Temp = 35;
            return d;
        }

        // um atributo SMART no formato do disco
        static void Attr(byte[] data, int slot, int id, int current, long raw)
        {
            int o = 2 + slot * 12;
            data[o] = (byte)id; data[o + 3] = (byte)current;
            for (int i = 0; i < 6; i++) data[o + 5 + i] = (byte)(raw >> (8 * i));
        }

        static void Draw(Dashboard board)
        {
            board.Measure(new Size(Dashboard.W, Dashboard.H));
            board.Arrange(new Rect(0, 0, Dashboard.W, Dashboard.H));
            board.InvalidateVisual();
            board.UpdateLayout();
        }

        public static int Run(string path)
        {
            log = new StringBuilder();
            failed = 0;

            var s = Base();
            s.Disks.Add(Healthy());
            var r = new Health().Evaluate(s);
            Check("PC saudavel fica ok", r.Worst == Level.Ok && r.Findings.Count == 0);
            Check("sem sensor de CPU aparece como nao verificado", r.Part("cpu") == Level.Unknown && r.NotChecked.Count >= 1);

            s = Base();
            var d = Healthy(); d.WindowsHealth = 5; s.Disks.Add(d);
            r = new Health().Evaluate(s);
            Check("estado desconhecido do disco nao conta como bom", r.NotChecked.Exists(delegate(string x) { return x.StartsWith("Estado de"); }));

            s = Base();
            d = Healthy(); d.WindowsHealth = 2; s.Disks.Add(d);
            Check("disco com problema e grave", new Health().Evaluate(s).Worst == Level.Critical);

            var data = new byte[512];
            Attr(data, 0, 9, 90, 12345);
            Attr(data, 1, 197, 100, 8);
            Attr(data, 2, 231, 42, 0);
            Attr(data, 3, 194, 60, 38);
            d = Healthy(); d.Temp = null;
            Sampler.ApplySmart(d, data);
            Check("SMART: horas, pendentes, vida e temperatura", d.SmartRead && d.PowerOnHours == 12345 && d.Pending == 8 && d.LifeLeft == 42 && d.Temp == 38);
            s = Base(); s.Disks.Add(d);
            Check("setores pendentes geram aviso", new Health().Evaluate(s).Worst == Level.Warn);
            d.PendingBefore = 2;
            Check("setores aumentando e grave", new Health().Evaluate(s).Worst == Level.Critical);

            data = new byte[512];
            Attr(data, 0, 231, 2, 98);              // valores reais lidos de um SA400 em bom estado
            d = Healthy(); d.Model = "KINGSTON SA400S37960G";
            Sampler.ApplySmart(d, data);
            Check("Kingston SA400: vida vem do valor bruto", d.LifeLeft == 98);

            d = Healthy();
            Sampler.ApplySmart(d, new byte[512]);
            Check("SMART vazio nao conta como lido", !d.SmartRead);

            s = Base();
            s.Gpu.Sensors = true; s.Gpu.Edge = 95; s.Gpu.Hotspot = 99;
            var h = new Health();
            r = h.Evaluate(s);
            Check("GPU quente por um instante nao e 'ok' nem alarme", r.Findings.Count == 0 && r.Part("gpu") == Level.Unknown);
            s.Time = s.Time.AddSeconds(61);
            Check("GPU quente por 1 minuto avisa", h.Evaluate(s).Part("gpu") == Level.Warn);

            s = Base();
            s.Disks.Add(Healthy());
            var v = new Volume(); v.Letter = "C"; v.System = true; v.Total = 1000; v.Free = 30; s.Disks[0].Volumes.Add(v);
            Check("C: com 3% livre e grave", new Health().Evaluate(s).Worst == Level.Critical);

            Check("faixas de cor", Range.Cpu.Of(60) == Level.Ok && Range.Cpu.Of(75) == Level.Warn && Range.Cpu.Of(90) == Level.Critical
                && Range.Hdd.Of(34) == Level.Ok && Range.Hdd.Of(46) == Level.Critical && Range.Space(3) == Level.Critical && Range.Life(80) == Level.Ok);

            s = Base(); s.Events.UnexpectedShutdowns = 2;
            Check("desligamento inesperado avisa", new Health().Evaluate(s).Part("board") == Level.Warn);

            s = Base(); s.Events.UnexpectedShutdowns = 1; s.Events.LastShutdown = s.Time.AddDays(-2);
            h = new Health();
            h.Seen.Add(h.Evaluate(s).Findings[0].Key);
            r = h.Evaluate(s);
            Check("'ja vi' esconde o aviso", r.Findings.Count == 0 && r.Seen.Count == 1 && r.Worst == Level.Ok);
            s.Events.UnexpectedShutdowns = 2; s.Events.LastShutdown = s.Time.AddDays(-1);
            Check("se acontecer de novo, o aviso volta", h.Evaluate(s).Findings.Count == 1);

            // clique de verdade no desenho: botao "Ja vi" e depois "Mostrar de novo"
            s = Base(); s.Events.UnexpectedShutdowns = 1; s.Events.LastShutdown = s.Time.AddDays(-2);
            h = new Health();
            var board = new Dashboard();
            board.SetSeen = delegate(string key, bool seen)
            {
                if (seen) h.Seen.Add(key); else h.Seen.Remove(key);
                board.Refresh(h.Evaluate(s));
            };
            board.Update(s, h.Evaluate(s));
            Draw(board);
            var button = board.CenterOf("seen0");
            if (button != null) board.Click(button.Value);
            Check("clicar em 'Ja vi' marca o aviso", button != null && h.Seen.Count == 1);
            board.Pick("unchecked");
            Draw(board);
            button = board.CenterOf("restore0");
            if (button != null) board.Click(button.Value);
            Check("clicar em 'Mostrar de novo' traz de volta", button != null && h.Seen.Count == 0);

            // registro de picos: CPU sobe ao vermelho duas vezes
            var peaks = new PeakLog();
            int[] temps = { 60, 75, 88, 90, 84, 87, 72, 60, 89, 65 };
            for (int i = 0; i < temps.Length; i++)
            {
                s = Base(); s.Time = s.Time.AddSeconds(i * 5); s.CpuTemp = temps[i];
                peaks.Observe(s);
            }
            var peak = peaks.Summary(s.Time, 1).Find(delegate(Peak x) { return x.Id == "cpu"; });
            Check("pico: maximo, vezes e tempo no vermelho", peak != null && peak.Max == 90 && peak.High == 2 && peak.Warn == 2 && peak.HighSeconds == 15);
            Check("pico: tempo observado", peaks.WatchedSeconds(s.Time, 1) == 45);
            var file = path + ".picos";
            peaks.Save(file, s.Time);
            var again = new PeakLog();
            again.Load(file);
            var loaded = again.Summary(s.Time, 7).Find(delegate(Peak x) { return x.Id == "cpu"; });
            Check("pico: grava e le de volta", loaded != null && loaded.Max == 90 && loaded.High == 2 && loaded.When == peak.When && again.WatchedSeconds(s.Time, 7) == 45);
            File.Delete(file);

            var night = new PeakLog();
            s = Base(); s.Time = new DateTime(2026, 1, 1, 23, 59, 55); s.CpuTemp = 90; night.Observe(s);
            s = Base(); s.Time = new DateTime(2026, 1, 2, 0, 0, 0); s.CpuTemp = 90; night.Observe(s);
            var after = night.Summary(s.Time, 1).Find(delegate(Peak x) { return x.Id == "cpu"; });
            Check("pico que atravessa a meia-noite conta no dia novo", after != null && after.High == 1 && after.Warn == 1);

            // botao e periodo do registro de picos
            var screen = new Dashboard();
            screen.Peaks = peaks;
            screen.Update(s, new Health().Evaluate(s));
            screen.Pick("peaks");
            Draw(screen);
            Check("registro de picos tem os botoes", screen.CenterOf("peaks") != null && screen.CenterOf("period7") != null && screen.CenterOf("start") != null);

            log.AppendLine(failed == 0 ? "TUDO PASSOU" : failed + " FALHA(S)");
            File.WriteAllText(path, log.ToString(), Encoding.UTF8);
            return failed;
        }
    }
}
