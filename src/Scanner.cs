using System;
using System.Collections.Generic;

namespace Limpeza
{
    public class Node
    {
        public int Id;
        public string Name;
        public string Path;
        public long Size;
        public long Files;
        public bool Denied;
        public Node Parent;
        public List<Node> Children = new List<Node>();
    }

    public class FileItem
    {
        public string Path;
        public long Size;
        public DateTime Modified;
    }

    public class ScanResult
    {
        public Node Root;
        public List<Node> Nodes = new List<Node>();
        public List<FileItem> BigFiles = new List<FileItem>();
        public int Denied;
    }

    public static class Scanner
    {
        public static ScanResult Scan(string root, long bigFileMin, Action<long, long, string> progress)
        {
            var result = new ScanResult();
            string start = root.TrimEnd('\\');
            result.Root = new Node { Name = start, Path = start };
            result.Nodes.Add(result.Root);

            var pending = new Stack<Node>();
            pending.Push(result.Root);
            var entries = new List<Entry>();
            long files = 0, bytes = 0, nextReport = 0;

            while (pending.Count > 0)
            {
                var node = pending.Pop();
                if (!Win.TryList(node.Path, entries))
                {
                    node.Denied = true;
                    result.Denied++;
                    continue;
                }
                foreach (var e in entries)
                {
                    if (e.IsLink) continue;
                    string path = node.Path + "\\" + e.Name;
                    if (e.IsDir)
                    {
                        var child = new Node { Id = result.Nodes.Count, Name = e.Name, Path = path, Parent = node };
                        node.Children.Add(child);
                        result.Nodes.Add(child);
                        pending.Push(child);
                        continue;
                    }
                    long size = e.CloudOnly ? 0 : e.Size;
                    node.Size += size;
                    node.Files++;
                    files++;
                    bytes += size;
                    if (size >= bigFileMin)
                        result.BigFiles.Add(new FileItem { Path = path, Size = size, Modified = e.Modified });
                }
                if (progress != null && files >= nextReport)
                {
                    progress(files, bytes, node.Path);
                    nextReport = files + 2000;
                }
            }

            // Cada filho foi criado depois do pai: somando de trás para frente, tudo fecha.
            for (int i = result.Nodes.Count - 1; i > 0; i--)
            {
                var n = result.Nodes[i];
                n.Parent.Size += n.Size;
                n.Parent.Files += n.Files;
            }
            result.BigFiles.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (progress != null) progress(files, bytes, start);
            return result;
        }
    }
}
