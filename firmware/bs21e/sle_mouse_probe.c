/* BS21E-1100E, 1 MiB. Offline port check. One SLE central, one Windows USB HID interface.
 * All client commands and HID writes run in the worker. SDK callbacks only
 * copy transient data. Only one peer is discovered at a time, independently
 * of the input streams of already connected peers. */
#include <stdint.h>
#include <stdbool.h>
#include <string.h>
#ifndef H10_HOST_TEST
#include "common_def.h"
#include "soc_osal.h"
#include "app_init.h"
#endif
#include "errcode.h"
#include "sle_common.h"
#include "sle_device_manager.h"
#include "sle_device_discovery.h"
#include "sle_connection_manager.h"
#include "sle_ssap_client.h"
#ifndef H10_HOST_TEST
#include "pm_clock.h"
#include "nv.h"
#include "tcxo.h"
#include "implementation/usb_init.h"
#include "gadget/f_hid.h"
#endif
#include "hid_bridge.h"
#define LOG "[H14] "
#define ALL_INPUT (MOUSE|KEYBOARD)
#if MAX_INPUT != SLOTS
#error merge_held expects one state for each input or slot
#endif
#ifndef H10_HOST_TEST
#define HID_STORAGE __attribute__((section(".hid_state"), aligned(8)))
extern uint8_t __hid_begin__[], __hid_end__[];
#else
#define HID_STORAGE
#endif
#define WAIT 0xffffffffu
#define NOW ((uint32_t)uapi_tcxo_get_ms())
#define NODES 32u
#define BURST 64u
#define MAPLEN 512u
#define ARRAY_LEN(x) (sizeof(x)/sizeof((x)[0]))
#ifndef H10_HOST_TEST
/* No factory UART test task in this image. Normal debug printing remains. */
/* Omit the optional radio factory debug command registration. */
void __wrap_dfx_init(void) {}
void __wrap_uapi_at_cmd_init(void) {}
void __wrap_uapi_at_msg_main(void *arg) {unused(arg);}
static void clocks(const char *point)
{
    osal_printk(LOG "%s ms=%u cpu=%u xip=%u\r\n",point,(unsigned)NOW,
        (unsigned)uapi_clock_crg_get_freq(CLOCK_CRG_ID_MCU_CORE),
        (unsigned)uapi_clock_crg_get_freq(CLOCK_CRG_ID_XIP_QSPI));
}
#endif
/* Three application collections on one interrupt endpoint. Mouse ID 1:
 * 8 buttons + signed 16-bit X/Y + signed wheel. Keyboard ID 2: 6KRO. */
