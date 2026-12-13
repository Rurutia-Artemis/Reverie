package com.local.reverie.android

import android.graphics.BitmapFactory
import android.util.Base64
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.input.pointer.*
import androidx.compose.ui.layout.*
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.*
import androidx.compose.ui.text.font.*
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.*
import java.time.*
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.*
import kotlinx.coroutines.delay

internal val LocalAppearance = staticCompositionLocalOf<Appearance?> { null }
internal fun Appearance?.color(key: String) = T.color(this?.palette?.colors?.get(key) ?: T.defaultColors.getValue(key))
internal fun Modifier.at(x: Float, y: Float) = offset(x.dp, y.dp)
internal fun Modifier.wh(w: Float, h: Float) = size(w.dp,h.dp)
internal val LocalCanvasLayout = staticCompositionLocalOf { T.CanvasLayout(T.width) }
private val L = T.Layout

/** Physical-pixel virtual canvas, centered with uniform scaling and letterboxing. */
@Composable fun ReverieScreen(
    state: DisplayState, elapsed: Double, now: Double,
    connected: Boolean = true, onCommand: (String) -> Unit = {}, onSettings: () -> Unit = {},
    page: Int = 0, onPage: (Int) -> Unit = {}, lyricsOverride: Boolean? = null,
    onLyrics: (() -> Unit)? = null, onCostPeriod: (String) -> Unit = {},
) {
    var localLyrics by remember(state.appearance?.lyricsMode) { mutableStateOf(state.appearance?.lyricsMode ?: false) }
    val lyricsMode = lyricsOverride ?: localLyrics
    var chromeVisible by remember { mutableStateOf(false) }
    var interaction by remember { mutableIntStateOf(0) }
    var touching by remember { mutableStateOf(false) }
    var selectedPeriod by remember(state.cost?.period) { mutableStateOf(state.cost?.period ?: "week") }
    LaunchedEffect(chromeVisible,interaction,touching) { if(chromeVisible && !touching) { delay(3000);chromeVisible=false } }
    var noLyricsNotice by remember(state.music?.trackKey) { mutableStateOf(false) }
    LaunchedEffect(noLyricsNotice) { if(noLyricsNotice) { delay(2500);noLyricsNotice=false } }
    val toggle = onLyrics ?: { if (state.lyrics.lines.isNotEmpty()) localLyrics = !localLyrics else noLyricsNotice=true }
    CompositionLocalProvider(LocalAppearance provides state.appearance, LocalDensity provides Density(1f,1f)) {
        BoxWithConstraints(Modifier.fillMaxSize()) {
            val canvasWidth = T.canvasWidth(constraints.maxWidth.toFloat(), constraints.maxHeight.toFloat()).roundToInt().toFloat()
            CompositionLocalProvider(LocalCanvasLayout provides T.CanvasLayout(canvasWidth)) {
                Box(Modifier.fillMaxSize().background(state.appearance.color("bg")).clipToBounds()
                            .pointerInput(Unit) {
                                awaitPointerEventScope { while(true) {
                                    val event=awaitPointerEvent(PointerEventPass.Initial)
                                    touching=event.changes.any { it.pressed }
                                    if(event.changes.any { it.pressed || it.previousPressed }) interaction++
                                } }
                            }
                            .pointerInput(Unit) { detectTapGestures { chromeVisible=true;interaction++ } }) {
                    Layout(content = {
                        Box(Modifier.requiredSize(canvasWidth.dp,T.height.dp).testTag("reverie-canvas").pointerInput(page) {
                            var total = 0f
                            detectHorizontalDragGestures(onDragStart = { total = 0f }, onDragEnd = {
                                if (abs(total) > T.Size.hit) onPage((page + if (total < 0) 1 else 2) % 3)
                            }) { change, drag -> change.consume(); total += drag }
                        }) {
                            when(page) {
                                0 -> MusicPage(state,elapsed,now,lyricsMode,toggle,onCommand)
                                1 -> { UsageBackground();QuotaPage(state.quota) }
                                2 -> { UsageBackground();CostPage(state.cost,selectedPeriod) }
                            }
                            Header(now,page,{interaction++;onPage(it)},{interaction++;onSettings()},state.music?.phase=="track",chromeVisible,state.quota,state.cost,selectedPeriod,{interaction++;selectedPeriod=it;onCostPeriod(it)})
                            if(noLyricsNotice) Label("这首歌没有找到歌词",T.Size.meta,Modifier.align(Alignment.BottomCenter).padding(bottom=L.toastBottom.dp).background(Brush.verticalGradient(listOf(state.appearance.color("capsuleTop"),state.appearance.color("capsuleBottom"))),CircleShape).padding(horizontal=L.toastHorizontal.dp,vertical=L.toastVertical.dp))
                            if (!connected) {
                                Box(Modifier.fillMaxSize().background(T.black.copy(alpha = T.Alpha.overlay)))
                                Label("正在连接 Mac…", T.Size.trackArtist, Modifier.align(Alignment.Center), color = T.white)
                            }
                        }
                    }) { measurables, constraints ->
                        val child = measurables.single().measure(Constraints.fixed(canvasWidth.toInt(),T.height.toInt()))
                        val width = constraints.maxWidth; val height = constraints.maxHeight
                        val scale = min(width/canvasWidth,height/T.height)
                        layout(width,height) { child.placeWithLayer((width-child.width)/2,(height-child.height)/2) { scaleX=scale; scaleY=scale } }
                    }
                }
            }
        }
    }
}

