<h1 align="center">ALCT</h1>

<p align="center">
  <img src="src/assets/alct.png" alt="ALCT" width="120" />
</p>
<p align="center">
  <a href="README.md">한국어</a> | <a href="README.en.md">English</a> | <a href="README.ja.md">日本語</a> | <b>简体中文</b>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6" alt="platform" />
  <img src="https://img.shields.io/badge/.NET-8-512BD4" alt="dotnet" />
  <img src="https://img.shields.io/badge/license-Apache_2.0-green" alt="license" />
  <a href="https://github.com/shu-rimp/alct/releases"><img src="https://img.shields.io/github/downloads/shu-rimp/alct/total?label=%E6%80%BB%E4%B8%8B%E8%BD%BD%E9%87%8F&color=blue" alt="总下载量" /></a>
</p>

<p align="center">
  🎮 <b>Overwolf 版已发布！</b> <a href="https://www.overwolf.com/app/shu-rimp-alct">可在 Overwolf 商店获取 Apex Legends 专用版 ALCT</a>
</p>

<p align="center">
  ALCT 是一款<b>实时翻译悬浮窗</b>，可将外语文本和语音翻译成你的语言并显示在屏幕上。<br/>
  无需繁琐操作即可快速翻译语音、文本和输入内容，在线游戏等特殊环境中也能使用。
</p>


> 支持<b>韩语、日语、中文（简体）和英语</b>之间的互译，应用界面也提供这四种语言。（游戏术语表仅在翻译成韩语时生效。）


---

## 概述

ALCT 读取屏幕上的文本，识别电脑播放的语音，并以透明悬浮窗显示译文。

**1. 轻量** — 翻译由外部翻译服务 API 完成，文本 OCR 只在按下快捷键的瞬间于电脑本地运行，将负担降到最低。

<details>
<summary>资源占用测量图（展开）</summary>
测试环境：AMD Ryzen 7 9800X3D 8-Core Processor (8C/16T) · RAM 32GB · NVIDIA GeForce RTX 4070 Ti · Windows 11 Pro 25H2
<br/>

在连续播放语音 60 分钟的情况下记录，每 15 秒触发一次文本翻译，每 30 秒触发一次输入翻译。两种情况下 GPU 占用率均约为 0%。

- **使用全部功能（ALCT + 实时字幕）** — 连续语音翻译 + 文本翻译 + 输入翻译：CPU 平均约 2%，内存约 720 MB
- **关闭语音翻译（仅 ALCT）** — 进一步降至 CPU 平均约 0.2%，内存约 320 MB。

<p align="center">
  <img src="src/assets/usage-chart.png" alt="ALCT 60 分钟资源占用图（语音开启/关闭对比）" width="640" />
</p>

> 以上数值是在启用全部功能时测得的，日常使用时会更低。<br/>
> 语音开启图表中段的内存骤降，是实时字幕自行回收内存时的正常现象，说明长时间使用也没有内存泄漏，占用保持在一定范围内。<br/>
> 未测量开启自动识别语言时的占用。<br/>
> *CPU 和内存数值可能因测试电脑的配置而异。
</details><br/>

**2. 易用** — 尽量减少操作和界面元素，不打扰你正在做的事，并提供多种个性化设置。首次启动时的引导可以帮助你自然地学会使用，在设置的 `帮助` 标签页中还可以随时重新观看使用视频和初始设置。

<details>
<summary>界面示例（展开）</summary>

<br/>

提供按使用流程设计的引导，并可在直观的界面中设置翻译语言、翻译引擎、快捷键和悬浮窗等。

<table>
<tr>
<td align="center"><img src="src/assets/settings-1-zh.png" alt="翻译设置" width="330" /></td>
<td align="center"><img src="src/assets/settings-2-zh.png" alt="显示设置" width="330" /></td>
</tr>
</table>

</details><br/>

**3. 准确** — 内置术语表会预先翻译普通翻译引擎无法处理的专有名词（例如游戏角色名），对所有翻译引擎同样生效。术语表会自动保持最新，无需更新应用。选择 Gemini 或 DeepL 引擎时，俚语、罗马字日语（例如 `yorosiku`）等难译内容也能得到高质量的译文。

