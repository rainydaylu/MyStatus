#include "StatusDeckAudioBridge.h"
#include <stdatomic.h>
#include <stdlib.h>
#include <stdio.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <fcntl.h>
#include <unistd.h>
#include <math.h>
#include <string.h>
#include <errno.h>
#include <grp.h>

#define SD_AUDIO_FRAMES 32768u
#define SD_AUDIO_MAGIC 0x5344415544494F31ull
typedef struct {
    _Atomic uint64_t magic;
    _Atomic uint64_t write;
    _Atomic uint64_t read;
    _Atomic uint64_t dropped;
    _Atomic uint32_t peak;
    float samples[SD_AUDIO_FRAMES * 2];
} SDSharedAudio;
struct SDAudioBridge { SDSharedAudio *shared; float lastGain; };

static void sd_audio_name(char *name, size_t size, uint32_t uid) {
    snprintf(name, size, "/mystatus.audio.v1.%u", uid);
}

int sd_audio_prepare(uint32_t uid) {
    if (geteuid() != 0 || uid == 0) return EPERM;
    char name[64]; sd_audio_name(name, sizeof(name), uid);
    struct group *audioGroup=getgrnam("_coreaudiod");
    if (!audioGroup) return ENOENT;
    // Darwin POSIX shared-memory descriptors do not support fchown/fchmod
    // (EINVAL). Create the object with the correct effective credentials and
    // mode, then immediately restore the installer's root credentials.
    if (shm_unlink(name) && errno != ENOENT) return errno;
    gid_t originalGroup=getegid(), audioGid=audioGroup->gr_gid;
    if (setegid(audioGid)) return errno;
    if (seteuid(uid)) {int e=errno;setegid(originalGroup);return e;}
    mode_t mask=umask(0);
    int fd=shm_open(name,O_RDWR|O_CREAT|O_EXCL,0660);
    int creationError=errno;
    umask(mask);
    if (seteuid(0)) {int e=errno;if(fd>=0)close(fd);return e;}
    if (setegid(originalGroup)) {int e=errno;if(fd>=0)close(fd);return e;}
    if (fd < 0) return creationError;
    struct stat info;
    int result=0;
    if (fstat(fd,&info) || ftruncate(fd,sizeof(SDSharedAudio))) result=errno;
    if (!result && (info.st_uid!=uid || info.st_gid!=audioGid || (info.st_mode&0777)!=0660)) result=EACCES;
    if (!result) {
        SDSharedAudio *s = mmap(NULL, sizeof(*s), PROT_READ|PROT_WRITE, MAP_SHARED, fd, 0);
        if (s == MAP_FAILED) result = errno;
        else { memset(s, 0, sizeof(*s)); atomic_store_explicit(&s->magic, SD_AUDIO_MAGIC, memory_order_release); munmap(s,sizeof(*s)); }
    }
    close(fd); return result;
}

