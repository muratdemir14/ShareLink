import Foundation
import Combine
import Network
import CryptoKit

/// ShareLink v1 LAN transport. UI must call decideOffer only after explicit user approval.
/// Received bytes are streamed to a temporary file and SHA-256 verified before publication.
final class LanTransferEngine: ObservableObject {
    struct NearbyDevice: Identifiable {
        let id: String; let name: String; let kind: String; let host: NWEndpoint.Host; let port: NWEndpoint.Port
    }
    struct IncomingOffer: Identifiable {
        let id: String; let senderName: String; let fileName: String; let size: Int64; let sha256: String; let mimeType: String
    }
    @Published private(set) var devices: [NearbyDevice] = []
    @Published private(set) var offers: [IncomingOffer] = []
    @Published private(set) var visible = false
    @Published private(set) var lastError: String?
    @Published private(set) var completedFiles: [URL] = []

    private let deviceId = UUID().uuidString.lowercased()
    private let queue = DispatchQueue(label: "app.sharelink.lan", qos: .userInitiated)
    private var tcpListener: NWListener?
    private var udpListener: NWListener?
    private var beaconConnection: NWConnection?
    private var states: [String: String] = [:]
    private var metadata: [String: IncomingOffer] = [:]
    private let port: NWEndpoint.Port = 45873
    private let beaconPort: NWEndpoint.Port = 45872


