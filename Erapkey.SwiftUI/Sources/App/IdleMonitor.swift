import SwiftUI
import UIKit
import UIKit.UIGestureRecognizerSubclass

/// Time of the last touch anywhere in the window, for the idle lock (design Decision 11). A gesture recognizer on
/// the window sees every touch first and then fails, so it never takes a touch from the views.
@MainActor
final class IdleMonitor {
    private(set) var lastActivity = Date.now
    private weak var window: UIWindow?

    func install(on window: UIWindow) {
        guard self.window !== window else { return }
        self.window = window
        let recorder = TouchRecorder { [weak self] in self?.touched() }
        window.addGestureRecognizer(recorder)
    }

    func touched() {
        lastActivity = .now
    }
}

private final class TouchRecorder: UIGestureRecognizer, UIGestureRecognizerDelegate {
    private let onTouch: () -> Void

    init(onTouch: @escaping () -> Void) {
        self.onTouch = onTouch
        super.init(target: nil, action: nil)
        cancelsTouchesInView = false
        delaysTouchesBegan = false
        delaysTouchesEnded = false
        delegate = self
    }

    override func touchesBegan(_ touches: Set<UITouch>, with event: UIEvent) {
        onTouch()
        state = .failed
    }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer,
                           shouldRecognizeSimultaneouslyWith otherGestureRecognizer: UIGestureRecognizer) -> Bool {
        true
    }
}

/// Hands the hosting window to a closure once the view is in it.
struct WindowReader: UIViewRepresentable {
    let onWindow: (UIWindow) -> Void

    func makeUIView(context: Context) -> ReaderView {
        let view = ReaderView()
        view.onWindow = onWindow
        view.isUserInteractionEnabled = false
        return view
    }

    func updateUIView(_ uiView: ReaderView, context: Context) {}

    final class ReaderView: UIView {
        var onWindow: ((UIWindow) -> Void)?

        override func didMoveToWindow() {
            super.didMoveToWindow()
            if let window { onWindow?(window) }
        }
    }
}
