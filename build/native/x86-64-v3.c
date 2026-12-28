// Compile this file for baseline x64. Only the OS and compiler intrinsics
// differ between hosts. The Native AOT feature requirements are the same.
#ifdef _WIN32
#define EXPORT __declspec(dllexport)
void __cpuidex(int registers[4], int leaf, int subleaf);
unsigned __int64 _xgetbv(unsigned int index);
__declspec(dllimport) unsigned __int64 __stdcall GetEnabledXStateFeatures(void);
#else
#include <cpuid.h>
#include <immintrin.h>
#define EXPORT __attribute__((visibility("default")))
#endif

#define BIT(n) (1u << (n))

static void cpuid(int cpu[4], unsigned leaf) {
#ifdef _WIN32
    __cpuidex(cpu, leaf, 0);
#else
    __cpuid_count(leaf, 0, cpu[0], cpu[1], cpu[2], cpu[3]);
#endif
}

// XGETBV is legal only after establishing OSXSAVE. Keep the compiler's
// permission to use XSAVE instructions confined to this function.
#ifndef _WIN32
__attribute__((target("xsave")))
#endif
static int avx_state_enabled(void) {
#ifdef _WIN32
    if (!(GetEnabledXStateFeatures() & BIT(2))) return 0;
#endif
    const unsigned xmmYmm = BIT(1) | BIT(2);
    return (_xgetbv(0) & xmmYmm) == xmmYmm;
}

EXPORT int sharpbind_cpu_supported(void) {
    int cpu[4];
    cpuid(cpu, 0);
    if (cpu[0] < 7) return 0;

    // Native AOT groups several features under AVX2. Check the entire v3
    // profile, including the inherited v2 requirements, even on a virtual CPU.
    cpuid(cpu, 1);
    const unsigned sse = BIT(25) | BIT(26); // SSE, SSE2
    // SSE3, SSSE3, CMPXCHG16B, SSE4.1, SSE4.2, POPCNT
    const unsigned v2 = BIT(0) | BIT(9) | BIT(13) | BIT(19) | BIT(20) | BIT(23);
    // FMA, MOVBE, XSAVE, OSXSAVE, AVX, F16C
    const unsigned v3 = BIT(12) | BIT(22) | BIT(26) | BIT(27) | BIT(28) | BIT(29);
    if ((cpu[3] & sse) != sse || (cpu[2] & (v2 | v3)) != (v2 | v3)) return 0;

    cpuid(cpu, 7);
    const unsigned extended = BIT(3) | BIT(5) | BIT(8); // BMI1, AVX2, BMI2
    if ((cpu[1] & extended) != extended) return 0;

    cpuid(cpu, 0x80000000);
    if ((unsigned)cpu[0] < 0x80000001u) return 0;
    cpuid(cpu, 0x80000001);
    const unsigned longMode = BIT(0) | BIT(5); // LAHF/SAHF, LZCNT
    if ((cpu[2] & longMode) != longMode) return 0;

    return avx_state_enabled();
}
