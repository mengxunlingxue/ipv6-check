# IPv6 Check · IPv6 检测

A small bilingual utility for Windows and macOS 13+ that watches interface addresses and lets you turn IPv6 on or off for all manageable physical adapters, or for one at a time.

面向 Windows 和 macOS 的中英文 IPv6 检测工具。应用运行时监听网络变化，退出后没有常驻服务。界面跟随系统首选语言。

[下载 macOS 版（DMG）](https://github.com/mengxunlingxue/ipv6-check/releases/latest/download/IPv6Check-macOS.dmg) · [下载 Windows 版（EXE）](https://github.com/mengxunlingxue/ipv6-check/releases/latest/download/IPv6Check.exe) · [最新发布说明](https://github.com/mengxunlingxue/ipv6-check/releases/latest) · [SHA-256 校验清单](https://github.com/mengxunlingxue/ipv6-check/releases/latest/download/SHA256SUMS.txt) · [MD5 校验文件](https://github.com/mengxunlingxue/ipv6-check/releases/latest/download/MD5SUMS.txt)

## 0.2.3 使用说明

Windows 版修复了从 Parallels 共享下载目录等 UNC 路径启动时因读取图标而闪退的问题。Windows 11 ARM64 和 x64 使用同一个 `IPv6Check.exe`。macOS 同步更新版本号，使用方式不变。

- 主界面固定显示 **一键开启 IPv6** 和 **一键关闭 IPv6**。按钮上的数字表示这次会改变状态的网卡数，例如 **一键开启 IPv6（2 张）**。初次检测和读取失败时不显示数字。两个按钮都作用于所有可管理的物理网卡，包括未连接、没有地址或只有本地地址的网卡。VPN、虚拟网卡和无法确认身份的接口只读。
- 一键开启会启用所有已关闭 IPv6 的物理网卡，包括此前手动关闭的网卡。一键关闭只修改当前已开启 IPv6 的物理网卡。没有网卡需要切换时，对应按钮置灰。启动应用不会自动更改网络设置。
- 有恢复记录时，点击 **仅恢复本工具关闭的网卡** 可保留原本手动关闭的网卡状态。展开网卡仍可单独操作。
- 连续关闭多张网卡会合并恢复记录。单独开启只清除该网卡已验证成功的记录。退出时的恢复仅处理本工具记录的网卡。
- 操作期间显示进度并暂时禁用开关。成功提示表示协议绑定或协议开关已经核实，不保证此时已经获得地址。
- 两端跟随系统应用主题。Windows 会根据显示器 DPI 调整字体、控件、可见列表行数，小屏可滚动。

### 自动检查更新

应用启动后和持续运行期间每 24 小时，后台访问 [GitHub 最新正式版本](https://github.com/mengxunlingxue/ipv6-check/releases/latest)。使用三段数字标签，例如 v0.2.3。仅发现更高版本时显示发布页链接，点击在浏览器查看，不自动下载或安装。仅推送提交或生成 Actions 构建产物不会触发新版本提示。

本仓库已公开，正常检查更新无需配置 GitHub 令牌。离线、遇到 API 限流或没有已发布版本时，更新检查静默失败，网络检测独立运行。如需使用可选的 `IPV6CHECK_GITHUB_TOKEN`，请使用仅限本仓库、Contents 只读的令牌，不要将其提交到仓库或打入分发包。参见 [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)。

### 本机诊断

- Windows 日志保存在 `%LOCALAPPDATA%\IPv6Check\diagnostics.log`，超过 64 KiB 时滚动，保留一份旧日志。优先通过系统 WMI 查询绑定，查询失败时回退到 PowerShell。写操作仍需 Windows PowerShell 和 UAC 授权。
- macOS 使用「控制台」查看子系统 `io.github.mengxunlingxue.ipv6-check`、类别 `diagnostics`。扫描和修改在串行后台队列执行。
- 应用日志只含事件、错误码或操作数量，不写入网卡名称、IP 地址和令牌。更新请求不附带检测结果。

## Windows 免安装版

适用于 Windows 10 / 11，依赖 .NET Framework 4.8、Windows PowerShell 5.1 和 NetAdapter 模块。[下载 Windows 免安装版](https://github.com/mengxunlingxue/ipv6-check/releases/latest/download/IPv6Check.exe)后直接运行 `IPv6Check.exe`。程序未签名，企业策略可能阻止运行。

如需校验下载文件，请在 PowerShell 执行 `Get-FileHash .\IPv6Check.exe -Algorithm SHA256`，将结果与同版本 `SHA256SUMS.txt` 中的 `IPv6Check.exe` 条目对照。如需 MD5，执行 `Get-FileHash .\IPv6Check.exe -Algorithm MD5`，与 `MD5SUMS.txt` 对照。

- 启动、地址或网络可用状态变化、休眠唤醒时自动扫描。点击网卡查看本机地址。2000::/3 是提示依据，不验证实际 VPN 出口。
- 点击关闭后重新检测，并请求 UAC 授权。仅目标物理网卡的 ms_tcpip6 绑定会被调整，其他网卡仅显示。绑定变更可能短暂断网，影响依赖 IPv6 的服务，请先在测试环境验证。[Microsoft 说明](https://learn.microsoft.com/en-us/troubleshoot/windows-server/networking/configure-ipv6-in-windows)
- **一键开启 IPv6** 会启用所有检测到已关闭 IPv6 绑定的物理网卡，包括手动或由其他软件关闭的网卡。无公网地址、仅有本地地址或网线未连接，并不代表绑定已关闭。虚拟网卡不参与操作。
- 恢复操作独立于两个批量开关。成功开启的网卡会从待恢复记录中移除，暂时缺失或未成功开启的记录会保留。
- 应用在当前用户 HKCU\Software\IPv6Check 保存待恢复的网卡 GUID，退出可选择恢复。请使用同一 Windows 用户操作。若网卡暂不可用，请接回后再恢复。删除程序前先恢复，删除 EXE 不会撤销系统更改。
- 不安装服务，不改全局 IPv6 注册表策略。公司策略限制 PowerShell 或管理员授权时，请联系 IT。

在 Windows 上用 PowerShell 执行 `./Windows/build.ps1 -Test`，可生成 dist/windows/IPv6Check.exe。测试使用模拟网卡验证写入路径，真实网卡仅做读取。实机 UAC、断网重连和飞连兼容性仍需验证。

## macOS 免安装版

[下载 IPv6 Check v0.2.3](https://github.com/mengxunlingxue/ipv6-check/releases/download/v0.2.3/IPv6Check-macOS.dmg) · [发布说明](https://github.com/mengxunlingxue/ipv6-check/releases/tag/v0.2.3) · [SHA-256 校验文件](https://github.com/mengxunlingxue/ipv6-check/releases/download/v0.2.3/SHA256SUMS.txt) · [MD5 校验文件](https://github.com/mengxunlingxue/ipv6-check/releases/download/v0.2.3/MD5SUMS.txt)

适用于 macOS 13 及以上版本，支持 Apple Silicon 和 Intel。打开 `IPv6Check-macOS.dmg`，双击映像中的 `IPv6 Check.app` 即可运行，无需安装。用完可点击工具栏的 **退出并推出映像**，也可以正常退出后在访达中手动推出。应用和 DMG 均已使用 Developer ID Application 签名、通过 Apple 公证并附加票据。

如需校验下载文件，请将 DMG 和校验文件放在同一目录，在该目录执行 `grep '  IPv6Check-macOS\.dmg$' SHA256SUMS.txt | shasum -a 256 -c -`。如需 MD5，执行 `md5 -q IPv6Check-macOS.dmg`，与 `MD5SUMS.txt` 中对应文件名的值对照。

只有从可识别的只读 DMG 根目录运行时才显示推出按钮。取消退出或恢复失败会保留挂载。系统若提示映像正被占用，请关闭其他使用映像的程序后在访达中手动推出。

本版已通过 13 项逻辑与本机只读测试、Apple Silicon 只读映像启动与推出测试和 Gatekeeper 检查。尚未在 Intel 真机上测试，也未实测管理员授权和网卡设置变更。

- 使用 Network、SystemConfiguration 和 getifaddrs 在本地检测，不上传地址。
- 将 2000::/3 地址作为公网候选提示。地址存在并不能证明 VPN 绕行或实际出口 IP。
- 仅操作当前网络位置中已启用、系统识别为 Wi-Fi 或以太网且设备名为 en 加数字的网络服务。VPN、网桥和其他接口只展示。操作可能暂时影响连接并要求管理员授权。
- 批量开关根据网络服务的 IPv6 协议启用状态选择目标。修改前会重新检查网卡范围，网卡发生变化时请检查后重试。
- 已确认开启的目标会从恢复记录移除，缺失或未能确认的服务保留记录。
- 通过切换网络服务的 IPv6 协议启用状态保留配置。当前用户的偏好设置记录服务 ID。恢复仅处理已记录服务。如更换网络位置，请切回原位置后恢复。
- 退出时可选择恢复。若保留更改，删除应用前请重新打开并恢复。

## macOS 构建和检查

需要 Swift 5.9 或更新工具链及 macOS SDK，无第三方依赖。

```sh
./script/test.sh
./script/build_and_run.sh --package
```

测试脚本只读，不会更改系统设置。安装完整 Xcode 后也可以使用 swift test。
构建输出为 `dist/IPv6 Check.app`，包含 Apple Silicon 和 Intel 架构。`--package` 还会在 `.build/` 生成仅供 Apple 公证使用的临时 ZIP。不传 `--package` 时构建后尝试启动。

## 界面预览

直接打开 [index.html](index.html) 体验示例数据和模拟操作。[初版设计图](concept.png) 仅供参考，后续已改为自动监测。

## 图标与 Developer ID 分发

构建脚本从 Resources/AppIcon.png 生成 16 到 1024 像素的图标，合并为 AppIcon.icns 后写入应用资源。未设置 SIGN_IDENTITY 时仅做本地临时签名。

1. 使用已加入 Apple Developer Program 的团队。若已有 Developer ID Application 证书和配套私钥，将两者导入本机登录钥匙串。否则由账户持有人在 Xcode 的 Settings → Accounts（Apple Accounts）中选择团队，进入 Manage Certificates，通过 + 创建 Developer ID Application。也可以按 [Apple 证书指南](https://developer.apple.com/help/account/certificates/create-developer-id-certificates/) 使用开发者网站和本机生成的 CSR。
2. 执行 `security find-identity -v -p codesigning`，确认有效身份中包含 Developer ID Application。将下方占位值换成该身份的完整名称或证书指纹。

```sh
export SIGN_IDENTITY='Developer ID Application: YOUR NAME (TEAMID)'
./script/build_and_run.sh --package
codesign -dv --verbose=4 "dist/IPv6 Check.app"
```

3. 确认输出包含正确的 Developer ID Application、团队、时间戳和 runtime。首次使用时，交互式配置公证凭据并保存到钥匙串。不要提交私钥或密码。下方 submit 会将应用包提交给 Apple，确认准备分发后再运行。

```sh
xcrun notarytool store-credentials IPv6Check-notary
xcrun notarytool submit .build/IPv6Check-notary.zip --keychain-profile IPv6Check-notary --wait
```

4. 等待应用公证结果为 `Accepted` 后，装订应用票据并制作仅显示应用本身的免安装 DMG 并签名。将 DMG 再提交一次公证。

```sh
app="dist/IPv6 Check.app"
xcrun stapler staple "$app" &&
xcrun stapler validate "$app" &&
spctl --assess --type execute --verbose=4 "$app" &&
./script/package_dmg.sh &&
TAG="v$(plutil -extract CFBundleShortVersionString raw "$app/Contents/Info.plist")" &&
DMG="dist/$TAG/IPv6Check-macOS.dmg" &&
xcrun notarytool submit "$DMG" --keychain-profile IPv6Check-notary --wait
```

5. 等待 DMG 公证结果也为 `Accepted` 后，装订并验证最终映像。

```sh
xcrun stapler staple "$DMG" &&
xcrun stapler validate "$DMG" &&
spctl --assess --type open --context context:primary-signature --verbose=2 "$DMG"
```

参见 [Apple 公证指南](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)。

## 同时发布 macOS 和 Windows

每个版本都在同一个 GitHub Release 中提供 `IPv6Check-macOS.dmg`、`IPv6Check.exe`、`SHA256SUMS.txt` 和 `MD5SUMS.txt`。两端客户端都查询最新正式版，因此必须在公开之前备齐四个附件。

1. 同步两端版本号并推送源码。用同一提交构建 macOS 版并完成签名、公证和票据装订。将最终 DMG 放在 `dist/vX.Y.Z/IPv6Check-macOS.dmg`。
2. 确认该提交的 [Windows portable](https://github.com/mengxunlingxue/ipv6-check/actions/workflows/windows.yml) 测试通过。如果没有自动构建，在该提交所在分支运行 Run workflow。下载该次运行的 `IPv6Check-Windows` 构建产物，将原始 ZIP 存为 `.build/IPv6Check-Windows.zip`。它只用于核验和提取 EXE，不上传到 Releases。
3. 在构建用的 Mac 上运行下列命令。将 `TAG` 换为本次标签，将 `RUN_ID` 换为 Windows 构建页面地址中 `/runs/` 后的数字。

```sh
TAG=vX.Y.Z
RUN_ID=123456789
WIN_ZIP=.build/IPv6Check-Windows.zip
python3 script/release.py prepare "$TAG" --run "$RUN_ID" --windows-zip "$WIN_ZIP"
```

脚本只读挂载 DMG，检查映像与应用的签名、公证、版本和双架构。核对 Windows 构建提交、测试结果和原始 ZIP 摘要后，将 `IPv6Check.exe` 提取到 `dist/$TAG/`，再为最终 DMG 和 EXE 分别生成 SHA-256 和 MD5 清单。

4. 如已登录 [GitHub CLI](https://cli.github.com/manual/gh_release_create)，用下列命令发布新标签。脚本先创建草稿，核对四个附件的名称、上传状态和摘要后才公开，并回下载核验。若中途失败，请先检查已有草稿。

```sh
python3 script/release.py publish "$TAG" --run "$RUN_ID" --windows-zip "$WIN_ZIP" --notes /path/to/release-notes.md
```

使用 GitHub 网页时，将标签指向经过验证的提交，在同一份草稿中上传 DMG、EXE 和两份校验清单。确认四个附件均上传完成后再发布。发布后执行 `python3 script/release.py verify "$TAG"`，核对公开下载与本地文件一致。
