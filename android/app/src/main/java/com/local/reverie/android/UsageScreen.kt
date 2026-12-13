package com.local.reverie.android

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.unit.dp
import java.util.Locale
import kotlin.math.*

/** Layouts and visual constants ported from Mac QuotaPage / CostPage / Components. */
@Composable internal fun UsageBackground() {
    val layout=LocalCanvasLayout.current
    val a = LocalAppearance.current
    Canvas(Modifier.fillMaxSize()) {
        drawRect(a.color("bg"))
        drawRect(Brush.radialGradient(listOf(Color(0xFFFF6A3D).copy(alpha=a?.palette?.glowWarm?.toFloat()?:0.14f),Color.Transparent),Offset(layout.width*0.22f,T.height*0.45f),560f))
        drawRect(Brush.radialGradient(listOf(Color(0xFF2F7BFF).copy(alpha=a?.palette?.glowCool?.toFloat()?:0.14f),Color.Transparent),Offset(layout.width*0.80f,T.height*0.45f),480f))
    }
}
internal fun Appearance?.ink(alpha: Float) = color("ink").copy(alpha=alpha*(this?.palette?.inkScale?.toFloat()?:1f))
internal fun numberBrush(colors: List<Color>, a: Appearance?) = Brush.verticalGradient(if(a?.palette?.isLight==true) listOf(colors[0],colors[0]) else colors.reversed())

@Composable internal fun UsagePanel(modifier: Modifier, stale: Boolean=false, content: @Composable BoxScope.()->Unit) {
    val a = LocalAppearance.current
    val matrix = remember(stale) { ColorMatrix().apply { setToSaturation(if(stale) 0.35f else 1f) } }
    Box(modifier.graphicsLayer {
        alpha=if(stale) 0.8f else 1f
        colorFilter=if(stale) ColorFilter.colorMatrix(matrix) else null
    }.shadow(18.dp,RoundedCornerShape(32.dp),ambientColor=Color.Black.copy(alpha=a?.palette?.panelShadow?.toFloat()?:0f),spotColor=Color.Black.copy(alpha=a?.palette?.panelShadow?.toFloat()?:0f))
        .background(Brush.verticalGradient(listOf(a.color("panelTop"),a.color("panelBottom"))),RoundedCornerShape(32.dp))
        .border(1.dp,Brush.verticalGradient(listOf(a.ink(0.13f),a.ink(0.03f))),RoundedCornerShape(32.dp)),content=content)
}

