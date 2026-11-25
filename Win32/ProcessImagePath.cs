using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Bemo
{
    /// <summary>Read an executable image using query-limited rights, without memory access.</summary>
    public static class ProcessImagePath
    {
        public sealed class Observation
        {
            public string Image { get; }
            public string LookupPath { get; }
            public long ProcessStartedUtcTicks { get; }
            public string Status { get; }
            internal Observation(string image, long started, string status, string lookup = null)
            { Image = image; LookupPath = lookup; ProcessStartedUtcTicks = started; Status = status; }
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref uint count);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

        /// <summary>For observed native images only; never rewrite configured launch paths.</summary>
        public static string LookupForImage(string image, bool wow64Reader, string windows)
        {
            if (!wow64Reader || string.IsNullOrEmpty(image)) return image;
            string root = windows.TrimEnd('\\');
            string prefix = root + @"\System32\";
            string normal = image.StartsWith(@"\\?\", StringComparison.Ordinal) ? image.Substring(4) : image;
            return normal.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? root + @"\Sysnative\" + normal.Substring(prefix.Length) : image;
        }

        public static Observation Read(int pid)
        {
            if (pid <= 0) return new Observation(null, 0, "image-invalid-pid");
            IntPtr process = WinBaseApi.OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return new Observation(null, 0, "image-access-denied");
            try
            {
                long created, exited, kernel, user;
                if (!GetProcessTimes(process, out created, out exited, out kernel, out user) || exited != 0)
                    return new Observation(null, 0, "image-process-unavailable");
                var path = new StringBuilder(32768);
                uint count = (uint)path.Capacity;
                if (!QueryFullProcessImageNameW(process, 0, path, ref count) || count == 0 || count >= path.Capacity)
                    return new Observation(null, 0, "image-query-unavailable");
                long after;
                if (!GetProcessTimes(process, out after, out exited, out kernel, out user) || exited != 0 || after != created)
                    return new Observation(null, 0, "image-process-changed");
                string image = path.ToString();
                string lookup = LookupForImage(image, Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess,
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                return new Observation(image, DateTime.FromFileTimeUtc(created).Ticks, "image-query-limited", lookup);
            }
            catch (Exception) { return new Observation(null, 0, "image-observation-failed"); }
            finally { WinBaseApi.CloseHandle(process); }
        }
    }
}
