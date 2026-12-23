// Quadros para o GIF do README, com um computador inventado (nenhum dado da maquina real).
// Uso: Pulso.exe --demo pasta
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pulso
{
    static class Demo
    {
        const long GB = 1L << 30;

        static Disk Drive(int n, string model, long size, bool hdd, int temp, string letter, double used, bool system, int? life)
        {
            var d = new Disk();
            d.Number = n; d.Model = model; d.Size = size; d.Rotational = hdd; d.Temp = temp;
            d.WindowsHealth = 0; d.SmartRead = true; d.LifeLeft = life; d.PowerOnHours = 8000 + n * 3100;
            d.Reallocated = 0; d.CrcErrors = 0;
            var v = new Volume();
            v.Letter = letter; v.Label = system ? "Sistema" : "Arquivos"; v.Total = size; v.Free = (long)(size * (1 - used)); v.System = system;
            d.Volumes.Add(v);
            return d;
        }

        static TopProc Proc(string name, double cpu, long memory)
        {
            var p = new TopProc();
            p.Name = name; p.Cpu = cpu; p.Memory = memory;
            return p;
        }

        static Snapshot Frame(int i)
        {
            var s = new Snapshot();
            double wave = Math.Sin(i / 3.0);
            double heat = Math.Min(1, i / 26.0);
            s.Time = new DateTime(2026, 1, 15, 20, 0, 0).AddSeconds(i);
            s.Elevated = true; s.SlowReady = true; s.DriverInstalled = true;
            s.CpuName = "Processador de exemplo, 6 núcleos"; s.BoardName = "Placa-mãe de exemplo";
            s.OsName = "Windows 11"; s.BiosVersion = "1.20"; s.Cores = 6; s.Threads = 12;
            s.CpuLoad = 24 + 52 * heat + 7 * wave;
            s.ThreadLoad = new double[12];
            for (int t = 0; t < 12; t++) s.ThreadLoad[t] = Math.Max(5, Math.Min(100, s.CpuLoad + 18 * Math.Sin(i / 2.0 + t * 1.7)));
            s.CpuMhz = 4100 + 150 * wave;
            s.CpuTemp = (int)(52 + 26 * heat + wave);
            s.CpuPower = (int)(30 + 45 * heat);
            s.RamTotal = 16 * GB; s.RamUsed = (long)((8.4 + 2.2 * heat) * GB); s.CommitLimit = 32 * GB; s.CommitUsed = 14 * GB; s.RamSlots = 4;
            for (int m = 0; m < 2; m++)
            {
                var ram = new RamModule();
                ram.Slot = "Encaixe " + (m + 1); ram.Size = 8 * GB; ram.Speed = 3200; ram.Maker = "Exemplo"; ram.Part = "";
                s.RamModules.Add(ram);
            }
            var g = s.Gpu;
            g.Name = "Placa de vídeo de exemplo, 8 GB"; g.Sensors = true; g.Driver = "1.0"; g.DriverDate = "10/01/2026";
            g.Edge = (int)(45 + 28 * heat + wave); g.Hotspot = g.Edge + 9; g.Load = (int)(12 + 80 * heat + 6 * wave);
            g.FanRpm = heat < 0.3 ? 0 : (int)(900 + 700 * heat); g.Power = (int)(20 + 100 * heat); g.CoreMhz = (int)(400 + 1400 * heat); g.MemMhz = 1750;
            g.VramTotal = 8 * GB; g.VramUsed = (long)((2 + 3 * heat) * GB);
            s.Disks.Add(Drive(0, "SSD NVMe de exemplo", 512000000000L, false, 44, "C", 0.62, true, 93));
            s.Disks.Add(Drive(1, "SSD SATA de exemplo", 1000000000000L, false, 36, "D", 0.35, false, 78));
            s.Disks.Add(Drive(2, "HD de exemplo", 2000000000000L, true, 33, "E", 0.88, false, null));
            foreach (var d in s.Disks) s.DiskActivity[d.Number] = Math.Max(0, 30 * heat + 25 * Math.Sin(i / 2.0 + d.Number * 2));
            s.Fans.Add(Fan("Ventoinha 1", 900 + 500 * heat)); s.Fans.Add(Fan("Ventoinha 2", 850 + 300 * heat));
            s.NetName = "Ethernet"; s.NetDown = 300000 + 250000 * wave; s.NetUp = 40000;
            s.Uptime = new TimeSpan(5, 12, 0);
            s.LastUpdate = s.Time.AddDays(-4);
            s.Events.Read = true; s.Events.UnexpectedShutdowns = 1; s.Events.LastShutdown = new DateTime(2026, 1, 12, 9, 0, 0);
            s.TopCpu.Add(Proc("jogo", 38 * heat + 3, 3 * GB)); s.TopCpu.Add(Proc("navegador", 9 + 2 * wave, 2 * GB));
            s.TopCpu.Add(Proc("gravador", 4.2, GB / 3)); s.TopCpu.Add(Proc("musica", 1.4, GB / 4)); s.TopCpu.Add(Proc("conversa", 0.8, GB / 3));
            s.TopMemory = s.TopCpu;
            s.SelfMemory = 25 * 1048576; s.SelfCpu = 0.5;
            return s;
        }

        static Fan Fan(string name, double rpm)
        {
            var f = new Fan();
            f.Name = name; f.Rpm = (int)rpm;
            return f;
        }

        // a placa-mae e clicada no rodape dela; o meio e coberto pelas outras pecas
        static Point? Target(Dashboard board, string key)
        {
            var p = board.CenterOf(key);
            if (p != null && key == "board") return new Point(p.Value.X + 40, p.Value.Y + 184);
            return p;
        }

        static void Draw(Dashboard board)
        {
            board.Measure(new Size(Dashboard.W, Dashboard.H));
            board.Arrange(new Rect(0, 0, Dashboard.W, Dashboard.H));
            board.InvalidateVisual();
            board.UpdateLayout();
        }

        static void Save(Dashboard board, string path, Point? pointer)
        {
            Draw(board);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(new VisualBrush(board), null, new Rect(0, 0, Dashboard.W, Dashboard.H));
                if (pointer != null)
                {
                    var p = pointer.Value;
                    var arrow = new StreamGeometry();
                    using (var c = arrow.Open())
                    {
                        c.BeginFigure(p, true, true);
                        c.PolyLineTo(new Point[] { new Point(p.X, p.Y + 22), new Point(p.X + 6, p.Y + 17), new Point(p.X + 10, p.Y + 26),
                            new Point(p.X + 15, p.Y + 24), new Point(p.X + 11, p.Y + 15), new Point(p.X + 17, p.Y + 15) }, true, true);
                    }
                    dc.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1.6), arrow);
                }
            }
            var bmp = new RenderTargetBitmap((int)Dashboard.W, (int)Dashboard.H, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(path)) png.Save(f);
        }

        public static int Run(string folder)
        {
            Directory.CreateDirectory(folder);
            var health = new Health();
            var board = new Dashboard();
            board.Theme = Theme.Make(true);
            Snapshot latest = null;
            board.SetSeen = delegate(string key, bool seen)
            {
                if (seen) health.Seen.Add(key);
                board.Refresh(health.Evaluate(latest));
            };

            // o que se clica em cada momento do video
            var clicks = new Dictionary<int, string>();
            clicks[16] = "gpu"; clicks[27] = "disk1"; clicks[36] = "board"; clicks[46] = "seen0"; clicks[54] = "cpu";
            var pointer = new Point(760, 640);
            int frame = 0;
            for (int i = 0; i < 66; i++)
            {
                latest = Frame(i);
                board.Update(latest, health.Evaluate(latest));
                if (i == 0) board.Pick("cpu");
                Draw(board);

                // o ponteiro anda ate o proximo alvo nos 4 quadros antes do clique
                foreach (var c in clicks)
                {
                    var target = Target(board, c.Value);
                    if (target != null && i >= c.Key - 4 && i < c.Key)
                        pointer = pointer + (target.Value - pointer) / (c.Key - i);
                }
                string key;
                if (clicks.TryGetValue(i, out key))
                {
                    var target = Target(board, key);
                    if (target != null) { pointer = target.Value; board.Click(target.Value); }
                }
                if (i == 60) board.Theme = Theme.Make(false);
                Save(board, Path.Combine(folder, "q" + (frame++).ToString("000") + ".png"), pointer);
            }
            return 0;
        }
    }
}
