# Codex desktop Pet

**English** · [简体中文](README.zh-CN.md)

Qibai is a white-haired dragon girl who lives on your Windows desktop. Hover over her for a hug, drag her to watch her fly, or let her wave when your Codex chat finishes a task.

**[Download Qibai for Windows](https://github.com/Al111vin/Codex-desktop-Pet/releases/latest/download/Qibai-Windows.zip)**

Extract the ZIP and double-click `Qibai.exe`. To switch the menus to English, right-click Qibai and choose **语言 / Language → English**.

To launch Qibai when you open the Codex desktop app on Windows, right-click her and select **Start with Codex**. This option is off by default.

**[Connect your own Codex chat on Mac](docs/INSTALL.en.md#pair-codex)**

Choose a chat on your Mac, pair it with Qibai on Windows, and try your first completion alert. If you use Codex on Windows, Qibai picks up local activity automatically.

<img src="docs/qibai-preview.webp" alt="Qibai blinks, smiles and opens her arms, then waves." width="300">

## Things to try

| On your desktop | What Qibai does |
| --- | --- |
| Leave her idle | Breathes gently, sways her tail, and occasionally blinks, tilts her head, straightens a sleeve, or flutters her wings |
| Hover over Qibai | She opens her arms for a hug. The toolbar appears at her feet right away, and the task panel opens after a brief pause |
| Move onto a button, panel, or menu | The controls stay open while you use them. Move away from Qibai and her controls and they close after about half a second |
| Leave Codex running in the background | The “Codex is working” bubble above Qibai stays visible while tasks run and clears when none are active. She can wave when a task finishes with the controls tucked away |
| Tap her head or a wing | Tilts her head and closes her eyes, or gives her wings a little flutter |
| Drag her, then let go | Flies facing you and settles back onto the desktop |
| Click either of the two buttons at her feet | The left button opens Codex. The white button with the colored outline shows an up arrow to open the task panel or a down arrow to close it |
| Check your remaining usage | Open the task panel to see the 5-hour and weekly allowances when Codex provides them |
| Right-click Qibai and choose **Rename pet…** | Enter a name and click **Save**. It appears in the task panel, right-click menu, and system tray. Choose **Restore default** in the same dialog to use Qibai again |
| Right-click Qibai and choose **Theme color → Custom color…** | Pick an accent for the arrow button’s outline, the Working indicator, and the usage bars. Qibai remembers your choice. Choose **Restore default** in the same menu to go back to purple |

You can also right-click Qibai to change her size or menu language, or hide her in the system tray.

## How Codex pairing works

**On Windows**, Qibai reads task activity from local Codex records when available. You can also use her as a standalone pet.

**Across Mac and Windows**, select one Codex chat that runs on your Mac. Both devices use the same personal OneDrive account for pairing and status updates. They can also connect directly on the same local network. For quicker completion alerts across different networks, you can opt in to an end-to-end encrypted relay through ntfy.sh. [Installation, pairing, first alert, and removal](docs/INSTALL.en.md)

## Where your data goes

| Location | Data |
| --- | --- |
| Windows | Pet settings, local Codex activity, the selected Mac chat, and a record of alerts already shown |
| Mac | The position last read in the selected chat, pairing settings, and relay delivery status |
| Your personal OneDrive | Pairing files, chat and turn IDs, timestamps, status, and short progress labels |
| ntfy.sh, if enabled | Encrypted completion signals. The service can see connection IP addresses, timing, and a topic name derived from the pairing key. |

The Mac maps activity to preset labels such as “running or checking tests” before syncing. Qibai keeps chat text and command output out of its updates. The pairing file in OneDrive contains the key, so keep that folder private.

## Build from source

On Windows, clone or extract the source and open PowerShell in the folder containing this README. The build uses the Windows .NET Framework compiler and bundles the included artwork.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
.\build\Qibai.exe
```

The Windows app and animations are in `runtime/`, the artwork is in `assets/`, and the Mac bridge is in `mac/`. The Python tests create temporary chats and pairing data. Install `cryptography` in your test environment for the protocol tests.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1 -SelfTest
python -B -m unittest discover -s mac -p "test_*.py"
python -B -m unittest discover -s tests -p "test_*.py"
```

## License

The source code, including the animation player and Codex pairing tools, is available under the [MIT License](LICENSE). You can use, modify, and distribute the code, including commercially, as long as you keep the copyright and license notices.

You can download, build, and run Qibai with her included artwork. To reuse her illustrations or animations in another project, modify or republish the artwork, or distribute a build containing it, get separate permission from **Al111vin** first. This applies to both commercial and noncommercial reuse. [Artwork terms and permission requests](ARTWORK.md)

Qibai is an independent community project with no affiliation with OpenAI.
