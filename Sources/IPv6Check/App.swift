import SwiftUI
import Network
import SystemConfiguration

final class Delegate: NSObject, NSApplicationDelegate, ObservableObject {
    @Published private(set) var image: PortableImage?
    private var ejectOnExit: PortableImage?

    func applicationDidFinishLaunching(_ notification: Notification) {
        DispatchQueue.global(qos:.userInitiated).async {
            let mounted = PortableImage.current()
            DispatchQueue.main.async { self.image = mounted }
        }
    }
    func quitAndEject() {
        guard !Monitor.applying, let image else { return }
        ejectOnExit = image
        NSApp.terminate(nil)
    }
    func applicationWillTerminate(_ notification: Notification) {
        do { try ejectOnExit?.ejectAfterExit() }
        catch { Diagnostics.log.error("Unable to schedule disk image ejection") }
    }
    private func cancelQuit() -> NSApplication.TerminateReply {
        ejectOnExit = nil
        return .terminateCancel
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if Monitor.applying { return cancelQuit() }
        guard !Settings.saved.isEmpty else { return .terminateNow }
        let alert = NSAlert()
        alert.messageText = tr("退出前恢复 IPv6？","Restore IPv6 before quitting?")
        alert.informativeText = ejectOnExit == nil
            ? tr("直接退出将保留更改，可重新打开应用恢复。","If you quit without restoring, reopen the app to restore later.")
            : tr("退出后将推出映像。直接退出会保留更改，之后可重新打开 DMG 恢复。",
                 "The disk image will eject after quitting. If you keep your changes, reopen the DMG to restore later.")
        alert.addButton(withTitle:tr("恢复并退出","Restore and quit"))
        alert.addButton(withTitle:tr("取消","Cancel"))
        alert.addButton(withTitle:tr("直接退出","Quit without restoring"))
        switch alert.runModal() {
        case .alertFirstButtonReturn:
            let ids = Settings.saved
            Monitor.applying = true
            DispatchQueue.global(qos:.userInitiated).async {
                let result = Result { try Settings.change(.restore,ids:ids) }
                DispatchQueue.main.async {
                    Monitor.applying = false
                    switch result {
                    case .success: sender.reply(toApplicationShouldTerminate:true)
                    case .failure(let error):
                        self.ejectOnExit = nil
                        sender.reply(toApplicationShouldTerminate:false)
                        NSAlert(error:error).runModal()
                    }
                }
            }
            return .terminateLater
        case .alertThirdButtonReturn: return .terminateNow
        default: return cancelQuit()
        }
    }
}

@main struct IPv6Check: App {
    @NSApplicationDelegateAdaptor(Delegate.self) var delegate
    var body: some Scene {
        Window(tr("IPv6 检测","IPv6 Check"), id:"main") { Panel().environmentObject(delegate) }
            .windowResizability(.contentSize)
    }
}

final class Monitor: ObservableObject {
    @Published var rows = [Adapter]()
    @Published var saved = Settings.saved
    @Published var failed = false
    @Published var help = false
    @Published var message: String?
    @Published var progress: String?
    @Published var success: String?
    @Published var release: String?
    @Published var loading = true
    static var applying = false
    private let worker = DispatchQueue(label:"io.github.mengxunlingxue.ipv6-check.settings",qos:.userInitiated)
    private var reading = false
    private var queued = false
    private var clearSuccess: DispatchWorkItem?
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
        guard !reading, !Self.applying else { queued = true; return }
        reading = true
        worker.async { [weak self] in
            let result = Result { try Settings.scan() }
            DispatchQueue.main.async { [weak self] in self?.accept(result) }
        }
    }
    private func accept(_ result:Result<[Adapter],Error>) {
        reading = false
        loading = false
        saved = Settings.saved
        switch result {
        case .success(let adapters):
            rows = adapters
            failed = false
        case .failure(let error):
            failed = true
            Diagnostics.log.error("Scan error \((error as NSError).code)")
            pending?.cancel()
            let retry = DispatchWorkItem { [weak self] in self?.refresh() }
            pending = retry
            DispatchQueue.main.asyncAfter(deadline:.now()+15,execute:retry)
        }
        if queued { queued=false; schedule() }
    }
    var plan: ActionPlan { ActionPlan(rows,recorded:saved) }

    func perform(_ action: IPv6Action, adapter: Adapter? = nil, displayedTargets: Set<String>? = nil) {
        let ids = adapter.map { Set([$0.id]) } ?? displayedTargets ?? plan.targets(action)
        let single = adapter != nil
        guard !Self.applying, !loading, !failed, plan.permits(action,ids:ids,single:single) else { return }
        clearSuccess?.cancel()
        success = nil
        Self.applying = true
        let done: String
        switch action {
        case .enable:
            progress = tr("正在开启并验证…","Enabling and verifying…")
            done = tr("已开启 IPv6","IPv6 enabled")
        case .disable:
            progress = tr("正在关闭并验证…","Disabling and verifying…")
            done = tr("已关闭 IPv6","IPv6 disabled")
        case .restore:
            progress = tr("正在恢复并验证…","Restoring and verifying…")
            done = tr("已恢复 IPv6","IPv6 restored")
        }
        let scope = adapter?.name ?? tr("\(ids.count) 张网卡","Adapters: \(ids.count)")
        let confirmation = scope + " · " + done
        worker.async { [weak self] in
            let change = Result { try Settings.change(action,ids:ids,single:single) }
            let current = change.flatMapError { _ in Result { try Settings.scan() } }
            DispatchQueue.main.async { [weak self] in
                Self.applying = false
                guard let self else { return }
                self.progress = nil
                self.accept(current)
                switch change {
                case .success:
                    Diagnostics.log.notice("Verified changes: \(ids.count)")
                    self.success = confirmation
                    let clear = DispatchWorkItem { [weak self] in self?.success=nil }
                    self.clearSuccess = clear
                    DispatchQueue.main.asyncAfter(deadline:.now()+5,execute:clear)
                case .failure(let error):
                    Diagnostics.log.error("Network change error \((error as NSError).code)")
                    self.message = error.localizedDescription
                }
            }
        }
    }

}