@Composable internal fun QuotaHeader(quota: Quota) {
    val a=LocalAppearance.current
    Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(16.dp)) {
        Label("额度",T.Size.pageTitle)
        quota.updatedMinutes?.let { Label("更新于 "+UsageTime.ago(it),T.Size.meta,color=a.color("text2"),bold=false) }
        quota.stale.entries.sortedByDescending { it.value }.firstOrNull()?.let { (p,m) ->
            Row(Modifier.padding(start=8.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(8.dp)) {
                Box(Modifier.size(10.dp).background(a.color("warn"),CircleShape))
                Label(if(m<0) "$p 数据更新时间未知" else "$p 数据停在 "+UsageTime.ago(m),T.Size.meta,color=a.color("warn"),bold=false)
            }
        }
    }
}
@Composable internal fun UsageMessage(text: String, unavailable: Boolean=false, symbol: String?=null) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    Column(Modifier.fillMaxSize(),horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.Center) {
        Canvas(Modifier.size(44.dp)) {
            if(symbol=="hourglass") {
                drawLine(a.color("text2"),Offset(10f,3f),Offset(34f,3f),3f,StrokeCap.Round)
                drawLine(a.color("text2"),Offset(10f,41f),Offset(34f,41f),3f,StrokeCap.Round)
                drawPath(Path().apply {moveTo(12f,5f);lineTo(12f,12f);lineTo(30f,32f);lineTo(30f,39f);lineTo(14f,39f);lineTo(14f,32f);lineTo(32f,12f);lineTo(32f,5f)},a.color("text2"),style=Stroke(3f))
            } else if(symbol=="document") {
                drawRoundRect(a.color("text2"),Offset(5f,2f),Size(27f,37f),CornerRadius(3f),style=Stroke(3f))
                for(y in listOf(12f,19f,26f)) drawLine(a.color("text2"),Offset(11f,y),Offset(25f,y),2f)
                drawCircle(a.color("text2"),8f,Offset(30f,30f),style=Stroke(3f));drawLine(a.color("text2"),Offset(36f,36f),Offset(43f,43f),3f,StrokeCap.Round)
            } else if(unavailable) {
                drawCircle(a.color("text2"),20f,style=Stroke(3f));drawLine(a.color("text2"),Offset(22f,10f),Offset(22f,24f),3f,StrokeCap.Round);drawCircle(a.color("text2"),2f,Offset(22f,32f))
            } else for(i in 0..2) { val y=10f+i*12f;drawLine(a.color("text2"),Offset(4f,y),Offset(40f,y),3f,StrokeCap.Round);drawCircle(a.color("text2"),4f,Offset(if(i==1) 28f else 16f,y)) }
        }
        Spacer(Modifier.height(18.dp))
        Label(text,T.Size.artist,width=layout.contentWidth,color=a.color("text").copy(alpha=0.85f),bold=false,lines=3,align=androidx.compose.ui.text.style.TextAlign.Center)
    }
}
@Composable internal fun QuotaPage(quota: Quota) {
    val layout=LocalCanvasLayout.current
    when {
        quota.status=="unavailable" -> UsageMessage(quota.reason?:"正在读取额度…",true)
        quota.cards.isEmpty() -> UsageMessage("在设置里选择要显示的额度")
        else -> Row(Modifier.at(layout.margin,T.Usage.top),horizontalArrangement=Arrangement.spacedBy(T.Usage.gap.dp),verticalAlignment=Alignment.Top) {
            quotaColumns(quota,layout).forEach { column ->
                Column(Modifier.width(column.width.dp),verticalArrangement=Arrangement.spacedBy(40.dp)) {
                    ProviderTile(column,quota)
                    CycleBar(column.cards,quota.now)
                }
            }
        }
    }
}
@Composable private fun PlanBadge(text: String, provider: String) {
    val colors=if(provider=="Claude") listOf(Color(0xFFFF5A36),Color(0xFFFF9A6E)) else listOf(Color(0xFF2F7BFF),Color(0xFF64D2FF))
    val c=colors[1];val lum=0.2126*c.red+0.7152*c.green+0.0722*c.blue
    Label(text,T.Size.planBadge,Modifier.softGlow(colors[0],0.35f,8f).background(Brush.linearGradient(colors.reversed()),CircleShape).padding(horizontal=16.dp,vertical=5.dp),color=if(lum>0.6) Color(0xFF111114) else Color.White,numeric=true)
}
@Composable private fun ProviderTile(column: QuotaColumn, quota: Quota) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    val cards=column.cards
    val hero=column.outer==null && cards.size==1 && cards[0].isRing
    val stale=quota.stale[column.provider]
    UsagePanel(Modifier.wh(column.width,T.Usage.cardHeight).testTag("quota-tile-${column.provider}"),stale!=null) {
        Column(Modifier.fillMaxSize().padding(28.dp)) {
            Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(12.dp)) {
                Label(column.provider,T.Size.provider,numeric=true,tracking=-1.2f)
                quota.plans[column.provider]?.let { PlanBadge(it,column.provider) }
                val note=quota.problems[column.provider]?:stale?.let { if(it<0) "更新时间未知" else "数据停在 "+UsageTime.ago(it) }?:if(hero && !layout.wide) cards[0].title else null
                if(note!=null) { Spacer(Modifier.weight(1f));Label(note,T.Size.meta,Modifier.weight(1f,fill=false),color=a.color(if(stale!=null || quota.problems.containsKey(column.provider)) "warn" else "text2"),bold=false) }
            }
            if(column.outer!=null) {
                val outer=column.outer
                Row(Modifier.weight(1f).fillMaxWidth().padding(top=12.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(24.dp)) {
                    if(cards.any { it.isRing }) Rings(cards,outer,if(outer>=260) 28f else if(outer>=220) 26f else 20f,if(outer>=260) 66f else if(outer>=220) 58f else 44f,outer+28,quota)
                    Column(Modifier.widthIn(max=T.Usage.quotaLegendMax.dp).weight(1f,fill=false).testTag("quota-legends-${column.provider}"),verticalArrangement=Arrangement.spacedBy(if(cards.size>3) 8.dp else 18.dp)) {
                        cards.forEach { LegendRow(it,quota,outer<260 || cards.size>3) }
                    }
                }
            } else if(hero) {
                if(layout.wide && column.width>=T.Wide.quotaSmall) Row(Modifier.weight(1f).fillMaxWidth().padding(top=12.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(24.dp,Alignment.CenterHorizontally)) {
                    QuotaHero(cards[0],quota)
                    Column(Modifier.width(layout.quotaHeroLegend.dp).testTag("quota-hero-legend"),verticalArrangement=Arrangement.spacedBy(12.dp)) {
                        Label(cards[0].title,T.Size.name,width=layout.quotaHeroLegend)
                        Label(UsageTime.reset(cards[0].resetsAt,quota.now),T.Size.meta,width=layout.quotaHeroLegend,color=a.color("text2"),bold=false)
                        if(cards[0].fast(quota.now)) FastBadge()
                    }
                } else Box(Modifier.weight(1f).fillMaxWidth().padding(top=12.dp),contentAlignment=Alignment.Center) { QuotaHero(cards[0],quota) }
            } else {
                if(cards.any { it.isRing }) Box(Modifier.fillMaxWidth().padding(top=10.dp),contentAlignment=Alignment.Center) { Rings(cards,160f,26f,62f,176f,quota) }
                Column(Modifier.padding(top=12.dp),verticalArrangement=Arrangement.spacedBy(10.dp)) { cards.forEach { LegendRow(it,quota,true) } }
            }
        }
    }
}
@Composable private fun Rings(cards: List<QuotaCard>,outer: Float,line: Float,step: Float,side: Float,quota: Quota) {
    Box(Modifier.wh(side,side).testTag("quota-rings-${cards.first().provider}"),contentAlignment=Alignment.Center) { ringOrder(cards).forEachIndexed { i,c -> QuotaRing(c,outer-i*step,line,quota) } }
}
/** T-A4 aligns with current Mac: the pace dot is no longer drawn. */
@Composable private fun QuotaRing(card: QuotaCard, diameter: Float,line: Float,quota: Quota) {
    val colors=card.colors.map(T::color);val a=LocalAppearance.current
    Canvas(Modifier.wh(diameter+line,diameter+line)) {
        val r=diameter/2;val center=Offset(size.width/2,size.height/2)
        if(card.remaining==null) drawCircle(colors[0].copy(alpha=0.35f),r,center,style=Stroke(3f,cap=StrokeCap.Round,pathEffect=PathEffect.dashPathEffect(floatArrayOf(4f,10f))))
        else {
            val fraction=((if(quota.showUsed) card.used else card.remaining)?:0.0).toFloat()/100
            val arc=360*max(0.001f,fraction)
            drawCircle(colors[0].copy(alpha=if(a?.palette?.isLight==true) 0.26f else 0.16f),r,center,style=Stroke(line))
            // Rotate the sweep so its first color is at 12 o'clock, just like SwiftUI.
            rotate(-90f,center) {
                val brush=Brush.sweepGradient(0f to colors[0],max(0.001f,fraction) to colors[1],1f to colors[1],center=center)
                glowArc(colors[0],0f,arc,center,r,line,10f,0.45f)
                drawArc(brush,0f,arc,false,center-Offset(r,r),Size(diameter,diameter),style=Stroke(line,cap=StrokeCap.Round))
            }
            val angle=Math.toRadians((-90+360*fraction).toDouble())
            drawCircle(colors[1],line/2,center+Offset(r*cos(angle).toFloat(),r*sin(angle).toFloat()))
        }
    }
}
private fun DrawScope.glowArc(color: Color,start: Float,sweep: Float,center: Offset,radius: Float,line: Float,blur: Float,alpha: Float) {
    drawIntoCanvas { canvas ->
        val paint=android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
            this.color=color.copy(alpha=alpha).toArgb();style=android.graphics.Paint.Style.STROKE;strokeWidth=line
            strokeCap=android.graphics.Paint.Cap.ROUND;maskFilter=android.graphics.BlurMaskFilter(blur,android.graphics.BlurMaskFilter.Blur.NORMAL)
        }
        canvas.nativeCanvas.drawArc(center.x-radius,center.y-radius,center.x+radius,center.y+radius,start,sweep,false,paint)
    }
}
@Composable private fun QuotaHero(card: QuotaCard,quota: Quota) {
    val layout=LocalCanvasLayout.current
    val colors=card.colors.map(T::color)
    Box(Modifier.wh(layout.quotaHeroSide,layout.quotaHeroSide),contentAlignment=Alignment.Center) {
        QuotaRing(card,layout.quotaHeroDiameter,layout.quotaHeroLine,quota)
        val value=if(quota.showUsed) card.used else card.remaining
        if(value==null) Label("暂无数据",T.Size.meta,color=LocalAppearance.current.color("text3"),bold=false)
        else Percent(value,colors,112f,38f,Modifier.width(212.dp))
    }
}
@Composable private fun Percent(value: Double,colors: List<Color>,size: Float,unit: Float,modifier: Modifier=Modifier) {
    val a=LocalAppearance.current
    Row(modifier,verticalAlignment=Alignment.Bottom,horizontalArrangement=Arrangement.Center) {
        Label(value.roundToInt().toString(),size,numeric=true,brush=numberBrush(colors,a),tracking=-1.2f)
        Label("%",unit,Modifier.padding(start=2.dp,bottom=(size*0.12f).dp),numeric=true,color=(if(a?.palette?.isLight==true) colors[0] else colors[1]).copy(alpha=0.8f))
    }
}
@Composable private fun FastBadge() = Label("偏快",T.Size.meta,Modifier.background(Color(0xFFFFC04D),CircleShape).padding(horizontal=12.dp,vertical=1.dp),color=Color(0xFF1A1206))
@Composable private fun ResetRow(card: QuotaCard,now: Double) {
    val a=LocalAppearance.current
    Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(10.dp),verticalAlignment=Alignment.CenterVertically) {
        Box(Modifier.weight(1f,fill=false)) { androidx.compose.foundation.layout.BoxWithConstraints {
            Label(UsageTime.reset(card.resetsAt,now),T.Size.meta,width=maxWidth.value,color=a.color("text2"),bold=false,minScale=0.7f)
        } }
        if(card.fast(now)) FastBadge()
    }
}
@Composable private fun LegendRow(card: QuotaCard,quota: Quota,compact: Boolean) {
    val a=LocalAppearance.current;val colors=card.colors.map(T::color)
    val height=if(compact) 80f else 88f
    Row(Modifier.fillMaxWidth().height(height.dp),horizontalArrangement=Arrangement.spacedBy(16.dp),verticalAlignment=Alignment.CenterVertically) {
        Box(Modifier.width(8.dp).height((if(card.kind=="percent" && compact) 78f else height-if(card.kind=="percent") 0f else 16f).dp).background(if(card.kind=="missing") Brush.verticalGradient(listOf(colors[0].copy(alpha=0.35f),colors[0].copy(alpha=0.35f))) else Brush.verticalGradient(colors),CircleShape))
        when(card.kind) {
            "missing" -> Column(Modifier.weight(1f),verticalArrangement=Arrangement.spacedBy(2.dp)) {
                Label(card.title,if(compact) 30f else 34f,color=a.color("text2"))
                Label("暂无数据",24f,color=a.color("text3"),bold=false)
            }
            "balance" -> {
                Column(Modifier.weight(1f),verticalArrangement=Arrangement.spacedBy(2.dp)) {
                    Label(card.title,if(compact) 30f else 34f)
                    Label(card.unit.orEmpty(),24f,color=a.color("text2"),bold=false)
                }
                val amount=card.amount?:0.0
                Label(if(amount==amount.roundToLong().toDouble()) amount.roundToLong().toString() else String.format(Locale.US,"%.1f",amount),if(compact) 64f else 76f,numeric=true,brush=numberBrush(colors,a))
            }
            else -> {
                val value=(if(quota.showUsed) card.used else card.remaining)?:0.0
                if(compact) Column(Modifier.weight(1f),verticalArrangement=Arrangement.spacedBy(2.dp)) {
                    Row(Modifier.fillMaxWidth().height(58.dp),verticalAlignment=Alignment.Bottom) {
                        BoxWithConstraints(Modifier.weight(1f).padding(bottom=6.dp)) { Label(card.title,30f,width=maxWidth.value,minScale=0.8f) }
                        Spacer(Modifier.width(8.dp));Percent(value,colors,64f,28f)
                    }
                    ResetRow(card,quota.now)
                } else {
                    Column(Modifier.weight(1f),verticalArrangement=Arrangement.spacedBy(6.dp)) {
                        BoxWithConstraints { Label(card.title,34f,width=maxWidth.value,minScale=0.75f) }
                        ResetRow(card,quota.now)
                    }
                    Percent(value,colors,76f,28f)
                }
            }
        }
    }
}
@Composable private fun CycleBar(cards: List<QuotaCard>,now: Double) {
    val c=longestCycle(cards,now)?:return
    val a=LocalAppearance.current;val colors=c.colors.map(T::color)
    val elapsed=(1-(c.resetsAt!!-now)/(c.windowMinutes!!*60)).coerceIn(0.0,1.0).toFloat()
    val soon=elapsed>=0.85
    Column(Modifier.fillMaxWidth().testTag("cycle-${c.provider}"),verticalArrangement=Arrangement.spacedBy(14.dp)) {
        Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(10.dp)) {
            Label(when(c.windowMinutes) { in 9000.0..12000.0 -> "本周已过"; in 240.0..360.0 -> "这 5 小时已过"; else -> "本周期已过" },24f)
            Label("${(elapsed*100).roundToInt()}%",24f,numeric=true,brush=numberBrush(colors,a))
            Spacer(Modifier.weight(1f))
            Label((if(soon) "快重置了 · " else "")+"还剩 "+UsageTime.left(c.resetsAt,now),24f,color=a.color(if(soon) "warn" else "text2"),bold=false)
        }
        BoxWithConstraints(Modifier.fillMaxWidth().height(22.dp).background(a.ink(0.10f),CircleShape)) {
            Box(Modifier.width(max(12f,maxWidth.value*elapsed).dp).fillMaxHeight().softGlow(colors[0],0.45f,8f).background(Brush.horizontalGradient(colors),CircleShape))
        }
    }
}

