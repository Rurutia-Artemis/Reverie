package com.local.reverie.android

import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import okhttp3.*
import okio.ByteString
import java.net.InetAddress

/** Only protocol-approved LAN addresses; no DNS names from manual input. NSD supplies numeric IPs. */
fun isPrivateAddress(host: String): Boolean = runCatching {
    val plain = host.substringBefore('%').removeSurrounding("[", "]")
    if (!plain.contains(':') && !plain.matches(Regex("[0-9.]+"))) return false
    val b = InetAddress.getByName(plain).address.map { it.toInt() and 255 }
    if (b.size == 4) b[0] == 10 || b[0] == 127 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] in 16..31 || b[0] == 169 && b[1] == 254
    else b.dropLast(1).all { it == 0 } && b.last() == 1 || b[0] == 0xfe && b[1] and 0xc0 == 0x80 || b[0] == 0xfd
}.getOrDefault(false)

data class MacEndpoint(val serviceName: String, val host: String, val port: Int) {
    fun url(): String { require(isPrivateAddress(host) && port in 1..65535); return HttpUrl.Builder().scheme("http").host(if(host.contains('%')) "reverie.local" else host).port(port).addPathSegment("ws").build().toString().replaceFirst("http:", "ws:") }
}
data class SavedMac(val endpoint: MacEndpoint, val token: String)
interface PairingStorage { suspend fun read(): SavedMac?; suspend fun save(mac: SavedMac); suspend fun clear() }
data class ConnectionState(val connected: Boolean = false, val macName: String = "", val error: String? = null, val pairingRequired: Boolean = false, val retrySeconds: Long? = null)

