#include <stddef.h>
#include <sys/types.h>
#include <sys/sysctl.h>

static int supported(const char *feature) {
    int value = 0;
    size_t size = sizeof(value);
    return sysctlbyname(feature, &value, &size, NULL, 0) == 0 && size == sizeof(value) && value == 1;
}

// Native AOT's apple-m5 profile adds CSSC to the apple-m1 baseline.
// Ask the OS about usable instructions, including in a virtual machine.
__attribute__((visibility("default"))) int sharpbind_cpu_supported(void) {
    return (supported("hw.optional.AdvSIMD") || supported("hw.optional.arm.AdvSIMD")) &&
           supported("hw.optional.arm.FEAT_LSE") && supported("hw.optional.armv8_crc32") &&
           supported("hw.optional.arm.FEAT_RDM") && supported("hw.optional.arm.FEAT_LRCPC") &&
           supported("hw.optional.arm.FEAT_DotProd") && supported("hw.optional.arm.FEAT_LRCPC2") &&
           supported("hw.optional.arm.FEAT_CSSC");
}
