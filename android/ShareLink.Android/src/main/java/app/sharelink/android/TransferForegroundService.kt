package app.sharelink.android

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Intent
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat

class TransferForegroundService : Service() {
    companion object {
        const val ACTION_START = "app.sharelink.android.transfer.START"
        const val ACTION_UPDATE = "app.sharelink.android.transfer.UPDATE"
        const val ACTION_STOP = "app.sharelink.android.transfer.STOP"
        const val EXTRA_STATUS = "status"
        private const val CHANNEL_ID = "sharelink-active-transfer"
        private const val NOTIFICATION_ID = 4101
    }

    override fun onCreate() {
        super.onCreate()
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(CHANNEL_ID, "Active transfers", NotificationManager.IMPORTANCE_LOW)
            getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
                return START_NOT_STICKY
            }
            ACTION_UPDATE -> {
                val status = intent.getStringExtra(EXTRA_STATUS) ?: "Transferring files"
                getSystemService(NotificationManager::class.java).notify(NOTIFICATION_ID, notification(status))
            }
            ACTION_START, null -> {
                val status = intent?.getStringExtra(EXTRA_STATUS) ?: "Preparing file transfer"
                startForeground(NOTIFICATION_ID, notification(status))
            }
        }
        return START_NOT_STICKY
    }

    private fun notification(status: String): Notification =
        NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.sharelink_mark)
            .setContentTitle("ShareLink · File transfer")
            .setContentText(status)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setCategory(NotificationCompat.CATEGORY_PROGRESS)
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .build()

    override fun onBind(intent: Intent?): IBinder? = null
}
