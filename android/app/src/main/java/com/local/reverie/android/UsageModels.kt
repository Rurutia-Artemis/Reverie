package com.local.reverie.android

import kotlinx.serialization.Serializable
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.*

@Serializable data class QuotaCard(
    val id: String, val provider: String, val title: String, val kind: String,
    val colors: List<String>, val used: Double? = null, val windowMinutes: Double? = null,
    val resetsAt: Double? = null, val amount: Double? = null, val unit: String? = null,
) {
    val remaining get() = if (kind == "percent") used?.let { (100 - it).coerceIn(0.0, 100.0) } else null
    val isRing get() = kind != "balance"
    fun expectedRemaining(now: Double): Double? = if (kind == "percent" && windowMinutes != null && windowMinutes > 0 && resetsAt != null && resetsAt > now)
        ((resetsAt - now) / 60 / windowMinutes).coerceIn(0.0, 1.0) * 100 else null
    fun fast(now: Double) = expectedRemaining(now)?.let { it - (remaining ?: 100.0) > 5 } ?: false
}
@Serializable data class Quota(
    val status: String, val cards: List<QuotaCard>, val reason: String? = null,
    val updatedMinutes: Int? = null, val updatedAt: Double? = null,
    val providerUpdatedAt: Map<String, Double> = emptyMap(), val staleAfter: Double = 900.0,
    val stale: Map<String, Int> = emptyMap(), val problems: Map<String, String> = emptyMap(),
    val plans: Map<String, String> = emptyMap(), val showUsed: Boolean = false, val now: Double = 0.0,
) {
    fun validate() {
        require(status in listOf("ok", "unavailable"))
        require(listOfNotNull(now, updatedAt, staleAfter).all(Double::isFinite) && staleAfter > 0)
        require(providerUpdatedAt.values.all(Double::isFinite))
        require(cards.size <= 6 && cards.map { it.id }.distinct().size == cards.size)
        require(cards.groupBy { it.provider }.values.all { it.size <= 4 })
        cards.forEach {
            require(it.provider in listOf("Claude", "Codex") && it.kind in listOf("percent", "balance", "missing"))
            require(validPair(it.colors))
            require(listOfNotNull(it.used, it.windowMinutes, it.resetsAt, it.amount).all(Double::isFinite))
            if (it.kind == "percent") require(it.used != null && it.used in 0.0..100.0)
            if (it.kind == "balance") require(it.amount != null && it.unit != null)
        }
    }
}
@Serializable data class CostModel(val id: String, val name: String, val usd: Double, val tokens: Long, val colors: List<String>)
@Serializable data class CostProvider(val name: String, val models: List<CostModel>, val daily: List<Double>, val total: Double)
@Serializable data class Cost(
    val providers: List<CostProvider>, val period: String, val days: List<Int>, val dayLabels: List<String>,
    val scanning: Boolean, val now: Double, val updatedMinutes: Int? = null, val updatedAt: Double? = null,
) {
    fun validate() {
        require(period in listOf("week", "month") && providers.size <= 2)
        require(days.size == dayLabels.size && days.size <= 31 && days.zipWithNext().all { (a,b) -> a < b })
        require(listOfNotNull(now, updatedAt).all(Double::isFinite))
        require(providers.map { it.name }.distinct().size == providers.size)
        providers.forEach { p ->
            require(p.name in listOf("Claude", "Codex") && p.models.size <= 4 && p.daily.size == days.size)
            require(p.total.isFinite() && p.total >= 0 && p.daily.all { it.isFinite() && it >= 0 })
            require(p.models.map { it.id }.distinct().size == p.models.size)
            p.models.forEach { require(it.usd.isFinite() && it.usd >= 0 && it.tokens >= 0 && validPair(it.colors)) }
        }
    }
}
private fun validPair(colors: List<String>) = colors.size == 2 && colors.all { it.matches(Regex("#[0-9a-fA-F]{8}")) }

