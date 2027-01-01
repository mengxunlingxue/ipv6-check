import Foundation
import SystemConfiguration
import Security

func tr(_ cn: String, _ en: String) -> String {
    Locale.preferredLanguages.first?.lowercased().hasPrefix("zh") == true ? cn : en
}

struct Adapter: Identifiable {
    let id: String
    let name: String
    let device: String
    let enabled: Bool
    let addresses: [String]
    let connected: Bool
    let isHardwareType: Bool
    var manageable: Bool {
        let suffix = device.dropFirst(2)
        return isHardwareType && !id.hasPrefix("other:") && device.hasPrefix("en") &&
            !suffix.isEmpty && suffix.allSatisfy { $0.isASCII && $0.isNumber }
    }
    var hasGlobal: Bool { addresses.contains(where: Self.global) }

    static func global(_ address: String) -> Bool {
        var ip = in6_addr()
        guard inet_pton(AF_INET6, address, &ip) == 1 else { return false }
        return withUnsafeBytes(of: ip) { $0[0] & 0xe0 == 0x20 }
    }

    var status: String {
        if hasGlobal { return tr("公网 IPv6","Public IPv6") }
        if !enabled { return tr("已关闭","Disabled") }
        if !addresses.isEmpty {
            let link = addresses.allSatisfy { ["fe8","fe9","fea","feb"].contains(String($0.prefix(3))) }
            return link ? tr("仅本地链路","Link-local only") : tr("本地 IPv6","Local IPv6")
        }
        return connected ? tr("无 IPv6","No IPv6") : tr("未连接","Disconnected")
    }
}

enum IPv6Action: Equatable {
    case disable, restore, enable

    var label: String {
        switch self {
        case .disable: return tr("一键关闭 IPv6","Disable IPv6")
        case .restore: return tr("一键恢复 IPv6","Restore IPv6")
        case .enable: return tr("一键开启 IPv6","Enable IPv6")
        }
    }
}

// Use the same selection for button visibility, preflight and the locked write.
struct ActionPlan {
    let recorded: Set<String>
    let disabled: Set<String>
    let eligible: Set<String>
    let enabled: Set<String>

    init(_ rows: [Adapter], recorded: Set<String>) {
        let physical = rows.filter(\.manageable)
        self.recorded = recorded
        disabled = Set(physical.filter { !$0.enabled }.map(\.id))
        enabled = Set(physical.filter(\.enabled).map(\.id))
        eligible = Set(physical.filter { $0.enabled && $0.hasGlobal }.map(\.id))
    }

    var actions: [IPv6Action] {
        var choices: [IPv6Action] = []
        if !recorded.isEmpty { choices.append(.restore) }
        else if !eligible.isEmpty { choices.append(.disable) }
        if !disabled.isEmpty && disabled != recorded { choices.append(.enable) }
        return choices
    }

    func targets(_ action: IPv6Action) -> Set<String> {
        switch action {
        case .disable: return eligible
        case .enable: return disabled
        case .restore: return recorded
        }
    }

    func permits(_ action: IPv6Action, ids:Set<String>, single:Bool) -> Bool {
        guard !ids.isEmpty else { return false }
        if !single { return actions.contains(action) && targets(action) == ids }
        guard ids.count == 1 else { return false }
        switch action {
        case .disable: return ids.isSubset(of:enabled)
        case .enable: return ids.isSubset(of:disabled)
        case .restore: return false
        }
    }

    func remaining(after action: IPv6Action, requested: Set<String>) -> Set<String> {
        if action == .disable { return recorded.union(requested).subtracting(enabled.intersection(requested)) }
        return recorded.subtracting(enabled.intersection(requested))
    }
}

enum Settings {
    static let failure = NSError(domain:"IPv6Check",code:1,userInfo:[
        NSLocalizedDescriptionKey:tr("无法读取或应用网络设置，请检查权限和当前网络配置。","Unable to read or apply network settings. Check permissions and your network configuration.")])
    static let key = "disabledServiceIDs"
    static var saved: Set<String> { Set(UserDefaults.standard.stringArray(forKey:key) ?? []) }

    static func interfaces() throws -> [String:[String]] {
        var first: UnsafeMutablePointer<ifaddrs>?
        guard getifaddrs(&first) == 0, let start = first else { throw failure }
        defer { freeifaddrs(start) }
        var result = [String:[String]]()
        for item in sequence(first:start,next: { $0.pointee.ifa_next }) {
            let row = item.pointee
            guard let addr = row.ifa_addr, row.ifa_flags & UInt32(IFF_LOOPBACK) == 0,
                  row.ifa_flags & UInt32(IFF_UP) != 0 else { continue }
            let name = String(cString:row.ifa_name)
            if row.ifa_flags & UInt32(IFF_RUNNING) != 0 { result[name] = result[name] ?? [] }
            if addr.pointee.sa_family == AF_INET6 {
                var ip = UnsafeRawPointer(addr).assumingMemoryBound(to:sockaddr_in6.self).pointee.sin6_addr
                var buffer = [CChar](repeating:0,count:Int(INET6_ADDRSTRLEN))
                guard inet_ntop(AF_INET6,&ip,&buffer,socklen_t(INET6_ADDRSTRLEN)) != nil else { throw failure }
                result[name,default:[]].append(String(cString:buffer))
            }
        }
        return result
    }

    static func services(_ prefs: SCPreferences) throws -> [SCNetworkService] {
        guard let set = SCNetworkSetCopyCurrent(prefs),
              let items = SCNetworkSetCopyServices(set) as? [SCNetworkService] else { throw failure }
        return items
    }

