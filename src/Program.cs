using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

[assembly: AssemblyTitle("Pulso")]
[assembly: AssemblyProduct("Pulso")]
[assembly: AssemblyDescription("Monitor de saúde do computador")]
[assembly: AssemblyVersion("1.0.0.0")]
// DLLs do Windows e da AMD so podem vir de System32 (importante no modo com administrador)
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace Pulso
{
    static class Program
    {
        static volatile bool visible = true, running = true;

        // erro numa leitura nao pode fechar o programa: anota e tenta de novo
        public static void Log(Exception e)
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulso");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "erros.txt");
                if (!File.Exists(file) || new FileInfo(file).Length < 100000)
                    File.AppendAllText(file, DateTime.Now.ToString("s") + " " + e + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i < 0 ? null : i + 1 < args.Length ? args[i + 1] : "";
        }

        // tarefa do Windows criada pelo instalar.ps1: abre como administrador sem perguntar
        static bool RunTask()
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/run /tn Pulso");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (var p = Process.Start(psi)) return p.WaitForExit(10000) && p.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        static bool Elevate()
        {
            if (RunTask()) return true;
            try
            {
                var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--elevado");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // recusou o pedido do Windows
        }

        [STAThread]
        static int Main(string[] args)
        {
            // atalho: pede administrador ao abrir; se a pessoa recusar, abre no modo normal
            if (Array.IndexOf(args, "--completo") >= 0 && (ShowExisting() || (!Sampler.IsElevated() && Elevate()))) return 0;
            var tests = Arg(args, "--teste");
            if (tests != null) return Tests.Run(tests);
            var demo = Arg(args, "--demo");
            if (demo != null) return Demo.Run(demo);
            var diag = Arg(args, "--diag");
            if (diag != null) { Diagnose(diag); return 0; }

            var photo = Arg(args, "--foto");
            bool created = true;
            Mutex mutex = null;
            if (photo == null)
            {
                try
                {
                    mutex = new Mutex(false, "Local\\PulsoMonitor");
                    // quem vem pelo botao "Modo completo" espera a janela anterior fechar
                    try { created = mutex.WaitOne(Array.IndexOf(args, "--elevado") >= 0 ? 3000 : 0); }
                    catch (AbandonedMutexException) { created = true; }
                }
                catch (UnauthorizedAccessException) { created = false; }    // ja aberto como administrador
                if (!created)
                {
                    // ja esta rodando: pede para a janela aparecer (a nao ser na partida automatica)
                    if (Array.IndexOf(args, "--bandeja") < 0) ShowExisting();
                    return 0;
                }
            }

            // desenho por software: menos memoria, e 1 quadro por segundo nao precisa de placa de video
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

            var app = new Application();
            var sampler = new Sampler();
            var health = new Health();
            var board = new Dashboard();
            SeenFile.Load(health.Seen);
            Snapshot latest = null;
            board.SetSeen = delegate(string key, bool seen)
            {
                if (seen) health.Seen.Add(key); else health.Seen.Remove(key);
                SeenFile.Save(health.Seen);
                if (latest != null) board.Refresh(health.Evaluate(latest));
            };

            bool dark = SystemUsesDark();
            var theme = Arg(args, "--tema");
            if (theme != null) dark = theme == "escuro";
            board.Theme = Theme.Make(dark);

            var box = new Viewbox();
            box.Child = board;
            var window = new Window();
            window.Title = "Pulso";
            window.Content = box;
            window.Background = board.Theme.Paper;
            var area = SystemParameters.WorkArea;
            double scale = Math.Min(1, Math.Min((area.Width - 40) / Dashboard.W, (area.Height - 60) / Dashboard.H));
            window.Width = Dashboard.W * scale + 16;
            window.Height = Dashboard.H * scale + 39;
            window.MinWidth = 800;
            window.MinHeight = 540;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.UseLayoutRounding = true;
            try
            {
                using (var icon = Assembly.GetExecutingAssembly().GetManifestResourceStream("pulso.ico"))
                    if (icon != null) window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
            catch (NotSupportedException) { }

            window.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    dark = !dark;
                    board.Theme = Theme.Make(dark);
                    window.Background = board.Theme.Paper;
                    ApplyTitleBar(window, dark);
                    board.InvalidateVisual();
                }
            };
            window.SourceInitialized += delegate { ApplyTitleBar(window, dark); };

            var wake = new AutoResetEvent(false);
            var peaks = new PeakLog();
            var saved = DateTime.UtcNow;
            EventWaitHandle showSignal = null;
            WinForms.NotifyIcon tray = null;
            bool quit = false, warned = false;
            Action savePeaks = delegate { if (photo == null && peaks.Changed) peaks.Save(PeakLog.DefaultPath, DateTime.Now); };
            Action show = delegate
            {
                window.Show();
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                visible = true;
            };
            Action shrink = delegate
            {
                GC.Collect();
                EmptyWorkingSet(Process.GetCurrentProcess().Handle);
            };
            peaks.Load(PeakLog.DefaultPath);
            board.Peaks = peaks;
            if (photo == null)
            {
                try { board.StartsWithWindows = Startup.IsOn(); }
                catch (Exception e) { Log(e); }
                board.ToggleStart = delegate
                {
                    try
                    {
                        Startup.Set(!board.StartsWithWindows);
                        board.StartsWithWindows = Startup.IsOn();
                    }
                    catch (Exception e)
                    {
                        Log(e);
                        MessageBox.Show(window, "Não consegui mudar essa opção. Abra o Pulso no Modo completo e tente de novo.", "Pulso");
                    }
                    board.InvalidateVisual();
                };

                // fechar no X so esconde: continua registrando ao lado do relogio
                tray = new WinForms.NotifyIcon();
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("pulso.ico"))
                    tray.Icon = stream != null ? new System.Drawing.Icon(stream) : System.Drawing.SystemIcons.Application;
                tray.Text = "Pulso: registrando";
                var menu = new WinForms.ContextMenu();
                menu.MenuItems.Add("Abrir o Pulso", delegate { show(); wake.Set(); });
                menu.MenuItems.Add("Sair", delegate { quit = true; app.Shutdown(); });
                tray.ContextMenu = menu;
                tray.MouseClick += delegate(object o, WinForms.MouseEventArgs e)
                {
                    if (e.Button == WinForms.MouseButtons.Left) { show(); wake.Set(); }
                };
                tray.Visible = true;

                window.Closing += delegate(object o, System.ComponentModel.CancelEventArgs e)
                {
                    if (quit) return;
                    e.Cancel = true;
                    window.Hide();
                    visible = false;
                    savePeaks();
                    if (!warned)
                    {
                        warned = true;
                        tray.ShowBalloonTip(4000, "Pulso", "Continuo registrando os picos aqui. Para fechar de vez, clique com o botão direito > Sair.", WinForms.ToolTipIcon.Info);
                    }
                    shrink();
                };
                app.SessionEnding += delegate { quit = true; savePeaks(); };

                var rules = new System.Security.AccessControl.EventWaitHandleSecurity();
                rules.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(
                    System.Security.Principal.WindowsIdentity.GetCurrent().User,
                    System.Security.AccessControl.EventWaitHandleRights.Modify | System.Security.AccessControl.EventWaitHandleRights.Synchronize,
                    System.Security.AccessControl.AccessControlType.Allow));
                bool fresh;
                showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\PulsoMostrar", out fresh, rules);
                var listener = new Thread(delegate()
                {
                    while (showSignal.WaitOne())
                        app.Dispatcher.BeginInvoke(new Action(delegate { show(); wake.Set(); }));
                });
                listener.IsBackground = true;
                listener.Start();
            }

            board.Elevate = delegate
            {
                var answer = MessageBox.Show(window,
                    "O Modo completo lê a temperatura do processador, as ventoinhas e os sinais internos dos discos (SMART).\n\n" +
                    "O Windows vai pedir permissão de administrador. Nada é instalado e nada é alterado no computador.\n\nAbrir no Modo completo?",
                    "Pulso", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes) return;
                quit = true;
                if (Elevate()) app.Shutdown();
                else quit = false;
            };

            var shots = Arg(args, "--peca");
            int samples = 0;

            var worker = new Thread(delegate()
            {
                sampler.Start();
                var slow = new Thread(delegate()
                {
                    while (running)
                    {
                        try { sampler.RefreshSlow(); }
                        catch (Exception e) { Log(e); }
                        wake.Set();
                        // discos e eventos mudam devagar; ler demais impede o HD de descansar
                        for (int i = 0; i < 600 && running; i++) Thread.Sleep(1000);
                    }
                });
                slow.IsBackground = true;
                slow.Start();
                Thread.Sleep(250);
                while (running)
                {
                    bool v = visible;
                    Snapshot snap = null;
                    try { snap = sampler.Sample(v); }
                    catch (Exception e) { Log(e); }
                    if (snap != null) app.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        latest = snap;
                        var report = health.Evaluate(snap);
                        peaks.Observe(snap);
                        if (photo == null)
                        {
                            if ((DateTime.UtcNow - saved).TotalSeconds >= 60) { saved = DateTime.UtcNow; savePeaks(); }
                        }
                        board.Update(snap, report);
                        if (!v) return;
                        if (shots != null) board.Pick(shots);
                        board.InvalidateVisual();
                        if (photo != null && snap.SlowReady && ++samples == 6)
                        {
                            board.UpdateLayout();
                            app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
                            {
                                Save(board, photo);
                                app.Shutdown();
                            }));
                        }
                    }));
                    // escondido ou minimizado: le menos, mas o bastante para pegar os picos
                    wake.WaitOne(visible ? 1000 : 5000);
                }
            });
            worker.IsBackground = true;

            window.StateChanged += delegate
            {
                visible = window.WindowState != WindowState.Minimized;
                if (visible) wake.Set();
                else shrink();
            };

            worker.Start();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (photo == null && Array.IndexOf(args, "--bandeja") >= 0) visible = false;
            else window.Show();
            app.Run();
            savePeaks();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            running = false;
            wake.Set();
            if (mutex != null) mutex.ReleaseMutex();
            return 0;
        }

        public static void Save(Dashboard board, string path)
        {
            var bmp = new RenderTargetBitmap((int)Dashboard.W, (int)Dashboard.H, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(new VisualBrush(board), null, new Rect(0, 0, Dashboard.W, Dashboard.H));
            bmp.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(path)) png.Save(f);
        }

        static void Diagnose(string path)
        {
            var sampler = new Sampler();
            var clock = Stopwatch.StartNew();
            sampler.Start();
            var t = new StringBuilder();
            t.AppendLine("inicio: " + clock.ElapsedMilliseconds + " ms");
            clock.Restart();
            sampler.RefreshSlow();
            t.AppendLine("leitura lenta: " + clock.ElapsedMilliseconds + " ms");
            sampler.Sample(true);
            Thread.Sleep(1100);
            sampler.Sample(true);
            Thread.Sleep(1100);
            sampler.Sample(true);
            Thread.Sleep(1100);
            clock.Restart();
            var s = sampler.Sample(true);
            t.AppendLine("leitura rapida: " + clock.ElapsedMilliseconds + " ms");
            Dump(t, "", s);
            var r = new Health().Evaluate(s);
            t.AppendLine("--- saude: " + r.Worst + ", " + r.Checked + " verificacoes");
            foreach (var f in r.Findings) t.AppendLine(f.Level + " [" + f.Part + "] " + f.Title);
            foreach (var n in r.NotChecked) t.AppendLine("nao verificado: " + n);
            foreach (var d in s.Disks)
            {
                var data = Native.SmartAttributes(d.Number);
                if (data == null) continue;
                t.AppendLine("--- SMART bruto: " + d.Model);
                for (int i = 0; i < 30; i++)
                {
                    int o = 2 + i * 12;
                    if (data[o] == 0) continue;
                    long raw = 0;
                    for (int b = 5; b >= 0; b--) raw = (raw << 8) | data[o + 5 + b];
                    t.AppendLine("id " + data[o] + " atual " + data[o + 3] + " pior " + data[o + 4] + " bruto " + raw);
                }
            }
            File.WriteAllText(path, t.ToString(), Encoding.UTF8);
        }

        static void Dump(StringBuilder t, string indent, object o)
        {
            foreach (var f in o.GetType().GetFields())
            {
                if (f.Name == "Serial") continue;
                var v = f.GetValue(o);
                if (v == null) t.AppendLine(indent + f.Name + " = -");
                else if (v is string || v.GetType().IsPrimitive || v is DateTime || v is TimeSpan) t.AppendLine(indent + f.Name + " = " + v);
                else if (v is double[]) t.AppendLine(indent + f.Name + " = " + string.Join(" ", Array.ConvertAll((double[])v, delegate(double d) { return d.ToString("0"); })));
                else if (v is System.Collections.IEnumerable)
                {
                    int i = 0;
                    foreach (var item in (System.Collections.IEnumerable)v)
                    {
                        t.AppendLine(indent + f.Name + "[" + i++ + "]");
                        Dump(t, indent + "  ", item);
                    }
                }
                else
                {
                    t.AppendLine(indent + f.Name + ":");
                    Dump(t, indent + "  ", v);
                }
            }
        }

        static bool SystemUsesDark()
        {
            using (var k = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize"))
            {
                var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                return v is int && (int)v == 0;
            }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [System.Runtime.InteropServices.DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr process);

        static void ApplyTitleBar(Window w, bool dark)
        {
            int value = dark ? 1 : 0;
            DwmSetWindowAttribute(new WindowInteropHelper(w).Handle, 20, ref value, 4);
        }

        // pede para a instancia que ja esta rodando mostrar a janela
        static bool ShowExisting()
        {
            try
            {
                using (var signal = EventWaitHandle.OpenExisting("Local\\PulsoMostrar",
                    System.Security.AccessControl.EventWaitHandleRights.Modify)) signal.Set();
                return true;
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
