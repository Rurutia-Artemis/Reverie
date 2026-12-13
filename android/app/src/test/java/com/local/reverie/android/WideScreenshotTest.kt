package com.local.reverie.android

import androidx.compose.foundation.layout.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.unit.dp
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/** Identical fixtures at both canvas widths; existing T-A2 / T-A3 PNGs are never overwritten. */
abstract class LayoutScreenshotCases {
    abstract val width: Int
    @get:Rule val compose=createComposeRule()
    private fun music()=UsageFixtures.state().let {
        it.reduce(Protocol.parse(File(System.getProperty("reverie.root"),"docs/android/samples/fixture-artwork.json").readText()),UsageFixtures.now,100.0)
    }
    private fun capture(name: String,state: DisplayState=music(),page: Int=0,lyrics: Boolean=false) {
        compose.setContent { Box(Modifier.requiredSize(width.dp,720.dp)) { ReverieScreen(state,94.0,UsageFixtures.now,page=page,lyricsOverride=lyrics) } }
        compose.waitForIdle()
        val canvas=compose.onNodeWithTag("reverie-canvas")
        val bounds=canvas.fetchSemanticsNode().boundsInRoot
        assertEquals(width.toFloat(),bounds.width,0.1f);assertEquals(720f,bounds.height,0.1f)
        if(width==1600 && page==0 && !lyrics) {
            val progress=compose.onNodeWithTag("music-progress").fetchSemanticsNode().boundsInRoot
            assertEquals(720f,progress.left,0.1f);assertEquals(1536f,progress.right,0.1f)
            val prev=compose.onNodeWithContentDescription("上一首").fetchSemanticsNode().boundsInRoot
            val play=compose.onNodeWithContentDescription("暂停").fetchSemanticsNode().boundsInRoot
            val next=compose.onNodeWithContentDescription("下一首").fetchSemanticsNode().boundsInRoot
            assertEquals(48f,play.left-prev.right,0.1f);assertEquals(48f,next.left-play.right,0.1f)
            assertEquals(1128f,play.center.x,0.1f)
        }
        if(width==1600 && page==1 && state.quota.cards.count { it.provider=="Codex" }==2) {
            val tile=compose.onNodeWithTag("quota-tile-Codex").fetchSemanticsNode().boundsInRoot
            val rings=compose.onNodeWithTag("quota-rings-Codex").fetchSemanticsNode().boundsInRoot
            val legend=compose.onNodeWithTag("quota-legends-Codex").fetchSemanticsNode().boundsInRoot
            assertEquals(548f,tile.width,0.1f);assertEquals(1536f,tile.right,0.1f)
            assertTrue(rings.right<legend.left)
            assertEquals(rings.center.y,legend.center.y,0.1f)
            assertTrue(legend.right<=tile.right)
        }
        if(page==2) {
            val bars=compose.onAllNodesWithTag("daily-bars").fetchSemanticsNodes()
            for((i,provider) in listOf("Claude","Codex").withIndex()) {
                val tile=compose.onNodeWithTag("cost-tile-$provider").fetchSemanticsNode().boundsInRoot
                assertEquals(tile.left+12f,bars[i].boundsInRoot.left,0.1f)
                assertEquals(tile.right-12f,bars[i].boundsInRoot.right,0.1f)
                if(width==1600) assertEquals(726f,tile.width,0.1f)
            }
        }
        val target=File(System.getProperty("reverie.root"),"docs/android/shots/wide/$width/T-A4-$name.png")
        target.parentFile!!.mkdirs();canvas.captureRoboImage(target.absolutePath)
    }
    @Test fun playingDark()=capture("playing-dark")
    @Test fun playingLight()=capture("playing-light",music().let { it.copy(appearance=it.appearance!!.copy(palette=lightPalette(it.appearance!!.palette))) })
    @Test fun lyricsTranslation() {
        val m=music();val original=listOf("潮が引いていく頃","僕はまだ同じ場所に","七度目の夏を風が運んでいく","君の返事が聞こえないほど遠く","残ったのは海と灯台だけ")
        capture("lyrics-translation",m.copy(appearance=m.appearance!!.copy(lyricsTranslation=true),lyrics=m.lyrics.copy(lines=m.lyrics.lines.mapIndexed { i,l->l.copy(text=original[i],tr=l.text) })),lyrics=true)
        val current=compose.onNodeWithTag("lyric-line-0").fetchSemanticsNode().boundsInRoot
        val next=compose.onNodeWithTag("lyric-line-1").fetchSemanticsNode().boundsInRoot
        assertEquals(150f,current.height,0.1f);assertTrue(next.top>=current.bottom)
    }
    private fun middle(mode: String)=capture("middle-$mode",music().let { it.copy(appearance=it.appearance!!.copy(musicMiddle=mode)) })
    @Test fun middleNone()=middle("none")
    @Test fun middleLyrics()=middle("lyrics")
    @Test fun middleAlbum()=middle("album")
    @Test fun middleQuota()=middle("quota")
    @Test fun middleBeat()=middle("beat")
    @Test fun quotaDesignDark()=capture("quota-design-dark",UsageFixtures.state(),1)
    @Test fun quotaDesignLight()=capture("quota-design-light",UsageFixtures.state(light=true),1)
    @Test fun quotaHero() {
        // Add a deliberately fast single Codex item to verify all three legend fields.
        val q=UsageFixtures.quota("hero").let { q->if(width==1600) q.copy(cards=q.cards.map { if(it.provider=="Codex") it.copy(used=90.0) else it }) else q }
        capture("quota-hero",UsageFixtures.state(q=q),1)
        if(width==1600) { compose.onNodeWithTag("quota-hero-legend").assertExists();compose.onAllNodesWithText("偏快").assertCountEquals(2) }
    }
    @Test fun costWeek()=capture("cost-week",UsageFixtures.state(),2)
    @Test fun costMonth31()=capture("cost-month-31",UsageFixtures.state(c=UsageFixtures.cost(days=31)),2)
    @Test fun costMonth31Light()=capture("cost-month-31-light",UsageFixtures.state(c=UsageFixtures.cost(days=31),light=true),2)
    @Test fun lyricsLight() {
        val m=music();val original=listOf("潮が引いていく頃","僕はまだ同じ場所に","七度目の夏を風が運んでいく","君の返事が聞こえないほど遠く","残ったのは海と灯台だけ")
        capture("lyrics-translation-light",m.copy(appearance=m.appearance!!.copy(palette=lightPalette(m.appearance!!.palette),lyricsTranslation=true),lyrics=m.lyrics.copy(lines=m.lyrics.lines.mapIndexed { i,l->l.copy(text=original[i],tr=l.text) })),lyrics=true)
    }
    @Test fun longTitle()=capture("long-title",music().let { it.copy(music=it.music!!.copy(title="A Very Long Song Title Across Two Lines and More Words",artist="很长的歌手名称与共同演唱的第二位歌手")) })
}
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=[36],qualifiers="w1600dp-h720dp-land-mdpi",manifest=Config.NONE)
class WideScreenshotTest: LayoutScreenshotCases() { override val width=1600 }
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=[36],qualifiers="w1280dp-h720dp-land-mdpi",manifest=Config.NONE)
class StandardScreenshotTest: LayoutScreenshotCases() { override val width=1280 }
