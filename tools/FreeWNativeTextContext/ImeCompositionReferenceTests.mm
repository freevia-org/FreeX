// Standalone Apple reference only: no Avalonia/FreeW library, NSWindow or physical IME.
#import <AppKit/AppKit.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/resource.h>

static NSString *const InitialText = @"0123456789ABCDEFGHIJ";
static NSString *const Tag = @"FreeWReferenceSentinel";
static NSUInteger Cases = 0, Failed = 0, ObservedRangeRejections = 0;

static NSDictionary *Range(NSRange value) {
    return @{@"found": @(value.location != NSNotFound),
             @"location": value.location == NSNotFound ? (id)[NSNull null] : @(value.location),
             @"length": @(value.length)};
}
static NSRange ReadRange(NSDictionary *value) {
    return NSMakeRange([value[@"found"] boolValue] ? [value[@"location"] unsignedIntegerValue] : NSNotFound,
                       [value[@"length"] unsignedIntegerValue]);
}
static BOOL Bounded(NSRange value, NSUInteger length) {
    return value.location != NSNotFound && value.location <= length && value.length <= length - value.location;
}
static void Emit(NSDictionary *value) {
    NSError *error = nil;
    NSData *json = [NSJSONSerialization dataWithJSONObject:value options:0 error:&error];
    if (!json) { fputs("{\"kind\":\"fatal\",\"error\":\"json-encoding\"}\n", stdout); fflush(stdout); exit(70); }
    fwrite(json.bytes, 1, json.length, stdout); fputc('\n', stdout); fflush(stdout);
}
static void Check(NSMutableArray *checks, NSString *name, BOOL passed) {
    [checks addObject:@{@"invariant": name, @"passed": @(passed)}];
}

@interface Probe : NSObject
@property(strong) NSTextView *view;
@property(strong) NSMutableArray *edits;
@property(strong) id observer;
- (NSDictionary *)snapshot:(NSString *)label;
@end
@implementation Probe
- (instancetype)init {
    if ((self = [super init])) {
        _view = [[NSTextView alloc] initWithFrame:NSMakeRect(0, 0, 500, 200)];
        [_view setEditable:YES]; [_view setSelectable:YES]; [_view setRichText:YES];
        NSMutableAttributedString *text = [[NSMutableAttributedString alloc] initWithString:InitialText];
        [text addAttribute:Tag value:@"prefix" range:NSMakeRange(0, 4)];
        [text addAttribute:Tag value:@"suffix" range:NSMakeRange(16, 4)];
        [[_view textStorage] setAttributedString:text];
        [_view setSelectedRange:NSMakeRange(8, 3)];
        _edits = [NSMutableArray new];
        NSMutableArray *events = _edits;
        _observer = [[NSNotificationCenter defaultCenter] addObserverForName:NSTextStorageDidProcessEditingNotification
            object:_view.textStorage queue:nil usingBlock:^(NSNotification *notification) {
                NSTextStorage *storage = notification.object;
                if (storage.editedMask & NSTextStorageEditedCharacters)
                    [events addObject:@{@"range": Range(storage.editedRange), @"delta": @(storage.changeInLength)}];
            }];
    }
    return self;
}
- (void)dealloc { if (_observer) [[NSNotificationCenter defaultCenter] removeObserver:_observer]; }
- (NSDictionary *)snapshot:(NSString *)label {
    NSMutableArray *tags = [NSMutableArray new];
    NSTextStorage *storage = self.view.textStorage;
    [storage enumerateAttribute:Tag inRange:NSMakeRange(0, storage.length) options:0
        usingBlock:^(id value, NSRange range, BOOL *stop) {
            if (value) [tags addObject:@{@"value": value, @"range": Range(range)}];
        }];
    return @{@"stage": label, @"text": [storage.string copy], @"utf16Length": @(storage.length),
             @"selected": Range(self.view.selectedRange), @"marked": Range(self.view.markedRange),
             @"hasMarked": @(self.view.hasMarkedText), @"windowAttached": @(self.view.window != nil),
             @"syntheticAttributes": tags, @"characterEditNotifications": [self.edits copy]};
}
@end

