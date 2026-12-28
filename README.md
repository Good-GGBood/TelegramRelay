# TelegramRelay · Telegram 本地代理

Windows x64 的 Telegram Desktop 转发工具。提供一个只监听 `127.0.0.1` 的 SOCKS5 入口，支持订阅、节点测速和多节点分流，不接管系统代理。非 Telegram 官方项目。

**[下载 Windows 安装包](https://github.com/Good-GGBood/TelegramRelay/releases/latest)** · [使用说明](UserGuide.txt) · [第三方组件](THIRD_PARTY.txt)

## 快速开始

1. 准备 Windows 10 / 11 x64、.NET Framework 4.8 或更高版本和 Telegram Desktop。请先退出正在运行的旧版工具。
2. 在 Releases 下载 Windows x64 的 MSI 文件，双击安装，从开始菜单启动。安装包未做代码签名，可比对发布页提供的 SHA-256。
3. 首次启动会打开“订阅”页。粘贴**自己的 HTTPS 订阅链接**，点“验证并更换订阅”。本项目不提供订阅、节点或代理凭据。
4. 点“← 返回” → “在 Telegram 中启用”，在 Telegram 中确认。若系统无法打开链接，手动添加 SOCKS5：服务器为 `127.0.0.1`，端口以主页为准，账号和密码留空。

## 订阅兼容性

在“设置 → 订阅”粘贴 HTTPS 订阅地址。工具在本机识别返回内容，不将订阅发送给在线转换服务。页面会显示识别格式和导入节点数。

| 返回格式 | 识别范围 |
| --- | --- |
| 明文、Base64、Base64URL | 一行一个节点，支持混合协议和无填充编码 |
| Clash / Mihomo YAML | proxies 中的内联节点、常见代理提供者节点列表 |
| sing-box JSON | outbounds 中的兼容服务器，跳过选择器和直连项 |

支持 VLESS / Trojan（TLS 或 REALITY）、VMess（AEAD、alterId 为 0）、Shadowsocks（无插件的 AES-128/256-GCM、ChaCha20 / XChaCha20-Poly1305）。支持常用 TCP、WebSocket、gRPC、HTTPUpgrade 组合，Shadowsocks 仅支持 TCP。

只提取服务器字段，不套用路由、DNS、脚本或远程提供者，不启用跳过证书校验。复杂选项、插件、YAML 合并引用等不保证兼容。每份响应最多 2 MiB，去重后最多保留 500 个节点。导入不等于连通，建议在“节点测速”页验证线路。

## 主页与设置

- **更换节点**：先停止旧转发，再根据地区偏好和测速结果选择其他可用节点并自动启用。也可从下拉菜单选择，勾选项为在用节点。
- **测速和筛选**：单测、批测、地区优先或禁用、单独禁用指定节点。测速会消耗流量，每节点每次最多取 1 MiB 样本。
- **多节点**：可选单节点、自动或固定 2～8 路。主页显示各节点实时上下行速率。按连接分流，不拆分单条 TCP 连接；下载或播放视频不保证提速。请遵守订阅服务的并发限制。
- **停止与退出**：“停止”暂停转发；关闭窗口会最小化到托盘。永久停用时，请在 Telegram 内恢复原连接方式，再点“停止并退出”。
- **点赞图标**：点击主页左上角的拇指图标，用默认浏览器打开本仓库。登录 GitHub 后可手动点击 Star。

## 数据与卸载

仅转发匹配 Telegram 网段和域名的请求，不修改系统代理、DNS 或路由表。订阅更新直接访问你提供的服务，测速会通过候选节点访问 Telegram 下载服务器。请自行判断订阅和节点提供方是否可信。

当前用户安装目录为 `%LOCALAPPDATA%\Programs\TelegramRelay`。订阅、节点缓存和偏好由 Windows DPAPI 按当前用户加密保存在 `runtime\profile.bin`。**不要上传该文件、订阅链接、节点参数或含敏感信息的截图。** 从 Windows 的“已安装的应用”卸载后保留配置，若不再使用，可手动删除该配置文件。

## 从源码构建

在 Windows x64 仓库根目录执行：

```powershell
.\build.ps1
```

脚本使用 .NET Framework 自带的 x64 C# 编译器，下载并校验 Xray-core、YamlDotNet 18.1.2 和 WiX 3.14.1，在 dist 下生成 MSI 和 SHA-256 校验文件。也可以指定本地原始包离线构建，添加 -Test 运行合成订阅和 Xray 配置测试，添加 -SkipInstaller 跳过 MSI 制作：

```powershell
.\build.ps1 -XrayZip .\Xray-windows-64.zip -WixZip .\wix314-binaries.zip -YamlPackage .\yamldotnet.18.1.2.nupkg -Test
```

安装内容由 [Product.wxs](Product.wxs) 逐项指定，不从工作目录收集用户配置。

## 许可

TelegramRelay 源码采用 [MIT](LICENSE) 许可。安装包中的 [Xray-core v26.11.9](https://github.com/XTLS/Xray-core/tree/v26.11.9) 为未修改的官方二进制文件，按 MPL 2.0 分发，许可证位于 `runtime\LICENSE`。
