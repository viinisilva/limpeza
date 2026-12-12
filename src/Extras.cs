using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace Limpeza
{
    public class Snapshot
    {
        public string When;
        public long Used;
        public Dictionary<string, long> Folders = new Dictionary<string, long>();
    }

    public static class History
    {
        public static List<Snapshot> Load(string file)
        {
            try
            {
                if (File.Exists(file))
                    return new JavaScriptSerializer().Deserialize<List<Snapshot>>(File.ReadAllText(file))
                        ?? new List<Snapshot>();
            }
            catch (Exception) { } // arquivo estragado: recomeça o histórico
            return new List<Snapshot>();
        }

        public static void Add(string file, Snapshot s)
        {
            var list = Load(file);
            list.Add(s);
            if (list.Count > 50) list.RemoveRange(0, list.Count - 50);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, new JavaScriptSerializer().Serialize(list));
        }
    }

    public static class Duplicates
    {
        public static List<List<FileItem>> Find(IEnumerable<string> roots, long minSize, Action<string> progress)
        {
            var bySize = new Dictionary<long, List<FileItem>>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<Entry>();
            var pending = new Stack<string>(roots.Select(r => r.TrimEnd('\\')));
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                if (!seen.Add(dir) || !Win.TryList(dir, entries)) continue;
                if (progress != null) progress(dir);
                foreach (var e in entries)
                {
                    if (e.IsLink || e.CloudOnly) continue;
                    string path = dir + "\\" + e.Name;
                    if (e.IsDir)
                    {
                        // Cópias dentro de projetos são necessárias; não entram.
                        if (!e.Name.StartsWith(".") && e.Name != "node_modules") pending.Push(path);
                        continue;
                    }
                    if (e.Size < minSize) continue;
                    List<FileItem> list;
                    if (!bySize.TryGetValue(e.Size, out list)) bySize[e.Size] = list = new List<FileItem>();
                    list.Add(new FileItem { Path = path, Size = e.Size, Modified = e.Modified });
                }
            }

            var groups = new List<List<FileItem>>();
            foreach (var same in bySize.Values.Where(l => l.Count > 1))
                foreach (var head in ByHash(same, 65536, progress))
                    groups.AddRange(ByHash(head, long.MaxValue, progress));
            groups.Sort((a, b) => (b[0].Size * (b.Count - 1)).CompareTo(a[0].Size * (a.Count - 1)));
            return groups;
        }

        static IEnumerable<List<FileItem>> ByHash(List<FileItem> files, long limit, Action<string> progress)
        {
            var map = new Dictionary<string, List<FileItem>>();
            foreach (var f in files)
            {
                string hash;
                try
                {
                    if (progress != null) progress(f.Path);
                    hash = Hash(f.Path, limit);
                }
                catch (Exception) { continue; } // em uso, sem permissão ou caminho longo demais
                List<FileItem> list;
                if (!map.TryGetValue(hash, out list)) map[hash] = list = new List<FileItem>();
                list.Add(f);
            }
            return map.Values.Where(l => l.Count > 1);
        }

        static string Hash(string path, long limit)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sha = SHA256.Create())
            {
                if (limit == long.MaxValue) return Convert.ToBase64String(sha.ComputeHash(stream));
                var buffer = new byte[limit];
                int total = 0, read;
                while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
                    total += read;
                return Convert.ToBase64String(sha.ComputeHash(buffer, 0, total));
            }
        }

        // Nunca deixa apagar a última cópia: se todas foram marcadas, uma fica.
        public static List<string> Allowed(List<List<FileItem>> groups, ICollection<string> paths)
        {
            var marked = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            var result = paths.ToList();
            foreach (var group in groups)
            {
                if (!group.Any(f => marked.Contains(f.Path))) continue;
                if (group.Any(f => !marked.Contains(f.Path) && File.Exists(f.Path))) continue;
                var keep = group.First(f => marked.Contains(f.Path));
                result.RemoveAll(p => p.Equals(keep.Path, StringComparison.OrdinalIgnoreCase));
            }
            return result;
        }
    }
}
