// Resolves the beta-name call the way Mono's P/Invoke does (dlopen, then dlsym from inside libmono*) and once directly,
// and prints "<result> <name> <other> <direct name>"; native/branch_test.sh compares it per CELESTINE_STEAM_BRANCH value.
// Only Mono's lookup may change: Doorstop finds UnityPlayer's dlsym import by what it points to.
#include <dlfcn.h>
#include <stdbool.h>
#include <stdio.h>

typedef bool (*beta_fn)(void *, char *, int);

int main(int argc, char **argv) {
    if (argc < 3) return 2;
    void *steam = dlopen(argv[1], RTLD_NOW), *mono = dlopen(argv[2], RTLD_NOW);
    if (!steam || !mono) { fprintf(stderr, "%s\n", dlerror()); return 2; }
    void *(*lookup)(void *, const char *) = (void *(*)(void *, const char *))dlsym(mono, "lookup");
    beta_fn beta = (beta_fn)lookup(steam, "SteamAPI_ISteamApps_GetCurrentBetaName");
    int (*other)(void) = (int (*)(void))lookup(steam, "SteamAPI_Other");
    beta_fn direct = (beta_fn)dlsym(steam, "SteamAPI_ISteamApps_GetCurrentBetaName");
    if (!beta || !other || !direct) { fprintf(stderr, "symbol missing\n"); return 2; }
    char name[20] = "unset", real[20] = "unset";
    bool r = beta(NULL, name, sizeof name);
    direct(NULL, real, sizeof real);
    printf("%d %s %d %s\n", r, name, other(), real);
    return 0;
}