/** Same grouping/order/width decisions as QuotaPage.tiles; no Android re-ranking. */
internal data class QuotaColumn(val provider: String, val cards: List<QuotaCard>, val width: Float, val outer: Float? /* null = narrow */)
internal fun quotaColumns(quota: Quota, layout: T.CanvasLayout = T.CanvasLayout(T.width)): List<QuotaColumn> {
    val groups = quota.cards.groupBy { it.provider }.entries.take(2)
    if (groups.isEmpty()) return emptyList()
    if (groups.size == 1) return listOf(QuotaColumn(groups[0].key, groups[0].value.take(4), layout.contentWidth, T.Usage.quotaSingleOuter))
    val big = if (groups[0].value.size >= groups[1].value.size) 0 else 1
    val small = groups[1-big].value.size
    val unequal = small <= 2 && groups[big].value.size > small
    return groups.mapIndexed { i, g -> QuotaColumn(g.key, g.value.take(4), if (unequal) if (i == big) layout.quotaLarge else layout.quotaSmall else layout.costCard,
        if (unequal) if (i == big) layout.quotaOuter else if (g.value.size == 2 && layout.quotaSmall >= T.Wide.quotaSmall) T.Wide.quotaNarrowTwoOuter else null else if (groups.maxOf { it.value.size } <= 2) T.Usage.quotaEqualOuter else T.Usage.quotaDenseOuter) }
}
internal fun ringOrder(cards: List<QuotaCard>) = cards.filter { it.isRing }.sortedBy {
    when { it.id.endsWith(".weekly") -> 0; it.id.endsWith(".fiveHour") -> 9; else -> 5 }
}
internal fun longestCycle(cards: List<QuotaCard>, now: Double) = cards.filter {
    it.kind == "percent" && (it.windowMinutes ?: 0.0) > 0 && (it.resetsAt ?: 0.0) > now
}.maxByOrNull { it.windowMinutes!! }

internal object UsageTime {
    private val tokyo = ZoneId.of("Asia/Tokyo")
    fun ago(minutes: Int): String = when { minutes < 0 -> "未知时间"; minutes < 1 -> "刚刚"; minutes < 60 -> "$minutes 分钟前"; minutes < 2880 -> "${minutes/60} 小时前"; else -> "${minutes/1440} 天前" }
    fun reset(at: Double?, now: Double): String {
        if (at == null) return ""
        if (at <= now) return "已过重置时间"
        val minutes = ((at-now)/60).toInt()
        if (minutes < 720) return String.format(Locale.US, "%d:%02d 后重置", minutes/60, minutes%60)
        val date = Instant.ofEpochSecond(at.toLong()).atZone(tokyo)
        return listOf("周一","周二","周三","周四","周五","周六","周日")[date.dayOfWeek.value-1]+" "+date.format(DateTimeFormatter.ofPattern("HH:mm"))
    }
    fun left(at: Double, now: Double): String {
        val m = (max(0.0,at-now)/60).toInt()
        return when { m >= 1440 -> "${m/1440} 天 ${m%1440/60} 小时"; m >= 60 -> "${m/60} 小时 ${m%60} 分"; else -> "$m 分钟" }
    }
}
internal object Money {
    fun bare(value: Double) = when { value >= 100 -> value.roundToLong().toString(); value >= 10 -> String.format(Locale.US,"%.1f",value); else -> String.format(Locale.US,"%.2f",value) }
    fun text(value: Double) = "$" + bare(value)
    fun tokens(n: Long) = when { n >= 1_000_000_000 -> String.format(Locale.US,"%.2fB",n/1e9); n >= 1_000_000 -> String.format(Locale.US,"%.1fM",n/1e6); n >= 1_000 -> String.format(Locale.US,"%.0fK",n/1e3); else -> n.toString() }
}

/** Latest DailyBars geometry: labels do not participate in bar width measurement. */
internal class DailyGeometry(val count: Int, val width: Float) {
    val many = count > 10
    val gap = if (many) 4f else 12f
    val barWidth = if (many) max(4f,(width-gap*(count-1))/max(1,count)) else 30f
    private val column = if (many) barWidth+gap else (width-gap*(count-1))/max(1,count)+gap
    fun center(i: Int) = if (many) i*column+barWidth/2 else i*column+(column-gap)/2
    fun labelX(i: Int) = if (many) center(i).coerceIn(42f,width-42f) else center(i)
    fun showLabel(i: Int) = !many || i == count-1 || abs(labelX(i)-min(center(count-1),width-42f)) >= 84
}
