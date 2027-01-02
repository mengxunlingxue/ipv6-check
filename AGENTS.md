# IPv6 Check 发布约定

用户要求每次发布都在同一个 GitHub Release 中同时上传 macOS 和 Windows 两个版本。Windows 的 Actions 构建链接不能代替 Release 附件。

- 依据 README 的双平台发布流程，以同一源码提交和版本号构建两端。macOS 应用和 DMG 都需完成 Developer ID 签名、公证和票据装订。DMG 只显示可直接双击运行的应用，不放「应用程序」快捷方式。Windows 需通过 Windows portable 测试。Apple 公证和 Windows 构建使用的 ZIP 仅作中间文件，不上传到 Release。
- 先运行 `python3 script/release.py prepare`，在同一个草稿中备齐 `IPv6Check-macOS.dmg`、`IPv6Check.exe`、`SHA256SUMS.txt` 和 `MD5SUMS.txt`。任一附件缺失或校验失败时，保持草稿状态。
- 公开后运行 `python3 script/release.py verify` 回下载核对四个文件，交付两个平台的 Release 下载直链并注明实际签名状态。
