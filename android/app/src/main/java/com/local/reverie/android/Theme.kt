package com.local.reverie.android

import androidx.compose.ui.graphics.Color
import kotlin.math.*

/** Original values from Mac Theme.swift, MusicPage.swift and Components.swift. Canvas units = px. */
object T {
    const val width = 1280f
    const val height = 720f
    object Size {
        const val min = 24f
        const val meta = 24f
        const val clock = 46f
        const val clockDate = 30f
        const val artist = 30f
        const val lyricLine = 30f
        const val lyricNext = 26f
        const val name = 30f
        const val pageTitle = 46f
        const val provider = 32f
        const val planBadge = 27f
        const val title = 60f
        const val trackTitle = 72f
        const val trackArtist = 36f
        const val bigNumber = 64f
        const val quotaLabel = 34f
        const val quotaNumber = 76f
        const val quotaHero = 112f
        const val quotaHeroUnit = 38f
        const val costNumber = 52f
        const val costHero = 72f
        const val costAmount = 36f
        const val unit = 28f
        const val lyricCurrent = 56f
        const val lyricOther = 38f
        const val lyricTranslation = 32f
        const val middleLine = 36f
        const val middleSub = 28f
        const val lyricsTitle = 34f
        const val lyricsArtist = 26f
        const val idleClock = 150f
        const val idleDate = 34f
        const val hit = 72f
    }
    object Layout {
        const val margin = 56f
        const val top = 128f
        const val cover = 528f
        const val coverRadius = 32f
        const val gap = 56f
        const val info = 584f
        const val infoTop = 26f
        const val titleGap = 14f
        const val lyricCover = 360f
        const val lyricRadius = 26f
        const val lyricGap = 64f
        const val lyricWidth = 744f
        const val lyricHeight = 440f
        const val lyricTop = 8f
        const val lyricTitleTop = 30f
        const val lyricArtistTop = 8f
        const val lyricOtherHeight = 62f
        const val lyricCurrentHeight = 96f
        const val lyricTranslatedHeight = 150f
        const val lyricTranslationGap = 6f
        const val bottom = 600f
        const val bottomGap = 28f
        const val lyricProgress = 520f
        const val progress = 14f
        const val knobExtra = 10f
        const val progressTextGap = 10f
        const val controlsTop = 14f
        const val transport = 108f
        const val play = 132f
        const val transportSmall = 88f
        const val playSmall = 104f
        const val transportIcon = 46f
        const val transportIconSmall = 38f
        const val transportGap = 22f
        const val transportGapSmall = 12f
        const val lyricsButton = 88f
        const val lyricsIcon = 36f
        const val like = 108f
        const val likeSmall = 100f
        const val likeIconRatio = 0.46f
        const val playIconRatio = 0.38f
        const val playOffset = 0.035f
        const val lyricsInset = -24f
        const val likeInset = -28f
        const val headerTop = 24f
        const val headerHeight = 56f
        const val headerClockGap = 14f
        const val headerPadding = 5f
        const val tabPadding = 22f
        const val tabGap = 4f
        const val tabVertical = 7f
        const val smallGap = 10f
        const val middleGap = 18f
        const val middleInset = 18f
        const val middleStroke = 5f
        const val middleSubGap = 10f
        const val middleMinSpace = 16f
        const val quotaProvider = 112f
        const val quotaTitle = 96f
        const val quotaValue = 70f
        const val quotaGap = 14f
        const val quotaBar = 10f
        const val beatBars = 30
        const val beatGap = 9f
        const val beatBase = 8f
        const val beatWave = 64f
        const val beatHeight = 72f
        const val idleDateTop = 4f
        const val idleHintTop = 44f
        const val idleHintGap = 12f
        const val idleNoteTop = 12f
        const val noteIcon = 26f
        const val fallbackNoteRatio = 0.26f
        const val border = 1f
        const val panelRadius = 32f
        const val dialogWidth = 680f
        const val dialogPadding = 32f
        const val dialogGap = 18f
        const val pairingWidth = 240f
        const val toolbarWidth = 440f
        const val gear = 40f
        const val icon = 24f
        const val toastHorizontal = 26f
        const val toastVertical = 12f
        const val toastBottom = 26f
    }
    /** Standard / wide endpoint tokens, interpolated for intermediate aspect ratios. */
    data class CanvasLayout(val width: Float) {
        private val fraction = ((width - T.width) / (wideWidth - T.width)).coerceIn(0f, 1f)
        private fun between(standard: Float, wide: Float) = standard + (wide - standard) * fraction
        val wide get() = width > T.width
        val margin = between(Layout.margin, Wide.margin)
        val top = between(Layout.top, Wide.top)
        val cover = between(Layout.cover, Wide.cover)
        val gap = between(Layout.gap, Wide.gap)
        val info = width - margin * 2 - cover - gap
        val lyricCover = between(Layout.lyricCover, Wide.lyricCover)
        val lyricGap = between(Layout.lyricGap, Wide.lyricGap)
        val lyricWidth = width - margin * 2 - lyricCover - lyricGap
        val lyricProgress = between(Layout.lyricProgress, Wide.lyricProgress)
        val transportGap = between(Layout.transportGap, Wide.transportGap)
        val transportGapSmall = between(Layout.transportGapSmall, Wide.transportGapSmall)
        val lyricsInset = between(Layout.lyricsInset, Wide.lyricsInset)
        val likeInset = between(Layout.likeInset, Wide.likeInset)
        val beatBars = between(Layout.beatBars.toFloat(), Wide.beatBars.toFloat()).roundToInt()
        val contentWidth = width - margin * 2
        val barsInset = between(Usage.barsInset, Wide.barsInset)
        val costCard = between(Usage.costCard, Wide.costCard)
        val costDonut = between(Usage.costDonut, Wide.costDonut)
        val costDonutCanvas = between(Usage.costDonutCanvas, Wide.costDonutCanvas)
        val costRingRadius = between(Usage.costRingRadius, Wide.costRingRadius)
        val quotaLarge = between(Usage.quotaLarge, Wide.quotaLarge)
        val quotaSmall = between(Usage.quotaSmall, Wide.quotaSmall)
        val quotaOuter = between(Usage.quotaOuter, Wide.quotaOuter)
        val quotaHeroSide = between(Usage.quotaHeroSide, Wide.quotaHeroSide)
        val quotaHeroDiameter = between(Usage.quotaHeroDiameter, Wide.quotaHeroDiameter)
        val quotaHeroLine = between(Usage.quotaHeroLine, Wide.quotaHeroLine)
        val quotaHeroLegend = between(0f, Wide.quotaHeroLegend)
    }
    const val wideWidth = 1600f
    fun canvasWidth(screenWidth: Float, screenHeight: Float) =
        (height * screenWidth / screenHeight.coerceAtLeast(1f)).coerceIn(width, wideWidth)
    object Usage {
        const val top = 104f
        const val gap = 20f
        const val cardHeight = 452f
        const val costCardHeight = 420f   // 消费卡片矮一点，给下面按天柱状图留出上下空隙
        const val barsInset = 12f
        const val costCard = 574f
        const val costDonut = 228f
        const val costDonutCanvas = 232f
        const val costRingRadius = 104f
        const val quotaLarge = 744f
        const val quotaSmall = 404f
        const val quotaOuter = 272f
        const val quotaSingleOuter = 296f
        const val quotaEqualOuter = 230f
        const val quotaDenseOuter = 170f
        const val quotaHeroSide = 324f
        const val quotaHeroDiameter = 292f
        const val quotaHeroLine = 32f
        const val quotaLegendMax = 460f
    }
    object Wide {
        const val margin = 64f
        const val top = 100f
        const val cover = 584f
        const val gap = 72f
        const val lyricCover = 380f   // 420 时左下角歌名、歌手和进度条挤在一起
        const val lyricGap = 72f
        const val lyricProgress = 720f
        const val transportGap = 48f
        const val transportGapSmall = 24f
        const val lyricsInset = 0f
        const val likeInset = 0f
        const val beatBars = 42
        // Approved card widths fit the 64-unit left / right safe margins.
        const val barsInset = 12f
        const val costCard = 726f
        const val costDonut = 260f
        const val costDonutCanvas = 264f
        const val costRingRadius = 120f
        const val quotaLarge = 904f
        const val quotaSmall = 548f
        const val quotaOuter = 312f
        const val quotaNarrowTwoOuter = 220f
        // Single Codex tile leaves a readable legend beside its centered hero ring.
        const val quotaHeroSide = 324f
        const val quotaHeroDiameter = 292f
        const val quotaHeroLine = 32f
        const val quotaHeroLegend = 144f
    }
    object Type {
        const val regular = 430f
        const val bold = 640f
        const val heavy = 700f
        const val adjustStep = 50f
        const val minWeight = 200
        const val maxWeight = 700
        const val maxBevel = 100f
        const val titleTracking = -2f
        const val latinTracking = -1.2f
        const val lyricTracking = -1f
        const val middleTracking = -0.5f
    }
    object Effect {
        const val shadow = 24f
        const val shadowOpacity = 0.6f
        const val deep = 0.55f
        const val tintNormal = 0.22f
        const val tintStrong = 0.38f
        const val tintDarkScale = 0.6f
        const val idleGlow = 0.5f
        const val glowX = 0.25f
        const val glowY = 0.56f
        const val lyricsGlowX = 0.18f
        const val lyricsGlowY = 0.45f
        const val glowRadius = 560f
        const val coolRadius = 520f
        const val coolX = 0.12f
        const val coolY = 0.42f
        const val singleColorMix = 0.3f
        const val idleHintOpacity = 0.8f
    }
    object Alpha {
        const val coverDim = 0.42f
        const val border = 0.10f
        const val progressTrack = 0.22f
        const val progressFill = 0.95f
        const val inactive = 0.3f
        const val unsupported = 0.25f
        const val lyricNear = 0.42f
        const val lyricFar = 0.2f
        const val lyricNext = 0.36f
        const val overlay = 0.65f
        const val bottom = 0.3f
        const val glow = 0.30f
        const val glowEdge = 0.08f
        const val glowCool = 0.35f
        const val panelTop = 0.14f
        const val panelBottom = 0.03f
        const val note = 0.18f
    }
    val black = Color.Black
    val white = Color.White
    val like = Color(0xFFFF375F)
    val neutralGlow = Color(0xFF7A7A86)
    val neutralGlow2 = Color(0xFF33404A)
    val fixtureGlow = Color(0xFFFF8A5B)
    val fixtureGlow2 = Color(0xFF2E6E7A)
    val defaultColors = mapOf(
        "bg" to "#07080AFF", "text" to "#F5F5F7FF", "text2" to "#9C9CA3FF", "text3" to "#6B6B72FF",
        "panelTop" to "#17181DFF", "panelBottom" to "#0E0F12FF", "capsuleTop" to "#1B1C22FF", "capsuleBottom" to "#111216FF",
        "ink" to "#FFFFFFFF", "warn" to "#FFC04DFF", "playFill" to "#FFFFFFFF", "playIcon" to "#111114FF", "bottomShade" to "#00000059", "like" to "#FF375FFF", "textOnCover" to "#F5F5F7AD"
    )
    fun color(hex: String): Color {
        val rgba = hex.removePrefix("#").toLong(16)
        return Color((((rgba and 255) shl 24) or (rgba shr 8)).toInt())
    }
    fun overlay(tint: String, luminance: Double, light: Boolean): Float {
        val value = if (light) {
            if (tint == "light") (0.8 - luminance * 0.4).coerceIn(0.45, 0.72)
            else { val target = if (tint == "normal") 0.74 else 0.64; val floor = if (tint == "normal") 0.30 else 0.20
                ((target - luminance) / max(0.01, 1 - luminance)).coerceIn(floor, 0.85) }
        } else {
            if (tint == "light") (0.12 + luminance * 0.7).coerceIn(0.22, 0.62)
            else { val target = if (tint == "normal") 0.30 else 0.38; val floor = if (tint == "normal") 0.15 else 0.08
                (1 - target / max(0.01, luminance)).coerceIn(floor, 0.7) }
        }
        return value.toFloat()
    }
    fun accent(c: Color, light: Boolean): Color {
        val hsv = FloatArray(3); android.graphics.Color.RGBToHSV((c.red*255).roundToInt(), (c.green*255).roundToInt(), (c.blue*255).roundToInt(), hsv)
        if (hsv[1] < 0.08f) return if (light) Color(0.35f,0.35f,0.35f) else Color(0.85f,0.85f,0.85f)
        return Color.hsv(hsv[0], if (light) max(hsv[1],0.55f) else hsv[1].coerceIn(0.45f,0.85f), if (light) min(hsv[2],0.62f) else max(hsv[2],0.88f))
    }
}
