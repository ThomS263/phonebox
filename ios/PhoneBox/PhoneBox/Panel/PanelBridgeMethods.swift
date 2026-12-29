import Foundation
#if canImport(UIKit)
import UIKit
#endif
#if canImport(WebKit)
import WebKit
#endif

/// The bridge methods the iOS shell offers the panel, and what each does with the call.
///
/// The panel calls `window.Android.<method>(key, ...args)`; the shim forwards `{key, method, args}` to
/// `PanelNativeBridge`, which routes here. A method absent from `supported` is not offered, so the panel's own
/// guards degrade it the way they do for any unsupported capability. Methods with no iOS equivalent (system
/// brightness and volume, e-ink, a system always-on display, the app inventory, screen video, patterned buzz,
/// a Bluetooth mic stream) are left out on purpose: iOS gives apps no public API for them, and the panel
/// already shows its "unsupported" state when a bridge method is missing.
enum PanelBridgeMethods {
    /// The methods the shim exposes as `window.Android`, in the order the panel's BRIDGE list uses them.
    /// The state methods the shim answers itself (battery, version, is24Hour, pcs) are listed too, so the
    /// page sees them in the panel's own order; the calls never travel to the native side.
    static let supported: [String] = [
        "battery", "haptic", "buzz", "version", "is24Hour", "pcs", "selectPc",
        "setClipboardText",
        "openGitHubPullRequest",
    ]

    static func supports(_ method: String) -> Bool { supported.contains(method) }
}

/// The iOS side of the bridge methods the panel calls, routed here by PanelNativeBridge.
final class PanelBridge: @unchecked Sendable {
    /// Handles one decoded bridge call; the returned value is what the shim caches for synchronous reads.
    func handle(method: String, args: [Any?]) -> Any? {
        guard PanelBridgeMethods.supports(method) else { return nil }
        switch method {
        case "setClipboardText":
            if let text = args.first as? String, !text.isEmpty { UIPasteboard.general.string = text }
            return nil
        case "haptic", "buzz":
            #if canImport(UIKit)
            UIImpactFeedbackGenerator(style: .medium).impactOccurred()
            #endif
            return nil
        case "selectPc":
            return nil // the shell's onSelect closure answers it
        // The phone's music, the alarms and the torch stay out of the list until they really work: iOS has no public
        // API for another app's player, no way to read another app's alarms, and a torch the panel cannot switch
        // back off again (its synchronous contract cannot be answered here). The panel hides what is missing.
        // Wake-on-LAN stays Android-only for now: the MACs live in the Android pairing store, and the iOS one
        // does not collect them yet. The panel hides the Wake button when canWake is absent.
        case "openGitHubPullRequest":
            openGitHubPullRequest(args)
            return nil
        default:
            return nil
        }
    }

    /// The repository and number the panel sends; only a well-formed pair opens, and then that pull request.
    private func openGitHubPullRequest(_ args: [Any?]) {
        guard args.count >= 2,
              let repo = args.first as? String,
              repo.range(of: "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", options: .regularExpression) != nil,
              let number = args[1] as? Int, number > 0 else { return }
        open("https://github.com/\(repo)/pull/\(number)")
    }

    // MARK: - media and alarms


    private func open(_ string: String) {
        #if canImport(UIKit)
        guard let url = URL(string: string) else { return }
        DispatchQueue.main.async { UIApplication.shared.open(url) }
        #endif
    }
}
