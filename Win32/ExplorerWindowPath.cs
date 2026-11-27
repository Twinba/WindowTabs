using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Bemo.Win32
{
    /// <summary>Reads the filesystem folder represented by one Explorer top-level window.</summary>
    public static class ExplorerWindowPath
    {
        public static string PathFromLocationUrl(string locationUrl)
        {
            if (string.IsNullOrWhiteSpace(locationUrl)) return null;
            Uri address;
            if (!Uri.TryCreate(locationUrl, UriKind.Absolute, out address) || !address.IsFile) return null;
            try
            {
                string full = Path.GetFullPath(address.LocalPath);
                string root = Path.GetPathRoot(full);
                return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                    ? root
                    : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception) { return null; }
        }

        public static string TryGetPath(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            object shell = null, windows = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application", false);
                if (shellType == null) return null;
                shell = Activator.CreateInstance(shellType);
                windows = shellType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shell, null);
                int count = Convert.ToInt32(windows.GetType().InvokeMember("Count", BindingFlags.GetProperty, null, windows, null));
                for (int index = 0; index < count; index++)
                {
                    object window = null;
                    try
                    {
                        window = windows.GetType().InvokeMember("Item", BindingFlags.InvokeMethod, null, windows, new object[] { index });
                        if (window == null) continue;
                        long candidate = Convert.ToInt64(window.GetType().InvokeMember("HWND", BindingFlags.GetProperty, null, window, null));
                        if (candidate != hwnd.ToInt64()) continue;
                        string location = window.GetType().InvokeMember("LocationURL", BindingFlags.GetProperty, null, window, null) as string;
                        return PathFromLocationUrl(location);
                    }
                    catch (Exception) { }
                    finally { Release(window); }
                }
                return null;
            }
            catch (Exception) { return null; }
            finally { Release(windows); Release(shell); }
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value))
                try { Marshal.FinalReleaseComObject(value); } catch (Exception) { }
        }
    }
}
