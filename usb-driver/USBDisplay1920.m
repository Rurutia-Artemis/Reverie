#import <AppKit/AppKit.h>
#import <CoreImage/CoreImage.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <objc/runtime.h>
#include <stdatomic.h>

// 只注入本机这份匠芯创原厂程序（UsbDisplay 1.3.0）的副本。USB 握手、编码、写屏仍由原厂程序做；
// 这里只改三件事：
//   1. 原厂建的虚拟显示器改成横向 2304×528（和屏幕同比例；1920×440 系统不让当桌面）；
//   2. 原厂截这块虚拟屏时缩到屏幕真实像素 1920×440；
//   3. 截到的横向画面顺时针转成原厂编码器要的竖向 440×1920 再交给它。
// 每一步都写日志：~/Library/Containers/local.usbpanel.native1920/Data/Library/Logs/USB副屏1920.log

static const unsigned int panelWidth = 1920, panelHeight = 440;      // 屏幕真实像素：截屏和交给原厂编码器都用这个
// 桌面分辨率：macOS 不让 1920×440 这么矮的模式当桌面（系统标成「不能用作桌面」，退回 1600×1200，副屏直接掉线），
// 所以桌面按同比例放大到 2304×528（系统接受），截屏时再缩到 1920×440。
static const unsigned int desktopWidth = 2304, desktopHeight = 528;

@interface PanelDescriptor : NSObject
@property unsigned int vendorID, productID, serialNum, maxPixelsWide, maxPixelsHigh;
@property NSString *name;
@property CGSize sizeInMillimeters;
@end
@interface PanelSettings : NSObject
@property unsigned int hiDPI;
@property NSArray *modes;
@end
@interface PanelDisplay : NSObject
@property(readonly) CGDirectDisplayID displayID;
@end
@interface PanelMode : NSObject
- (instancetype)initWithWidth:(unsigned int)width height:(unsigned int)height refreshRate:(double)rate;
@end

typedef id (*DisplayInit)(id, SEL, PanelDescriptor *);
typedef BOOL (*DisplayApply)(id, SEL, PanelSettings *);
typedef id (*FilterInit)(id, SEL, SCDisplay *, NSArray *, NSArray *);
typedef id (*StreamInit)(id, SEL, SCContentFilter *, SCStreamConfiguration *, id);
typedef BOOL (*StreamAdd)(id, SEL, id<SCStreamOutput>, SCStreamOutputType, dispatch_queue_t, NSError **);
typedef BOOL (*StreamRemove)(id, SEL, id<SCStreamOutput>, SCStreamOutputType, NSError **);
typedef void (*StreamUpdate)(id, SEL, SCStreamConfiguration *, void (^)(NSError *));

static DisplayInit originalDisplayInit;
static DisplayApply originalApply;
static FilterInit originalFilterInit;
static StreamInit originalStreamInit;
static StreamAdd originalAddOutput;
static StreamRemove originalRemoveOutput;
static StreamUpdate originalUpdate;

static char panelTag, filterTag, streamTag, proxiesTag;
static _Atomic(CGDirectDisplayID) panelID;

// MARK: 日志（追加写文件，单独串行队列，超过 1 MB 从头写）

static dispatch_queue_t logQueue;
static NSString *logPath;

static void panelLog(NSString *format, ...) NS_FORMAT_FUNCTION(1, 2);
static void panelLog(NSString *format, ...) {
    va_list args;
    va_start(args, format);
    NSString *message = [[NSString alloc] initWithFormat:format arguments:args];
    va_end(args);
    NSString *stamp = [NSDateFormatter localizedStringFromDate:[NSDate date] dateStyle:NSDateFormatterShortStyle timeStyle:NSDateFormatterMediumStyle];
    NSData *line = [[NSString stringWithFormat:@"%@  %@\n", stamp, message] dataUsingEncoding:NSUTF8StringEncoding];
    dispatch_async(logQueue, ^{
        NSFileManager *files = NSFileManager.defaultManager;
        NSDictionary *attributes = [files attributesOfItemAtPath:logPath error:nil];
        if (!attributes || attributes.fileSize > 1024 * 1024) [NSData.data writeToFile:logPath atomically:NO];
        NSFileHandle *handle = [NSFileHandle fileHandleForWritingAtPath:logPath];
        [handle seekToEndOfFile];
        [handle writeData:line];
        [handle closeFile];
    });
}

