// Stands in for libsteam_api in native/branch_test.sh: the real answer is "real".
#include <stdbool.h>
#include <string.h>

bool SteamAPI_ISteamApps_GetCurrentBetaName(void *self, char *name, int size) {
    (void)self;
    strncpy(name, "real", (size_t)size);
    return true;
}

int SteamAPI_Other(void) { return 7; }
