# DotDesk Live

在 Windows 上按项目整理 Dot 对话。左栏可切换项目，查看历史和摘要，分别保存草稿，继续给 Dot 发消息。

> **使用前请阅读**  
> 启动后，DotDesk Live 会自动读取内嵌网页已加载的 Dot 对话文字并在本机分类保存。若网页已登录，重开软件后也会恢复读取。  
> [OpenAI 个人服务使用条款](https://openai.com/policies/terms-of-use/)禁止自动或以编程方式提取数据或输出。请仅在服务提供方允许此类访问、且你有权处理相关对话的环境中使用。登录、订阅或确认知情均不能代替相应授权。  
> 本项目为独立测试软件，未经 OpenAI 官方背书。自 0.4.2 起，程序启动时直接进入主窗口，不再弹出以上提示。

## 下载 Windows 测试版

**[下载 DotDesk Live 0.4.2 · Windows x64 ZIP](https://github.com/abcha3/DotDesk/releases/download/v0.4.2/DotDesk-Live-v0.4.2-win-x64.zip)**　·　[发布说明和 SHA-256 校验值](https://github.com/abcha3/DotDesk/releases/tag/v0.4.2)

已通过本地模拟网页的三项目收发测试。**真实账号历史读取、在线分类和收发尚未验证。** 下图使用虚构项目和对话。

![左侧选择项目，右侧查看对应的消息和草稿](docs/preview.png)

## 开始使用

1. 在 Windows x64 上准备 .NET 9 桌面运行时和 WebView2 运行时。核对来源后完整解压测试包，打开 `DotDesk.Live.exe`。程序尚未签名。
2. 在内嵌网页登录自己的 Dot。左栏会按已识别的项目分组。能读取的历史取决于网页实际加载的内容。可在「未归类」中检查遗漏，用「整理消息」纠正归属。
3. 选择项目后按 Enter 发送，Shift+Enter 换行。等待回复时可以切到另一个项目写草稿。各项目共用当前账号的 Dot 主对话，一次只能发送一个问题。模型可能引用其他项目的内容。

## 隐私与额度

- 项目记录在同一 Windows 用户的不同登录位置间共享。请只使用自己的账号，不要与他人共用存档。勿分享 `%LOCALAPPDATA%\DotDeskLive`，其中包含本机加密的聊天记录和浏览器登录配置。
- Dot AI 整理首次使用默认关闭。主动启用后，待整理文字会分批发给当前登录的 Dot，产生聊天记录并可能消耗额度。启用状态会保留，可随时暂停。
- 跨账号自动交接默认关闭。启用后，项目中来自其他账号的历史文字可能随下一条消息发送到目标账号，请先核对内容和账号。

## 从源码构建

在装有 .NET 9 SDK 的 Windows x64 电脑上，在仓库根目录运行以下命令。

~~~powershell
dotnet publish .\DotDesk.csproj -c Release -o .\publish
~~~

可用 PowerShell 运行离线测试。程序在临时目录使用模拟网页和虚构对话，不需要登录真实账号。退出码 0 代表测试通过。

~~~powershell
$folder = Join-Path $env:TEMP ("DotDesk-Test-" + [guid]::NewGuid())
$test = Start-Process .\publish\DotDesk.Live.exe -ArgumentList "--self-test", ('"' + $folder + '"') -Wait -PassThru -WindowStyle Hidden
$test.ExitCode
Get-Content (Join-Path $folder "result.txt") -Encoding UTF8
~~~

## 测试与许可

本地测试使用模拟网页和虚构对话，未验证不同用户的真实在线收发。网页结构变化可能影响读取和发送。

允许非商业使用、修改和免费再发布，详见 [LICENSE](LICENSE)。使用第三方服务仍需遵守各自的条款。
