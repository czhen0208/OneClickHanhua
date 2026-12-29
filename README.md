# 一键汉化 (OneClickHanhua)

一款面向 Windows 的**单文件免安装、多引擎游戏与生肉文档 AI 汉化工作台**（C# WinForms / .NET Framework 4.x 零依赖编译）。

拖入游戏 EXE / 文件夹，或生肉小说/字幕文件，自动完成 **引擎识别 → 极速全量提取 → 云端+本地双引擎异步翻译 → 崩溃级断点续译 → 一键安全写回与补丁打包**。

---

## 核心特性

- **极速全量提取（免外部解包工具）**
  - **Unity Mono x64 / Naninovel**：单遍流式 LZ4 解包 `data.unity3d`（800MB 级约 0.5 秒），同时覆盖 Naninovel 碎句拼接、通用序列化资源、`Assembly-CSharp.dll` 代码字面量、动态 `{0}` 模板自动生成 XUnity `r:` 正则，以及改名启动器配对。
  - **RPG Maker MV / MZ**：安全槽位 JSON 提取与写回 + **JS 词法级自定义插件（`js/plugins/*.js`）显示字符串提取与写回**（自动跳过注释、对象键名和资源路径，严格保护 `${...}` 模板变量）。
  - **Ren'Py & KAG (`.ks`)**：支持 `.rpy` / `.rpym` / `.ks` 剧本提取与安全写回（Shift-JIS 自动无损升级 UTF-8 BOM、保留控制标签）。
  - **生肉文本 / 小说 / 字幕直拖**：支持 `.txt` / `.md` / `.srt` / `.ass`，保留原排版与时间轴输出 `原文件名_中文.xxx`（不修改原文件）。
- **云端 + 本地无审查异步双引擎**
  - 支持任意 **OpenAI 兼容云端 API**（阿里云百炼 / DeepSeek / OpenAI 等，最高 12 并发）+ **本地 Ollama（如 `sakura-8b`）无审查兜底**。
  - **云端 HTTP 400 自动二分抢救 + 独立本地异步队列**：整批遇内容审核拦截时，云端自动二分救出正常句，仅将极少数敏感句异步推入本地 GPU 队列，云端与本地真正并行不阻塞。
  - **启动自动静默拉起 Ollama**：已安装 Ollama 时，打开软件自动后台无黑框拉起 `ollama serve`，并自动绕过系统代理。
  - **错行/串行自动哨兵**：检测批次错位并自动二分重翻，杜绝词条串行。
- **工程级安全与体验**
  - **每批实时落盘断点续译**：随时点击「停止任务」（毫秒级中断在途请求）或强退，重开自动跳过已译进度。
  - **图形化术语表 + 一键全篇统一替换**：单遍正则防级联串改，瞬间统一全篇人名/技能名。
  - **纯 ASCII NTFS Junction 代理**：零拷贝解决游戏路径含中文/`&` 导致的 Unity Mono `get_code_base` 反射崩溃，带严格归属校验与防硬链接冲突保护。
  - **实时 OCR + 双 API 翻译** & **一键打包独立汉化补丁（`.zip`）** & **LunaTranslator 人工译文库导出**。

---

## 支持引擎一览

| 引擎 / 格式 | 原生提取 | 安全写回 / 补丁 | 备注 |
|---|:---:|:---:|---|
| Unity Mono x64（含 Naninovel） | ✅ | ✅ | 内置 XUnity 配置、TMP 中文字体回退、ASCII 代理、无损共存卸载 |
| RPG Maker MV / MZ（含自定义 `.js` 插件） | ✅ | ✅ | 仅改显示槽位与安全 JS 字符串，自动备份还原 |
| Ren'Py / KAG (`.ks`) | ✅ | ✅ | 自动过滤小写脚本标识符，保留控制标签 |
| `.txt` / `.md` / `.srt` / `.ass` | ✅ | ✅ | 同目录生成 `_中文` 成品，不覆盖原文件 |
| Unity IL2CPP / 加密封包 Galgame | ⭕ | ⭕ | 可使用内置 **实时 OCR（接双 API）** 或 **联动 LunaTranslator** |

---

## 快速上手

1. 前往本仓库右侧 **[Releases](../../releases)** 下载最新的 `一键汉化.exe`（单文件绿色免安装，Windows 10/11 直接双击运行）。
2. 点击左侧 **「翻译引擎设置」**：
   - **推荐配置（双 API）**：API 1 填云端 OpenAI 兼容地址 + API Key + 模型名（建议每批 `30` / 并发 `8` / 间隔 `0ms`）；API 2 保持本地 Ollama `http://127.0.0.1:11434/v1` + `sakura-8b`（每批 `10` / 并发 `1`）。
   - 点击 **「测试连接」** 确认返回正常中文后保存。
3. 把游戏目录（或 EXE / 生肉文本）拖进窗口 → 点击 **「一键汉化」** → 完成后点击 **「写回游戏」** 即可。

---

## 从源码编译

无需安装 Visual Studio 或 .NET SDK，仅依赖 Windows 系统自带的 .NET Framework 4.x `csc.exe`：

1. 将官方原版 BepInEx 5 (x64) 打包为 `bp.zip`、XUnity.AutoTranslator (BepInEx 5) 打包为 `xt.zip` 放到仓库根目录（详见 `THIRD_PARTY_NOTICES.md`）。
2. 双击或运行：

```bat
build.cmd release\一键汉化.exe
```

3. 运行离线回归自检（29 项断言，零网络请求）：

```bat
release\一键汉化.exe --self-test
```

---

## 开源许可与声明

本项目源码采用 [MIT License](LICENSE) 开源。  
第三方运行时组件（BepInEx、XUnity.AutoTranslator、Ollama、SakuraLLM 等）均归各自原作者所有，详见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。  
本工具仅供个人学习与本地化辅助使用，请勿用于侵犯版权的商业用途。
