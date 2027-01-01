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
