# MIL単体テストツール 引き継ぎ書

AI がコードを全部読まずに編集できるようにするための文書。**まず「1」で触る場所を決め、「3」の該当項目だけ読んでから、その関数だけを開く。**

目的: Simulink サブシステム単位の単体テストで、人の作業を「足りないパターンの追加」と「期待値の決定」だけにする。
構成: C#（WPF）の画面と計算 + MATLAB スクリプト。COM で `mut_main` を呼び、`job.txt` / `result.txt` で受け渡す。

## 1. どこを触るか

### 読み方（トークン節約）
- 全部読むと約200KB。特に `src/App.cs`（約57KB）は全文を開かない
- 1行が長い（1000字を超える行もある）。検索は関数名で行い、出力を切り詰める。例: `grep -n "UIElement Detail" src/App.cs | cut -c1-160`
- 行番号はすぐずれるので、この文書では関数名で示す
- `dist/` は `build.bat` の出力なので読まない・直接編集しない。`prototype/` は初期の画面試作で、本体では使っていない

### 変更内容 → 場所
| やりたいこと | ファイル | 関数・クラス |
|---|---|---|
| モデル形式の読み込み | `src/Model.cs` | 入口 `SimModel.Load`、.slx は `XmlModel`、旧 .mdl は `MdlModel`、共通の後処理 `Finish` |
| 入出力の一覧、`_old` の対応づけ | `src/Core.cs` | `Interface.Build` |
| 接頭辞から型を決める | `src/Core.cs` | `Interface.PrefixType` |
| バス出力を信号ごとに分ける | `src/Core.cs` | `Interface.BusOf`、`Source`。MATLAB 側は `matlab/mut_harness.m` の `local_outputs` |
| 周期の候補探し | `src/Core.cs` | `Interface.Periods`、`IsPeriod`、`Unit` |
| Mファイルの定数の表示 | `src/Core.cs` | `MFiles.Read`、`UsedBy`、`Value` |
| 区間の切り方・表示・入力の解釈 | `src/Core.cs` | `Seg.Find`、`Recut`、`Text`、`Parse` |
| 合否・カバレッジの判定 | `src/Core.cs` | `Suite.Verdict`、`Same`、`Cover`、`CovFull`、`Passed` |
| 前の版の期待値 | `src/Core.cs` | `Suite.ApplyPrev`、`ClearPrev` |
| 保存形式、モデル変更時の対応づけ | `src/Core.cs` | `Store.Save`、`Load`、`Rebind` |
| MATLAB との受け渡し | `src/Engine.cs` | `Job.Write`、`Read`、`ApplyGenerated`、`OutOf`。形式は `matlab/PROTOCOL.md` |
| MATLAB の起動・接続 | `src/Engine.cs` | `MatlabEngine.Call` |
| SVN からの取得 | `src/Engine.cs` | `Svn.Export` |
| Excel レポートの中身 / 書き出し | `src/Report.cs` | `Report.Build` / `Xlsx.Save`、`Body` |
| 図のマウス・キー操作 | `src/Diagram.cs` | `Diagram` の `OnMouseWheel`、`OnMouseDown`、`OnMouseMove`、`OnKeyDown` |
| 図のブロックと線の描き方 | `src/Diagram.cs` | `Port`（端子の位置）、`Wire`、`Block`、`Icon` |
| 波形 | `src/Diagram.cs` | `Waves` |
| 色・フォント | `src/Diagram.cs` | `Ui` |
| 階層の移動、ライブラリ参照の解決 | `src/App.cs` | `Show`、`OpenBlock`、`GoUp`、`Resolve` |
| テスト画面の各部分 | `src/App.cs` | `Toolbar`（上）、`List`（左）、`Detail`（中央の表と波形）、`CovView`（右）、`IoView`（入出力） |
| 入力マスの確定・再描画 | `src/App.cs` | `Field`、`Commit`、`Changed`、`Draw` |
| Excel からの貼り付け | `src/App.cs` | `Bulk` |
| 自動作成・実行の流れ | `src/App.cs` | `Generate`、`Run`、`Call`、`Busy` |
| ハーネス作成 | `matlab/mut_harness.m` | |
| 呼び出し元のモデルから型を読む | `matlab/mut_types.m` | 画面側は `src/App.cs` の `ReadTypes`、取り込みは `src/Engine.cs` の `Job.ApplyTypes` |
| 定数とシグナルオブジェクトの読み込み | `matlab/mut_load.m` | .sldd は `local_load_objects` |
| パターン自動作成 | `matlab/mut_generate.m` | |
| 実行 / カバレッジの明細 | `matlab/mut_run.m` | 本体 / `local_coverage`、`local_query` |
| job.txt の読み取り、後片付け | `matlab/mut_main.m` | `local_read_job`、`local_cleanup` |
| 会社PCでの確認 | `matlab/mut_selfcheck.m` | 画面の「動作確認」 |

