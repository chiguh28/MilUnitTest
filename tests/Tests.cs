using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MilUnitTest;

/// <summary>MATLAB の代わりにダミー計算をするテスト専用エンジン。result.txt は本物と同じ形式で書く</summary>
class FakeEngine : IEngine
{
    public bool Available { get { return true; } }
    public void SelfCheck(string f, Action<string> log) { }
    public void Execute(string job, Action<string> log)
    {
        var L = File.ReadAllLines(job).Select(l => l.Split('\t')).ToList(); var dir = Path.GetDirectoryName(job); var o = new StringBuilder("version\tfake\n"); bool gen = L.Any(l => l[0] == "cmd" && l[1] == "generate");
        if (L.Any(l => l[0] == "cmd" && l[1] == "types")) { foreach (var q in L.Where(l => l[0] == "in" || l[0] == "out")) o.Append("type\t" + q[0] + "\t" + q[1] + "\t" + (q[0] == "in" && q[4] == "" ? "single" : q[0] == "in" ? q[4] : "uint16") + "\n"); File.WriteAllText(Path.Combine(dir, "result.txt"), o + "status\tok\n"); return; }
        int lim = L.First(l => l[0] == "lib")[1].Contains("prev") ? 3 : 5; // 要求が lim ステップ続くと Out=1
        File.AppendAllText(Path.Combine(dir, "progress.txt"), "fake\n"); int hits = 1;
        if (gen) { o.Append("case\t1\t3\nu\t1\t1\t1 1 1\n"); }
        else foreach (var c in L.Where(l => l[0] == "case")) { var u = L.First(l => l[0] == "u" && l[1] == c[1] && l[2] == "1")[3].Split(' ').Select(double.Parse).ToArray(); int n = 0; var y = u.Select(v => { n = v > 0 ? n + 1 : 0; return n >= lim ? 1 : 0; }).ToArray(); if (y.Contains(1)) hits = 2; foreach (var q in L.Where(l => l[0] == "out")) o.Append("y\t" + c[1] + "\t" + q[1] + "\t" + string.Join(" ", y) + "\n"); }
        o.Append("obj\tDecision\tLib/Sub/Sw\tn >= lim = false\t1\t\nobj\tDecision\tLib/Sub/Sw\tn >= lim = true\t" + (hits - 1) + "\tundecided\ncov\tDecision\t" + hits + "\t2\ncov\tCondition\t0\t0\ncov\tMCDC\t0\t0\nstatus\tok\n"); File.WriteAllText(Path.Combine(dir, "result.txt"), o.ToString());
    }
}

static class Tests
{
    static int fail, n;
    static void Ok(string name, bool c, object got = null) { n++; if (!c) { fail++; Console.WriteLine("FAIL " + name + "  got=" + got); } else Console.WriteLine("ok   " + name); }
    static void Throws(string name, Action a) { try { a(); Ok(name, false, "no exception"); } catch (Exception e) { Ok(name, !(e is NullReferenceException), e.GetType().Name); } }
    static string Tmp(string f) { return Path.Combine(Path.GetTempPath(), "mut_test", f); }

