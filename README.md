# Zwift Companion 离线补丁工具（ZofflineCompanionPatcher）

仓库：https://github.com/kazuki-hehe/ZofflineCompanionPatcher

从源码构建（需要 .NET 8 SDK）：

```powershell
git clone https://github.com/kazuki-hehe/ZofflineCompanionPatcher.git
cd ZofflineCompanionPatcher
dotnet build -c Release
# 单文件便携版：
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -o dist
```

`Assets\apktool.jar`（15 MB）已随仓库提交，构建后会自动内嵌进 exe，因此程序在完全离线的机器上也能反编译/回编译。图标源图为 `Assets\source-icon.png`，重新生成 ICO 执行 `scripts\build-ico.ps1`（需 Windows PowerShell 5.1，因依赖 System.Drawing）。

用 C# + WPF（.NET 8）写的 Windows 桌面程序，把 [fatsbrown/zoffline-companion](https://github.com/fatsbrown/zoffline-companion) 的 `patch-zca.ps1` 流程打包成一次点击：

```
adb pull 设备上的 Zwift Companion
  → apktool d 反编译
  → 修改 res/xml/remote_config_defaults.xml（react_native_fitness_view: false → true）
  → apktool b 重新打包
  → apk-mitm 去证书固定 + 注入 cert-zwift-com.pem 并重新签名
  → 可选 adb install -r 直接装回手机
```

内置工具链（首次使用自动下载到程序目录 `tools\`，绿色便携；程序目录不可写时回落到 `%LocalAppData%\ZofflineCompanionPatcher\tools`）：

| 工具 | 用途 | 版本 |
| --- | --- | --- |
| [Android Platform-Tools](https://developer.android.com/tools/releases/platform-tools) | adb 读取设备 / 安装 APK | latest（自动拉取） |
| [Apktool](https://github.com/iBotPeaches/Apktool) | 反编译 / 回编译 APK | 3.0.3（已内嵌进 exe，启动时自动释放，免下载） |
| Node.js | apk-mitm 运行环境 | 优先 22 LTS（缺失时自动下载） |
| [apk-mitm](https://github.com/niklashigi/apk-mitm) | 去证书固定 + 证书注入 + 签名 | 1.3.0 |
| Java（JRE 8+） | Apktool / apk-mitm 依赖 | 系统已有则复用，否则自动下载 Temurin 17 |

## 使用步骤

1. 双击 `ZofflineCompanionPatcher.exe`。
2. 首次启动点击「准备 / 修复」，等待工具链自动下载完成（只需一次）。
3. 手机打开「开发者选项 → USB 调试」，数据线连电脑，点「刷新」选中设备。
4. 确认补丁选项（默认已勾选「启用离屏骑行视图」）。
5. 点「开始一键打补丁」。产物在输出目录：
   - `zca-patched-<版本>-<时间>.apk`
   - `zca-patched.apk`（最新副本）
6. 勾选「完成后自动安装到设备」可直接装回手机；因为签名与原版不同，安装前会自动卸载原版（会清除 Companion 本地数据）。
7. 左下角可填入 zoffline 服务器的局域网 IP，一键生成 `hosts.txt`（供 zwift-offline 的 Virtual Hosts 使用）。

## 命令行模式（可脚本化 / 无人值守）

```powershell
# 只准备工具链
ZofflineCompanionPatcher.exe --prepare-tools

