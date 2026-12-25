using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace MilUnitTest
{
    static class Program
    {
        [STAThread]
        static void Main(string[] a)
        {
            var app = new Application(); app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message + "\n\n" + e.Exception.GetType().Name, "エラー", MessageBoxButton.OK, MessageBoxImage.Error); e.Handled = true; };
            var w = new MainWindow(new MatlabEngine(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MilUnitTest")); if (a.Length > 0 && File.Exists(a[0])) w.Loaded += (s, e) => w.OpenModel(a[0]); app.Run(w);
        }
    }

    /// <summary>MATLAB(COM) は同じ STA スレッドから呼び続ける</summary>
    class Worker
    {
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        public Worker() { var t = new Thread(() => { foreach (var a in q.GetConsumingEnumerable()) a(); }) { IsBackground = true }; t.SetApartmentState(ApartmentState.STA); t.Start(); }
        public Task Run(Action a) { var c = new TaskCompletionSource<bool>(); q.Add(() => { try { a(); c.SetResult(true); } catch (Exception e) { c.SetException(e); } }); return c.Task; }
    }

    class Test { public Suite S; public SimBlock B; public string Dir, Version = ""; public int Sel; public bool Io; public List<MVar> Cal; public List<Period> Per; public string Focus; public Pattern P { get { return S.Pats.Count == 0 ? null : S.Pats[Math.Min(Sel, S.Pats.Count - 1)]; } } }

    public class MainWindow : Window
    {
        readonly IEngine engine; readonly string root; readonly Worker worker = new Worker();
        readonly Dictionary<string, SimModel> models = new Dictionary<string, SimModel>(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, Test> tests = new Dictionary<string, Test>();
        SimModel model; Test cur; bool syncTree, busy, pending;
        public readonly Diagram Dia = new Diagram(); public readonly TreeView Tree = new TreeView { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        readonly Stack<SimSystem> back = new Stack<SimSystem>(); readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal }, crumb = new StackPanel { Orientation = Orientation.Horizontal };
        readonly ContentControl main = new ContentControl(); readonly Grid modelView = new Grid(); readonly TextBlock file = new TextBlock { Foreground = Ui.C("#c5d2ce"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextTrimming = TextTrimming.CharacterEllipsis }, info = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, zoom = new TextBlock { Foreground = Ui.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        readonly Border cover = new Border { Background = Ui.C("#661c2826"), Visibility = Visibility.Collapsed }; readonly TextBlock log = new TextBlock { FontFamily = Ui.Mono, TextWrapping = TextWrapping.Wrap }, logTitle = new TextBlock { FontWeight = FontWeights.Bold, FontSize = 15, Margin = new Thickness(0, 0, 0, 10) };
        Button create; readonly Dictionary<object, TreeViewItem> items = new Dictionary<object, TreeViewItem>();
        /// <summary>テストから差し替える</summary>
        public Func<string, string, bool> Ask = (t, m) => MessageBox.Show(m, t, MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK; public Action<string> Tell = m => MessageBox.Show(m, "MIL単体テスト", MessageBoxButton.OK, MessageBoxImage.Information);
        public Func<string, string, string, string> Input;

        const string Xaml = @"<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
<Style TargetType='Button'><Setter Property='Background' Value='White'/><Setter Property='Foreground' Value='#1c2826'/><Setter Property='BorderBrush' Value='#c9d0cc'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Padding' Value='12,5'/><Setter Property='Cursor' Value='Hand'/>
<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' Padding='{TemplateBinding Padding}' CornerRadius='3'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#23776a'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#23776a'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
<Style TargetType='TextBox'><Setter Property='BorderBrush' Value='#c9d0cc'/><Setter Property='Padding' Value='4,2'/><Setter Property='VerticalContentAlignment' Value='Center'/></Style>
<Style TargetType='TreeViewItem'><Setter Property='Padding' Value='4,3'/></Style></ResourceDictionary>";

        public MainWindow(IEngine e, string outRoot)
        {
            engine = e; root = outRoot; Title = "MIL単体テスト"; Width = 1440; Height = 880; MinWidth = 980; MinHeight = 600; FontFamily = Ui.Font; FontSize = 13; Foreground = Ui.Ink; Background = Ui.Face; UseLayoutRounding = true; AllowDrop = true; Resources = (ResourceDictionary)XamlReader.Parse(Xaml); Input = Prompt;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Drop += (s, x) => { var f = x.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) OpenModel(f[0]); };
            var head = new DockPanel { Background = Ui.Bar, Height = 42 }; var ttl = new TextBlock { Text = "MIL単体テスト", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 16, 0) }; DockPanel.SetDock(ttl, Dock.Left); head.Children.Add(ttl);
            foreach (var b in new[] { Btn("動作確認", SelfCheck), Btn("モデルを開く", ChooseModel) }) { b.Margin = new Thickness(0, 6, 8, 6); DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); } ((Button)head.Children[1]).ToolTip = "MATLAB とのつながりを小さなモデルで確かめ、結果をファイルに出します"; DockPanel.SetDock(file, Dock.Right); head.Children.Add(file); head.Children.Add(new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });

            modelView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); modelView.RowDefinitions.Add(new RowDefinition()); modelView.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var bar = new DockPanel { Background = Brushes.White }; var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 5, 8, 5) }; nav.Children.Add(Small("← 戻る", GoBack)); nav.Children.Add(Small("↑ 上の階層", GoUp)); DockPanel.SetDock(nav, Dock.Left); bar.Children.Add(nav); var zz = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 8, 5) }; zz.Children.Add(zoom); zz.Children.Add(Small("全体表示", () => Dia.Fit())); DockPanel.SetDock(zz, Dock.Right); bar.Children.Add(zz); bar.Children.Add(crumb); modelView.Children.Add(bar);
            Grid.SetRow(Dia, 1); modelView.Children.Add(Dia); var ft = new DockPanel { Background = Brushes.White }; create = Btn("単体テストを作成", () => { if (Dia.Selected != null) CreateTest(Dia.Selected); }); create.Margin = new Thickness(8); create.Background = Ui.Key; create.FontWeight = FontWeights.Bold; DockPanel.SetDock(create, Dock.Right); ft.Children.Add(create); info.Margin = new Thickness(12, 0, 0, 0); ft.Children.Add(info); Grid.SetRow(ft, 2); modelView.Children.Add(ft);
            Dia.Picked += b => Info(); Dia.Opened += OpenBlock; Dia.Up += GoUp; Dia.Menu += (b, p) => Menu(b).IsOpen = true; Dia.ZoomChanged += () => zoom.Text = Math.Round(Dia.Zoom * 100) + "%";
            Tree.SelectedItemChanged += (s, x) => { if (syncTree || Tree.SelectedItem == null) return; var t = ((TreeViewItem)Tree.SelectedItem).Tag; var b = t as SimBlock; ShowModel(); Show(b == null ? ((SimModel)t).Root : b.Sub, true); };

            var body = new Grid(); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230), MinWidth = 100 }); body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) }); body.ColumnDefinitions.Add(new ColumnDefinition()); body.Children.Add(new Border { Background = Ui.Soft, Child = Tree }); var sp = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Ui.Line2 }; Grid.SetColumn(sp, 1); body.Children.Add(sp); Grid.SetColumn(main, 2); body.Children.Add(main);
            var pnl = new StackPanel { Width = 560 }; pnl.Children.Add(logTitle); pnl.Children.Add(new ScrollViewer { Content = log, Height = 220 }); cover.Child = new Border { Background = Brushes.White, Padding = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = pnl };
            var dock = new DockPanel(); DockPanel.SetDock(head, Dock.Top); dock.Children.Add(head); dock.Children.Add(body); var all = new Grid(); all.Children.Add(dock); all.Children.Add(cover); Content = all;
            PreviewMouseUp += (s, x) => { if (pending) { pending = false; Dispatcher.BeginInvoke(new Action(Draw), DispatcherPriority.Background); } }; Closing += (s, x) => { if (busy && !Ask("実行中です", "MATLAB の処理が終わっていません。閉じますか？")) x.Cancel = true; else { Commit(); SaveAll(); } };
            ShowModel(); Info();
        }

        // ---- 部品 ----
        static Button Btn(string t, Action a) { var b = new Button { Content = t }; b.Click += (s, e) => a(); return b; }
        static Button Small(string t, Action a) { var b = Btn(t, a); b.Padding = new Thickness(8, 2, 8, 2); b.Margin = new Thickness(0, 0, 6, 0); b.VerticalAlignment = VerticalAlignment.Center; return b; }
        static TextBlock T(string t, Brush c = null, bool bold = false, double size = 13) { return new TextBlock { Text = t, Foreground = c ?? Ui.Ink, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }; }
        string Prompt(string title, string msg, string def)
        {
            var w = new Window { Title = title, Owner = this, Width = 460, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, FontFamily = Ui.Font, FontSize = 13, Resources = Resources, ShowInTaskbar = false }; var t = new TextBox { Text = def, Margin = new Thickness(0, 10, 0, 14) }; var p = new StackPanel { Margin = new Thickness(18) }; p.Children.Add(T(msg)); p.Children.Add(t);
            var r = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; var no = Small("やめる", () => w.Close()); no.IsCancel = true; var ok = Btn("決定", () => { if (t.Text.Trim() != "") w.DialogResult = true; }); ok.IsDefault = true; ok.Background = Ui.Key; r.Children.Add(no); r.Children.Add(ok); p.Children.Add(r); w.Content = p; w.Loaded += (s, e) => t.Focus(); return w.ShowDialog() == true ? t.Text.Trim() : null;
        }

        // ---- モデル ----
        void ChooseModel() { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Simulink モデル (*.slx;*.mdl)|*.slx;*.mdl" }; if (d.ShowDialog(this) == true) OpenModel(d.FileName); }
        SimModel LoadModel(string f) { f = Path.GetFullPath(f); SimModel m; if (!models.TryGetValue(f, out m)) models[f] = m = SimModel.Load(f); return m; }
        public void OpenModel(string f)
        {
            if (busy) return; Commit(); SimModel m;
            try { models.Remove(Path.GetFullPath(f)); m = LoadModel(f); } catch (Exception e) { Tell("モデルを開けませんでした。\n" + f + "\n\n" + e.Message); return; }
            SaveAll(); tests.Clear(); back.Clear(); foreach (var k in models.Keys.Where(k => models[k] != m).ToList()) models.Remove(k); model = m; Title = m.Name + " - MIL単体テスト"; file.Text = Path.GetFileName(f); file.ToolTip = m.File; FillTree(); ShowModel(); Show(m.Root, true); Info();
        }
        void FillTree()
        {
            items.Clear(); Tree.Items.Clear(); Action<ItemsControl, SimSystem> fill = null; fill = (p, s) => { foreach (var b in s.Blocks.Where(x => x.Sub != null)) { var i = Node(b.Label, b); p.Items.Add(i); if (!b.IsChart) fill(i, b.Sub); } };
            var r = Node(model.Name, model); r.IsExpanded = true; Tree.Items.Add(r); fill(r, model.Root); if (r.Items.Count <= 6) foreach (TreeViewItem i in r.Items) i.IsExpanded = true;
        }
        TreeViewItem Node(string t, object tag) { var i = new TreeViewItem { Header = t, Tag = tag }; items[tag] = i; var b = tag as SimBlock; if (b != null) i.MouseRightButtonUp += (s, e) => { e.Handled = true; Menu(b).IsOpen = true; }; return i; }
        ContextMenu Menu(SimBlock b)
        {
            var m = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint }; Action<string, bool, Action> add = (t, on, a) => { var i = new MenuItem { Header = t, IsEnabled = on }; i.Click += (s, e) => a(); m.Items.Add(i); };
            bool can = b.IsSubsystem || b.Type == "Reference"; add("単体テストを作成 / 開く", can, () => CreateTest(b)); add("中を開く", can && !b.IsChart, () => OpenBlock(b)); return m;
        }
        void ShowModel() { cur = null; main.Content = modelView; Tabs(); }
        public void Show(SimSystem s, bool clear = false)
        {
            if (s == null) return; if (clear) back.Clear(); Dia.System = s; crumb.Children.Clear(); var up = new List<SimSystem>(); for (var x = s; x != null; x = x.Up) up.Insert(0, x);
            foreach (var x in up) { var y = x; if (crumb.Children.Count > 0) crumb.Children.Add(T(" › ", Ui.Ink2)); var b = Small(x.Owner == null ? x.Model.Name : x.Owner.Label, () => Go(y)); b.Margin = new Thickness(0); b.BorderThickness = new Thickness(0); if (x == s) b.FontWeight = FontWeights.Bold; crumb.Children.Add(b); }
            TreeViewItem i; syncTree = true; if (items.TryGetValue(s.Owner == null ? (object)s.Model : s.Owner, out i)) { for (var p = i.Parent as TreeViewItem; p != null; p = p.Parent as TreeViewItem) p.IsExpanded = true; i.IsSelected = true; } else if (Tree.SelectedItem != null) ((TreeViewItem)Tree.SelectedItem).IsSelected = false; syncTree = false; Info();
        }
        void Go(SimSystem s) { if (s == Dia.System) return; if (Dia.System != null) back.Push(Dia.System); Show(s); }
        public void GoUp() { if (Dia.System != null && Dia.System.Up != null) { var o = Dia.System.Owner; Go(Dia.System.Up); Dia.Selected = o; Info(); } }
        void GoBack() { if (back.Count > 0) Show(back.Pop()); }
        /// <summary>ライブラリ参照なら、同じフォルダのライブラリから本体を探す</summary>
        SimBlock Resolve(SimBlock b)
        {
            for (int n = 0; b != null && b.Type == "Reference" && n < 10; n++)
            {
                var seg = Regex.Split(b.Get("SourceBlock"), "(?<!/)/(?!/)").Select(x => x.Replace("//", "/")).ToArray(); if (seg.Length < 2) return null; var f = new[] { ".slx", ".mdl" }.Select(x => Path.Combine(b.Parent.Model.Folder, seg[0] + x)).FirstOrDefault(File.Exists); if (f == null) return null;
                var s = LoadModel(f).Root; SimBlock r = null; for (int i = 1; i < seg.Length; i++) { r = s == null ? null : s.Blocks.FirstOrDefault(x => x.Name == seg[i]); if (r == null) return null; s = r.Sub; } b = r;
            }
            return b;
        }
        public void OpenBlock(SimBlock b)
        {
            if (b.Type != "Reference" && !b.IsSubsystem) return; var r = Resolve(b); if (r == null) { info.Text = b.Label + ": 参照先のライブラリ（" + b.Get("SourceBlock").Replace("\n", " ") + "）が同じフォルダにありません"; return; }
            if (r.IsChart) { info.Text = b.Label + ": Stateflow の中身は MATLAB で開いてください。単体テストは作成できます"; return; } if (r.Sub == null) { info.Text = b.Label + ": 中身がありません"; return; } Go(r.Sub);
        }
        void Info()
        {
            var b = Dia.Selected; bool can = b != null && (b.IsSubsystem || b.Type == "Reference"); create.IsEnabled = can; if (model == null) { info.Text = "「モデルを開く」か、ここへのドラッグでライブラリやモデルを開きます"; return; }
            info.Text = b == null ? "ホイールで拡大・縮小、ホイールボタンを押しながら移動、ダブルクリックで中へ、Esc で上へ" : b.Label + (b.IsSubsystem ? string.Format("　入力 {0} / 出力 {1}{2}", b.In, b.Out, b.IsChart ? " / Stateflow" : "") : "　" + b.Type + (b.Type == "Reference" ? " → " + b.Get("SourceBlock").Replace("\n", " ") : ""));
        }

        // ---- テスト ----
        string DirOf(SimModel m, SimBlock b)
        {
            string h; using (var x = SHA1.Create()) h = BitConverter.ToString(x.ComputeHash(Encoding.UTF8.GetBytes(m.File.ToLowerInvariant() + "|" + b.Path))).Replace("-", "").Substring(0, 8); var n = Regex.Replace(b.Label, "[\\\\/:*?\"<>|\\s.]+", "_"); return Path.Combine(root, Regex.Replace(m.Name, @"[^\w-]", "_"), (n.Length > 40 ? n.Substring(0, 40) : n) + "_" + h);
        }
        public void CreateTest(SimBlock b0)
        {
            if (busy) return; Commit(); SimBlock b; try { b = Resolve(b0); } catch (Exception e) { Tell("ライブラリを開けませんでした。\n" + e.Message); return; } if (b == null || b.Sub == null) { Tell(b0.Label + " の本体が同じフォルダのライブラリに見つかりません。\nライブラリのモデルを直接開いてください。"); return; }
            var m = b.Parent.Model; var key = m.File + "|" + b.Path; Test t;
            if (!tests.TryGetValue(key, out t))
            {
                var now = Interface.Build(m, b); if (now.Out.Count == 0) { Tell(b.Label + " には出力がないため、単体テストを作れません。"); return; }
                var vars = MFiles.Read(m.Folder); t = new Test { S = now, B = b, Dir = DirOf(m, b), Cal = MFiles.UsedBy(b, vars), Per = Interface.Periods(m, b, vars) }; var f = Path.Combine(t.Dir, "tests.xml");
                if (File.Exists(f)) try { t.S = Store.Load(f); var msg = Store.Rebind(t.S, now); if (msg.Count > 0) { File.Copy(f, f + "." + DateTime.Now.ToString("yyyyMMddHHmmss"), true); Tell("前回保存したときからモデルの入出力が変わっています。名前で対応を取り直しました。\n\n" + string.Join("\n", msg)); } } catch (Exception e) { File.Copy(f, f + ".broken_" + DateTime.Now.ToString("yyyyMMddHHmmss"), true); Tell("保存済みのテストを読めなかったため、新しく作ります。元のファイルは残してあります。\n" + e.Message); t.S = now; }
                if (t.S.Ts <= 0 && t.Per.Count > 0) t.S.Ts = t.Per[0].Sec; tests[key] = t;
            }
            cur = t; Tabs(); Draw();
        }
        void Tabs()
        {
            tabs.Children.Clear(); Action<string, bool, string, Action> add = (t, on, tip, a) => { var b = Btn(t, a); b.Background = on ? Ui.C("#2c403c") : Brushes.Transparent; b.Foreground = on ? Brushes.White : Ui.C("#c5d2ce"); b.BorderThickness = new Thickness(0, 0, 0, 3); b.BorderBrush = on ? Ui.Key : Brushes.Transparent; b.Height = 42; b.ToolTip = tip; tabs.Children.Add(b); };
            add("モデル", cur == null, null, () => { Commit(); ShowModel(); }); foreach (var t in tests.Values) { var x = t; add(t.B.Label, cur == t, t.S.Block, () => { Commit(); cur = x; Tabs(); Draw(); }); }
        }
        void SaveAll() { foreach (var t in tests.Values) Save(t); }
        void Save(Test t) { try { Store.Save(t.S, Path.Combine(t.Dir, "tests.xml")); } catch (Exception e) { Tell("テストを保存できませんでした。\n" + t.Dir + "\n" + e.Message); } }
        /// <summary>入力中のマスを確定する</summary>
        void Commit() { var t = Keyboard.FocusedElement as TextBox; if (t != null && commit.ContainsKey(t)) { var a = commit[t]; commit.Remove(t); a(t.Text); } }
        readonly Dictionary<TextBox, Action<string>> commit = new Dictionary<TextBox, Action<string>>();
        void Changed() { Save(cur); if (Mouse.LeftButton == MouseButtonState.Pressed) pending = true; else Dispatcher.BeginInvoke(new Action(Draw), DispatcherPriority.Background); }
        TextBox Field(string key, string val, Action<string> set, double w = double.NaN)
        {
            var t = new TextBox { Text = val, Tag = key, Width = w, FontFamily = Ui.Mono, FontSize = 12, Height = 26, BorderThickness = new Thickness(0), Background = Ui.Edit, TextAlignment = TextAlignment.Center }; commit[t] = v => { if (v != val) set(v); };
            t.GotKeyboardFocus += (s, e) => { if (cur != null) cur.Focus = key; t.SelectAll(); }; t.PreviewMouseLeftButtonDown += (s, e) => { if (!t.IsKeyboardFocusWithin) { t.Focus(); e.Handled = true; } };
            t.LostKeyboardFocus += (s, e) => { Action<string> a; if (commit.TryGetValue(t, out a)) { commit.Remove(t); a(t.Text); commit[t] = a; } }; t.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; t.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); } else if (e.Key == Key.Escape) t.Text = val; }; return t;
        }
        public string Hint = "";
        void Note(string s) { Hint = s; }

        public void Draw()
        {
            if (cur == null) return; commit.Clear(); var s = cur.S; if (cur.Sel >= s.Pats.Count) cur.Sel = Math.Max(0, s.Pats.Count - 1);
            var old = main.Content as Grid; double sy = 0, sx = 0, ly = 0; if (old != null && old.Tag == cur) { foreach (var v in Find<ScrollViewer>(old)) { if ("detail".Equals(v.Tag)) { sy = v.VerticalOffset; sx = v.HorizontalOffset; } if ("list".Equals(v.Tag)) ly = v.VerticalOffset; } }
            var g = new Grid { Tag = cur }; g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.RowDefinitions.Add(new RowDefinition()); g.Children.Add(Toolbar()); UIElement body;
            if (cur.Io) body = new ScrollViewer { Content = IoView(), Background = Brushes.White, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
            else
            {
                var w = new Grid(); w.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) }); w.ColumnDefinitions.Add(new ColumnDefinition()); w.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
                var lst = new ScrollViewer { Content = List(), Tag = "list", Background = Ui.Soft, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; w.Children.Add(lst); var det = new ScrollViewer { Content = Detail(), Tag = "detail", Background = Brushes.White, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetColumn(det, 1); w.Children.Add(det); var cv = new ScrollViewer { Content = CovView(), Background = Ui.Soft, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Grid.SetColumn(cv, 2); w.Children.Add(cv); body = w;
                lst.ScrollToVerticalOffset(ly); det.ScrollToVerticalOffset(sy);
            }
            Grid.SetRow(body, 1); g.Children.Add(body); main.Content = g; var f = cur.Focus; if (f != null) Dispatcher.BeginInvoke(new Action(() => { if (IsActive) { var t = Find<TextBox>(g).FirstOrDefault(x => f.Equals(x.Tag)); if (t != null && !(Keyboard.FocusedElement is TextBox)) t.Focus(); } }), DispatcherPriority.Input);
        }
        public static IEnumerable<X> Find<X>(DependencyObject o) where X : DependencyObject { foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>()) { if (c is X) yield return (X)c; foreach (var d in Find<X>(c)) yield return d; } }

        UIElement Toolbar()
        {
            var s = cur.S; bool has = s.Pats.Count > 0, ran = has && s.Pats.All(p => p.Res != null); int none = s.Pats.Count(p => p.Judged == 0), ng = s.Pats.Count(p => s.Verdict(p) == "NG"); bool pv = s.UsePrev;
            string msg = Hint != "" ? Hint : !engine.Available ? "このPCには MATLAB がないため、自動作成と実行はできません。パターンの入力と保存はできます。" : s.Ts <= 0 ? "周期が見つかりません。右の欄に秒で入れてください。" : s.NoType.Any() ? "型が決まっていない入力が" + s.NoType.Count() + "件あります。「入出力」で型を選んでください。" : !has ? "次はパターンの作成です。" : !ran ? (none > 0 && !pv ? "期待値が1つもないパターン: " + none + "件" : "実行できます。") : ng > 0 ? "NG " + ng + "件。赤いマスを確認してください。" : none > 0 ? "期待値が1つもないパターン: " + none + "件" : s.CovFull ? "全パターン一致、カバレッジ100%。レポートを出力できます。" : "カバレッジが未達です。右側の項目を確認してください。"; Hint = "";
            string nx = !has ? "auto" : !ran ? "run" : s.Passed ? "report" : "none"; var p1 = new WrapPanel { Margin = new Thickness(10, 7, 10, 3) }; Action<string, string, bool, Action> add = (k, t, on, a) => { var b = Btn(t, a); b.Margin = new Thickness(0, 0, 8, 4); b.IsEnabled = on; if (k == nx) { b.Background = Ui.Key; b.FontWeight = FontWeights.Bold; } if (k == "v" + (cur.Io ? 1 : 0)) { b.Background = Ui.Sel; b.BorderBrush = Ui.SelLine; } p1.Children.Add(b); };
            add("v0", "パターン", true, () => { cur.Io = false; Draw(); }); add("v1", "入出力", true, () => { cur.Io = true; Draw(); }); add("auto", "テストパターン自動作成", true, () => Guard(Generate())); add("add", "テストパターン追加", true, () => AddPattern("手動パターン", "")); add("run", "実行", has, () => Guard(Run())); add("report", "テストレポート", ran, () => SaveReport(null)); add("", "保存先を開く", true, () => { Directory.CreateDirectory(cur.Dir); System.Diagnostics.Process.Start("explorer.exe", "\"" + cur.Dir + "\""); });
            p1.Children.Add(T("周期 ", Ui.Ink2)); var c = new ComboBox { IsEditable = true, Width = 250, Height = 27, Margin = new Thickness(0, 0, 4, 4), Text = "" }; foreach (var q in cur.Per) c.Items.Add(q.ToString()); var hit = cur.Per.FirstOrDefault(q => Math.Abs(q.Sec - s.Ts) < 1e-12); c.Text = hit != null ? hit.ToString() : s.Ts > 0 ? Seg.F(s.Ts) + " 秒" : ""; var before = c.Text; var x = cur;
            Action set = () => { if (c.Text == before) return; before = c.Text; var n = Regex.Match(c.Text.Normalize(NormalizationForm.FormKC), @"^\s*([0-9.]+(?:[eE]-?\d+)?)\s*(ms)?"); double v; if (n.Success && double.TryParse(n.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0) { x.S.Ts = n.Groups[2].Success ? v / 1000 : v; x.S.DirtyAll(); } else Note("周期は 0.01 か 10ms のように入れてください。"); if (cur == x) Changed(); };
            c.LostKeyboardFocus += (o, e) => { if (!c.IsKeyboardFocusWithin && !c.IsDropDownOpen) set(); }; c.DropDownClosed += (o, e) => set(); c.KeyDown += (o, e) => { if (e.Key == Key.Enter) set(); }; p1.Children.Add(c);
            var pnl = new StackPanel { Background = Brushes.White }; pnl.Children.Add(p1); var tm = T(msg, Ui.Ink2); tm.Margin = new Thickness(12, 0, 12, 7); pnl.Children.Add(tm); return new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = pnl };
        }
        UIElement List()
        {
            var s = cur.S; var p = new StackPanel(); var h = new StackPanel { Margin = new Thickness(10) }; h.Children.Add(T("期待値の作り方")); var u = new UniformGrid { Columns = 2, Margin = new Thickness(0, 5, 0, 5) }; foreach (var prev in new[] { false, true }) { var v = prev; var b = Btn(prev ? "変更" : "新規", () => SetPrev(v)); if (s.UsePrev == v) { b.Background = Ui.Sel; b.BorderBrush = Ui.SelLine; } u.Children.Add(b); } h.Children.Add(u);
            h.Children.Add(T(s.UsePrev ? "前の版の出力を入れ、変わった区間だけ直します" : "変化点の区間だけ入れます。空欄は判定しません", Ui.Ink2, false, 12)); if (s.UsePrev) { var q = T(s.PrevLib == "" ? "前の版: 未選択" : "前の版: " + s.PrevLib, Ui.Ink2, false, 11); q.Margin = new Thickness(0, 4, 0, 4); h.Children.Add(q); var w = new WrapPanel(); w.Children.Add(Small("SVNから取得", PrevSvn)); w.Children.Add(Small("ファイルを選ぶ", PrevFile)); h.Children.Add(w); } p.Children.Add(new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = h });
            for (int i = 0; i < s.Pats.Count; i++)
            {
                int n = i; var q = s.Pats[i]; var v = s.Verdict(q); var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.Children.Add(T(q.No + "  " + q.Name)); var vt = T(v == "OK" ? "✓ OK" : v == "NG" ? "✕ NG" : v, v == "OK" ? Ui.Good : v == "NG" ? Ui.Bad : Ui.Ink2, v == "OK" || v == "NG"); vt.VerticalAlignment = VerticalAlignment.Top; Grid.SetColumn(vt, 1); g.Children.Add(vt); var st = new StackPanel(); st.Children.Add(g); st.Children.Add(T(string.Format("{0}・{1}ステップ・判定 {2}%", q.Source, q.N, q.Judged * 100 / Math.Max(1, q.Total)), Ui.Ink2, false, 12));
                var b = Btn("", () => { cur.Sel = n; cur.Focus = null; Draw(); }); b.Content = st; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Padding = new Thickness(10, 7, 8, 7); b.BorderThickness = new Thickness(i == cur.Sel ? 3 : 0, 0, 0, 1); b.BorderBrush = i == cur.Sel ? Ui.SelLine : Ui.Line2; b.Background = i == cur.Sel ? Ui.Sel : Brushes.Transparent; p.Children.Add(b);
            }
            if (s.Pats.Count == 0) { var q = T("パターンはまだありません", Ui.Ink2); q.Margin = new Thickness(12); p.Children.Add(q); } return p;
        }
        static Border Cell(UIElement c, Brush bg = null) { return new Border { Child = c, Background = bg ?? Brushes.White, BorderBrush = Ui.Line2, BorderThickness = new Thickness(0, 0, 1, 1), Height = 28 }; }
        static TextBlock M(string t, Brush b = null, bool bold = false) { var x = T(t, b, bold, 12); x.FontFamily = Ui.Mono; x.TextWrapping = TextWrapping.NoWrap; x.TextTrimming = TextTrimming.CharacterEllipsis; x.HorizontalAlignment = HorizontalAlignment.Center; return x; }
        UIElement Detail()
        {
            var s = cur.S; var p = cur.P; if (p == null) { var e = new StackPanel { Margin = new Thickness(26, 44, 26, 0), MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left }; e.Children.Add(T(cur.B.Label + " のテストパターンを作ります", null, true, 18)); var q = T("MC/DC 100% を目標に、Design Verifier がパターンを作ります。足りない分は後から手で追加できます。", Ui.Ink2); q.Margin = new Thickness(0, 8, 0, 16); e.Children.Add(q); var b = Btn("テストパターン自動作成", () => Guard(Generate())); b.Background = Ui.Key; b.FontWeight = FontWeights.Bold; b.HorizontalAlignment = HorizontalAlignment.Left; e.Children.Add(b); return e; }
            var root = new StackPanel { Margin = new Thickness(12) }; var h = new WrapPanel(); var nm = Field("name", p.Name, v => { if (v.Trim() != "") p.Name = v.Trim(); Changed(); }, 240); nm.TextAlignment = TextAlignment.Left; nm.FontFamily = Ui.Font; nm.FontSize = 13; nm.FontWeight = FontWeights.Bold; nm.BorderThickness = new Thickness(0, 0, 0, 1); h.Children.Add(nm); h.Children.Add(T("  " + p.Source + "　ステップ数 ", Ui.Ink2));
            h.Children.Add(Field("n", p.N.ToString(), v => { int n; if (int.TryParse(v.Normalize(NormalizationForm.FormKC), out n) && n >= 1 && n <= 5000) { Seg.Resize(p, n); s.Dirty(p); } else Note("ステップ数は 1〜5000 で入れてください。"); Changed(); }, 60)); h.Children.Add(T("　ステップ ", Ui.Ink2)); var cut = new TextBox { Width = 54, Height = 26, TextAlignment = TextAlignment.Center, FontFamily = Ui.Mono }; Action doCut = () => { int k; if (int.TryParse(cut.Text.Normalize(NormalizationForm.FormKC), out k) && k > 0 && k < p.N) Seg.Cut(p, k); else Note("区切る位置は 1〜" + (p.N - 1) + " で入れてください。"); Changed(); }; cut.KeyDown += (o, e) => { if (e.Key == Key.Enter) doCut(); }; h.Children.Add(cut); h.Children.Add(T(" で ", Ui.Ink2)); h.Children.Add(Small("区切る", doCut)); h.Children.Add(Small("複製", Duplicate)); h.Children.Add(Small("削除", DeletePattern)); root.Children.Add(h);
            if (p.Hint != "") root.Children.Add(new Border { Background = Ui.WarnBg, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 8, 0, 0), Child = T("ねらい: " + p.Hint) });

            var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left }; var hd = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Width = 220 }; hd.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) }); foreach (var c in p.Cuts) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) }); int row = 0;
            Action next = () => { g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); hd.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) }); }; Action<UIElement, int> at = (e, c) => { Grid.SetRow(e, row); if (c >= 0) Grid.SetColumn(e, c); (c < 0 ? hd : g).Children.Add(e); };
            Action<string> sec = t => { next(); var l = T(t, null, true, 12); l.Margin = new Thickness(6, 0, 0, 0); at(Cell(l, Ui.Face), -1); var f = new Border { Background = Ui.Face }; Grid.SetColumnSpan(f, p.Cuts.Count); at(f, 0); row++; }; Func<string, string, string, Border> name = (t, t2, tip) => { var w = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0), ToolTip = tip }; var m = M(t); m.MaxWidth = 150; w.Children.Add(m); if (t2 != "") w.Children.Add(T(" " + t2, Ui.Ink2, false, 12)); return Cell(w); };
            next(); at(Cell(M("ステップ", Ui.Ink2), Ui.Soft), -1); for (int i = 0; i < p.Cuts.Count; i++) { int a = p.Cuts[i], b = p.EndOf(a); var w = new Grid(); w.Children.Add(M(a == b ? a.ToString() : a + "–" + b, Ui.Ink2)); if (a > 0) { var x = Btn("×", () => { Seg.Merge(p, a); s.Dirty(p); cur.Focus = null; Changed(); }); x.Padding = new Thickness(4, 0, 4, 0); x.BorderThickness = new Thickness(0); x.Background = Brushes.Transparent; x.HorizontalAlignment = HorizontalAlignment.Right; x.ToolTip = "前の区間とまとめる"; x.Focusable = false; w.Children.Add(x); } at(Cell(w, Ui.Soft), i); } row++;
            for (int part = 0; part < 2; part++)
            {
                var list = Enumerable.Range(0, s.In.Count).Where(i => (part == 1) == s.In[i].Auto).ToList(); if (list.Count == 0) continue; sec(part == 0 ? "入力" : "前回値（Unit Delay で戻す）");
                foreach (var i0 in list) { int i = i0; var q = s.In[i]; next(); at(name(q.Name, q.Kind == "enable" || q.Kind == "trigger" ? q.Kind : "", q.Type + " " + q.Min + "〜" + q.Max), -1); for (int c = 0; c < p.Cuts.Count; c++) { int a = p.Cuts[c], b = p.EndOf(a); if (part == 0) at(Cell(Bulk(Field("i" + i + "|" + a, Seg.Text(Seg.N(p.In[i]), a, b, Seg.IsInt(q.Type)), v => { if (Seg.PutIn(p, i, a, b, v, Seg.IsInt(q.Type))) s.Dirty(p); else Bad(); Changed(); }), p, i, a, false)), c); else at(Cell(M(p.Res == null ? "自動" : Seg.Text(Seg.N(Delay(p.Res[q.Fb - 1], q.Init)), a, b, Seg.IsInt(q.Type)), Ui.Ink2), Ui.Soft), c); } row++; }
            }
            sec("出力"); for (int o0 = 0; o0 < s.Out.Count; o0++)
            {
                int o = o0; bool it = Seg.IsInt(s.Out[o].Type); next(); at(name(s.Out[o].Name, "期待値", s.Out[o].Type), -1); for (int c = 0; c < p.Cuts.Count; c++) { int a = p.Cuts[c], b = p.EndOf(a); var f = Bulk(Field("e" + o + "|" + a, Seg.Text(p.Exp[o], a, b, it), v => { if (Seg.PutExp(p, o, a, b, v, it)) { if (v.Trim() == "") p.PrevStale = true; } else Bad(); Changed(); }), p, o, a, true); if (p.Org[o].Skip(a).Take(b - a + 1).All(x => x == 'p')) { f.Background = Ui.Prev; f.Foreground = Ui.PrevInk; } at(Cell(f), c); } row++;
                next(); at(name(s.Out[o].Name, "実測値", s.Out[o].Type), -1); for (int c = 0; c < p.Cuts.Count; c++) { int a = p.Cuts[c], b = p.EndOf(a), n = s.BadCount(p, o, a, b); var t = M(p.Res == null ? "" : (n > 0 ? "✕ " : "") + Seg.Text(Seg.N(p.Res[o]), a, b, it), n > 0 ? Ui.Bad : Ui.Ink, n > 0); if (n > 0) t.ToolTip = n + "ステップ不一致"; at(Cell(t, n > 0 ? Ui.BadBg : p.Res == null ? Ui.Soft : null), c); } row++;
            }
            var dk = new DockPanel { Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }; DockPanel.SetDock(hd, Dock.Left); dk.Children.Add(hd); var sc = new ScrollViewer { Content = g, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled }; sc.PreviewMouseWheel += (x, e) => { e.Handled = true; var up = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent }; dk.RaiseEvent(up); }; hd.VerticalAlignment = VerticalAlignment.Top; dk.Children.Add(sc); root.Children.Add(dk);
            var tip2 = T("1マスの値は区間の全ステップに入ります。増減は 1>50 のように書くと直線になります。Excel からの貼り付けは1マス1ステップです。", Ui.Ink2, false, 12); tip2.Margin = new Thickness(0, 6, 0, 12); root.Children.Add(tip2);
            var lg = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) }; lg.Children.Add(T("波形　", null, true)); foreach (var k in new[] { 0, 1 }) { lg.Children.Add(new Border { Width = 22, Height = k == 0 ? 6 : 2, Background = k == 0 ? Ui.Exp : Ui.Act, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center }); lg.Children.Add(T(k == 0 ? "期待値　" : "入力・実測値　")); } lg.Children.Add(T("クリックした位置で区間を区切れます", Ui.Ink2, false, 12)); root.Children.Add(lg);
            var wv = new Waves { N = p.N, Cuts = p.Cuts }; for (int o = 0; o < s.Out.Count; o++) { int q = o; wv.Tracks.Add(new Track { Name = s.Out[o].Name, Exp = p.Exp[o], Act = p.Res == null ? null : p.Res[o], Bad = Enumerable.Range(0, p.N).Select(k => s.Bad(p, q, k)).ToArray(), H = 78 }); } for (int i = 0; i < s.In.Count; i++) if (!s.In[i].Auto) wv.Tracks.Add(new Track { Name = s.In[i].Name, Act = p.In[i], H = 40 }); wv.Cut += k => { Seg.Cut(p, k); cur.Focus = null; Changed(); }; root.Children.Add(wv); return root;
        }
        static double[] Delay(double[] y, double init) { var r = new double[y.Length]; r[0] = init; Array.Copy(y, 0, r, 1, y.Length - 1); return r; }
        void Bad() { Note("数値か、1>50 のような書き方で入れてください。元の値に戻しました。"); }
        TextBox Bulk(TextBox t, Pattern p, int idx, int a, bool exp)
        {
            DataObject.AddPastingHandler(t, (s, e) =>
            {
                var x = e.DataObject.GetData(DataFormats.UnicodeText) as string; if (x == null || !Regex.IsMatch(x.TrimEnd('\r', '\n'), "[\t\n]")) return; e.CancelCommand(); commit.Remove(t); int bad = 0; var S = cur.S; var rows = new List<int>(); for (int i = 0; i < S.In.Count; i++) if (!S.In[i].Auto) rows.Add(i); int nin = rows.Count; for (int o = 0; o < S.Out.Count; o++) rows.Add(o); int r0 = exp ? nin + idx : rows.IndexOf(idx);
                var ls = x.Replace("\r", "").TrimEnd('\n').Split('\n'); for (int i = 0; i < ls.Length; i++) { var c = ls[i].Split('\t'); for (int j = 0; j < c.Length; j++) { int r = r0 + i, k = a + j; if (r >= rows.Count || k >= p.N) { bad++; continue; } if (r < nin) { var v = Seg.Parse(c[j], 1, false); if (v == null || v.Length != 1) bad++; else p.In[rows[r]][k] = v[0]; } else { if (c[j].Trim() == "") continue; var v = Seg.Parse(c[j], 1, false); if (v == null) bad++; else { p.Exp[rows[r]][k] = v[0]; p.Org[rows[r]][k] = 'h'; } } } }
                S.Dirty(p); Note(bad > 0 ? "貼り付けました。数値でないか範囲外の " + bad + "マスは入れていません。" : "ステップ" + a + "から1マス1ステップで貼り付けました。"); Changed();
            }); return t;
        }
        UIElement CovView()
        {
            var s = cur.S; var p = new StackPanel { Margin = new Thickness(12) }; p.Children.Add(T("カバレッジ" + (s.CovKind == "" ? "" : "（" + s.CovKind + "）"), null, true)); if (s.CovKind == "") { p.Children.Add(T(s.Pats.Count == 0 ? "パターンを作ると表示します" : "未計測です。実行すると計測します。", Ui.Ink2)); return p; }
            foreach (var k in new[] { "MCDC", "Condition", "Decision" }) { var c = s.Cover(k); bool na = c != null && c[1] == 0; if (na) c = null; var g = new DockPanel { Margin = new Thickness(0, 10, 0, 2) }; int pc = c == null ? 0 : c[1] == 0 ? 100 : c[0] * 100 / c[1]; var r = T(c == null ? (na ? "対象なし" : "結果なし") : pc + "%", null, true, k == "MCDC" && c != null ? 20 : 13); DockPanel.SetDock(r, Dock.Right); g.Children.Add(r); g.Children.Add(T(k == "MCDC" ? "MC/DC" : k)); p.Children.Add(g); if (c == null) continue; var b = new Grid { Height = 7, Background = Ui.C("#d8dfdb") }; b.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pc, GridUnitType.Star) }); b.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100 - pc, GridUnitType.Star) }); b.Children.Add(new Border { Background = Ui.SelLine }); p.Children.Add(b); p.Children.Add(T(c[0] + " / " + c[1] + (c[2] > 0 ? "　除外 " + c[2] : ""), Ui.Ink2, false, 12)); }
            var ms = s.Missing.ToList(); var hm = T("未達の目的 " + ms.Count + "件", null, true); hm.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(hm); foreach (var o0 in ms.Take(100)) { var o = o0; p.Children.Add(Card(o, o.State == "unsatisfiable" ? "到達不能" : o.State == "undecided" ? "時間切れ・判定できず" : "", new[] { Small("パターンを追加", () => AddPattern(o.Text, o.Kind + " " + o.Text + "（" + o.Block + "）")), Small("除外する", () => { var r = Input("この目的を除外", o.Text + "\n\n100%の計算から外します。理由はレポートに載ります。", ""); if (!string.IsNullOrWhiteSpace(r)) { s.Excl[o.Key] = r; Changed(); } }) })); } if (ms.Count > 100) p.Children.Add(T("ほか " + (ms.Count - 100) + "件", Ui.Ink2));
            var ex = s.Objs.Where(o => !o.Hit && s.Excl.ContainsKey(o.Key)).ToList(); if (ex.Count > 0) { var t = T("除外した目的", null, true); t.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(t); foreach (var o0 in ex) { var o = o0; p.Children.Add(Card(o, "理由: " + s.Excl[o.Key], new[] { Small("除外をやめる", () => { s.Excl.Remove(o.Key); Changed(); }) })); } }
            if (s.Html != "" && File.Exists(s.Html)) { var b = Small("MATLABの詳細を開く", () => System.Diagnostics.Process.Start(s.Html)); b.Margin = new Thickness(0, 14, 0, 0); b.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(b); } return p;
        }
        static UIElement Card(Cov o, string note, Button[] bs) { var p = new StackPanel(); p.Children.Add(T(o.Text, null, true)); p.Children.Add(T((o.Kind == "MCDC" ? "MC/DC" : o.Kind) + "　" + o.Block.Replace("\n", " "), Ui.Ink2, false, 11)); if (note != "") p.Children.Add(T(note, Ui.Ink2, false, 12)); var w = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; foreach (var b in bs) w.Children.Add(b); p.Children.Add(w); return new Border { Background = Brushes.White, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(8), Margin = new Thickness(0, 7, 0, 0), Child = p }; }
        UIElement IoView()
        {
            var s = cur.S; var p = new StackPanel { Margin = new Thickness(16) }; Action<string, string, string[], List<UIElement[]>> tb = (t, note, h, rows) =>
            {
                var x = T(t, null, true, 14); x.Margin = new Thickness(0, 0, 0, 4); p.Children.Add(x); if (note != "") p.Children.Add(T(note, Ui.Ink2, false, 12)); var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 0, 22) }; for (int c = 0; c < h.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); for (int r = 0; r <= rows.Count; r++) { g.RowDefinitions.Add(new RowDefinition()); for (int c = 0; c < h.Length; c++) { UIElement e = r == 0 ? T(h[c], Ui.Ink2) : rows[r - 1][c]; var f = e as FrameworkElement; if (e is TextBlock) { f.Margin = new Thickness(9, 0, 9, 0); ((TextBlock)e).MaxWidth = 520; } var b = Cell(e, r == 0 ? Ui.Soft : null); Grid.SetRow(b, r); Grid.SetColumn(b, c); g.Children.Add(b); } } p.Children.Add(g);
            };
            Func<string, string, Action<string>, UIElement> num = (k, v, a) => Field(k, v, z => { double d; var n = z.Normalize(NormalizationForm.FormKC).Trim(); if (n == "" || double.TryParse(n, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) { a(n); s.DirtyAll(); } else Bad(); Changed(); }, 90); Func<string, double> D = v => v == "" ? 0 : double.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
            Func<string, Action<string>, UIElement> type = (v, a) => { var c = new ComboBox { Width = 110, BorderThickness = new Thickness(0) }; foreach (var x in new[] { "", "double", "single", "boolean", "int8", "uint8", "int16", "uint16", "int32", "uint32" }.Union(new[] { v })) c.Items.Add(x == "" ? "未設定" : x); c.SelectedItem = v == "" ? "未設定" : v; if (v == "") c.Foreground = Ui.Bad; c.SelectionChanged += (o, e) => { a((string)c.SelectedItem == "未設定" ? "" : (string)c.SelectedItem); s.DirtyAll(); Changed(); }; return c; };
            var cl = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) }; cl.Children.Add(Small("呼び出し元のモデルから型を読む", ChooseCaller)); if (s.Caller != "") cl.Children.Add(Small("もう一度読む", () => Guard(ReadTypes(s.Caller)))); cl.Children.Add(T(s.Caller == "" ? "接頭辞で型が決まらない入力があるときに使います。" : "呼び出し元: " + s.Caller, Ui.Ink2, false, 12)); p.Children.Add(cl); p.Children.Add(new Border { Height = 14 });
            tb("入力", "名前に _old を含む入力は、選んだ出力を Unit Delay で戻します。型は信号名の接頭辞（B_ / U1_ / U2_ / U4_ / S1_ / S2_ / S4_）で決まります。型が「未設定」のままでは実行できません。", new[] { "信号名", "型", "最小", "最大", "初期値", "戻す出力" }, s.In.Select((q, i) => { var c = new ComboBox { Width = 190, BorderThickness = new Thickness(0), IsEnabled = q.Kind == "in" || q.Kind == "old" }; c.Items.Add("戻さない（手で入力）"); foreach (var o in s.Out) c.Items.Add(o.Name); c.SelectedIndex = q.Auto ? q.Fb : 0; c.SelectionChanged += (o, e) => { q.Fb = c.SelectedIndex; if (q.Kind == "in" && q.Fb > 0) q.Kind = "old"; s.DirtyAll(); Changed(); }; return new UIElement[] { M(q.Name), type(q.Type, v => q.Type = v), num("min" + i, q.Min, v => q.Min = v), num("max" + i, q.Max, v => q.Max = v), num("ini" + i, Seg.F(q.Init), v => q.Init = D(v)), c }; }).ToList());
            tb("出力", "許容差の範囲なら一致と判定します。バスは中の信号ごとに分けています。", new[] { "信号名", "型", "許容差" }, s.Out.Select((q, i) => new UIElement[] { M(q.Name), T(q.Type == "" ? "未設定" : q.Type), num("tol" + i, Seg.F(q.Tol), v => q.Tol = Math.Abs(D(v))) }).ToList());
            tb("適合定数", cur.Cal.Count == 0 ? "同じフォルダの M ファイルに、このサブシステムが使う定数は見つかりませんでした。" : "M ファイルの値をそのまま使います。ここでは変更しません。", new[] { "定数名", "値", "説明", "ファイル" }, cur.Cal.Select(q => { var e = M(q.Expr); e.ToolTip = q.Expr; return new UIElement[] { M(q.Name), e, T(q.Note), T(q.File) }; }).ToList());
            var w = new WrapPanel(); w.Children.Add(T("Design Verifier の制限時間（秒） ")); w.Children.Add(Field("mt", s.MaxTime.ToString(), v => { int n; if (int.TryParse(v, out n) && n >= 5 && n <= 86400) s.MaxTime = n; else Note("5〜86400 で入れてください。"); Changed(); }, 70)); p.Children.Add(w); return p;
        }

        // ---- 操作 ----
        void AddPattern(string name, string hint) { Commit(); var p = cur.S.Add(name, "手動", 100); p.Hint = hint; cur.S.Dirty(p); cur.Sel = cur.S.Pats.Count - 1; cur.Io = false; cur.Focus = "i0|0"; Changed(); }
        void Duplicate() { Commit(); var a = cur.P; var p = cur.S.Add(a.Name + " のコピー", "手動", a.N); p.In = a.In.Select(x => (double[])x.Clone()).ToList(); cur.S.Dirty(p); cur.Sel = cur.S.Pats.Count - 1; Changed(); }
        void DeletePattern() { var p = cur.P; if (!Ask("パターンを削除", "「" + p.Name + "」と入力済みの期待値を削除します。元に戻せません。")) return; cur.S.Pats.Remove(p); cur.S.DirtyAll(); cur.Focus = null; Changed(); }
        void SetPrev(bool v)
        {
            Commit(); var s = cur.S; if (s.UsePrev == v) return; if (v) { s.UsePrev = true; foreach (var p in s.Pats) { p.Res = null; p.PrevStale = true; } Note(s.PrevLib == "" ? "前の版のモデルを選んでください。" : "実行すると、前の版の出力を期待値に入れてから判定します。"); } else { if (s.Pats.Any(p => p.Org.Any(o => o.Contains('p'))) && !Ask("新規に切り替え", "前の版から入れた期待値を消します。手で入れた値は残ります。")) return; s.UsePrev = false; s.ClearPrev(); foreach (var p in s.Pats) p.Res = null; } Changed();
        }
        void PrevSet(string f) { if (!string.Equals(Path.GetFileNameWithoutExtension(f), cur.B.Parent.Model.Name, StringComparison.OrdinalIgnoreCase)) { Tell("今のモデルと同じファイル名（" + cur.B.Parent.Model.Name + "）を選んでください。"); return; } cur.S.PrevLib = f; foreach (var p in cur.S.Pats) { p.PrevStale = true; p.Res = null; } Note("前の版を設定しました。実行すると期待値に入ります。"); Changed(); }
        void PrevFile() { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Simulink モデル|*.slx;*.mdl", Title = "前の版のモデルを選ぶ（適合定数の M ファイルも同じフォルダに置いてください）" }; if (d.ShowDialog(this) == true) PrevSet(d.FileName); }
        void ChooseCaller() { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Simulink モデル|*.slx;*.mdl", Title = "このサブシステムを使っているモデルを選ぶ" }; if (d.ShowDialog(this) == true) Guard(ReadTypes(d.FileName)); }
        public async Task ReadTypes(string f)
        {
            if (busy) return; Commit(); var t = cur; NeedMatlab(); if (!File.Exists(f)) throw new InvalidOperationException("呼び出し元のモデルがありません。\n" + f); var old = t.S.Caller; t.S.Caller = f; List<string> bad;
            try { bad = Job.ApplyTypes(t.S, await Call(t, "呼び出し元のモデルから型を読み取り中", "types", t.S.Lib, false)); } catch { t.S.Caller = old; throw; }
            Save(t); if (cur == t) Draw(); if (bad.Count > 0) Tell("次の信号は型を入れられませんでした。画面で選んでください。\n\n" + string.Join("\n", bad));
        }
        void PrevSvn()
        {
            var r = Input("SVNから取得", "モデルのフォルダを、指定したリビジョンで取り出します。\n番号、または BASE（手元で変更する前）/ HEAD（最新）", "BASE"); if (string.IsNullOrEmpty(r)) return; var t = cur; string to = null;
            Guard(Busy("SVN から取り出しています", null, () => to = Svn.Export(t.B.Parent.Model.Folder, r, Path.Combine(t.Dir, "prev"))).ContinueWith(x => { if (x.IsFaulted) throw x.Exception.InnerException; PrevSet(Path.Combine(to, Path.GetFileName(t.B.Parent.Model.File))); }, TaskScheduler.FromCurrentSynchronizationContext()));
        }
        async void Guard(Task t) { try { await t; } catch (Exception e) { var x = e; while (x is AggregateException && x.InnerException != null) x = x.InnerException; Tell(x.Message); } }
        async Task Busy(string title, string progress, Action work)
        {
            if (busy) return; busy = true; cover.Visibility = Visibility.Visible; logTitle.Text = title; log.Text = ""; var extra = new ConcurrentQueue<string>(); logger = extra.Enqueue; var tm = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }; var sw = DateTime.Now; var lines = new List<string>();
            tm.Tick += (s, e) => { string x; while (extra.TryDequeue(out x)) lines.Add(x); var pt = ""; if (progress != null && File.Exists(progress)) try { using (var f = new FileStream(progress, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f, Encoding.UTF8)) pt = r.ReadToEnd(); } catch (IOException) { } log.Text = string.Join("\n", lines.Concat(new[] { pt.Trim() }).Where(z => z != "")) + "\n経過 " + (int)(DateTime.Now - sw).TotalSeconds + "秒"; ((ScrollViewer)log.Parent).ScrollToEnd(); }; tm.Start();
            try { await worker.Run(work); } finally { tm.Stop(); busy = false; cover.Visibility = Visibility.Collapsed; }
        }
        Action<string> logger = x => { };
        async Task<RunResult> Call(Test t, string title, string cmd, string lib, bool cov)
        {
            var dir = Path.Combine(t.Dir, "work"); var job = Job.Write(t.S, dir, cmd, lib, cov); await Busy(title, Path.Combine(dir, "progress.txt"), () => engine.Execute(job, x => logger(x))); var r = Job.Read(Path.Combine(dir, "result.txt")); if (!r.Ok) throw new InvalidOperationException(title + "で失敗しました。\n\n" + r.Error + "\n\n詳細: " + dir); if (r.Version != "") t.Version = r.Version; if (r.Warn.Count > 0) Note("注意: " + string.Join(" / ", r.Warn)); return r;
        }
        void NeedMatlab() { if (!engine.Available) throw new InvalidOperationException("このPCには MATLAB が見つかりません。MATLAB の入ったPCで実行してください。"); }
        void Ready(Test t) { NeedMatlab(); if (t.S.NoType.Any()) { t.Io = true; Draw(); throw new InvalidOperationException("型が決まっていない入力があります: " + string.Join(", ", t.S.NoType) + "\n\n信号名に型の接頭辞がありません。「入出力」で型を選ぶか、呼び出し元のモデルから読んでください。"); } if (t.S.Ts <= 0) throw new InvalidOperationException("周期が決まっていません。右上の欄に秒で入れてください（例 0.01）。"); }
        public async Task Generate()
        {
            if (busy) return; Commit(); var t = cur; Ready(t); int n = t.S.Pats.Count(p => p.Source == "自動"); if (n > 0 && !Ask("自動パターンを作り直す", "自動で作った" + n + "件は、入力済みの期待値ごと置き換わります。手動のパターンは残ります。")) return; var r = await Call(t, "テストパターンを自動作成中", "generate", t.S.Lib, true); if (r.Cases.Count == 0) throw new InvalidOperationException("Design Verifier がパターンを1件も作れませんでした。今あるパターンはそのままです。\n\n" + string.Join("\n", r.Warn)); Job.ApplyGenerated(t.S, r); t.Sel = 0; t.Io = false; Save(t); if (cur == t) Draw();
        }
        public async Task Run()
        {
            if (busy) return; Commit(); var t = cur; var s = t.S; Ready(t); if (s.UsePrev) { if (!File.Exists(s.PrevLib)) throw new InvalidOperationException("前の版のモデルを選んでください（左の「期待値の作り方」）。"); if (s.Pats.Any(p => p.PrevStale)) { var q = await Call(t, "前の版を実行中", "run", s.PrevLib, false); var ys = s.Pats.Select(p => Job.OutOf(s, p, q)).ToList(); for (int i = 0; i < ys.Count; i++) s.ApplyPrev(s.Pats[i], ys[i]); } }
            var r = await Call(t, "実行とカバレッジ計測中", "run", s.Lib, true); var res = s.Pats.Select(p => Job.OutOf(s, p, r)).ToList(); for (int i = 0; i < res.Count; i++) s.Pats[i].Res = res[i]; s.Objs = r.Objs; s.Totals = r.Totals; s.CovKind = "実測"; s.Html = r.Html; int ng = s.Pats.FindIndex(p => s.Verdict(p) == "NG"); if (ng >= 0) t.Sel = ng; Save(t); if (cur == t) Draw();
        }
        public void SaveReport(string f)
        {
            Commit(); bool ask = f == null; if (ask) { Directory.CreateDirectory(cur.Dir); var d = new Microsoft.Win32.SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", InitialDirectory = cur.Dir, FileName = "単体テスト_" + Regex.Replace(cur.B.Label, "[\\\\/:*?\"<>|]", "_") + "_" + DateTime.Now.ToString("yyyyMMdd") + ".xlsx" }; if (d.ShowDialog(this) != true) return; f = d.FileName; }
            try { Xlsx.Save(f, Report.Build(cur.S, cur.Cal, cur.Version)); } catch (IOException e) { Tell("保存できませんでした。Excel で開いている場合は閉じてください。\n" + e.Message); return; } if (ask && Ask("保存しました", f + "\n\n開きますか？")) System.Diagnostics.Process.Start(f);
        }
        void SelfCheck() { var d = Path.Combine(root, "selfcheck_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")); Guard(Busy("MATLAB とのつながりを確認中", Path.Combine(d, "progress.txt"), () => engine.SelfCheck(d, x => logger(x))).ContinueWith(t => { if (t.IsFaulted) throw t.Exception.InnerException; Tell("確認が終わりました。結果はこのフォルダにあります。\n" + d); System.Diagnostics.Process.Start("explorer.exe", "\"" + d + "\""); }, TaskScheduler.FromCurrentSynchronizationContext())); }
    }
}
