#include "StatusDeckAudioBridge.h"
#include <stdlib.h>
#include <stdio.h>
int main(int argc,char **argv){
    if(argc!=2)return 64;
    char *end=NULL;unsigned long uid=strtoul(argv[1],&end,10);
    if(!end || *end || uid==0 || uid>UINT32_MAX)return 64;
    int result=sd_audio_prepare((uint32_t)uid);
    if(result)fprintf(stderr,"Shared audio memory setup failed: %d\n",result);
    return result?1:0;
}
