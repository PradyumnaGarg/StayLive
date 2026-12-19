import Foundation

enum ChangeInterval: Int, Codable, CaseIterable, Identifiable {
    case afterEach = 0
    case oneMinute = 60
    case fiveMinutes = 300
    case fifteenMinutes = 900
    case oneHour = 3600

    var id: Int { rawValue }

    var label: String {
        switch self {
        case .afterEach: return "After each video"
        case .oneMinute: return "Every minute"
        case .fiveMinutes: return "Every 5 minutes"
        case .fifteenMinutes: return "Every 15 minutes"
        case .oneHour: return "Every hour"
        }
    }

    var shortLabel: String {
        switch self {
        case .afterEach: return "each video"
        case .oneMinute: return "1 min"
        case .fiveMinutes: return "5 min"
        case .fifteenMinutes: return "15 min"
        case .oneHour: return "1 hour"
        }
    }
}

struct Playlist: Identifiable, Codable, Hashable {
    var id = UUID()
    var name: String
    var itemIDs: [UUID] = []
    var shuffle = false
    var changeEvery: ChangeInterval = .afterEach
    var createdAt = Date()
}

extension AppPaths {
    static let playlistsFile = root.appendingPathComponent("playlists.json")
}

@MainActor
final class PlaylistStore: ObservableObject {
    static let shared = PlaylistStore()

    @Published private(set) var playlists: [Playlist] = []

    private init() {
        if let data = try? Data(contentsOf: AppPaths.playlistsFile),
           let decoded = try? JSONDecoder().decode([Playlist].self, from: data) {
            playlists = decoded
        }
    }

    func playlist(_ id: UUID?) -> Playlist? { playlists.first { $0.id == id } }

    func wallpapers(in p: Playlist) -> [Wallpaper] {
        let library = LibraryStore.shared
        return p.itemIDs.compactMap { library.item($0) }
    }

    @discardableResult
    func create(name: String, itemIDs: [UUID] = []) -> Playlist {
        var base = name.isEmpty ? "New Playlist" : name
        if playlists.contains(where: { $0.name == base }) {
            var n = 2
            while playlists.contains(where: { $0.name == "\(base) \(n)" }) { n += 1 }
            base = "\(base) \(n)"
        }
        let p = Playlist(name: base, itemIDs: itemIDs)
        playlists.append(p)
        save()
        return p
    }

    func update(_ p: Playlist) {
        guard let i = playlists.firstIndex(where: { $0.id == p.id }) else { return }
        playlists[i] = p
        save()
        PlaylistUsage.changed(p.id)
    }

    func add(_ wallpaperID: UUID, to playlistID: UUID) {
        guard var p = playlist(playlistID), !p.itemIDs.contains(wallpaperID) else { return }
        p.itemIDs.append(wallpaperID)
        update(p)
    }

    func delete(_ p: Playlist) {
        playlists.removeAll { $0.id == p.id }
        save()
        PlaylistUsage.deleted(p.id)
    }

    func wallpaperRemoved(_ id: UUID) {
        var changed: [UUID] = []
        for i in playlists.indices where playlists[i].itemIDs.contains(id) {
            playlists[i].itemIDs.removeAll { $0 == id }
            changed.append(playlists[i].id)
        }
        guard !changed.isEmpty else { return }
        save()
        changed.forEach(PlaylistUsage.changed)
    }

    private func save() {
        if let data = try? JSONEncoder().encode(playlists) { try? data.write(to: AppPaths.playlistsFile, options: .atomic) }
    }
}

@MainActor
enum PlaylistUsage {
    private static var pending: Task<Void, Never>?

    static func changed(_ id: UUID) {
        if DesktopController.shared.playlistID == id { DesktopController.shared.playlistChanged() }
        pending?.cancel()
        pending = Task { @MainActor in
            try? await Task.sleep(for: .seconds(2))
            guard !Task.isCancelled else { return }
            if ScreenSaverController.shared.playlistID == id { ScreenSaverController.shared.playlistChanged() }
            LockScreenController.shared.playlistsChanged()
        }
    }

    static func deleted(_ id: UUID) {
        if DesktopController.shared.playlistID == id { DesktopController.shared.setWallpaper(DesktopController.shared.currentID, announce: false) }
        if ScreenSaverController.shared.playlistID == id { ScreenSaverController.shared.playlistDeleted() }
        LockScreenController.shared.playlistsChanged()
    }
}

struct PlaylistSequence {
    private(set) var order: [UUID] = []
    private(set) var position = 0
    private(set) var playedSeconds: Double = 0

    var current: UUID? { order.indices.contains(position) ? order[position] : nil }

    mutating func reset(_ items: [UUID], shuffle: Bool, startingAt start: UUID? = nil) {
        order = shuffle ? items.shuffled() : items
        if let start, let i = order.firstIndex(of: start) {
            if shuffle { order.swapAt(0, i); position = 0 } else { position = i }
        } else {
            position = 0
        }
        playedSeconds = 0
    }

    mutating func clipEnded(duration: Double, interval: ChangeInterval, shuffle: Bool) -> Bool {
        guard order.count > 1 else { return false }
        playedSeconds += duration
        guard interval == .afterEach || playedSeconds >= Double(interval.rawValue) else { return false }
        advance(shuffle: shuffle)
        return true
    }

    mutating func advance(shuffle: Bool) {
        playedSeconds = 0
        position += 1
        guard position >= order.count else { return }
        let last = order.last
        order = shuffle ? order.shuffled() : order
        if shuffle, order.count > 1, order.first == last { order.swapAt(0, order.count - 1) }
        position = 0
    }
}
