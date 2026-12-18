// Linux stand-in for the macOS JIT helper in NativeLibrariesTests: a library a mod imports, with the same export.
// -1 for a null address, as the helper answers for memory in no region.
int celestine_region_prot(void *p) { return p ? 0 : -1; }
