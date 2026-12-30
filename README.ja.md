<h1 align="center">ALCT</h1>

<p align="center">
  <img src="src/assets/alct.png" alt="ALCT" width="120" />
</p>
<p align="center">
  <a href="README.md">한국어</a> | <a href="README.en.md">English</a> | <b>日本語</b> | <a href="README.zh.md">简体中文</a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6" alt="platform" />
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt="dotnet" />
  <img src="https://img.shields.io/badge/license-Apache_2.0-green" alt="license" />
  <a href="https://github.com/shu-rimp/alct/releases"><img src="https://img.shields.io/github/downloads/shu-rimp/alct/total?label=%E7%B7%8F%E3%83%80%E3%82%A6%E3%83%B3%E3%83%AD%E3%83%BC%E3%83%89%E6%95%B0&color=blue" alt="総ダウンロード数" /></a>
</p>

<p align="center">
  🎮 <b>Overwolf 版をリリース！</b> <a href="https://www.overwolf.com/app/shu-rimp-alct">Apex Legends 専用の ALCT を Overwolf ストアで入手できます</a>
</p>

<p align="center">
  ALCT は、外国語のテキストと音声を自分の言語に翻訳して画面に重ねて表示する<b>リアルタイム翻訳オーバーレイ</b>です。<br/>
  面倒な操作なしで音声・テキスト・入力をすばやく翻訳でき、オンラインゲームのような特殊な環境でも使えます。
</p>


> **韓国語・日本語・中国語（簡体字）・英語**の間の翻訳に対応し、アプリの画面も 4 言語で表示できます。（ゲーム用語集は韓国語に翻訳するときだけ適用されます。）


---

## 概要

ALCT は画面上のテキストを読み取り、PC で鳴る音声を聞き取って、翻訳を透明なオーバーレイで表示します。

**1. 軽い** — 翻訳は外部の翻訳サービス API で行い、テキストの OCR はホットキーを押した瞬間だけ PC 内で軽く動作するように設計し、負荷を最小限に抑えています。

<details>
<summary>リソース使用量の測定グラフ（開く）</summary>
測定環境: AMD Ryzen 7 9800X3D 8-Core Processor (8C/16T) · RAM 32GB · NVIDIA GeForce RTX 4070 Ti · Windows 11 Pro 25H2
<br/>

60 分間連続で音声を流し、テキスト翻訳を 15 秒ごと、入力翻訳を 30 秒ごとに実行して記録しました。GPU 使用率はどちらの場合も約 0% です。

- **全機能を使用（ALCT + ライブ キャプション）** — 連続した音声の翻訳 + テキスト翻訳 + 入力翻訳: CPU 平均 約 2%、メモリ 約 720 MB
- **音声翻訳オフ（ALCT のみ）** — CPU 平均 約 0.2%、メモリ 約 320 MB まで下がります。

<p align="center">
  <img src="src/assets/usage-chart.png" alt="ALCT の 60 分間のリソース使用量グラフ（音声オン/オフの比較）" width="640" />
</p>

> 上の数値はすべての機能を有効にして測定したもので、通常の使用ではこれより低くなります。<br/>
> 音声オンのグラフの途中でメモリが急に下がるのは、ライブ キャプションが自らメモリを解放するときの正常な動作です。長時間使ってもメモリリークがなく、一定の範囲に収まることを示しています。<br/>
> 言語の自動検出をオンにした状態は測定していません。<br/>
> *CPU・メモリの数値は、測定する PC の仕様によって変わることがあります。
</details><br/>

**2. 簡単** — 作業の邪魔にならないよう操作と UI を最小限にし、便利に使うためのさまざまな設定を用意しています。初回起動時の案内で使い方を自然に覚えられ、設定の `ヘルプ` タブで使い方の動画や初期設定をいつでも見直せます。

<details>
<summary>画面の例（開く）</summary>

<br/>

使う流れに沿った初期設定の案内と、翻訳する言語・エンジン、ホットキー、オーバーレイの編集などの設定を、わかりやすい UI で提供します。

<table>
<tr>
<td align="center"><img src="src/assets/settings-1-ja.png" alt="翻訳の設定" width="330" /></td>
<td align="center"><img src="src/assets/settings-2-ja.png" alt="表示の設定" width="330" /></td>
</tr>
</table>

</details><br/>

**3. 正確** — 一般的な翻訳エンジンでは訳せない特殊な用語（例: ゲームのキャラクター名）を、内蔵の用語集で先に翻訳します。すべての翻訳エンジンに同じように適用され、用語集はアプリを更新しなくても自動で最新の状態になります。Gemini または DeepL を選ぶと、スラングやローマ字の日本語（例: `yorosiku`）のような難しい文も高い品質で翻訳できます。

