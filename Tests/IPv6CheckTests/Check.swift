#if SWIFT_PACKAGE
import XCTest
@testable import IPv6Check

typealias Base = XCTestCase
#else
class Base {}
@main enum Runner {
    static func main() throws {
        let check = Check()
        check.testScope()
        check.testSelection()
        try check.testReadOnlyScan()
        print("3 checks passed")
    }
}
#endif

final class Check: Base {
    func testScope() {
        for ip in ["::1","fe80::1","fd00::2","::ffff:192.0.2.1","invalid"] { assert(!Adapter.global(ip)) }
        assert(Adapter.global("2606:4700:4700::1111"))
    }
    func testSelection() {
        func row(_ name:String,_ enabled:Bool,_ ip:String) -> Adapter {
            Adapter(id:name,name:name,device:name,enabled:enabled,addresses:[ip],connected:true)
        }
        let ip = "2001:db8::42"
        assert(Settings.targets([row("en0",true,ip),row("utun0",true,ip),row("en1",false,ip),row("en2",true,"fe80::1")]) == ["en0"])
    }
    func testReadOnlyScan() throws { _ = try Settings.scan() }
}
