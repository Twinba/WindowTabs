using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class WindowTabsSetup
{
    private const string ProductName = "WindowTabs Workspace Edition";
    private const string ApplicationFileName = "WindowTabs.exe";
    private const string UninstallerFileName = "Uninstall WindowTabs.exe";
    private const string PayloadResource = "WindowTabs.Payload.exe";
    private const string LicenseResource = "WindowTabs.LICENSE";
    private const string UninstallRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WindowTabsWorkspaceEdition";

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static string Version
    {
        get
        {
            object[] attributes = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
            return attributes.Length == 0 ? "0.0.0" : ((AssemblyInformationalVersionAttribute)attributes[0]).InformationalVersion;
        }
    }

    private static string InstallRoot
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", ProductName); }
    }

    private static string StartMenuShortcut
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ProductName + ".lnk"); }
    }

    private static string Text(string en, string zh, string ja, string ar, string ko, string it)
    {
        string language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
        if (language == "zh") return zh;
        if (language == "ja") return ja;
        if (language == "ar") return ar;
        if (language == "ko") return ko;
        if (language == "it") return it;
        return en;
    }

    private static string Title
    {
        get { return Text(ProductName + " Setup", ProductName + " 安装程序", ProductName + " セットアップ", "إعداد " + ProductName, ProductName + " 설치", "Installazione di " + ProductName); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        SetErrorMode(0x0001u | 0x0002u);
        try
        {
            if (args.Length >= 2 && args[0] == "--verify") return VerifyPackage(args[1]);
            if (args.Length >= 3 && args[0] == "--test-install") return TestInstall(args[1], args[2]);
            if (args.Length >= 3 && args[0] == "--test-uninstall") return TestUninstall(args[1], args[2]);
            if (args.Length == 1 && args[0] == "--uninstall") return Uninstall();
            if (args.Length != 0) throw new ArgumentException("Unsupported installer arguments.");
            return Install();
        }
        catch (Exception error)
        {
            if (args.Length >= 2 && (args[0] == "--verify" || args[0] == "--test-install" || args[0] == "--test-uninstall"))
            {
                try { File.WriteAllText(args[args.Length - 1], "INSTALLER_PROBE_FAILED\r\n" + error); }
                catch (Exception) { }
                return 1;
            }
            MessageBox.Show(
                Text("Setup failed:\r\n", "安装失败：\r\n", "セットアップに失敗しました:\r\n", "فشل الإعداد:\r\n", "설치 실패:\r\n", "Installazione non riuscita:\r\n") + error.Message,
                Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static int Install()
    {
        if (!HasNetFramework48())
        {
            MessageBox.Show(
                Text(".NET Framework 4.8 or later is required.", "需要 .NET Framework 4.8 或更高版本。", ".NET Framework 4.8 以降が必要です。", "يلزم توفر ‎.NET Framework 4.8‎ أو إصدار أحدث.", ".NET Framework 4.8 이상이 필요합니다.", "È richiesto .NET Framework 4.8 o successivo."),
                Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }

        string prompt = Text(
            "Install " + ProductName + " " + Version + " for the current user?\r\n\r\nLocation: ",
            "是否为当前用户安装 " + ProductName + " " + Version + "？\r\n\r\n位置：",
            ProductName + " " + Version + " を現在のユーザー用にインストールしますか？\r\n\r\n場所: ",
            "هل تريد تثبيت " + ProductName + " " + Version + " للمستخدم الحالي؟\r\n\r\nالموقع: ",
            "현재 사용자를 위해 " + ProductName + " " + Version + "을(를) 설치하시겠습니까?\r\n\r\n위치: ",
            "Installare " + ProductName + " " + Version + " per l’utente corrente?\r\n\r\nPercorso: ");
        if (MessageBox.Show(prompt + InstallRoot, Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 2;

        string applicationPath = Path.Combine(InstallRoot, ApplicationFileName);
        if (IsInstalledApplicationRunning(applicationPath))
        {
            MessageBox.Show(
                Text("WindowTabs is running. Exit it from the tray and run Setup again. No application was closed.", "WindowTabs 正在运行。请从托盘退出后重新运行安装程序。未关闭任何应用程序。", "WindowTabs が実行中です。トレイから終了して、セットアップを再実行してください。アプリケーションは閉じられていません。", "برنامج WindowTabs قيد التشغيل. قم بإنهائه من شريط النظام ثم شغّل الإعداد مرة أخرى. لم يتم إغلاق أي تطبيق.", "WindowTabs가 실행 중입니다. 트레이에서 종료한 후 설치 프로그램을 다시 실행하세요. 어떤 앱도 닫히지 않았습니다.", "WindowTabs è in esecuzione. Esci dall’icona nell’area di notifica e avvia nuovamente l’installer. Nessuna applicazione è stata chiusa."),
                Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 3;
        }

        InstallFiles(InstallRoot, true);
        MessageBox.Show(
            Text("Installation completed. Start WindowTabs from the Start menu.", "安装完成。请从“开始”菜单启动 WindowTabs。", "インストールが完了しました。スタート メニューから WindowTabs を起動してください。", "اكتمل التثبيت. شغّل WindowTabs من قائمة ابدأ.", "설치가 완료되었습니다. 시작 메뉴에서 WindowTabs를 실행하세요.", "Installazione completata. Avvia WindowTabs dal menu Start."),
            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    private static int Uninstall()
    {
        string applicationPath = Path.Combine(InstallRoot, ApplicationFileName);
        if (IsInstalledApplicationRunning(applicationPath))
        {
            MessageBox.Show(
                Text("WindowTabs is running. Exit it from the tray before uninstalling. No application was closed.", "WindowTabs 正在运行。卸载前请从托盘退出。未关闭任何应用程序。", "WindowTabs が実行中です。アンインストール前にトレイから終了してください。アプリケーションは閉じられていません。", "برنامج WindowTabs قيد التشغيل. قم بإنهائه من شريط النظام قبل إلغاء التثبيت. لم يتم إغلاق أي تطبيق.", "WindowTabs가 실행 중입니다. 제거하기 전에 트레이에서 종료하세요. 어떤 앱도 닫히지 않았습니다.", "WindowTabs è in esecuzione. Esci dall’icona nell’area di notifica prima di disinstallare. Nessuna applicazione è stata chiusa."),
                Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 3;
        }

        if (MessageBox.Show(
                Text("Remove " + ProductName + " for the current user? Settings and workspace data will be kept.", "是否为当前用户删除 " + ProductName + "？设置和工作区数据将保留。", "現在のユーザーから " + ProductName + " を削除しますか？設定とワークスペース データは保持されます。", "هل تريد إزالة " + ProductName + " للمستخدم الحالي؟ سيتم الاحتفاظ بالإعدادات وبيانات مساحات العمل.", "현재 사용자에서 " + ProductName + "을(를) 제거하시겠습니까? 설정과 작업 영역 데이터는 유지됩니다.", "Rimuovere " + ProductName + " per l’utente corrente? Le impostazioni e i dati dei workspace saranno conservati."),
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 2;

        RemoveShellIntegration();
        MessageBox.Show(
            Text("Uninstallation completed. Settings and workspace data were kept.", "卸载完成。设置和工作区数据已保留。", "アンインストールが完了しました。設定とワークスペース データは保持されています。", "اكتمل إلغاء التثبيت. تم الاحتفاظ بالإعدادات وبيانات مساحات العمل.", "제거가 완료되었습니다. 설정과 작업 영역 데이터는 유지되었습니다.", "Disinstallazione completata. Le impostazioni e i dati dei workspace sono stati conservati."),
            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        ScheduleDirectoryRemoval(InstallRoot);
        return 0;
    }

    private static void InstallFiles(string root, bool shellIntegration)
    {
        Directory.CreateDirectory(root);
        byte[] payload = ReadResource(PayloadResource);
        byte[] license = ReadResource(LicenseResource);
        WriteAtomic(Path.Combine(root, ApplicationFileName), payload);
        WriteAtomic(Path.Combine(root, "LICENSE.txt"), license);

        string currentInstaller = Path.GetFullPath(Application.ExecutablePath);
        string installedUninstaller = Path.Combine(root, UninstallerFileName);
        if (!string.Equals(currentInstaller, installedUninstaller, StringComparison.OrdinalIgnoreCase))
            WriteAtomic(installedUninstaller, File.ReadAllBytes(currentInstaller));

        if (!shellIntegration) return;
        CreateShortcut(StartMenuShortcut, Path.Combine(root, ApplicationFileName));
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegistryPath))
        {
            key.SetValue("DisplayName", ProductName, RegistryValueKind.String);
            key.SetValue("DisplayVersion", Version, RegistryValueKind.String);
            key.SetValue("Publisher", "WindowTabs contributors", RegistryValueKind.String);
            key.SetValue("InstallLocation", root, RegistryValueKind.String);
            key.SetValue("DisplayIcon", Path.Combine(root, ApplicationFileName) + ",0", RegistryValueKind.String);
            key.SetValue("UninstallString", "\"" + installedUninstaller + "\" --uninstall", RegistryValueKind.String);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            key.SetValue("EstimatedSize", (int)((new FileInfo(Path.Combine(root, ApplicationFileName)).Length + new FileInfo(installedUninstaller).Length) / 1024L), RegistryValueKind.DWord);
        }
    }

    private static int VerifyPackage(string reportPath)
    {
        byte[] payload = ReadResource(PayloadResource);
        byte[] license = ReadResource(LicenseResource);
        if (payload.Length < 1024 || payload[0] != (byte)'M' || payload[1] != (byte)'Z') throw new InvalidDataException("Embedded application is not a Windows executable.");
        if (license.Length < 100) throw new InvalidDataException("Embedded license is missing or empty.");
        string temporary = Path.Combine(Path.GetTempPath(), "WindowTabs-installer-verify-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            File.WriteAllBytes(temporary, payload);
            string productVersion = FileVersionInfo.GetVersionInfo(temporary).ProductVersion;
            if (string.IsNullOrWhiteSpace(productVersion) || !productVersion.StartsWith(Version, StringComparison.Ordinal))
                throw new InvalidDataException("Embedded application version " + productVersion + " does not match installer version " + Version + ".");
            WriteReport(reportPath, "INSTALLER_VERIFY_OK", Version, Sha256(payload), productVersion);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return 0;
    }

    private static int TestInstall(string root, string reportPath)
    {
        ValidateTestRoot(root);
        InstallFiles(root, false);
        byte[] expected = ReadResource(PayloadResource);
        byte[] installed = File.ReadAllBytes(Path.Combine(root, ApplicationFileName));
        if (!CryptographicEquals(expected, installed)) throw new InvalidDataException("Installed payload differs from the embedded application.");
        if (!File.Exists(Path.Combine(root, UninstallerFileName)) || !File.Exists(Path.Combine(root, "LICENSE.txt")))
            throw new InvalidDataException("Test installation is incomplete.");
        WriteReport(reportPath, "INSTALLER_TEST_INSTALL_OK", Version, Sha256(installed), root);
        return 0;
    }

    private static int TestUninstall(string root, string reportPath)
    {
        ValidateTestRoot(root);
        if (Directory.Exists(root)) Directory.Delete(root, true);
        if (Directory.Exists(root)) throw new IOException("Test installation directory remains after uninstall.");
        WriteReport(reportPath, "INSTALLER_TEST_UNINSTALL_OK", Version, root, "settings-preservation-not-applicable-to-isolated-root");
        return 0;
    }

    private static void ValidateTestRoot(string root)
    {
        string full = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(temporary, StringComparison.OrdinalIgnoreCase) || full.IndexOf("WindowTabs-installer-test-", StringComparison.OrdinalIgnoreCase) < 0)
            throw new InvalidOperationException("Test root is outside the dedicated temporary directory.");
    }

    private static bool HasNetFramework48()
    {
        using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
        {
            object value = key == null ? null : key.GetValue("Release");
            return value is int && (int)value >= 528040;
        }
    }

    private static bool IsInstalledApplicationRunning(string installedPath)
    {
        foreach (Process process in Process.GetProcessesByName("WindowTabs"))
        {
            try
            {
                string processPath = ReadProcessPath(process.Id);
                // Do not overwrite or uninstall while a same-name process cannot be identified.
                if (processPath == null || string.Equals(Path.GetFullPath(processPath), Path.GetFullPath(installedPath), StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { return true; }
            finally { process.Dispose(); }
        }
        return false;
    }

    private static string ReadProcessPath(int processId)
    {
        const uint ProcessQueryLimitedInformation = 0x1000u;
        IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            StringBuilder path = new StringBuilder(32768);
            uint length = (uint)path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath)
    {
        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) throw new InvalidOperationException("Windows Script Host is unavailable; the Start menu shortcut cannot be created.");
        object shell = null;
        object shortcut = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetPath) });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { ProductName });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void RemoveShellIntegration()
    {
        if (File.Exists(StartMenuShortcut)) File.Delete(StartMenuShortcut);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryPath, false);
    }

    private static void ScheduleDirectoryRemoval(string root)
    {
        string expected = Path.GetFullPath(InstallRoot).TrimEnd(Path.DirectorySeparatorChar);
        string actual = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Refusing to remove an unexpected installation directory.");
        string command = "/d /c choice /c Y /n /d Y /t 2 >nul & rmdir /s /q \"" + actual + "\"";
        ProcessStartInfo start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec"), command);
        start.CreateNoWindow = true;
        start.UseShellExecute = false;
        start.WindowStyle = ProcessWindowStyle.Hidden;
        Process process = Process.Start(start);
        if (process != null) process.Dispose();
    }

    private static byte[] ReadResource(string name)
    {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (stream == null) throw new InvalidDataException("Missing embedded resource: " + name);
            using (MemoryStream memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }
    }

    private static void WriteAtomic(string destination, byte[] data)
    {
        string temporary = destination + ".new-" + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture);
        string backup = destination + ".previous";
        File.WriteAllBytes(temporary, data);
        try
        {
            if (File.Exists(destination))
            {
                if (File.Exists(backup)) File.Delete(backup);
                File.Replace(temporary, destination, backup, true);
                if (File.Exists(backup)) File.Delete(backup);
            }
            else File.Move(temporary, destination);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static bool CryptographicEquals(byte[] left, byte[] right)
    {
        if (left.Length != right.Length) return false;
        int difference = 0;
        for (int index = 0; index < left.Length; index++) difference |= left[index] ^ right[index];
        return difference == 0;
    }

    private static string Sha256(byte[] data)
    {
        using (SHA256 algorithm = SHA256.Create())
        {
            return BitConverter.ToString(algorithm.ComputeHash(data)).Replace("-", string.Empty).ToLowerInvariant();
        }
    }

    private static void WriteReport(string path, params string[] lines)
    {
        string full = Path.GetFullPath(path);
        string parent = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.WriteAllLines(full, lines);
    }
}
