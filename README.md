# 声筆（KoeFude）

キーを押しながら話すと、整った日本語がカーソル位置に入る Windows アプリ。音声認識も清書AIもこのPCの中だけで動く。

## 使い方
1. `app\KoeFude.exe` を起動する（画面右下にアイコンが出る）
2. 文字を入れたい場所をクリックする
3. **右Ctrl を押したまま話し、離す**（Esc で取り消し）

キー・仕上げ方・単語帳・マイクは設定画面で変えられる。設定は `%APPDATA%\KoeFude\settings.json` に保存される。

## 開発
- 設計と実測値: [docs/DESIGN.md](docs/DESIGN.md)
- ビルド: `dotnet publish src/KoeFude.App -c Release -o app`
- テスト: `dotnet test tests/KoeFude.Tests`
- 通し試験: `app\KoeFude.exe --self-test 結果.txt [--cpu] 音声.wav...`
- 画面とキー監視の試験: `app\KoeFude.exe --ui-test 出力フォルダ`

`models/`（音声認識・LLM）と `tools/`（llama.cpp）は `app` と同じ階層に置く。

## 使っているもの
Haas-ja v1.5（Apache-2.0）、Qwen3.5-2B（Apache-2.0）、llama.cpp / ONNX Runtime / NAudio（MIT）
