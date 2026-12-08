# NodePerch 架构

主线使用 .NET Framework 4.8 和 WPF。根目录的 `NodePerch.Runtime.csproj` 编译运行库和 XAML。`build.ps1` 使用同一运行库编译轻量的 `NodePerch.exe` 启动器，并复制应用图标。

| 模块 | 职责与入口 |
| --- | --- |
| [App](src/App) | [启动器](src/App/launcher.cs)处理单实例和设置路径。[HostSettings](src/App/host_settings.cs)负责主机配置和 SSH 别名发现。 |
| [Dashboard](src/Dashboard) | [DashboardController](src/Dashboard/dashboard_controller.cs)协调导航、浮层、连接编辑和采样状态。总览与详情分别由 `dashboard_overview.cs` 和 `dashboard_view.cs` 绘制。 |
| [Views](src/Views) 与 [Ui](src/Ui) | XAML 视图和共享样式，以及焦点、窗口、动画和历史曲线控件。 |
| [Monitoring](src/Monitoring) | [MonitorCoordinator](src/Monitoring/monitor_session.cs)按主机管理会话、隔离试连和重试。[ResourceHostCache](src/Monitoring/monitor_cache.cs)存放最新采样与短期历史。 |
| [Ssh](src/Ssh) | [SshTransport](src/Ssh/ssh_transport.cs)启动 OpenSSH、识别远端平台并交换采样和协作数据。相邻文件处理进程生命周期、主机指纹和 SSH 配置写回。 |
| [Collaboration](src/Collaboration) | [CollaborationHub](src/Collaboration/collaboration_client.cs)处理客户端命令、待确认状态和提醒。[CollaborationView](src/Collaboration/collaboration_view.cs)显示排队、留言和设置。 |
| [Remote](src/Remote) | 双平台采集器、共享采样和协作房间规则。构建时嵌入运行库，连接时按平台发送给主机。`collaboration_store.cs` 等 Windows 组件也供本地回归测试使用。 |

## 关键流程

1. **启动** → `launcher.cs` 读取启动参数并创建 `DashboardController`。控制器加载 WPF 视图、主机设置、采样协调器和协作客户端。
2. **连接** → 添加主机等待首份采样后保存。编辑已有连接时，修改后的参数由独立会话验证，收到采样后才写回应用设置或用户选定的 SSH 配置。
3. **监控** → `MonitorCoordinator` 管理会话，`SshTransport` 启动远端采集并解析采样，帧写入缓存。总览和详情读取同一份主机数据。
4. **协作** → 请求经现有 SSH 会话发送到主机。房间规则在锁内更新登记、队列或留言，并回复命令结果。客户端读取房间状态，刷新界面及提醒。
5. **原生进程图标** → 总览为一台优先主机提前初始化远端解析器，在收到采样后预取一批。详情优先查询视口内的进程，其余 CPU/GPU 进程按最新采样分批加载，包含折叠组的成员。采样和协作消息优先，SSH 会话只允许一批图标请求在途。WPF 继续虚拟化进程行，并整批更新已生成的可见行。

   两端核对进程 PID 和启动时间后才给出图标版本键。Windows 依据远端机器、账号、EXE 路径和文件版本生成键，Linux 依据机器、账号、已匹配的 PNG 路径和内容生成键。客户端按主机共享已验证的位图，重启时可在首批查询中声明本地已有的版本，远端完成核对后只回传对应关系。磁盘缓存只在客户端保存已验证的图标数据及校验值，目标容量 16 MiB，30 天未使用的条目会清理。损坏条目按需重取，失败使用分类图标；采样帧和远端共享缓存不保存图标。

测试通过本地模拟或隔离夹具覆盖界面、连接、双平台采集和协作。构建与运行入口见[构建与测试](docs/development.md)。
