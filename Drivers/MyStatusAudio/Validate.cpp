#include <CoreAudio/AudioServerPlugIn.h>
#include <dlfcn.h>
#include <cassert>
#include <cstdio>
#include <vector>

// Exercise the real loadable HAL ABI without installing or opening audio IO.
static OSStatus changed(AudioServerPlugInHostRef,AudioObjectID,UInt32,const AudioObjectPropertyAddress*){return noErr;}
static OSStatus copied(AudioServerPlugInHostRef,CFStringRef,CFPropertyListRef* output){*output=nullptr;return noErr;}
static OSStatus written(AudioServerPlugInHostRef,CFStringRef,CFPropertyListRef){return noErr;}
static OSStatus removed(AudioServerPlugInHostRef,CFStringRef){return noErr;}
static OSStatus configured(AudioServerPlugInHostRef,AudioObjectID,UInt64,void*){return noErr;}
int main(int argc,char** argv){
    assert(argc==2);
    void* library=dlopen(argv[1],RTLD_NOW|RTLD_LOCAL);
    if(!library){fprintf(stderr,"%s\n",dlerror());return 1;}
    auto entry=reinterpret_cast<void*(*)(CFAllocatorRef,CFUUIDRef)>(dlsym(library,"MyStatusAudioEntryPoint"));
    assert(entry);
    auto driver=static_cast<AudioServerPlugInDriverRef>(entry(nullptr,kAudioServerPlugInTypeUUID));
    assert(driver);
    AudioServerPlugInHostInterface host={changed,copied,written,removed,configured};
    assert((*driver)->Initialize(driver,&host)==noErr);
    auto data=[&](AudioObjectID object,AudioObjectPropertySelector selector,AudioObjectPropertyScope scope){
        AudioObjectPropertyAddress address={selector,scope,kAudioObjectPropertyElementMain};
        UInt32 size=0;
        assert((*driver)->GetPropertyDataSize(driver,object,0,&address,0,nullptr,&size)==noErr);
        std::vector<unsigned char> bytes(size);
        if(size)assert((*driver)->GetPropertyData(driver,object,0,&address,0,nullptr,size,&size,bytes.data())==noErr);
        return bytes;
    };
    auto devices=data(kAudioObjectPlugInObject,kAudioPlugInPropertyDeviceList,kAudioObjectPropertyScopeGlobal);
    assert(devices.size()==sizeof(AudioObjectID));
    auto device=*reinterpret_cast<AudioObjectID*>(devices.data());
    auto inputs=data(device,kAudioDevicePropertyStreams,kAudioObjectPropertyScopeInput);
    auto outputs=data(device,kAudioDevicePropertyStreams,kAudioObjectPropertyScopeOutput);
    assert(inputs.empty());assert(outputs.size()==sizeof(AudioObjectID));
    auto stream=*reinterpret_cast<AudioObjectID*>(outputs.data());
    auto description=data(stream,kAudioStreamPropertyPhysicalFormat,kAudioObjectPropertyScopeGlobal);
    auto format=*reinterpret_cast<AudioStreamBasicDescription*>(description.data());
    assert(format.mSampleRate==48000 && format.mChannelsPerFrame==2 && format.mBitsPerChannel==32);
    assert(format.mFormatFlags&kAudioFormatFlagIsFloat);
    printf("Validated HAL factory, device registration, zero input streams, stereo Float32 48kHz output.\n");
    return 0;
}
