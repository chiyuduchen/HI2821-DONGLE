/* BS21-N1100 native libpm_porting initializes SYS_LDO sleep voltage field
 * at 0x5702C08C with sh zero,140(a2). The native bt_tsensor restores
 * the same low nibble to zero. Keep that setting, including after heat events.
 * Refresh policy from the Gitee BS2X middleware/chips/bs2x/pm/pm_porting.c.
 */
#include <stdbool.h>
#include <stdint.h>
#include "common_def.h"
#ifdef PM_REDUCE_BG_REFRESH_RATE
#error BS21 native power configuration does not enable reduced BG refresh
#endif
uint8_t pm_get_sysldo_default_val(void)
{
    return 0x0u;
}

void pm_bg_refresh_config(bool high_temp)
{
    unused(high_temp);
#if defined(PM_REDUCE_BG_REFRESH_RATE)
    // 常温下配置1ms开/16ms关(0x20/0x1FF)，高温下切换为2ms开/8ms关(0x40/0x100)。
    if (high_temp) {
        writew(0x5702C4D0, 0x40);
        writew(0x5702C4D4, 0x100);
    } else {
        writew(0x5702C4D0, 0x20);
        writew(0x5702C4D4, 0x1FF);
    }
#endif
}
