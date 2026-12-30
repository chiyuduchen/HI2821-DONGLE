/* v14E standard 1 MiB. Only an application FOTA fits this receive path.
 * Reject raw UART containers and multi-image bundles. Verify the ELF entry offline.
 * The SDK bootloader remains responsible for target policy and installation. */
#ifndef V14_STREAM_H
#define V14_STREAM_H
#define V14_BLOCK 4096u
#define V14_LIMIT 0x5e000u /* 0x61000 minus flag, scratch, progress */
#define V14_HEADER 0x8d0u
#define V14_TAG 0xd0000000u
#define V14_ENTRY 0x90115300u
#define V14_APP 0x4b0f2d2du

typedef struct {
    uint32_t length, used;
    bool prepared, failed;
} v14_stream_t;

static uint32_t get_le32(const uint8_t *p)
{
    uint32_t v;
    memcpy(&v,p,sizeof(v));
    return v;
}

static bool v14_layout(const uint32_t *p)
{
    return p[0]==0x15000 && p[1]==0x88000 && p[2]==0x9d000 && p[3]==0x61000 &&
           p[4]==0xfe000 && p[5]==0x2000;
}

static bool v14_hash(const uint8_t *p,uint32_t len,const uint8_t *expected)
{
    uint8_t result[32];
    sha256_hash(p,len,result,sizeof(result));
    return memcmp(result,expected,sizeof(result))==0;
}

static bool v14_header(const uint8_t *p,uint32_t total)
{
    const uint8_t *info=p+0x500, *table=p+0x800, *img=p+0x830, *lz=p+V14_HEADER;
    uint32_t raw=get_le32(img+84);
    if (get_le32(p)!=0xcb8d154eu || get_le32(p+4)!=0x10000 || get_le32(p+8)!=0x500 ||
        get_le32(p+12)!=32 || get_le32(p+24)!=0x2a13c867u || get_le32(p+0x40)!=V14_TAG ||
        get_le32(p+0x48)!=0 || get_le32(info)!=0xcb8d154eu || get_le32(info+4)!=0x10000 ||
        get_le32(info+8)!=0x300 || get_le32(info+12)!=32 || get_le32(info+32)!=0x800 ||
        get_le32(info+36)!=48 || get_le32(info+72)!=1 || memcmp(info+80,"14.0.0.",7)!=0 ||
        get_le32(table)!=V14_APP || get_le32(table+4)!=0x830 || get_le32(table+8)!=total-0x830 ||
        get_le32(img)!=0x464f5451 || get_le32(img+4)!=V14_APP || get_le32(img+8)!=V14_HEADER ||
        get_le32(img+12)!=total-V14_HEADER || get_le32(img+48)!=0 || get_le32(img+96)!=0x3c7896e1 ||
        get_le32(img+100)!=0 || raw<0x340 || raw>0x88000 || (raw&15) ||
        get_le32(lz+5)!=raw || get_le32(lz+9)!=0) {return false;}
    return v14_hash(info,256,info+256) && v14_hash(table,48,info+40) && v14_hash(img,160,table+12);
}

/* The transport header is not a request to erase. Only the length is used.
 * Ignore host-supplied erase ranges and addresses. Storage uses the SDK partition API. */
static bool v14_block(v14_stream_t *s,const uint8_t *p,uint32_t n)
{
    if (s->failed || !p || !n || n>V14_BLOCK) {return false;}
    if (!s->length) {
        if ((n!=24 && n!=V14_BLOCK) || get_le32(p)!=0xf5e6d7c8u || get_le32(p+4)!=0x2dd20018u) {return false;}
        uint32_t len=get_le32(p+12);
        if (len<V14_BLOCK || len>V14_LIMIT || (len&15)) {return false;}
        s->length=len;
        return true;
    }
    uint32_t left=s->length-s->used;
    if (n!=(left>V14_BLOCK?V14_BLOCK:left)) {return false;}
    if (!s->used) {
        if (!v14_header(p,s->length) || !v14_prepare(s->length)) {return false;}
        s->prepared=true;
    }
    if (!v14_store(s->used,p,(uint16_t)n)) {return false;}
    s->used+=n;
    return true;
}

static bool v14_expired(uint32_t now,uint32_t last)
{
    return (uint32_t)(now-last)>=80000u;
}

static bool v14_complete(const v14_stream_t *s,const uint8_t *flash)
{
    return !s->failed && s->prepared && s->used==s->length && s->length>=V14_BLOCK &&
           s->length<=V14_LIMIT && v14_header(flash,s->length) &&
           v14_hash(flash+V14_HEADER,s->length-V14_HEADER,flash+0x840);
}
#endif
