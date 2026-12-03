using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TFVR.Server
{
    public enum LogLevel { Debug, Info, Warning, Error, Chat, Game }

    /// <summary>Thread-safe server log with pluggable sinks (console, file, Unity console, RCON listeners).</summary>
    public static class ServerLog
    {
        private static readonly object Gate = new object();
        private static readonly List<Action<LogLevel, string>> Sinks = new List<Action<LogLevel, string>>();
        private static StreamWriter fileWriter;
        private static string fileDate;
        private static string logDirectory;
        public static bool DebugEnabled;

        public static void AddSink(Action<LogLevel, string> sink) { lock (Gate) Sinks.Add(sink); }
        public static void RemoveSink(Action<LogLevel, string> sink) { lock (Gate) Sinks.Remove(sink); }

        /// <summary>Enables Source-style daily log files (logs/L20261202.log).</summary>
        public static void EnableFileLog(string directory)
        {
            lock (Gate)
            {
                logDirectory = directory;
                try { Directory.CreateDirectory(directory); }
                catch (Exception e) { Console.Error.WriteLine("Cannot create log directory: " + e.Message); logDirectory = null; }
            }
        }

        public static void DisableFileLog()
        {
            lock (Gate)
            {
                fileWriter?.Dispose();
                fileWriter = null;
                logDirectory = null;
            }
        }

        public static void Debug(string msg) { if (DebugEnabled) Write(LogLevel.Debug, msg); }
        public static void Info(string msg) => Write(LogLevel.Info, msg);
        public static void Warn(string msg) => Write(LogLevel.Warning, msg);
        public static void Error(string msg) => Write(LogLevel.Error, msg);
        public static void Chat(string msg) => Write(LogLevel.Chat, msg);
        public static void Game(string msg) => Write(LogLevel.Game, msg);

        public static void Write(LogLevel level, string msg)
        {
            Action<LogLevel, string>[] sinks;
            lock (Gate)
            {
                sinks = Sinks.ToArray();
                WriteFile(level, msg);
            }
            foreach (var s in sinks)
            {
                try { s(level, msg); }
                catch { /* a broken sink must never take the server down */ }
            }
        }

        private static void WriteFile(LogLevel level, string msg)
        {
            if (logDirectory == null) return;
            try
            {
                var now = DateTime.Now;
                var date = now.ToString("yyyyMMdd");
                if (fileWriter == null || date != fileDate)
                {
                    fileWriter?.Dispose();
                    fileDate = date;
                    fileWriter = new StreamWriter(Path.Combine(logDirectory, "L" + date + ".log"), true, new UTF8Encoding(false)) { AutoFlush = true };
                }
                fileWriter.WriteLine($"L {now:MM/dd/yyyy - HH:mm:ss}: [{level}] {msg}");
            }
            catch
            {
                // Disk full / permissions: keep serving.
            }
        }
    }
}
