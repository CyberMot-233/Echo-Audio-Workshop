# Echo · 音频工坊 2.0

为 CS2 / Source 2 地图设计声音事件、批量调整衰减曲线，或给 WAV 素材添加循环点。Echo 会先列出修改前后的差异，确认后只写入勾选的项目。

**[下载 Echo.exe（Windows x64，73 MiB）](https://github.com/CyberMot-233/Echo-Audio-Workshop/raw/refs/heads/main/Echo.exe)** · [使用说明](使用说明.txt) · [从源码构建](#从源码构建)

![Echo 主界面](预览/主界面.png)

## 功能

- 编辑声音事件的音量、音调和距离衰减参数，支持按事件筛选和批量处理。
- 通过拖放音频或事件文件生成草稿；事件设计器支持字段搜索、KV3 编辑和新文件导出。
- 查看 WAV 波形，并调整增益、峰值或简单循环标记。
- 修改前先预览所选项目；执行写入时备份源文件，可撤销最近一次写入。
- 只处理用户选择的声音事件或 WAV 文件，不自动修改地图或重打包 VPK。

## 快速上手

1. 将 `Echo.exe` 放在可写的文件夹中，双击启动。单文件版自带 .NET 运行时。
2. 默认路径指向作者的本地工程。点击「浏览」，选择自己项目里的 `soundevents`（声音事件）或 `sounds`（WAV 素材）目录。
3. 勾选要修改的参数，点击「扫描预览」。按事件名、文件名或目录筛选，对照原值和目标值。
4. 勾选待修改的行，点击「应用修改」→「备份并应用」。在 Hammer / Asset Browser 中重新编译受影响的资源。

需要回退时，在**相同目录和模式**下点击「撤销上次修改」。撤销针对上一次写入的整个批次，不受当前筛选条件影响。

<details>
<summary>核对 Windows 单文件版的 SHA-256</summary>

在下载目录运行 `Get-FileHash .\Echo.exe -Algorithm SHA256`，将结果与仓库中 2.0.0 版程序的校验值对比：

```text
148394E2033BA7EE050A3CE138DC9BBDF9018424CD1647BC67897421AD94925A
```

</details>

## 事件设计器

拖入 MP3、WAV 或 VSND 文件即可生成事件草稿，不会移动原始素材。也可以按 `Ctrl+B`，每行填写一组事件名和音频路径：

```text
Wood.Open  | sounds/hirata/doors/wood_open.mp3
Wood.Close | sounds/hirata/doors/wood_close.mp3
```

核对相对路径后，按 `Ctrl+S` 导出新的 `.vsndevts` 文件。KV3 语法通过并不保证资源能通过 Valve 工具编译。

![事件设计器](预览/事件设计器.png)

| WAV 素材与波形试听 | 选择工程目录 |
| --- | --- |
| ![WAV 素材](预览/WAV素材.png) | ![选择目录](预览/选择目录.png) |

## 文件与备份

- 声音事件支持 UTF-8 文本 `.vsndevts`。同一个文件里有多个事件时，可以只改其中一条。
- WAV 编辑支持 16/24 位整数 PCM、单声道和立体声，单文件上限为 256 MiB。增益会累加，不能和峰值归一化同时使用。试听播放的是磁盘上的原始 WAV。
- 启动扫描不会写入源文件。应用修改前会检查文件是否在预览后发生变化，备份保存在程序旁的 `Backups` 目录。请保留该目录以便撤销。

## 从源码构建

需要 Windows x64 和 .NET 10 SDK。首次构建需要联网还原 NuGet 依赖。

```powershell
cd 源码
dotnet publish .\app\Echo.csproj -c Release -o .\publish
```

发布目录包含自包含的单文件程序。源码中还提供 WAV、事件解析、批处理和界面检查项目；部分验证项目依赖本机 CS2 / Valve 工具或独立测试工作区，并非日常运行的前置条件。更多说明见[源码构建说明](源码/构建说明.txt)。

## 许可

第三方许可：[AvalonEdit](AvalonEdit-LICENSE.txt) · [Lucide](Lucide-LICENSE.txt)。这两份许可仅适用于对应的第三方组件，Echo 项目本身未指定开源许可证。
