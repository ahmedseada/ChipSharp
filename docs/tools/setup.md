# Setting up the tools: `chipsharp setup`

ChipSharp turns a program into native code with tools it does not carry: LLVM's clang and ld.lld for the Arm and
RISC-V boards and the PC, Zig for the AVR boards, Espressif's LLVM for the Xtensa chips, SDCC for the Padauk and STM8
chips, and the boards' outside flashers (esptool, easypdkprog, ...; with `--with-fallback`, the outside tools
ChipSharp's own flashers replaced: avrdude, probe-rs, ...). `chipsharp setup -t <board>` downloads the ones a
board needs from their publishers and unpacks them into a folder of ChipSharp's own, where `chipsharp build` and
`chipsharp flash` find them. It runs no installer, changes no PATH and needs no administrator.

> [!NOTE]
> `chipsharp setup` comes with ChipSharp **0.2.0**, not yet released; a build from source has it
> ([Or build it from source](../../README.md#or-build-it-from-source)). ChipSharp 0.1.0, the version on nuget.org now,
> does not: with it, install the tools by hand, as [What you need](../../README.md#what-you-need) and each board's page
> say.

## A new PC in three steps

1. Install the [.NET 10 SDK](https://dot.net).
2. Install ChipSharp: `dotnet tool install -g ChipSharp` (a new terminal may be needed the first time, for the .NET
   tools folder to be on the PATH).
3. Install what your board needs: `chipsharp setup -t <board>`, the board's name as `chipsharp targets list` and
   [the chip tree](../../README.md#chips-and-boards) give it.

```powershell
dotnet tool install -g ChipSharp
chipsharp setup -t uno
```

Then `chipsharp build` and `chipsharp flash` work for that board. A board whose USB chip or programmer needs a driver
needs it too: setup names it but does not install it
([The drivers setup does not install](#the-drivers-setup-does-not-install)).

## Usage

```
chipsharp setup -t <board>                     installs what the board needs to build and flash
chipsharp setup -t <board> --check             only says where each tool is, or that it is missing
chipsharp setup --all                          every board's tools
chipsharp setup -t <board> --with-emulators    the emulators' tools too
chipsharp setup -t <board> --with-wifi         what a program that uses Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet builds with too (the ESP32 boards)
chipsharp setup -t <board> --with-fallback     the outside tool the board's own flasher replaced too (--flasher)
chipsharp setup -t <board> --tools-dir <dir>   installs into another folder
```

| Option | What it does |
|---|---|
| `-t <board>`, `--target <board>` | The board whose tools to install: any target name (`uno`, `pico`, `esp32-devkitc`, the chip `attiny85`, the PC's `host`). One of `-t` and `--all` is needed, not both |
| `--all` | Every target's tools together |
| `--check` | Downloads nothing and changes nothing: says where each tool is, or that it is missing, and what installing the missing ones would download ([Checking first](#checking-first)). Exit code 0 when every tool is there, 1 when one is missing |
| `--with-emulators` | Also the tools the repository's simulators and emulators run on: Arduino's AVR core (for the AVR boards: the two GPL bootloaders chipsim's bootloader scenarios run), Raspberry Pi's RP2350 boot ROM (for the RP2350 boards: chipsim boots their programs through it), Espressif's QEMU and Renode, for the boards that use them ([What each board needs](#what-each-board-needs-and-downloads)). chipsim itself, which runs the AVR and RP2 boards' programs, is built with ChipSharp |
| `--with-wifi` | Also what a program that uses Wifi, Ble, EspNow, ThreadNetwork, Zigbee or Ethernet builds with on a board that builds one as an ESP-IDF app (the ESP32, ESP32-S3, ESP32-C3, ESP32-C5 and ESP32-C6 boards, `wt32-eth01` and `olimex-esp32-poe` among them): ESP-IDF v6.1.1, its GCC, CMake, Ninja and a portable Python with the packages its build imports, about 0.8 GB ([What a program that uses Wifi builds with](#what-a-program-that-uses-wifi-builds-with)). Without it, `--check` says in one line what it would add |
| `--with-fallback` | Also the outside tools the board's own flasher replaced, its `"tools"`'s `"fallback"`: avrdude on the AVR boards (whose flasher is `avr-serial`, ChipSharp's own client of their bootloaders and of ArduinoISP), esptool on a board whose flasher is `esp-rom` (ChipSharp's own client of the ROM loader), micronucleus on the Digispark (whose flasher is `micronucleus-usb`, ChipSharp's own client of its bootloader), wlink on the CH32V003 boards (`wch-link`), probe-rs on the STM32 boards (`stlink`), stm8flash on the STM8S103 board (`stlink-swim`), easypdkprog on the Padauk boards but the PMS150G's (`easypdk-client`). `chipsharp flash --flasher <tool>` runs it in place of the board's own flasher. Without it, `--check` says in one line what it would add |
| `--tools-dir <folder>` | Installs into that folder instead of the [tools folder](#where-the-tools-go). `build` and `flash` look there only when `CHIPSHARP_TOOLS` names it; setup says so when it differs |
| `--manifest <file>` | The list of tools to download, instead of `setup\tools.json` next to `chipsharp.exe`: for trying a changed list |

For each tool the board needs, in turn:

1. **Installed by setup already**, the list's version from the list's download? Then it is not downloaded again.
2. **Found elsewhere?** Where `chipsharp build` or `chipsharp flash` would take it (its `CHIPSHARP_*` variable, the
   PATH, the folders it is usually in: [How ChipSharp finds a tool](#how-chipsharp-finds-a-tool)), it is left as it
   is, and setup says where. A copy found there is taken whatever its version.
3. **Otherwise** it is downloaded, checked and unpacked into the tools folder
   ([How a download is checked](#how-a-download-is-checked)), and setup checks that ChipSharp now finds it.

Then it lists the drivers the board's USB devices need. Run it again at any time: what is there is skipped. Ctrl+C
stops it: the tools installed by then stay, what was half done is deleted, and it says `stopped: chipsharp setup -t
uno was stopped (Ctrl+C); ...`. The exit code is 0 when every tool is there at the end, 1 when one is not, 130 after
Ctrl+C.

Two runs can go at once (two boards' setup in two terminals): each tool is installed by one of them. The other says
`another chipsharp setup is installing it; waiting for it to finish`, then takes the tool as installed; if the first run
failed or was stopped, it installs the tool itself.

Windows x64 and Linux x86-64: the list has the tools' downloads for both, but for `7zr`, which Linux does without
([On Linux](#on-linux) says what differs there). It has none for macOS or an Arm Linux yet.

## Checking first

`chipsharp setup -t <board> --check` downloads nothing and changes nothing. For each tool the board needs it says:

- **found**, and where: the program ChipSharp would run, marked as setup's (with its version) when it is in the tools
  folder, or with the variable that named it;
- **missing**, and why: where ChipSharp looked.

Then it says which tools `--with-fallback` and `--with-emulators` would add, lists the drivers the board needs with what Windows says of
each, and, when a tool is missing, how much installing the missing ones would download, in all and tool by tool. The
exit code is 0 when every tool is there and 1 when one is missing, so a script can test it. `--check --all` checks
every board's tools at once.

## Where the tools go

Into **`%LOCALAPPDATA%\ChipSharp\tools`** (`C:\Users\<you>\AppData\Local\ChipSharp\tools`), or the folder the
environment variable `CHIPSHARP_TOOLS` names, which `build` and `flash` read too; `--tools-dir` overrides both, for
setup alone.

- **Each tool in a folder of its own,** `<id>-<version>`: `llvm-23.1.6`, `zig-0.17.1`, `avrdude-8.3`. Its
  `installed.json` says what is there: the tool's id and version, the SHA-256 of its download, when it was installed,
  its program and the URL.
- **A newer version** (a newer ChipSharp lists one) goes into a folder of its own next to the old one, and ChipSharp
  takes the newer. Delete the old folder when you like.
- **While it installs**, a tool's downloads are kept in `.setup` inside the tools folder, and deleted once unpacked or
  when a step fails. Its `<id>-<version>.lock` there makes another run wait; it goes when the tool is installed.
- **To remove a tool**, delete its folder; to remove them all, the tools folder. Nothing else on the PC refers to them:
  no PATH entry, no registry key, no uninstaller.

## How a download is checked

- **https only.** An http, file or any other URL is refused before anything is read, and a redirect from https to
  http is not followed.
- **The SHA-256 is checked before anything is unpacked.** Each download's size and SHA-256 must be the ones the list
  gives; a download that differs is deleted, nothing is unpacked or installed, and the error gives both hashes. A tool
  made of two downloads (Espressif's QEMU) has both checked before either is unpacked. Each hash is the publisher's own
  where one is published, and pinned from one download where none is (micronucleus and easypdkprog):
  [The tools `chipsharp setup` installs](setup-tools.md) gives the source of each.
- **What unpacks what.** zip and tar.gz: .NET itself. tar.xz and 7z: 7-Zip's `7zr.exe`, a single program setup
  downloads first when a board's tools need it (LLVM, Espressif's LLVM, Espressif's QEMU). tar.bz2 and NSIS installers:
  the full 7-Zip, which setup unpacks from 7-Zip's own installer with `7zr` (for SDCC, stm8flash and mbedTLS). On Linux the
  system's own `xz` and `bzip2` undo those layers instead ([On Linux](#on-linux)).
- **Installers are never run.** SDCC comes as an NSIS installer and 7-Zip as a self-extracting one: 7-Zip reads their
  files out, and neither runs. One reason: SDCC's installer once replaced a user's whole PATH.
- **Nothing else changes.** No PATH, no registry, no administrator. Every file stays inside the tool's folder, and on
  Windows a link in a tar becomes a copy (Windows makes symbolic links for administrators only; on Linux it stays a
  link).
- **A stalled download** (nothing for 2 minutes) fails, saying so, and leaves nothing behind.

## The drivers setup does not install

A driver is not a set of files setup can unpack, so it names the ones a board needs instead. With each that has a USB
id, setup and `--check` say whether Windows has a driver package installed for that device (an `oem*.inf` in
`%SystemRoot%\INF` that names it). This is a best guess: a device Windows drives with its own driver (a CDC serial
port, or WinUSB through the device's own descriptors) has no such file.

| Device | Boards | What to do |
|---|---|---|
| CH340 / CH340G USB-serial (USB `1a86:7523`) | A clone of the Uno or the Nano (`uno`, `nano`, `nano-old-bootloader`), the D1 Mini (`d1-mini`), the ESP32-CAM's ESP32-CAM-MB (`esp32-cam`), a DevKit V1-type ESP32 board (`esp32-devkitc`), a USB-UART adapter for the ATmega328P on its own (`atmega328p-bare`, `atmega328p-bare-16mhz`) | WCH's driver, which Windows Update installs when the board is plugged in |
| CH9102 USB-UART (USB `1a86:55d4`) | Later ESP32-DevKitC boards (`esp32-devkitc`) | WCH's driver, from Windows Update |
| CH343P USB-UART (USB `1a86:55d3`) | The USB-C ESP32-S3 N16R8 boards' port marked COM (`esp32s3-n16r8`, `esp32s3-devkitc`) | WCH's driver, from Windows Update |
| CP2102 / CP2102N USB-UART (USB `10c4:ea60`) | The ESP32-DevKitC (`esp32-devkitc`), the ESP32-S3-DevKitC's port marked UART (`esp32s3-devkitc`); a USB-UART adapter for the console of the ATmega328P on its own (`atmega328p-bare`, `atmega328p-bare-16mhz`) | Silicon Labs' CP210x driver, from Windows Update |
| PL2303 USB-UART adapter (USB `067b:2303`) | The console of the ATmega328P on its own (`atmega328p-bare`, `atmega328p-bare-16mhz`) | Prolific's driver, from Windows Update |
| USBASP (USB `16c0:05dc`) | A chip with no bootloader flashed with `--programmer usbasp` (`attiny85`, `atmega328p-bare`, `atmega328p-bare-16mhz`) | WinUSB with [Zadig](https://zadig.akeo.ie): Options > List All Devices, USBasp, for ChipSharp's own flasher (libusb-win32 only for `--flasher avrdude` with an older avrdude) ([The USBASP](../targets/attiny85.md#the-usbasp)) |
| FT232RL USB-serial (USB `0403:6001`) | An Arduino-made Nano (`nano`, `nano-old-bootloader`) | FTDI's driver, from Windows Update |
| ST-LINK V2 (USB `0483:3748`) | `bluepill`, `bluepill-usb`, `blackpill-f411`, `blackpill-f411-usb`, `weact-h743`, `weact-h743-usb`, `stm8s103-board` | ST's [STSW-LINK009](https://www.st.com/en/development-tools/stsw-link009.html) driver, or WinUSB with [Zadig](https://zadig.akeo.ie) |
| WCH-LinkE (USB `1a86:8010`) | `ch32v003-evt`, `ch32v003-core` | WCH's driver (WCH-LinkUtility installs it), or WinUSB with Zadig on its interface 0 ([Flashing the CH32V003](../targets/ch32v003.md#flashing-the-ch32v003)) |
| The Digispark's bootloader (USB `16d0:0753`) | `digispark` | WinUSB with Zadig, within the 6 s the bootloader runs after a plug-in, for ChipSharp's own flasher (libusb-win32, or Digistump's drivers, only for `--flasher micronucleus`) ([Setting up for the ATtiny85](../targets/attiny85.md#setting-up-for-the-attiny85)) |

The other boards need none: the Pico, the RP2350-Zero and the nRF52840 SuperMini are flashed by a copy onto the drive
they show; the ESP32-C3, -C5 and -C6 boards' USB Serial/JTAG, the Pro Micro's ports, the USB consoles of `bluepill-usb`,
`blackpill-f411-usb` and `weact-h743-usb` (CDC serial ports the program makes; their ST-LINK still needs its driver), an
Arduino-made Uno's ATmega16U2 and the Easy PDK programmer are serial ports Windows drives itself. So is the console of
`nrf52840-supermini-usb`, a CDC serial port on the board's own USB port, beside the bootloader's drive, a USB drive.

## On Linux

`chipsharp setup`, `build` and `flash` work on Linux x86-64 too, with the same tool versions as on Windows: each tool's
`linux-x64` download in [setup/tools.json](../../setup/tools.json) is its publisher's own portable Linux build, checked
by its SHA-256 as on Windows. What differs:

- **.NET without an installer.** Microsoft's `dotnet-install.sh` puts the SDK in a folder of your own and changes no
  system file ([dotnet-install scripts](https://learn.microsoft.com/dotnet/core/tools/dotnet-install-script)):

  ```bash
  curl -fsSLO https://builds.dotnet.microsoft.com/dotnet/scripts/v1/dotnet-install.sh
  bash dotnet-install.sh --channel 10.0 --install-dir ~/.dotnet --no-path
  export DOTNET_ROOT=~/.dotnet PATH=~/.dotnet:~/.dotnet/tools:$PATH
  dotnet tool install -g ChipSharp
  chipsharp setup -t uno
  ```

- **Where the tools go:** `$XDG_DATA_HOME/ChipSharp/tools`, else `~/.local/share/ChipSharp/tools`, or `CHIPSHARP_TOOLS`
  (src/ChipSharp.Abstractions/InstalledTools.cs).
- **What unpacks what:** zip and tar.gz by .NET; the xz and bzip2 layers of a tar.xz and a tar.bz2 by the system's own
  `xz` and `bzip2` (`xz -dc`, `bzip2 -dc`), which every Linux distribution has; setup says how to install one that is
  missing. 7-Zip is not needed, and publishes no single-program `7zr` for Linux. A tar's symbolic links stay links
  (inside the tool's folder only), and each tool's program is made executable.
- **Linux's LLVM is three times Windows'** (12.4 GB unpacked, with flang, MLIR and LLDB): its `"exclude"` leaves out the
  programs neither ChipSharp nor its tests run, which leaves 1.9 GB.
- **Some tools take libraries from the system,** as most Linux programs do:

  | Tool | Needs (Debian and Ubuntu package) |
  |---|---|
  | Espressif's QEMU (`--with-emulators` on an ESP32 board) | SDL 2, libslirp, libgcrypt, pixman, zlib (`libsdl2-2.0-0`, `libslirp0`, `libgcrypt20`, `libpixman-1-0`, `zlib1g`) |
  | stm8flash | libusb 1.0 (`libusb-1.0-0`) |
  | wlink | libudev (`libudev1`) |
  | LLVM 23.1.6 | glibc 2.34 and GCC 12's libstdc++ (Ubuntu 22.04, Debian 12 or later) |
  | SDCC 4.6.0 | glibc 2.33 and GCC 11's libstdc++ |

  Each tool's note in setup/tools.json says what it needs.
- **USB devices need no driver, but access:** the kernel drives the boards' USB-serial chips itself, and their port is
  `/dev/ttyUSB0` or `/dev/ttyACM0` (the next number for each more). `setup` and `--check` say, for each device a board
  has, what lets you open it, reading files only and changing nothing:
  - a USB-serial chip (CH340, CP2102, FT232RL, PL2303): the group that owns the port, `dialout` (`uucp` on Arch), and
    whether you are in it; if not: `sudo usermod -aG dialout $USER`, then log out and in again;
  - a device a flasher opens itself (ST-LINK, WCH-LinkE, USBASP, the Digispark's bootloader, a probe-rs probe): whether a
    udev rule names its USB id; if none does, a line such as
    `SUBSYSTEM=="usb", ATTR{idVendor}=="0483", ATTR{idProduct}=="3748", MODE="0660", TAG+="uaccess"` (the ST-LINK V2's
    id, as `lsusb` shows it) in a file such as `/etc/udev/rules.d/70-chipsharp.rules`, then
    `sudo udevadm control --reload-rules` and plug the device in again. probe-rs, micronucleus and the Easy PDK
    programmer publish rules files of their own.
- **A UF2 board's drive** (the Pico's `RPI-RP2`) is found where the desktop mounts it, `/media/<you>/RPI-RP2` or
  `/run/media/<you>/RPI-RP2`; without a desktop, mount it and give the folder with `--port`.
- **The host target is a Linux program:** `chipsharp build -t host` (and `-t host-c`) makes a static x86-64 executable
  with no C library and no `.exe`, through the runtime `linux-x64` (src/ChipSharp.Runtime.Linux, host.json's `"linux"`
  part). It has what the Windows one has (the heap, the clock and time zone, Wifi as the PC's network, the Bluetooth LE
  stand-in, a stack overflow's "Stack overflow."), and prints what .NET prints on Linux: lines end with `\n`.

The text ChipSharp.Library makes ends its lines with `\n` there too (`StringBuilder.AppendLine`, `Environment.NewLine`,
an exception's text): host.json's `"linux"` part says `"lineEnd": "lf"`, which the compiler folds in as it builds, so a
Windows or chip build is what it was. Not yet: `host-vm` (the interpreter's PC target) was not tried on Linux.

## What each board needs and downloads

Each board's tools come from its target file's `"tools"` (`"build"`, `"flash"`, `"emulate"`, `"wifi"`, `"fallback"` and `"drivers"`),
inherited from the architecture to the chip and the board as the other settings are: the architecture names what its
builds run, the chip or the board its flasher. `chipsharp targets show <board>` shows them.

The download is what setup fetches for a board on a PC with none of its tools, 7-Zip included where an archive needs
it; in brackets, with `--with-emulators`. Sizes are as setup writes them, in units of 1024 bytes: LLVM's 901,284,676
bytes are 859.5 MB here, and 901 MB where they are counted in millions.

| Boards (`-t`) | Build | Flash | `--with-emulators` adds | Download |
|---|---|---|---|---|
| `pico`, `pico-w`, `pico-usb`, `rp2040-w25q128`, `rp2040-w25q128-usb` | LLVM | Nothing: a copy onto the board's drive | Nothing (chipsim runs their programs) | 860.1 MB |
| `rp2350-zero`, `rp2350-zero-usb`, `pico-plus2` | LLVM | Nothing: a copy onto the board's drive | Raspberry Pi's RP2350 boot ROM (chipsim runs their programs through it) | 860.1 MB (860.1 MB: the boot ROM is 32 KB) |
| `nrf52840-supermini`, `nrf52840-supermini-usb` | LLVM, and the sources of OpenThread, mbedTLS and ot-nrf528xx | Nothing: a copy onto the board's drive | Renode | 880.3 MB (991.6 MB) |
| `bluepill`, `bluepill-usb`, `blackpill-f411`, `blackpill-f411-usb`, `weact-h743`, `weact-h743-usb` | LLVM | Nothing: ChipSharp's own ST-LINK client (`--with-fallback`: probe-rs) | Renode | 860.1 MB (971.4 MB) |
| `esp32c3-supermini`, `esp32c6-supermini` | LLVM | Nothing: ChipSharp's own client of the ROM loader (`--with-fallback`: esptool) | Espressif's QEMU | 860.1 MB (932.7 MB) |
| `esp32c5-devkitc`, `esp32c5-mini` | LLVM | Nothing: ChipSharp's own client of the ROM loader (`--with-fallback`: esptool) | Nothing | 860.1 MB |
| `ch32v003-evt`, `ch32v003-core` | LLVM | Nothing: ChipSharp's own WCH-LinkE client (`--with-fallback`: wlink) | Nothing | 860.1 MB |
| `host`, `host-c`, `host-vm` | LLVM | Nothing: the program runs on the PC | Nothing | 860.1 MB |
| `esp32-devkitc`, `esp32-cam`, `esp32s3-devkitc`, `esp32s3-n16r8`, `d1-mini` | Espressif's LLVM | Nothing: ChipSharp's own client of the ROM loader (`--with-fallback`: esptool) | Espressif's QEMU | 435.2 MB (507.9 MB) |
| `uno`, `nano`, `nano-old-bootloader`, `promicro`, `attiny85` | Zig | Nothing: ChipSharp's own client of the bootloader, or of the ISP programmer for the ATtiny85 (`--with-fallback`: avrdude) | Arduino's AVR core | 95.7 MB (104.7 MB) |
| `digispark` | Zig | Nothing: ChipSharp's own micronucleus client (`--with-fallback`: micronucleus) | Arduino's AVR core | 95.7 MB (104.7 MB) |
| `stm8s103-board` | SDCC | Nothing: ChipSharp's own ST-LINK client over SWIM (`--with-fallback`: stm8flash) | Nothing | 11.6 MB |
| `pfs154-bare`, `pfs172-bare`, `pfs122-bare`, `pms154c-bare`, `pms171b-bare`, `pms152-bare`, `pms150c-bare`, `pfs173-bare` | SDCC | Nothing: ChipSharp's own client of the Easy PDK protocol (`--with-fallback`: easypdkprog) | Nothing | 11.6 MB |
| `pms150g-bare` | SDCC | Nothing: ChipSharp's own client of the Easy PDK protocol | Nothing | SDCC's size |
| `host-bytecode` | Nothing: ChipSharp writes the bytecode itself | Nothing | Nothing | Nothing |
| `--all` | All of the above | All of the above | Arduino's AVR core, the RP2350's boot ROM, Espressif's QEMU, Renode | 1.4 GB (1.6 GB) |

- **LLVM is the big one**: an 859.5 MB download, about 4.0 GB once unpacked, shared by every Arm and RISC-V board and
  the PC. While it installs it needs room for both, about 4.8 GB. Espressif's LLVM is a 434.7 MB download, about
  2.8 GB unpacked (each the size of the tar inside its archive).
- **The tools are shared**: what one board installed, the next finds. Setting up `bluepill` after `pico` downloads
  probe-rs alone.
- **Not installed for any board:** Node.js (`node`) and the simulators' own packages, which only running
  `tools\avr-sim`, `tools\rp2040-sim` and `tools\rp2350-sim` by hand needs (`npm ci` in each, once; the RP2350's also
  needs git): chipsim runs the boards' programs, the tests' too. Probe-rs for the RP2350-Zero or the nRF52840 through
  SWD, which their `flash` does not use, and minichlink, for a CH32V003 board file that names it.

| id | Tool | Version | Download | Unpacked |
|---|---|---|---|---|
| `llvm` | LLVM (clang, ld.lld, llvm-dlltool) | 23.1.6 | 859.5 MB | about 4.0 GB |
| `esp-clang` | Espressif's LLVM (clang and ld.lld with Xtensa) | esp-22.1.4_20260825 | 434.7 MB | about 2.8 GB |
| `zig` | Zig (its clang and ld.lld have AVR) | 0.17.1 | 95.7 MB | |
| `sdcc` | SDCC | 4.6.0 | 9.5 MB | |
| `esptool` | esptool, its standalone build (no Python needed) | 5.7.0 | 61.9 MB | |
| `avrdude` | avrdude | 8.3 | 7.3 MB | |
| `probe-rs` | probe-rs | 0.32.0 | 11.0 MB | |
| `wlink` | wlink | 0.1.3 | 581 KB | |
| `micronucleus` | micronucleus | 2.6 | 255 KB | |
| `stm8flash` | stm8flash 1.1, sduino's build | 2019.02.05 | 408 KB | |
| `easypdkprog` | easypdkprog | 1.3 | 125 KB | |
| `lwip` | lwIP's sources, for the STM32H743 boards' Ethernet (`nucleo-h743zi2`, `weact-h743-lan8720`) | 2.1.3 | 4.0 MB | |
| `openthread` | OpenThread's sources, for `ThreadNetwork` on the nRF52840 boards | commit cbb66cc0 (2026-12-20) | 8.4 MB | |
| `mbedtls` | mbedTLS's sources, OpenThread's cryptography there | 3.6.8 | 5.3 MB | |
| `ot-nrf528xx` | OpenThread's files for the nRF52840, with Nordic's open radio driver; what is under Nordic's own license is not unpacked | commit c102353f (2026-12-21) | 4.9 MB | |
| `7zr` | 7-Zip's 7zr.exe | 26.06 | 586 KB | |
| `7zip` | 7-Zip | 26.06 | 1.6 MB | |
| `node` (no board's) | Node.js | 24.23.0 | 36.1 MB | |
| `arduino-avr-core` (emulators) | Arduino's AVR core, its bootloaders only (Optiboot, ATmegaBOOT) | 1.8.8 | 6.8 MB | |
| `rp2350-bootrom` (emulators) | Raspberry Pi's RP2350 boot ROM, `bootrom-combined.bin` (a bare file) | A2 | 32 KB | |
| `esp-qemu` (emulators) | Espressif's QEMU, xtensa and riscv32, two archives | esp-develop-9.2.2-20261109 | 72.7 MB | |
| `renode` (emulators) | Renode, portable | 1.17.1 | 111.3 MB | |
| `esp-idf` (`--with-wifi`) | ESP-IDF, with its submodules | 6.1.1 | 312.7 MB | about 751 MB |
| `xtensa-esp-elf` (`--with-wifi`) | Espressif's GCC for Xtensa | 15.2.0_20251204 | 389.4 MB | about 1.4 GB |
| `cmake` (`--with-wifi`) | CMake | 4.0.3 | 45.5 MB | about 133 MB |
| `ninja` (`--with-wifi`) | Ninja | 1.12.1 | 268 KB | |
| `esp-idf-python` (`--with-wifi`) | python-build-standalone's CPython 3.12.16, then 12 packages by pip | 3.12.16-1 | 21.4 MB + 2.4 MB | about 90 MB |

### What a program that uses Wifi builds with

On the ESP32-S3 boards a program that calls Wifi is built as an ESP-IDF app ([A program that uses Wi-Fi: the ESP-IDF
build](../targets/esp-idf.md)), and so is a program that calls Ble or BleSerial (Bluetooth LE step 7: the same tools,
nothing more to install). Its tools are the chip file's `"tools"."wifi"`, installed only with `--with-wifi`
(the coordinator's decision of 2026-12-20: about 0.8 GB to download that a board without a Wi-Fi program does not need):
809,182,380 bytes, 771.7 MB, for `esp32s3-devkitc` and `esp32s3-n16r8`, about 2.4 GB once unpacked, besides the board's
own tools above; and each configuration a program is built with keeps a project of about 120 MB. The
Python is python-build-standalone's portable CPython: ESP-IDF's tools list has no Python for Windows, the package
python.org puts on nuget.org publishes a SHA-512 only and has no pip, and its embeddable zip has neither pip nor a
published SHA-256. Once it is unpacked, pip installs the 12 wheels `setup\esp-idf-python.txt` pins, each by its
SHA-256 (`pip install --require-hashes --no-deps --only-binary=:all:`), and the tool counts as installed only when they
are in. ESP-IDF's build then needs no esptool package: it runs esptool through `ESPTOOL_WRAPPER`, the esptool
`chipsharp flash` runs (setup's `esptool`).

Where each comes from, its hash and where the hash comes from, and how to update the list:
[The tools `chipsharp setup` installs](setup-tools.md).

## How ChipSharp finds a tool

Every place ChipSharp looks for a tool keeps its order, and the tools folder comes last. A tool you installed yourself
is taken first; setup's copy is used when no other is found. So:

- **To use your own copy**, set its variable, or put it on the PATH or in its usual folder: setup then finds it and
  installs nothing for it, and `build` and `flash` take it.
- **To use setup's copy instead**, unset the variable and take the other copy off the PATH, then run setup again.
- **A variable that is set must hold the tool:** ChipSharp does not look further, so a `CHIPSHARP_*` variable that
  names a missing file is an error even when setup has installed the tool; setup says so after installing it.
- **A compiler of another version says so:** when `build` runs SDCC, clang, Zig or esp-clang from your own copy and its
  version is not the one setup installs (`setup/tools.json`), it prints one note: the program, its version, how it was
  found (the variable, the PATH, a folder), and what makes setup's copy be used. The same version anywhere prints
  nothing. Another version can make other code: the same program may then not fit, or not match a build made elsewhere.

| Tool | Variable (the program or its folder) | Where ChipSharp looks, in order |
|---|---|---|
| LLVM | `CHIPSHARP_LLVM_BIN` (its `bin` folder), or `CHIPSHARP_CLANG` (clang itself) | The variable, `C:\Program Files\LLVM\bin`, the PATH, the tools folder |
| Zig | `CHIPSHARP_ZIG` | The variable, `D:\Tools\zig\zig.exe`, the PATH, the tools folder |
| Espressif's LLVM | `CHIPSHARP_ESP_CLANG` (clang or its `bin` folder) | The variable, `D:\Tools\esp-clang\esp-clang\bin`, the tools folder; never the PATH, which is LLVM's |
| SDCC | `CHIPSHARP_SDCC` | The variable, `C:\Program Files\SDCC\bin`, the PATH, the tools folder |
| avrdude | `CHIPSHARP_AVRDUDE` | The variable, the PATH, the Arduino IDE's copy, the tools folder |
| esptool | `CHIPSHARP_ESPTOOL` | The variable, the PATH, `D:\Tools\esptool\Scripts` and `D:\Tools\esptool\esptool-windows-amd64`, Python's module (`py -m esptool`), the tools folder |
| probe-rs | `CHIPSHARP_PROBE_RS` | The variable, the PATH, `D:\Tools\probe-rs`, the tools folder |
| wlink | `CHIPSHARP_WLINK` | The variable, the PATH, `D:\Tools\wlink`, Cargo's `bin`, the tools folder |
| micronucleus | `CHIPSHARP_MICRONUCLEUS` | The variable, the PATH, `D:\Tools\micronucleus`, the tools folder |
| stm8flash | `CHIPSHARP_STM8FLASH` | The variable, the PATH, `D:\Tools\stm8flash`, sduino's copy, the tools folder |
| easypdkprog | `CHIPSHARP_EASYPDKPROG` | The variable, the PATH, `D:\Tools\easypdkprog` and its usual install folders, the tools folder |
| ESP-IDF | `CHIPSHARP_ESP_IDF` (its folder) | The variable, `D:\Tools\esp-idf\esp-idf-v6.1.1` (the chip file's `"espIdf.idf.folder"`), the tools folder; it must be v6.1.1 |
| Espressif's Zigbee stack | `CHIPSHARP_ESP_ZIGBEE` (its folder) | The variable, the tools folder |
| ESP-IDF's GCC, CMake and Ninja | `CHIPSHARP_ESP_IDF_TOOLS` (an ESP-IDF tools folder, IDF_TOOLS_PATH's layout) | The variable's folder, the `tools` folder beside ESP-IDF's (`D:\Tools\esp-idf\tools`), each at the version ESP-IDF's `tools/tools.json` recommends; then the tools folder |
| ESP-IDF's Python | | That ESP-IDF tools folder's `python_env\idf6.1_py*_env`, then the tools folder's `esp-idf-python` |

The tests find Espressif's QEMU (`CHIPSHARP_ESP_QEMU`) and Renode (`CHIPSHARP_RENODE`) the same way, the tools folder
last; the AVR bootloader scenarios find Optiboot and ATmegaBOOT in `arduino-avr-core-1.8.8` there
(`tests/scenarios/avr-boot/README.md`). chipsim, which runs the AVR and RP2 boards' programs, is built with ChipSharp
and needs no tool of its own; an RP2350's programs boot through Raspberry Pi's boot ROM, the file
`CHIPSHARP_RP2350_BOOTROM` names, else `rp2350-bootrom-A2` in the tools folder (`--with-emulators` on an RP2350 board
installs it), and the tests that run one are skipped, saying why, without it. Running one of the Node.js simulators in
`tools\*-sim` by hand is another matter: setup installs Node.js for no board, so put your own (18 or later) on the PATH.

The other variables `chipsharp` reads are in [The chipsharp command](chipsharp-command.md).
