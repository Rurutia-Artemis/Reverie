package com.local.reverie.android

import androidx.compose.foundation.layout.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.toPixelMap
import org.junit.Assert.assertTrue
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.unit.dp
import com.github.takahirom.roborazzi.captureRoboImage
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
class UsageScreenshotTest {
    @get:Rule val compose=createComposeRule()
    private fun capture(name: String,state: DisplayState,page: Int) {
        compose.setContent { Box(Modifier.requiredSize(1280.dp,720.dp)) { ReverieScreen(state,94.0,UsageFixtures.now,page=page) } }
        compose.waitForIdle()
        // A dark page must retain readable heading text when a Label has no brush.
        if(state.appearance?.palette?.isLight!=true) {
            val pixels=compose.onNodeWithTag("reverie-canvas").captureToImage().toPixelMap()
            var bright=0
            for(y in 24 until 80) for(x in 56 until 145) if(pixels[x,y].red>0.7f && pixels[x,y].green>0.7f && pixels[x,y].blue>0.7f) bright++
            assertTrue("Page heading lost its palette color",bright>500)
        }
        compose.onNodeWithTag("reverie-canvas").captureRoboImage(File(System.getProperty("reverie.shots"),"T-A3-$name.png").absolutePath)
    }
    @Test fun quotaDesignDark() = capture("quota-design-dark",UsageFixtures.state(),1)
    @Test fun quotaDesignLight() = capture("quota-design-light",UsageFixtures.state(light=true),1)
    @Test fun quotaTwo() = capture("quota-two",UsageFixtures.state(q=UsageFixtures.quota("two")),1)
    @Test fun quotaOne() = capture("quota-one",UsageFixtures.state(q=UsageFixtures.quota("one")),1)
    @Test fun quotaHero() = capture("quota-hero",UsageFixtures.state(q=UsageFixtures.quota("hero")),1)
    @Test fun quotaStale() = capture("quota-stale",UsageFixtures.state(q=UsageFixtures.quota("stale")),1)
    @Test fun quotaEmpty() = capture("quota-empty",UsageFixtures.state(q=UsageFixtures.quota("empty")),1)
    @Test fun quotaUnavailable() = capture("quota-unavailable",UsageFixtures.state(q=UsageFixtures.quota("unavailable")),1)
    @Test fun quotaMissing() = capture("quota-missing",UsageFixtures.state(q=UsageFixtures.quota("missing")),1)
    @Test fun quotaFourAndBalance() = capture("quota-four-balance",UsageFixtures.state(q=UsageFixtures.quota("four")),1)
    @Test fun quotaBusy() = capture("quota-busy",UsageFixtures.state(q=UsageFixtures.quota("busy")),1)
    @Test fun costWeek() = capture("cost-week",UsageFixtures.state(),2)
    @Test fun costMonth28() = capture("cost-month-28",UsageFixtures.state(c=UsageFixtures.cost(days=28)),2)
    @Test fun costMonth31() = capture("cost-month-31",UsageFixtures.state(c=UsageFixtures.cost(days=31)),2)
    @Test fun costLarge() = capture("cost-large",UsageFixtures.state(c=UsageFixtures.cost(scale=13.0)),2)
    @Test fun costLargeLight() = capture("cost-large-light",UsageFixtures.state(c=UsageFixtures.cost(scale=13.0),light=true),2)
}
