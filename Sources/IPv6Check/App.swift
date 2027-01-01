import SwiftUI
import Network
import SystemConfiguration

final class Delegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard !Settings.saved.isEmpty else { return .terminateNow }
        let alert = NSAlert()
        alert.messageText = tr("退出前恢复 IPv6？","Restore IPv6 before quitting?")
        alert.informativeText = tr("直接退出将保留更改，可重新打开应用恢复。","If you quit without restoring, reopen the app to restore later.")
        alert.addButton(withTitle:tr("恢复并退出","Restore and quit"))
        alert.addButton(withTitle:tr("取消","Cancel"))
        alert.addButton(withTitle:tr("直接退出","Quit without restoring"))
        switch alert.runModal() {
        case .alertFirstButtonReturn:
            do { try Settings.change(Settings.saved,restore:true); return .terminateNow }
            catch { NSAlert(error:error).runModal(); return .terminateCancel }
        case .alertThirdButtonReturn: return .terminateNow
        default: return .terminateCancel
        }
    }
}

@main struct IPv6Check: App {
    @NSApplicationDelegateAdaptor(Delegate.self) var delegate
    var body: some Scene {
        Window(tr("IPv6 检测","IPv6 Check"), id:"main") { Panel() }
            .windowResizability(.contentSize)
    }
}

final class Monitor: ObservableObject {
    @Published var rows = [Adapter]()
    @Published var saved = Settings.saved
    @Published var failed = false
    @Published var help = false
    @Published var message: String?
    private let path = NWPathMonitor()
    private var store: SCDynamicStore?
    private var pending: DispatchWorkItem?

    init() {
        path.pathUpdateHandler = { [weak self] _ in self?.schedule() }
        path.start(queue:.main)
        let callback: SCDynamicStoreCallBack = { _,_,_ in
            NotificationCenter.default.post(name:.init("IPv6Changed"),object:nil)
        }
        store = SCDynamicStoreCreate(nil,"IPv6 Check" as CFString,callback,nil)
        if let store {
            let patterns = ["State:/Network/Interface/.*/IPv6","Setup:/Network/Service/.*/IPv6","State:/Network/Interface/.*/Link"]
            SCDynamicStoreSetNotificationKeys(store,nil,patterns as CFArray)
            SCDynamicStoreSetDispatchQueue(store,.main)
        }
        refresh()
    }
    deinit { path.cancel() }
    func schedule() {
        pending?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.refresh() }
        pending = item
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5,execute:item)
    }
    func refresh() {
        saved = Settings.saved
        do { rows = try Settings.scan(); failed = false }
        catch { failed = true; rows = [] }
    }
    func toggle() {
        let ids = saved.isEmpty ? Settings.targets(rows) : saved
        let restoring = !saved.isEmpty
        refresh()
        guard restoring || (!failed && Settings.targets(rows) == ids) else {
            message = tr("网络已变化，请检查网卡后重试。","Network changed. Review the adapters and try again.")
            return
        }
        do { try Settings.change(ids,restore:restoring) }
        catch { message = error.localizedDescription }
        refresh()
        schedule()
    }
}