@OptIn(ExperimentalTextApi::class)
@Composable internal fun Label(
    text: String, size: Float, modifier: Modifier = Modifier, width: Float? = null,
    color: Color = LocalAppearance.current.color("text"), brush: Brush? = null, shadow: Shadow? = null, bold: Boolean = true,
    align: androidx.compose.ui.text.style.TextAlign? = null, lines: Int = 1, tracking: Float = 0f, minScale: Float = 0.6f, numeric: Boolean = false,
) {
    val a = LocalAppearance.current
    val weight = if (numeric) T.Type.heavy else if (bold) T.Type.bold else T.Type.regular
    val family = if (a?.fontScheme == "alimama") FontFamily(Font(R.font.alimama_fangyuan, weight = FontWeight(weight.roundToInt()),
        variationSettings = FontVariation.Settings(FontVariation.weight((weight + a.fontWeightAdjust.toFloat()*T.Type.adjustStep).roundToInt().coerceIn(T.Type.minWeight,T.Type.maxWeight)), FontVariation.Setting("BEVL", a.fontBevel.toFloat().coerceIn(1f,T.Type.maxBevel))))) else FontFamily.SansSerif
    val style = TextStyle(color=color, fontSize=size.sp, fontFamily=family,
        fontWeight=if(a?.fontScheme=="alimama") FontWeight(weight.roundToInt()) else if (bold) FontWeight.Bold else FontWeight.Normal, fontSynthesis=FontSynthesis.None,
        platformStyle=PlatformTextStyle(includeFontPadding=false), textAlign=align ?: androidx.compose.ui.text.style.TextAlign.Start, letterSpacing=tracking.sp,
        fontFeatureSettings=if(numeric) "tnum" else null, shadow=shadow)
    val measure = rememberTextMeasurer()
    val actualSize = if(width == null || text.isEmpty()) size else {
        var candidate = size
        while(candidate > size*minScale) {
            val result = measure.measure(text, style.copy(fontSize=candidate.sp), maxLines=lines, constraints=Constraints(maxWidth=width.roundToInt()))
            if(!result.hasVisualOverflow) break
            candidate -= 1f
        }
        candidate
    }
    BasicText(text, if(width == null) modifier else modifier.width(width.dp), style.copy(fontSize=actualSize.sp).let { if(brush!=null) it.copy(brush=brush) else it }, maxLines=lines, overflow=TextOverflow.Ellipsis)
}