# 直接用本地 APK 打补丁（不连设备）
ZofflineCompanionPatcher.exe --patch-local D:\zca.apk D:\out
# 跳过 remote config 修改（只做证书注入，用于排查）
ZofflineCompanionPatcher.exe --patch-local D:\zca.apk D:\out --no-config
```

执行结果写入 `%LocalAppData%\ZofflineCompanionPatcher\cli-result.txt`，完整日志见同目录 `logs\`。

## 目录结构

```
ZofflineCompanionPatcher/
├─ App.xaml(.cs)              应用入口、命令行模式、全局异常兜底
├─ MainWindow.xaml(.cs)       主界面（自定义标题栏、日志自动滚动）
├─ Themes/Theme.xaml          深色主题（Zwift 橙 #FF6A00）
├─ Core/
│  ├─ Toolchain.cs            工具链探测 / 下载 / npm 安装 apk-mitm
│  ├─ AdbClient.cs            设备枚举、pm path、pull、install、uninstall
│  ├─ PatchPipeline.cs        一键流水线与 7 个步骤状态
│  ├─ ProcessRunner.cs        外部进程执行、逐行日志、取消支持
│  ├─ Logger.cs / AppSettings.cs / AppPaths.cs
├─ ViewModels/                MVVM（MainViewModel、步骤 / 工具条目）
├─ Assets/cert-zwift-com.pem  内置证书（嵌入资源）
└─ Assets/app.ico             程序图标
```

## 实现要点

- **证书内嵌**：`cert-zwift-com.pem`（`*.zwift.com` 自签 + 私钥）作为嵌入资源编译进 exe，运行时释放到 `%LocalAppData%\ZofflineCompanionPatcher\`，也支持在界面里换成自定义 PEM。
- **配置补丁**：正则 `(<key>\s*react_native_fitness_view\s*</key>\s*<value>\s*)false(\s*</value>)` 精确替换，若值为 `true` 则跳过，若找不到该项会明确提示「APK 版本可能已更新」而不是静默成功。
- **npm 安装**：不经过 `cmd /c` 的引号地狱，直接用 `node.exe npm-cli.js install apk-mitm@1.3.0`，并把 `tools\` 内的 node 目录注入 PATH。
- **进程管理**：所有外部命令逐行回显到日志面板，可随时「取消」（杀进程树）。
- **可回查**：每次运行的工作目录 `输出目录\.work\<时间戳>\`，勾选「保留中间文件」可保留反编译结果用于排查。

## 常见问题

- **安装报 `INSTALL_FAILED_UPDATE_INCOMPATIBLE`**：补丁包签名不同，必须勾选「安装前先卸载原版」。
- **Companion 图片加载不出来**：`hosts.txt` 里不要加 `cdn.zwift.com`，Companion 需要从官方服务器下载图片。
- **连接不上 zoffline**：手机与服务器需同一局域网，Android 设置里关闭「私人 DNS」，并在 Virtual Hosts 中启用 hosts.txt。
- **工具链下载失败**：多为网络问题，可先手动安装 Java / Node；Apktool 3.0.3 已内嵌在 exe 里，不依赖网络。

## v1.3.1

- 图标统一使用原稿整图（Z + 加号 + COMPANION），不再对小尺寸做符号裁切；10 档尺寸全部由原图缩放，四角按 0.22 比例切圆角（alpha 遮罩 + AND mask，任务栏/资源管理器透明角正常）。
- 标题栏标记同步改为圆角整图。

## v1.3.0

- 图标改用原图直接生成：`Assets\source-icon.png`（用户提供的 Zwift Companion 品牌图）缩放出 10 档 ICO — 16/20/24/32/40 走「Z+ 加号」符号裁切，48/64/96/128/256 保留完整图案（含 COMPANION 字样）。
- 全局配色改为与图标同源的蓝色系：主色 `#1B8FCC`（取自图标底色），背景 `#0A1218` / 面板 `#121B24` / 边框 `#22313D`，成功/警告/错误色保留。
- 标题栏标记换成图标符号图 `Assets\app-mark.png`；版本徽标与状态栏版本号改为从程序集版本动态读取（不再写死）。
- 修复 Apktool 状态永远显示「版本不匹配」的判断错误。

## v1.2.1

- 图标双源策略：16 / 20 / 24 / 32 / 40 / 48 用「仅 Z+ 符号」的裁剪版（避免底部 COMPANION 文字缩到 16px 糊成白条），64 / 96 / 128 / 256 用完整版（Z+ 加号 + COMPANION）。ICO 共 10 档，任务栏、资源管理器、Alt+Tab 全部覆盖。
- 图标源图：`Assets\app.png`（512）；裁剪与打包脚本在 `scripts\build-ico.ps1`、`scripts\make-small-icon.ps1`，换图后可直接重跑。

## v1.2.0

- 程序图标换成 Zwift Companion 风格（Z + 加号，蓝底），多尺寸 ICO（16/20/24/32/40/48/64/96/128/256），任务栏、资源管理器、标题栏统一生效。

## v1.1.0 修复记录

- **回编译报 `could not exec (exit code = 1)` / `attribute state_dragged not found`**：根因是 Apktool 2.x 分支解码新版 Companion（targetSdk 36）时会丢掉 AndroidX 库属性定义（`state_dragged`、`framePosition`、`layout_collapseMode` 等），aapt2 链接阶段必然失败。已改为内置 **Apktool 3.0.3**（3.x 会正常输出 `<attr name="..."/>` 占位定义），并把 `apktool.jar` 直接嵌进 exe，启动时自动释放到 `tools\`，无需联网。
- 反编译 / 回编译的 Java 进程加上 `-Xmx2048M`，避免大 APK（150 MB+）资源编译时堆内存不足。
- 旧版 `tools\apktool.jar` 会被自动替换为 3.0.3（用 `tools\apktool.version` 版本标记校验）。

## 免责声明

Zwift 是 Zwift, Inc. 的商标，本工具与其无任何关联；补丁仅用于 zwift-offline 自建服务器的离线使用场景。
