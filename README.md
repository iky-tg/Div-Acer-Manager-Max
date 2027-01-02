> [!NOTE]
> **This is a modified (unofficial) version of [Div Acer Manager Max](https://github.com/PXDiv/Div-Acer-Manager-Max) (DAMX) by PXDiv, for the Acer Nitro V 16 AI (ANV16-42).**
> It is not the original software and is not supported by its author. Please report problems with this fork [here](https://github.com/iky-tg/Div-Acer-Manager-Max/issues), not on the original project. For any other model, use the [official version](https://github.com/PXDiv/Div-Acer-Manager-Max/releases).

## What this fork adds

Current version: **1.1.0-anv16-42.11**, based on DAMX **1.1.0-pre**.

On the ANV16-42:

- **Model detected** without forcing `nitro_v4`.
- **English or French**: the window, the messages and the tray icon follow the language of your system.
- **Graphical installer**: `DAMX-Installer` installs, updates, repairs or uninstalls DAMX without a terminal, in English or French. After the installation, "Manage DAMX" in the applications menu opens the same window. The new driver is built before the old version is removed: if the build fails, DAMX keeps working.
- **NitroSense button**: opens DAMX. A switch in DAMX (System Settings) turns it on or off, and "Manage DAMX" can set it up again or remove it.
- **Mode key**: changes the thermal profile, and DAMX follows it.
- **Thermal profile kept** after a reboot.
- **Keyboard backlight options**: turn it off, turn it off on battery, or turn it on only during a time slot you choose. The 30 second timeout can also be disabled during a time slot. These options work with the DAMX window closed.
- **Battery calibration**: ends by itself, with a notification. The 80% charge limit is paused during the calibration, then restored. Battery Controls shows the date of the last calibration that went to its end. Keep the charger plugged in, do not suspend the laptop and do not play games meanwhile.
- **Frame rate limit**: one limit for all Vulkan games (Steam with Proton, Lutris, native), with nothing to set in Steam. It can be fixed, or automatic: Auto looks for the highest frame rate that the charger can sustain, and remembers it for each game and thermal profile. Off by default, in Power & Performance or in the menu of the tray icon. OpenGL games and Flatpak versions of Steam or Lutris are not covered.
- **Thermal profile for each game**: DAMX switches to the profile you chose when the game starts, and back when it is closed, even with the DAMX window closed. Auto looks for the quietest profile that holds the frame rate limit (60 FPS without a limit), and remembers it for each game. Under Detected Games in Power & Performance, for the same games as the frame rate limit, once you have chosen a limit at least once. On battery, only Auto and Balanced apply.
- **System tray icon**: shows the active thermal profile, with the colour of the mode key, and changes it from its menu. It can start with your session, without the window (off by default), and warns you when the Acer driver is not active. Closing the window keeps the icon; "Quit" in its menu ends DAMX. A switch in System Settings hides the icon.
- **Boot logo switch**: a check box shows or hides your custom boot logo. The LCD override and boot animation options, which do nothing on this model, are hidden.
- **Boot logo preview**: the current logo, yours or Acer's, shows next to its settings.
- **GIF warning**: some Acer owners report a PC stuck on the logo at power-on after setting a GIF. DAMX warns you first and can convert the GIF to a still JPEG.

## Install this fork

1. Remove any `nitro_v4` setting you added in `/etc/modprobe.d/`.
2. Download the `DAMX-…-anv16-42….tar.xz` file from the [releases of this fork](https://github.com/iky-tg/Div-Acer-Manager-Max/releases) and extract it, in a folder whose path has no spaces.
3. Open `DAMX-Installer` in the extracted folder (choose "Run" if asked) and follow the window. It needs GTK 3 for Python, already present on Linux Mint.
4. Press the NitroSense button when asked.

You can then delete the extracted folder: "Manage DAMX", in the applications menu, repairs or uninstalls DAMX. To update, do the same with the archive of the new version.

In a terminal instead, run the command below in the extracted folder (choose 4 to update):

```bash
sudo ./setup.sh
```

Tested on one ANV16-42 with Linux Mint 22.3, kernel 7.0.0-56 and Secure Boot off. The frame rate limit was tried with Microsoft Flight Simulator 2020 and 2024, not yet with Lutris or native games. The profile for each game was tried with Flight Simulator 2024 only. The date of the last calibration has only been tested in a simulation. The Secure Boot screen of the installer has never been tried on a real computer. Not tested on other distributions, or with tuned (Fedora). The driver does not build on kernel 6.8.

Sources: [app](https://github.com/iky-tg/Div-Acer-Manager-Max/tree/release-anv16-42), [driver](https://github.com/iky-tg/Div-Linuwu-Sense/tree/release-anv16-42).

## About this fork

I am not an experienced developer: these changes were written with the help of Claude (an AI assistant), then tested on my own laptop.
All credit for DAMX itself goes to its author, PXDiv, and to the developers of the Linuwu Sense drivers. The original license (GPL-3.0) applies.

---

> [!IMPORTANT]
> Everything below is the original DAMX README. Its download links and installation guide are for the **official version**, not this fork.

<p align="center">
  <img src="https://github.com/user-attachments/assets/6d383e82-8221-438b-9d6d-a19e998fcc59" alt="icon" width="80" style="vertical-align: middle;">
</p>

<h1 align="center">
  Div Acer Manager Max
</h1>

**Div Acer Manager Max** is a feature-rich Linux GUI utility for Acer laptops powered by the incredible [Linuwu Sense](https://github.com/0x7375646F/Linuwu-Sense) drivers. It replicates and expands on Acer’s NitroSense and PredatorSense capabilities on Linux with full fan control, performance modes, battery optimization, backlight settings, and more — all wrapped in a modern Avalonia-based UI.

> [!CAUTION]
> Project is under passive development.

![Title Image](https://github.com/user-attachments/assets/a60898a6-a2b8-432e-b5a2-8d0a45c63484)

<h4 align="center">
⭐ Please star this repository to show support. It motivates me to make the project better for everyone
</h4>  

## ✨ Features

### ✅ Fully Implemented

* 🔋 **Performance / Thermal Profiles**
  Eco, Silent, Balanced, Performance, Turbo — automatically adjusted based on AC/battery status
  (e.g., Turbo hidden when on battery or unsupported)

* 🌡 **Fan Control**
  Manual and Auto fan speed modes
  Manual disabled automatically when in Quiet profile

* 💡 **LCD Override Setting**
  Direct control over LCD power behavior

* 🎨 **Keyboard Backlight Timeout Control**
  Customize the keyboard backlight timeout

* 🔊 **Boot Animation and Sound Toggle**
  Enable/disable Acer's startup animations and sounds

* 🖼️ **Custom Boot Logo**
  Set your own JPEG or GIF as the logo the firmware shows at power-on, or restore Acer's. It is copied to `\EFI\OEM\AcerLogo.gif` (or `.jpg`) on the EFI system partition, as the Windows app does, and shows while the boot animation is on

* 💻 **Live System Info Display**
  Shows real-time performance profile, fan settings, calibration state, and more

* 🧠 **Smart Daemon (Low Resource Use)**

  * Auto-detects feature support per device
  * Communicates with GUI in real-time
  * Lightweight: uses \~10MB RAM
  * Can run **independently** of GUI
  * Recursive restart to fix software issues similar to those on Windows

* 🖥️ **Modern GUI**

  * Avalonia-based, clean and responsive
  * Realtime Monitoring with Dashboard and accurate Tempreature Readings
  * Dynamic UI hides unsupported features
  * Real-time feedback from daemon

## 🧭 Compatibility

Check your device's compatibility here: [Compatibility List](https://github.com/PXDiv/Div-Acer-Manager-Max/blob/main/Compatibility.md)

> Even if not here, DAMX will still work on most devices. Please file a issue on Linuwu-sense page (it will be ignored here)

## 🖥️ DAMX Installation Guide

1. Download the latest release from the **[Releases](https://github.com/PXDiv/Div-Acer-Manager-Max/releases)** section.

2. Extract the downloaded package.

3. Make the `setup.sh` script executable:

   ```bash
   chmod +x setup.sh
   ```

4. Run the script:

   * Right-click the setup file and choose **“Run in Terminal”**,
     or open a terminal in the folder and run:

     ```bash
     ./setup.sh
     ```

5. When prompted, choose an option from the menu:

   * `1` → Install
   * `2` → Install without Drivers
   * `3` → Uninstall
   * `4` → Reinstall/Update

6. Reboot your system after the installation completes.

✅ That’s it—you’re all set!

## 🔘 Nitro / PredatorSense Button

During setup you can bind your laptop's dedicated button (the **N** key on
Nitros, the **PredatorSense** key on Predators) to open DAMX. Both are the
same button as far as the EC is concerned — it sends scancode `0xf5`, which
the kernel maps to keycode `425` on most models. Some models carry a udev
hwdb quirk that remaps it to `prog1` (`148`) instead, which is why setup
captures the code from an actual press rather than assuming one.

Confirmed so far: Nitro ANV16S-41, Predator PHN16S-71 (both `425`).

**Note for keyd/kmonad users:** key remappers grab the keyboard exclusively,
so the detection service never sees the button. Bind the key in the
remapper's config instead (after keyd it typically surfaces as `f16` /
`XF86Launch7`).

## 🖥️ Troubleshooting

You can check the logs at /var/log/DAMX_Daemon_Log.log

If you get UNKNOWN as Laptop type, try restarting (it happens sometimes)
But if it still happens that might mean the Drivers Installation failed, Make sure you have the appropriate kernel headers to compile the drivers.

Also, check out the [FAQ page](https://github.com/PXDiv/Div-Acer-Manager-Max/blob/main/FAQ.md) before opening any issues.

Please open a new issue or discussion and include the logs to get support and help the project grow if you need any info, report a bug or just give ideas for the future versions of DAMX

## Screenshots

![image](https://github.com/user-attachments/assets/10d44e8c-14e4-4441-b60c-538af1840cf6)
![image](https://github.com/user-attachments/assets/89217b26-b94c-4c78-8fe8-3de2b22a7095)
![image](https://github.com/user-attachments/assets/72a7b944-5efc-4520-83b6-88069fc05723)
![image](https://github.com/user-attachments/assets/f9a9d663-70c6-482e-a0c4-15a4ea08a8d2)

## ❤️ Powered by Linuwu

The custom drivers for this project [Div-Linuwu Sense project](https://github.com/PXDiv/Div-Linuwu-Sense) is built entirely on top of the [Linuwu Sense](https://github.com/0x7375646F/Linuwu-Sense) drivers — huge thanks to their developers for enabling hardware-level access on Acer laptops.

## 🤝 Contributing

* Report bugs or request features via GitHub Issues
* Submit pull requests to improve code or UI
* Help test on different Acer laptop models

## 📄 License

This project is licensed under the **GNU General Public License v3.0**.  
See the [LICENSE](LICENSE) file for details.
