#import <AVFoundation/AVFoundation.h>
#import <CommonCrypto/CommonDigest.h>
#import <CoreFoundation/CoreFoundation.h>
#include <math.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>

// Signal handlers only set flags. All synthesizer operations run on the native run loop.
static volatile sig_atomic_t pauseRequested, resumeRequested, stopRequested;
static void Control(int signalNumber) {
    if (signalNumber == SIGUSR1) pauseRequested = 1;
    else if (signalNumber == SIGUSR2) resumeRequested = 1;
    else stopRequested = 1;
}
static void Emit(NSDictionary *event) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:event options:0 error:nil];
    if (data) { fwrite(data.bytes, 1, data.length, stdout); fputc('\n', stdout); fflush(stdout); }
}
static void OnRunLoop(void (^work)(void)) {
    if (NSThread.isMainThread) work();
    else {
        CFRunLoopPerformBlock(CFRunLoopGetMain(), kCFRunLoopDefaultMode, work);
        CFRunLoopWakeUp(CFRunLoopGetMain());
    }
}
static BOOL SplitsSurrogate(NSString *text, NSUInteger offset) {
    if (offset == 0 || offset >= text.length) return NO;
    unichar before = [text characterAtIndex:offset - 1], after = [text characterAtIndex:offset];
    return before >= 0xD800 && before <= 0xDBFF && after >= 0xDC00 && after <= 0xDFFF;
}
static int Fail(NSString *reason) { Emit(@{@"event": @"error", @"reason": reason}); return 2; }
static NSString *Digest(NSData *data) {
    unsigned char hash[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256(data.bytes, (CC_LONG)data.length, hash);
    NSMutableString *result = [NSMutableString stringWithCapacity:2 * sizeof hash];
    for (size_t i = 0; i < sizeof hash; i++) [result appendFormat:@"%02x", hash[i]];
    return result;
}
static BOOL Number(const char *text, float *result) {
    char *end = NULL; float value = strtof(text, &end);
    if (end == text || *end != '\0' || !isfinite(value) || value < 0 || value > 1) return NO;
    *result = value; return YES;
}

@interface Speech : NSObject <AVSpeechSynthesizerDelegate>
@property(nonatomic, strong) AVSpeechSynthesizer *synthesizer;
@property(nonatomic) BOOL done, started, cancelled, wantsPause;
@property(nonatomic) NSUInteger progressSequence;
- (void)cancel;
@end
@implementation Speech
- (void)cancel {
    if (self.done) return;
    self.cancelled = YES;
    [self.synthesizer stopSpeakingAtBoundary:AVSpeechBoundaryImmediate];
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender didStartSpeechUtterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{
        if (self.done) return;
        self.started = YES;
        Emit(@{@"event": @"started", @"rate": @(utterance.rate), @"volume": @(utterance.volume),
            @"voice": utterance.voice.identifier ?: @"", @"utf16Length": @(utterance.speechString.length),
            @"textSHA256": Digest([utterance.speechString dataUsingEncoding:NSUTF8StringEncoding])});
        if (stopRequested || self.cancelled) [self cancel];
        else if (pauseRequested || self.wantsPause) [sender pauseSpeakingAtBoundary:AVSpeechBoundaryImmediate];
    });
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender didPauseSpeechUtterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{ if (!self.done) Emit(@{@"event": @"paused", @"nativePaused": @(sender.isPaused)}); });
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender didContinueSpeechUtterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{ if (!self.done) Emit(@{@"event": @"resumed", @"nativePaused": @(sender.isPaused)}); });
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender willSpeakRangeOfSpeechString:(NSRange)range utterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{
        if (!self.started || self.done || self.cancelled || stopRequested) return;
        NSString *text = utterance.speechString;
        if (range.location == NSNotFound || range.length == 0 || range.location > text.length
            || range.length > text.length - range.location || SplitsSurrogate(text, range.location)
            || SplitsSurrogate(text, range.location + range.length)) return;
        // Progress carries numeric UTF-16 metadata only; never publish the spoken substring.
        Emit(@{@"event": @"range", @"sequence": @(++self.progressSequence),
            @"start": @(range.location), @"length": @(range.length)});
    });
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender didFinishSpeechUtterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{
        if (self.done) return;
        if (stopRequested || self.cancelled) {
            self.cancelled = YES; Emit(@{@"event": @"cancelled"});
        } else Emit(@{@"event": @"completed"});
        self.done = YES;
    });
}
- (void)speechSynthesizer:(AVSpeechSynthesizer *)sender didCancelSpeechUtterance:(AVSpeechUtterance *)utterance {
    OnRunLoop(^{
        if (self.done) return;
        self.cancelled = YES; self.done = YES; Emit(@{@"event": @"cancelled"});
    });
}
@end

