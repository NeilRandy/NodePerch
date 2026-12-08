# 构建与测试

客户端需要 64 位 Windows、.NET Framework 4.8、64 位 Windows PowerShell 5.1。连接主机还需要在本机启用 OpenSSH 客户端。远端 Windows 使用 PowerShell 5.1，远端 Linux 使用 Python 3。

## 从源码构建

在仓库根目录运行以下命令。构建使用 Windows 自带的 .NET Framework MSBuild 和 C# 编译器。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
.\artifacts\build\bin\NodePerch.exe
```

`NodePerch.Runtime.csproj` 编译 WPF 界面和运行库，并嵌入远端脚本。`build.ps1` 调用项目构建，并编译启动器、复制运行需要的图标。`NodePerch.exe`、`NodePerch.Runtime.dll` 和 `assets/app.ico` 需要保留相对位置。

## 自动化回归

在 Windows PowerShell 5.1 中运行。界面用例在已登录的 Windows 桌面运行，测试通过独立临时设置和本地 SSH 夹具验证，不需要真实主机账号。

```powershell
$runtime = (Resolve-Path .\artifacts\build\bin).Path
.\tests\test_native_client.ps1 -RuntimeDirectory $runtime
.\tests\test_native_ssh.ps1 -RuntimeDirectory $runtime
.\tests\test_collector_windows.ps1 -RuntimeDirectory $runtime
.\tests\test_windows_process_icons.ps1 -RuntimeDirectory $runtime
.\tests\test_ui_feedback.ps1 -RuntimeDirectory $runtime
.\tests\test_collaboration_ui.ps1 -RuntimeDirectory $runtime
.\tests\test_native_entry.ps1 -DistributionRoot $runtime
```

协作传输夹具需要 Python 3，可用 `-Python (Get-Command python.exe).Source` 指定解释器。Linux 上可用 Python 标准库运行采集、协作、图标和原生共享采样测试。

```bash
python3 -m unittest discover -s tests -p 'test_*.py'
```

其余 PowerShell 测试的参数见各脚本开头。生成的测试夹具和结果位于本地忽略目录。更多实现细节见[工程架构](../ARCHITECTURE.md)。