<details>
<summary>翻訳エンジン別の例（開く）</summary>

<br/>

既定のエンジン（MyMemory）と Gemini の翻訳例です。ローマ字の日本語（`ima no yaba sugiru www`）やスラングのような難しい入力ほど差が大きくなります。

<p align="center">
  <img src="src/assets/translation-quality-compare.png" alt="翻訳エンジン別の品質比較（MyMemory と Gemini）" width="560" />
</p>

</details><br/>


## 機能

3 つの機能があります。相手の言語と自分の言語は、設定の `翻訳` タブで選びます。

### 🎙️ 音声翻訳

`リアルタイム音声翻訳` をオンにすると、声を検出したときに自分の言語の字幕が自動で表示されます。自然な会話のまとまりごとに翻訳し、ポッドキャストのように速く途切れない話し方でも安定して字幕を表示します。

音声の聞き取り方は 2 つあります。初期設定で選び、設定でいつでも変更できます。

| | 言語を自分で選ぶ（既定） | 言語を自動検出（試験的） |
|---|---|---|
| 聞き取る言語 | 選んだ 1 つの言語 | 英語・日本語・韓国語・中国語を自動で判別 |
| 音声を文字にする場所 | PC 内（Windows のライブ キャプション） | Google Gemini |
| Windows | Windows 11 22H2 以降 | Windows 10 · 11 ※ |
| 音声パック | 必要 | 不要 |
| API キー | なくても使用可 | Gemini API キーが必要 |
| 翻訳エンジン | 選択可 | Gemini Live（固定） |

※ Windows 10 の PC での動作はまだ確認できていません。

