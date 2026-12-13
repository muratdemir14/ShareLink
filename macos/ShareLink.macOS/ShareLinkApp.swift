import SwiftUI

@main
struct ShareLinkMacApp: App {
    var body: some Scene {
        WindowGroup { ShareLinkMacRootView() }.defaultSize(width: 1050, height: 720)
    }
}

struct ShareLinkMacRootView: View {
    var body: some View { ShareLinkRootView().frame(minWidth: 760, minHeight: 560) }
}

import SwiftUI
import UniformTypeIdentifiers
import UserNotifications
import AppKit

struct ShareLinkRootView: View {
    @StateObject private var engine = LanTransferEngine()
    @State private var selected = 0
    @State private var showPicker = false
    @State private var selectedDevice: LanTransferEngine.NearbyDevice?
    @State private var transferStatus = "Ready"
    @State private var activity: [String] = UserDefaults.standard.stringArray(forKey: "sharelink.activity") ?? []
    private let blue = Color(red: 0.10, green: 0.45, blue: 0.91)
    private let tabs = ["Home", "Devices", "Activity", "Settings"]

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                ShareLinkMark().frame(width: 38, height: 38)
                VStack(alignment: .leading, spacing: 1) {
                    Text("ShareLink").font(.system(size: 21, weight: .bold))
                    Text("Local Wi-Fi file sharing").font(.caption).foregroundStyle(.secondary)
                }
                Spacer()
                Text("1.0.0").font(.caption).foregroundStyle(.secondary)
            }.padding(20).background(.white)
            HStack(spacing: 8) {
                ForEach(tabs.indices, id: \.self) { index in
                    Button(tabs[index]) { selected = index }
                        .font(.system(size: 12, weight: .semibold))
                        .foregroundStyle(selected == index ? .white : Color.gray)
                        .frame(maxWidth: .infinity).padding(.vertical, 12)
                        .background(selected == index ? blue : Color.white, in: RoundedRectangle(cornerRadius: 12))
                }
            }.padding()
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    switch selected {
                    case 0:
                        Text("Share files, directly.").font(.system(size: 29, weight: .bold))
                        Text("Devices are discoverable only while visibility is enabled.")
                            .foregroundStyle(.secondary)
                        actionCard("Device visibility", engine.visible ? "Your device is visible on this Wi-Fi network." : "Your device is hidden.", engine.visible ? "eye.slash" : "eye") {
                            if engine.visible { engine.stopVisibility() } else { engine.startVisibility() }
                        }
                        actionCard("Nearby devices", "\(engine.devices.count) device(s) found", "dot.radiowaves.left.and.right") { selected = 1 }
                        if let error = engine.lastError { Text(error).foregroundStyle(.red).font(.caption) }
                    case 1:
                        Text("Nearby devices").font(.system(size: 27, weight: .bold))
                        Text(engine.visible ? "Only currently visible devices are listed." : "Enable visibility to discover nearby ShareLink devices.")
                            .foregroundStyle(.secondary)
                        ForEach(engine.devices) { device in
                            Button { selectedDevice = device; showPicker = true } label: { info(device.name, "\(device.kind) · \(device.host) · Tap to send", "laptopcomputer.and.iphone") }.buttonStyle(.plain)
                        }
                        if engine.devices.isEmpty { info("No devices found", "Open ShareLink on another device and enable visibility.", "wifi.slash") }
                        Text(transferStatus).font(.caption).foregroundStyle(.secondary)
                        Button(engine.visible ? "Hide this device" : "Enable visibility") {
                            if engine.visible { engine.stopVisibility() } else { engine.startVisibility() }
                        }.buttonStyle(.borderedProminent).tint(blue)
                    case 2:
                        Text("Incoming transfers").font(.system(size: 27, weight: .bold))
                        ForEach(engine.offers) { offer in
                            VStack(alignment: .leading, spacing: 8) {
                                info(offer.fileName, "\(offer.senderName) · \(offer.size) bytes", "doc.arrow.down")
                                HStack {
                                    Button("Reject") { engine.decideOffer(offer.id, accept: false) }.buttonStyle(.bordered)
                                    Button("Accept") { engine.decideOffer(offer.id, accept: true) }.buttonStyle(.borderedProminent).tint(blue)
                                }
                            }.padding(12).background(.white, in: RoundedRectangle(cornerRadius: 14))
                        }
                        ForEach(Array(activity.enumerated()), id: \.offset) { _, entry in
                            info(entry, "Transfer activity", "checkmark.circle")
                        }
                        if engine.offers.isEmpty && activity.isEmpty {
                            info("No transfers yet", "Incoming requests and received files appear here.", "arrow.left.arrow.right")
                        }
                    default:
                        Text("Settings").font(.system(size: 27, weight: .bold))
                        info("ShareLink 1.0.0", "Open source · MIT License", "info.circle")
                        info("Visibility", "Manual. Your device is hidden until you turn visibility on.", "eye")
                    }
                }.padding(22).frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .fileImporter(isPresented: $showPicker, allowedContentTypes: [.item], allowsMultipleSelection: true) { result in
            guard let device = selectedDevice else { return }
            switch result {
            case .success(let urls):
                for url in urls {
                    Task {
                        do { await MainActor.run { sendProgressNotification(for: url.lastPathComponent) }; try await sendInBackground(url, to: device); await MainActor.run { transferStatus = "Sent · \(url.lastPathComponent)"; recordActivity("Sent · \(url.lastPathComponent)") } }
                        catch { await MainActor.run { transferStatus = "Failed · \(error.localizedDescription)" } }
                    }
                }
            case .failure(let error): transferStatus = error.localizedDescription
            }
        }
        .onChange(of: engine.completedFiles.count) { newCount in
            guard newCount > 0, let file = engine.completedFiles.last else { return }
            recordActivity("Received · \(file.lastPathComponent)")
        }
        .onAppear { requestNotificationPermission() }
        .background(Color(red: 0.96, green: 0.97, blue: 0.99))
    }

    private func recordActivity(_ entry: String) {
        activity.insert(entry, at: 0)
        if activity.count > 100 { activity = Array(activity.prefix(100)) }
        UserDefaults.standard.set(activity, forKey: "sharelink.activity")
        sendTransferNotification(entry)
    }

    private func sendInBackground(_ url: URL, to device: LanTransferEngine.NearbyDevice) async throws {
        let activity = ProcessInfo.processInfo.beginActivity(
            options: [.userInitiated, .idleSystemSleepDisabled],
            reason: "ShareLink file transfer"
        )
        defer { ProcessInfo.processInfo.endActivity(activity) }
        try await engine.sendFile(url, to: device)
    }

    private func sendProgressNotification(for fileName: String) {
        let content = UNMutableNotificationContent()
        content.title = "ShareLink · Transfer in progress"
        content.body = "Sending \(fileName)…"
        content.sound = nil
        let request = UNNotificationRequest(identifier: "sharelink-progress", content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }

    private func requestNotificationPermission() {
        UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound, .badge]) { _, _ in }
    }

    private func sendTransferNotification(_ entry: String) {
        UNUserNotificationCenter.current().removeDeliveredNotifications(withIdentifiers: ["sharelink-progress"])
        UNUserNotificationCenter.current().removePendingNotificationRequests(withIdentifiers: ["sharelink-progress"])
        let content = UNMutableNotificationContent()
        content.title = entry.hasPrefix("Received") ? "File received" : "File sent"
        content.body = entry
        content.sound = .default
        let request = UNNotificationRequest(identifier: UUID().uuidString, content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }

    private func actionCard(_ title: String, _ detail: String, _ symbol: String, action: @escaping () -> Void) -> some View {
        Button(action: action) { info(title, detail, symbol) }.buttonStyle(.plain)
    }
    private func info(_ title: String, _ detail: String, _ symbol: String) -> some View {
        HStack(spacing: 14) {
            Image(systemName: symbol).font(.system(size: 21, weight: .medium)).foregroundStyle(blue)
                .frame(width: 48, height: 48).background(blue.opacity(0.09), in: RoundedRectangle(cornerRadius: 14))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.system(size: 15, weight: .bold))
                Text(detail).font(.system(size: 12)).foregroundStyle(.secondary)
            }
            Spacer()
        }.padding(15).background(.white, in: RoundedRectangle(cornerRadius: 16))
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
