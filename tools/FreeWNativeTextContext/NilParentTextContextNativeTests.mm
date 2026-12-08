// One hazardous selector per fresh process; source/ABI/image checks precede the call.
// This models an absent owner, not a live-window teardown race or physical IME.
#import <AppKit/AppKit.h>
#import <CommonCrypto/CommonDigest.h>
#import <objc/runtime.h>
#include <dlfcn.h>
#include <limits.h>
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>
#include <unistd.h>

@protocol FreeWNilParentView <NSTextInputClient>
- (instancetype)initWithParent:(void *)parent;
- (void)onClosed;
- (void)setText:(NSString *)text;
- (void)setSelection:(int)start :(int)end;
@end

static volatile sig_atomic_t SelectorInProgress = 0;

// No Objective-C, allocation, stdio, signal raising, or fault-address disclosure in this handler.
static void Fault(int number, siginfo_t *information, void *) {
    const char *prefix = number == SIGSEGV
        ? "{\"kind\":\"fault\",\"signal\":\"SIGSEGV\",\"signalCode\":"
        : "{\"kind\":\"fault\",\"signal\":\"SIGBUS\",\"signalCode\":";
    size_t prefixLength = number == SIGSEGV ? sizeof("{\"kind\":\"fault\",\"signal\":\"SIGSEGV\",\"signalCode\":") - 1
        : sizeof("{\"kind\":\"fault\",\"signal\":\"SIGBUS\",\"signalCode\":") - 1;
    char buffer[256]; size_t count = 0;
    for (size_t i = 0; i < prefixLength; ++i) buffer[count++] = prefix[i];
    int code = information ? information->si_code : 0;
    unsigned int magnitude = code < 0 ? 0u - (unsigned int)code : (unsigned int)code;
    if (code < 0) buffer[count++] = '-';
    char digits[16]; size_t used = 0;
    do { digits[used++] = (char)('0' + magnitude % 10); magnitude /= 10; } while (magnitude);
    while (used) buffer[count++] = digits[--used];
    const char *suffix = SelectorInProgress
        ? ",\"selectorInProgress\":true,\"termination\":\"harness-handler-exit\"}\n"
        : ",\"selectorInProgress\":false,\"termination\":\"harness-handler-exit\"}\n";
    for (size_t i = 0; suffix[i]; ++i) buffer[count++] = suffix[i];
    (void)write(STDOUT_FILENO, buffer, count);
    _exit(128 + number);
}

static void Emit(NSDictionary *value) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:value options:0 error:nil];
    if (!data) _exit(70);
    fwrite(data.bytes, 1, data.length, stdout); fputc('\n', stdout); fflush(stdout);
}
static int Fatal(NSString *reason) { Emit(@{@"kind": @"fatal", @"reason": reason}); return 64; }
static NSDictionary *Range(NSRange value) {
    return @{@"found": @(value.location != NSNotFound), @"length": @(value.length),
        @"location": value.location == NSNotFound ? (id)[NSNull null] : @(value.location)};
}
static NSString *RealPath(const char *path) {
    char resolved[PATH_MAX];
    return realpath(path, resolved) ? [NSString stringWithUTF8String:resolved] : nil;
}
static NSString *HashFile(NSString *path) {
    NSData *data = [NSData dataWithContentsOfFile:path];
    if (!data || data.length > UINT_MAX) return nil;
    unsigned char hash[CC_SHA256_DIGEST_LENGTH]; CC_SHA256(data.bytes, (CC_LONG)data.length, hash);
    char hex[CC_SHA256_DIGEST_LENGTH * 2 + 1];
    for (int i = 0; i < CC_SHA256_DIGEST_LENGTH; ++i) snprintf(hex + i * 2, 3, "%02x", hash[i]);
    return [NSString stringWithUTF8String:hex];
}
static NSString *MethodImage(Method method) {
    Dl_info image = {};
    return method && dladdr((void *)method_getImplementation(method), &image) && image.dli_fname
        ? RealPath(image.dli_fname) : nil;
}
static BOOL HasType(Method method, int index, const char *expected) {
    char *type = index < 0 ? method_copyReturnType(method) : method_copyArgumentType(method, index);
    BOOL same = type && strcmp(type, expected) == 0; free(type); return same;
}
static BOOL Signature(Method method, unsigned int arguments, const char *result) {
    return method && method_getNumberOfArguments(method) == arguments && HasType(method, -1, result);
}
static NSString *Text(id<FreeWNilParentView> view) {
    // Valid bounded range + null output is safe on BOTH the stock and existing three-hunk sources.
    return [view attributedSubstringForProposedRange:NSMakeRange(0, 4) actualRange:nullptr].string;
}

