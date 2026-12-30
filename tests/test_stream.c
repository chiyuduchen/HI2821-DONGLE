/* Offline tests using the device parser, SDK SHA256 and mock storage. */
#include <stdint.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "sha256/sha256.h"
#define CHECK(x) do { if (!(x)) {fprintf(stderr,"line %d: %s\n",__LINE__,#x);exit(1);} } while(0)
static uint8_t pkg[0x5e000],storage[0x5e000],start[4096];
static unsigned prepares,writes;
static bool fail_prepare,fail_write;
static bool v14_prepare(uint32_t n) {CHECK(n<=sizeof(storage));prepares++;return !fail_prepare;}
static bool v14_store(uint32_t off,const uint8_t *p,uint16_t n)
{
    CHECK(off+n<=sizeof(storage));writes++;if (fail_write) return false;
    memcpy(storage+off,p,n);return true;
}
#include "v14_stream.h"
static void put32(uint8_t *p,uint32_t v) {memcpy(p,&v,4);}
static v14_stream_t begin(uint32_t size)
{
    v14_stream_t s={0};writes=prepares=0;put32(start+12,size);
    CHECK(v14_block(&s,start,sizeof(start)));CHECK(!writes && !prepares);
    CHECK(!v14_complete(&s,storage));return s;
}
int main(int argc,char **argv)
{
    CHECK(argc==2);FILE *f=fopen(argv[1],"rb");CHECK(f);
    uint32_t size=(uint32_t)fread(pkg,1,sizeof(pkg),f);CHECK(size>8192 && fgetc(f)==EOF);fclose(f);
    uint32_t parts[]={0x15000,0x88000,0x9d000,0x61000,0xfe000,0x2000};
    CHECK(v14_layout(parts));for (unsigned j=0;j<6;j++){parts[j]++;CHECK(!v14_layout(parts));parts[j]--;}
    CHECK(!v14_expired(79999,0) && v14_expired(80000,0));
    CHECK(!v14_expired(20,UINT32_MAX-20) && v14_expired(79980,UINT32_MAX-20));
    put32(start,0xf5e6d7c8u);put32(start+4,0x2dd20018u);start[21]=255;
    v14_stream_t s={0};uint32_t invalid[]={0,16,4095,size+1,V14_LIMIT+16,UINT32_MAX};
    for (unsigned j=0;j<sizeof(invalid)/sizeof(*invalid);j++) {
        put32(start+12,invalid[j]);CHECK(!v14_block(&s,start,24));CHECK(!prepares && !writes);
    }
    put32(start+12,size);CHECK(!v14_block(&s,start,23));CHECK(!v14_block(&s,pkg,4096));
    CHECK(v14_block(&s,start,24));CHECK(!v14_block(&s,pkg,4095));CHECK(!v14_block(&s,pkg,4097));
    CHECK(!writes && !prepares);
    uint32_t bad[]={0,0x40,0x48,0x500,0x548,0x550,0x600,0x800,0x830,0x834,0x838,0x884,0x890,0x8d5};
    for (unsigned j=0;j<sizeof(bad)/sizeof(*bad);j++) {
        s=begin(size);pkg[bad[j]]^=1;CHECK(!v14_block(&s,pkg,4096));pkg[bad[j]]^=1;CHECK(!writes && !prepares);
    }
    s=begin(size+16);CHECK(!v14_block(&s,pkg,4096));CHECK(!writes && !prepares);
    s=begin(size);fail_prepare=true;CHECK(!v14_block(&s,pkg,4096));CHECK(prepares==1 && !writes);fail_prepare=false;
    s=begin(size);fail_write=true;CHECK(!v14_block(&s,pkg,4096));CHECK(!s.used && !v14_complete(&s,storage));fail_write=false;
    s=begin(size);
    while (s.used<size) {
        CHECK(!v14_complete(&s,storage));uint32_t n=size-s.used;
        if (n>4096) n=4096;
        CHECK(v14_block(&s,pkg+s.used,n));
    }
    CHECK(prepares==1 && writes==(size+4095)/4096 && !memcmp(pkg,storage,size));
    CHECK(v14_complete(&s,storage));CHECK(!v14_block(&s,pkg,16));
    storage[size-1]^=1;CHECK(!v14_complete(&s,storage));storage[size-1]^=1;
    storage[0x550]^=1;CHECK(!v14_complete(&s,storage));storage[0x550]^=1;
    s.failed=true;CHECK(!v14_complete(&s,storage));
    printf("v14E stream %u bytes, %u blocks, layout, timeout, malformed, corruption, truncation and storage tests passed\n",size,writes);
    return 0;
}
