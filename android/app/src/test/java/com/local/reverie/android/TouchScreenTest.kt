package com.local.reverie.android

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.clickable
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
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

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=[36],qualifiers="w1280dp-h720dp-land-mdpi",manifest=Config.NONE)
class TouchScreenTest {
    @get:Rule val compose=createComposeRule()
    private fun show(state: DisplayState=UsageFixtures.state(),initial: Int=0,command: (String)->Unit={},period: (String)->Unit={},settings: ()->Unit={}) {
        compose.setContent {
            var page by remember { mutableIntStateOf(initial) }
            Box(Modifier.requiredSize(1280.dp,720.dp)) { ReverieScreen(state,94.0,UsageFixtures.now,page=page,onPage={page=it},onCommand=command,onSettings=settings,onCostPeriod=period) }
        }
    }
    private fun blank() = compose.onNodeWithTag("reverie-canvas").performTouchInput { click(Offset(20f,690f)) }
    @Test @Config(qualifiers="w1600dp-h720dp-land-mdpi") fun letterboxBlankTapAlsoRevealsControls() {
        compose.setContent { Box(Modifier.requiredSize(1600.dp,720.dp)) { ReverieScreen(UsageFixtures.state(),94.0,UsageFixtures.now) } }
        compose.onRoot().performTouchInput { click(Offset(40f,690f)) }
        compose.onNodeWithTag("page-switch").assertExists()
    }
    @Test fun revealedNavigationScreenshot() {
        show(initial=1)
        blank()
        compose.onNodeWithTag("page-switch").assertExists()
        compose.onNodeWithTag("reverie-canvas").captureRoboImage(File(System.getProperty("reverie.shots"),"T-A3-navigation.png").absolutePath)
    }
    @Test fun chromeHiddenUntilBlankTapThenHidesAfterThreeIdleSeconds() {
        show()
        compose.onNodeWithTag("reverie-canvas").assertExists()
        compose.onNodeWithTag("page-switch").assertDoesNotExist()
        blank()
        compose.onNodeWithTag("page-switch").assertExists()
        compose.mainClock.autoAdvance=false
        compose.mainClock.advanceTimeBy(2800)
        compose.onNodeWithTag("page-switch").assertExists()
        compose.mainClock.advanceTimeBy(300)
        compose.onNodeWithTag("page-switch").assertDoesNotExist()
    }
    @Test fun touchingVisibleControlsRestartsIdleTimeoutAndSettingsStillWorks() {
        var settings=0
        show(settings={settings++})
        blank()
        compose.onNodeWithTag("page-switch").assertExists()
        compose.mainClock.autoAdvance=false
        compose.mainClock.advanceTimeBy(2200)
        compose.mainClock.autoAdvance=true
        compose.onNodeWithTag("page-1").performTouchInput { click() }
        compose.onNodeWithTag("quota-tile-Claude").assertExists()
        compose.mainClock.autoAdvance=false
        compose.mainClock.advanceTimeBy(2200)
        compose.onNodeWithTag("page-switch").assertExists()
        compose.mainClock.autoAdvance=true
        compose.onNodeWithContentDescription("连接设置").performTouchInput { click() }
        compose.waitForIdle()
        assertEquals(1,settings)
        compose.mainClock.autoAdvance=false
        compose.mainClock.advanceTimeBy(3100)
        compose.onNodeWithTag("page-switch").assertDoesNotExist()
    }
    @Test fun swipesLoopAllThreePagesInBothDirections() {
        show()
        val canvas=compose.onNodeWithTag("reverie-canvas")
        canvas.performTouchInput { swipeLeft() }
        compose.onNodeWithTag("quota-tile-Claude").assertExists()
        canvas.performTouchInput { swipeLeft() }
        compose.onNodeWithTag("cost-tile-Claude").assertExists()
        canvas.performTouchInput { swipeLeft() }
        compose.onNodeWithContentDescription("暂停").assertExists()
        canvas.performTouchInput { swipeRight() }
        compose.onNodeWithTag("cost-tile-Claude").assertExists()
        canvas.performTouchInput { swipeRight() }
        compose.onNodeWithTag("quota-tile-Claude").assertExists()
        canvas.performTouchInput { swipeRight() }
        compose.onNodeWithContentDescription("暂停").assertExists()
    }
    @Test fun transportTapDoesNotRevealChromeOrTurnPage() {
        val actions=mutableListOf<String>();show(command=actions::add)
        compose.onNodeWithContentDescription("暂停").performTouchInput { click() }
        assertEquals(listOf("playPause"),actions)
        compose.onNodeWithContentDescription("暂停").assertExists()
        compose.onNodeWithTag("page-switch").assertDoesNotExist()
    }
    @Test fun shortHorizontalDragDoesNotTurnPage() {
        show()
        compose.onNodeWithTag("reverie-canvas").performTouchInput { swipe(Offset(650f,690f),Offset(690f,690f),200) }
        compose.onNodeWithContentDescription("暂停").assertExists()
    }
    @Test fun periodSwitchRequestsMacWithoutRelabelingOldAmounts() {
        val commands=mutableListOf<String>();val periods=mutableListOf<String>();show(initial=2,command=commands::add,period=periods::add)
        compose.onNodeWithTag("cost-tile-Claude").assertExists()
        compose.onNodeWithTag("period-month").performTouchInput { click() }
        compose.onNodeWithText("正在等待 Mac 的本月消费数据…").assertExists()
        compose.onNodeWithTag("cost-tile-Claude").assertDoesNotExist()
        assertTrue(commands.isEmpty());assertEquals(listOf("month"),periods)
        compose.onNodeWithTag("period-week").performTouchInput { click() }
        compose.onNodeWithTag("cost-tile-Claude").assertExists()
        assertEquals(listOf("month","week"),periods)
    }
    @Test fun newMacPeriodUpdatesDisplayedSnapshot() {
        compose.setContent {
            var state by remember { mutableStateOf(UsageFixtures.state()) }
            Box { ReverieScreen(state,94.0,UsageFixtures.now,page=2);androidx.compose.foundation.text.BasicText("测试推送",Modifier.at(0f,680f).clickableTest {state=state.copy(cost=UsageFixtures.cost(days=31))}) }
        }
        compose.onNodeWithText("测试推送").performClick()
        compose.onNodeWithText("31 日").assertDoesNotExist() // last day is 今天, not a second label
        compose.onAllNodesWithText("1 日").assertCountEquals(2)
    }
    @Test fun translatedCurrentBlockIsExactly150AndNextLineDoesNotOverlap() {
        val base=UsageFixtures.state().reduce(Protocol.parse(File(System.getProperty("reverie.root"),"docs/android/samples/fixture-artwork.json").readText()),UsageFixtures.now,100.0)
        val original=listOf("潮が引いていく頃","僕はまだ同じ場所に","七度目の夏を風が運んでいく","君の返事が聞こえないほど遠く","残ったのは海と灯台だけ")
        val state=base.copy(appearance=base.appearance!!.copy(lyricsMode=true,lyricsTranslation=true),lyrics=base.lyrics.copy(lines=base.lyrics.lines.mapIndexed { i,line -> line.copy(text=original[i],tr=line.text) }))
        show(state)
        val current=compose.onNodeWithTag("lyric-line-0").fetchSemanticsNode().boundsInRoot
        val next=compose.onNodeWithTag("lyric-line-1").fetchSemanticsNode().boundsInRoot
        assertEquals(150f,current.height,0.1f);assertTrue(next.top>=current.bottom)
        compose.onNodeWithTag("reverie-canvas").captureRoboImage(File(System.getProperty("reverie.shots"),"T-A3-lyrics-translation.png").absolutePath)
    }
    @Test fun staleProblemAndNoDataRemainVisibleTogether() {
        val q=UsageFixtures.quota("missing").copy(stale=mapOf("Codex" to -1),problems=mapOf("Codex" to "命令行未登录"))
        show(UsageFixtures.state(q=q),1)
        compose.onNodeWithText("命令行未登录").assertExists()
        compose.onNodeWithText("暂无数据").assertExists()
        compose.onNodeWithText("Codex 数据更新时间未知").assertExists()
    }
}
private fun Modifier.clickableTest(action:()->Unit) = this.then(Modifier.clickable(onClick=action))
