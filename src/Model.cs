// Simulink の .slx / .mdl を MATLAB なしで読む
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MilUnitTest
{
    public class MaskParam { public string Name = "", Prompt = "", Value = ""; }

    public class SimBlock
    {
        public string Type = "", Name = "", Sid = "";
        public Dictionary<string, string> P = new Dictionary<string, string>();
        public List<MaskParam> Mask = new List<MaskParam>();
        public double X, Y, W, H;
        public int In, Out, Enable, Trigger, State, LConn, RConn, IfAction;
        public string Dir = "right";
        public SimSystem Sub, Parent;
        public string Get(string k, string def = "") { string v; return P.TryGetValue(k, out v) ? v : def; }
        public bool IsChart { get { var s = Get("SFBlockType"); return (s != "" && s != "NONE") || Get("MaskType") == "Stateflow"; } }
        public bool IsSubsystem { get { return Type == "SubSystem"; } }
        public string Label { get { return Name.Replace("\n", " "); } }
        /// <summary>Simulink のパス。名前の / は // と書く</summary>
        public string Path { get { return Parent.Path + "/" + Name.Replace("/", "//"); } }
        public int PortNo { get { int n; return int.TryParse(Get("Port", "1"), out n) ? n : 1; } }
    }

    public class SimEnd { public string Key, Port; }
    public class SimLine
    {
        public string Name = "";
        public SimEnd Src, Dst;
        public List<double[]> Points = new List<double[]>();
        public List<SimLine> Branches = new List<SimLine>();
    }

    public class SimSystem
    {
        public SimBlock Owner; public SimModel Model;
        public List<SimBlock> Blocks = new List<SimBlock>();
        public List<SimLine> Lines = new List<SimLine>();
        public List<string> Notes = new List<string>();
        public string Path { get { return Owner == null ? Model.Name : Owner.Path; } }
        public SimSystem Up { get { return Owner == null ? null : Owner.Parent; } }
        public SimBlock Find(string key)
        {
            return Blocks.FirstOrDefault(b => b.Sid == key && key != "") ?? Blocks.FirstOrDefault(b => b.Name == key);
        }
        public IEnumerable<SimBlock> All()
        {
            foreach (var b in Blocks) { yield return b; if (b.Sub != null) foreach (var c in b.Sub.All()) yield return c; }
        }
    }

    public class SimModel
    {
        public string File = "", Name = "", Version = "";
        public bool IsLibrary;
        public SimSystem Root;
        public Dictionary<string, string> P = new Dictionary<string, string>();
        public string Folder { get { return Path.GetDirectoryName(File); } }

        public static SimModel Load(string file)
        {
            var m = new SimModel { File = Path.GetFullPath(file), Name = Path.GetFileNameWithoutExtension(file) };
            var bytes = System.IO.File.ReadAllBytes(file);
            if (bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K')
            {
                using (var zip = new ZipArchive(new MemoryStream(bytes)))
                {
                    var parts = new Dictionary<string, string>();
                    foreach (var e in zip.Entries)
                        if (e.FullName.StartsWith("simulink/") && e.FullName.EndsWith(".xml"))
                            using (var r = new StreamReader(e.Open(), Encoding.UTF8)) parts[e.FullName] = r.ReadToEnd();
                    XmlModel.Read(m, parts);
                }
            }
            else
            {
                var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4000));
                if (head.Contains("__MWOPC_PACKAGE_BEGIN__")) XmlModel.Read(m, OpcText(Encoding.UTF8.GetString(bytes)));
                else MdlModel.Read(m, Decode(bytes, head));
            }
            if (m.Root == null) throw new InvalidDataException("モデルの中身が見つかりません: " + file);
            return m;
        }

        static string Decode(byte[] b, string head)
        {
            var x = Regex.Match(head, "SavedCharacterEncoding\\s+\"([^\"]+)\"");
            var name = x.Success ? x.Groups[1].Value : "UTF-8";
            if (Regex.IsMatch(name, "^(windows-932|ms932|cp932|shift_jis|sjis)$", RegexOptions.IgnoreCase)) return Encoding.GetEncoding(932).GetString(b);
            try { return Encoding.GetEncoding(name).GetString(b); } catch (ArgumentException) { return Encoding.UTF8.GetString(b); }
        }

        static Dictionary<string, string> OpcText(string s)
        {
            var d = new Dictionary<string, string>();
            var ms = Regex.Matches(s, @"^__MWOPC_PART_BEGIN__ /(\S+)([^\r\n]*)\r?\n", RegexOptions.Multiline);
            for (int i = 0; i < ms.Count; i++)
            {
                int a = ms[i].Index + ms[i].Length, e = i + 1 < ms.Count ? ms[i + 1].Index : s.IndexOf("__MWOPC_PACKAGE_END__", a, StringComparison.Ordinal);
                if (e < 0) e = s.Length;
                if (ms[i].Groups[2].Value.Contains("BASE64")) continue;
                d[ms[i].Groups[1].Value] = s.Substring(a, e - a).Trim();
            }
            return d;
        }

        // ---- 共通の後処理 ----
        static readonly Dictionary<string, int[]> Defaults = new Dictionary<string, int[]> {
            {"Inport",new[]{0,1}},{"InportShadow",new[]{0,1}},{"Outport",new[]{1,0}},{"Constant",new[]{0,1}},{"From",new[]{0,1}},{"Goto",new[]{1,0}},{"Ground",new[]{0,1}},{"Terminator",new[]{1,0}},
            {"Scope",new[]{1,0}},{"Display",new[]{1,0}},{"ToWorkspace",new[]{1,0}},{"DataStoreRead",new[]{0,1}},{"DataStoreWrite",new[]{1,0}},{"DataStoreMemory",new[]{0,0}},
            {"Sum",new[]{2,1}},{"Product",new[]{2,1}},{"Logic",new[]{2,1}},{"RelationalOperator",new[]{2,1}},{"MinMax",new[]{1,1}},{"Switch",new[]{3,1}},{"SubSystem",new[]{0,0}},
            {"EnablePort",new[]{0,0}},{"TriggerPort",new[]{0,0}},{"ActionPort",new[]{0,0}},{"Lookup_n-D",new[]{1,1}},{"Lookup2D",new[]{2,1}},{"Mux",new[]{2,1}},{"Demux",new[]{1,2}},{"GotoTagVisibility",new[]{0,0}},{"PMIOPort",new[]{0,0}},{"Clock",new[]{0,1}},{"DigitalClock",new[]{0,1}} };

        internal static void Finish(SimBlock b)
        {
            var pos = Nums(b.Get("Position"));
            if (pos.Length == 4) { b.X = pos[0]; b.Y = pos[1]; b.W = pos[2] - pos[0]; b.H = pos[3] - pos[1]; }
            if (b.P.ContainsKey("Ports"))
            {
                var p = Nums(b.P["Ports"]); Func<int, int> g = i => i < p.Length ? (int)p[i] : 0;
                b.In = g(0); b.Out = g(1); b.Enable = g(2); b.Trigger = g(3); b.State = g(4); b.LConn = g(5); b.RConn = g(6); b.IfAction = g(7);
            }
            else if (!b.P.ContainsKey("#counts"))
            {
                int[] d; if (!Defaults.TryGetValue(b.Type, out d)) d = new[] { 1, 1 };
                b.In = d[0]; b.Out = d[1];
            }
            var o = b.Get("Orientation");
            if (o != "") b.Dir = o;
            else
            {
                var rot = b.Get("BlockRotation", "0"); bool mir = b.Get("BlockMirror") == "on";
                b.Dir = rot == "90" ? "up" : rot == "270" ? "down" : rot == "180" ? "left" : "right";
                if (mir) b.Dir = b.Dir == "right" ? "left" : b.Dir == "left" ? "right" : b.Dir;
            }
        }
        public static double[] Nums(string s)
        {
            return Regex.Matches(s ?? "", @"-?\d+(\.\d+)?([eE][-+]?\d+)?").Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        }
        internal static List<double[]> Pts(string s)
        {
            var n = Nums(s); var r = new List<double[]>();
            for (int i = 0; i + 1 < n.Length; i += 2) r.Add(new[] { n[i], n[i + 1] });
            return r;
        }
    }

    static class XmlModel
    {
        public static void Read(SimModel m, Dictionary<string, string> parts)
        {
            string s; if (!parts.TryGetValue("simulink/blockdiagram.xml", out s)) throw new InvalidDataException("blockdiagram.xml がありません");
            var top = Parse(s).Root.Elements().FirstOrDefault(e => e.Name.LocalName == "Model" || e.Name.LocalName == "Library" || e.Name.LocalName == "Subsystem");
            if (top == null) throw new InvalidDataException("Model / Library 要素がありません");
            m.IsLibrary = top.Name.LocalName == "Library";
            foreach (var p in top.Elements("P")) m.P[(string)p.Attribute("Name") ?? ""] = p.Value;
            foreach (var kv in parts) if (Regex.IsMatch(kv.Key, "configSet\\d*\\.xml$"))
                    foreach (var p in Parse(kv.Value).Descendants("P")) if ((string)p.Attribute("Name") == "FixedStep") m.P["FixedStep"] = p.Value;
            foreach (var p in top.Descendants("P")) if ((string)p.Attribute("Name") == "FixedStep") m.P["FixedStep"] = p.Value;
            var sys = top.Element("System"); if (sys != null) m.Root = Sys(sys, null, m, parts, 0);
        }
        static XDocument Parse(string s)
        {
            using (var r = XmlReader.Create(new StringReader(s.TrimStart('\uFEFF')), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit })) return XDocument.Load(r);
        }
        static SimSystem Sys(XElement e, SimBlock owner, SimModel m, Dictionary<string, string> parts, int depth)
        {
            if (depth > 200) throw new InvalidDataException("階層が深すぎます");
            var rf = (string)e.Attribute("Ref");
            if (rf != null) { string t; if (parts.TryGetValue("simulink/systems/" + rf + ".xml", out t)) e = Parse(t).Root; }
            var s = new SimSystem { Owner = owner, Model = m };
            foreach (var x in e.Elements("Block"))
            {
                var b = new SimBlock { Type = (string)x.Attribute("BlockType") ?? "", Name = (string)x.Attribute("Name") ?? "", Sid = (string)x.Attribute("SID") ?? "", Parent = s };
                foreach (var p in x.Elements("P").Concat(x.Elements("InstanceData").Elements("P"))) { var k = (string)p.Attribute("Name") ?? ""; if (!b.P.ContainsKey(k)) b.P[k] = p.Value; }
                var pc = x.Element("PortCounts");
                if (pc != null)
                {
                    Func<string, int> g = k => { int n; return int.TryParse((string)pc.Attribute(k) ?? "0", out n) ? n : 0; };
                    b.P["#counts"] = "1"; b.In = g("in"); b.Out = g("out"); b.Enable = g("enable"); b.Trigger = g("trigger"); b.State = g("state"); b.LConn = g("lconn"); b.RConn = g("rconn"); b.IfAction = g("ifaction");
                }
                foreach (var q in x.Elements("Mask").Elements("MaskParameter"))
                    b.Mask.Add(new MaskParam { Name = (string)q.Attribute("Name") ?? "", Prompt = (string)q.Element("Prompt") ?? "", Value = (string)q.Element("Value") ?? "" });
                SimModel.Finish(b);
                var sub = x.Element("System"); if (sub != null) b.Sub = Sys(sub, b, m, parts, depth + 1);
                s.Blocks.Add(b);
            }
            foreach (var l in e.Elements("Line")) s.Lines.Add(Line(l));
            foreach (var a in e.Elements("Annotation")) s.Notes.Add((string)a.Attribute("Name") ?? string.Join(" ", a.Elements("P").Where(p => (string)p.Attribute("Name") == "Name").Select(p => p.Value)));
            return s;
        }
        static SimLine Line(XElement e)
        {
            var l = new SimLine();
            foreach (var p in e.Elements("P"))
                switch ((string)p.Attribute("Name"))
                {
                    case "Name": l.Name = p.Value; break;
                    case "Src": l.Src = End(p.Value); break;
                    case "Dst": l.Dst = End(p.Value); break;
                    case "Points": l.Points = SimModel.Pts(p.Value); break;
                }
            foreach (var b in e.Elements("Branch")) l.Branches.Add(Line(b));
            return l;
        }
        static SimEnd End(string s) { int i = s.LastIndexOf('#'); return i < 0 ? null : new SimEnd { Key = s.Substring(0, i), Port = s.Substring(i + 1) }; }
    }

    static class MdlModel
    {
        class Node
        {
            public string Name; public List<KeyValuePair<string, string>> V = new List<KeyValuePair<string, string>>(); public List<Node> C = new List<Node>();
            public string Get(string k, string d = "") { foreach (var x in V) if (x.Key == k) return x.Value; return d; }
        }
        static readonly Regex Open = new Regex(@"^\s*([A-Za-z_$][\w.$]*)\s*\{\s*$"), KV = new Regex(@"^\s*([A-Za-z_$][\w.$]*)\s+(.*?)\s*$");

        public static void Read(SimModel m, string text)
        {
            var root = new Node { Name = "" }; var st = new Stack<Node>(); st.Push(root);
            string key = null; StringBuilder val = null; bool quoted = false;
            Action flush = () => { if (key != null) st.Peek().V.Add(new KeyValuePair<string, string>(key, quoted ? Unesc(val.ToString()) : val.ToString())); key = null; };
            foreach (var raw in text.Split('\n'))
            {
                var ln = raw.TrimEnd('\r'); var t = ln.Trim();
                if (t == "" || t[0] == '#') continue;
                if (t[0] == '"' && key != null) { val.Append(Inner(t)); continue; }
                Match x;
                if (t == "}") { flush(); if (st.Count > 1) st.Pop(); continue; }
                if ((x = Open.Match(ln)).Success) { flush(); var n = new Node { Name = x.Groups[1].Value }; st.Peek().C.Add(n); st.Push(n); continue; }
                if ((x = KV.Match(ln)).Success) { flush(); key = x.Groups[1].Value; var v = x.Groups[2].Value; quoted = v.StartsWith("\""); val = new StringBuilder(quoted ? Inner(v) : v); }
                else if (key != null) val.Append(' ').Append(t);
            }
            flush();
            var top = root.C.FirstOrDefault(n => n.Name == "Model" || n.Name == "Library"); if (top == null) throw new InvalidDataException("Model / Library がありません");
            m.IsLibrary = top.Name == "Library"; m.Version = top.Get("Version");
            foreach (var kv in top.V) m.P[kv.Key] = kv.Value;
            FindStep(top, m);
            var sys = top.C.FirstOrDefault(n => n.Name == "System"); if (sys != null) m.Root = Sys(sys, null, m);
        }
        static void FindStep(Node n, SimModel m) { foreach (var c in n.C) { if (c.Name == "System") continue; var f = c.Get("FixedStep"); if (f != "") m.P["FixedStep"] = f; FindStep(c, m); } }
        static string Inner(string s) { s = s.Substring(1); int i = s.LastIndexOf('"'); return i >= 0 ? s.Substring(0, i) : s; }
        static string Unesc(string s)
        {
            if (s.IndexOf('\\') < 0) return s; var r = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
                if (s[i] == '\\' && i + 1 < s.Length) { i++; r.Append(s[i] == 'n' ? '\n' : s[i] == 't' ? '\t' : s[i]); } else r.Append(s[i]);
            return r.ToString();
        }
        static SimSystem Sys(Node n, SimBlock owner, SimModel m)
        {
            var s = new SimSystem { Owner = owner, Model = m };
            foreach (var c in n.C)
            {
                if (c.Name == "Block")
                {
                    var b = new SimBlock { Type = c.Get("BlockType"), Name = c.Get("Name"), Sid = c.Get("SID"), Parent = s };
                    foreach (var kv in c.V) if (!b.P.ContainsKey(kv.Key)) b.P[kv.Key] = kv.Value;
                    Masks(c, b); SimModel.Finish(b);
                    var sub = c.C.FirstOrDefault(q => q.Name == "System"); if (sub != null) b.Sub = Sys(sub, b, m);
                    s.Blocks.Add(b);
                }
                else if (c.Name == "Line") s.Lines.Add(Line(c));
                else if (c.Name == "Annotation") s.Notes.Add(c.Get("Name"));
            }
            return s;
        }
        static void Masks(Node c, SimBlock b)
        {
            foreach (var o in c.C) if (o.Name == "Object" || o.Name == "Array") { if (o.Get("$ClassName") == "Simulink.MaskParameter") b.Mask.Add(new MaskParam { Name = o.Get("Name"), Prompt = o.Get("Prompt"), Value = o.Get("Value") }); else Masks(o, b); }
            if (b.P.ContainsKey("MaskVariables") && b.Mask.Count == 0)
            {
                var v = b.P["MaskVariables"].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries); var q = b.Get("MaskPromptString").Split('|'); var z = b.Get("MaskValueString").Split('|');
                for (int i = 0; i < v.Length; i++) b.Mask.Add(new MaskParam { Name = v[i].Split('=')[0], Prompt = i < q.Length ? q[i] : "", Value = i < z.Length ? z[i] : "" });
            }
        }
        static SimLine Line(Node n)
        {
            var l = new SimLine { Name = n.Get("Name"), Points = SimModel.Pts(n.Get("Points")) };
            if (n.Get("SrcBlock") != "") l.Src = new SimEnd { Key = n.Get("SrcBlock"), Port = P(n.Get("SrcPort"), "out") };
            if (n.Get("DstBlock") != "") l.Dst = new SimEnd { Key = n.Get("DstBlock"), Port = P(n.Get("DstPort"), "in") };
            foreach (var b in n.C) if (b.Name == "Branch") l.Branches.Add(Line(b));
            return l;
        }
        static string P(string s, string io)
        {
            if (Regex.IsMatch(s, @"^\d+$")) return io + ":" + s;
            var m = Regex.Match(s, @"^([A-Za-z]+)(\d*)$"); return m.Success ? m.Groups[1].Value.ToLowerInvariant() + ":" + (m.Groups[2].Value == "" ? "1" : m.Groups[2].Value) : io + ":1";
        }
    }
}