### 一緒に直す場所
| 変えるもの | 合わせるもの |
|---|---|
| job/result の項目 | `matlab/PROTOCOL.md`、`Job.Write` / `Read`、`mut_main.m` の `local_read_job`、`tests/Tests.cs` の `FakeEngine` |
| `Pattern` / `Suite` に保存したい項目 | `Store.Save`、`Load`、入出力ごとの配列なら `Rebind` も |
| `Pattern` のステップ配列 | `Suite.Add`、`Seg.Resize`、`Seg.Merge` |
| `src/` か `matlab/` のどれか | `build.bat` を実行し、更新された `dist/` も一緒にコミット |

### データの形
- `Suite` = 1サブシステムのテスト。入出力 `In` / `Out`、パターン `Pats`、カバレッジ `Objs`（明細）/ `Totals`（合計）、除外理由 `Excl`
- `Pattern` = 1パターン。`In`、`Exp`（期待値、null=判定しない）、`Org`（期待値の出どころ）、`Res`（実測値、null=未実行）はどれも［信号］［ステップ］。`Cuts` は区間の開始位置で計算結果、`User` は人が切った位置
- `SigIn.Fb` は戻す出力の番号（1始まり、0=手で入力）。ファイル内の入出力番号も1始まり、C# の配列は0始まり

## 2. 守ること（不変条件）
- 今回の版の実測値を期待値へ写す機能は付けない。付けると必ず合格し、テストの意味がなくなる
- 入力が変わったら結果とカバレッジを捨てる（`Suite.Dirty`）。期待値だけの変更では捨てない（再実行せずに判定し直せる）
- 手で入れた期待値（`Org`=`h`）は、前の版の取り込みで上書きしない
- カバレッジは3種類そろって返らなければ合格にしない。「対象なし（0/0）」と「結果なし」は区別する
- 適合定数はアプリから変更しない
- C# は 5 の文法まで（`$""`、`?.`、`nameof`、`=>` のメンバーは不可）。XAML ファイルも使わない
- `.m` と `build.bat` は ASCII のみ（日本語のコメントも不可）

## 3. なぜこの作りか（複雑なところの背景）

### 全体
- **Windows 標準の csc でビルド**: 会社PCに開発環境を入れずに済ませるため。C# 5 と XAML なしの制限はここから来る
- **`dist/` を Git に入れる**: 会社PCで clone してすぐ使うため
- **MATLAB とはファイルで受け渡し**: COM で配列を直接渡すより、失敗したときに job/result を見て原因を追える。MATLAB なしのPCでも `FakeEngine` で前後をテストできる
- **モデルを自前で解析する**: 画面表示と入出力の一覧を、MATLAB のないPCでも、起動を待たずに出すため。表示用なので、実行時の正しさは MATLAB 側が決める

### 区間（`Seg`）
- **値はステップごとに持ち、区間は表示と入力だけに使う**: 100ステップの期待値を1つずつ入れるのは現実的でない。一方、区間で保存すると、入力ごとに変化点が違う場合や、前の版との1ステップのずれを表せない
- **`Recut` の 12 と 6**: 変化点が多い信号まで区間に反映すると列が増えすぎるので、超えた信号は区切りに使わない。経験的な値で、根拠となる計測はない。その信号は表で `a…b` と出る
- **`Find` の直線は3ステップ以上**: 2点ならどんな値でも直線とみなせてしまい、普通の段差まで傾きと判定するため
- **`Mark` で編集した範囲を `User` に残す**: 隣と同じ値を入れた瞬間に `Recut` で区間がくっつき、入力中のマスが消えるのを防ぐ

### 期待値と前の版（`Org`、`PrevStale`）
- **`Org` を1ステップごとに持つ**: 変更時は「前の版の出力を入れ、変わった所だけ人が直す」。値だけでは人が直したものか区別できず、次の取り込みで消してしまう
- **`PrevStale`**: 前の版の実行は時間がかかるので、入力か前の版が変わったときだけ取り直す。期待値を空に戻したときも立てる（次の実行で前の版の値が戻る）
- **前の版はカバレッジなしで実行**: 必要なのは出力だけだから。`Run` は前の版→今の版の順に2回呼ぶ
- **前の版はファイル名が今と同じでないと受け付けない**（`PrevSet`）: ブロックのパスがモデル名で始まるため、名前が違うと見つからない

