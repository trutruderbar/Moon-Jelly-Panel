using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;

namespace JellyPanel
{
    static class Json
    {
        static readonly JavaScriptSerializer ser = Create();

        static JavaScriptSerializer Create()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 512;
            return s;
        }

        public static string Serialize(object o)
        {
            lock (ser) return ser.Serialize(o);
        }

        public static object Parse(string s)
        {
            lock (ser) return ser.DeserializeObject(s);
        }

        public static Dictionary<string, object> Obj(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static object Get(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v)) return v;
            return null;
        }

        public static string Str(Dictionary<string, object> d, string k, string def = null)
        {
            var v = Get(d, k);
            return v == null ? def : Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static double Num(Dictionary<string, object> d, string k, double def = 0)
        {
            var v = Get(d, k);
            if (v == null) return def;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return def; }
        }

        public static bool Bool(Dictionary<string, object> d, string k, bool def = false)
        {
            var v = Get(d, k);
            if (v == null) return def;
            if (v is bool) return (bool)v;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { return def; }
        }

        public static List<object> List(Dictionary<string, object> d, string k)
        {
            var v = Get(d, k);
            var arr = v as IEnumerable;
            if (v == null || v is string || arr == null) return new List<object>();
            var l = new List<object>();
            foreach (var x in arr) l.Add(x);
            return l;
        }

        /// <summary>Fast float array writer for high-rate audio frames.</summary>
        public static void Floats(StringBuilder sb, float[] a, int count)
        {
            sb.Append('[');
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(',');
                float v = a[i];
                if (float.IsNaN(v) || float.IsInfinity(v)) v = 0;
                sb.Append(Math.Round(v, 3).ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
        }

        public static string Quote(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 2);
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
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static double R(double v, int digits)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return 0;
            return Math.Round(v, digits);
        }
    }
}
