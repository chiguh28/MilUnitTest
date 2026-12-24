// Excel(.xlsx) 出力。Excel 本体は不要
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;

namespace MilUnitTest
{
    public class Sheet
    {
        public string Name; public List<object[]> Rows = new List<object[]>(); public double[] Widths = new double[0]; public int FreezeRow, FreezeCol;
        public void Add(params object[] c) { Rows.Add(c); }
    }
    public class Cell { public object V; public int S; public Cell(object v, int s) { V = v; S = s; } }

    public static class Xlsx
    {
        // 書式番号: 0 標準 1 題 2 見出し 3 枠 4 OK 5 NG 6 注記 7 入力 8 期待値
        const string Styles = "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"6\"><font><sz val=\"10\"/><name val=\"BIZ UDPゴシック\"/></font><font><b/><sz val=\"15\"/><name val=\"BIZ UDPゴシック\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"BIZ UDPゴシック\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FF0A7A1A\"/><name val=\"BIZ UDPゴシック\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFC22B2C\"/><name val=\"BIZ UDPゴシック\"/></font><font><sz val=\"10\"/><color rgb=\"FF53615E\"/><name val=\"BIZ UDPゴシック\"/></font></fonts>" +
            "<fills count=\"6\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF20302D\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFBE3E2\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF6F8F6\"/></patternFill></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFFF6E0\"/></patternFill></fill></fills>" +
            "<borders count=\"2\"><border><left/><right/><top/><bottom/><diagonal/></border><border><left style=\"thin\"><color rgb=\"FFC9D0CC\"/></left><right style=\"thin\"><color rgb=\"FFC9D0CC\"/></right><top style=\"thin\"><color rgb=\"FFC9D0CC\"/></top><bottom style=\"thin\"><color rgb=\"FFC9D0CC\"/></bottom><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs><cellXfs count=\"9\">" +
            "<xf fontId=\"0\" fillId=\"0\" borderId=\"0\"/><xf fontId=\"1\" fillId=\"0\" borderId=\"0\" applyFont=\"1\"/>{2}{3}{4}{5}<xf fontId=\"5\" fillId=\"0\" borderId=\"0\" applyFont=\"1\"/>{7}{8}</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";
        static string Xf(int font, int fill) { return "<xf fontId=\"" + font + "\" fillId=\"" + fill + "\" borderId=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>"; }
        static string E(string s) { return SecurityElement.Escape(new string(s.Where(c => c >= ' ' || c == '\n' || c == '\t').ToArray())); }
        static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }

