using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Lightweight zero-dependency RFC 8259 JSON parser and serializer in C# 5.
    /// </summary>
    public static class JsonUtil
    {
        /// <summary>
        /// Parses a JSON string into Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, double/long, bool, or null.
        /// </summary>
        public static object Parse(string json)
        {
            if (json == null)
            {
                throw new FormatException("JSON input cannot be null.");
            }
            int idx = 0;
            SkipWhitespace(json, ref idx);
            object val = ParseValue(json, ref idx);
            SkipWhitespace(json, ref idx);
            if (idx < json.Length)
            {
                throw new FormatException("Unexpected trailing JSON content at index " + idx + ".");
            }
            return val;
        }

        /// <summary>
        /// Parses a JSON object into a string-keyed dictionary.
        /// </summary>
        public static Dictionary<string, object> ParseObject(string json)
        {
            object parsed = Parse(json);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict == null)
            {
                throw new FormatException("Expected JSON object at root.");
            }
            return dict;
        }

        /// <summary>
        /// Serializes arbitrary objects, dictionaries, lists, and scalars into clean indented JSON.
        /// </summary>
        public static string Serialize(object value, bool pretty)
        {
            StringBuilder sb = new StringBuilder();
            WriteValue(sb, value, pretty, 0);
            return sb.ToString();
        }

        private static void WriteValue(StringBuilder sb, object value, bool pretty, int indent)
        {
            if (value == null)
            {
                sb.Append("null");
                return;
            }
            string s = value as string;
            if (s != null)
            {
                WriteString(sb, s);
                return;
            }
            if (value is bool)
            {
                sb.Append(((bool)value) ? "true" : "false");
                return;
            }
            if (value is int || value is long || value is short || value is byte)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is float || value is double || value is decimal)
            {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            IDictionary dict = value as IDictionary;
            if (dict != null)
            {
                WriteDictionary(sb, dict, pretty, indent);
                return;
            }
            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                WriteArray(sb, enumerable, pretty, indent);
                return;
            }
            WriteObjectProperties(sb, value, pretty, indent);
        }

        private static void WriteDictionary(StringBuilder sb, IDictionary dict, bool pretty, int indent)
        {
            sb.Append('{');
            bool first = true;
            foreach (DictionaryEntry entry in dict)
            {
                if (!first) sb.Append(',');
                if (pretty)
                {
                    sb.Append("\r\n");
                    AppendIndent(sb, indent + 2);
                }
                WriteString(sb, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                sb.Append(pretty ? ": " : ":");
                WriteValue(sb, entry.Value, pretty, indent + 2);
                first = false;
            }
            if (!first && pretty)
            {
                sb.Append("\r\n");
                AppendIndent(sb, indent);
            }
            sb.Append('}');
        }

        private static void WriteArray(StringBuilder sb, IEnumerable items, bool pretty, int indent)
        {
            sb.Append('[');
            bool first = true;
            foreach (object item in items)
            {
                if (!first) sb.Append(',');
                if (pretty)
                {
                    sb.Append("\r\n");
                    AppendIndent(sb, indent + 2);
                }
                WriteValue(sb, item, pretty, indent + 2);
                first = false;
            }
            if (!first && pretty)
            {
                sb.Append("\r\n");
                AppendIndent(sb, indent);
            }
            sb.Append(']');
        }

        private static void WriteObjectProperties(StringBuilder sb, object obj, bool pretty, int indent)
        {
            System.Reflection.PropertyInfo[] props = obj.GetType().GetProperties(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            Dictionary<string, object> map = new Dictionary<string, object>();
            for (int i = 0; i < props.Length; i++)
            {
                System.Reflection.PropertyInfo p = props[i];
                if (p.CanRead && p.GetIndexParameters().Length == 0)
                {
                    string name = ToCamelCase(p.Name);
                    map[name] = p.GetValue(obj, null);
                }
            }
            WriteDictionary(sb, map, pretty, indent);
        }

        private static string ToCamelCase(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (name.Length == 1) return name.ToLowerInvariant();
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        private static void AppendIndent(StringBuilder sb, int count)
        {
            for (int i = 0; i < count; i++) sb.Append(' ');
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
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
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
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

        private static void SkipWhitespace(string s, ref int idx)
        {
            while (idx < s.Length && char.IsWhiteSpace(s[idx])) idx++;
        }

        private static object ParseValue(string s, ref int idx)
        {
            SkipWhitespace(s, ref idx);
            if (idx >= s.Length) throw new FormatException("Unexpected end of JSON.");
            char c = s[idx];
            if (c == '{') return ParseObjectInternal(s, ref idx);
            if (c == '[') return ParseArray(s, ref idx);
            if (c == '"') return ParseString(s, ref idx);
            if (c == 't') return ConsumeLiteral(s, ref idx, "true", true);
            if (c == 'f') return ConsumeLiteral(s, ref idx, "false", false);
            if (c == 'n') return ConsumeLiteral(s, ref idx, "null", null);
            if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(s, ref idx);
            throw new FormatException("Invalid JSON token '" + c + "' at index " + idx + ".");
        }

        private static Dictionary<string, object> ParseObjectInternal(string s, ref int idx)
        {
            Dictionary<string, object> dict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            idx++;
            SkipWhitespace(s, ref idx);
            if (idx < s.Length && s[idx] == '}')
            {
                idx++;
                return dict;
            }
            while (true)
            {
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length || s[idx] != '"')
                {
                    throw new FormatException("Expected string key at index " + idx + ".");
                }
                string key = ParseString(s, ref idx);
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length || s[idx] != ':')
                {
                    throw new FormatException("Expected ':' at index " + idx + ".");
                }
                idx++;
                dict[key] = ParseValue(s, ref idx);
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length) throw new FormatException("Unterminated JSON object.");
                if (s[idx] == '}')
                {
                    idx++;
                    return dict;
                }
                if (s[idx] != ',')
                {
                    throw new FormatException("Expected ',' or '}' at index " + idx + ".");
                }
                idx++;
            }
        }

        private static List<object> ParseArray(string s, ref int idx)
        {
            List<object> list = new List<object>();
            idx++;
            SkipWhitespace(s, ref idx);
            if (idx < s.Length && s[idx] == ']')
            {
                idx++;
                return list;
            }
            while (true)
            {
                list.Add(ParseValue(s, ref idx));
                SkipWhitespace(s, ref idx);
                if (idx >= s.Length) throw new FormatException("Unterminated JSON array.");
                if (s[idx] == ']')
                {
                    idx++;
                    return list;
                }
                if (s[idx] != ',')
                {
                    throw new FormatException("Expected ',' or ']' at index " + idx + ".");
                }
                idx++;
            }
        }

        private static string ParseString(string s, ref int idx)
        {
            idx++;
            StringBuilder sb = new StringBuilder();
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (idx >= s.Length) throw new FormatException("Unterminated JSON escape.");
                    char esc = s[idx++];
                    switch (esc)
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
                            if (idx + 4 > s.Length) throw new FormatException("Invalid unicode escape.");
                            string hex = s.Substring(idx, 4);
                            idx += 4;
                            sb.Append((char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            break;
                        default:
                            throw new FormatException("Unknown JSON escape \\" + esc);
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated JSON string.");
        }

        private static object ConsumeLiteral(string s, ref int idx, string literal, object val)
        {
            if (idx + literal.Length > s.Length || string.CompareOrdinal(s, idx, literal, 0, literal.Length) != 0)
            {
                throw new FormatException("Expected '" + literal + "' at index " + idx + ".");
            }
            idx += literal.Length;
            return val;
        }

        private static object ParseNumber(string s, ref int idx)
        {
            int start = idx;
            bool isFloat = false;
            if (s[idx] == '-') idx++;
            while (idx < s.Length)
            {
                char c = s[idx];
                if (c >= '0' && c <= '9')
                {
                    idx++;
                }
                else if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
                {
                    if (idx == start) break;
                    isFloat = true;
                    idx++;
                }
                else
                {
                    break;
                }
            }
            string numStr = s.Substring(start, idx - start);
            if (!isFloat)
            {
                long l;
                if (long.TryParse(numStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out l))
                {
                    return l;
                }
            }
            double d;
            if (double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
            {
                return d;
            }
            throw new FormatException("Invalid JSON number '" + numStr + "'.");
        }

        public static string GetString(Dictionary<string, object> dict, string key, string defaultValue)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return Convert.ToString(val, CultureInfo.InvariantCulture);
            }
            return defaultValue;
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool defaultValue)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool) return (bool)val;
                bool parsed;
                if (bool.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), out parsed))
                {
                    return parsed;
                }
            }
            return defaultValue;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int defaultValue)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return Convert.ToInt32(val, CultureInfo.InvariantCulture);
            }
            return defaultValue;
        }
    }
}