@Composable internal fun CostHeader(cost: Cost?,selected: String,onPeriod: (String)->Unit) {
    val a=LocalAppearance.current
    Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(18.dp)) {
        Label("消费",46f)
        Row(Modifier.background(Brush.verticalGradient(listOf(a.color("capsuleTop"),a.color("capsuleBottom"))),CircleShape).border(1.dp,Brush.verticalGradient(listOf(a.ink(0.14f),a.ink(0.03f))),CircleShape).padding(4.dp),horizontalArrangement=Arrangement.spacedBy(4.dp)) {
            listOf("week" to "7 天","month" to "本月").forEach { (period,title) ->
                Label(title,24f,Modifier.testTag("period-$period").background(if(selected==period) a.ink(0.14f) else Color.Transparent,CircleShape).clickable { onPeriod(period) }.padding(horizontal=18.dp,vertical=6.dp),color=a.color(if(selected==period) "text" else "text2"),bold=selected==period)
            }
        }
        Label("按 API 价格折算",24f,color=a.color("text2"),bold=false)
        cost?.updatedMinutes?.let { Label("· 更新于 "+UsageTime.ago(it),24f,color=a.color("text2"),bold=false) }
    }
}
@Composable internal fun CostPage(cost: Cost?,selected: String) {
    val layout=LocalCanvasLayout.current
    if(cost==null || cost.period!=selected) {
        UsageMessage(if(cost==null) "正在等待 Mac 的消费数据…" else "正在等待 Mac 的${if(selected=="week") "7 天" else "本月"}消费数据…")
    } else if(cost.providers.isEmpty()) {
        UsageMessage(if(cost.scanning) "正在统计本机的使用记录，第一次要几十秒…" else "本机没有找到 Claude Code 或 Codex 的使用记录",symbol=if(cost.scanning) "hourglass" else "document")
    } else Row(Modifier.at(layout.margin,T.Usage.top),horizontalArrangement=Arrangement.spacedBy(T.Usage.gap.dp)) {
        cost.providers.take(2).forEach { provider ->
            Column(Modifier.width(layout.costCard.dp),verticalArrangement=Arrangement.spacedBy(26.dp)) {
                CostTile(provider)
                DailyBars(provider.daily,cost.dayLabels,provider.models.firstOrNull()?.colors?.map(T::color)?:listOf(Color(0xFF8E8E93),Color(0xFFC7C7CC)),Modifier.padding(horizontal=layout.barsInset.dp))
            }
        }
    }
}
@Composable private fun CostTile(provider: CostProvider) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    UsagePanel(Modifier.wh(layout.costCard,T.Usage.costCardHeight).testTag("cost-tile-${provider.name}")) {
        Column(Modifier.fillMaxSize().padding(horizontal=24.dp,vertical=28.dp)) {
            Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween,verticalAlignment=Alignment.CenterVertically) {
                Label(provider.name,32f,numeric=true,tracking=-1.2f)
                Label(if(provider.models.isEmpty()) "这段时间没用" else "${provider.models.size} 个模型",24f,color=a.color("text2"),bold=false)
            }
            Row(Modifier.weight(1f).fillMaxWidth().padding(top=10.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(24.dp)) {
                CostDonut(provider)
                Column(Modifier.weight(1f),verticalArrangement=Arrangement.spacedBy(10.dp)) { provider.models.forEach { CostLegend(it,provider.total) } }
            }
        }
    }
}
@Composable private fun CostDonut(provider: CostProvider) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    Box(Modifier.wh(layout.costDonut,layout.costDonut),contentAlignment=Alignment.Center) {
        Canvas(Modifier.size(layout.costDonutCanvas.dp)) {
            val center=Offset(size.width/2,size.height/2)
            drawCircle(a.ink(0.06f),layout.costRingRadius,center,style=Stroke(24f))
            var start=0f;val gap=if(provider.models.size>1) 0.012f else 0f
            provider.models.forEach { m ->
                val fraction=(m.usd/max(provider.total,0.0001)).toFloat()
                val from=start+gap/2;val to=max(from+0.001f,start+fraction-gap/2)
                val colors=m.colors.map(T::color)
                glowArc(colors[0],-90+360*from,360*(to-from),center,layout.costRingRadius,24f,8f,0.35f)
                rotate(-90f,center) {
                    drawArc(Brush.verticalGradient(colors.reversed(),startY=center.y-layout.costRingRadius,endY=center.y+layout.costRingRadius),360*from,360*(to-from),false,center-Offset(layout.costRingRadius,layout.costRingRadius),Size(layout.costRingRadius*2,layout.costRingRadius*2),style=Stroke(24f,cap=StrokeCap.Butt))
                }
                start+=fraction
            }
        }
        Label(Money.bare(provider.total),72f,width=150f,numeric=true,brush=providerMoneyBrush(provider,a),minScale=0.55f,tracking=-1.2f,align=androidx.compose.ui.text.style.TextAlign.Center)
    }
}
/** 来源金额用这家自己的颜色（Claude 橙、Codex 蓝、Antigravity 紫，取第一名模型的色）；没用时主文字色。 */
internal fun providerMoneyColors(provider: CostProvider,a: Appearance?): List<Color> =
    provider.models.firstOrNull()?.colors?.map(T::color)?.takeIf { provider.total>0 && it.size>=2 } ?: listOf(a.color("text"),a.color("text"))
