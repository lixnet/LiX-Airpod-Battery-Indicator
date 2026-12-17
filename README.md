# LiX Airpod Battery Indicator

A tiny Windows tray app that shows the battery level of your **AirPods Max**, which Windows itself does not display.

No ads, no install, no network access, no driver. One small `.exe` of about 12 KB.

## What it shows

A round badge in the notification area with the battery percentage:

| Badge | Meaning |
|---|---|
| Green | above 40 % |
| Orange | 40 % or less |
| Red | 20 % or less |
| Blue | charging |
| Grey `-` | no signal from the headset for 2 minutes |

Hover the badge for details, e.g. `AirPods Max: 80 % charging (seen 12:16)`. Right-click → **Quit** to close it.

## Reconnect to PC

AirPods switch to whichever device asks last, so after using them with an iPhone they stay there. Right-click the badge → **Reconnect to PC** brings them back to Windows, the same way the **Connect** button in Windows sound or Bluetooth settings does. A notification tells you whether it worked within about 15 seconds. The item is greyed out while the headset is already connected to the PC.

It sends the one-shot reconnect request of the Windows Bluetooth audio driver (`KSPROPSETID_BtAudio`, `KSPROPERTY_ONESHOT_RECONNECT` in `ksmedia.h`) to every AirPods Max audio endpoint paired with the PC. No admin rights needed. The headset must already be paired with the PC.

The level is shown in **10 % steps**. That is all the headset broadcasts in clear; the exact value is encrypted by Apple.

## How it works

AirPods constantly broadcast a small Bluetooth Low Energy advertisement (Apple manufacturer data, "proximity pairing" message, type `0x07`). It carries the model, the battery level and the charging state. The app listens for these packets with the built-in Windows Bluetooth API and decodes them:

| Byte | Content |
|---|---|
| 0–2 | `07 19 01`: proximity pairing message |
| 3–4 | model: `0A 20` AirPods Max, `1F 20` AirPods Max (USB-C) |
| 6, low nibble | battery in tens of percent (`0`–`10`, `F` = unknown) |
| 7, bit `0x10` | charging (`0x90` plugged in, `0x80` unplugged, as observed) |

If several AirPods Max are around, the strongest signal wins. The app restarts listening on its own after sleep or if Bluetooth was not ready at logon.

Tested on Windows 11 with Lightning AirPods Max. The USB-C model ID comes from public decoders and has not been tested.

## Build

No SDK or package needed beyond what ships with Windows plus the .NET Framework 4.8 reference assemblies (installed with Visual Studio Build Tools or the .NET Framework 4.8 Developer Pack):

```bat
build.cmd
```

This produces `LiXAirpodBatteryIndicator.exe` next to the source.

| File | Content |
|---|---|
| `LiXAirpodBatteryIndicator.cs` | tray badge, Bluetooth LE listening and decoding |
| `BtReconnect.cs` | "Reconnect to PC" through the Windows audio and Bluetooth driver APIs |

## Start with Windows

Press `Win+R`, type `shell:startup`, and put a shortcut to `LiXAirpodBatteryIndicator.exe` in that folder.

## Troubleshooting

Errors are written to `LiXAirpodBatteryIndicator.log` next to the exe.
