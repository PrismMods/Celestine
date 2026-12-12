// The loading screen on macOS: Core Animation layers over the game's view. The window server plays their animations and
// a thread here watches Tab, so the bar moves and the details open even while a mod holds the game's main thread.
// Celestine lays the screen out (LoadingScreen.cs) and sends it as JSON, each item with its place while the details are
// closed ("c") and open ("o"), in the game's pixels from the top left. Call from the main thread; _tab from any.
#import <Cocoa/Cocoa.h>
#import <CoreText/CoreText.h>
#import <QuartzCore/QuartzCore.h>
#include <pthread.h>

static pthread_mutex_t gate = PTHREAD_MUTEX_INITIALIZER; // everything below; taken before Core Animation's own lock
static CALayer *root, *clip, *track, *fill;
static NSView *host;
static NSMutableArray *items;  // @[layer, closed, open, closed alpha, open alpha]: what moves with the details
static NSArray *barItem, *clipItem;
static id logo;                // CGImage
static CTFontDescriptorRef fonts[2];

static BOOL open_, forced;     // where the details are going
static double p0, t0, dur;     // they left p0 (0 closed .. 1 open) at t0
static int generation, presses, handled;
static double ignoreUntil;

static float *keys;            // the bar's fill (0..1), one per step
static int count;
static double step, start;
static CGSize barSize;

static double progress(double now) {
    double to = open_ ? 1 : 0, t = dur > 0 ? MIN(MAX((now - t0) / dur, 0), 1) : 1;
    return p0 + (to - p0) * (1 - pow(1 - t, 3));
}

static CGRect mix(CGRect a, CGRect b, double p) {
    return CGRectMake(a.origin.x + (b.origin.x - a.origin.x) * p, a.origin.y + (b.origin.y - a.origin.y) * p,
                      a.size.width + (b.size.width - a.size.width) * p, a.size.height + (b.size.height - a.size.height) * p);
}

static void animate(CALayer *l, NSString *path, id from) {
    CABasicAnimation *a = [CABasicAnimation animationWithKeyPath:path];
    a.fromValue = from;
    a.beginTime = [l convertTime:t0 fromLayer:nil];
    a.duration = dur;
    a.fillMode = kCAFillModeBoth;
    a.timingFunction = [CAMediaTimingFunction functionWithControlPoints:0.215 :0.61 :0.355 :1]; // ease-out cubic, as progress()
    if (@available(macOS 12.0, *)) a.preferredFrameRateRange = CAFrameRateRangeMake(60, 120, 120);
    [l addAnimation:a forKey:path];
}

static void move(NSArray *item) {
    CALayer *l = item[0];
    CGRect c = [item[1] rectValue], o = [item[2] rectValue], to = open_ ? o : c;
    double ca = [item[3] doubleValue], oa = [item[4] doubleValue];
    l.position = to.origin;
    l.bounds = CGRectMake(0, 0, to.size.width, to.size.height);
    l.opacity = open_ ? oa : ca;
    for (NSString *k in @[ @"position", @"bounds", @"opacity" ]) [l removeAnimationForKey:k];
    if (CACurrentMediaTime() >= t0 + dur) return;
    CGRect from = mix(c, o, p0);
    if (!CGPointEqualToPoint(c.origin, o.origin)) animate(l, @"position", [NSValue valueWithPoint:from.origin]);
    if (!CGSizeEqualToSize(c.size, o.size)) animate(l, @"bounds", [NSValue valueWithRect:CGRectMake(0, 0, from.size.width, from.size.height)]);
    if (ca != oa) animate(l, @"opacity", @(ca + (oa - ca) * p0));
}

static void move_all(void) {
    for (NSArray *i in items) move(i);
    if (clipItem) move(clipItem);
    if (barItem) move(barItem);
}

static void turn(BOOL to) {
    double now = CACurrentMediaTime();
    p0 = progress(now);
    t0 = now;
    open_ = to;
    move_all();
}