@Composable private fun MusicPage(state: DisplayState, elapsed: Double, now: Double, lyricsMode: Boolean, toggle: () -> Unit, command: (String) -> Unit) {
    val layout=LocalCanvasLayout.current
    val m = state.music
    val a = state.appearance
    val light = a?.palette?.isLight == true
    val glow = m?.palette?.get("glow")?.let(T::color) ?: T.fixtureGlow
    val glow2 = m?.palette?.get("glow2")?.let(T::color) ?: T.fixtureGlow2
    val artwork = remember(state.artwork.coverJPEG) { decodeImage(state.artwork.coverJPEG) }
    val backdrop = remember(state.artwork.backdropPNG) { decodeImage(state.artwork.backdropPNG) }
    if(m?.phase != "track") {
        Background(null,null,T.neutralGlow,T.neutralGlow2,light,false,idle=true)
        Idle(m, now); return
    }
    Background(backdrop, state.artwork.backdropLuminance, glow, glow2, light, lyricsMode)
    val showLyrics = lyricsMode && state.lyrics.lines.isNotEmpty()
    if(showLyrics) {
        Box(Modifier.at(layout.margin,layout.top).wh(layout.lyricCover,layout.cover).clickable(onClick=toggle)) {
            Cover(artwork,layout.lyricCover,L.lyricRadius,!m.playing)
            Label(m.title,T.Size.lyricsTitle,Modifier.at(0f,layout.lyricCover+L.lyricTitleTop),width=layout.lyricCover,tracking=T.Type.middleTracking)
            Label(m.artist,T.Size.lyricsArtist,Modifier.at(0f,layout.lyricCover+L.lyricTitleTop+T.Size.lyricsTitle+L.lyricArtistTop),width=layout.lyricCover,color=a.color("textOnCover"),bold=false)
        }
        LyricsColumn(state,elapsed,Modifier.at(layout.margin+layout.lyricCover+layout.lyricGap,layout.top+L.lyricTop).wh(layout.lyricWidth,L.lyricHeight))
        Row(Modifier.at(layout.margin,L.bottom).width((layout.width-layout.margin*2).dp), verticalAlignment=Alignment.CenterVertically, horizontalArrangement=Arrangement.spacedBy(L.bottomGap.dp)) {
            Progress(elapsed,m.duration,layout.lyricProgress)
            Spacer(Modifier.weight(1f))
            IconControl("lyrics",L.lyricsButton,L.lyricsIcon,true,toggle,T.accent(glow,light))
            Transport(m,false,command)
            IconControl(if(m.liked==true) "heart.fill" else "heart",L.likeSmall,L.likeSmall*L.likeIconRatio,m.liked!=null,{command("like")},if(m.liked==true) a.color("like") else a.color("text2"))
        }
    } else {
        Box(Modifier.at(layout.margin,layout.top)) { Cover(artwork,layout.cover,L.coverRadius,!m.playing) }
        Column(Modifier.at(layout.margin+layout.cover+layout.gap,layout.top).wh(layout.info,layout.cover)) {
            Column(Modifier.padding(top=L.infoTop.dp).fillMaxWidth().clickable(onClick=toggle),verticalArrangement=Arrangement.spacedBy(L.titleGap.dp)) {
                Label(m.title,T.Size.trackTitle,width=layout.info,lines=2,tracking=T.Type.titleTracking)
                Label(m.artist,T.Size.trackArtist,width=layout.info,color=a.color("textOnCover"),bold=false,lines=if(layout.wide) 1 else 2)
            }
            BoxWithConstraints(Modifier.weight(1f).fillMaxWidth(),contentAlignment=Alignment.CenterStart) {
                val minimum = when(a?.musicMiddle) {
                    "beat" -> L.beatHeight
                    "album" -> T.Size.min+T.Size.middleLine+L.middleSubGap
                    "quota" -> T.Size.middleSub*2+L.middleGap
                    else -> T.Size.middleLine+T.Size.middleSub+L.middleSubGap
                }
                if(maxHeight.value >= minimum+L.middleMinSpace*2) Middle(state,elapsed,now,toggle)
            }
            Progress(elapsed,m.duration,layout.info)
            Row(Modifier.padding(top=L.controlsTop.dp).fillMaxWidth(),verticalAlignment=Alignment.CenterVertically) {
                Box(Modifier.width((if(layout.wide) L.like else L.lyricsButton+layout.lyricsInset).dp)) { IconControl("lyrics",L.lyricsButton,L.lyricsIcon,state.lyrics.lines.isNotEmpty(),toggle, modifier=Modifier.offset(x=layout.lyricsInset.dp)) }
                Spacer(Modifier.weight(1f))
                Transport(m,true,command)
                Spacer(Modifier.weight(1f))
                Box(Modifier.width((L.like+layout.likeInset).dp)) { IconControl(if(m.liked==true) "heart.fill" else "heart",L.like,L.like*L.likeIconRatio,m.liked!=null,{command("like")},if(m.liked==true) a.color("like") else a.color("text2")) }
            }
        }
    }
}
private fun decodeImage(base64: String?): ImageBitmap? = runCatching { base64?.let { Base64.decode(it,Base64.DEFAULT) }?.let { BitmapFactory.decodeByteArray(it,0,it.size) }?.asImageBitmap() }.getOrNull()

