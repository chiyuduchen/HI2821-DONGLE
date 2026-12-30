/* BS21-N1100 v10A. Best-effort, one-shot boot checkpoints. Flashboot and
 * the SDK debug console use UART0. Do not change clocks, pins or baud rate.
 * UART v151 FIFO_STATUS[0] and TX offsets match the target HAL. Never wait.
 * The UART may be unavailable or change baud while clocks are configured. */
#include <stdint.h>
#include "platform_core.h"
static volatile uint8_t done;
static void mark(uint8_t letter)
{
    if (done) {return;}
    volatile uint32_t *uart=(volatile uint32_t *)(uintptr_t)UART0_BASE;
    if (!(uart[0x44u/4u] & 1u)) {uart[0x04u/4u]=letter;}
}
extern void __real_main_init(void);
extern uint32_t __real_OsMain(void);
extern void __real_uapi_systick_init(void);
extern void __real_clocks_init(void);
extern void __real_uapi_nv_init(void);
extern void __real_sw_debug_uart_init(uint32_t baud);
void __wrap_main_init(void) {mark('A');__real_main_init();}
uint32_t __wrap_OsMain(void)
{
    mark('B');uint32_t rc=__real_OsMain();mark(rc?'!':'C');return rc;
}
void __wrap_uapi_systick_init(void) {mark('D');__real_uapi_systick_init();}
void __wrap_clocks_init(void) {mark('E');__real_clocks_init();mark('F');}
void __wrap_uapi_nv_init(void) {mark('G');__real_uapi_nv_init();mark('H');}
void __wrap_sw_debug_uart_init(uint32_t baud)
{
    mark('I');__real_sw_debug_uart_init(baud);mark('J');mark('\r');mark('\n');done=1;
}
