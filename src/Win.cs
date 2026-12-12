using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Limpeza
{
    public struct Entry
    {
        public string Name;
        public FileAttributes Attr;
        public long Size;
        public DateTime Created, Modified;
        public uint ReparseTag;

        public bool IsDir { get { return (Attr & FileAttributes.Directory) != 0; } }
        // Junction ou symlink: aponta para outro lugar. Pastas da nuvem também são
        // "reparse points", mas não são atalhos, por isso o bit "name surrogate".
        public bool IsLink { get { return (Attr & FileAttributes.ReparsePoint) != 0 && (ReparseTag & 0x20000000) != 0; } }
        // Arquivo que está só na nuvem e não ocupa o disco.
        public bool CloudOnly { get { return ((int)Attr & (0x400000 | 0x1000)) != 0; } }
    }

    public static class Win
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attributes;
            public FILETIME Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alternate;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string name, int infoLevel, out FindData data, int searchOp, IntPtr filter, int flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFileW(IntPtr handle, out FindData data);
        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFileW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool RemoveDirectoryW(string path);

        static readonly IntPtr Invalid = new IntPtr(-1);

        public static string LongPath(string path)
        {
            if (path.StartsWith(@"\\?\")) return path;
            if (path.StartsWith(@"\\")) return @"\\?\UNC\" + path.Substring(2);
            return @"\\?\" + path;
        }

        static Entry ToEntry(ref FindData d)
        {
            var e = new Entry();
            e.Name = d.Name;
            e.Attr = (FileAttributes)d.Attributes;
            e.Size = ((long)d.SizeHigh << 32) | d.SizeLow;
            e.Created = ToDate(d.Created);
            e.Modified = ToDate(d.Written);
            e.ReparseTag = d.Reserved0;
            return e;
        }

        static DateTime ToDate(FILETIME t)
        {
            long v = ((long)(uint)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;
            return v <= 0 ? DateTime.MinValue : DateTime.FromFileTimeUtc(v);
        }

        // Lista uma pasta. Devolve false quando o Windows nega o acesso.
        public static bool TryList(string dir, List<Entry> into)
        {
            into.Clear();
            FindData d;
            IntPtr h = FindFirstFileExW(LongPath(dir.TrimEnd('\\')) + @"\*", 1, out d, 0, IntPtr.Zero, 2);
            if (h == Invalid) return Marshal.GetLastWin32Error() == 2; // 2 = pasta vazia
            try
            {
                do
                {
                    if (d.Name != "." && d.Name != "..") into.Add(ToEntry(ref d));
                } while (FindNextFileW(h, out d));
            }
            finally { FindClose(h); }
            return true;
        }

        // Dados de um único arquivo ou pasta (não vale para a raiz do disco).
        public static bool TryStat(string path, out Entry entry)
        {
            entry = new Entry();
            if (path.IndexOfAny(new[] { '*', '?' }) >= 0) return false;
            FindData d;
            IntPtr h = FindFirstFileExW(LongPath(path), 1, out d, 0, IntPtr.Zero, 0);
            if (h == Invalid) return false;
            FindClose(h);
            entry = ToEntry(ref d);
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetLongPathNameW(string shortPath, System.Text.StringBuilder longPath, int size);

        public static string FullName(string path)
        {
            var sb = new System.Text.StringBuilder(1024);
            int n = GetLongPathNameW(path, sb, sb.Capacity);
            return n > 0 && n < sb.Capacity ? sb.ToString() : path;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BinInfo { public int Size; public long Bytes; public long Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBinW(string root, ref BinInfo info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBinW(IntPtr window, string root, uint flags);

        // Tamanho e quantidade de itens na Lixeira do disco.
        public static Tuple<long, long> RecycleBin(string root)
        {
            var info = new BinInfo();
            info.Size = Marshal.SizeOf(typeof(BinInfo));
            return SHQueryRecycleBinW(root, ref info) == 0
                ? Tuple.Create(info.Bytes, info.Items) : Tuple.Create(0L, 0L);
        }

        // Sem perguntas do Windows: a confirmação é feita na tela.
        public static bool EmptyRecycleBin(string root) { return SHEmptyRecycleBinW(IntPtr.Zero, root, 7) == 0; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetFileAttributesW(string path, uint attributes);
        public static bool ClearReadOnly(string path) { return SetFileAttributesW(LongPath(path), 0x80); }

        public static bool DeleteFile(string path) { return DeleteFileW(LongPath(path)); }
        public static bool DeleteEmptyDir(string path) { return RemoveDirectoryW(LongPath(path)); }
    }
}