@Composable private fun Background(image: ImageBitmap?, luminance: Double?, glow: Color, glow2: Color, light: Boolean, lyrics: Boolean, idle: Boolean=false) {
    val a = LocalAppearance.current
    Box(Modifier.fillMaxSize().background(a.color("bg"))) {
        if(image != null && luminance != null) {
            Image(image,null,Modifier.fillMaxSize(),contentScale=ContentScale.Crop,filterQuality=FilterQuality.High)
            val tint = a?.coverTint ?: "normal"
            val mix = when(tint) { "light"->0f; "strong"->T.Effect.tintStrong; else->T.Effect.tintNormal } * if(light) 1f else T.Effect.tintDarkScale
            Box(Modifier.fillMaxSize().background(lerp(if(light) T.white else T.black,glow,mix).copy(alpha=T.overlay(tint,luminance,light))))
            if(!light) Canvas(Modifier.fillMaxSize()) { drawRect(Brush.verticalGradient(listOf(Color.Transparent,T.black.copy(alpha=T.Alpha.bottom)),startY=size.height/2)) }
        } else Canvas(Modifier.fillMaxSize()) {
            val center = if(idle) Offset(size.width*T.Effect.idleGlow,size.height*T.Effect.idleGlow) else if(lyrics) Offset(size.width*T.Effect.lyricsGlowX,size.height*T.Effect.lyricsGlowY) else Offset(size.width*T.Effect.glowX,size.height*T.Effect.glowY)
            val intensity = a?.palette?.albumGlow?.toFloat() ?: 1f
            drawRect(Brush.radialGradient(listOf(glow.copy(alpha=T.Alpha.glow*intensity),glow.copy(alpha=T.Alpha.glowEdge*intensity),Color.Transparent),center,T.Effect.glowRadius))
            drawRect(Brush.radialGradient(listOf(glow2.copy(alpha=T.Alpha.glowCool*intensity),Color.Transparent),center-Offset(size.width*T.Effect.coolX,size.height*T.Effect.coolY),T.Effect.coolRadius))
            drawRect(Brush.verticalGradient(listOf(Color.Transparent,a.color("bottomShade")),startY=size.height/2))
        }
    }
}
@Composable private fun Cover(image: ImageBitmap?, side: Float, radius: Float, dimmed: Boolean) {
    val a = LocalAppearance.current
    Box(Modifier.wh(side,side).shadow(T.Effect.shadow.dp,RoundedCornerShape(radius.dp),ambientColor=T.black.copy(alpha=T.Effect.shadowOpacity),spotColor=T.black.copy(alpha=T.Effect.shadowOpacity)).clip(RoundedCornerShape(radius.dp)).background(Brush.verticalGradient(listOf(a.color("panelTop"),a.color("panelBottom")))).border(L.border.dp,a.color("ink").copy(alpha=T.Alpha.border),RoundedCornerShape(radius.dp)),contentAlignment=Alignment.Center) {
        if(image!=null) Image(image,null,Modifier.fillMaxSize(),contentScale=ContentScale.Crop,filterQuality=FilterQuality.High)
        else Symbol("note",side*L.fallbackNoteRatio,a.color("ink").copy(alpha=T.Alpha.note))
        if(dimmed) Box(Modifier.fillMaxSize().background(T.black.copy(alpha=T.Alpha.coverDim)))
    }
}
@Composable private fun Progress(elapsed: Double, duration: Double, width: Float) {
    val a = LocalAppearance.current
    val knob=L.progress+L.knobExtra
    val fraction=if(duration>0) (elapsed/duration).coerceIn(0.0,1.0).toFloat() else 0f
    Column(Modifier.width(width.dp).testTag("music-progress"),verticalArrangement=Arrangement.spacedBy(L.progressTextGap.dp)) {
        Canvas(Modifier.wh(width,knob)) {
            val y=(knob-L.progress)/2
            drawRoundRect(a.color("ink").copy(alpha=T.Alpha.progressTrack*(a?.palette?.inkScale?.toFloat()?:1f)),Offset(0f,y),Size(width,L.progress),androidx.compose.ui.geometry.CornerRadius(L.progress))
            drawRoundRect(a.color("playFill").copy(alpha=T.Alpha.progressFill),Offset(0f,y),Size(max(L.progress,width*fraction),L.progress),androidx.compose.ui.geometry.CornerRadius(L.progress))
            drawCircle(T.white,knob/2,Offset(width*fraction,knob/2))
        }
        Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween) {
            Label(formatTime(elapsed),T.Size.meta,color=a.color("textOnCover"),bold=false,numeric=true)
            Label("-"+formatTime(max(0.0,duration-elapsed)),T.Size.meta,color=a.color("textOnCover"),bold=false,numeric=true)
        }
    }
}
private fun formatTime(t:Double) = "${max(0,t.toInt())/60}:${(max(0,t.toInt())%60).toString().padStart(2,'0')}"
@Composable private fun Transport(m: Music,large: Boolean,command: (String)->Unit) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    val side=if(large) L.transport else L.transportSmall
    val play=if(large) L.play else L.playSmall
    val icon=if(large) L.transportIcon else L.transportIconSmall
    Row(horizontalArrangement=Arrangement.spacedBy((if(large) layout.transportGap else layout.transportGapSmall).dp),verticalAlignment=Alignment.CenterVertically) {
        IconControl("prev",side,icon,m.controllable,{command("prev")})
        val glow=m.palette["glow"]?.let(T::color)?:a.color("playIcon")
        val tint=if(a?.palette?.isLight==true) a.color("playIcon") else lerp(glow,T.black,T.Effect.deep)
        IconControl(if(m.playing) "pause" else "play",play,play*L.playIconRatio,m.controllable,{command("playPause")},tint,Modifier.background(a.color("playFill"),CircleShape))
        IconControl("next",side,icon,m.controllable,{command("next")})
    }
}
@Composable internal fun IconControl(symbol: String,side: Float,icon: Float,enabled: Boolean=true,action: ()->Unit,tint: Color=LocalAppearance.current.color("text"),modifier: Modifier=Modifier) {
    val description=when(symbol) { "prev"->"上一首"; "next"->"下一首"; "play"->"播放"; "pause"->"暂停"; "lyrics"->"歌词"; "heart", "heart.fill"->"喜欢"; "gear"->"连接设置"; else->symbol }
    Box(modifier.wh(side,side).clip(CircleShape).clickable(enabled=enabled,onClick=action).semantics { contentDescription=description; role=Role.Button }.alpha(if(enabled) 1f else T.Alpha.unsupported),contentAlignment=Alignment.Center) { Symbol(symbol,icon,tint) }
}
/** Local vector shapes replace SF Symbols, whose outlines are not available on Android. */
@Composable private fun Symbol(kind: String,side: Float,color: Color) {
    Canvas(Modifier.wh(side,side)) {
        scale(size.width,size.height,pivot=Offset.Zero) {
            fun triangle(x: Float,y: Float,w: Float,h: Float) { drawPath(Path().apply { moveTo(x,y);lineTo(x+w,y+h/2);lineTo(x,y+h);close() },color) }
            when(kind) {
                "pause"->{ drawRoundRect(color,Offset(0.2f,0.1f),Size(0.2f,0.8f),androidx.compose.ui.geometry.CornerRadius(0.03f));drawRoundRect(color,Offset(0.6f,0.1f),Size(0.2f,0.8f),androidx.compose.ui.geometry.CornerRadius(0.03f)) }
                "play"->triangle(0.18f+L.playOffset,0.06f,0.72f,0.88f)
                "next"->{ triangle(0.04f,0.15f,0.44f,0.7f);triangle(0.48f,0.15f,0.44f,0.7f) }
                "prev"->withTransform({rotate(180f,Offset(0.5f,0.5f))}) { triangle(0.04f,0.15f,0.44f,0.7f);triangle(0.48f,0.15f,0.44f,0.7f) }
                "heart","heart.fill"->{ val p=Path().apply { moveTo(0.5f,0.9f);cubicTo(-0.25f,0.4f,0.07f,-0.12f,0.5f,0.23f);cubicTo(0.93f,-0.12f,1.25f,0.4f,0.5f,0.9f);close() };drawPath(p,color,style=if(kind.endsWith("fill")) Fill else Stroke(0.065f)) }
                "lyrics"->{ for(y in listOf(0.24f,0.48f,0.72f)) drawLine(color,Offset(0.18f,y),Offset(0.9f,y),0.075f,StrokeCap.Round);drawLine(color,Offset(0.02f,0.24f),Offset(0.02f,0.72f),0.06f) }
                "gear"->{drawCircle(color,0.34f,Offset(0.5f,0.5f),style=Stroke(0.14f));for(i in 0..7) { rotate(i*45f,Offset(0.5f,0.5f)) { drawRect(color,Offset(0.42f,0.03f),Size(0.16f,0.2f)) } };drawCircle(color,0.12f,Offset(0.5f,0.5f)) }
                else->{drawLine(color,Offset(0.65f,0.12f),Offset(0.65f,0.73f),0.08f);drawLine(color,Offset(0.65f,0.12f),Offset(0.92f,0.22f),0.12f);drawOval(color,Offset(0.23f,0.63f),Size(0.44f,0.3f))}
            }
        }
    }
}

