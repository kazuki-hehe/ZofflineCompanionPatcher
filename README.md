# ZofflineCompanionPatcher

一键为 [zwift-offline](https://github.com/zoffline/zwift-offline) 生成已打补丁的 **Zwift Companion (Android)** APK。

C# + WPF / .NET 8 · Windows x64 · 内置工具链，离线可用 · 简体中文 / 繁體中文 / English / 日本語

![界面](docs/screenshot.png)

<details>
<summary>English UI</summary>

![English UI](docs/screenshot-en.png)

</details>

## 流水线

```
adb 取包 → apktool d → 改 react_native_fitness_view: false → true
        → apktool b → apk-mitm 去证书固定 + 注入 cert-zwift-com.pem 重签 → adb install
```

## 内置工具

| 工具 | 版本 | 说明 |
| --- | --- | --- |
| [Apktool](https://github.com/iBotPeaches/Apktool) | 3.0.3 | 内嵌在 exe 内，免下载。**必须 3.x**，2.x 解码 targetSdk 36 的 Companion 会丢 AndroidX 属性定义 |
| [Platform-Tools](https://developer.android.com/tools/releases/platform-tools) | latest | adb 取包 / 安装 |
| [apk-mitm](https://github.com/niklashigi/apk-mitm) | 1.3.0 | 去证书固定 + 重签 |
| Node.js | 22 LTS | apk-mitm 运行环境 |
| Java | JRE 8+ | 系统已有则复用，否则自动下载 Temurin 17 |

工具默认放在程序目录 `tools\`（绿色便携）；目录不可写时回落到 `%LocalAppData%\ZofflineCompanionPatcher\tools`。

## 使用

1. 运行 `ZofflineCompanionPatcher.exe`，首次点「准备 / 修复」等工具链就绪。
2. 右上角可切换界面语言，选择会记住。
2. 手机开启 USB 调试并连接，点「刷新」选择设备；也可直接用本地 APK。
3. 点「开始一键打补丁」。产物：`zca-patched.apk` 与带版本号的副本。
4. 勾选「完成后自动安装到设备」可直接装回手机（签名不同，会先卸载原版）。

## 命令行

```powershell
ZofflineCompanionPatcher.exe --prepare-tools
ZofflineCompanionPatcher.exe --patch-local <apk> <outdir> [--no-config] [--keep-intermediate]
```

## 构建

```powershell
git clone https://github.com/kazuki-hehe/ZofflineCompanionPatcher.git
cd ZofflineCompanionPatcher
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist
```

图标源图 `Assets/source-icon.png`，重新生成 ICO：`scripts\build-ico.ps1`（需 Windows PowerShell 5.1）。

## 下载

[Releases](https://github.com/kazuki-hehe/ZofflineCompanionPatcher/releases) · 提供单文件 exe 与预置 tools 的离线压缩包。

## 注意

- 补丁包安装前需卸载原版（会清除 Companion 本地数据）。
- `hosts.txt` 里不要加 `cdn.zwift.com`，Companion 需从官方服务器取图。
- 手机与 zoffline 服务器需同一局域网，并关闭 Android 的「私人 DNS」。

## 免责

Zwift 是 Zwift, Inc. 的商标，本项目与其无任何关联；补丁仅供 zwift-offline 自建服务器场景使用。