static const uint8_t usb_desc[]={
    0x05,1,0x09,2,0xa1,1,0x85,1,0x09,1,0xa1,0,
    0x05,9,0x19,1,0x29,8,0x15,0,0x25,1,0x75,1,0x95,8,0x81,2,
    0x05,1,0x09,0x30,0x09,0x31,0x16,0,0x80,0x26,0xff,0x7f,0x75,16,0x95,2,0x81,6,
    0x09,0x38,0x15,0x81,0x25,0x7f,0x75,8,0x95,1,0x81,6,0xc0,0xc0,
    0x05,1,0x09,6,0xa1,1,0x85,2,0x05,7,0x19,0xe0,0x29,0xe7,
    0x15,0,0x25,1,0x75,1,0x95,8,0x81,2,0x75,8,0x95,1,0x81,1,
    0x19,0,0x2a,0xdf,0,0x15,0,0x26,0xdf,0,0x75,8,0x95,6,0x81,0,0xc0,
    /* Separate vendor top-level collection. OUT 5 and IN 6 include report ID. */
    0x06,0x21,0xff,0x09,1,0xa1,1,0x15,0,0x26,0xff,0,0x75,8,0x95,63,
    0x85,5,0x09,2,0x91,2,0x85,6,0x09,3,0x81,2,0xc0
};
static int usb_index=-1;
static uint32_t tx, busy, bad;
static held_t held[SLOTS], sent;
static int32_t dx,dy,dw;
static uint32_t last_motion;
#ifndef H10_HOST_TEST
static void start_usb(void)
{
    static const char maker[]={'B',0,'S',0,'2',0,'1',0,0};
    static const char prod[]="S\0L\0E\0 \0H\0I\0D\0 \0B\0r\0i\0d\0g\0e\0";
    static const char serial[]="B\0S\0" "E\0" "1\0" "4\0";
    struct device_string m={maker,sizeof(maker)-1},p={prod,sizeof(prod)-1},s={serial,sizeof(serial)-1};
    /* Lab-only VID/PID from the SDK HID sample. */
    struct device_id dev={0x1111,0x0009,0x0114};
    int idx=hid_add_report_descriptor(usb_desc,sizeof(usb_desc),0);
    int rc=idx<0?-1:(int)usbd_set_device_info(DEV_HID,&m,&p,&s,dev);
    if (!rc) { rc=usb_init(DEVICE,DEV_HID); }
    if (!rc) { usb_index=idx; }
    osal_printk(LOG "USB index=%d rc=%x\r\n",idx,rc);
}
#endif
static int32_t limit_delta(int32_t v,int32_t max)
{
    return v>max?max:(v < -max ? -max:v);
}
static bool send_usb(const uint8_t *data,unsigned len)
{
    if (usb_index>=0 && fhid_send_data((uint8_t)usb_index,(const char*)data,len)==len) {tx++;return true;}
    busy++;return false;
}
static void flush_usb(void)
{
    held_t h=merge_held(held);
    /* Keep short bursts through a busy endpoint, never replay old motion. */
    if ((dx || dy || dw) && NOW-last_motion>4) {dx=dy=dw=0;}
    if (h.buttons!=sent.buttons || dx || dy || dw) {
        int x=limit_delta(dx,32767),y=limit_delta(dy,32767),w=limit_delta(dw,127);
        uint8_t b[]={1,h.buttons,(uint8_t)x,(uint8_t)(x>>8),(uint8_t)y,(uint8_t)(y>>8),(uint8_t)w};
        if (send_usb(b,sizeof(b))) { dx-=x;dy-=y;dw-=w;sent.buttons=h.buttons; }
        else {dx=x;dy=y;dw=w;}
    }
    if (sent.mods!=h.mods || memcmp(sent.keys,h.keys,6)) {
        uint8_t b[9]={2,h.mods,0}; memcpy(b+3,h.keys,6);
        if (send_usb(b,9)) { sent.mods=h.mods; memcpy(sent.keys,h.keys,6); }
    }
}
/* An exact address and a complete name are selection hints, not authentication. */
typedef struct {uint8_t role,mask,type,addr[6];char name[32];} target_t;
typedef struct {uint32_t tag;target_t items[SLOTS];} profile_t;
static profile_t profiles HID_STORAGE;
#define targets (profiles.items)
typedef enum { FREE, STOP, LINK, PAIR, MTU, SERVICES, PROPS, MAP, REF, SUB, READY, CLOSE, FAILED } phase_t;
typedef struct {
    phase_t phase;
    uint16_t conn, lo, hi, map, input[MAX_INPUT], ref[MAX_INPUT];
    uint8_t inputs,refs,cursor,ref_id[MAX_INPUT],notify[MAX_INPUT];
    uint16_t ref_target[MAX_INPUT];
    uint32_t deadline, retry, reports, keyboard_reports;
    uint8_t attempts;
    sle_addr_t addr;
    layout_t layout[MAX_INPUT];
    held_t state[MAX_INPUT];
} peer_t;
static peer_t peers[SLOTS] HID_STORAGE;
static int active=-1;
static uint8_t client;
static volatile uint32_t enabled=WAIT,power=WAIT,scanned,overrun,lost;
static volatile uint32_t notifications, invalid;
static uint16_t dropped_id[SLOTS];
static volatile unsigned dropped_count;
static volatile bool scanning;
static uint32_t scan_at;

static sle_seek_param_t scan_param={.own_addr_type=0,.filter_duplicates=0,
    .seek_filter_policy=SLE_SEEK_FILTER_ALLOW_ALL,.seek_phys=SLE_SEEK_PHY_1M,
    .seek_type={SLE_SEEK_ACTIVE},.seek_interval={100},.seek_window={100}};
static void enable_cb(uint8_t rc) {enabled=rc;}
static void power_cb(uint8_t rc) {power=rc;}
static sle_dev_manager_callbacks_t dm={.sle_enable_cb=enable_cb,.sle_power_on_cb=power_cb};
static bool due(uint32_t now,uint32_t at) { return (int32_t)(now-at)>=0; }
/* Type/length outer name, nested DIS name, and older length/type spelling.
 * A complete name must fit the advertised field and the stored profile. */