        public static void Save(string file, List<Sheet> sheets)
        {
            const string H = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"; const string M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", K = "http://schemas.openxmlformats.org/package/2006/";
            var tmp = file + ".tmp"; File.Delete(tmp);
            using (var z = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                Action<string, string> put = (n, t) => { using (var w = new StreamWriter(z.CreateEntry(n).Open(), new UTF8Encoding(false))) w.Write(H + t); };
                put("[Content_Types].xml", "<Types xmlns=\"" + K + "content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" + string.Concat(sheets.Select((s, i) => "<Override PartName=\"/xl/worksheets/sheet" + (i + 1) + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
                put("_rels/.rels", "<Relationships xmlns=\"" + K + "relationships\"><Relationship Id=\"rId1\" Type=\"" + R + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                put("xl/workbook.xml", "<workbook xmlns=\"" + M + "\" xmlns:r=\"" + R + "\"><sheets>" + string.Concat(sheets.Select((s, i) => "<sheet name=\"" + E(s.Name) + "\" sheetId=\"" + (i + 1) + "\" r:id=\"rId" + (i + 1) + "\"/>")) + "</sheets></workbook>");
                put("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"" + K + "relationships\">" + string.Concat(sheets.Select((s, i) => "<Relationship Id=\"rId" + (i + 1) + "\" Type=\"" + R + "/worksheet\" Target=\"worksheets/sheet" + (i + 1) + ".xml\"/>")) + "<Relationship Id=\"rId" + (sheets.Count + 1) + "\" Type=\"" + R + "/styles\" Target=\"styles.xml\"/></Relationships>");
                put("xl/styles.xml", Styles.Replace("{2}", Xf(2, 2)).Replace("{3}", Xf(0, 0)).Replace("{4}", Xf(3, 0)).Replace("{5}", Xf(4, 3)).Replace("{7}", Xf(0, 4)).Replace("{8}", Xf(0, 5)));
                for (int n = 0; n < sheets.Count; n++) put("xl/worksheets/sheet" + (n + 1) + ".xml", Body(sheets[n], M));
            }
            File.Delete(file); File.Move(tmp, file);
        }
        static string Body(Sheet s, string ns)
        {
            var b = new StringBuilder("<worksheet xmlns=\"" + ns + "\"><sheetViews><sheetView workbookViewId=\"0\" showGridLines=\"0\">");
            if (s.FreezeRow > 0 || s.FreezeCol > 0) b.Append("<pane " + (s.FreezeCol > 0 ? "xSplit=\"" + s.FreezeCol + "\" " : "") + (s.FreezeRow > 0 ? "ySplit=\"" + s.FreezeRow + "\" " : "") + "topLeftCell=\"" + Col(s.FreezeCol) + (s.FreezeRow + 1) + "\" activePane=\"" + (s.FreezeCol == 0 ? "bottomLeft" : s.FreezeRow == 0 ? "topRight" : "bottomRight") + "\" state=\"frozen\"/>");
            b.Append("</sheetView></sheetViews>"); if (s.Widths.Length > 0) b.Append("<cols>" + string.Concat(s.Widths.Select((w, i) => "<col min=\"" + (i + 1) + "\" max=\"" + (i + 1) + "\" width=\"" + w.ToString(CultureInfo.InvariantCulture) + "\" customWidth=\"1\"/>")) + "</cols>"); b.Append("<sheetData>");
            for (int r = 0; r < s.Rows.Count; r++)
            {
                b.Append("<row r=\"" + (r + 1) + "\">");
                for (int c = 0; c < s.Rows[r].Length; c++)
                {
                    var o = s.Rows[r][c]; int st = 0; var q = o as Cell; if (q != null) { st = q.S; o = q.V; } if (o == null && st == 0) continue; var at = " r=\"" + Col(c) + (r + 1) + "\" s=\"" + st + "\"";
                    if (o == null) b.Append("<c" + at + "/>"); else if ((o is double && !double.IsNaN((double)o) && !double.IsInfinity((double)o)) || o is int) b.Append("<c" + at + "><v>" + Convert.ToString(o, CultureInfo.InvariantCulture) + "</v></c>"); else b.Append("<c" + at + " t=\"inlineStr\"><is><t xml:space=\"preserve\">" + E(o.ToString()) + "</t></is></c>");
                }
                b.Append("</row>");
            }
            return b.Append("</sheetData></worksheet>").ToString();
        }
    }

    public static class Report
    {
        static Cell H(object v) { return new Cell(v, 2); } static Cell B(object v) { return new Cell(v, 3); }
        static Cell J(string v) { return v == "OK" ? new Cell("OK", 4) : v == "NG" ? new Cell("NG", 5) : new Cell(v, 3); }
        static object Val(string t) { double d; return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (object)d : t; }
        public static List<Sheet> Build(Suite s, List<MVar> cal, string version)
        {
            var v = s.Pats.Select(p => s.Verdict(p)).ToList(); var a = new Sheet { Name = "表紙", Widths = new double[] { 26, 78 } };
            a.Add(new Cell("単体テスト結果", 1)); a.Add(); a.Add(H("項目"), H("内容"));
            a.Add(B("総合判定"), new Cell(s.Passed ? "合格" : "未達あり", s.Passed ? 4 : 5)); a.Add(B("モデル"), B(s.Lib)); a.Add(B("サブシステム"), B(s.Block.Replace("\n", " "))); a.Add(B("周期 [秒]"), B(s.Ts)); a.Add(B("実行日時"), B(DateTime.Now.ToString("yyyy-MM-dd HH:mm"))); a.Add(B("MATLAB"), B(version == "" ? "未実行" : version));
            a.Add(B("パターン数"), B(string.Format("{0}（自動 {1} / 手動 {2}）", v.Count, s.Pats.Count(p => p.Source == "自動"), s.Pats.Count(p => p.Source != "自動")))); a.Add(B("OK / NG / 期待値なし / 未実行"), B(string.Join(" / ", new[] { "OK", "NG", "期待値なし", "未実行" }.Select(k => v.Count(x => x == k)))));
            a.Add(B("判定した範囲"), B(string.Format("{0} / {1}（出力×ステップ）", s.Pats.Sum(p => p.Judged), s.Pats.Sum(p => p.Total)))); a.Add(B("期待値の作り方"), B(s.UsePrev ? "変更: 前の版の出力を使い、変わった区間を修正。前の版: " + s.PrevLib : "新規: 手入力"));
            foreach (var k in new[] { "MCDC", "Condition", "Decision" }) { var c = s.CovKind == "実測" ? s.Cover(k) : null; a.Add(B(k == "MCDC" ? "MC/DC" : k), B(c == null ? "未計測" : c[1] == 0 ? "対象なし" : string.Format("{0}%（{1}/{2}{3}）", c[0] * 100 / c[1], c[0], c[1], c[2] > 0 ? "、除外 " + c[2] : ""))); }
            if (s.Html != "") a.Add(B("MATLABのカバレッジ詳細"), B(s.Html));

            var r = new Sheet { Name = "パターンと結果", Widths = new double[] { 10, 24 }.Concat(Enumerable.Repeat(12.0, 20)).ToArray(), FreezeCol = 2 };
            for (int i = 0; i < s.Pats.Count; i++)
            {
                var p = s.Pats[i]; var org = p.Org.SelectMany(x => x).ToList(); r.Add(new Cell("No." + p.No + "  " + p.Name, 1), null, null, null, J(v[i]));
                r.Add(new Cell(p.Source + " / " + p.N + "ステップ / 期待値: " + string.Join("+", new[] { org.Contains('p') ? "前の版" : null, org.Contains('h') ? "手入力" : null }.Where(x => x != null).DefaultIfEmpty("なし")), 6));
                r.Rows.Add(new object[] { H("区分"), H("信号＼ステップ") }.Concat(p.Cuts.Select(c => (object)H(p.EndOf(c) == c ? c.ToString() : c + "–" + p.EndOf(c)))).ToArray());
                for (int k = 0; k < s.In.Count; k++) { var q = s.In[k]; r.Rows.Add(new object[] { new Cell(q.Auto ? "前回値" : "入力", 7), new Cell(q.Name, 7) }.Concat(p.Cuts.Select(c => (object)new Cell(q.Auto ? "自動" : Val(Seg.Text(Seg.N(p.In[k]), c, p.EndOf(c), Seg.IsInt(q.Type))), 7))).ToArray()); }
                for (int o = 0; o < s.Out.Count; o++)
                {
                    bool it = Seg.IsInt(s.Out[o].Type); r.Rows.Add(new object[] { new Cell("期待値", 8), new Cell(s.Out[o].Name, 8) }.Concat(p.Cuts.Select(c => { var t = Seg.Text(p.Exp[o], c, p.EndOf(c), it); return (object)new Cell(t == "" ? "判定なし" : Val(t), 8); })).ToArray());
                    r.Rows.Add(new object[] { B("実測値"), B(s.Out[o].Name) }.Concat(p.Cuts.Select(c => { if (p.Res == null) return (object)B("未実行"); int e = p.EndOf(c), n = s.BadCount(p, o, c, e); var t = Seg.Text(Seg.N(p.Res[o]), c, e, it); return n > 0 ? new Cell("NG " + t + "（" + n + "ステップ）", 5) : B(Val(t)); })).ToArray());
                }
                r.Add();
            }
            var w = new Sheet { Name = "全ステップの値", FreezeRow = 1, FreezeCol = 3, Widths = new double[] { 6, 9, 10 }.Concat(Enumerable.Repeat(16.0, s.In.Count + 2 * s.Out.Count)).ToArray() };
            w.Rows.Add(new object[] { H("No"), H("ステップ"), H("時刻[秒]") }.Concat(s.In.Where(q => !q.Auto).Select(q => (object)H(q.Name))).Concat(s.Out.SelectMany(o => new object[] { H(o.Name + " 期待"), H(o.Name + " 実測") })).ToArray());
            foreach (var p in s.Pats) for (int k = 0; k < p.N; k++) w.Rows.Add(new object[] { B(p.No), B(k), B(Math.Round(k * s.Ts, 9)) }.Concat(Enumerable.Range(0, s.In.Count).Where(i => !s.In[i].Auto).Select(i => (object)B(p.In[i][k]))).Concat(Enumerable.Range(0, s.Out.Count).SelectMany(o => new object[] { new Cell(p.Exp[o][k].HasValue ? (object)p.Exp[o][k].Value : null, 8), new Cell(p.Res == null ? null : (object)p.Res[o][k], s.Bad(p, o, k) ? 5 : 3) })).ToArray());
            var c2 = new Sheet { Name = "カバレッジ", FreezeRow = 1, Widths = new double[] { 12, 50, 60, 10, 40 } }; c2.Add(H("種別"), H("ブロック"), H("内容"), H("結果"), H("除外の理由"));
            if (s.CovKind != "実測") c2.Add(new Cell("未計測", 6)); else foreach (var o in s.Objs) { string why; s.Excl.TryGetValue(o.Key, out why); c2.Add(B(o.Kind), B(o.Block.Replace("\n", " ")), B(o.Text), o.Hit ? new Cell("達成", 4) : why != null ? B("除外") : new Cell("未達", 5), B(o.Hit ? "" : why ?? "")); }
            var m = new Sheet { Name = "適合定数", FreezeRow = 1, Widths = new double[] { 26, 50, 40, 26 } }; m.Add(H("定数名"), H("値（Mファイルの記述）"), H("説明"), H("Mファイル")); foreach (var x in cal) m.Add(B(x.Name), B(x.Expr), B(x.Note), B(x.File));
            return new List<Sheet> { a, r, w, c2, m };
        }
    }
}
