# Gal Unzip Tools

**Language:** [简体中文 / English (bilingual)](README.md) | **English** | [日本語](README.ja.md)

Gal Unzip Tools is a free, open-source Windows 7-Zip context-menu enhancement with two classic context-menu commands: **Smart Extraction** and **Recursive Extraction**. It uses existing backends for LZ4 and SSE ENC extraction.

Designed with **visual novel (galgame) archives and patches** in mind, it can extract supported LZ4 files and password-protected ENC files. **This is not a password-cracking or encryption-bypass tool: encrypted archives still require the correct password.**

Smart Extraction makes batch extraction of visual novel archives more manageable: when an archive lacks a single top-level folder, it automatically creates a folder to prevent loose files from scattering across the destination. Recursive Extraction is intended for visual novel patches distributed as archives nested three or four layers deep, allowing you to extract down to the actual files in one operation.

## Features

- **Smart Extraction:** Extracts an archive with one top-level folder directly into the current location; if it contains multiple top-level entries or loose files, creates a folder named after the archive first.
- **Recursive Extraction:** Automatically extracts nested archives and reports the level at which an error occurs.

  > **⚠️ Caution:** Avoid using Recursive Extraction on ordinary application installers or software archives. It may also unpack archives inside the software and disrupt the intended directory structure. Use Smart Extraction instead.
- **LZ4 and ENC:** Uses the existing extraction backend. ENC requires a password; for Chinese passwords, select the Chinese input option beside the password field.
- **Windows context menu:** On Windows 11, both separate commands are available under **Show more options**. The tool does not add commands to the modern first-level menu or change 7-Zip file associations.

**Archive preservation:** Original archives are never deleted after extraction. Recursive Extraction also preserves the nested archives it processes.

## Release status

**GUT-001-R04** is the current production baseline, published as **v1.0.0**. The maintainer confirms installation, hands-on testing and regular use on Windows; this does not mean every platform and test case (including Windows 10) has been independently retested. Download from the [v1.0.0 Release](https://github.com/Linsirina/Gal-Unzip-Tools/releases/tag/v1.0.0).

## License

Original code that **Linsirina** has the right to license is released under the [MIT License](LICENSE), Copyright (c) 2026 Linsirina. MIT does **not** cover 7-Zip Zstandard, SSE File Encryptor, Eclipse Temurin Java, or other third-party code, binaries or assets. These retain their respective licenses, redistribution conditions and copyright notices.

## Third-party components

The project uses 7-Zip Zstandard (Tino Reichardt / mcmilk), SSE File Encryptor (Paranoia Works) and Eclipse Temurin Java. Rights belong to their respective owners; applicable licenses and redistribution terms are governed by the accompanying license materials. See the [Third-party notice](THIRD_PARTY_NOTICE.md).

## Source and build

The original R04 handoff's `src/` contains the C# core, installer, uninstall scripts and test entry points. The build scripts reference external working directories containing 7-Zip Zstandard and SSE/Java dependencies. Public source and independent build materials are still being checked and completed.