static bool extract_fields(const uint8_t *d,unsigned size,char *name,bool legacy,uint8_t *appearance)
{
    bool hit=false;
    while (size) {
        if (size<2 || (legacy && !d[0])) {return false;}
        unsigned type=legacy?d[1]:d[0], len=legacy?d[0]-1u:d[1];
        if (len>size-2) {return false;}
        const uint8_t *v=d+2;d+=2+len;size-=2+len;
        bool dis=!legacy && type==3 && len>=2 && v[0]==9 && v[1]==6;
        if (dis) {v+=2;len-=2;}
        else if (type!=0x0b) {continue;}
        while (len) {
            unsigned n=len,tag=6;
            if (dis) {
                if (len<2) {return false;}
                tag=v[0];n=v[1];v+=2;len-=2;
                if (n>len) {return false;}
            }
            if (tag==7 && n==3 && appearance) {memcpy(appearance,v,3);}
            if (tag==6) {
                if (!n || n>31 || memchr(v,0,n)) {return false;}
                if (hit && (strlen(name)!=n || memcmp(name,v,n))) {return false;}
                memcpy(name,v,n);name[n]=0;hit=true;
            }
            v+=n;len-=n;
        }
    }
    return hit;
}
static bool get_name(const sle_seek_result_info_t *r,char *name,uint8_t *appearance)
{
    if (extract_fields(r->data,r->data_length,name,false,appearance)) {return true;}
    if (appearance) {memset(appearance,0,3);}
    return extract_fields(r->data,r->data_length,name,true,NULL);
}
#ifdef H10_HOST_TEST
static bool name_match(const target_t *t,const sle_seek_result_info_t *r)
{char name[32];return get_name(r,name,NULL) && !strcmp(t->name,name);}
#endif
typedef enum { SCAN_ON,SCAN_OFF,CONNECT,PAIRED,AUTH,EXCH,SERVICE,PROP,DONE,VALUE,WROTE,PASSKEY } kind_t;
typedef struct {
    kind_t kind; uint8_t a,b; uint16_t id,h,end; uint32_t rc,op;
    union {sle_addr_t addr; sle_uuid_t uuid;} u;
} event_t;
typedef struct { uint16_t id,h; uint8_t len,data[33]; } sample_t;
static event_t events[NODES] HID_STORAGE;
static sample_t samples[BURST] HID_STORAGE;
static volatile unsigned ew,er,sw,sr;
static uint8_t read_buffers[2][MAPLEN] HID_STORAGE, map_data[MAPLEN] HID_STORAGE;
static volatile uint8_t read_index;
static uint16_t map_len;
static volatile bool read_pending;
static volatile int found=-1;
static sle_addr_t found_addr;
static volatile uint8_t wanted;
static void phase(peer_t *p,phase_t st,uint32_t timeout);
static uint8_t input_id(peer_t *p,unsigned j);
static void subscribe(unsigned k);
static void fail_peer(unsigned k,uint32_t rc);
#ifndef H10_HOST_TEST
#include "v14_device.h"
#endif
#include "panel.h"
static void post(event_t *e)
{
    unsigned f=osal_irq_lock();
    if (ew-er<NODES) { events[ew%NODES]=*e; ew++; } else { lost++; }
    osal_irq_restore(f);
}
static void result_cb(sle_seek_result_info_t *r)
{
    if (!r || !r->data) {return;}
    scanned++;
    if (!panel.discover && (found>=0 || !wanted)) {return;}
    target_t v={0};uint8_t appearance[3]={0};
    if (!get_name(r,v.name,appearance)) {return;}
    if (panel.discover) {note_device(r,v.name,appearance);return;}
    v.type=r->addr.type;memcpy(v.addr,r->addr.addr,6);
    unsigned f=osal_irq_lock();
    for (unsigned k=0;k<SLOTS;k++) {
        if ((wanted&(1u<<k)) && found<0 && same_device(&targets[k],&v)) {
            panel.hint[k]=appearance_hint(appearance);
            found_addr=r->addr;found=(int)k;break;
        }
    }
    osal_irq_restore(f);
}
static void start_cb(errcode_t rc) { event_t e={.kind=SCAN_ON,.rc=rc};post(&e); }
static void stop_cb(errcode_t rc) { event_t e={.kind=SCAN_OFF,.rc=rc};post(&e); }
static sle_announce_seek_callbacks_t seek={.seek_result_cb=result_cb,.seek_enable_cb=start_cb,.seek_disable_cb=stop_cb};
static void connection_cb(uint16_t id,const sle_addr_t *addr,sle_acb_state_t st,sle_pair_state_t pair,sle_disc_reason_t why)
{
    event_t e={.kind=CONNECT,.id=id,.a=st,.b=pair,.rc=why,.op=addr!=NULL}; if (addr) {e.u.addr=*addr;} post(&e);
}
static void pair_cb(uint16_t id,const sle_addr_t *a,errcode_t rc)
{ unused(a); event_t e={.kind=PAIRED,.id=id,.rc=rc};post(&e); }
static void auth_cb(uint16_t id,const sle_addr_t *a,errcode_t rc,const sle_auth_info_evt_t *v)
{ unused(a);unused(v); event_t e={.kind=AUTH,.id=id,.rc=rc};post(&e); }
static void key_cb(uint16_t id) { event_t e={.kind=PASSKEY,.id=id};post(&e); }
static sle_connection_callbacks_t conn_cb={.connect_state_changed_cb=connection_cb,.pair_complete_cb=pair_cb,
    .auth_complete_cb=auth_cb,.passkey_req_cb=key_cb};
