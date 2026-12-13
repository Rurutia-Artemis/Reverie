package com.local.reverie.android

import kotlinx.coroutines.*
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.first
import mockwebserver3.MockResponse
import mockwebserver3.MockWebServer
import okhttp3.*
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.util.concurrent.Executors
import java.util.concurrent.ConcurrentLinkedQueue
import kotlinx.serialization.json.*

private class MemoryPairing : PairingStorage {
    var value: SavedMac? = null
    override suspend fun read()=value
    override suspend fun save(mac:SavedMac) { value=mac }
    override suspend fun clear() { value=null }
}
class RemoteClientTest {
    private val testToken="ab".repeat(32)
    @Test fun pairingPersistsThenTokenReconnectAndCommand() = runBlocking {
        val dispatcher=Executors.newSingleThreadExecutor().asCoroutineDispatcher()
        val scope=CoroutineScope(SupervisorJob()+dispatcher)
        val storage=MemoryPairing()
        val received=Channel<JsonObject>(Channel.UNLIMITED)
        val server=MockWebServer()
        val serverSockets=ConcurrentLinkedQueue<WebSocket>()
        val frames=Protocol.json.parseToJsonElement(File(System.getProperty("reverie.root"),"docs/android/samples/music-playing.json").readText()).jsonArray
        repeat(2) { index -> server.enqueue(MockResponse.Builder().webSocketUpgrade(object:WebSocketListener() {
            override fun onOpen(ws:WebSocket,response:Response) { serverSockets.add(ws) }
            override fun onMessage(ws:WebSocket,text:String) {
                val obj=Protocol.json.parseToJsonElement(text).jsonObject;received.trySend(obj)
                if(obj["type"]?.jsonPrimitive?.content=="hello") {
                    ws.send(if(index==0) """{"type":"welcome","v":1,"macName":"测试 Mac","token":"$testToken"}""" else """{"type":"welcome","v":1,"macName":"测试 Mac"}""")
                    frames.forEach { ws.send(it.toString()) }
                }
            }
        }).build()) }
        server.start()
        val client=RemoteClient(storage,scope,"安卓测试")
        try {
            withContext(dispatcher) { client.pair(MacEndpoint("测试 Mac","127.0.0.1",server.port),"000000") }
            val first=withTimeout(10_000) { received.receive() };assertEquals("000000",first["code"]?.jsonPrimitive?.content)
            withTimeout(10_000) { client.display.first { it.music!=null && it.lyrics.lines.isNotEmpty() } }
            assertEquals(testToken,storage.value?.token)
            withContext(dispatcher) { client.command("next") }
            val command=withTimeout(10_000) { received.receive() };assertEquals("cmd",command["type"]?.jsonPrimitive?.content);assertEquals(client.display.value.music?.trackKey,command["trackKey"]?.jsonPrimitive?.content)
            // Selection must also work without a playing track and return the Mac's new snapshot.
            val idle=client.display.value.music!!.copy(phase="idle",playing=false,trackKey=null)
            val idleFields=Protocol.json.encodeToJsonElement(Music.serializer(),idle).jsonObject
            serverSockets.first().send(buildJsonObject { put("type","music");put("v",1);idleFields.forEach { (k,v)->put(k,v) } }.toString())
            withTimeout(10_000) { client.display.first { it.music?.phase=="idle" } }
            for(period in listOf("month","week")) {
                withContext(dispatcher) { client.setCostPeriod(period) }
                val select=withTimeout(10_000) { received.receive() }
                assertEquals("setCostPeriod",select["action"]?.jsonPrimitive?.content)
                assertEquals(period,select["period"]?.jsonPrimitive?.content)
                assertFalse(select.containsKey("trackKey"))
                val newCost=UsageFixtures.cost(days=if(period=="month") 31 else 7)
                val message=Protocol.json.encodeToJsonElement(Cost.serializer(),newCost).jsonObject
                serverSockets.first().send(buildJsonObject { put("type","cost");put("v",1);message.forEach { (k,v)->put(k,v) } }.toString())
                withTimeout(10_000) { client.display.first { it.cost?.period==period } }
                assertEquals(if(period=="month") 31 else 7,client.display.value.cost?.days?.size)
            }
            serverSockets.first().close(1000,"test reconnect")
            withTimeout(10_000) { client.connection.first { !it.connected } }
            val again=withTimeout(10_000) { received.receive() };assertEquals(testToken,again["token"]?.jsonPrimitive?.content);assertFalse(again.containsKey("code"))
            withTimeout(10_000) { client.connection.first { it.connected } };assertEquals(testToken,storage.value?.token)
            assertEquals("/ws",server.takeRequest().url.encodedPath)
            assertEquals("/ws",server.takeRequest().url.encodedPath)
        } finally { withContext(dispatcher){client.close()};serverSockets.forEach { it.close(1000,null) };server.close();scope.cancel();dispatcher.close() }
    }
    @Test fun revokedTokenClearedAndPairingRequested() = runBlocking {
        val dispatcher=Executors.newSingleThreadExecutor().asCoroutineDispatcher();val scope=CoroutineScope(SupervisorJob()+dispatcher)
        val storage=MemoryPairing();val server=MockWebServer()
        server.enqueue(MockResponse.Builder().webSocketUpgrade(object:WebSocketListener(){ override fun onMessage(ws:WebSocket,text:String){ws.send("""{"type":"reject","v":1,"reason":"invalidToken"}""");ws.close(1000,null)} }).build());server.start()
        storage.value=SavedMac(MacEndpoint("Mac","127.0.0.1",server.port),testToken)
        val client=RemoteClient(storage,scope,"安卓测试")
        try {
            withContext(dispatcher){client.restore()}
            val state=withTimeout(10_000){client.connection.first{it.pairingRequired}}
            assertFalse(state.connected);assertNull(storage.value);assertTrue(state.error!!.contains("撤销"))
        } finally {withContext(dispatcher){client.close()};server.close();scope.cancel();dispatcher.close()}
    }
    @Test fun intentionalDisconnectStopsRetry() = runBlocking {
        val dispatcher=Executors.newSingleThreadExecutor().asCoroutineDispatcher();val scope=CoroutineScope(SupervisorJob()+dispatcher)
        val server=MockWebServer();val storage=MemoryPairing();server.start()
        storage.value=SavedMac(MacEndpoint("Mac","127.0.0.1",server.port),testToken)
        val client=RemoteClient(storage,scope,"安卓测试")
        try { withContext(dispatcher){client.restore();client.disconnect()};delay(1200);assertFalse(client.connection.value.connected);assertNull(client.connection.value.retrySeconds) }
        finally{withContext(dispatcher){client.close()};server.close();scope.cancel();dispatcher.close()}
    }
}
