# Glancy · Windows

W3.0 起的 Windows 原生阅读窗。C# / .NET 10 / WPF，一文一窗，只读打开本地 Markdown。

## 构建

使用 .NET SDK **10.0.405**（或同通道的 10.0.x Windows Desktop x64 SDK）。本目录不要求 Visual Studio。

```powershell
dotnet test tests/Glancy.Tests/Glancy.Tests.csproj -c Release
dotnet publish src/Glancy/Glancy.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:PublishSingleFile=false -p:PublishAot=false -o <仓库外的发布目录>
```

无参数启动进入打开入口；传入一个 `.md` / `.markdown` 路径则直接阅读。应用不发起网络请求、不写回原件。
