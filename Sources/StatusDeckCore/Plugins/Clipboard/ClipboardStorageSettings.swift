import AppKit
import StatusDeckKit
import SwiftUI

enum ClipboardRetention {
    static let limits = [100, 500, 1000, 2000, 3000, 5000]
    static let cleanupDays = [1, 3, 7, 14, 30, 60, 90, 180, 365]

    // Keep an older saved choice (notably 200) until the user picks a new one.
    static func choices(current: Int) -> [Int] {
        limits.contains(current) ? limits : (limits + [current]).sorted()
    }
}

struct ClipboardStorageSettings: View {
    @ObservedObject var model: ClipboardModel
    var openDirectory: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    @State private var days = 7
    @State private var pending: Confirmation?
    @State private var confirmingClear = false
    @State private var working = false
    @State private var feedback: String?
    @State private var usage: ClipboardStore.DiskUsage?
    @State private var scanning = false
    @State private var refresh = 0

    private enum Confirmation: Identifiable {
        case lowerLimit(Int, Int)
        case cleanup(ClipboardStore.Cleanup)
        var id: String {
            switch self {
            case .lowerLimit: "limit"
            case .cleanup: "cleanup"
            }
        }
    }

    var body: some View {
        Section {
            Picker(DeckL("最多保留", "Keep up to"), selection: Binding(
                get: { model.maximumItems },
                set: { limit in
                    let excess = model.unpinnedCount - limit
                    if limit < model.maximumItems && excess > 0 {
                        pending = .lowerLimit(limit, excess)
                    } else {
                        model.maximumItems = limit
                    }
                }
            )) {
                ForEach(ClipboardRetention.choices(current: model.maximumItems), id: \.self) { count in
                    Text(DeckLF("%ld 条", "%ld items", count)).tag(count)
                }
            }
            .accessibilityIdentifier("clipboard.limit")
            Picker(DeckL("保留时间"), selection: $model.retentionDays) {
                Text(DeckL("7 天")).tag(7)
                Text(DeckL("30 天")).tag(30)
                Text(DeckL("90 天")).tag(90)
                Text(DeckL("一年")).tag(365)
                Text(DeckL("永久")).tag(0)
            }
        } header: {
            Text(DeckL("历史记录", "History"))
        } footer: {
            Text(DeckL("条数和时间限制同时生效。置顶记录不计入上限，也不会被按天清理。",
                       "Both limits apply. Pinned items are exempt from limits and age-based cleanup."))
                .font(.footnote).foregroundStyle(.secondary)
        }
        .disabled(working)

        Section(DeckL("存储空间", "Storage")) {
            storage
            HStack(spacing: 10) {
                Picker(DeckL("手动清理", "Manual cleanup"), selection: $days) {
                    ForEach(ClipboardRetention.cleanupDays, id: \.self) { day in
                        Text(DeckLF("%ld 天前", "Older than %ld days", day)).tag(day)
                    }
                }
                .accessibilityIdentifier("clipboard.cleanupDays")
                .onChange(of: days) { _ in feedback = nil }
                Button(DeckL("清理…", "Clean up…"), action: previewCleanup)
                    .disabled(working || model.storageDirectory == nil)
                    .accessibilityIdentifier("clipboard.cleanup")
            }
            .alert(item: $pending, content: confirm)
            if let feedback {
                Text(feedback).font(.footnote).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                Text(DeckLF("共 %ld 条，已置顶 %ld 条", "%ld items, %ld pinned",
                            model.totalCount, model.totalCount - model.unpinnedCount))
                    .font(.callout).foregroundStyle(.secondary)
                Spacer()
                Button(DeckL("清空历史…")) { confirmingClear = true }
                    .disabled(working || model.totalCount == 0)
            }
            .confirmationDialog(DeckL("清空剪贴板历史？"), isPresented: $confirmingClear) {
                Button(DeckL("清空，保留置顶"), role: .destructive) { clear(keepingPinned: true) }
                Button(DeckL("全部清空"), role: .destructive) { clear(keepingPinned: false) }
            } message: {
                Text(DeckL("删除后不能恢复。"))
            }
        }
    }

