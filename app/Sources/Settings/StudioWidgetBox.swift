import SwiftUI

/// 积木的小图标块：面板标题和积木盒共用。
struct StudioWidgetGlyph: View {
    let kind: WidgetKind
    var on = false
    @Environment(\.settingsTheme) private var theme

    var body: some View {
        RoundedRectangle(cornerRadius: 10, style: .continuous)
            .fill(on ? theme.selectionFill : theme.ink06)
            .frame(width: 36, height: 36)
            .overlay {
                Image(systemName: kind == .quotaProvider ? "chart.pie" : kind.symbol)
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(on ? theme.accent : theme.text2)
            }
            .accessibilityHidden(true)
    }
}

/// 没选中积木时的面板：每种积木一张真画面缩略图，点一下放进选好的空位（没选就放第一个空位）。
struct StudioWidgetBox: View {
    @ObservedObject var settings: SettingsStore
    let quota: QuotaStore
    let target: GridSlot?
    let empty: Bool
    let add: (WidgetKind) -> Void
    @Environment(\.settingsTheme) private var theme
    @Environment(\.displayScale) private var displayScale

    let snapshot: Bool

    var body: some View {
        SettingsScroll(snapshot: snapshot) { box }
    }

    private var box: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                Text(L("积木盒", "Widgets")).font(settingsFont(16, 680)).foregroundStyle(theme.text)
                    .accessibilityAddTraits(.isHeader)
                Text(hint).font(settingsFont(13)).foregroundStyle(target == nil ? theme.text2 : theme.accentText).lineLimit(1)
                Spacer(minLength: 0)
            }
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 132, maximum: 180), spacing: 10)], alignment: .leading, spacing: 10) {
                ForEach(WidgetKind.allCases) { kind in
                    StudioWidgetTile(kind: kind, thumb: thumb(kind)) { add(kind) }
                }
            }
        }
        .padding(.horizontal, 20).padding(.vertical, 16)
        .frame(maxWidth: .infinity, alignment: .topLeading)
    }

    private var hint: String {
        if let target {
            return L("放到第 \(target.col + 1) 列第 \(target.row + 1) 行", "Goes to column \(target.col + 1), row \(target.row + 1)")
        }
        return empty
            ? L("这一页还是空的，点一块放进来", "This page is empty. Pick one to start")
            : L("点一块放进空位；也可以先在上面空位点「＋」，点画面上的积木就能改它", "Pick one for the next free spot, or click ＋ on an empty cell first. Click a widget above to edit it")
    }

    /// 每种积木按它在副屏上常见的比例出图，缩略后仍是真画法。
    private func thumb(_ kind: WidgetKind) -> some View {
        let source = Self.source(kind)
        let box = CGSize(width: 132, height: 68)
        let fit = min(box.width / source.width, box.height / source.height)
        let display = CGSize(width: (source.width * fit).rounded(), height: (source.height * fit).rounded())
        let grid = MagneticGrid(columns: 1, rows: 1, margin: 12, gap: 0)
        let music = [.musicCover, .musicControls, .musicLyrics].contains(kind)
        let page = BoardPage(id: "thumb-\(kind.rawValue)", role: .mixed, trackMode: .grid,
                             widgets: [BoardWidget(id: kind.rawValue, kind: kind, surface: kind.defaultSurface,
                                                   slot: GridSlot(col: 0, row: 0, colSpan: 1, rowSpan: 1))])
        return StudioPreviewImage(
            appearance: StudioStage.palette(settings, music: music), page: page, grid: grid, source: source,
            display: display, scale: displayScale, settingsKey: settings.renderKey,
            settings: StudioStage.options(settings, quota)
        ) {
            GridBoardView(page: page, engine: MagneticGridEngine(grid: grid, canvas: source),
                          data: StudioStage.renderData(settings, quota, music: music))
        }
        .equatable()
        .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
        .frame(width: box.width, height: box.height)
    }

    private static func source(_ kind: WidgetKind) -> CGSize {
        switch kind {
        case .statusOverview, .clock: CGSize(width: 320, height: 256)
        case .musicCover: CGSize(width: 480, height: 480)
        case .musicControls: CGSize(width: 680, height: 480)
        case .musicLyrics: CGSize(width: 960, height: 480)
        case .quotaProvider: CGSize(width: 680, height: 504)
        case .costOverview: CGSize(width: 500, height: 504)
        case .costDetail: CGSize(width: 1000, height: 504)
        }
    }
}

private struct StudioWidgetTile<Thumb: View>: View {
    let kind: WidgetKind
    let thumb: Thumb
    let action: () -> Void
    @Environment(\.settingsTheme) private var theme
    @SwiftUI.State private var hovered = false

    var body: some View {
        Button(action: action) {
            VStack(spacing: 8) {
                thumb
                HStack(spacing: 4) {
                    Text(kind.title).font(settingsFont(13, 600)).foregroundStyle(theme.text).lineLimit(1)
                    Spacer(minLength: 0)
                    Image(systemName: "plus").font(.system(size: 11, weight: .bold))
                        .foregroundStyle(hovered ? theme.accent : theme.text3)
                }
                .padding(.horizontal, 2)
            }
            .padding(8)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(hovered ? theme.selectionFill : theme.ink06))
            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous)
                .strokeBorder(hovered ? theme.accent.opacity(0.5) : .clear, lineWidth: 1))
            .contentShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { hovered = $0 }
        .accessibilityLabel(L("添加\(kind.title)", "Add \(kind.title)"))
    }
}