struct Panel: View {
    @StateObject private var model = Monitor()
    var warning: Bool { model.failed || model.rows.contains(where: \.hasGlobal) }
    var restore: Bool { !model.saved.isEmpty }
    var tint: Color { warning ? .orange : .green }
    var title: String {
        if model.failed { return tr("检测失败","Check failed") }
        if warning { return tr("检测到公网 IPv6","Public IPv6 detected") }
        if restore && model.saved.isSubset(of:Set(model.rows.filter { !$0.enabled }.map(\.id))) {
            return tr("所选网卡 IPv6 已关闭","IPv6 disabled on selected adapters")
        }
        return tr("未检测到公网 IPv6","No public IPv6 detected")
    }
    var note: String {
        if model.failed { return Settings.failure.localizedDescription }
        if warning { return tr("使用飞连VPN时，IPv6地址不在公司IP白名单内。\n请关闭IPv6使用。","IPv6 addresses are not on the company’s IP allowlist.\nPlease disable IPv6 when using Feilian VPN.") }
        if restore { return tr("已保留原有网络配置，可随时恢复。","Your previous settings are available to restore.") }
        return tr("网络变化时会自动检测。","Checks run automatically when your network changes.")
    }
    var body: some View {
        VStack(spacing:14) {
            ZStack {
                ForEach(1...2,id:\.self) { i in
                    Circle().stroke(tint.opacity(0.18)).frame(width:CGFloat(101+i*20))
                }
                Image(systemName:warning ? "exclamationmark.shield.fill" : "checkmark.shield.fill")
                    .font(.system(size:91)).foregroundStyle(tint.gradient).shadow(color:tint.opacity(0.24),radius:10,y:6)
            }.frame(height:145)
            Text(title).font(.system(size:25,weight:.bold)).minimumScaleFactor(0.75).lineLimit(1)
            Text(note).multilineTextAlignment(.center).foregroundStyle(.secondary).frame(minHeight:40)
            Button(action:model.toggle) {
                Text(restore ? tr("一键恢复 IPv6","Restore IPv6") : tr("一键关闭 IPv6","Disable IPv6"))
                    .font(.headline).frame(maxWidth:.infinity,minHeight:28)
            }.buttonStyle(.borderedProminent).controlSize(.large).padding(.horizontal,14)
                .disabled(!restore && Settings.targets(model.rows).isEmpty)
            HStack {
                Text(tr("网卡详情","Network adapters")).font(.headline)
                Spacer()
                Circle().fill(model.failed ? Color.orange : Color.green).frame(width:8,height:8)
                Text(model.failed ? tr("读取失败","Read failed") : tr("自动监测中","Monitoring")).foregroundStyle(.secondary)
            }.padding(.top,10)
            ScrollView {
                VStack(spacing:0) {
                    ForEach(model.rows) { row in
                        DisclosureGroup {
                            Text(([row.device] + row.addresses).joined(separator:"\n"))
                                .font(.system(.caption,design:.monospaced)).textSelection(.enabled).padding(.bottom,8)
                        } label: {
                            HStack {
                                Image(systemName:row.name.contains("Wi-Fi") ? "wifi" : "network").frame(width:22)
                                Text(row.name).lineLimit(1)
                                Spacer()
                                Circle().fill(row.hasGlobal ? Color.orange : row.enabled ? Color.gray : Color.green).frame(width:8,height:8)
                                Text(row.status).foregroundStyle(.secondary)
                            }.frame(height:40)
                        }
                        Divider()
                    }
                }.padding(.horizontal,12)
            }.frame(height:166).background(.quaternary.opacity(0.35),in:RoundedRectangle(cornerRadius:10))
            Text(tr("仅操作有公网 IPv6 的 en 系列网卡。虚拟隧道仅显示。","Only en adapters with public IPv6 are targeted. Tunnels are read-only."))
                .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }.padding(22).frame(width:440)
        .toolbar { Button { model.help=true } label:{ Image(systemName:"questionmark.circle") } }
        .alert(tr("关于 IPv6 检测","About IPv6 Check"),isPresented:$model.help) {
            Button(tr("知道了","OK")) {}
        } message: { Text(tr("检测地址不能确认流量是否泄露。关闭 IPv6 可能影响网络连接，恢复仅针对本工具关闭的服务。","An address alone does not prove a leak. Disabling IPv6 may affect connectivity. Restore only affects services changed by this app.")) }
        .alert(tr("操作失败","Operation failed"),isPresented:Binding(get:{ model.message != nil },set:{ if !$0 { model.message=nil } })) {
            Button(tr("知道了","OK")) {}
        } message: { Text(model.message ?? "") }
        .onReceive(NotificationCenter.default.publisher(for:.init("IPv6Changed"))) { _ in model.schedule() }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for:NSWorkspace.didWakeNotification)) { _ in model.schedule() }
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didBecomeActiveNotification)) { _ in model.refresh() }
    }
}
