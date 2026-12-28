<div align="center">

# TelegramRelay

**只为 Telegram 分流，不改全局代理。**<br>
Route Telegram traffic without changing your system proxy.

[下载 Windows x64 安装包 · Download MSI](https://github.com/Good-GGBood/TelegramRelay/releases/latest)　·　[简体中文](#简体中文)　·　[English](#english)　·　[MIT](LICENSE)

**v2.7.1** · [更新说明与校验值 / Release notes & SHA-256](https://github.com/Good-GGBood/TelegramRelay/releases/tag/v2.7.1)

</div>

## 简体中文

TelegramRelay 给 Telegram Desktop 提供一个本机 SOCKS5 入口。粘贴订阅、选好节点，在 Telegram 中确认即可。不需要另外安装 Clash。

| 功能 | 如何使用 |
| --- | --- |
| **不改全局代理** | 只在 Telegram 中启用。工具不改 Windows 的系统代理、DNS 或路由表，浏览器和其他应用继续使用原有设置。 |
| **多路加速优化** | 下载多个文件或播放视频时，可让不同连接走不同节点。自动模式按负载在 **2–5 路**之间调整，也可手动指定 **2–8 路**。主页实时显示每条线路的上传和下载速度。 |
| **多种订阅格式直接导入** | 粘贴 HTTPS 链接，一次导入多个兼容节点。解析在本机完成，无需在线转换。更换服务商时，粘贴新链接验证后切换；一次使用一个订阅源。 |

### 界面预览 · Screenshots

| 实时网速 · Live traffic | 多节点分流 · Load balancing |
| :---: | :---: |
| ![主页显示各节点和合计速率 / Live transfer rates per node and in total](screenshots/home.png) | ![自动分配节点和连接 / Automatic node and connection allocation](screenshots/multi-node.png) |
| **节点测速 · Speed tests** | **订阅导入 · Subscription import** |
| ![首包耗时和下载测速 / Time to first byte and sample download rates](screenshots/speed-test.png) | ![在设置中验证并更换订阅 / Validate and switch a subscription in Settings](screenshots/subscription.png) |
| **已停止 · Stopped** | **验证节点 · Checking nodes** |
| ![暂停转发后的主页 / Home screen with forwarding paused](screenshots/stopped.png) | ![正在验证节点的主页 / Home screen during node checks](screenshots/checking.png) |

*以上为 v2.7.1 界面，节点和速率均为示例，不代表实测性能。点击主页左上角的拇指图标可打开本项目，登录 GitHub 后可手动点 Star。*<br>
*These v2.7.1 screenshots use sample nodes and rates, not benchmark results. The small thumbs-up icon at the top left opens this repository. You can sign in to GitHub and click Star there.*

### 快速开始

1. 从 [Releases](https://github.com/Good-GGBood/TelegramRelay/releases/latest) 下载并安装 `.msi`，从开始菜单打开 TelegramRelay。需要 Windows 10 / 11 x64、.NET Framework 4.8 或更高版本，以及 Telegram Desktop。
2. 进入 **设置 → 订阅**，粘贴自己的 HTTPS 订阅链接，点击 **验证并更换订阅**。本项目不提供订阅或节点。
3. 返回主页，点击 **在 Telegram 中启用**，在 Telegram 中确认。如果链接未打开，请手动添加 SOCKS5：服务器 `127.0.0.1`，端口以主页为准，账号和密码留空。
4. 在 **设置 → 节点测速** 对比线路，按需设置优先地区或禁用节点。每个节点每次测速最多下载 1 MiB。进入 **多节点** 选择自动、单节点或固定路数。

**订阅兼容性**：支持明文、Base64 / Base64URL 链接列表、Clash / Mihomo YAML 的 `proxies` 和 sing-box JSON 的 `outbounds`。可导入常见 VLESS、Trojan、VMess 和 Shadowsocks 配置。仅提取兼容节点，不加载远程提供者、脚本、DNS 或路由规则。每份响应最大 2 MiB，去重后最多保留 500 个节点。

**什么时候能提速？** 多路模式按连接分流，不把单条 TCP 连接拆到多个节点。收益取决于 Telegram 的并发连接数、线路质量及服务商限制。单路更快时，可随时切回单节点。

关闭窗口后工具留在托盘。若要停用，请先在 Telegram 恢复原连接方式，再点 **停止并退出**。更多操作见 [中文使用说明](UserGuide.txt)。

## English

TelegramRelay gives Telegram Desktop a local SOCKS5 endpoint on Windows. Paste your subscription link, pick a node, and confirm in Telegram. No separate Clash installation is required.

| Feature | How it works |
| --- | --- |
| **Keep your system proxy unchanged** | Enable the proxy in Telegram only. TelegramRelay leaves Windows proxy settings, DNS and routing tables alone. Other apps keep their existing network settings. |
| **Optimize parallel transfers** | Spread concurrent connections across nodes when downloading files or streaming video. Auto mode adjusts between **2 and 5 nodes** based on demand. You can also choose **2–8 nodes** manually and monitor live rates per node. |
| **Import subscriptions directly** | Paste an HTTPS link to import multiple compatible nodes. Parsing runs locally, without an online converter. To switch providers, validate a new link. One subscription is active at a time. |

### Quick start

1. Install the `.msi` from [Releases](https://github.com/Good-GGBood/TelegramRelay/releases/latest) and launch TelegramRelay from the Start menu. You need Windows 10 or 11 x64, .NET Framework 4.8 or later, and Telegram Desktop.
2. Open **Settings → Subscription** (设置 → 订阅). Paste your own HTTPS URL and click **Validate and replace** (验证并更换订阅). No subscription or nodes are bundled.
3. Return home and click **Enable in Telegram** (在 Telegram 中启用). Confirm in Telegram. If the link does not open, add SOCKS5 manually using `127.0.0.1` and the port shown on the home screen. Leave both credential fields blank.
4. Use **Speed tests** (节点测速) to compare nodes. Each test downloads up to 1 MiB per node. Set preferred regions, block individual nodes, or choose a mode under **Multi-node** (多节点).

**Compatibility:** Import plain-text or Base64 / Base64URL lists, `proxies` from Clash / Mihomo YAML, or `outbounds` from sing-box JSON. Common VLESS, Trojan, VMess and Shadowsocks configurations are supported. Only compatible nodes are imported, not remote providers, scripts, DNS or routing rules. Each response is limited to 2 MiB and up to 500 distinct nodes.

**When does it help?** Each TCP connection stays on one node. Gains depend on Telegram opening multiple connections, available bandwidth and provider limits. You can switch back to a single node at any time.

Closing the window keeps the app in the system tray. To stop using it, restore your previous connection settings in Telegram, then choose **Stop and exit** (停止并退出).

## 隐私与卸载 · Privacy and uninstall

仅监听本机回环地址，只转发匹配 Telegram 网段或域名的请求。订阅更新直接访问服务商，测速通过候选节点访问 Telegram 下载服务器。订阅和偏好由当前 Windows 用户的 DPAPI 加密保存。卸载后配置仍保留，如不再使用可自行删除。**请勿分享订阅链接或配置文件。**

The proxy listens on loopback only and forwards traffic matching Telegram addresses or domains. Updates contact your provider directly. Speed tests reach Telegram download servers through the selected nodes. Windows DPAPI protects the local profile for your current user. Uninstalling leaves it in place. Delete it manually if no longer needed. **Never share your URL or profile.**

`%LOCALAPPDATA%\Programs\TelegramRelay\runtime\profile.bin`

## 构建与许可 · Build and license

在 Windows x64 仓库根目录运行以下命令。安装包未签名，请比对发布页的 SHA-256。<br>
Run from the repository root on Windows x64. The MSI is unsigned; compare its SHA-256 with the published checksum.

```powershell
.\build.ps1

# Offline build with subscription and Xray configuration tests
.\build.ps1 -XrayZip .\Xray-windows-64.zip -WixZip .\wix314-binaries.zip -YamlPackage .\yamldotnet.18.1.2.nupkg -Test
```

脚本使用 .NET Framework C# 编译器和 WiX 3.14.1，校验 Xray-core、YamlDotNet 18.1.2 和 WiX 的 SHA-256 后，在 `dist` 生成 MSI 与校验文件。安装内容由 [Product.wxs](Product.wxs) 逐项指定。<br>
The build uses the .NET Framework C# compiler and WiX 3.14.1. It checks the SHA-256 hashes of Xray-core, YamlDotNet 18.1.2 and WiX, then writes the MSI and checksum to `dist`. [Product.wxs](Product.wxs) lists the packaged files explicitly.

TelegramRelay 采用 [MIT](LICENSE) 许可，非 Telegram 官方项目。未修改的 [Xray-core v26.11.9](https://github.com/XTLS/Xray-core/tree/v26.11.9) 按 MPL 2.0 分发。<br>
TelegramRelay is an independent, unofficial project licensed under [MIT](LICENSE). The unmodified [Xray-core v26.11.9](https://github.com/XTLS/Xray-core/tree/v26.11.9) is distributed under MPL 2.0. [第三方声明 · Third-party notices](THIRD_PARTY.txt).
