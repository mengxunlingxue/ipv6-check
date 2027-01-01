# IPv6 Check · IPv6 检测

A small bilingual SwiftUI utility for macOS 13+ that watches interface addresses and lets you disable and restore IPv6 on eligible network services.

面向 macOS 13 及以上版本的中英文 IPv6 检测工具。应用运行时监听网络变化，退出后没有常驻服务。界面跟随系统首选语言。

## 当前状态

开发预览版。已验证地址分类、网卡筛选和本机只读扫描。应用包采用本地临时签名，尚未完成 Developer ID 签名、公证、窗口运行和实际网络变更验证。请勿作为正式版本分发。

- 使用 Network、SystemConfiguration 和 getifaddrs 在本地检测，不上传地址。
- 将 2000::/3 地址作为公网候选提示。地址存在并不能证明 VPN 绕行或实际出口 IP。
- 只对当前网络位置中已启用、持有候选地址的 en 加数字接口执行关闭。其他接口只展示。点击前请检查网卡列表，操作可能影响网络连接并要求管理员授权。
- 通过切换网络服务的 IPv6 协议启用状态保留配置。当前用户的偏好设置记录服务 ID。恢复仅处理已记录服务。如更换网络位置，请切回原位置后恢复。
- 退出时可选择恢复。若保留更改，删除应用前请重新打开并恢复。

## 构建和检查

需要 Swift 5.9 或更新工具链及 macOS SDK，无第三方依赖。

```sh
./script/test.sh
./script/build_and_run.sh --package
```

测试脚本只读，不会更改系统设置。安装完整 Xcode 后也可以使用 swift test。
构建输出为 dist/IPv6 Check.app 和 dist/IPv6Check-macOS.zip，包含 Apple Silicon 和 Intel 架构。不传 --package 时构建后尝试启动。

## 界面预览

直接打开 [index.html](index.html) 体验示例数据和模拟操作。[初版设计图](concept.png) 仅供参考，后续已改为自动监测。

## 图标与 Developer ID 分发

构建脚本从 Resources/AppIcon.png 生成 16 到 1024 像素的图标，合并为 AppIcon.icns 后写入应用资源。未设置 SIGN_IDENTITY 时仅做本地临时签名。

1. 使用已加入 Apple Developer Program 的团队。若已有 Developer ID Application 证书和配套私钥，将两者导入本机登录钥匙串。否则由账户持有人在 Xcode 的 Settings → Accounts（Apple Accounts）中选择团队，进入 Manage Certificates，通过 + 创建 Developer ID Application。也可以按 [Apple 证书指南](https://developer.apple.com/help/account/certificates/create-developer-id-certificates/) 使用开发者网站和本机生成的 CSR。
2. 执行 `security find-identity -v -p codesigning`，确认有效身份中包含 Developer ID Application。将下方占位值换成该身份的完整名称或证书指纹。

```sh
SIGN_IDENTITY='Developer ID Application: YOUR NAME (TEAMID)' ./script/build_and_run.sh --package
codesign -dv --verbose=4 "dist/IPv6 Check.app"
```

3. 确认输出包含正确的 Developer ID Application、团队、时间戳和 runtime。首次使用时，交互式配置公证凭据并保存到钥匙串。不要提交私钥或密码。下方 submit 会将应用包提交给 Apple，确认准备分发后再运行。

```sh
xcrun notarytool store-credentials IPv6Check-notary
xcrun notarytool submit dist/IPv6Check-macOS.zip --keychain-profile IPv6Check-notary --wait
```

4. 只有结果为 Accepted 后，才给原应用附加票据、校验并重新压缩。直接分发最后生成的 ZIP，无需重新编译。

```sh
app="dist/IPv6 Check.app"
xcrun stapler staple "$app" &&
xcrun stapler validate "$app" &&
spctl --assess --type execute --verbose=4 "$app" &&
ditto -c -k --keepParent "$app" dist/IPv6Check-macOS-notarized.zip
```

参见 [Apple 公证指南](https://developer.apple.com/documentation/security/notarizing-macos-software-before-distribution)。
