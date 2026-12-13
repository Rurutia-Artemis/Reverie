package com.local.reverie.android

import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.*
import org.junit.Assert.*
import org.junit.Test

class UsageTest {
    private fun quotaMessage(q: Quota) = Protocol.json.encodeToJsonElement(q).jsonObject.let { JsonObject(it+mapOf("type" to JsonPrimitive("quota"),"v" to JsonPrimitive(1))).toString() }
    private fun costMessage(c: Cost) = Protocol.json.encodeToJsonElement(c).jsonObject.let { JsonObject(it+mapOf("type" to JsonPrimitive("cost"),"v" to JsonPrimitive(1))).toString() }
    @Test fun quotaFullPayloadIsPreserved() {
        val q=UsageFixtures.quota("stale").copy(updatedAt=123.0,providerUpdatedAt=mapOf("Claude" to 100.0),problems=mapOf("Codex" to "命令行未登录"),showUsed=true)
        val parsed=(Protocol.parse(quotaMessage(q)) as Message.Usage).value
        assertEquals(q,parsed)
        assertEquals(q,DisplayState().reduce(Message.Usage(q),0.0,0.0).quota)
    }
    @Test fun costFullPayloadIsPreservedInReducer() {
        val c=UsageFixtures.cost()
        val parsed=Protocol.parse(costMessage(c)) as Message.Spending
        assertEquals(c,parsed.value);assertEquals(c,DisplayState().reduce(parsed,0.0,0.0).cost)
    }
    @Test fun paceThresholdAndExpiredReset() {
        val c=UsageFixtures.claudeWeek.copy(used=55.0,windowMinutes=100.0,resetsAt=6000.0)
        assertEquals(50.0,c.expectedRemaining(3000.0)!!,0.0001);assertFalse(c.fast(3000.0))
        assertTrue(c.copy(used=55.01).fast(3000.0));assertNull(c.expectedRemaining(6000.0));assertFalse(c.fast(6000.0))
        assertNull(c.copy(windowMinutes=null).expectedRemaining(0.0));assertNull(c.copy(resetsAt=null).expectedRemaining(0.0))
    }
    @Test fun balanceAndMissingDoNotPretendToBePercent() {
        assertNull(UsageFixtures.credits.remaining);assertFalse(UsageFixtures.credits.isRing)
        assertNull(UsageFixtures.codexMissing.remaining);assertTrue(UsageFixtures.codexMissing.isRing)
    }
    @Test fun layoutsMatchMacWidths() {
        assertEquals(listOf(744f,404f),quotaColumns(UsageFixtures.quota()).map { it.width })
        assertEquals(listOf(574f,574f),quotaColumns(UsageFixtures.quota("four")).map { it.width })
        assertEquals(1168f,quotaColumns(UsageFixtures.quota("one")).single().width)
        val reversed=UsageFixtures.quota().let { it.copy(cards=it.cards.sortedBy { c -> if(c.provider=="Codex") 0 else 1 }) }
        assertEquals(listOf(404f,744f),quotaColumns(reversed).map { it.width })
    }
    @Test fun weeklyOutsideFiveHourInsideAndCycleUsesLongestFutureWindow() {
        assertEquals(listOf("claude.weekly","claude.row.fable","claude.fiveHour"),ringOrder(UsageFixtures.quota().cards.filter {it.provider=="Claude"}).map {it.id})
        assertEquals("claude.weekly",longestCycle(UsageFixtures.quota().cards.filter {it.provider=="Claude"},UsageFixtures.now)?.id)
        assertNull(longestCycle(listOf(UsageFixtures.claudeWeek.copy(resetsAt=UsageFixtures.now)),UsageFixtures.now))
    }
    @Test fun thirtyOneAndTwentyEightBarsRemainEqualWidthAndLabelsInside() {
        for(n in listOf(28,31)) {
            val g=DailyGeometry(n,558f)
            assertEquals(558f,g.center(n-1)+g.barWidth/2,0.001f)
            for(i in 0 until n) { assertTrue(g.labelX(i) in 42f..516f);if(i>0) assertEquals(g.barWidth+4,g.center(i)-g.center(i-1),0.001f) }
            assertFalse(g.showLabel(n-2));assertTrue(g.showLabel(n-1));assertEquals(42f,g.labelX(0),0.001f)
        }
    }
    @Test fun weekBarsHaveThirtyPixelWidthAndEvenCenters() {
        val g=DailyGeometry(7,558f);assertEquals(30f,g.barWidth,0f)
        assertEquals(g.center(1)-g.center(0),g.center(6)-g.center(5),0.001f)
        assertTrue((0..6).all(g::showLabel))
    }
    @Test fun macMoneyFormattingAndLargeTokenCount() {
        assertEquals("412",Money.bare(412.3));assertEquals("$96.3",Money.text(96.3));assertEquals("$4.20",Money.text(4.2))
        assertEquals("1.50B",Money.tokens(1_500_000_000));assertEquals("41.2M",Money.tokens(41_200_000));assertEquals("13K",Money.tokens(13000))
    }
    @Test fun providerMoneyUsesProviderColor() {
        val c=UsageFixtures.cost(scale=13.0)
        val claude=c.providers.first()
        assertEquals(claude.models.first().colors.map(T::color),providerMoneyColors(claude,null))
        val a=UsageFixtures.state().appearance
        val idle=claude.copy(models=emptyList(),total=0.0)
        assertEquals(listOf(a.color("text"),a.color("text")),providerMoneyColors(idle,a))
    }
    @Test fun macResetAndAgeText() {
        assertEquals("1:42 后重置",UsageTime.reset(UsageFixtures.claude5.resetsAt,UsageFixtures.now))
        assertEquals("周日 13:00",UsageTime.reset(UsageFixtures.claudeWeek.resetsAt,UsageFixtures.now))
        assertEquals("已过重置时间",UsageTime.reset(0.0,UsageFixtures.now));assertEquals("",UsageTime.reset(null,UsageFixtures.now))
        assertEquals("9 小时前",UsageTime.ago(570));assertEquals("未知时间",UsageTime.ago(-1))
    }
    @Test fun malformedUsageDoesNotReachCanvas() {
        val q=UsageFixtures.quota()
        assertThrows(IllegalArgumentException::class.java) { Protocol.parse(quotaMessage(q.copy(cards=listOf(UsageFixtures.claude5.copy(colors=listOf("#000000FF")))))) }
        assertThrows(IllegalArgumentException::class.java) { Protocol.parse(quotaMessage(q.copy(cards=listOf(UsageFixtures.claude5.copy(kind="pie"))))) }
        assertThrows(IllegalArgumentException::class.java) { Protocol.parse(costMessage(UsageFixtures.cost().copy(days=emptyList()))) }
    }
    @Test fun zeroCostAndEmptyQuotaAreValid() {
        Protocol.parse(quotaMessage(UsageFixtures.quota("empty")))
        Protocol.parse(quotaMessage(UsageFixtures.quota("unavailable")))
        Protocol.parse(costMessage(UsageFixtures.cost().copy(providers=emptyList(),scanning=true)))
        Protocol.parse(costMessage(UsageFixtures.cost().let { it.copy(providers=it.providers.map {p->p.copy(models=emptyList(),total=0.0,daily=p.daily.map {0.0})}) }))
    }
    @Test fun fourRingsStayInsideSmallEqualCards() {
        val q=UsageFixtures.quota().copy(cards=UsageFixtures.quota().cards+UsageFixtures.credits)
        assertEquals(listOf(170f,170f),quotaColumns(q).map {it.outer})
    }
}
