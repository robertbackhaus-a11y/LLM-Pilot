/* Stand-in for NVIDIA's nvml.dll with invented values. Only used to take documentation screenshots on a computer
   without an NVIDIA GPU; it is never part of a build. The load follows the same clock as example-data.js. */
#include <string.h>
#include <time.h>

#define API __declspec(dllexport) int
typedef void *Device;

static int busy(void) { return time(NULL) % 40 < 26; }
static unsigned wobble(unsigned range) { return (unsigned)(time(NULL) * 7919 % range); }

API nvmlInit_v2(void) { return 0; }
API nvmlShutdown(void) { return 0; }
API nvmlDeviceGetCount_v2(unsigned *count) { *count = 1; return 0; }
API nvmlDeviceGetHandleByIndex_v2(unsigned index, Device *device) { *device = (Device)(size_t)(index + 1); return 0; }
API nvmlDeviceGetName(Device d, char *name, unsigned length) { strncpy(name, "NVIDIA GeForce RTX 5090", length); return 0; }
API nvmlDeviceGetUUID(Device d, char *uuid, unsigned length) { strncpy(uuid, "GPU-EXAMPLE", length); return 0; }
API nvmlDeviceGetUtilizationRates(Device d, unsigned *rates)
{
    rates[0] = busy() ? 88 + wobble(9) : wobble(4);
    rates[1] = busy() ? 61 + wobble(12) : wobble(2);
    return 0;
}
API nvmlDeviceGetMemoryInfo(Device d, unsigned long long *memory)
{
    memory[0] = 32607ull << 20;
    memory[2] = 28954ull << 20;
    memory[1] = memory[0] - memory[2];
    return 0;
}
API nvmlDeviceGetTemperature(Device d, int sensor, unsigned *celsius) { *celsius = busy() ? 63 + wobble(4) : 51 + wobble(3); return 0; }
API nvmlDeviceGetPowerUsage(Device d, unsigned *mw) { *mw = busy() ? 431000 + wobble(41) * 1000 : 34000 + wobble(6) * 1000; return 0; }
API nvmlDeviceGetEnforcedPowerLimit(Device d, unsigned *mw) { *mw = 575000; return 0; }
API nvmlDeviceGetPowerManagementLimitConstraints(Device d, unsigned *min, unsigned *max) { *min = 400000; *max = 600000; return 0; }
API nvmlDeviceGetPowerManagementDefaultLimit(Device d, unsigned *mw) { *mw = 575000; return 0; }
API nvmlDeviceGetPowerManagementLimit(Device d, unsigned *mw) { *mw = 575000; return 0; }
API nvmlDeviceSetPowerManagementLimit(Device d, unsigned mw) { return 4; }
API nvmlDeviceGetClockInfo(Device d, int type, unsigned *mhz) { *mhz = type == 2 ? 14001 : busy() ? 2670 + wobble(60) : 630; return 0; }
API nvmlDeviceGetComputeRunningProcesses_v3(Device d, unsigned *count, void *infos) { *count = 0; return 0; }
API nvmlDeviceGetComputeRunningProcesses_v2(Device d, unsigned *count, void *infos) { *count = 0; return 0; }
API nvmlDeviceGetCurrentClocksEventReasons(Device d, unsigned long long *reasons) { *reasons = busy() ? 0 : 1; return 0; }
API nvmlDeviceGetFanSpeed(Device d, unsigned *percent) { *percent = busy() ? 46 : 30; return 0; }
API nvmlDeviceGetPcieThroughput(Device d, int counter, unsigned *kb) { *kb = busy() ? 210000 + wobble(90) * 1000 : 900; return 0; }
API nvmlDeviceGetCurrPcieLinkGeneration(Device d, unsigned *generation) { *generation = 5; return 0; }
API nvmlDeviceGetCurrPcieLinkWidth(Device d, unsigned *width) { *width = 16; return 0; }
API nvmlDeviceGetMaxPcieLinkGeneration(Device d, unsigned *generation) { *generation = 5; return 0; }
API nvmlDeviceGetMaxPcieLinkWidth(Device d, unsigned *width) { *width = 16; return 0; }
