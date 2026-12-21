# Gal Unzip Tools

**Language:** [简体中文 / English (bilingual)](README.md) | **English** | [日本語](README.ja.md)

**v1.3.0 · Final planned release**

All planned features are complete. No further updates are expected.

[Download installer · Windows x64](https://github.com/Linsirina/Gal-Unzip-Tools/releases/download/v1.3/Gal-Unzip-Tools-v1.3.0-Setup.exe) · [GitHub Release](https://github.com/Linsirina/Gal-Unzip-Tools/releases/tag/v1.3)

Gal Unzip Tools is a free, open-source Windows 7-Zip context-menu enhancement with two classic context-menu commands: **Smart Extraction** and **Recursive Extraction**. It uses existing backends for LZ4 and SSE ENC extraction.

Designed with **visual novel (galgame) archives and patches** in mind, it can extract supported LZ4 files and password-protected ENC files. **This is not a password-cracking or encryption-bypass tool: encrypted archives still require the correct password.**

Smart Extraction makes batch extraction of visual novel archives more manageable: when an archive lacks a single top-level folder, it automatically creates a folder to prevent loose files from scattering across the destination. Recursive Extraction is intended for visual novel patches distributed as archives nested three or four layers deep, allowing you to extract down to the actual files in one operation.

## Features

- **Smart Extraction:** Extracts an archive with one top-level folder directly into the current location; if it contains multiple top-level entries or loose files, creates a folder named after the archive first.
- **Recursive Extraction:** Automatically extracts nested archives and reports the level at which an error occurs.

  > **⚠️ Caution:** Avoid using Recursive Extraction on ordinary application installers or software archives. It may also unpack archives inside the software and disrupt the intended directory structure. Use Smart Extraction instead.
- **LZ4 and ENC:** Uses the existing extraction backend. ENC requires a password. Select **Show password (enable IME)** before entering a Chinese or Japanese password.
- **Windows context menu:** On Windows 11, both separate commands are available under **Show more options**. The tool does not add commands to the modern first-level menu or change 7-Zip file associations.

**Archive preservation:** Original archives are never deleted after extraction. Recursive Extraction also preserves the nested archives it processes.

## Multi-volume archives

Keep all parts together with their original names. Select any one part and choose Smart Extract or Deep Extract. Keep the final .zip for spanned ZIP archives. Deep Extract processes each nested set once. Restore missing parts before retrying.

.7z.001 / .zip.001 / .z01 + .zip / .part1.rar / .part01.rar / .rar + .r00

## License

Original code that **Linsirina** has the right to license is released under the [MIT License](LICENSE), Copyright (c) 2026 Linsirina. MIT does **not** cover 7-Zip Zstandard, SSE File Encryptor, Eclipse Temurin Java, or other third-party code, binaries or assets. These retain their respective licenses, redistribution conditions and copyright notices.

## Third-party components

The project uses 7-Zip Zstandard (Tino Reichardt / mcmilk), SSE File Encryptor (Paranoia Works) and Eclipse Temurin Java. Rights belong to their respective owners; applicable licenses and redistribution terms are governed by the accompanying license materials. See the [Third-party notice](THIRD_PARTY_NOTICE.md).

## Source and build

The `src/` contains the C# core, installer, uninstall scripts and test entry points. The build scripts reference external working directories containing 7-Zip Zstandard and SSE/Java dependencies. See src/fixtures.csv for test fixtures and checksums.
