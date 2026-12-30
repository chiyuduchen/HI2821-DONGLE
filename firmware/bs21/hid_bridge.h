/* Normalise a bounded subset of HID report maps. Only explicitly provisioned
 * roles are allowed. Never treat a vendor report as a keyboard or mouse. */
#ifndef HID_BRIDGE_H
#define HID_BRIDGE_H
#include <stdint.h>
#include <stdbool.h>
#include <string.h>
#define MOUSE 1
#define KEYBOARD 2
#define SLOTS 4
#define MAX_BITS 256
#define MAX_IDS 12
#define MAX_INPUT 4
#define MAX_FIELDS 16
typedef struct { uint8_t offset, width, count, usage, page; } field_t;
typedef struct {
    uint8_t id, role, count;
    uint16_t bits;
    field_t f[MAX_FIELDS];
} layout_t;
typedef struct { uint8_t buttons, mods, keys[6]; } held_t;
typedef struct { int16_t x, y; int8_t wheel; } motion_t;
typedef struct { uint8_t page, width, count, id; } globals_t;
/* Each ID has an independent bit cursor, including otherwise ignored fields.
 * SSAP report maps can start with one zero type byte. */
static bool parse_map(layout_t *out, uint8_t role, uint8_t want, const uint8_t *d, uint16_t len)
{
    globals_t g={0}, stack[3];
    uint8_t depth=0, collection=0, app=0, ids[MAX_IDS]={0}, used=1;
    uint16_t bits[MAX_IDS]={0};
    uint8_t usages[16], nu=0, lo=0, hi=0;
    bool range=false, x=false, y=false, keys=false;
    memset(out,0,sizeof(*out));
    if (!d || !len || (role!=MOUSE && role!=KEYBOARD)) { return false; }
    for (unsigned pos=(d[0]==0); pos<len;) {
        uint8_t tag=d[pos++];
        unsigned n=tag&3u;
        if (n==3) { n=4; }
        if (tag==0xfe || pos+n>len) { return false; }
        uint32_t v=0;
        for (unsigned j=0;j<n;j++) { v|=(uint32_t)d[pos++]<<(8*j); }
        tag&=0xfcu;
        switch (tag) {
        case 0x04: g.page=v>255?255:(uint8_t)v; break;
        case 0x74: if (v>32) { return false; } g.width=(uint8_t)v; break;
        case 0x94: if (v>255) { return false; } g.count=(uint8_t)v; break;
        case 0x84: if (!v || v>255) { return false; } g.id=(uint8_t)v; break;
        case 0xa4: if (depth>=3) { return false; } stack[depth++]=g; break;
        case 0xb4: if (!depth) { return false; } g=stack[--depth]; break;
        case 0x08: if (nu<16) { usages[nu++]=v>255?255:(uint8_t)v; } break;
        case 0x18: lo=(uint8_t)v; range=true; break;
        case 0x28: hi=(uint8_t)v; break;
        case 0xa0:
            if (collection==0) {
                app=0;
                if (v==1 && g.page==1 && nu>0) {
                    if (usages[0]==2) { app=MOUSE; }
                    if (usages[0]==6) { app=KEYBOARD; }
                }
            }
            if (++collection>12) { return false; }
            break;
        case 0xc0: if (!collection) { return false; } if (!--collection) { app=0; } break;
        case 0x80: {
            unsigned k=0;
            while (k<used && ids[k]!=g.id) { k++; }
            if (k==MAX_IDS) { return false; }
            if (k==used) { ids[used++]=g.id; }
            unsigned off=bits[k];
            if (!g.width || !g.count || off+g.width*g.count>65535u) { return false; }
            bits[k]=(uint16_t)(off+g.width*g.count);
            if (app!=role || (v&1) || (want && want!=g.id) || (out->count && out->id!=g.id)) { break; }
            if (bits[k]>MAX_BITS) { return false; }
            for (unsigned j=0;j<g.count;j++) {
                unsigned u=j<nu?usages[j]:(range && lo+j<=hi ? lo+j:255);
                unsigned cnt=1;
                if (role==MOUSE && g.page==1 && (v&6)==6 && (u==48 || u==49 || u==56) && g.width<=16) {
                    x|=(u==48); y|=(u==49);
                } else if (role==MOUSE && g.page==9 && (v&2) && g.width==1 && u>=1 && u<=8) {
                    /* button */
                } else if (role==KEYBOARD && g.page==7 && !(v&2) && g.width==8) {
                    u=0; cnt=g.count; keys=true;
                } else if (role==KEYBOARD && g.page==7 && (v&2) && g.width==1 && range && !j && hi>=lo && g.count<=hi-lo+1) {
                    cnt=g.count; keys|=(lo<224);
                } else { continue; }
                if (out->count>=MAX_FIELDS) { return false; }
                out->id=g.id;
                out->f[out->count++]=(field_t){(uint8_t)(off+j*g.width),g.width,(uint8_t)cnt,(uint8_t)u,g.page};
                if (cnt>1) { break; }
            }
            break;
        }
        default: break;
        }
        if ((tag&12)==0) { nu=0; range=false; lo=hi=0; }
    }
    if (depth || collection || !(role==MOUSE ? x&&y : keys)) { return false; }
    for (unsigned k=0;k<used;k++) { if (ids[k]==out->id) { out->bits=bits[k]; } }
    if (!out->bits || out->bits>MAX_BITS) { return false; }
    out->role=role;
    return true;
}
static void key_add(held_t *h,unsigned key)
{
    if (key>=224 && key<=231) { h->mods|=(uint8_t)(1u<<(key-224)); return; }
    if (key<4 || key>0xdf) { return; }
    for (unsigned i=0;i<6;i++) {
        if (h->keys[i]==key) { return; }
        if (!h->keys[i]) { h->keys[i]=(uint8_t)key; return; }
    }
}
/* An SSAP input value may carry its ID in the reference instead of the payload. */
static bool decode_report(const layout_t *l,const uint8_t *d,unsigned len,held_t *state,motion_t *motion)
{
    if (!l->role || !d) { return false; }
    unsigned bytes=(l->bits+7u)/8u;
    if (l->id && len==bytes+1 && *d==l->id) { d++;len--; }
    if (len!=bytes) { return false; }
    held_t h={0}; motion_t m={0};
    for (unsigned i=0;i<l->count;i++) {
        const field_t *f=&l->f[i];
        for (unsigned j=0;j<f->count;j++) {
            unsigned val=0, start=f->offset+j*f->width;
            if (start+f->width>len*8u) { return false; }
            for (unsigned b=0;b<f->width;b++) { val|=((d[(start+b)/8]>>((start+b)%8))&1u)<<b; }
            if (f->page==7) { if (val) { key_add(&h,f->width==8?val:f->usage+j); } }
            else if (f->page==9) { h.buttons|=(uint8_t)(val<<(f->usage-1)); }
            else {
                int32_t z=(int32_t)val;
                if (val&(1u<<(f->width-1))) { z-=(1<<f->width); }
                if (f->usage==48) { m.x=(int16_t)z; }
                if (f->usage==49) { m.y=(int16_t)z; }
                if (f->usage==56) { m.wheel=(int8_t)(z>127?127:(z < -127?-127:z)); }
            }
        }
    }
    *state=h; *motion=m;
    return true;
}
static held_t merge_held(const held_t states[SLOTS])
{
    held_t out={0};
    for (unsigned i=0;i<SLOTS;i++) {
        out.buttons|=states[i].buttons; out.mods|=states[i].mods;
        for (unsigned j=0;j<6;j++) { key_add(&out,states[i].keys[j]); }
    }
    return out;
}
#endif
