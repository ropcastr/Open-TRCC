# Third-Party Notices — Open-TRCC

Open-TRCC is licensed under the [MIT License](LICENSE). Official Windows installer packages and local release builds include or depend on third-party components governed by their own license terms, documented below.

---

## 1. Open-Source Libraries (NuGet / .NET)

### .NET Runtime & Windows Desktop Runtime
- **Author:** Microsoft Corporation and .NET Foundation contributors
- **License:** MIT License
- **Source:** https://github.com/dotnet/runtime · https://github.com/dotnet/wpf

### SkiaSharp
- **Author:** Microsoft Corporation / Google Inc. (Skia)
- **License:** MIT License (Skia engine under BSD-3-Clause)
- **Source:** https://github.com/mono/SkiaSharp

### HidSharp
- **Author:** James F. Bellinger (Illusory Studios)
- **License:** Apache License 2.0
- **Source:** https://www.zer7.com/software/hidsharp

### LibreHardwareMonitorLib
- **Author:** LibreHardwareMonitor contributors
- **License:** Mozilla Public License 2.0 (MPL-2.0)
- **Source:** https://github.com/LibreHardwareMonitor/LibreHardwareMonitor

---

## 2. Bundled External Command-Line Media Tool — FFmpeg (`ffmpeg.exe`)

The Windows installer bundles an unmodified, standalone 64-bit `ffmpeg.exe` binary built by **Gyan Doshi (`gyan.dev`)**. Open-TRCC invokes `ffmpeg.exe` strictly as a separate external child process via standard command-line arguments and pipes for optional video/GIF decoding and trimming; Open-TRCC does not link against FFmpeg libraries in-process.

- **Component:** FFmpeg (`ffmpeg.exe`, Windows x64 static build by Gyan Doshi)
- **Binary Origin:** https://www.gyan.dev/ffmpeg/builds/
- **License:** **GNU General Public License, Version 3 (GPLv3)** (or later, as applicable to enabled codecs in Gyan's GPL build)
- **Full License Text:** https://www.gnu.org/licenses/gpl-3.0.html
- **Corresponding Source Code & Build Scripts:**
  - Official FFmpeg upstream source repository: https://ffmpeg.org/download.html (`https://git.ffmpeg.org/ffmpeg.git`)
  - Gyan Doshi build documentation, exact commit tags, and build scripts: https://www.gyan.dev/ffmpeg/builds/ and https://github.com/GyanD/codexffmpeg

You are free to copy, redistribute, and replace `ffmpeg.exe` under the terms of the GNU General Public License v3. Replacing or removing `ffmpeg.exe` in the installation folder does not prevent Open-TRCC from running (built-in effects, static images, Skia GIF fallback, and `.zt` animations remain functional).

---

## 3. Bundled Hardware Bridge Helper — `USBLCD.exe`

For out-of-the-box compatibility without requiring Windows Administrator privileges on SPI / USB Mass Storage Thermalright LCD blocks (such as Frozen Warframe / Elite Vision `320 × 240`), the Windows installer includes the unmodified `USBLCD.exe` helper executable (`v4.0.4.5`, *"Xsail USB PRC System"*), originally distributed by Thermalright in the official **Thermalright Control Center (TRCC)** download package.

- **Component:** `USBLCD.exe` (x86 Windows helper executable)
- **Origin:** Official Thermalright Control Center (TRCC) support package — https://www.thermalright.com/
- **Ownership & Terms:** Proprietary software owned by Thermalright and/or its hardware/firmware supplier (Xsail). All rights, copyrights, and trademarks belong to their respective owners.
- **Role in Open-TRCC:** Executed as an external process communicating exclusively over named shared memory (`shareMemory_Image`). Open-TRCC also provides an independent, clean-room built-in Direct SCSI Pass-Through transport (`--direct-scsi`) that operates without `USBLCD.exe` when run as Administrator.

> **Redistribution Note:** Before publishing public binary mirrors or redistributing `USBLCD.exe` outside private or personal builds, verify applicable redistribution permissions from Thermalright.

---

## 4. Trademarks

Thermalright, Frozen Warframe, Elite Vision, Wonder Vision, Stream Vision, and TRCC are trademarks or product names of their respective owners. Open-TRCC is an independent community project and is not affiliated with, sponsored by, or endorsed by Thermalright.
