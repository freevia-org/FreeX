// Mac App Store launcher for FreeX (replaces the .NET apphost as Contents/MacOS/FreeX).
//
// Why: a sandboxed app whose main executable does not link CoreFoundation is denied the
// launchservicesd lookup during AppKit's _RegisterApplication and aborts ("unable to get
// application ASN from launchservicesd"). The stock .NET apphost links only libSystem and
// libc++, so the store build ships this small launcher instead. It links CoreFoundation, finds
// the managed app in Contents/Resources/dotnet (where tools/New-MacAppStorePackage.sh moves every
// non-Mach-O file), loads the bundled libhostfxr.dylib, and hands over to
// hostfxr_main_startupinfo exactly like the apphost would for a self-contained app.
#include <CoreFoundation/CoreFoundation.h>
#include <dlfcn.h>
#include <libgen.h>
#include <limits.h>
#include <mach-o/dyld.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef APP_DLL
#define APP_DLL "FreeX.dll"
#endif

typedef int (*hostfxr_main_startupinfo_fn)(
    const int argc,
    const char *argv[],
    const char *host_path,
    const char *dotnet_root,
    const char *app_path);

int main(int argc, const char *argv[])
{
    // Keep a real CoreFoundation reference so the linker cannot drop the framework.
    CFStringRef marker = CFStringCreateWithCString(kCFAllocatorDefault, "FreeX", kCFStringEncodingUTF8);
    if (marker != NULL)
        CFRelease(marker);

    char raw_path[PATH_MAX];
    uint32_t raw_size = sizeof(raw_path);
    if (_NSGetExecutablePath(raw_path, &raw_size) != 0) {
        fprintf(stderr, "FreeX: executable path too long\n");
        return 1;
    }
    char host_path[PATH_MAX];
    if (realpath(raw_path, host_path) == NULL) {
        perror("FreeX: realpath(executable)");
        return 1;
    }

    // Contents/MacOS/FreeX -> Contents/Resources/dotnet
    char contents_dir[PATH_MAX];
    strncpy(contents_dir, host_path, sizeof(contents_dir) - 1);
    contents_dir[sizeof(contents_dir) - 1] = '\0';
    char *macos_dir = dirname(contents_dir);
    char app_dir[PATH_MAX];
    if (snprintf(app_dir, sizeof(app_dir), "%s/../Resources/dotnet", macos_dir) >= (int)sizeof(app_dir)) {
        fprintf(stderr, "FreeX: app directory path too long\n");
        return 1;
    }
    char resolved_app_dir[PATH_MAX];
    if (realpath(app_dir, resolved_app_dir) == NULL) {
        perror("FreeX: realpath(Resources/dotnet)");
        return 1;
    }

    char dotnet_root[PATH_MAX];
    char app_path[PATH_MAX];
    char hostfxr_path[PATH_MAX];
    snprintf(dotnet_root, sizeof(dotnet_root), "%s/", resolved_app_dir);
    snprintf(app_path, sizeof(app_path), "%s/%s", resolved_app_dir, APP_DLL);
    snprintf(hostfxr_path, sizeof(hostfxr_path), "%s/libhostfxr.dylib", resolved_app_dir);

    void *hostfxr = dlopen(hostfxr_path, RTLD_NOW | RTLD_LOCAL);
    if (hostfxr == NULL) {
        fprintf(stderr, "FreeX: cannot load %s: %s\n", hostfxr_path, dlerror());
        return 1;
    }
    hostfxr_main_startupinfo_fn start =
        (hostfxr_main_startupinfo_fn)dlsym(hostfxr, "hostfxr_main_startupinfo");
    if (start == NULL) {
        fprintf(stderr, "FreeX: hostfxr_main_startupinfo not found: %s\n", dlerror());
        return 1;
    }

    return start(argc, argv, host_path, dotnet_root, app_path);
}
