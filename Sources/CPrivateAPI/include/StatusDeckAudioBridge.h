#pragma once
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif
typedef struct SDAudioBridge SDAudioBridge;
// Shared kernel memory, accessible only to this user and the audio service.
int sd_audio_prepare(uint32_t uid);
SDAudioBridge *sd_audio_open(uint32_t uid, int reset);
SDAudioBridge *sd_audio_make_local(void);
void sd_audio_close(SDAudioBridge *bridge);
void sd_audio_write(SDAudioBridge *bridge, const float *stereo, uint32_t frames);
uint32_t sd_audio_read(SDAudioBridge *bridge, float *stereo, uint32_t frames, float gain);
uint64_t sd_audio_written(SDAudioBridge *bridge);
uint64_t sd_audio_read_count(SDAudioBridge *bridge);
uint64_t sd_audio_dropped(SDAudioBridge *bridge);
float sd_audio_peak(SDAudioBridge *bridge);
void sd_audio_reset(SDAudioBridge *bridge);
#ifdef __cplusplus
}
#endif