SDAudioBridge *sd_audio_open(uint32_t uid, int reset) {
    char name[64]; sd_audio_name(name, sizeof(name), uid);
    int fd = shm_open(name, O_RDWR, 0);
    if (fd < 0) return NULL;
    struct stat info;
    // Darwin reports the backing allocation rounded up to a VM page, rather
    // than the byte count supplied to ftruncate. Map only our fixed payload.
    long pageSize = sysconf(_SC_PAGESIZE);
    size_t allocation = pageSize > 0
        ? ((sizeof(SDSharedAudio) + (size_t)pageSize - 1) / (size_t)pageSize) * (size_t)pageSize
        : sizeof(SDSharedAudio);
    if (fstat(fd,&info) || info.st_uid != uid || (info.st_mode & 0007)
        || info.st_size < (off_t)sizeof(SDSharedAudio) || info.st_size > (off_t)allocation) { close(fd); return NULL; }
    SDSharedAudio *s = mmap(NULL,sizeof(*s),PROT_READ|PROT_WRITE,MAP_SHARED,fd,0); close(fd);
    if (s == MAP_FAILED) return NULL;
    if (atomic_load_explicit(&s->magic,memory_order_acquire) != SD_AUDIO_MAGIC) {munmap(s,sizeof(*s));return NULL;}
    SDAudioBridge *b = calloc(1,sizeof(*b));
    if (!b) {munmap(s,sizeof(*s));return NULL;}
    b->shared=s;
    if(reset)sd_audio_reset(b);
    return b;
}
void sd_audio_close(SDAudioBridge *b) {if(b){munmap(b->shared,sizeof(*b->shared));free(b);}}
SDAudioBridge *sd_audio_make_local(void) {
    SDSharedAudio *s=mmap(NULL,sizeof(*s),PROT_READ|PROT_WRITE,MAP_ANON|MAP_PRIVATE,-1,0);
    if(s==MAP_FAILED)return NULL;
    SDAudioBridge *b=calloc(1,sizeof(*b));
    if(!b){munmap(s,sizeof(*s));return NULL;}
    b->shared=s;atomic_store(&s->magic,SD_AUDIO_MAGIC);return b;
}
void sd_audio_reset(SDAudioBridge *b) {
    if(!b)return;
    uint64_t w=atomic_load_explicit(&b->shared->write,memory_order_acquire);
    atomic_store_explicit(&b->shared->read,w,memory_order_release);
    atomic_store(&b->shared->peak,0);
}
void sd_audio_write(SDAudioBridge *b,const float *stereo,uint32_t frames) {
    if(!b || !stereo)return;
    SDSharedAudio *s=b->shared;
    uint64_t w=atomic_load_explicit(&s->write,memory_order_relaxed);
    uint64_t r=atomic_load_explicit(&s->read,memory_order_acquire);
    // Never overwrite data being read. Drop a new block instead of taking a lock.
    if(w<r || w-r+frames>SD_AUDIO_FRAMES){atomic_fetch_add(&s->dropped,frames);return;}
    float peak=0;
    for(uint32_t i=0;i<frames;i++)for(uint32_t c=0;c<2;c++){
        float x=stereo[i*2+c];if(!isfinite(x))x=0;
        s->samples[((w+i)&(SD_AUDIO_FRAMES-1))*2+c]=x;
        if(fabsf(x)>peak)peak=fabsf(x);
    }
    uint32_t bits;memcpy(&bits,&peak,sizeof(bits));
    atomic_store_explicit(&s->peak,bits,memory_order_relaxed);
    atomic_store_explicit(&s->write,w+frames,memory_order_release);
}
uint32_t sd_audio_read(SDAudioBridge *b,float *stereo,uint32_t frames,float gain) {
    if(!stereo)return 0;
    memset(stereo,0,frames*2*sizeof(float));
    if(!b)return 0;
    if(!isfinite(gain))gain=0;gain=fminf(1,fmaxf(0,gain));
    SDSharedAudio *s=b->shared;
    uint64_t w=atomic_load_explicit(&s->write,memory_order_acquire);
    uint64_t r=atomic_load_explicit(&s->read,memory_order_relaxed);
    if(w<r || w-r>SD_AUDIO_FRAMES){atomic_store(&s->read,w);return 0;}
    // Bound latency after a scheduling stall. Both indices stay owned by their
    // respective producer/consumer; only the consumer skips old samples.
    if(w-r>4800){uint64_t skipped=w-r-2400;r+=skipped;atomic_fetch_add(&s->dropped,skipped);}
    uint32_t available=(uint32_t)(w-r);
    uint32_t count=available<frames?available:frames;
    float previous=b->lastGain;
    for(uint32_t i=0;i<count;i++){
        float scale=previous+(gain-previous)*(float)(i+1)/(float)frames;
        for(uint32_t c=0;c<2;c++)stereo[i*2+c]=s->samples[((r+i)&(SD_AUDIO_FRAMES-1))*2+c]*scale;
    }
    b->lastGain=gain;
    atomic_store_explicit(&s->read,r+count,memory_order_release);
    return count;
}
uint64_t sd_audio_written(SDAudioBridge *b){return b?atomic_load(&b->shared->write):0;}
uint64_t sd_audio_read_count(SDAudioBridge *b){return b?atomic_load(&b->shared->read):0;}
uint64_t sd_audio_dropped(SDAudioBridge *b){return b?atomic_load(&b->shared->dropped):0;}
float sd_audio_peak(SDAudioBridge *b){uint32_t x=b?atomic_exchange(&b->shared->peak,0):0;float p;memcpy(&p,&x,4);return p;}
