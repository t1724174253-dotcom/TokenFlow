# TokenFlow

一款轻量级 Windows 桌面 AI Token 用量与 API 费用估算监控工具。纯本地只读解析各 AI 编程助手的会话日志，无需打开编辑器即可在后台常驻统计。

---

## 核心特性

- **开箱即用**：免配置自动探测本机已安装的 AI Agent，首次启动自动聚焦有日志的平台；支持自选或自定义任意其他 Agent。
- **macOS 深色玻璃 UI**：无原生白色标题栏、自适应窗口微圆角、流动极光汇总卡片、Google Noto Sans SC 字体、深色毛玻璃悬停气泡。
- **双可视化视图**：
  - **趋势柱状图**：支持按小时 / 每日 / 多天 / 每月切换，堆叠对比各平台 Token 或费用走势；
  - **活跃热力图**：GitHub 风格近一年 53 周每日活跃密度热力图，支持点击单日查看明细。
- **模型明细与汇率折算**：支持按总 Token、命中率、估算费用排序；支持 USD / CNY 实时汇率自动更新与切换。
- **后台驻留与即时唤起**：关闭窗口自动最小化到系统托盘，每 30 秒自动刷新；再次双击桌面图标直接唤起主界面。

---

## 支持的平台

### 内置自动识别（9 个主流 Agent）
| 平台 | 默认读取位置 |
| --- | --- |
| **Codex** | `CODEX_HOME` 或 `~/.codex`（支持 `.jsonl` 与 `.jsonl.zst`） |
| **Antigravity** | `~/.gemini/antigravity/brain` |
| **WorkBuddy** | `~/.workbuddy/projects`、`~/.workbuddy-ai/projects` |
| **DeepSeek Harness** | `~/.dsh/sessions`（支持 `.jsonl.zstd`） |
| **Qoder** | `~/.qoder/projects`、`~/.qoder-cn/projects` 等 |
| **Claude Code** | `CLAUDE_CONFIG_DIR` 或 `~/.claude/projects` |
| **Gemini CLI** | `~/.gemini/tmp/*/chats/session-*.json` |
| **OpenCode** | `~/.local/share/opencode/storage/message`、`%APPDATA%\opencode\storage\message` |
| **Cline / Roo Code** | VS Code / Cursor 扩展 `globalStorage` 中的 `ui_messages.json` |

### 自定义扩展
可通过界面 **设置 → 数据目录与扩展 → 自定义平台** 添加任意其他 AI Agent 的日志目录，内置通用嗅探器会自动识别 OpenAI、Anthropic 及常见 JSONL / JSON 格式日志中的 Token 字段。

---

## 下载与使用

前往本仓库的 **[Releases](https://github.com/t1724174253-dotcom/TokenFlow/releases)** 下载最新版本：

1. **`TokenFlow-v2.1.0-Portable-x64.zip`（推荐，免安装便携版）**
   - 已内置 Node.js 运行时，**对方电脑无需安装 Node.js**，解压后直接双击 `TokenFlow.exe` 即可运行。
2. **`TokenFlow-v2.1.0-Lite.zip`（轻量版，约 100 KB）**
   - 适合本机已安装 Node.js（推荐 v24+ 以支持 `.zst` / `.zstd` 压缩日志）的用户，解压后双击 `TokenFlow.exe` 即可运行。

---

## 从源码构建

仅依赖 Windows 自带 `.NET Framework 4.x` (`csc.exe`) 与 `Node.js`（零 npm 依赖）：

```powershell
# 生成轻量版分发包
.\打包发布.ps1

# 生成自带 node.exe 的免安装便携包
.\打包发布.ps1 -Standalone
```
