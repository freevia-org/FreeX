// SOURCE-ONLY V2 DRAFT: selector-correct regression for the explicit library.
// Requires review, compilation and execution against each new stock/patched library separately.
#import <AppKit/AppKit.h>
#import <Carbon/Carbon.h>
#import <CommonCrypto/CommonDigest.h>
#import <objc/runtime.h>
#include <dlfcn.h>
#include <limits.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

@protocol FreeWModifierView
- (instancetype)initWithParent:(void *)parent;
- (void)setModifiers:(NSEventModifierFlags)flags;
- (void)flagsChanged:(NSEvent *)event;
- (void)keyboardEvent:(NSEvent *)event withType:(int)type;
@end

static NSMutableArray<NSDictionary *> *requests;
static NSMutableArray<NSEvent *> *forwarded;
static NSMutableArray<NSString *> *failures;
static NSMutableArray<NSDictionary *> *caseReports;
static int cases;
static int invalidHintTransitionFailures, validModifierFailures, stateContinuityFailures;
static int contextForwardingFailures, capsFunctionFailures, mixedModifierFailures;
static int unexpectedFlagsDispatchFailures, ordinaryForwardingFailures;

@interface FreeWInputContextSpy : NSObject
- (BOOL)handleEvent:(NSEvent *)event;
@end
@implementation FreeWInputContextSpy
- (BOOL)handleEvent:(NSEvent *)event { [forwarded addObject:event]; return NO; }
@end
static FreeWInputContextSpy *contextSpy;