static void Stage(Probe *probe, NSMutableDictionary *data, NSString *label) {
    [data[@"stages"] addObject:[probe snapshot:label]];
}
static NSDictionary *Last(NSDictionary *data) { return [data[@"stages"] lastObject]; }
static void RelativeSelection(NSDictionary *state, NSRange relative, NSMutableArray *checks) {
    NSRange mark = ReadRange(state[@"marked"]), selection = ReadRange(state[@"selected"]);
    Check(checks, @"marked-text-present", [state[@"hasMarked"] boolValue]);
    Check(checks, @"selection-relative-to-new-mark", mark.location != NSNotFound &&
          selection.location == mark.location + relative.location && selection.length == relative.length);
}
static void Mark(Probe *probe, NSString *text, NSRange selection, NSRange replacement) {
    NSAttributedString *value = [[NSAttributedString alloc] initWithString:text attributes:@{Tag: @"marked-input"}];
    [probe.view setMarkedText:value selectedRange:selection replacementRange:replacement];
}
static void RunCase(NSString *name, void (^action)(Probe *, NSMutableDictionary *),
                    void (^verify)(NSDictionary *, NSMutableArray *), BOOL observeRangeRejection = NO) {
    @autoreleasepool {
        NSMutableDictionary *data = [@{@"stages": [NSMutableArray new]} mutableCopy];
        @try {
            Probe *probe = [Probe new];
            Stage(probe, data, @"initial");
            action(probe, data);
        } @catch (NSException *exception) {
            // Names only; never reason/callstack/system font/host path diagnostics.
            data[@"exception"] = exception.name ?: @"unknown";
        }
        // Actual observations are flushed before evaluating ANY expected semantic invariant.
        Emit(@{@"kind": @"observation", @"case": name, @"data": data});
        NSMutableArray *checks = [NSMutableArray new];
        BOOL rangeRejection = observeRangeRejection && [data[@"rangeProbeStarted"] boolValue]
            && ![data[@"rangeProbeCompleted"] boolValue] && [data[@"exception"] isEqual:NSRangeException];
        if (rangeRejection) ++ObservedRangeRejections;
        Check(checks, @"no-unexpected-selector-exception", data[@"exception"] == nil || rangeRejection);
        Check(checks, @"initial-snapshot-recorded", [data[@"stages"] count] > 0);
        for (NSDictionary *state in data[@"stages"]) {
            NSUInteger length = [state[@"utf16Length"] unsignedIntegerValue];
            NSRange selected = ReadRange(state[@"selected"]), marked = ReadRange(state[@"marked"]);
            Check(checks, @"unattached-reference-view", ![state[@"windowAttached"] boolValue]);
            Check(checks, @"selection-in-storage", selected.location == NSNotFound || Bounded(selected, length));
            Check(checks, @"mark-state-in-storage", [state[@"hasMarked"] boolValue]
                  ? Bounded(marked, length) : marked.location == NSNotFound);
        }
        if (!data[@"exception"] && verify) verify(data, checks);
        BOOL passed = YES;
        for (NSDictionary *check in checks) if (![check[@"passed"] boolValue]) passed = NO;
        ++Cases; if (!passed) ++Failed;
        Emit(@{@"kind": @"result", @"case": name, @"passed": @(passed),
               @"observedRangeRejection": @(rangeRejection), @"checks": checks});
    }
}

