# TelegramRelay · Telegram 本地代理

Windows x64 的 Telegram Desktop 转发工具。提供一个只监听 `127.0.0.1` 的 SOCKS5 入口，支持订阅、节点测速和多节点分流，不接管系统代理。非 Telegram 官方项目。

**[下载 Windows 安装包](https://github.com/Good-GGBood/TelegramRelay/releases/latest)** · [使用说明](UserGuide.txt) · [第三方组件](THIRD_PARTY.txt)

## 快速开始

1. 准备 Windows 10 / 11 x64、.NET Framework 4.8 或更高版本和 Telegram Desktop。请先退出正在运行的旧版工具。
2. 在 Releases 下载 `TelegramRelay-2.6.0-x64.msi`，双击安装，从开始菜单启动。安装包未做代码签名，可比对发布页提供的 SHA-256。
3. 首次启动会打开“订阅”页。粘贴**自己的 HTTPS 订阅链接**，点“验证并更换订阅”。本项目不提供订阅、节点或代理凭据。
4. 点“← 返回” → “在 Telegram 中启用”，在 Telegram 中确认。若系统无法打开链接，手动添加 SOCKS5：服务器为 `127.0.0.1`，端口以主页为准，账号和密码留空。

支持明文或 Base64 编码的通用节点链接列表，包含部分 VLESS / Trojan 配置（TLS 或 REALITY；TCP、WebSocket 或 gRPC）。不直接读取 Clash YAML 或 sing-box JSON。

## 主页与设置

- **更换节点**：先停止旧转发，再根据地区偏好和测速结果选择其他可用节点并自动启用。也可从下拉菜单选择，勾选项为在用节点。
- **测速和筛选**：单测、批测、地区优先或禁用、单独禁用指定节点。测速会消耗流量，每节点每次最多取 1 MiB 样本。
- **多节点**：可选单节点、自动或固定 2～8 路。主页显示各节点实时上下行速率。按连接分流，不拆分单条 TCP 连接；下载或播放视频不保证提速。请遵守订阅服务的并发限制。
- **停止与退出**：“停止”暂停转发；关闭窗口会最小化到托盘。永久停用时，请在 Telegram 内恢复原连接方式，再点“停止并退出”。
- **★ GitHub**：仅在点击时用默认浏览器打开本仓库。想支持项目，可登录 GitHub 后手动点击 Star。

## 数据与卸载

仅转发匹配 Telegram 网段和域名的请求，不修改系统代理、DNS 或路由表。订阅更新直接访问你提供的服务，测速会通过候选节点访问 Telegram 下载服务器。请自行判断订阅和节点提供方是否可信。

当前用户安装目录为 `%LOCALAPPDATA%\Programs\TelegramRelay`。订阅、节点缓存和偏好由 Windows DPAPI 按当前用户加密保存在 `runtime\profile.bin`。**不要上传该文件、订阅链接、节点参数或含敏感信息的截图。** 从 Windows 的“已安装的应用”卸载后保留配置，若不再使用，可手动删除该配置文件。

## 从源码构建

在 Windows x64 仓库根目录执行：

```powershell
.\build.ps1
```

脚本使用 .NET Framework 自带的 x64 C# 编译器，从官方发布页获取固定版本的 Xray-core 和 WiX 3.14.1，校验 SHA-256 后生成 `dist\TelegramRelay-2.6.0-x64.msi` 和校验文件。已下载官方原始压缩包时也可以离线构建：

```powershell
.\build.ps1 -XrayZip .\Xray-windows-64.zip -WixZip .\wix314-binaries.zip
```

安装内容由 [Product.wxs](Product.wxs) 逐项指定，不从工作目录收集用户配置。

## 许可

TelegramRelay 源码采用 [MIT](LICENSE) 许可。安装包中的 [Xray-core v26.11.9](https://github.com/XTLS/Xray-core/tree/v26.11.9) 为未修改的官方二进制文件，按 MPL 2.0 分发，许可证位于 `runtime\LICENSE`。