// Intercept ONLY the new dispatch selector. The real two-argument wrapper stays inherited.
static void CaptureKeyboardScan(id self, SEL selector, NSEvent *event, int type, uint16_t scanCode) {
    [requests addObject:@{ @"selectedScanCode": @(scanCode), @"originalEventCode": @(event.keyCode),
        @"type": @(type), @"eventType": @(event.type), @"eventFlags": @(event.modifierFlags),
        @"selector": NSStringFromSelector(selector) }];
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
static NSEvent *Ordinary(unsigned short code, NSEventType type) {
    return [NSEvent keyEventWithType:type location:NSZeroPoint modifierFlags:0 timestamp:1
        windowNumber:0 context:nil characters:@"a" charactersIgnoringModifiers:@"a" isARepeat:NO keyCode:code];
}
static NSDictionary *Key(unsigned short code, int type) {
    // Independent manual vectors: pinned avn.idl KeyDown=0, KeyUp=1.
    return @{ @"selectedScanCode": @(code), @"type": @(type) };
}
static BOOL DispatchesMatch(NSArray<NSDictionary *> *expected) {
    if (requests.count != expected.count) return NO;
    for (NSUInteger i = 0; i < expected.count; ++i)
        if (![requests[i][@"selectedScanCode"] isEqual:expected[i][@"selectedScanCode"]]
            || ![requests[i][@"type"] isEqual:expected[i][@"type"]]) return NO;
    return YES;
}
static NSArray<NSDictionary *> *EventRecords(NSArray<NSEvent *> *events) {
    NSMutableArray *result = [NSMutableArray new];
    for (NSEvent *event in events)
        [result addObject:@{ @"originalEventCode": @(event.keyCode), @"eventType": @(event.type),
            @"eventFlags": @(event.modifierFlags) }];
    return result;
}
static BOOL HasType(Method method, int index, const char *expected) {
    char *actual = index < 0 ? method_copyReturnType(method) : method_copyArgumentType(method, index);
    BOOL same = actual != nullptr && strcmp(actual, expected) == 0;
    free(actual);
    return same;
}
static BOOL ScanSelectorSignature(Method method) {
    return method && method_getNumberOfArguments(method) == 5
        && HasType(method, -1, @encode(void)) && HasType(method, 0, @encode(id))
        && HasType(method, 1, @encode(SEL)) && HasType(method, 2, @encode(id))
        // avn.idl's nonnegative C++ enum may encode signed or unsigned int.
        // Both pass 32-bit 0/1 values in the existing capture ABI; record actual encoding.
        && (HasType(method, 3, @encode(int)) || HasType(method, 3, @encode(unsigned int)))
        && HasType(method, 4, @encode(uint16_t));
}
static BOOL ModifierCode(unsigned short code) {
    return code == kVK_Command || code == kVK_RightCommand || code == kVK_Control || code == kVK_RightControl
        || code == kVK_Option || code == kVK_RightOption || code == kVK_Shift || code == kVK_RightShift
        || code == kVK_CapsLock || code == kVK_Function;
}
static void Check(id<FreeWModifierView> view, NSString *name, NSEventModifierFlags initial,
    NSArray<NSEvent *> *events, NSArray<NSDictionary *> *expected, int *bucket) {
    cases++;
    requests = [NSMutableArray new];
    forwarded = [NSMutableArray new];
    NSUInteger failuresBefore = failures.count;
    BOOL sameForwarding = NO;
    BOOL onlyModifierScanCodes = YES;
    @try {
        [view setModifiers:initial];
        for (NSEvent *event in events) {
            if (event == nil || event.type != NSEventTypeFlagsChanged)
                @throw [NSException exceptionWithName:@"InvalidTestEvent" reason:name userInfo:nil];
            [view flagsChanged:event];
        }
        // Every request is checked, in order. Never filter state-only or printable requests.
        if (!DispatchesMatch(expected)) {
            (*bucket)++;
            [failures addObject:[name stringByAppendingString:@": wrong selected scan-code/type requests"]];
        }
        for (NSDictionary *request in requests)
            onlyModifierScanCodes &= ModifierCode([request[@"selectedScanCode"] unsignedShortValue]);
        if (!onlyModifierScanCodes) {
            unexpectedFlagsDispatchFailures++;
            [failures addObject:[name stringByAppendingString:@": flagsChanged dispatched a nonmodifier scan code"]];
        }
        sameForwarding = forwarded.count == events.count;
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
    [caseReports addObject:@{ @"name": name, @"initialFlags": @(initial), @"inputEvents": EventRecords(events),
        @"manualExpected": expected, @"actualRequests": [requests copy],
        @"originalContextForwardOnceInOrder": @(sameForwarding),
        @"onlyModifierScanCodes": @(onlyModifierScanCodes), @"passed": @(failures.count == failuresBefore) }];
}
static void CheckOrdinaryForwarding(id<FreeWModifierView> view) {
    NSString *name = @"ordinary-two-argument-forwarding";
    cases++;
    requests = [NSMutableArray new];
    forwarded = [NSMutableArray new];
    NSUInteger failuresBefore = failures.count;
    NSArray *events = @[Ordinary(kVK_ANSI_A, NSEventTypeKeyDown), Ordinary(kVK_ANSI_A, NSEventTypeKeyUp)];
    NSArray *expected = @[Key(kVK_ANSI_A, 0), Key(kVK_ANSI_A, 1)];
    @try {
        [view keyboardEvent:events[0] withType:0];
        [view keyboardEvent:events[1] withType:1];
        BOOL originalCodesMatch = requests.count == events.count;
        for (NSUInteger i = 0; originalCodesMatch && i < events.count; ++i)
            originalCodesMatch = [requests[i][@"originalEventCode"] unsignedShortValue] == [events[i] keyCode];
        if (!DispatchesMatch(expected) || !originalCodesMatch || forwarded.count != 0) {
            ordinaryForwardingFailures++;
            [failures addObject:[name stringByAppendingString:@": inherited wrapper did not reach scan-code selector exactly"]];
        }
    } @catch (NSException *exception) {
        ordinaryForwardingFailures++;
        [failures addObject:[NSString stringWithFormat:@"%@: %@", name, exception.name]];
    }
    [caseReports addObject:@{ @"name": name, @"inputEvents": EventRecords(events), @"manualExpected": expected,
        @"actualRequests": [requests copy], @"contextForwardCount": @(forwarded.count),
        @"passed": @(failures.count == failuresBefore) }];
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
        SEL scanSelector = NSSelectorFromString(@"keyboardEvent:withType:scanCode:");
        Method scanMethod = base ? class_getInstanceMethod(base, scanSelector) : nullptr;
        NSString *scanImage = base ? MethodImage(base, scanSelector) : nil;
        NSString *keyDownImage = base ? MethodImage(base, @selector(keyDown:)) : nil;
        if (![classImage isEqualToString:requested] || ![flagsImage isEqualToString:requested]
            || ![keyboardImage isEqualToString:requested] || ![scanImage isEqualToString:requested]
            || ![keyDownImage isEqualToString:requested] || !ScanSelectorSignature(scanMethod)) {
            fprintf(stderr, "AvnView/class/method image does not belong to explicit library\n"); return 2;
        }
        Class spy = objc_allocateClassPair(base, "FreeWModifierRegressionViewV2", 0);
        Method keyboard = class_getInstanceMethod(base, NSSelectorFromString(@"keyboardEvent:withType:"));
        Method input = class_getInstanceMethod(base, @selector(inputContext));
        if (!spy || !keyboard || !input
            || !class_addMethod(spy, scanSelector, (IMP)CaptureKeyboardScan, method_getTypeEncoding(scanMethod))
            || !class_addMethod(spy, @selector(inputContext), (IMP)InputContext, method_getTypeEncoding(input))) return 2;
        objc_registerClassPair(spy);
        if (![MethodImage(spy, @selector(flagsChanged:)) isEqualToString:requested]
            || ![MethodImage(spy, NSSelectorFromString(@"keyboardEvent:withType:")) isEqualToString:requested]
            || method_getImplementation(class_getInstanceMethod(spy, NSSelectorFromString(@"keyboardEvent:withType:")))
                != method_getImplementation(keyboard)
            || method_getImplementation(class_getInstanceMethod(spy, scanSelector)) != (IMP)CaptureKeyboardScan) return 2;
        NSString *captureImage = MethodImage(spy, scanSelector);
        if (captureImage == nil || [captureImage isEqualToString:requested]) return 2;
        contextSpy = [FreeWInputContextSpy new];
        failures = [NSMutableArray new];
        caseReports = [NSMutableArray new];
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
        // Manual vectors, independent of ModifierKeyTransitions.h / its classifier.
        unsigned short invalidExpectedCodes[] = {kVK_Command, kVK_Control, kVK_Option, kVK_Shift};
        for (int i = 0; i < 4; ++i)
            Check(view, [NSString stringWithFormat:@"nonmodifier-code0-%d", i], 0,
                @[Flags(0, invalidFlags[i]), Flags(0, 0)],
                @[Key(invalidExpectedCodes[i], 0), Key(invalidExpectedCodes[i], 1)], &invalidHintTransitionFailures);
        Check(view, @"nonmodifier-codeK", 0, @[Flags(0x28, NSEventModifierFlagCommand), Flags(0x28, 0)],
            @[Key(kVK_Command, 0), Key(kVK_Command, 1)], &invalidHintTransitionFailures);
        Check(view, @"unknown-code", 0, @[Flags(0xffff, NSEventModifierFlagShift), Flags(0xffff, 0)],
            @[Key(kVK_Shift, 0), Key(kVK_Shift, 1)], &invalidHintTransitionFailures);
        Check(view, @"state-after-invalid-press", 0,
            @[Flags(0, NSEventModifierFlagCommand), Flags(kVK_RightCommand, 0)],
            @[Key(kVK_Command, 0), Key(kVK_Command, 1)], &stateContinuityFailures);
        Check(view, @"state-after-invalid-release", NSEventModifierFlagCommand,
            @[Flags(0, 0), Flags(kVK_Command, NSEventModifierFlagCommand)],
            @[Key(kVK_Command, 1), Key(kVK_Command, 0)], &stateContinuityFailures);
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

        CheckOrdinaryForwarding(view);

        NSString *afterHash = HashFile(requested);
        if (![beforeHash isEqualToString:afterHash]) return 2;
        NSDictionary *report = @{
            @"schemaVersion": @2, @"contract": @"AvnView.FlagsChanged.ScanCodeV2", @"cases": @(cases), @"libraryPath": requested, @"librarySha256": beforeHash,
            @"classImage": classImage, @"flagsChangedImage": flagsImage, @"keyboardEventImage": keyboardImage,
            @"keyDownImage": keyDownImage, @"scanCodeMethodImage": scanImage, @"scanCodeCaptureImage": captureImage,
            @"keyboardEventTypeEncoding": @(method_getTypeEncoding(keyboard)),
            @"scanCodeMethodTypeEncoding": @(method_getTypeEncoding(scanMethod)),
            @"scanCodeMethodArgumentCount": @(method_getNumberOfArguments(scanMethod)),
            @"rawKeyTypeAcceptedEncodings": @[@(@encode(int)), @(@encode(unsigned int))],
            @"scanCodeArgumentType": @(@encode(uint16_t)), @"inheritedTwoArgumentWrapper": @YES,
            @"imagesMatchExplicitLibrary": @YES,
            @"invalidHintTransitionFailures": @(invalidHintTransitionFailures),
            @"unexpectedFlagsDispatchFailures": @(unexpectedFlagsDispatchFailures),
            @"ordinaryForwardingFailures": @(ordinaryForwardingFailures), @"validModifierFailures": @(validModifierFailures),
            @"stateContinuityFailures": @(stateContinuityFailures), @"contextForwardingFailures": @(contextForwardingFailures),
            @"capsFunctionFailures": @(capsFunctionFailures), @"mixedModifierFailures": @(mixedModifierFailures),
            @"failures": failures, @"caseResults": caseReports,
            @"scope": @"explicit-library flagsChanged requests at scanCode selector, original-context forwarding, inherited ordinary wrapper canary; no actual TopLevel/raw managed callback, IME/ControlTab or foreground typing proof"
        };
        NSData *json = [NSJSONSerialization dataWithJSONObject:report options:NSJSONWritingPrettyPrinted error:nil];
        if (![json writeToFile:[NSString stringWithUTF8String:argv[2]] atomically:YES]) return 2;
        fwrite(json.bytes, 1, json.length, stdout); fputc('\n', stdout);
        int result = failures.count == 0 ? 0 : 1;
        view = nil; contextSpy = nil; requests = nil; forwarded = nil; failures = nil; caseReports = nil;
        // Each explicit variant is tested in a fresh process. Never load stock and patched AvnView together.
        dlclose(library);
        return result;
    }
}
