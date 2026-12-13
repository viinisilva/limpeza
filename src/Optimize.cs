using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace Limpeza
{
    // Pedidos da tela Otimizar. Não depende da varredura do disco.
    public class Optimizer
    {
        static readonly Dictionary<string, string> Places = new Dictionary<string, string>
        {
            { "tela", "ms-settings:display-advanced" },
            { "inicio", "ms-settings:startupapps" },
            { "isolamento", "windowsdefender://coreisolation" },
            { "amd", "https://www.amd.com/en/support" },
            { "nvidia", "https://www.nvidia.com/drivers" },
            { "intel", "https://www.intel.com/content/www/us/en/support/detect.html" }
        };

        readonly Env env;
        readonly object changing = new object(), pcGate = new object(), fileGate = new object();
        PcInfo pc;
        FpsResult fps;
        volatile bool busy, cancel;

        public Optimizer(Env env) { this.env = env; }

        bool Measuring { get { var f = fps; return f != null && (f.Stage == "esperando" || f.Stage == "medindo"); } }
        public bool Busy { get { return busy || Measuring; } }

        public object Handle(string route, Dictionary<string, object> body)
        {
            switch (route)
            {
                case "GET /api/optimize": return Overview();
                case "GET /api/pc": return Diagnosis();
                case "GET /api/fps": return new { fps, measures = Measures() };
                case "POST /api/optimize": return Change(() => Switch(Keys(body, "on"), Keys(body, "off")));
                case "POST /api/startup":
                    return Change(() => Startup.Set(env, Keys(body, "id").FirstOrDefault(), Keys(body, "on").FirstOrDefault() == "True")
                        ? (object)new { ok = true } : new { error = "Não deu para mudar este programa." });
                case "POST /api/fps": return Measure(Keys(body, "admin").FirstOrDefault() == "True");
                case "POST /api/fps-stop": cancel = true; return new { ok = true };
                case "POST /api/open":
                    string place;
                    if (!Places.TryGetValue(Keys(body, "what").FirstOrDefault() ?? "", out place)) return new { error = "Destino desconhecido." };
                    Process.Start(new ProcessStartInfo(place) { UseShellExecute = true });
                    return new { ok = true };
            }
            return null;
        }

        // Aceita um valor só ou uma lista.
        static List<string> Keys(Dictionary<string, object> body, string name)
        {
            object value;
            if (body == null || !body.TryGetValue(name, out value) || value == null) return new List<string>();
            var many = value as System.Collections.IEnumerable;
            return value is string || many == null ? new List<string> { Convert.ToString(value) } : many.Cast<object>().Select(Convert.ToString).ToList();
        }

        object Change(Func<object> action)
        {
            if (!Monitor.TryEnter(changing)) return new { error = "Já há um ajuste em andamento." };
            busy = true;
            try { return action(); }
            finally { busy = false; Monitor.Exit(changing); }
        }

        object Switch(List<string> on, List<string> off)
        {
            var known = Tweaks.All(env);
            on = on.Where(k => known.Any(t => t.Key == k)).ToList();
            off = off.Where(k => known.Any(t => t.Key == k)).ToList();
            var failed = Tweaks.Undo(env, off).Concat(Tweaks.Apply(env, on)).ToList();
            var worked = known.Where(t => (on.Contains(t.Key) || off.Contains(t.Key)) && !failed.Contains(t.Key)).ToList();
            return new { done = worked.Count, failed, restart = worked.Any(t => t.Restart) };
        }

        object Overview()
        {
            return new
            {
                tweaks = Tweaks.All(env).Select(t => new
                {
                    key = t.Key, group = t.Group, title = t.Title, note = t.Note, gain = t.Gain, recommended = t.Recommended,
                    admin = t.Admin, restart = t.Restart, state = Tweaks.State(env, t), reverted = Tweaks.Reverted(env, t)
                }).ToList(),
                startup = Startup.List(env).Select(i => new { id = i.Id, name = i.Title, on = i.On, mine = i.Mine, memory = i.Memory }).ToList(),
                measures = Measures(), fps
            };
        }

        object Diagnosis()
        {
            lock (pcGate)
            {
                // Monitor e driver podem ter mudado desde a última vez que a tela abriu.
                pc = env.ReadPc();
                return new
                {
                    cpu = pc.Cpu, gpu = pc.Gpu, integrated = pc.Integrated, memory = pc.MemoryBytes, hz = pc.Hz,
                    checks = Pc.Checks(pc).Select(c => new { key = c.Key, level = c.Level, title = c.Title, text = c.Text, open = c.Open }).ToList()
                };
            }
        }

        // ---------- FPS ----------

        string MeasuresFile { get { return env.AppDir + @"\dados\medicoes.json"; } }

        List<FpsResult> Measures()
        {
            lock (fileGate)
                try { return new JavaScriptSerializer().Deserialize<List<FpsResult>>(File.ReadAllText(MeasuresFile)) ?? new List<FpsResult>(); }
                catch (IOException) { return new List<FpsResult>(); }
                catch (ArgumentException) { return new List<FpsResult>(); }
                catch (InvalidOperationException) { return new List<FpsResult>(); }
        }

        object Measure(bool admin)
        {
            lock (fileGate)
            {
                if (Measuring) return new { error = "Já há uma medição em andamento." };
                fps = new FpsResult();
                cancel = false;
            }
            // Quantos ajustes estavam ligados: é o que separa "antes" de "depois".
            int on = Tweaks.All(env).Count(t => Tweaks.State(env, t) == "ligado");
            new Thread(() =>
            {
                FpsResult r;
                try
                {
                    r = env.MeasureFps(admin, now =>
                    {
                        if (cancel) throw new OperationCanceledException();
                        fps = now;
                    });
                }
                catch (OperationCanceledException) { fps = null; return; }
                catch (Exception e) { r = new FpsResult { Stage = "erro", Error = e.Message }; }
                if (r.Stage == "pronto")
                {
                    r.Tweaks = on;
                    r.When = DateTime.Now.ToString("s", CultureInfo.InvariantCulture);
                    Keep(r);
                }
                fps = r;
            }) { IsBackground = true }.Start();
            return new { ok = true };
        }

        void Keep(FpsResult r)
        {
            var list = Measures();
            list.Add(r);
            lock (fileGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MeasuresFile));
                File.WriteAllText(MeasuresFile, new JavaScriptSerializer().Serialize(list.Skip(Math.Max(0, list.Count - 100))));
            }
        }
    }
}
