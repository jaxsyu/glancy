# Glancy · Windows

W3.0 起的 Windows 原生阅读窗。C# / .NET 10 / WPF，一文一窗，只读打开本地 Markdown。W3.1 起同一 FlowDocument 连续选区，会话按内容版本恢复阅读位置，并挂载文档同目录本地 PNG。

## 构建

使用 .NET SDK **10.0.405**（或同通道的 10.0.x Windows Desktop x64 SDK）。本目录不要求 Visual Studio。

```powershell
dotnet test tests/Glancy.Tests/Glancy.Tests.csproj -c Release
dotnet publish src/Glancy/Glancy.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:PublishSingleFile=false -p:PublishAot=false -o <仓库外的发布目录>
```

无参数启动进入打开入口；传入一个 `.md` / `.markdown` 路径则直接阅读。已打开时可按 F5 或 Ctrl+R 显式重读同一路径，不会监听文件。应用不发起网络请求、不写回原件。图片只读取文档同目录、校验通过的本地 PNG；失败时保留替代文字。

长文定位与选区验收可另编 `tools/Glancy.Diag`（定义 `GLANCY_DIAG`，命名管道 `glancy-w31-<pid>`）。该构建复用同一阅读路径，不进入正式发布目录。