static void play(void) {
    if (!fill || !count) return;
    fill.bounds = CGRectMake(0, 0, keys[count - 1] * barSize.width, barSize.height);
    [fill removeAnimationForKey:@"bar"];
    if (count < 2) return;
    NSMutableArray *widths = [NSMutableArray arrayWithCapacity:count];
    for (int i = 0; i < count; i++) [widths addObject:@(keys[i] * barSize.width)];
    CAKeyframeAnimation *a = [CAKeyframeAnimation animationWithKeyPath:@"bounds.size.width"];
    a.values = widths; // evenly spaced
    a.duration = (count - 1) * step;
    a.beginTime = [fill convertTime:start fromLayer:nil];
    a.fillMode = kCAFillModeBoth;
    if (@available(macOS 12.0, *)) a.preferredFrameRateRange = CAFrameRateRangeMake(60, 120, 120);
    [fill addAnimation:a forKey:@"bar"];
}

static void begin(void) {
    pthread_mutex_lock(&gate);
    [CATransaction begin];
    CATransaction.disableActions = YES;
}

static void end(void) {
    [CATransaction commit];
    [CATransaction flush]; // out to the window server now: the main thread may be held next
    pthread_mutex_unlock(&gate);
}

// Tab, read off the keyboard's state: its event waits in the game's queue as long as a mod holds the main thread.
static void *watch(void *arg) {
    int mine = (int)(intptr_t)arg;
    BOOL was = YES; // held since before: not a press
    for (;;) {
        usleep(5000);
        @autoreleasepool {
            BOOL down = NSApp.isActive && CGEventSourceKeyState(kCGEventSourceStateCombinedSessionState, 48)
                && !(CGEventSourceFlagsState(kCGEventSourceStateCombinedSessionState) & (kCGEventFlagMaskCommand | kCGEventFlagMaskControl | kCGEventFlagMaskAlternate));
            BOOL press = down && !was;
            was = down;
            pthread_mutex_lock(&gate);
            BOOL live = mine == generation;
            pthread_mutex_unlock(&gate);
            if (!live) return NULL;
            if (!press) continue;
            begin();
            if (mine == generation && CACurrentMediaTime() >= ignoreUntil) {
                presses++;
                if (!forced) turn(!open_);
            }
            end();
        }
    }
}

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

static CGColorRef color(NSArray *c) {
    return [NSColor colorWithSRGBRed:[c[0] doubleValue] green:[c[1] doubleValue] blue:[c[2] doubleValue] alpha:[c[3] doubleValue]].CGColor;
}

static CGRect rect(NSArray *r, CGFloat k) {
    return CGRectMake([r[0] doubleValue] * k, [r[1] doubleValue] * k, [r[2] doubleValue] * k, [r[3] doubleValue] * k);
}

static CALayer *layer(void) {
    CALayer *l = [CALayer layer];
    l.anchorPoint = CGPointZero;
    return l;
}

