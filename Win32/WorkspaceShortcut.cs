using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Bemo.Win32
{
    public static class WorkspaceShortcut
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CommandLineToArgvW(string commandLine, out int count);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);

        static bool InsideExistingFile(string value, string prefix)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            try
            {
                var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(value));
                return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
            }
            catch { return false; }
        }

        static bool ArgumentsReferenceFile(string arguments, string prefix)
        {
            if (string.IsNullOrWhiteSpace(arguments)) return false;
            int count;
            var memory = CommandLineToArgvW(arguments, out count);
            if (memory == IntPtr.Zero) return false;
            try
            {
                for (var index = 0; index < count; index++)
                {
                    var value = Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory, index * IntPtr.Size));
                    if (InsideExistingFile(value, prefix)) return true;
                }
                return false;
            }
            finally { LocalFree(memory); }
        }

        public static string FindLauncherForResource(string resource)
        {
            if (string.IsNullOrWhiteSpace(resource) || !Path.IsPathRooted(resource) || !File.Exists(resource)) return null;
            var resourceDirectory = Path.GetDirectoryName(Path.GetFullPath(resource));
            var parent = Directory.GetParent(resourceDirectory);
            if (parent == null) return null;
            var candidate = Path.Combine(parent.FullName, new DirectoryInfo(resourceDirectory).Name + ".lnk");
            if (!File.Exists(candidate)) return null;
            object shell = null, link = null;
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell", true);
                shell = Activator.CreateInstance(shellType);
                link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { candidate });
                var type = link.GetType();
                var target = Convert.ToString(type.InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null));
                var arguments = Convert.ToString(type.InvokeMember("Arguments", BindingFlags.GetProperty, null, link, null));
                var prefix = resourceDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return InsideExistingFile(target, prefix) || ArgumentsReferenceFile(arguments, prefix) ? Path.GetFullPath(candidate) : null;
            }
            catch { return null; }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
                if (shell != null) Marshal.ReleaseComObject(shell);
            }
        }

        public static void Save(string destination, string executable, string workingDirectory, Guid workspaceId)
        {
            if (workspaceId == Guid.Empty || !string.Equals(Path.GetExtension(destination), ".lnk", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a workspace ID and a .lnk destination.");
            var folder = Path.GetDirectoryName(Path.GetFullPath(destination));
            var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".lnk");
            object shell = null, link = null;
            try
            {
                var shellType = Type.GetTypeFromProgID("WScript.Shell", true);
                shell = Activator.CreateInstance(shellType);
                link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { temporary });
                var type = link.GetType();
                type.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { Path.GetFullPath(executable) });
                type.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Path.GetFullPath(workingDirectory) });
                type.InvokeMember("Arguments", BindingFlags.SetProperty, null, link, new object[] { "--workspace-open-id " + workspaceId.ToString("D") });
                type.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
                if (File.Exists(destination)) File.Replace(temporary, destination, null);
                else File.Move(temporary, destination);
            }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
                if (shell != null) Marshal.ReleaseComObject(shell);
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