internal fun providerMoneyBrush(provider: CostProvider,a: Appearance?) = numberBrush(providerMoneyColors(provider,a),a)
@Composable private fun CostLegend(model: CostModel,total: Double) {
    val a=LocalAppearance.current;val colors=model.colors.map(T::color)
    Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(14.dp),verticalAlignment=Alignment.CenterVertically) {
        Box(Modifier.wh(8f,60f).background(Brush.verticalGradient(colors),CircleShape))
        Column(Modifier.weight(1f)) {
            BoxWithConstraints { Label(model.name,30f,width=maxWidth.value,minScale=0.8f) }
            Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.Bottom,horizontalArrangement=Arrangement.spacedBy(6.dp)) {
                BoxWithConstraints(Modifier.weight(1f)) { Label("${if(total>0) (model.usd/total*100).roundToInt() else 0}% · ${Money.tokens(model.tokens)}",24f,width=maxWidth.value,minScale=0.8f,color=a.color("text2"),bold=false) }
                Label(Money.text(model.usd),36f,numeric=true,brush=numberBrush(colors,a))
            }
        }
    }
}
@Composable internal fun DailyBars(values: List<Double>,labels: List<String>,colors: List<Color>,modifier: Modifier=Modifier) {
    val a=LocalAppearance.current
    BoxWithConstraints(modifier.fillMaxWidth().height(130.dp).testTag("daily-bars")) {
        val w=maxWidth.value;val n=max(values.size,1);val g=DailyGeometry(n,w)
        val top=max(values.maxOrNull()?:1.0,0.0001)
        Box(Modifier.fillMaxWidth().height(28.dp),contentAlignment=Alignment.CenterEnd) { Label(Money.text(values.lastOrNull()?:0.0),24f,numeric=true) }
        Canvas(Modifier.at(0f,36f).wh(w,56f)) {
            values.forEachIndexed { i,v ->
                val h=max(5f,(56*v/top).toFloat());val left=g.center(i)-g.barWidth/2
                val path=Path().apply { addRoundRect(RoundRect(left,56-h,left+g.barWidth,56f,topLeftCornerRadius=CornerRadius(if(g.many) 4f else 7f),topRightCornerRadius=CornerRadius(if(g.many) 4f else 7f),bottomLeftCornerRadius=CornerRadius(2f),bottomRightCornerRadius=CornerRadius(2f))) }
                if(i==n-1) drawIntoCanvas { canvas ->
                    canvas.nativeCanvas.drawPath(path.asAndroidPath(),android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply { color=colors[0].copy(alpha=0.45f).toArgb();maskFilter=android.graphics.BlurMaskFilter(8f,android.graphics.BlurMaskFilter.Blur.NORMAL) })
                }
                drawPath(path,Brush.verticalGradient(colors.reversed(),startY=56-h,endY=56f),alpha=if(i==n-1) 1f else 0.42f)
            }
        }
        labels.take(n).forEachIndexed { i,label -> if(label.isNotEmpty() && g.showLabel(i)) {
            val x=g.labelX(i)
            Box(Modifier.at(x-42f,100f).wh(84f,30f),contentAlignment=when { !g.many->Alignment.Center; x<=42f->Alignment.CenterStart; x>=w-42f->Alignment.CenterEnd; else->Alignment.Center }) {
                Label(label,24f,color=a.color(if(i==n-1) "text" else "text3"),bold=i==n-1)
            }
        } }
    }
}

private fun Modifier.softGlow(color: Color,alpha: Float,blur: Float) = drawBehind {
    drawIntoCanvas { canvas ->
        canvas.nativeCanvas.drawRoundRect(0f,0f,size.width,size.height,size.height/2,size.height/2,android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG).apply {
            this.color=color.copy(alpha=alpha).toArgb();maskFilter=android.graphics.BlurMaskFilter(blur,android.graphics.BlurMaskFilter.Blur.NORMAL)
        })
    }
}