static void exchange_cb(uint8_t c,uint16_t id,ssap_exchange_info_t *v,errcode_t rc)
{ unused(c);event_t e={.kind=EXCH,.id=id,.rc=rc,.op=v?v->mtu_size:0};post(&e); }
static void service_cb(uint8_t c,uint16_t id,ssapc_find_service_result_t *v,errcode_t rc)
{
    unused(c);if (!v || rc) {return;}
    event_t e={.kind=SERVICE,.id=id,.h=v->start_hdl,.end=v->end_hdl,.u.uuid=v->uuid};post(&e);
}
static void prop_cb(uint8_t c,uint16_t id,ssapc_find_property_result_t *v,errcode_t rc)
{
    unused(c);if (!v || rc) {return;}
    event_t e={.kind=PROP,.id=id,.h=v->handle,.op=v->operate_indication,.u.uuid=v->uuid};
    for (unsigned j=0;j<v->descriptors_count;j++) {
        if (v->descriptors_type[j]==SSAP_DESCRIPTOR_CLIENT_CONFIGURATION) {e.b=1;break;}
    }
    post(&e);
}
static void done_cb(uint8_t c,uint16_t id,ssapc_find_structure_result_t *v,errcode_t rc)
{ unused(c);event_t e={.kind=DONE,.id=id,.a=v?v->type:255,.rc=rc};post(&e); }
static void read_cb(uint8_t c,uint16_t id,ssapc_handle_value_t *v,errcode_t rc)
{
    unused(c);event_t e={.kind=VALUE,.id=id,.rc=rc};
    if (read_pending) {lost++;return;}
    e.a=read_index;
    if (v) {e.h=v->handle;}
    if (!rc && v && v->data && v->data_len<=MAPLEN) {
        e.end=v->data_len;memcpy(read_buffers[e.a],v->data,e.end);
    }
    read_pending=true;post(&e);
}
static void write_cb(uint8_t c,uint16_t id,ssapc_write_result_t *v,errcode_t rc)
{ unused(c);event_t e={.kind=WROTE,.id=id,.rc=rc,.h=v?v->handle:0};post(&e); }
static void notify_cb(uint8_t c,uint16_t id,ssapc_handle_value_t *v,errcode_t rc)
{
    unused(c);notifications++;
    if (rc || !v || !v->data || !v->data_len || v->data_len>sizeof(samples[0].data)) {invalid++;return;}
    unsigned f=osal_irq_lock();
    if (sw-sr>=BURST) {
        overrun++;
        unsigned j=0;
        while (j<dropped_count && dropped_id[j]!=id) {j++;}
        if (j==dropped_count && j<SLOTS) {dropped_id[j]=id;dropped_count++;}
    } else {
        sample_t *r=&samples[sw%BURST];r->id=id;r->h=v->handle;r->len=(uint8_t)v->data_len;
        memcpy(r->data,v->data,r->len);sw++;
    }
    osal_irq_restore(f);
}
static ssapc_callbacks_t ssap={.exchange_info_cb=exchange_cb,.find_structure_cb=service_cb,
    .ssapc_find_property_cbk=prop_cb,.find_structure_cmp_cb=done_cb,.read_cfm_cb=read_cb,
    .write_cfm_cb=write_cb,.notification_cb=notify_cb,.indication_cb=notify_cb};

