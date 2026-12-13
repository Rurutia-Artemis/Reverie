# USB 副屏 1920（本机驱动）

给匠芯创（ArtInChip）USB 横向副屏（USB 33c3:0e05 / 0e01，屏幕实际像素 1920×440）用的本机版驱动：原厂 UsbDisplay 1.3.0 副本 + 本目录的 `USBDisplay1920.m`，不分发原厂程序。

- 桌面给系统的是 2304×528（1920×440 当桌面会被 macOS 判成不可用），截屏缩到 1920×440 后转 90° 交给原厂编码器。
- 显示器身份在原厂序列号上异或 `0x55430000`：系统按身份记住过一个驱动不提供的模式时，屏会一直离线，换身份就好。
- 用固定证书 `Reverie Local` 签名，重编不会掉「屏幕录制」授权。
- 日志：`~/Library/Containers/local.usbpanel.native1920/Data/Library/Logs/USB副屏1920.log`（装载、建虚拟屏、第一帧、每 10 分钟一次帧数）。
- 亮度：原厂程序和屏上的串口（只吐开机日志、不接命令）都没有调亮度的入口，背光由屏的固件定。

## 用法

```bash
bash usb-driver/build.sh                 # 编到 usb-driver/build/（原厂 app 默认取 备份/USB副屏/双程序回退/Applications/UsbDisplay.app）
bash usb-driver/切换.sh                  # 装到 /Applications/USB 副屏 1920.app 并换过去；3 分钟没出画面自动退回旧驱动（会占用副屏，主人在终端跑）
bash usb-driver/切换.sh --back           # 退回旧驱动「USB 副屏」
```
