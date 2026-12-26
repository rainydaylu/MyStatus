import SwiftUI

/// Scale is applied once, where the host places a floating window on screen.
/// Views inside the window always lay themselves out at their design size.
public struct DeckInterface: Equatable, Sendable {
    // Reuse the percentage saved by 1.4.4 without rewriting existing preferences.
    public static let scaleKey = "ui.fontPercent"
    public static let compactKey = "ui.compactMode"
    public static let scaleRange = 50...125
    public static let densityKey = "ui.densityPercent"
    public static let densityRange = 50...100
    public static let defaultPercent = 100

    public let scalePercent: Int
    public let densityPercent: Int
    public var compact: Bool { densityPercent < Self.defaultPercent }

    public init(scalePercent: Int = defaultPercent, compact: Bool = false) {
        self.init(scalePercent: scalePercent, densityPercent: compact ? Self.densityRange.lowerBound : Self.defaultPercent)
    }

    public init(scalePercent: Int = defaultPercent, densityPercent: Int) {
        let range = Self.scaleRange
        self.scalePercent = min(range.upperBound, max(range.lowerBound, scalePercent))
        self.densityPercent = min(Self.densityRange.upperBound, max(Self.densityRange.lowerBound, densityPercent))
    }

    public init(defaults: UserDefaults) {
        let percent = defaults.object(forKey: Self.scaleKey) == nil ? Self.defaultPercent : defaults.integer(forKey: Self.scaleKey)
        let density = defaults.object(forKey: Self.densityKey) == nil
            ? (defaults.bool(forKey: Self.compactKey) ? Self.densityRange.lowerBound : Self.defaultPercent)
            : defaults.integer(forKey: Self.densityKey)
        self.init(scalePercent: percent, densityPercent: density)
    }

    public var scale: CGFloat { CGFloat(scalePercent) / 100 }
    public func points(_ size: CGFloat) -> CGFloat { size * scale }
    /// Slider travel from the tightest layout (0) to the original layout (1).
    public var densityProgress: CGFloat {
        CGFloat(densityPercent - Self.densityRange.lowerBound) / CGFloat(Self.defaultPercent - Self.densityRange.lowerBound)
    }

    /// The new 50% stop is the former 70% layout, 40% along the old 50–100 range.
    public func spacing(_ original: CGFloat, minimum: CGFloat) -> CGFloat {
        let fraction = 0.4 + 0.6 * densityProgress
        return minimum + (original - minimum) * fraction
    }
    public var cardSpacing: CGFloat { spacing(DeckTheme.cardSpacing, minimum: 2) }

    // Retain the original plugin API.
    public static let fontKey = scaleKey
    public static let fontRange = scaleRange
    public var fontPercent: Int { scalePercent }
    public init(fontPercent: Int, compact: Bool = false) {
        self.init(scalePercent: fontPercent, compact: compact)
    }
}

private struct DeckInterfaceKey: EnvironmentKey {
    static let defaultValue = DeckInterface()
}

public extension EnvironmentValues {
    var deckInterface: DeckInterface {
        get { self[DeckInterfaceKey.self] }
        set { self[DeckInterfaceKey.self] = newValue }
    }
}

// Keep new stored properties in modifiers so previously compiled plugins
// still see the same layouts for DeckThemeRoot, DeckCard and DeckDeviceRow.
struct DeckInterfaceModifier: ViewModifier {
    @AppStorage(DeckInterface.compactKey) private var compactMode = false
    @AppStorage(DeckInterface.densityKey) private var density: Int?

    func body(content: Content) -> some View {
        // Only density belongs in the shared theme. Settings has no window zoom.
        let value = density ?? (compactMode ? DeckInterface.densityRange.lowerBound : DeckInterface.defaultPercent)
        content.environment(\.deckInterface, DeckInterface(densityPercent: value))
    }
}

struct DeckPadding: ViewModifier {
    @Environment(\.deckInterface) private var interface
    let regular: (x: CGFloat, y: CGFloat)
    let compact: (x: CGFloat, y: CGFloat)

    func body(content: Content) -> some View {
        content
            .padding(.horizontal, interface.spacing(regular.x, minimum: compact.x))
            .padding(.vertical, interface.spacing(regular.y, minimum: compact.y))
    }
}

public extension View {
    func deckFont(size: CGFloat, weight: Font.Weight = .regular, design: Font.Design = .default) -> some View {
        font(.system(size: size, weight: weight, design: design))
    }

    func deckFont(_ style: Font.TextStyle, weight: Font.Weight? = nil, design: Font.Design? = nil) -> some View {
        font(.system(style, design: design, weight: weight))
    }
}