> ⚠️ 言語の自動検出を使うと、音声翻訳がオンの間、<b>この PC で鳴るすべての音</b>が自分の API キーで Google Gemini に送信されます。詳しくは[プライバシーポリシー（英語）](PRIVACY.md#4-voice-translation)をご覧ください。

<img src="https://github.com/user-attachments/assets/ca5178f4-59cf-4c02-af7e-37e74c02474d" alt="音声翻訳のデモ" width="640" />

### 💬 テキスト翻訳 `既定: Ctrl+T`

ホットキーを押すとテキストを読み取り、翻訳をオーバーレイで表示します。画像の中の文字も翻訳できます。

- **短く押す** — 保存した範囲（または自動の範囲）を翻訳します。
- **長押し** — 翻訳する範囲をドラッグで指定します。（1 回のみ）

すでに自分の言語で書かれた行は翻訳しません。

<img src="https://github.com/user-attachments/assets/614161be-6748-4396-8c8e-cfb48583763d" alt="テキスト翻訳のデモ" width="640" />

### ⌨️ 入力翻訳 `既定: Ctrl+G`

入力したテキストをコピーしてホットキーを押すと、相手の言語に翻訳してクリップボードに入れます。`Ctrl+V` で貼り付けて使います。

> 翻訳はホットキーを押したときだけ動作するので、普段のコピー・貼り付けには影響しません。

<img src="https://github.com/user-attachments/assets/2c5eb9cb-c317-48f3-875a-b537392c3ee8" alt="入力翻訳のデモ" width="640" />

---


## インストール

[リリースページ](https://github.com/shu-rimp/alct/releases/latest)から最新の **`ALCT.exe`** をダウンロードして実行します。初回起動時に、機能の紹介と設定の案内が表示されます。

> **⚠️ SmartScreen の警告** — ALCT は個人が開発した署名のないオープンソースの実行ファイルなので、「Windows によって PC が保護されました」という警告が出ることがあります。署名のないアプリでは正常な動作です。<b>詳細情報 → 実行</b> を押すと起動します。


---

## 仕組み

```
音声翻訳:     Windows ライブ キャプション → UI Automation で読み取り → 翻訳 API → 字幕オーバーレイ
  (自動検出)  PC の音 → Gemini で文字起こし → 文ごとに言語を推定 → Gemini Live で翻訳 → 字幕オーバーレイ
テキスト翻訳: ホットキー → 画面キャプチャ → PC 内の OCR → 翻訳 API → オーバーレイ
入力翻訳:     クリップボード (自分の言語) → 翻訳 API → クリップボード (翻訳文) → 自分で貼り付け
```

- **OCR** は PC 内で処理するため、画面の画像が外部に送信されることはありません。
- **音声** は、既定の方法では PC の外に出ません。言語の自動検出をオンにしたときだけ、PC の音が Google Gemini に送信されます。
- **翻訳** は、アプリから翻訳サービスの API に直接送信します: MyMemory（既定、キー不要）、DeepL・Gemini（**自分の API キー**を使用）。
- データの扱いとプライバシーについて詳しくは、[プライバシーポリシー（英語）](PRIVACY.md#english)をご覧ください。

---

## 貢献のお願い 💫

不具合の報告、機能の提案、用語集やコードへの貢献を歓迎します。[貢献ガイド（韓国語）](CONTRIBUTING.md)をご覧ください。

---

## 技術スタック

| 項目 | 内容 | バージョン |
|---|---|---|
| 言語 | C# | 12 |
| ランタイム | .NET (net8.0-windows) | 8 |
| 配布 | self-contained · win-x64 · single-file（ランタイム同梱） | — |
| UI | WPF + WPF-UI | 3.1.1 |
| 画面キャプチャ | System.Drawing.Common | 8.0.0 |
| OCR エンジン（既定） | Windows 内蔵 OCR（Snipping Tool）※ | OS が提供 |
| OCR エンジン（代替） | RapidOcrNet + ONNX Runtime + SkiaSharp · PP-OCRv5 mobile | 2.0.0 |
| API キーの暗号化 | System.Security.Cryptography.ProtectedData (DPAPI) | 8.0.0 |
| システム情報 | System.Management | 8.0.0 |
| グローバルホットキー | RegisterHotKey (Win32 / P/Invoke) | — |
| オーバーレイ | WS_EX_TRANSPARENT + WS_EX_LAYERED (Win32) | — |
| テスト | xUnit / Moq / Microsoft.NET.Test.Sdk | 2.9.3 / 4.20.72 / 18.6.0 |

> ※ <b>内蔵 OCR（Snipping Tool）</b>は、PC にインストールされている Windows 内蔵の OCR を実行時に読み込みます（アプリへの同梱・再配布はしていません）。インストールされていない場合や初期化に失敗した場合は、代替エンジン（RapidOcr）に自動で切り替わります。詳しくは [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) をご覧ください。

---

## ライセンス

[Apache 2.0](LICENSE) © 2026 shu-rimp

---

## 利用規約と免責事項

ALCT は非営利のオープンソース個人プロジェクトであり、いかなる保証もなく<b>「現状のまま（as is）」</b>提供されます。インストールして使用した場合、以下に同意したものとみなします。

オンラインゲームで使用する場合は、以下のアンチチートに関する項目をご確認ください。

### アンチチートとゲームの利用規約

ALCT はゲームクライアントに一切干渉せず、外部から画面を読み取って翻訳を表示するだけの設計です。具体的には、次のことを<b>行いません</b>。

- ゲームプロセスのメモリの読み書き
- ゲームプロセスへの DLL・コードのインジェクション
- ゲームの描画（DirectX など）へのフック
- キーボード・マウス入力の合成（仮想入力） — 選択・コピー・貼り付けはすべて、ユーザー自身の実際のキー操作で行います
- 低レベルのキーボードフックによる入力の監視
- ゲームプレイで有利になる行為

翻訳を表示するオーバーレイは、ゲームプロセスに注入されない<b>独立した最前面のウィンドウ</b>で、Discord や OBS などのユーティリティのオーバーレイと同じ方式で動作します。

ただし、この設計は、特定のゲームのアンチチートシステムや利用規約によって制裁を受けないことを<b>保証するものではありません</b>。アンチチートの検出方針は非公開で、ゲームごとに異なり、随時変更されることがあります。また、技術的な安全性に関係なく、<b>サードパーティ製のオーバーレイや画面キャプチャソフトの使用自体を規約で制限</b>しているゲームもあります。本プログラムの使用によるアカウントの制裁などのいかなる不利益についても、開発者は責任を負いません。使用するかどうか、およびゲームの利用規約の順守は、すべてユーザー自身の判断と責任によります。

### データ・免責・商標

- **データ** — ユーザーのデータは保存しません。翻訳（言語の自動検出をオンにした場合は音声認識を含む）は各外部サービスが処理し、開発者はその経路に関与しません。詳しくは[プライバシーポリシー（英語）](PRIVACY.md#english)をご覧ください。
- **免責** — 本ソフトウェアの使用、または使用できないことによって生じたいかなる損害についても、開発者は責任を負いません。
- **商標** — ALCT は非公式のサードパーティ製ツールであり、Electronic Arts および Respawn との提携・後援・承認の関係はありません。「Apex Legends」をはじめとするすべての商標、および README と案内動画で使用しているゲームの映像・画像の権利は、それぞれの権利者に帰属します。
