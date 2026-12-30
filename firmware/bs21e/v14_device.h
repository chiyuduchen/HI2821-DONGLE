/* Application-mode DFU, standard BS21E layout only. Included by sle_mouse_probe.c. */
#include <stdlib.h>
#include "partition.h"
#include "upg.h"
#include "cpu_utils.h"
#include "watchdog.h"
#include "gadget/f_dfu.h"
#include "sha256/sha256.h"
#include "memory_config_common.h"

extern uint32_t v14_flash_jedec;
static bool v14_radio;
static volatile bool v14_switch;
static volatile int v14_pending;
static volatile bool v14_verified;
static uint8_t *v14_page;

static bool v14_prepare(uint32_t n)
{
    upg_prepare_info_t init={0};
    init.package_len=n;
    return n<=uapi_upg_get_storage_size() && uapi_upg_prepare(&init)==0;
}
static bool v14_store(uint32_t off,const uint8_t *data,uint16_t n)
{
    return uapi_upg_write_package_sync(off,data,n)==0;
}
#include "v14_stream.h"

static bool v14_part(partition_ids_t id,uint32_t *p)
{
    partition_information_t info={0};
    if (uapi_partition_get_info(id,&info) || info.type!=PARTITION_BY_ADDRESS) {return false;}
    p[0]=info.part_info.addr_info.addr;
    p[1]=info.part_info.addr_info.size;
    return true;
}
static uint32_t v14_status(uint32_t *parts)
{
    uint32_t boot[4]={0};
    uint32_t flags=v14_radio?4u:0u;
    if (v14_flash_jedec && v14_flash_jedec!=0xffffffu) {flags|=8u;}
    bool ok=v14_part(PARTITION_ACPU_IMAGE,parts);
    ok=v14_part(PARTITION_FOTA_DATA,parts+2) && ok;
    ok=v14_part(PARTITION_NV_DATA,parts+4) && ok;
    if (ok && v14_layout(parts) && v14_part(PARTITION_FLASHBOOT_IMAGE,boot) &&
        v14_part(PARTITION_FLASHBOOT_BACKUP,boot+2) && boot[0]==0x1000 && boot[1]==0xa000 &&
        boot[2]==0xb000 && boot[3]==0xa000 && FLASH_LEN==0x100000 &&
        FLASH_START+APPLICATION_IMAGE_OFFSET+768==V14_ENTRY) {
        flags|=1u;
        if (uapi_upg_get_storage_size()==V14_LIMIT) {flags|=2u;}
    }
    return flags;
}
static unsigned v14_command(const uint8_t *q,uint8_t *b)
{
    uint32_t p[6]={0};
    uint32_t flags=v14_status(p);
    if (q[6] || q[7]) {return 1;}
    if (q[5]==15) {
        if (memcmp(q+8,"BSE14DFU",8)) {return 1;}
        for (unsigned i=16;i<64;i++) {if (q[i]) {return 1;}}
        if (!(flags&2u)) {return 6;}
    }
    uint32_t meta[]={V14_TAG,v14_flash_jedec,FLASH_LEN,V14_ENTRY};
    memcpy(b+8,"V14E",4);memcpy(b+12,meta,16);memcpy(b+28,p,24);
    memcpy(b+52,&flags,4);memcpy(b+56,"1.0.700",8);
    return 0;
}

/* The endpoint owns the block until pending is published. Only the worker
 * calls SDK flash functions. A nonzero pending value holds DFU GETSTATUS. */
int v14_can_finish(void);
int v14_can_finish(void) {return v14_verified && !v14_pending;}
int v14_block_status(void);
int v14_block_status(void) {return v14_pending;}
void usb_dfu_download_callback(const uint8_t *buf,uint32_t len);
void usb_dfu_download_callback(const uint8_t *buf,uint32_t len)
{
    if (!len) {return;}
    if (!buf || !v14_page || v14_pending || len>V14_BLOCK) {v14_pending=-1;return;}
    memcpy(v14_page,buf,len);
    __asm__ volatile ("" ::: "memory");
    v14_pending=(int)len;
}
static bool v14_open_dfu(void)
{
    static const char maker[]="B\0S\0" "2\0" "1\0" "E\0";
    static const char prod[]="B\0S\0" "2\0" "1\0" "E\0 \0D\0F\0U\0";
    static const char serial[]="B\0S\0E\0" "1\0" "4\0";
    struct device_string m={maker,sizeof(maker)-1},p={prod,sizeof(prod)-1},s={serial,sizeof(serial)-1};
    struct device_id dev={0x1111,0xff14,0x0114};
    uint32_t parts[6]={0};
    if (!(v14_status(parts)&2u) || usb_deinit()) {return false;}
    osal_msleep(500);
    v14_page=malloc(V14_BLOCK);
    return v14_page && !usbd_set_device_info(DEV_DFU,&m,&p,&s,dev) && !usb_init(DEVICE,DEV_DFU);
}
static void v14_download(void)
{
    v14_stream_t stream={0};
    if (v14_open_dfu()) {
        const uint8_t *flash=(const uint8_t *)(uintptr_t)(FLASH_START+FOTA_IMAGE_OFFSET);
        uint32_t last=NOW;
        while (!v14_expired(NOW,last)) {
            int n=v14_pending;
            if (n<0) {break;}
            if (n>0) {
                __asm__ volatile ("" ::: "memory");
                bool accepted=v14_block(&stream,v14_page,(uint32_t)n);
                bool final=accepted && stream.used==stream.length;
                if (final) {accepted=v14_complete(&stream,flash);}
                unsigned key=osal_irq_lock();
                stream.failed=!accepted || v14_pending!=n;
                v14_verified=final && !stream.failed;
                v14_pending=stream.failed?-1:0;
                osal_irq_restore(key);
                if (stream.failed) {break;}
                last=NOW;
                uapi_watchdog_kick();
            } else if (usb_dfu_update_status()==1) {
                v14_pending=-1; /* No further writes or requests after manifestation. */
                if (v14_verified && v14_complete(&stream,flash)) {
                    uapi_watchdog_kick();
                    osal_msleep(100);
                    (void)uapi_upg_request_upgrade(true);
                }
                break;
            }
            osal_msleep(1);
        }
    }
    /* Incomplete transfers never set the final SDK installation marker. */
    v14_pending=-1;
    osal_msleep(350);
    cpu_utils_reset_chip_with_cause(REBOOT_CAUSE_DFU_UPG_FAIL);
    for (;;) {osal_msleep(500);}
}
