using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace OmenSuperHub.Control {
  internal sealed class BoundedLog {
    internal const int MaxBytes = 2 * 1024 * 1024, MaxRecordBytes = 64 * 1024, Capacity = 256, MaxBackupFiles = 3;
    internal const string HeaderBegin = "===== OmenSuperHub Hardware Info Begin =====";
    internal const string HeaderEnd = "===== OmenSuperHub Hardware Info End =====";
    private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
    private readonly object gate = new object();
    private readonly Dictionary<string, long> seen = new Dictionary<string, long>();
    private readonly string path;
    private readonly IClock clock;
    private readonly Action<string> console;
    private readonly Action<string, byte[]> append;
    private readonly int maxBytes;
    private readonly int maxBackups;
    private long fileRetryAt;
    private byte[] pending;
    private string startupHeader = "";
    internal int KeyCount { get { lock (gate) return seen.Count; } }
    internal BoundedLog(string path, IClock clock, Action<string> console, Action<string, byte[]> append = null,
      int maxBytes = MaxBytes, int maxBackups = MaxBackupFiles) {
      this.path = path; this.clock = clock; this.console = console; this.append = append ?? Append;
      this.maxBytes = Math.Max(256, maxBytes);
      this.maxBackups = Math.Max(1, maxBackups);
    }
    internal void UpdateStartupHeader(IEnumerable<KeyValuePair<string, string>> entries) {
      lock (gate) {
        try {
          string newHeader = BuildStartupHeader(entries);
          startupHeader = newHeader;
          string existingBody = "";
          if (File.Exists(path)) {
            long existingLength = new FileInfo(path).Length;
            if (existingLength > maxBytes) {
              RotateFile(writeHeader: false);
            } else {
              string existingContent = File.ReadAllText(path, Utf8NoBom);
              existingBody = RemoveExistingHeader(existingContent);
            }
          }
          string newContent = newHeader + existingBody;
          if (existingBody.Length > 0 && Utf8NoBom.GetByteCount(newContent) > maxBytes) {
            RotateFile(writeHeader: false);
            newContent = newHeader;
          }
          File.WriteAllText(path, newContent, Utf8NoBom);
        } catch (Exception ex) {
          try { Debug.WriteLine("UpdateStartupHeader failed: " + ex.Message); } catch { }
        }
      }
    }
    internal void Write(string level, string message, string id = null) {
      lock (gate) {
        long now = clock.Milliseconds;
        string key = level + ":" + (id ?? message ?? "");
        long previous;
        bool suppressed = seen.TryGetValue(key, out previous) && now - previous < 30000;
        byte[] bytes = null;
        if (!suppressed) {
          foreach (string old in seen.Where(x => now - x.Value >= 30000).Select(x => x.Key).ToArray()) seen.Remove(old);
          if (seen.Count >= Capacity) seen.Remove(seen.OrderBy(x => x.Value).First().Key);
          seen[key] = now;
          bytes = EncodeRecord(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + level + "] " + message);
          try { console(Utf8NoBom.GetString(bytes).TrimEnd('\r', '\n')); } catch { }
        }
        if (bytes != null) pending = bytes; // One bounded retry record, never a growing I/O queue.
        if (pending == null || now < fileRetryAt) return;
        try {
          Rotate(pending.Length); append(path, pending); pending = null; fileRetryAt = 0;
        } catch (Exception ex) {
          fileRetryAt = now + 30000;
          try { Debug.WriteLine("Log file unavailable: " + ex.Message); } catch { }
        }
      }
    }
    private static byte[] EncodeRecord(string line) {
      const string marker = " ... [truncated]\r\n";
      int budget = MaxRecordBytes - Utf8NoBom.GetByteCount(marker);
      if (Utf8NoBom.GetByteCount(line + Environment.NewLine) <= MaxRecordBytes)
        return Utf8NoBom.GetBytes(line + Environment.NewLine);
      byte[] buffer = new byte[budget];
      int charsUsed, bytesUsed; bool completed;
      Utf8NoBom.GetEncoder().Convert(line.ToCharArray(), 0, line.Length, buffer, 0, budget, true,
        out charsUsed, out bytesUsed, out completed);
      return Utf8NoBom.GetBytes(Utf8NoBom.GetString(buffer, 0, bytesUsed) + marker);
    }
    private void Rotate(int incoming) {
      if (!File.Exists(path)) return;
      long length = new FileInfo(path).Length;
      if (length == 0 || length + incoming <= maxBytes) return;
      RotateFile(writeHeader: true);
    }
    private void RotateFile(bool writeHeader) {
      if (!File.Exists(path)) return;
      string oldestBackup = GetBackupPath(maxBackups);
      if (File.Exists(oldestBackup)) File.Delete(oldestBackup);
      for (int index = maxBackups - 1; index >= 1; index--) {
        string source = GetBackupPath(index);
        if (!File.Exists(source)) continue;
        string destination = GetBackupPath(index + 1);
        if (File.Exists(destination)) File.Delete(destination);
        File.Move(source, destination);
      }
      string firstBackup = GetBackupPath(1);
      if (File.Exists(firstBackup)) File.Delete(firstBackup);
      File.Move(path, firstBackup);
      if (writeHeader && !string.IsNullOrEmpty(startupHeader))
        File.WriteAllText(path, startupHeader, Utf8NoBom);
    }
    private string GetBackupPath(int index) {
      string directory = Path.GetDirectoryName(path) ?? "";
      string baseName = Path.GetFileNameWithoutExtension(path);
      string extension = Path.GetExtension(path);
      if (string.IsNullOrEmpty(extension)) extension = ".log";
      return Path.Combine(directory, $"{baseName}.{index}{extension}");
    }
    private static string BuildStartupHeader(IEnumerable<KeyValuePair<string, string>> entries) {
      var builder = new StringBuilder();
      builder.Append(HeaderBegin).Append(Environment.NewLine);
      builder.Append("Updated=").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append(Environment.NewLine);
      if (entries != null) {
        foreach (var entry in entries) {
          string key = NormalizeHeaderText(entry.Key);
          if (key.Length == 0) continue;
          builder.Append(key).Append('=').Append(NormalizeHeaderText(entry.Value)).Append(Environment.NewLine);
        }
      }
      builder.Append(HeaderEnd).Append(Environment.NewLine);
      return builder.ToString();
    }
    private static string NormalizeHeaderText(string value) {
      if (string.IsNullOrWhiteSpace(value)) return "Unknown";
      return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
    private static string RemoveExistingHeader(string content) {
      if (string.IsNullOrEmpty(content)) return "";
      while (content.StartsWith(HeaderBegin, StringComparison.Ordinal)) {
        int endIndex = content.IndexOf(HeaderEnd, StringComparison.Ordinal);
        if (endIndex < 0) break;
        endIndex += HeaderEnd.Length;
        while (endIndex < content.Length && (content[endIndex] == '\r' || content[endIndex] == '\n'))
          endIndex++;
        content = content.Substring(endIndex);
      }
      return content;
    }
    private static void Append(string path, byte[] bytes) {
      using (var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
        stream.Write(bytes, 0, bytes.Length);
    }
  }
}
