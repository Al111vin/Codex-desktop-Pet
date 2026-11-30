# Codex desktop Pet 安装与配对

**简体中文** · [English](INSTALL.en.md) · [中文项目介绍](../README.zh-CN.md)

**[下载 Windows 便携包](https://github.com/Al111vin/Codex-desktop-Pet/releases/latest/download/Qibai-Windows.zip)**。只想使用桌宠或查看 Windows 本机的 Codex 活动，完成第 1 步即可。要让绮白在 Mac 上选定的聊天完成任务时提醒你，请从[查找聊天并配对](#pair-codex)继续。

## 1. 在 Windows 上启动桌宠

推荐使用 Windows 10 或 11、.NET Framework 4.8。先把下载的文件解压到一个普通文件夹。

- 如果拿到的是 **`Qibai-Windows.zip`**，在解压后的文件夹里双击 `Qibai.exe` 即可。
- **拿到的是仓库源码**：在含 `README.md` 的文件夹打开 PowerShell，运行下面的命令。编译成功后，启动 `build\Qibai.exe`。不需要安装 Python 或下载角色素材。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -SelfTest
.\build\Qibai.exe
```

鼠标移到绮白身上，脚下会出现两个按钮。左边打开 Codex。点击右边的白底描边箭头，朝上时展开任务面板，朝下时收起。鼠标在绮白身上稍停也会展开面板，移开约半秒后控件收起。任务进行时，头顶的工作提示仍会显示。

你也可以摸摸她的头，或按住她拖到桌面另一边。隐藏到托盘后，单击系统托盘里的绮白图标即可恢复。如果只使用桌宠互动或本机 Codex 提醒，安装到这里就完成了。本机任务活动来自 Codex 的本地记录。展开任务面板即可查看已登录的 Codex 提供的 5 小时和每周剩余额度。

要换主题色，右键绮白，选择 **主题颜色 → 自定义颜色…**，选好颜色后确认。箭头按钮的描边、处理中的任务状态和额度条会一起换色。选择会保存在这台电脑上，想换回紫色时点 **主题颜色 → 恢复默认颜色**。

**给桌宠取名。** 右键绮白，选择 **更改名字…**，输入喜欢的名字并点 **保存**。任务面板、右键菜单和系统托盘会立即显示新名字。名字只保存在这台电脑上，重启或切换菜单语言后也会保留。在同一窗口点 **恢复默认**，或清空后保存，中文界面会显示「绮白」，英文界面会显示「Qibai」。

### 可选 · 随 Codex 启动

这个选项**默认关闭**。右键绮白，勾选 **随 Codex 启动**。下次从 Windows 开始菜单或任务栏上的快捷方式启动已安装的 Codex 桌面应用，绮白也会启动。只用 Codex 命令行时，可以手动打开 `Qibai.exe`。

要关闭联动，右键绮白，取消勾选 **随 Codex 启动**。如果启用后要移动便携包文件夹，请先退出绮白，移动后从新位置打开 `Qibai.exe`，再勾选 **随 Codex 启动**，以更新启动路径。

<a name="pair-codex" id="pair-codex"></a>

## 2. 在 Mac 上找到自己的聊天

跨设备配对需要两台电脑登录**同一个个人 OneDrive**。Windows 负责显示绮白，Mac 负责读取你选择的那一条 Codex 聊天。Mac 需要已登录的图形桌面会话和 Python 3.9 或更新版本。后台程序仅使用 Python 标准库和 macOS 自带的加密库。

把同一份项目源码或便携包解压到 Mac。在含 `mac/` 的文件夹打开终端。先在想连接的 Codex 聊天里完成至少一轮对话，再运行：

```sh
python3 --version
python3 mac/qibai_bridge.py --list-channels
```

从列表中找到目标聊天，复制这一行**第一列的 UUID**。列表只显示在本机终端。若 Codex 数据保存在自定义目录，给列出频道和后面的安装命令都加上 `--codex-home "/实际的 Codex 数据目录"`。需要连接的是在这台 Mac 上实际运行并保存记录的聊天。

## 3. 在 Windows 上配对

在 Windows 的解压目录打开 PowerShell，运行以下命令，按提示粘贴刚才的 UUID。把 `我的项目` 换成你想在任务面板里给**这条聊天**显示的名称。

```powershell
$channel = Read-Host '粘贴 Mac 聊天的 UUID'
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\setup-channel.ps1 -ThreadId $channel -DisplayName "我的项目"
```

脚本会生成这个频道自己的随机配对密钥。同频道再次运行会复用密钥。第一次配对时，默认使用 OneDrive 和可用的局域网直连。

**如果希望带着 Windows 电脑出门时也能很快收到完成提醒**，在同一 PowerShell 窗口运行下面这行，明确启用 ntfy.sh 加密中继。个人 OneDrive 继续同步状态和预设进度说明。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\setup-channel.ps1 -ThreadId $channel -DisplayName "我的项目" -EnableRelay
```

程序会自动寻找个人 OneDrive。若提示找不到目录，在命令末尾加 `-OneDriveRoot "D:\实际的个人 OneDrive 目录"`。选个人盘根目录。等待 OneDrive 把 `Qibai/channels/<UUID>/` 同步到 Mac，再继续。已经打开桌宠的话，从右键菜单选择**退出桌宠**，重新启动；隐藏到托盘仍然是同一个进程。

## 4. 在 Mac 上启用后台同步

回到第 2 步的 Mac 终端，把下面引号里的文字替换为同一个 UUID，再运行这条命令。安装器在当前用户下登记配对，并安装一个登录后自动运行的 LaunchAgent。

```sh
python3 mac/qibai_bridge.py --install --thread-id "在此粘贴聊天 UUID"
```

如果有多个 OneDrive 目录，给上面的安装命令加 `--onedrive "$HOME/Library/CloudStorage/OneDrive-Personal"`，按实际位置调整。安装器会把配对导入当前用户的私有目录，后续可以关闭终端。查看服务状态：

```sh
python3 mac/qibai_bridge.py --status
```

## 5. 试一次真正的完成提醒

1. 在 Windows 把鼠标停在绮白身上，等任务面板展开，找到刚设置的频道名。然后把鼠标移开绮白和面板。
2. 在 Mac 上打开选中的聊天，发一条容易完成的消息，例如“回复我一句：桌宠连接好了”。
3. 观察绮白头顶的工作提示。这一轮完成时，提示会消失，绮白会挥手。藏在托盘时，她会请求 Windows 显示通知。历史任务首次载入时会静默处理，多条通道收到同一完成事件也只提醒一次。

两台设备都在线、桌宠正在运行且中继已连通时，跨网完成提醒通常可比等 OneDrive 同步更快。网络中断、休眠或服务不可达时，OneDrive 的完成记录可在恢复同步后补上。局域网和中继的状态以任务面板**最近实际收到的更新来源**为准，后来的 OneDrive 心跳也可能刷新这个标签。

## 切换、关闭和卸载

- **换一个聊天**：用新 UUID 重做第 3、4 步并重启桌宠。Windows 同时显示一条所选的 Mac 聊天；每条聊天分别保存密钥和提醒记录。
- **后来想开启跨网提醒**：在 Windows 为该频道运行带 `-EnableRelay` 的配对命令，等个人 OneDrive 同步，再在 Mac 运行 `python3 mac/qibai_bridge.py --enable-relay`。
- **关闭跨网提醒**：在 Windows 将同一条命令中的 `-EnableRelay` 换成 `-DisableRelay`，并在 Mac 运行 `python3 mac/qibai_bridge.py --disable-relay`。Mac 本机的关闭开关在后台读不到 OneDrive 授权文件时也有效。局域网和 OneDrive 仍可用于同步。
- **停用 Mac 后台服务**：在 Mac 运行 `python3 mac/qibai_bridge.py --uninstall`。开机登录后也不会继续同步。如已移走下载目录，可用已安装脚本 `"$HOME/Library/Application Support/Qibai Desktop Pet/qibai_bridge.py"` 代替命令中的脚本路径。
- **Windows 只保留桌宠**。退出绮白，移走 `%LOCALAPPDATA%\QibaiPet\channel.json`，再启动绮白。
- **移除 Windows 桌宠**。如果已勾选 **随 Codex 启动**，先取消勾选，让 Windows 移除启动任务，然后退出绮白并删除解压的便携包文件夹。
- **彻底移除自己的数据**：卸载服务并退出桌宠后，可手动移除 Windows 的 `%LOCALAPPDATA%\QibaiPet`、Mac 的 `~/Library/Application Support/Qibai Desktop Pet`，以及个人 OneDrive 中对应的 `Qibai/channels/<UUID>`。最后一项会同步删除两端的配对文件，下次需要重新配对。

## 遇到问题

| 现象 | 检查方法 |
| --- | --- |
| Windows 面板里没有 Mac 频道 | 确认配对脚本已成功运行，退出并重新启动桌宠。 |
| Mac 安装时找不到配对 | 核对两端的 UUID 和个人 OneDrive 账号，等频道文件夹同步到 Mac 并可在本机读取。 |
| 面板有频道，但一直没有进度 | 在 Mac 运行 `--status`，核对所选 UUID 和服务状态；确认任务实际运行在该聊天。 |
| 只有 OneDrive 更新，跨网提醒慢 | 核对 Windows 已为该频道启用 `-EnableRelay`，Mac 已启用中继，两端能通过 HTTPS 访问 ntfy.sh。 |
| 藏在托盘时看不到系统通知 | 单击托盘图标恢复绮白再试一次，并检查 Windows 的通知设置和勿扰模式。 |
| Codex 更新后任务检测失效 | 同步程序读取本地 Codex 日志和索引格式。反馈时提供系统版本、操作步骤和脱敏后的错误类别；请保留聊天正文、配对文件和密钥在自己的设备上。 |
