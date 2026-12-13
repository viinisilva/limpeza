using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Limpeza
{
    // Ligação com o Windows de verdade: energia, permissão de administrador e aviso de mudança.
    public static class Tuning
    {
        [DllImport("powrprof.dll")]
        static extern int PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")]
        static extern int PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")]
        static extern int PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr group, int access, int index, ref Guid buffer, ref int size);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr p);
        [StructLayout(LayoutKind.Sequential)]
        struct PowerStatus { public byte AC, Battery, Percent, Saver; public int Life, Full; }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out PowerStatus status);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SystemParametersInfoW(uint action, uint param, int[] value, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr w, string l, uint flags, uint timeout, IntPtr result);

        public static void Connect(Env env)
        {
            PowerStatus status;
            env.Laptop = GetSystemPowerStatus(out status) && status.Battery != 255 && (status.Battery & 128) == 0;
            env.PowerPlans = Plans;
            env.PowerPlan = ActivePlan;
            env.SetPowerPlan = p => { var g = new Guid(p); return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0; };
            env.Elevate = order => Elevate(order, true);
            env.Refresh = keys => Refresh(env, keys);
            env.ReadPc = () => Pc.Read(env.Laptop, env.SystemRoot);
            env.MeasureFps = (admin, report) => admin
                ? MeasureAsAdmin(60, order => Elevate(order, false), report)
                : Fps.Run(60, 120, Fps.Foreground, report);
        }

        static string[] Plans()
        {
            var list = new List<string>();
            for (int i = 0; ; i++)
            {
                var g = Guid.Empty;
                int size = 16;
                if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, ref g, ref size) != 0) return list.ToArray();
                list.Add(g.ToString());
            }
        }

        static string ActivePlan()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0) return null;
            try { return ((Guid)Marshal.PtrToStructure(p, typeof(Guid))).ToString(); }
            finally { LocalFree(p); }
        }

        // O Windows mostra o pedido de permissão; "Não" devolve falso.
        static bool Elevate(string order, bool wait)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--admin " + order) { Verb = "runas", UseShellExecute = true }))
                {
                    if (!wait || p == null) return p != null;
                    p.WaitForExit();
                    return p.ExitCode == 0;
                }
            }
            catch (Win32Exception) { return false; }
        }

        static int Number(Env env, string path, string name, int otherwise)
        {
            int n;
            using (var k = env.User.OpenSubKey(path)) return k != null && int.TryParse(Convert.ToString(k.GetValue(name)), out n) ? n : otherwise;
        }

        // Lê do registro o valor já gravado e entrega ao Windows, sem gravar de novo.
        static void Refresh(Env env, List<string> keys)
        {
            if (keys.Contains("mouse"))
                SystemParametersInfoW(4, 0, new[]
                {
                    Number(env, @"Control Panel\Mouse", "MouseThreshold1", 6), Number(env, @"Control Panel\Mouse", "MouseThreshold2", 10),
                    Number(env, @"Control Panel\Mouse", "MouseSpeed", 1)
                }, 0);
            if (keys.Contains("menus")) SystemParametersInfoW(0x6B, (uint)Number(env, @"Control Panel\Desktop", "MenuShowDelay", 400), null, 0);
            if (keys.Contains("animacoes")) SystemParametersInfoW(0x49, 8, new[] { 8, Number(env, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", 1) }, 0);
            foreach (var area in new[] { "ImmersiveColorSet", "TraySettings" })
                SendMessageTimeoutW(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, area, 2, 1000, IntPtr.Zero);
        }

        // ---------- medição com permissão ----------

        const string Measure = "^medir ([0-9a-f]{32}) ([0-9]{2,3})$";
        public static bool IsMeasure(string order) { return Regex.IsMatch(order, Measure); }

        // Lado com permissão: mede e conta o andamento por um canal aberto pelo programa.
        public static int MeasureFor(string order)
        {
            var m = Regex.Match(order, Measure);
            using (var pipe = new NamedPipeClientStream(".", "Limpeza-" + m.Groups[1].Value, PipeDirection.Out))
            {
                pipe.Connect(10000);
                var writer = new StreamWriter(pipe) { AutoFlush = true };
                Action<FpsResult> tell = r => writer.WriteLine(new JavaScriptSerializer().Serialize(r)); // canal fechado: a medição para
                try { tell(Fps.Run(int.Parse(m.Groups[2].Value), 120, Fps.Foreground, tell)); }
                catch (IOException) { return 1; }
            }
            return 0;
        }

        // Lado do programa.
        public static FpsResult MeasureAsAdmin(int seconds, Func<string, bool> start, Action<FpsResult> report)
        {
            string name = Guid.NewGuid().ToString("N");
            var last = new FpsResult { Stage = "erro", Error = "Sem a permissão, o Windows não deixa medir." };
            using (var pipe = new NamedPipeServerStream("Limpeza-" + name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            {
                var connected = pipe.BeginWaitForConnection(null, null);
                if (!start("medir " + name + " " + seconds) || !connected.AsyncWaitHandle.WaitOne(15000)) return last;
                pipe.EndWaitForConnection(connected);
                var reader = new StreamReader(pipe);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    last = new JavaScriptSerializer().Deserialize<FpsResult>(line);
                    report(last);
                }
            }
            return last.Stage == "pronto" || last.Stage == "erro" ? last : new FpsResult { Stage = "erro", Error = "A medição parou no meio." };
        }
    }
}