// Changed-length reference observations only: selectedRange rebasing is not a golden.
static void RunInsertRebaseCases(void) {
    NSArray *vectors = @[
        @{@"case": @"insert-before-shorter", @"replacement": Range(NSMakeRange(4, 3)), @"text": @"X"},
        @{@"case": @"insert-before-longer", @"replacement": Range(NSMakeRange(4, 3)), @"text": @"LONGER"},
        @{@"case": @"insert-overlap-left-shorter", @"replacement": Range(NSMakeRange(10, 2)), @"text": @"X"},
        @{@"case": @"insert-overlap-left-longer", @"replacement": Range(NSMakeRange(10, 2)), @"text": @"LONGER"},
        @{@"case": @"insert-selection-shorter", @"replacement": Range(NSMakeRange(11, 2)), @"text": @"X"},
        @{@"case": @"insert-selection-longer", @"replacement": Range(NSMakeRange(11, 2)), @"text": @"LONGER"},
        @{@"case": @"insert-after-shorter", @"replacement": Range(NSMakeRange(15, 3)), @"text": @"X"},
        @{@"case": @"insert-after-longer", @"replacement": Range(NSMakeRange(15, 3)), @"text": @"LONGER"},
    ];
    for (NSDictionary *vector in vectors) {
        NSRange replacement = ReadRange(vector[@"replacement"]);
        NSString *text = vector[@"text"];
        RunCase(vector[@"case"], ^(Probe *p, NSMutableDictionary *d) {
            [p.view setSelectedRange:NSMakeRange(11, 2)]; Stage(p, d, @"selected-before-insert");
            d[@"replacement"] = vector[@"replacement"];
            d[@"insertedText"] = text;
            [p.view insertText:text replacementRange:replacement]; Stage(p, d, @"inserted");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            NSDictionary *before = d[@"stages"][1];
            Check(c, @"explicit-selection-established", [before[@"selected"] isEqual:Range(NSMakeRange(11, 2))]);
            NSString *expected = [InitialText stringByReplacingCharactersInRange:replacement withString:text];
            Check(c, @"explicit-insert-storage-range", [Last(d)[@"text"] isEqual:expected]);
            Check(c, @"insert-leaves-no-mark", ![Last(d)[@"hasMarked"] boolValue]);
            // Observe the actual selectedRange and edit notifications; do not infer rebasing.
        });
    }
}

// Observation-first extension: an active mark and an explicit absolute CURRENT-storage
// insert range are independent state. No predicted final selection/storage golden is used.
static void RunActiveMarkInsertCases(void) {
    NSArray *vectors = @[
        @{@"case": @"marked-insert-before-shorter", @"replacement": Range(NSMakeRange(4, 3)), @"text": @"X"},
        @{@"case": @"marked-insert-before-longer", @"replacement": Range(NSMakeRange(4, 3)), @"text": @"LONGER"},
        @{@"case": @"marked-insert-overlap-left-shorter", @"replacement": Range(NSMakeRange(10, 3)), @"text": @"X"},
        @{@"case": @"marked-insert-overlap-left-longer", @"replacement": Range(NSMakeRange(10, 3)), @"text": @"LONGER"},
        @{@"case": @"marked-insert-exact-mark-shorter", @"replacement": Range(NSMakeRange(11, 5)), @"text": @"X"},
        @{@"case": @"marked-insert-exact-mark-longer", @"replacement": Range(NSMakeRange(11, 5)), @"text": @"LONGER"},
        @{@"case": @"marked-insert-after-shorter", @"replacement": Range(NSMakeRange(19, 3)), @"text": @"X"},
        @{@"case": @"marked-insert-after-longer", @"replacement": Range(NSMakeRange(19, 3)), @"text": @"LONGER"},
    ];
    for (NSDictionary *vector in vectors) {
        RunCase(vector[@"case"], ^(Probe *p, NSMutableDictionary *d) {
            d[@"inputs"] = @{@"initialText": InitialText, @"initialSelection": Range(NSMakeRange(11, 2)),
                @"markedText": @"DRAFT", @"selectedInNewMark": Range(NSMakeRange(2, 1)),
                @"markedReplacement": Range(NSMakeRange(NSNotFound, 0)),
                @"insertReplacement": vector[@"replacement"], @"insertText": vector[@"text"]};
            [p.view setSelectedRange:NSMakeRange(11, 2)]; Stage(p, d, @"selected-before-mark");
            @try { Mark(p, @"DRAFT", NSMakeRange(2, 1), NSMakeRange(NSNotFound, 0)); }
            @finally { Stage(p, d, @"after-mark"); }
            @try { [p.view insertText:vector[@"text"] replacementRange:ReadRange(vector[@"replacement"])]; }
            @finally { Stage(p, d, @"after-insert"); }
        }, ^(NSDictionary *d, NSMutableArray *c) {
            Check(c, @"initial-selection-established", [d[@"stages"][1][@"selected"] isEqual:Range(NSMakeRange(11, 2))]);
            RelativeSelection(d[@"stages"][2], NSMakeRange(2, 1), c);
            // Final storage, selection, mark and notifications remain observations. In particular
            // do not infer whether an earlier mark is first removed, accepted or independently kept.
        });
    }
}

