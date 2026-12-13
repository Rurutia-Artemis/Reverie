package com.local.reverie.android

import androidx.compose.foundation.layout.*
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createComposeRule
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk=[36],qualifiers="w1600dp-h720dp-land-mdpi",manifest=Config.NONE)
class CanvasLayoutTest {
    @get:Rule val compose=createComposeRule()
    @Test @Config(qualifiers="w800dp-h360dp-land-xhdpi") fun physicalAspectRatioIgnoresAndroidDensity() {
        compose.setContent { ReverieScreen(UsageFixtures.state(),94.0,UsageFixtures.now) }
        val bounds=compose.onNodeWithTag("reverie-canvas").fetchSemanticsNode().boundsInRoot
        assertEquals(1600f,bounds.width,0.1f);assertEquals(720f,bounds.height,0.1f)
        assertEquals(720f,compose.onNodeWithTag("music-progress").fetchSemanticsNode().boundsInRoot.left,0.1f)
    }
    @Test @Config(qualifiers="w2400dp-h1080dp-land-mdpi") fun s20DefaultResolutionScalesTwentyByNineCanvas() {
        compose.setContent { ReverieScreen(UsageFixtures.state(),94.0,UsageFixtures.now) }
        val bounds=compose.onNodeWithTag("reverie-canvas").fetchSemanticsNode().boundsInRoot
        assertEquals(2400f,bounds.width,0.1f);assertEquals(1080f,bounds.height,0.1f)
        assertEquals(1080f,compose.onNodeWithTag("music-progress").fetchSemanticsNode().boundsInRoot.left,0.1f)
    }
    @Test @Config(qualifiers="w1280dp-h960dp-land-mdpi") fun squarerScreenKeepsStandardCanvasCentered() {
        compose.setContent { ReverieScreen(UsageFixtures.state(),94.0,UsageFixtures.now) }
        val bounds=compose.onNodeWithTag("reverie-canvas").fetchSemanticsNode().boundsInRoot
        assertEquals(1280f,bounds.width,0.1f);assertEquals(720f,bounds.height,0.1f);assertEquals(120f,bounds.top,0.1f)
    }
    @Test @Config(qualifiers="w1440dp-h720dp-land-mdpi") fun intermediateRatioKeepsTransportInsideInfoColumn() {
        compose.setContent { ReverieScreen(UsageFixtures.state(),94.0,UsageFixtures.now) }
        val canvas=compose.onNodeWithTag("reverie-canvas").fetchSemanticsNode().boundsInRoot
        val progress=compose.onNodeWithTag("music-progress").fetchSemanticsNode().boundsInRoot
        assertEquals(1440f,canvas.width,0.1f)
        for(action in listOf("上一首","暂停","下一首","歌词","喜欢")) {
            val control=compose.onNodeWithContentDescription(action).fetchSemanticsNode().boundsInRoot
            if(action in listOf("上一首","暂停","下一首")) assertTrue(control.left>=progress.left && control.right<=progress.right)
            assertTrue(control.left>=canvas.left && control.right<=canvas.right)
            assertTrue(control.bottom<=canvas.bottom)
        }
    }
}
