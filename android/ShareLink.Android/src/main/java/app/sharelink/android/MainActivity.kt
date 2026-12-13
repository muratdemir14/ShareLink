package app.sharelink.android

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

private val Blue = Color(0xFF1A73E8)
private val Ink = Color(0xFF172033)
private val Muted = Color(0xFF778197)
private val Surface = Color(0xFFF4F7FC)

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { ShareLinkApp() }
    }
}

@Composable
private fun ShareLinkApp() {
    var tab by remember { mutableStateOf("Home") }
    var visible by remember { mutableStateOf(false) }
    val tabs = listOf("Home", "Devices", "Activity", "Settings")
    Column(Modifier.fillMaxSize().background(Surface)) {
        Row(Modifier.fillMaxWidth().background(Color.White).padding(horizontal = 22.dp, vertical = 18.dp), verticalAlignment = Alignment.CenterVertically) {
            ShareLinkMark(Modifier.size(38.dp))
            Spacer(Modifier.width(11.dp))
            Column {
                Text("ShareLink", color = Ink, fontSize = 21.sp, fontWeight = FontWeight.Bold)
                Text("Local file sharing", color = Muted, fontSize = 11.sp)
            }
            Spacer(Modifier.weight(1f))
            Text("1.0.0", color = Muted, fontSize = 11.sp)
        }
        Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 14.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            tabs.forEach { item ->
                val selected = tab == item
                Box(Modifier.weight(1f).background(if (selected) Blue else Color.White, RoundedCornerShape(12.dp)).clickable { tab = item }.padding(vertical = 12.dp), contentAlignment = Alignment.Center) {
                    Text(item, color = if (selected) Color.White else Muted, fontSize = 11.sp, fontWeight = FontWeight.SemiBold)
                }
            }
        }
        Column(Modifier.fillMaxSize().padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            when (tab) {
                "Home" -> {
                    Spacer(Modifier.height(12.dp))
                    Text("Share without limits.", color = Ink, fontSize = 27.sp, fontWeight = FontWeight.Bold)
                    Text("Send files directly to devices on your Wi-Fi network.", color = Muted, fontSize = 14.sp)
                    ActionCard("Send files", "Choose any file your device can access", "↑", Blue) { tab = "Devices"; visible = true }
                    ActionCard("Receive files", "Make this device visible to nearby ShareLink users", "↓", Color(0xFF12A878)) { tab = "Devices"; visible = true }
                    InfoCard("Private by design", "No account and no cloud upload. Every incoming transfer requires your approval.")
                }
                "Devices" -> {
                    Text("Nearby devices", color = Ink, fontSize = 24.sp, fontWeight = FontWeight.Bold)
                    Text("Only devices with visibility enabled appear here.", color = Muted, fontSize = 13.sp)
                    Row(Modifier.fillMaxWidth().background(Color.White, RoundedCornerShape(16.dp)).padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Device visibility", color = Ink, fontWeight = FontWeight.SemiBold)
                            Text(if (visible) "Visibility enabled for this session" else "This device is hidden", color = Muted, fontSize = 12.sp)
                        }
                        VisibilityToggle(visible) { visible = it }
                    }
                    InfoCard("No devices yet", "Nearby devices will appear here when local-network discovery is implemented.")
                }
                "Activity" -> {
                    Text("Transfers", color = Ink, fontSize = 24.sp, fontWeight = FontWeight.Bold)
                    InfoCard("Nothing transferred yet", "Your recent incoming and outgoing transfers will appear here.")
                }
                else -> {
                    Text("Settings", color = Ink, fontSize = 24.sp, fontWeight = FontWeight.Bold)
                    InfoCard("ShareLink 1.0.0", "Open source · MIT License")
                    InfoCard("Privacy", "Local-network transfers. No account required.")
                }
            }
        }
    }
}

@Composable
private fun Text(
    value: String,
    color: Color = Ink,
    fontSize: TextUnit = 14.sp,
    fontWeight: FontWeight? = null,
    lineHeight: TextUnit = TextUnit.Unspecified
) {
    BasicText(value, style = TextStyle(color = color, fontSize = fontSize, fontWeight = fontWeight, lineHeight = lineHeight))
}

@Composable
private fun ShareLinkMark(modifier: Modifier = Modifier) {
    Box(modifier.background(Blue, RoundedCornerShape(12.dp)), contentAlignment = Alignment.Center) {
        Text("S", color = Color.White, fontSize = 23.sp, fontWeight = FontWeight.ExtraBold)
    }
}

@Composable
private fun VisibilityToggle(checked: Boolean, onCheckedChange: (Boolean) -> Unit) {
    Box(Modifier.size(width = 48.dp, height = 28.dp).background(if (checked) Blue else Color(0xFFDCE2EC), CircleShape).clickable { onCheckedChange(!checked) }.padding(3.dp), contentAlignment = if (checked) Alignment.CenterEnd else Alignment.CenterStart) {
        Box(Modifier.size(22.dp).background(Color.White, CircleShape))
    }
}

@Composable
private fun ActionCard(title: String, subtitle: String, glyph: String, accent: Color, onClick: () -> Unit) {
    Row(Modifier.fillMaxWidth().background(Color.White, RoundedCornerShape(18.dp)).clickable(onClick = onClick).padding(18.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(48.dp).background(accent.copy(alpha = .12f), RoundedCornerShape(15.dp)), contentAlignment = Alignment.Center) {
            Text(glyph, color = accent, fontSize = 26.sp, fontWeight = FontWeight.Bold)
        }
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title, color = Ink, fontSize = 16.sp, fontWeight = FontWeight.Bold)
            Text(subtitle, color = Muted, fontSize = 12.sp)
        }
        Text("›", color = Muted, fontSize = 27.sp)
    }
}

@Composable
private fun InfoCard(title: String, body: String) {
    Column(Modifier.fillMaxWidth().background(Color.White, RoundedCornerShape(18.dp)).padding(18.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Text(title, color = Ink, fontWeight = FontWeight.Bold, fontSize = 15.sp)
        Text(body, color = Muted, fontSize = 13.sp, lineHeight = 19.sp)
    }
}