/** All state transitions run on scope's dispatcher; stale socket callbacks are generation-checked. */
class RemoteClient(
    private val storage: PairingStorage, private val scope: CoroutineScope,
    private val deviceName: String, private val http: OkHttpClient = OkHttpClient.Builder().pingInterval(15, java.util.concurrent.TimeUnit.SECONDS).build(),
    private val unix: () -> Double = { System.currentTimeMillis() / 1000.0 },
    private val mono: () -> Double = { System.nanoTime() / 1_000_000_000.0 },
) {
    private val mutableDisplay = MutableStateFlow(DisplayState())
    val display: StateFlow<DisplayState> = mutableDisplay
    private val mutableConnection = MutableStateFlow(ConnectionState())
    val connection: StateFlow<ConnectionState> = mutableConnection
    private var saved: SavedMac? = null
    private var endpoint: MacEndpoint? = null
    private var socket: WebSocket? = null
    private var generation = 0
    private var retry: Job? = null
    private var handshake: Job? = null
    private var desired = true
    private var welcomed = false
    private val backoff = ReconnectBackoff()
    suspend fun restore() {
        val gen=generation
        val previous=storage.read()
        if(gen!=generation) return
        saved = previous; endpoint = saved?.endpoint
        if (saved != null) connect() else mutableConnection.value = ConnectionState(pairingRequired = true)
    }
    fun pair(target: MacEndpoint, code: String) {
        require(code.matches(Regex("[0-9]{6}")))
        desired = true; saved = null; endpoint = target; backoff.reset(); connect(code)
    }
    fun discovered(target: MacEndpoint) {
        if (target.serviceName == endpoint?.serviceName && target != endpoint) {
            endpoint = target
            saved = saved?.copy(endpoint = target)
            if (!mutableConnection.value.connected && saved != null && desired) connect()
        }
    }
    fun reconnect() { if (saved != null) { desired = true; backoff.reset(); connect() } }
    fun disconnect() { desired = false; invalidate(); mutableConnection.value = ConnectionState(macName = mutableConnection.value.macName, error = "已断开") }
    fun forget() { desired = false; invalidate(); saved = null; scope.launch { storage.clear() }; mutableConnection.value = ConnectionState(pairingRequired = true) }
    private fun invalidate() { generation++; retry?.cancel(); handshake?.cancel(); socket?.cancel(); socket = null; welcomed = false }
    private fun connect(code: String? = null) {
        val target = endpoint ?: return
        if (!desired) return
        invalidate()
        val gen = generation
        mutableConnection.value = ConnectionState(macName = target.serviceName)
        val hello = runCatching { Protocol.hello(deviceName, code, if (code == null) saved?.token else null) }.getOrElse {
            mutableConnection.value = ConnectionState(pairingRequired = true); return
        }
        val request = runCatching { Request.Builder().url(target.url()).build() }.getOrElse {
            mutableConnection.value = ConnectionState(error = "Mac 地址无效", pairingRequired = true); return
        }
        // HttpUrl does not retain IPv6 zone identifiers. A private, scoped NSD
        // address is resolved explicitly while the wire Host remains a local name.
        val transport = if(target.host.contains('%')) http.newBuilder().dns { name ->
            if(name == "reverie.local") listOf(InetAddress.getByName(target.host)) else http.dns.lookup(name)
        }.build() else http
        socket = transport.newWebSocket(request, object : WebSocketListener() {
            override fun onOpen(webSocket: WebSocket, response: Response) { scope.launch { if (gen == generation) webSocket.send(hello) else webSocket.cancel() } }
            override fun onMessage(webSocket: WebSocket, text: String) { scope.launch { if (gen == generation) receive(text, gen, target) } }
            override fun onMessage(webSocket: WebSocket, bytes: ByteString) { scope.launch { if (gen == generation) failed(gen, "Mac 发送了非文本消息") } }
            override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { scope.launch { failed(gen, "连接中断") } }
            override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { scope.launch { failed(gen, "连接已关闭") } }
            override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(code, null); scope.launch { failed(gen, "连接已关闭") } }
        })
        handshake = scope.launch { delay(20_000); if (gen == generation && !welcomed) failed(gen, "连接超时") }
    }
    private suspend fun receive(raw: String, gen: Int, target: MacEndpoint) {
        val message = runCatching { Protocol.parse(raw) }.getOrElse { failed(gen, "Mac 协议数据无效"); return }
        when (message) {
            is Message.Accepted -> {
                if (welcomed) { failed(gen, "重复配对响应"); return }
                val token = message.value.token ?: saved?.token
                if (token == null || !token.matches(Regex("[0-9a-f]{64}"))) { failed(gen, "配对响应无效"); return }
                saved = SavedMac(target, token)
                try { storage.save(saved!!) } catch (_: Exception) { desired = false; invalidate(); mutableConnection.value = ConnectionState(error = "无法保存配对，请重试", pairingRequired = true); return }
                if(gen != generation) return
                welcomed = true; handshake?.cancel(); backoff.reset()
                mutableConnection.value = ConnectionState(connected = true, macName = message.value.macName)
            }
            is Message.Rejected -> {
                desired = false; invalidate()
                if (message.reason == "invalidToken") { saved = null; storage.clear() }
                mutableConnection.value = ConnectionState(error = when(message.reason) {
                    "invalidCode" -> "配对码错误，请重新输入"
                    "invalidToken" -> "配对已被撤销，请重新配对"
                    "rateLimited" -> "配对尝试过多，请 5 分钟后重试"
                    else -> "Mac 拒绝了连接，请重新配对"
                }, pairingRequired = true)
            }
            else -> {
                if (!welcomed) { failed(gen, "Mac 尚未完成配对"); return }
                mutableDisplay.value = mutableDisplay.value.reduce(message, unix(), mono())
            }
        }
    }
    private fun failed(gen: Int, reason: String) {
        if (gen != generation) return
        invalidate()
        if (!desired || saved == null) { mutableConnection.value = ConnectionState(error = reason, pairingRequired = saved == null); return }
        val wait = backoff.nextMillis()
        mutableConnection.value = ConnectionState(macName = endpoint?.serviceName.orEmpty(), error = reason, retrySeconds = wait / 1000)
        retry = scope.launch { delay(wait); connect() }
    }
    fun setCostPeriod(period: String) {
        val message = Protocol.setCostPeriod(period)
        if (mutableConnection.value.connected) socket?.send(message)
    }
    fun command(action: String) { if (mutableConnection.value.connected) Protocol.command(mutableDisplay.value.music, action)?.let { socket?.send(it) } }
    fun close() { desired = false; invalidate(); http.dispatcher.executorService.shutdown(); http.connectionPool.evictAll() }
}
