// テストデータ・区間計算・判定・M ファイル・周期
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MilUnitTest
{
    public class SigIn
    {
        public string Name = "", Kind = "in", Type = "", Min = "", Max = "";
        public double Init; public int Fb; // Fb: 戻す出力の番号(1始まり)。0=手で入力
        public bool Auto { get { return Kind == "old" && Fb > 0; } }
    }
    public class SigOut { public string Name = "", Type = "", Elem = ""; public int Port; public double Tol; } // Port: 出力ポート(1始まり)、Elem: バスの中の信号。バスでなければ空
    public class Cov { public string Kind, Block, Text, State = ""; public bool Hit; public string Key { get { return Kind + "|" + Block + "|" + Text; } } }

    public class Pattern
    {
        public int No, N; public string Name = "", Source = "手動", Hint = "";
        public List<double[]> In = new List<double[]>(); public List<double?[]> Exp = new List<double?[]>();
        public List<char[]> Org = new List<char[]>();      // ' '=なし p=前の版 h=手入力
        public List<int> User = new List<int>(), Cuts = new List<int> { 0 };
        public List<double[]> Res; public bool PrevStale = true;
        public int EndOf(int a) { foreach (var c in Cuts) if (c > a) return c - 1; return N - 1; }
        public int Judged { get { return Exp.Sum(e => e.Count(v => v.HasValue)); } }
        public int Total { get { return N * Exp.Count; } }
    }

    public class Suite
    {
        public string Lib = "", Block = "", PrevLib = "", Caller = "", Html = ""; public double Ts; public bool UsePrev; public int MaxTime = 60, Seq = 1;
        public List<SigIn> In = new List<SigIn>(); public List<SigOut> Out = new List<SigOut>();
        public List<Pattern> Pats = new List<Pattern>();
        public List<Cov> Objs = new List<Cov>(); public Dictionary<string, int[]> Totals = new Dictionary<string, int[]>();
        public string CovKind = ""; // "", 生成時の見込み, 実測
        public Dictionary<string, string> Excl = new Dictionary<string, string>();

        public Pattern Add(string name, string src, int n)
        {
            var p = new Pattern { No = Seq++, Name = name, Source = src, N = n };
            foreach (var s in In) p.In.Add(Enumerable.Repeat(s.Init, n).ToArray());
            foreach (var o in Out) { p.Exp.Add(new double?[n]); p.Org.Add(Enumerable.Repeat(' ', n).ToArray()); }
            Pats.Add(p); Seg.Recut(p); return p;
        }
        /// <summary>入力が変わったら、結果とカバレッジを捨てる</summary>
        public void Dirty(Pattern p) { p.Res = null; p.PrevStale = true; CovKind = ""; Objs.Clear(); Totals.Clear(); Html = ""; Seg.Recut(p); }
        public void DirtyAll() { foreach (var p in Pats) Dirty(p); if (Pats.Count == 0) { CovKind = ""; Objs.Clear(); Totals.Clear(); } }

        public bool Same(int o, double a, double b) { return a == b || (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) <= Out[o].Tol; }
        public bool Bad(Pattern p, int o, int k) { return p.Res != null && p.Exp[o][k].HasValue && !Same(o, p.Exp[o][k].Value, p.Res[o][k]); }
        public int BadCount(Pattern p, int o, int a, int b) { int n = 0; for (int k = a; k <= b; k++) if (Bad(p, o, k)) n++; return n; }
        public string Verdict(Pattern p)
        {
            if (p.Res == null) return "未実行"; if (p.Judged == 0) return "期待値なし";
            for (int o = 0; o < Out.Count; o++) if (BadCount(p, o, 0, p.N - 1) > 0) return "NG"; return "OK";
        }
        /// <summary>型が決まっていない入力。double と仮定すると型不一致で止まるため、実行前に必ず決める</summary>
        public IEnumerable<string> NoType { get { return In.Where(i => i.Type == "").Select(i => i.Name); } }
        public IEnumerable<Cov> Missing { get { return Objs.Where(o => !o.Hit && !Excl.ContainsKey(o.Key)); } }
        /// <summary>達成数・総数（除外分を引く）・除外数</summary>
        public int[] Cover(string kind)
        {
            int[] t; if (!Totals.TryGetValue(kind, out t)) return null;
            int ex = Objs.Count(o => o.Kind == kind && !o.Hit && Excl.ContainsKey(o.Key)); return new[] { t[0], Math.Max(t[0], t[1] - ex), ex };
        }
        public bool CovFull { get { return CovKind == "実測" && new[] { "Decision", "Condition", "MCDC" }.All(k => { var c = Cover(k); return c != null && c[0] >= c[1]; }); } }
        public bool Passed { get { return Pats.Count > 0 && Pats.All(p => Verdict(p) == "OK") && CovFull; } }
        /// <summary>前の版の出力を、手入力していないステップの期待値に入れる</summary>
        public void ApplyPrev(Pattern p, List<double[]> y)
        {
            for (int o = 0; o < Out.Count; o++) for (int k = 0; k < p.N; k++) if (p.Org[o][k] != 'h') { p.Exp[o][k] = y[o][k]; p.Org[o][k] = 'p'; }
            p.PrevStale = false; Seg.Recut(p);
        }
        public void ClearPrev()
        {
            foreach (var p in Pats) { for (int o = 0; o < Out.Count; o++) for (int k = 0; k < p.N; k++) if (p.Org[o][k] == 'p') { p.Exp[o][k] = null; p.Org[o][k] = ' '; } p.PrevStale = true; Seg.Recut(p); }
        }
    }

    /// <summary>区間。値はステップごとに持ち、表示と入力だけ区間単位にする</summary>
    public static class Seg
    {
        const string NUM = @"(-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?)";
        static readonly Regex Ramp = new Regex("^" + NUM + @"\s*(?:→|->|>|~)\s*" + NUM + "$");
        static bool Near(double? a, double? b) { return a.HasValue ? b.HasValue && (a == b || Math.Abs(a.Value - b.Value) < 1e-9 * Math.Max(1, Math.Abs(a.Value))) : !b.HasValue; }
        public static bool IsInt(string type) { return type != "" && type != "double" && type != "single"; }
        public static string F(double v) { return v.ToString("0.######", CultureInfo.InvariantCulture); }
        public static double[] Lin(double a, double b, int n, bool integer)
        {
            var r = new double[n]; for (int i = 0; i < n; i++) { var v = n > 1 ? a + (b - a) * i / (n - 1) : a; r[i] = integer ? Math.Round(v, MidpointRounding.AwayFromZero) : v; } return r;
        }
        public static List<int> Find(double?[] a)
        {
            var c = new List<int>(); int i = 0;
            while (i < a.Length)
            {
                c.Add(i); int j = i + 1; while (j < a.Length && Near(a[j], a[i])) j++;
                if (j == i + 1 && i + 2 < a.Length && a[i].HasValue && a[i + 1].HasValue)
                {
                    var q = a[i + 1] - a[i]; while (j < a.Length && a[j].HasValue && Near(a[j] - a[j - 1], q)) j++;
                    if (j - i < 3) j = i + 1;
                }
                i = j;
            }
            return c;
        }
        public static double?[] N(double[] a) { return a.Select(v => (double?)v).ToArray(); }
        public static void Recut(Pattern p)
        {
            var s = new SortedSet<int>(p.User) { 0 };
            foreach (var a in p.In) { var c = Find(N(a)); if (c.Count <= 12) s.UnionWith(c); }
            foreach (var a in p.Exp) { var c = Find(a); if (c.Count <= 6) s.UnionWith(c); }
            p.Cuts = s.Where(k => k >= 0 && k < p.N).ToList();
        }
        public static string Text(double?[] a, int i, int j, bool integer)
        {
            var v = a.Skip(i).Take(j - i + 1).ToArray();
            if (v.All(x => !x.HasValue)) return ""; if (v.Any(x => !x.HasValue)) return "一部空欄";
            if (v.All(x => Near(x, v[0]))) return F(v[0].Value);
            var l = Lin(v[0].Value, v[v.Length - 1].Value, v.Length, integer); bool ok = true; for (int k = 0; k < l.Length; k++) if (!Near(v[k], l[k])) ok = false;
            return F(v[0].Value) + (ok ? "→" : "…") + F(v[v.Length - 1].Value);
        }
        /// <summary>1マスの入力を値の並びにする。読めなければ null。空欄は空の配列</summary>
        public static double[] Parse(string raw, int n, bool integer)
        {
            var t = (raw ?? "").Normalize(NormalizationForm.FormKC).Trim(); if (t == "") return new double[0];
            var m = Ramp.Match(t); double a, b;
            if (m.Success) return Lin(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), n, integer);
            if (Regex.IsMatch(t, "^" + NUM + "$") && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out a) && !double.IsInfinity(a)) { b = a; return Enumerable.Repeat(b, n).ToArray(); }
            if (t == "true") return Enumerable.Repeat(1.0, n).ToArray(); if (t == "false") return Enumerable.Repeat(0.0, n).ToArray();
            return null;
        }
        public static bool PutIn(Pattern p, int s, int a, int b, string raw, bool integer)
        {
            var v = Parse(raw, b - a + 1, integer); if (v == null || v.Length == 0) return false; Array.Copy(v, 0, p.In[s], a, v.Length); Mark(p, a, b); return true;
        }
        public static bool PutExp(Pattern p, int o, int a, int b, string raw, bool integer)
        {
            var v = Parse(raw, b - a + 1, integer); if (v == null) return false;
            for (int k = a; k <= b; k++) { p.Exp[o][k] = v.Length == 0 ? (double?)null : v[k - a]; p.Org[o][k] = v.Length == 0 ? ' ' : 'h'; }
            Mark(p, a, b); return true;
        }
        static void Mark(Pattern p, int a, int b) { if (a > 0) p.User.Add(a); if (b + 1 < p.N) p.User.Add(b + 1); p.User = p.User.Distinct().ToList(); Recut(p); }
        public static void Cut(Pattern p, int k) { if (k > 0 && k < p.N && !p.User.Contains(k)) p.User.Add(k); Recut(p); }
        public static void Merge(Pattern p, int a)
        {
            if (a <= 0) return; int b = p.EndOf(a); p.User.Remove(a);
            foreach (var x in p.In) for (int k = a; k <= b; k++) x[k] = x[a - 1];
            for (int o = 0; o < p.Exp.Count; o++) for (int k = a; k <= b; k++) { p.Exp[o][k] = p.Exp[o][a - 1]; p.Org[o][k] = p.Org[o][a - 1]; }
            Recut(p);
        }
        public static void Resize(Pattern p, int n)
        {
            for (int i = 0; i < p.In.Count; i++) { var o = p.In[i]; p.In[i] = Enumerable.Range(0, n).Select(k => o[Math.Min(k, o.Length - 1)]).ToArray(); }
            for (int i = 0; i < p.Exp.Count; i++) { var o = p.Exp[i]; var g = p.Org[i]; p.Exp[i] = Enumerable.Range(0, n).Select(k => k < o.Length ? o[k] : null).ToArray(); p.Org[i] = Enumerable.Range(0, n).Select(k => k < g.Length ? g[k] : ' ').ToArray(); }
            p.N = n; p.User.RemoveAll(k => k >= n); Recut(p);
        }
    }

    public class MVar { public string Name, Expr, Note, File; }
    public static class MFiles
    {
        /// <summary>フォルダ直下の M スクリプトから代入文を拾う（表示用。実際の値は MATLAB が読む）</summary>
        public static List<MVar> Read(string folder)
        {
            var r = new List<MVar>(); if (!Directory.Exists(folder)) return r;
            foreach (var f in Directory.GetFiles(folder, "*.m").OrderBy(x => x))
            {
                var text = Text(f); var code = Regex.Replace(text, @"^\s*(%.*)?\r?\n", "", RegexOptions.Multiline).TrimStart();
                if (Regex.IsMatch(code, @"^(function|classdef)\b")) continue;
                foreach (Match m in Regex.Matches(text, @"^[ \t]*([A-Za-z]\w*)[ \t]*=(?!=)[ \t]*((?:\[[^\]]*\]|\{[^}]*\}|'[^'\n]*'|[^;%\n\[\{'])+);?[ \t]*(?:,?[ \t]*%+[ \t]*([^\r\n]*))?", RegexOptions.Multiline))
                    r.Add(new MVar { Name = m.Groups[1].Value, Expr = Regex.Replace(m.Groups[2].Value, @"\s+", " ").Trim(), Note = m.Groups[3].Value.Trim(), File = Path.GetFileName(f) });
            }
            return r;
        }
        static string Text(string f) { var b = File.ReadAllBytes(f); try { return new UTF8Encoding(false, true).GetString(b).TrimStart('\uFEFF'); } catch (DecoderFallbackException) { return Encoding.GetEncoding(932).GetString(b); } }
        public static double? Value(string expr, List<MVar> vars, int depth = 0)
        {
            double d; expr = (expr ?? "").Trim(); if (double.TryParse(expr, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            var x = Regex.Match(expr, @"^([-\d.eE+]+)\s*([*/])\s*([-\d.eE+]+)$"); double a, b;
            if (x.Success && double.TryParse(x.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out a) && double.TryParse(x.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return x.Groups[2].Value == "*" ? a * b : a / b;
            if (depth > 5) return null; var v = vars.LastOrDefault(q => q.Name == expr); return v == null ? null : Value(v.Expr, vars, depth + 1);
        }
        static readonly HashSet<string> Skip = new HashSet<string> { "Name", "SID", "Position", "ZOrder", "BlockType", "BackgroundColor", "ForegroundColor", "Ports", "Description", "MaskDisplay", "MaskHelp", "OutDataTypeStr", "FontName" };
        public static List<MVar> UsedBy(SimBlock b, List<MVar> vars)
        {
            var ids = new HashSet<string>(); var bl = new List<SimBlock> { b }; if (b.Sub != null) bl.AddRange(b.Sub.All());
            foreach (var x in bl) foreach (var t in x.P.Where(k => !Skip.Contains(k.Key)).Select(k => k.Value).Concat(x.Mask.Select(m => m.Value))) if (t.Length < 2000) foreach (Match m in Regex.Matches(t, @"[A-Za-z]\w*")) ids.Add(m.Value);
            return vars.GroupBy(v => v.Name).Select(g => g.Last()).Where(v => ids.Contains(v.Name)).ToList();
        }
    }

    public class Period { public double Sec; public string From; public override string ToString() { return Seg.F(Sec) + " 秒（" + From + "）"; } }

    public static class Interface
    {
        public static readonly Regex Old = new Regex("_old(?![a-z])");
        public static readonly string[] Types = { "double", "single", "int8", "uint8", "int16", "uint16", "int32", "uint32", "boolean" };
        public static string MapType(string t) { t = (t ?? "").Trim(); return Types.Contains(t) ? t : t == "" || t.StartsWith("Inherit") ? "" : t; }

        static readonly Dictionary<string, string> Prefix = new Dictionary<string, string> { { "B", "boolean" }, { "U1", "uint8" }, { "U2", "uint16" }, { "U4", "uint32" }, { "S1", "int8" }, { "S2", "int16" }, { "S4", "int32" } };
        /// <summary>信号名の接頭辞（U2_ など）から型を決める。なければ空</summary>
        public static string PrefixType(string name) { int i = name.IndexOf('_'); string t; return i > 0 && Prefix.TryGetValue(name.Substring(0, i), out t) ? t : ""; }
        static string First(params string[] t) { return t.FirstOrDefault(x => x != "") ?? ""; }
        static string Leaf(string path) { return path.Substring(path.LastIndexOf('.') + 1); }

        /// <summary>入力ポートにつながる線の始点。線の名前も返す</summary>
        static SimEnd Source(SimSystem s, SimBlock dst, int port, out string name)
        {
            foreach (var l in s.Lines) { name = l.Name; if (Reaches(s, l, dst, "in:" + port, ref name)) { name = name.Trim('<', '>'); return l.Src; } }
            name = ""; return null;
        }
        static bool Reaches(SimSystem s, SimLine l, SimBlock dst, string port, ref string name)
        {
            if (l.Dst != null && l.Dst.Port == port && s.Find(l.Dst.Key) == dst) { if (l.Name != "") name = l.Name; return true; }
            foreach (var b in l.Branches) if (Reaches(s, b, dst, port, ref name)) return true; return false;
        }
        /// <summary>バスなら中の信号のパスを順に返す。バスでなければ null</summary>
        static List<string> BusOf(SimSystem s, SimEnd e, int depth)
        {
            var b = e == null || depth > 100 ? null : s.Find(e.Key); if (b == null) return null; string nm;
            if (b.Type == "BusCreator")
            {
                var r = new List<string>(); for (int i = 1; i <= b.In; i++) { var src = Source(s, b, i, out nm); if (nm == "") nm = "signal" + i; var sub = BusOf(s, src, depth + 1); if (sub == null) r.Add(nm); else r.AddRange(sub.Select(x => nm + "." + x)); } return r;
            }
            if (b.Type == "SubSystem" && b.Sub != null && !b.IsChart) { int n; var o = int.TryParse((e.Port ?? "").Split(':').Last(), out n) ? b.Sub.Blocks.FirstOrDefault(x => x.Type == "Outport" && x.PortNo == n) : null; return o == null ? null : BusOf(b.Sub, Source(b.Sub, o, 1, out nm), depth + 1); }
            if (b.Type == "From") { var g = s.Blocks.FirstOrDefault(x => x.Type == "Goto" && x.Get("GotoTag", "A") == b.Get("GotoTag", "A")); return g == null ? null : BusOf(s, Source(s, g, 1, out nm), depth + 1); }
            return null;
        }

        public static Suite Build(SimModel m, SimBlock b)
        {
            var s = new Suite { Lib = m.File, Block = b.Path }; if (b.Sub == null) return s;
            foreach (var o in b.Sub.Blocks.Where(x => x.Type == "Outport").OrderBy(x => x.PortNo)) 
            {
                string nm; var src = Source(b.Sub, o, 1, out nm); var bus = BusOf(b.Sub, src, 0);
                if (bus != null) foreach (var e in bus) { var t = PrefixType(Leaf(e)); s.Out.Add(new SigOut { Name = e, Type = t, Port = o.PortNo, Elem = e, Tol = Seg.IsInt(t) ? 0 : 1e-6 }); }
                else { var t = First(PrefixType(o.Label), PrefixType(nm), MapType(o.Get("OutDataTypeStr"))); s.Out.Add(new SigOut { Name = o.Label, Type = t, Port = o.PortNo, Tol = Seg.IsInt(t) ? 0 : 1e-6 }); }
            }
            foreach (var i in b.Sub.Blocks.Where(x => x.Type == "Inport").OrderBy(x => x.PortNo))
            {
                var sig = new SigIn { Name = i.Label, Type = First(PrefixType(i.Label), MapType(i.Get("OutDataTypeStr"))), Min = Lim(i.Get("OutMin")), Max = Lim(i.Get("OutMax")) };
                var ln = b.Sub.Lines.FirstOrDefault(l => l.Src != null && b.Sub.Find(l.Src.Key) == i);
                var nm = Old.IsMatch(sig.Name) ? sig.Name : ln != null && Old.IsMatch(ln.Name) ? ln.Name : null;
                if (nm != null) { sig.Kind = "old"; var want = Old.Replace(nm, "", 1); sig.Fb = s.Out.FindIndex(o => o.Name == want || Leaf(o.Name) == want) + 1; }
                s.In.Add(sig);
            }
            foreach (var e in b.Sub.Blocks.Where(x => x.Type == "EnablePort")) s.In.Add(new SigIn { Name = e.Label, Kind = "enable", Type = "boolean", Init = 1 });
            foreach (var e in b.Sub.Blocks.Where(x => x.Type == "TriggerPort")) s.In.Add(new SigIn { Name = e.Label, Kind = "trigger", Type = "boolean" });
            return s;
        }
        static string Lim(string s) { double d; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? Seg.F(d) : ""; }

        /// <summary>周期の候補。確からしい順</summary>
        public static List<Period> Periods(SimModel m, SimBlock b, List<MVar> vars)
        {
            var r = new List<Period>(); Action<double?, string> add = (v, f) => { if (v.HasValue && v > 0 && v < 1e4 && !r.Any(x => Math.Abs(x.Sec - v.Value) < 1e-12)) r.Add(new Period { Sec = v.Value, From = f }); };
            var up = new List<SimBlock>(); for (var x = b; x != null; x = x.Parent.Owner) up.Add(x);
            var near = up.Concat(b.Sub == null ? new SimBlock[0] : b.Sub.All()).ToList();
            foreach (var x in near.Concat(m.Root.Blocks)) foreach (var q in x.Mask) if (IsPeriod(q.Name + " " + q.Prompt)) add(Unit(MFiles.Value(q.Value, vars), q.Prompt + " " + q.Name), x.Label + " の " + (q.Prompt == "" ? q.Name : q.Prompt));
            foreach (var x in near.Concat(m.Root.Blocks)) foreach (var kv in x.P) if (kv.Key.Contains("周期")) add(MFiles.Value(kv.Value, vars), x.Label + " の " + kv.Key);
            foreach (var kv in m.P) if (kv.Key.Contains("周期")) add(MFiles.Value(kv.Value, vars), "モデルの " + kv.Key);
            foreach (var t in new[] { m.P.ContainsKey("Description") ? m.P["Description"] : "" }.Concat(m.Root.Notes).Concat(up.Select(x => x.Get("Description")))) { var q = Regex.Match(t ?? "", @"周期[^0-9\n]{0,12}([0-9.]+)\s*(ms|msec|ミリ秒|s|sec|秒)?", RegexOptions.IgnoreCase); double d; if (q.Success && double.TryParse(q.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) add(Regex.IsMatch(q.Groups[2].Value, "^m|ミリ", RegexOptions.IgnoreCase) ? d / 1000 : d, "モデル内の説明文"); }
            foreach (var x in near) foreach (var k in new[] { "SystemSampleTime", "SampleTime", "tsamp" }) { var raw = x.Get(k).Trim('[', ']', ' ').Split(',', ' ')[0]; if (raw != "" && raw != "-1" && raw != "inf") add(MFiles.Value(raw, vars), x.Label + " の SampleTime" + (Regex.IsMatch(raw, "^[A-Za-z]") ? " " + raw : "")); }
            foreach (var v in vars) if (IsPeriod(v.Name + " " + v.Note)) add(Unit(MFiles.Value(v.Expr, vars), v.Note), v.File + " の " + v.Name);
            if (m.P.ContainsKey("FixedStep")) add(MFiles.Value(m.P["FixedStep"], vars), "モデルの FixedStep");
            return r;
        }
        static bool IsPeriod(string s) { return s.Contains("周期") || Regex.IsMatch(s, @"(?<![A-Za-z])(Ts|dt|SampleTime|SamplingTime|Tsample|period)(?![A-Za-z])", RegexOptions.IgnoreCase); }
        static double? Unit(double? v, string note) { return v.HasValue && Regex.IsMatch(note, @"(?<![A-Za-z])(ms|msec)(?![A-Za-z])|ミリ秒", RegexOptions.IgnoreCase) ? v / 1000 : v; }
    }

    /// <summary>テストの保存と読み込み（XML）</summary>
    public static class Store
    {
        static string R(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
        static double D(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }
        static string[] Sp(string s) { return s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
        public static void Save(Suite s, string file)
        {
            var x = new XElement("UnitTest", new XAttribute("version", 1), new XAttribute("lib", s.Lib), new XAttribute("block", s.Block), new XAttribute("prev", s.PrevLib), new XAttribute("caller", s.Caller), new XAttribute("usePrev", s.UsePrev), new XAttribute("ts", R(s.Ts)), new XAttribute("maxTime", s.MaxTime), new XAttribute("seq", s.Seq),
                s.In.Select(i => new XElement("In", new XAttribute("name", i.Name), new XAttribute("kind", i.Kind), new XAttribute("type", i.Type), new XAttribute("min", i.Min), new XAttribute("max", i.Max), new XAttribute("init", R(i.Init)), new XAttribute("fb", i.Fb))),
                s.Out.Select(o => new XElement("Out", new XAttribute("name", o.Name), new XAttribute("type", o.Type), new XAttribute("tol", R(o.Tol)), new XAttribute("port", o.Port), new XAttribute("elem", o.Elem))),
                s.Excl.Select(e => new XElement("Exclude", new XAttribute("key", e.Key), e.Value)),
                s.Pats.Select(p => new XElement("Pattern", new XAttribute("no", p.No), new XAttribute("name", p.Name), new XAttribute("source", p.Source), new XAttribute("hint", p.Hint), new XAttribute("n", p.N), new XAttribute("cuts", string.Join(" ", p.User)),
                    p.In.Select(a => new XElement("U", string.Join(" ", a.Select(R)))),
                    p.Exp.Select((a, o) => new XElement("E", new XAttribute("org", new string(p.Org[o]).Replace(' ', '-')), string.Join(" ", a.Select(v => v.HasValue ? R(v.Value) : "_")))))));
            Directory.CreateDirectory(Path.GetDirectoryName(file)); var tmp = file + ".tmp"; new XDocument(x).Save(tmp); if (File.Exists(file)) File.Replace(tmp, file, file + ".bak"); else File.Move(tmp, file);
        }
        public static Suite Load(string file)
        {
            var x = XDocument.Load(file).Root; Func<XElement, string, string> A = (e, k) => (string)e.Attribute(k) ?? "";
            var s = new Suite { Lib = A(x, "lib"), Block = A(x, "block"), PrevLib = A(x, "prev"), Caller = A(x, "caller"), UsePrev = A(x, "usePrev") == "true", Ts = D(A(x, "ts")), MaxTime = int.Parse(A(x, "maxTime")), Seq = int.Parse(A(x, "seq")) };
            foreach (var e in x.Elements("In")) s.In.Add(new SigIn { Name = A(e, "name"), Kind = A(e, "kind"), Type = A(e, "type"), Min = A(e, "min"), Max = A(e, "max"), Init = D(A(e, "init")), Fb = int.Parse(A(e, "fb")) });
            foreach (var e in x.Elements("Out")) s.Out.Add(new SigOut { Name = A(e, "name"), Type = A(e, "type"), Tol = D(A(e, "tol")), Elem = A(e, "elem"), Port = A(e, "port") == "" ? s.Out.Count + 1 : int.Parse(A(e, "port")) });
            foreach (var e in x.Elements("Exclude")) s.Excl[A(e, "key")] = e.Value;
            foreach (var e in x.Elements("Pattern"))
            {
                var p = new Pattern { No = int.Parse(A(e, "no")), Name = A(e, "name"), Source = A(e, "source"), Hint = A(e, "hint"), N = int.Parse(A(e, "n")), User = Sp(A(e, "cuts")).Select(int.Parse).ToList() };
                foreach (var u in e.Elements("U")) p.In.Add(Sp(u.Value).Select(D).ToArray());
                foreach (var q in e.Elements("E")) { p.Exp.Add(Sp(q.Value).Select(v => v == "_" ? (double?)null : D(v)).ToArray()); p.Org.Add(A(q, "org").Replace('-', ' ').ToCharArray()); }
                Seg.Recut(p); s.Pats.Add(p);
            }
            return s;
        }
        /// <summary>モデルの入出力が変わっていたら、名前で対応を取り直す。変わった点を返す</summary>
        public static List<string> Rebind(Suite s, Suite now)
        {
            var msg = new List<string>();
            if (s.In.Select(i => i.Name).SequenceEqual(now.In.Select(i => i.Name)) && s.Out.Select(o => o.Name).SequenceEqual(now.Out.Select(o => o.Name)))
            {
                // 画面で決めた型や許容差は残し、欠けている型とバスの対応だけ補う
                for (int i = 0; i < now.In.Count; i++) if (s.In[i].Type == "") s.In[i].Type = now.In[i].Type;
                for (int i = 0; i < now.Out.Count; i++) { var o = s.Out[i]; o.Port = now.Out[i].Port; o.Elem = now.Out[i].Elem; if (o.Type == "") o.Type = now.Out[i].Type; }
                return msg;
            }
            foreach (var n in now.In.Select(i => i.Name).Except(s.In.Select(i => i.Name))) msg.Add("入力が増えました: " + n); foreach (var n in s.In.Select(i => i.Name).Except(now.In.Select(i => i.Name))) msg.Add("入力がなくなりました: " + n);
            foreach (var n in now.Out.Select(i => i.Name).Except(s.Out.Select(i => i.Name))) msg.Add("出力が増えました: " + n); foreach (var n in s.Out.Select(i => i.Name).Except(now.Out.Select(i => i.Name))) msg.Add("出力がなくなりました: " + n);
            if (msg.Count == 0) msg.Add("入出力の順番が変わりました");
            foreach (var p in s.Pats)
            {
                p.In = now.In.Select(i => { int k = s.In.FindIndex(q => q.Name == i.Name); return k >= 0 ? p.In[k] : Enumerable.Repeat(i.Init, p.N).ToArray(); }).ToList();
                var ks = now.Out.Select(o => s.Out.FindIndex(q => q.Name == o.Name)).ToList(); var e = p.Exp; var g = p.Org;
                p.Exp = ks.Select(k => k >= 0 ? e[k] : new double?[p.N]).ToList(); p.Org = ks.Select(k => k >= 0 ? g[k] : Enumerable.Repeat(' ', p.N).ToArray()).ToList(); Seg.Recut(p);
            }
            s.In = now.In; s.Out = now.Out; s.DirtyAll(); return msg;
        }
    }
}
