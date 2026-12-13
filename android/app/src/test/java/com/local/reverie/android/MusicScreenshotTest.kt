package com.local.reverie.android

import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.unit.dp
import androidx.compose.ui.graphics.toPixelMap
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=[36],qualifiers="w1280dp-h720dp-land-mdpi", manifest=Config.NONE)
class MusicScreenshotTest {
    @get:Rule val compose=createComposeRule()
    private fun capture(name: String, transform: (DisplayState)->DisplayState = {it}, lyrics: Boolean=false,connected: Boolean=true) {
        val base=sampleState()
        val images=Protocol.parse(File(System.getProperty("reverie.root"),"docs/android/samples/fixture-artwork.json").readText())
        val state=transform(base.reduce(images,1790298000.0,100.0))
        compose.setContent { Box(Modifier.requiredSize(1280.dp,720.dp)) { ReverieScreen(state,94.0,1790298000.0,connected=connected,lyricsOverride=lyrics) } }
        compose.waitForIdle()
        compose.onNodeWithTag("reverie-canvas").captureRoboImage(File(System.getProperty("reverie.shots"),"$name.png").absolutePath)
    }
    @Test fun noArtwork() = capture("no-artwork",{it.copy(artwork=Artwork())})
    @Test @Config(qualifiers="w1600dp-h720dp-land-mdpi") fun ultrawideCanvasFillsTwentyByNine() {
        val state=sampleState()
        compose.setContent { Box(Modifier.requiredSize(1600.dp,720.dp)) { ReverieScreen(state,94.0,1790298000.0) } }
        compose.waitForIdle()
        val shot=compose.onRoot().captureToImage()
        assertEquals(1600,shot.width);assertEquals(720,shot.height)
        val canvas=compose.onNodeWithTag("reverie-canvas").fetchSemanticsNode().boundsInRoot
        assertEquals(0f,canvas.left,0.1f);assertEquals(1600f,canvas.width,0.1f)
    }
    @Test fun playingDark() = capture("playing-dark")
    @Test fun playingLight() = capture("playing-light",{ it.copy(appearance=it.appearance!!.copy(palette=lightPalette(it.appearance!!.palette))) })
    @Test fun lyricsMode() = capture("lyrics-mode",lyrics=true)
    @Test fun idle() = capture("idle",{it.copy(music=it.music!!.copy(phase="idle",playing=false,trackKey=null))})
    @Test fun middleNone() = capture("middle-none",{it.copy(appearance=it.appearance!!.copy(musicMiddle="none"))})
    @Test fun middleLyrics() = capture("middle-lyrics",{it.copy(appearance=it.appearance!!.copy(musicMiddle="lyrics"))})
    @Test fun middleAlbum() = capture("middle-album",{it.copy(appearance=it.appearance!!.copy(musicMiddle="album"))})
    @Test fun middleQuota() = capture("middle-quota",{it.copy(appearance=it.appearance!!.copy(musicMiddle="quota"))})
    @Test fun middleBeat() = capture("middle-beat",{it.copy(appearance=it.appearance!!.copy(musicMiddle="beat"))})
    @Test fun paused() = capture("paused",{it.copy(music=it.music!!.copy(playing=false))})
    @Test fun otherApplication() = capture("other-app",{it.copy(music=it.music!!.copy(phase="otherApp",otherAppName="Safari",playing=false,trackKey=null))})
    @Test fun disconnected() = capture("disconnected",connected=false)
    @Test fun titleTogglesLyricsAndControlsCarryActions() {
        val state=sampleState()
        val actions=mutableListOf<String>()
        compose.setContent { ReverieScreen(state,94.0,1790298000.0,onCommand=actions::add) }
        compose.onNodeWithContentDescription("暂停").performClick()
        compose.onNodeWithContentDescription("上一首").performClick()
        compose.onNodeWithContentDescription("下一首").performClick()
        compose.onNodeWithContentDescription("喜欢").performClick()
        assertEquals(listOf("playPause","prev","next","like"),actions)
        compose.onNodeWithText("海边的第七个夏天").performClick()
        compose.onNodeWithText("潮水退去的时候").assertExists()
        compose.onNodeWithContentDescription("歌词").performClick()
        compose.onNodeWithText("潮水退去的时候").assertDoesNotExist()
    }
    @Test fun missingLyricsShowsMacHint() {
        val state=sampleState().copy(lyrics=Lyrics(lines=emptyList()))
        compose.setContent { ReverieScreen(state,94.0,1790298000.0) }
        compose.onNodeWithText("海边的第七个夏天").performClick()
        compose.onNodeWithText("这首歌没有找到歌词").assertExists()
        compose.onNodeWithContentDescription("歌词").assertIsNotEnabled()
    }
    @Test fun usageNavigation() {
        val state=sampleState()
        compose.setContent { var page by remember { mutableIntStateOf(0) };ReverieScreen(state,94.0,1790298000.0,page=page,onPage={page=it}) }
        compose.onNodeWithTag("reverie-canvas").performTouchInput { click(androidx.compose.ui.geometry.Offset(20f,690f)) }
        compose.onNodeWithTag("page-1").performClick()
        compose.onNodeWithTag("quota-tile-Claude").assertExists()
        compose.onNodeWithTag("page-2").performClick()
        compose.onNodeWithTag("cost-tile-Claude").assertExists()
    }
    @Test fun longTitlesDoNotHideTransport() = capture("long-title",{it.copy(music=it.music!!.copy(title="A Very Long Song Title Across Two Lines and More Words",artist="很长的歌手名称与共同演唱的第二位歌手"))})
    @Test fun translatedLyrics() = capture("lyrics-translation",{it.copy(appearance=it.appearance!!.copy(lyricsTranslation=true),lyrics=it.lyrics.copy(lines=it.lyrics.lines.map { line->line.copy(tr="这是一句翻译") }))},lyrics=true)
}
internal fun lightPalette(base: RemotePalette) = base.copy(name="light",isLight=true,inkScale=0.6,albumGlow=0.7,shadow=0.3,panelShadow=0.07,colors=base.colors+mapOf("bg" to "#F2F1EEFF","text" to "#1D1D1FFF","text2" to "#6E6E73FF","text3" to "#A1A1A6FF","panelTop" to "#FFFFFFFF","panelBottom" to "#FBFBFAFF","capsuleTop" to "#FFFFFFFF","capsuleBottom" to "#F5F5F4FF","ink" to "#1D1D1FFF","playFill" to "#1D1D1FFF","playIcon" to "#FFFFFFFF","bottomShade" to "#00000000","textOnCover" to "#1D1D1F9E"))
