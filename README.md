<div align="center">

# QuickLook · ACDSee 风格快速看图版

**把「按空格看一眼」改造成「像 ACDSee 一样连续翻图」的 Windows 预览工具**

*An unofficial fork of [QL-Win/QuickLook](https://github.com/QL-Win/QuickLook) 4.6.0 that turns "press space to peek" into ACDSee-style fast image browsing.*

<img src="docs/assets/hero.jpg" alt="QuickLook ACDSee 风格快速看图 · 主视觉" width="100%">

<sub>🎨 示意图（AI 生成），非实际截图 · Illustration (AI generated), not a screenshot</sub>

<img src="docs/assets/demo.gif" alt="QuickLook 实际运行录屏演示" width="100%">

<sub>🎬 实际运行录屏（13 秒，原始 2560×1440）：胶片条翻页 → <code>Z</code> 放大镜 → 抓手拖动 → 双击回适配 · Actual screen recording (13s, native 2560×1440) — filmstrip paging, magnifier, hand pan, double-click to refit. <a href="../../releases/download/4.6.0-acdsee.1/QuickLook-demo-2560x1440.mp4">完整 26 秒原片 / full 26s clip</a></sub>

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE-GPL.txt)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011-0078D6.svg)](#安装--install)
[![Base](https://img.shields.io/badge/Based%20on-QuickLook%204.6.0-8A2BE2.svg)](https://github.com/QL-Win/QuickLook)
[![Release](https://img.shields.io/badge/Release-4.6.0--acdsee.1-success.svg)](../../releases)

</div>

---

## 目录 / Table of contents

| 中文 | English |
| --- | --- |
| [为什么做这个分支](#为什么做这个分支--why-this-fork) | [Why this fork](#为什么做这个分支--why-this-fork) |
| [核心升级：浏览体验](#核心升级浏览体验--core-upgrade-browsing-experience) | [Core upgrade](#核心升级浏览体验--core-upgrade-browsing-experience) |
| [与官方版的差异](#与官方版的差异--differences-from-upstream) | [Differences from upstream](#与官方版的差异--differences-from-upstream) |
| [快捷键](#快捷键--keyboard-shortcuts) | [Keyboard shortcuts](#快捷键--keyboard-shortcuts) |
| [安装](#安装--install) | [Install](#安装--install) |
| [构建](#构建--build) | [Build](#构建--build) |
| [许可与声明](#许可与声明--license--disclaimer) | [License & disclaimer](#许可与声明--license--disclaimer) |

---

## 为什么做这个分支 / Why this fork

**中文** — QuickLook 的定位是「在资源管理器里按空格快速看一眼」，这很优雅，但真正用来**连续看图**时就会卡住：看不到同级目录里还有哪些图、放大到 300% 就到顶、图超出窗口后只能靠滚动条挪、旋转了还不能保存、上一张下一张总要等解码。这个分支把一套**看图软件该有的浏览能力**补进来：胶片条、抓手、放大镜、即存旋转、预解码翻页，同时**保留** QuickLook 的原有形态——仍然是按空格弹出、仍然是零后台常驻、仍然是一个轻量预览器。

**English** — QuickLook is built for "tap space, take a quick look in Explorer", which is elegant but breaks down once you actually **browse a folder of images**: you can't see what else is in the directory, zoom stops at 300%, oversized images can only be pushed around with scrollbars, rotation can't be saved, and every next/previous waits for decoding. This fork adds the **browsing capabilities an image viewer is expected to have** — filmstrip, hand tool, magnifier, save-on-rotate, pre-decoded paging — while **keeping** what QuickLook is: a space-triggered, always-lightweight previewer with no background process.

---

## 核心升级：浏览体验 / Core upgrade: browsing experience

### ① 缩略图胶片条 · Thumbnail filmstrip

**中文** — 标题栏一个按钮展开/收起整条胶片，直接看到同目录全部图片（带文件名、当前项高亮）。列表做了**虚拟化**，几千张图的目录也不会一次性建控件；底部是**自绘横向滚动条**，滑块按「可见/总数」的比例计算，拖到哪就看到哪，直接跳到最后一张。胶片条采用**占位布局**而不是浮层——打开时正片自动缩放到「窗口高度 − 胶片高度」，关掉后严格回到原来的适配尺寸，不会遮挡画面。

**English** — One title-bar button toggles a filmstrip of every image in the folder (file names included, current item highlighted). The list is **virtualized**, so a folder with thousands of images doesn't create thousands of controls; the horizontal scrollbar below it is **custom-drawn**, with the thumb sized by "visible ÷ total" so you can drag straight to the last image. The strip uses a **reserved layout** instead of an overlay: when it opens, the image refits to "window height − strip height", and when it closes the original fit size is restored exactly — the strip never covers the picture.

<img src="docs/assets/screenshot-filmstrip.jpg" alt="缩略图胶片条实际截图" width="100%">

<sub>📷 实际截图：竖构图图片按高度适配，底部为胶片条与自绘滚动条 · Real screenshot: a portrait image fitted to height, filmstrip and custom scrollbar below</sub>


### ② 放大镜与抓手 · Magnifier and hand tool

**中文** — 按 `Z` 进入放大镜模式，鼠标变成放大镜，点画面任意位置即以**该点为中心**按 1:1 像素放大；图片一旦超出窗口，光标自动变成**张开的手掌**，按住左键即可拖动平移（不再需要滚动条，界面里也没有任何横竖滚动条）。再点一次或按 `Esc` 回到适配窗口。小图在适配状态下被放大镜点击，同样按原始尺寸 1:1 显示。

**English** — Press `Z` for the magnifier: the cursor becomes a magnifier, and clicking anywhere zooms to **100% pixel scale centred on that point**. As soon as the image is larger than the viewport the cursor turns into an **open-hand** icon — drag with the left button to pan, no scrollbars involved (there are none in the UI at all). Click again or press `Esc` to return to fit-window. Small images behave the same way: clicking them with the magnifier shows them at their true 1:1 size.

### ③ 双击语义统一 · Consistent double-click

**中文** — 双击永远在 **「实际大小」↔「适配窗口」** 之间切换，不再区分图大图小：不在 100% 时双击 → 以点击点为中心显示原始像素；正好在 100% 时双击 → 回到适配窗口。鼠标中键则在 **全屏 ↔ 默认窗口** 之间切换。

**English** — Double-click always toggles between **actual size** and **fit window**, regardless of image size: if not at 100% it zooms to true pixels centred on the clicked point; if already at 100% it returns to fit. Middle mouse button toggles **full screen ↔ normal window**.

### ④ 旋转即存 · Save-on-rotate

**中文** — 标题栏新增左旋/右旋按钮。图片旋转后**直接写回原文件**（用 `File.Replace` 原子替换，保留原文件名与修改时间语义），不需要"另存为"再覆盖。视频只做**临时预览旋转**，不动源文件。

**English** — New rotate-left / rotate-right buttons in the title bar. Images are **written back to the original file** after rotation (atomic `File.Replace`, file name preserved) — no "save as, then overwrite" dance. Videos are rotated **for preview only**; the source file is never touched.

### ⑤ 预解码翻页 · Pre-decoded paging

**中文** — 打开一张图后，后台会在 180ms 空闲时**预解码相邻图片**（下一张、下下张、上一张），命中缓存后再按方向键就是**瞬间切换**，不用等解码。缓存以「修改时间 + 文件长度」做校验，跨窗口共享，并有像素数与内存上限（3 张 / 320MB）防止大图把内存吃满；GIF/WebP/APNG 和非本地文件会跳过预解码。

**English** — After an image opens, neighbours (next, next+2, previous) are **pre-decoded in the background** after a 180ms idle delay, so paging with the arrow keys is **instant** once the cache is warm. Entries are validated by "last write time + file length", shared across windows, and bounded (3 images / 320MB) so huge photos can't eat all RAM; GIF/WebP/APNG and non-local files skip prefetching.

### ⑥ 解除缩放上限 · No more 300% ceiling

**中文** — 原生 Ctrl+滚轮放大到 300% 就停。现在上限提升到 **3200%**，并且可以在设置里用 `MaxZoomFactor` 调整（1 = 100%）。滚轮缩放做了**每帧合并**：连续滚动时一帧只应用一次缩放，不再因为每条滚轮消息都触发布局而掉帧。

**English** — Upstream stops at 300%; this fork goes to **3200%** and exposes `MaxZoomFactor` for tuning (1 = 100%). Wheel zoom is **coalesced per frame** — a burst of wheel events applies once per rendered frame instead of re-laying out on every message.

### ⑦ 属性面板中文化 · Localized property panel

**中文** — 「文件属性」浮层全部改为中文标签（图像宽度、像素格式、压缩方式、曝光时间、光圈、ISO、测光模式……），并新增**拍摄时间**（读 EXIF，缺失时回退到 WIC 元数据）和**修改时间**。

**English** — The properties overlay now uses Chinese labels throughout (width, pixel format, compression, exposure time, aperture, ISO, metering mode, …) and adds **capture time** (EXIF, falling back to WIC metadata) and **last modified time**.

### ⑧ 设置面板与托盘 · Settings and tray

**中文** — 标题栏齿轮打开设置面板，集中放置开关：开机启动、打开图片时显示胶片条、窗口置顶、任务栏显示、失去焦点关闭、标题栏刷新按钮、视频循环、视频硬件加速。面板底部直接显示当前 GPU 加速档位（`RenderCapability.Tier`）。窗口在「不在任务栏显示」时会**最小化到托盘**，托盘气泡与右键「显示预览窗口」都能把它叫回来；最大化/全屏时，复制、另存、属性等浮层按钮**默认隐藏**，鼠标移入区域才淡入。

**English** — A gear icon in the title bar opens a settings panel that collects the switches: run at startup, show filmstrip when opening images, always on top, show in taskbar, close on focus lost, title-bar refresh button, loop video, video hardware acceleration. The panel also reports the current GPU tier (`RenderCapability.Tier`). When the window is hidden from the taskbar it **minimizes to the tray**, recoverable from the tray balloon or the "Show preview window" context menu. In maximized / full-screen mode the copy, save-as and properties buttons stay **hidden until the mouse enters that region**.

---

<div align="center">

<img src="docs/assets/features.jpg" alt="新增浏览能力一览" width="100%">

<sub>🎨 示意图（AI 生成）：胶片条 · 放大镜 · 抓手平移 · 旋转即存 · 加速翻页 · Illustration (AI generated)</sub>

</div>

---

## 与官方版的差异 / Differences from upstream

| 能力 Capability | 官方 4.6.0 / Upstream | 本分支 / This fork |
| --- | --- | --- |
| 同目录缩略图浏览 / In-folder thumbnails | ✗ 无 / none | ✅ 胶片条 + 自绘滚动条 / filmstrip + custom scrollbar |
| 放大后平移 / Pan after zoom | 滚动条 / scrollbars | ✅ 张开手掌抓手 / open-hand drag |
| 缩放上限 / Zoom ceiling | 300% | ✅ 3200%（可配置 / configurable） |
| 双击行为 / Double-click | 无 / none | ✅ 实际大小 ↔ 适配窗口 / actual ↔ fit |
| 旋转 / Rotate | ✗ | ✅ 图片即存、视频临时 / images saved, videos preview-only |
| 翻页延迟 / Paging latency | 每次重新解码 / decode every time | ✅ 预解码相邻图 / neighbour prefetch |
| 属性面板 / Properties | 英文 / English | ✅ 中文 + 拍摄/修改时间 / Chinese + capture/modified time |
| 设置入口 / Settings | 配置文件 / config file | ✅ 图形化设置面板 / GUI panel |
| 最小化 / Minimize | 无任务栏时无法找回 / lost | ✅ 托盘 + 一键恢复 / tray + restore |
| 视频解码 / Video decode | 软解默认 / software | ✅ LAV 硬件解码默认开 / HW decode by default |

---

## 快捷键 / Keyboard shortcuts

| 按键 Key | 中文 | English |
| --- | --- | --- |
| `Space` | 打开 / 关闭预览窗口 | Open / close the preview window |
| `Z` | 切换放大镜工具 | Toggle magnifier tool |
| `Esc` | 退出放大镜 / 关闭窗口 | Leave magnifier / close window |
| 鼠标左键 / Left drag | 抓手模式下拖动画面 | Pan the image in hand mode |
| 鼠标中键 / Middle click | 全屏 ↔ 默认窗口 | Full screen ↔ normal window |
| 双击 / Double click | 实际大小 ↔ 适配窗口 | Actual size ↔ fit window |
| `Ctrl` + 滚轮 / Wheel | 缩放（最高 3200%） | Zoom (up to 3200%) |
| `←` `→` | 上一张 / 下一张 | Previous / next image |
| `Ctrl` + `C` | 复制图片到剪贴板 | Copy image to clipboard |

---

## 安装 / Install

**中文** — 到 [Releases](../../releases) 下载：

- `QuickLook-*.exe` — 安装版，按向导安装（需要管理员权限），含开始菜单/桌面快捷方式与卸载器
- `QuickLook-*.zip` — 便携版，解压即用，配置写在程序目录 `UserData`，不写系统注册表

安装器日志写在 `%LOCALAPPDATA%\QuickLook`（**不会**碰「文档」文件夹，因此不受 Windows「受控文件夹访问」限制）。

**English** — Grab a build from [Releases](../../releases):

- `QuickLook-*.exe` — installer (admin required), start-menu / desktop shortcuts and uninstaller included
- `QuickLook-*.zip` — portable, just unzip and run; settings live in `UserData` next to the executable, nothing written to the registry

Installer logs go to `%LOCALAPPDATA%\QuickLook` (it never touches your Documents folder, so Windows "Controlled folder access" can't break it).

---

## 构建 / Build

**中文** — 需要 .NET SDK（Windows Desktop）与 PowerShell 7。仓库保留了上游的 `Scripts\` 打包脚本，安装包走 MicaSetup（`pack-setup.ps1`），便携包走 `pack-zip.ps1`；构建产物在 `Build\Release`，打包暂存在 `Build\Package`。注意：本机若没有 Visual Studio，需为 MicaSetup 指定可用的 MSBuild SDK 路径与较新的 Roslyn 编译器。

**English** — Requires the .NET SDK (Windows Desktop) and PowerShell 7. The upstream `Scripts\` packaging scripts are kept: the installer goes through MicaSetup (`pack-setup.ps1`), the portable build through `pack-zip.ps1`. Output lands in `Build\Release`, packaging staging in `Build\Package`. Note: without Visual Studio installed you must point MicaSetup at a usable MSBuild SDK path and a recent Roslyn compiler.

---

## 许可与声明 / License & disclaimer

**中文** — 本项目基于 [QL-Win/QuickLook](https://github.com/QL-Win/QuickLook)（GPL-3.0）修改，同样以 **GNU General Public License v3.0** 发布，完整源码即本仓库 `acdsee` 分支。这是**非官方修改版**，与原作者无隶属或背书关系；所有新增与修改内容见本仓库提交历史。原版功能介绍请看上游仓库。

**English** — This project is a modification of [QL-Win/QuickLook](https://github.com/QL-Win/QuickLook) (GPL-3.0) and is released under the **GNU General Public License v3.0**; the complete corresponding source is the `acdsee` branch of this repository. It is an **unofficial fork** with no affiliation or endorsement from the original authors; all additions and changes are documented in the commit history. For the original feature set, please refer to the upstream repository.
