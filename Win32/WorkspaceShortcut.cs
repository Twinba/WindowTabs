using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Bemo.Win32
{
    public static class WorkspaceShortcut
    {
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
