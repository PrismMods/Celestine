// The loading bar on macOS. A Core Animation layer over the game's view: the window server plays its animation, so it
// moves at the display's own rate even while a mod holds the game's main thread. Call from the main thread only.
#import <Cocoa/Cocoa.h>
#import <QuartzCore/QuartzCore.h>

static CALayer *track, *fill;
static NSView *host;
static float *keys;       // the fill's part of the bar (0..1), one per step
static int count;
static double step, start;
static CGRect placed;

static NSView *game_view(void) {
    NSView *best = nil;
    CGFloat area = 0;
    for (NSWindow *w in NSApp.windows) {
        NSView *v = w.contentView;
        CGFloat a = v.bounds.size.width * v.bounds.size.height;
        if (w.visible && v.layer && a > area) { best = v; area = a; }
    }
    return best;
}

static void play(void) {
    if (!fill || !count) return;
    CGFloat full = placed.size.width, h = placed.size.height;
    fill.bounds = CGRectMake(0, 0, keys[count - 1] * full, h);
    [fill removeAnimationForKey:@"bar"];
    if (count < 2) return;
    NSMutableArray *widths = [NSMutableArray arrayWithCapacity:count];
    for (int i = 0; i < count; i++) [widths addObject:@(keys[i] * full)];
    CAKeyframeAnimation *a = [CAKeyframeAnimation animationWithKeyPath:@"bounds.size.width"];
    a.values = widths; // evenly spaced
    a.duration = (count - 1) * step;
    a.beginTime = [fill convertTime:start fromLayer:nil];
    a.fillMode = kCAFillModeBoth;
    if (@available(macOS 12.0, *)) a.preferredFrameRateRange = CAFrameRateRangeMake(60, 120, 120);
    [fill addAnimation:a forKey:@"bar"];
}

void celestine_bar_hide(void) {
    @autoreleasepool {
        [track removeFromSuperlayer];
        track = fill = nil;
        host = nil;
        free(keys);
        keys = NULL;
        count = 0;
        [CATransaction flush];
    }
}

// Position and size in parts of the window, from its top left. 0: no window to draw on.
int celestine_bar_place(float x, float y, float w, float h, float alpha, float r, float g, float b) {
    if (!NSThread.isMainThread) return 0;
    @autoreleasepool {
        [CATransaction begin];
        CATransaction.disableActions = YES;
        NSView *v = host.window.visible && host.layer ? host : game_view();
        if (!v) { [CATransaction commit]; return 0; }
        if (!track) {
            track = [CALayer layer];
            track.backgroundColor = [NSColor colorWithSRGBRed:0x2c / 255.0 green:0x2c / 255.0 blue:0x2c / 255.0 alpha:1].CGColor;
            track.zPosition = 1e6;
            fill = [CALayer layer];
            fill.anchorPoint = CGPointZero;
            fill.shadowOffset = CGSizeZero;
            fill.shadowOpacity = 0.5;
            [track addSublayer:fill];
        }
        if (track.superlayer != v.layer) { host = v; [v.layer addSublayer:track]; }
        CGSize s = v.layer.bounds.size;
        CGRect at = CGRectMake(x * s.width, (v.layer.contentsAreFlipped ? y : 1 - y - h) * s.height, w * s.width, h * s.height);
        track.opacity = alpha;
        fill.backgroundColor = fill.shadowColor = [NSColor colorWithSRGBRed:r green:g blue:b alpha:1].CGColor;
        if (!CGRectEqualToRect(at, placed) || !fill.animationKeys.count) {
            BOOL resized = !CGSizeEqualToSize(at.size, placed.size) || !fill.animationKeys.count;
            placed = at;
            track.frame = at;
            track.contentsScale = fill.contentsScale = v.window.backingScaleFactor;
            track.cornerRadius = fill.cornerRadius = at.size.height / 2;
            fill.shadowRadius = at.size.height * 1.4;
            if (resized) play();
        }
        [CATransaction commit];
        [CATransaction flush]; // out to the window server now: the main thread may be held next
    }
    return 1;
}

void celestine_bar_play(const float *k, int n, double seconds) {
    if (!NSThread.isMainThread || n < 1) return;
    @autoreleasepool {
        free(keys);
        keys = malloc(n * sizeof *keys);
        if (!keys) { count = 0; return; }
        memcpy(keys, k, n * sizeof *keys);
        count = n;
        step = seconds;
        start = CACurrentMediaTime();
        [CATransaction begin];
        CATransaction.disableActions = YES;
        play();
        [CATransaction commit];
        [CATransaction flush];
    }
}
