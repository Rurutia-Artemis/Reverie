package com.local.reverie.android

/** Deterministic port of app/Sources/Fixtures/Fixtures.swift, not real usage. */
internal object UsageFixtures {
    const val now=1790298000.0
    private val warm=listOf(listOf("#FF5A36FF","#FF9A6EFF"),listOf("#FF9500FF","#FFC862FF"),listOf("#E0785AFF","#F4B299FF"),listOf("#FF2D6FFF","#FF7AA2FF"))
    private val cool=listOf(listOf("#2F7BFFFF","#64D2FFFF"),listOf("#5E5CE6FF","#A5A3FFFF"),listOf("#1FCF94FF","#7CF2C8FF"),listOf("#14B8C8FF","#7EE8F0FF"))
    private fun pct(id: String,p: String,title: String,used: Double,window: Double,reset: Double,colors: List<String>) = QuotaCard(id,p,title,"percent",colors,used,window,now+reset*60)
    val claude5=pct("claude.fiveHour","Claude","5 小时",25.0,300.0,102.0,warm[1])
    val claudeWeek=pct("claude.weekly","Claude","每周",40.0,10080.0,3060.0,warm[0])
    val fable=pct("claude.row.fable","Claude","Fable 每周",78.0,10080.0,3060.0,warm[3])
    val codexWeek=pct("codex.weekly","Codex","每周",31.0,10080.0,5230.0,cool[0])
    val codexMissing=QuotaCard("codex.fiveHour","Codex","5 小时","missing",listOf("#1FCF94FF","#7CF2C8FF"))
    val credits=QuotaCard("codex.credits","Codex","Credits","balance",listOf("#E8B64CFF","#F7D98AFF"),amount=0.0,unit="credits")
    fun quota(scene: String="design"): Quota {
        val q=Quota("ok",listOf(claude5,claudeWeek,fable,codexWeek,codexMissing),updatedMinutes=2,now=now,plans=mapOf("Claude" to "Max 20x","Codex" to "Pro"))
        return when(scene) {
            "two" -> q.copy(cards=listOf(claude5,claudeWeek))
            "one" -> q.copy(cards=listOf(claudeWeek))
            "hero" -> q.copy(cards=listOf(claude5,claudeWeek,fable,codexWeek))
            "stale" -> q.copy(stale=mapOf("Claude" to 570))
            "empty" -> q.copy(cards=emptyList())
            "unavailable" -> q.copy(status="unavailable",cards=emptyList(),reason="Claude Code 命令行没有登录，在终端运行 claude auth login\nCodex 额度暂时没取到，稍后自动重试")
            "missing" -> q.copy(cards=listOf(claude5,codexMissing),problems=mapOf("Codex" to "命令行未登录"))
            "four" -> q.copy(cards=listOf(claude5,claudeWeek,codexWeek,credits))
            "busy" -> q.copy(cards=listOf(claude5.copy(used=71.0,resetsAt=now+91*60),claudeWeek.copy(used=13.0,resetsAt=now+9900*60),fable.copy(used=20.0,resetsAt=now+9900*60),codexWeek.copy(used=5.0,resetsAt=now+9840*60)))
            else -> q
        }
    }
    fun cost(days: Int=7,scale: Double=1.0): Cost {
        fun models(ids: List<String>,names: List<String>,usd: List<Double>,tokens: List<Long>,colors: List<List<String>>) = ids.indices.map { i -> CostModel(ids[i],names[i],usd[i]*scale,tokens[i],colors[i]) }
        val a=models(listOf("opus55","sonnet5","opus5","fable51"),listOf("Opus 5.5","Sonnet 5","Opus 5","Fable 5.1"),listOf(186.4,92.7,78.3,54.9),listOf(41200000,58900000,21600000,12400000),warm)
        val b=models(listOf("astra","luna56","luna6","other"),listOf("GPT-6 Astra","GPT-5.6 Luna","GPT-6 Luna","其他"),listOf(61.2,17.8,10.4,6.9),listOf(24300000,9100000,5200000,3800000),cool)
        fun daily(base: List<Double>): List<Double> = if(days==7) base.map { it*scale } else List(days) { (base[it%7])*scale }
        val dateKeys=if(days==7) (20260919..20260925).toList() else List(days) { (if(days==28) 20260201 else 20260101)+it }
        val labels=if(days==7) listOf("周六","周日","周一","周二","周三","周四","今天") else List(days) { i -> when { i==days-1->"今天"; i==0 || (i+1)%5==0 -> "${i+1} 日"; else -> "" } }
        // Monthly daily samples preserve the same model shares and total; they
        // are geometry fixtures, not a claimed additional Mac built-in scene.
        fun normalize(values: List<Double>,total: Double) = if(days==7) values else values.map { it/values.sum()*total }
        return Cost(listOf(CostProvider("Claude",a,normalize(daily(listOf(48.0,61.0,52.0,70.0,66.0,74.0,41.3)),a.sumOf { it.usd }),a.sumOf { it.usd }),CostProvider("Codex",b,normalize(daily(listOf(9.0,16.0,12.0,18.0,14.0,17.0,10.3)),b.sumOf { it.usd }),b.sumOf { it.usd })),if(days==7) "week" else "month",dateKeys,labels,false,now,2)
    }
    fun state(q: Quota=quota(),c: Cost=cost(),light: Boolean=false): DisplayState {
        val base=sampleState()
        return base.copy(quota=q,cost=c,appearance=base.appearance!!.let { if(light) it.copy(palette=lightPalette(it.palette)) else it })
    }
}
