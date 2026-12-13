import SwiftUI

@main
struct ShareLinkMacApp: App {
    var body: some Scene {
        WindowGroup { ShareLinkMacRootView() }
            .defaultSize(width: 1050, height: 720)
    }
}

struct ShareLinkMacRootView: View {
    @State private var page = "Overview"
    var body: some View {
        NavigationSplitView {
            List(["Overview", "Devices", "Transfers", "Settings"], id: \.self, selection: $page) { item in
                Label(item, systemImage: icon(for: item)).tag(item)
            }
            .navigationTitle("ShareLink")
            .listStyle(.sidebar)
        } detail: {
            VStack(alignment: .leading, spacing: 18) {
                HStack {
                    ShareLinkMacMark().frame(width: 42, height: 42)
                    VStack(alignment: .leading) {
                        Text("ShareLink").font(.title2.bold())
                        Text("Version 1.0.0").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                }
                Text(title).font(.system(size: 32, weight: .bold))
                Text("Direct file sharing on your local Wi-Fi network.").foregroundStyle(.secondary)
                Group {
                    if page == "Overview" {
                        info("Send files", "Choose any file macOS allows you to access.", "arrow.up.right")
                        info("Receive files", "Approve every incoming transfer.", "arrow.down.left")
                        info("Private by design", "No account and no cloud upload.", "lock.shield")
                    } else if page == "Devices" {
                        info("Nearby devices", "Only devices with visibility enabled will appear.", "dot.radiowaves.left.and.right")
                    } else if page == "Transfers" {
                        info("No transfers yet", "Your transfer history will appear here.", "arrow.left.arrow.right")
                    } else {
                        info("Open source", "ShareLink is distributed under the MIT License.", "info.circle")
                    }
                }
                Spacer()
            }.padding(34).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(Color(nsColor: .windowBackgroundColor))
        }
    }
    private var title: String {
        switch page { case "Devices": "Nearby devices"; case "Transfers": "Transfers"; case "Settings": "Settings"; default: "Share without limits." }
    }
    private func icon(for item: String) -> String {
        switch item { case "Devices": "laptopcomputer.and.iphone"; case "Transfers": "arrow.left.arrow.right"; case "Settings": "gearshape"; default: "square.grid.2x2" }
    }
    private func info(_ title: String, _ detail: String, _ symbol: String) -> some View {
        HStack(spacing: 14) {
            Image(systemName: symbol).font(.title2).foregroundStyle(Color.blue).frame(width: 48, height: 48)
                .background(Color.blue.opacity(0.09), in: RoundedRectangle(cornerRadius: 14))
            VStack(alignment: .leading, spacing: 4) { Text(title).font(.headline); Text(detail).font(.subheadline).foregroundStyle(.secondary) }
            Spacer()
        }.padding(18).background(.quaternary.opacity(0.35), in: RoundedRectangle(cornerRadius: 16))
    }
}

struct ShareLinkMacMark: View {
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 13).fill(Color(red: 0.10, green: 0.45, blue: 0.91))
            Image(systemName: "link").font(.system(size: 22, weight: .bold)).foregroundStyle(.white)
        }
    }
}
