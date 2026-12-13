import SwiftUI

@main
struct ShareLinkApp: App {
    var body: some Scene {
        WindowGroup { ShareLinkRootView() }
    }
}

struct ShareLinkRootView: View {
    @State private var selected = 0
    private let blue = Color(red: 0.10, green: 0.45, blue: 0.91)

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                ShareLinkMark().frame(width: 38, height: 38)
                VStack(alignment: .leading, spacing: 1) {
                    Text("ShareLink").font(.system(size: 21, weight: .bold))
                    Text("Local file sharing").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Text("1.0.0").font(.caption).foregroundStyle(.secondary)
            }.padding(20).background(.white)
            HStack(spacing: 8) {
                ForEach(["Home", "Devices", "Activity", "Settings"].indices, id: \.self) { index in
                    Button(["Home", "Devices", "Activity", "Settings"][index]) { selected = index }
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(selected == index ? .white : Color.gray)
                        .frame(maxWidth: .infinity).padding(.vertical, 12)
                        .background(selected == index ? blue : Color.white, in: RoundedRectangle(cornerRadius: 12))
                }
            }.padding()
            VStack(alignment: .leading, spacing: 16) {
                Text(["Share without limits.", "Nearby devices", "Transfers", "Settings"][selected])
                    .font(.system(size: 29, weight: .bold))
                Text("Direct file sharing on your local Wi-Fi network.")
                    .foregroundStyle(.secondary)
                if selected == 0 {
                    feature("Send files", "Choose any file available to this app.", "arrow.up.right")
                    feature("Receive files", "Approve every incoming transfer.", "arrow.down.left")
                    feature("Private by design", "No account and no cloud upload.", "lock.shield")
                } else if selected == 1 {
                    feature("Device visibility", "Your device appears only while you enable visibility.", "dot.radiowaves.left.and.right")
                    feature("No devices yet", "Nearby discovery will be listed here.", "laptopcomputer.and.iphone")
                } else if selected == 2 {
                    feature("No transfers yet", "Your recent transfers will appear here.", "arrow.left.arrow.right")
                } else {
                    feature("ShareLink 1.0.0", "Open source · MIT License", "info.circle")
                }
                Spacer()
            }.padding(22).frame(maxWidth: .infinity, alignment: .leading)
            Spacer(minLength: 0)
        }.background(Color(red: 0.96, green: 0.97, blue: 0.99))
    }

    private func feature(_ title: String, _ detail: String, _ symbol: String) -> some View {
        HStack(spacing: 14) {
            Image(systemName: symbol).font(.system(size: 22, weight: .medium)).foregroundStyle(blue)
                .frame(width: 48, height: 48).background(blue.opacity(0.09), in: RoundedRectangle(cornerRadius: 14))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.system(size: 16, weight: .bold))
                Text(detail).font(.system(size: 13)).foregroundStyle(.secondary)
            }
            Spacer()
        }.padding(16).background(.white, in: RoundedRectangle(cornerRadius: 18))
    }
}

struct ShareLinkMark: View {
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 12).fill(Color(red: 0.10, green: 0.45, blue: 0.91))
            Image(systemName: "link").font(.system(size: 21, weight: .bold)).foregroundStyle(.white)
        }
    }
}