<details>
<summary>各翻译引擎的译文示例（展开）</summary>

<br/>

默认引擎（MyMemory）与 Gemini 的译文示例。罗马字日语（`ima no yaba sugiru www`）或俚语等越难译的内容，差距越明显。

<p align="center">
  <img src="src/assets/translation-quality-compare.png" alt="翻译引擎质量对比（MyMemory 与 Gemini）" width="560" />
</p>

</details><br/>


## 功能

ALCT 提供三项功能。请在设置的 `翻译` 标签页中选择对方的语言和我的语言。

### 🎙️ 语音翻译

开启 `实时语音翻译` 后，检测到语音时会自动显示你的语言的字幕。ALCT 按自然的对话单位进行翻译，即使是播客那样语速快且连续的语音，也能稳定地提供字幕。

识别语音的方式有两种。可在首次引导中选择，之后也可以随时在设置中更改。

| | 手动选择语言（默认） | 自动识别语言（实验性） |
|---|---|---|
| 识别的语言 | 所选的一种语言 | 自动区分英语、日语、韩语和中文 |
| 语音转文字的位置 | 电脑本地（Windows 实时字幕） | Google Gemini |
| Windows | Windows 11 22H2 或更高版本 | Windows 10 · 11 ※ |
| 语音包 | 需要 | 不需要 |
| API 密钥 | 可不填 | 需要 Gemini API 密钥 |
| 翻译引擎 | 可选择 | Gemini Live（固定） |

※ 尚未在 Windows 10 电脑上实际测试。

