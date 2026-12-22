using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DualSenseHaptics.Core
{
    /// <summary>
    /// One line of the local event log. Holds game events, chosen effects, calls sent to the
    /// controller and errors. Never holds keys unrelated to the game, screen, audio or device identifiers.
    /// </summary>
    public struct HapticLogRecord
    {
        /// <summary>Seconds since the session started.</summary>
        public double T;
        /// <summary>session | event | effect | output | state | error</summary>
        public string Type;
        public string Name;
        public string? Text;
        public string? Status;
        public long Contact;
        public float A;
        public float B;
        public float C;
        public int Arg;
        public bool Sim;

        public const string TypeSession = "session";
        public const string TypeEvent = "event";
        public const string TypeEffect = "effect";
        public const string TypeOutput = "output";
        public const string TypeState = "state";
        public const string TypeError = "error";

        public string ToJson()
        {
            StringBuilder sb = new StringBuilder(96);
            sb.Append("{\"t\":").Append(T.ToString("0.####", CultureInfo.InvariantCulture));
            sb.Append(",\"type\":"); JsonLine.AppendString(sb, Type ?? "");
            sb.Append(",\"name\":"); JsonLine.AppendString(sb, Name ?? "");
            if (Status != null) { sb.Append(",\"status\":"); JsonLine.AppendString(sb, Status); }
            if (Contact != 0) sb.Append(",\"contact\":").Append(Contact.ToString(CultureInfo.InvariantCulture));
            if (A != 0f) sb.Append(",\"a\":").Append(Num(A));
            if (B != 0f) sb.Append(",\"b\":").Append(Num(B));
            if (C != 0f) sb.Append(",\"c\":").Append(Num(C));
            if (Arg != 0) sb.Append(",\"arg\":").Append(Arg.ToString(CultureInfo.InvariantCulture));
            if (Sim) sb.Append(",\"sim\":true");
            if (Text != null) { sb.Append(",\"text\":"); JsonLine.AppendString(sb, Text); }
            sb.Append('}');
            return sb.ToString();
        }

        private static string Num(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "0";
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        public static bool TryParse(string line, out HapticLogRecord record)
        {
            record = default(HapticLogRecord);
            Dictionary<string, object?>? d = JsonLine.Parse(line);
            if (d == null) return false;
            object? v;
            if (!d.TryGetValue("type", out v) || !(v is string)) return false;
            record.Type = (string)v;
            record.Name = d.TryGetValue("name", out v) && v is string ? (string)v : "";
            record.T = Number(d, "t");
            record.Status = d.TryGetValue("status", out v) ? v as string : null;
            record.Text = d.TryGetValue("text", out v) ? v as string : null;
            record.Contact = d.TryGetValue("contact", out v) && v is long ? (long)v : (long)Number(d, "contact");
            record.A = (float)Number(d, "a");
            record.B = (float)Number(d, "b");
            record.C = (float)Number(d, "c");
            record.Arg = (int)Number(d, "arg");
            record.Sim = d.TryGetValue("sim", out v) && v is bool && (bool)v;
            return true;
        }

        private static double Number(Dictionary<string, object?> d, string key)
        {
            object? v;
            if (!d.TryGetValue(key, out v)) return 0.0;
            if (v is double) return (double)v;
            return v is long ? (double)(long)v : 0.0;
        }
    }

    public interface IHapticLog
    {
        bool Enabled { get; }
        void Write(HapticLogRecord record);
        void Flush();
    }

    public sealed class NullHapticLog : IHapticLog
    {
        public static readonly NullHapticLog Instance = new NullHapticLog();
        public bool Enabled { get { return false; } }
        public void Write(HapticLogRecord record) { }
        public void Flush() { }
    }

    /// <summary>Keeps records in memory. For tests and replays.</summary>
    public sealed class MemoryHapticLog : IHapticLog
    {
        public readonly List<HapticLogRecord> Records = new List<HapticLogRecord>();
        public bool Enabled { get { return true; } }
        public void Write(HapticLogRecord record) { Records.Add(record); }
        public void Flush() { }

        public List<HapticLogRecord> OfType(string type)
        {
            List<HapticLogRecord> list = new List<HapticLogRecord>();
            for (int i = 0; i < Records.Count; i++)
            {
                if (Records[i].Type == type) list.Add(Records[i]);
            }
            return list;
        }
    }

    /// <summary>
    /// Writes one JSON object per line. Buffered: writing a record never waits on the disk,
    /// the buffer is flushed every couple of seconds of logged time and on <see cref="Flush"/>.
    /// Stops at a size limit so a long session cannot fill the disk. Never throws.
    /// </summary>
    public sealed class JsonlHapticLog : IHapticLog, IDisposable
    {
        private TextWriter? _writer;
        private readonly long _maxChars;
        private long _written;
        private bool _truncated;
        private bool _dirty;
        private double _lastFlushT;

        public JsonlHapticLog(TextWriter writer, long maxChars = 8L * 1024L * 1024L)
        {
            _writer = writer;
            _maxChars = maxChars < 1024 ? 1024 : maxChars;
        }

        /// <summary>Opens <paramref name="path"/>, keeping the previous session as "*.prev".</summary>
        public static JsonlHapticLog? TryCreateFile(string path, long maxChars = 8L * 1024L * 1024L)
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(path))
                {
                    string prev = path + ".prev";
                    try
                    {
                        if (File.Exists(prev)) File.Delete(prev);
                        File.Move(path, prev);
                    }
                    catch (Exception)
                    {
                        // Keeping the previous log is best effort.
                    }
                }
                StreamWriter sw = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false), 32 * 1024);
                sw.AutoFlush = false;
                return new JsonlHapticLog(sw, maxChars);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public bool Enabled { get { return _writer != null; } }

        public void Write(HapticLogRecord record)
        {
            TextWriter? w = _writer;
            if (w == null) return;
            try
            {
                if (_written >= _maxChars)
                {
                    if (!_truncated)
                    {
                        _truncated = true;
                        HapticLogRecord end = new HapticLogRecord { T = record.T, Type = HapticLogRecord.TypeState, Name = "log", Text = "size limit reached; logging stopped" };
                        w.WriteLine(end.ToJson());
                        w.Flush();
                    }
                    return;
                }
                string json = record.ToJson();
                w.WriteLine(json);
                _written += json.Length + 2;
                _dirty = true;
                if (record.T - _lastFlushT >= 2.0 || record.T < _lastFlushT)
                {
                    _lastFlushT = record.T;
                    _dirty = false;
                    w.Flush();
                }
            }
            catch (Exception)
            {
                Close();
            }
        }

        /// <summary>Writes what is buffered to the disk. Costs nothing when there is nothing new, so a host can call it on a timer.</summary>
        public void Flush()
        {
            if (!_dirty) return;
            _dirty = false;
            try
            {
                if (_writer != null) _writer.Flush();
            }
            catch (Exception)
            {
                Close();
            }
        }

        private void Close()
        {
            TextWriter? w = _writer;
            _writer = null;
            try
            {
                if (w != null) w.Dispose();
            }
            catch (Exception)
            {
                // Nothing left to do with a broken log.
            }
        }

        public void Dispose()
        {
            Flush();
            Close();
        }
    }

    /// <summary>Minimal reader/writer for flat JSON objects (strings, numbers, booleans, null).</summary>
    public static class JsonLine
    {
        private const long MaxExactInDouble = 1L << 53;

        public static void AppendString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        /// <summary>
        /// Parses one flat object. Returns null when the line is not one. Numbers come back as double,
        /// except whole numbers too large for a double to hold exactly (contact ids), which are long.
        /// </summary>
        public static Dictionary<string, object?>? Parse(string? line)
        {
            if (line == null) return null;
            int i = 0;
            SkipWs(line, ref i);
            if (i >= line.Length || line[i] != '{') return null;
            i++;
            Dictionary<string, object?> result = new Dictionary<string, object?>(StringComparer.Ordinal);
            SkipWs(line, ref i);
            if (i < line.Length && line[i] == '}') return result;
            while (i < line.Length)
            {
                SkipWs(line, ref i);
                string? key;
                if (!ReadString(line, ref i, out key) || key == null) return null;
                SkipWs(line, ref i);
                if (i >= line.Length || line[i] != ':') return null;
                i++;
                SkipWs(line, ref i);
                object? value;
                if (!ReadValue(line, ref i, out value)) return null;
                result[key] = value;
                SkipWs(line, ref i);
                if (i >= line.Length) return null;
                if (line[i] == ',') { i++; continue; }
                if (line[i] == '}') return result;
                return null;
            }
            return null;
        }

        private static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n')) i++;
        }

        private static bool ReadValue(string s, ref int i, out object? value)
        {
            value = null;
            if (i >= s.Length) return false;
            char c = s[i];
            if (c == '"')
            {
                string? str;
                if (!ReadString(s, ref i, out str)) return false;
                value = str;
                return true;
            }
            if (Match(s, ref i, "true")) { value = true; return true; }
            if (Match(s, ref i, "false")) { value = false; return true; }
            if (Match(s, ref i, "null")) { value = null; return true; }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            if (i == start) return false;
            string token = s.Substring(start, i - start);
            long whole;
            if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out whole) &&
                (whole > MaxExactInDouble || whole < -MaxExactInDouble))
            {
                value = whole;
                return true;
            }
            double number;
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
            value = number;
            return true;
        }

        private static bool Match(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) return false;
            i += word.Length;
            return true;
        }

        private static bool ReadString(string s, ref int i, out string? value)
        {
            value = null;
            if (i >= s.Length || s[i] != '"') return false;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"')
                {
                    value = sb.ToString();
                    return true;
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (i >= s.Length) return false;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) return false;
                        int code;
                        if (!int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return false;
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: return false;
                }
            }
            return false;
        }
    }
}
