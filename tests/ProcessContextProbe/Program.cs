using System;
using System.Globalization;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Bemo;
[assembly: System.Reflection.AssemblyProduct("Google Chrome")]

internal static class ProcessContextProbe
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 && Environment.Is64BitProcess && Console.IsInputRedirected)
        {
            using (var window = new System.Windows.Forms.Form())
            {
                Console.WriteLine(window.Handle.ToInt64().ToString(CultureInfo.InvariantCulture));
                Console.Out.Flush();
                Console.ReadLine();
            }
            return 0;
        }
        if (args.Length != 3 || !Environment.Is64BitProcess) return 2;
        int parent = int.Parse(args[0], CultureInfo.InvariantCulture);
        long started = long.Parse(args[1], CultureInfo.InvariantCulture);
        var observed = ProcessCommandLine.ReadObserved(parent);
        bool bound = observed.ProcessStartedUtcTicks == started && observed.CommandLine != null;
        Console.WriteLine("READY64|" + observed.Status + "|" + bound);
        Console.WriteLine("NATIVE_FILE|" + Bemo.Win32.WorkspaceProfilePath.ResolveFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "kernel32.dll")));
        Console.Out.Flush();
        // Redirected stdin is the fixture lifetime; EOF also exits normally on assertion failure.
        if (Console.ReadLine() == "LIMITED")
        {
            try
            {
                using (var restriction = new QueryRestriction())
                {
                    Console.WriteLine("LIMITED_READY");
                    Console.Out.Flush();
                    Console.ReadLine();
                }
            }
            catch (Exception error)
            {
                Console.WriteLine("LIMITED_FAILED|" + error.GetType().Name);
                return 3;
            }
        }
        return 0;
    }

    // Change only this synthetic process's DACL, then restore it before normal exit.
    private sealed class QueryRestriction : IDisposable
    {
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetKernelObjectSecurity(IntPtr handle, uint info, byte[] data, uint size, out uint needed);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetKernelObjectSecurity(IntPtr handle, uint info, IntPtr descriptor);
        [DllImport("advapi32.dll", EntryPoint = "SetKernelObjectSecurity", SetLastError = true)]
        private static extern bool RestoreSecurity(IntPtr handle, uint info, byte[] descriptor);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, uint revision, out IntPtr descriptor, out uint size);
        private readonly byte[] original;
        public QueryRestriction()
        {
            uint size;
            GetKernelObjectSecurity(GetCurrentProcess(), 4, null, 0, out size);
            if (size == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            original = new byte[size];
            if (!GetKernelObjectSecurity(GetCurrentProcess(), 4, original, size, out size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            string sid = WindowsIdentity.GetCurrent().User.Value;
            IntPtr descriptor;
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW("D:(D;;0x400;;;" + sid + ")(A;;GA;;;" + sid + ")", 1, out descriptor, out size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!SetKernelObjectSecurity(GetCurrentProcess(), 4, descriptor)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { LocalFree(descriptor); }
        }
        public void Dispose()
        {
            if (!RestoreSecurity(GetCurrentProcess(), 4, original)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
