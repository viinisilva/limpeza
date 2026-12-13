using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Limpeza
{
    // Um valor do registro (ou o plano de energia) e como ele fica com o ajuste ligado.
    public class Change
    {
        public bool Machine, Default; // Default: sem valor gravado, o Windows já se comporta como ligado
        public string Path, Name, Option; // Option: uma opção dentro de um texto "a=1;b=0;"
        public object On;
        public string Id { get { return (Machine ? "PC\\" : "") + Path + "\\" + Name + (Option == null ? "" : "\\" + Option); } }
        public bool Power { get { return Name == null; } }
    }

    public class Tweak
    {
        public string Key, Group, Title, Note, Gain;
        public bool Recommended, Restart;
        public List<Change> Changes = new List<Change>();
        public bool Admin { get { return Changes.Any(c => c.Machine); } }
        public Tweak User(string path, string name, object on, bool byDefault = false)
        {
            Changes.Add(new Change { Path = path, Name = name, On = on, Default = byDefault });
            return this;
        }
        public Tweak Pc(string path, string name, object on)
        {
            Changes.Add(new Change { Path = path, Name = name, On = on, Machine = true });
            return this;
        }
    }

    // Ajustes de desempenho. A lista é fechada, e o valor de antes fica guardado para poder desfazer.
    public static class Tweaks
    {
        public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

        const string Games = "jogos", Light = "windows";
        const string Current = @"Software\Microsoft\Windows\CurrentVersion\";
        const string Graphics = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

        static Tweak New(string key, string group, bool recommended, string title, string note, string gain)
        {
            return new Tweak { Key = key, Group = group, Recommended = recommended, Title = title, Note = note, Gain = gain };
        }

        // Só entra o que funciona neste PC.
        public static List<Tweak> All(Env env)
        {
            bool win11 = env.Build >= 22000;
            var list = new List<Tweak>();

            list.Add(New("modojogo", Games, true, "Modo de Jogo ligado",
                "O Windows segura atualizações e tarefas enquanto você joga.", "Medido: até 4% a mais nas quedas de FPS.")
                .User(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, true)
                .User(@"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, true));
            list.Add(New("captura", Games, true, "Gravação de jogos do Windows desligada",
                "Deixa de gravar com Win + Alt + R. A Game Bar continua, e OBS, Discord e o gravador da placa de vídeo não mudam.", "Ajuda mais em PC fraco.")
                .User(@"System\GameConfigStore", "GameDVR_Enabled", 0)
                .User(Current + "GameDVR", "AppCaptureEnabled", 0)
                .User(Current + "GameDVR", "HistoricalCaptureEnabled", 0, true));
            if (win11)
            {
                var t = New("janela", Games, true, "Menos atraso em jogos em janela",
                    "Vale para jogos em DirectX 10 e 11, em janela ou sem borda.", "A Microsoft confirma menos atraso. O FPS não muda.");
                t.Changes.Add(new Change { Path = @"Software\Microsoft\DirectX\UserGpuPreferences", Name = "DirectXUserGlobalSettings", Option = "SwapEffectUpgradeEnable", On = "1" });
                list.Add(t);
            }
            if (!env.Laptop && env.PowerPlans().Contains(HighPerformance))
            {
                var t = New("energia", Games, true, "Plano de energia em alto desempenho",
                    "O processador deixa de reduzir a velocidade nos momentos calmos. Gasta um pouco mais de luz.", "Medido: diferença pequena ou nenhuma.");
                t.Changes.Add(new Change { Path = "energia", On = HighPerformance });
                list.Add(t);
            }
            list.Add(New("mouse", Games, false, "Aceleração do mouse desligada",
                "A mira anda sempre a mesma distância. Você vai estranhar o mouse nos primeiros dias.", "Não muda o FPS. Muitos jogos já ignoram a aceleração.")
                .User(@"Control Panel\Mouse", "MouseSpeed", "0")
                .User(@"Control Panel\Mouse", "MouseThreshold1", "0")
                .User(@"Control Panel\Mouse", "MouseThreshold2", "0"));
            list.Add(New("prioridade", Games, false, "Mais processador para o jogo na tela",
                "Dá fatias maiores de processador ao programa que está na frente.", "Resultado misto: até 7,7% nas quedas em um teste e nada em outros.")
                .Pc(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 36));
            using (var k = env.Machine.OpenSubKey(Graphics))
                if (k != null && k.GetValue("HwSchMode") != null) // só existe quando a placa de vídeo aceita
                {
                    var t = New("hags", Games, false, "Agendamento pela placa de vídeo",
                        "Necessário para gerar quadros com DLSS 3. Sem isso, pode até piorar em alguns PCs.", "Medido: de 2,8% a menos até nenhuma diferença.")
                        .Pc(Graphics, "HwSchMode", 2);
                    t.Restart = true;
                    list.Add(t);
                }

            list.Add(New("transparencia", Light, true, "Transparência desligada",
                "Menus e barra de tarefas ficam com cor sólida.", "Medido junto com as animações: até 2% nas quedas de FPS.")
                .User(Current + @"Themes\Personalize", "EnableTransparency", 0));
            list.Add(New("sugestoes", Light, true, "Propagandas e aplicativos sugeridos desligados",
                "O Windows para de instalar aplicativos sozinho e de mostrar sugestões no menu Iniciar.", "Menos coisa instalada sem você pedir.")
                .User(Current + "ContentDeliveryManager", "SilentInstalledAppsEnabled", 0)
                .User(Current + "ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0)
                .User(Current + "ContentDeliveryManager", "SoftLandingEnabled", 0)
                .User(Current + "ContentDeliveryManager", "SubscribedContent-338388Enabled", 0)
                .User(Current + "ContentDeliveryManager", "SubscribedContent-338389Enabled", 0));
            list.Add(New("animacoes", Light, false, "Animações das janelas desligadas",
                "Janelas abrem e fecham na hora, sem o efeito de deslizar.", "O PC parece mais rápido. O ganho em jogos é mínimo.")
                .User(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0")
                .User(Current + @"Explorer\Advanced", "TaskbarAnimations", 0));
            list.Add(New("menus", Light, false, "Menus abrem mais rápido",
                "A espera para abrir um submenu cai de 0,4 para 0,1 segundo.", "Só conforto. Não muda os jogos.")
                .User(@"Control Panel\Desktop", "MenuShowDelay", "100"));
            if (win11)
                list.Add(New("widgets", Light, false, "Widgets desligados",
                    "Tira o painel de notícias e clima da barra de tarefas.", "Libera a memória que o painel usa.")
                    .Pc(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0));
            list.Add(New("edge", Light, false, "Edge fechado de verdade",
                "Ele deixa de abrir com o Windows e de ficar ativo depois de fechado. O Edge vai avisar que é gerenciado.", "Libera memória se você usa outro navegador.")
                .Pc(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0)
                .Pc(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0));
            list.Add(New("entrega", Light, false, "Não enviar atualizações para outros PCs",
                "O Windows para de usar a sua internet para mandar atualizações a outros computadores.", "Pode evitar picos de ping. Suas atualizações continuam.")
                .Pc(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0));
            return list;
        }

        // ---------- leitura ----------

        static string[] Options(string text) { return (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries); }

        static object Read(Env env, Change c)
        {
            if (c.Power) return env.PowerPlan();
            using (var k = (c.Machine ? env.Machine : env.User).OpenSubKey(c.Path))
            {
                var value = k == null ? null : k.GetValue(c.Name);
                if (c.Option == null) return value;
                var part = Options(value as string).FirstOrDefault(o => o.StartsWith(c.Option + "="));
                return part == null ? null : part.Substring(c.Option.Length + 1);
            }
        }

        // Se o Windows recusar, o valor fica como estava e quem chamou percebe ao ler de novo.
        static void Write(Env env, Change c, object value)
        {
            try { Put(env, c, value); }
            catch (UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
            catch (IOException) { }
        }

        static void Put(Env env, Change c, object value)
        {
            if (c.Power)
            {
                var plan = value as string;
                if (plan != null && env.PowerPlans().Contains(plan)) env.SetPowerPlan(plan);
                return;
            }
            // O valor guardado só volta se for do mesmo tipo que o Windows usa ali.
            if (value != null && value.GetType() != c.On.GetType()) return;
            using (var k = (c.Machine ? env.Machine : env.User).CreateSubKey(c.Path))
            {
                if (c.Option != null)
                {
                    var parts = Options(k.GetValue(c.Name) as string).ToList();
                    int at = parts.FindIndex(o => o.StartsWith(c.Option + "="));
                    if (at >= 0) parts.RemoveAt(at);
                    if (value != null) parts.Insert(at >= 0 ? at : parts.Count, c.Option + "=" + value);
                    value = parts.Count == 0 ? null : string.Concat(parts.Select(p => p + ";"));
                }
                if (value == null) k.DeleteValue(c.Name, false);
                else k.SetValue(c.Name, value);
            }
        }

        static bool IsOn(Change c, object now)
        {
            if (c.Power && Ultimate.Equals(now)) return true;
            return now == null ? c.Default : now.Equals(c.On);
        }

        // "ligado" por nós, "ja" estava assim, ou "desligado".
        public static string State(Env env, Tweak t) { return State(env, t, Load(env)); }
        static string State(Env env, Tweak t, Dictionary<string, Dictionary<string, object>> saved)
        {
            if (t.Changes.Any(c => !IsOn(c, Read(env, c)))) return "desligado";
            return saved.ContainsKey(t.Key) ? "ligado" : "ja";
        }

        // Nós ligamos e alguém (em geral uma atualização do Windows) voltou atrás.
        public static bool Reverted(Env env, Tweak t) { return Load(env).ContainsKey(t.Key) && State(env, t) == "desligado"; }

        // ---------- o que estava antes ----------

        static string FileOf(Env env) { return env.AppDir + @"\dados\ajustes.json"; }

        static Dictionary<string, Dictionary<string, object>> Load(Env env)
        {
            try
            {
                return new JavaScriptSerializer().Deserialize<Dictionary<string, Dictionary<string, object>>>(File.ReadAllText(FileOf(env)))
                    ?? new Dictionary<string, Dictionary<string, object>>();
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new Dictionary<string, Dictionary<string, object>>();
        }

        static void Save(Env env, Dictionary<string, Dictionary<string, object>> saved)
        {
            string file = FileOf(env);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file + ".novo", new JavaScriptSerializer().Serialize(saved));
            if (File.Exists(file)) File.Replace(file + ".novo", file, null);
            else File.Move(file + ".novo", file);
        }

        // ---------- ligar e desfazer ----------

        static List<Tweak> Pick(Env env, IEnumerable<string> keys) { return All(env).Where(t => keys.Contains(t.Key)).ToList(); }

        // Devolve os que não deram certo.
        public static List<string> Apply(Env env, IEnumerable<string> keys)
        {
            var before = Load(env);
            var saved = Load(env);
            var todo = Pick(env, keys).Where(t => State(env, t, saved) == "desligado").ToList();
            foreach (var t in todo)
            {
                Dictionary<string, object> old;
                saved.TryGetValue(t.Key, out old);
                var originals = new Dictionary<string, object>();
                foreach (var c in t.Changes)
                {
                    var now = Read(env, c);
                    if (!IsOn(c, now)) originals[c.Id] = now;
                    else if (old != null && old.ContainsKey(c.Id)) originals[c.Id] = old[c.Id];
                }
                saved[t.Key] = originals;
            }
            if (todo.Count == 0) return new List<string>();
            Save(env, saved); // antes de mexer: se algo cair no meio, dá para desfazer

            foreach (var t in todo.Where(t => !t.Admin)) TurnOn(env, t);
            var admin = todo.Where(t => t.Admin).Select(t => t.Key).ToList();
            if (admin.Count > 0) env.Elevate("aplicar " + string.Join(",", admin));
            env.Refresh(todo.Select(t => t.Key).ToList());

            var failed = todo.Where(t => State(env, t, saved) == "desligado").ToList();
            foreach (var t in failed)
                if (t.Changes.All(c => !saved[t.Key].ContainsKey(c.Id) || Equals(Read(env, c), saved[t.Key][c.Id]))) // nada mudou
                {
                    if (before.ContainsKey(t.Key)) saved[t.Key] = before[t.Key];
                    else saved.Remove(t.Key);
                }
            Save(env, saved);
            return failed.Select(t => t.Key).ToList();
        }

        public static List<string> Undo(Env env, IEnumerable<string> keys)
        {
            var saved = Load(env);
            var todo = Pick(env, keys).Where(t => saved.ContainsKey(t.Key)).ToList();
            foreach (var t in todo.Where(t => !t.Admin)) TurnOff(env, t, saved[t.Key]);
            // Sem nada nosso para devolver, não há por que pedir permissão.
            var admin = todo.Where(t => t.Admin && Ours(env, t, saved[t.Key]).Any()).Select(t => t.Key).ToList();
            if (admin.Count > 0) env.Elevate("desfazer " + string.Join(",", admin));
            env.Refresh(todo.Select(t => t.Key).ToList());

            var failed = todo.Where(t => Ours(env, t, saved[t.Key]).Any()).Select(t => t.Key).ToList();
            foreach (var t in todo.Where(t => !failed.Contains(t.Key))) saved.Remove(t.Key);
            Save(env, saved);
            return failed;
        }

        static void TurnOn(Env env, Tweak t)
        {
            foreach (var c in t.Changes) if (!IsOn(c, Read(env, c))) Write(env, c, c.On);
        }

        // O que nós mudamos e continua como deixamos. O que foi alterado depois é escolha da pessoa.
        static IEnumerable<Change> Ours(Env env, Tweak t, Dictionary<string, object> originals)
        {
            return t.Changes.Where(c => originals.ContainsKey(c.Id) && c.On.Equals(Read(env, c)) && !c.On.Equals(originals[c.Id]));
        }
        static void TurnOff(Env env, Tweak t, Dictionary<string, object> originals)
        {
            foreach (var c in Ours(env, t, originals).ToList()) Write(env, c, originals[c.Id]);
        }

        // Roda com permissão de administrador. Só aceita ajustes da lista que são do computador todo.
        public static bool Admin(Env env, string order)
        {
            var m = Regex.Match(order ?? "", "^(aplicar|desfazer) ([a-z,]+)$");
            if (!m.Success) return false;
            var keys = m.Groups[2].Value.Split(',');
            var chosen = Pick(env, keys).Where(t => t.Admin).ToList();
            if (chosen.Count != keys.Length) return false;
            var saved = Load(env);
            foreach (var t in chosen)
                if (m.Groups[1].Value == "aplicar") TurnOn(env, t);
                else if (saved.ContainsKey(t.Key)) TurnOff(env, t, saved[t.Key]);
            return true;
        }
    }
}