    private var storage: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 7) {
                    Text(DeckL("磁盘占用", "Disk usage"))
                    Text(usage.map { Format.bytes($0.total) } ?? (scanning ? "…" : "—"))
                        .fontWeight(.semibold).monospacedDigit()
                    Button { refresh += 1 } label: {
                        Image(systemName: "arrow.clockwise")
                    }
                    .buttonStyle(.borderless)
                    .disabled(scanning || working)
                    .help(DeckL("重新检测占用空间", "Recalculate disk usage"))
                    .accessibilityLabel(DeckL("重新检测占用空间", "Recalculate disk usage"))
                    .accessibilityIdentifier("clipboard.measure")
                }
                if let usage {
                    Text(DeckLF("数据库 %1$@  ·  附件 %2$@", "Database %1$@  ·  Attachments %2$@",
                                Format.bytes(usage.database), Format.bytes(usage.attachments)))
                        .font(.footnote).foregroundStyle(.secondary)
                } else if !scanning {
                    Text(DeckL("暂时无法读取占用空间", "Disk usage unavailable"))
                        .font(.footnote).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 0)
            Button {
                guard let directory = model.storageDirectory, openDirectory(directory) else {
                    feedback = DeckL("无法在访达中打开存储目录。", "Could not open the storage folder in Finder.")
                    return
                }
            } label: {
                Label(DeckL("打开存储目录", "Open folder"), systemImage: "folder")
            }
            .help(model.storageDirectory?.path ?? "")
            .disabled(model.storageDirectory == nil)
            .accessibilityIdentifier("clipboard.openFolder")
        }
        .padding(.vertical, 3)
        .task(id: [model.totalCount, model.totalBytes, refresh]) {
            guard let directory = model.storageDirectory else { return }
            scanning = true
            let result = await Task.detached(priority: .utility) {
                try? ClipboardStore.diskUsage(in: directory)
            }.value
            guard !Task.isCancelled else { return }
            usage = result
            scanning = false
        }
    }

    private func previewCleanup() {
        working = true
        feedback = nil
        let interval = days
        Task {
            defer { working = false }
            do {
                let preview = try await model.previewCleanup(days: interval)
                if preview.count == 0 {
                    feedback = DeckLF("没有超过 %ld 天的未置顶记录。", "No unpinned items older than %ld days.", interval)
                } else {
                    pending = .cleanup(preview)
                }
            } catch {
                feedback = DeckL("无法读取剪贴板历史，请重试。", "Could not read clipboard history. Try again.")
            }
        }
    }

    private func confirm(_ choice: Confirmation) -> Alert {
        let cancel: Alert.Button = .cancel(Text(DeckL("取消")))
        switch choice {
        case let .lowerLimit(limit, excess):
            return Alert(
                title: Text(DeckLF("改为保留 %ld 条？", "Keep %ld items?", limit)),
                message: Text(DeckLF("将删除最早的 %ld 条未置顶记录，删除后不能恢复。",
                                    "The oldest %ld unpinned items will be permanently removed.", excess)),
                primaryButton: .destructive(Text(DeckL("更改并清理", "Change and clean up"))) {
                    feedback = nil
                    model.maximumItems = limit
                },
                secondaryButton: cancel)
        case let .cleanup(preview):
            return Alert(
                title: Text(DeckLF("清理 %ld 天前的 %ld 条记录？", "Delete %2$ld items older than %1$ld days?",
                                   preview.days, preview.count)),
                message: Text(DeckL("按最近复制或使用时间计算。保留置顶记录和原始文件，不改变自动保留设置。清理后不能恢复。",
                                    "Based on the last copy or use. Pinned items, original files and automatic limits are kept. This cannot be undone.")),
                primaryButton: .destructive(Text(DeckL("清理", "Clean up"))) {
                    working = true
                    Task {
                        defer { working = false }
                        do {
                            let removed = try await model.clean(preview)
                            feedback = DeckLF("已清理 %ld 条记录。", "Removed %ld items.", removed)
                            refresh += 1
                        } catch {
                            feedback = DeckL("清理未完成，请重新检查后再试。", "Cleanup failed. Check the selection and try again.")
                        }
                    }
                },
                secondaryButton: cancel)
        }
    }

    private func clear(keepingPinned: Bool) {
        feedback = nil
        model.clearHistory(keepingPinned: keepingPinned)
    }
}
