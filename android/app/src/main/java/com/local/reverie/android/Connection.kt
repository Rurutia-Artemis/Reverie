package com.local.reverie.android

import android.content.Context
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import androidx.datastore.preferences.core.*
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.flow.first

private val Context.pairingDataStore by preferencesDataStore(name = "reverie_pairing")
class DataStorePairing(context: Context) : PairingStorage {
    private val data = context.applicationContext.pairingDataStore
    private val name = stringPreferencesKey("service_name")
    private val host = stringPreferencesKey("host")
    private val port = intPreferencesKey("port")
    private val token = stringPreferencesKey("token")
    override suspend fun read(): SavedMac? = data.data.first().let { p ->
        val h = p[host] ?: return@let null
        val t = p[token] ?: return@let null
        val n = p[name] ?: return@let null
        val po = p[port] ?: return@let null
        if (isPrivateAddress(h) && po in 1..65535 && t.matches(Regex("[0-9a-f]{64}"))) SavedMac(MacEndpoint(n, h, po), t) else null
    }
    override suspend fun save(mac: SavedMac) { data.edit { it[name] = mac.endpoint.serviceName; it[host] = mac.endpoint.host; it[port] = mac.endpoint.port; it[token] = mac.token } }
    override suspend fun clear() { data.edit { it.clear() } }
}

/** Legacy resolve is serialized because Android NSD permits only one in-flight resolve. */
@Suppress("DEPRECATION")
class MacDiscovery(context: Context, private val found: (MacEndpoint) -> Unit, private val lost: (String) -> Unit, private val error: (String) -> Unit) {
    private val nsd = context.getSystemService(NsdManager::class.java)
    private val handler = android.os.Handler(android.os.Looper.getMainLooper())
    private val pending = ArrayDeque<NsdServiceInfo>()
    private var resolving = false
    private var running = false
    private var closed = false
    private val listener = object : NsdManager.DiscoveryListener {
        override fun onDiscoveryStarted(type: String) { running = true }
        override fun onServiceFound(info: NsdServiceInfo) { handler.post { if (!closed && info.serviceType.trimEnd('.') == "_reverie._tcp") { pending.add(info); resolveNext() } } }
        override fun onServiceLost(info: NsdServiceInfo) { handler.post { lost(info.serviceName) } }
        override fun onDiscoveryStopped(type: String) { running = false }
        override fun onStartDiscoveryFailed(type: String, code: Int) { running = false; handler.post { error("局域网发现失败（$code），请重新搜索") } }
        override fun onStopDiscoveryFailed(type: String, code: Int) { running = false }
    }
    private fun resolveNext() {
        if (closed || resolving || pending.isEmpty()) return
        resolving = true
        nsd.resolveService(pending.removeFirst(), object : NsdManager.ResolveListener {
            override fun onResolveFailed(info: NsdServiceInfo, code: Int) { handler.post { resolving = false; resolveNext() } }
            override fun onServiceResolved(info: NsdServiceInfo) { handler.post {
                if (!closed) info.host?.hostAddress?.let { host -> if (isPrivateAddress(host)) found(MacEndpoint(info.serviceName, host, info.port)) }
                resolving = false; resolveNext()
            } }
        })
    }
    fun start() { if (!running && !closed) { running = true; runCatching { nsd.discoverServices("_reverie._tcp.", NsdManager.PROTOCOL_DNS_SD, listener) }.onFailure { running = false; error("无法搜索 Mac") } } }
    fun close() { closed = true; pending.clear(); if (running) runCatching { nsd.stopServiceDiscovery(listener) }; running = false }
}
