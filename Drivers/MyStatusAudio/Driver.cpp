#include <aspl/Driver.hpp>
#include <CoreAudio/AudioServerPlugIn.h>
#include <SystemConfiguration/SystemConfiguration.h>
#include "StatusDeckAudioBridge.h"

namespace {
class AudioHandler final : public aspl::ControlRequestHandler, public aspl::IORequestHandler {
public:
    OSStatus OnStartIO() override {
        uid_t uid=0;gid_t gid=0;
        CFStringRef user=SCDynamicStoreCopyConsoleUser(nullptr,&uid,&gid);
        if(user)CFRelease(user);
        bridge=sd_audio_open(uid,0);
        return bridge ? noErr : kAudioHardwareNotReadyError;
    }
    void OnStopIO() override {sd_audio_close(bridge);bridge=nullptr;}
    void OnWriteMixedOutput(const std::shared_ptr<aspl::Stream>&,Float64,Float64,const void* bytes,UInt32 size) override {
        sd_audio_write(bridge,static_cast<const float*>(bytes),size/(2*sizeof(float)));
    }
private:
    SDAudioBridge *bridge=nullptr;
};
std::shared_ptr<aspl::Driver> CreateDriver() {
    auto context=std::make_shared<aspl::Context>();
    aspl::DeviceParameters parameters;
    parameters.Name="MyStatus Virtual Audio";
    parameters.Manufacturer="MyStatus";
    parameters.DeviceUID="local.statusdeck.virtual-audio.v1";
    parameters.ModelUID="local.statusdeck.virtual-audio";
    parameters.SampleRate=48000;
    parameters.ChannelCount=2;
    parameters.Latency=960;
    parameters.EnableMixing=true;
    parameters.ConfigurationApplicationBundleID="local.statusdeck.app";
    auto device=std::make_shared<aspl::Device>(context,parameters);
    device->SetAvailableSampleRatesAsync({{48000,48000}});
    // Output-only: no microphone or loopback input stream, no process taps.
    aspl::StreamParameters stream;
    stream.Direction=aspl::Direction::Output;
    stream.Format={48000,kAudioFormatLinearPCM,kAudioFormatFlagIsFloat|kAudioFormatFlagIsPacked,
                   8,1,8,2,32,0};
    device->AddStreamAsync(stream);
    auto handler=std::make_shared<AudioHandler>();
    device->SetControlHandler(handler);device->SetIOHandler(handler);
    auto plugin=std::make_shared<aspl::Plugin>(context);
    plugin->AddDevice(device);
    return std::make_shared<aspl::Driver>(context,plugin);
}
}
extern "C" __attribute__((visibility("default"))) void* MyStatusAudioEntryPoint(CFAllocatorRef,CFUUIDRef type) {
    if(!CFEqual(type,kAudioServerPlugInTypeUUID))return nullptr;
    static auto driver=CreateDriver();
    return driver->GetReference();
}