int main(int argc, const char **argv) { @autoreleasepool {
    signal(SIGUSR1, Control); signal(SIGUSR2, Control); signal(SIGTERM, Control); signal(SIGINT, Control);
    NSString *voiceIdentifier = nil;
    float rate = AVSpeechUtteranceDefaultSpeechRate, volume = 1;
    BOOL listVoices = NO;
    for (int i = 1; i < argc; i++) {
        if (!strcmp(argv[i], "--list-voices")) { listVoices = YES; continue; }
        if (i + 1 >= argc) return Fail(@"Missing option value");
        if (!strcmp(argv[i], "--voice")) voiceIdentifier = [NSString stringWithUTF8String:argv[++i]];
        else if (!strcmp(argv[i], "--rate")) { if (!Number(argv[++i], &rate)) return Fail(@"Rate must be between zero and one"); }
        else if (!strcmp(argv[i], "--volume")) { if (!Number(argv[++i], &volume)) return Fail(@"Volume must be between zero and one"); }
        else return Fail(@"Unknown option");
    }
    if (listVoices) {
        NSMutableArray *voices = [NSMutableArray array];
        for (AVSpeechSynthesisVoice *voice in AVSpeechSynthesisVoice.speechVoices) {
            // Listing ordinary installed voices must never request Personal Voice authorization.
            if (@available(macOS 14.0, *))
                if (voice.voiceTraits & AVSpeechSynthesisVoiceTraitIsPersonalVoice) continue;
            // macOS may enumerate asset entries that cannot be instantiated on this machine.
            // Offer only identifiers the playback lookup can actually resolve.
            if (![AVSpeechSynthesisVoice voiceWithIdentifier:voice.identifier]) continue;
            [voices addObject:@{@"identifier": voice.identifier, @"name": voice.name,
                @"language": voice.language, @"quality": @(voice.quality)}];
        }
        Emit(@{@"event": @"voices", @"voices": voices}); return 0;
    }
    Emit(@{@"event": @"ready", @"protocol": @1});
    NSData *input = [NSFileHandle.fileHandleWithStandardInput readDataToEndOfFile];
    NSString *text = [[NSString alloc] initWithData:input encoding:NSUTF8StringEncoding];
    if (!text) return Fail(@"Input must be valid UTF-8");
    AVSpeechUtterance *utterance = [AVSpeechUtterance speechUtteranceWithString:text];
    if (voiceIdentifier) {
        utterance.voice = [AVSpeechSynthesisVoice voiceWithIdentifier:voiceIdentifier];
        if (!utterance.voice) return Fail(@"Selected voice is unavailable");
    }
    utterance.rate = rate; utterance.volume = volume;
    if (stopRequested) { Emit(@{@"event": @"cancelled"}); return 143; }
    if (text.length == 0) { Emit(@{@"event": @"completed"}); return 0; }
    Speech *speech = [Speech new]; speech.synthesizer = [AVSpeechSynthesizer new];
    speech.synthesizer.delegate = speech;
    [speech.synthesizer speakUtterance:utterance];
    NSDate *cancellationDeadline = nil;
    // isSpeaking is initially false even for a valid queued utterance. Only a native delegate
    // finish event is natural completion; initial idle and cancellation must never complete it.
    while (!speech.done) {
        if (stopRequested) {
            [speech cancel];
            cancellationDeadline = cancellationDeadline ?: [NSDate dateWithTimeIntervalSinceNow:1];
            if (cancellationDeadline.timeIntervalSinceNow <= 0) {
                Emit(@{@"event": @"cancelled"}); speech.done = YES;
            }
        } else {
            if (pauseRequested) {
                pauseRequested = 0; speech.wantsPause = YES;
                if (speech.started) [speech.synthesizer pauseSpeakingAtBoundary:AVSpeechBoundaryImmediate];
            }
            if (resumeRequested) {
                resumeRequested = 0; speech.wantsPause = NO;
                if (speech.synthesizer.isPaused) [speech.synthesizer continueSpeaking];
            }
        }
        [[NSRunLoop currentRunLoop] runUntilDate:[NSDate dateWithTimeIntervalSinceNow:0.01]];
    }
    return speech.cancelled ? 143 : 0;
} }