static NSArray *item_of(NSDictionary *i, CGFloat k, CGFloat scale) {
    NSString *kind = i[@"k"];
    CGRect c = rect(i[@"c"], k), o = rect(i[@"o"], k);
    CALayer *l;
    if ([kind isEqual:@"text"]) {
        CATextLayer *t = [CATextLayer layer];
        CGFloat size = [i[@"size"] doubleValue] * k;
        CTFontDescriptorRef d = fonts[[i[@"bold"] boolValue] ? 1 : 0];
        CTFontRef f = d ? CTFontCreateWithFontDescriptor(d, size, NULL) : CTFontCreateUIFontForLanguage(kCTFontUIFontSystem, size, NULL);
        CGFloat h = ceil(CTFontGetAscent(f) + CTFontGetDescent(f) + CTFontGetLeading(f));
        t.font = f;
        t.fontSize = size;
        CFRelease(f);
        t.string = i[@"s"];
        t.foregroundColor = color(i[@"col"]);
        t.contentsScale = scale;
        int align = [i[@"al"] intValue];
        t.alignmentMode = align == 1 ? kCAAlignmentCenter : align == 2 ? kCAAlignmentRight : kCAAlignmentLeft;
        if ([i[@"cut"] boolValue]) t.truncationMode = kCATruncationEnd;
        for (CGRect *r = &c; r; r = r == &c ? &o : NULL) {
            if ([i[@"mid"] boolValue]) r->origin.y += (r->size.height - h) / 2;
            r->size.height = h;
            // Measured by Unity; leave room where this text comes out wider.
            CGFloat more = [i[@"cut"] boolValue] ? 0 : r->size.width * 0.1 + 4;
            r->size.width += more;
            r->origin.x -= align == 1 ? more / 2 : align == 2 ? more : 0;
        }
        l = t;
    } else {
        l = [CALayer layer];
        if ([kind isEqual:@"logo"]) {
            l.contents = logo;
            l.minificationFilter = kCAFilterTrilinear;
        } else if ([i[@"lw"] doubleValue] > 0) {
            l.borderWidth = [i[@"lw"] doubleValue] * k;
            l.borderColor = color(i[@"col"]);
        } else l.backgroundColor = color(i[@"col"]);
        l.cornerRadius = [i[@"r"] doubleValue] * k;
    }
    l.anchorPoint = CGPointZero;
    [[i[@"d"] boolValue] ? clip : root addSublayer:l];
    return @[ l, [NSValue valueWithRect:c], [NSValue valueWithRect:o], i[@"ca"], i[@"oa"] ];
}

static void drop(void) {
    [root removeFromSuperlayer];
    root = clip = track = fill = nil;
    items = nil;
    barItem = clipItem = nil;
    host = nil;
    generation++; // ends the thread
}

// 0: nothing is drawn (no window, or JSON that can't be read).
int celestine_screen_set(const char *json) {
    if (!NSThread.isMainThread) return 0;
    @autoreleasepool {
        NSDictionary *s = [NSJSONSerialization JSONObjectWithData:[NSData dataWithBytesNoCopy:(void *)json length:strlen(json) freeWhenDone:NO] options:0 error:NULL];
        NSView *v = host.window.visible && host.layer ? host : game_view();
        if (![s isKindOfClass:NSDictionary.class] || !v || [s[@"w"] doubleValue] <= 0) return 0;
        BOOL ok = YES;
        begin();
        @try {
            CGFloat k = v.layer.bounds.size.width / [s[@"w"] doubleValue], scale = v.window.backingScaleFactor;
            if (!root) {
                root = layer();
                root.backgroundColor = NSColor.blackColor.CGColor;
                root.zPosition = 1e6;
                root.masksToBounds = YES;
                clip = layer();
                clip.masksToBounds = YES;
                track = layer();
                track.backgroundColor = [NSColor colorWithSRGBRed:0x2c / 255.0 green:0x2c / 255.0 blue:0x2c / 255.0 alpha:1].CGColor;
                fill = layer();
                fill.shadowOffset = CGSizeZero;
                fill.shadowOpacity = 0.5;
                [track addSublayer:fill];
                [root addSublayer:track];
                [root addSublayer:clip];
                open_ = [s[@"open"] boolValue];
                p0 = open_ ? 1 : 0;
                t0 = dur = 0;
                presses = handled = 0;
                forced = NO;
                barSize = CGSizeZero;
                pthread_t t;
                pthread_attr_t a;
                pthread_attr_init(&a);
                pthread_attr_setdetachstate(&a, PTHREAD_CREATE_DETACHED);
                pthread_attr_set_qos_class_np(&a, QOS_CLASS_USER_INTERACTIVE, 0);
                pthread_create(&t, &a, watch, (void *)(intptr_t)++generation);
                pthread_attr_destroy(&a);
            }
            if (root.superlayer != v.layer) { host = v; [v.layer addSublayer:root]; }
            root.geometryFlipped = !v.layer.contentsAreFlipped; // from the top left, as Unity counts
            root.frame = v.layer.bounds;

            double ms = [s[@"ms"] doubleValue] / 1000;
            if (CACurrentMediaTime() >= t0 + dur) { p0 = open_ ? 1 : 0; t0 = 0; } // a motion under way keeps its own length
            if (t0 == 0) dur = ms;
            for (NSArray *i in items) [i[0] removeFromSuperlayer];
            items = [NSMutableArray array];
            for (NSDictionary *i in s[@"items"]) [items addObject:item_of(i, k, scale)];
            clipItem = @[ clip, [NSValue valueWithRect:rect(s[@"clip"][@"c"], k)], [NSValue valueWithRect:rect(s[@"clip"][@"o"], k)], @0, @1 ];
            NSDictionary *b = s[@"bar"];
            CGRect at = rect(b[@"c"], k);
            barItem = @[ track, [NSValue valueWithRect:at], [NSValue valueWithRect:rect(b[@"o"], k)], @1, @1 ];
            fill.backgroundColor = fill.shadowColor = color(b[@"col"]);
            track.cornerRadius = fill.cornerRadius = at.size.height / 2;
            fill.shadowRadius = at.size.height * 1.4;
            if (!CGSizeEqualToSize(at.size, barSize)) { barSize = at.size; play(); }
            forced = [s[@"force"] boolValue];
            if (forced && !open_) { dur = ms; turn(YES); }
            else move_all();
        } @catch (NSException *e) {
            NSLog(@"[Celestine] loading screen: %@", e);
            drop();
            ok = NO;
        }
        end();
        return ok;
    }
}

