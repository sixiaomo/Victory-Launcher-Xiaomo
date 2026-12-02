# 小寞桌面工具 · Xiaomo Desk

一个 Windows 桌面小工具：为主机移植类游戏做「一键启动 + 画面档位 + 主题 + 运行日志」的整合面板，附带一份汉化过的运行引擎源码。

本仓库只包含工具本身与源码，**不包含任何游戏文件**。使用前请自备已购得的游戏。

---

## 快速使用

1. 打开 [release/XiaomoDesk-4.4.zip](release/XiaomoDesk-4.4.zip) 下载；
2. 解压到任意目录（建议不要放 C 盘根目录）；
3. 双击 `小寞启动器4.4\GTA6新版启动器.exe`（工具本体，绿色免安装）；
4. 首次启动选择游戏目录，或把游戏主程序拖进窗口；
5. 挑选档位 → 点「一键启动」。

详细说明见 `docs/`。

---

## 4.4 更新要点

- 首页重做：状态区上移，新增「运行日志」小终端（1200ms 刷新，实时看引擎输出）；
- 界面字号整体 +6%，统一走 `UIFont.Make`，无溢出；
- 移除窗口最上方自绘细状态条（`BrandBarEnabled = false`）；
- 免责声明行补上联系方式；
- 引擎侧：启动横幅与 F1 设置菜单**全中文**（382 个词条，字体走 GDI，无方块字）。

## 目录结构

```
launcher/   启动器源码（单文件 C# / WinForms，约 1.1 万行）
engine/     运行引擎源码（GPL-3.0，中文改动见下方「引擎汉化」）
docs/       使用说明与更新日志
release/    打包好的成品 zip
```

## 自行编译

**启动器**（.NET Framework 4.x，系统自带 csc 即可，无需 Visual Studio）：

```bat
csc.exe /noconfig @launcher\build.rsp
```

`build.rsp` 里已列好引用与资源；产物为单个 exe，无外部依赖。

**引擎**（Rust，toolchain 见 `engine/rust-toolchain.toml`）：

```bat
cd engine
cargo build --release --locked
```

需要 MSVC 生成工具（VS 2022 Build Tools 即可）与 Rust 1.98.1。

## 引擎汉化

`engine/` 是 GPL-3.0 上游的一个分支，中文改动集中在两处：

- `crates/darner-gpu/src/streamline.rs` —— 启动横幅文案；
- `crates/darner-gpu/src/host/menu.rs` —— F1 设置菜单 382 个词条。

引擎用 GDI（`CreateFontW` + `TextOutW`）画字，所以中文正常显示；GPU 名称那一行仍保留英文，因为上游按字节截断字符串，中文会被切成半个字符。

引擎部分遵循 GPL-3.0，见 `engine/LICENSE`；启动器部分为本项目自有代码。

## 说明

- 本工具**完全免费**，只有打赏，没有付费版；
- 严禁倒卖牟利；
- 使用风险自负，建议先备份存档；
- 联系 QQ：3221546354
