package com.local.reverie.android

import android.os.Bundle
import android.os.Build
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow

class MainActivity : ComponentActivity() {
    private val scope = CoroutineScope(SupervisorJob()+Dispatchers.Main.immediate)
    private lateinit var remote: RemoteClient
    private lateinit var discovery: MacDiscovery
    private val macs=MutableStateFlow<List<MacEndpoint>>(emptyList())
    private val discoveryError=MutableStateFlow<String?>(null)
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.setDecorFitsSystemWindows(window,false)
        window.attributes = window.attributes.apply { layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES }
        hideSystemBars()
        remote=RemoteClient(DataStorePairing(this),scope,"${Build.MANUFACTURER} ${Build.MODEL}".take(100))
        discovery=MacDiscovery(this,found={ target ->
            macs.value=(macs.value.filterNot { it.serviceName==target.serviceName }+target).sortedBy { it.serviceName }
            remote.discovered(target)
        },lost={ name->macs.value=macs.value.filterNot { it.serviceName==name } },error={discoveryError.value=it})
        discovery.start()
        scope.launch { remote.restore();macs.value.forEach(remote::discovered) }
        setContent {
            val state by remote.display.collectAsState()
            val connection by remote.connection.collectAsState()
            val endpoints by macs.collectAsState()
            val searchError by discoveryError.collectAsState()
            var settings by remember { mutableStateOf(false) }
            var page by rememberSaveablePage()
            var autoQuota by remember { mutableStateOf(false) }
            LaunchedEffect(state.music?.phase,state.appearance?.idleShowsQuota) {
                if(state.appearance?.idleShowsQuota!=true) autoQuota=false
                else if(state.music?.phase=="idle" && page==0) { autoQuota=true;page=1 }
                else if(state.music?.phase!="idle" && autoQuota) { autoQuota=false;if(page==1) page=0 }
            }
            var tick by remember { mutableDoubleStateOf(System.nanoTime()/1e9) }
            var now by remember { mutableDoubleStateOf(System.currentTimeMillis()/1000.0) }
            LaunchedEffect(Unit) { while(isActive) { tick=System.nanoTime()/1e9;now=System.currentTimeMillis()/1000.0;delay(250) } }
            val a=state.appearance
            val palette=if(a?.palette?.isLight==true) lightColorScheme() else darkColorScheme()
            MaterialTheme(colorScheme=palette) {
                ReverieScreen(state,state.anchor?.elapsed(tick)?:0.0,now,connection.connected,remote::command,{settings=true},page,{page=it},onCostPeriod=remote::setCostPeriod)
                if(settings || connection.pairingRequired) ConnectionDialog(endpoints,connection,searchError,
                    dismiss={settings=false},canDismiss=!connection.pairingRequired,
                    pair={ target,code->remote.pair(target,code);settings=false },
                    forget=remote::forget,disconnect={remote.disconnect();settings=false},reconnect={remote.reconnect();settings=false},search={discoveryError.value=null;discovery.start()})
            }
        }
    }
    private fun hideSystemBars() { WindowInsetsControllerCompat(window,window.decorView).apply { hide(WindowInsetsCompat.Type.systemBars());systemBarsBehavior=WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE } }
    override fun onWindowFocusChanged(hasFocus: Boolean) { super.onWindowFocusChanged(hasFocus);if(hasFocus) hideSystemBars() }
    override fun onDestroy() { discovery.close();remote.close();scope.cancel();super.onDestroy() }
}
@Composable private fun rememberSaveablePage() = androidx.compose.runtime.saveable.rememberSaveable { mutableIntStateOf(0) }

@Composable private fun ConnectionDialog(
    endpoints: List<MacEndpoint>,connection: ConnectionState,searchError: String?,dismiss:()->Unit,canDismiss:Boolean,
    pair:(MacEndpoint,String)->Unit,forget:()->Unit,disconnect:()->Unit,reconnect:()->Unit,search:()->Unit,
) {
    var selected by remember { mutableStateOf<String?>(null) }
    var code by remember { mutableStateOf("") }
    LaunchedEffect(endpoints) { if(endpoints.none { it.serviceName==selected }) selected=endpoints.firstOrNull()?.serviceName }
    val target=endpoints.firstOrNull { it.serviceName==selected }
    AlertDialog(onDismissRequest={if(canDismiss) dismiss()},title={Text("连接 Mac")},text={
        Column(Modifier.width(T.Layout.dialogWidth.dp).heightIn(max=(T.height-T.Layout.dialogPadding*2).dp).verticalScroll(rememberScrollState()),verticalArrangement=Arrangement.spacedBy(T.Layout.dialogGap.dp)) {
            if(connection.connected) Text("已连接 ${connection.macName}")
            connection.error?.let { Text(it,color=MaterialTheme.colorScheme.error) }
            searchError?.let { Text(it,color=MaterialTheme.colorScheme.error) }
            if(endpoints.isEmpty()) Text("正在搜索局域网中的 Mac…\n请在 Mac Reverie 设置中打开「安卓副屏」。")
            endpoints.forEach { endpoint ->
                Row { RadioButton(selected=endpoint.serviceName==selected,onClick={selected=endpoint.serviceName});TextButton(onClick={selected=endpoint.serviceName}) { Text(endpoint.serviceName) } }
            }
            OutlinedTextField(code,{code=it.filter { ch->ch in '0'..'9' }.take(6)},label={Text("Mac 上的 6 位配对码")},singleLine=true,keyboardOptions=KeyboardOptions(keyboardType=KeyboardType.NumberPassword))
            Row {
                TextButton(onClick=search){Text("重新搜索")}
                if(canDismiss) { TextButton(onClick=reconnect){Text("重新连接")};TextButton(onClick=disconnect){Text("断开")} }
                if(connection.connected || canDismiss) TextButton(onClick={code="";forget()}){Text("重新配对")}
            }
        }
    },confirmButton={TextButton(enabled=target!=null && code.length==6,onClick={target?.let{pair(it,code)}}){Text("配对")}},dismissButton={if(canDismiss) TextButton(onClick=dismiss){Text("返回")}})
}
