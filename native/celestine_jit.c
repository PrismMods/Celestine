// macOS arm64: JIT code lives in MAP_JIT pages (W^X), which mprotect cannot make writable.
// Approach from MelonLoader's MacOSArm64NativeDetourPlatform (Apache-2.0), reimplemented here.
#include <pthread.h>
#include <string.h>
#include <libkern/OSCacheControl.h>
#include <mach/mach.h>
#include <mach/mach_vm.h>

// Write len bytes into MAP_JIT code: flip this thread to write mode, copy, flip back, flush the icache.
int celestine_jit_write(void *dst, const void *src, size_t len) {
    pthread_jit_write_protect_np(0);
    memcpy(dst, src, len);
    pthread_jit_write_protect_np(1);
    sys_icache_invalidate(dst, len);
    return 0;
}

// (max_protection << 8) | protection of the region holding p, or -1 if p is in no region.
int celestine_region_prot(void *p) {
    mach_vm_address_t a = (mach_vm_address_t)p;
    mach_vm_size_t size = 0;
    mach_port_t object;
    vm_region_basic_info_data_64_t info;
    mach_msg_type_number_t count = VM_REGION_BASIC_INFO_COUNT_64;
    if (mach_vm_region(mach_task_self(), &a, &size, VM_REGION_BASIC_INFO_64, (vm_region_info_t)&info, &count, &object) != KERN_SUCCESS) return -1;
    if (a > (mach_vm_address_t)p) return -1; // p is unmapped; mach_vm_region returned the next region up
    return (info.max_protection << 8) | info.protection;
}
