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
        check.testActions()
        check.testRecoveryRecords()
        check.testPartialRestore()
        try check.testReadOnlyScan()
        print("6 checks passed")
    }
}
#endif

final class Check: Base {
    func testScope() {
        for ip in ["::1","fe80::1","fd00::2","::ffff:192.0.2.1","invalid"] { assert(!Adapter.global(ip)) }
        assert(Adapter.global("2606:4700:4700::1111"))
    }
    private func row(_ name: String, enabled: Bool, ip: String? = nil, hardware: Bool = true) -> Adapter {
        Adapter(id:name,name:name,device:name,enabled:enabled,addresses:ip.map { [$0] } ?? [],
                connected:ip != nil,isHardwareType:hardware)
    }
    private var off: Adapter { row("en0",enabled:false) }
    private var otherOff: Adapter { row("en1",enabled:false) }
    private var active: Adapter { row("en2",enabled:true,ip:"2001:db8::42") }

    func testSelection() {
        let rows = [active,off,row("utun0",enabled:false),row("bridge0",enabled:false),
                    row("en3",enabled:false,hardware:false),row("en4",enabled:true,ip:"fe80::1"),
                    row("en5",enabled:true),row("utun1",enabled:true,ip:"2001:db8::1")]
        let plan = ActionPlan(rows,recorded:[])
        assert(plan.targets(.disable) == ["en2"])
        assert(plan.targets(.enable) == ["en0"])
        assert(plan.targets(.restore).isEmpty)
    }

    func testActions() {
        assert(ActionPlan([],recorded:[]).actions.isEmpty)
        assert(ActionPlan([row("en0",enabled:true)],recorded:[]).actions.isEmpty)
        assert(ActionPlan([off],recorded:[]).actions == [.enable])
        assert(ActionPlan([active],recorded:[]).actions == [.disable])
        assert(ActionPlan([off,active],recorded:[]).actions == [.disable,.enable])
        assert(ActionPlan([off],recorded:["en0"]).actions == [.restore])
        let both = ActionPlan([off,otherOff],recorded:["en0"])
        assert(both.actions == [.restore,.enable])
        assert(both.targets(.restore) == ["en0"])
        assert(both.targets(.enable) == ["en0","en1"])
    }

    func testRecoveryRecords() {
        let enabled = row("en0",enabled:true)
        let result = ActionPlan([enabled,otherOff],recorded:["en0"])
        assert(result.remaining(after:.restore,requested:["en0"]).isEmpty)
        assert(result.remaining(after:.enable,requested:["en0","en1"]).isEmpty)
        assert(result.remaining(after:.enable,requested:["en1"]) == ["en0"])
        let manual = ActionPlan([enabled],recorded:[])
        assert(manual.remaining(after:.enable,requested:["en0"]).isEmpty)
        let disabled = ActionPlan([off,otherOff],recorded:[])
        assert(disabled.remaining(after:.disable,requested:["en0"]) == ["en0"])
    }

    func testPartialRestore() {
        let ids: Set<String> = ["en0","en1","missing"]
        let result = ActionPlan([row("en0",enabled:true),otherOff],recorded:ids)
        assert(result.remaining(after:.restore,requested:ids) == ["en1","missing"])
        assert(result.remaining(after:.enable,requested:["en0","en1"]) == ["en1","missing"])
        assert(ActionPlan([],recorded:ids).remaining(after:.restore,requested:ids) == ids)
    }
    func testReadOnlyScan() throws { _ = try Settings.scan() }
}