    [STAThread] static int Main(string[] a)
    {
        Console.OutputEncoding = new UTF8Encoding(false); if (a.Length > 1) return UiTest.Go(a[0], a[1]); var data = a[0]; Directory.CreateDirectory(Tmp("")); Files(data); Segments(); Mdl(); Flow(); Sets(); Types(); Bus(Path.Combine(data, @"..\sample\patterns")); Svns();
        Console.WriteLine(string.Format("{0} tests, {1} failed", n, fail)); return fail == 0 ? 0 : 1;
    }
    static void Files(string dir)
    {
        if (!File.Exists(Path.Combine(dir, "Lib_Turbo_Shaft_TMATS.mdl"))) { Console.WriteLine("SKIP 公開モデルの読み込み: testdata/README.md の手順でモデルを置くと実行します"); return; }
        foreach (var f in Directory.GetFiles(dir).Where(x => x.EndsWith(".slx") || x.EndsWith(".mdl")))
        {
            var m = SimModel.Load(f); var all = m.Root.All().ToList(); int ends = 0, lost = 0;
            var sys = new List<SimSystem> { m.Root }; sys.AddRange(all.Where(b => b.Sub != null).Select(b => b.Sub));
            Action<SimSystem, SimLine> w = null; w = (s, l) => { foreach (var e in new[] { l.Src, l.Dst }) if (e != null) { ends++; if (s.Find(e.Key) == null) lost++; } foreach (var b in l.Branches) w(s, b); }; foreach (var s in sys) foreach (var l in s.Lines) w(s, l);
            Ok(string.Format("{0}: {1}ブロック {2}サブシステム 線の端{3}", Path.GetFileName(f), all.Count, all.Count(b => b.IsSubsystem), ends), all.Count > 3 && lost == 0 && ends > 0 && all.All(b => b.W > 0), "lost=" + lost + " nosize=" + all.Count(b => b.W <= 0));
        }
        var t = SimModel.Load(Path.Combine(dir, "Lib_Turbo_Shaft_TMATS.mdl")); Ok("R2015a のライブラリ", t.IsLibrary && t.Version == "8.5"); var sh = t.Root.Blocks.First(b => b.IsSubsystem); var su = Interface.Build(t, sh);
        Ok("入出力の数がブロックのポート数と一致", su.In.Count == sh.In && su.Out.Count == sh.Out && sh.In == 3, su.In.Count + "/" + su.Out.Count); Ok("パス", su.Block == "Lib_Turbo_Shaft_TMATS/Shaft", su.Block); Ok("マスク", sh.Mask.Any(q => q.Name == "Shaft_Inertia_M"));
    }
    static void Segments()
    {
        Ok("_old だけ拾う", new[] { "FanOn_old", "x_old1", "a_old_b" }.All(x => Interface.Old.IsMatch(x)) && !new[] { "Threshold", "Hold", "FanOn_Old", "_older", "oldFan" }.Any(x => Interface.Old.IsMatch(x)));
        var s = new Suite { Ts = 0.01 }; s.In.Add(new SigIn { Name = "u" }); s.Out.Add(new SigOut { Name = "y", Type = "uint8" }); var p = s.Add("t", "手動", 100);
        Ok("初期は1区間", p.Cuts.SequenceEqual(new[] { 0 })); Seg.Cut(p, 50); Ok("増減", Seg.PutExp(p, 0, 0, 49, "1＞50", true) && p.Exp[0][9] == 10); Seg.PutExp(p, 0, 50, 99, "50", true); Ok("表示", Seg.Text(p.Exp[0], 0, 49, true) == "1→50" && Seg.Text(p.Exp[0], 50, 99, true) == "50"); Ok("全ステップ判定", p.Judged == 100);
        Ok("不正値は拒否", !Seg.PutExp(p, 0, 0, 49, "abc", true) && !Seg.PutIn(p, 0, 0, 49, "", false) && p.Exp[0][9] == 10); Ok("負の増減", Seg.Parse("-5>-1", 5, false).SequenceEqual(new double[] { -5, -4, -3, -2, -1 }));
        Seg.Merge(p, 50); Ok("まとめる", p.Cuts.Count <= 2 && p.Exp[0][99] == 50, string.Join(",", p.Cuts)); Seg.Resize(p, 200); Ok("ステップ数変更", p.In[0].Length == 200 && p.Exp[0].Length == 200 && !p.Exp[0][150].HasValue); Seg.Resize(p, 1); Ok("1ステップ", p.Cuts.Count == 1);
        p.Res = new List<double[]> { new[] { 1.0 } }; Ok("判定OK", s.Verdict(p) == "OK"); p.Res[0][0] = 2; Ok("判定NG", s.Verdict(p) == "NG"); p.Res[0][0] = double.NaN; Ok("NaN は NG", s.Verdict(p) == "NG");
    }
    static void Mdl()
    {
        var f = Tmp("和文.mdl"); var text = "Library {\n  Name \"和文\"\n  Version 8.5\n  SavedCharacterEncoding \"Shift_JIS\"\n  System {\n    Name \"和文\"\n    Block {\n      BlockType SubSystem\n      Name \"表示/判定\\n2行\"\n      SID \"1\"\n      Ports [2, 1]\n      Position [10, 10, 60, 60]\n      MaskPromptString \"周期 [ms]|係数\"\n      MaskVariables \"prd=@1;k=@2;\"\n      MaskValueString \"10|cGain\"\n      System {\n        Name \"x\"\n        Block {\n          BlockType Inport\n          Name \"A\"\n          Position [0, 0, 30, 14]\n        }\n        Block {\n          BlockType Inport\n          Name \"Y_old\"\n          Port \"2\"\n          Position [0, 40, 30, 54]\n        }\n        Block {\n          BlockType Outport\n          Name \"Y\"\n          Position [90, 0, 120, 14]\n          OutDataTypeStr \"boo\"\n          \"lean\"\n        }\n        Line {\n          SrcBlock \"A\"\n          SrcPort 1\n          Points [10, 0; 0, 5]\n          Branch {\n            DstBlock \"Y\"\n            DstPort 1\n          }\n        }\n      }\n    }\n  }\n}\n";
        File.WriteAllBytes(f, Encoding.GetEncoding(932).GetBytes(text)); File.WriteAllBytes(Tmp("param.m"), Encoding.GetEncoding(932).GetBytes("% 定数\r\ncGain = 0.5; % 係数\r\nMAP = [1 2;\r\n 3 4]; % マップ\r\nif cGain == 1, end\r\n")); File.WriteAllText(Tmp("fn.m"), "function fn()\nzzz = 1;\n");
        var m = SimModel.Load(f); var b = m.Root.Blocks[0]; Ok("日本語名（CP932・表のダメ文字）", b.Name == "表示/判定\n2行", b.Name); Ok("パスの / を二重に", b.Path == "和文/表示//判定\n2行"); var s = Interface.Build(m, b); Ok("old の相手", s.In[1].Kind == "old" && s.In[1].Fb == 1 && s.In[1].Auto); Ok("複数行の文字列", s.Out[0].Type == "boolean", s.Out[0].Type);
        var v = MFiles.Read(Tmp("")); Ok("Mファイル", v.Count == 2 && v[1].Expr == "[1 2; 3 4]" && v[0].Note == "係数", string.Join("|", v.Select(x => x.Name + "=" + x.Expr))); Ok("使っている定数だけ", MFiles.UsedBy(b, v).Select(x => x.Name).SequenceEqual(new[] { "cGain" })); var pr = Interface.Periods(m, b, v); Ok("周期 10ms を秒に", pr.Count > 0 && Math.Abs(pr[0].Sec - 0.01) < 1e-12, pr.Count);
        File.WriteAllText(Tmp("bad.mdl"), "hello"); Throws("壊れたファイルは説明つきで失敗", () => SimModel.Load(Tmp("bad.mdl")));
    }
    static RunResult Go(Suite s, string cmd, string lib, bool cov) { var j = Job.Write(s, Tmp("job"), cmd, lib, cov); new FakeEngine().Execute(j, x => { }); return Job.Read(Tmp("job\\result.txt")); }
    static void Flow()
    {
        var s = new Suite { Lib = "now", Block = "Lib/a\nb", Ts = 0.01 }; s.In.Add(new SigIn { Name = "Req" }); s.In.Add(new SigIn { Name = "Out_old", Kind = "old", Fb = 1 }); s.Out.Add(new SigOut { Name = "Out", Type = "boolean" });
        Job.ApplyGenerated(s, Go(s, "generate", s.Lib, true)); Ok("生成の取り込み", s.Pats.Count == 1 && s.Pats[0].N == 3 && s.CovKind == "生成時の見込み" && s.Missing.Count() == 1); Ok("改行を含むパス", File.ReadAllText(Tmp("job\\job.txt")).Contains("block\tLib/a\\nb\n"));
        var p = s.Add("手動", "手動", 100); Seg.PutIn(p, 0, 0, 99, "1", false); s.Dirty(p); Ok("編集で未計測", s.CovKind == "");
        var r = Go(s, "run", "prev", false); foreach (var q in s.Pats) s.ApplyPrev(q, Job.OutOf(s, q, r)); Ok("前の版の期待値", p.Judged == 100 && p.Cuts.SequenceEqual(new[] { 0, 2 }), string.Join(",", p.Cuts));
        r = Go(s, "run", s.Lib, true); foreach (var q in s.Pats) q.Res = Job.OutOf(s, q, r); s.Objs = r.Objs; s.Totals = r.Totals; s.CovKind = "実測"; Ok("変わった区間だけ NG", s.Verdict(p) == "NG" && s.BadCount(p, 0, 0, 99) == 2, s.BadCount(p, 0, 0, 99)); Ok("カバレッジ100%でも NG なら不合格", s.CovFull && !s.Passed);
        Seg.PutExp(p, 0, 2, 3, "0", true); Ok("直すと合格", s.Verdict(p) == "OK" && s.Verdict(s.Pats[0]) == "NG", s.Verdict(s.Pats[0])); Seg.PutExp(s.Pats[0], 0, 2, 2, "0", true); Ok("全体合格", s.Passed);
        var x = Tmp("r.xlsx"); Xlsx.Save(x, Report.Build(s, new List<MVar> { new MVar { Name = "k", Expr = "<1&2>", Note = "", File = "p.m" } }, "fake")); Ok("xlsx", new FileInfo(x).Length > 2000);
        Store.Save(s, Tmp("t.xml")); Store.Save(s, Tmp("t.xml")); var l = Store.Load(Tmp("t.xml")); Ok("保存と復元", l.Block == s.Block && l.Pats[1].Exp[0].SequenceEqual(p.Exp[0]) && l.Pats[1].Org[0].SequenceEqual(p.Org[0]) && l.In[1].Fb == 1 && l.Pats[1].Cuts.SequenceEqual(p.Cuts));
        var now = new Suite(); now.In.Add(new SigIn { Name = "New" }); now.In.Add(new SigIn { Name = "Req" }); now.Out.Add(new SigOut { Name = "Out" }); var msg = Store.Rebind(l, now); Ok("入出力の変化を名前で追従", msg.Count == 2 && l.Pats[1].In.Count == 2 && l.Pats[1].In[1][0] == 1 && l.Pats[1].Exp[0][99] == 1, string.Join("/", msg));
        File.WriteAllText(Tmp("e.txt"), "error\tだめ\nstatus\terror\n"); var er = Job.Read(Tmp("e.txt")); Ok("エラーを伝える", !er.Ok && er.Error == "だめ"); File.WriteAllText(Tmp("e.txt"), "y\t1\t1\t0\n"); Ok("途中で切れた結果は失敗", !Job.Read(Tmp("e.txt")).Ok); Throws("ステップ数違いは失敗", () => Job.OutOf(s, p, new RunResult { Y = new Dictionary<int, Dictionary<int, double[]>> { { p.No, new Dictionary<int, double[]> { { 1, new double[3] } } } } }));
    }
    static void Sets()
    {
        var s = new Suite(); s.Objs.Add(new Cov { Kind = "Decision", Block = "b", Text = "t" }); s.Totals["Decision"] = new[] { 3, 4 }; s.CovKind = "実測"; Ok("未達", !s.CovFull); s.Totals["Decision"] = new[] { 4, 4 }; Ok("結果が欠けたら合格にしない", !s.CovFull); s.Totals["Condition"] = s.Totals["MCDC"] = new[] { 0, 0 }; Ok("対象なしは合格", s.CovFull); s.Totals["Decision"] = new[] { 3, 4 }; s.Excl[s.Objs[0].Key] = "理由"; Ok("除外で100%", s.CovFull && s.Cover("Decision")[2] == 1);
    }
    static void Bus(string dir)
    {
        var m = SimModel.Load(Path.Combine(dir, "Sample_Lib.mdl")); Func<string, Suite> S = n => Interface.Build(m, m.Root.Blocks.First(b => b.Name == n)); Func<Suite, string> O = s => string.Join(" ", s.Out.Select(o => o.Name + ":" + o.Type + ":" + o.Port + ":" + o.Elem)), I = s => string.Join(" ", s.In.Select(i => i.Name + ":" + i.Type + ":" + i.Fb));
        var p1 = S("P1_FanCtrl"); Ok("バスを信号ごとに分ける", O(p1) == "B_FanOn:boolean:1:B_FanOn U2_FanTime:uint16:1:U2_FanTime", O(p1)); Ok("接頭辞から型、_old はバスの中の信号", I(p1) == "S2_Thw:int16:0 B_AcSw:boolean:0 U2_VehSpd:uint16:0 U2_FanTime_old:uint16:2", I(p1)); Ok("整数の許容差は 0", p1.Out.All(o => o.Tol == 0));
        var p2 = S("P2_PumpCtrl"); Ok("パターン2", O(p2) == "B_PumpReq:boolean:1:B_PumpReq U2_PumpTime:uint16:1:U2_PumpTime U1_PumpDuty:uint8:1:U1_PumpDuty" && p2.In[2].Fb == 2, O(p2));
        var p3 = S("P3_ValveCtrl"); Ok("内側で作ったバスもたどる", O(p3) == "B_ValveAct:boolean:1:B_ValveAct S2_ValvePos:int16:1:S2_ValvePos" && p3.In[3].Fb == 2, O(p3)); int depth = 0; for (var b = m.Root.All().First(x => x.Name == "RateLimit"); b != null; b = b.Parent.Owner) depth++; Ok("5階層", depth == 5, depth);
        foreach (var s in new[] { p1, p2, p3 }) Ok("型がすべて決まる", !s.NoType.Any(), string.Join(",", s.NoType));
        Ok("全部の型の接頭辞", string.Join(",", "B_a U1_a U2_a U4_a S1_a S2_a S4_a a U1a XU1_a".Split(' ').Select(Interface.PrefixType)) == "boolean,uint8,uint16,uint32,int8,int16,int32,,,");
        var v = MFiles.Read(dir); Ok("見本の周期", Interface.Periods(m, m.Root.Blocks[0], v).Any(q => q.Sec == 0.01)); var j = File.ReadAllText(Job.Write(p1, Tmp("job"), "run", p1.Lib, true)); Ok("出力のポートと要素を渡す", j.Contains("out\t2\tU2_FanTime\t1\tU2_FanTime\n"), j);
        p1.Out[1].Tol = 3; Store.Save(p1, Tmp("b.xml")); var l = Store.Load(Tmp("b.xml")); Ok("バスの対応を保存", O(l) == O(p1)); l.In[0].Type = ""; l.Out[1].Elem = ""; var msg = Store.Rebind(l, S("P1_FanCtrl")); Ok("前に保存したテストにも型と対応を補う", msg.Count == 0 && l.In[0].Type == "int16" && l.Out[1].Elem == "U2_FanTime" && l.Out[1].Tol == 3);
        var old = File.ReadAllText(Tmp("b.xml")).Replace(" port=\"1\"", ""); File.WriteAllText(Tmp("b.xml"), old); Ok("ポート番号のない前の形式", Store.Load(Tmp("b.xml")).Out[1].Port == 2);
        // 入れ子のバス・From/Goto・名前のない信号
        Func<string, string, string, string> B = (t, n, x) => "Block {\nBlockType " + t + "\nName \"" + n + "\"\nPosition [0, 0, 30, 30]\n" + x + "}\n"; Func<string, int, string, int, string, string> L = (a, ap, b, bp, n) => "Line {\n" + (n == "" ? "" : "Name \"" + n + "\"\n") + "SrcBlock \"" + a + "\"\nSrcPort " + ap + "\nDstBlock \"" + b + "\"\nDstPort " + bp + "\n}\n";
        File.WriteAllText(Tmp("nest.mdl"), "Library {\nName \"nest\"\nSystem {\nName \"nest\"\n" + B("SubSystem", "S", "Ports [1, 1]\nSystem {\nName \"S\"\n" + B("Inport", "U1_a", "") + B("BusCreator", "In", "Ports [2, 1]\n") + B("BusCreator", "Out", "Ports [2, 1]\n") + B("Goto", "G", "GotoTag \"T\"\n") + B("From", "F", "GotoTag \"T\"\n") + B("Outport", "O", "") + L("U1_a", 1, "In", 1, "U1_x") + L("U1_a", 1, "In", 2, "") + L("In", 1, "G", 1, "") + L("F", 1, "Out", 1, "Sub") + L("U1_a", 1, "Out", 2, "B_y") + L("Out", 1, "O", 1, "") + "}\n") + "}\n}\n"); var nb = SimModel.Load(Tmp("nest.mdl")); var ns = Interface.Build(nb, nb.Root.Blocks[0]); Ok("入れ子のバス", O(ns) == "Sub.U1_x:uint8:1:Sub.U1_x Sub.signal2::1:Sub.signal2 B_y:boolean:1:B_y", O(ns));
    }
    static void Types()
    {
        var s = new Suite { Lib = "now", Block = "Lib/a", Caller = "c:\\m\\Main.slx" }; s.In.Add(new SigIn { Name = "A" }); s.In.Add(new SigIn { Name = "B", Type = "boolean" }); s.In.Add(new SigIn { Name = "Y_old", Kind = "old", Fb = 1 }); s.Out.Add(new SigOut { Name = "Y", Tol = 1e-6 });
        Ok("型が未設定の入力を挙げる", s.NoType.SequenceEqual(new[] { "A", "Y_old" }), string.Join(",", s.NoType)); var p = s.Add("p", "手動", 3); p.Res = new List<double[]> { new double[3] };
        var r = Go(s, "types", s.Lib, false); Ok("呼び出し元を渡す", File.ReadAllText(Tmp("job\\job.txt")).Contains("caller\tc:\\\\m\\\\Main.slx\n")); var bad = Job.ApplyTypes(s, r); Ok("呼び出し元の型が入る", s.In[0].Type == "single" && s.In[1].Type == "boolean" && s.Out[0].Type == "uint16" && !s.NoType.Any() && bad.Count == 0); Ok("整数の出力は許容差 0", s.Out[0].Tol == 0); Ok("型が変わったら結果を捨てる", p.Res == null);
        p.Res = new List<double[]> { new double[3] }; Job.ApplyTypes(s, r); Ok("型が同じなら結果を残す", p.Res != null);
        r.Types[0][2] = "sfix16_En4"; bad = Job.ApplyTypes(s, r); Ok("未対応の型は入れずに知らせる", bad.Count == 1 && bad[0].Contains("A") && s.In[0].Type == "single"); r.Types[0][2] = ""; s.In[0].Type = ""; bad = Job.ApplyTypes(s, r); Ok("決まらない型は未設定のまま知らせる", bad.Count == 1 && s.In[0].Type == "");
        Store.Save(s, Tmp("c.xml")); Ok("呼び出し元を保存", Store.Load(Tmp("c.xml")).Caller == s.Caller); File.WriteAllText(Tmp("c.xml"), File.ReadAllText(Tmp("c.xml")).Replace("caller=", "old=")); Ok("前の形式も読める", Store.Load(Tmp("c.xml")).Caller == "");
    }
    static void Svns() { Throws("SVN リビジョンの検査", () => Svn.Export("c:\\x", "1 & calc", Tmp("svn"))); }
}
