import AppKit
import AVFoundation
import IOKit.ps
import ServiceManagement

final class WallpaperWindow: NSWindow {
    let screenID: CGDirectDisplayID
    private let player = AVQueuePlayer()
    private var looper: AVPlayerLooper?
    private let playerLayer = AVPlayerLayer()
    private var endObserver: NSObjectProtocol?
    var onClipEnd: ((WallpaperWindow) -> Void)?
    var isPlaying: Bool { player.rate != 0 }

    init(screen: NSScreen) {
        screenID = (screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID) ?? 0
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false)
        level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopWindow)))
        collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenNone]
        ignoresMouseEvents = true
        isOpaque = true
        backgroundColor = .black
        hasShadow = false
        isReleasedWhenClosed = false

        let view = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        view.wantsLayer = true
        playerLayer.player = player
        playerLayer.videoGravity = .resizeAspectFill
        playerLayer.frame = view.bounds
        playerLayer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        view.layer?.addSublayer(playerLayer)
        contentView = view

        player.isMuted = true
        player.preventsDisplaySleepDuringVideoPlayback = false
        setFrame(screen.frame, display: true)

        endObserver = NotificationCenter.default.addObserver(forName: AVPlayerItem.didPlayToEndTimeNotification, object: nil, queue: .main) { [weak self] note in
            guard let self, let item = note.object as? AVPlayerItem, self.player.items().contains(item) else { return }
            self.onClipEnd?(self)
        }
    }

    deinit { endObserver.map(NotificationCenter.default.removeObserver) }

    func load(_ url: URL?, fade: Bool = false) {
        guard fade, url != nil, player.currentItem != nil else { swap(to: url); return }
        let wasPlaying = player.rate != 0
        CATransaction.begin()
        CATransaction.setAnimationDuration(0.45)
        CATransaction.setCompletionBlock { [weak self] in
            guard let self else { return }
            self.swap(to: url)
            if wasPlaying { self.player.play() }
            CATransaction.begin()
            CATransaction.setAnimationDuration(0.6)
            self.playerLayer.opacity = 1
            CATransaction.commit()
        }
        playerLayer.opacity = 0
        CATransaction.commit()
    }

    private func swap(to url: URL?) {
        player.pause()
        looper?.disableLooping()
        looper = nil
        player.removeAllItems()
        guard let url else { return }
        looper = AVPlayerLooper(player: player, templateItem: AVPlayerItem(url: url))
    }

    func setAudio(muted: Bool, volume: Float) {
        player.isMuted = muted
        player.volume = volume
    }

    func setPlaying(_ playing: Bool) {
        if playing, player.rate == 0 { player.play() }
        if !playing, player.rate != 0 { player.pause() }
    }
}

@MainActor
final class DesktopController: ObservableObject {
    static let shared = DesktopController()

    @Published private(set) var currentID: UUID?
    @Published private(set) var playlistID: UUID?
    private var sequence = PlaylistSequence()
    @Published private(set) var isUserPaused = UserDefaults.standard.bool(forKey: "userPaused")
    @Published private(set) var isPlaying = false
    @Published var pauseOnBattery = UserDefaults.standard.bool(forKey: "pauseOnBattery") {
        didSet { UserDefaults.standard.set(pauseOnBattery, forKey: "pauseOnBattery"); updatePlayback() }
    }
    @Published var launchAtLogin = SMAppService.mainApp.status == .enabled {
        didSet { setLaunchAtLogin(launchAtLogin) }
    }
    @Published var launchAtLoginError: String?
    @Published var soundEnabled = UserDefaults.standard.bool(forKey: "soundEnabled") {
        didSet { UserDefaults.standard.set(soundEnabled, forKey: "soundEnabled"); applyAudio() }
    }
    @Published var volume: Double = UserDefaults.standard.object(forKey: "volume") as? Double ?? 0.6 {
        didSet { UserDefaults.standard.set(volume, forKey: "volume"); applyAudio() }
    }

    private var windows: [WallpaperWindow] = []
    private var screenLocked = false
    private var screensAsleep = false
    private var onBattery = false
    private var batteryTimer: Timer?

    private init() {
        if let s = UserDefaults.standard.string(forKey: "desktopWallpaperID") { currentID = UUID(uuidString: s) }
        if let s = UserDefaults.standard.string(forKey: "desktopPlaylistID"), let p = PlaylistStore.shared.playlist(UUID(uuidString: s)) {
            playlistID = p.id
            resetSequence(p, startingAt: currentID)
            currentID = sequence.current
            UserDefaults.standard.set(currentID?.uuidString, forKey: "desktopWallpaperID")
        }
    }

