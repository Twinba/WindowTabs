using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;
using System.Management;
using System.Threading;
using System.Threading.Tasks;

namespace Bemo
{
    /// <summary>
    /// The command line a process was started with, read from its process environment block:
    /// what a grouping rule matches for an app that runs under a shared host, as Anki does under
    /// pythonw.exe. Null when the process cannot be read: gone, elevated above WindowTabs, or
    /// inaccessible. Cross-architecture reads prefer the process command-line information class;
    /// the local WMI provider remains a fail-closed fallback bound to process creation.
    /// </summary>
    public static class ProcessCommandLine
    {
        public sealed class Observation
        {
            public string CommandLine { get; }
            public string Status { get; }
            public long ProcessStartedUtcTicks { get; }
            internal Observation(string commandLine, string status, long started)
            { CommandLine = commandLine; Status = status; ProcessStartedUtcTicks = started; }
        }
        public sealed class EnvironmentObservation
        {
            private readonly Dictionary<string, string> values;
            public string Status { get; }
            public long ProcessStartedUtcTicks { get; }
            internal EnvironmentObservation(string status, long started, Dictionary<string, string> values)
            { Status = status; ProcessStartedUtcTicks = started; this.values = values; }
            public string Get(string name)
            {
                string value;
                return name != null && values != null && values.TryGetValue(name, out value) ? value : null;
            }
        }
        private static Observation Unavailable(string status) { return new Observation(null, status, 0); }
        private static EnvironmentObservation EnvironmentUnavailable(string status) { return new EnvironmentObservation(status, 0, null); }
        private static int providerBusy;
        private const int ProviderDeadlineMilliseconds = 2000;

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr Reserved1;
            public IntPtr PebBaseAddress;
            public IntPtr Reserved2a;
            public IntPtr Reserved2b;
            public IntPtr UniqueProcessId;
            public IntPtr Reserved3;
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr process, int informationClass, ref PROCESS_BASIC_INFORMATION information, int size, out int returned);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsWow64Process(IntPtr process, out bool wow64);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);
        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
        [DllImport("ntdll.dll")]
        private static extern int NtWow64QueryInformationProcess64(IntPtr process, int informationClass,
            ref PROCESS_BASIC_INFORMATION64 information, int size, out int returned);
        [DllImport("ntdll.dll")]
        private static extern int NtWow64ReadVirtualMemory64(IntPtr process, ulong address, byte[] buffer,
            ulong size, out ulong read);

        private const int PROCESS_QUERY_INFORMATION = 0x0400;
        private const int PROCESS_VM_READ = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_BASIC_INFORMATION64
        {
            public int ExitStatus, Reserved1;
            public ulong PebBaseAddress, AffinityMask;
            public int BasePriority, Reserved2;
            public ulong UniqueProcessId, InheritedFromUniqueProcessId;
        }

        public static string Read(int pid)
        { return ReadObserved(pid).CommandLine; }

        private static HashSet<string> RequestedNames(string[] names)
        {
            if (names == null || names.Length == 0) throw new ArgumentException("Environment variable names are required", "names");
            var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || name.IndexOf('=') >= 0 || name.IndexOf('\0') >= 0)
                    throw new ArgumentException("Invalid environment variable name", "names");
                requested.Add(name);
            }
            return requested;
        }

        private static EnvironmentObservation SelectEnvironment(string block, long started, HashSet<string> requested)
        {
            if (block == null) return EnvironmentUnavailable("environment-unavailable");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in block.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int separator = entry.IndexOf('=');
                if (separator <= 0) continue;
                string name = entry.Substring(0, separator);
                if (!requested.Contains(name)) continue;
                string value = entry.Substring(separator + 1);
                string previous;
                if (values.TryGetValue(name, out previous))
                {
                    if (!string.Equals(previous, value, StringComparison.Ordinal)) return EnvironmentUnavailable("environment-ambiguous");
                }
                else values.Add(name, value);
            }
            return new EnvironmentObservation("native-environment", started, values);
        }

        public static EnvironmentObservation ValidateEnvironmentObservation(int pid, long started, int observedPid,
            long observedStarted, string block, params string[] names)
        {
            var requested = RequestedNames(names);
            return pid > 0 && pid == observedPid && started > 0 && started == observedStarted
                ? SelectEnvironment(block, started, requested)
                : EnvironmentUnavailable("environment-identity-mismatch");
        }

        /// <summary>Read only explicitly requested variables; never expose the complete environment.</summary>
        public static EnvironmentObservation ReadEnvironmentObserved(int pid, params string[] names)
        {
            if (pid <= 0) return EnvironmentUnavailable("invalid-pid");
            var requested = RequestedNames(names);
            IntPtr process = WinBaseApi.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ | 0x100000, false, pid);
            if (process == IntPtr.Zero) return EnvironmentUnavailable("environment-access-denied");
            try
            {
                long created, exited, kernel, user;
                if (!GetProcessTimes(process, out created, out exited, out kernel, out user) || !Live(process, created))
                    return EnvironmentUnavailable("process-not-live");
                bool wow64;
                if (!IsWow64Process(process, out wow64)) return EnvironmentUnavailable("architecture-unavailable");
                bool target64 = Environment.Is64BitOperatingSystem && !wow64;
                string block = IntPtr.Size == 4 && target64 ? ReadEnvironment64(process) : ReadEnvironmentNative(process, wow64);
                if (!Live(process, created)) return EnvironmentUnavailable("process-identity-changed");
                return SelectEnvironment(block, DateTime.FromFileTimeUtc(created).Ticks, requested);
            }
            catch (Exception) { return EnvironmentUnavailable("environment-observation-failed"); }
            finally { WinBaseApi.CloseHandle(process); }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct UnicodeString
        {
            public ushort Length, MaximumLength;
            public IntPtr Buffer;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string name);
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int QueryInformation(IntPtr handle, int info, IntPtr buffer, int capacity, out int used);

        private static string ReadCommandLineInformation(IntPtr process)
        {
            var entry = GetProcAddress(GetModuleHandleW("ntdll.dll"), "NtQueryInformationProcess");
            if (entry == IntPtr.Zero) return null;
            var query = Marshal.GetDelegateForFunctionPointer<QueryInformation>(entry);
            int used;
            query(process, 60 /* ProcessCommandLineInformation */, IntPtr.Zero, 0, out used);
            int header = Marshal.SizeOf(typeof(UnicodeString));
            if (used < header || used > 1024 * 1024) return null;
            IntPtr buffer = Marshal.AllocHGlobal(used);
            try
            {
                int returned;
                if (query(process, 60, buffer, used, out returned) != 0 || returned < header || returned > used) return null;
                var text = Marshal.PtrToStructure<UnicodeString>(buffer);
                long offset = text.Buffer.ToInt64() - buffer.ToInt64();
                if ((text.Length & 1) != 0 || text.Length > text.MaximumLength ||
                    offset < header || (offset & 1) != 0 || offset > returned - text.MaximumLength) return null;
                return text.Length == 0 ? "" : Marshal.PtrToStringUni(text.Buffer, text.Length / 2);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        // Optional Windows information class. Accept only the exact observed image as a
        // single argument. Never expose an outside process's arguments to callers or logs.
        public static bool ConfirmsImageOnly(int pid, long startedUtcTicks, string image)
        {
            if (pid <= 0 || startedUtcTicks <= 0 || string.IsNullOrEmpty(image) || image.Length > 32767 || image.IndexOf('"') >= 0)
                return false;
            IntPtr process = WinBaseApi.OpenProcess(0x1000 | 0x100000, false, pid);
            if (process == IntPtr.Zero) return false;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                long created = new DateTime(startedUtcTicks, DateTimeKind.Utc).ToFileTimeUtc();
                if (!Live(process, created)) return false;
                var entry = GetProcAddress(GetModuleHandleW("ntdll.dll"), "NtQueryInformationProcess");
                if (entry == IntPtr.Zero) return false;
                var query = Marshal.GetDelegateForFunctionPointer<QueryInformation>(entry);
                int header = Marshal.SizeOf(typeof(UnicodeString));
                // Allow the quoted image, terminator and native alignment only.
                int capacity = header + ((2 * (image.Length + 3) + 7) & ~7);
                buffer = Marshal.AllocHGlobal(capacity);
                int used;
                if (query(process, 60 /* ProcessCommandLineInformation */, buffer, capacity, out used) != 0 ||
                    used < header || used > capacity) return false;
                var text = Marshal.PtrToStructure<UnicodeString>(buffer);
                long offset = text.Buffer.ToInt64() - buffer.ToInt64();
                if (text.Length == 0 || (text.Length & 1) != 0 || text.Length > text.MaximumLength ||
                    offset < header || (offset & 1) != 0 || offset > used - text.MaximumLength) return false;
                int characters = text.Length / 2;
                bool quoted = characters == image.Length + 2;
                if (quoted)
                {
                    if (Marshal.ReadInt16(text.Buffer) != '"' || Marshal.ReadInt16(text.Buffer, text.Length - 2) != '"')
                        return false;
                }
                else if (characters != image.Length || image.IndexOfAny(new[] { ' ', '\t' }) >= 0) return false;
                for (int index = 0; index < image.Length; index++)
                {
                    int position = 2 * (index + (quoted ? 1 : 0));
                    if ((char)Marshal.ReadInt16(text.Buffer, position) != image[index]) return false;
                }
                return Live(process, created);
            }
            catch (Exception) { return false; }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                WinBaseApi.CloseHandle(process);
            }
        }

        private static bool Live(IntPtr process, long expectedCreation)
        {
            long created, exited, kernel, user;
            return WaitForSingleObject(process, 0) == 258 &&
                GetProcessTimes(process, out created, out exited, out kernel, out user) && created == expectedCreation;
        }

        public static Observation ReadObserved(int pid)
        {
            if (pid <= 0) return Unavailable("invalid-pid");
            // Keep the original kernel process object alive throughout any provider lookup.
            IntPtr process = WinBaseApi.OpenProcess(0x1000 | 0x100000, false, pid);
            if (process == IntPtr.Zero) return Unavailable("process-access-denied");
            try
            {
                long created, exited, kernel, user;
                if (!GetProcessTimes(process, out created, out exited, out kernel, out user) || !Live(process, created))
                    return Unavailable("process-not-live");
                bool wow64;
                if (!IsWow64Process(process, out wow64)) return Unavailable("architecture-unavailable");
                bool target64 = Environment.Is64BitOperatingSystem && !wow64;
                long started = DateTime.FromFileTimeUtc(created).Ticks;
                string direct = ReadCommandLineInformation(process);
                string native = direct ?? (target64 == Environment.Is64BitProcess ? ReadNative(pid) : null);
                Observation result = native == null ? ReadProvider(pid, started) : new Observation(native, direct == null ? "native" : "native-query", started);
                return Live(process, created) ? result : Unavailable("process-identity-changed");
            }
            catch (Exception) { return Unavailable("process-observation-failed"); }
            finally { WinBaseApi.CloseHandle(process); }
        }

        /// <summary>Compare at WMI's declared microsecond precision, never with a time tolerance.</summary>
        public static Observation ValidateProviderObservation(int pid, long started, int observedPid, long observedStarted, string commandLine)
        {
            if (pid <= 0 || pid != observedPid || started <= 0 || observedStarted <= 0 || started / 10 != observedStarted / 10)
                return Unavailable("provider-identity-mismatch");
            return string.IsNullOrWhiteSpace(commandLine) ? Unavailable("provider-command-unavailable") : new Observation(commandLine, "wmi", started);
        }

        private static Observation ReadProvider(int pid, long started)
        {
            // A stuck provider leaves at most one background lookup; subsequent calls fail closed.
            if (Interlocked.CompareExchange(ref providerBusy, 1, 0) != 0) return Unavailable("provider-busy");
            var query = Task.Run(() =>
            {
                try { return QueryProvider(pid, started); }
                catch (Exception error) { return Unavailable("provider-" + error.GetType().Name + "-" + error.HResult.ToString("X8", CultureInfo.InvariantCulture)); }
                finally { Interlocked.Exchange(ref providerBusy, 0); }
            });
            return query.Wait(ProviderDeadlineMilliseconds) ? query.Result : Unavailable("provider-deadline");
        }

        private static Observation QueryProvider(int pid, long started)
        {
            var options = new EnumerationOptions { ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromMilliseconds(ProviderDeadlineMilliseconds) };
            using (var searcher = new ManagementObjectSearcher(@"\\.\root\cimv2",
                "SELECT ProcessId,CreationDate,CommandLine FROM Win32_Process WHERE ProcessId=" + pid.ToString(CultureInfo.InvariantCulture), options))
            using (var rows = searcher.Get())
            {
                Observation result = null;
                foreach (ManagementObject row in rows)
                using (row)
                {
                    if (result != null) return Unavailable("provider-ambiguous");
                    string date = row["CreationDate"] as string;
                    if (date == null || date.Length != 25 || date.IndexOf('*') >= 0 || date[14] != '.' || (date[21] != '+' && date[21] != '-'))
                        return Unavailable("provider-creation-unavailable");
                    long ticks = ManagementDateTimeConverter.ToDateTime(date).ToUniversalTime().Ticks;
                    result = ValidateProviderObservation(pid, started, Convert.ToInt32(row["ProcessId"], CultureInfo.InvariantCulture), ticks, row["CommandLine"] as string);
                }
                return result ?? Unavailable("provider-process-missing");
            }
        }

        private static string ReadNative(int pid)
        {
            IntPtr process = WinBaseApi.OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                // A 32-bit reader is shown a 64-bit process through a WOW64 view that is not its own.
                if (IntPtr.Size == 4 && Environment.Is64BitOperatingSystem && IsWow64Process(process, out bool wow64) && !wow64) return null;
                var information = new PROCESS_BASIC_INFORMATION();
                int returned;
                if (NtQueryInformationProcess(process, 0, ref information, Marshal.SizeOf(information), out returned) != 0 || information.PebBaseAddress == IntPtr.Zero) return null;
                // PEB.ProcessParameters, then RTL_USER_PROCESS_PARAMETERS.CommandLine, a UNICODE_STRING.
                int parametersOffset = IntPtr.Size == 8 ? 0x20 : 0x10;
                int commandLineOffset = IntPtr.Size == 8 ? 0x70 : 0x40;
                IntPtr parameters = ReadPointer(process, information.PebBaseAddress + parametersOffset);
                if (parameters == IntPtr.Zero) return null;
                byte[] unicodeString = ReadBytes(process, parameters + commandLineOffset, IntPtr.Size == 8 ? 16 : 8);
                if (unicodeString == null) return null;
                int length = BitConverter.ToUInt16(unicodeString, 0);
                IntPtr buffer = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(unicodeString, 8) : (IntPtr)BitConverter.ToInt32(unicodeString, 4);
                if (length == 0 || buffer == IntPtr.Zero) return "";
                byte[] text = ReadBytes(process, buffer, length);
                return text == null ? null : Encoding.Unicode.GetString(text);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                WinBaseApi.CloseHandle(process);
            }
        }

        private static string DecodeEnvironment(Func<int, byte[]> read)
        {
            const int chunkSize = 4096;
            const int maximum = 128 * 1024;
            var bytes = new List<byte>(chunkSize);
            for (int offset = 0; offset < maximum; offset += chunkSize)
            {
                byte[] chunk = read(offset);
                if (chunk == null || chunk.Length != chunkSize) return null;
                int prior = bytes.Count;
                bytes.AddRange(chunk);
                int start = Math.Max(0, prior - 2);
                if ((start & 1) != 0) start++;
                for (int index = start; index + 3 < bytes.Count; index += 2)
                    if (bytes[index] == 0 && bytes[index + 1] == 0 && bytes[index + 2] == 0 && bytes[index + 3] == 0)
                        return Encoding.Unicode.GetString(bytes.ToArray(), 0, index);
            }
            return null;
        }

        private static string ReadEnvironmentNative(IntPtr process, bool targetWow64)
        {
            ulong peb;
            int pointerSize;
            if (IntPtr.Size == 8 && targetWow64)
            {
                IntPtr storage = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    int used;
                    var query = Marshal.GetDelegateForFunctionPointer<QueryInformation>(GetProcAddress(GetModuleHandleW("ntdll.dll"), "NtQueryInformationProcess"));
                    if (query(process, 26 /* ProcessWow64Information */, storage, IntPtr.Size, out used) != 0 || used != IntPtr.Size) return null;
                    peb = (ulong)Marshal.ReadInt64(storage);
                    pointerSize = 4;
                }
                finally { Marshal.FreeHGlobal(storage); }
            }
            else
            {
                var information = new PROCESS_BASIC_INFORMATION();
                int returned;
                if (NtQueryInformationProcess(process, 0, ref information, Marshal.SizeOf(information), out returned) != 0 || information.PebBaseAddress == IntPtr.Zero) return null;
                peb = unchecked((ulong)information.PebBaseAddress.ToInt64());
                pointerSize = IntPtr.Size;
            }
            int parametersOffset = pointerSize == 8 ? 0x20 : 0x10;
            byte[] parameterBytes = ReadBytes(process, new IntPtr(unchecked((long)(peb + (uint)parametersOffset))), pointerSize);
            if (parameterBytes == null) return null;
            ulong parameters = pointerSize == 8 ? BitConverter.ToUInt64(parameterBytes, 0) : BitConverter.ToUInt32(parameterBytes, 0);
            int environmentOffset = pointerSize == 8 ? 0x80 : 0x48;
            byte[] environmentBytes = ReadBytes(process, new IntPtr(unchecked((long)(parameters + (uint)environmentOffset))), pointerSize);
            if (environmentBytes == null) return null;
            ulong environment = pointerSize == 8 ? BitConverter.ToUInt64(environmentBytes, 0) : BitConverter.ToUInt32(environmentBytes, 0);
            if (environment == 0) return null;
            return DecodeEnvironment(offset => ReadBytes(process, new IntPtr(unchecked((long)(environment + (uint)offset))), 4096));
        }

        private static byte[] ReadWow64Bytes(IntPtr process, ulong address, int size)
        {
            var buffer = new byte[size];
            ulong read;
            return NtWow64ReadVirtualMemory64(process, address, buffer, (ulong)size, out read) == 0 && read == (ulong)size ? buffer : null;
        }

        private static string ReadEnvironment64(IntPtr process)
        {
            var information = new PROCESS_BASIC_INFORMATION64();
            int returned;
            if (NtWow64QueryInformationProcess64(process, 0, ref information, Marshal.SizeOf(information), out returned) != 0 ||
                returned < Marshal.SizeOf(information) || information.PebBaseAddress == 0) return null;
            byte[] parameterBytes = ReadWow64Bytes(process, information.PebBaseAddress + 0x20, 8);
            if (parameterBytes == null) return null;
            ulong parameters = BitConverter.ToUInt64(parameterBytes, 0);
            byte[] environmentBytes = ReadWow64Bytes(process, parameters + 0x80, 8);
            if (environmentBytes == null) return null;
            ulong environment = BitConverter.ToUInt64(environmentBytes, 0);
            if (environment == 0) return null;
            return DecodeEnvironment(offset => ReadWow64Bytes(process, environment + (uint)offset, 4096));
        }

        private static byte[] ReadBytes(IntPtr process, IntPtr address, int size)
        {
            var buffer = new byte[size];
            IntPtr read;
            return ReadProcessMemory(process, address, buffer, (IntPtr)size, out read) && read == (IntPtr)size ? buffer : null;
        }

        private static IntPtr ReadPointer(IntPtr process, IntPtr address)
        {
            byte[] bytes = ReadBytes(process, address, IntPtr.Size);
            if (bytes == null) return IntPtr.Zero;
            return IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(bytes, 0) : (IntPtr)BitConverter.ToInt32(bytes, 0);
        }
    }
}