// MARK: 虚拟显示器

static BOOL isPanel(PanelDescriptor *d) {
    // 匠芯创的条形屏。原厂程序给虚拟显示器填的产品号和 USB 上的（0e05）不一定一样，两个都认。
    return d.vendorID == 0x33c3 && (d.productID == 0x0e01 || d.productID == 0x0e05);
}

static id panelDisplayInit(id self, SEL selector, PanelDescriptor *descriptor) {
    BOOL target = isPanel(descriptor);
    panelLog(@"原厂建虚拟显示器：厂商 %04x 产品 %04x 名字「%@」最大 %u×%u 物理 %.0f×%.0f mm → %@",
             descriptor.vendorID, descriptor.productID, descriptor.name, descriptor.maxPixelsWide, descriptor.maxPixelsHigh,
             descriptor.sizeInMillimeters.width, descriptor.sizeInMillimeters.height, target ? @"改成横向" : @"不是副屏，不动");
    if (target) {
        descriptor.name = @"USB 横向副屏";
        descriptor.maxPixelsWide = desktopWidth;
        descriptor.maxPixelsHigh = desktopHeight;
        // 换序列号 = 换一个显示器身份。系统按身份记「上次用的模式」：0x5542 那个身份在试 1920×440 失败后被记成 800×600 高清，
        // 插上就按它恢复、恢复不了就掉线，所以换新身份重新开始。
        descriptor.serialNum ^= 0x55430000;
        CGSize mm = descriptor.sizeInMillimeters;
        if (mm.width < mm.height) descriptor.sizeInMillimeters = CGSizeMake(mm.height, mm.width);
    }
    PanelDisplay *display = originalDisplayInit(self, selector, descriptor);
    if (target) {
        if (display) {
            objc_setAssociatedObject(display, &panelTag, @YES, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
            panelID = display.displayID;
            panelLog(@"虚拟显示器已建好，编号 %u", display.displayID);
        } else {
            panelLog(@"错误：系统没建出虚拟显示器");
        }
    }
    return display;
}

static BOOL panelApply(id self, SEL selector, PanelSettings *settings) {
    if (!objc_getAssociatedObject(self, &panelTag)) return originalApply(self, selector, settings);
    panelLog(@"原厂要设的模式：%@ hiDPI=%u", settings.modes, settings.hiDPI);
    PanelMode *mode = [[NSClassFromString(@"CGVirtualDisplayMode") alloc] initWithWidth:desktopWidth height:desktopHeight refreshRate:60.0];
    if (!mode) { panelLog(@"错误：建不出 %u×%u 模式", desktopWidth, desktopHeight); return NO; }
    settings.hiDPI = 0;
    settings.modes = @[mode];
    BOOL ok = originalApply(self, selector, settings);
    panelLog(@"设成 %u×%u@60 %@", desktopWidth, desktopHeight, ok ? @"成功" : @"失败");
    // 隔一秒看系统实际给的分辨率
    CGDirectDisplayID display = panelID;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        size_t w = CGDisplayPixelsWide(display), h = CGDisplayPixelsHigh(display);
        if (w == desktopWidth && h == desktopHeight) panelLog(@"系统里这块屏现在是 %zu×%zu，正确", w, h);
        else panelLog(@"错误：系统里这块屏现在是 %zu×%zu，不是 %u×%u（系统没接受这个模式）", w, h, desktopWidth, desktopHeight);
    });
    return ok;
}

// MARK: 截屏

