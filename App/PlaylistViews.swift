import SwiftUI

struct PlaylistMosaic: View {
    @EnvironmentObject private var library: LibraryStore
    let wallpapers: [Wallpaper]

    var body: some View {
        GeometryReader { geo in
            let shown = Array(wallpapers.prefix(4))
            Group {
                if shown.isEmpty {
                    Theme.panel.overlay(Image(systemName: "play.square.stack").font(.largeTitle).foregroundStyle(.tertiary))
                } else if shown.count < 4 {
                    HStack(spacing: 2) { ForEach(shown) { tile($0) } }
                } else {
                    VStack(spacing: 2) {
                        HStack(spacing: 2) { tile(shown[0]); tile(shown[1]) }
                        HStack(spacing: 2) { tile(shown[2]); tile(shown[3]) }
                    }
                }
            }
            .frame(width: geo.size.width, height: geo.size.height)
        }
    }

    private func tile(_ w: Wallpaper) -> some View {
        Color.clear
            .overlay {
                if let image = library.thumbnail(w) { Image(nsImage: image).resizable().aspectRatio(contentMode: .fill) }
                else { Theme.panel }
            }
            .clipped()
    }
}

struct PlaylistCard: View {
    @EnvironmentObject private var store: PlaylistStore
    @EnvironmentObject private var desktop: DesktopController
    @EnvironmentObject private var screenSaver: ScreenSaverController
    let playlist: Playlist
    @State private var hovering = false

    var body: some View {
        let items = store.wallpapers(in: playlist)
        ZStack(alignment: .bottomLeading) {
            PlaylistMosaic(wallpapers: items)
            LinearGradient(colors: [.clear, .black.opacity(0.75)], startPoint: .center, endPoint: .bottom)
            VStack(alignment: .leading, spacing: 2) {
                Text(playlist.name).font(.headline).lineLimit(1)
                Text(PlaylistDetailView.summary(playlist, items)).font(.caption).foregroundStyle(.white.opacity(0.75)).lineLimit(1)
            }
            .foregroundStyle(.white)
            .padding(12)
        }
        .overlay(alignment: .topLeading) {
            HStack(spacing: 6) {
                if desktop.playlistID == playlist.id { Badge(text: "Desktop", symbol: "desktopcomputer", compact: true) }
                if screenSaver.playlistID == playlist.id { Badge(text: "Screen Saver", symbol: "sparkles.tv", compact: true) }
            }
            .padding(10)
        }
        .aspectRatio(16 / 9, contentMode: .fit)
        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.cardStroke))
        .shadow(color: .black.opacity(hovering ? 0.35 : 0.18), radius: hovering ? 14 : 6, y: hovering ? 8 : 3)
        .scaleEffect(hovering ? 1.025 : 1)
        .animation(.spring(response: 0.3, dampingFraction: 0.8), value: hovering)
        .onHover { hovering = $0 }
        .contentShape(Rectangle())
    }
}

struct PlaylistsPage: View {
    @EnvironmentObject private var store: PlaylistStore
    @EnvironmentObject private var nav: AppNavigation

    private let columns = [GridItem(.adaptive(minimum: 220, maximum: 340), spacing: 18)]

