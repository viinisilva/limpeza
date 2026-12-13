using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Limpeza
{
    public static partial class Tests
    {
        // Tudo acontece num pedaço falso do registro, apagado no fim. O Windows de verdade não muda.
        static void WithRegistry(Action<Env> test)
        {
            string root = @"Software\Limpeza-teste\" + Guid.NewGuid().ToString("N");
            var env = BoxEnv();
            env.User = Registry.CurrentUser.CreateSubKey(root + @"\usuario");
            env.Machine = Registry.CurrentUser.CreateSubKey(root + @"\maquina");
            env.Build = 26100;
            string plan = Tweaks.Balanced;
            env.PowerPlans = () => new[] { Tweaks.Balanced, Tweaks.HighPerformance };
            env.PowerPlan = () => plan;
            env.SetPowerPlan = p => { plan = p; return true; };
            env.Elevate = args => Tweaks.Admin(env, args); // no programa real, é aqui que o Windows pede permissão
            try { test(env); }
            finally
            {
                env.User.Dispose();
                env.Machine.Dispose();
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Limpeza-teste", false);
            }
        }

        static object Reg(RegistryKey root, string path, string name)
        {
            using (var k = root.OpenSubKey(path)) return k == null ? null : k.GetValue(name);
        }
        static void SetReg(RegistryKey root, string path, string name, object value)
        {
            using (var k = root.CreateSubKey(path)) k.SetValue(name, value);
        }
        static string StateOf(Env env, string key) { return Tweaks.State(env, Tweaks.All(env).Single(t => t.Key == key)); }

        // Fotografia de todos os valores, para comparar antes e depois.
        static string Dump(RegistryKey k)
        {
            return string.Join("\n", k.GetValueNames().OrderBy(n => n).Select(n => k.Name + "\\" + n + "=" + k.GetValueKind(n) + ":" + k.GetValue(n))
                .Concat(k.GetSubKeyNames().OrderBy(n => n).Select(n => { using (var s = k.OpenSubKey(n)) return Dump(s); })).Where(s => s != ""));
        }

        static void t_ajuste_liga_e_desfaz_exatamente()
        {
            WithRegistry(env =>
            {
                // Um Windows com valores próprios, inclusive diferentes do padrão de fábrica.
                SetReg(env.User, @"System\GameConfigStore", "GameDVR_Enabled", 1);
                SetReg(env.User, @"Control Panel\Mouse", "MouseSpeed", "2");
                SetReg(env.User, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;");
                SetReg(env.Machine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 2);
                SetReg(env.Machine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1);
                string before = Dump(env.User) + Dump(env.Machine), plan = env.PowerPlan();
                var keys = Tweaks.All(env).Select(t => t.Key).ToList();
                True(keys.Count >= 12, "poucos ajustes disponiveis");

                var failed = Tweaks.Apply(env, keys);
                Eq("", string.Join(",", failed), "falharam");
                foreach (var t in Tweaks.All(env)) True(Tweaks.State(env, t) != "desligado", t.Key + " nao ligou");
                Eq("VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;", Reg(env.User, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings"), "outras opcoes do mesmo texto");
                True(env.PowerPlan() != plan, "plano de energia nao mudou");

                Eq("", string.Join(",", Tweaks.Undo(env, keys)), "falharam ao desfazer");
                Eq(before, Dump(env.User) + Dump(env.Machine), "registro depois de desfazer");
                Eq(plan, env.PowerPlan(), "plano de energia depois de desfazer");
            });
        }

        static void t_ajuste_ligar_duas_vezes_nao_perde_o_original()
        {
            WithRegistry(env =>
            {
                SetReg(env.User, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 7);
                Tweaks.Apply(env, new[] { "transparencia" });
                Tweaks.Apply(env, new[] { "transparencia" });
                Tweaks.Undo(env, new[] { "transparencia" });
                Eq(7, Reg(env.User, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency"), "original");
            });
        }

        // Uma atualização desfaz parte do ajuste: ligar de novo não pode trocar o original guardado.
        static void t_ajuste_desfeito_pelo_windows_e_religado()
        {
            WithRegistry(env =>
            {
                const string path = @"Control Panel\Mouse";
                SetReg(env.User, path, "MouseSpeed", "2");
                SetReg(env.User, path, "MouseThreshold1", "5");
                var mouse = Tweaks.All(env).Single(t => t.Key == "mouse");
                Tweaks.Apply(env, new[] { "mouse" });
                True(!Tweaks.Reverted(env, mouse), "acabou de ligar");
                SetReg(env.User, path, "MouseSpeed", "1");
                True(Tweaks.Reverted(env, mouse), "nao notou que voltou");
                Tweaks.Apply(env, new[] { "mouse" });
                Eq("ligado", StateOf(env, "mouse"), "religado");
                Tweaks.Undo(env, new[] { "mouse" });
                Eq("5", Reg(env.User, path, "MouseThreshold1"), "original da parte que nao voltou");
                Eq("1", Reg(env.User, path, "MouseSpeed"), "a parte que voltou");
                True(Reg(env.User, path, "MouseThreshold2") == null, "valor que nao existia");
            });
        }

        static void t_ajuste_que_ja_estava_ligado_nao_e_nosso()
        {
            WithRegistry(env =>
            {
                Eq("ja", StateOf(env, "modojogo"), "Modo de Jogo vem ligado de fabrica");
                Tweaks.Apply(env, new[] { "modojogo" });
                Eq("", Dump(env.User), "escreveu sem precisar");
                Tweaks.Undo(env, new[] { "modojogo" });
                Eq("ja", StateOf(env, "modojogo"), "desfez o que nao fez");
            });
        }

        static void t_ajuste_respeita_mudanca_feita_depois()
        {
            WithRegistry(env =>
            {
                Tweaks.Apply(env, new[] { "prioridade" });
                SetReg(env.Machine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 24); // a pessoa mudou por fora
                Eq("desligado", StateOf(env, "prioridade"), "estado");
                Tweaks.Undo(env, new[] { "prioridade" });
                Eq(24, Reg(env.Machine, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation"), "apagou a escolha da pessoa");
            });
        }

        static void t_ajuste_sem_permissao_nao_deixa_rastro()
        {
            WithRegistry(env =>
            {
                env.Elevate = args => false; // clicou em "Não"
                var failed = Tweaks.Apply(env, new[] { "widgets", "transparencia" });
                Eq("widgets", string.Join(",", failed), "falharam");
                Eq("desligado", StateOf(env, "widgets"), "widgets");
                Eq("ligado", StateOf(env, "transparencia"), "o que nao precisa de permissao");
                Eq("", Dump(env.Machine), "registro da maquina");
                True(!Tweaks.Reverted(env, Tweaks.All(env).Single(t => t.Key == "widgets")), "culpou o Windows pelo que nunca ligou");
                env.Elevate = args => Tweaks.Admin(env, args);
                Tweaks.Apply(env, new[] { "widgets" });
                env.Elevate = args => false;
                Eq("widgets", string.Join(",", Tweaks.Undo(env, new[] { "widgets" })), "desfazer sem permissao");
                Eq("ligado", StateOf(env, "widgets"), "continua podendo desfazer depois");
            });
        }

        static void t_ajuste_recusado_pelo_windows_nao_derruba_os_outros()
        {
            WithRegistry(env =>
            {
                env.User.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize").Dispose();
                string top = env.User.Name.Substring("HKEY_CURRENT_USER\\".Length);
                using (var locked = Registry.CurrentUser.OpenSubKey(top)) // só leitura, como uma pasta trancada
                {
                    var writable = env.User;
                    env.User = locked;
                    Eq("transparencia", string.Join(",", Tweaks.Apply(env, new[] { "transparencia", "widgets" })), "falharam");
                    Eq("ligado", StateOf(env, "widgets"), "o outro ajuste");
                    env.User = writable;
                }
            });
        }

        static void t_ajuste_admin_so_aceita_a_lista_fechada()
        {
            WithRegistry(env =>
            {
                True(!Tweaks.Admin(env, "aplicar ..\\x"), "chave inventada");
                True(!Tweaks.Admin(env, "formatar widgets"), "ordem inventada");
                True(!Tweaks.Admin(env, "aplicar transparencia"), "disse que fez"); // ajuste da pessoa não passa pelo administrador
                Eq("", Dump(env.User) + Dump(env.Machine), "escreveu algo");
                // Arquivo de desfazer adulterado não consegue escrever em outro lugar.
                Tweaks.Apply(env, new[] { "widgets" });
                string file = env.AppDir + @"\dados\ajustes.json";
                File.WriteAllText(file, File.ReadAllText(file).Replace("AllowNewsAndInterests", "Outro"));
                Tweaks.Undo(env, new[] { "widgets" });
                True(Reg(env.Machine, @"SOFTWARE\Policies\Microsoft\Dsh", "Outro") == null, "escreveu fora da lista");
            });
        }

        static void t_ajuste_so_mostra_o_que_serve_neste_pc()
        {
            WithRegistry(env =>
            {
                var keys = Tweaks.All(env).Select(t => t.Key).ToList();
                True(!keys.Contains("hags"), "HAGS sem suporte da placa");
                SetReg(env.Machine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1);
                True(Tweaks.All(env).Any(t => t.Key == "hags"), "HAGS com suporte");
                env.Laptop = true;
                env.Build = 19045;
                keys = Tweaks.All(env).Select(t => t.Key).ToList();
                True(!keys.Contains("energia"), "alto desempenho em notebook");
                True(!keys.Contains("janela") && !keys.Contains("widgets"), "recursos do Windows 11 no 10");
            });
        }

        // O que a telagem confere e o que protege o PC não pode entrar em nenhum ajuste.
        static void t_ajuste_nao_toca_em_seguranca_nem_em_registros()
        {
            WithRegistry(env =>
            {
                SetReg(env.Machine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1);
                foreach (var c in Tweaks.All(env).SelectMany(t => t.Changes))
                    foreach (var no in new[] { "Defender", "DeviceGuard", @"\Services\", "EventLog", "Prefetch", "WindowsUpdate", "SecurityHealth", "bam" })
                        True(c.Path.IndexOf(no, StringComparison.OrdinalIgnoreCase) < 0, c.Path + " mexe em " + no);
            });
        }

        // ---------- programas que abrem com o Windows ----------

        static void t_inicio_desliga_e_religa()
        {
            WithRegistry(env =>
            {
                const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", ok = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
                SetReg(env.User, run, "Spotify", @"""C:\x\Spotify.exe"" --minimized");
                SetReg(env.User, run, "Discord", @"C:\x\Update.exe");
                SetReg(env.User, ok, "Discord", new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 });
                SetReg(env.Machine, run, "Antivirus", @"C:\x\a.exe");
                var items = Startup.List(env);
                Eq("Antivirus:True:False|Discord:False:True|Spotify:True:True", string.Join("|", items.OrderBy(i => i.Name).Select(i => i.Name + ":" + i.On + ":" + i.Mine)), "lista");

                True(Startup.Set(env, items.Single(i => i.Name == "Spotify").Id, false), "desligar");
                True(Startup.Set(env, items.Single(i => i.Name == "Discord").Id, true), "ligar");
                Eq("Discord:True|Spotify:False", string.Join("|", Startup.List(env).Where(i => i.Mine).OrderBy(i => i.Name).Select(i => i.Name + ":" + i.On)), "depois");
                Eq(12, ((byte[])Reg(env.User, ok, "Spotify")).Length, "formato do Windows");
                True(Reg(env.User, run, "Spotify") != null, "apagou a entrada do programa");
                True(!Startup.Set(env, items.Single(i => i.Name == "Antivirus").Id, false), "mexeu em item da maquina");
                True(!Startup.Set(env, "Run:NaoExiste", false), "criou item inventado");
            });
        }

        // ---------- diagnóstico ----------

        static Check CheckOf(PcInfo pc, string key) { return Pc.Checks(pc).SingleOrDefault(c => c.Key == key); }

        static PcInfo GoodPc()
        {
            return new PcInfo
            {
                Cpu = "AMD Ryzen 7", Gpu = "Radeon RX 7600", MemoryType = 26, MemoryBytes = 16L << 30,
                Sticks = { new Stick { Speed = 3200, Running = 3200, Part = "KF432C16BB/8" }, new Stick { Speed = 3200, Running = 3200, Part = "KF432C16BB/8" } },
                Hz = 144, MaxHz = 144, DriverDate = DateTime.Today.AddMonths(-2), SystemSsd = true
            };
        }

        static void t_pc_bom_nao_inventa_problema()
        {
            Eq("", string.Join(",", Pc.Checks(GoodPc()).Where(c => c.Level == "atencao").Select(c => c.Key)), "avisos");
        }

        static void t_pc_memoria_abaixo_do_vendido()
        {
            var pc = GoodPc();
            foreach (var s in pc.Sticks) { s.Speed = s.Running = 2666; s.Part = "RM-D4-8G-3200Z"; }
            pc.Gpu = "AMD Radeon(TM) Graphics";
            pc.Integrated = true;
            var c = CheckOf(pc, "memoria");
            Eq("atencao", c.Level, "nivel");
            True(c.Title.Contains("2666") && c.Title.Contains("3200"), "titulo: " + c.Title);
            True(c.Text.Contains("integrada"), "nao explicou a placa integrada");

            foreach (var s in pc.Sticks) s.Part = "CMK16GX4M2B3000C15"; // Corsair: velocidade antes do C15
            True(CheckOf(pc, "memoria").Title.Contains("3000"), "Corsair");
            foreach (var s in pc.Sticks) s.Part = "ABC-9999-XYZ"; // código que não é velocidade
            Eq("ok", CheckOf(pc, "memoria").Level, "inventou velocidade");
            foreach (var s in pc.Sticks) { s.Part = ""; s.Speed = 3600; } // o próprio pente informa
            True(CheckOf(pc, "memoria").Title.Contains("3600"), "velocidade informada pelo pente");
        }

        static void t_pc_um_pente_so_monitor_lento_e_driver_velho()
        {
            var pc = GoodPc();
            pc.Sticks.RemoveAt(1);
            pc.Hz = 60;
            pc.DriverDate = DateTime.Today.AddYears(-2);
            pc.MemoryIntegrity = true;
            Eq("atencao", CheckOf(pc, "canal").Level, "um pente");
            Eq("atencao", CheckOf(pc, "monitor").Level, "monitor");
            True(CheckOf(pc, "monitor").Title.Contains("144"), "titulo do monitor");
            Eq("atencao", CheckOf(pc, "driver").Level, "driver");
            Eq("info", CheckOf(pc, "isolamento").Level, "isolamento é informação, não defeito");
        }

        // ---------- medição ----------

        static void t_fps_media_e_piores_quedas()
        {
            var times = new List<long> { 0 };
            for (int i = 1; i <= 1000; i++) times.Add(times.Last() + (i % 100 == 0 ? 500000 : 100000)); // 10 ms, com engasgos de 50 ms
            var r = new FpsResult();
            Fps.Stats(times, r);
            Eq(1000, r.Frames, "quadros");
            Eq(96.2, r.Average, "media");
            Eq(20.0, r.Low1, "1% piores");
            Fps.Stats(new List<long>(), r = new FpsResult());
            Eq(0.0, r.Average, "sem quadros");
        }

        static void t_fps_guarda_a_medicao_e_da_para_parar()
        {
            WithRegistry(env =>
            {
                var app = new App(env);
                var none = new Dictionary<string, string>();
                Func<string, Dictionary<string, object>> get = what => (Dictionary<string, object>)Json(app.Handle("GET", "/api/fps", none, null))[what];
                env.MeasureFps = (admin, report) => new FpsResult { Stage = "pronto", Game = "jogo", Average = 90, Low1 = 50 };
                Tweaks.Apply(env, new[] { "captura" });
                app.Handle("POST", "/api/fps", none, null);
                Soon(() => !app.Busy);
                var list = (ArrayList)Json(app.Handle("GET", "/api/fps", none, null))["measures"];
                Eq(1, list.Count, "medicoes guardadas");
                Eq(1, ((Dictionary<string, object>)list[0])["Tweaks"], "ajustes ligados na hora");

                env.MeasureFps = (admin, report) => { while (true) { report(new FpsResult()); System.Threading.Thread.Sleep(10); } };
                app.Handle("POST", "/api/fps", none, null);
                True(app.Busy, "o programa fecharia no meio da medicao");
                True(Json(app.Handle("POST", "/api/fps", none, null)).ContainsKey("error"), "duas medicoes juntas");
                app.Handle("POST", "/api/fps-stop", none, null);
                Soon(() => !app.Busy);
                True(get("fps") == null, "medicao parada virou resultado");
            });
        }

        static void Soon(Func<bool> done)
        {
            for (int i = 0; i < 300 && !done(); i++) System.Threading.Thread.Sleep(10);
            True(done(), "demorou demais");
        }

        // Um "jogo" que entrega 100 quadros por segundo, sem depender da permissão do Windows.
        static FpsResult WatchFakeGame(Func<int> foreground)
        {
            var listener = new Fps.Listener();
            var times = new List<long>();
            lock (listener.Frames) listener.Frames[Tuple.Create(Process.GetCurrentProcess().Id, 1L)] = times;
            long next = DateTime.UtcNow.ToFileTimeUtc();
            using (new System.Threading.Timer(_ =>
            {
                lock (listener.Frames) for (long now = DateTime.UtcNow.ToFileTimeUtc(); next <= now; next += 100000) times.Add(next);
            }, null, 0, 50))
                return Fps.Watch(new FpsResult { Seconds = 2 }, listener, foreground, 5, null);
        }

        static void t_fps_mede_o_jogo_que_esta_na_frente()
        {
            int me = Process.GetCurrentProcess().Id;
            var r = WatchFakeGame(() => me);
            Eq("pronto", r.Stage, "etapa: " + r.Error);
            Eq(100.0, r.Average, "media");
            Eq("Tests", r.Game, "nome do jogo");

            var clock = Stopwatch.StartNew();
            r = WatchFakeGame(() => clock.Elapsed.TotalSeconds < 1.5 ? me : 0); // trocou de janela no meio
            Eq("erro", r.Stage, "mediu com a pessoa fora do jogo");
        }

        static void t_fps_para_enquanto_espera_o_jogo()
        {
            int calls = 0;
            try
            {
                Fps.Watch(new FpsResult { Seconds = 2 }, new Fps.Listener(), () => 0, 3, x => { if (++calls > 2) throw new OperationCanceledException(); });
                throw new Exception("nao parou");
            }
            catch (OperationCanceledException) { }
        }

        static void t_fps_parar_avisa_o_lado_com_permissao()
        {
            bool told = false;
            try
            {
                Tuning.MeasureAsAdmin(10, order =>
                {
                    new System.Threading.Thread(() =>
                    {
                        using (var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "Limpeza-" + order.Split(' ')[1], System.IO.Pipes.PipeDirection.Out))
                        {
                            pipe.Connect(5000);
                            var w = new StreamWriter(pipe) { AutoFlush = true };
                            try { for (int i = 0; i < 300; i++) { w.WriteLine("{\"Stage\":\"esperando\"}"); System.Threading.Thread.Sleep(10); } }
                            catch (IOException) { told = true; }
                        }
                    }).Start();
                    return true;
                }, x => { throw new OperationCanceledException(); });
            }
            catch (OperationCanceledException) { }
            Soon(() => told);
        }

        static void t_fps_com_permissao_passa_pelo_canal()
        {
            // O "administrador" aqui é outra linha deste teste, que manda o mesmo texto que o programa mandaria.
            var seen = new List<string>();
            var r = Tuning.MeasureAsAdmin(10, order =>
            {
                True(Tuning.IsMeasure(order), "ordem invalida: " + order);
                new System.Threading.Thread(() =>
                {
                    using (var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "Limpeza-" + order.Split(' ')[1], System.IO.Pipes.PipeDirection.Out))
                    {
                        pipe.Connect(5000);
                        var w = new StreamWriter(pipe) { AutoFlush = true };
                        w.WriteLine("{\"Stage\":\"medindo\",\"Left\":5}");
                        w.WriteLine("{\"Stage\":\"pronto\",\"Average\":77.5}");
                    }
                }).Start();
                return true;
            }, x => seen.Add(x.Stage));
            Eq("medindo,pronto", string.Join(",", seen), "andamento");
            Eq(77.5, r.Average, "media");
            Eq("erro", Tuning.MeasureAsAdmin(10, order => false, x => { }).Stage, "permissao negada");
            True(!Tuning.IsMeasure("medir ../x 10"), "nome de canal inventado");
        }

        // ---------- pedidos da tela ----------

        static void t_api_otimizar_de_ponta_a_ponta()
        {
            WithRegistry(env =>
            {
                var app = new App(env);
                var none = new Dictionary<string, string>();
                Func<string, Dictionary<string, object>> tweak = key => ((ArrayList)Json(app.Handle("GET", "/api/optimize", none, null))["tweaks"])
                    .Cast<Dictionary<string, object>>().Single(t => (string)t["key"] == key);
                Eq("desligado", tweak("captura")["state"], "antes");
                var r = Json(app.Handle("POST", "/api/optimize", none, new Dictionary<string, object> { { "on", new object[] { "captura", "inventado" } } }));
                Eq(1, r["done"], "feitos");
                Eq("ligado", tweak("captura")["state"], "depois");
                Json(app.Handle("POST", "/api/optimize", none, new Dictionary<string, object> { { "off", new object[] { "captura" } } }));
                Eq("desligado", tweak("captura")["state"], "desfeito");
                Eq("", Dump(env.User), "sobrou algo no registro");
                True(Json(app.Handle("POST", "/api/open", none, new Dictionary<string, object> { { "what", "calc.exe" } })).ContainsKey("error"), "abriu algo fora da lista");
            });
        }
    }
}