static uint16_t uuid16(const sle_uuid_t *u)
{
    if (u->len!=2) {return 0;}
    const uint8_t *q=u->uuid;
    if (q[14] || q[15]) { q+=14; }
    uint16_t a=(uint16_t)((q[0]<<8)|q[1]);
    if (a==0x0b06 || (q[1]==0x10 && q[0]>=0x39 && q[0]<=0x3e)) { return (uint16_t)((q[1]<<8)|q[0]); }
    return a;
}
static void phase(peer_t *p,phase_t st,uint32_t timeout)
{
    p->phase=st;p->deadline=NOW+timeout;
}
static void reset_peer(unsigned k)
{
    peer_t *p=&peers[k];
    uint8_t tries=p->attempts;
    panel.caps[k]=0;panel.map_size[k]=0;
    memset(p,0,sizeof(*p));p->attempts=tries;p->retry=NOW+2500;
    if (tries>=3) {p->phase=FAILED;}
    memset(&held[k],0,sizeof(held[k])); flush_usb();
    if (active==(int)k) {active=-1;}
}
static void fail_peer(unsigned k,uint32_t rc)
{
    peer_t *p=&peers[k];
    panel.err[k]=rc;osal_printk(LOG "fail slot=%u phase=%u rc=%x\r\n",k,p->phase,rc);
    if (p->phase>=LINK && p->phase<CLOSE) {
        phase(p,CLOSE,3000);
        uint32_t r=sle_disconnect_remote_device(&p->addr);
        if (!r) {return;}
    }
    reset_peer(k);
}
static void discover(unsigned k,phase_t st)
{
    peer_t *p=&peers[k];
    ssapc_find_structure_param_t q={0};
    q.type=st==SERVICES?SSAP_FIND_TYPE_PRIMARY_SERVICE:SSAP_FIND_TYPE_PROPERTY;
    q.start_hdl=st==PROPS && p->lo?p->lo:1;
    q.end_hdl=st==PROPS && p->hi?p->hi:0xffff;
    phase(p,st,6000);
    uint32_t rc=ssapc_find_structure(client,p->conn,&q);
    if (rc) {if (st==SERVICES) {discover(k,PROPS);} else {fail_peer(k,rc);} }
}
static void exchange(unsigned k)
{
    peer_t *p=&peers[k];ssap_exchange_info_t info={.mtu_size=512,.version=1};
    phase(p,MTU,3000);
    uint32_t rc=ssapc_exchange_info_req(client,p->conn,&info);
    if (rc) {discover(k,SERVICES);}
}
static void read_value(unsigned k,phase_t st,uint16_t h)
{
    peer_t *p=&peers[k];phase(p,st,4000);
    uint32_t rc=ssapc_read_req(client,p->conn,h,SSAP_PROPERTY_TYPE_VALUE);
    if (rc) {fail_peer(k,rc);}
}
static uint8_t cfg[2][2]={{1,0},{2,0}};
static uint8_t input_id(peer_t *p,unsigned j)
{
    for (unsigned r=0;r<p->refs;r++) {
        if (p->ref_target[r]==p->input[j] || (!p->ref_target[r] && p->inputs==1 && p->refs==1)) {return p->ref_id[r];}
    }
    return 0;
}
/* Two report IDs may share one notifying property. Require the ID in
 * every shared payload. Never route a mixed channel by packet size alone. */
