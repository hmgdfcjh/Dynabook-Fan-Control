using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace DynabookFan
{
    // Local, best effort. Disk access must never block sampling or a watchdog heartbeat.
    internal static class Diagnostics
    {
        private static readonly Queue<string> pending = new Queue<string>();
        private static volatile bool enabled;
        private static bool draining;
        internal const int MaxBytes = 128 * 1024;

        internal static void Enable() { enabled = true; }

        internal static void Record(string message)
        {
            if (!enabled || String.IsNullOrEmpty(message)) return;
            string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)
                + " " + message.Substring(0, Math.Min(640, message.Length)).Replace('\r', ' ').Replace('\n', ' ');
            lock (pending)
            {
                if (pending.Count >= 32) pending.Dequeue();
                pending.Enqueue(line);
                if (draining) return;
                try { draining = ThreadPool.QueueUserWorkItem(Drain); }
                catch (Exception) { draining = false; }
            }
        }

        private static void Drain(object unused)
        {
            while (true)
            {
                string line;
                lock (pending)
                {
                    if (pending.Count == 0) { draining = false; return; }
                    line = pending.Dequeue();
                }
                try
                {
                    string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (String.IsNullOrEmpty(root)) continue;
                    string folder = Path.Combine(root, "DynabookFanControl");
                    if ((Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    string file = Path.Combine(folder, "diagnostics.log");
                    if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                    using (var output = new FileStream(file, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                        Append(output, line);
                }
                catch (Exception) { /* An unavailable log is never a control failure. */ }
            }
        }

        internal static void Append(Stream output, string line)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
            if (output.Length + bytes.Length > MaxBytes) output.SetLength(0);
            output.Seek(0, SeekOrigin.End);
            output.Write(bytes, 0, bytes.Length);
        }
    }
}
