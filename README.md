# Gal Unzip Tools

**语言 / Language：** [简体中文 / English（当前）](README.md) | [English](README.en.md) | [日本語](README.ja.md)

**v1.3.0 · 最终更新版**　|　**Final planned release**

计划中的功能已全部完成，预计无需再更新。

All planned features are complete. No further updates are expected.

[下载安装包 · Windows x64](https://github.com/Linsirina/Gal-Unzip-Tools/releases/download/v1.3/Gal-Unzip-Tools-v1.3.0-Setup.exe) · [GitHub Release](https://github.com/Linsirina/Gal-Unzip-Tools/releases/tag/v1.3)

免费开源的 Windows 7-Zip 右键增强组件。提供两个独立的传统右键菜单：**智能解压**与**深层解压**，支持现有后端的 LZ4 与 SSE ENC 解包。

A free and open-source Windows 7-Zip context-menu enhancement with smart extraction, recursive extraction, LZ4 and SSE ENC support.

本工具针对 **Galgame 游戏压缩包与补丁** 的常见结构进行适配优化，可直接解压受支持的 LZ4 文件及需要密码的 ENC 加密文件。**本工具不提供密码破解或加密绕过功能，解压加密文件仍须输入正确密码。**

「智能解压」主要面向批量整理 Galgame 压缩包：遇到缺少统一顶层文件夹的压缩包时，自动创建同名目录，避免解压后大量文件散落在当前目录。「深层解压」则主要面向多重嵌套的游戏补丁包，原本需要手动解压三四次的内容，现在可以一次操作连续解包，直到取得实际文件。

Designed for **visual novel (galgame) archives and patches**, it supports direct extraction of compatible LZ4 files and password-protected ENC files. **It does not crack passwords or bypass encryption; encrypted files still require the correct password.**

Smart Extraction helps with batch extraction by creating a destination folder when an archive lacks a single top-level folder, preventing loose files from scattering. Recursive Extraction targets patches nested three or four archives deep, automatically unpacking successive layers to reach the actual files in one operation.

## 功能 / Features

- **智能解压 / Smart extraction**：单一顶层目录直接解压；多个顶层条目或散文件自动创建同名目录。
- **深层解压 / Recursive extraction**：自动继续解开嵌套压缩包，并报告失败层级。

  > **⚠️ 使用提示：** 不建议对普通软件安装包或程序压缩包使用「深层解压」。该功能会递归识别并解开内部的其他压缩包，可能打乱原有文件结构。普通软件压缩包建议使用「智能解压」。
- **LZ4 与 ENC**：沿用既有解压后端；ENC 提示输入密码，输入中文或日文密码前，请勾选「显示密码（启用输入法）」。
- **Windows 右键菜单**：Windows 11 通过「显示更多选项」访问两个独立入口；不提供新式一级菜单，不修改原 7-Zip 默认打开方式。

**原包保留 / Archive preservation：** 解压完成后不会删除原始压缩包；使用「深层解压」时，解压过程中发现并处理的内部嵌套压缩包也会一并保留。

## 分卷解压 / Multi-volume archives

将同组分卷按原名放在同一目录，任选一卷执行智能解压或深层解压。标准分卷 ZIP 需要最后的 .zip 文件。深层解压自动识别嵌套分卷，每组只处理一次。缺卷时按提示补齐后重试。

.7z.001 / .zip.001 / .z01 + .zip / .part1.rar / .part01.rar / .rar + .r00

## 开源许可证 / License

本项目中由 **Linsirina** 持有授权权利的原创源码以 [MIT License](LICENSE) 发布，Copyright (c) 2026 Linsirina。MIT **不覆盖** 7-Zip Zstandard、SSE File Encryptor、Eclipse Temurin Java 或任何其他第三方代码、二进制文件及素材；它们仍按各自适用的许可证和再分发条件授权。对移植或引用的第三方代码，保留原始许可证及版权通知。

Original source code that Linsirina has the right to license is released under the [MIT License](LICENSE). Third-party components are **not** relicensed under MIT; their respective licenses and notices continue to apply.

## 第三方组件 / Third-party components

使用 7-Zip Zstandard（Tino Reichardt / mcmilk）、SSE File Encryptor（Paranoia Works）及 Eclipse Temurin Java。第三方组件归各自权利人所有；适用许可证及再分发条件以随包文件为准。参见 [第三方声明](THIRD_PARTY_NOTICE.md)。

## 源码与构建 / Source and build

`src/` 包含 C# 核心、安装器、卸载脚本和测试入口；构建依赖外部原始工作区的 7-Zip Zstandard 和 SSE/Java 文件。分卷测试样本来源和哈希见 src/fixtures.csv。
