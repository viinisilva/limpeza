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
    class Item
    {
        public int Id;
        public string Path, Uninstall;
        public bool IsDir;
        public long Size;
        public DateTime Modified; // só para arquivos
    }

    public class LogEntry
    {
        public string When, What;
        public long Freed;
        public int Count;
    }

    // Guarda a última varredura e responde os pedidos da tela.
    public class App
    {
        const long BigFile = 100L * 1024 * 1024;
        readonly Env env;
        readonly object gate = new object();

        ScanResult scan;
        List<JunkCategory> junk = new List<JunkCategory>();
        List<Game> games = new List<Game>();
        List<Project> projects = new List<Project>();
        public long ProjectMin = 10L * 1024 * 1024;
        List<object> changes = new List<object>();
        List<List<FileItem>> duplicates = new List<List<FileItem>>();
        readonly Dictionary<int, Item> items = new Dictionary<int, Item>();
        readonly Dictionary<string, int> itemIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        string previousScan;
        long previousUsed;

        volatile bool scanning, searching, searched, working;
        long cleanDone, cleanTotal;
        long progressFiles, progressBytes;
        string progressPath = "", searchPath = "", error;

        readonly Optimizer optimizer;

        public App(Env env) { this.env = env; optimizer = new Optimizer(env); }

        public bool Busy { get { return working || optimizer.Busy; } }

        string DataFile(string name) { return env.AppDir + @"\dados\" + name; }
        static string Now { get { return DateTime.Now.ToString("s", CultureInfo.InvariantCulture); } }

        // ---------- varredura ----------

        public void StartScan()
        {
            lock (gate)
            {
                if (scanning || working) return;
                scanning = true;
                error = null;
            }
            new Thread(() =>
            {
                try { ScanNow(); }
                catch (Exception e) { error = e.Message; }
                finally { scanning = false; }
                if (error == null) StartDuplicates(); // só leitura, para a aba já abrir pronta
            }) { IsBackground = true }.Start();
        }

        public void ScanNow()
        {
            progressFiles = progressBytes = 0;
            var result = Scanner.Scan(env.SystemRoot, BigFile, (f, b, p) =>
            {
                progressFiles = f; progressBytes = b; progressPath = p;
            });

            progressPath = "Separando o lixo";
            var categories = Rules.Junk(env);
            foreach (var c in categories) Cleaner.Collect(env, c, DateTime.UtcNow);

            progressPath = "Procurando jogos e programas";
            var found = FindGames(result);

            progressPath = "Procurando projetos parados";
            var stopped = Projects.Find(env, result, ProjectMin, DateTime.UtcNow);

            lock (gate)
            {
                scan = result;
                junk = categories;
                games = found;
                projects = stopped;
                duplicates = new List<List<FileItem>>();
                searched = false;
                items.Clear();
                itemIds.Clear();
                Remember();
            }
        }

        List<Game> FindGames(ScanResult result)
        {
            var list = Programs.SteamGames(env);
            string riot = env.SystemRoot.TrimEnd('\\') + @"\Riot Games";
            var riotNode = Find(result, riot);
            if (riotNode != null)
                foreach (var n in riotNode.Children.Where(c => c.Name != "Riot Client"))
                    list.Add(new Game { Name = n.Name, Where = n.Path, Size = n.Size, Kind = "Riot", Uninstall = Programs.WindowsApps });

            foreach (var p in Programs.Installed())
            {
                if (list.Any(g => g.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) ||
                                  Rules.Same(g.Where, p.Where))) continue;
                if (p.Name.StartsWith("Riot ", StringComparison.OrdinalIgnoreCase)) continue;
                var node = p.Where != null && Programs.OwnFolder(env, p.Where) ? Find(result, p.Where) : null;
                // Uma pasta de instalação que é a raiz de outras coisas inflaria o número.
                if (node != null && node.Size > 0) p.Size = node.Size;
                else p.Where = null;
                list.Add(p);
            }
            return list.Where(g => g.Size >= 200L * 1024 * 1024).OrderByDescending(g => g.Size).ToList();
        }

        static Node Find(ScanResult result, string path)
        {
            var node = result.Root;
            if (Rules.Same(path, node.Path)) return node;
            if (!Rules.Inside(path, node.Path)) return null;
            foreach (var part in path.TrimEnd('\\').Substring(node.Path.Length + 1).Split('\\'))
            {
                node = node.Children.FirstOrDefault(c => c.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
                if (node == null) return null;
            }
            return node;
        }

        // Pastas que são só "caixas": o que interessa é o que está dentro delas.
        bool Container(Node n)
        {
            string profile = env.Profile.TrimEnd('\\');
            int cut = profile.LastIndexOf('\\');
            var boxes = new[]
            {
                cut > 0 ? profile.Substring(0, cut) : null, profile, profile + @"\AppData", env.LocalApp,
                profile + @"\AppData\Roaming", env.ProgramFiles, env.ProgramFilesX86, env.ProgramData,
                env.ProgramFilesX86 + @"\Steam", env.ProgramFilesX86 + @"\Steam\steamapps",
                env.ProgramFilesX86 + @"\Steam\steamapps\common", env.SystemRoot.TrimEnd('\\') + @"\Riot Games",
                env.LocalApp + @"\Packages"
            };
            return boxes.Any(b => Rules.Same(b, n.Path));
        }

        List<Node> Villains()
        {
            var result = new List<Node>();
            var pending = new Stack<Node>(scan.Root.Children);
            while (pending.Count > 0)
            {
                var n = pending.Pop();
                if (Container(n)) foreach (var c in n.Children) pending.Push(c);
                else result.Add(n);
            }
            return result.OrderByDescending(n => n.Size).Take(30).ToList();
        }

        void Remember()
        {
            var history = History.Load(DataFile("historico.json"));
            var previous = history.LastOrDefault();
            var current = new Snapshot { When = Now, Used = Disk().Item1 - Disk().Item2 };
            foreach (var n in Villains()) current.Folders[n.Path] = n.Size;

            changes = new List<object>();
            previousScan = null;
            previousUsed = 0;
            if (previous != null)
            {
                previousScan = previous.When;
                previousUsed = previous.Used;
                changes = current.Folders
                    .Where(kv => previous.Folders.ContainsKey(kv.Key))
                    .Select(kv => new { path = kv.Key, delta = kv.Value - previous.Folders[kv.Key] })
                    .Where(c => Math.Abs(c.delta) >= 100L * 1024 * 1024)
                    .OrderByDescending(c => Math.Abs(c.delta)).Take(8).Cast<object>().ToList();
            }
            try { History.Add(DataFile("historico.json"), current); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        Tuple<long, long> Disk()
        {
            var drive = new DriveInfo(env.SystemRoot.Substring(0, 1));
            return Tuple.Create(drive.TotalSize, drive.TotalFreeSpace);
        }

        // ---------- itens e selos ----------

        string SealOf(string path, bool isDir)
        {
            foreach (var c in junk)
                foreach (var root in c.Roots)
                    if (Rules.Same(path, root) || Rules.Inside(path, root)) return Rules.Safe;
            foreach (var g in games)
                if (g.Where != null && (Rules.Same(path, g.Where) || Rules.Inside(path, g.Where))) return Rules.Uninstall;
            var seal = Rules.Seal(env, path, isDir);
            if (seal == Rules.Yours && Rules.Inside(env.AppDir, path)) return Rules.Keep;
            return seal;
        }

        static bool Within(string path, string folder) { return Rules.Same(path, folder) || Rules.Inside(path, folder); }

        // Que tipo de coisa é: define a cor no mapa e na barra do disco.
        string GroupOf(string path)
        {
            if (junk.Any(c => c.Roots.Any(r => Within(path, r)))) return "lixo";
            string root = env.SystemRoot.TrimEnd('\\');
            if (Within(path, root + @"\Riot Games") ||
                games.Any(g => g.Kind != "Programa" && g.Where != null && Within(path, g.Where))) return "jogos";
            if (Within(path, env.Windows) || Rules.Same(path, root + @"\pagefile.sys") ||
                Rules.Same(path, root + @"\hiberfil.sys") || Rules.Same(path, root + @"\swapfile.sys")) return "windows";
            if (Within(path, env.ProgramFiles) || Within(path, env.ProgramFilesX86) || Within(path, env.ProgramData))
                return "programas";
            if (Within(path, env.Profile + @"\AppData")) return "apps";
            string users = Parent(env.Profile);
            if (Within(path, env.Profile) || Rules.Same(path, users)) return "meus";
            return "outros";
        }

        long SizeOf(string path)
        {
            var node = Find(scan, path);
            return node == null ? 0 : node.Size;
        }

        // Divide o espaço usado em fatias que não se sobrepõem.
        List<object> Parts(long used)
        {
            string root = env.SystemRoot.TrimEnd('\\'), appData = env.Profile + @"\AppData";
            long trash = junk.Where(c => !c.Optional).Sum(c => c.Size);
            long trashInApps = junk.Where(c => !c.Optional && c.Roots.Any(r => Rules.Inside(r, appData))).Sum(c => c.Size);

            var played = games.Where(g => g.Kind != "Programa" && g.Where != null && SizeOf(g.Where) > 0).ToList();
            long playing = played.Sum(g => SizeOf(g.Where));
            long playingInPrograms = played
                .Where(g => Within(g.Where, env.ProgramFiles) || Within(g.Where, env.ProgramFilesX86) ||
                            Within(g.Where, env.ProgramData))
                .Sum(g => SizeOf(g.Where));

            long windows = SizeOf(env.Windows);
            foreach (var name in new[] { "pagefile.sys", "hiberfil.sys", "swapfile.sys" })
            {
                Entry e;
                if (Win.TryStat(root + "\\" + name, out e)) windows += e.Size;
            }

            var parts = new List<Tuple<string, string, long>>
            {
                Tuple.Create("jogos", "Jogos", playing),
                Tuple.Create("windows", "Windows", windows),
                Tuple.Create("programas", "Programas",
                    SizeOf(env.ProgramFiles) + SizeOf(env.ProgramFilesX86) + SizeOf(env.ProgramData) - playingInPrograms),
                Tuple.Create("apps", "Dados de aplicativos", SizeOf(appData) - trashInApps),
                Tuple.Create("meus", "Seus arquivos", SizeOf(env.Profile) - SizeOf(appData) - (trash - trashInApps)),
                Tuple.Create("lixo", "Lixo seguro", trash)
            };
            long known = parts.Sum(p => Math.Max(0, p.Item3));
            parts.Add(Tuple.Create("outros", "Outros e sem acesso", used - known));
            var folders = new Dictionary<string, string>
            {
                { "windows", env.Windows }, { "apps", appData }, { "meus", env.Profile }
            };
            return parts.Select(p =>
            {
                string folder;
                var node = folders.TryGetValue(p.Item1, out folder) ? Find(scan, folder) : null;
                return (object)new { key = p.Item1, title = p.Item2, size = Math.Max(0, p.Item3), node = node == null ? 0 : node.Id };
            }).ToList();
        }

        int Register(string path, bool isDir, long size, DateTime modified, string uninstall = null)
        {
            string key = uninstall == null ? path : "programa:" + path;
            int id;
            if (!itemIds.TryGetValue(key, out id))
            {
                id = items.Count + 1;
                itemIds[key] = id;
            }
            items[id] = new Item { Id = id, Path = path, IsDir = isDir, Size = size, Modified = modified, Uninstall = uninstall };
            return id;
        }

        // O Path do .NET quebra com caminhos longos; aqui é só cortar o texto.
        static string Parent(string path) { return path.Substring(0, Math.Max(0, path.TrimEnd('\\').LastIndexOf('\\'))); }

        // Downloads, Documentos etc.: dá para entrar e escolher lá dentro, mas não marcar a pasta toda.
        bool Locked(string path)
        {
            return Rules.Inside(path, env.Profile) &&
                env.KnownFolders.Any(k => Rules.Same(k, path) || Rules.Inside(k, path));
        }

        object Folder(Node n)
        {
            var seal = SealOf(n.Path, true);
            bool locked = seal == Rules.Keep && Locked(n.Path);
            if (locked) seal = Rules.Yours;
            return new
            {
                id = Register(n.Path, true, n.Size, DateTime.MinValue), node = n.Id, name = n.Name, path = n.Path,
                size = n.Size, files = n.Files, seal, locked, dir = true,
                open = n.Children.Count > 0, denied = n.Denied, cloud = IsCloud(n.Path), group = GroupOf(n.Path)
            };
        }

        object FileRow(FileItem f)
        {
            return new
            {
                id = Register(f.Path, false, f.Size, f.Modified), name = f.Path.Substring(f.Path.LastIndexOf('\\') + 1), path = f.Path, locked = false,
                size = f.Size, seal = SealOf(f.Path, false), dir = false, cloud = IsCloud(f.Path), group = GroupOf(f.Path),
                modified = f.Modified.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            };
        }

        static bool Exists(string path) { Entry e; return Win.TryStat(path, out e); }

        static bool IsCloud(string path) { return path.IndexOf(@"\OneDrive", StringComparison.OrdinalIgnoreCase) >= 0; }

        // ---------- pedidos ----------

        static string Text(Dictionary<string, string> query, string key)
        {
            string v;
            return query != null && query.TryGetValue(key, out v) ? v : "";
        }

        static List<object> List(Dictionary<string, object> body, string key)
        {
            object v;
            if (body == null || !body.TryGetValue(key, out v) || v is string) return new List<object>();
            var e = v as System.Collections.IEnumerable;
            return e == null ? new List<object>() : e.Cast<object>().ToList();
        }

        Item FromBody(Dictionary<string, object> body)
        {
            object v;
            Item item;
            return body != null && body.TryGetValue("id", out v) && v is int && items.TryGetValue((int)v, out item)
                ? item : null;
        }

        public object Handle(string method, string path, Dictionary<string, string> query, Dictionary<string, object> body)
        {
            string route = method + " " + path;
            if (route == "POST /api/scan") { StartScan(); return new { ok = true }; }
            if (route == "GET /api/status")
                return new
                {
                    scanning, ready = scan != null && !scanning, files = progressFiles, bytes = progressBytes,
                    current = progressPath, used = Disk().Item1 - Disk().Item2, error,
                    working, cleanDone, cleanTotal, theme = Theme()
                };
            if (route == "GET /api/duplicates") return DuplicateList();
            if (route == "POST /api/theme") return SetTheme(body);
            var tuned = optimizer.Handle(route, body);
            if (tuned != null) return tuned;
            // Trabalhos demorados não podem segurar as telas: só usam a trava em momentos curtos.
            if (route == "POST /api/clean") return Work(() => Clean(List(body, "cats")));
            if (route == "POST /api/projects") return Work(() => CleanProjects(List(body, "paths")));
            if (route == "POST /api/recycle") return Work(() => Recycle(List(body, "ids")));
            if (route == "POST /api/empty-bin") return Work(EmptyBin);

            lock (gate)
            {
                if (scan == null || scanning) return new { ready = false };
                switch (route)
                {
                    case "GET /api/summary": return Summary();
                    case "GET /api/tree": return Tree(Text(query, "id"));
                    case "GET /api/junk": return JunkFiles(Text(query, "cat"));
                    case "POST /api/duplicates": StartDuplicates(); return new { ok = true };
                    case "POST /api/uninstall": return Open(FromBody(body), true);
                    case "POST /api/reveal": return Open(FromBody(body), false);
                }
            }
            return null;
        }

        object Work(Func<object> action)
        {
            lock (gate)
            {
                if (scan == null || scanning) return new { error = "Espere a varredura terminar." };
                if (working) return new { error = "Já há uma limpeza em andamento." };
                working = true;
            }
            try { return action(); }
            finally { working = false; }
        }

        object Summary()
        {
            var disk = Disk();
            long used = disk.Item1 - disk.Item2;
            var bin = Win.RecycleBin(env.SystemRoot);
            return new
            {
                ready = true,
                total = disk.Item1, free = disk.Item2, used, parts = Parts(used),
                scanned = scan.Root.Size, unreached = Math.Max(0, used - scan.Root.Size), denied = scan.Denied,
                safeTotal = junk.Where(c => !c.Optional).Sum(c => c.Size),
                junk = junk.Select(c => new { key = c.Key, title = c.Title, note = c.Note, size = c.Size, count = c.Files.Count, optional = c.Optional }).ToList(),
                villains = Villains().Select(Folder).ToList(),
                bigFiles = scan.BigFiles.OrderBy(f => SealOf(f.Path, false) == Rules.Yours ? 0 : 1).Take(200).Select(FileRow).ToList(),
                programs = games.Select(g => new
                {
                    id = Register(g.Where ?? g.Name, true, g.Size, DateTime.MinValue, g.Uninstall),
                    name = g.Name, kind = g.Kind, size = g.Size, steam = g.Kind == "Steam"
                }).ToList(),
                projects = projects.Select(p => new
                {
                    name = p.Name, path = p.Path, size = p.Size, restore = p.Restore, cloud = IsCloud(p.Path),
                    days = (int)(DateTime.UtcNow - p.LastUsed).TotalDays, folders = p.Folders.Select(f => f.Substring(p.Path.Length + 1)).ToList()
                }).ToList(),
                recycleSize = bin.Item1, recycleCount = bin.Item2,
                previousScan, delta = previousScan == null ? 0 : used - previousUsed, changes,
                log = Log().AsEnumerable().Reverse().Take(50).ToList()
            };
        }

        object Tree(string idText)
        {
            int id;
            if (!int.TryParse(idText, out id) || id < 0 || id >= scan.Nodes.Count) return new { error = "pasta desconhecida" };
            var node = scan.Nodes[id];
            var trail = new List<object>();
            for (var p = node; p != null; p = p.Parent) trail.Insert(0, new { node = p.Id, name = p.Name });

            var ordered = node.Children.OrderByDescending(c => c.Size).ToList();
            var big = scan.BigFiles.Where(f => Rules.Same(Parent(f.Path), node.Path)).ToList();
            var rows = ordered.Take(40).Select(Folder).Concat(big.Take(20).Select(FileRow)).ToList();
            long shown = ordered.Take(40).Sum(c => c.Size) + big.Take(20).Sum(f => f.Size);
            return new { node = node.Id, size = node.Size, trail, children = rows, rest = Math.Max(0, node.Size - shown) };
        }

        object JunkFiles(string key)
        {
            var c = junk.FirstOrDefault(x => x.Key == key);
            if (c == null) return new { error = "categoria desconhecida" };
            return new
            {
                title = c.Title, note = c.Note, size = c.Size, count = c.Files.Count,
                files = c.Files.Take(300).Select(f => new { path = f.Path, size = f.Size }).ToList()
            };
        }

        object Clean(List<object> cats)
        {
            long freed = 0;
            int deleted = 0, skipped = 0;
            List<JunkCategory> chosen;
            lock (gate) chosen = junk.Where(c => cats.Contains(c.Key)).ToList();
            cleanDone = 0;
            cleanTotal = chosen.Sum(c => c.Size);
            foreach (var c in chosen)
            {
                // Trabalha numa cópia; a tela continua lendo a lista original.
                var copy = new JunkCategory
                {
                    Key = c.Key, Title = c.Title, Note = c.Note, OldOnly = c.OldOnly, Optional = c.Optional, Size = c.Size,
                    Roots = c.Roots, Files = new List<FileItem>(c.Files)
                };
                var r = Cleaner.Clean(env, copy, DateTime.UtcNow, size => cleanDone += size);
                freed += r.Freed; deleted += r.Deleted; skipped += r.Skipped;
                Cleaner.Collect(env, copy, DateTime.UtcNow);
                lock (gate)
                {
                    junk[junk.IndexOf(c)] = copy;
                    foreach (var f in r.Folders)
                        for (var n = Find(scan, f.Key); n != null; n = n.Parent) n.Size = Math.Max(0, n.Size - f.Value);
                    scan.BigFiles.RemoveAll(f => r.Folders.ContainsKey(Parent(f.Path)) && !Exists(f.Path));
                }
            }
            if (deleted > 0) Record("Lixo apagado", freed, deleted);
            return new { freed, deleted, skipped };
        }

        object CleanProjects(List<object> paths)
        {
            long freed = 0;
            int deleted = 0, skipped = 0, kept = 0;
            List<Project> chosen;
            lock (gate) chosen = projects.Where(p => paths.Contains(p.Path)).ToList();
            cleanDone = 0;
            cleanTotal = chosen.Sum(p => p.Size);
            foreach (var p in chosen)
            {
                var r = Projects.Clean(env, p, DateTime.UtcNow, size => cleanDone += size);
                freed += r.Freed; deleted += r.Deleted; skipped += r.Skipped;
                if (r.Folders.Count == 0) kept++;
                lock (gate)
                {
                    foreach (var f in r.Folders)
                    {
                        if (!Exists(f.Key)) { Forget(new Item { Path = f.Key, IsDir = true, Size = f.Value }); continue; }
                        for (var n = Find(scan, f.Key); n != null; n = n.Parent) n.Size = Math.Max(0, n.Size - f.Value);
                    }
                    projects.Remove(p);
                }
            }
            if (deleted > 0) Record("Projetos parados", freed, deleted);
            return new { freed, deleted, skipped, kept };
        }

        object Recycle(List<object> ids)
        {
            List<Item> chosen;
            HashSet<string> allowed;
            lock (gate)
            {
                chosen = ids.OfType<int>().Where(i => items.ContainsKey(i) && items[i].Uninstall == null)
                    .Select(i => items[i]).GroupBy(i => i.Path).Select(g => g.First()).ToList();
                allowed = new HashSet<string>(
                    Duplicates.Allowed(duplicates, chosen.Select(i => i.Path).ToList()), StringComparer.OrdinalIgnoreCase);
            }

            int done = 0;
            long freed = 0;
            var failed = new List<string>();
            foreach (var item in chosen)
            {
                Entry e;
                bool same = Win.TryStat(item.Path, out e) &&
                    (item.IsDir || (e.Size == item.Size && e.Modified == item.Modified));
                if (allowed.Contains(item.Path) && same &&
                    Cleaner.CanRecycle(env, item.Path, item.IsDir) && Cleaner.Recycle(item.Path))
                {
                    done++;
                    freed += item.Size;
                    lock (gate) Forget(item);
                }
                else failed.Add(item.Path);
            }
            if (done > 0) Record("Enviado para a Lixeira", freed, done);
            return new { done, freed, failed };
        }

        // Tira da varredura o que acabou de sair, para os números continuarem certos.
        void Forget(Item item)
        {
            Node from = null;
            if (item.IsDir)
            {
                var node = Find(scan, item.Path);
                if (node != null && node.Parent != null)
                {
                    node.Parent.Children.Remove(node);
                    from = node.Parent;
                }
            }
            else from = Find(scan, Parent(item.Path));
            for (; from != null; from = from.Parent) from.Size = Math.Max(0, from.Size - item.Size);

            scan.BigFiles.RemoveAll(f => Rules.Same(f.Path, item.Path) || Rules.Inside(f.Path, item.Path));
            foreach (var group in duplicates)
                group.RemoveAll(f => Rules.Same(f.Path, item.Path) || Rules.Inside(f.Path, item.Path));
            duplicates.RemoveAll(g => g.Count < 2);
        }

        object EmptyBin()
        {
            var before = Win.RecycleBin(env.SystemRoot);
            if (!Win.EmptyRecycleBin(env.SystemRoot)) return new { error = "o Windows não esvaziou a Lixeira" };
            Record("Lixeira esvaziada", before.Item1, (int)before.Item2);
            return new { freed = before.Item1 };
        }

        object Open(Item item, bool uninstall)
        {
            if (item == null || (uninstall && item.Uninstall == null)) return new { error = "item desconhecido" };
            try
            {
                if (uninstall) Process.Start(item.Uninstall);
                else Process.Start("explorer.exe", (item.IsDir ? "\"" : "/select,\"") + item.Path + "\"");
                return new { ok = true };
            }
            catch (System.ComponentModel.Win32Exception e) { return new { error = e.Message }; }
        }

        // ---------- duplicados ----------

        void StartDuplicates()
        {
            lock (gate)
            {
                if (searching) return;
                searching = true;
            }
            new Thread(() =>
            {
                while (true)
                {
                    var current = scan;
                    List<List<FileItem>> found;
                    try { found = Duplicates.Find(env.KnownFolders, 1024 * 1024, p => searchPath = p); }
                    catch (Exception) { found = new List<List<FileItem>>(); }
                    lock (gate)
                    {
                        if (scan != current) continue; // varreram de novo no meio: recomeça
                        duplicates = found;
                        searched = true;
                        searching = false;
                        return;
                    }
                }
            }) { IsBackground = true }.Start();
        }

        object DuplicateList()
        {
            if (searching) return new { running = true, searched = false, total = 0, current = searchPath };
            lock (gate)
            {
                if (scan == null || scanning) return new { running = scanning, searched = false, total = 0, current = "" };
                return new
                {
                    running = false, searched,
                    total = duplicates.Count,
                    wasted = duplicates.Sum(g => g[0].Size * (g.Count - 1)),
                    groups = duplicates.Take(150).Select(g => new { size = g[0].Size, files = g.Select(FileRow).ToList() }).ToList()
                };
            }
        }

        // ---------- tema ----------

        string Theme()
        {
            try { return File.ReadAllText(DataFile("tema.txt")).Trim() == "escuro" ? "escuro" : "claro"; }
            catch (Exception) { return "claro"; }
        }

        object SetTheme(Dictionary<string, object> body)
        {
            object v;
            string theme = body != null && body.TryGetValue("theme", out v) ? v as string : null;
            if (theme != "claro" && theme != "escuro") return new { error = "tema desconhecido" };
            try
            {
                Directory.CreateDirectory(DataFile(""));
                File.WriteAllText(DataFile("tema.txt"), theme);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new { ok = true };
        }

        // ---------- registro ----------

        List<LogEntry> Log()
        {
            try
            {
                string file = DataFile("limpezas.json");
                if (File.Exists(file))
                    return new JavaScriptSerializer().Deserialize<List<LogEntry>>(File.ReadAllText(file))
                        ?? new List<LogEntry>();
            }
            catch (Exception) { }
            return new List<LogEntry>();
        }

        void Record(string what, long freed, int count)
        {
            var list = Log();
            list.Add(new LogEntry { When = Now, What = what, Freed = freed, Count = count });
            try
            {
                Directory.CreateDirectory(DataFile(""));
                File.WriteAllText(DataFile("limpezas.json"), new JavaScriptSerializer().Serialize(list));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
