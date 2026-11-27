// Compiled regression for the actual explicit library's AvnView flagsChanged implementation.
#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#import <CommonCrypto/CommonDigest.h>
#import <objc/runtime.h>
#include <dlfcn.h>
#include <limits.h>
#include <stdlib.h>
#include <string.h>

@protocol FreeWModifierView
- (instancetype)initWithParent:(void *)parent;
- (void)setModifiers:(NSEventModifierFlags)flags;
- (void)flagsChanged:(NSEvent *)event;
@end

static NSMutableArray<NSDictionary *> *requests;
static NSMutableArray<NSEvent *> *forwarded;
static NSMutableArray<NSString *> *failures;
static int cases;
static int invalidDispatchFailures, validModifierFailures, stateContinuityFailures;
static int contextForwardingFailures, capsFunctionFailures, mixedModifierFailures;

@interface FreeWInputContextSpy : NSObject
- (BOOL)handleEvent:(NSEvent *)event;
@end
@implementation FreeWInputContextSpy
- (BOOL)handleEvent:(NSEvent *)event { [forwarded addObject:event]; return NO; }
@end
static FreeWInputContextSpy *contextSpy;

static void CaptureKeyboard(id self, SEL selector, NSEvent *event, int type) {
    [requests addObject:@{ @"code": @(event.keyCode), @"type": @(type) }];
}
static id InputContext(id self, SEL selector) { return contextSpy; }

static NSString *RealPath(const char *path) {
    char resolved[PATH_MAX];
    return realpath(path, resolved) ? [NSString stringWithUTF8String:resolved] : nil;
}
static NSString *HashFile(NSString *path) {
    NSData *data = [NSData dataWithContentsOfFile:path];
    if (data == nil || data.length > UINT_MAX) return nil;
    unsigned char hash[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes, (CC_LONG)data.length, hash);
    char hex[CC_SHA256_DIGEST_LENGTH * 2 + 1];
    for (int i = 0; i < CC_SHA256_DIGEST_LENGTH; ++i) snprintf(hex + i * 2, 3, "%02x", hash[i]);
    return [NSString stringWithUTF8String:hex];
}
static NSString *MethodImage(Class cls, SEL selector) {
    Method method = class_getInstanceMethod(cls, selector);
    Dl_info image = {};
    return method && dladdr((void *)method_getImplementation(method), &image) && image.dli_fname
        ? RealPath(image.dli_fname) : nil;
}
static NSEvent *Flags(unsigned short code, NSEventModifierFlags flags) {
    return [NSEvent keyEventWithType:NSEventTypeFlagsChanged location:NSZeroPoint
        modifierFlags:flags timestamp:1 windowNumber:0 context:nil characters:@""
        charactersIgnoringModifiers:@"" isARepeat:NO keyCode:code];
}
static NSDictionary *Key(unsigned short code, int type) {
    // The pinned avn.idl declares KeyDown=0, KeyUp=1. We capture dispatch requests before
    // keyboardEvent's null-parent exit; this is not an end-to-end normal letter callback test.
    return @{ @"code": @(code), @"type": @(type) };
}
static BOOL ModifierCode(unsigned short code) {
    return code == kVK_Command || code == kVK_RightCommand || code == kVK_Control || code == kVK_RightControl
        || code == kVK_Option || code == kVK_RightOption || code == kVK_Shift || code == kVK_RightShift
        || code == kVK_CapsLock || code == kVK_Function;
}
static void Check(id<FreeWModifierView> view, NSString *name, NSEventModifierFlags initial,
    NSArray<NSEvent *> *events, NSArray<NSDictionary *> *expected, int *bucket, bool stateOnly = false) {
    cases++;
    requests = [NSMutableArray new];
    forwarded = [NSMutableArray new];
    [view setModifiers:initial];
    @try {
        for (NSEvent *event in events) {
            if (event == nil || event.type != NSEventTypeFlagsChanged)
                @throw [NSException exceptionWithName:@"InvalidTestEvent" reason:name userInfo:nil];
            [view flagsChanged:event];
        }
        NSArray *actual = requests;
        if (stateOnly) {
            NSMutableArray *valid = [NSMutableArray new];
            for (NSDictionary *request in requests)
                if (ModifierCode([request[@"code"] unsignedShortValue])) [valid addObject:request];
            actual = valid;
        }
        if (![actual isEqualToArray:expected]) {
            (*bucket)++;
            [failures addObject:[name stringByAppendingString:@": wrong managed dispatch requests"]];
        }
        bool sameForwarding = forwarded.count == events.count;
        for (NSUInteger index = 0; sameForwarding && index < events.count; ++index)
            sameForwarding = forwarded[index] == events[index];
        if (!sameForwarding) {
            contextForwardingFailures++;
            [failures addObject:[name stringByAppendingString:@": original events not forwarded once in order"]];
        }
    } @catch (NSException *exception) {
        (*bucket)++;
        [failures addObject:[NSString stringWithFormat:@"%@: %@", name, exception.name]];
    }
}

