using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using MilUnitTest;

static class UiTest
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    static int fail; static MainWindow w; static string outDir; static string told = "";
    static void Ok(string n, bool c, object got = null) { if (!c) fail++; Console.WriteLine((c ? "ok   " : "FAIL ") + n + (c ? "" : "  got=" + got)); }
    static void Shot(string n) { w.UpdateLayout(); var c = (FrameworkElement)w.Content; var r = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); r.Render(c); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); using (var f = File.Create(Path.Combine(outDir, n + ".png"))) e.Save(f); }
    static object F(string n) { return typeof(MainWindow).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w); }
    static Test T { get { return (Test)F("cur"); } }
    static Task Idle() { return Task.Delay(250); }
    static async Task Type(string key, string v) { var t = MainWindow.Find<TextBox>((DependencyObject)w.Content).First(x => key.Equals(x.Tag)); t.Focus(); t.Text = v; Keyboard.ClearFocus(); w.Focus(); await Idle(); }
    static async Task Click(string s) { var b = MainWindow.Find<Button>((DependencyObject)w.Content).First(x => s.Equals(x.Content)); b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Idle(); for (int i = 0; i < 100 && (bool)F("busy"); i++) await Task.Delay(50); await Idle(); }

    public static int Go(string data, string shots)
    {
        outDir = shots; var o = Path.Combine(Path.GetTempPath(), "mut_ui"); if (Directory.Exists(o)) Directory.Delete(o, true); var app = new Application(); w = new MainWindow(new FakeEngine(), o) { ShowInTaskbar = false, Topmost = true }; w.Ask = (t, m) => true; w.Tell = m => { told = m; Console.WriteLine("     [表示] " + m.Replace("\n", " ")); }; w.Input = (t, m, d) => "到達しないため";
        w.Loaded += async (s, e) => { try { await Steps(data); } catch (Exception x) { fail++; Console.WriteLine("FAIL " + x); } w.Close(); app.Shutdown(); }; app.Run(w); Console.WriteLine("UI failed: " + fail); return fail;
    }
    static async Task Steps(string data)
    {
        var d = w.Dia; w.OpenModel(Path.Combine(data, @"downloaded\JT9D_Model_Dyn.mdl")); await Idle(); await Idle(); Ok("NASAモデルを表示", d.System.Blocks.Count == 9 && d.Zoom > 0); Shot("1_nasa");
        w.OpenModel(Path.Combine(data, @"downloaded\Lib_Turbo_Shaft_TMATS.mdl")); await Idle(); w.OpenBlock(d.System.Blocks[0]); await Idle(); await Idle(); Ok("R2015aライブラリの中へ", d.System.Owner.Name == "Shaft"); Shot("2_shaft");
        w.OpenModel(Path.Combine(data, @"sample\now\EngCool_Lib.mdl")); await Idle(); var root = (TreeViewItem)w.Tree.Items[0]; var cool = (TreeViewItem)root.Items[0]; cool.IsSelected = true; await Idle(); Ok("左の CoolCtrl をクリックで中へ", d.System.Owner.Name == "CoolCtrl"); root.IsSelected = true; await Idle(); Ok("左のライブラリ名でトップへ", d.System.Owner == null);
        cool.IsSelected = true; await Idle(); await Idle(); Shot("3_cool");
        // 実際の Windows メッセージでマウス操作
        var h = new WindowInteropHelper(w).Handle; var at = d.TranslatePoint(new Point(400, 200), (UIElement)w.Content); var dpi = PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice; Func<Point, IntPtr> L = p => { var q = dpi.Transform(p); return (IntPtr)(((int)q.Y << 16) | ((int)q.X & 0xffff)); }; Func<Point, IntPtr> SL = p => { var q = ((UIElement)w.Content).PointToScreen(p); return (IntPtr)(((int)q.Y << 16) | ((int)q.X & 0xffff)); };
        double z = d.Zoom; SendMessage(h, 0x200, IntPtr.Zero, L(at)); SendMessage(h, 0x20A, (IntPtr)(120 << 16), SL(at)); await Idle(); Ok("ホイール前で拡大", d.Zoom > z * 1.1, d.Zoom / z); z = d.Zoom; SendMessage(h, 0x20A, (IntPtr)(-120 << 16), SL(at)); await Idle(); Ok("ホイール後ろで縮小", d.Zoom < z / 1.1, d.Zoom / z);
        var a0 = d.Offset; SendMessage(h, 0x207, (IntPtr)0x10, L(at)); var to = at + new Vector(60, 40); for (int i = 1; i <= 4; i++) { SendMessage(h, 0x200, (IntPtr)0x10, L(at + new Vector(15 * i, 10 * i))); await Task.Delay(30); } SendMessage(h, 0x208, IntPtr.Zero, L(to)); await Idle(); Ok("ホイールボタンを押しながら移動", Math.Abs(d.Offset.X - a0.X - 60) < 3 && Math.Abs(d.Offset.Y - a0.Y - 40) < 3, d.Offset - a0);
        var fan = d.System.Blocks.First(b => b.Name == "FanReqJudge"); Ok("クリック位置の判定", d.Hit(d.Center(fan)) == fan); var c = d.TranslatePoint(d.Center(fan), (UIElement)w.Content); SendMessage(h, 0x200, IntPtr.Zero, L(c)); SendMessage(h, 0x201, (IntPtr)1, L(c)); SendMessage(h, 0x202, IntPtr.Zero, L(c)); SendMessage(h, 0x201, (IntPtr)1, L(c)); SendMessage(h, 0x202, IntPtr.Zero, L(c)); await Idle(); await Idle(); Ok("ダブルクリックで中へ", d.System.Owner != null && d.System.Owner.Name == "FanReqJudge", d.System.Path); if (d.System.Owner.Name != "FanReqJudge") { w.OpenBlock(fan); await Idle(); } Shot("4_fan");
        w.OpenBlock(d.System.Blocks.First(b => b.Name == "DelayCount")); await Idle(); Ok("さらに中へ", d.System.Owner.Name == "DelayCount"); await Idle(); Shot("5_delay"); w.GoUp(); w.GoUp(); await Idle(); Ok("上の階層へ", d.System.Owner.Name == "CoolCtrl");
        w.CreateTest(fan); await Idle(); Ok("入出力", T.S.In.Count == 4 && T.S.Out.Count == 2 && T.S.In[3].Auto && T.S.In[3].Fb == 2); Ok("周期をMファイルから", Math.Abs(T.S.Ts - 0.01) < 1e-12, T.S.Ts); Ok("適合定数", T.Cal.Count == 3, T.Cal.Count);
        told = ""; await Click("テストパターン自動作成"); Ok("型が未設定なら自動作成しない", told.Contains("ThwFlt") && T.Io && T.S.Pats.Count == 0, told); await w.ReadTypes(T.S.Lib); await Idle(); Ok("呼び出し元から型が入る", T.S.In[0].Type == "single" && !T.S.NoType.Any()); Shot("9_types"); await Click("テストパターン自動作成"); Ok("保存先は強調しない", MainWindow.Find<Button>(w).First(x => "保存先を開く".Equals(x.Content)).Background != Ui.Key); Ok("自動作成", T.S.Pats.Count == 1 && T.S.CovKind != ""); await Click("パターンを追加"); Ok("未達から追加", T.S.Pats.Count == 2 && T.P.N == 100 && T.P.Hint != ""); await Type("i0|0", "100"); Ok("全ステップに入る", T.P.In[0].All(x => x == 100)); await Type("e0|0", "x"); Ok("不正値は戻る", T.P.Judged == 0);
        Seg.Cut(T.P, 4); w.Draw(); await Type("e0|0", "0"); await Type("e0|4", "1"); await Type("e1|0", "0"); await Type("e1|4", "1"); await Click("実行"); Ok("実行で OK", T.S.Verdict(T.S.Pats[1]) == "OK", T.S.Verdict(T.S.Pats[1])); Shot("6_new");
        await Click("変更"); T.S.PrevLib = Path.GetFullPath(Path.Combine(data, @"sample\prev\EngCool_Lib.mdl")); T.Sel = 1; Array.Copy(Enumerable.Repeat(' ', 100).ToArray(), T.S.Pats[1].Org[0], 100); await Click("実行"); Ok("変更: 変わった2ステップだけ NG", T.S.BadCount(T.S.Pats[1], 0, 0, 99) == 2, T.S.BadCount(T.S.Pats[1], 0, 0, 99)); T.Sel = 1; w.Draw(); await Idle(); Shot("7_prev");
        await Click("入出力"); Shot("8_io"); var x1 = Path.Combine(outDir, "report.xlsx"); w.SaveReport(x1); Ok("レポート", File.Exists(x1)); var file = Path.Combine(T.Dir, "tests.xml"); Ok("自動保存", File.Exists(file)); int np = T.S.Pats.Count; w.OpenModel(Path.Combine(data, @"sample\now\EngCool_Lib.mdl")); await Idle(); w.CreateTest(((SimBlock)((TreeViewItem)((TreeViewItem)((TreeViewItem)w.Tree.Items[0]).Items[0]).Items[0]).Tag)); Ok("開き直しても残る", T.S.Pats.Count == np && T.S.Pats[1].Judged > 0);
        w.OpenModel(Path.Combine(data, @"sample\patterns\Sample_Lib.mdl")); await Idle(); await Idle(); Ok("見本ライブラリ", d.System.Blocks.Count == 3); var lib = d.System; int no = 0; foreach (var b in lib.Blocks) { w.Show(b.Sub); await Idle(); await Idle(); Shot("p" + ++no); }
        w.Show(lib.Blocks[2].Sub.Blocks.First(b => b.Name == "ValveMain").Sub); await Idle(); await Idle(); Shot("p4"); w.CreateTest(lib.Blocks[0]); await Idle(); Ok("バス出力と周期", T.S.Out.Count == 2 && T.S.Ts == 0.01 && !T.S.NoType.Any()); await Click("テストパターン自動作成"); await Click("実行"); Ok("バス出力で実行", T.P.Res != null && T.P.Res.Count == 2); await Click("入出力"); Shot("p5");
    }
}
