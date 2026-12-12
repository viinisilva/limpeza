using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Limpeza
{
    public class JunkCategory
    {
        public string Key, Title, Note;
        public List<string> Roots = new List<string>();
        public bool OldOnly;
        public bool Optional; // aparece desmarcada e não entra no total
        public List<FileItem> Files = new List<FileItem>();
        public long Size;
    }

    public class CleanResult
    {
        public long Freed;
        public int Deleted, Skipped;
        public Dictionary<string, long> Folders = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // quanto saiu de cada pasta
    }

    public static class Cleaner
    {
        // Lixo só pode sair de dentro dos dados locais de aplicativos ou do cache do Gradle.
        // Assim um %TEMP% apontando para o lugar errado não vira um desastre.
        static bool SafeRoot(Env env, string root)
        {
            if (!Rules.Plain(root)) return false;
            if (!Rules.Inside(root, env.LocalApp) && !Rules.Inside(root, env.Profile + @"\.gradle") && !Rules.IsRoamingCache(env, root)) return false;
            Entry e;
            return Win.TryStat(root, out e) && e.IsDir && !e.IsLink;
        }

        // Nenhuma pasta entre o arquivo e a raiz (inclusive) pode ser um atalho.
        static bool NoLinks(string root, string path, Dictionary<string, bool> seen)
        {
            string dir = path;
            while (true)
            {
                int cut = dir.LastIndexOf('\\');
                if (cut <= 0) return false;
                dir = dir.Substring(0, cut);
                bool ok;
                if (!seen.TryGetValue(dir, out ok))
                {
                    Entry e;
                    ok = Win.TryStat(dir, out e) && e.IsDir && !e.IsLink;
                    seen[dir] = ok;
                }
                if (!ok) return false;
                if (Rules.Same(dir, root)) return true;
                if (!Rules.Inside(dir, root)) return false;
            }
        }

        static bool Old(Entry e, DateTime now)
        {
            var newest = e.Created > e.Modified ? e.Created : e.Modified;
            return newest < now.AddHours(-24);
        }

        public static void Collect(Env env, JunkCategory cat, DateTime now)
        {
            cat.Files.Clear();
            cat.Size = 0;
            var entries = new List<Entry>();
            foreach (var root in cat.Roots)
            {
                if (!SafeRoot(env, root)) continue;
                var pending = new Stack<string>();
                pending.Push(root.TrimEnd('\\'));
                while (pending.Count > 0)
                {
                    string dir = pending.Pop();
                    if (!Win.TryList(dir, entries)) continue;
                    foreach (var e in entries)
                    {
                        if (e.IsLink) continue;
                        string path = dir + "\\" + e.Name;
                        if (e.IsDir) { pending.Push(path); continue; }
                        if (e.CloudOnly || (cat.OldOnly && !Old(e, now))) continue;
                        cat.Files.Add(new FileItem { Path = path, Size = e.Size, Modified = e.Modified });
                        cat.Size += e.Size;
                    }
                }
            }
            cat.Files.Sort((a, b) => b.Size.CompareTo(a.Size));
        }

        // Apaga somente o que foi listado, conferindo cada arquivo de novo.
        public static CleanResult Clean(Env env, JunkCategory cat, DateTime now, Action<long> progress = null)
        {
            var result = new CleanResult();
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            var roots = cat.Roots.Where(r => SafeRoot(env, r)).Select(r => r.TrimEnd('\\')).ToList();
            var emptied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var f in cat.Files)
            {
                string root = roots.FirstOrDefault(r => Rules.Inside(f.Path, r));
                Entry e;
                if (root == null || !NoLinks(root, f.Path, seen) || !Win.TryStat(f.Path, out e) ||
                    e.IsDir || e.IsLink || e.Size != f.Size || e.Modified != f.Modified ||
                    (cat.OldOnly && !Old(e, now)) || !Win.DeleteFile(f.Path))
                {
                    result.Skipped++;
                    continue;
                }
                result.Deleted++;
                result.Freed += f.Size;
                if (progress != null) progress(f.Size);
                string parent = f.Path.Substring(0, f.Path.LastIndexOf('\\'));
                long before;
                result.Folders.TryGetValue(parent, out before);
                result.Folders[parent] = before + f.Size;
                for (string d = f.Path.Substring(0, f.Path.LastIndexOf('\\'));
                     Rules.Inside(d, root); d = d.Substring(0, d.LastIndexOf('\\')))
                    emptied.Add(d);
            }

            // Das mais fundas para as mais rasas; o Windows só remove se estiver vazia.
            foreach (var d in emptied.OrderByDescending(d => d.Length)) Win.DeleteEmptyDir(d);

            cat.Files.Clear();
            cat.Size = 0;
            return result;
        }

        public static bool CanRecycle(Env env, string path, bool isDir)
        {
            if (Rules.Seal(env, path, isDir) != Rules.Yours) return false;
            if (Rules.Inside(env.AppDir, path)) return false;
            if (env.KnownFolders.Any(k => Rules.Inside(k, path))) return false;
            Entry e;
            if (!Win.TryStat(path, out e) || e.IsLink || e.IsDir != isDir) return false;
            return NoLinks(env.Profile.TrimEnd('\\'), path.TrimEnd('\\'),
                new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase));
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileOperation
        {
            public IntPtr Window;
            public uint Function;
            [MarshalAs(UnmanagedType.LPWStr)] public string From;
            [MarshalAs(UnmanagedType.LPWStr)] public string To;
            public ushort Flags;
            [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
            public IntPtr NameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string Title;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperationW(ref FileOperation op);

        // Manda para a Lixeira. Se não couber, o próprio Windows pergunta antes de apagar de vez.
        public static bool Recycle(string path)
        {
            if (path.Length >= 259) return false; // a Lixeira não aceita caminhos longos
            bool done = false;
            var thread = new Thread(() =>
            {
                var op = new FileOperation();
                op.Function = 3; // apagar
                op.From = path + "\0";
                op.Flags = 0x40 | 0x10 | 0x4000 | 0x4 | 0x400;
                done = SHFileOperationW(ref op) == 0 && !op.Aborted;
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Entry e;
            return done && !Win.TryStat(path, out e);
        }
    }
}
