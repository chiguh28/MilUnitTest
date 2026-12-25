# C# アプリ ⇔ MATLAB のファイル形式

UTF-8（BOMなし）、1行1レコード、タブ区切り。文字列中の改行は `\n`、タブは `\t`、`\` は `\\` に置き換える。
数値配列は空白区切り。前回値は `kind=old`、`fb` は戻す出力の番号（1始まり、0 は戻さず入力として扱う）。

## 呼び出し
`mut_main('<job.txt の絶対パス>')`。結果は同じフォルダの `result.txt`。例外は外へ投げず `error` 行に書く。
途中経過は同じフォルダの `progress.txt` に1行ずつ追記する。

## job.txt
| キー | 値 |
|---|---|
| cmd | `generate`（パターン生成のみ）/ `run`（実行とカバレッジ）/ `types`（呼び出し元から型を読む） |
| caller | 対象を使っているモデルの絶対パス（types のみ） |
| lib | モデル/ライブラリの絶対パス |
| block | 対象ブロックの Simulink パス（名前の `/` は `//`） |
| ts | 周期（秒）。types では 0 でもよい |
| maxtime | Design Verifier の制限時間（秒） |
| cov | `1` ならカバレッジを取る。前の版の実行では `0` |
| in | 番号, 名前, 種別(`in`/`old`/`enable`/`trigger`), 型, 最小, 最大, 初期値, fb |
| out | 番号, 名前, 出力ポート番号, バスの中の信号（`Sub.Name` の形。バスでなければ空） |
| case | No, ステップ数 |
| u | No, 入力番号, 値の並び |

型は `double single int8…uint32 boolean`、または空（未設定）。空は types でだけ使え、generate / run ではエラーになる。最小・最大は空のことがある。
`out` はバスを信号ごとに分けた並び。同じポートの行は Bus Creator の入力順に並べ、MATLAB 側は名前でなく順番で対応を取る。
`in` の番号は 1 からの通し番号。`in`/`old` は Inport の Port 順、`enable`/`trigger` はその後ろ。

## result.txt
| キー | 値 |
|---|---|
| status | `ok` / `error` |
| error | メッセージ |
| case | No, ステップ数（generate のみ） |
| u | No, 入力番号, 値の並び（generate のみ。前回値で fb≠0 のものは出さない） |
| y | No, 出力番号, 値の並び（run のみ） |
| obj | 種類(`Decision`/`Condition`/`MCDC`), ブロックパス, 説明, 達成(1/0), 生成状況 |
| cov | 種類, 達成数, 総数 |
| type | `in`/`out`, 番号, 型（types のみ。複数の使用箇所で型が違うときは空にし、内訳を warn に出す） |
| html | cvhtml レポートの絶対パス |
| warn | 注意（例: 同じフォルダの M ファイルの読み込み失敗） |
| version | `version` の結果 |

`obj` の生成状況は generate のとき `satisfied` / `unsatisfiable` / `undecided` / `error`、run のときは空。
generate の `cov` は Design Verifier の目的の数で数える（実測ではない）。
