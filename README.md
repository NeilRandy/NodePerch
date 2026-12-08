# NodePerch

NodePerch 0.5.0 在 Windows 上通过 SSH 查看多台工作站的资源占用，协调共享主机的使用。

**[下载 Windows x64](https://github.com/NeilRandy/NodePerch/releases/download/v0.5.0/NodePerch-0.5.0-win-x64.zip)** · [发行说明与校验](https://github.com/NeilRandy/NodePerch/releases/tag/v0.5.0) · [使用指南](docs/公开使用说明.md) · [协作指南](docs/协作使用指南.md)

[![四台实验室演示主机的总览卡片。每张包含 CPU、GPU 曲线和可用容量，名称旁标明使用、排队或空闲状态。](images/hero.png)](images/hero.png)

[![CPU 和 GPU 实采曲线及内存、显存读数。最近十分钟视窗，采样间隔可选 2、5 或 10 秒。](images/history.png)](images/history.png)

[![Windows 与 Linux 的进程列表及展开的应用组，显示可复用的原生应用图标。](images/icons.png)](images/icons.png)

[![共享主机协作。使用登记、排队叫号、预计时长、同一主机的留言与成员提醒。](images/collaboration.png)](images/collaboration.png)

[![SSH 主机管理。选择已有别名，或手动添加连接，首次可核对 SSH 主机指纹。](images/connect.png)](images/connect.png)

[![同一台主机的浅色和深色详情，对照性能曲线和进程列表。](images/themes.png)](images/themes.png)

四台演示主机使用匿名化实采回放，包含 RTX 5080 采样和本地 GPU 测试任务。进程读数、协作和连接信息为演示内容。应用标志仅出现在程序窗口内，相关权利归各权利人。[素材与采样说明](docs/素材与采样.md)

## 文档与开发

Windows 客户端使用 C#、WPF 和 .NET Framework 4.8，通过 OpenSSH 连接 Windows 与 Linux。两端共享客户端图标缓存，重启后按远端确认的图标版本复用本地资源。

关闭窗口可收起到托盘，后台继续采样。

[使用指南](docs/公开使用说明.md) · [协作指南](docs/协作使用指南.md) · [工程架构](ARCHITECTURE.md) · [构建与测试](docs/development.md) · [MIT License](LICENSE.txt) · [第三方声明](THIRD-PARTY-NOTICES.md) · [版本记录](CHANGELOG.md)
