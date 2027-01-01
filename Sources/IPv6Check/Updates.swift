import Foundation
import os

enum Diagnostics {
    static let log = Logger(subsystem:"io.github.mengxunlingxue.ipv6-check",category:"diagnostics")
}

enum Updates {
    static let page = URL(string:"https://github.com/mengxunlingxue/ipv6-check/releases/latest")!
    static let api = URL(string:"https://api.github.com/repos/mengxunlingxue/ipv6-check/releases/latest")!
    struct Release: Decodable {
        let tag_name: String
        let draft: Bool
        let prerelease: Bool
    }

    static func version(_ text: String) -> [Int]? {
        let tag = text.hasPrefix("v") || text.hasPrefix("V") ? String(text.dropFirst()) : text
        let parts = tag.split(separator:".",omittingEmptySubsequences:false)
        guard parts.count == 3, parts.allSatisfy({ !$0.isEmpty && $0.allSatisfy { $0.isASCII && $0.isNumber } }) else { return nil }
        let values = parts.compactMap { Int($0) }
        return values.count == 3 ? values : nil
    }

    static func newer(_ data: Data, than current: String) -> String? {
        guard let item = try? JSONDecoder().decode(Release.self,from:data),
              !item.draft, !item.prerelease, let remote = version(item.tag_name),
              let local = version(current), local.lexicographicallyPrecedes(remote) else { return nil }
        return remote.map(String.init).joined(separator:".")
    }

    private final class NoRedirect: NSObject, URLSessionTaskDelegate {
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(nil)
        }
    }
    static func check() async -> String? {
        guard let current = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String else { return nil }
        var request = URLRequest(url:api,timeoutInterval:8)
        request.setValue("IPv6Check/"+current,forHTTPHeaderField:"User-Agent")
        request.setValue("application/vnd.github+json",forHTTPHeaderField:"Accept")
        if let token = ProcessInfo.processInfo.environment["IPV6CHECK_GITHUB_TOKEN"], !token.isEmpty {
            request.setValue("Bearer "+token,forHTTPHeaderField:"Authorization")
        }
        let session = URLSession(configuration:.ephemeral,delegate:NoRedirect(),delegateQueue:nil)
        defer { session.finishTasksAndInvalidate() }
        do {
            let (data,response) = try await session.data(for:request)
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            Diagnostics.log.notice("Update check HTTP \(code)")
            guard code == 200, data.count <= 1048576 else { return nil }
            return newer(data,than:current)
        } catch {
            Diagnostics.log.error("Update error \((error as NSError).code)")
            return nil
        }
    }
}
