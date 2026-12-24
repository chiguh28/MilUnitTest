# MIL単体テストツール 引き継ぎ書

## 目的
Simulink サブシステム単位の単体テストで、人の作業を「足りないパターンの追加」と「期待値の決定」だけにする。ハーネス作成・パターン生成・実行・判定・カバレッジ・Excelレポートは自動化する。

## 構成
C#（WPF、.NET Framework 4.8、C# 5 の文法まで。Windows 標準の csc でビルド）と MATLAB スクリプト。COM で `mut_main` を呼び、`job.txt` / `result.txt` で受け渡す（形式は `matlab/PROTOCOL.md`）。

| やりたいこと | 場所 |
|---|---|
| .slx / .mdl の読み込み（MATLAB不要） | `src/Model.cs` `XmlModel` / `MdlModel` |
| 区間・判定・前の版の期待値 | `src/Core.cs` `Seg` / `Suite` |
| `_old` の判定、入出力の一覧、周期の候補 | `src/Core.cs` `Interface` |
| Mファイルの定数の表示 | `src/Core.cs` `MFiles`（実際の値は MATLAB が読む） |
| テストの保存 | `src/Core.cs` `Store`。`ドキュメント\MilUnitTest\` の下に自動保存 |
| MATLAB 呼び出し、結果の取り込み、SVN | `src/Engine.cs` |
| Excel 出力 | `src/Report.cs`（Excel 本体は不要） |
| 図の描画とマウス操作、波形 | `src/Diagram.cs` |
| 画面 | `src/App.cs` `MainWindow` |
| ハーネス / 生成 / 実行とカバレッジ | `matlab/mut_harness.m` / `mut_generate.m` / `mut_run.m` |
| 会社PCでの確認 | `matlab/mut_selfcheck.m`（画面の「動作確認」） |

## 決まったこと
- 会社は MATLAB R2015a。Design Verifier と Verification and Validation あり。目標は MC/DC 100%
- 名前に `_old`（小文字）を含む入力は、`_old` を除いた名前の出力から Unit Delay で戻す
- 適合定数は M ファイルの値をそのまま使う。コールバックで読めなければ同じフォルダの M スクリプトを全部実行する
- 期待値は区間単位。新規は変化点だけ入力、変更は前の版（SVN）の出力を入れて変わった区間だけ直す
- 図の操作は MATLAB に合わせる（ホイール=拡大縮小、ホイールボタン+移動=スクロール、ダブルクリック=中へ、Esc=上へ、Space=全体）

## 不変条件
- 今回の版の実測値を期待値へ写す機能は付けない
- 入力が変わったら結果とカバレッジを捨てる
- 手で入れた期待値（`Org`=`h`）は、前の版の取り込みで上書きしない
- カバレッジの3種類がそろって返らなければ合格にしない

## ビルド・テスト
`build.bat`（`dist\` を作り、計算のテストも実行）。画面のテストは `obj\Tests.exe testdata shots`（ウィンドウが数秒開く）。
テストの MATLAB 役は `FakeEngine`（ダミー計算）。

ダウンロードした公開モデルは Git に入れていない（`testdata/README.md` に入手元）。無いと、その読み込みテストは SKIP と表示して飛ばす。
`dist\` は会社PCでそのまま使えるように Git に入れている。`src\` か `matlab\` を変えたら `build.bat` を実行し、`dist\` も一緒にコミットする。

## 未確認（R2015a の実機が必要）
- MATLAB スクリプトは一度も実行していない。特に decisioninfo 等の戻り値、sldvData の構造、Stateflow の明細、日本語のブロック名
- SVN からの取得は、このPCに svn が無く未実行
- `Interface.Periods` の「周期」は、マスク・SampleTime・説明文・Mファイル・FixedStep の順に候補を探す。会社のモデルでどこに書いてあるかは未確認

## 未対応
- ベクトル・バス信号、function-call、If/Case Action（エラーになる）
- 親のマスク変数、対象をまたぐ Goto/From・データストアに頼るサブシステム
- 別フォルダのライブラリへの参照（図で中に入れない）、Stateflow の中身の表示

## 次の一手
1. 会社PCで「動作確認」を実行し、`selfcheck.txt` をもとに MATLAB スクリプトを直す
2. 実モデル1つで、周期・`_old`・適合定数が正しく拾えるか確かめる