static bool shared_input(const peer_t *p)
{
    return p->inputs==2 && p->input[0]==p->input[1];
}
static void subscription_result(peer_t *p,uint32_t rc)
{
    unsigned j=p->cursor++;
    if (rc) {p->layout[j].role=0;}
    if (shared_input(p)) {
        if (rc) {p->layout[1].role=0;}
        p->cursor=p->inputs;
    }
}
static void subscribe(unsigned k)
{
    peer_t *p=&peers[k];
    while (p->cursor<p->inputs) {
        unsigned j=p->cursor;
        if (!p->layout[j].role) {p->cursor++;continue;}
        ssapc_write_param_t w={.handle=p->input[j],.type=SSAP_DESCRIPTOR_CLIENT_CONFIGURATION,
            .data_len=2,.data=cfg[p->notify[j]]};
        phase(p,SUB,4000);
        uint32_t rc=ssapc_write_req(client,p->conn,&w);
        osal_printk(LOG "subscribe h=%x id=%u bits=%u rc=%x\r\n",w.handle,p->layout[j].id,p->layout[j].bits,rc);
        if (!rc) {return;}
        subscription_result(p,rc);
    }
    uint8_t ready=subscribed(p);
    if (!ready) {fail_peer(k,0xe101);return;}
    p->attempts=0;p->phase=READY;active=-1;panel.ticket++;
    panel.err[k]=ready!=panel.caps[k]?0xe104:0;
    if (panel.temporary&(1u<<k)) {panel.temporary&=~(1u<<k);save_profiles();}
    osal_printk(LOG "READY slot=%u conn=%u caps=%u sub=%u enabled=%u\r\n",k,p->conn,panel.caps[k],ready,ready&targets[k].role);
}
static void read_next(unsigned k)
{
    peer_t *p=&peers[k];
    if (p->cursor<p->refs) {read_value(k,REF,p->ref[p->cursor]);return;}
    p->cursor=0;
    /* Parse by HID application and reference, independent of advertising and
     * of the user filter. Only supported input layouts are subscribed. */
    for (unsigned j=0;j<p->inputs;j++) {
        uint8_t id=input_id(p,j);
        if (!id && p->inputs>1) {continue;}
        layout_t *l=&p->layout[j];
        if (!parse_map(l,MOUSE,id,map_data,map_len)) {
            (void)parse_map(l,KEYBOARD,id,map_data,map_len);
        } else if (!id && parse_map(&p->layout[1],KEYBOARD,0,map_data,map_len)) {
            if (!l->id || !p->layout[1].id || l->id==p->layout[1].id) {l->role=0;continue;}
            p->input[1]=p->input[0];p->notify[1]=p->notify[0];p->inputs=2;
            break;
        }
    }
    panel.caps[k]=subscribed(p);
    if (!panel.caps[k]) {p->attempts=3;fail_peer(k,0xe101);return;}
    subscribe(k);
}
static void connected(unsigned k,event_t *e)
{
    peer_t *p=&peers[k];p->conn=e->id;map_len=0;
    if (e->b==SLE_PAIR_PAIRED) {exchange(k);return;}
    phase(p,PAIR,18000);
    if (e->b==SLE_PAIR_PAIRING) {return;}
    uint32_t rc=sle_pair_remote_device(&p->addr);
    osal_printk(LOG "pair request=%x\r\n",rc);
    if (rc) {fail_peer(k,rc);}
}
static void handle(event_t *e)
{
    if (e->kind==SCAN_ON) {
        scanning=!e->rc;scan_at=NOW+2000;
        osal_printk(LOG "scan=%x\r\n",e->rc);return;
    }
    if (e->kind==SCAN_OFF) {
        scanning=false;panel.stopping=0;scan_at=NOW;
        if (active<0 || peers[active].phase!=STOP) {return;}
        peer_t *p=&peers[active];
        if (e->rc) {fail_peer((unsigned)active,e->rc);return;}
        phase(p,LINK,12000);
        uint32_t rc=sle_connect_remote_device(&p->addr);
        osal_printk(LOG "connect request=%x\r\n",rc);
        if (rc) {panel.err[active]=rc;reset_peer((unsigned)active);}
        return;
    }
    if (e->kind==CONNECT) {
        osal_printk(LOG "link conn=%u state=%u pair=%u why=%x\r\n",e->id,e->a,e->b,e->rc);
        for (unsigned k=0;k<ARRAY_LEN(targets);k++) {
            peer_t *p=&peers[k];
            if (p->phase<LINK || p->phase>CLOSE) {continue;}
            if (p->phase==LINK) {
                if (!e->op || memcmp(e->u.addr.addr,p->addr.addr,6)) {continue;}
            } else if (p->conn!=e->id) {continue;}
            if (e->a==SLE_ACB_STATE_CONNECTED && p->phase==LINK) {connected(k,e);}
            if (e->a==SLE_ACB_STATE_DISCONNECTED || e->a==SLE_ACB_STATE_NONE) {
                if (p->phase!=CLOSE) {panel.err[k]=e->rc;}reset_peer(k);
            }
            return;
        }
        return;
    }
    if (active<0) {return;}
    unsigned k=(unsigned)active;peer_t *p=&peers[k];
    if (p->phase<PAIR || p->phase>=READY || p->conn!=e->id) {return;}
    if (e->kind==AUTH || e->kind==PAIRED || e->kind==PASSKEY) {
        osal_printk(LOG "security event=%u status=%x\r\n",e->kind,e->rc);
        if (e->rc || e->kind==PASSKEY) { p->attempts=3;fail_peer(k,e->rc);return; }
        if (e->kind==PAIRED && p->phase==PAIR) {exchange(k);}
    } else if (e->kind==EXCH && p->phase==MTU) {discover(k,SERVICES);
    } else if (e->kind==SERVICE || e->kind==PROP) {
        unsigned u=uuid16(&e->u.uuid);
        if (e->kind==SERVICE && u==0x060b && !p->lo) {p->lo=e->h;p->hi=e->end;}
        if (e->kind!=PROP || p->phase!=PROPS || !e->h) {return;}
        if (u==0x1039) {p->map=e->h;}
        if (u==0x103b && p->refs<MAX_INPUT) {p->ref[p->refs++]=e->h;}
        if (u==0x103c && p->inputs<MAX_INPUT && (e->op&0x18)) {
            p->notify[p->inputs]=(e->op&8)?0:1;p->input[p->inputs++]=e->h;
        }
    } else if (e->kind==DONE) {
        if (p->phase==SERVICES) {discover(k,PROPS);}
        else if (p->phase==PROPS) {
            if (p->map && p->inputs) {read_value(k,MAP,p->map);}
            else {p->attempts=3;fail_peer(k,0xe102);}
        }
    } else if (e->kind==VALUE && (p->phase==MAP || p->phase==REF)) {
        const uint8_t *read_data=read_buffers[e->a];
        uint16_t h=p->phase==MAP?p->map:p->ref[p->cursor];
        if (e->h && h!=e->h) {return;}
        if (p->phase==MAP) {
            if (!e->end || e->rc) {fail_peer(k,e->rc);return;}
            panel.map_size[k]=e->end;map_len=e->end;memcpy(map_data,read_data,map_len);
        } else {

            if (e->end>=2 && read_data[1]==1) {
                p->ref_id[p->cursor]=read_data[0];
                if (e->end>=4) {p->ref_target[p->cursor]=(uint16_t)(read_data[2]|(read_data[3]<<8));}
            }
            p->cursor++;
        }
        read_next(k);
    } else if (e->kind==WROTE && p->phase==SUB) {
        if (e->h && e->h!=p->input[p->cursor]) {return;}
        subscription_result(p,e->rc);subscribe(k);
    }
}
static void input_report(const sample_t *r)
{
    for (unsigned k=0;k<ARRAY_LEN(targets);k++) {
        peer_t *p=&peers[k];
        if (p->phase!=READY || p->conn!=r->id) {continue;}
        for (unsigned j=0;j<p->inputs;j++) {
            layout_t *l=&p->layout[j];
            if (p->input[j]!=r->h || !(l->role&targets[k].role)) {continue;}
            if (shared_input(p) && (r->len!=(l->bits+7u)/8u+1u || r->data[0]!=l->id)) {continue;}
            motion_t m;
            if (!decode_report(l,r->data,r->len,&p->state[j],&m)) {
                if (bad++<3) {osal_printk(LOG "reject h=%x len=%u\r\n",r->h,r->len);} return;
            }
            held[k]=merge_held(p->state);p->reports++;
            if (l->role==KEYBOARD) {p->keyboard_reports++;}
            if (m.x || m.y || m.wheel) {
                uint32_t now=NOW;
                if (now-last_motion>4) {dx=dy=dw=0;}
                last_motion=now;dx+=m.x;dy+=m.y;dw+=m.wheel;
            }
            flush_usb();return;
        }
    }
}

