/* Host shim for the two bounded SDK SHA operations. */
#include <string.h>
#define EOK 0
#define memcpy_s host_memcpy_s
#define memset_s host_memset_s
static inline int memcpy_s(void *dst,size_t cap,const void *src,size_t n)
{if(n>cap) return -1;memcpy(dst,src,n);return 0;}
static inline int memset_s(void *dst,size_t cap,int val,size_t n)
{if(n>cap) return -1;memset(dst,val,n);return 0;}