@Composable private fun Middle(state: DisplayState,elapsed: Double,now: Double,toggle:()->Unit) {
    val layout=LocalCanvasLayout.current
    val m=state.music?:return
    val a=state.appearance
    val mode=a?.musicMiddle?:"none"
    if(mode=="none") return
    val c=m.palette["progressStart"]?.let(T::color)?:a.color("text")
    val accent=T.accent(c,a?.palette?.isLight==true)
    when(mode) {
        "beat" -> Canvas(Modifier.wh(layout.info,L.beatHeight)) {
            val end=m.palette["accent2"]?.let(T::color)?.let{T.accent(it,a?.palette?.isLight==true)}?:lerp(accent,if(a?.palette?.isLight==true) T.black else T.white,T.Effect.singleColorMix)
            val w=(size.width-L.beatGap*(layout.beatBars-1))/layout.beatBars
            val t=now-978307200.0
            val brush=Brush.horizontalGradient(listOf(accent,end))
            repeat(layout.beatBars) { i -> val d=i.toDouble();val wave=if(m.playing) 0.25+0.75*abs(sin(t*(1.3+0.17*(d%5))+d*0.9)*cos(t*0.7+d*0.35)) else 0.1
                val h=L.beatBase+L.beatWave*wave.toFloat()
                drawRoundRect(brush,Offset(i*(w+L.beatGap),(size.height-h)/2),Size(w,h),androidx.compose.ui.geometry.CornerRadius(w/2),alpha=if(a?.palette?.isLight==true) (0.6+0.4*wave).toFloat() else (0.4+0.55*wave).toFloat()) }
        }
        "quota" -> {
            val rows=state.quota.cards.filter { it.remaining!=null }.groupBy { it.provider }.values.mapNotNull { it.minByOrNull { c->c.remaining?:100.0 } }
            Column(verticalArrangement=Arrangement.spacedBy(L.middleGap.dp)) { rows.forEach { row ->
                Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(L.quotaGap.dp)) {
                    Label(row.provider,T.Size.middleSub,width=L.quotaProvider)
                    Label(row.title,T.Size.min,width=L.quotaTitle,color=a.color("textOnCover"),bold=false)
                    val colors=row.colors.map(T::color)
                    Box(Modifier.width((layout.info-L.quotaProvider-L.quotaTitle-L.quotaValue-L.quotaGap*3).dp).height(L.quotaBar.dp).clip(CircleShape).background(a.color("ink").copy(alpha=T.Alpha.border))) {
                        Box(Modifier.fillMaxHeight().fillMaxWidth(((row.remaining?:0.0)/100).toFloat()).background(Brush.horizontalGradient(colors)))
                    }
                    Label("${(row.remaining?:0.0).roundToInt()}%",T.Size.middleSub,width=L.quotaValue,color=colors.first(),numeric=true)
                }
            } }
        }
        else -> {
            val line=state.lyrics.lines.getOrNull(lyricIndex(state.lyrics.lines,elapsed)?:0)
            val album=mode=="album" || line==null
            if(album && m.album.isEmpty()) return
            val idx=lyricIndex(state.lyrics.lines,elapsed)?:0
            val primary=if(album) listOfNotNull("专辑",m.albumYear?.toString(),m.trackNo?.let{"第 $it 首"}).joinToString(" · ") else line!!.text
            val secondary=if(album) m.album else if(a?.lyricsTranslation==true && line?.tr!=null) line.tr else state.lyrics.lines.getOrNull(idx+1)?.text
            Row(Modifier.fillMaxWidth().then(if(mode=="lyrics") Modifier.clickable(onClick=toggle) else Modifier),horizontalArrangement=Arrangement.spacedBy(L.middleInset.dp)) {
                Box(Modifier.width(L.middleStroke.dp).height((if(album) T.Size.min+T.Size.middleLine+L.middleSubGap else T.Size.middleLine+T.Size.middleSub+L.middleSubGap).dp).background(accent,CircleShape))
                Column(verticalArrangement=Arrangement.spacedBy(L.middleSubGap.dp)) {
                    Label(primary,if(album) T.Size.min else T.Size.middleLine,width=layout.info-L.middleStroke-L.middleInset,color=if(album) a.color("textOnCover") else a.color("text"),bold=!album,tracking=if(album) 0f else T.Type.middleTracking)
                    if(secondary!=null) Label(secondary,if(album) T.Size.middleLine else T.Size.middleSub,width=layout.info-L.middleStroke-L.middleInset,color=if(album) a.color("text") else if(a?.lyricsTranslation==true) a.color("textOnCover") else a.color("text").copy(alpha=T.Alpha.lyricNext),bold=album)
                }
            }
        }
    }
}
@Composable private fun LyricsColumn(state: DisplayState,elapsed: Double,modifier: Modifier) {
    val layout=LocalCanvasLayout.current
    val a=state.appearance
    val idx=lyricIndex(state.lyrics.lines,elapsed)?:0
    val tr=if(a?.lyricsTranslation==true) state.lyrics.lines.getOrNull(idx)?.tr else null
    Column(modifier,verticalArrangement=Arrangement.Center) {
        for(d in -2..2) {
            val line=state.lyrics.lines.getOrNull(idx+d)
            val height=if(d==0) if(tr==null) L.lyricCurrentHeight else L.lyricTranslatedHeight else L.lyricOtherHeight
            Column(Modifier.requiredHeight(height.dp).testTag("lyric-line-$d"),verticalArrangement=Arrangement.Center) {
                Label(line?.text.orEmpty(),if(d==0) T.Size.lyricCurrent else T.Size.lyricOther,width=layout.lyricWidth,color=if(d==0) a.color("text") else a.color("text").copy(alpha=if(abs(d)==1) T.Alpha.lyricNear else T.Alpha.lyricFar),bold=d==0,tracking=if(d==0) T.Type.lyricTracking else 0f)
                if(d==0 && tr!=null) { Spacer(Modifier.height(L.lyricTranslationGap.dp));Label(tr,T.Size.lyricTranslation,width=layout.lyricWidth,color=a.color("text2"),bold=false) }
            }
        }
    }
}
@Composable private fun Idle(m: Music?,now: Double) {
    val a=LocalAppearance.current
    val date=Instant.ofEpochMilli((now*1000).toLong()).atZone(ZoneId.of("Asia/Tokyo"))
    Column(Modifier.fillMaxSize(),horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.Center) {
        Label(date.format(DateTimeFormatter.ofPattern("HH:mm")),T.Size.idleClock,numeric=true)
        Label(macDate(date),T.Size.idleDate,Modifier.padding(top=L.idleDateTop.dp),color=a.color("text2"),bold=false)
        Row(Modifier.padding(top=L.idleHintTop.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(L.idleHintGap.dp)) {
            Symbol("note",L.noteIcon,a.color("text2"))
            Label(if(m?.phase=="otherApp") "${m.otherAppName.orEmpty()} 正在播放" else "在网易云音乐或 Apple Music 播放后显示",T.Size.artist,color=a.color("text").copy(alpha=T.Effect.idleHintOpacity),bold=false)
        }
        if(m?.phase=="otherApp") Label("副屏只显示允许的播放来源，可在设置里更改",T.Size.meta,Modifier.padding(top=L.idleNoteTop.dp),color=a.color("text3"),bold=false)
    }
}
@Composable private fun Header(now: Double,page: Int,onPage:(Int)->Unit,onSettings:()->Unit,track: Boolean,chromeVisible: Boolean,quota: Quota,cost: Cost?,selectedPeriod: String,onPeriod:(String)->Unit) {
    val layout=LocalCanvasLayout.current
    val a=LocalAppearance.current
    val date=Instant.ofEpochMilli((now*1000).toLong()).atZone(ZoneId.of("Asia/Tokyo"))
    // Header content and revealed controls are separate layers, as on Mac. Long
    // update messages never squeeze the fixed page-switch capsule out of bounds.
    Box(Modifier.at(layout.margin,L.headerTop).wh(layout.width-layout.margin*2,L.headerHeight)) {
        Box(Modifier.align(Alignment.CenterStart)) {
            when {
                page==1 -> QuotaHeader(quota)
                page==2 -> CostHeader(cost?.takeIf { it.period==selectedPeriod },selectedPeriod,onPeriod)
                track -> Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(L.headerClockGap.dp)) {
                    Label(date.format(DateTimeFormatter.ofPattern("HH:mm")),T.Size.clock,numeric=true)
                    Label(macDate(date),T.Size.clockDate,color=a.color("textOnCover"),bold=false)
                }
                else -> Label("音乐",T.Size.pageTitle)
            }
        }
        if(chromeVisible) Row(Modifier.align(Alignment.CenterEnd).testTag("page-switch").background(Brush.verticalGradient(listOf(a.color("capsuleTop"),a.color("capsuleBottom"))),CircleShape).border(1.dp,Brush.verticalGradient(listOf(a.ink(0.14f),a.ink(0.03f))),CircleShape).padding(L.headerPadding.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(L.tabGap.dp)) {
            listOf("音乐","额度","消费").forEachIndexed { i,name ->
                Label(name,T.Size.meta,Modifier.testTag("page-$i").background(if(page==i) a.ink(0.14f) else Color.Transparent,CircleShape).clickable { onPage(i) }.padding(horizontal=L.tabPadding.dp,vertical=L.tabVertical.dp),color=a.color(if(page==i) "text" else "text2"),bold=page==i)
            }
            IconControl("gear",L.gear,L.icon,action=onSettings,tint=a.color("text2"))
        }
    }
}

private fun macDate(date: ZonedDateTime) = date.format(DateTimeFormatter.ofPattern("M月d日"))+" "+listOf("周一","周二","周三","周四","周五","周六","周日")[date.dayOfWeek.value-1]
