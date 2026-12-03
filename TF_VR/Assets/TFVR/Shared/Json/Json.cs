// Small, dependency-free JSON DOM used for maps, configs and settings.
// Identical behaviour on the Unity client (incl. IL2CPP on Quest) and the .NET server.
// The parser is lenient for hand-written files: it accepts // and /* */ comments and trailing commas.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TFVR.Shared
{
    public enum JsonKind { Null, Bool, Number, String, Array, Object }

    public sealed class JsonValue
    {
        public static readonly JsonValue Null = new JsonValue(JsonKind.Null);

        public JsonKind Kind { get; private set; }
        private double number;
        private string text;
        private bool boolean;
        private List<JsonValue> items;
        private List<KeyValuePair<string, JsonValue>> members;
        private Dictionary<string, int> index;

        private JsonValue(JsonKind kind) { Kind = kind; }

        public static JsonValue NewObject() => new JsonValue(JsonKind.Object)
        { members = new List<KeyValuePair<string, JsonValue>>(), index = new Dictionary<string, int>(StringComparer.Ordinal) };
        public static JsonValue NewArray() => new JsonValue(JsonKind.Array) { items = new List<JsonValue>() };
        public static JsonValue From(string s) => s == null ? Null : new JsonValue(JsonKind.String) { text = s };
        public static JsonValue From(double d) => new JsonValue(JsonKind.Number) { number = d };
        public static JsonValue From(float f) => new JsonValue(JsonKind.Number) { number = Math.Round(f, 5) };
        public static JsonValue From(int i) => new JsonValue(JsonKind.Number) { number = i };
        public static JsonValue From(bool b) => new JsonValue(JsonKind.Bool) { boolean = b };

        public static JsonValue From(Vec3 v)
        {
            var a = NewArray();
            a.Add(From(v.x)); a.Add(From(v.y)); a.Add(From(v.z));
            return a;
        }

        public bool IsNull => Kind == JsonKind.Null;
        public bool IsObject => Kind == JsonKind.Object;
        public bool IsArray => Kind == JsonKind.Array;
        public int Count => Kind == JsonKind.Array ? items.Count : Kind == JsonKind.Object ? members.Count : 0;

        /// <summary>Object member lookup. Never returns null: missing members yield <see cref="Null"/>.</summary>
        public JsonValue this[string key]
        {
            get
            {
                if (Kind != JsonKind.Object || key == null) return Null;
                return index.TryGetValue(key, out var i) ? members[i].Value : Null;
            }
        }

        public JsonValue this[int i] => Kind == JsonKind.Array && i >= 0 && i < items.Count ? items[i] : Null;

        public bool Has(string key) => Kind == JsonKind.Object && index.ContainsKey(key);

        public IEnumerable<JsonValue> Items
        {
            get
            {
                if (Kind != JsonKind.Array) yield break;
                foreach (var v in items) yield return v;
            }
        }

        public IEnumerable<KeyValuePair<string, JsonValue>> Members
        {
            get
            {
                if (Kind != JsonKind.Object) yield break;
                foreach (var kv in members) yield return kv;
            }
        }

        public JsonValue Set(string key, JsonValue value)
        {
            if (Kind != JsonKind.Object) throw new InvalidOperationException("Not a JSON object");
            value ??= Null;
            if (index.TryGetValue(key, out var i)) members[i] = new KeyValuePair<string, JsonValue>(key, value);
            else { index[key] = members.Count; members.Add(new KeyValuePair<string, JsonValue>(key, value)); }
            return this;
        }

        public JsonValue Set(string key, string v) => Set(key, From(v));
        public JsonValue Set(string key, float v) => Set(key, From(v));
        public JsonValue Set(string key, int v) => Set(key, From(v));
        public JsonValue Set(string key, bool v) => Set(key, From(v));
        public JsonValue Set(string key, Vec3 v) => Set(key, From(v));

        public JsonValue Add(JsonValue value)
        {
            if (Kind != JsonKind.Array) throw new InvalidOperationException("Not a JSON array");
            items.Add(value ?? Null);
            return this;
        }

        public string AsString(string fallback = "")
        {
            switch (Kind)
            {
                case JsonKind.String: return text;
                case JsonKind.Number: return number.ToString(CultureInfo.InvariantCulture);
                case JsonKind.Bool: return boolean ? "true" : "false";
                default: return fallback;
            }
        }

        public double AsDouble(double fallback = 0)
        {
            switch (Kind)
            {
                case JsonKind.Number: return number;
                case JsonKind.Bool: return boolean ? 1 : 0;
                case JsonKind.String:
                    return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;
                default: return fallback;
            }
        }

        public float AsFloat(float fallback = 0) => (float)AsDouble(fallback);
        public int AsInt(int fallback = 0) => (int)Math.Round(AsDouble(fallback));

        public bool AsBool(bool fallback = false)
        {
            switch (Kind)
            {
                case JsonKind.Bool: return boolean;
                case JsonKind.Number: return Math.Abs(number) > double.Epsilon;
                case JsonKind.String:
                    var t = text.Trim().ToLowerInvariant();
                    if (t == "true" || t == "1" || t == "yes" || t == "on") return true;
                    if (t == "false" || t == "0" || t == "no" || t == "off") return false;
                    return fallback;
                default: return fallback;
            }
        }

        /// <summary>Reads [x,y,z] arrays or {"x":..,"y":..,"z":..} objects.</summary>
        public Vec3 AsVec3(Vec3 fallback)
        {
            if (Kind == JsonKind.Array && items.Count >= 3)
                return new Vec3(items[0].AsFloat(), items[1].AsFloat(), items[2].AsFloat());
            if (Kind == JsonKind.Object)
                return new Vec3(this["x"].AsFloat(fallback.x), this["y"].AsFloat(fallback.y), this["z"].AsFloat(fallback.z));
            if (Kind == JsonKind.Number) { var f = AsFloat(); return new Vec3(f, f, f); }
            return fallback;
        }

        public List<string> AsStringList()
        {
            var list = new List<string>();
            if (Kind == JsonKind.Array) foreach (var v in items) list.Add(v.AsString());
            else if (Kind == JsonKind.String) list.Add(text);
            return list;
        }

        public override string ToString() => ToJson(false);

        public string ToJson(bool pretty = true)
        {
            var sb = new StringBuilder(256);
            Write(sb, pretty, 0);
            return sb.ToString();
        }

        private void Write(StringBuilder sb, bool pretty, int depth)
        {
            switch (Kind)
            {
                case JsonKind.Null: sb.Append("null"); break;
                case JsonKind.Bool: sb.Append(boolean ? "true" : "false"); break;
                case JsonKind.Number:
                    if (double.IsNaN(number) || double.IsInfinity(number)) sb.Append('0');
                    else sb.Append(number.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case JsonKind.String: WriteString(sb, text); break;
                case JsonKind.Array:
                {
                    // Short arrays of scalars (vectors, colors) stay on one line for readability.
                    var inline = !pretty || items.Count <= 4 && items.TrueForAll(i => i.Kind != JsonKind.Array && i.Kind != JsonKind.Object);
                    sb.Append('[');
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (i > 0) sb.Append(inline && pretty ? ", " : ",");
                        if (!inline) NewLine(sb, depth + 1);
                        items[i].Write(sb, pretty, depth + 1);
                    }
                    if (!inline && items.Count > 0) NewLine(sb, depth);
                    sb.Append(']');
                    break;
                }
                case JsonKind.Object:
                {
                    var compact = pretty && depth > 0 && members.Count <= 8 && IsFlat();
                    sb.Append('{');
                    for (var i = 0; i < members.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (pretty && !compact) NewLine(sb, depth + 1);
                        else if (compact) sb.Append(' ');
                        WriteString(sb, members[i].Key);
                        sb.Append(pretty ? ": " : ":");
                        members[i].Value.Write(sb, pretty, depth + 1);
                    }
                    if (pretty && !compact && members.Count > 0) NewLine(sb, depth);
                    else if (compact && members.Count > 0) sb.Append(' ');
                    sb.Append('}');
                    break;
                }
            }
        }

        private bool IsFlat()
        {
            foreach (var kv in members)
            {
                var v = kv.Value;
                if (v.Kind == JsonKind.Object) return false;
                if (v.Kind == JsonKind.Array && (v.items.Count > 4 || !v.items.TrueForAll(i => i.Kind != JsonKind.Array && i.Kind != JsonKind.Object)))
                    return false;
            }
            return true;
        }

        private static void NewLine(StringBuilder sb, int depth)
        {
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static JsonValue Parse(string json)
        {
            if (json == null) throw new JsonException("Input is null", 0);
            var p = new Parser(json);
            var v = p.ParseValue();
            p.SkipWhitespace();
            if (!p.End) throw new JsonException("Unexpected trailing characters", p.Pos);
            return v;
        }

        public static bool TryParse(string json, out JsonValue value, out string error)
        {
            try { value = Parse(json); error = null; return true; }
            catch (JsonException e) { value = Null; error = e.Message; return false; }
        }

        private sealed class Parser
        {
            private readonly string s;
            public int Pos;
            private int depth;
            public Parser(string s) { this.s = s; }
            public bool End => Pos >= s.Length;

            public void SkipWhitespace()
            {
                while (Pos < s.Length)
                {
                    var c = s[Pos];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '﻿') { Pos++; continue; }
                    if (c == '/' && Pos + 1 < s.Length)
                    {
                        if (s[Pos + 1] == '/') { while (Pos < s.Length && s[Pos] != '\n') Pos++; continue; }
                        if (s[Pos + 1] == '*')
                        {
                            var end = s.IndexOf("*/", Pos + 2, StringComparison.Ordinal);
                            if (end < 0) throw new JsonException("Unterminated comment", Pos);
                            Pos = end + 2;
                            continue;
                        }
                    }
                    break;
                }
            }

            public JsonValue ParseValue()
            {
                SkipWhitespace();
                if (End) throw new JsonException("Unexpected end of input", Pos);
                var c = s[Pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return From(ParseString());
                    case 't': Expect("true"); return From(true);
                    case 'f': Expect("false"); return From(false);
                    case 'n': Expect("null"); return Null;
                    default:
                        if (c == '-' || c == '+' || c == '.' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw new JsonException($"Unexpected character '{c}'", Pos);
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(s, Pos, word, 0, word.Length) != 0) throw new JsonException($"Expected '{word}'", Pos);
                Pos += word.Length;
            }

            private JsonValue ParseObject()
            {
                if (++depth > 64) throw new JsonException("Nesting too deep", Pos);
                Pos++; // {
                var obj = NewObject();
                while (true)
                {
                    SkipWhitespace();
                    if (End) throw new JsonException("Unterminated object", Pos);
                    if (s[Pos] == '}') { Pos++; break; }
                    if (s[Pos] != '"') throw new JsonException("Expected property name", Pos);
                    var key = ParseString();
                    SkipWhitespace();
                    if (End || s[Pos] != ':') throw new JsonException("Expected ':'", Pos);
                    Pos++;
                    obj.Set(key, ParseValue());
                    SkipWhitespace();
                    if (End) throw new JsonException("Unterminated object", Pos);
                    if (s[Pos] == ',') { Pos++; continue; }
                    if (s[Pos] == '}') { Pos++; break; }
                    throw new JsonException("Expected ',' or '}'", Pos);
                }
                depth--;
                return obj;
            }

            private JsonValue ParseArray()
            {
                if (++depth > 64) throw new JsonException("Nesting too deep", Pos);
                Pos++; // [
                var arr = NewArray();
                while (true)
                {
                    SkipWhitespace();
                    if (End) throw new JsonException("Unterminated array", Pos);
                    if (s[Pos] == ']') { Pos++; break; }
                    arr.Add(ParseValue());
                    SkipWhitespace();
                    if (End) throw new JsonException("Unterminated array", Pos);
                    if (s[Pos] == ',') { Pos++; continue; }
                    if (s[Pos] == ']') { Pos++; break; }
                    throw new JsonException("Expected ',' or ']'", Pos);
                }
                depth--;
                return arr;
            }

            private string ParseString()
            {
                Pos++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw new JsonException("Unterminated string", Pos);
                    var c = s[Pos++];
                    if (c == '"') break;
                    if (c != '\\') { sb.Append(c); continue; }
                    if (End) throw new JsonException("Bad escape", Pos);
                    var e = s[Pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > s.Length) throw new JsonException("Bad unicode escape", Pos);
                            sb.Append((char)int.Parse(s.Substring(Pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            Pos += 4;
                            break;
                        default: throw new JsonException($"Bad escape '\\{e}'", Pos);
                    }
                }
                return sb.ToString();
            }

            private JsonValue ParseNumber()
            {
                var start = Pos;
                while (Pos < s.Length)
                {
                    var c = s[Pos];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E') Pos++;
                    else break;
                }
                var str = s.Substring(start, Pos - start);
                if (!double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw new JsonException($"Bad number '{str}'", start);
                return From(d);
            }
        }
    }

    public sealed class JsonException : Exception
    {
        public int Position { get; }
        public JsonException(string message, int position) : base($"{message} (at char {position})") { Position = position; }
    }
}
