# T-A2 固定样本来源

- `music-playing.json`：2026-10-23 用 `REVERIE_REMOTE_TEST=1` 内存服务和 `scripts/remote-probe.swift` 的临时只读派生探针采集的六类完整帧。未保存 welcome 或 token，未读取真实播放器或账号。`elapsedAt` 保留实采时间；截图固定 elapsed=94、now=1790298000，避免时间漂移。
- `fixture-artwork.json`：**用于有图路径的派生测试 fixture，不是服务实采的 artwork**。测试服务按协议允许不带图片。封面从仓库 T-A1 的 Mac fixture 图 `docs/android/verification/music.png`（2560×1440）裁取 `(112,256,1056,1056)`，缩至 640 并存 JPEG 85%；96px 背景用 Pillow GaussianBlur(9)、饱和度 1.55 近似构造。原图来自 Mac `REVERIE_FIXTURE=music-playing`，未制作新设计。此派生背景与 Mac CoreImage 的色彩空间/边缘处理存在差异，不能用于声称像素级一致。

Roborazzi 默认载入两份 JSON，以核查实际图片解码、背景遮罩与 UI 排版；`no-artwork.png` 只载入原始六帧，验证真实无图回退。浅色、歌词、暂停、空闲、五种中间内容及长标题通过测试内明确 copy 字段派生，不声称服务实采了这些状态。测试过程中不改 Mac 源码或用户设置。