    static func scan() throws -> [Adapter] {
        guard let prefs = SCPreferencesCreate(nil,"IPv6 Check" as CFString,nil) else { throw failure }
        return try scan(prefs)
    }

    private static func scan(_ prefs: SCPreferences) throws -> [Adapter] {
        var ips = try interfaces()
        var rows = [Adapter]()
        for service in try services(prefs) where SCNetworkServiceGetEnabled(service) {
            guard let interface = SCNetworkServiceGetInterface(service),
                  let device = SCNetworkInterfaceGetBSDName(interface) as String?,
                  let id = SCNetworkServiceGetServiceID(service) as String?,
                  let proto = SCNetworkServiceCopyProtocol(service,kSCNetworkProtocolTypeIPv6) else { continue }
            let type = SCNetworkInterfaceGetInterfaceType(interface) as String?
            let hardware = type == (kSCNetworkInterfaceTypeIEEE80211 as String) ||
                type == (kSCNetworkInterfaceTypeEthernet as String)
            let addresses = ips.removeValue(forKey:device)
            rows.append(Adapter(id:id,name:SCNetworkServiceGetName(service) as String? ?? device,
                                device:device,enabled:SCNetworkProtocolGetEnabled(proto),
                                addresses:addresses ?? [],connected:addresses != nil,isHardwareType:hardware))
        }
        for (device, addresses) in ips where !addresses.isEmpty {
            rows.append(Adapter(id:"other:"+device,name:device,device:device,
                                enabled:true,addresses:addresses,connected:true,isHardwareType:false))
        }
        return rows.sorted { ($0.hasGlobal ? 0:1,$0.name) < ($1.hasGlobal ? 0:1,$1.name) }
    }

    private static func save(_ ids: Set<String>) throws {
        if ids == saved { return }
        if ids.isEmpty { UserDefaults.standard.removeObject(forKey:key) }
        else { UserDefaults.standard.set(ids.sorted(),forKey:key) }
        guard UserDefaults.standard.synchronize() else {
            throw NSError(domain:"IPv6Check",code:6,userInfo:[
                NSLocalizedDescriptionKey:tr("无法保存恢复记录。请检查本机存储空间及权限。","Could not save recovery records. Check storage and permissions.")])
        }
    }

    static let changed = NSError(domain:"IPv6Check",code:2,userInfo:[
        NSLocalizedDescriptionKey:tr("网络已变化，请检查网卡后重试。","Network changed. Review the adapters and try again.")])
    static let incomplete = NSError(domain:"IPv6Check",code:3,userInfo:[
        NSLocalizedDescriptionKey:tr("部分网卡未能确认恢复。请接回网卡或切回原网络位置后重试。","Some adapters could not be verified. Reconnect them or switch back to the original network location and retry.")])

    static let denied = NSError(domain:"IPv6Check",code:4,userInfo:[
        NSLocalizedDescriptionKey:tr("授权已取消或权限不足。请使用有管理员权限的账户重试。","Authorization cancelled or denied. Retry with an administrator account.")])
    static var preferenceError: NSError {
        let code = SCError()
        if code == kSCStatusAccessError { return denied }
        if code == kSCStatusPrefsBusy {
            return NSError(domain:"IPv6Check",code:5,userInfo:[
                NSLocalizedDescriptionKey:tr("其他程序正在修改网络设置，请稍后重试。","Network settings are busy. Try again shortly.")])
        }
        return failure
    }

    @discardableResult
    static func change(_ action: IPv6Action, ids: Set<String>, single:Bool = false) throws -> [Adapter] {
        let recorded = saved
        guard !ids.isEmpty else { throw changed }
        var auth: AuthorizationRef?
        guard AuthorizationCreate(nil,nil,[],&auth) == errAuthorizationSuccess, let ref = auth else { throw denied }
        defer { AuthorizationFree(ref,[]) }
        guard let prefs = SCPreferencesCreateWithAuthorization(nil,"IPv6 Check" as CFString,nil,ref),
              SCPreferencesLock(prefs,false) else { throw preferenceError }
        defer { SCPreferencesUnlock(prefs) }
        let plan = ActionPlan(try scan(prefs),recorded:recorded)
        guard plan.permits(action,ids:ids,single:single), saved == recorded else { throw changed }

        // Restore can be partial if a recorded adapter is missing. Never modify
        // an unrecorded service in this mode, or create records for Enable.
        let targets = action == .restore ? ids.intersection(plan.disabled) : ids
        if !targets.isEmpty {
            var staged = Set<String>()
            for service in try services(prefs) {
                guard let id = SCNetworkServiceGetServiceID(service) as String?, targets.contains(id),
                      let proto = SCNetworkServiceCopyProtocol(service,kSCNetworkProtocolTypeIPv6) else { continue }
                guard SCNetworkProtocolGetEnabled(proto) == (action == .disable),
                      SCNetworkProtocolSetEnabled(proto,action != .disable) else { throw failure }
                staged.insert(id)
            }
            guard staged == targets else { throw changed }
            if action == .disable { try save(recorded.union(ids)) }
            guard SCPreferencesCommitChanges(prefs) else {
                let problem = preferenceError
                if action == .disable { try save(recorded) }
                throw problem
            }
            guard SCPreferencesApplyChanges(prefs) else { throw preferenceError }
        }
        // Use a new preferences session to verify persisted protocol flags.
        let verifiedRows = try scan()
        let result = ActionPlan(verifiedRows,recorded:recorded)
        try save(result.remaining(after:action,requested:ids))
        if action == .disable {
            guard ids.isSubset(of:result.disabled) else { throw failure }
        } else if !ids.isSubset(of:result.enabled) { throw incomplete }
        return verifiedRows
    }
}
