# Codex desktop Pet setup and pairing

**English** · [简体中文](INSTALL.md) · [English README](../README.md)

This guide installs Qibai on Windows. If you also run Codex on a Mac, you can pair a chat and have her wave when a turn finishes.

[Download Qibai for Windows (.zip)](https://github.com/Al111vin/Codex-desktop-Pet/releases/latest/download/Qibai-Windows.zip) · [Connect a chat running on your Mac](#pair-codex)

## 1. Start Qibai on Windows

1. Download `Qibai-Windows.zip` using the link above. Windows 10 or 11 with .NET Framework 4.8 is recommended.
2. Extract the entire ZIP into a folder and double-click `Qibai.exe`.
3. Hover over Qibai to reveal two buttons at her feet. Click the left one to open Codex. Click the white outlined arrow to open or close the task panel (up to open, down to close). A brief hover over Qibai also opens the panel. Move away for about half a second to hide the controls. The working bubble above her stays visible while a task runs.
4. To switch the menus to English, right-click her and choose **语言 / Language → English**. If you hide her in the system tray, click her tray icon to bring her back.

**For Windows only, setup is complete.** If you use Codex on this PC, Qibai reads its local activity records automatically. Open the task panel to see your remaining 5-hour and weekly allowances when the signed-in Codex app provides them. You can also use Qibai on her own.

To change the accent, right-click Qibai and choose **Theme color → Custom color…**. Pick a color and confirm. The button outline, Working indicator, and usage bars update together. The choice is saved on this PC. Use **Theme color → Restore default** to return to purple.

**Give your pet a name.** Right-click Qibai, choose **Rename pet…**, type the name, and click **Save**. The task panel, right-click menu, and system tray update immediately. The name is stored on this PC and survives restarts and menu language changes. Choose **Restore default** in the same dialog, or clear the field and save, to return to **Qibai** in English and **绮白** in Chinese.

### Optional · Start with Codex

This option is **off by default**. To turn it on, right-click Qibai and select **Start with Codex**. The next time you launch the installed Codex desktop app from the Windows Start menu or its pinned taskbar shortcut, Qibai will start too. If you only use the Codex CLI, open `Qibai.exe` yourself.

To turn it off, right-click Qibai and clear **Start with Codex**. If you move the portable folder while the option is enabled, quit Qibai, launch `Qibai.exe` from the new folder and enable **Start with Codex** there to update the saved path.

<details>
<summary>Build from a source checkout</summary>

Open PowerShell in the folder containing `README.md` and run the following commands. The build uses the Windows .NET Framework compiler and includes all the artwork.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -SelfTest
.\build\Qibai.exe
```

</details>

<a name="pair-codex" id="pair-codex"></a>

## 2. Mac · Find the chat you want to follow

For cross-device notifications, sign in to the **same personal OneDrive account** on both computers and let it sync. Qibai runs on Windows. The Mac runs a small background service for one Codex chat of your choice. You need a signed-in macOS desktop session, Python 3.9 or later, and a chat that runs on this Mac. The service uses the Python standard library and the encryption library built into macOS.

Extract the same ZIP or source checkout on the Mac. Open Terminal in the extracted folder that contains the `mac` directory. Complete at least one turn in the chat you want, then run:

```sh
python3 --version
python3 mac/qibai_bridge.py --list-channels
```

Find your chat in the list. Copy just the UUID in the first column. A title appears next to it when available. The list appears only in your terminal. If you keep Codex data in a custom location, append `--codex-home "/path/to/your/Codex/data"` to both the listing command and the install command in step 4.

## 3. Windows · Pair that chat

Open PowerShell in the extracted Windows folder containing `scripts`. Run the commands below and paste the UUID from the Mac at the prompt. Replace `My project` with the label you want for this **chat** in the task panel.

```powershell
$channel = Read-Host 'Paste the UUID of your Mac chat'
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\setup-channel.ps1 -ThreadId $channel -DisplayName "My project"
```

This creates a random pairing key for the chat. Repeating the setup for the same chat reuses its key. Progress syncs through personal OneDrive, and the two devices can communicate directly when reachable on the same local network.

**Optional faster alerts across networks.** To receive prompt completion alerts when the Mac and PC are on different networks, run the following in the same PowerShell window. It opts this chat into an end-to-end encrypted relay through ntfy.sh. The relay receives an encrypted completion signal and sees connection IPs, message timing and a key-derived topic. Progress descriptions continue to sync through your personal OneDrive. Keep the pairing folder private.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\setup-channel.ps1 -ThreadId $channel -DisplayName "My project" -EnableRelay
```

If automatic OneDrive detection fails, append `-OneDriveRoot "D:\path\to\personal OneDrive"` to the setup command, using your actual local sync folder. Wait for `Qibai/channels/<UUID>/` to appear in OneDrive on the Mac. On Windows, right-click Qibai, choose **Quit** (`退出桌宠`) and launch her again to load the new settings.

## 4. Mac · Start the background service

Back in Terminal, run this command after replacing the quoted placeholder with the **same UUID** you paired on Windows:

```sh
python3 mac/qibai_bridge.py --install --thread-id 'PASTE-YOUR-CHAT-UUID-HERE'
```

If you need to specify your personal OneDrive folder, append `--onedrive "$HOME/Library/CloudStorage/OneDrive-Personal"`, adjusting the path for your Mac. The installer imports the pairing into your private user folder and installs a LaunchAgent that starts at login. You can close Terminal once installation succeeds.

Check the selected chat and service state with:

```sh
python3 mac/qibai_bridge.py --status
```

The Mac helper currently prints its status in Chinese. `后台服务：已加载` means the service is loaded. `本机所选频道` is the selected UUID. If you enabled the relay, look for `最近记录的公网中继：已启用` after the service starts.

## 5. Test a completion alert

1. On Windows, hover over Qibai until the task panel opens and look for the display name you chose. Move the pointer away from her and the panel.
2. On the Mac, send a short request in that exact chat, such as “Reply with ‘Qibai is connected’.”
3. Watch the working bubble above Qibai. When the turn finishes, it clears and she waves. If she is hidden in the tray, she requests a Windows notification.

The first sync establishes a baseline for earlier tasks. Each new completion triggers one alert, even if two connections deliver it. If a device sleeps or loses its connection, completed turns can catch up once OneDrive syncs again. The source label in the panel shows the most recent update, so a later OneDrive update can change it after a fast alert.

## Change chats, turn off the relay or uninstall

| What you want to do | Steps |
| --- | --- |
| Follow a different chat | Repeat steps 3 and 4 with the new UUID and restart Qibai. Windows follows one Mac chat at a time. Each chat has its own pairing key and notification history. |
| Enable the relay later | Rerun Windows setup for the chat with `-EnableRelay`. Once OneDrive has synced, run `python3 mac/qibai_bridge.py --enable-relay` on the Mac. |
| Turn off the relay | Rerun the Windows setup command with `-DisableRelay`. On the Mac, run `python3 mac/qibai_bridge.py --disable-relay`. The Mac setting also works offline. You can still sync through OneDrive or your local network. |
| Remove the Mac service | Run `python3 mac/qibai_bridge.py --uninstall` on the Mac to stop it and remove the login service. If you have moved the downloaded files, use `"$HOME/Library/Application Support/Qibai Desktop Pet/qibai_bridge.py"` as the script path. |
| Keep just the Windows pet | Quit Qibai, move `%LOCALAPPDATA%\QibaiPet\channel.json` out of that folder, then relaunch her. |
| Remove the Windows pet | If **Start with Codex** is checked, clear it first so Windows removes Qibai’s launch task. Quit Qibai and delete the extracted portable folder. |
| Remove all pairing and settings data | After uninstalling the Mac service and quitting Qibai, you can delete `%LOCALAPPDATA%\QibaiPet` on Windows, `~/Library/Application Support/Qibai Desktop Pet` on the Mac and `Qibai/channels/<UUID>` in personal OneDrive. Deleting the OneDrive folder removes the synced pairing on both devices. You will need to pair again if you reinstall. |

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| The Windows panel has no Mac chat | Check that the Windows setup script completed successfully. Use **Quit** and reopen the app so it reloads the configuration. |
| The Mac installer cannot find the pairing | Check the UUID and personal OneDrive account on both devices. Wait until the channel folder has synced and is readable locally on the Mac. |
| The chat is listed but progress stays still | On the Mac, run `python3 mac/qibai_bridge.py --status` and check the UUID and service state. Start a turn in the selected chat. |
| Only OneDrive updates appear and alerts take a while | For faster cross-network alerts, check that the relay is enabled on both devices and each can reach ntfy.sh over HTTPS. Both devices must be online and Qibai must be running. |
| Windows hides tray notifications | Click the tray icon to show Qibai and test again. Check Windows notification permissions and Do Not Disturb. |
| Activity stops after a Codex update | Qibai reads local Codex logs and indexes. When reporting a problem, include your OS version, reproduction steps and a redacted error description. Keep chat transcripts, pairing files and keys private. |
