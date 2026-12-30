/* Host simulation with SDK SLE types, the real bridge and a fake transport.
 * No PC HID, radio, serial or USB calls. All callbacks may complete inline. */
#define H10_HOST_TEST 1
#ifdef NDEBUG
#undef NDEBUG
#endif
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
/* Fail in the console, including on Windows builds with an interactive CRT. */
#undef assert
#define assert(x) do {if (!(x)) {fprintf(stderr,"test_bridge line %d: %s\n",__LINE__,#x);exit(1);}} while(0)
#include <stdint.h>
#include <string.h>
#define unused(x) ((void)(x))
#define osal_printk printf
static uint8_t flash[256],reply[64];
static unsigned flash_length,writes,write_error;
static uint32_t uapi_nv_read(uint16_t key,uint16_t size,uint16_t *len,uint8_t *d)
{
    assert(key==0x11 && size<=sizeof(flash));*len=(uint16_t)flash_length;
    memcpy(d,flash,flash_length);return flash_length?0:0x80003081u;
}
static uint32_t uapi_nv_write(uint16_t key,uint8_t *d,uint16_t size)
{
    if (write_error) {return 1;}
    assert(key==0x11 && size<=sizeof(flash));flash_length=size;memcpy(flash,d,size);writes++;return 0;
}
static uint32_t now_ms=10000;
static uint32_t uapi_tcxo_get_ms(void) {return now_ms;}
static unsigned osal_irq_lock(void) {return 1;}
static void osal_irq_restore(unsigned state) {assert(state==1);}
static uint8_t mouse[7],keyboard[9];
static unsigned stalled;
static size_t fhid_send_data(uint8_t idx,const char *buf,size_t n)
{
    assert(idx==0);
    if (stalled) {stalled--;return (size_t)-1;}
    if (buf[0]==6) {assert(n==sizeof(reply));memcpy(reply,buf,n);}
    else if (buf[0]==1) {assert(n==sizeof(mouse));memcpy(mouse,buf,n);}
    else {assert(buf[0]==2 && n==sizeof(keyboard));memcpy(keyboard,buf,n);}
    return n;
}
#include "sle_mouse_probe.c"
static const uint8_t demo_monitor_map[] = {
    0x00, 0x05, 0x01, 0x09, 0x02, 0xa1, 0x01, 0x09, 0x01, 0xa1, 0x00, 0x85, 0x01, 0x05, 0x09, 0x19,
    0x01, 0x29, 0x05, 0x15, 0x00, 0x25, 0x01, 0x95, 0x05, 0x75, 0x01, 0x81, 0x02, 0x95, 0x01, 0x75,
    0x03, 0x81, 0x01, 0x05, 0x01, 0x09, 0x30, 0x09, 0x31, 0x16, 0x01, 0xf8, 0x26, 0xff, 0x07, 0x75,
    0x0c, 0x95, 0x02, 0x81, 0x06, 0x05, 0x01, 0x09, 0x38, 0x15, 0x81, 0x25, 0x7f, 0x75, 0x08, 0x95,
    0x01, 0x81, 0x06, 0xc0, 0xc0, 0x00, 0x05, 0x01, 0x09, 0x06, 0xa1, 0x01, 0x85, 0x02, 0x05, 0x07,
    0x19, 0xe0, 0x29, 0xe7, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x08, 0x81, 0x02, 0x95, 0x05,
    0x05, 0x08, 0x19, 0x01, 0x29, 0x05, 0x91, 0x02, 0x95, 0x01, 0x75, 0x03, 0x91, 0x01, 0x95, 0x06,
    0x75, 0x08, 0x15, 0x00, 0x26, 0xa4, 0x00, 0x05, 0x07, 0x19, 0x00, 0x2a, 0xa4, 0x00, 0x81, 0x00,
    0xc0, 0x00, 0x05, 0x0c, 0x09, 0x01, 0xa1, 0x01, 0x85, 0x03, 0x19, 0x00, 0x2a, 0x3c, 0x03, 0x15,
    0x00, 0x26, 0x3c, 0x03, 0x95, 0x01, 0x75, 0x10, 0x81, 0x00, 0xc0
};
static unsigned pair_count, demo_mode, sub_writes, fail_handle, timeout_handle;
static unsigned replay_device(unsigned id) {return demo_mode && id==0;}
static sle_uuid_t short_uuid(uint16_t code)
{
    sle_uuid_t u={.len=2};u.uuid[14]=(uint8_t)code;u.uuid[15]=(uint8_t)(code>>8);return u;
}
errcode_t sle_start_seek(void) {seek.seek_enable_cb(0);return 0;}
errcode_t sle_stop_seek(void) {seek.seek_disable_cb(0);return 0;}
errcode_t sle_connect_remote_device(const sle_addr_t *a)
{
    assert(active>=0 && !scanning && a->type==targets[active].type);
    conn_cb.connect_state_changed_cb((uint16_t)active,a,SLE_ACB_STATE_CONNECTED,
        active==3?SLE_PAIR_PAIRED:SLE_PAIR_NONE,0);
    return 0;
}
errcode_t sle_disconnect_remote_device(const sle_addr_t *a)
{
    conn_cb.connect_state_changed_cb((uint16_t)active,a,SLE_ACB_STATE_DISCONNECTED,SLE_PAIR_NONE,0);return 0;
}
errcode_t sle_pair_remote_device(const sle_addr_t *a)
{
    pair_count++;conn_cb.pair_complete_cb((uint16_t)active,a,0);return 0;
}
errcode_t ssapc_exchange_info_req(uint8_t c,uint16_t id,ssap_exchange_info_t *v)
{
    assert(v->mtu_size==512 && id==active);ssap.exchange_info_cb(c,id,v,0);return 0;
}
errcode_t ssapc_find_structure(uint8_t c,uint16_t id,ssapc_find_structure_param_t *v)
{
    uint16_t lo=replay_device(id)?0x10:4, hi=replay_device(id)?0x18:9;
    if (v->type==SSAP_FIND_TYPE_PRIMARY_SERVICE) {
        ssapc_find_service_result_t service={.start_hdl=lo,.end_hdl=hi,.uuid=short_uuid(0x060b)};
        ssap.find_structure_cb(c,id,&service,0);
    } else {
        assert(v->type==SSAP_FIND_TYPE_PROPERTY && v->start_hdl==lo && v->end_hdl==hi);
        uint16_t types[]={0x1039,0x103c,0x103b,0x103c,0x103b,0x103c,0x103b,0x103a};
        for (unsigned j=0;j<(replay_device(id)?8u:3u);j++) {
            ssapc_find_property_result_t p={.handle=(uint16_t)(lo+1+j),.uuid=short_uuid(types[j]),
                .operate_indication=types[j]==0x103c?(id==3?0x210:0x209):1};
            ssap.ssapc_find_property_cbk(c,id,&p,0);
        }
    }
    ssapc_find_structure_result_t result={.type=v->type};ssap.find_structure_cmp_cb(c,id,&result,0);return 0;
}
errcode_t ssapc_read_req(uint8_t c,uint16_t id,uint16_t h,uint8_t type)
{
    assert(type==SSAP_PROPERTY_TYPE_VALUE);
    assert(replay_device(id)?(h==0x11 || h==0x13 || h==0x15 || h==0x17):(h==5 || h==7));
    uint8_t reported=replay_device(id)?(uint8_t)((h-0x11)/2):(id==0 || id==3?MOUSE:KEYBOARD);
    uint8_t ref[]={reported,1,(uint8_t)(h-1),0,0,0,0,0};
    uint8_t map[1+sizeof(usb_desc)]={0};memcpy(map+1,usb_desc,sizeof(usb_desc));
    ssapc_handle_value_t v={.handle=h,.data=h==5?map:ref,.data_len=h==5?sizeof(map):sizeof(ref)};
    if (h==0x11) {v.data=(uint8_t *)demo_monitor_map;v.data_len=sizeof(demo_monitor_map);}
    ssap.read_cfm_cb(c,id,&v,0);return 0;
}
errcode_t ssapc_write_req(uint8_t c,uint16_t id,ssapc_write_param_t *v)
{
    assert((v->handle==6 || v->handle==0x12 || v->handle==0x14) && v->type==SSAP_DESCRIPTOR_CLIENT_CONFIGURATION);
    assert(v->data_len==2 && v->data[0]==(id==3?2:1) && !v->data[1]);
    sub_writes++;if (v->handle==timeout_handle) {return 0;}
    ssapc_write_result_t result={.handle=v->handle};ssap.write_cfm_cb(c,id,&result,v->handle==fail_handle?7:0);return 0;
}
/* Synthetic 34-byte advertisement with nested DIS fields. */
static const uint8_t demo_frame[]={
    0x01,0x01,0x01,0x05,0x04,0x0b,0x06,0x09,0x06,0xff,0x02,0x00,0x00,0x03,0x13,0x09,
    0x06,0x07,0x03,0x02,0x05,0x00,0x06,0x0a,0x56,0x58,0x45,0x20,0x56,0x33,0x20,0x4e,0x4b,0x33
};
static void test_ad_formats(void)
{
    /* Synthetic response in SDK air_mouse format, independent of the capture. */
    uint8_t reply[12]={0x0b,10};memcpy(reply+2,demo_frame+24,10);
    sle_seek_result_info_t r={.event_type=0xb,.data=reply,.data_length=sizeof(reply)};
    assert(name_match(&targets[0],&r));
    reply[0]=0x0a;assert(!name_match(&targets[0],&r)); /* shortened name */
    reply[0]=6;assert(!name_match(&targets[0],&r));    /* not inside DIS */
    reply[0]=0xff;assert(!name_match(&targets[0],&r)); /* vendor bytes */
    reply[0]=0x0b;reply[1]=9;assert(!name_match(&targets[0],&r));
    reply[1]=10;r.data_length=11;assert(!name_match(&targets[0],&r));
    /* Move DIS before the other fields. Exercise non-Demo names as well. */
    uint8_t ad[34];memcpy(ad,demo_frame+13,21);memcpy(ad+21,demo_frame,13);
    r.data=ad;r.data_length=sizeof(ad);assert(name_match(&targets[0],&r));
    ad[0]=0xff;assert(!name_match(&targets[0],&r));
    uint8_t kb[]={3,11,9,6,6,7,'T','e','s','t','K','B','1',1,1,1};
    r.data=kb;r.data_length=sizeof(kb);assert(name_match(&targets[1],&r));
    assert(!name_match(&targets[0],&r) && !name_match(&targets[2],&r));
    kb[1]=12;assert(!name_match(&targets[1],&r));
    kb[1]=11;kb[5]=255;assert(!name_match(&targets[1],&r));
    kb[5]=7;kb[14]=255;assert(!name_match(&targets[1],&r));
}
static void replay_demo(void)
{
    uint8_t data[sizeof(demo_frame)+1]={0};
    sle_seek_result_info_t r={.event_type=3,.data=data,.data_length=sizeof(demo_frame),
        .addr={.addr={2,0,0,0,0,17}}};
    memcpy(data,demo_frame,sizeof(demo_frame));
    for (unsigned j=0;j<6;j++) {
        r.addr.addr[j]^=1;seek.seek_result_cb(&r);assert(found<0);r.addr.addr[j]^=1;
    }
    for (unsigned j=0;j<sizeof(demo_frame);j++) {
        r.data_length=(uint8_t)j;seek.seek_result_cb(&r);assert(found<0);
    }
    r.data_length=sizeof(data);seek.seek_result_cb(&r);assert(found<0);
    r.data_length=sizeof(demo_frame);
    const uint8_t indices[]={1,4,10,13,14,15,16,18,22,23,24,25,26,27,28,29,30,31,32,33};
    for (unsigned i=0;i<sizeof(indices);i++) {
        unsigned at=indices[i];
        data[at]=at<24?0xff:(uint8_t)(data[at]^1);
        seek.seek_result_cb(&r);assert(found<0);data[at]=demo_frame[at];
    }
    assert(!pair_count && !memcmp(data,demo_frame,sizeof(demo_frame)));
    seek.seek_result_cb(&r);assert(found==0);
    memset(data,0,sizeof(data));
    assert(found_addr.addr[3]==0 && panel.hint[0]==MOUSE);
    puts("test_bridge: H10A 34-byte Demo replay and malformed / address rejection passed");
}
static void join(unsigned k)
{
    now_ms+=5000;poll_radio(now_ms);drain();assert(scanning);
    uint8_t ad[48]={0};unsigned n=(unsigned)strlen(targets[k].name);
    ad[0]=(uint8_t)(n+1);ad[1]=0x0b;memcpy(ad+2,targets[k].name,n);
    sle_seek_result_info_t r={.data=ad,.data_length=(uint8_t)(n+2)};
    memcpy(r.addr.addr,targets[k].addr,6);
    r.addr.addr[0]^=1;seek.seek_result_cb(&r);assert(found<0);r.addr.addr[0]^=1;
    ad[2]^=1;seek.seek_result_cb(&r);assert(found<0);ad[2]^=1;
    r.data_length--;seek.seek_result_cb(&r);assert(found<0);r.data_length++;
    if (!k && !pair_count) {replay_demo();}
    else {seek.seek_result_cb(&r);}
    assert(found==(int)k);poll_radio(now_ms);
    for (unsigned i=0;i<20 && active>=0;i++) {drain();}
    if (timeout_handle) {assert(peers[k].phase==SUB);now_ms+=4001;poll_radio(now_ms);drain();}
    assert(!lost && !read_pending && active<0 && peers[k].phase==READY);
    assert(peers[k].layout[0].bits==(replay_device(k)?40:k==0 || k==3?48:64));
}
static void deliver(uint16_t id,uint8_t *bytes,uint16_t len)
{
    ssapc_handle_value_t value={.handle=6,.data_len=len,.data=bytes};
    if (id==3) {ssap.indication_cb(0,id,&value,0);} else {ssap.notification_cb(0,id,&value,0);}
}
static void disconnect(uint16_t id)
{
    conn_cb.connect_state_changed_cb(id,NULL,SLE_ACB_STATE_DISCONNECTED,SLE_PAIR_NONE,0);drain();
    assert(peers[id].phase==FREE);
}
static uint8_t q[64]={5,'B','S',1};
static void command(unsigned op,unsigned i,unsigned rc)
{
    q[4]++;q[5]=(uint8_t)op;q[6]=(uint8_t)i;panel_receive(q,64);assert(panel.pending==1);
    panel_poll(now_ms);if(reply[7]!=rc) {fprintf(stderr,"op=%u i=%u rc=%u expected=%u active=%d phase=%u\n",op,i,reply[7],rc,active,peers[i].phase);}assert(!panel.pending && reply[0]==6 && reply[4]==q[4] && reply[5]==op && reply[7]==rc);
}
static void test_panel(void)
{
    assert(sizeof(target_t)==41 && sizeof(profile_t)==168);
    panel_receive(q,63);q[0]=2;panel_receive(q,64);q[0]=5;assert(!panel.pending);
    q[5]=INFO;panel_receive(q,64);stalled=1;panel_poll(now_ms);assert(panel.pending>1);
    panel_poll(now_ms);assert(!panel.pending && reply[0]==6);
    command(INFO,0,0);assert(reply[13]==4 && reply[14]==13 && !reply[12]);
    command(SLOT_INFO,0,0);memcpy(q+9,reply+9,41);
    q[12]^=1;command(REMOVE_SLOT,0,STALE_SELECTION);q[12]^=1;
    command(REMOVE_SLOT,0,0);assert(!targets[0].role && writes==1);
    command(START_SCAN,0,0);now_ms+=5000;poll_radio(now_ms);drain();assert(scanning);
    sle_seek_result_info_t r={.data=(uint8_t *)demo_frame,.data_length=sizeof(demo_frame),.rssi=-41,
        .addr={.type=0,.addr={2,0,0,0,0,17}}};
    result_cb(&r);result_cb(&r);assert(panel.count==1 && found<0);
    command(NEARBY,0,0);assert(reply[51]==2 && reply[52]==5 && !reply[53]);assert((int8_t)reply[50]==-41 && !strcmp((char *)reply+18,"VXE V3 NK3"));
    memcpy(q+8,reply+8,42);q[9]=0;command(ADMIT,0,INVALID_COMMAND);
    q[9]=ALL_INPUT;q[8]--;command(ADMIT,0,STALE_SELECTION);q[8]++;
    q[18]^=1;command(ADMIT,0,STALE_SELECTION);q[18]^=1;
    command(ADMIT,0,0);assert(panel.temporary==1 && writes==1);
    poll_radio(now_ms);command(START_SCAN,0,BUSY_LINK);
    for (unsigned j=0;j<20;j++) {drain();}
    assert(peers[0].phase==READY && writes==2 && !panel.temporary && targets[0].mask==0x3f);
    command(SLOT_INFO,0,0);assert(reply[50]==READY);memcpy(q+9,reply+9,41);
    command(REMOVE_SLOT,0,BUSY_LINK);command(PAUSE_LINK,0,0);drain();assert(peers[0].phase==FREE);
    command(START_SCAN,0,0);now_ms+=30001;panel_poll(now_ms);assert(!panel.discover && !panel.count);
    command(RESUME_LINK,0,0);assert(!panel.paused);command(END_SCAN,0,0);
    memset(&profiles,0,sizeof(profiles));load_profiles();assert(targets[0].role==ALL_INPUT && targets[0].mask==0x3f);
    write_error=1;save_profiles();assert(panel.nv==2);write_error=0;
    flash[0]^=1;load_profiles();save_profiles();assert(panel.nv==1 && writes==2);
    puts("test_panel: scan, stale identity, pair, pause, resume, timeout, NV restore and failure passed");
}
static void send_input(uint16_t h,uint8_t *d,uint16_t n)
{
    ssapc_handle_value_t v={.handle=h,.data=d,.data_len=n};ssap.notification_cb(0,0,&v,0);drain();
}
static void select_slot(void) {command(SLOT_INFO,0,OKAY);memcpy(q+8,reply+8,42);}
static void test_identification(void)
{
    /* Old single-role profiles migrate to automatic, explicit v13 choices persist. */
    panel.nv=0;profile_t legacy=profiles;legacy.tag=LEGACY_TAG;legacy.items[0].role=MOUSE;
    memcpy(flash,&legacy,sizeof(legacy));load_profiles();
    assert(profiles.tag==PROFILE_TAG && targets[0].role==ALL_INPUT && targets[1].role==ALL_INPUT && !panel.nv);
    demo_mode=1;unsigned before=sub_writes;
    join(0);assert(sub_writes==before+2 && peers[0].inputs==3);
    select_slot();assert(reply[50]==READY && reply[60]==3 && reply[62]==3 && reply[63]==3);
    command(DETAILS,0,0);assert(reply[18]==3 && reply[16]==155 && reply[58]==0);
    assert(reply[26]==0x12 && reply[28]==1 && reply[30]==MOUSE && reply[31]==40);
    assert(reply[34]==0x14 && reply[36]==2 && reply[38]==KEYBOARD && reply[39]==56 && !reply[46]);
    command(10,0,INVALID_COMMAND);
    uint8_t k[]={1,4,0,0,0,0,0},m[]={1,1,0,0,0}, media[]={3,4,0};
    send_input(0x14,k,sizeof(k));send_input(0x12,m,sizeof(m));
    assert(keyboard[1]==1 && keyboard[3]==4 && mouse[1]==1 && mouse[2]==1);
    k[1]=5;send_input(0x14,k,sizeof(k));assert(mouse[1]==1 && keyboard[3]==5);
    uint32_t prev=tx;send_input(0x16,media,sizeof(media));assert(prev==tx && peers[0].reports==3);
    command(DETAILS,0,OKAY);assert(reply[58]==2 && reply[62]==3);
    q[50]=0;command(SET_INPUTS,0,ROLE_MISMATCH);q[50]=4;command(SET_INPUTS,0,ROLE_MISMATCH);
    q[50]=MOUSE;q[8]++;command(SET_INPUTS,0,STALE_SELECTION);q[8]--;
    q[12]^=1;command(SET_INPUTS,0,STALE_SELECTION);q[12]^=1;
    command(SET_INPUTS,0,0);assert(!keyboard[1] && !keyboard[3] && mouse[1]==1);
    command(SET_INPUTS,0,STALE_SELECTION);
    send_input(0x14,k,sizeof(k));assert(!keyboard[1] && peers[0].reports==3);
    select_slot();assert(reply[62]==3 && reply[63]==MOUSE);
    unsigned n=writes;command(SET_INPUTS,0,0);assert(writes==n);
    disconnect(0);memset(&profiles,0,sizeof(profiles));load_profiles();
    assert(!panel.nv && targets[0].role==MOUSE && targets[0].mask==0x3f);join(0);
    send_input(0x14,k,sizeof(k));assert(!keyboard[1]);send_input(0x12,m,sizeof(m));assert(mouse[1]);
    select_slot();q[50]=KEYBOARD;command(SET_INPUTS,0,0);assert(!mouse[1] && !keyboard[1]);
    send_input(0x12,m,sizeof(m));assert(!mouse[1]);send_input(0x14,k,sizeof(k));assert(keyboard[1]);
    select_slot();q[50]=ALL_INPUT;command(SET_INPUTS,0,0);send_input(0x12,m,sizeof(m));assert(mouse[1] && keyboard[1]);
    for (unsigned i=0;i<=BURST;i++) {deliver(0,m,sizeof(m));}drain();assert(!mouse[1] && !keyboard[1]);
    send_input(0x12,m,sizeof(m));assert(mouse[1] && !keyboard[1]);disconnect(0);assert(!mouse[1]);
    fail_handle=0x14;join(0);select_slot();assert(reply[60]==3 && reply[62]==1 && reply[63]==1 && panel.err[0]==0xe104);
    q[50]=KEYBOARD;command(SET_INPUTS,0,ROLE_MISMATCH);disconnect(0);fail_handle=0;
    timeout_handle=0x14;join(0);select_slot();assert(reply[60]==3 && reply[62]==1 && panel.err[0]==0xe104);
    ssapc_write_result_t late={.handle=0x14};ssap.write_cfm_cb(0,0,&late,0);drain();
    assert(subscribed(&peers[0])==1);send_input(0x12,m,sizeof(m));assert(mouse[1]);
    disconnect(0);timeout_handle=0;
    /* Synthetic shared property carrying an explicit report ID. */
    peer_t *p=&peers[0];p->phase=REF;p->inputs=1;p->input[0]=6;active=0;
    memcpy(map_data,demo_monitor_map,sizeof(demo_monitor_map));map_len=sizeof(demo_monitor_map);
    before=sub_writes;read_next(0);drain();assert(sub_writes==before+1 && shared_input(p) && p->phase==READY);
    uint8_t sk[]={2,1,4,0,0,0,0,0},sm[]={1,1,1,0,0,0};
    send_input(6,sk,sizeof(sk));send_input(6,sm,sizeof(sm));assert(mouse[1] && keyboard[1] && keyboard[3]==4);
    send_input(6,k,sizeof(k));sk[0]=3;send_input(6,sk,sizeof(sk));assert(p->reports==2);
    disconnect(0);assert(!mouse[1] && !keyboard[1]);
    puts("test_auto: 155-byte Demo, dual inputs, independent releases, permissions, stale commands, persistence, dropped samples, partial subscription, timeout, split counters, shared IDs passed");
}
/* Pipe a Windows client through the same management code with fake RF and USB. */
static int simulate(void)
{
    char line[140];demo_mode=1;load_profiles();usb_index=0;
    while (fgets(line,sizeof(line),stdin)) {
        if (strlen(line)<128) {return 3;}
        for (int j=0;j<64;j++) {
            unsigned val;if (sscanf(line+j*2,"%2x",&val)!=1) {return 4;}q[j]=(uint8_t)val;
        }
        now_ms+=50;memset(reply,0,sizeof(reply));panel_receive(q,sizeof(q));panel_poll(now_ms);
        poll_radio(now_ms);for (int j=0;j<20;j++) {drain();}
        if (panel.discover && scanning) {
            sle_seek_result_info_t r={.data=(uint8_t *)demo_frame,.data_length=sizeof(demo_frame),.rssi=-39,
                .addr={.type=0,.addr={2,0,0,0,0,17}}};
            if (!targets[0].role) {result_cb(&r);}
            else if (peers[0].phase==READY) {
                /* Intentionally wrong mouse appearance, as in the SDK keyboard example. */
                uint8_t ad[]={3,16,9,6,7,3,2,5,0,6,7,'T','e','s','t','K','B','1'};
                r.data=ad;r.data_length=sizeof(ad);r.addr.addr[0]=12;r.rssi=-56;result_cb(&r);
                uint8_t m[]={0,1,0,0,0};send_input(0x12,m,sizeof(m));
            }
        }
        printf("WIRE ");for(int j=0;j<64;j++) {printf("%02x",reply[j]);}puts("");fflush(stdout);
    }
    return 0;
}
int main(int argc,char **argv)
{
    if (argc==2 && !strcmp(argv[1],"--panel-stdio")) {return simulate();}
    (void)dm;(void)scan_param;usb_index=0;
    load_profiles();
    for (unsigned j=0;j<SLOTS;j++) {assert(!targets[j].role);}
    const target_t demo_peers[SLOTS]={
        {ALL_INPUT,0x3f,0,{2,0,0,0,0,17},"VXE V3 NK3"},
        {KEYBOARD,0x3f,0,{1,2,3,4,5,6},"TestKB1"},
        {KEYBOARD,0x3f,0,{1,2,3,4,5,7},"TestKB2"},
        {MOUSE,0x3f,0,{1,2,3,4,5,8},"TestMouse"}
    };
    memcpy(targets,demo_peers,sizeof(demo_peers));test_ad_formats();
    join(0);join(1);join(2);join(3);assert(pair_count==3);
    uint8_t m1[]={1,1,0xfe,0xff,0x40,0x01,0xff},m2[]={2,0,0,0,0,0};
    uint8_t ka[]={2,2,0,4,5,0,0,0,0},kb[]={1,0,4,6,0,0,0,0};
    deliver(0,m1,sizeof(m1));deliver(1,ka,sizeof(ka));drain();
    assert(!memcmp(mouse,m1,7) && !memcmp(keyboard,ka,9));
    deliver(3,m2,sizeof(m2));deliver(2,kb,sizeof(kb));drain();
    assert(mouse[1]==3 && keyboard[1]==3 && keyboard[3]==4 && keyboard[4]==5 && keyboard[5]==6);
    uint32_t saved=tx;
    deliver(0,ka,sizeof(ka));drain();assert(bad==1 && tx==saved);
    disconnect(1);assert(mouse[1]==3 && keyboard[1]==1 && keyboard[3]==4 && keyboard[4]==6);
    disconnect(0);assert(mouse[1]==2 && keyboard[3]==4);
    deliver(0,m1,sizeof(m1));drain();assert(mouse[1]==2);
    stalled=1;disconnect(2);assert(busy==1 && !keyboard[1] && !keyboard[3]);
    disconnect(3);assert(mouse[1]==0);
    join(0);assert(pair_count==4);join(1);
    deliver(1,ka,sizeof(ka));drain();assert(keyboard[3]==4);
    stalled=1;deliver(0,m1,sizeof(m1));drain();assert(!memcmp(mouse,m1,7));
    stalled=2;deliver(0,m1,sizeof(m1));drain();assert(dx==-2);
    now_ms+=10;drain();assert(dx==0 && dy==0 && dw==0);
    for(unsigned i=0;i<BURST+1;i++) {deliver(0,m1,sizeof(m1));}
    drain();assert(overrun==1 && mouse[1]==0 && keyboard[3]==4);
    disconnect(1);assert(!keyboard[3]);
    assert(due(3,0xfffffff0u) && !due(0xfffffff0u,3));
    disconnect(0);test_panel();
    /* The malformed NV test leaves the public build empty. Seed only the
     * simulated legacy profile used by the migration test. */
    assert(panel.nv==1);
    for (unsigned j=0;j<SLOTS;j++) {assert(!targets[j].role);}
    memcpy(targets,demo_peers,sizeof(demo_peers));
    test_identification();
    puts("test_bridge: v13 auto dual HID + live permission masks, Demo 155-byte replay, shared IDs, state isolation, panel commands + NV, H10A Demo replay, 2 mice + 2 keyboards, reentrant SSAP, filtering, disconnect, retry and overflow passed");
    return 0;
}
