// Loaded with DYLD_INSERT_LIBRARIES by Celestine Client's launch file while one of its downloaded builds is in place.
// Every ADOFAI build asks Steam for its beta branch through SteamAPI_ISteamApps_GetCurrentBetaName, which Mono's
// P/Invoke finds with dlsym. While CELESTINE_STEAM_BRANCH is set, that lookup returns this answer instead: empty = no
// beta (public), anything else = that branch. Steam reports the account's branch, which the build in place may not
// come from.
//
// Only Mono's own dlsym import is repointed, when Mono loads. A global __interpose of dlsym also repoints UnityPlayer's
// import, and Doorstop (Celestine, UMM) finds that import by what it points to: it then hooked dispatch_semaphore_wait
// instead and the game crashed at start (2026-12-15).
#include <dlfcn.h>
#include <mach-o/dyld.h>
#include <mach-o/getsect.h>
#include <mach-o/loader.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>

static bool beta_name(void *self, char *name, int size) {
    (void)self;
    const char *branch = getenv("CELESTINE_STEAM_BRANCH");
    if (name && size > 0) strlcpy(name, branch ? branch : "", (size_t)size);
    return branch && *branch;
}

static void *branch_dlsym(void *handle, const char *symbol) {
    if (symbol && strcmp(symbol, "SteamAPI_ISteamApps_GetCurrentBetaName") == 0) return (void *)beta_name;
    return dlsym(handle, symbol);
}

// Pointer slots that can hold a bound import, in every layout the game's Mono builds use.
static const char *const slots[][2] = {
    {"__DATA", "__la_symbol_ptr"}, {"__DATA", "__nl_symbol_ptr"}, {"__DATA", "__got"}, {"__DATA_CONST", "__got"},
};

static void repoint(const struct mach_header *mh, intptr_t slide) {
    (void)slide;
    Dl_info info;
    if (!dladdr(mh, &info) || !info.dli_fname) return;
    const char *base = strrchr(info.dli_fname, '/');
    if (strncmp(base ? base + 1 : info.dli_fname, "libmono", 7) != 0) return;
    uintptr_t page = (uintptr_t)getpagesize();
    for (size_t s = 0; s < sizeof slots / sizeof *slots; s++) {
        unsigned long size = 0;
        void **p = (void **)getsectiondata((const struct mach_header_64 *)mh, slots[s][0], slots[s][1], &size);
        for (unsigned long i = 0; p && i < size / sizeof(void *); i++) {
            if (p[i] != (void *)dlsym) continue;
            void *at = (void *)((uintptr_t)&p[i] & ~(page - 1));
            if (mprotect(at, page, PROT_READ | PROT_WRITE) != 0) continue;
            p[i] = (void *)branch_dlsym;
            if (strcmp(slots[s][0], "__DATA_CONST") == 0) mprotect(at, page, PROT_READ); // read-only again, as dyld left it
        }
    }
}

__attribute__((constructor)) static void start(void) {
    if (getenv("CELESTINE_STEAM_BRANCH")) _dyld_register_func_for_add_image(repoint);
}
