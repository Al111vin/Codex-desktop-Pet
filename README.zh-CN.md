# Codex desktop Pet

**简体中文** · [English](README.md)

**[下载 Windows 便携包](https://github.com/Al111vin/Codex-desktop-Pet/releases/latest/download/Qibai-Windows.zip)** · [接入自己的 Codex 聊天](docs/INSTALL.md#pair-codex)

解压 `Qibai-Windows.zip`，双击 `Qibai.exe`，绮白就会出现在桌面上。Windows 本机的 Codex 活动会自动读取；如果想让她在 Mac 上某个聊天完成任务时提醒你，再按教程配对。

想在打开 Windows 上的 Codex 桌面应用时一起启动绮白，可以右键绮白，勾选 **随 Codex 启动**。这个选项默认关闭。

绮白是一只住在 Windows 桌面上的白发龙女。把鼠标停在她身上，她会微笑着张开双臂；拖动她时，她会面朝你振翅飞起来。把她连到自己的 Codex 聊天，还可以让她在一轮任务完成时挥手提醒你。

<img src="docs/qibai-preview.webp" alt="绮白眨眼、微笑张开双臂，再向你挥手" width="300">

## 先玩起来

**从源码启动**时，在 Windows 上解压或克隆本仓库，在仓库根目录打开 PowerShell，运行下面两行。构建脚本使用 Windows 上的 .NET Framework 编译器，角色素材随仓库提供。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
.\build\Qibai.exe
```

| 在桌面上试一试 | 绮白的反应 |
| --- | --- |
| 把鼠标移开，等她自己活动 | 轻轻呼吸、摆尾，偶尔眨眼、歪头、理袖口或扇翅 |
| 把鼠标停在绮白身上 | 她会微笑着张开双臂，脚下工具条立即出现，稍停片刻便会展开任务面板 |
| 把鼠标移到按钮、面板或菜单上 | 界面会保持展开，方便操作。移开绮白和这些控件约半秒后，界面自动收起 |
| 让 Codex 在后台处理任务 | 即使鼠标已经移开，绮白头顶也会保留「Codex 正在处理」。任务完成时她可以挥手，所有任务结束后提示消失 |
| 点击头顶或翅膀 | 摸头时歪头眯眼，碰翅膀时轻轻扇动 |
| 按住角色拖动，再松手 | 正面飞行，松手后落回桌面 |
| 点击脚下的两个按钮 | 左边打开 Codex。右边的白底按钮带有主题色描边，箭头朝上可展开任务面板，朝下可收起 |
| 查看剩余额度 | 展开任务面板，就能查看 Codex 提供的 5 小时和每周剩余额度 |
| 右键绮白，选择 **更改名字…** | 输入喜欢的名字，点 **保存**。任务面板、右键菜单和系统托盘都会显示新名字。想换回「绮白」时，在同一窗口点 **恢复默认** |
| 右键绮白，选择 **主题颜色 → 自定义颜色…** | 选定的颜色会用于箭头按钮的描边、处理中的任务状态和额度条，重启后也会保留。在同一菜单点 **恢复默认颜色** 即可换回紫色 |

右键菜单也可以调整大小、切换中英文，或将绮白隐藏到系统托盘。

## 接入自己的 Codex 聊天

**只用 Windows** 时，绮白可以读取本机 Codex 的任务活动。本机没有可用的 Codex 数据时，也可以照常使用角色互动。

**Mac 上跑任务，Windows 上收提醒** 时，在 Mac 用 `python3 mac/qibai_bridge.py --list-channels` 找到目标聊天的 UUID，在 Windows 配对，然后回到 Mac 启动同步。两台设备使用同一个个人 OneDrive 账号。同一局域网内可以直连，跨网络时也可以启用 ntfy.sh 的端到端加密完成通知。

[安装、配对、试发第一条提醒及卸载](docs/INSTALL.md)

## 数据会去哪里

| 位置 | 内容 |
| --- | --- |
| Windows 本机 | 角色设置、本机 Codex 活动、选中的远程频道、已提醒记录 |
| Mac 本机 | 对所选聊天的读取进度、配对配置、中继发送状态 |
| 你自己的个人 OneDrive | 两台设备的配对文件，以及频道和轮次标识、时间、状态、预设的简短进度说明 |
| ntfy.sh（主动启用后） | 加密的完成信号。服务能够看到连接 IP、发送时间和一个由密钥派生的频道名 |

Mac 在本机把活动归类为“正在运行或核对测试”等预设说明。原始聊天正文、命令输出和配对密钥都不会发往 ntfy.sh。配对文件中的密钥可供拥有该文件的人读取，请将同步目录保存在自己的私人空间。

## 开发与验证

Windows 窗体和动画代码在 `runtime/`，发布用角色帧在 `assets/`，Mac 同步器在 `mac/`。桌宠自检可随构建运行。下面的 Python 测试只用临时生成的配对和会话数据；其中协议测试需要在测试环境安装 `cryptography`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -SelfTest
python -B -m unittest discover -s mac -p "test_*.py"
python -B -m unittest discover -s tests -p "test_*.py"
```

## 许可证

项目源代码（包括动画播放程序和 Codex 配对工具）采用 [MIT 许可证](LICENSE)。保留版权声明和许可证文本，即可使用、修改、分发代码，也可以商用。

你可以下载官方便携包，也可以从源码构建，在自己的设备上使用带有原配立绘和动画的绮白。如果想把这些素材用到其他项目、修改或单独发布素材，或分发包含这些素材的构建版本，无论是否商用，都需要事先取得 **Al111vin** 的单独许可。[美术素材授权说明与申请方式](ARTWORK.md)

绮白是独立的社区桌宠项目，与 OpenAI 无隶属关系。
