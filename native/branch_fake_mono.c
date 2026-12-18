// Stands in for Mono's libmonobdwgc in native/branch_test.sh: P/Invoke resolves through its own dlsym import.
#include <dlfcn.h>

void *lookup(void *handle, const char *name) { return dlsym(handle, name); }
