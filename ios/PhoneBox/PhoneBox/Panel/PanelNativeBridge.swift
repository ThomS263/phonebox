import Foundation
#if canImport(WebKit)
import WebKit
#endif

/// Exposes the native panel actions to the bundled panel, with the Android app's calling convention:
/// every call carries the bridge key and the method name, main frame only.
final class PanelNativeBridge: NSObject, WKScriptMessageHandlerWithReply {
    static let messageName = "phoneboxNative"

    private let bridgeKey: String
    private let computerIDs: Set<String>
    private let onSelect: @MainActor (String) -> Void
    /// The parity methods beyond selectPc, routed to their iOS implementations.
    private let methods = PanelBridge()

    init(
        bridgeKey: String,
        computers: [PairedComputer],
        onSelect: @escaping @MainActor (String) -> Void
    ) {
        self.bridgeKey = bridgeKey
        self.computerIDs = Set(computers.map(\.id))
        self.onSelect = onSelect
        super.init()
    }

    func userContentController(
        _ userContentController: WKUserContentController,
        didReceive message: WKScriptMessage,
        replyHandler: @escaping (Any?, String?) -> Void
    ) {
        guard message.frameInfo.isMainFrame,
              let body = message.body as? [String: Any],
              body["key"] as? String == bridgeKey,
              let method = body["method"] as? String else {
            replyHandler(["ok": false], nil)
            return
        }

        if method == "selectPc" {
            guard let id = body["id"] as? String, computerIDs.contains(id) else {
                replyHandler(["ok": false], nil)
                return
            }
            DispatchQueue.main.async { [onSelect] in
                onSelect(id)
                replyHandler(["ok": true], nil)
            }
            return
        }

        guard PanelBridgeMethods.supports(method) else {
            replyHandler(["ok": false, "unsupported": true], nil)
            return
        }
        let args = (body["args"] as? [Any]) ?? []
        DispatchQueue.main.async { [methods] in
            let value = methods.handle(method: method, args: args)
            replyHandler(["ok": true, "value": value ?? NSNull()], nil)
        }
    }
}
