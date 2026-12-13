package com.local.reverie.android

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.*
import kotlin.math.max

@Serializable data class RemotePalette(
    val name: String, val isLight: Boolean = false, val colors: Map<String, String>,
    val inkScale: Double, val glowWarm: Double, val glowCool: Double, val albumGlow: Double,
    val shadow: Double, val panelShadow: Double,
)
@Serializable data class Appearance(
    val palette: RemotePalette, val coverTint: String, val musicMiddle: String,
    val lyricsTranslation: Boolean, val lyricsMode: Boolean, val idleShowsQuota: Boolean,
    val fontScheme: String, val fontWeightAdjust: Double, val fontBevel: Double, val japaneseFont: String,
)
@Serializable data class Music(
    val phase: String, val otherAppName: String? = null, val title: String, val artist: String,
    val album: String, val sourceName: String, val albumYear: Int? = null, val trackNo: Int? = null,
    val sourceDot: String, val elapsed: Double, val elapsedAt: Double, val playing: Boolean,
    val playbackRate: Double, val duration: Double, val liked: Boolean? = null,
    val trackKey: String? = null, val palette: Map<String, String>,
) {
    val controllable get() = phase == "track" && !trackKey.isNullOrEmpty()
}
@Serializable data class LyricLine(val t: Double, val text: String, val tr: String? = null)
@Serializable data class Lyrics(val trackKey: String? = null, val lines: List<LyricLine>)
@Serializable data class Artwork(val trackKey: String? = null, val coverJPEG: String? = null, val backdropPNG: String? = null, val backdropLuminance: Double? = null)
@Serializable data class Welcome(val token: String? = null, val macName: String)
sealed interface Message {
    data class Settings(val value: Appearance) : Message
    data class Track(val value: Music) : Message
    data class Words(val value: Lyrics) : Message
    data class Images(val value: Artwork) : Message
    data class Usage(val value: Quota) : Message
    data class Accepted(val value: Welcome) : Message
    data class Rejected(val reason: String) : Message
    data class Spending(val value: Cost) : Message
}
object Protocol {
    val json = Json { ignoreUnknownKeys = true }
    fun parse(raw: String): Message {
        require(raw.toByteArray().size <= 4 * 1024 * 1024) { "消息超过 4 MiB" }
        val o = json.parseToJsonElement(raw).jsonObject
        require(o["v"]?.jsonPrimitive?.isString == false && o["v"]?.jsonPrimitive?.int == 1) { "不支持的协议版本" }
        require(o["type"]?.jsonPrimitive?.isString == true)
        val kind=o.getValue("type").jsonPrimitive.content
        fun stringFields(vararg names: String) { names.forEach { name -> o[name]?.takeUnless { it is JsonNull }?.let { require(it is JsonPrimitive && it.isString) { "字段 $name 必须为字符串" } } } }
        when(kind) {
            "welcome" -> stringFields("macName","token")
            "music" -> stringFields("phase","title","artist","album","sourceName","sourceDot","otherAppName","trackKey")
            "appearance" -> stringFields("coverTint","musicMiddle","fontScheme","japaneseFont")
            "lyrics","artwork" -> stringFields("trackKey","coverJPEG","backdropPNG")
            "reject" -> stringFields("reason")
        }
        return when (kind) {
            "welcome" -> Message.Accepted(json.decodeFromJsonElement<Welcome>(o))
            "appearance" -> Message.Settings(json.decodeFromJsonElement<Appearance>(o).also {
                require(it.coverTint in listOf("light", "normal", "strong"))
                require(it.musicMiddle in listOf("none", "lyrics", "album", "quota", "beat"))
                require(it.fontScheme in listOf("systemRounded", "alimama"))
                require(listOf("bg", "text", "text2", "text3", "panelTop", "panelBottom", "capsuleTop", "capsuleBottom", "ink", "warn", "playFill", "playIcon", "bottomShade", "like", "textOnCover").all(it.palette.colors::containsKey))
                require(it.palette.colors.values.all(::validColor))
            })
            "music" -> Message.Track(json.decodeFromJsonElement<Music>(o).also {
                require(it.phase in listOf("idle", "otherApp", "track"))
                require(listOf(it.elapsed, it.elapsedAt, it.playbackRate, it.duration).all(Double::isFinite))
                require(listOf("glow", "glow2", "progressStart", "progressEnd").all(it.palette::containsKey))
                require(it.palette.values.all(::validColor) && validColor(it.sourceDot))
            })
            "lyrics" -> Message.Words(json.decodeFromJsonElement<Lyrics>(o).also {
                require(it.lines.all { line -> line.t.isFinite() })
                require(it.lines.zipWithNext().all { (a,b) -> a.t <= b.t })
            })
            "artwork" -> Message.Images(json.decodeFromJsonElement<Artwork>(o).also {
                require(it.backdropLuminance == null || it.backdropLuminance in 0.0..1.0)
            })
            "quota" -> Message.Usage(json.decodeFromJsonElement<Quota>(o).also { it.validate() })
            "cost" -> Message.Spending(json.decodeFromJsonElement<Cost>(o).also { it.validate() })
            "reject" -> Message.Rejected(o.getValue("reason").jsonPrimitive.content)
            else -> error("不支持的消息类型")
        }
    }
    private fun validColor(s: String) = s.matches(Regex("#[0-9a-fA-F]{8}"))
    fun hello(device: String, code: String? = null, token: String? = null): String {
        require((code == null) != (token == null))
        require(device.trim().length in 1..100 && device.none(Char::isISOControl))
        require(code == null || code.matches(Regex("[0-9]{6}")))
        require(token == null || token.matches(Regex("[0-9a-f]{64}")))
        return buildJsonObject { put("type", "hello"); put("v", 1); put("device", device.trim()); code?.let { put("code", it) }; token?.let { put("token", it) } }.toString()
    }
    fun setCostPeriod(period: String): String {
        require(period in listOf("week", "month"))
        return buildJsonObject { put("type", "cmd"); put("v", 1); put("action", "setCostPeriod"); put("period", period) }.toString()
    }
    fun command(music: Music?, action: String): String? {
        require(action in listOf("playPause", "next", "prev", "like"))
        if (music?.controllable != true || (action == "like" && music.liked == null)) return null
        return buildJsonObject { put("type", "cmd"); put("v", 1); put("action", action); put("trackKey", music.trackKey) }.toString()
    }
}

