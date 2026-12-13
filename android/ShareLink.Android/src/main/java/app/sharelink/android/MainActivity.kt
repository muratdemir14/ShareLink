package app.sharelink.android

import android.app.AlertDialog
import android.app.NotificationChannel
import android.app.NotificationManager
import android.os.Build
import androidx.core.app.NotificationCompat
import android.net.Uri
import android.os.Bundle
import android.provider.OpenableColumns
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.runtime.*
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.sharelink.android.transfer.LanTransferEngine
import java.io.File
import java.util.concurrent.Executors

private val Blue = Color(0xFF1A73E8)
private val Surface = Color(0xFFF4F7FC)

class MainActivity : ComponentActivity() {
    private lateinit var engine: LanTransferEngine
    private val devices = mutableStateListOf<LanTransferEngine.NearbyDevice>()
    private val history = mutableStateListOf<String>()
    private var status by mutableStateOf("Ready")
    private var shareVisibilityEnabled by mutableStateOf(false)
    private var selectedDevice by mutableStateOf<LanTransferEngine.NearbyDevice?>(null)
    private var pendingOffer by mutableStateOf<LanTransferEngine.IncomingOffer?>(null)

    private val notificationPermission = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    private val picker = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        val target = selectedDevice
        if (target == null || uris.isNullOrEmpty()) return@registerForActivityResult
        startTransferService("Preparing ${uris.size} file(s)")
        Executors.newSingleThreadExecutor().execute {
            try {
                uris.forEach { uri ->
                    try {
                        val file = copyToCache(uri)
                        engine.sendFile(target, file) { message ->
                            runOnUiThread {
                                status = message
                                updateTransferService(message)
                                if (message == "Completed") { recordActivity("Sent · ${file.name}"); notifyTransfer("File sent", file.name) }
                                if (message.startsWith("Failed")) recordActivity(message)
                            }
                        }
                    } catch (e: Exception) { runOnUiThread { status = "Failed: ${e.message}"; updateTransferService(status) } }
                }
            } finally {
                runOnUiThread { stopTransferService() }
            }
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            notificationPermission.launch(android.Manifest.permission.POST_NOTIFICATIONS)
        }
        val savedActivity = getSharedPreferences("sharelink_activity", MODE_PRIVATE)
            .getString("items", "") ?: ""
        history.addAll(savedActivity.split("\n").filter { it.isNotBlank() })
        engine = LanTransferEngine(
            applicationContext,
            onDevice = { device -> runOnUiThread {
                devices.removeAll { it.id == device.id }; devices.add(device)
            } },
            onIncomingOffer = { offer -> runOnUiThread {
                pendingOffer = offer
                AlertDialog.Builder(this)
                    .setTitle("Incoming file")
                    .setMessage("${offer.senderName} wants to send ${offer.fileName} (${offer.size} bytes). Accept?")
                    .setPositiveButton("Accept") { _, _ -> engine.decideOffer(offer.id, true) }
                    .setNegativeButton("Reject") { _, _ -> engine.decideOffer(offer.id, false) }
                    .setOnCancelListener { engine.decideOffer(offer.id, false) }
                    .show()
            } },
            onTransferComplete = { file, name -> runOnUiThread {
                recordActivity("Received · $name")
                status = "Received $name"
                notifyTransfer("File received", name)
            } },
            onError = { message -> runOnUiThread { status = message } }
        )
        setContent { ShareLinkScreen() }
    }

    @Composable
    private fun ShareLinkScreen() {
            var tab by remember { mutableStateOf("Home") }
                Column(Modifier.fillMaxSize().background(Surface).padding(18.dp)) {
                    BasicText("ShareLink", style = TextStyle(fontSize = 25.sp, color = Blue, fontWeight = FontWeight.Bold))
                    BasicText("1.0.0 · Wi-Fi file sharing", style = TextStyle(color = Color.Gray))
                    Spacer(Modifier.height(16.dp))
                    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        listOf("Home","Devices","Activity").forEach { label ->
                            Box(Modifier.background(if (tab == label) Blue else Color.White, RoundedCornerShape(10.dp)).clickable { tab = label }.padding(horizontal = 13.dp, vertical = 10.dp)) { BasicText(label, style = TextStyle(color = if (tab == label) Color.White else Blue)) }
                        }
                    }
                    Spacer(Modifier.height(16.dp))
                    when (tab) {
                        "Home" -> {
                            Text("Send files directly over your local network.")
                            Spacer(Modifier.height(12.dp))
                            Box(Modifier.background(Blue, RoundedCornerShape(12.dp)).clickable { shareVisibilityEnabled = !shareVisibilityEnabled; if (shareVisibilityEnabled) engine.startVisibility() else engine.stopVisibility() }.padding(14.dp)) { BasicText(if (shareVisibilityEnabled) "Stop visibility" else "Become visible", style = TextStyle(color = Color.White)) }
                            Text(if (shareVisibilityEnabled) "Visible to nearby devices" else "Hidden")
                            Text(status)
                            Box(Modifier.background(Color.White, RoundedCornerShape(12.dp)).clickable { tab = "Devices" }.padding(14.dp)) { BasicText("Choose a device", style = TextStyle(color = Blue)) }
                        }
                        "Devices" -> {
                            Text("Nearby devices")
                            Text(if (shareVisibilityEnabled) "Visibility is on" else "Turn on visibility to discover devices")
                            LazyColumn {
                                items(devices) { device ->
                                    Column(Modifier.fillMaxWidth().padding(vertical = 5.dp).background(Color.White, RoundedCornerShape(14.dp)).clickable {
                                        selectedDevice = device
                                        picker.launch(arrayOf("*/*"))
                                    }.padding(14.dp)) {
                                            BasicText(device.name, style = TextStyle(color = Blue, fontWeight = FontWeight.Bold))
                                            BasicText("${device.kind} · ${device.address.hostAddress}")
                                            BasicText("Tap to choose files")
                                    }
                                }
                            }
                            if (devices.isEmpty()) Text("No visible devices found yet.")
                        }
                        else -> {
                            Text("Transfer activity")
                            LazyColumn { items(history) { BasicText(it, Modifier.padding(vertical = 8.dp)) } }
                            if (history.isEmpty()) Text("Completed transfers will appear here.")
                        }
                    }
                }
    }


    private fun recordActivity(entry: String) {
        history.add(0, entry)
        while (history.size > 100) history.removeAt(history.lastIndex)
        getSharedPreferences("sharelink_activity", MODE_PRIVATE).edit()
            .putString("items", history.joinToString("\n")).apply()
    }

    private fun startTransferService(message: String) {
        val intent = android.content.Intent(this, TransferForegroundService::class.java)
            .setAction(TransferForegroundService.ACTION_START)
            .putExtra(TransferForegroundService.EXTRA_STATUS, message)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) startForegroundService(intent) else startService(intent)
    }

    private fun updateTransferService(message: String) {
        val intent = android.content.Intent(this, TransferForegroundService::class.java)
            .setAction(TransferForegroundService.ACTION_UPDATE)
            .putExtra(TransferForegroundService.EXTRA_STATUS, message)
        startService(intent)
    }

    private fun stopTransferService() {
        val intent = android.content.Intent(this, TransferForegroundService::class.java)
            .setAction(TransferForegroundService.ACTION_STOP)
        startService(intent)
    }

    private fun notifyTransfer(title: String, fileName: String) {
        val manager = getSystemService(NOTIFICATION_SERVICE) as NotificationManager
        val channelId = "sharelink-transfers"
        if (Build.VERSION.SDK_INT >= 26) {
            manager.createNotificationChannel(NotificationChannel(channelId, "ShareLink transfers", NotificationManager.IMPORTANCE_DEFAULT))
        }
        val notification = NotificationCompat.Builder(this, channelId)
            .setSmallIcon(R.drawable.sharelink_mark)
            .setContentTitle(title)
            .setContentText(fileName)
            .setAutoCancel(true)
            .build()
        try { manager.notify((System.currentTimeMillis() % Int.MAX_VALUE).toInt(), notification) } catch (_: SecurityException) { }
    }

    private fun copyToCache(uri: Uri): File {
        val name = contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)
            ?.use { if (it.moveToFirst()) it.getString(0) else null } ?: "shared-file"
        val safeName = name.substringAfterLast('/').substringAfterLast('\\').take(160)
        val destination = File(cacheDir, "${System.currentTimeMillis()}-$safeName")
        contentResolver.openInputStream(uri).use { input ->
            requireNotNull(input) { "Cannot open selected file" }
            destination.outputStream().use { output -> input.copyTo(output) }
        }
        return destination
    }

    override fun onDestroy() {
        if (::engine.isInitialized) engine.stopVisibility()
        super.onDestroy()
    }
}

@Composable
private fun Text(value: String, modifier: Modifier = Modifier, color: Color = Color(0xFF172033), fontSize: androidx.compose.ui.unit.TextUnit = 14.sp) {
    BasicText(value, modifier = modifier, style = TextStyle(color = color, fontSize = fontSize))
}
