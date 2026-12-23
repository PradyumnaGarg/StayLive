import AppKit

@MainActor
final class ScreenSaverController: ObservableObject {
    static let shared = ScreenSaverController()

    @Published private(set) var currentID: UUID?
    @Published private(set) var playlistID: UUID?
    @Published private(set) var isInstalled = false
    @Published var errorMessage: String?
    @Published var soundEnabled = UserDefaults.standard.bool(forKey: "saverSound") {
        didSet { UserDefaults.standard.set(soundEnabled, forKey: "saverSound"); rewriteSettings() }
    }
    @Published var volume: Double = UserDefaults.standard.object(forKey: "saverVolume") as? Double ?? 0.6 {
        didSet { UserDefaults.standard.set(volume, forKey: "saverVolume") }
    }

    static let installedURL = FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Screen Savers/StayLive.saver")
    private var embeddedURL: URL? { Bundle.main.resourceURL?.appendingPathComponent("StayLive.saver") }
    private var resources: URL { Self.installedURL.appendingPathComponent("Contents/Resources") }

    @Published private(set) var isSelectedInSystem = false

    private init() {
        if let s = UserDefaults.standard.string(forKey: "screenSaverID") { currentID = UUID(uuidString: s) }
        if let s = UserDefaults.standard.string(forKey: "screenSaverPlaylistID") { playlistID = UUID(uuidString: s) }
        isInstalled = FileManager.default.fileExists(atPath: Self.installedURL.path)
        refreshSelection()
    }

    func refreshSelection() {
        let url = AerialFiles.wallpaperRoot.appendingPathComponent("Store/Index.plist")
        guard let data = try? Data(contentsOf: url),
              let root = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
              let idle = ((root["AllSpacesAndDisplays"] as? [String: Any])?["Idle"] as? [String: Any])?["Content"] as? [String: Any],
              let choice = (idle["Choices"] as? [[String: Any]])?.first,
              let config = choice["Configuration"] as? Data,
              let text = String(data: config, encoding: .utf8) ?? (try? PropertyListSerialization.propertyList(from: config, format: nil))
                  .map({ "\($0)" }) else {
            isSelectedInSystem = false
            return
        }
        isSelectedInSystem = (choice["Provider"] as? String) == "com.apple.wallpaper.choice.screen-saver" && text.contains("StayLive.saver")
    }

    func set(_ w: Wallpaper) {
        do {
            try install([w], interval: .afterEach, shuffle: false)
            currentID = w.id
            playlistID = nil
            UserDefaults.standard.set(w.id.uuidString, forKey: "screenSaverID")
            UserDefaults.standard.removeObject(forKey: "screenSaverPlaylistID")
            refreshSelection()
            ToastCenter.shared.show("Screen saver set to \(w.name)",
                                    message: isSelectedInSystem ? nil : "Pick StayLive in System Settings → Screen Saver to use it.",
                                    symbol: "sparkles.tv")
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func set(_ p: Playlist, announce: Bool = true) {
        let items = PlaylistStore.shared.wallpapers(in: p)
        guard !items.isEmpty else { return }
        do {
            try install(items, interval: p.changeEvery, shuffle: p.shuffle)
            currentID = nil
            playlistID = p.id
            UserDefaults.standard.removeObject(forKey: "screenSaverID")
            UserDefaults.standard.set(p.id.uuidString, forKey: "screenSaverPlaylistID")
            refreshSelection()
            if announce {
                ToastCenter.shared.show("Screen saver playing \(p.name)",
                                        message: isSelectedInSystem ? nil : "Pick StayLive in System Settings → Screen Saver to use it.",
                                        symbol: "sparkles.tv")
            }
        } catch {
            errorMessage = error.localizedDescription
        }
    }

    func playlistChanged() {
        guard let p = PlaylistStore.shared.playlist(playlistID) else { return }
        if PlaylistStore.shared.wallpapers(in: p).isEmpty { playlistDeleted() } else { set(p, announce: false) }
    }

    func playlistDeleted() {
        playlistID = nil
        UserDefaults.standard.removeObject(forKey: "screenSaverPlaylistID")
    }

    private func install(_ items: [Wallpaper], interval: ChangeInterval, shuffle: Bool) throws {
        try installBundleIfNeeded()
        let fm = FileManager.default
        for old in (try? fm.contentsOfDirectory(at: resources, includingPropertiesForKeys: nil)) ?? []
        where old.lastPathComponent.hasPrefix("current.") || old.lastPathComponent.hasPrefix("video-") {
            try? fm.removeItem(at: old)
        }
        var names: [String] = []
        var durations: [Double] = []
        for (i, w) in items.enumerated() {
            let source = LibraryStore.shared.videoURL(w)
            let name = "video-\(i).\(source.pathExtension)"
            try fm.copyItem(at: source, to: resources.appendingPathComponent(name))
            names.append(name)
            durations.append(w.duration)
        }
        try writeSettings(["videos": names, "durations": durations, "interval": interval.rawValue, "shuffle": shuffle])
    }

    func applyVolume() { rewriteSettings() }

    func upgradeIfNeeded() {
        guard isInstalled, let embeddedURL,
              Bundle(url: embeddedURL)?.infoDictionary?["CFBundleVersion"] as? String
                != Bundle(url: Self.installedURL)?.infoDictionary?["CFBundleVersion"] as? String,
              currentID != nil || playlistID != nil else { return }
        if let p = PlaylistStore.shared.playlist(playlistID) { set(p, announce: false) }
        else if let w = LibraryStore.shared.item(currentID) { set(w) }
    }

    func openSystemSettings() {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.ScreenSaver-Settings.extension")!)
    }

    private func rewriteSettings() {
        guard isInstalled,
              let dict = NSDictionary(contentsOf: resources.appendingPathComponent("settings.plist")) as? [String: Any],
              dict["videos"] != nil || dict["video"] != nil else { return }
        try? writeSettings(dict)
    }

    private func writeSettings(_ playback: [String: Any]) throws {
        var dict = playback
        dict["sound"] = soundEnabled
        dict["volume"] = volume
        try (dict as NSDictionary).write(to: resources.appendingPathComponent("settings.plist"))
        try resign()
    }

    private func installBundleIfNeeded() throws {
        guard let embeddedURL else { throw CocoaError(.fileNoSuchFile) }
        let fm = FileManager.default
        let embeddedVersion = Bundle(url: embeddedURL)?.infoDictionary?["CFBundleVersion"] as? String
        let installedVersion = Bundle(url: Self.installedURL)?.infoDictionary?["CFBundleVersion"] as? String
        if fm.fileExists(atPath: Self.installedURL.path), embeddedVersion == installedVersion { return }
        try fm.createDirectory(at: Self.installedURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? fm.removeItem(at: Self.installedURL)
        try fm.copyItem(at: embeddedURL, to: Self.installedURL)
        isInstalled = true
    }

    private func resign() throws {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/codesign")
        p.arguments = ["--force", "--sign", "-", Self.installedURL.path]
        try p.run()
        p.waitUntilExit()
        if p.terminationStatus != 0 { throw CocoaError(.fileWriteUnknown) }
    }
}