/** Convert the Unix anchor once; subsequent ticks never depend on wall-clock changes. */
data class ProgressAnchor(val music: Music, val receivedMono: Double, val elapsedOnReceipt: Double) {
    fun elapsed(monotonicSeconds: Double): Double {
        val value = elapsedOnReceipt + if (music.playing) max(0.0, monotonicSeconds - receivedMono) * music.playbackRate else 0.0
        return if (music.duration > 0) value.coerceIn(0.0, music.duration) else max(0.0, value)
    }
    companion object {
        fun receive(m: Music, unixNow: Double, monotonicNow: Double) = ProgressAnchor(m, monotonicNow,
            m.elapsed + if (m.playing) (unixNow - m.elapsedAt) * m.playbackRate else 0.0)
    }
}
fun lyricIndex(lines: List<LyricLine>, elapsed: Double): Int? = if (lines.isEmpty()) null else lines.indexOfLast { it.t <= elapsed + 0.2 }.coerceAtLeast(0)
class ReconnectBackoff {
    private var seconds = 1L
    fun nextMillis(): Long = (seconds * 1000).also { seconds = (seconds * 2).coerceAtMost(30) }
    fun reset() { seconds = 1 }
}
data class DisplayState(
    val appearance: Appearance? = null, val music: Music? = null, val lyrics: Lyrics = Lyrics(lines = emptyList()),
    val artwork: Artwork = Artwork(), val cost: Cost? = null, val quota: Quota = Quota("unavailable", emptyList()), val anchor: ProgressAnchor? = null,
) {
    fun reduce(message: Message, unix: Double, mono: Double): DisplayState = when (message) {
        is Message.Settings -> copy(appearance = message.value)
        is Message.Track -> copy(music = message.value, anchor = ProgressAnchor.receive(message.value, unix, mono),
            lyrics = if (music?.trackKey == message.value.trackKey) lyrics else Lyrics(lines = emptyList()),
            artwork = if (music?.trackKey == message.value.trackKey) artwork else Artwork())
        is Message.Words -> if (message.value.trackKey == music?.trackKey) copy(lyrics = message.value) else this
        is Message.Images -> if (message.value.trackKey == music?.trackKey) copy(artwork = message.value) else this
        is Message.Usage -> copy(quota = message.value)
        is Message.Spending -> copy(cost = message.value)
        else -> this
    }
}