static id panelFilterInit(id self, SEL selector, SCDisplay *display, NSArray *apps, NSArray *windows) {
    SCContentFilter *filter = originalFilterInit(self, selector, display, apps, windows);
    if (filter && panelID && display.displayID == panelID) {
        objc_setAssociatedObject(filter, &filterTag, @YES, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
        panelLog(@"原厂开始截副屏：截屏看到的尺寸 %ld×%ld", (long)display.width, (long)display.height);
    }
    return filter;
}

static void panelCaptureConfiguration(SCStreamConfiguration *config, NSString *when) {
    panelLog(@"%@：原厂要 %zu×%zu 格式 %c%c%c%c 间隔 %.3f 秒 → 改成 %u×%u BGRA",
             when, config.width, config.height,
             (char)(config.pixelFormat >> 24), (char)(config.pixelFormat >> 16), (char)(config.pixelFormat >> 8), (char)config.pixelFormat,
             CMTimeGetSeconds(config.minimumFrameInterval), panelWidth, panelHeight);
    config.width = panelWidth;
    config.height = panelHeight;
    config.pixelFormat = kCVPixelFormatType_32BGRA;
    config.scalesToFit = YES;
}

static id panelStreamInit(id self, SEL selector, SCContentFilter *filter, SCStreamConfiguration *config, id delegate) {
    BOOL target = objc_getAssociatedObject(filter, &filterTag) != nil;
    OSType vendorFormat = config.pixelFormat;
    if (target) panelCaptureConfiguration(config, @"建截屏流");
    SCStream *stream = originalStreamInit(self, selector, filter, config, delegate);
    if (target) {
        if (stream) objc_setAssociatedObject(stream, &streamTag, @(vendorFormat), OBJC_ASSOCIATION_RETAIN_NONATOMIC);
        else panelLog(@"错误：截屏流建不出来（多半是没有屏幕录制权限）");
    }
    return stream;
}

// 夹在系统截屏和原厂编码器之间：横向画面 → 顺时针转 90° → 竖向 440×1920。
@interface PanelOutput : NSObject <SCStreamOutput>
@property id<SCStreamOutput> vendorOutput;
@property CIContext *context;
@property(nonatomic) CVPixelBufferPoolRef pool;
@property NSUInteger frames, oddSizes;
@property CFAbsoluteTime lastReport;
- (instancetype)initWithOutput:(id<SCStreamOutput>)output pixelFormat:(OSType)pixelFormat;
@end

@implementation PanelOutput
- (instancetype)initWithOutput:(id<SCStreamOutput>)output pixelFormat:(OSType)pixelFormat {
    self = [super init];
    if (!self) return nil;
    _vendorOutput = output;
    _context = [CIContext contextWithOptions:@{kCIContextCacheIntermediates: @NO}];
    if (!pixelFormat) pixelFormat = kCVPixelFormatType_32BGRA;
    NSDictionary *attributes = @{
        (__bridge NSString *)kCVPixelBufferWidthKey: @(panelHeight),
        (__bridge NSString *)kCVPixelBufferHeightKey: @(panelWidth),
        (__bridge NSString *)kCVPixelBufferPixelFormatTypeKey: @(pixelFormat),
        (__bridge NSString *)kCVPixelBufferIOSurfacePropertiesKey: @{},
    };
    if (CVPixelBufferPoolCreate(NULL, NULL, (__bridge CFDictionaryRef)attributes, &_pool) != kCVReturnSuccess) {
        panelLog(@"错误：建不出 %u×%u 画面缓冲池", panelHeight, panelWidth);
        return nil;
    }
    return self;
}

- (void)dealloc {
    if (_pool) CVPixelBufferPoolRelease(_pool);
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sample ofType:(SCStreamOutputType)type {
    if (type != SCStreamOutputTypeScreen) {
        [self.vendorOutput stream:stream didOutputSampleBuffer:sample ofType:type];
        return;
    }
    CVImageBufferRef source = CMSampleBufferGetImageBuffer(sample);
    if (!source) return;   // 画面没变化时系统发的空帧，原厂本来也不处理
    size_t w = CVPixelBufferGetWidth(source), h = CVPixelBufferGetHeight(source);
    CVPixelBufferRef projection = NULL;
    if (CVPixelBufferPoolCreatePixelBuffer(NULL, self.pool, &projection) != kCVReturnSuccess) return;
    @autoreleasepool {
        CIImage *image = [CIImage imageWithCVImageBuffer:source];
        if (w != panelWidth || h != panelHeight) {
            // 尺寸不对也照样拉满显示，不再整帧丢掉（旧版丢帧会黑屏）。
            if (self.oddSizes++ < 3) panelLog(@"注意：截到 %zu×%zu，不是 %u×%u，已拉伸", w, h, panelWidth, panelHeight);
            image = [image imageByApplyingTransform:CGAffineTransformMakeScale((CGFloat)panelWidth / w, (CGFloat)panelHeight / h)];
        }
        CIImage *clockwise = [image imageByApplyingTransform:CGAffineTransformMake(0, -1, 1, 0, 0, panelWidth)];
        [self.context render:clockwise toCVPixelBuffer:projection];

        CMVideoFormatDescriptionRef format = NULL;
        CMSampleBufferRef result = NULL;
        OSStatus error = CMVideoFormatDescriptionCreateForImageBuffer(NULL, projection, &format);
        CMSampleTimingInfo timing = {CMSampleBufferGetDuration(sample), CMSampleBufferGetPresentationTimeStamp(sample), CMSampleBufferGetDecodeTimeStamp(sample)};
        if (error == noErr) error = CMSampleBufferCreateReadyWithImageBuffer(NULL, projection, format, &timing, &result);
        if (error == noErr && result) {
            NSArray *originalAttachments = (__bridge NSArray *)CMSampleBufferGetSampleAttachmentsArray(sample, false);
            NSArray *resultAttachments = (__bridge NSArray *)CMSampleBufferGetSampleAttachmentsArray(result, true);
            NSDictionary *state = originalAttachments.firstObject;
            if (state && resultAttachments.firstObject) [resultAttachments.firstObject addEntriesFromDictionary:state];
            [self.vendorOutput stream:stream didOutputSampleBuffer:result ofType:type];
            self.frames++;
            CFAbsoluteTime now = CFAbsoluteTimeGetCurrent();
            if (self.frames == 1) {
                self.lastReport = now;
                panelLog(@"第一帧已交给原厂编码器：截到 %zu×%zu，转成 %u×%u", w, h, panelHeight, panelWidth);
            } else if (now - self.lastReport >= 600) {
                self.lastReport = now;
                panelLog(@"运行中：累计 %lu 帧", (unsigned long)self.frames);
            }
        } else {
            panelLog(@"错误：画面打包失败 %d", (int)error);
        }
        if (result) CFRelease(result);
        if (format) CFRelease(format);
    }
    CVPixelBufferRelease(projection);
}
@end

static BOOL panelAddOutput(SCStream *self, SEL selector, id<SCStreamOutput> output, SCStreamOutputType type, dispatch_queue_t queue, NSError **error) {
    NSNumber *format = objc_getAssociatedObject(self, &streamTag);
    if (!format || type != SCStreamOutputTypeScreen) return originalAddOutput(self, selector, output, type, queue, error);
    PanelOutput *proxy = [[PanelOutput alloc] initWithOutput:output pixelFormat:format.unsignedIntValue];
    if (!proxy) return NO;
    if (!originalAddOutput(self, selector, proxy, type, queue, error)) {
        panelLog(@"错误：接不上截屏输出 %@", error ? *error : nil);
        return NO;
    }
    NSMapTable *proxies = objc_getAssociatedObject(self, &proxiesTag);
    if (!proxies) {
        proxies = [NSMapTable weakToStrongObjectsMapTable];
        objc_setAssociatedObject(self, &proxiesTag, proxies, OBJC_ASSOCIATION_RETAIN_NONATOMIC);
    }
    [proxies setObject:proxy forKey:output];
    panelLog(@"截屏输出已接上，等第一帧");
    return YES;
}

static BOOL panelRemoveOutput(SCStream *self, SEL selector, id<SCStreamOutput> output, SCStreamOutputType type, NSError **error) {
    NSMapTable *proxies = objc_getAssociatedObject(self, &proxiesTag);
    PanelOutput *proxy = type == SCStreamOutputTypeScreen ? [proxies objectForKey:output] : nil;
    BOOL result = originalRemoveOutput(self, selector, proxy ?: output, type, error);
    if (result && proxy) {
        panelLog(@"截屏输出已断开，这一段共 %lu 帧", (unsigned long)proxy.frames);
        [proxies removeObjectForKey:output];
    }
    return result;
}

static void panelUpdate(SCStream *self, SEL selector, SCStreamConfiguration *config, void (^completion)(NSError *)) {
    if (objc_getAssociatedObject(self, &streamTag)) panelCaptureConfiguration(config, @"改截屏设置");
    originalUpdate(self, selector, config, completion);
}

// MARK: 装载

@interface USBDisplay1920Loader : NSObject
@end

@implementation USBDisplay1920Loader
+ (void)load {
    @autoreleasepool {
        logQueue = dispatch_queue_create("usb1920.log", DISPATCH_QUEUE_SERIAL);
        NSString *dir = [NSHomeDirectory() stringByAppendingPathComponent:@"Library/Logs"];
        [NSFileManager.defaultManager createDirectoryAtPath:dir withIntermediateDirectories:YES attributes:nil error:nil];
        logPath = [dir stringByAppendingPathComponent:@"USB副屏1920.log"];

        Class virtualDisplay = NSClassFromString(@"CGVirtualDisplay");
        Method initDisplay = class_getInstanceMethod(virtualDisplay, NSSelectorFromString(@"initWithDescriptor:"));
        Method apply = class_getInstanceMethod(virtualDisplay, NSSelectorFromString(@"applySettings:"));
        Method filter = class_getInstanceMethod(SCContentFilter.class, @selector(initWithDisplay:excludingApplications:exceptingWindows:));
        Method stream = class_getInstanceMethod(SCStream.class, @selector(initWithFilter:configuration:delegate:));
        Method add = class_getInstanceMethod(SCStream.class, @selector(addStreamOutput:type:sampleHandlerQueue:error:));
        Method remove = class_getInstanceMethod(SCStream.class, @selector(removeStreamOutput:type:error:));
        Method update = class_getInstanceMethod(SCStream.class, @selector(updateConfiguration:completionHandler:));
        if (!initDisplay || !apply || !filter || !stream || !add || !remove || !update) {
            panelLog(@"错误：系统接口找不全，没装上（显示器 %d/%d 截屏 %d/%d/%d/%d/%d），副屏会按原厂竖屏走",
                     !!initDisplay, !!apply, !!filter, !!stream, !!add, !!remove, !!update);
            return;
        }
        originalDisplayInit = (DisplayInit)method_setImplementation(initDisplay, (IMP)panelDisplayInit);
        originalApply = (DisplayApply)method_setImplementation(apply, (IMP)panelApply);
        originalFilterInit = (FilterInit)method_setImplementation(filter, (IMP)panelFilterInit);
        originalStreamInit = (StreamInit)method_setImplementation(stream, (IMP)panelStreamInit);
        originalAddOutput = (StreamAdd)method_setImplementation(add, (IMP)panelAddOutput);
        originalRemoveOutput = (StreamRemove)method_setImplementation(remove, (IMP)panelRemoveOutput);
        originalUpdate = (StreamUpdate)method_setImplementation(update, (IMP)panelUpdate);
        panelLog(@"—— USB 副屏 1920 已装载（进程 %d，屏幕录制权限 %@）", getpid(), CGPreflightScreenCaptureAccess() ? @"有" : @"没有");
    }
}
@end