### `_old`（`Interface.Build`、`mut_harness.m`）
- 前回値が入力ポートになっているモデルなので、サブシステム単体では値が決まらない。ハーネス側で `X` の出力を Unit Delay に通し、`X_old` に戻す
- 正規表現 `_old(?![a-z])` は、`_older` のような別の単語を拾わないため。ポート名になければ線の名前も見る
- 対応する出力がなければ `Fb`=0 になり、手入力の信号として扱う。画面の「入出力」で選び直せる

### 入力の型（`mut_types.m`、`Suite.NoType`）
- トップの入力と信号には必ず型の接頭辞が付く（ユーザー確認済み）: `B_`=boolean、`U1_`/`U2_`/`U4_`=uint8/16/32、`S1_`/`S2_`/`S4_`=int8/16/32。小数の型は使わない。`PrefixType` が最優先で、なければポートの型の指定を見る
- 入力ポートの型は「継承」で、実際には呼び出し元の信号で決まる。接頭辞がないとき（内側のサブシステムを直接テストするときなど）だけ、呼び出し元から読む
- 以前は型が空だと `double` と仮定していて、自動作成が型不一致で失敗した。仮定をやめ、型が1つでも未設定なら実行前に止める。**この仮定を戻さない**
- 型は、呼び出し元を1回コンパイルして確定した値を読む。ファイルを解析して信号をたどる方法は、継承や変換の規則を作り直すことになるため採らない
- 使用箇所はライブラリリンクの参照先で探す。対象がリンクの内側にあることも多いので、参照先のパスが対象の先頭部分と一致するものも含める（`local_instances`）
- 使用箇所ごとに型が違うときは勝手に選ばず、未設定のままにして人が選ぶ

### バス出力（`Interface.BusOf`、`mut_harness.m` の `local_outputs`）
- 会社のモデルの出力は全部バス。`Simulink.Bus` の定義はなく（仮想バス）、シグナルオブジェクトは Bus Creator に入る前の1本ずつの信号に付く（ユーザー確認済み）
- 期待値は信号ごとに決めるので、出力をバスの中の信号に分けて持つ。`SigOut.Port` がポート、`Elem` がバスの中のパス。`SigIn.Fb` は**分けた後の番号**
- 中の信号は、線を Outport から Bus Creator までさかのぼって見つける。内側のサブシステムで作ったバス、From/Goto、入れ子のバスもたどる
- ハーネスでは Bus Selector で分ける。名前のない信号や伝播した名前は Simulink の版で変わりうるので、C# と MATLAB の対応は**名前でなく順番**で取る。数が違えばエラー、名前だけ違えば warning
- シグナルオブジェクトはデータディクショナリ（.sldd）にある（ユーザー確認済み）。`mut_load` は中のオブジェクトだけを base へ写し、ハーネスは .sldd に結び付けない。R2015a では結び付けたモデルから base の適合定数が見えなくなるため（実機では未確認）。普通の数値は写さない（適合定数を黙って置き換えないため）

### 周期（`Interface.Periods`）
- 会社のモデルでどこに周期が書かれているか未確認なので、1か所に決めず、候補を確からしい順に集める。順番は マスク →「周期」を含むブロックやモデルの項目 → 説明文 → SampleTime → Mファイル → FixedStep
- 先頭を自動で選び、出どころも画面に出すので、違っていれば人が選び直せる。`FixedStep` が最後なのは、ライブラリでは実際の周期と限らないため
- ms の換算は、名前か説明に ms とあるときだけ（`Unit`）

### モデルの読み込み（`Model.cs`）
- 形式は3つ: zip の .slx、旧テキストの .mdl、中身が XML の .mdl（`__MWOPC_`）。拡張子では決まらないので先頭の中身で見分ける
- 新しい .slx は階層ごとに別ファイル（`Ref`）、R2015a 頃は1ファイル。`XmlModel.Sys` は両方を扱う
- ポート数はモデルに省略されることがあり、`Defaults` の表で補う。線の端がずれて描かれたらまずここを疑う
- 旧 .mdl の文字コードは `SavedCharacterEncoding` に従う（日本語環境では CP932）

