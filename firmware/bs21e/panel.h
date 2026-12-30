/* Management transport. One command outstanding. Only the HID worker may
 * mutate the slots or invoke SLE APIs. Host commands and replies are 64 B. */
#define CANDIDATES 8u
#define PROFILE_KEY 0x11u /* SDK game_mouse dongle's application address key */
#define LEGACY_TAG 0x31314853u
#define PROFILE_TAG 0x33314853u
#define REPORT_LEN 64u
#define OUT_ID 5
#define IN_ID 6
#define DISCOVERY_MS 30000u
enum { INFO=1, SLOT_INFO, NEARBY, START_SCAN, END_SCAN, ADMIT, PAUSE_LINK, RESUME_LINK, REMOVE_SLOT, DETAILS=11, SET_INPUTS=12 };
enum { OKAY, INVALID_COMMAND, BUSY_LINK, STALE_SELECTION, NO_SLOT, ROLE_MISMATCH, RADIO_ERROR };
typedef struct { target_t item; int8_t strength;uint8_t appearance[3]; } nearby_t;
static struct {
    nearby_t list[CANDIDATES];
    uint8_t request[REPORT_LEN],reply[REPORT_LEN];
    volatile uint8_t pending, count, discover;
    uint8_t generation,paused,temporary,nv,stopping;
    uint8_t caps[SLOTS],hint[SLOTS],ticket;
    uint16_t commands,map_size[SLOTS];
    uint32_t until,err[SLOTS];
} panel HID_STORAGE;
static bool valid_profile(const target_t *t)
{
    if (!t->role) {return !t->name[0];}
    return t->role<=ALL_INPUT && t->name[0] && !t->name[31] &&
        t->mask==0x3f;
}
static void load_profiles(void)
{
    profile_t stored;
    uint16_t n=0;
    uint32_t r=uapi_nv_read(PROFILE_KEY,sizeof(stored),&n,(uint8_t *)&stored);
    if (r!=ERRCODE_NV_KEY_NOT_FOUND) {
        if (r || n!=sizeof(stored) || (stored.tag!=PROFILE_TAG && stored.tag!=LEGACY_TAG)) {panel.nv=1;}
        else {
            for (unsigned j=0;j<SLOTS;j++) {
                target_t *t=&stored.items[j];
                if (!valid_profile(t) || (stored.tag==LEGACY_TAG && t->role>KEYBOARD)) {panel.nv=1;}
                /* v11/v12 could store only one role. Upgrade in RAM on load. */
                if (stored.tag==LEGACY_TAG && t->role) {t->role=ALL_INPUT;}
            }
            if (!panel.nv) {profiles=stored;profiles.tag=PROFILE_TAG;return;}
        }
    }
    profiles.tag=PROFILE_TAG;
    memset(targets,0,sizeof(profiles.items));
}
static void save_profiles(void)
{
    if (panel.nv==1) {return;} /* never overwrite an unrecognised application value */
    profile_t copy=profiles;
    for (unsigned j=0;j<SLOTS;j++) {
        if (panel.temporary&(1u<<j)) {memset(&copy.items[j],0,sizeof(target_t));}
    }
    panel.nv=uapi_nv_write(PROFILE_KEY,(uint8_t *)&copy,sizeof(copy))?2:0;
}
/* Copy only complete names. The result callback never calls a radio or USB API. */
static void note_device(const sle_seek_result_info_t *r,const char *name,const uint8_t *appearance)
{
    unsigned f=osal_irq_lock();
    if (panel.discover) {
        unsigned j=0;
        while (j<panel.count && (panel.list[j].item.type!=r->addr.type ||
               memcmp(panel.list[j].item.addr,r->addr.addr,6))) {j++;}
        if (j<CANDIDATES) {
            nearby_t *v=&panel.list[j];
            if (j==panel.count) {
                memcpy(v->item.name,name,32);memcpy(v->item.addr,r->addr.addr,6);
                v->item.mask=0x3f;v->item.type=r->addr.type;v->item.role=0;panel.count++;
            }
            v->strength=r->rssi;memcpy(v->appearance,appearance,3);
        }
    }
    osal_irq_restore(f);
}
static bool same_device(const target_t *t,const target_t *v)
{
    if (!t->role || strcmp(t->name,v->name) || t->type!=v->type) {return false;}
    for (unsigned j=0;j<6;j++) {if ((t->mask&(1u<<j)) && t->addr[j]!=v->addr[j]) {return false;}}
    return true;
}
static uint8_t subscribed(const peer_t *p)
{
    uint8_t roles=0;
    for (unsigned j=0;j<p->inputs;j++) {roles|=p->layout[j].role;}
    return roles;
}
static void copy32(uint8_t *d,uint32_t x) {memcpy(d,&x,4);}
static uint8_t appearance_hint(const uint8_t *ap)
{
    return ap[1]==5 && !ap[2]?(ap[0]==2?MOUSE:(ap[0]==1?KEYBOARD:0)):0;
}
static unsigned panel_command(const uint8_t *q,uint8_t *b,uint32_t now)
{
    unsigned op=q[5],i=q[6];
#ifndef H10_HOST_TEST
    if (op==14 || op==15) {return v14_command(q,b);}
    if (!v14_radio && op>NEARBY) {return RADIO_ERROR;}
#endif
    if (op==INFO) {
        b[8]=panel.generation;b[9]=panel.discover;b[10]=panel.count;b[11]=scanning;
        b[12]=panel.nv;b[13]=SLOTS;b[14]=13;
        if (panel.discover && !due(now,panel.until)) {b[15]=(uint8_t)((panel.until-now+999)/1000);}
        copy32(b+16,scanned);copy32(b+20,tx);copy32(b+24,now);copy32(b+28,overrun);
        copy32(b+32,busy);copy32(b+36,bad+invalid);copy32(b+40,notifications);copy32(b+44,lost);
        return OKAY;
    }
    if (op==SLOT_INFO && i<SLOTS) {
        memcpy(b+9,&targets[i],sizeof(target_t));b[50]=peers[i].phase;
        b[51]=(panel.paused>>i&1u)|((panel.temporary>>i&1u)<<1);
        copy32(b+52,peers[i].reports);copy32(b+56,panel.err[i]);
        b[8]=panel.ticket;b[60]=panel.caps[i];b[61]=panel.hint[i];
        if (peers[i].phase==READY) {
            b[62]=subscribed(&peers[i]);b[63]=b[62]&targets[i].role;
        }
        return OKAY;
    }
    if (op==NEARBY && i<panel.count) {
        b[8]=panel.generation;memcpy(b+9,&panel.list[i].item,sizeof(target_t));
        b[50]=(uint8_t)panel.list[i].strength;memcpy(b+51,panel.list[i].appearance,3);return OKAY;
    }
    if (op==DETAILS) {
        if (i>=SLOTS || !targets[i].role || memcmp(q+9,&targets[i],sizeof(target_t))) {return STALE_SELECTION;}
        peer_t *p=&peers[i];
        if (p->phase!=READY) {return STALE_SELECTION;}
        uint16_t info[]={p->conn,p->lo,p->hi,p->map,panel.map_size[i]};
        /* Input counters only. No raw keys or coordinates on this interface. */
        copy32(b+58,p->keyboard_reports);memcpy(b+62,&p->reports,2);
        memcpy(b+8,info,sizeof(info));b[18]=p->inputs;b[19]=(uint8_t)p->phase;memcpy(b+20,p->addr.addr,6);
        for (unsigned j=0;j<p->inputs;j++) {
            uint8_t *o=b+26+8*j;layout_t *l=&p->layout[j];
            memcpy(o,&p->input[j],2);o[2]=input_id(p,j);o[3]=p->notify[j];
            if (l->role) {o[4]=l->role;memcpy(o+5,&l->bits,2);o[2]=l->id;}
        }
        return OKAY;
    }
    if (op==END_SCAN) {panel.discover=0;panel.count=0;return OKAY;}
    if (op==10) {return INVALID_COMMAND;}
    if (active>=0 || panel.stopping) {return BUSY_LINK;}
    if (op==START_SCAN) {
        unsigned f=osal_irq_lock();panel.count=0;panel.generation++;panel.discover=1;
        found=-1;wanted=0;osal_irq_restore(f);
        panel.until=now+DISCOVERY_MS;scan_at=now;return OKAY;
    }
    uint8_t role=q[9];
    if (op==ADMIT) {
        if (!panel.discover || due(now,panel.until) || q[8]!=panel.generation || i>=panel.count ||
            memcmp(q+11,&panel.list[i].item.type,39)) {return STALE_SELECTION;}
        if (role!=ALL_INPUT) {return INVALID_COMMAND;}
        target_t *v=&panel.list[i].item;
        unsigned slot=SLOTS;
        for (unsigned k=0;k<SLOTS;k++) {
            if (!targets[k].role && slot==SLOTS) {slot=k;}
            if (!same_device(&targets[k],v)) {continue;}
            if (peers[k].phase==READY) {return BUSY_LINK;}
            slot=k;break;
        }
        if (slot==SLOTS) {return NO_SLOT;}
        unsigned f=osal_irq_lock();
        if (!targets[slot].role) {
            targets[slot]=*v;targets[slot].role=role;

            panel.temporary|=1u<<slot;
        }
        panel.hint[slot]=appearance_hint(panel.list[i].appearance);
        panel.caps[slot]=0;
        panel.discover=0;panel.count=0;panel.paused&=~(1u<<slot);panel.err[slot]=0;
        peers[slot].phase=FREE;peers[slot].attempts=0;peers[slot].retry=now;
        found_addr.type=v->type;memcpy(found_addr.addr,v->addr,6);found=(int)slot;
        osal_irq_restore(f);b[6]=(uint8_t)slot;return OKAY;
    }
    if (i>=SLOTS || !targets[i].role || memcmp(q+9,&targets[i],sizeof(target_t))) {return STALE_SELECTION;}
    uint8_t bit=(uint8_t)(1u<<i);peer_t *p=&peers[i];
    if (op==SET_INPUTS) {
        if (p->phase!=READY || q[8]!=panel.ticket) {return STALE_SELECTION;}
        uint8_t grant=q[50];
        if (!grant || grant>ALL_INPUT || !(grant&subscribed(p))) {return ROLE_MISMATCH;}
        if (targets[i].role!=grant || panel.nv==2) {
            targets[i].role=grant;panel.ticket++;
            /* Keep subscriptions live. Drop disabled reports before decoding and
             * release held input immediately, without affecting other profiles. */
            for (unsigned j=0;j<p->inputs;j++) {
                if (!(p->layout[j].role&grant)) {memset(&p->state[j],0,sizeof(held_t));}
            }
            held[i]=merge_held(p->state);flush_usb();save_profiles();
        }
        return OKAY;
    } else if (op==PAUSE_LINK) {
        if (p->phase==READY) {
            active=(int)i;phase(p,CLOSE,4000);
            if (sle_disconnect_remote_device(&p->addr)) {active=-1;p->phase=READY;return RADIO_ERROR;}
        }
        panel.paused|=bit;
    } else if (op==RESUME_LINK) {
        if (p->phase==READY) {return BUSY_LINK;}
        panel.paused&=~bit;panel.err[i]=0;p->phase=FREE;p->attempts=0;p->retry=now;
        panel.discover=0;panel.count=0;scan_at=now;
    } else if (op==REMOVE_SLOT) {
        if (p->phase!=FREE && p->phase!=FAILED) {return BUSY_LINK;}
        panel.paused&=~bit;panel.err[i]=0;
        unsigned f=osal_irq_lock();wanted&=~bit;if (found==(int)i) {found=-1;}
        memset(&targets[i],0,sizeof(target_t));osal_irq_restore(f);
        memset(p,0,sizeof(*p));panel.caps[i]=panel.hint[i]=0;
        if (!(panel.temporary&bit)) {save_profiles();}
        panel.temporary&=~bit;
    } else {return INVALID_COMMAND;}
    return OKAY;
}
static void panel_poll(uint32_t now)
{
    if (panel.discover && due(now,panel.until)) {panel.discover=0;panel.count=0;}
    if (panel.pending==1) {
        uint8_t *b=panel.reply;memset(b,0,REPORT_LEN);memcpy(b,panel.request,7);b[0]=IN_ID;
        b[7]=(uint8_t)panel_command(panel.request,b,now);panel.commands++;
        if ((b[5]>=START_SCAN && b[5]!=DETAILS) || panel.commands==1) {
            osal_printk(LOG "ctl op=%u slot=%u rc=%u nv=%u\r\n",b[5],b[6],b[7],panel.nv);
        }
        panel.pending=2;
    }
    if (panel.pending>=2) {
        bool sent_ok=usb_index>=0 && fhid_send_data((uint8_t)usb_index,(const char *)panel.reply,REPORT_LEN)==REPORT_LEN;
#ifndef H10_HOST_TEST
        if (sent_ok && panel.reply[5]==15 && !panel.reply[7]) {v14_switch=true;}
#endif
        if (sent_ok || ++panel.pending>=125) {panel.pending=0;}
    }
}
static void panel_receive(const uint8_t *q,unsigned len)
{
    if (len!=REPORT_LEN || q[0]!=OUT_ID || q[1]!='B' || q[2]!='S' || q[3]!=1 || panel.pending) {return;}
    unsigned f=osal_irq_lock();memcpy(panel.request,q,REPORT_LEN);panel.pending=1;osal_irq_restore(f);
}
#ifndef H10_HOST_TEST
static int panel_reader(void *arg)
{
    unused(arg);uint8_t q[REPORT_LEN];
    for (;;) {
        size_t got=fhid_recv_data((uint8_t)usb_index,(char *)q,sizeof(q));
        if (got==sizeof(q)) {
            panel_receive(q,got);
            if (q[5]==15) {
                while (panel.pending) {osal_msleep(1);}
                if (v14_switch) {return 0;}
            }
        }
        else {osal_msleep(50);}
    }
    return 0;
}
#endif
