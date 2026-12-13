package app.sharelink.android.transfer

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Build
import android.provider.Settings
import org.json.JSONObject
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * LAN-only ShareLink v1 transport. The caller must show approval UI from onIncomingOffer
 * and call decideOffer only after a deliberate user action.
 *
 * This engine never writes into arbitrary paths: accepted files land in app-private
 * incoming storage, where the app can expose them through Android's document picker.
 */
class LanTransferEngine(
    private val context: Context,
    private val onDevice: (NearbyDevice) -> Unit,
    private val onIncomingOffer: (IncomingOffer) -> Unit,
    private val onTransferComplete: (File, String) -> Unit,
    private val onError: (String) -> Unit
) {
    data class NearbyDevice(val id: String, val name: String, val kind: String, val address: InetAddress, val port: Int)
    data class IncomingOffer(val id: String, val senderName: String, val fileName: String, val size: Long, val sha256: String, val mimeType: String)
    private data class Pending(val offer: IncomingOffer, @Volatile var decision: String = "pending")
    private val random = SecureRandom()
    private val deviceId = UUID.randomUUID().toString()
    private val executor = Executors.newCachedThreadPool()
    private val pending = ConcurrentHashMap<String, Pending>()
    @Volatile private var running = false
    private var udp: DatagramSocket? = null
    private var server: ServerSocket? = null
    private var wifiLock: WifiManager.MulticastLock? = null
    private val tcpPort = 45873
    private val udpPort = 45872

    fun startVisibility() {
        if (running) return
        running = true
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        wifiLock = wifi.createMulticastLock("sharelink-discovery").apply { setReferenceCounted(false); acquire() }
        executor.execute { serve() }
        executor.execute { advertise() }
        executor.execute { discover() }
    }

    fun stopVisibility() {
        running = false
        try { udp?.close() } catch (_: Exception) {}
        try { server?.close() } catch (_: Exception) {}
        try { wifiLock?.release() } catch (_: Exception) {}
        wifiLock = null
        pending.clear()
    }

    fun decideOffer(id: String, accept: Boolean) {
        pending[id]?.let { it.decision = if (accept) "accepted" else "rejected" }
    }

    /** Sends a user-selected file to a discovered peer. The peer must approve before bytes are sent. */
    fun sendFile(device: NearbyDevice, file: File, onState: (String) -> Unit) {
        require(file.isFile && file.canRead())
        executor.execute {
            try {
                val digest = MessageDigest.getInstance("SHA-256")
                file.inputStream().buffered().use { input ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) { val n = input.read(buffer); if (n < 0) break; digest.update(buffer, 0, n) }
                }
                val hash = digest.digest().joinToString("") { "%02x".format(it) }
                fun request(method: String, path: String, body: ByteArray? = null, contentType: String = "application/json"): Pair<Int, ByteArray> {
                    val connection = (java.net.URL("http://${device.address.hostAddress}:${device.port}$path").openConnection() as java.net.HttpURLConnection)
                    connection.requestMethod = method
                    connection.connectTimeout = 8000
                    connection.readTimeout = 120000
                    connection.setRequestProperty("Connection", "close")
                    if (body != null) {
                        connection.doOutput = true
                        connection.setRequestProperty("Content-Type", contentType)
                        connection.setFixedLengthStreamingMode(body.size)
                        connection.outputStream.use { it.write(body) }
                    }
                    val code = connection.responseCode
                    val bytes = (if (code in 200..299) connection.inputStream else connection.errorStream)?.use { it.readBytes() } ?: ByteArray(0)
                    connection.disconnect()
                    return code to bytes
                }
                val offerBody = JSONObject().put("senderId",deviceId).put("senderName",Build.MODEL ?: "Android")
                    .put("fileName",file.name).put("size",file.length()).put("sha256",hash)
                    .put("mimeType","application/octet-stream").toString().toByteArray(Charsets.UTF_8)
                val (offerCode, offerBytes) = request("POST","/v1/offers",offerBody)
                check(offerCode == 202) { "Receiver rejected the offer request ($offerCode)" }
                val offerId = JSONObject(String(offerBytes,Charsets.UTF_8)).getString("offerId")
                onState("Waiting for receiver approval")
                var state = "pending"
                val deadline = System.currentTimeMillis() + 120_000
                while (state == "pending" && System.currentTimeMillis() < deadline) {
                    Thread.sleep(1000)
                    val (code, bytes) = request("GET","/v1/offers/$offerId")
                    check(code == 200) { "Could not query offer state ($code)" }
                    state = JSONObject(String(bytes,Charsets.UTF_8)).optString("state","expired")
                }
                check(state == "accepted") { "Transfer was $state" }
                onState("Sending")
                val connection = (java.net.URL("http://${device.address.hostAddress}:${device.port}/v1/offers/$offerId/content").openConnection() as java.net.HttpURLConnection)
                connection.requestMethod = "PUT"
                connection.connectTimeout = 8000
                connection.readTimeout = 120000
                connection.setRequestProperty("Content-Type","application/octet-stream")
                connection.setFixedLengthStreamingMode(file.length())
                connection.doOutput = true
                file.inputStream().buffered().use { input -> connection.outputStream.use { output ->
                    val buffer = ByteArray(128 * 1024)
                    var sent = 0L
                    val startedAt = System.nanoTime()
                    while (true) {
                        val n = input.read(buffer)
                        if (n < 0) break
                        output.write(buffer,0,n)
                        sent += n
                        val elapsedSeconds = ((System.nanoTime() - startedAt) / 1_000_000_000.0).coerceAtLeast(0.001)
                        val percent = if (file.length() == 0L) 100 else (sent * 100 / file.length()).toInt()
                        val mibPerSecond = sent / 1024.0 / 1024.0 / elapsedSeconds
                        onState("Sending · $percent% · %.2f MiB/s".format(java.util.Locale.US, mibPerSecond))
                    }
                } }
                val result = connection.responseCode
                connection.disconnect()
                check(result == 201) { "Receiver could not finalize the file ($result)" }
                onState("Completed")
            } catch (e: Exception) {
                onState("Failed: ${e.message}")
                onError("Send failed: ${e.message}")
            }
        }
    }

    /** Sends using the newline-framed ShareLink/1 TCP protocol shared with Windows. */
    fun sendFileTcp(device: NearbyDevice, file: File, onState: (String) -> Unit) {
        require(file.isFile && file.canRead())
        executor.execute {
            try {
                val digest = MessageDigest.getInstance("SHA-256")
                file.inputStream().buffered().use { input ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) { val count = input.read(buffer); if (count < 0) break; digest.update(buffer, 0, count) }
                }
                val hash = digest.digest().joinToString("") { "%02x".format(it) }
                Socket(device.address, device.port).use { socket ->
                    socket.soTimeout = 120_000
                    val input = BufferedReader(InputStreamReader(socket.getInputStream(), Charsets.UTF_8))
                    val output = socket.getOutputStream()
                    val offer = JSONObject().put("Protocol","sharelink/1")
                        .put("TransferId",UUID.randomUUID().toString().replace("-",""))
                        .put("SenderName",Build.MODEL ?: "Android")
                        .put("FileName",file.name).put("Size",file.length()).put("Sha256",hash)
                    output.write((offer.toString() + "\n").toByteArray(Charsets.UTF_8))
                    output.flush()
                    onState("Waiting for approval")
                    val decision = JSONObject(input.readLine() ?: error("Receiver disconnected"))
                    check(decision.optString("decision") == "accept") { "Transfer rejected" }
                    onState("Sending")
                    file.inputStream().buffered().use { source ->
                        val buffer = ByteArray(64 * 1024)
                        while (true) { val count = source.read(buffer); if (count < 0) break; output.write(buffer,0,count) }
                    }
                    output.flush()
                    val result = JSONObject(input.readLine() ?: error("Receiver did not confirm completion"))
                    check(result.optString("state") == "completed") { result.optString("message","Transfer failed") }
                }
                onState("Completed")
            } catch (e: Exception) {
                onState("Failed: ${e.message}")
                onError("Send failed: ${e.message}")
            }
        }
    }

    fun close() {
        stopVisibility()
        executor.shutdownNow()
    }

    private fun advertise() {
        try {
            val socket = DatagramSocket().apply { broadcast = true }
            udp = socket
            while (running) {
                val beacon = JSONObject().put("protocol", "sharelink/1")
                    .put("id", deviceId).put("name", Build.MODEL ?: "Android")
                    .put("kind", "android").put("port", tcpPort).put("expiresIn", 6)
                    .toString().toByteArray(Charsets.UTF_8)
                val packet = DatagramPacket(beacon, beacon.size, InetAddress.getByName("255.255.255.255"), udpPort)
                socket.send(packet)
                Thread.sleep(2000)
            }
            socket.close()
        } catch (e: Exception) { if (running) onError("Discovery broadcast: ${e.message}") }
    }

    private fun discover() {
        try {
            val socket = DatagramSocket(udpPort, InetAddress.getByName("0.0.0.0")).apply { broadcast = true; soTimeout = 1500 }
            udp = socket
            val bytes = ByteArray(4096)
            while (running) {
                try {
                    val packet = DatagramPacket(bytes, bytes.size)
                    socket.receive(packet)
                    val j = JSONObject(String(packet.data, 0, packet.length, Charsets.UTF_8))
                    if (j.optString("protocol") != "sharelink/1" || j.optString("id") == deviceId) continue
                    val port = j.optInt("port", tcpPort)
                    if (port !in 1..65535) continue
                    onDevice(NearbyDevice(j.getString("id"), j.optString("name", "ShareLink device"),
                        j.optString("kind", "unknown"), packet.address, port))
                } catch (_: java.net.SocketTimeoutException) { }
                catch (e: Exception) { if (running) onError("Discovery packet: ${e.message}") }
            }
            socket.close()
        } catch (e: Exception) { if (running) onError("Discovery listener: ${e.message}") }
    }

    private fun serve() {
        try {
            val listener = ServerSocket(tcpPort, 32, InetAddress.getByName("0.0.0.0"))
            server = listener
            while (running) {
                val client = listener.accept()
                executor.execute { handle(client) }
            }
        } catch (e: Exception) { if (running) onError("Transfer listener: ${e.message}") }
    }

    private fun handle(socket: Socket) {
        socket.use { s ->
            s.soTimeout = 120_000
            // Read only HTTP header bytes. BufferedReader may read ahead into the binary
            // PUT body, stealing bytes from the file stream on some JVMs.
            val input = s.getInputStream()
            val request = readHttpLine(input)?.split(" ") ?: return
            if (request.size < 2) return
            val method = request[0]
            val path = request[1]
            val headers = mutableMapOf<String, String>()
            while (true) {
                val line = readHttpLine(input) ?: return
                if (line.isEmpty()) break
                val colon = line.indexOf(':')
                if (colon > 0) headers[line.substring(0, colon).trim().lowercase()] = line.substring(colon + 1).trim()
            }
            when {
                method == "GET" && path == "/v1/info" -> respond(s, 200, JSONObject().put("protocol","sharelink/1").put("id",deviceId).put("name",Build.MODEL ?: "Android").put("kind","android").put("version","1.0.0").toString())
                method == "POST" && path == "/v1/offers" -> {
                    val body = readBody(s, headers["content-length"]?.toLongOrNull() ?: return, 64 * 1024)
                    val j = JSONObject(body)
                    val name = safeName(j.getString("fileName"))
                    val size = j.getLong("size")
                    val hash = j.getString("sha256").lowercase()
                    require(size >= 0 && hash.matches(Regex("[a-f0-9]{64}")))
                    val id = ByteArray(24).also(random::nextBytes).joinToString("") { "%02x".format(it) }
                    val offer = IncomingOffer(id, j.optString("senderName","Nearby device"), name, size, hash, j.optString("mimeType","application/octet-stream"))
                    pending[id] = Pending(offer)
                    onIncomingOffer(offer)
                    respond(s, 202, JSONObject().put("offerId",id).put("state","pending").toString())
                    executor.execute { expire(id) }
                }
                method == "GET" && path.startsWith("/v1/offers/") -> {
                    val id = path.substringAfterLast("/")
                    val state = pending[id]?.decision ?: "expired"
                    respond(s, 200, JSONObject().put("state",state).toString())
                }
                method == "POST" && path.endsWith("/decision") -> {
                    val id = path.removeSuffix("/decision").substringAfterLast("/")
                    val j = JSONObject(readBody(s, headers["content-length"]?.toLongOrNull() ?: return, 1024))
                    val decision = j.getString("decision")
                    if (decision !in listOf("accept","reject")) { respond(s,400,"{}"); return }
                    val item = pending[id] ?: run { respond(s,404,"{}"); return }
                    if (item.decision != "pending") { respond(s,409,"{}"); return }
                    item.decision = if (decision == "accept") "accepted" else "rejected"
                    respond(s,200,JSONObject().put("state",item.decision).toString())
                }
                method == "PUT" && path.startsWith("/v1/offers/") && path.endsWith("/content") -> {
                    val id = path.removeSuffix("/content").substringAfterLast("/")
                    val item = pending[id] ?: run { respond(s,404,"{}"); return }
                    if (item.decision != "accepted") { respond(s,403,"{}"); return }
                    val length = headers["content-length"]?.toLongOrNull() ?: run { respond(s,411,"{}"); return }
                    if (length != item.offer.size) { respond(s,400,"{}"); return }
                    val dir = File(context.filesDir, "incoming").apply { mkdirs() }
                    val temp = File.createTempFile("sharelink-", ".part", dir)
                    try {
                        val digest = MessageDigest.getInstance("SHA-256")
                        var remaining = length
                        temp.outputStream().buffered().use { out ->
                            val input = s.getInputStream()
                            val buffer = ByteArray(64 * 1024)
                            while (remaining > 0) {
                                val n = input.read(buffer, 0, minOf(buffer.size.toLong(), remaining).toInt())
                                if (n < 0) throw IllegalStateException("Connection ended early")
                                out.write(buffer,0,n); digest.update(buffer,0,n); remaining -= n
                            }
                        }
                        val actual = digest.digest().joinToString("") { "%02x".format(it) }
                        if (actual != item.offer.sha256) throw IllegalStateException("SHA-256 mismatch")
                        val dest = File(dir, UUID.randomUUID().toString() + "-" + item.offer.fileName)
                        if (!temp.renameTo(dest)) throw IllegalStateException("Could not finalize received file")
                        respond(s,201,JSONObject().put("state","completed").toString())
                        pending.remove(id)
                        onTransferComplete(dest,item.offer.fileName)
                    } catch (e: Exception) { temp.delete(); onError("Receive failed: ${e.message}"); respond(s,400,"{}") }
                }
                else -> respond(s,404,"{}")
            }
        }
    }

    private fun expire(id: String) {
        try { TimeUnit.SECONDS.sleep(120) } catch (_: InterruptedException) { return }
        pending[id]?.let { if (it.decision == "pending") pending.remove(id) }
    }

    private fun safeName(input: String): String {
        val name = input.substringAfterLast('/').substringAfterLast('\\').replace(Regex("[\\p{Cntrl}]"), "_").take(180)
        require(name.isNotBlank() && name != "." && name != "..")
        return name
    }

    private fun readHttpLine(input: java.io.InputStream): String? {
        val line = StringBuilder()
        while (line.length <= 16 * 1024) {
            val value = input.read()
            if (value < 0) return if (line.isEmpty()) null else line.toString()
            if (value == 10) return line.toString().trimEnd('\\r')
            line.append(value.toChar())
        }
        throw IllegalStateException("HTTP header line is too long")
    }

    private fun readBody(socket: Socket, length: Long, max: Long): String {
        require(length in 0..max)
        val bytes = ByteArray(length.toInt())
        var offset = 0
        while (offset < bytes.size) {
            val n = socket.getInputStream().read(bytes,offset,bytes.size-offset)
            if (n < 0) throw IllegalStateException("Truncated request")
            offset += n
        }
        return String(bytes,Charsets.UTF_8)
    }

    private fun respond(socket: Socket, code: Int, body: String) {
        val reason = when(code) { 200 -> "OK"; 201 -> "Created"; 202 -> "Accepted"; 400 -> "Bad Request"; 403 -> "Forbidden"; 404 -> "Not Found"; 409 -> "Conflict"; 411 -> "Length Required"; else -> "Error" }
        val bytes = body.toByteArray(Charsets.UTF_8)
        socket.getOutputStream().apply {
            write("HTTP/1.1 $code $reason\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: ${bytes.size}\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
            write(bytes); flush()
        }
    }
}
