package com.local.reverie.android

import org.junit.Assert.*
import org.junit.Test
import java.io.File
import kotlinx.serialization.json.*

internal fun sampleState(): DisplayState {
    val frames=Protocol.json.parseToJsonElement(File(System.getProperty("reverie.root"),"docs/android/samples/music-playing.json").readText()).jsonArray
    var state=DisplayState()
    frames.forEach { val msg=Protocol.parse(it.toString());state=state.reduce(msg,1790298000.0,100.0) }
    return state
}
class ProtocolTest {
    @Test fun sampleAllSixStatesParse() { val s=sampleState();assertEquals("海边的第七个夏天",s.music?.title);assertEquals(5,s.lyrics.lines.size);assertEquals(5,s.quota.cards.size);assertEquals("alimama",s.appearance?.fontScheme) }
    @Test fun futureFieldsIgnored() { assertTrue(Protocol.parse("""{"type":"welcome","v":1,"macName":"Mac","extra":123}""") is Message.Accepted) }
    @Test fun nullTokenPreserved() { assertNull((Protocol.parse("""{"type":"welcome","v":1,"macName":"Mac"}""") as Message.Accepted).value.token) }
    @Test fun leadingZeroPairingCode() { assertEquals("000001",Protocol.json.parseToJsonElement(Protocol.hello("安卓",code="000001")).jsonObject["code"]?.jsonPrimitive?.content) }
    @Test fun helloRequiresOneCredential() { assertThrows(IllegalArgumentException::class.java) { Protocol.hello("安卓",code="000001",token="ab".repeat(32)) } }
    @Test fun nonAsciiCodeRejected() { assertThrows(IllegalArgumentException::class.java) { Protocol.hello("安卓",code="１２３４５６") } }
    @Test fun stringVersionRejected() { assertThrows(IllegalArgumentException::class.java) { Protocol.parse("""{"type":"welcome","v":"1","macName":"Mac"}""") } }
    @Test fun versionRejected() { assertThrows(IllegalArgumentException::class.java) { Protocol.parse("""{"type":"welcome","v":2,"macName":"Mac"}""") } }
    @Test fun wrongTypeRejected() { assertThrows(Exception::class.java) { Protocol.parse("""{"type":"welcome","v":1,"macName":false}""") } }
    @Test fun missingFieldRejected() { assertThrows(Exception::class.java) { Protocol.parse("""{"type":"music","v":1}""") } }
    @Test fun costPeriodCommandHasNoTrackIdentity() {
        for(period in listOf("week","month")) {
            val command=Protocol.json.parseToJsonElement(Protocol.setCostPeriod(period)).jsonObject
            assertEquals("cmd",command["type"]?.jsonPrimitive?.content)
            assertEquals(1,command["v"]?.jsonPrimitive?.int)
            assertEquals("setCostPeriod",command["action"]?.jsonPrimitive?.content)
            assertEquals(period,command["period"]?.jsonPrimitive?.content)
            assertFalse(command.containsKey("trackKey"))
        }
    }
    @Test(expected=IllegalArgumentException::class) fun invalidCostPeriodRejected() { Protocol.setCostPeriod("year") }
    @Test fun commandCarriesOpaqueKey() { val m=sampleState().music!!;val c=Protocol.json.parseToJsonElement(Protocol.command(m,"next")!!).jsonObject;assertEquals(m.trackKey,c["trackKey"]?.jsonPrimitive?.content);assertEquals("next",c["action"]?.jsonPrimitive?.content) }
    @Test fun idleAndUnsupportedLikeCannotControl() { val m=sampleState().music!!;assertNull(Protocol.command(m.copy(phase="idle"),"playPause"));assertNull(Protocol.command(m.copy(liked=null),"like"));assertNull(Protocol.command(m.copy(trackKey=""),"next")) }
    @Test fun staleImagesAndLyricsDropped() { val s=sampleState();assertEquals(s,s.reduce(Message.Images(Artwork("old","bad")),0.0,0.0));assertEquals(s,s.reduce(Message.Words(Lyrics("old",listOf(LyricLine(0.0,"旧歌")))),0.0,0.0)) }
    @Test fun trackChangeClearsBothResources() { val s=sampleState().copy(artwork=Artwork(sampleState().music!!.trackKey,"image"));val n=s.reduce(Message.Track(s.music!!.copy(trackKey="new")),0.0,0.0);assertTrue(n.lyrics.lines.isEmpty());assertNull(n.artwork.coverJPEG) }
    @Test fun omittedArtworkClearsSameTrack() { val s=sampleState().copy(artwork=Artwork(sampleState().music!!.trackKey,"image"));assertNull(s.reduce(Message.Images(Artwork(s.music!!.trackKey)),0.0,0.0).artwork.coverJPEG) }
    @Test fun lyricToleranceAndFirstLine() { val l=sampleState().lyrics.lines;assertEquals(0,lyricIndex(l,0.0));assertEquals(2,lyricIndex(l,87.8));assertNull(lyricIndex(emptyList(),4.0)) }
    @Test fun quotaChoosesRemaining() { assertEquals(60.0,sampleState().quota.cards.first {it.id=="claude.weekly"}.remaining!!,0.001) }
    @Test fun rejectsUnsortedLyrics() { assertThrows(IllegalArgumentException::class.java) { Protocol.parse("""{"type":"lyrics","v":1,"lines":[{"t":2,"text":"a"},{"t":1,"text":"b"}]}""") } }
}
class ProgressTest {
    private val m=sampleState().music!!
    @Test fun receiveAccountsForAnchorAge() { val a=ProgressAnchor.receive(m.copy(elapsedAt=100.0),103.0,5.0);assertEquals(97.0,a.elapsed(5.0),0.001) }
    @Test fun advancesByMonotonicTime() { val a=ProgressAnchor.receive(m.copy(elapsedAt=100.0),100.0,5.0);assertEquals(101.0,a.elapsed(12.0),0.001) }
    @Test fun rateApplied() { val a=ProgressAnchor.receive(m.copy(elapsedAt=100.0,playbackRate=2.0),100.0,5.0);assertEquals(104.0,a.elapsed(10.0),0.001) }
    @Test fun pausedDoesNotAdvance() { val a=ProgressAnchor.receive(m.copy(playing=false),9000000000.0,5.0);assertEquals(94.0,a.elapsed(9999.0),0.001) }
    @Test fun durationClamped() { val a=ProgressAnchor.receive(m.copy(elapsedAt=100.0),100.0,5.0);assertEquals(246.0,a.elapsed(999.0),0.001) }
    @Test fun unknownDurationAndNegativeClamp() { assertEquals(0.0,ProgressAnchor.receive(m.copy(elapsed=-5.0,playing=false,duration=0.0),0.0,0.0).elapsed(1.0),0.001);assertEquals(1094.0,ProgressAnchor.receive(m.copy(elapsedAt=0.0,duration=0.0),0.0,0.0).elapsed(1000.0),0.001) }
    @Test fun futureWallAnchorFollowsProtocolAndClampsAtZero() { assertEquals(0.0,ProgressAnchor.receive(m.copy(elapsedAt=200.0),100.0,5.0).elapsed(5.0),0.001) }
}
class BackoffTest {
    @Test fun exponentialWithThirtySecondCap() { val b=ReconnectBackoff();assertEquals(listOf(1000L,2000L,4000L,8000L,16000L,30000L,30000L),List(7){b.nextMillis()}) }
    @Test fun successfulWelcomeResets() { val b=ReconnectBackoff();repeat(8){b.nextMillis()};b.reset();assertEquals(1000L,b.nextMillis()) }
}
class AddressTest {
    @Test fun privateAndLinkLocalAllowed() { listOf("127.0.0.1","192.168.1.8","10.0.0.1","172.31.0.1","169.254.1.1","::1","fe80::1%en0","fd00::1").forEach { assertTrue(it,isPrivateAddress(it)) } }
    @Test fun otherAddressesRejected() { listOf("8.8.8.8","100.64.0.1","172.32.0.1","fc00::1","::","0.0.0.0","example.com").forEach { assertFalse(it,isPrivateAddress(it)) } }
    @Test fun endpointEncodesIPv6() { assertEquals("ws://[::1]:47800/ws",MacEndpoint("Mac","::1",47800).url()) }
}

class CoverTintTest {
    @Test fun normalLuminanceTargetsMatchMac() {
        assertEquals(0.4f,T.overlay("normal",0.5,false),0.0001f)
        assertEquals(0.48f,T.overlay("normal",0.5,true),0.0001f)
    }
    @Test fun strongAndLightTargetsMatchMac() {
        assertEquals(0.24f,T.overlay("strong",0.5,false),0.0001f)
        assertEquals(0.28f,T.overlay("strong",0.5,true),0.0001f)
        assertEquals(0.47f,T.overlay("light",0.5,false),0.0001f)
        assertEquals(0.60f,T.overlay("light",0.5,true),0.0001f)
    }
    @Test fun extremeLuminanceHasFiniteClampedOverlay() {
        for(tint in listOf("light","normal","strong")) for(light in listOf(true,false)) for(lum in listOf(0.0,1.0)) assertTrue(T.overlay(tint,lum,light) in 0f..1f)
    }
    @Test fun rgbaNotArgb() { val c=T.color("#FF375F80");assertEquals(1f,c.red,0.0001f);assertEquals(128/255f,c.alpha,0.0001f) }
}