int main(int argc, char **argv) {
    struct rlimit zero = {0, 0}; if (setrlimit(RLIMIT_CORE, &zero) != 0) return 64;
    struct sigaction action = {}; action.sa_sigaction = Fault; action.sa_flags = SA_SIGINFO;
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGSEGV, &action, nullptr) != 0 || sigaction(SIGBUS, &action, nullptr) != 0) return 64;
    if (argc != 4) return 64; // explicit library, expected SHA256, exactly one case
    @autoreleasepool {
        NSString *libraryPath = RealPath(argv[1]);
        NSString *expectedHash = [NSString stringWithUTF8String:argv[2]];
        NSString *name = [NSString stringWithUTF8String:argv[3]];
        NSArray *cases = @[@"set-marked-string", @"set-marked-attributed", @"unmark",
                           @"first-rect-output", @"first-rect-null"];
        if (![cases containsObject:name] || !libraryPath || ![HashFile(libraryPath) isEqual:expectedHash])
            return Fatal(@"input-pin-or-case");
        if (NSClassFromString(@"AvnView")) return Fatal(@"native-class-already-loaded");
        if (!dlopen(libraryPath.fileSystemRepresentation, RTLD_NOW | RTLD_LOCAL)) return Fatal(@"library-load");
        Class cls = NSClassFromString(@"AvnView");
        const char *classImage = cls ? class_getImageName(cls) : nullptr;
        if (!cls || !classImage || ![RealPath(classImage) isEqual:libraryPath]) return Fatal(@"class-image");
        SEL init = @selector(initWithParent:), close = @selector(onClosed), setText = @selector(setText:);
        SEL select = @selector(setSelection::), mark = @selector(setMarkedText:selectedRange:replacementRange:);
        SEL unmark = @selector(unmarkText), rect = @selector(firstRectForCharacterRange:actualRange:);
        NSArray *selectors = @[NSStringFromSelector(init), NSStringFromSelector(close), NSStringFromSelector(setText),
            NSStringFromSelector(select), NSStringFromSelector(mark), NSStringFromSelector(unmark), NSStringFromSelector(rect),
            @"selectedRange", @"markedRange", @"hasMarkedText", @"attributedSubstringForProposedRange:actualRange:"];
        NSMutableDictionary *encodings = [NSMutableDictionary new];
        for (NSString *selector in selectors) {
            Method method = class_getInstanceMethod(cls, NSSelectorFromString(selector));
            if (![MethodImage(method) isEqual:libraryPath]) return Fatal(@"selector-image");
            encodings[selector] = [NSString stringWithUTF8String:method_getTypeEncoding(method)];
        }
        Method initialization = class_getInstanceMethod(cls, init), closing = class_getInstanceMethod(cls, close);
        Method marking = class_getInstanceMethod(cls, mark), unmarking = class_getInstanceMethod(cls, unmark);
        Method rectangle = class_getInstanceMethod(cls, rect), selecting = class_getInstanceMethod(cls, select);
        char *parentType = method_copyArgumentType(initialization, 2);
        BOOL parentPointer = parentType && parentType[0] == '^'; free(parentType);
        if (!Signature(initialization, 3, @encode(id)) || !parentPointer || !Signature(closing, 2, @encode(void))
            || !Signature(marking, 5, @encode(void)) || !HasType(marking, 2, @encode(id))
            || !HasType(marking, 3, @encode(NSRange)) || !HasType(marking, 4, @encode(NSRange))
            || !Signature(unmarking, 2, @encode(void)) || !Signature(rectangle, 4, @encode(NSRect))
            || !HasType(rectangle, 2, @encode(NSRange)) || !HasType(rectangle, 3, @encode(NSRange *))
            || !Signature(selecting, 4, @encode(void)) || !HasType(selecting, 2, @encode(int))
            || !HasType(selecting, 3, @encode(int))
            || !Signature(class_getInstanceMethod(cls, setText), 3, @encode(void))
            || !HasType(class_getInstanceMethod(cls, setText), 2, @encode(id))
            || !Signature(class_getInstanceMethod(cls, @selector(selectedRange)), 2, @encode(NSRange))
            || !Signature(class_getInstanceMethod(cls, @selector(markedRange)), 2, @encode(NSRange))
            || !Signature(class_getInstanceMethod(cls, @selector(hasMarkedText)), 2, @encode(BOOL))
            || !Signature(class_getInstanceMethod(cls, @selector(attributedSubstringForProposedRange:actualRange:)), 4, @encode(id))
            || !HasType(class_getInstanceMethod(cls, @selector(attributedSubstringForProposedRange:actualRange:)), 2, @encode(NSRange))
            || !HasType(class_getInstanceMethod(cls, @selector(attributedSubstringForProposedRange:actualRange:)), 3, @encode(NSRange *)))
            return Fatal(@"selector-signature");
        Emit(@{@"kind": @"metadata", @"protocol": @"nil-parent-text-context-v1", @"case": name,
            @"librarySHA256": expectedHash, @"classAndMethodImagesMatch": @YES, @"methodEncodings": encodings,
            @"sourceVendor": @"25062f638fc9e6446311a21fbcbfd9c08e1536e8",
            @"vendorAvnViewSHA256": @"5a4909912e8ba73ca2186f922cf20f7c6afc0c4b55b199b8084f123148471493",
            @"sourceQualification": @"Source pin is a reviewed premise, not loaded-binary source attestation.",
            @"coreLimitZero": @YES, @"faultTermination": @"SA_SIGINFO-handler-exit", @"windowCreated": @NO,
            @"activationRequested": @NO, @"screenObserved": @NO, @"physicalIme": @NO});
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyProhibited];
        id<FreeWNilParentView> view = [(id<FreeWNilParentView>)[cls alloc] initWithParent:nullptr];
        if (!view || object_getClass(view) != cls) return Fatal(@"native-view-construction");
        [view onClosed]; // Actual production method: _parent = nullptr, no private memory injection.
        [view setText:@"SAFE"]; [view setSelection:1 :3];
        if ([(NSView *)view window] != nil || ![Text(view) isEqual:@"SAFE"]
            || !NSEqualRanges(view.selectedRange, NSMakeRange(1, 2))) return Fatal(@"fixture-preflight");
        NSRange beforeMark = view.markedRange;
        NSRange actual = NSMakeRange(777, 888); NSRect answer = NSZeroRect;
        BOOL output = [name isEqual:@"first-rect-output"];
        BOOL setting = [name hasPrefix:@"set-marked"], unmarkingCase = [name isEqual:@"unmark"];
        id payload = setting ? ([name isEqual:@"set-marked-string"] ? (id)@"DRAFT"
            : [[NSAttributedString alloc] initWithString:@"DRAFT"]) : nil;
        Emit(@{@"kind": @"before-selector", @"case": name, @"constructedWithNullParent": @YES,
            @"realOnClosedReturned": @YES, @"privateMemoryModified": @NO, @"managedClientInstalled": @NO,
            @"text": Text(view), @"selected": Range(view.selectedRange), @"marked": Range(beforeMark),
            @"hasMarked": @(view.hasMarkedText), @"windowAttached": @NO, @"outPointer": @(output),
            @"actualRangeSeed": Range(actual), @"requestedRange": Range(NSMakeRange(1, 2))});
        NSString *exceptionName = nil;
        @try {
            SelectorInProgress = 1;
            if (setting) [view setMarkedText:payload selectedRange:NSMakeRange(1, 0) replacementRange:NSMakeRange(NSNotFound, 0)];
            else if (unmarkingCase) [view unmarkText];
            else answer = [view firstRectForCharacterRange:NSMakeRange(1, 2) actualRange:output ? &actual : nullptr];
            SelectorInProgress = 0;
        } @catch (NSException *exception) { SelectorInProgress = 0; exceptionName = exception.name; }
        Emit(@{@"kind": @"after-selector", @"case": name, @"text": Text(view),
            @"selected": Range(view.selectedRange), @"marked": Range(view.markedRange), @"hasMarked": @(view.hasMarkedText),
            @"actualRange": output ? (id)Range(actual) : [NSNull null],
            @"rect": @[@(answer.origin.x), @(answer.origin.y), @(answer.size.width), @(answer.size.height)],
            @"exception": exceptionName ?: (id)[NSNull null]});
        NSMutableArray *checks = [NSMutableArray new];
        void (^check)(NSString *, BOOL) = ^(NSString *key, BOOL passed) { [checks addObject:@{@"invariant": key, @"passed": @(passed)}]; };
        check(@"returned-without-exception", exceptionName == nil);
        check(@"detached-source-text-unchanged", [Text(view) isEqual:@"SAFE"]);
        check(@"detached-selection-unchanged", NSEqualRanges(view.selectedRange, NSMakeRange(1, 2)));
        if ([name hasPrefix:@"set-marked"]) check(@"absent-owner-does-not-create-mark", NSEqualRanges(view.markedRange, beforeMark));
        else if ([name isEqual:@"unmark"]) check(@"absent-owner-unmark-clears-local-mark", !view.hasMarkedText && view.markedRange.length == 0);
        else {
            check(@"absent-owner-has-no-screen-rectangle", NSEqualRects(answer, NSZeroRect));
            if (output) check(@"absent-owner-initializes-out-range", NSEqualRanges(actual, NSMakeRange(NSNotFound, 0)));
        }
        check(@"library-bytes-unchanged", [HashFile(libraryPath) isEqual:expectedHash]);
        BOOL passed = YES; for (NSDictionary *row in checks) if (![row[@"passed"] boolValue]) passed = NO;
        Emit(@{@"kind": @"result", @"case": name, @"passed": @(passed), @"checks": checks});
        view = nil;
        // Keep the Objective-C image loaded until process termination, never unload live registered classes.
        return passed ? 0 : 1;
    }
}