    func sendFile(_ file: URL, to device: NearbyDevice) async throws {
        let accessing = file.startAccessingSecurityScopedResource()
        defer { if accessing { file.stopAccessingSecurityScopedResource() } }

        // Hash in bounded chunks and upload from the file URL; do not load a large
        // video/archive into a single in-memory Data value.
        let attributes = try FileManager.default.attributesOfItem(atPath: file.path)
        let size = (attributes[.size] as? NSNumber)?.int64Value ?? 0
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try handle.read(upToCount: 128 * 1024), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        let digest = hasher.finalize().map { String(format:"%02x",$0) }.joined()
        let base = URL(string:"http://\(device.host):\(device.port.rawValue)")!

        var request = URLRequest(url: base.appendingPathComponent("v1/offers"))
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField:"Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject:[
            "senderName":ProcessInfo.processInfo.hostName,
            "fileName":file.lastPathComponent,"size":size,"sha256":digest,
            "mimeType":"application/octet-stream"
        ])
        let (offerData, offerResponse) = try await URLSession.shared.data(for:request)
        guard (offerResponse as? HTTPURLResponse)?.statusCode == 202,
              let offer = try JSONSerialization.jsonObject(with:offerData) as? [String:Any],
              let offerId = offer["offerId"] as? String else { throw URLError(.badServerResponse) }

        var accepted = false
        for _ in 0..<120 {
            try await Task.sleep(for:.seconds(1))
            let (stateData, stateResponse) = try await URLSession.shared.data(
                from: base.appendingPathComponent("v1/offers/\(offerId)"))
            guard (stateResponse as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
            let state = (try JSONSerialization.jsonObject(with:stateData) as? [String:Any])?["state"] as? String
            if state == "accepted" { accepted = true; break }
            if state == "rejected" || state == "expired" { throw URLError(.userCancelledAuthentication) }
        }
        guard accepted else { throw URLError(.timedOut) }

        var upload = URLRequest(url: base.appendingPathComponent("v1/offers/\(offerId)/content"))
        upload.httpMethod = "PUT"
        upload.setValue("application/octet-stream", forHTTPHeaderField:"Content-Type")
        let (_, response) = try await URLSession.shared.upload(for:upload, fromFile:file)
        guard (response as? HTTPURLResponse)?.statusCode == 201 else { throw URLError(.cannotWriteToFile) }
        DispatchQueue.main.async { self.lastError = nil }
    }

    func startVisibility() {
        guard !visible else { return }
        visible = true
        startTCP()
        startUDP()
        sendBeacon()
    }

    func stopVisibility() {
        visible = false
        tcpListener?.cancel(); tcpListener = nil
        udpListener?.cancel(); udpListener = nil
        beaconConnection?.cancel(); beaconConnection = nil
        devices.removeAll()
        offers.removeAll()
        states.removeAll()
        metadata.removeAll()
    }

    func decideOffer(_ id: String, accept: Bool) {
        guard states[id] == "pending" else { return }
        states[id] = accept ? "accepted" : "rejected"
    }

    private func startTCP() {
        do {
            let listener = try NWListener(using: .tcp, on: port)
            listener.newConnectionHandler = { [weak self] connection in
                connection.start(queue: self?.queue ?? .main)
                self?.receiveRequest(connection, accumulated: Data())
            }
            listener.stateUpdateHandler = { [weak self] state in
                if case .failed(let error) = state { DispatchQueue.main.async { self?.lastError = error.localizedDescription } }
            }
            tcpListener = listener
            listener.start(queue: queue)
        } catch { lastError = error.localizedDescription }
    }

    private func startUDP() {
        do {
            let listener = try NWListener(using: .udp, on: beaconPort)
            listener.newConnectionHandler = { [weak self] connection in
                connection.start(queue: self?.queue ?? .main)
                connection.receiveMessage { data, _, _, error in
                    guard let data, let self, let object = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                          object["protocol"] as? String == "sharelink/1",
                          let id = object["id"] as? String, id != self.deviceId,
                          let name = object["name"] as? String,
                          let kind = object["kind"] as? String,
                          let portNumber = object["port"] as? UInt16 else { return }
                    let discoveredHost: NWEndpoint.Host
                    if case let .hostPort(host, _) = connection.endpoint {
                        discoveredHost = host
                    } else {
                        discoveredHost = .ipv4(.any)
                    }
                    let device = NearbyDevice(id:id,name:name,kind:kind,host:discoveredHost,port:NWEndpoint.Port(rawValue:portNumber) ?? self.port)
                    DispatchQueue.main.async {
                        self.devices.removeAll { $0.id == id }
                        self.devices.append(device)
                    }
                    connection.cancel()
                }
            }
            udpListener = listener
            listener.start(queue: queue)
        } catch { lastError = error.localizedDescription }
    }

    private func sendBeacon() {
        guard visible, let host = NWEndpoint.Host("255.255.255.255") as NWEndpoint.Host? else { return }
        let connection = NWConnection(host: host, port: beaconPort, using: .udp)
        beaconConnection = connection
        connection.stateUpdateHandler = { [weak self] state in
            guard case .ready = state, let self else { return }
            let payload: [String: Any] = ["protocol":"sharelink/1","id":self.deviceId,
                "name":ProcessInfo.processInfo.hostName,"kind":Self.platformKind,
                "port":45873,"expiresIn":6]
            guard let data = try? JSONSerialization.data(withJSONObject: payload) else { return }
            connection.send(content:data,completion:.contentProcessed { _ in
                connection.cancel()
                self.queue.asyncAfter(deadline:.now()+2) { self.sendBeacon() }
            })
        }
        connection.start(queue:queue)
    }

    private static var platformKind: String {
        #if os(iOS)
        return "ios"
        #else
        return "macos"
        #endif
    }

    private func receiveRequest(_ connection: NWConnection, accumulated: Data) {
        connection.receive(minimumIncompleteLength:1,maximumLength:64*1024) { [weak self] data, _, complete, error in
            guard let self else { connection.cancel(); return }
            var buffer = accumulated
            if let data { buffer.append(data) }
            if let range = buffer.range(of: Data("\r\n\r\n".utf8)) {
                let headerData = buffer[..<range.lowerBound]
                let bodyStart = range.upperBound
                guard let header = String(data:headerData,encoding:.utf8),
                      let first = header.components(separatedBy:"\r\n").first else { connection.cancel(); return }
                let parts = first.split(separator:" ")
                let method = parts.first.map(String.init) ?? ""
                let path = parts.dropFirst().first.map(String.init) ?? ""
                let lengthLine = header.components(separatedBy:"\r\n").first { $0.lowercased().hasPrefix("content-length:") }
                let length = Int(lengthLine?.split(separator:":").last?.trimmingCharacters(in:.whitespaces) ?? "") ?? 0
                if buffer.count - bodyStart < length && method != "PUT" {
                    self.receiveRequest(connection, accumulated:buffer); return
                }
                let body = Data(buffer[bodyStart..<min(buffer.count,bodyStart+length)])
                self.route(connection,method:method,path:path,body:body,content:Data(buffer.dropFirst(bodyStart+length)))
            } else if !complete && error == nil {
                self.receiveRequest(connection,accumulated:buffer)
            } else { connection.cancel() }
        }
    }

    private func route(_ connection: NWConnection, method: String, path: String, body: Data, content: Data) {
        if method == "GET" && path == "/v1/info" {
            reply(connection,200,["protocol":"sharelink/1","id":deviceId,"name":ProcessInfo.processInfo.hostName,"kind":Self.platformKind,"version":"1.0.0"])
        } else if method == "POST" && path == "/v1/offers" {
            guard let j = try? JSONSerialization.jsonObject(with:body) as? [String:Any],
                  let name = j["fileName"] as? String, let size = j["size"] as? Int64,
                  let hash = j["sha256"] as? String, hash.range(of:"^[a-fA-F0-9]{64}$",options:.regularExpression) != nil else { reply(connection,400,[:]); return }
            let safe = URL(fileURLWithPath:name).lastPathComponent
            guard !safe.isEmpty, safe != "." else { reply(connection,400,[:]); return }
            let id = UUID().uuidString.replacingOccurrences(of:"-",with:"").lowercased()
            let offer = IncomingOffer(id:id,senderName:j["senderName"] as? String ?? "Nearby device",fileName:safe,size:size,sha256:hash.lowercased(),mimeType:j["mimeType"] as? String ?? "application/octet-stream")
            metadata[id] = offer; states[id] = "pending"
            DispatchQueue.main.async { self.offers.append(offer) }
            reply(connection,202,["offerId":id,"state":"pending"])
        } else if method == "GET" && path.hasPrefix("/v1/offers/") {
            let id = path.components(separatedBy:"/").last ?? ""
            reply(connection,200,["state":states[id] ?? "expired"])
        } else if method == "POST" && path.hasSuffix("/decision") {
            let id = path.components(separatedBy:"/").dropLast().last ?? ""
            guard let j = try? JSONSerialization.jsonObject(with:body) as? [String:String],
                  let decision = j["decision"], ["accept","reject"].contains(decision), states[id] == "pending" else { reply(connection,409,[:]); return }
            states[id] = decision == "accept" ? "accepted" : "rejected"
            reply(connection,200,["state":states[id]!])
        } else if method == "PUT" && path.hasSuffix("/content") {
            let id = path.components(separatedBy:"/").dropLast().last ?? ""
            guard states[id] == "accepted", let offer = metadata[id] else { reply(connection,403,[:]); return }
            receiveContent(connection,id:id,offer:offer,initial:content)
        } else { reply(connection,404,[:]) }
    }

    private func receiveContent(_ connection: NWConnection, id: String, offer: IncomingOffer, initial: Data) {
        let directory = FileManager.default.urls(for:.documentDirectory,in:.userDomainMask)[0].appendingPathComponent("ShareLink Incoming",isDirectory:true)
        do {
            try FileManager.default.createDirectory(at:directory,withIntermediateDirectories:true)
            let destination = directory.appendingPathComponent(UUID().uuidString + "-" + offer.fileName)
            let temporary = destination.appendingPathExtension("part")
            FileManager.default.createFile(atPath:temporary.path,contents:nil)
            let handle = try FileHandle(forWritingTo:temporary)
            try handle.write(contentsOf:initial)
            // Further bytes are received in bounded chunks; the HTTP content length is enforced by sender.
            func readNext(_ total: Int64) {
                if total == offer.size {
                    do {
                        try handle.close()
                        let data = try Data(contentsOf:temporary,options:.mappedIfSafe)
                        let digest = SHA256.hash(data:data).map { String(format:"%02x",$0) }.joined()
                        guard digest == offer.sha256 else { throw CocoaError(.fileReadCorruptFile) }
                        try FileManager.default.moveItem(at:temporary,to:destination)
                        self.reply(connection,201,["state":"completed"])
                        self.metadata.removeValue(forKey:id); self.states.removeValue(forKey:id)
                        DispatchQueue.main.async { self.completedFiles.append(destination) }
                    } catch { try? FileManager.default.removeItem(at:temporary); self.lastError = error.localizedDescription; connection.cancel() }
                    return
                }
                connection.receive(minimumIncompleteLength:1,maximumLength:64*1024) { data,_,done,error in
                    guard let data, !data.isEmpty, error == nil else { try? handle.close(); try? FileManager.default.removeItem(at:temporary); connection.cancel(); return }
                    do { try handle.write(contentsOf:data); readNext(total+Int64(data.count)) }
                    catch { try? handle.close(); connection.cancel() }
                }
            }
            readNext(Int64(initial.count))
        } catch { lastError = error.localizedDescription; connection.cancel() }
    }

    private func reply(_ connection: NWConnection, _ status: Int, _ object: [String:Any]) {
        let body = (try? JSONSerialization.data(withJSONObject:object)) ?? Data("{}".utf8)
        let reason = status == 200 ? "OK" : status == 201 ? "Created" : status == 202 ? "Accepted" : status == 403 ? "Forbidden" : status == 404 ? "Not Found" : "Error"
        var response = Data("HTTP/1.1 \(status) \(reason)\r\nContent-Type: application/json\r\nContent-Length: \(body.count)\r\nConnection: close\r\n\r\n".utf8)
        response.append(body)
        connection.send(content:response,completion:.contentProcessed { _ in connection.cancel() })
    }
}
