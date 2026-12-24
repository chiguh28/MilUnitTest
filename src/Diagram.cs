// Simulink 風の図。ホイール=ズーム、ホイールボタンを押しながら移動=スクロール
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MilUnitTest
{
    public static class Ui
    {
        public static SolidColorBrush C(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
        public static readonly Brush Ink = C("#1c2826"), Ink2 = C("#53615e"), Line = C("#c9d0cc"), Line2 = C("#e2e7e3"), Face = C("#ecefec"), Soft = C("#f6f8f6"), Bar = C("#20302d"), Key = C("#f5bd1f"), Sel = C("#d9ebe6"), SelLine = C("#23776a"),
            Exp = C("#f47230"), Act = C("#257de0"), Good = C("#0a7a1a"), Bad = C("#c22b2c"), BadBg = C("#fbe3e2"), WarnBg = C("#fff3d1"), Edit = C("#fffdf4"), Prev = C("#eef3f8"), PrevInk = C("#3c5a78");
        public static readonly FontFamily Font = new FontFamily("BIZ UDPGothic, Yu Gothic UI, Meiryo"), Mono = new FontFamily("Cascadia Mono, Consolas, BIZ UDGothic");
        public static FormattedText Text(string s, double size, Brush b, bool bold = false, bool mono = false, double max = 0)
        {
            var t = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(mono ? Mono : Font, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), size, b);
            if (max > 0) { t.MaxTextWidth = max; t.Trimming = TextTrimming.CharacterEllipsis; } return t;
        }
    }

    public class Diagram : FrameworkElement
    {
        SimSystem sys; SimBlock sel; double k = 1, ox, oy; bool fit = true, pan; Point last;
        public event Action<SimBlock> Picked, Opened; public event Action<SimBlock, Point> Menu; public event Action Up, ZoomChanged;
        public Diagram() { Focusable = true; ClipToBounds = true; FocusVisualStyle = null; }
        public SimSystem System { get { return sys; } set { sys = value; sel = null; fit = true; InvalidateVisual(); } }
        public SimBlock Selected { get { return sel; } set { sel = value; InvalidateVisual(); } }
        public double Zoom { get { return k; } } public Point Offset { get { return new Point(ox, oy); } }

        Rect Bounds()
        {
            var r = Rect.Empty; foreach (var b in sys.Blocks) r.Union(new Rect(b.X - 10, b.Y - 10, b.W + 20, b.H + 34)); return r.IsEmpty ? new Rect(0, 0, 100, 100) : r;
        }
        public void Fit()
        {
            if (sys == null || ActualWidth < 20 || ActualHeight < 20) return; var r = Bounds(); k = Math.Max(0.05, Math.Min(2, Math.Min((ActualWidth - 40) / r.Width, (ActualHeight - 40) / r.Height)));
            ox = (ActualWidth - r.Width * k) / 2 - r.X * k; oy = (ActualHeight - r.Height * k) / 2 - r.Y * k; fit = false; InvalidateVisual(); if (ZoomChanged != null) ZoomChanged();
        }
        public void ZoomAt(Point p, double f) { var n = Math.Max(0.05, Math.Min(12, k * f)); ox = p.X - (p.X - ox) * n / k; oy = p.Y - (p.Y - oy) * n / k; k = n; InvalidateVisual(); if (ZoomChanged != null) ZoomChanged(); }
        public void PanBy(double dx, double dy) { ox += dx; oy += dy; InvalidateVisual(); }
        public SimBlock Hit(Point p) { if (sys == null) return null; var q = new Point((p.X - ox) / k, (p.Y - oy) / k); return sys.Blocks.LastOrDefault(b => new Rect(b.X - 2, b.Y - 2, b.W + 4, b.H + 4).Contains(q)); }
        public Point Center(SimBlock b) { return new Point((b.X + b.W / 2) * k + ox, (b.Y + b.H / 2) * k + oy); }

        protected override void OnMouseWheel(MouseWheelEventArgs e) { ZoomAt(e.GetPosition(this), Math.Pow(1.2, e.Delta / 120.0)); e.Handled = true; }
        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            Focus(); var p = e.GetPosition(this);
            if (e.ChangedButton == MouseButton.Middle) { pan = true; last = p; CaptureMouse(); Cursor = Cursors.ScrollAll; e.Handled = true; return; }
            var b = Hit(p); Selected = b; if (Picked != null) Picked(b);
            if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2 && b != null && Opened != null) Opened(b);
            if (e.ChangedButton == MouseButton.Right && b != null && Menu != null) Menu(b, p); e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (!pan) return; var p = e.GetPosition(this); PanBy(p.X - last.X, p.Y - last.Y); last = p; }
        protected override void OnMouseUp(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle && pan) { pan = false; ReleaseMouseCapture(); Cursor = null; } }
        protected override void OnLostMouseCapture(MouseEventArgs e) { pan = false; Cursor = null; }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            var c = new Point(ActualWidth / 2, ActualHeight / 2); e.Handled = true;
            if (e.Key == Key.Space) Fit(); else if (e.Key == Key.Escape) { if (Up != null) Up(); } else if (e.Key == Key.Enter && sel != null) { if (Opened != null) Opened(sel); }
            else if (e.Key == Key.OemPlus || e.Key == Key.Add) ZoomAt(c, 1.2); else if (e.Key == Key.OemMinus || e.Key == Key.Subtract) ZoomAt(c, 1 / 1.2);
            else if (e.Key == Key.Left) PanBy(40, 0); else if (e.Key == Key.Right) PanBy(-40, 0); else if (e.Key == Key.Up) PanBy(0, 40); else if (e.Key == Key.Down) PanBy(0, -40); else e.Handled = false;
        }
        protected override void OnRenderSizeChanged(SizeChangedInfo i) { InvalidateVisual(); }

        // ---- 描画 ----
        static Brush Col(string s, Brush d)
        {
            if (string.IsNullOrEmpty(s) || s == "automatic") return d; var n = SimModel.Nums(s);
            if (s[0] == '[' && n.Length >= 3) { var c = new SolidColorBrush(Color.FromRgb((byte)(n[0] * 255), (byte)(n[1] * 255), (byte)(n[2] * 255))); c.Freeze(); return c; }
            try { return Ui.C(s == "lightBlue" ? "LightBlue" : s == "darkGreen" ? "DarkGreen" : s); } catch (FormatException) { return d; }
        }
        /// <summary>ポートの位置（モデル座標）</summary>
        public static Point Port(SimBlock b, string port)
        {
            var q = (port ?? "in:1").Split(':'); int i; if (q.Length < 2 || !int.TryParse(q[1], out i)) i = 1; var kind = q[0]; int n; bool head = true; // head: 入力側の辺
            if (kind == "in") n = b.In; else if (kind == "out") { n = b.Out; head = false; } else if (kind == "lconn") n = b.LConn; else if (kind == "rconn") { n = b.RConn; head = false; }
            else { bool side = b.Dir == "up" || b.Dir == "down"; if (kind == "state") return side ? new Point(b.X + b.W, b.Y + b.H / 2) : new Point(b.X + b.W / 2, b.Y + b.H); double f = b.Enable > 0 && b.Trigger > 0 ? (kind == "enable" ? 1 / 3.0 : 2 / 3.0) : 0.5; return side ? new Point(b.X, b.Y + b.H * f) : new Point(b.X + b.W * f, b.Y); }
            if (kind == "in" && b.Type == "Sum" && b.Get("IconShape") == "round")
            {
                var sg = Signs(b); var at = Enumerable.Range(0, sg.Length).Where(x => sg[x] != '|').ToList(); int L = sg.Length, w = i - 1 < at.Count ? at[i - 1] : 0; double a = L == 1 ? Math.PI : Math.PI / 2 + Math.PI * w / (L - 1); double cx = Math.Cos(a), sy = -Math.Sin(a); if (b.Dir == "left") cx = -cx;
                if (b.Dir == "right" || b.Dir == "left") return new Point(b.X + b.W / 2 * (1 + cx), b.Y + b.H / 2 * (1 + sy));
            }
            double t = (2 * i - 1) / (2.0 * Math.Max(1, Math.Max(n, i)));
            switch (b.Dir) { case "left": return new Point(head ? b.X + b.W : b.X, b.Y + b.H * t); case "down": return new Point(b.X + b.W * t, head ? b.Y : b.Y + b.H); case "up": return new Point(b.X + b.W * t, head ? b.Y + b.H : b.Y); default: return new Point(head ? b.X : b.X + b.W, b.Y + b.H * t); }
        }
        static string Signs(SimBlock b) { var s = b.Get("Inputs", "++"); int n; return int.TryParse(s, out n) ? new string('+', Math.Max(1, Math.Min(n, 50))) : s; }
        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.White, null, new Rect(0, 0, ActualWidth, ActualHeight)); if (sys == null) return; if (fit) { fit = false; Dispatcher.BeginInvoke(new Action(Fit)); return; }
            d.PushTransform(new MatrixTransform(k, 0, 0, k, ox, oy)); var pen = new Pen(Ui.Ink, 1); pen.Freeze(); var view = new Rect(-ox / k, -oy / k, ActualWidth / k, ActualHeight / k); view.Inflate(60, 60);
            foreach (var l in sys.Lines) { var s = l.Src == null ? null : sys.Find(l.Src.Key); if (s != null) Wire(d, pen, l, Port(s, l.Src.Port), l.Name); }
            foreach (var b in sys.Blocks) if (view.IntersectsWith(new Rect(b.X, b.Y, b.W, b.H + 14))) Block(d, b);
            d.Pop();
        }
        void Wire(DrawingContext d, Pen pen, SimLine l, Point p, string name)
        {
            var from = p; foreach (var q in l.Points) { var n = new Point(p.X + q[0], p.Y + q[1]); d.DrawLine(pen, p, n); p = n; }
            if (l.Dst != null)
            {
                var b = sys.Find(l.Dst.Key); if (b != null)
                {
                    var e = Port(b, l.Dst.Port); var v = p; if (Math.Abs(p.X - e.X) > 3 && Math.Abs(p.Y - e.Y) > 3) { v = new Point((p.X + e.X) / 2, p.Y); var w = new Point(v.X, e.Y); d.DrawLine(pen, p, v); d.DrawLine(pen, v, w); v = w; }
                    d.DrawLine(pen, v, e); if (l.Dst.Port.StartsWith("in") || l.Dst.Port.StartsWith("en") || l.Dst.Port.StartsWith("tr")) { var u = e - v; if (u.Length > 0.5) { u.Normalize(); var r = new Vector(-u.Y, u.X); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(e, true, true); c.LineTo(e - u * 6 + r * 3, false, false); c.LineTo(e - u * 6 - r * 3, false, false); } d.DrawGeometry(Ui.Ink, null, g); } }
                }
            }
            foreach (var b in l.Branches) { d.DrawEllipse(Ui.Ink, null, p, 1.8, 1.8); Wire(d, pen, b, p, ""); }
            if (!string.IsNullOrEmpty(name) && k > 0.4) d.DrawText(Ui.Text(name.Replace("\n", " "), 9, Ui.Ink2), new Point(from.X + 6, from.Y + 1));
        }
        void Block(DrawingContext d, SimBlock b)
        {
            var r = new Rect(b.X, b.Y, b.W, b.H); var on = b == sel; var fg = Col(b.Get("ForegroundColor"), Ui.Ink); var bg = Col(b.Get("BackgroundColor"), Brushes.White); if (on) bg = Ui.Sel; var pen = new Pen(on ? Ui.SelLine : fg, on ? 2.5 : 1.2); string t = null;
            switch (b.Type)
            {
                case "Inport": case "Outport": case "InportShadow": d.DrawRoundedRectangle(bg, pen, r, b.H / 2, b.H / 2); t = b.PortNo.ToString(); break;
                case "Gain": { t = b.Get("Gain", "1"); var g = new StreamGeometry(); using (var c = g.Open()) { bool L = b.Dir == "left"; if (b.Dir == "right" || L) { c.BeginFigure(L ? r.TopRight : r.TopLeft, true, true); c.LineTo(new Point(L ? r.Left : r.Right, r.Top + r.Height / 2), true, false); c.LineTo(L ? r.BottomRight : r.BottomLeft, true, false); } else { bool u = b.Dir == "up"; c.BeginFigure(u ? r.BottomLeft : r.TopLeft, true, true); c.LineTo(new Point(r.Left + r.Width / 2, u ? r.Top : r.Bottom), true, false); c.LineTo(u ? r.BottomRight : r.TopRight, true, false); } } d.DrawGeometry(bg, pen, g); break; }
                case "Sum": if (b.Get("IconShape") == "round") d.DrawEllipse(bg, pen, new Point(r.X + r.Width / 2, r.Y + r.Height / 2), r.Width / 2, r.Height / 2); else d.DrawRectangle(bg, pen, r); t = Signs(b).Replace("|", ""); if (t.Length > 6) t = "Σ"; break;
                case "Mux": case "Demux": case "BusCreator": case "BusSelector": d.DrawRectangle(on ? Ui.Sel : b.W < 12 ? Ui.Ink : bg, pen, r); break;
                default:
                    d.DrawRectangle(bg, pen, r); if (b.IsSubsystem || b.Type == "Reference") d.DrawRectangle(null, new Pen(on ? Ui.SelLine : Ui.Line, 1), new Rect(r.X + 2.5, r.Y + 2.5, Math.Max(0, r.Width - 5), Math.Max(0, r.Height - 5))); t = Icon(b); break;
            }
            if (k > 0.25 && !string.IsNullOrEmpty(t)) { double z = Math.Min(11, Math.Max(6, b.H * 0.7)), tw = Ui.Text(t, z, fg).Width; if (tw > b.W - 6) z = Math.Max(5, z * (b.W - 6) / tw); var f = Ui.Text(t, z, fg, false, false, Math.Max(6, b.W - 4)); f.TextAlignment = TextAlignment.Center; f.MaxTextHeight = Math.Max(8, b.H); d.DrawText(f, new Point(b.X + 2, b.Y + Math.Max(0, (b.H - f.Height) / 2))); }
            if (b.IsSubsystem && b.Sub != null && k > 0.45 && !b.IsChart && b.W >= 70)
                foreach (var q in b.Sub.Blocks.Where(x => x.Type == "Inport" || x.Type == "Outport"))
                {
                    bool i = q.Type == "Inport"; int n = i ? b.In : b.Out; if (b.H / Math.Max(1, n) < 8 || b.Dir == "up" || b.Dir == "down") continue; var p = Port(b, (i ? "in:" : "out:") + q.PortNo); var f = Ui.Text(q.Label, 9, fg, false, false, b.W / 2 - 6); bool leftSide = p.X < b.X + b.W / 2;
                    d.DrawText(f, new Point(leftSide ? b.X + 5 : b.X + b.W - 5 - f.Width, p.Y - f.Height / 2));
                }
            if (b.Get("ShowName", "on") != "off" && k > 0.35) { var f = Ui.Text(b.Name, 10, fg); f.TextAlignment = TextAlignment.Center; d.DrawText(f, new Point(b.X + b.W / 2, b.Y + b.H + 3)); }
        }
        static string Icon(SimBlock b)
        {
            switch (b.Type)
            {
                case "Constant": return b.Get("Value", "1"); case "UnitDelay": return "1/z"; case "Memory": return "1/z"; case "Delay": return "z^-" + b.Get("DelayLength", "2"); case "Logic": return b.Get("Operator", "AND"); case "RelationalOperator": return b.Get("Operator", "<=").Replace("~=", "≠").Replace(">=", "≧").Replace("<=", "≦");
                case "Goto": return "[" + b.Get("GotoTag", "A") + "]"; case "From": return "[" + b.Get("GotoTag", "A") + "]"; case "DataStoreRead": case "DataStoreWrite": case "DataStoreMemory": return b.Get("DataStoreName", "A"); case "Product": { var s = b.Get("Inputs", "2"); return s.Contains("/") ? "×÷" : "×"; }
                case "MinMax": return b.Get("Function", "min"); case "Switch": return "Switch"; case "Saturate": return "Sat"; case "Abs": return "|u|"; case "Fcn": return b.Get("Expr", "f(u)"); case "Math": return b.Get("Operator", "exp"); case "Trigonometry": return b.Get("Operator", "sin"); case "DataTypeConversion": return "Convert"; case "DiscreteIntegrator": return "K Ts/(z-1)"; case "Integrator": return "1/s"; case "Lookup_n-D": case "Lookup": case "Lookup2D": return "Map"; case "EnablePort": return "Enable"; case "TriggerPort": return "Trigger";
                case "SubSystem": return b.IsChart ? "Stateflow" : ""; case "Reference": return ""; default: return b.Type;
            }
        }
    }

    public class Track { public string Name; public double?[] Exp; public double[] Act; public bool[] Bad; public double H; }
    /// <summary>全信号の波形。クリックで区間を区切る</summary>
    public class Waves : FrameworkElement
    {
        const double L = 180; public List<Track> Tracks = new List<Track>(); public List<int> Cuts = new List<int>(); public int N = 1; public event Action<int> Cut; int hover = -1;
        public Waves() { Cursor = Cursors.Cross; }
        protected override Size MeasureOverride(Size a) { return new Size(double.IsInfinity(a.Width) ? 600 : a.Width, Tracks.Sum(t => t.H) + 4); }
        double X(double s) { return L + s / N * Math.Max(10, ActualWidth - L - 2); }
        public int StepAt(double x) { return x < L ? -1 : Math.Min(N - 1, (int)((x - L) / Math.Max(10, ActualWidth - L - 2) * N)); }
        protected override void OnMouseMove(MouseEventArgs e) { int h = StepAt(e.GetPosition(this).X); if (h != hover) { hover = h; InvalidateVisual(); } }
        protected override void OnMouseLeave(MouseEventArgs e) { hover = -1; InvalidateVisual(); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { int h = StepAt(e.GetPosition(this).X); if (h > 0 && Cut != null) Cut(h); }
        static string V(double? v) { return v.HasValue ? Seg.F(v.Value) : "—"; }
        protected override void OnRender(DrawingContext d)
        {
            d.DrawRectangle(Brushes.White, null, new Rect(0, 0, ActualWidth, ActualHeight)); var grid = new Pen(Ui.Line2, 1); var dash = new Pen(Ui.Line, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) }; double y = 0;
            foreach (var t in Tracks)
            {
                var all = t.Act == null ? new List<double>() : t.Act.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToList(); if (t.Exp != null) all.AddRange(t.Exp.Where(v => v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value)).Select(v => v.Value)); double lo = 0, hi = 1; if (all.Count > 0) { lo = all.Min(); hi = all.Max(); if (hi - lo < 1e-9) { if (lo > 0 && lo <= 1) lo = 0; hi = Math.Max(hi, lo + 1); } }
                double y0 = y; Func<double, double> Y = v => double.IsNaN(v) ? y0 + t.H - 7 : y0 + t.H - 7 - (Math.Max(lo, Math.Min(hi, v)) - lo) / (hi - lo) * (t.H - 14); d.DrawLine(grid, new Point(0, y), new Point(ActualWidth, y));
                int bad = t.Bad == null ? 0 : t.Bad.Count(b => b); if (t.Bad != null) for (int k = 0; k < N; k++) if (t.Bad[k]) { int e = k; while (e + 1 < N && t.Bad[e + 1]) e++; d.DrawRectangle(Ui.BadBg, null, new Rect(X(k), y, X(e + 1) - X(k), t.H)); k = e; }
                d.DrawText(Ui.Text(t.Name, 12, Ui.Ink, false, true, 122), new Point(2, y + 5)); if (bad > 0) d.DrawText(Ui.Text("✕ " + bad + "ステップ不一致", 11, Ui.Bad, true), new Point(2, y + 22));
                foreach (var q in new[] { hi, lo }) { var f = Ui.Text(Seg.F(q), 11, Ui.Ink2, false, true, 60); d.DrawText(f, new Point(L - 6 - f.Width, q == hi ? y + 1 : y + t.H - 15)); }
                if (t.Exp != null) Step(d, new Pen(Ui.Exp, 6), t.Exp, Y); if (t.Act != null) Step(d, new Pen(Ui.Act, 2), Seg.N(t.Act), Y); y += t.H;
            }
            foreach (var c in Cuts.Where(c => c > 0)) d.DrawLine(dash, new Point(X(c), 0), new Point(X(c), y)); d.DrawLine(new Pen(Ui.Line, 1), new Point(L, 0), new Point(L, y));
            if (hover >= 0)
            {
                d.DrawLine(new Pen(Ui.SelLine, 1), new Point(X(hover + .5), 0), new Point(X(hover + .5), y)); y = 0;
                foreach (var t in Tracks) { var s = "ステップ " + hover + "  " + (t.Exp != null ? "期待 " + V(t.Exp[hover]) + "  実測 " : "") + (t.Act == null ? "—" : V(t.Act[hover])); var f = Ui.Text(s, 11, Brushes.White); double x = Math.Min(X(hover + .5) + 8, ActualWidth - f.Width - 12); d.DrawRectangle(Ui.Bar, null, new Rect(x, y + 3, f.Width + 8, f.Height + 2)); d.DrawText(f, new Point(x + 4, y + 4)); y += t.H; }
            }
        }
        void Step(DrawingContext d, Pen p, double?[] v, Func<double, double> Y)
        {
            var g = new StreamGeometry(); using (var c = g.Open()) { bool on = false; for (int k = 0; k < N; k++) { if (!v[k].HasValue) { on = false; continue; } var y = Y(v[k].Value); if (on) c.LineTo(new Point(X(k), y), true, false); else c.BeginFigure(new Point(X(k), y), false, false); c.LineTo(new Point(X(k + 1), y), true, false); on = true; } } d.DrawGeometry(null, p, g);
        }
    }
}
