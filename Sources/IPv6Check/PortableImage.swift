import Foundation

// Only a read-only disk image with this app at the root can offer Quit and Eject.
// Never look up a disk by its display name: two copies can be mounted at once.
struct PortableImage {
    let app: URL
    let identity: String

    static func current() -> PortableImage? {
        let app = Bundle.main.bundleURL.resolvingSymlinksInPath()
        guard let values = try? app.resourceValues(forKeys:[.volumeURLKey, .volumeIsReadOnlyKey]),
              values.volumeIsReadOnly == true, let volume = values.allValues[.volumeURLKey] as? URL,
              volume.resolvingSymlinksInPath().path == app.deletingLastPathComponent().path,
              let attrs = try? FileManager.default.attributesOfItem(atPath:app.path),
              let device = attrs[.systemNumber] as? NSNumber,
              let inode = attrs[.systemFileNumber] as? NSNumber else { return nil }

        let command = Process()
        let pipe = Pipe()
        command.executableURL = URL(fileURLWithPath:"/usr/bin/hdiutil")
        command.arguments = ["info", "-plist"]
        command.standardOutput = pipe
        command.standardError = FileHandle.nullDevice
        do { try command.run() } catch { return nil }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        command.waitUntilExit()
        guard command.terminationStatus == 0, matches(app:app, info:data) else { return nil }
        return PortableImage(app:app,identity:"\(device):\(inode)")
    }

    static func matches(app: URL, info: Data) -> Bool {
        guard app.lastPathComponent == "IPv6 Check.app",
              let plist = try? PropertyListSerialization.propertyList(from:info,format:nil) as? [String:Any],
              let images = plist["images"] as? [[String:Any]] else { return false }
        let root = app.deletingLastPathComponent().path
        return images.contains { image in
            guard image["writeable"] as? Bool == false,
                  let entities = image["system-entities"] as? [[String:Any]] else { return false }
            return entities.compactMap { $0["mount-point"] as? String } == [root]
        }
    }

    func ejectAfterExit() throws {
        // The running app holds the volume open. Use a short-lived system process
        // with no working directory on it. Recheck the mount before a normal detach.
        let helper = Process()
        helper.executableURL = URL(fileURLWithPath:"/bin/sh")
        helper.environment = ["PATH":"/usr/bin:/bin:/usr/sbin:/sbin"]
        helper.currentDirectoryURL = URL(fileURLWithPath:"/")
        helper.standardInput = FileHandle.nullDevice
        helper.standardOutput = FileHandle.nullDevice
        helper.standardError = FileHandle.nullDevice
        let script = #"""
        n=0
        while kill -0 "$1" 2>/dev/null; do
            [ "$n" -lt 100 ] || exit 1
            n=$((n+1))
            /bin/sleep 0.1
        done
        [ "$(/usr/bin/stat -f '%d:%i' "$2")" = "$3" ] || exit 1
        exec /usr/bin/hdiutil detach "$4"
        """#
        helper.arguments = ["-c",script,"IPv6Check-eject",String(ProcessInfo.processInfo.processIdentifier),
                            app.path,identity,app.deletingLastPathComponent().path]
        try helper.run()
    }
}