### 画面（`App.cs`、`Diagram.cs`）
- **`Draw` は毎回画面を全部作り直す**: 部分更新の食い違いを避けるため。その代わり、スクロール位置とフォーカス（`Test.Focus`）を自分で戻している
- **`Changed` が描画を遅らせる**: 入力マスからボタンへ移るとき、先にマスの確定が走る。そこですぐ作り直すと、押しかけのボタンが消えてクリックが効かない。マウスが離れるまで `pending` で待つ
- **`Commit`**: タブの切り替えや実行の前に、まだ確定していないマスを取り込む。操作を足すときは最初に呼ぶ
- **`Worker`**: MATLAB の COM は作ったスレッドから呼び続ける必要があるため、専用の STA スレッドを1本使う。画面のスレッドで呼ぶと固まる

### MATLAB スクリプト
- **`mut_load.m` が先にモデルのフォルダへ `cd` する**: コールバックが定数の Mファイルを名前だけで呼ぶ場合、パス上にある別の版を読まないため。元のフォルダには `mut_main` が戻す
- **コールバックで変数が増えなければ、同じフォルダの Mスクリプトを全部実行する**: `load_system` では OpenFcn が動かないため
- **コピーしたブロックのリンクを切る**（`local_break_links`）: ハーネス内で完結させ、Stateflow を通常のチャートとして調べられるようにするため
- **1パターンを `sim` と `cvsim` で2回実行する**（`mut_run.m`）: `cvsim` の出力形式の版による違いに頼らないため。遅ければ、実機で形式を確かめてから1回にまとめる
- **カバレッジは明細（`obj`）と合計（`cov`）を別々に取り、違えば warn を出す**: 明細の取りこぼしに気づくため。合否は合計で決める
- **後片付けは自分が開いたモデルだけ閉じる**（`local_cleanup`）: 人が開いている MATLAB のモデルを閉じないため。例外として、同じ名前で別フォルダのモデルが開いていると閉じる（未保存なら止める）

## 4. ビルド・テスト
```
build.bat                               dist\ を作り、計算のテストも実行
obj\Tests.exe testdata\downloaded       計算のテストだけ
obj\Tests.exe testdata shots            画面のテスト（ウィンドウが数秒開く。画像は shots\。終わるまでマウスを動かさない）
```
- テストの MATLAB 役は `FakeEngine`（ダミー計算）。**合格しても MATLAB 側の動作確認にはならない**
- 公開モデルは Git に入れていない（入手元は `testdata/README.md`）。無いと計算のテストの一部を SKIP し、画面のテストは失敗する

## 5. 未確認・既知の制限
未確認（R2015a の実機が必要）
- MATLAB スクリプトは一度も実行していない。特に decisioninfo などの戻り値、sldvData の構造、Stateflow の明細、日本語のブロック名
- SVN からの取得（開発PCに svn がない）
- バス出力の分解、.sldd の読み込み、`Sample_Lib.mdl` が Simulink で開けること（MATLAB なしで書き出したファイル）
- 型不一致の修正。報告されたエラーの全文は見ていないため、ほかの原因が残っている可能性がある
- 会社のモデルで周期を正しく拾えるか

既知の制限
- 入出力の名前が変わると、`Store.Rebind` は入出力の設定（型・範囲・初期値・許容差・戻す出力）をモデルの値に戻す。名前が同じなら、モデル側で型や範囲だけが変わっても気づかない
- カバレッジの除外は「種類・ブロック・説明文」で覚える。自動作成時と実行時で説明文が違うと引き継がれない
- .sldd はモデルと同じフォルダのものだけを読む。会社での置き場所は未確認
- 別ファイルのライブラリ参照の中で作られたバスは、さかのぼれず型エラーになる
- ベクトル信号、バスの入力、function-call、If/Case Action は未対応（エラーになる）
- 親のマスク変数、対象をまたぐ Goto/From・データストアに頼るサブシステムは未対応
- 型は double / single / int8〜uint32 / boolean だけ。固定小数点と Enum は未対応
- 型を読む呼び出し元には、参照モデル（Model ブロック）の中は探さない。その参照モデル自体を選ぶ
- 別フォルダのライブラリ参照と Stateflow は、図で中を表示できない

## 6. 次の一手
0. 開発PCに MATLAB の体験版を入れ、`testdata/sample/patterns/Sample_Lib.mdl` の3パターンで自動作成→実行を通す。通ったら `mut_selfcheck.m` にバス出力の確認を足す
1. 会社PCで「動作確認」を実行し、`selfcheck.txt` をもとに MATLAB スクリプトを直す
2. 実モデル1つで、周期・`_old`・適合定数が正しく拾えるか確かめる