    var body: some View {
        if let p = store.playlist(nav.playlistID) {
            PlaylistDetailView(playlistID: p.id)
                .id(p.id)
        } else {
            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    HStack {
                        SectionHeader(title: "Playlists", subtitle: "Play several videos one after another")
                        Spacer()
                        Button { nav.openPlaylist(store.create(name: "New Playlist")) } label: {
                            Label("New Playlist", systemImage: "plus")
                        }
                        .buttonStyle(GlassButtonStyle())
                        .fixedSize()
                    }
                    if store.playlists.isEmpty {
                        VStack(spacing: 14) {
                            Image(systemName: "play.square.stack").font(.system(size: 44)).foregroundStyle(.secondary)
                            Text("No playlists yet").font(.title3.bold())
                            Text("Group videos so your desktop, screen saver and lock screen keep changing.")
                                .foregroundStyle(.secondary)
                            Button("Create a Playlist") { nav.openPlaylist(store.create(name: "New Playlist")) }
                                .buttonStyle(GradientButtonStyle()).fixedSize()
                        }
                        .frame(maxWidth: .infinity, minHeight: 260)
                        .background(.white.opacity(0.04), in: RoundedRectangle(cornerRadius: 20, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 20, style: .continuous)
                            .strokeBorder(Theme.cardStroke, style: StrokeStyle(lineWidth: 1, dash: [8, 6])))
                    } else {
                        LazyVGrid(columns: columns, spacing: 18) {
                            ForEach(store.playlists) { p in
                                PlaylistCard(playlist: p)
                                    .onTapGesture { nav.openPlaylist(p) }
                                    .contextMenu { PlaylistContextMenu(playlist: p) }
                            }
                        }
                    }
                }
                .padding(28)
            }
        }
    }
}

struct PlaylistContextMenu: View {
    @EnvironmentObject private var store: PlaylistStore
    @EnvironmentObject private var desktop: DesktopController
    @EnvironmentObject private var screenSaver: ScreenSaverController
    @EnvironmentObject private var lockScreen: LockScreenController
    let playlist: Playlist

    var body: some View {
        let empty = playlist.itemIDs.isEmpty
        Button("Play on Desktop") { desktop.setPlaylist(playlist) }.disabled(empty)
        Button("Use as Screen Saver") { screenSaver.set(playlist) }.disabled(empty)
        Button("Add to Lock Screen") { lockScreen.applyPlaylist(playlist) }.disabled(empty)
        Divider()
        Button("Delete Playlist", role: .destructive) { store.delete(playlist) }
    }
}

struct PlaylistDetailView: View {
    @EnvironmentObject private var store: PlaylistStore
    @EnvironmentObject private var library: LibraryStore
    @EnvironmentObject private var desktop: DesktopController
    @EnvironmentObject private var screenSaver: ScreenSaverController
    @EnvironmentObject private var lockScreen: LockScreenController
    @EnvironmentObject private var nav: AppNavigation
    let playlistID: UUID
    @State private var name = ""
    @State private var confirmDelete = false

    static func summary(_ p: Playlist, _ items: [Wallpaper]) -> String {
        let total = Int(items.reduce(0) { $0 + $1.duration }.rounded())
        let length = total >= 60 ? "\(total / 60) min \(total % 60) s" : "\(total) s"
        let count = "\(items.count) video\(items.count == 1 ? "" : "s")"
        return items.isEmpty ? "Empty" : "\(count) · \(length) · changes \(p.changeEvery == .afterEach ? "after each" : "every \(p.changeEvery.shortLabel)")\(p.shuffle ? " · shuffled" : "")"
    }

    var body: some View {
        if let playlist = store.playlist(playlistID) {
            content(playlist)
        }
    }

    private func content(_ playlist: Playlist) -> some View {
        let items = store.wallpapers(in: playlist)
        let available = library.items.filter { !playlist.itemIDs.contains($0.id) }
        return ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                Button { nav.playlistID = nil } label: { Label("Playlists", systemImage: "chevron.left") }
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)

