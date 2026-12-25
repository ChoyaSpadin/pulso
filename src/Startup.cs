// "Iniciar com o Windows". Como administrador usa uma tarefa de logon; sem isso, a chave Run do usuario.
// So liga quando a pessoa clica no botao.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace Pulso
{
    static class Startup
    {
        const string Task = "PulsoInicio";
        const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

        static dynamic Folder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            return service.GetFolder("\\");
        }

        static bool HasTask()
        {
            try { Folder().GetTask(Task); return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (Exception e) { if (e is COMException || e is FileNotFoundException) return false; throw; }
        }

        public static bool IsOn()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                if (k != null && k.GetValue("Pulso") != null) return true;
            return HasTask();
        }

        public static void Set(bool on)
        {
            var exe = Assembly.GetExecutingAssembly().Location;
            // tarefa com administrador so para o programa instalado em pasta protegida
            bool protectedFolder = exe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", StringComparison.OrdinalIgnoreCase);
            bool useTask = protectedFolder && Sampler.IsElevated();
            if (!Sampler.IsElevated() && HasTask()) throw new InvalidOperationException("abra no Modo completo para mudar");
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on && !useTask) k.SetValue("Pulso", "\"" + exe + "\" --bandeja");
                else k.DeleteValue("Pulso", false);
            }
            if (on && useTask) Register(exe);
            if (!on && HasTask()) Folder().DeleteTask(Task, 0);
        }

        static void Register(string exe)
        {
            string user = WindowsIdentity.GetCurrent().Name;
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
            service.Connect();
            dynamic def = service.NewTask(0);
            def.Principal.UserId = user;
            def.Principal.LogonType = 3;            // com a pessoa conectada
            def.Principal.RunLevel = 1;             // administrador
            def.Settings.ExecutionTimeLimit = "PT0S";
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            dynamic trigger = def.Triggers.Create(9);       // ao entrar no Windows
            trigger.UserId = user;
            trigger.Delay = "PT20S";
            dynamic action = def.Actions.Create(0);
            action.Path = exe;
            action.Arguments = "--elevado --bandeja";
            action.WorkingDirectory = Path.GetDirectoryName(exe);
            service.GetFolder("\\").RegisterTaskDefinition(Task, def, 6, null, null, 3, null);
        }
    }
}
