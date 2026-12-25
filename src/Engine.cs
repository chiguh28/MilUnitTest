// MATLAB との受け渡し。形式は matlab/PROTOCOL.md
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace MilUnitTest
{
    public class RunResult
    {
        public bool Ok; public string Error = "", Html = "", Version = "";
        public List<string> Warn = new List<string>(); public List<string[]> Types = new List<string[]>(); public List<Cov> Objs = new List<Cov>(); public Dictionary<string, int[]> Totals = new Dictionary<string, int[]>();
        public Dictionary<int, int> Cases = new Dictionary<int, int>(); public Dictionary<int, Dictionary<int, double[]>> U = new Dictionary<int, Dictionary<int, double[]>>(), Y = new Dictionary<int, Dictionary<int, double[]>>();
    }
    public interface IEngine { bool Available { get; } void Execute(string jobFile, Action<string> log); void SelfCheck(string folder, Action<string> log); }

    public static class Job
    {
        static string R(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
        public static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "").Replace("\t", "\\t"); }
        public static string Unesc(string s)
        {
            var r = new StringBuilder(); for (int i = 0; i < s.Length; i++) if (s[i] == '\\' && i + 1 < s.Length) { i++; r.Append(s[i] == 'n' ? '\n' : s[i] == 't' ? '\t' : s[i]); } else r.Append(s[i]); return r.ToString();
        }
        public static string Write(Suite s, string folder, string cmd, string lib, bool cov)
        {
            Directory.CreateDirectory(folder); foreach (var f in new[] { "result.txt", "progress.txt" }) File.Delete(Path.Combine(folder, f));
            var l = new List<string>(); Action<object[]> add = a => l.Add(string.Join("\t", a.Select(x => Esc(Convert.ToString(x, CultureInfo.InvariantCulture)))));
            add(new object[] { "cmd", cmd }); add(new object[] { "lib", lib }); add(new object[] { "block", s.Block }); if (cmd == "types") add(new object[] { "caller", s.Caller }); add(new object[] { "ts", R(s.Ts) }); add(new object[] { "maxtime", s.MaxTime }); add(new object[] { "cov", cov ? 1 : 0 });
            for (int i = 0; i < s.In.Count; i++) { var q = s.In[i]; add(new object[] { "in", i + 1, q.Name, q.Kind, q.Type, q.Min, q.Max, R(q.Init), q.Fb }); }
            for (int i = 0; i < s.Out.Count; i++) add(new object[] { "out", i + 1, s.Out[i].Name, s.Out[i].Port, s.Out[i].Elem });
            if (cmd == "run") foreach (var p in s.Pats) { add(new object[] { "case", p.No, p.N }); for (int i = 0; i < s.In.Count; i++) if (!s.In[i].Auto) add(new object[] { "u", p.No, i + 1, string.Join(" ", p.In[i].Select(R)) }); }
            var file = Path.Combine(folder, "job.txt"); File.WriteAllText(file, string.Join("\n", l) + "\n", new UTF8Encoding(false)); return file;
        }
        static double Num(string s)
        {
            if (string.Equals(s, "NaN", StringComparison.OrdinalIgnoreCase)) return double.NaN; if (s.TrimStart('-', '+').ToLowerInvariant() == "inf") return s[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity; return double.Parse(s, CultureInfo.InvariantCulture);
        }
        public static RunResult Read(string file)
        {
            var r = new RunResult(); if (!File.Exists(file)) { r.Error = "MATLAB から結果が返りませんでした（result.txt がありません）"; return r; }
            Func<string, double[]> vec = t => t.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(Num).ToArray(); bool done = false;
            foreach (var ln in File.ReadAllText(file, Encoding.UTF8).Split('\n'))
            {
                var f = ln.TrimEnd('\r').Split('\t').Select(Unesc).ToArray(); if (f[0] == "") continue;
                switch (f[0])
                {
                    case "status": r.Ok = f[1] == "ok"; done = true; break;
                    case "error": r.Error += (r.Error == "" ? "" : "\n") + f[1]; break;
                    case "warn": r.Warn.Add(f[1]); break;
                    case "type": r.Types.Add(new[] { f[1], f[2], f.Length > 3 ? f[3] : "" }); break;
                    case "html": r.Html = f[1]; break;
                    case "version": r.Version = f[1]; break;
                    case "case": r.Cases[int.Parse(f[1])] = int.Parse(f[2]); break;
                    case "u": case "y": { var d = f[0] == "u" ? r.U : r.Y; int n = int.Parse(f[1]); if (!d.ContainsKey(n)) d[n] = new Dictionary<int, double[]>(); d[n][int.Parse(f[2])] = vec(f[3]); break; }
                    case "obj": r.Objs.Add(new Cov { Kind = f[1], Block = f[2], Text = f[3], Hit = f[4] == "1", State = f.Length > 5 ? f[5] : "" }); break;
                    case "cov": r.Totals[f[1]] = new[] { int.Parse(f[2]), int.Parse(f[3]) }; break;
                }
            }
            if (!done) r.Error = "結果ファイルが途中で切れています"; if (!r.Ok && r.Error == "") r.Error = "原因の説明がないエラーです"; return r;
        }
        /// <summary>生成結果を取り込む。自動パターンだけ置き換え、手動は残す</summary>
        public static void ApplyGenerated(Suite s, RunResult r)
        {
            var man = s.Pats.Where(p => p.Source != "自動").ToList(); s.Pats.Clear();
            foreach (var c in r.Cases.OrderBy(x => x.Key))
            {
                var p = s.Add("自動生成 " + (s.Pats.Count + 1), "自動", Math.Max(1, c.Value)); Dictionary<int, double[]> u; if (!r.U.TryGetValue(c.Key, out u)) u = new Dictionary<int, double[]>();
                foreach (var kv in u) { if (kv.Key < 1 || kv.Key > s.In.Count || kv.Value.Length != p.N) throw new InvalidDataException("生成結果の入力 " + kv.Key + " の長さか番号が合いません"); p.In[kv.Key - 1] = kv.Value; }
                Seg.Recut(p);
            }
            s.Pats.AddRange(man); s.Objs = r.Objs; s.Totals = r.Totals; s.CovKind = man.Count == 0 ? "生成時の見込み" : ""; s.Html = ""; if (man.Count > 0) { s.Objs = new List<Cov>(); s.Totals = new Dictionary<string, int[]>(); }
        }
        /// <summary>呼び出し元で決まった型を入れる。入れられなかった信号の説明を返す</summary>
        public static List<string> ApplyTypes(Suite s, RunResult r)
        {
            var bad = new List<string>(); bool changed = false;
            foreach (var t in r.Types)
            {
                bool isIn = t[0] == "in"; int i = int.Parse(t[1]) - 1; if (i < 0 || i >= (isIn ? s.In.Count : s.Out.Count)) throw new InvalidDataException("型の結果の番号が入出力と合いません");
                var name = isIn ? s.In[i].Name : s.Out[i].Name; var old = isIn ? s.In[i].Type : s.Out[i].Type;
                if (!Interface.Types.Contains(t[2])) { bad.Add(name + ": " + (t[2] == "" ? "型を1つに決められません" : t[2] + " は未対応の型です")); continue; }
                if (old == t[2]) continue; changed = true;
                if (isIn) s.In[i].Type = t[2]; else { s.Out[i].Type = t[2]; if (Seg.IsInt(t[2]) && s.Out[i].Tol == 1e-6) s.Out[i].Tol = 0; }
            }
            if (changed) s.DirtyAll(); return bad;
        }
        public static List<double[]> OutOf(Suite s, Pattern p, RunResult r)
        {
            Dictionary<int, double[]> y; if (!r.Y.TryGetValue(p.No, out y)) throw new InvalidDataException("No." + p.No + " の出力がありません");
            var l = new List<double[]>(); for (int o = 1; o <= s.Out.Count; o++) { double[] v; if (!y.TryGetValue(o, out v) || v.Length != p.N) throw new InvalidDataException("No." + p.No + " の出力 " + s.Out[o - 1].Name + " のステップ数が合いません"); l.Add(v); } return l;
        }
    }

    public class MatlabEngine : IEngine
    {
        object app; readonly string scripts;
        public MatlabEngine() { scripts = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "matlab"); }
        static Type Prog() { return Type.GetTypeFromProgID("Matlab.Application.8.5") ?? Type.GetTypeFromProgID("Matlab.Application"); } // 8.5 = R2015a
        public bool Available { get { return Prog() != null; } }
        static string Q(string s) { return "'" + s.Replace("'", "''") + "'"; }
        void Call(string cmd, Action<string> log)
        {
            if (!Available) throw new InvalidOperationException("このPCには MATLAB が見つかりません。MATLAB の入ったPCで実行してください。\n入っているのに出る場合は、管理者のコマンドプロンプトで matlab /regserver を1回実行してください。");
            for (int i = 0; ; i++)
            {
                if (app == null) { log("MATLAB を起動しています"); app = Activator.CreateInstance(Prog()); }
                try { var o = app.GetType().InvokeMember("Execute", BindingFlags.InvokeMethod, null, app, new object[] { "addpath(" + Q(scripts) + "); " + cmd }); if (o != null && o.ToString().Trim() != "") log(o.ToString().Trim()); return; }
                catch (TargetInvocationException e) { app = null; if (i > 0) throw new InvalidOperationException("MATLAB との接続が切れました: " + (e.InnerException ?? e).Message); log("MATLAB につなぎ直します"); }
            }
        }
        public void Execute(string jobFile, Action<string> log) { Call("mut_main(" + Q(jobFile) + ");", log); }
        public void SelfCheck(string folder, Action<string> log) { Directory.CreateDirectory(folder); Call("mut_selfcheck(" + Q(folder) + ");", log); }
    }

    public static class Svn
    {
        /// <summary>作業コピーのフォルダを指定リビジョンで取り出す。svn.exe が必要</summary>
        public static string Export(string folder, string rev, string dest)
        {
            rev = (rev ?? "").Trim().TrimStart('r'); if (!System.Text.RegularExpressions.Regex.IsMatch(rev, @"^(\d+|BASE|HEAD)$")) throw new ArgumentException("リビジョンは番号か BASE / HEAD で入れてください");
            var to = Path.Combine(dest, "prev_" + rev); if (rev == "BASE" || rev == "HEAD") to += "_" + DateTime.Now.ToString("yyyyMMddHHmmss"); else if (Directory.Exists(to)) return to;
            Directory.CreateDirectory(dest); var tmp = to + "_tmp" + DateTime.Now.Ticks;
            var i = new System.Diagnostics.ProcessStartInfo("svn", "export --non-interactive -r " + rev + " \"" + folder.TrimEnd('\\') + "@\" \"" + tmp + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            try { using (var p = System.Diagnostics.Process.Start(i)) { var err = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new InvalidOperationException("SVN から取り出せませんでした:\n" + err.Trim()); } }
            catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("svn コマンドが見つかりません。TortoiseSVN の「command line client tools」を入れるか、取り出し済みのモデルをファイルで選んでください。"); }
            Directory.Move(tmp, to); return to;
        }
    }
}
