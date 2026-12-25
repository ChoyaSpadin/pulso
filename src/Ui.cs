// Toda a tela e desenhada aqui, num unico elemento. Sem animacao continua: redesenha quando chega leitura nova.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Pulso
{
    class Theme
    {
        public Brush Paper, Panel, Ink, Muted, Line, PartFill, Ok, Warn, Critical, Unknown, Accent, AccentSoft, Board;

        static Brush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Theme Make(bool dark)
        {
            var t = new Theme();
            t.Paper = B(dark ? "#10161F" : "#E9EEF3");
            t.Panel = B(dark ? "#18212D" : "#F8FAFC");
            t.Ink = B(dark ? "#E8EEF6" : "#142338");
            t.Muted = B(dark ? "#8D9DB3" : "#5B6B82");
            t.Line = B(dark ? "#2C3A4C" : "#C9D4E0");
            t.PartFill = B(dark ? "#1F2A39" : "#FFFFFF");
            t.Board = B(dark ? "#141D28" : "#DDE5EE");
            t.Ok = B(dark ? "#4CC76E" : "#1F8A43");
            t.Warn = B(dark ? "#F2C230" : "#A87400");
            t.Critical = B(dark ? "#FF6B5E" : "#C22F22");
            t.Unknown = B(dark ? "#66778F" : "#8A99AD");
            t.Accent = B(dark ? "#6EA8FF" : "#2563C9");
            t.AccentSoft = B(dark ? "#336EA8FF" : "#242563C9");
            return t;
        }

        public Brush For(Level l)
        {
            return l == Level.Critical ? Critical : l == Level.Warn ? Warn : l == Level.Ok ? Ok : Unknown;
        }
    }

    class History
    {
        public readonly double[] Data = new double[120];
        public int Count, Next;
        public void Add(double v) { Data[Next] = v; Next = (Next + 1) % Data.Length; if (Count < Data.Length) Count++; }
        public double At(int i) { return Data[(Next - Count + i + Data.Length) % Data.Length]; }
    }

    class Dashboard : FrameworkElement
    {
        public const double W = 1120, H = 720;

        public Theme Theme = Theme.Make(false);
        public string Selected = "cpu";
        bool userPicked;
        Snapshot s;
        Report r;
        public Action Elevate;
        public Action<string, bool> SetSeen;     // chave do aviso, visto ou nao
        public PeakLog Peaks;
        public bool StartsWithWindows;
        public Action ToggleStart;
        int period = 1;                          // dias mostrados no registro de picos
        readonly Dictionary<string, Rect> hits = new Dictionary<string, Rect>();
        readonly Dictionary<string, History> histories = new Dictionary<string, History>();
        string hover;
        int findingsPage;

        static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
        static readonly Typeface Text = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly Typeface Strong = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        static readonly Typeface Num = new Typeface(new FontFamily("Bahnschrift, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.SemiCondensed);

        public Dashboard()
        {
            Width = W;
            Height = H;
        }

        public void Update(Snapshot snapshot, Report report)
        {
            s = snapshot;
            r = report;
            Push("cpu", s.CpuLoad);
            if (s.CpuTemp != null) Push("tcpu", s.CpuTemp.Value);
            if (s.Gpu.Edge != null) Push("tgpu", s.Gpu.Edge.Value);
            Push("ram", s.RamTotal > 0 ? s.RamUsed * 100.0 / s.RamTotal : 0);
            Push("gpu", s.Gpu.Load ?? 0);
            Push("board", s.NetDown);
            foreach (var d in s.Disks) Push("disk" + d.Number, Activity(d));
            if (!userPicked && r.Worst > Level.Ok && r.Findings.Count > 0) Selected = r.Findings[0].Part;
        }

        // depois de marcar um aviso, a tela muda na hora
        public void Refresh(Report report)
        {
            r = report;
            hover = null;
            InvalidateVisual();
        }

        public void Pick(string part) { Selected = part; userPicked = true; InvalidateVisual(); }

        double Activity(Disk d)
        {
            double v;
            return s.DiskActivity.TryGetValue(d.Number, out v) ? v : 0;
        }

        void Push(string key, double v)
        {
            History h;
            if (!histories.TryGetValue(key, out h)) histories[key] = h = new History();
            h.Add(v);
        }

        // ---------- ferramentas de desenho ----------
        FormattedText Make(string text, Typeface face, double size, Brush brush)
        {
#pragma warning disable 618
            return new FormattedText(text ?? "", Br, FlowDirection.LeftToRight, face, size, brush);
#pragma warning restore 618
        }

        double Write(DrawingContext dc, string text, Typeface face, double size, Brush brush, double x, double y, double maxWidth = 0, int maxLines = 1)
        {
            var f = Make(text, face, size, brush);
            if (maxWidth > 0)
            {
                f.MaxTextWidth = maxWidth;
                f.MaxLineCount = maxLines;
                f.Trimming = TextTrimming.CharacterEllipsis;
            }
            dc.DrawText(f, new Point(x, y));
            return f.Height;
        }

        void WriteRight(DrawingContext dc, string text, Typeface face, double size, Brush brush, double right, double y)
        {
            var f = Make(text, face, size, brush);
            dc.DrawText(f, new Point(right - f.Width, y));
        }

        static void Box(DrawingContext dc, Brush fill, Brush stroke, double thickness, Rect rect, double radius)
        {
            dc.DrawRoundedRectangle(fill, stroke == null ? null : new Pen(stroke, thickness), rect, radius, radius);
        }

        static string Gb(long bytes) { return (bytes / 1073741824.0).ToString(bytes >= 100L << 30 ? "0" : "0.0", Br) + " GB"; }
        static string DiskSize(long bytes) { return bytes >= 1000L * 1000 * 1000 * 1000 ? (bytes / 1e12).ToString("0.#", Br) + " TB" : (bytes / 1e9).ToString("0", Br) + " GB"; }
        static string Speed(double b) { return b >= 1048576 ? (b / 1048576).ToString("0.0", Br) + " MB/s" : (b / 1024).ToString("0", Br) + " KB/s"; }
        static string Pct(double v) { return v.ToString("0", Br) + "%"; }
        static string Deg(int? t) { return t == null ? "—" : t + " °C"; }

        static string Symbol(Level l) { return l == Level.Critical ? "!" : l == Level.Warn ? "!" : l == Level.Ok ? "✓" : "?"; }

        void Badge(DrawingContext dc, Level level, double cx, double cy, double radius)
        {
            var brush = Theme.For(level);
            if (level == Level.Warn)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(cx, cy - radius * 1.15), true, true);
                    c.LineTo(new Point(cx + radius * 1.15, cy + radius * 0.85), true, true);
                    c.LineTo(new Point(cx - radius * 1.15, cy + radius * 0.85), true, true);
                }
                dc.DrawGeometry(brush, null, g);
            }
            else dc.DrawEllipse(brush, null, new Point(cx, cy), radius, radius);
            var f = Make(Symbol(level), Strong, radius * 1.3, Theme.Panel);
            dc.DrawText(f, new Point(cx - f.Width / 2, cy - f.Height / 2 + (level == Level.Warn ? radius * 0.12 : 0)));
        }

        // ---------- cores por faixa ----------
        static string TempWord(Level l) { return l == Level.Critical ? "alta" : l == Level.Warn ? "morna" : "boa"; }
        static string AmountWord(Level l) { return l == Level.Critical ? "no limite" : l == Level.Warn ? "cheia" : "tranquila"; }

        // subiu 4 graus ou mais no ultimo minuto
        bool Rising(string key)
        {
            History h;
            if (!histories.TryGetValue(key, out h) || h.Count < 15) return false;
            return h.At(h.Count - 1) - h.At(Math.Max(0, h.Count - 60)) >= 4;
        }

        // numero colorido com a palavra ao lado, alinhado pela direita
        void TempRight(DrawingContext dc, int value, Range range, double right, double y, double size)
        {
            var level = range.Of(value);
            var number = Make(Deg(value), Num, size, Theme.For(level));
            dc.DrawText(number, new Point(right - number.Width, y));
            WriteRight(dc, TempWord(level), Strong, 11.5, Theme.For(level), right - number.Width - 6, y + number.Height - 18);
        }

        // regua verde/amarela/vermelha com uma marca no valor atual
        void Scale(DrawingContext dc, string name, int value, Range range, string trendKey)
        {
            var t = Theme;
            var level = range.Of(value);
            string word = TempWord(level) + (trendKey != null && Rising(trendKey) ? " · subindo ↑" : "");
            Write(dc, name + ": " + value + " °C · " + word, Strong, 13, t.For(level), px, py);
            double y = py + 24;
            Func<double, double> at = delegate(double v) { return px + pw * Math.Max(0, Math.Min(1, (v - range.Min) / (range.Max - range.Min))); };
            dc.DrawRectangle(t.Ok, null, new Rect(at(range.Min), y, at(range.Mid) - at(range.Min) - 2, 8));
            dc.DrawRectangle(t.Warn, null, new Rect(at(range.Mid), y, at(range.High) - at(range.Mid) - 2, 8));
            dc.DrawRectangle(t.Critical, null, new Rect(at(range.High), y, at(range.Max) - at(range.High), 8));
            double x = at(value);
            dc.DrawRoundedRectangle(t.Ink, new Pen(t.Panel, 2), new Rect(x - 4, y - 5, 8, 18), 3, 3);
            Write(dc, "bom: até " + (range.Mid - 1) + " °C", Text, 11, t.Muted, px, y + 13);
            WriteRight(dc, "atenção: " + range.Mid + " a " + (range.High - 1) + "  ·  alto: " + range.High + " ou mais", Text, 11, t.Muted, px + pw, y + 13);
            py += 58;
        }

        // ---------- tela ----------
        protected override void OnRender(DrawingContext dc)
        {
            var t = Theme;
            dc.DrawRectangle(t.Paper, null, new Rect(0, 0, W, H));
            hits.Clear();
            if (s == null)
            {
                Write(dc, "Lendo o computador…", Strong, 22, t.Ink, 40, 40);
                return;
            }
            Header(dc);
            Tower(dc, new Rect(24, 104, 628, 440));
            Details(dc, new Rect(668, 104, 428, 586));
            Findings(dc, new Rect(24, 556, 628, 134));
            Footer(dc);
        }

        void Header(DrawingContext dc)
        {
            var t = Theme;
            var level = !s.SlowReady || r.Checked == 0 ? Level.Unknown : r.Worst;
            int crit = 0, warn = 0;
            foreach (var f in r.Findings) { if (f.Level == Level.Critical) crit++; else if (f.Level == Level.Warn) warn++; }

            string title = !s.SlowReady ? "Examinando o computador…"
                : level == Level.Critical ? "Precisa de ação agora"
                : level == Level.Warn ? (warn == 1 ? "1 ponto pede atenção" : warn + " pontos pedem atenção")
                : "Tudo certo no que foi medido";
            Badge(dc, level, 50, 52, 20);
            Write(dc, title, Strong, 30, t.Ink, 86, 20);

            string sub = r.Checked + " verificações feitas";
            if (r.NotChecked.Count > 0) sub += " · " + r.NotChecked.Count + " não puderam ser feitas";
            if (r.Seen.Count > 0) sub += " · " + r.Seen.Count + (r.Seen.Count == 1 ? " aviso já visto (ver)" : " avisos já vistos (ver)");
            if (crit > 0 && warn > 0) sub += " · " + crit + " grave(s), " + warn + " aviso(s)";
            Write(dc, sub, Text, 14, t.Muted, 88, 66);
            if (r.NotChecked.Count > 0 || r.Seen.Count > 0) hits["unchecked"] = new Rect(86, 64, 420, 22);

            var up = s.Uptime;
            string since = up.TotalDays >= 1 ? (int)up.TotalDays + " d " + up.Hours + " h" : up.Hours + " h " + up.Minutes + " min";
            double right = 1096;
            if (!s.Elevated)
            {
                var label = Make("Modo completo", Strong, 14, t.Panel);
                var rect = new Rect(right - label.Width - 32, 34, label.Width + 32, 36);
                Box(dc, t.Accent, hover == "elevate" ? t.Ink : null, 2, rect, 6);
                dc.DrawText(label, new Point(rect.X + 16, rect.Y + 8));
                hits["elevate"] = rect;
                right = rect.X - 20;
            }
            else
            {
                WriteRight(dc, "Modo completo ativo", Strong, 13, t.Ok, right, 26);
            }
            WriteRight(dc, "Ligado há " + since, Text, 13, t.Muted, right, s.Elevated ? 46 : 34);
            WriteRight(dc, s.OsName, Text, 13, t.Muted, right, s.Elevated ? 64 : 52);
            if (Peaks != null)
            {
                double widest = Math.Max(Make(s.OsName, Text, 13, t.Muted).Width, Make("Modo completo ativo", Strong, 13, t.Ok).Width);
                var label = Make("Registro de picos", Strong, 14, t.Ink);
                var rect = new Rect(right - widest - 20 - label.Width - 32, 34, label.Width + 32, 36);
                Box(dc, t.Panel, Selected == "peaks" ? t.Accent : hover == "peaks" ? t.Muted : t.Line, Selected == "peaks" ? 2.5 : 1.2, rect, 6);
                dc.DrawText(label, new Point(rect.X + 16, rect.Y + 8));
                hits["peaks"] = rect;
            }
        }

        // Corpo de uma peca clicavel. A borda e o selo mostram o estado.
        void Part(DrawingContext dc, string key, Rect rect, Level level)
        {
            var t = Theme;
            bool sel = Selected == key;
            Box(dc, t.PartFill, sel ? t.Accent : hover == key ? t.Muted : t.Line, sel ? 3 : 1.2, rect, 8);
            var clip = new RectangleGeometry(rect, 8, 8);
            dc.PushClip(clip);
            dc.DrawRectangle(t.For(level), null, new Rect(rect.X, rect.Y, 6, rect.Height));
            dc.Pop();
            hits[key] = rect;
        }

        static Level Shown(Report r, string key) { return r.Part(key); }

        void Tower(DrawingContext dc, Rect a)
        {
            var t = Theme;
            Box(dc, t.Panel, t.Line, 1, a, 14);

            // placa-mae
            var mb = new Rect(a.X + 16, a.Y + 16, 388, 408);
            Box(dc, t.Board, hover == "board" || Selected == "board" ? t.Accent : t.Line, Selected == "board" ? 3 : 1.2, mb, 10);
            hits["board"] = mb;
            Badge(dc, Shown(r, "board"), mb.X + 18, mb.Bottom - 20, 8);
            int system = 0;
            foreach (var f in r.Findings) if (f.Part == "board") system++;
            Write(dc, "Placa-mãe e Windows" + (system == 0 ? " · " + s.BoardName : system == 1 ? " · 1 aviso (clique)" : " · " + system + " avisos (clique)"),
                Strong, 13, system == 0 ? t.Muted : t.For(Shown(r, "board")), mb.X + 34, mb.Bottom - 29, 346);

            // processador: cooler desenhado, o miolo acompanha o uso
            var cpu = new Rect(mb.X + 16, mb.Y + 16, 214, 214);
            Part(dc, "cpu", cpu, Shown(r, "cpu"));
            var c = new Point(cpu.X + 110, cpu.Y + 92);
            var ring = new Pen(t.Line, 10);
            dc.DrawEllipse(null, ring, c, 62, 62);
            Arc(dc, c, 62, s.CpuLoad / 100.0, t.Accent, 10);
            var load = Make(Pct(s.CpuLoad), Num, 40, t.Ink);
            dc.DrawText(load, new Point(c.X - load.Width / 2, c.Y - 30));
            var clock = Make(s.CpuMhz != null ? (s.CpuMhz.Value / 1000).ToString("0.00", Br) + " GHz" : "", Text, 13, t.Muted);
            dc.DrawText(clock, new Point(c.X - clock.Width / 2, c.Y + 14));
            Write(dc, "Processador", Strong, 14, t.Ink, cpu.X + 18, cpu.Bottom - 47);
            if (s.CpuTemp == null) WriteRight(dc, "sem sensor", Text, 12, t.Muted, cpu.Right - 12, cpu.Bottom - 46);
            else TempRight(dc, s.CpuTemp.Value, Range.Cpu, cpu.Right - 12, cpu.Bottom - 50, 20);
            Write(dc, s.CpuName, Text, 11.5, t.Muted, cpu.X + 18, cpu.Bottom - 26, 186);

            // pentes de memoria
            var ram = new Rect(mb.X + 246, mb.Y + 16, 126, 214);
            Part(dc, "ram", ram, Shown(r, "ram"));
            int slots = Math.Max(Math.Max(s.RamSlots, s.RamModules.Count), 2);
            slots = Math.Min(slots, 8);
            double used = s.RamTotal > 0 ? (double)s.RamUsed / s.RamTotal : 0;
            double sw = Math.Min(20, (ram.Width - 30) / slots - 5);
            double x = ram.X + (ram.Width - slots * (sw + 6) + 6) / 2 + 3;
            for (int i = 0; i < slots; i++)
            {
                var stick = new Rect(x + i * (sw + 6), ram.Y + 16, sw, 120);
                bool filled = i < s.RamModules.Count;
                Box(dc, t.Board, t.Line, 1, stick, 3);
                if (filled)
                {
                    double h = (stick.Height - 4) * used;
                    Box(dc, t.For(Range.Memory.Of(used * 100)), null, 0, new Rect(stick.X + 2, stick.Bottom - 2 - h, stick.Width - 4, h), 2);
                }
            }
            Write(dc, "Memória", Strong, 14, t.Ink, ram.X + 16, ram.Y + 146);
            var memory = Range.Memory.Of(used * 100);
            Write(dc, Pct(used * 100), Num, 22, t.For(memory), ram.X + 16, ram.Y + 164);
            Write(dc, AmountWord(memory), Strong, 11.5, t.For(memory), ram.X + 64, ram.Y + 172);
            Write(dc, "de " + (s.RamTotal / 1073741824.0).ToString("0", Br) + " GB", Text, 12, t.Muted, ram.X + 16, ram.Y + 190);

            // placa de video
            var gpu = new Rect(mb.X + 16, mb.Y + 248, 356, 118);
            Part(dc, "gpu", gpu, Shown(r, "gpu"));
            for (int i = 0; i < 2; i++)
            {
                var fc = new Point(gpu.X + 52 + i * 72, gpu.Y + 46);
                dc.DrawEllipse(t.Board, new Pen(t.Line, 1.2), fc, 31, 31);
                for (int b = 0; b < 7; b++)
                {
                    double ang = b * Math.PI * 2 / 7;
                    dc.DrawLine(new Pen(t.Line, 4), new Point(fc.X + Math.Cos(ang) * 9, fc.Y + Math.Sin(ang) * 9),
                        new Point(fc.X + Math.Cos(ang + 0.7) * 27, fc.Y + Math.Sin(ang + 0.7) * 27));
                }
                dc.DrawEllipse(t.Line, null, fc, 9, 9);
            }
            Write(dc, "Placa de vídeo", Strong, 14, t.Ink, gpu.X + 172, gpu.Y + 14);
            var edge = s.Gpu.Edge == null ? Level.Unknown : Range.Gpu.Of(s.Gpu.Edge.Value);
            Write(dc, Deg(s.Gpu.Edge), Num, 30, edge == Level.Unknown ? t.Muted : t.For(edge), gpu.X + 172, gpu.Y + 34);
            Write(dc, Pct(s.Gpu.Load ?? 0), Num, 30, t.Muted, gpu.X + 276, gpu.Y + 34);
            Write(dc, edge == Level.Unknown ? "temperatura" : "temperatura " + TempWord(edge), Text, 11, edge == Level.Unknown ? t.Muted : t.For(edge), gpu.X + 172, gpu.Y + 70);
            Write(dc, "uso", Text, 11, t.Muted, gpu.X + 276, gpu.Y + 70);
            Write(dc, s.Gpu.Name, Text, 11.5, t.Muted, gpu.X + 20, gpu.Bottom - 24, 320);

            // baias dos discos
            double dx = a.X + 420, dw = a.Right - 16 - dx;
            int n = s.Disks.Count;
            if (!s.SlowReady) Write(dc, "Lendo os discos…", Text, 13, t.Muted, dx, a.Y + 24);
            double each = n > 0 ? Math.Min(112, (408 - (n - 1) * 10) / (double)n) : 112;
            for (int i = 0; i < n && i < 5; i++)
            {
                var d = s.Disks[i];
                string key = "disk" + d.Number;
                var rect = new Rect(dx, a.Y + 16 + i * (each + 10), dw, each);
                Part(dc, key, rect, Shown(r, key));
                string letters = "";
                foreach (var v in d.Volumes) letters += (letters.Length > 0 ? " " : "") + v.Letter + ":";
                Write(dc, d.Kind + "  " + letters, Strong, 14, t.Ink, rect.X + 16, rect.Y + 7, dw - 70);
                if (d.Temp != null) TempRight(dc, d.Temp.Value, Range.Disk(d.Rotational == true), rect.Right - 10, rect.Y + 6, 18);
                if (each >= 76) Write(dc, d.Model, Text, 11, t.Muted, rect.X + 16, rect.Y + 29, dw - 24);
                long total = 0, free = 0;
                foreach (var v in d.Volumes) { total += v.Total; free += v.Free; }
                if (total > 0)
                {
                    var bar = new Rect(rect.X + 16, rect.Bottom - 29, dw - 28, 7);
                    Box(dc, t.Board, null, 0, bar, 3.5);
                    Box(dc, t.For(Range.Space(free * 100.0 / total)), null, 0, new Rect(bar.X, bar.Y, bar.Width * (total - free) / total, bar.Height), 3.5);
                    Write(dc, DiskSize(free) + " livres de " + DiskSize(total), Text, 11, t.Muted, rect.X + 16, rect.Bottom - 19);
                }
            }
        }

        static void Arc(DrawingContext dc, Point c, double radius, double fraction, Brush brush, double thickness)
        {
            fraction = Math.Max(0, Math.Min(0.999, fraction));
            if (fraction <= 0.004) return;
            double a = fraction * Math.PI * 2 - Math.PI / 2;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X, c.Y - radius), false, false);
                ctx.ArcTo(new Point(c.X + Math.Cos(a) * radius, c.Y + Math.Sin(a) * radius), new Size(radius, radius), 0,
                    fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(brush, thickness), g);
        }

        // ---------- painel da direita ----------
        double px, py, pw;

        void Big(DrawingContext dc, int column, string value, string label, Level level = Level.Unknown)
        {
            double x = px + column * (pw / 3);
            Write(dc, value, Num, 30, level == Level.Unknown ? Theme.Ink : Theme.For(level), x, py, pw / 3 - 6);
            Write(dc, label, Text, 12, Theme.Muted, x, py + 36, pw / 3 - 6, 2);
        }

        void Row(DrawingContext dc, string label, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            Write(dc, label, Text, 13, Theme.Muted, px, py, 150);
            Write(dc, value, Strong, 13, Theme.Ink, px + 156, py, pw - 156);
            py += 22;
        }

        void Heading(DrawingContext dc, string text)
        {
            py += 10;
            Write(dc, text, Strong, 14, Theme.Ink, px, py);
            py += 26;
        }

        void Chart(DrawingContext dc, string key, string label, bool percent)
        {
            History h;
            if (!histories.TryGetValue(key, out h)) return;
            var t = Theme;
            var area = new Rect(px, py + 22, pw, 90);
            double max = 100;
            if (!percent)
            {
                max = 102400;
                for (int i = 0; i < h.Count; i++) max = Math.Max(max, h.At(i));
            }
            Write(dc, label, Text, 12, t.Muted, px, py);
            WriteRight(dc, percent ? "máx. 100%" : "máx. " + Speed(max), Text, 12, t.Muted, px + pw, py);
            var line = new Pen(t.Line, 1);
            for (int i = 0; i <= 2; i++) dc.DrawLine(line, new Point(area.X, area.Y + i * area.Height / 2), new Point(area.Right, area.Y + i * area.Height / 2));
            if (h.Count > 1)
            {
                var stroke = new StreamGeometry();
                var fill = new StreamGeometry();
                double step = area.Width / (h.Data.Length - 1);
                double start = area.Right - (h.Count - 1) * step;
                using (var a = stroke.Open())
                using (var b = fill.Open())
                {
                    b.BeginFigure(new Point(start, area.Bottom), true, true);
                    for (int i = 0; i < h.Count; i++)
                    {
                        var p = new Point(start + i * step, area.Bottom - Math.Min(1, h.At(i) / max) * area.Height);
                        if (i == 0) a.BeginFigure(p, false, false); else a.LineTo(p, true, false);
                        b.LineTo(p, false, false);
                    }
                    b.LineTo(new Point(area.Right, area.Bottom), false, false);
                }
                dc.DrawGeometry(t.AccentSoft, null, fill);
                dc.DrawGeometry(null, new Pen(t.Accent, 1.8), stroke);
            }
            py += 122;
        }

        void Processes(DrawingContext dc, List<TopProc> list, bool memory)
        {
            Heading(dc, memory ? "Quem mais usa memória" : "Quem mais usa o processador");
            foreach (var p in list)
            {
                Write(dc, p.Name, Text, 13, Theme.Ink, px, py, pw - 90);
                WriteRight(dc, memory ? (p.Memory >= 1L << 30 ? Gb(p.Memory) : (p.Memory >> 20) + " MB") : p.Cpu.ToString("0.0", Br) + "%", Strong, 13, Theme.Muted, px + pw, py);
                py += 20;
            }
        }

        void Details(DrawingContext dc, Rect a)
        {
            var t = Theme;
            Box(dc, t.Panel, t.Line, 1, a, 14);
            px = a.X + 22; pw = a.Width - 44; py = a.Y + 18;
            dc.PushClip(new RectangleGeometry(a, 14, 14));

            Disk disk = null;
            if (Selected.StartsWith("disk")) foreach (var d in s.Disks) if ("disk" + d.Number == Selected) disk = d;

            if (Selected == "peaks" && Peaks != null)
            {
                PeaksPanel(dc, a);
            }
            else if (Selected == "unchecked")
            {
                Title(dc, "Vistos e não verificados", "O que não foi medido nunca conta como “bom”.");
                if (r.Seen.Count > 0)
                {
                    Write(dc, "Você marcou como visto", Strong, 14, t.Ink, px, py);
                    py += 26;
                    for (int i = 0; i < r.Seen.Count && i < 5; i++)
                    {
                        double width = Button(dc, "restore" + i, "Mostrar de novo", px + pw, py);
                        py += Math.Max(30, Write(dc, r.Seen[i].Title, Text, 12.5, t.Muted, px, py + 2, pw - width - 10, 3) + 8);
                    }
                    py += 10;
                }
                if (r.NotChecked.Count > 0)
                {
                    Write(dc, "Não foi possível verificar", Strong, 14, t.Ink, px, py);
                    py += 26;
                }
                foreach (var item in r.NotChecked)
                {
                    if (py > a.Bottom - 40) break;
                    py += Write(dc, "•  " + item, Text, 13, t.Ink, px, py, pw, 2) + 6;
                }
                py += 10;
                Write(dc, "O Pulso também não testa os chips de memória nem mede a fonte, e nenhum programa garante que um disco não vai falhar. Mantenha backup.", Text, 12.5, t.Muted, px, py, pw, 4);
            }
            else if (Selected == "cpu")
            {
                Title(dc, "Processador", s.CpuName);
                Big(dc, 0, Pct(s.CpuLoad), "uso");
                Big(dc, 1, s.CpuMhz != null ? (s.CpuMhz.Value / 1000).ToString("0.00", Br) : "—", "GHz agora");
                Big(dc, 2, s.CpuTemp == null ? "—" : s.CpuTemp + "°", s.CpuTemp == null ? (s.DriverInstalled ? "temperatura: use o Modo completo" : "temperatura: sem sensor") : "temperatura", s.CpuTemp == null ? Level.Unknown : Range.Cpu.Of(s.CpuTemp.Value));
                py += 76;
                if (s.CpuTemp != null) { Scale(dc, "Temperatura", s.CpuTemp.Value, Range.Cpu, "tcpu"); PeakToday(dc, "cpu"); }
                Chart(dc, "cpu", "Uso nos últimos 2 minutos", true);
                double bw = pw / Math.Max(1, s.ThreadLoad.Length);
                for (int i = 0; i < s.ThreadLoad.Length; i++)
                {
                    var bar = new Rect(px + i * bw, py, Math.Max(2, bw - 5), 36);
                    Box(dc, t.Board, null, 0, bar, 3);
                    double h = bar.Height * s.ThreadLoad[i] / 100;
                    Box(dc, t.Accent, null, 0, new Rect(bar.X, bar.Bottom - h, bar.Width, h), 3);
                }
                py += 40;
                Write(dc, s.Cores + " núcleos, " + s.Threads + " linhas de execução" + (s.CpuPower != null ? " · consumo " + s.CpuPower + " W" : ""), Text, 12, t.Muted, px, py);
                py += 18;
                Processes(dc, s.TopCpu, false);
            }
            else if (Selected == "ram")
            {
                Title(dc, "Memória", s.RamModules.Count + " pente(s) em " + Math.Max(s.RamSlots, s.RamModules.Count) + " encaixes");
                Big(dc, 0, (s.RamUsed / 1073741824.0).ToString("0.0", Br), "GB em uso", s.RamTotal > 0 ? Range.Memory.Of(s.RamUsed * 100.0 / s.RamTotal) : Level.Unknown);
                Big(dc, 1, ((s.RamTotal - s.RamUsed) / 1073741824.0).ToString("0.0", Br), "GB livres");
                Big(dc, 2, s.CommitLimit > 0 ? Pct(s.CommitUsed * 100.0 / s.CommitLimit) : "—", "do limite comprometido");
                py += 76;
                Chart(dc, "ram", "Uso nos últimos 2 minutos", true);
                foreach (var m in s.RamModules)
                    Row(dc, m.Slot, Gb(m.Size) + (m.Speed > 0 ? " · " + m.Speed + " MHz" : "") + " · " + m.Maker + " " + m.Part);
                Processes(dc, s.TopMemory, true);
            }
            else if (Selected == "gpu")
            {
                var g = s.Gpu;
                Title(dc, "Placa de vídeo", g.Name);
                Big(dc, 0, g.Edge == null ? "—" : g.Edge + "°", "temperatura", g.Edge == null ? Level.Unknown : Range.Gpu.Of(g.Edge.Value));
                Big(dc, 1, g.Hotspot == null ? "—" : g.Hotspot + "°", "ponto mais quente", g.Hotspot == null ? Level.Unknown : Range.Hotspot.Of(g.Hotspot.Value));
                Big(dc, 2, Pct(g.Load ?? 0), "uso");
                py += 76;
                if (g.Edge != null) { Scale(dc, "Temperatura", g.Edge.Value, Range.Gpu, "tgpu"); PeakToday(dc, "gpu"); }
                if (g.Hotspot != null) Scale(dc, "Ponto mais quente", g.Hotspot.Value, Range.Hotspot, null);
                Chart(dc, "gpu", "Uso nos últimos 2 minutos", true);
                if (g.VramTotal > 0) Row(dc, "Memória de vídeo", Gb(g.VramUsed) + " de " + Gb(g.VramTotal));
                if (g.FanRpm != null) Row(dc, "Ventoinhas", g.FanRpm == 0 ? "paradas (normal com pouca carga)" : g.FanRpm + " RPM" + (g.FanPct != null ? " (" + g.FanPct + "%)" : ""));
                if (g.Power != null) Row(dc, "Consumo do chip", g.Power + " W");
                if (g.CoreMhz != null) Row(dc, "Relógio do chip", g.CoreMhz + " MHz");
                if (g.MemMhz != null) Row(dc, "Relógio da memória", g.MemMhz + " MHz");
                Row(dc, "Driver", g.Driver);
                Row(dc, "Data do driver", g.DriverDate);
                if (!g.Sensors) Write(dc, "Sensores disponíveis só para placas AMD nesta versão.", Text, 12.5, t.Muted, px, py + 8, pw, 2);
            }
            else if (disk != null)
            {
                Title(dc, disk.Kind + " · " + DiskSize(disk.Size), disk.Model);
                Big(dc, 0, disk.Temp == null ? "—" : disk.Temp + "°", disk.Temp == null ? "temperatura: sem leitura" : "temperatura",
                    disk.Temp == null ? Level.Unknown : Range.Disk(disk.Rotational == true).Of(disk.Temp.Value));
                Big(dc, 1, disk.LifeLeft != null ? disk.LifeLeft + "%" : disk.WindowsHealth == 0 ? "Boa" : disk.WindowsHealth == 1 ? "Aviso" : disk.WindowsHealth == 2 ? "Ruim" : "—",
                    disk.LifeLeft != null ? "vida útil restante" : "avaliação do Windows",
                    disk.LifeLeft != null ? Range.Life(disk.LifeLeft.Value) : disk.WindowsHealth == 0 ? Level.Ok : disk.WindowsHealth == 1 ? Level.Warn : disk.WindowsHealth == 2 ? Level.Critical : Level.Unknown);
                Big(dc, 2, Pct(Activity(disk)), "ocupado agora");
                py += 76;
                if (disk.Temp != null) Scale(dc, "Temperatura", disk.Temp.Value, Range.Disk(disk.Rotational == true), null);
                Chart(dc, Selected, "Atividade nos últimos 2 minutos", true);
                foreach (var v in disk.Volumes)
                    Row(dc, v.Letter + ": " + v.Label, DiskSize(v.Free) + " livres de " + DiskSize(v.Total) + " (" + Pct(v.FreePct) + ")");
                if (disk.SmartRead)
                {
                    Heading(dc, "Sinais do próprio disco (SMART)");
                    if (disk.PowerOnHours != null) Row(dc, "Horas ligado", disk.PowerOnHours.Value.ToString("N0", Br));
                    if (disk.Reallocated != null) Row(dc, "Setores trocados", disk.Reallocated.ToString());
                    if (disk.Pending != null) Row(dc, "Setores pendentes", disk.Pending.ToString());
                    if (disk.Uncorrectable != null) Row(dc, "Sem correção", disk.Uncorrectable.ToString());
                    if (disk.CrcErrors != null) Row(dc, "Erros de cabo (CRC)", disk.CrcErrors.ToString());
                }
                else
                {
                    py += 10;
                    Write(dc, "Horas de uso, setores defeituosos e vida útil aparecem no Modo completo.", Text, 12.5, t.Muted, px, py, pw, 2);
                }
            }
            else
            {
                Title(dc, "Placa-mãe e Windows", s.BoardName);
                Big(dc, 0, s.Events.Read ? s.Events.BlueScreens.ToString() : "—", "telas azuis em 30 dias");
                Big(dc, 1, s.Events.Read ? s.Events.UnexpectedShutdowns.ToString() : "—", "desligamentos inesperados");
                Big(dc, 2, s.Events.Read ? (s.Events.HardwareFatal + s.Events.HardwareCorrected).ToString() : "—", "erros de hardware");
                py += 82;
                if (!HasFindings("board")) Chart(dc, "board", "Rede: recebendo agora " + Speed(s.NetDown) + " · enviando " + Speed(s.NetUp), false);
                Row(dc, "Rede", s.NetName);
                foreach (var fan in s.Fans) Row(dc, fan.Name, fan.Rpm + " RPM");
                Row(dc, "Sistema", s.OsName);
                Row(dc, "BIOS", s.BiosVersion);
                if (s.LastUpdate != null) Row(dc, "Última atualização", s.LastUpdate.Value.ToString("dd/MM/yyyy", Br));
                py += 10;
                Write(dc, s.Fans.Count > 0 ? "Fonte e tensões não são medidas." : "Ventoinhas aparecem no Modo completo. Fonte e tensões não são medidas.", Text, 12.5, t.Muted, px, py, pw, 2);
            }
            dc.Pop();
        }

        // botao pequeno alinhado pela direita; devolve a largura
        double Button(DrawingContext dc, string key, string text, double right, double y)
        {
            var t = Theme;
            var label = Make(text, Strong, 12, t.Ink);
            var rect = new Rect(right - label.Width - 18, y, label.Width + 18, 24);
            Box(dc, hover == key ? t.Board : t.PartFill, t.Line, 1, rect, 5);
            dc.DrawText(label, new Point(rect.X + 9, rect.Y + 3));
            hits[key] = rect;
            return rect.Width;
        }

        static string Duration(int seconds)
        {
            if (seconds >= 3600) return seconds / 3600 + " h " + seconds % 3600 / 60 + " min";
            if (seconds >= 60) return seconds / 60 + " min";
            return seconds + " s";
        }

        static Range RangeOf(Peak p)
        {
            if (p.Id == "ram") return Range.Memory;
            if (p.Id == "hot") return Range.Hotspot;
            if (p.Id == "gpu") return Range.Gpu;
            if (p.Id == "cpu") return Range.Cpu;
            return p.Label.StartsWith("HD ") ? Range.Hdd : Range.Ssd;
        }

        // linha "maxima de hoje" nos detalhes de uma peca
        void PeakToday(DrawingContext dc, string id)
        {
            if (Peaks == null) return;
            foreach (var p in Peaks.Summary(s.Time, 1))
                if (p.Id == id)
                {
                    Write(dc, "Máxima de hoje: " + p.Max.ToString("0", Br) + " °C, às " + p.When.ToString("HH:mm", Br), Text, 12, Theme.Muted, px, py - 6);
                    py += 18;
                }
        }

        void PeaksPanel(DrawingContext dc, Rect a)
        {
            var t = Theme;
            Title(dc, "Registro de picos", "Observado: " + Duration(Peaks.WatchedSeconds(s.Time, period)) + " com o Pulso rodando");
            double x = px;
            foreach (int days in new int[] { 1, 7, 30 })
            {
                var label = Make(days == 1 ? "Hoje" : days + " dias", Strong, 12, days == period ? t.Panel : t.Ink);
                var rect = new Rect(x, py - 4, label.Width + 24, 26);
                Box(dc, days == period ? t.Accent : hover == "period" + days ? t.Board : t.PartFill, t.Line, 1, rect, 5);
                dc.DrawText(label, new Point(rect.X + 12, rect.Y + 4));
                hits["period" + days] = rect;
                x = rect.Right + 8;
            }
            py += 34;
            var list = Peaks.Summary(s.Time, period);
            for (int i = 0; i < list.Count && i < 8; i++)
            {
                var p = list[i];
                var level = RangeOf(p).Of(p.Max);
                string unit = p.Unit == "%" ? "%" : " °C";
                Write(dc, p.Label, Strong, 13, t.Ink, px, py, pw - 80);
                WriteRight(dc, p.Max.ToString("0", Br) + unit, Num, 19, t.For(level), px + pw, py - 3);
                string when = "máxima " + (period == 1 ? "às " + p.When.ToString("HH:mm", Br) : "em " + p.When.ToString("dd/MM 'às' HH:mm", Br));
                string counts = p.Warn == 0 ? " · sempre no verde"
                    : " · amarelo " + p.Warn + "×" + (p.High > 0 ? " · vermelho " + p.High + "× (" + Duration(p.HighSeconds) + ")" : "");
                Write(dc, when + counts, Text, 11.5, p.High > 0 ? t.Critical : t.Muted, px, py + 18, pw);
                py += 40;
            }
            if (list.Count == 0) Write(dc, "Ainda não há leituras neste período.", Text, 13, t.Muted, px, py);

            double bottom = a.Bottom - 82;
            Write(dc, "“Vezes” conta cada subida para a faixa. Ao fechar no X, o Pulso continua registrando ao lado do relógio.", Text, 12, t.Muted, px, bottom, pw, 2);
            var toggle = Make("Iniciar com o Windows: " + (StartsWithWindows ? "ligado" : "desligado"), Strong, 12, t.Ink);
            var button = new Rect(px, bottom + 40, toggle.Width + 24, 28);
            Box(dc, hover == "start" ? t.Board : t.PartFill, StartsWithWindows ? t.Ok : t.Line, StartsWithWindows ? 2 : 1, button, 5);
            dc.DrawText(toggle, new Point(button.X + 12, button.Y + 5));
            hits["start"] = button;
        }

        // os avisos da peca aberta, explicados ali mesmo
        void PartFindings(DrawingContext dc)
        {
            var t = Theme;
            bool any = false;
            for (int i = 0; i < r.Findings.Count; i++)
            {
                var f = r.Findings[i];
                if (f.Part != Selected) continue;
                any = true;
                Badge(dc, f.Level, px + 9, py + 10, 8);
                py += Write(dc, f.Title, Strong, 13, t.For(f.Level), px + 26, py, pw - 26, 2);
                py += Write(dc, f.Detail, Text, 12, t.Muted, px + 26, py + 2, pw - 26, 3) + 6;
                if (f.Key != null)
                {
                    Button(dc, "seen" + i, "Já vi", px + pw, py);
                    py += 30;
                }
                py += 4;
            }
            if (any) py += 8;
        }

        bool HasFindings(string part) { return r.Findings.Exists(delegate(Finding f) { return f.Part == part; }); }

        void Title(DrawingContext dc, string title, string sub)
        {
            Write(dc, title, Strong, 21, Theme.Ink, px, py, pw);
            py += 30;
            Write(dc, sub, Text, 13, Theme.Muted, px, py, pw);
            py += 30;
            PartFindings(dc);
        }

        void Findings(DrawingContext dc, Rect a)
        {
            var t = Theme;
            Box(dc, t.Panel, t.Line, 1, a, 14);
            if (!s.SlowReady && r.Findings.Count == 0)
            {
                Write(dc, "Conferindo discos e histórico do Windows…", Text, 14, t.Muted, a.X + 20, a.Y + 20);
                return;
            }
            if (r.Findings.Count == 0)
            {
                Badge(dc, Level.Ok, a.X + 30, a.Y + 34, 11);
                Write(dc, "Nenhum problema encontrado", Strong, 16, t.Ink, a.X + 52, a.Y + 22);
                Write(dc, "Clique em qualquer peça do desenho para ver os detalhes dela.", Text, 13, t.Muted, a.X + 52, a.Y + 48, a.Width - 70);
                return;
            }
            const int perPage = 2;
            int pages = (r.Findings.Count + perPage - 1) / perPage;
            if (findingsPage >= pages) findingsPage = 0;
            double y = a.Y + 12;
            for (int i = findingsPage * perPage; i < r.Findings.Count && i < (findingsPage + 1) * perPage; i++)
            {
                var f = r.Findings[i];
                var row = new Rect(a.X + 8, y - 4, a.Width - (pages > 1 ? 82 : 16), 56);
                if (hover == "find" + i) Box(dc, t.Board, null, 0, row, 8);
                Badge(dc, f.Level, a.X + 30, y + 22, 11);
                double button = 0;
                if (f.Key != null) button = Button(dc, "seen" + i, "Já vi", row.Right - 6, y + 2) + 8;
                Write(dc, f.Title, Strong, 14, t.Ink, a.X + 52, y + 2, row.Width - 56 - button);
                Write(dc, f.Detail, Text, 12.5, t.Muted, a.X + 52, y + 24, row.Width - 56, 2);
                hits["find" + i] = row;
                y += 60;
            }
            if (pages > 1)
            {
                var next = new Rect(a.Right - 66, a.Y + 12, 54, a.Height - 24);
                Box(dc, hover == "page" ? t.Board : t.Panel, t.Line, 1, next, 8);
                var label = Make((findingsPage + 1) + "/" + pages + "\n  ›", Strong, 14, t.Ink);
                dc.DrawText(label, new Point(next.X + (next.Width - label.Width) / 2, next.Y + 30));
                hits["page"] = next;
            }
        }

        void Footer(DrawingContext dc)
        {
            string self = s.SelfMemory > 0
                ? "O Pulso está usando " + (s.SelfMemory / 1048576.0).ToString("0", Br) + " MB de memória e " + s.SelfCpu.ToString("0.0", Br) + "% do processador"
                : "";
            Write(dc, self, Text, 11.5, Theme.Muted, 26, 697);
            double x = 1094;
            x = Legend(dc, "Ctrl+T: claro/escuro", Theme.Muted, false, x);
            x = Legend(dc, "alto", Theme.Critical, true, x);
            x = Legend(dc, "atenção", Theme.Warn, true, x);
            Legend(dc, "bom", Theme.Ok, true, x);
        }

        double Legend(DrawingContext dc, string text, Brush color, bool dot, double right)
        {
            var f = Make(text, Text, 11.5, Theme.Muted);
            dc.DrawText(f, new Point(right - f.Width, 697));
            double x = right - f.Width;
            if (dot) { dc.DrawEllipse(color, null, new Point(x - 9, 705), 4.5, 4.5); x -= 18; }
            return x - 14;
        }

        // ---------- mouse ----------
        string HitAt(Point p)
        {
            string found = null;
            double area = double.MaxValue;
            foreach (var kv in hits)
            {
                double a = kv.Value.Width * kv.Value.Height;
                if (kv.Value.Contains(p) && a < area) { found = kv.Key; area = a; }
            }
            return found;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var h = HitAt(e.GetPosition(this));
            if (h == hover) return;
            hover = h;
            Cursor = h == null ? Cursors.Arrow : Cursors.Hand;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            hover = null;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            Click(e.GetPosition(this));
        }

        // centro de um botao desenhado (usado nos testes)
        public Point? CenterOf(string key)
        {
            Rect rect;
            if (!hits.TryGetValue(key, out rect)) return null;
            return new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        }

        public void Click(Point where)
        {
            var h = HitAt(where);
            if (h == null) return;
            if (h == "elevate") { if (Elevate != null) Elevate(); }
            else if (h == "page") { findingsPage++; InvalidateVisual(); }
            else if (h == "start") { if (ToggleStart != null) ToggleStart(); }
            else if (h.StartsWith("period")) { period = int.Parse(h.Substring(6)); InvalidateVisual(); }
            else if (h.StartsWith("seen"))
            {
                int i = int.Parse(h.Substring(4));
                if (i < r.Findings.Count && SetSeen != null) SetSeen(r.Findings[i].Key, true);
            }
            else if (h.StartsWith("restore"))
            {
                int i = int.Parse(h.Substring(7));
                if (i < r.Seen.Count && SetSeen != null) SetSeen(r.Seen[i].Key, false);
            }
            else if (h.StartsWith("find"))
            {
                int i = int.Parse(h.Substring(4));
                if (i < r.Findings.Count) Pick(r.Findings[i].Part);
            }
            else Pick(h);
        }
    }
}