int main(int argc, char **argv) {
    if (argc != 3 || getenv("DYLD_INSERT_LIBRARIES") != nullptr) {
        fprintf(stderr, "Usage: ModifierKeyNativeTests <explicit library> <report>; no DYLD insertion\n");
        return 2;
    }
    @autoreleasepool {
        NSString *requested = RealPath(argv[1]);
        NSString *beforeHash = HashFile(requested);
        void *library = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
        if (!library || !requested || !beforeHash) { fprintf(stderr, "Cannot load explicit library\n"); return 2; }
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyProhibited];
        Class base = NSClassFromString(@"AvnView");
        NSString *classImage = base ? RealPath(class_getImageName(base)) : nil;
        NSString *flagsImage = base ? MethodImage(base, @selector(flagsChanged:)) : nil;
        NSString *keyboardImage = base ? MethodImage(base, NSSelectorFromString(@"keyboardEvent:withType:")) : nil;
        NSString *keyDownImage = base ? MethodImage(base, @selector(keyDown:)) : nil;
        if (![classImage isEqualToString:requested] || ![flagsImage isEqualToString:requested]
            || ![keyboardImage isEqualToString:requested] || ![keyDownImage isEqualToString:requested]) {
            fprintf(stderr, "AvnView/class/method image does not belong to explicit library\n"); return 2;
        }
        Class spy = objc_allocateClassPair(base, "FreeWModifierRegressionView", 0);
        Method keyboard = class_getInstanceMethod(base, NSSelectorFromString(@"keyboardEvent:withType:"));
        Method input = class_getInstanceMethod(base, @selector(inputContext));
        if (!spy || !keyboard || !input
            || !class_addMethod(spy, NSSelectorFromString(@"keyboardEvent:withType:"), (IMP)CaptureKeyboard, method_getTypeEncoding(keyboard))
            || !class_addMethod(spy, @selector(inputContext), (IMP)InputContext, method_getTypeEncoding(input))) return 2;
        objc_registerClassPair(spy);
        if (![MethodImage(spy, @selector(flagsChanged:)) isEqualToString:requested]) return 2;
        contextSpy = [FreeWInputContextSpy new];
        failures = [NSMutableArray new];
        id<FreeWModifierView> view = [(id<FreeWModifierView>)[spy alloc] initWithParent:nullptr];
        if (!view) return 2;

        struct Spec { unsigned short code; NSEventModifierFlags flags; const char *name; } specs[] = {
            {kVK_Command, NSEventModifierFlagCommand, "left-command"},
            {kVK_RightCommand, NSEventModifierFlagCommand, "right-command"},
            {kVK_Control, NSEventModifierFlagControl, "left-control"},
            {kVK_RightControl, NSEventModifierFlagControl, "right-control"},
            {kVK_Option, NSEventModifierFlagOption, "left-option"},
            {kVK_RightOption, NSEventModifierFlagOption, "right-option"},
            {kVK_Shift, NSEventModifierFlagShift, "left-shift"},
            {kVK_RightShift, NSEventModifierFlagShift, "right-shift"},
        };
        for (const auto &spec : specs)
            Check(view, [NSString stringWithUTF8String:spec.name], 0,
                @[Flags(spec.code, spec.flags), Flags(spec.code, 0)],
                @[Key(spec.code, 0), Key(spec.code, 1)], &validModifierFailures);
        NSEventModifierFlags invalidFlags[] = {NSEventModifierFlagCommand, NSEventModifierFlagControl,
            NSEventModifierFlagOption, NSEventModifierFlagShift};
        for (int i = 0; i < 4; ++i)
            Check(view, [NSString stringWithFormat:@"nonmodifier-code0-%d", i], 0,
                @[Flags(0, invalidFlags[i]), Flags(0, 0)], @[], &invalidDispatchFailures);
        Check(view, @"nonmodifier-codeK", 0, @[Flags(0x28, NSEventModifierFlagCommand), Flags(0x28, 0)], @[], &invalidDispatchFailures);
        Check(view, @"unknown-code", 0, @[Flags(0xffff, NSEventModifierFlagShift), Flags(0xffff, 0)], @[], &invalidDispatchFailures);
        Check(view, @"state-after-invalid-press", 0,
            @[Flags(0, NSEventModifierFlagCommand), Flags(kVK_RightCommand, 0)],
            @[Key(kVK_RightCommand, 1)], &stateContinuityFailures, true);
        Check(view, @"state-after-invalid-release", NSEventModifierFlagCommand,
            @[Flags(0, 0), Flags(kVK_Command, NSEventModifierFlagCommand)],
            @[Key(kVK_Command, 0)], &stateContinuityFailures, true);
        Check(view, @"caps-lock-forwarding", 0,
            @[Flags(kVK_CapsLock, NSEventModifierFlagCapsLock), Flags(kVK_CapsLock, 0)], @[], &capsFunctionFailures);
        Check(view, @"function-forwarding", 0,
            @[Flags(kVK_Function, NSEventModifierFlagFunction), Flags(kVK_Function, 0)], @[], &capsFunctionFailures);
        Check(view, @"mixed-right-option-left-shift", 0,
            @[Flags(kVK_Shift, NSEventModifierFlagShift), Flags(kVK_RightOption, NSEventModifierFlagShift | NSEventModifierFlagOption),
                Flags(kVK_RightOption, NSEventModifierFlagShift), Flags(kVK_Shift, 0)],
            @[Key(kVK_Shift, 0), Key(kVK_RightOption, 0), Key(kVK_RightOption, 1), Key(kVK_Shift, 1)], &mixedModifierFailures);
        Check(view, @"caps-function-with-command", NSEventModifierFlagCommand,
            @[Flags(kVK_Function, NSEventModifierFlagCommand | NSEventModifierFlagFunction), Flags(kVK_Function, NSEventModifierFlagCommand),
                Flags(kVK_CapsLock, NSEventModifierFlagCommand | NSEventModifierFlagCapsLock), Flags(kVK_CapsLock, NSEventModifierFlagCommand),
                Flags(kVK_Command, 0)], @[Key(kVK_Command, 1)], &capsFunctionFailures);

        NSString *afterHash = HashFile(requested);
        if (![beforeHash isEqualToString:afterHash]) return 2;
        NSDictionary *report = @{
            @"schemaVersion": @1, @"cases": @(cases), @"libraryPath": requested, @"librarySha256": beforeHash,
            @"classImage": classImage, @"flagsChangedImage": flagsImage, @"keyboardEventImage": keyboardImage,
            @"keyDownImage": keyDownImage, @"imagesMatchExplicitLibrary": @YES,
            @"invalidDispatchFailures": @(invalidDispatchFailures), @"validModifierFailures": @(validModifierFailures),
            @"stateContinuityFailures": @(stateContinuityFailures), @"contextForwardingFailures": @(contextForwardingFailures),
            @"capsFunctionFailures": @(capsFunctionFailures), @"mixedModifierFailures": @(mixedModifierFailures),
            @"failures": failures,
            @"scope": @"actual compiled flagsChanged dispatch/context; normal letter TopLevel callback requires live app control"
        };
        NSData *json = [NSJSONSerialization dataWithJSONObject:report options:NSJSONWritingPrettyPrinted error:nil];
        if (![json writeToFile:[NSString stringWithUTF8String:argv[2]] atomically:YES]) return 2;
        fwrite(json.bytes, 1, json.length, stdout); fputc('\n', stdout);
        int result = failures.count == 0 ? 0 : 1;
        view = nil; contextSpy = nil; requests = nil; forwarded = nil; failures = nil;
        // Each explicit variant is tested in a fresh process. Never load stock and patched AvnView together.
        dlclose(library);
        return result;
    }
}
