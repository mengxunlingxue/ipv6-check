import Foundation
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
        check.testBulkLabels()
        check.testBulkWithPendingRecovery()
        check.testScopeChanges()
        check.testUnmanagedAdapters()
        check.testRecoveryRecords()
        check.testPartialRestore()
        check.testSingleAdapter()
        check.testReleaseComparison()
        try check.testPortableImage()
        try check.testReadOnlyScan()
        print("13 checks passed")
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
        assert(plan.targets(.disable) == ["en2","en4","en5"])
        assert(plan.targets(.enable) == ["en0"])
        assert(plan.targets(.restore).isEmpty)
    }

    func testActions() {
        let empty = ActionPlan([],recorded:[])
        for action: IPv6Action in [.enable,.disable,.restore] {
            assert(empty.targets(action).isEmpty)
            assert(!empty.permits(action,ids:[],single:false))
        }
        let offline = ActionPlan([row("en0",enabled:true)],recorded:[])
        assert(offline.targets(.enable).isEmpty)
        assert(offline.permits(.disable,ids:["en0"],single:false))
        let allOff = ActionPlan([off,otherOff],recorded:["en0"])
        assert(allOff.targets(.disable).isEmpty)
        assert(allOff.targets(.enable) == ["en0","en1"])
        assert(allOff.targets(.restore) == ["en0"])
        assert(!allOff.permits(.restore,ids:["en0","en1"],single:false))
        assert(allOff.permits(.restore,ids:["en0"],single:false))
        let same = ActionPlan([off],recorded:["en0"])
        assert(same.permits(.enable,ids:["en0"],single:false))
        assert(same.permits(.restore,ids:["en0"],single:false))
    }

    func testBulkLabels() {
        let mixed = ActionPlan([off,active,row("en3",enabled:true),row("utun0",enabled:true),
                                row("en4",enabled:false,hardware:false)],recorded:["missing"])
        assert(IPv6Action.enable.bulkLabel(targets:mixed.targets(.enable)) ==
               tr("一键开启 IPv6（1 张）","Enable IPv6 on all (1)"))
        assert(IPv6Action.disable.bulkLabel(targets:mixed.targets(.disable)) ==
               tr("一键关闭 IPv6（2 张）","Disable IPv6 on all (2)"))
        let empty = ActionPlan([],recorded:[])
        for action: IPv6Action in [.enable,.disable] {
            assert(action.bulkLabel(targets:empty.targets(action)) == action.label + tr("（0 张）"," (0)"))
            assert(action.bulkLabel(targets:nil) == action.label)
        }
        assert(IPv6Action.restore.bulkLabel(targets:mixed.targets(.restore)) == IPv6Action.restore.label)
    }

    func testBulkWithPendingRecovery() {
        // en0 was disabled independently, en1 by us. Only newly disabled IDs are added.
        let pending: Set<String> = ["en1","missing"]
        let offline = row("en3",enabled:true)
        let before = ActionPlan([off,otherOff,active,offline],recorded:pending)
        let ids = before.targets(.disable)
        assert(ids == ["en2","en3"])
        assert(before.permits(.disable,ids:ids,single:false))
        let rows = [off,otherOff,row("en2",enabled:false),row("en3",enabled:false)]
        let saved = ActionPlan(rows,recorded:pending).remaining(after:.disable,requested:ids)
        assert(saved == ["en1","en2","en3","missing"])
        let after = ActionPlan(rows,recorded:saved)
        assert(after.targets(.restore).intersection(after.disabled) == ["en1","en2","en3"])
        assert(after.targets(.enable) == ["en0","en1","en2","en3"])
        let allOn = ActionPlan([row("en0",enabled:true),row("en1",enabled:true),active,offline],recorded:saved)
        assert(allOn.remaining(after:.enable,requested:after.targets(.enable)) == ["missing"])
    }

    func testScopeChanges() {
        let before = ActionPlan([active,off],recorded:[])
        let changed = ActionPlan([active,off,otherOff,row("en5",enabled:true)],recorded:[])
        for action: IPv6Action in [.enable,.disable] {
            assert(!changed.permits(action,ids:before.targets(action),single:false))
            assert(changed.permits(action,ids:changed.targets(action),single:false))
        }
        let addressChanged = ActionPlan([row("en2",enabled:true,ip:"fe80::1"),off],recorded:[])
        assert(addressChanged.permits(.disable,ids:before.targets(.disable),single:false))
    }

    func testUnmanagedAdapters() {
        let rows = [row("utun0",enabled:true,ip:"2001:db8::2"),row("bridge0",enabled:false),
                    row("en1",enabled:true,hardware:false),row("en",enabled:false),
                    row("en2.1",enabled:true),row("en3",enabled:false,hardware:false),
                    Adapter(id:"other:en4",name:"Unknown",device:"en4",enabled:true,
                            addresses:[],connected:false,isHardwareType:true)]
        let plan = ActionPlan(rows,recorded:[])
        for action: IPv6Action in [.enable,.disable] {
            assert(plan.targets(action).isEmpty)
            for item in rows { assert(!plan.permits(action,ids:[item.id],single:true)) }
        }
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
    func testSingleAdapter() {
        let local = row("en6",enabled:true,ip:"fe80::1")
        let plan = ActionPlan([local,off,active,row("utun3",enabled:true)],recorded:["en0"])
        assert(plan.permits(.disable,ids:["en6"],single:true))
        assert(!plan.permits(.disable,ids:["en6"],single:false))
        assert(!plan.permits(.disable,ids:["utun3"],single:true))
        assert(!plan.permits(.disable,ids:["en6","en2"],single:true))
        assert(!plan.permits(.disable,ids:["en0"],single:true))
        assert(plan.permits(.enable,ids:["en0"],single:true))
        let after = ActionPlan([off,otherOff],recorded:["en0"])
        assert(after.remaining(after:.disable,requested:["en1"]) == ["en0","en1"])
        let verified = ActionPlan([off,row("en1",enabled:true)],recorded:["en0","en1"])
        assert(verified.remaining(after:.enable,requested:["en1"]) == ["en0"])
    }
    func testReleaseComparison() {
        func release(_ name:String, draft:Bool=false, beta:Bool=false) -> String? {
            let json = #"{"tag_name":"\#(name)","draft":\#(draft),"prerelease":\#(beta)}"#
            return Updates.newer(Data(json.utf8),than:"0.2.0")
        }
        assert(release("v0.2.1") == "0.2.1")
        assert(release("v0.10.0") == "0.10.0")
        assert(release("1.0.0") == "1.0.0")
        for tag in ["0.2.0","v0.1.8","0.3","v1.0.0-beta","1..0","foo"] { assert(release(tag)==nil) }
        assert(release("v2.0.0",draft:true)==nil && release("1.0.0",beta:true)==nil)
    }
    func testPortableImage() throws {
        let mount = "/Volumes/IPv6 Check 1"
        let app = URL(fileURLWithPath:mount + "/IPv6 Check.app")
        func info(_ paths:[String], writable:Bool = false) throws -> Data {
            let entities = [["dev-entry":"/dev/disk10"]] + paths.map { ["mount-point":$0] }
            let image:[String:Any] = ["writeable":writable,"system-entities":entities]
            return try PropertyListSerialization.data(fromPropertyList:["images":[image]],format:.xml,options:0)
        }
        let valid = try info([mount])
        let otherCopy = try info(["/Volumes/IPv6 Check"])
        let writable = try info([mount],writable:true)
        let multiple = try info([mount,"/Volumes/Other"])
        assert(PortableImage.matches(app:app,info:valid))
        assert(!PortableImage.matches(app:app,info:otherCopy))
        assert(!PortableImage.matches(app:app,info:writable))
        assert(!PortableImage.matches(app:app,info:multiple))
        assert(!PortableImage.matches(app:app,info:Data()))
        assert(!PortableImage.matches(app:URL(fileURLWithPath:"/Applications/IPv6 Check.app"),info:valid))
        assert(!PortableImage.matches(app:URL(fileURLWithPath:mount + "/Other.app"),info:valid))
    }
    func testReadOnlyScan() throws { _ = try Settings.scan() }
}
