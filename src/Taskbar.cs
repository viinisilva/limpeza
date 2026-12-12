using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Limpeza
{
    // A janela é do Edge; aqui ela ganha a identidade do programa. Assim a barra de tarefas
    // mostra a logo, e o botão fixado abre o Limpeza.exe em vez de um endereço que já mudou.
    public static class Taskbar
    {
        public const string AppId = "Limpeza.Disco";

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        struct Key { public Guid Format; public int Id; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct Value { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Text; }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out Key key);
            void GetValue(ref Key key, out Value value);
            void SetValue(ref Key key, ref Value value);
            void Commit();
        }

        delegate bool EnumProc(IntPtr window, IntPtr data);

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int max);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value value);
        [DllImport("shell32.dll", PreserveSig = false)]
        static extern void SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid, out IPropertyStore store);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context, int flags, ref Guid iid, out IPropertyStore store);

        static Key AppKey(int id) { return new Key { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = id }; }

        static void Set(IPropertyStore store, int id, string text)
        {
            var key = AppKey(id);
            var value = new Value { Type = 31, Text = Marshal.StringToCoTaskMemUni(text) }; // VT_LPWSTR
            try { store.SetValue(ref key, ref value); }
            finally { PropVariantClear(ref value); }
        }

        static string Get(IPropertyStore store, int id)
        {
            var key = AppKey(id);
            Value value;
            store.GetValue(ref key, out value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Text) : ""; }
            finally { PropVariantClear(ref value); }
        }

        public static string WindowId(IntPtr window)
        {
            IPropertyStore store;
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreForWindow(window, ref iid, out store);
            try { return Get(store, 5); }
            finally { Marshal.ReleaseComObject(store); }
        }

        static void MarkWindow(IntPtr window, string exe)
        {
            IPropertyStore store;
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreForWindow(window, ref iid, out store);
            try
            {
                if (Get(store, 5) == AppId) return;
                Set(store, 2, "\"" + exe + "\"");
                Set(store, 3, exe + ",0");
                Set(store, 4, "Limpeza");
                Set(store, 5, AppId); // por último: é o que faz a barra reler o resto
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        // O atalho leva a mesma identidade, para atalho e janela serem um botão só.
        public static void MarkShortcut(string path)
        {
            IPropertyStore store;
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 2, ref iid, out store);
            try { Set(store, 5, AppId); store.Commit(); }
            finally { Marshal.ReleaseComObject(store); }
        }

        public static IntPtr FindWindow()
        {
            var found = IntPtr.Zero;
            EnumWindows((w, _) =>
            {
                var text = new StringBuilder(64);
                GetWindowText(w, text, 64);
                if (text.ToString() != "Limpeza" || !IsWindowVisible(w)) return true;
                GetClassName(w, text, 64);
                if (!text.ToString().StartsWith("Chrome_WidgetWin")) return true;
                found = w;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        // O Edge pode regravar a identidade enquanto carrega; por isso confere por um tempo.
        public static void Watch(string exe)
        {
            new Thread(() =>
            {
                for (int i = 0; i < 100; i++)
                {
                    try
                    {
                        var window = FindWindow();
                        if (window != IntPtr.Zero) MarkWindow(window, exe);
                    }
                    catch (Exception) { } // sem isso o programa funciona igual, só com o ícone do Edge
                    Thread.Sleep(i < 60 ? 100 : 500);
                }
            }) { IsBackground = true }.Start();
        }
    }
}
