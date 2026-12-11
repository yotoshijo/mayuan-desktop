<div align="center">

# 麻园桌面

**把微信和 QQ 放进一张像素书桌。**

[**下载 Windows x64 便携版**](https://github.com/yotoshijo/mayuan-desktop/releases/download/v1.0.0/Mayuan-Desktop-v1.0.0-win-x64.zip)　·　[版本与校验值](https://github.com/yotoshijo/mayuan-desktop/releases/latest)　·　[使用说明](使用说明.txt)　·　[反馈问题](https://github.com/yotoshijo/mayuan-desktop/issues)

</div>

![麻园桌面的本地试打界面。窗边的电子钟、老式显示器和像素键盘围着一段模拟对话。](docs/desktop.png)

窗外是傍晚，桌上的电子钟走着你电脑上的时间。敲几下键盘，画面里的键帽也会跟着按下、回弹。想找朋友聊两句，点底栏的「进入微信」或「进入QQ」，就能在这台小显示器里接着聊。

上图是「本地试打」，对话为程序自带的示例。接入客户端后，显示器里会换成你电脑上的微信或 QQ 窗口。

## 第一次打开

1. 下载 [`Mayuan-Desktop-v1.0.0-win-x64.zip`](https://github.com/yotoshijo/mayuan-desktop/releases/download/v1.0.0/Mayuan-Desktop-v1.0.0-win-x64.zip)，完整解压到同一个文件夹。GitHub 自动生成的 **Source code** 是源码包。
2. 双击 **麻园桌面.exe**。启动时会播放音乐，点「♫ 音响」可以调小或静音。想先试试手感，直接在「本地试打」里敲字就行，这里的消息只留在示例会话里。
3. 在电脑上登录微信或 QQ，再点麻园底栏对应的按钮。选好会话，在 **麻园打字条** 写消息，按 <kbd>Enter</kbd> 发送。也可以在客户端原来的输入框里操作。

需要 64 位 Windows、.NET Framework 和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。聊天功能使用本机已安装的微信或 QQ，两者可单独使用。

## 在桌前聊天

| 想做什么 | 怎么操作 |
| --- | --- |
| 切换微信和 QQ | 点另一个客户端的按钮，保留当前窗口大小和显示模式。点「离开」回到书桌。 |
| 发消息或换行 | 在打字条按 <kbd>Enter</kbd> 发送，<kbd>Shift</kbd> + <kbd>Enter</kbd> 换行。中文输入法选词时可以继续编辑。 |
| 回复一条群消息 | 在客户端右键选择「引用」或「回复」，再到打字条写正文。QQ 自动带出的 @ 会保留，微信沿用客户端的引用和提醒方式。 |
| 多看几行聊天记录 | 点「打字条」收起输入区，也可以拖动窗口边缘调整大小。 |
| 切换显示模式 | 右下角可选标准窗口、无边框和全屏。麻园获得焦点时，<kbd>F11</kbd> 切换全屏，<kbd>Esc</kbd> 退出全屏。 |

> [!IMPORTANT]
> 在真实会话中，打字条会把文字写入**系统剪贴板**，粘贴到当前会话，再触发客户端发送。原剪贴板内容会被替换。请先确认收件人，发送过程中保持会话不变。
>
> 如果原生输入框已有其他正文，麻园会暂停操作。遇到「请核对」提示，先看聊天记录和输入框，确认是否已经发出，再决定要不要重试。

## 听歌，也听打字声

打开桌上的音响，可以从 26 首《S4U》原声里选歌。第一次启动从《Typing in the Room》开始，之后会记住上次选择。支持顺序播放和单曲循环。

音乐和键音各有一个音量滑块，也能分别静音。想只听键盘声，就把音乐静音，在本地试打或麻园打字条里试试普通键、空格和回车。

<details>
<summary>展开查看歌单和音量面板</summary>

![麻园音响面板，包含歌曲列表、播放控制和独立的音乐与键音音量。](docs/audio.png)

</details>

## 兼容性和排查

- **已验证的环境**　Windows 10 22H2 x64，1920 × 1080，缩放 125%，微信 4.2.1.52 和 QQNT 9.9.20.36330。客户端更新、窗口布局或系统缩放变化都可能影响输入框识别。
- **启动后空白**　确认已完整解压，保留 `ui` 文件夹和同目录的 DLL。关闭其他麻园窗口，检查 WebView2 Runtime 后重试。
- **QQ 在右上角露出一个像素**　接入时需要保留这个区域以便刷新画面。点「离开QQ」即可恢复独立窗口。
- **提交反馈**　请在 [Issues](https://github.com/yotoshijo/mayuan-desktop/issues) 写明系统版本、客户端版本、显示缩放和复现步骤。启动日志位于 `%LOCALAPPDATA%\MayuanDesk\startup.log`。分享前请遮住用户名、路径、头像、群名和聊天记录。

## 从源码运行

在装有 64 位 .NET Framework 4.x 编译器的 Windows 上，从仓库根目录打开 PowerShell。第一条命令编译程序，第二条启动麻园桌面。

```powershell
.\source\build.ps1
.\麻园桌面.exe
```

`source/` 负责 WinForms 窗口、WebView2 和本机聊天客户端交互，`ui/` 负责桌面、键盘与播放器。直接用浏览器打开 `ui/index.html` 可以本地试打和听歌。浏览器可能需要点击一次才能开始播放，微信和 QQ 接入需要运行桌面程序。

---

麻园桌面是独立桌面工具。游戏素材、音乐、字体及 Microsoft 组件的来源与许可见 [素材与组件说明](NOTICE.md)。
