using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Plafomo
{
    public enum JsonKind
    {
        Null,
        Boolean,
        Number,
        String,
        Array,
        Object
    }

    /// <summary>
    /// A parsed JSON value. Deliberately tiny: the pl-ingest responses are small,
    /// frozen shapes ({"results":[{"p","s","r"}]} / {"error","server_minute"}),
    /// and Core must stay dependency-free (netstandard2.0, no NuGet).
    /// </summary>
    public sealed class JsonValue
    {
        public JsonKind Kind;
        public string StringValue;          // Kind == String
        public bool BoolValue;              // Kind == Boolean
        public string NumberRaw;            // Kind == Number (raw text)
        public List<JsonValue> Items;       // Kind == Array
        public Dictionary<string, JsonValue> Fields; // Kind == Object

        public JsonValue this[string key]
        {
            get
            {
                if (Kind != JsonKind.Object || Fields == null) return null;
                JsonValue v;
                return Fields.TryGetValue(key, out v) ? v : null;
            }
        }

        public JsonValue this[int index]
        {
            get
            {
                if (Kind != JsonKind.Array || Items == null || index < 0 || index >= Items.Count) return null;
                return Items[index];
            }
        }

        public int Count
        {
            get
            {
                if (Kind == JsonKind.Array && Items != null) return Items.Count;
                if (Kind == JsonKind.Object && Fields != null) return Fields.Count;
                return 0;
            }
        }

        public string AsString()
        {
            return Kind == JsonKind.String ? StringValue : null;
        }

        public long? AsLong()
        {
            if (Kind != JsonKind.Number) return null;
            long l;
            if (long.TryParse(NumberRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return l;
            double d;
            if (double.TryParse(NumberRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                return (long)d;
            return null;
        }

        public double AsDouble()
        {
            if (Kind != JsonKind.Number) return 0d;
            double d;
            return double.TryParse(NumberRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0d;
        }
    }

    public sealed class JsonParseException : Exception
    {
        public JsonParseException(string message) : base(message) { }
    }

    /// <summary>
    /// Minimal JSON parser + string escaper. Tolerant of unknown fields; strict
    /// about syntax. Throws JsonParseException on malformed input.
    /// </summary>
    public static class Json
    {
        /// <summary>Escapes a string for embedding in JSON (without quotes).</summary>
        public static string Escape(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static JsonValue Parse(string text)
        {
            if (text == null) throw new JsonParseException("null input");
            int i = 0;
            SkipWhitespace(text, ref i);
            JsonValue v = ParseValue(text, ref i);
            SkipWhitespace(text, ref i);
            if (i != text.Length) throw new JsonParseException("trailing content at offset " + i);
            return v;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length)
            {
                char c = s[i];
                if (c == ' ' || c == '\t' || c == '\n' || c == '\r') i++;
                else break;
            }
        }

        private static JsonValue ParseValue(string s, ref int i)
        {
            if (i >= s.Length) throw new JsonParseException("unexpected end of input");
            char c = s[i];
            switch (c)
            {
                case '{': return ParseObject(s, ref i);
                case '[': return ParseArray(s, ref i);
                case '"': return ParseString(s, ref i);
                case 't': Expect(s, ref i, "true"); return new JsonValue { Kind = JsonKind.Boolean, BoolValue = true };
                case 'f': Expect(s, ref i, "false"); return new JsonValue { Kind = JsonKind.Boolean, BoolValue = false };
                case 'n': Expect(s, ref i, "null"); return new JsonValue { Kind = JsonKind.Null };
                default: return ParseNumber(s, ref i);
            }
        }

        private static void Expect(string s, ref int i, string literal)
        {
            if (i + literal.Length > s.Length || string.CompareOrdinal(s, i, literal, 0, literal.Length) != 0)
                throw new JsonParseException("expected '" + literal + "' at offset " + i);
            i += literal.Length;
        }

        private static JsonValue ParseObject(string s, ref int i)
        {
            var obj = new JsonValue { Kind = JsonKind.Object, Fields = new Dictionary<string, JsonValue>(StringComparer.Ordinal) };
            i++; // '{'
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return obj; }
            while (true)
            {
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new JsonParseException("expected string key at offset " + i);
                JsonValue key = ParseString(s, ref i);
                SkipWhitespace(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new JsonParseException("expected ':' at offset " + i);
                i++;
                SkipWhitespace(s, ref i);
                JsonValue val = ParseValue(s, ref i);
                obj.Fields[key.StringValue] = val;
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new JsonParseException("unterminated object");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return obj; }
                throw new JsonParseException("expected ',' or '}' at offset " + i);
            }
        }

        private static JsonValue ParseArray(string s, ref int i)
        {
            var arr = new JsonValue { Kind = JsonKind.Array, Items = new List<JsonValue>() };
            i++; // '['
            SkipWhitespace(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return arr; }
            while (true)
            {
                SkipWhitespace(s, ref i);
                arr.Items.Add(ParseValue(s, ref i));
                SkipWhitespace(s, ref i);
                if (i >= s.Length) throw new JsonParseException("unterminated array");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return arr; }
                throw new JsonParseException("expected ',' or ']' at offset " + i);
            }
        }

        private static JsonValue ParseString(string s, ref int i)
        {
            // s[i] == '"' guaranteed by caller checks in practice; be strict anyway.
            if (s[i] != '"') throw new JsonParseException("expected '\"' at offset " + i);
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new JsonParseException("unterminated string");
                char c = s[i];
                if (c == '"') { i++; return new JsonValue { Kind = JsonKind.String, StringValue = sb.ToString() }; }
                if (c == '\\')
                {
                    i++;
                    if (i >= s.Length) throw new JsonParseException("unterminated escape");
                    char e = s[i];
                    switch (e)
                    {
                        case '"': sb.Append('"'); i++; break;
                        case '\\': sb.Append('\\'); i++; break;
                        case '/': sb.Append('/'); i++; break;
                        case 'b': sb.Append('\b'); i++; break;
                        case 'f': sb.Append('\f'); i++; break;
                        case 'n': sb.Append('\n'); i++; break;
                        case 'r': sb.Append('\r'); i++; break;
                        case 't': sb.Append('\t'); i++; break;
                        case 'u':
                            if (i + 5 > s.Length) throw new JsonParseException("bad \\u escape");
                            string hex = s.Substring(i + 1, 4);
                            ushort code;
                            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                                throw new JsonParseException("bad \\u escape: " + hex);
                            i += 5;
                            // Combine UTF-16 surrogate pairs when present.
                            if (code >= 0xD800 && code <= 0xDBFF && i + 6 <= s.Length
                                && s[i] == '\\' && s[i + 1] == 'u')
                            {
                                string hex2 = s.Substring(i + 2, 4);
                                ushort code2;
                                if (ushort.TryParse(hex2, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code2)
                                    && code2 >= 0xDC00 && code2 <= 0xDFFF)
                                {
                                    sb.Append(char.ConvertFromUtf32(
                                        ((((int)code) - 0xD800) << 10) + (((int)code2) - 0xDC00) + 0x10000));
                                    i += 6;
                                    break;
                                }
                            }
                            sb.Append((char)code);
                            break;
                        default:
                            throw new JsonParseException("unknown escape '\\" + e + "'");
                    }
                }
                else
                {
                    sb.Append(c);
                    i++;
                }
            }
        }

        private static JsonValue ParseNumber(string s, ref int i)
        {
            int start = i;
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
            while (i < s.Length && ((s[i] >= '0' && s[i] <= '9') || s[i] == '.' || s[i] == 'e' || s[i] == 'E' || s[i] == '-' || s[i] == '+'))
                i++;
            if (start == i) throw new JsonParseException("unexpected character at offset " + start);
            string raw = s.Substring(start, i - start);
            double d;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new JsonParseException("invalid number: " + raw);
            return new JsonValue { Kind = JsonKind.Number, NumberRaw = raw };
        }
    }
}