void celestine_screen_hide(void) {
    @autoreleasepool {
        begin();
        drop();
        free(keys);
        keys = NULL;
        count = 0;
        end();
    }
}

void celestine_screen_alpha(float a) {
    @autoreleasepool { begin(); root.opacity = a; end(); }
}

int celestine_screen_open(void) {
    pthread_mutex_lock(&gate);
    int o = open_;
    pthread_mutex_unlock(&gate);
    return o;
}

// The game got a Tab press: nothing to do if the thread saw it; else it can't read the keyboard, and the press counts now.
void celestine_screen_tab(void) {
    @autoreleasepool {
        begin();
        if (handled < presses) handled++;
        else {
            ignoreUntil = CACurrentMediaTime() + 0.1;
            if (!forced) turn(!open_);
        }
        end();
    }
}

void celestine_screen_bar(const float *k, int n, double seconds) {
    if (n < 1) return;
    @autoreleasepool {
        begin();
        free(keys);
        keys = malloc(n * sizeof *keys);
        count = keys ? n : 0;
        if (keys) memcpy(keys, k, n * sizeof *keys);
        step = seconds;
        start = CACurrentMediaTime();
        play();
        end();
    }
}

// RGBA, top row first.
void celestine_screen_logo(const unsigned char *rgba, int w, int h) {
    CFDataRef d = CFDataCreate(NULL, rgba, (CFIndex)w * h * 4);
    CGDataProviderRef p = CGDataProviderCreateWithCFData(d);
    CGColorSpaceRef cs = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    logo = CFBridgingRelease(CGImageCreate(w, h, 8, 32, (size_t)w * 4, cs, (CGBitmapInfo)kCGImageAlphaLast, p, NULL, true, kCGRenderingIntentDefault));
    CGColorSpaceRelease(cs);
    CGDataProviderRelease(p);
    CFRelease(d);
}

void celestine_screen_font(int bold, const char *path) {
    @autoreleasepool {
        NSArray *d = CFBridgingRelease(CTFontManagerCreateFontDescriptorsFromURL((__bridge CFURLRef)[NSURL fileURLWithPath:@(path)]));
        if (fonts[bold]) CFRelease(fonts[bold]);
        fonts[bold] = d.count ? (CTFontDescriptorRef)CFBridgingRetain(d[0]) : NULL;
    }
}
