# Gal Unzip Tools

免费开源的 Windows 7-Zip 右键增强组件。提供两个独立的传统右键菜单：**智能解压**与**深层解压**，支持现有后端的 LZ4 与 SSE ENC 解包。

A free and open-source Windows 7-Zip context-menu enhancement with smart extraction, recursive extraction, LZ4 and SSE ENC support.

## 功能 / Features

- **智能解压 / Smart extraction**：单一顶层目录直接解压；多个顶层条目或散文件自动创建同名目录。
- **深层解压 / Recursive extraction**：自动继续解开嵌套压缩包，并报告失败层级。
- **LZ4 与 ENC**：沿用既有解压后端；ENC 提示输入密码，中文密码请勾选输入框旁的中文输入提示选项。
- **Windows 右键菜单**：Windows 11 通过「显示更多选项」访问两个独立入口；不提供新式一级菜单，不修改原 7-Zip 默认打开方式。

## 版本状态 / Release status

**GUT-001-R04** 是当前正式使用基线，计划作为 **v1.0.0** 首发版本。维护者已确认在 Windows 环境中完成安装、现场测试并投入日常使用。该确认不代表每个测试矩阵项目（包括 Windows 10）均经过独立复测。公开二进制 Release 尚未上传；发布时需附对应源码、组件许可证及校验信息。

## 第三方组件 / Third-party components

使用 7-Zip Zstandard（Tino Reichardt / mcmilk）、SSE File Encryptor（Paranoia Works）及 Eclipse Temurin Java。第三方组件归各自权利人所有；适用许可证及再分发条件以随包文件为准。参见 [第三方声明](THIRD_PARTY_NOTICE.md)。

## 源码与构建 / Source and build

原始 R04 审核交付中的 `src/` 包含 C# 核心、安装器、卸载脚本和测试入口；构建依赖外部原始工作区的 7-Zip Zstandard 和 SSE/Java 文件。公开源码及构建材料将在核验后补齐。
