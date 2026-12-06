# The tools `chipsharp setup` installs

`chipsharp setup -t <board>` downloads every external tool the board needs to build and flash and unpacks it as
portable files: no installer runs, no PATH changes. What it downloads is
[`setup/tools.json`](../../setup/tools.json): for each tool its version, the publisher's download, the download's
sha256, how to unpack it and which file proves it is installed. A target file names the tools it needs by their ids.
Only Windows x64 so far.

Every hash is checked before anything is unpacked. A hash is **published** when it comes from the publisher (a
`.sha256` file, a `SHASUMS` file, an index file, or the asset digest GitHub's release API gives), never from a copy
downloaded here; **pinned** when the publisher gives none, so the file was downloaded once over https from the
official release and its hash fixed.

## The tools

Checked on 2026-12-06.

| id | Tool, version | For | Download | Hash from | Published or pinned | Licence |
|---|---|---|---|---|---|---|
| `7zr` | 7-Zip's 7zr.exe 26.06 | Unpacking `7z` and the xz of `tar.xz` | [7zr.exe](https://github.com/ip7z/7zip/releases/download/26.06/7zr.exe) (7-zip.org's download page links it) | [release API](https://api.github.com/repos/ip7z/7zip/releases/tags/26.06), the asset's digest | published | LGPL-2.1-or-later |
| `7zip` | 7-Zip 26.06 (7z.exe, 7z.dll) | Unpacking `nsis` and `tar.bz2` | [7z2606-x64.exe](https://github.com/ip7z/7zip/releases/download/26.06/7z2606-x64.exe), unpacked by 7zr | [release API](https://api.github.com/repos/ip7z/7zip/releases/tags/26.06), the asset's digest | published | LGPL-2.1-or-later; 7z.dll also BSD-3-Clause, BSD-2-Clause and the unRAR restriction |
| `llvm` | LLVM 23.1.6 (clang, ld.lld, llvm-dlltool) | The `llvm` code generator's builds: Arm, RISC-V, the PC | [clang+llvm-23.1.6-x86_64-pc-windows-msvc.tar.xz](https://github.com/llvm/llvm-project/releases/download/llvmorg-23.1.6/clang%2Bllvm-23.1.6-x86_64-pc-windows-msvc.tar.xz) (901 MB) | [release API](https://api.github.com/repos/llvm/llvm-project/releases/tags/llvmorg-23.1.6), the asset's digest | published | Apache-2.0 WITH LLVM-exception |
| `zig` | Zig 0.17.1 | The AVR boards (its clang and ld.lld have AVR) | [zig-x86_64-windows-0.17.1.zip](https://ziglang.org/download/0.17.1/zig-x86_64-windows-0.17.1.zip) | [ziglang.org/download/index.json](https://ziglang.org/download/index.json): `"0.17.1"`, `"x86_64-windows"`, `"shasum"` | published | MIT |
| `esp-clang` | Espressif's LLVM esp-22.1.4_20260825 | The Xtensa chips (ESP32, ESP32-S3, ESP8266) | [clang-esp-22.1.4_20260825-x86_64-w64-mingw32.tar.xz](https://github.com/espressif/llvm-project/releases/download/esp-22.1.4_20260825/clang-esp-22.1.4_20260825-x86_64-w64-mingw32.tar.xz) (456 MB) | [release API](https://api.github.com/repos/espressif/llvm-project/releases/tags/esp-22.1.4_20260825), the asset's digest | published | Apache-2.0 WITH LLVM-exception |
| `esptool` | esptool 5.7.0, standalone | Flashing the Espressif boards | [esptool-v5.7.0-windows-amd64.zip](https://github.com/espressif/esptool/releases/download/v5.7.0/esptool-v5.7.0-windows-amd64.zip) | [release API](https://api.github.com/repos/espressif/esptool/releases/tags/v5.7.0), the asset's digest | published | GPL-2.0-or-later |
| `avrdude` | avrdude 8.3 | Flashing the Uno, the Nano, the Pro Micro, an ATtiny85 | [avrdude-v8.3-windows-x64.zip](https://github.com/avrdudes/avrdude/releases/download/v8.3/avrdude-v8.3-windows-x64.zip) | [release API](https://api.github.com/repos/avrdudes/avrdude/releases/tags/v8.3), the asset's digest | published | GPL-2.0-or-later |
| `probe-rs` | probe-rs 0.32.0 | Flashing the STM32 boards (and the nRF52840 through SWD) | [probe-rs-tools-x86_64-pc-windows-msvc.zip](https://github.com/probe-rs/probe-rs/releases/download/v0.32.0/probe-rs-tools-x86_64-pc-windows-msvc.zip) | [its .sha256](https://github.com/probe-rs/probe-rs/releases/download/v0.32.0/probe-rs-tools-x86_64-pc-windows-msvc.zip.sha256) (the same as `sha256.sum` and the API's digest) | published | MIT OR Apache-2.0 |
| `wlink` | wlink 0.1.3 | Flashing the CH32V003 through a WCH-LinkE | [wlink-v0.1.3-win-x64.zip](https://github.com/ch32-rs/wlink/releases/download/v0.1.3/wlink-v0.1.3-win-x64.zip) | [release API](https://api.github.com/repos/ch32-rs/wlink/releases/tags/v0.1.3), the asset's digest | published | MIT OR Apache-2.0 |
| `sdcc` | SDCC 4.6.0 | The PFS154 and the STM8S103, built through C | [sdcc-4.6.0-x64-setup.exe](https://downloads.sourceforge.net/project/sdcc/sdcc-win64/4.6.0/sdcc-4.6.0-x64-setup.exe), unpacked by 7-Zip, never run | [SDCC's files page](https://sourceforge.net/projects/sdcc/files/sdcc-win64/4.6.0/): the sha256 SourceForge shows for the file (its md5 and sha1 too; the md5 also in [the RSS](https://sourceforge.net/projects/sdcc/rss?path=/sdcc-win64)) | published | GPL-2.0-or-later AND GPL-3.0-or-later |
| `micronucleus` | micronucleus 2.6 | Flashing the Digispark | [micronucleus-cli-master-882e7b4a-x86_64-MINGW64_NT-10.0-17763.zip](https://github.com/micronucleus/micronucleus/releases/download/v2.6/micronucleus-cli-master-882e7b4a-x86_64-MINGW64_NT-10.0-17763.zip) | none published: downloaded from that URL | pinned | GPL-2.0-only OR GPL-3.0-only |
| `stm8flash` | stm8flash 1.1, in sduino's STM8Tools 2019.02.05 | Flashing the STM8S103 through an ST-LINK | [sduino-tools_mingw32-2019.02.05.tar.bz2](https://github.com/tenbaht/sduino/releases/download/v0.5/sduino-tools_mingw32-2019.02.05.tar.bz2) | [sduino's package index](https://github.com/tenbaht/sduino/raw/master/package_sduino_stm8_index.json): `STM8Tools` 2019.02.05, `i686-mingw32`, `"checksum"` | published | GPL-2.0-or-later (libusb-1.0.dll: LGPL-2.1-or-later) |
| `easypdkprog` | easypdkprog 1.3 | Flashing the PFS154 through the Easy PDK programmer | [EASYPDKPROG_WIN_20200713_1.3.zip](https://github.com/free-pdk/easy-pdk-programmer-software/releases/download/1.3/EASYPDKPROG_WIN_20200713_1.3.zip) | none published: downloaded from that URL | pinned | GPL-3.0-or-later |
| `node` (optional) | Node.js 24.23.0 | The repository's simulators (`tools/*-sim`) | [node-v24.23.0-win-x64.zip](https://nodejs.org/dist/v24.23.0/node-v24.23.0-win-x64.zip) | [SHASUMS256.txt](https://nodejs.org/dist/v24.23.0/SHASUMS256.txt) | published | MIT |
| `esp-qemu` (optional) | Espressif's QEMU esp-develop-9.2.2-20261109, xtensa and riscv32 | The tests that run in QEMU | [qemu-xtensa-softmmu-...-x86_64-w64-mingw32.tar.xz](https://github.com/espressif/qemu/releases/download/esp-develop-9.2.2-20261109/qemu-xtensa-softmmu-esp_develop_9.2.2_20261109-x86_64-w64-mingw32.tar.xz) and [qemu-riscv32-softmmu-...-x86_64-w64-mingw32.tar.xz](https://github.com/espressif/qemu/releases/download/esp-develop-9.2.2-20261109/qemu-riscv32-softmmu-esp_develop_9.2.2_20261109-x86_64-w64-mingw32.tar.xz), into one folder | [the release's checksum file](https://github.com/espressif/qemu/releases/download/esp-develop-9.2.2-20261109/qemu-esp_develop_9.2.2_20261109-checksum.sha256) (the same as the API's digests) | published | GPL-2.0-only |
| `renode` (optional) | Renode 1.17.1, portable | The tests that run the ARMv7-M boards | [renode-1.17.1.windows-portable.zip](https://github.com/renode/renode/releases/download/v1.17.1/renode-1.17.1.windows-portable.zip) | [release API](https://api.github.com/repos/renode/renode/releases/tags/v1.17.1), the asset's digest | published | MIT |

**Versions.** Each is the one this repository is developed with (in `D:\Tools`, or named by the target pages), except
Node.js: 24.23.0, the newest of the same LTS line (Krypton) as the 24.11.0 used here, which the simulators take
alike (they need 18 or later). No entry for minichlink (`CHIPSHARP_MINICHLINK`), which only a board file that names it
uses, nor for the uf2-copy boards, which need no tool. The drivers some programmers need (WinUSB for an ST-LINK or a
WCH-LinkE, libusb-win32 for the Digispark's bootloader) are not files setup can unpack: each board's page says which.

## How each entry was checked

- **The hash and the size** of every published entry are the publisher's; where a copy was downloaded (avrdude, wlink,
  SDCC, micronucleus, easypdkprog, stm8flash, both QEMU archives) or one already in `D:\Tools\_downloads` was hashed
  (7zr, 7-Zip, probe-rs, Renode), it matched.
- **The `root` and `exe`** come from each archive's own listing: `unzip -l` or `tar -t` of a downloaded copy; 7-Zip's
  `7z l` of the SDCC installer (type NSIS-3 Unicode) and of 7-Zip's installer (type 7z at offset 45568, which 7zr opens
  too); for the zips not downloaded (Zig, esptool, Node.js) their central directory, read through HTTP range requests;
  for LLVM's 901 MB `.tar.xz`, whose xz has 32 blocks of 128 MiB, only the blocks holding `bin/clang.exe`,
  `bin/ld.lld.exe` and `bin/llvm-dlltool.exe` were fetched and decoded. esp-clang's `.tar.xz` is one xz block: its
  first 4 MB give the top folder `esp-clang`, and the copy unpacked in `D:\Tools\esp-clang` (its `VERSION.txt`: 22.1.4)
  gives the rest: `bin/ld.lld.exe` there has the archive's time, the same as `clang.exe`'s, not the separate
  `lld-esp` archive's, so the clang archive carries ld.lld itself.
- **The copies already on this PC** are the same files: in `D:\Tools`, Zig's `zig.exe`, avrdude's `avrdude.exe` and
  `avrdude.conf` and wlink's `wlink.exe` have the archive's size and CRC-32, and `zig version`, `probe-rs --version`
  and `wlink --version` print 0.17.1, 0.32.0 and 0.1.3; the installed SDCC's `bin\sdcc.exe` has the installer's
  size and time.
- **The two pinned ones**: no checksum anywhere, and GitHub's release API gives digests only for assets uploaded since
  mid-2025, so none for these (2020 and 2021). Each was downloaded on 2026-12-06 over https from its release; its size is
  the one the release API gives; its contents are what the release says (micronucleus: `micronucleus.exe`,
  `libusb0.dll` and `BUILD_INFO`, "built ... from refs/heads/master:882e7b4a"; its program calls itself 2.5;
  easypdkprog: `easypdkprog.exe`, which calls itself 1.3, the programmer's firmware, examples, the STM32 virtual COM
  port driver's `.inf`). Neither program is signed.
- **stm8flash** publishes no binaries: its own advice names the build the sduino core installs, and that build's
  hash is the one sduino's boards-manager index publishes (the Arduino IDE checks it the same way).
- **SDCC's** hash is the one SourceForge, SDCC's own file host, shows on SDCC's files page; SDCC publishes no other.
  The download URL redirects to a mirror, over https.
- **Zig**: ziglang.org asks automated downloads to prefer its
  [community mirrors](https://ziglang.org/download/community-mirrors/) and to check the minisign signature
  (`<file>.minisig`). The entry keeps ziglang.org's own URL; the sha256 from its index pins the file wherever it comes
  from.

## The format

`setup/tools.json` is JSON with whole-line `//` comments (read like the target files, comments skipped). Each tool:

| Field | What it is |
|---|---|
| `name`, `version`, `homepage`, `license` | What the tool is; the licence as an SPDX expression where one fits |
| `optional` | `true` for a tool only the repository's tests and simulators use (`node`, `esp-qemu`, `renode`) |
| `windows-x64` | The download for that host: the fields below |
| `exe` | A file, relative to the tool's folder, that proves it is installed |
| `env`, `envPoints` | The override variable ChipSharp already reads for it, if any, and what it names relative to the tool's folder (a folder or the program) |

| Download field | What it is |
|---|---|
| `url` | The publisher's own download, https only (a redirect stays https) |
| `sha256`, `hashSource` | The hash, 64 lowercase hex digits, and `published` or `pinned` |
| `archive` | `zip`, `tar.xz`, `tar.gz`, `tar.bz2`, `7z`, `nsis` (an installer 7-Zip unpacks, never run) or `file` (a single program, saved as `exe` names it) |
| `root` | The folder inside the archive taken as the tool's folder (`""` for the top) |
| `size` | The download's size in bytes |
| `exclude` | Optional: paths inside the archive, relative to `root`, left out (a folder with everything in it): SDCC's `$PLUGINSDIR`, `uninstall.exe` and `non-free` (Microchip's PIC files, under a non-free licence) |
| `also` | Optional: more downloads, with these same fields, unpacked into the same folder after the first: QEMU's riscv32 archive after its xtensa one |
| `note` | Optional: what the installer must know |

What reads each kind: `zip` and `tar.gz` .NET itself; `7z`, and the xz of `tar.xz` (the tar inside is then plain),
`7zr`, the one tool that is a single program (it reads only 7z, xz and lzma); `nsis` and `tar.bz2` the full 7-Zip,
`7zip`, which `7zr` unpacks from 7-Zip's installer.

## Updating an entry

1. **The new release's download**: its URL (the publisher's, https) and its size in bytes.
2. **Its hash, from the publisher**, never from your own download:
   - a GitHub release: `https://api.github.com/repos/<owner>/<repo>/releases/tags/<tag>`, the asset's `"digest"`
     (`sha256:...`) and `"size"`; or the release's own checksum file (probe-rs' `.sha256`, QEMU's
     `...-checksum.sha256`), which must agree;
   - Zig: `https://ziglang.org/download/index.json`, the version's `"x86_64-windows"` `"shasum"` and `"size"`;
   - Node.js: `https://nodejs.org/dist/v<version>/SHASUMS256.txt`;
   - SDCC: the sha256 on `https://sourceforge.net/projects/sdcc/files/sdcc-win64/<version>/` (the page's file
     list, `net.sf.files`);
   - stm8flash: sduino's `package_sduino_stm8_index.json`, the `STM8Tools` version's `i686-mingw32` `"checksum"`.

   Where nothing is published (micronucleus, easypdkprog), download it once over https from the release, take
   `sha256sum`, check that its size is the one the release gives and that it holds what it should (a signature where
   there is one), set `"hashSource": "pinned"` and say in `"note"` where and when it came from.
3. **`root` and `exe`, from the archive's listing**: `unzip -l`, `tar -tf`, `7z l` for an installer. A top folder
   that carries the version (`zig-x86_64-windows-0.17.1`, `node-v24.23.0-win-x64`, `renode_1.17.1-portable`) changes
   with it.
4. **`version`**, and the row above, with the hash's source.
5. **The pages that name the version**: the target pages' setup tables (`docs/targets/*.md`), the README's
   "What you need", the finders' messages where they name one (Zig 0.17, SDCC 4.6, esp-clang's 22.1.4).
6. **A tool with a new archive layout** (a new top folder, `exe` moved, a second archive): check that the finder in
   `src/` still finds it in the folder setup unpacks it to.