    func start() {
        if !UserDefaults.standard.bool(forKey: "didConfigureLaunchAtLogin") {
            UserDefaults.standard.set(true, forKey: "didConfigureLaunchAtLogin")
            if SMAppService.mainApp.status != .enabled { launchAtLogin = true }
        }
        rebuildWindows()
        let nc = NotificationCenter.default
        nc.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.rebuildWindows() }
        }
        let wnc = NSWorkspace.shared.notificationCenter
        wnc.addObserver(forName: NSWorkspace.screensDidSleepNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.screensAsleep = true; self?.updatePlayback() }
        }
        wnc.addObserver(forName: NSWorkspace.screensDidWakeNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.screensAsleep = false; self?.updatePlayback() }
        }
        let dnc = DistributedNotificationCenter.default()
        dnc.addObserver(forName: .init("com.apple.screenIsLocked"), object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.screenLocked = true; self?.updatePlayback() }
        }
        dnc.addObserver(forName: .init("com.apple.screenIsUnlocked"), object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.screenLocked = false; self?.updatePlayback() }
        }
        refreshBattery()
        batteryTimer = Timer.scheduledTimer(withTimeInterval: 20, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.refreshBattery() }
        }
    }

    @Published private(set) var previewID: UUID?

    func setWallpaper(_ id: UUID?, announce: Bool = true) {
        previewID = nil
        playlistID = nil
        UserDefaults.standard.removeObject(forKey: "desktopPlaylistID")
        currentID = id
        UserDefaults.standard.set(id?.uuidString, forKey: "desktopWallpaperID")
        loadWindows()
        if announce, let w = LibraryStore.shared.item(id) {
            ToastCenter.shared.show("Desktop set to \(w.name)", symbol: "desktopcomputer")
        }
    }

    func setPlaylist(_ p: Playlist, announce: Bool = true) {
        previewID = nil
        playlistID = p.id
        UserDefaults.standard.set(p.id.uuidString, forKey: "desktopPlaylistID")
        resetSequence(p, startingAt: nil)
        showCurrent(fade: false)
        if announce {
            ToastCenter.shared.show("Desktop playing \(p.name)",
                                    message: "\(p.itemIDs.count) videos, changing \(p.changeEvery == .afterEach ? "after each video" : "every \(p.changeEvery.shortLabel)").",
                                    symbol: "play.square.stack")
        }
    }

    func playlistChanged() {
        guard let p = PlaylistStore.shared.playlist(playlistID) else { return }
        let valid = PlaylistStore.shared.wallpapers(in: p).map(\.id)
        if let currentID, valid.contains(currentID) {
            resetSequence(p, startingAt: currentID)
        } else {
            resetSequence(p, startingAt: nil)
            showCurrent(fade: true)
        }
    }

    func skip() {
        guard let p = PlaylistStore.shared.playlist(playlistID) else { return }
        sequence.advance(shuffle: p.shuffle)
        showCurrent(fade: true)
    }

    private func resetSequence(_ p: Playlist, startingAt start: UUID?) {
        sequence.reset(PlaylistStore.shared.wallpapers(in: p).map(\.id), shuffle: p.shuffle, startingAt: start)
    }

    private func showCurrent(fade: Bool) {
        guard previewID == nil else { return }
        currentID = sequence.current
        UserDefaults.standard.set(currentID?.uuidString, forKey: "desktopWallpaperID")
        loadWindows(fade: fade)
    }

    private func clipEnded(from window: WallpaperWindow) {
        guard window === windows.first(where: \.isPlaying), previewID == nil, let p = PlaylistStore.shared.playlist(playlistID),
              let w = LibraryStore.shared.item(currentID) else { return }
        if sequence.clipEnded(duration: w.duration, interval: p.changeEvery, shuffle: p.shuffle) {
            showCurrent(fade: true)
        }
    }

    func startPreview(_ id: UUID) {
        previewID = id
        loadWindows()
    }

    func endPreview() {
        guard previewID != nil else { return }
        previewID = nil
        loadWindows()
        ToastCenter.shared.show("Preview ended", message: "Your desktop is back. Press Apply to keep a wallpaper.",
                                symbol: "eye", style: .info)
    }

    private func loadWindows(fade: Bool = false) {
        let url = LibraryStore.shared.item(previewID ?? currentID).map { LibraryStore.shared.videoURL($0) }
        windows.forEach { $0.load(url, fade: fade) }
        applyAudio()
        updatePlayback()
    }

    private func applyAudio() {
        let mainID = NSScreen.screens.first.flatMap { $0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? CGDirectDisplayID }
        for w in windows {
            w.setAudio(muted: !(soundEnabled && w.screenID == mainID), volume: Float(volume))
        }
    }

    func togglePause() {
        isUserPaused.toggle()
        UserDefaults.standard.set(isUserPaused, forKey: "userPaused")
        updatePlayback()
    }

    private func rebuildWindows() {
        NotificationCenter.default.removeObserver(self, name: NSWindow.didChangeOcclusionStateNotification, object: nil)
        windows.forEach { $0.close() }
        windows = NSScreen.screens.map { WallpaperWindow(screen: $0) }
        let url = LibraryStore.shared.item(previewID ?? currentID).map { LibraryStore.shared.videoURL($0) }
        for w in windows {
            w.onClipEnd = { [weak self] w in MainActor.assumeIsolated { self?.clipEnded(from: w) } }
            w.load(url)
            w.orderBack(nil)
            NotificationCenter.default.addObserver(self, selector: #selector(occlusionChanged),
                                                   name: NSWindow.didChangeOcclusionStateNotification, object: w)
        }
        applyAudio()
        updatePlayback()
    }

    @objc private func occlusionChanged() { updatePlayback() }

    private func refreshBattery() {
        let info = IOPSCopyPowerSourcesInfo()?.takeRetainedValue()
        let type = info.flatMap { IOPSGetProvidingPowerSourceType($0)?.takeUnretainedValue() as String? }
        let battery = type == kIOPMBatteryPowerKey
        if battery != onBattery { onBattery = battery; updatePlayback() }
    }

    private func updatePlayback() {
        let active = currentID != nil && !isUserPaused && !screenLocked && !screensAsleep && !(pauseOnBattery && onBattery)
        var anyPlaying = false
        for w in windows {
            let play = active && w.occlusionState.contains(.visible)
            w.setPlaying(play)
            anyPlaying = anyPlaying || play
        }
        isPlaying = anyPlaying
    }

    private func setLaunchAtLogin(_ enabled: Bool) {
        do {
            if enabled { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
            launchAtLoginError = nil
        } catch {
            launchAtLoginError = error.localizedDescription
        }
    }
}
