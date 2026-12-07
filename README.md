# Microsoft Office Keyboard (RT9450) on Windows 10 / 11

Makes the **scroll wheel** and the **extra keys** of the old **Microsoft Office Keyboard** work again on modern Windows. That includes Cut/Copy/Paste, Undo/Redo, the application switcher, Word/Excel/Calendar, the F-Lock functions and the = ( ) keys above the number pad.

**IntelliType Pro** doesn't support this keyboard on current Windows, and neither does **Microsoft Mouse and Keyboard Center**. Without them, Windows ignores the wheel and most of the special keys. This is a small, driver-free tray program that replaces them.

- Keyboard: Microsoft Office Keyboard, model **RT9450**, USB `VID_045E&PID_0048`
- Tested on Windows 10 22H2. It uses only standard Windows APIs, so it should also work on Windows 11.
- No driver, no admin rights, no install. One `.exe` and one settings file.

## What works

| Control | Default action |
|---|---|
| Scroll wheel | Mouse-wheel scrolling, faster when spun quickly |
| Cut / Copy / Paste / Undo / Redo | Ctrl+X / C / V / Z / Y |
| Application switcher (next / previous) | Alt+Tab / Alt+Shift+Tab |
| Word, Excel | Start Word, Excel |
| Calendar | Outlook calendar |
| My Documents | Documents folder |
| Log Off | Locks the PC (safer than logging off) |
| F-Lock off: Help, New, Open, Close, Save, Print, Spell | F1, Ctrl+N, Ctrl+O, Ctrl+W, Ctrl+S, Ctrl+P, F7 |
| F-Lock off: Reply, Forward, Send | Outlook: Ctrl+R, Ctrl+F, Alt+S |
| F-Lock off: F2 "Office Home" | Opens the Microsoft 365 (Office) app |
| F-Lock off: F3 "Task Pane" / "Aufgabenbereich" | Ctrl+F1 |
| `=` `(` `)` above the number pad | Type `=` `(` `)` (independent of the keyboard layout) |

Windows already handles Back, Forward, Web/Home, Mail, Calculator, Mute, Volume, Standby and the extra Backspace key, so the program leaves them alone. Every action can be changed.

## Build

There's no download. You build the `.exe` yourself with the C# compiler that is part of the .NET Framework 4 on every Windows 10/11 PC, so you don't need Visual Studio. Put this folder somewhere permanent (e.g. `C:\Tools\ms-office-keyboard`), then run `build.cmd`, or:

```powershell
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe -nologo -platform:x64 -target:winexe -out:OfficeKeyboard.exe OfficeKeyboard.cs
```

Start `OfficeKeyboard.exe`. A grey keyboard icon appears in the tray. Right-click it for *Edit settings*, *Reload settings*, *Open log* and *Exit*.

## Autostart

Run these in PowerShell **from the folder that contains `OfficeKeyboard.exe`**.

Add to Autostart:

```powershell
Set-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'OfficeKeyboard' -Value "`"$PWD\OfficeKeyboard.exe`""
```

Remove from Autostart:

```powershell
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'OfficeKeyboard'
```

## Settings

On first start the program creates `OfficeKeyboard.ini` next to the `.exe`. Double-click the tray icon to edit it. Changes apply as soon as you save.

```ini
WheelStep   = 120          # 120 = one mouse-wheel notch (3 lines in most apps)
WheelAccel  = 1, 1, 2, 3   # multiplier by spin speed, slow ... fast
WheelInvert = false
LogKeys     = false        # true = log every special-key press

Copy        = keys ctrl+c
Word        = run winword
LogOff      = lock
OpenParen   = text (
Mail        = none         # leave it to Windows
```

| Action | Meaning |
|---|---|
| `keys <combo>` | Press a key combination: `ctrl`, `alt`, `shift`, `win`, `a`–`z`, `0`–`9`, `F1`–`F24`, `Tab`, `Delete`, … |
| `run <program or URL> [args]` | Start a program, open a file, folder or URL |
| `text <characters>` | Type the characters |
| `lock` | Lock the PC |
| `none` | Do nothing |

Key names: `Cut Copy Paste Undo Redo NextApp PreviousApp Back Forward Word Excel WebHome Mail Calendar MyDocuments Calculator LogOff Mute VolumeDown VolumeUp Help OfficeHome TaskPane New Open Close Reply ForwardMail Send Spell Save Print Equals OpenParen CloseParen`. You can also give a raw HID usage like `0C:021A`. If you press a key that has no action, its name is written to `OfficeKeyboard.log`.

## How it works

The keyboard is a USB composite device. Its normal keys use the standard keyboard interface, which Windows handles as usual. The special keys and the wheel come in on a second **HID consumer-control** collection:

- Most special keys send standard HID consumer usages (AC Cut, AC Undo, AL Word Processor, …). Windows only acts on a few of them.
- The **scroll wheel** sends a vendor-specific value (usage page `0xFF00`, usage `0xFF01`). The low 5 bits are a signed step (+1 up, −1 down), and the top 3 bits say how fast the wheel is turning. Windows ignores this value completely, so the wheel does nothing.
- The `=` `(` `)` keys are bits in another vendor value (`0xFF00:0xFF00`).

`OfficeKeyboard.exe` registers for **Raw Input** on that consumer-control collection only, and only for reports from `VID_045E&PID_0048`. It decodes the reports with the Windows HID parser and runs the configured action with `SendInput`. It never sees normal typing. Plugging the keyboard in and out works without restarting the program.

**Limitation:** Windows doesn't let a normal program send keystrokes to programs running as administrator. Shortcuts therefore don't reach elevated windows unless you start `OfficeKeyboard.exe` as administrator too.

*Keywords: Microsoft Office Keyboard, MS Office Keyboard, RT9450, scroll wheel not working, Windows 10, Windows 11, IntelliType Pro replacement, Mouse and Keyboard Center not supported, Application Switcher, Cut Copy Paste keys, F-Lock keys, Office Home, Task Pane, VID_045E PID_0048, HID consumer control.*