                HStack(alignment: .top, spacing: 22) {
                    PlaylistMosaic(wallpapers: items)
                        .aspectRatio(16 / 9, contentMode: .fit)
                        .frame(width: 280)
                        .clipShape(RoundedRectangle(cornerRadius: 14, style: .continuous))
                        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.cardStroke))
                        .shadow(color: .black.opacity(0.3), radius: 10, y: 5)

                    VStack(alignment: .leading, spacing: 12) {
                        TextField("Playlist name", text: $name)
                            .textFieldStyle(.plain)
                            .font(.system(size: 30, weight: .bold, design: .rounded))
                            .onSubmit { rename(playlist) }
                        Text(Self.summary(playlist, items)).foregroundStyle(.secondary)

                        HStack(spacing: 16) {
                            Picker("Change", selection: binding(playlist, \.changeEvery)) {
                                ForEach(ChangeInterval.allCases) { Text($0.label).tag($0) }
                            }
                            .fixedSize()
                            Toggle("Shuffle", isOn: binding(playlist, \.shuffle))
                                .toggleStyle(.switch)
                                .controlSize(.small)
                        }
                        Text(playlist.changeEvery == .afterEach
                             ? "Each video plays once, then the next one starts."
                             : "Short videos loop until it's time to change; it switches when the current video ends.")
                            .font(.caption).foregroundStyle(.secondary)

                        HStack(spacing: 10) {
                            Button { desktop.setPlaylist(playlist) } label: {
                                Label(desktop.playlistID == playlist.id ? "On Desktop" : "Play on Desktop", systemImage: "desktopcomputer")
                            }
                            .buttonStyle(GradientButtonStyle())
                            Button { screenSaver.set(playlist) } label: {
                                Label(screenSaver.playlistID == playlist.id ? "Screen Saver ✓" : "Screen Saver", systemImage: "sparkles.tv")
                            }
                            .buttonStyle(GlassButtonStyle())
                            Button { lockScreen.applyPlaylist(playlist) } label: {
                                Label("Lock Screen", systemImage: "lock")
                            }
                            .buttonStyle(GlassButtonStyle())
                            .help("Adds this playlist to System Settings → Wallpaper, where you choose “Shuffle \(playlist.name)”")
                            .disabled(lockScreen.pendingPlaylistID == playlist.id)
                        }
                        .fixedSize()
                        .disabled(items.isEmpty)
                        .padding(.top, 4)

                        if lockScreen.pendingPlaylistID == playlist.id {
                            HStack(spacing: 8) {
                                ProgressView().controlSize(.small)
                                Text("Converting videos for the lock screen… \(items.filter { lockScreen.convertingID == $0.id || lockScreen.queuePosition($0.id) != nil }.count) left")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                        }
                    }
                    Spacer(minLength: 0)
                    Button(role: .destructive) { confirmDelete = true } label: { Image(systemName: "trash") }
                        .buttonStyle(.borderless)
                        .help("Delete playlist")
                }

                VStack(alignment: .leading, spacing: 10) {
                    Text("In this playlist").font(.title3.bold())
                    if items.isEmpty {
                        Text("Add videos from your library below.").foregroundStyle(.secondary)
                            .frame(maxWidth: .infinity, minHeight: 80)
                            .background(.white.opacity(0.04), in: RoundedRectangle(cornerRadius: 14, style: .continuous))
                    } else {
                        VStack(spacing: 6) {
                            ForEach(Array(items.enumerated()), id: \.element.id) { index, w in
                                row(w, index: index, count: items.count, playlist: playlist)
                            }
                        }
                    }
                }

                if !available.isEmpty {
                    VStack(alignment: .leading, spacing: 10) {
                        Text("Add from your library").font(.title3.bold())
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 170, maximum: 240), spacing: 12)], spacing: 12) {
                            ForEach(available) { w in
                                Button { store.add(w.id, to: playlist.id) } label: {
                                    ZStack(alignment: .bottomLeading) {
                                        HoverPreview(wallpaper: w)
                                        LinearGradient(colors: [.clear, .black.opacity(0.7)], startPoint: .center, endPoint: .bottom)
                                        Text(w.name).font(.callout.weight(.semibold)).lineLimit(1).foregroundStyle(.white).padding(8)
                                    }
                                    .aspectRatio(16 / 9, contentMode: .fit)
                                    .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                                    .overlay(alignment: .topTrailing) {
                                        Image(systemName: "plus.circle.fill").font(.title3)
                                            .foregroundStyle(.white, Color.accentColor)
                                            .padding(6)
                                    }
                                    .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Theme.cardStroke))
                                }
                                .buttonStyle(.plain)
                                .help("Add \(w.name)")
                            }
                        }
                    }
                }
            }
            .padding(28)
        }
        .onAppear { name = playlist.name }
        .confirmationDialog("Delete “\(playlist.name)”?", isPresented: $confirmDelete) {
            Button("Delete Playlist", role: .destructive) {
                nav.playlistID = nil
                store.delete(playlist)
            }
        } message: {
            Text("The videos stay in your library.")
        }
    }

    private func row(_ w: Wallpaper, index: Int, count: Int, playlist: Playlist) -> some View {
        let playing = desktop.playlistID == playlist.id && desktop.currentID == w.id
        return HStack(spacing: 12) {
            Text("\(index + 1)").font(.callout.monospacedDigit()).foregroundStyle(.secondary).frame(width: 22)
            Color.clear
                .overlay {
                    if let image = library.thumbnail(w) { Image(nsImage: image).resizable().aspectRatio(contentMode: .fill) }
                }
                .frame(width: 96, height: 54)
                .clipShape(RoundedRectangle(cornerRadius: 6, style: .continuous))
            VStack(alignment: .leading, spacing: 2) {
                Text(w.name).font(.callout.weight(.semibold)).lineLimit(1)
                Text("\(w.resolutionLabel) · \(w.durationLabel)\(w.hasAudio == true ? " · Sound" : "")")
                    .font(.caption).foregroundStyle(.secondary)
            }
            if playing {
                Label("Now on desktop", systemImage: "waveform").font(.caption.weight(.semibold)).foregroundStyle(Color.accentColor)
            }
            Spacer()
            Button { move(playlist, from: index, by: -1) } label: { Image(systemName: "chevron.up") }
                .disabled(index == 0).help("Move up")
            Button { move(playlist, from: index, by: 1) } label: { Image(systemName: "chevron.down") }
                .disabled(index == count - 1).help("Move down")
            Button { remove(playlist, w.id) } label: { Image(systemName: "minus.circle") }
                .help("Remove from playlist")
        }
        .buttonStyle(.borderless)
        .padding(8)
        .background(.white.opacity(playing ? 0.09 : 0.04), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
    }

    private func binding<T>(_ p: Playlist, _ key: WritableKeyPath<Playlist, T>) -> Binding<T> {
        Binding(get: { store.playlist(p.id)?[keyPath: key] ?? p[keyPath: key] },
                set: { value in
                    guard var current = store.playlist(p.id) else { return }
                    current[keyPath: key] = value
                    store.update(current)
                })
    }

    private func rename(_ p: Playlist) {
        guard var current = store.playlist(p.id), !name.isEmpty, name != current.name else { return }
        current.name = name
        store.update(current)
    }

    private func move(_ p: Playlist, from index: Int, by offset: Int) {
        guard var current = store.playlist(p.id) else { return }
        let ids = store.wallpapers(in: current).map(\.id)
        let target = index + offset
        guard ids.indices.contains(index), ids.indices.contains(target) else { return }
        var reordered = ids
        reordered.swapAt(index, target)
        current.itemIDs = reordered
        store.update(current)
    }

    private func remove(_ p: Playlist, _ id: UUID) {
        guard var current = store.playlist(p.id) else { return }
        current.itemIDs.removeAll { $0 == id }
        store.update(current)
    }
}

struct AddToPlaylistMenu: View {
    @EnvironmentObject private var store: PlaylistStore
    @EnvironmentObject private var nav: AppNavigation
    let wallpaper: Wallpaper

    var body: some View {
        Menu("Add to Playlist") {
            ForEach(store.playlists) { p in
                Button(p.name) { store.add(wallpaper.id, to: p.id) }
                    .disabled(p.itemIDs.contains(wallpaper.id))
            }
            if !store.playlists.isEmpty { Divider() }
            Button("New Playlist…") { nav.openPlaylist(store.create(name: "New Playlist", itemIDs: [wallpaper.id])) }
        }
    }
}