int main(int argc, const char *argv[]) {
    BOOL insertRebase = argc == 3 && strcmp(argv[1], "--case-set") == 0
        && strcmp(argv[2], "insert-rebase-v1") == 0;
    BOOL activeMarkInsert = argc == 3 && strcmp(argv[1], "--case-set") == 0
        && strcmp(argv[2], "active-mark-insert-v1") == 0;
    if (argc != 1 && !insertRebase && !activeMarkInsert) {
        fputs("{\"kind\":\"fatal\",\"error\":\"unknown-case-set\"}\n", stdout);
        return 64;
    }
    NSString *protocol = activeMarkInsert ? @"ime-active-mark-insert-v1" : insertRebase ? @"ime-insert-rebase-v1" : @"ime-reference-v1";
    struct rlimit zero = {0, 0}; setrlimit(RLIMIT_CORE, &zero);
    @autoreleasepool {
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyProhibited];
        NSOperatingSystemVersion os = NSProcessInfo.processInfo.operatingSystemVersion;
        Emit(@{@"kind": @"metadata", @"protocol": protocol, @"reference": @"NSTextView",
               @"osMajor": @(os.majorVersion), @"osMinor": @(os.minorVersion), @"osPatch": @(os.patchVersion),
               @"appKitVersion": @(NSAppKitVersionNumber), @"windowCreated": @NO,
               @"screenObserved": @NO, @"physicalIme": @NO});

        if (activeMarkInsert) {
            RunActiveMarkInsertCases();
        } else if (insertRebase) {
            RunInsertRebaseCases();
        } else {
        RunCase(@"initial-mark-unspecified", ^(Probe *p, NSMutableDictionary *d) {
            d[@"selectedInNewMark"] = Range(NSMakeRange(1, 0));
            d[@"replacement"] = Range(NSMakeRange(NSNotFound, 0));
            Mark(p, @"xy", NSMakeRange(1, 0), NSMakeRange(NSNotFound, 0));
            Stage(p, d, @"marked");
        }, ^(NSDictionary *d, NSMutableArray *c) { RelativeSelection(Last(d), NSMakeRange(1, 0), c); });

        RunCase(@"repeated-mark-utf16-selection", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"m\U0001F603n", NSMakeRange(3, 0), NSMakeRange(NSNotFound, 0));
            Stage(p, d, @"first-mark");
            d[@"selectedInNewMark"] = Range(NSMakeRange(1, 2));
            Mark(p, @"q\U0001F603rs", NSMakeRange(1, 2), NSMakeRange(NSNotFound, 0));
            Stage(p, d, @"updated-mark");
        }, ^(NSDictionary *d, NSMutableArray *c) { RelativeSelection(Last(d), NSMakeRange(1, 2), c); });

        RunCase(@"explicit-replacement-unmarked", ^(Probe *p, NSMutableDictionary *d) {
            [p.view setSelectedRange:NSMakeRange(11, 2)]; Stage(p, d, @"nonzero-selection");
            d[@"replacement"] = Range(NSMakeRange(4, 3));
            d[@"rangeProbeStarted"] = @YES;
            Mark(p, @"UV", NSMakeRange(1, 1), NSMakeRange(4, 3));
            d[@"rangeProbeCompleted"] = @YES;
            Stage(p, d, @"marked");
        }, nil, YES); // A range rejection is also an observed reference answer, not a golden.

        RunCase(@"explicit-replacement-existing-mark", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"abcd", NSMakeRange(1, 0), NSMakeRange(NSNotFound, 0)); Stage(p, d, @"first-mark");
            d[@"replacement"] = Range(NSMakeRange(1, 2));
            // Both storage offset1 and marked-relative offset1 are in bounds and differ visibly.
            d[@"rangeProbeStarted"] = @YES;
            Mark(p, @"Z", NSMakeRange(0, 0), NSMakeRange(1, 2));
            d[@"rangeProbeCompleted"] = @YES;
            Stage(p, d, @"explicit-update");
        }, nil, YES);

        RunCase(@"insert-explicit-replacement", ^(Probe *p, NSMutableDictionary *d) {
            [p.view setSelectedRange:NSMakeRange(11, 2)]; Stage(p, d, @"nonzero-selection");
            d[@"replacement"] = Range(NSMakeRange(4, 3));
            [p.view insertText:@"COM" replacementRange:NSMakeRange(4, 3)]; Stage(p, d, @"inserted");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            Check(c, @"explicit-insert-storage-range", [Last(d)[@"text"] isEqualToString:@"0123COM789ABCDEFGHIJ"]);
            Check(c, @"insert-leaves-no-mark", ![Last(d)[@"hasMarked"] boolValue]);
        });

        RunCase(@"final-insert-after-mark", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"temp", NSMakeRange(2, 0), NSMakeRange(NSNotFound, 0)); Stage(p, d, @"pending");
            [p.view insertText:@"DONE" replacementRange:NSMakeRange(NSNotFound, 0)]; Stage(p, d, @"final-insert");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            Check(c, @"final-insert-leaves-no-mark", ![Last(d)[@"hasMarked"] boolValue]);
            Check(c, @"final-input-inserted-once", [[Last(d)[@"text"] componentsSeparatedByString:@"DONE"] count] == 2);
        });

        RunCase(@"unmark-accept-and-repeat", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"accept", NSMakeRange(2, 1), NSMakeRange(NSNotFound, 0)); Stage(p, d, @"pending");
            [p.view unmarkText]; Stage(p, d, @"unmarked");
            [p.view unmarkText]; Stage(p, d, @"repeated-unmark");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            NSArray *s = d[@"stages"];
            Check(c, @"unmark-retains-storage-text", [s[1][@"text"] isEqual:s[2][@"text"]]);
            Check(c, @"unmark-clears-mark", ![s[2][@"hasMarked"] boolValue]);
            Check(c, @"repeated-unmark-no-text-or-selection-change", [s[2][@"text"] isEqual:s[3][@"text"]] && [s[2][@"selected"] isEqual:s[3][@"selected"]]);
        });

        RunCase(@"context-discard-observation", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"discard", NSMakeRange(3, 0), NSMakeRange(NSNotFound, 0)); Stage(p, d, @"pending");
            NSTextInputContext *context = p.view.inputContext; d[@"contextPresent"] = @(context != nil);
            if (context) [context discardMarkedText]; Stage(p, d, @"context-discard");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            Check(c, @"input-context-available", [d[@"contextPresent"] boolValue]);
            // Discard disposition is an observation, never assumed to mean storage rollback.
        });

        RunCase(@"receiver-reset-then-discard", ^(Probe *p, NSMutableDictionary *d) {
            Mark(p, @"reset", NSMakeRange(1, 0), NSMakeRange(NSNotFound, 0)); Stage(p, d, @"pending");
            [p.view setString:InitialText]; [p.view setSelectedRange:NSMakeRange(8, 3)]; Stage(p, d, @"explicit-receiver-reset");
            NSTextInputContext *context = p.view.inputContext; d[@"contextPresent"] = @(context != nil);
            if (context) [context discardMarkedText]; Stage(p, d, @"context-discard-after-reset");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            Check(c, @"explicit-reset-sets-storage", [d[@"stages"][2][@"text"] isEqual:InitialText]);
            Check(c, @"input-context-available", [d[@"contextPresent"] boolValue]);
        });

        RunCase(@"substring-actual-range", ^(Probe *p, NSMutableDictionary *d) {
            NSMutableArray *queries = [NSMutableArray new]; d[@"queries"] = queries;
            NSArray *requests = @[@{ @"range": Range(NSMakeRange(4, 5)), @"out": @YES },
                                  @{ @"range": Range(NSMakeRange(4, 5)), @"out": @NO },
                                  @{ @"range": Range(NSMakeRange(18, 99)), @"out": @YES },
                                  @{ @"range": Range(NSMakeRange(23, 1)), @"out": @YES }];
            for (NSDictionary *request in requests) {
                NSRange proposed = ReadRange(request[@"range"]), actual = NSMakeRange(777, 888);
                BOOL hasOut = [request[@"out"] boolValue];
                NSAttributedString *answer = [p.view attributedSubstringForProposedRange:proposed actualRange:hasOut ? &actual : nullptr];
                [queries addObject:@{@"source": [p.view.string copy], @"proposed": Range(proposed),
                    @"outPresent": @(hasOut), @"outSeed": Range(NSMakeRange(777, 888)),
                    @"actual": hasOut ? (id)Range(actual) : [NSNull null], @"text": answer ? answer.string : (id)[NSNull null]}];
            }
            [p.view setString:@"AB\U0001F603CDEF"];
            NSRange actual = NSMakeRange(777, 888), proposed = NSMakeRange(2, 2);
            NSAttributedString *answer = [p.view attributedSubstringForProposedRange:proposed actualRange:&actual];
            [queries addObject:@{@"source": [p.view.string copy], @"proposed": Range(proposed), @"outPresent": @YES,
                @"outSeed": Range(NSMakeRange(777, 888)), @"actual": Range(actual), @"text": answer ? answer.string : (id)[NSNull null]}];
            Stage(p, d, @"unicode-storage");
        }, ^(NSDictionary *d, NSMutableArray *c) {
            for (NSDictionary *q in d[@"queries"]) {
                NSString *source = q[@"source"]; NSRange proposed = ReadRange(q[@"proposed"]);
                if (proposed.location > source.length)
                    Check(c, @"outside-storage-substring-is-nil", q[@"text"] == [NSNull null]);
                // A nil answer supplies no represented range; never interpret its out seed.
                if (q[@"text"] != [NSNull null] && [q[@"outPresent"] boolValue]) {
                    NSRange actual = ReadRange(q[@"actual"]);
                    BOOL bounded = Bounded(actual, source.length);
                    Check(c, @"actual-substring-range-in-storage", bounded);
                    Check(c, @"returned-text-agrees-with-actual-not-seeded-out", bounded && [[source substringWithRange:actual] isEqual:q[@"text"]]);
                } else if (q[@"text"] != [NSNull null])
                    Check(c, @"null-out-does-not-change-valid-substring", [q[@"text"] isEqual:@"45678"]);
            }
        });

        }

        Emit(@{@"kind": @"summary", @"protocol": protocol, @"cases": @(Cases), @"failed": @(Failed),
               @"observedRangeRejections": @(ObservedRangeRejections)});
        return Failed ? 1 : 0;
    }
}