struct Panel: View {
    @EnvironmentObject private var delegate: Delegate
    @StateObject private var model = Monitor()
    var warning: Bool { model.failed || model.rows.contains(where: \.hasGlobal) }
    var restore: Bool { !model.saved.isEmpty }
    var controlsDisabled: Bool { model.loading || model.failed || model.progress != nil }
    var scope: String {
        if model.loading || model.failed { return tr("所有可管理的物理网卡","All manageable physical adapters") }
        let plan = model.plan
        if plan.enabled.isEmpty && plan.disabled.isEmpty {
            return tr("未找到可管理的物理网卡","No manageable physical adapters found")
        }
        return tr("全部物理网卡 · 已开启 \(plan.enabled.count) · 已关闭 \(plan.disabled.count)",
                  "All physical adapters · \(plan.enabled.count) enabled · \(plan.disabled.count) disabled")
    }
    var tint: Color { model.loading ? .blue : warning ? .orange : .green }
    var title: String {
        if model.loading { return tr("正在检测 IPv6","Checking IPv6") }
        if model.failed { return tr("检测失败","Check failed") }
        if warning { return tr("检测到公网 IPv6","Public IPv6 detected") }
        if !model.plan.disabled.isEmpty && model.plan.enabled.isEmpty {
            return tr("物理网卡 IPv6 已全部关闭","IPv6 off on all physical adapters")
        }
        return tr("未检测到公网 IPv6","No public IPv6 detected")
    }
    var note: String {
        if model.loading { return tr("正在读取网卡设置…","Reading adapter settings…") }
        if model.failed { return Settings.failure.localizedDescription }
        if warning && !model.rows.contains(where: { $0.manageable && $0.hasGlobal }) {
            return tr("仅在只读网卡上检测到公网 IPv6。下方开关不会修改这些网卡。",
                      "Public IPv6 detected only on read-only adapters. The controls below leave them unchanged.")
        }
        if warning { return tr("使用飞连VPN时，IPv6地址不在公司IP白名单内。\n请关闭IPv6使用。","IPv6 addresses are not on the company’s IP allowlist.\nPlease disable IPv6 when using Feilian VPN.") }
        if restore && !model.saved.isSubset(of:model.plan.disabled.union(model.plan.enabled)) {
            return tr("部分网卡暂不可用，已保留恢复记录。","Some adapters are unavailable. Their recovery records are retained.")
        }
        if restore { return tr("已保留原有网络配置，可随时恢复。","Your previous settings are available to restore.") }
        return tr("网络变化时会自动检测。","Network changes trigger a new check.")
    }
    private func actionButton(_ action: IPv6Action) -> some View {
        // Use the displayed set for validation if a scan finishes just before the click.
        let targets = model.loading || model.failed ? nil : model.plan.targets(action)
        return Button { model.perform(action,displayedTargets:targets) } label: {
            Text(action.bulkLabel(targets:targets)).font(.headline).monospacedDigit()
                .lineLimit(1).minimumScaleFactor(0.8)
                .frame(maxWidth:.infinity,minHeight:28)
        }
        .disabled(targets?.isEmpty ?? true)
    }
    var body: some View {
        VStack(spacing:14) {
            ZStack {
                ForEach(1...2,id:\.self) { i in
                    Circle().stroke(tint.opacity(0.18)).frame(width:CGFloat(74+i*16))
                }
                Image(systemName:model.loading ? "network" : warning ? "exclamationmark.shield.fill" : "checkmark.shield.fill")
                    .font(.system(size:68)).foregroundStyle(tint.gradient).shadow(color:tint.opacity(0.24),radius:10,y:6)
            }.frame(height:110)
            Text(title).font(.system(size:25,weight:.bold)).minimumScaleFactor(0.75).lineLimit(1)
            Text(note).multilineTextAlignment(.center).foregroundStyle(.secondary).frame(minHeight:40)
            if let progress = model.progress {
                HStack {
                    ProgressView().controlSize(.small)
                    Text(progress)
                }.frame(minHeight:32)
            } else if let success = model.success {
                Label(success,systemImage:"checkmark.circle.fill").foregroundStyle(.green).lineLimit(2)
            }
            VStack(spacing:9) {
                Text(scope).font(.subheadline).foregroundStyle(.secondary)
                HStack(spacing:10) {
                    actionButton(.enable)
                    actionButton(.disable)
                }.buttonStyle(.borderedProminent).controlSize(.large)
                if restore {
                    Button { model.perform(.restore) } label: {
                        Label(IPv6Action.restore.label,systemImage:"arrow.uturn.backward")
                    }.buttonStyle(.link)
                }
            }.disabled(controlsDisabled)
            HStack {
                Text(tr("网卡详情","Network adapters")).font(.headline)
                Spacer()
                Circle().fill(model.failed ? Color.orange : Color.green).frame(width:8,height:8)
                Text(model.loading ? tr("检测中","Checking") : model.failed ? tr("读取失败","Read failed") : tr("自动监测中","Monitoring")).foregroundStyle(.secondary)
            }.padding(.top,10)
            ScrollView {
                VStack(spacing:0) {
                    ForEach(model.rows) { row in
                        DisclosureGroup {
                            if row.manageable {
                                Button(row.enabled ? tr("关闭此网卡的 IPv6","Disable IPv6 for this adapter") :
                                    tr("开启此网卡的 IPv6","Enable IPv6 for this adapter")) {
                                    model.perform(row.enabled ? .disable : .enable,adapter:row)
                                }.buttonStyle(.bordered).disabled(controlsDisabled)
                            } else {
                                Text(tr("只读网卡","Read-only adapter")).foregroundStyle(.secondary)
                            }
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
            if let release = model.release {
                Link(tr("有新版本 v","Update available · v")+release+tr("，查看发布页"," · View release"),destination:Updates.page)
            }
            Text(tr("包括未连接和无公网地址的物理网卡。VPN 和虚拟网卡只读。\n切换 IPv6 可能短暂断网。",
                    "Includes disconnected physical adapters and those without a public address. VPNs and virtual adapters are read-only. Connectivity may briefly drop."))
                .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }.padding(22).frame(width:440)
        .background(Color(nsColor:.windowBackgroundColor))
        .task {
            while !Task.isCancelled {
                if let version = await Updates.check() { model.release = version }
                do { try await Task.sleep(nanoseconds:86_400_000_000_000) } catch { break }
            }
        }
        .toolbar {
            if delegate.image != nil {
                Button { delegate.quitAndEject() } label: {
                    Label(tr("退出并推出映像","Quit and Eject"),systemImage:"eject")
                        .labelStyle(.titleAndIcon)
                }
                .disabled(model.progress != nil)
                .help(tr("退出 IPv6 检测并推出当前磁盘映像","Quit IPv6 Check and eject this disk image"))
            }
            Button { model.help=true } label:{ Image(systemName:"questionmark.circle") }
        }
        .alert(tr("关于 IPv6 检测","About IPv6 Check"),isPresented:$model.help) {
            Button(tr("知道了","OK")) {}
        } message: { Text(tr("检测地址不能确认流量是否泄露。一键开关作用于所有可管理的物理网卡。开启会包括手动关闭的网卡，恢复只处理本工具关闭的服务。","An address alone does not prove a leak. Both controls apply to all manageable physical adapters. Enable includes manually disabled adapters. Restore only affects services changed by this app.")) }
        .alert(tr("操作失败","Operation failed"),isPresented:Binding(get:{ model.message != nil },set:{ if !$0 { model.message=nil } })) {
            Button(tr("知道了","OK")) {}
        } message: { Text(model.message ?? "") }
        .onReceive(NotificationCenter.default.publisher(for:.init("IPv6Changed"))) { _ in model.schedule() }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for:NSWorkspace.didWakeNotification)) { _ in model.schedule() }
        .onReceive(NotificationCenter.default.publisher(for:NSApplication.didBecomeActiveNotification)) { _ in model.schedule() }
    }
}