> ⚠️ 使用自动识别语言时，在语音翻译开启期间，<b>这台电脑播放的所有声音</b>都会通过你自己的 API 密钥发送给 Google Gemini。详情请参阅[隐私政策（英文）](PRIVACY.md#4-voice-translation)。

<img src="https://github.com/user-attachments/assets/ca5178f4-59cf-4c02-af7e-37e74c02474d" alt="语音翻译演示" width="640" />

### 💬 文本翻译 `默认：Ctrl+T`

按下快捷键后，会识别屏幕上的文本并以悬浮窗显示译文。图片中的文字也可以翻译。

- **短按** — 翻译已保存的（或自动的）区域。
- **长按** — 拖动选择要翻译的区域。（仅一次）

已经是你的语言的内容不会被翻译。

<img src="https://github.com/user-attachments/assets/614161be-6748-4396-8c8e-cfb48583763d" alt="文本翻译演示" width="640" />

### ⌨️ 输入翻译 `默认：Ctrl+G`

复制输入的文本后按下快捷键，ALCT 会将其翻译成对方的语言并放入剪贴板。用 `Ctrl+V` 粘贴即可。

> 只有按下快捷键时才会翻译，不影响平时的复制和粘贴。

<img src="https://github.com/user-attachments/assets/2c5eb9cb-c317-48f3-875a-b537392c3ee8" alt="输入翻译演示" width="640" />

---


## 安装

从[发布页面](https://github.com/shu-rimp/alct/releases/latest)下载最新的 **`ALCT.exe`** 并运行。首次启动时会有功能介绍和设置引导。

> **⚠️ SmartScreen 警告** — ALCT 是个人开发的未签名开源程序，因此 Windows 可能会显示“Windows 已保护你的电脑”的警告。这对未签名的应用来说是正常现象。点击<b>更多信息 → 仍要运行</b>即可启动。


---

## 工作原理

```
语音翻译:   Windows 实时字幕 → 通过 UI Automation 读取 → 翻译 API → 字幕悬浮窗
  (自动识别) 电脑声音 → Gemini 转写 → 逐句判断语言 → Gemini Live 翻译 → 字幕悬浮窗
文本翻译:   快捷键 → 屏幕截图 → 本地 OCR → 翻译 API → 悬浮窗
输入翻译:   剪贴板 (我的语言) → 翻译 API → 剪贴板 (译文) → 由你粘贴
```

- **OCR** 在电脑本地处理，屏幕图像不会发送到外部。
- **语音** 在默认方式下不会离开你的电脑。只有开启自动识别语言时，电脑声音才会发送给 Google Gemini。
- **翻译** 由应用直接发送给翻译服务 API：MyMemory（默认，无需密钥）、DeepL 和 Gemini（使用<b>你自己的 API 密钥</b>）。
- 有关数据处理和隐私的完整说明，请参阅[隐私政策（英文）](PRIVACY.md#english)。

---

## 参与贡献 💫

欢迎报告问题、提出功能建议，以及为术语表和代码做贡献。请参阅[贡献指南（韩文）](CONTRIBUTING.md)。

---

## 技术栈

| 项目 | 内容 | 版本 |
|---|---|---|
| 语言 | C# | 12 |
| 运行时 | .NET (net8.0-windows) | 8 |
| 分发 | self-contained · win-x64 · single-file（内含运行时） | — |
| UI | WPF + WPF-UI | 3.1.1 |
| 屏幕截图 | System.Drawing.Common | 8.0.0 |
| OCR 引擎（默认） | Windows 内置 OCR（截图工具）※ | 由系统提供 |
| OCR 引擎（备用） | RapidOcrNet + ONNX Runtime + SkiaSharp · PP-OCRv5 mobile | 2.0.0 |
| API 密钥加密 | System.Security.Cryptography.ProtectedData (DPAPI) | 8.0.0 |
| 系统信息 | System.Management | 8.0.0 |
| 全局快捷键 | RegisterHotKey (Win32 / P/Invoke) | — |
| 悬浮窗 | WS_EX_TRANSPARENT + WS_EX_LAYERED (Win32) | — |
| 测试 | xUnit / Moq / Microsoft.NET.Test.Sdk | 2.9.3 / 4.20.72 / 18.6.0 |

> ※ <b>内置 OCR（截图工具）</b>在运行时加载用户电脑上已安装的 Windows 内置 OCR（不随应用捆绑或再分发）。如果未安装或初始化失败，会自动切换到备用引擎（RapidOcr）。详情请参阅 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

---

## 许可证

[Apache 2.0](LICENSE) © 2026 shu-rimp

---

## 使用条款与免责声明

ALCT 是非营利的开源个人项目，按<b>“原样”（as is）</b>提供，不附带任何保证。安装并使用即视为同意以下内容。

如果要在在线游戏中使用 ALCT，请先阅读下面有关反作弊的说明。

### 反作弊与游戏服务条款

ALCT 的设计原则是绝不干预游戏客户端，只从外部读取屏幕并显示译文。具体来说，本程序<b>不会</b>：

- 读写游戏进程的内存
- 向游戏进程注入 DLL 或代码
- 挂钩游戏渲染（DirectX 等）
- 注入合成的键盘或鼠标输入 — 所有选择、复制和粘贴都由用户自己的实际按键完成
- 通过底层键盘钩子监视输入
- 进行任何可能带来游戏优势的行为

显示译文的悬浮窗是未注入游戏进程的<b>独立顶层窗口</b>，与 Discord、OBS 等普通工具的悬浮窗工作方式相同。

但是，上述设计<b>不保证</b>不会受到特定游戏的反作弊系统或服务条款的处罚。反作弊的检测策略不公开，因游戏而异，且可能随时变更。此外，无论技术上是否安全，部分游戏可能会<b>在条款中限制使用第三方悬浮窗或屏幕截图软件</b>。对于因使用本程序而导致的账号处罚等任何不利后果，开发者概不负责。是否使用本程序以及是否遵守相关游戏的条款，完全由用户自行判断并承担责任。

### 数据 · 免责 · 商标

- **数据** — 不存储用户数据。翻译（开启自动识别语言时还包括语音识别）由各外部服务处理，开发者不参与该过程。详情请参阅[隐私政策（英文）](PRIVACY.md#english)。
- **免责** — 对于因使用或无法使用本软件而产生的任何损害，开发者概不负责。
- **商标** — ALCT 是非官方的第三方工具，与 Electronic Arts 和 Respawn 没有任何关联、赞助或认可关系。“Apex Legends”等所有商标，以及 README 和引导视频中使用的游戏视频和图片的权利，均归各自的权利人所有。
