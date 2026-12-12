using System;
using System.Collections.Generic;
using System.Linq;

namespace Limpeza
{
    public class Project
    {
        public string Name, Path, Restore; // Restore: comando que traz as dependências de volta, se elas saírem
        public List<string> Folders = new List<string>();
        public long Size;
        public DateTime LastUsed;
    }

    // Projetos de programação sem uso, com pastas que podem ser geradas de novo.
    public static class Projects
    {
        public const int StoppedDays = 60;
        static readonly string[] Generated = { "node_modules", ".next" };
        // Não contam como "mexer no projeto".
        static readonly string[] Ignored = { "node_modules", ".next", ".git", ".turbo", ".cache", "dist", "build", "out" };
        static readonly string[,] Locks =
        {
            { "package-lock.json", "npm install" }, { "npm-shrinkwrap.json", "npm install" }, { "yarn.lock", "yarn install" },
            { "pnpm-lock.yaml", "pnpm install" }, { "bun.lock", "bun install" }, { "bun.lockb", "bun install" }
        };

        static bool In(string[] names, string name) { return names.Contains(name, StringComparer.OrdinalIgnoreCase); }
        static string Parent(string path) { return path.Substring(0, Math.Max(0, path.LastIndexOf('\\'))); }

        static bool IsFile(string path)
        {
            Entry e;
            return Win.TryStat(path, out e) && !e.IsDir && !e.IsLink;
        }

        // Só pastas de trabalho da pessoa: nada do sistema, de programas, de aplicativos ou escondido.
        static bool Allowed(Env env, string project)
        {
            string root = env.SystemRoot.TrimEnd('\\');
            if (!Rules.Plain(project) || !Rules.Inside(project, root)) return false;
            foreach (var part in project.Substring(root.Length + 1).Split('\\'))
                if (part.StartsWith(".") || part.StartsWith("$") || In(Generated, part)) return false;
            foreach (var no in new[] { env.Windows, env.ProgramFiles, env.ProgramFilesX86, env.ProgramData, env.Profile + @"\AppData", env.AppDir })
                if (Rules.Same(project, no) || Rules.Inside(project, no)) return false;
            string users = Parent(env.Profile.TrimEnd('\\'));
            if (!Rules.Same(users, root) && (Rules.Same(project, users) || Rules.Inside(project, users)) && !Rules.Inside(project, env.Profile)) return false;
            return !Rules.Same(project, env.Profile);
        }

        // Sem o arquivo de trava não há garantia de instalar as mesmas versões, então não oferece.
        static string RestoreCommand(Env env, string project)
        {
            if (!IsFile(project + @"\package.json")) return null;
            string dir = project;
            for (int up = 0; up < 4 && Allowed(env, dir); up++, dir = Parent(dir))
                for (int i = 0; i < Locks.GetLength(0); i++)
                    if (IsFile(dir + "\\" + Locks[i, 0])) return Locks[i, 1];
            return null;
        }

        // pnpm e bun ligam a node_modules a um depósito comum; apagar não devolve o espaço.
        static bool Shared(Project p)
        {
            Entry e;
            return p.Restore.StartsWith("pnpm") || p.Restore.StartsWith("bun") || Win.TryStat(p.Path + @"\node_modules\.pnpm", out e);
        }

        static DateTime Newest(Entry e) { return e.Created > e.Modified ? e.Created : e.Modified; }

        // Quando algo do projeto mudou pela última vez, fora das pastas geradas.
        static DateTime LastUsed(string project, List<string> folders)
        {
            var last = DateTime.MinValue;
            Entry e;
            foreach (var extra in folders.Concat(new[] { project + @"\.git\logs\HEAD" }))
                if (Win.TryStat(extra, out e) && Newest(e) > last) last = Newest(e);
            var pending = new Stack<string>();
            pending.Push(project);
            var entries = new List<Entry>();
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                if (!Win.TryList(dir, entries)) return DateTime.MaxValue; // sem ver tudo, considera em uso
                foreach (var x in entries)
                {
                    if (x.IsLink) continue;
                    if (!x.IsDir) { if (Newest(x) > last) last = Newest(x); }
                    else if (!In(Ignored, x.Name)) pending.Push(dir + "\\" + x.Name);
                }
            }
            return last;
        }

        public static List<Project> Find(Env env, ScanResult scan, long min, DateTime now)
        {
            var result = new List<Project>();
            foreach (var group in scan.Nodes.Where(n => n.Parent != null && In(Generated, n.Name) && Allowed(env, n.Parent.Path)).GroupBy(n => n.Parent))
            {
                var p = new Project { Name = group.Key.Name, Path = group.Key.Path };
                if ((p.Restore = RestoreCommand(env, p.Path)) == null) continue;
                bool shared = Shared(p);
                var own = group.Where(n => !shared || !n.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)).ToList();
                p.Folders.AddRange(own.Select(n => n.Path));
                p.Size = own.Sum(n => n.Size);
                if (own.Count == 0 || p.Size < min) continue;
                if (own.All(n => !n.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))) p.Restore = null;
                p.LastUsed = LastUsed(p.Path, p.Folders);
                if (p.LastUsed < now.AddDays(-StoppedDays)) result.Add(p);
            }
            return result.OrderByDescending(p => p.Size).ToList();
        }

        // Nenhuma pasta do caminho pode ter virado atalho.
        static bool Solid(Env env, string path)
        {
            for (string dir = path; Rules.Inside(dir, env.SystemRoot); dir = Parent(dir))
            {
                Entry e;
                if (!Win.TryStat(dir, out e) || !e.IsDir || e.IsLink) return false;
            }
            return true;
        }

        public static CleanResult Clean(Env env, Project p, DateTime now, Action<long> progress)
        {
            var result = new CleanResult();
            if (!Allowed(env, p.Path) || !Solid(env, p.Path) || RestoreCommand(env, p.Path) == null ||
                LastUsed(p.Path, p.Folders) >= now.AddDays(-StoppedDays)) return result;
            foreach (var folder in p.Folders)
            {
                if (!Rules.Same(Parent(folder), p.Path) || !In(Generated, folder.Substring(p.Path.Length + 1)) || !Solid(env, folder)) continue;
                long before = result.Freed;
                Delete(folder, result, progress);
                result.Folders[folder] = result.Freed - before;
            }
            return result;
        }

        static void Delete(string dir, CleanResult result, Action<long> progress)
        {
            var entries = new List<Entry>();
            Win.TryList(dir, entries);
            foreach (var e in entries)
            {
                string path = dir + "\\" + e.Name;
                if (e.IsDir)
                {
                    // De um atalho sai só o próprio atalho, nunca o que está do outro lado.
                    if (e.IsLink) Win.DeleteEmptyDir(path); else Delete(path, result, progress);
                    continue;
                }
                if (!Win.DeleteFile(path) && !(Win.ClearReadOnly(path) && Win.DeleteFile(path))) { result.Skipped++; continue; }
                result.Deleted++;
                if (e.CloudOnly || e.IsLink) continue;
                result.Freed += e.Size;
                if (progress != null) progress(e.Size);
            }
            Win.DeleteEmptyDir(dir);
        }
    }
}
