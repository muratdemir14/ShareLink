package app.sharelink.android

import android.content.ContentResolver
import android.net.Uri
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.File
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.MessageDigest
import java.util.UUID

/**
 * Stream-based LAN transport shared by Android peers.
 *
 * Wire format: one UTF-8 JSON header line, one JSON decision line, then exactly
 * the declared number of raw bytes. File bytes are never buffered in memory.
 * Callers must show the approval UI from onIncomingOffer before returning true.
 */
class LanTransferEngine(
    private val port: Int = 45873,
    private val onIncomingOffer: suspend (IncomingOffer) -> Boolean,
    private val onReceived: (File, IncomingOffer) -> Unit
) : AutoCloseable {
    data class IncomingOffer(
        val transferId: String,
        val senderName: String,
        val fileName: String,
        val size: Long,
        val sha256: String
    )

    @Volatile private var running = false
    private var server: ServerSocket? = null

    fun start() {
        if (running) return
        running = true
        server = ServerSocket(port, 16, InetAddress.getByName("0.0.0.0"))
        Thread {
            while (running) {
                try {
                    val socket = server?.accept() ?: break
                    Thread { handle(socket) }.start()
                } catch (_: Exception) {
                    if (running) continue
                }
            }
        }.start()
    }

    private fun handle(socket: Socket) {
        socket.use { client ->
            client.soTimeout = 120_000
            val input = BufferedInputStream(client.getInputStream())
            val output = BufferedOutputStream(client.getOutputStream())
            val reader = InputStreamReader(input, Charsets.UTF_8)
            val headerLine = readLine(reader) ?: return
            val json = JSONObject(headerLine)
            require(json.optString("protocol") == "sharelink/1")
            val name = safeName(json.getString("fileName"))
            val size = json.getLong("size")
            val digest = json.getString("sha256").lowercase()
            require(size >= 0 && digest.matches(Regex("[a-f0-9]{64}")))
            val offer = IncomingOffer(
                json.optString("transferId", UUID.randomUUID().toString()),
                json.optString("senderName", "ShareLink device"), name, size, digest
            )
            val approved = kotlinx.coroutines.runBlocking { onIncomingOffer(offer) }
            val decision = if (approved) "accept" else "reject"
            output.write((JSONObject().put("decision", decision).toString() + "\n").toByteArray())
            output.flush()
            if (!approved) return

            val temp = File.createTempFile("sharelink-", ".part")
            try {
                val sha = MessageDigest.getInstance("SHA-256")
                temp.outputStream().buffered().use { fileOut ->
                    val buffer = ByteArray(64 * 1024)
                    var remaining = size
                    while (remaining > 0) {
                        val count = input.read(buffer, 0, minOf(buffer.size.toLong(), remaining).toInt())
                        if (count < 0) throw java.io.EOFException("Transfer ended early")
                        fileOut.write(buffer, 0, count)
                        sha.update(buffer, 0, count)
                        remaining -= count
                    }
                }
                val actual = sha.digest().joinToString("") { "%02x".format(it) }
                if (actual != digest) throw SecurityException("SHA-256 mismatch")
                val target = File(temp.parentFile, uniqueName(name))
                if (!temp.renameTo(target)) throw java.io.IOException("Could not finalize received file")
                output.write("{\"state\":\"completed\"}\n".toByteArray())
                output.flush()
                onReceived(target, offer)
            } catch (error: Exception) {
                temp.delete()
                try { output.write((JSONObject().put("state", "failed").put("message", error.message ?: "Transfer failed").toString() + "\n").toByteArray()); output.flush() } catch (_: Exception) {}
            }
        }
    }

    suspend fun send(
        host: String,
        targetPort: Int = port,
        senderName: String,
        fileName: String,
        size: Long,
        open: () -> java.io.InputStream,
        progress: (Long, Long) -> Unit = { _, _ -> }
    ): Boolean = withContext(Dispatchers.IO) {
        require(size >= 0)
        val digest = MessageDigest.getInstance("SHA-256")
        open().use { source ->
            val buffer = ByteArray(64 * 1024)
            while (true) {
                val count = source.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
            }
        }
        val hash = digest.digest().joinToString("") { "%02x".format(it) }
        Socket(host, targetPort).use { socket ->
            socket.soTimeout = 120_000
            val output = BufferedOutputStream(socket.getOutputStream())
            val reader = InputStreamReader(BufferedInputStream(socket.getInputStream()), Charsets.UTF_8)
            val header = JSONObject()
                .put("protocol", "sharelink/1")
                .put("transferId", UUID.randomUUID().toString())
                .put("senderName", senderName)
                .put("fileName", safeName(fileName))
                .put("size", size)
                .put("sha256", hash)
            output.write((header.toString() + "\n").toByteArray())
            output.flush()
            val decision = JSONObject(readLine(reader) ?: return@withContext false)
            if (decision.optString("decision") != "accept") return@withContext false
            var sent = 0L
            open().use { source ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    val count = source.read(buffer)
                    if (count < 0) break
                    output.write(buffer, 0, count)
                    sent += count
                    progress(sent, size)
                }
                output.flush()
            }
            val result = JSONObject(readLine(reader) ?: return@withContext false)
            result.optString("state") == "completed" && sent == size
        }
    }

    private fun readLine(reader: InputStreamReader): String? {
        val result = StringBuilder()
        while (result.length < 16_384) {
            val c = reader.read()
            if (c < 0) return if (result.isEmpty()) null else result.toString()
            if (c == '\n'.code) return result.toString().trimEnd('\r')
            result.append(c.toChar())
        }
        throw IllegalArgumentException("Protocol line too long")
    }

    private fun safeName(name: String): String {
        val cleaned = name.substringAfterLast('/').substringAfterLast('\\')
            .filter { it.isLetterOrDigit() || it in " ._()-" }.trim().take(180)
        require(cleaned.isNotBlank() && cleaned != "." && cleaned != "..")
        return cleaned
    }

    private fun uniqueName(name: String): String {
        val file = File(name)
        var candidate = File(File(System.getProperty("java.io.tmpdir") ?: "."), name)
        if (!candidate.exists()) return candidate.name
        return "${file.nameWithoutExtension}-${UUID.randomUUID().toString().take(8)}${file.extension}"
    }

    override fun close() {
        running = false
        try { server?.close() } catch (_: Exception) {}
        server = null
    }
}
