# Wisland Native

把 [AsamiAkito/wisland](https://github.com/AsamiAkito/wisland) 的液态灵动岛外观与核心交互，移植到
**C# / .NET 10 / WinForms + SkiaSharp** 的实现。目标不是套一层 WebView，而是走和
[NotchPeninsula](https://github.com/GEORGEWWWU/NotchPeninsula) 相近的原生路线：
Win32 透明分层窗口 + Skia 逐帧绘制。

> 当前是**可运行的原生移植**，不是 1:1 功能完全体。翻译与实时字幕已经接入，
> 单词本/Anki、邮件、Clash、拖拽吸附等仍在下方“尚未迁移”中。

## 预览

![主页](preview/home-on-desktop.png)

![收起态歌词](preview/compact-on-desktop.png)

![消息通知](preview/messages-on-desktop.png)

## 为什么改成 C#

- 去掉 Python + PySide6 + Qt 插件体系，常驻进程不再需要解释器和 Qt 运行时。
- 自绘窗口只创建一个小型 Win32 layered window，透明区域点击穿透。
- 默认使用静态渐变玻璃，不抓屏；需要真实桌面毛玻璃时把 `live_backdrop` 改成 `true`，才启用 1/4 分辨率、低频采样。
- 帧率分层：动画按显示器刷新率取整数分频（常见约 55–72 FPS），悬停/媒体约其一半，展开静止约 9–12 FPS，收起空闲约 4–5 FPS。
- 本机实测空载 CPU 约 **0.1~0.2%**、展开静止约 **0.3~0.4%**，工作集约 **90~105 MB**；原 Python 版通常更高，具体随 Qt/模型/插件变化。

## 性能模式

默认 `island.live_backdrop = false`：不抓取桌面，只画静态渐变玻璃。这样透明分层窗口不用持续做屏幕捕获、WPF/DWM 合成也不会被拖慢。需要真实桌面毛玻璃时再改成 `true`，它会以低分辨率、低频采样，CPU 和画面延迟都会明显增加。

动画使用高精度等待定时器按“下一帧截止时间”调度，并由显示器刷新率决定整数分频，避免 `16 ms` 粗粒度等待把 60 FPS 拖成不稳定的 30~45 FPS；165 Hz 等非 60 整数倍刷新率也会落在完整刷新周期上。

如果仍然觉得卡，优先确认没有把 `live_backdrop` 改成 `true`；其次可以把 `auto_cycle_s` 调大或设为 `0`，减少收起态自动轮换。

## 已实现

- 贴顶边液态胶囊：两侧表面张力肩线、底部大圆角、柔和阴影、玻璃描边。
- 收起态三种内容：时间天气 / 小形象 / 正在播放；滚轮切换，空闲自动轮换。
- 悬停展开、离开收起、双击“长关”、`Ctrl+Alt+I` 展开/收起。
- 展开面板：主页、消息、股票、天气、控制、剪贴板、翻译、字幕八个页签 + 右上角菜单。
- 主页：媒体封面/标题/进度/上一首/播放暂停/下一首、发光小形象、保持展开/可穿透/静音/实时字幕入口、应用启动器。
- 鼠标穿透：开启后点击会穿透灵动岛；可按 `Ctrl+Alt+P`、托盘菜单“鼠标可穿透”、设置页复选框关闭，重启程序也会自动退出穿透模式。
- 媒体：Windows SMTC（系统媒体传输控制），支持浏览器、QQ 音乐、Spotify、B 站等接入 SMTC 的播放器；检测改为事件驱动，优先当前正在播放的会话，并处理浏览器标题和 B 站关闭视频后的残留会话。
- 播放控件：使用 [Lucide](https://lucide.dev) 的上一首 / 播放 / 暂停 / 下一首矢量图标，统一按钮尺寸、悬停态和禁用态；无时长媒体显示 `--:--`。
- 顶部导航：使用 Lucide 矢量图标，选中态为带柔和阴影的透明滑块；点击、滚轮或快捷键切页时，滑块以弹簧缓动滑向目标页签，图标与文字同步淡入淡出。
- 歌词：网易云公开接口按规范化歌名/歌手/时长精确匹配 LRC 与翻译，未收录时回退 LRCLIB；网络失败按 15 秒、30 秒冷却重试，最多 3 次，避免临时断网被永久记为无歌词。
- 消息：只读 Windows 通知数据库，按 QQ / 微信 / 邮件分组；数据库不可用时监听任务栏窗口闪烁兜底。收起态未读小圆点、消息页计数与最近消息列表，点击唤起对应应用。

通知数据库路径是 `%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db`。如果它不存在，先确认 Windows 通知已开启并实际收到过通知；任务栏闪烁兜底只要求在对应应用窗口闪动时保持程序运行。
- 天气：Open-Meteo（免 Key），当前天气、未来 24 小时、5 天预报；设置页提供城市实时搜索与模糊候选，选中后自动填入经纬度（国外城市建议输入英文名）。支持“香港特别行政区”等行政区名称自动简化匹配，配置修改后立即刷新，失败后 15 秒重试。
- 股票：腾讯财经公开行情，自选列表来自配置。
- 控制：系统音量、静音、音频峰值律动、亮度（支持的显示器）、WLAN/蓝牙设置入口；音量与亮度滑条支持按住拖动。
- 剪贴板：最近 10 条文本，点击回填到剪贴板。
- 翻译：默认使用 B 站开源的 Index-Translate 免费公共 API，自动识别源语言；翻译页提供目标语言下拉框，支持简体中文、English、日本語、Korean、Français、Deutsch、Español、Русский，切换后会自动保存配置。刘海展开到翻译页后直接在卡片内输入，`Ctrl+Enter` 翻译，不需要再打开独立翻译窗口。输入浮层内的鼠标悬停和焦点会阻止刘海误收起。支持粘贴剪贴板、复制译文和 AI TTS 朗读；复制/朗读会在页面内显示状态提示并伴随按钮脉冲反馈。
- 实时字幕：WASAPI 系统回环或麦克风采集，能量 VAD 自动断句，通过可配置的 STT / ASR 服务识别，按句翻译成中文；展开页保留历史，收起态可显示两行字幕。
- 设置面板：新增“翻译字幕”页，可配置 Index-Translate、备用翻译服务、通用 AI 服务（STT / TTS / 文本回退）、服务商名称、接口协议、模型、音色、识别语言、音频源、断句参数和字幕停留时间；Key 使用密码框显示。
- 主题：自动 / 浅色 / 深色 / 胭脂撞色 / 晴空渐变。
- 托盘菜单：显示隐藏、主题、编辑配置、重新加载、退出。
- 配置编辑：内置 JSON 编辑器，保存前校验格式，保存后自动重新加载；不依赖 Windows Notepad。

## 尚未迁移

这些模块在 Python 版里各自依赖较大运行时或系统权限，第一版没有强行塞进来：

- 网易云本地播放日志（目前优先依赖 SMTC）
- 单词本、点词查词、Anki 同步
- IMAP 邮件未读、Clash Verge 控制、股票搜索添加、天气城市管理 UI
- 拖拽拉丝/断开/吸附到任意边、多显示器选择、全屏自动隐藏
- Python 插件体系（wisland 原项目本身不是插件宿主）

AI 服务使用可配置的 OpenAI 兼容接口：文本翻译走 `/chat/completions`；STT 可选 Chat Audio（`chat/completions` + `input_audio`）或 OpenAI `/audio/transcriptions`；TTS 可选 Chat Audio 或 OpenAI `/audio/speech`。
不同模型支持的语言、音色和协议取决于服务商，请按对应文档配置。默认示例使用 MiMo，也可以替换为其他兼容模型或本地服务。
旧版 `mimo` 与 `translate.fallback_to_mimo` 会在首次加载时自动迁移到 `ai` 与 `translate.fallback_to_ai`。

## 构建

需要 **.NET 10 SDK**：

```powershell
dotnet build .\WislandSharp.csproj -c Release
```

发布单文件（框架依赖，目标机需 .NET 10 Desktop Runtime）：

```powershell
dotnet publish .\WislandSharp.csproj `
  -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

运行：

```text
bin\Release\net10.0-windows10.0.19041.0\Wisland.exe
```

首次运行会在 exe 同目录生成 `config.json`。

## 配置

核心配置与 Python 版保持相近的字段名：

```json
{
  "island": {
    "theme": "auto",
    "expand_mode": "hover",
    "compact_view": "clock",
    "auto_cycle_s": 30,
    "show_idle_pet": true,
    "wheel_switch": true,
    "exclude_from_capture": false,
    "live_backdrop": false
  },
  "media": { "lyrics": true, "auto_show": true },
  "weather": { "city": "上海", "interval_min": 15 },
  "stocks": { "watchlist": ["sh000001", "sz399001", "hk00700", "usAAPL"] },
  "clipboard": { "max": 10 },
  "notify": {
    "enabled": true,
    "show_preview": true,
    "open": { "qq": "", "wechat": "", "mail": "" }
  },
  "translate": {
    "enabled": true,
    "provider": "",
    "api_key": "",
    "base_url": "https://api.deepseek.com",
    "model": "deepseek-chat",
    "fallback_to_ai": true
  },
  "index_translate": {
    "enabled": true,
    "base_url": "https://index-translate.bilibili.com/v1",
    "model": "Index-Translate-35B-A3B",
    "target_language": "zh",
    "max_tokens": 1024
  },
  "ai": {
    "provider": "",
    "api_key": "",
    "base_url": "https://api.xiaomimimo.com/v1",
    "asr_model": "mimo-v2.5-asr",
    "asr_protocol": "chat_audio",
    "tts_model": "mimo-v2.5-tts",
    "tts_protocol": "chat_audio",
    "chat_model": "mimo-v2.6-flash",
    "voice": "冰糖",
    "asr_language": "auto"
  },
  "live": {
    "enabled": true,
    "translate": true,
    "show_in_compact": true,
    "hold_seconds": 7,
    "silence_ms": 650,
    "min_speech_ms": 250,
    "max_segment_seconds": 12,
    "source": "loopback",
    "history_max": 80
  },
  "launcher": [
    { "name": "文件资源管理器", "path": "C:/Windows/explorer.exe" }
  ]
}
```

- `expand_mode`: `hover` 悬停展开 / `always` 常驻展开 / `never` 保持收起。
- `passthrough`: 鼠标可穿透；程序启动时会自动重置为 `false`，避免重启后仍无法点击灵动岛。
- `compact_view`: `clock` / `pet` / `music`。
- `show_idle_pet`: 是否让“小形象表情”参与闲时自动轮换；关闭后闲时只保留时间天气，手动滚轮仍可切换。
- `wheel_switch`: 是否允许鼠标滚轮切换收起态视图或展开面板页签；关闭可避免误触。
- `exclude_from_capture`: `true` 时灵动岛不会出现在截图/录屏里；`false` 时抓背景会短暂排除自身。
- `live_backdrop`: 默认 `false`，使用轻量静态渐变玻璃，优先流畅；改成 `true` 才实时抓取桌面做真实毛玻璃。
- `notify.toast_apps`: 通知 Handler 的 PrimaryId 前缀到 QQ/微信/邮件的映射，默认已覆盖常见前缀。
- `notify.open`: 点击消息时优先启动的应用路径；留空则尝试唤起正在运行的 QQ/Weixin/Thunderbird 窗口。
- `notify.flash_processes`: 任务栏闪烁进程到 QQ/微信/邮件的映射；通知数据库不可用时用它兜底。
- `index_translate.enabled`: 是否使用 B 站 Index-Translate 免费公共接口。
- `index_translate.base_url` / `model`: 默认 `https://index-translate.bilibili.com/v1` 和 `Index-Translate-35B-A3B`。
- `index_translate.target_language`: 普通翻译的目标语言，默认 `zh`；支持 `zh` / `en` / `ja` / `ko` / `fr` / `de` / `es` / `ru`。翻译页下拉框和设置页共用这一项。
- `translate.api_key`: 备用 DeepSeek API Key；只有 Index-Translate 请求失败且这里填写了 Key 时才会使用。
- `translate.provider`: 备用翻译服务的显示名称，可填写任意名称；留空显示“备用翻译”，用于界面和错误提示。
- `translate.fallback_to_ai`: Index-Translate 或备用翻译失败后，是否允许用 `ai.chat_model` 做文本回退。
- `ai.provider`: 通用 AI 服务显示名称，可填写任意名称；留空显示“AI 服务”，不再限定为 MiMo。
- `ai.api_key`: STT、TTS 与 AI 文本回退共用的 API Key。
- `ai.base_url`: 兼容服务的 Base URL，按服务商文档填写。
- `ai.asr_protocol`: STT 协议，`chat_audio` 使用 Chat Completions 的 `input_audio`；`transcriptions` 使用 `/audio/transcriptions`。
- `ai.tts_protocol`: TTS 协议，`chat_audio` 从 Chat Completions 返回音频；`speech` 使用 `/audio/speech`。
- `ai.asr_language`: 识别语言代码，例如 `auto` / `zh` / `en` / `ja` / `ko`；具体支持范围取决于模型。
- `ai.voice`: TTS 音色名称，取决于服务商与模型。
- `live.source`: `loopback` 采集系统声音，`mic` 采集麦克风。
- `live.translate`: 识别后是否自动翻译成简体中文。
- `live.show_in_compact`: 是否在收起态显示两行字幕。
- `live.hold_seconds`: 最后一句字幕在收起态停留的秒数。
- `live.silence_ms` / `min_speech_ms` / `max_segment_seconds`: VAD 断句参数；噪声大时调高静音阈值。
- **不要把带 API Key 的 `config.json` 提交到仓库或上传到 Release。**
- 修改后可从托盘菜单“重新加载配置”，或重启程序。
- 如果系统自带 Notepad 提示 `Microsoft.UI.Windowing.Core.dll` 缺失，这是系统记事本 / WinUI 运行库的问题；Wisland 的“编辑配置”已经不再调用 Notepad，可直接使用内置编辑器。

## 快捷键

- `Ctrl+Alt+I`：展开 / 收起
- `Ctrl+Alt+M`：打开消息页
- `Ctrl+Alt+O`：打开内置配置编辑器
- `Ctrl+Alt+V`：打开剪贴板页
- `Ctrl+Alt+J`：翻译当前剪贴板文本
- `Ctrl+Alt+P`：切换鼠标可穿透
- `Ctrl+Alt+S`：保存当前 Skia 帧到 exe 同目录 `snapshot.png`（调试用）

## 结构

```text
WislandSharp/
├─ Program.cs                    应用上下文 / 托盘
├─ Native/
│  ├─ Win32.cs                   layered window / DIB / hotkey P/Invoke
│  └─ IslandWindow.cs            UpdateLayeredWindow 渲染循环与鼠标消息
├─ Core/
│  ├─ Config.cs                  config.json
│  ├─ Models.cs                  媒体/天气/股票/剪贴板模型
│  ├─ Shapes.cs                  液态胶囊路径
│  ├─ Theme.cs                   五套主题
│  └─ Backdrop.cs                低分辨率桌面抓取 + 模糊缓存
├─ Services/
│  ├─ MediaService.cs            Windows SMTC 事件 / 会话选择 / B 站残留判定
│  ├─ MediaSessionValidity.cs    B 站残留会话与窗口标题校验
│  ├─ LyricsService.cs           网易云 LRC
│  ├─ WeatherService.cs          Open-Meteo
│  ├─ StockService.cs            腾讯财经
│  ├─ SystemService.cs           音量/静音/峰值/亮度
│  ├─ ClipboardService.cs        最近文本
│  ├─ AiApiClient.cs             通用 AI STT / TTS / Chat
│  ├─ TranslationService.cs      文本翻译与 TTS
│  └─ LiveSubtitleService.cs     回环采集 / VAD / 实时字幕
└─ UI/
   ├─ IslandRenderer*.cs         收起态 / 展开面板 / 页面绘制与命中
   ├─ PetFace.cs                 发光双眼小形象
   ├─ TranslationInputOverlay.cs 无边框内联翻译输入框
   └─ TextUtil.cs                字体与文本测量
```

## 说明

原项目 wisland 使用 MIT License。这个移植版保留相同的开源精神与署名要求；
原项目的视觉设计、交互思路与文案版权归原作者所有。

顶部导航与媒体控制图标来自 Lucide，ISC License；完整声明见 `THIRD-PARTY-NOTICES.md`。

翻译接口使用 B 站开源的 [Index-Translate](https://github.com/bilibili/Index-Translate) 公共 API（Apache-2.0）。