static void poll_radio(uint32_t now)
{
    if (active>=0) {
        unsigned k=(unsigned)active;peer_t *p=&peers[k];
        if (due(now,p->deadline)) {
            if (p->phase==MTU) {discover(k,SERVICES);}
            else if (p->phase==SUB && p->cursor>0) {
                /* Keep already acknowledged inputs on an optional channel timeout.
                 * Do not issue another write with a late confirmation pending. */
                while (p->cursor<p->inputs) {subscription_result(p,0xe100);}
                subscribe(k);
            } else {fail_peer(k,0xe100);}
        }
        return;
    }
    uint8_t mask=0;
    for (unsigned k=0;k<ARRAY_LEN(targets);k++) {
        if (!panel.discover && !(panel.paused&(1u<<k)) && targets[k].role && peers[k].phase==FREE && due(now,peers[k].retry)) {mask|=(uint8_t)(1u<<k);}
    }
    unsigned f=osal_irq_lock();wanted=mask;
    if (found>=0 && !(mask&(1u<<found))) {found=-1;}
    osal_irq_restore(f);
    if (panel.stopping) {
        if (!due(now,scan_at)) {return;}
        panel.stopping=0;scanning=false;
    }
    if (!mask && !panel.discover) {
        if (scanning && !sle_stop_seek()) {panel.stopping=1;scan_at=now+3000;}
        return;
    }
    if (!scanning && due(now,scan_at)) {
        scan_at=now+4000;
        uint32_t rc=sle_start_seek();
        osal_printk(LOG "seek request=%x\r\n",rc);
    }
    if (scanning && found>=0) {
        unsigned k=(unsigned)found;wanted=0;
        peer_t *p=&peers[k];p->addr=found_addr;
        active=(int)k;p->attempts++;phase(p,STOP,3000);
        osal_printk(LOG "target slot=%u try=%u\r\n",k,p->attempts);found=-1;
        uint32_t rc=sle_stop_seek();
        if (rc) {fail_peer(k,rc);}
    }
}
static void drain(void)
{
    static uint32_t seen;
    unsigned end=ew;
    while (er!=end) {
        unsigned f=osal_irq_lock();
        event_t e=events[er%NODES];er++;
        /* A synchronous read callback may run inside handle(). */
        if (e.kind==VALUE) {read_index^=1;read_pending=false;}
        osal_irq_restore(f);
        handle(&e);
    }
    if (lost!=seen) {
        seen=lost;read_pending=false;osal_printk(LOG "event overflow=%u\r\n",seen);
        for (unsigned k=0;k<SLOTS;k++) {memset(peers[k].state,0,sizeof(peers[k].state));}
        memset(held,0,sizeof(held));sr=sw;
        if (active>=0) {fail_peer((unsigned)active,0xe103);}
    }
    uint16_t ids[SLOTS];
    unsigned flags=osal_irq_lock();
    end=sw;
    unsigned count=dropped_count;
    for (unsigned j=0;j<count;j++) {ids[j]=dropped_id[j];}
    dropped_count=0;osal_irq_restore(flags);
    while (sr!=end) {
        unsigned f=osal_irq_lock();
        sample_t r=samples[sr%BURST];sr++;
        osal_irq_restore(f);input_report(&r);
    }
    /* A lost release must not leave a button down or release another peer. */
    for (unsigned j=0;j<count;j++) {
        for (unsigned k=0;k<SLOTS;k++) {
            if (peers[k].phase==READY && peers[k].conn==ids[j]) {
                memset(peers[k].state,0,sizeof(peers[k].state));memset(&held[k],0,sizeof(held[k]));
            }
        }
    }
    flush_usb();
}
#ifndef H10_HOST_TEST
static void loop(void)
{
    uint32_t beat=NOW+2000;
    for (;;) {
        drain();
        uint32_t now=NOW;panel_poll(now);
        if (v14_switch) {
            panel.discover=0;wanted=0;
            if (scanning) {(void)sle_stop_seek();}
            memset(held,0,sizeof(held));dx=dy=dw=0;
            for (unsigned j=0;j<SLOTS;j++) {
                if (peers[j].phase==READY) {(void)sle_disconnect_remote_device(&peers[j].addr);}
            }
            for (unsigned j=0;j<20;j++) {flush_usb();osal_msleep(5);}
            v14_download();
        }
        if (v14_radio) {poll_radio(now);}
        if (due(now,beat)) {
            beat=now+2000;
            osal_printk(LOG "HB ms=%u scan=%u ads=%u phase=%u ntf=%u in=%u usb=%u busy=%u bad=%u drop=%u ctl=%u\r\n",
                now,scanning,scanned,peers[0].phase,notifications,peers[0].reports,tx,busy,bad+invalid,overrun,panel.commands);
        }
        osal_msleep(1);
    }
}
static uint32_t init_client(void)
{
    sle_addr_t local={.type=0,.addr={0x21,0x0b,0,0,0,2}};
    sle_uuid_t uuid={0};
    uint32_t rc=sle_dev_manager_register_callbacks(&dm);
    if (rc) {return rc;}
    rc=enable_sle();
    osal_printk(LOG "enable=%x\r\n",rc);
    for (unsigned i=0;i<100 && enabled==WAIT && power==WAIT;i++) {osal_msleep(20);}
    if (!power && enabled==WAIT) {rc=enable_sle();osal_printk(LOG "enable retry=%x\r\n",rc);}
    for (unsigned i=0;i<100 && enabled==WAIT;i++) {osal_msleep(20);}
    if (enabled) {return enabled;}
    rc=sle_set_local_addr(&local);
    if (!rc) {rc=sle_announce_seek_register_callbacks(&seek);}
    if (!rc) {rc=sle_connection_register_callbacks(&conn_cb);}
    if (!rc) {rc=ssapc_register_callbacks(&ssap);}
    if (rc) {return rc;}
    rc=ssapc_register_client(&uuid,&client);
    if (rc) {return rc;}
    osal_msleep(500);return sle_set_seek_param(&scan_param);
}
static int probe_task(void *arg)
{
    unused(arg);
    uint32_t rc=uapi_clock_control(CLOCK_CONTROL_FREQ_LEVEL_CONFIG,CLOCK_FREQ_LEVEL_HIGH);
    load_profiles();
    unsigned configured=0;
    for (unsigned k=0;k<SLOTS;k++) { if (targets[k].role) {configured++;} }
    osal_printk(LOG "v14E BS21E 1M hold=%x slots=%u configured=%u\r\n",rc,SLOTS,configured);
    osal_msleep(4112);clocks("wake1");
    if (!rc) {start_usb();}
    if (usb_index>=0) {
        osal_task *reader=osal_kthread_create(panel_reader,NULL,"HIDCTL",0x800u);
        if (reader) {osal_kthread_set_priority(reader,25u);}
        osal_printk(LOG "panel=%u nv=%u\r\n",reader!=NULL,panel.nv);
    }
    osal_msleep(4112);clocks("before_SLE");
    if (!rc) {rc=init_client();}
    v14_radio=rc==0;
    osal_printk(LOG "radio rc=%x\r\n",rc);
    loop();
    return 0;
}
static void probe_entry(void)
{
    /* NOLOAD: initialise exactly the reserved DTCM area before any SDK
     * callback registration or worker creation. The heap starts above it. */
    memset(__hid_begin__,0,(uintptr_t)__hid_end__-(uintptr_t)__hid_begin__);
    osal_kthread_lock();
    osal_task *task=osal_kthread_create(probe_task,NULL,"SLEHID",0x1800u);
    if (task) {osal_kthread_set_priority(task,24u);}
    osal_kthread_unlock();
    if (!task) {osal_printk(LOG "task creation failed\r\n");}
}
app_run(probe_entry);
#endif
