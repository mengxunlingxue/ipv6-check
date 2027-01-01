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
        var ips = try interfaces()
        var rows = [Adapter]()
        for service in try services(prefs) where SCNetworkServiceGetEnabled(service) {
            guard let interface = SCNetworkServiceGetInterface(service),
                  let device = SCNetworkInterfaceGetBSDName(interface) as String?,
                  let id = SCNetworkServiceGetServiceID(service) as String?,
                  let proto = SCNetworkServiceCopyProtocol(service,kSCNetworkProtocolTypeIPv6) else { continue }
            let addresses = ips.removeValue(forKey:device)
            rows.append(Adapter(id:id,name:SCNetworkServiceGetName(service) as String? ?? device,
                                device:device,enabled:SCNetworkProtocolGetEnabled(proto),
                                addresses:addresses ?? [],connected:addresses != nil))
        }
        for (device, addresses) in ips where !addresses.isEmpty {
            rows.append(Adapter(id:"other:"+device,name:device,device:device,
                                enabled:true,addresses:addresses,connected:true))
        }
        return rows.sorted { ($0.hasGlobal ? 0:1,$0.name) < ($1.hasGlobal ? 0:1,$1.name) }
    }

    static func targets(_ rows:[Adapter]) -> Set<String> {
        Set(rows.filter { $0.enabled && $0.hasGlobal && !$0.id.hasPrefix("other:") &&
            $0.device.hasPrefix("en") && Int($0.device.dropFirst(2)) != nil }.map(\.id))
    }

    // Toggle the protocol, preserving automatic, manual and DNS configuration.
    static func change(_ ids:Set<String>, restore:Bool) throws {
        guard !ids.isEmpty, restore ? ids == saved : saved.isEmpty else { throw failure }
        var auth: AuthorizationRef?
        guard AuthorizationCreate(nil,nil,[],&auth) == errAuthorizationSuccess, let ref = auth else { throw failure }
        defer { AuthorizationFree(ref,[]) }
        guard let prefs = SCPreferencesCreateWithAuthorization(nil,"IPv6 Check" as CFString,nil,ref),
              SCPreferencesLock(prefs,true) else { throw failure }
        defer { SCPreferencesUnlock(prefs) }
        var found = Set<String>()
        for service in try services(prefs) {
            guard let id = SCNetworkServiceGetServiceID(service) as String?, ids.contains(id),
                  let proto = SCNetworkServiceCopyProtocol(service,kSCNetworkProtocolTypeIPv6) else { continue }
            if !restore && !SCNetworkProtocolGetEnabled(proto) { throw failure }
            guard SCNetworkProtocolSetEnabled(proto,restore) else { throw failure }
            found.insert(id)
        }
        guard found == ids else { throw failure }
        if !restore { UserDefaults.standard.set(Array(ids),forKey:key) }
        guard SCPreferencesCommitChanges(prefs) else {
            if !restore { UserDefaults.standard.removeObject(forKey:key) }
            throw failure
        }
        guard SCPreferencesApplyChanges(prefs) else { throw failure }
        if restore { UserDefaults.standard.removeObject(forKey:key) }
    }
}
