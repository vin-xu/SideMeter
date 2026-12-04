#include <windows.h>
#include <dxgi1_4.h>
#include <d3d12.h>
#include <d3dkmthk.h>
#include <wrl/client.h>
#include <cmath>
#include <vector>
#include <algorithm>
#ifdef HAVE_FRAMEVIEW
#include <FvSDK.h>
#endif
using Microsoft::WRL::ComPtr;
#define API extern "C" __declspec(dllexport)

struct CpuTopology {
    DWORD sockets, cores;
    ULONGLONG cacheBytes[3];
};

API int ReadCpuTopology(CpuTopology* result) {
    DWORD size = 0;
    GetLogicalProcessorInformationEx(RelationAll, nullptr, &size);
    if (!size || GetLastError() != ERROR_INSUFFICIENT_BUFFER) return 0;
    std::vector<BYTE> buffer(size);
    if (!GetLogicalProcessorInformationEx(RelationAll,
            reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data()), &size)) return 0;
    CpuTopology topology{};
    for (DWORD offset = 0; offset < size;) {
        auto record = reinterpret_cast<PSYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX>(buffer.data() + offset);
        if (!record->Size || record->Size > size - offset) return 0;
        switch (record->Relationship) {
        case RelationProcessorPackage: ++topology.sockets; break;
        case RelationProcessorCore: ++topology.cores; break;
        case RelationCache: {
            const auto& cache = record->Cache;
            if (cache.Level >= 1 && cache.Level <= 3 && cache.Type != CacheTrace)
                topology.cacheBytes[cache.Level - 1] += cache.CacheSize;
            break;
        }
        }
        offset += record->Size;
    }
    *result = topology;
    return 1;
}

#ifdef HAVE_FRAMEVIEW
struct FvValues { double volts, rpm; };
static FvSession session;
static bool initialized;
static bool started;
static FvMetricType metrics[]={eGPUVoltage,eGPUFanSpeed};
API void CloseFrameView() {
    if(session){ if(started) FvSDK_StopSession(session); FvSDK_DestroySession(session); session=nullptr; started=false; }
    if(initialized){ FvSDK_Shutdown(); initialized=false; }
}
API int OpenFrameView() {
    if(session) return FV_SUCCESS;
    auto status=FvSDK_Initialize();
    if(status!=FV_SUCCESS) return status;
    initialized=true;
    status=FvSDK_CreateSession(&session);
    if(status==FV_SUCCESS) status=FvSDK_EnableMetrics(session,metrics,2);
    if(status==FV_SUCCESS) {status=FvSDK_StartSession(session);started=status==FV_SUCCESS;}
    if(status!=FV_SUCCESS) CloseFrameView();
    return status;
}
template<typename T,typename Accept>
static void latestMetric(FvMetricType type, Accept accept) {
    Samples s; s.type=type;
    auto status=FvSDK_ReadData(session,&s,1);
    if((status!=FV_INSUFFICIENT_BUFFER && status!=FV_SUCCESS && status!=FV_MORE_DATA) || !s.mNumSamples || s.mNumSamples>8192) return;
    std::vector<T> values(s.mNumSamples);
    s.mData=values.data();
    if(FvSDK_ReadData(session,&s,1)!=FV_SUCCESS || s.mNumSamples>values.size()) return;
    for(size_t i=0;i<s.mNumSamples;i++) accept(values[i]);
}
API int ReadFrameView(FvValues* out) {
    *out={NAN,NAN};
    if(!session) return FV_INVALID_SESSION;
    auto status=FvSDK_SampleData(session,FVSDK_SAMPLEDATA_DONOTWAIT);
    if(status!=FV_SUCCESS) return status;
    latestMetric<GPUVoltage>(eGPUVoltage,[&](const GPUVoltage& v){ if(v.mVendorId==0x10de && v.mGPUVoltage>0) out->volts=v.mGPUVoltage/1000.; });
    latestMetric<GPUFanSpeed>(eGPUFanSpeed,[&](const GPUFanSpeed& v){ if(v.mVendorId==0x10de && v.mFanIndex==0 && v.mFanSpeed>=0) out->rpm=v.mFanSpeed; });
    return FV_SUCCESS;
}

#endif

struct Adapter {
    LUID luid{};
    D3DKMT_HANDLE handle{};
    ULONGLONG video{},shared{};
    double reserved=NAN;
    int bus=-1, device=-1, function=-1;
    struct Node { unsigned id; DXGK_ENGINE_TYPE type; long long last=-1; };
    std::vector<Node> nodes;
    LARGE_INTEGER previous{},frequency{};
    ~Adapter(){ if(handle){ D3DKMT_CLOSEADAPTER close{handle}; D3DKMTCloseAdapter(&close); } }
    template<typename T> bool info(KMTQUERYADAPTERINFOTYPE type,T& out) {
        if(!handle) return false;
        D3DKMT_QUERYADAPTERINFO q{handle,type,&out,sizeof(out)};
        return D3DKMTQueryAdapterInfo(&q)>=0;
    }
};
// Same read-only voltage structure as NvAPIWrapper PrivateVoltageStatusV1.
// Limit matching to the physical adapter's verified PCI bus.
API double NvReading(int bus,bool capacity) {
    using Query=void* (__cdecl*)(unsigned);
    using Init=int (__cdecl*)();
    using Enum=int (__cdecl*)(void**,int*);
    using Bus=int (__cdecl*)(void*,unsigned*);
    struct Voltage { unsigned version, prefix[9], microvolts, reserved[8]; };
    using Read=int (__cdecl*)(void*,Voltage*);
    static HMODULE library=LoadLibraryExW(sizeof(void*)==8?L"nvapi64.dll":L"nvapi.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    static auto query=library?reinterpret_cast<Query>(GetProcAddress(library,"nvapi_QueryInterface")):nullptr;
    if(!query || bus<0) return NAN;
    static auto init=reinterpret_cast<Init>(query(0x0150E828));
    static bool ready=init && init()==0;
    static auto enumerate=reinterpret_cast<Enum>(query(0xe5ac921f));
    static auto getBus=reinterpret_cast<Bus>(query(0x1be0b8e5));
    static auto read=reinterpret_cast<Read>(query(0x465f9bcf));
    struct MemoryInfo { unsigned version; unsigned long long dedicated, available, system, shared, current, evicted, evictions, promoted, promotions; };
    using GetMemory=int (__cdecl*)(void*,MemoryInfo*);
    static auto getMemory=reinterpret_cast<GetMemory>(query(0xc0599498)); // NvAPI_GPU_GetMemoryInfoEx
    void* adapters[64]{};int count=0;
    if(!ready || !enumerate || !getBus || enumerate(adapters,&count)!=0) return NAN;
    for(int i=0;i<count && i<64;i++){
        unsigned id; Voltage v{};v.version=0x10000|sizeof(v);
        if(getBus(adapters[i],&id)!=0 || id!=static_cast<unsigned>(bus)) continue;
        if(capacity){MemoryInfo m{};m.version=0x10000|sizeof(m);return getMemory && getMemory(adapters[i],&m)==0 && m.dedicated ? static_cast<double>(m.dedicated) : NAN;}
        if(read && read(adapters[i],&v)==0 && v.microvolts>0 && v.microvolts<3000000) return v.microvolts/1e6;
    }
    return NAN;
}
struct GpuInfo { unsigned long long luid,video,shared; double reserved; int bus,device,function; unsigned vendor,adapterCount; };
API Adapter* OpenGraphics(const wchar_t* name,GpuInfo* result,wchar_t* displayName,unsigned capacity) {
    ComPtr<IDXGIFactory1> factory;
    ComPtr<IDXGIAdapter1> dx;
    if(FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) return nullptr;
    unsigned hardware=0;
    for(UINT i=0;;i++){
        ComPtr<IDXGIAdapter1> candidate;
        if(FAILED(factory->EnumAdapters1(i,&candidate))) break;
        DXGI_ADAPTER_DESC1 data{};
        if(FAILED(candidate->GetDesc1(&data)) || (data.Flags & DXGI_ADAPTER_FLAG_SOFTWARE)) continue;
        ++hardware;
        if(!*name) {
            if(!dx) dx=candidate;
        } else if(!_wcsicmp(name,data.Description)){
            if(dx) return nullptr; // Ambiguous identical adapters.
            dx=candidate;
        }
    }
    if(!dx) return nullptr;
    DXGI_ADAPTER_DESC1 desc{};
    if(FAILED(dx->GetDesc1(&desc))) return nullptr;
    LUID luid=desc.AdapterLuid; unsigned long long target;memcpy(&target,&luid,sizeof(luid));
    D3DKMT_OPENADAPTERFROMLUID open{};open.AdapterLuid=luid;
    static auto openAdapter=reinterpret_cast<decltype(&D3DKMTOpenAdapterFromLuid)>(
        GetProcAddress(GetModuleHandleW(L"gdi32.dll"),"D3DKMTOpenAdapterFromLuid"));
    auto a=new Adapter; a->luid=luid;
    if(openAdapter && openAdapter(&open)>=0) a->handle=open.hAdapter;
    a->video=desc.DedicatedVideoMemory;a->shared=desc.SharedSystemMemory;
    D3DKMT_SEGMENTGROUPSIZEINFO group{};
    if(a->info(KMTQAITYPE_GETSEGMENTGROUPSIZE,group)) {
        // DXGI_ADAPTER_DESC1 exposes SIZE_T limits; the KMT values stay 64-bit in a 32-bit process.
        a->video=std::max(a->video,group.LegacyInfo.DedicatedVideoMemorySize);
        a->shared=std::max(a->shared,group.LegacyInfo.SharedSystemMemorySize);
        if(group.LocalMemory && a->video>=group.LocalMemory) a->reserved=(a->video-group.LocalMemory)/1048576.;
    }
    D3DKMT_ADAPTERADDRESS address{};
    if(a->info(KMTQAITYPE_ADAPTERADDRESS,address)) {a->bus=address.BusNumber;a->device=address.DeviceNumber;a->function=address.FunctionNumber;}
    double installed=desc.VendorId==0x10de ? NvReading(a->bus,true) : NAN;
    if(installed>=a->video && installed>0){a->reserved=(installed-a->video)/1048576.;a->video=static_cast<ULONGLONG>(installed);}
    D3DKMT_QUERYSTATISTICS q{};q.Type=D3DKMT_QUERYSTATISTICS_ADAPTER;q.AdapterLuid=luid;
    if(D3DKMTQueryStatistics(&q)>=0) for(UINT i=0;i<q.QueryResult.AdapterInformation.NodeCount;i++){
        D3DKMT_NODEMETADATA m{};m.NodeOrdinalAndAdapterIndex=i;
        auto type=a->info(KMTQAITYPE_NODEMETADATA,m)?m.NodeData.EngineType:DXGK_ENGINE_TYPE_OTHER;
        a->nodes.push_back({i,type,-1});
    }
    QueryPerformanceFrequency(&a->frequency);
    wcsncpy_s(displayName,capacity,desc.Description,_TRUNCATE);
    *result={target,a->video,a->shared,a->reserved,a->bus,a->device,a->function,desc.VendorId,hardware};
    return a;
}
API int ReadFeatureLevel(Adapter* a) {
    static HMODULE d3d12=LoadLibraryExW(L"d3d12.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    static auto createDevice=d3d12?reinterpret_cast<decltype(&D3D12CreateDevice)>(GetProcAddress(d3d12,"D3D12CreateDevice")):nullptr;
    ComPtr<IDXGIFactory1> factory;
    if(!a || !createDevice || FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) return 0;
    for(UINT i=0;;i++) {
        ComPtr<IDXGIAdapter1> dx;
        if(FAILED(factory->EnumAdapters1(i,&dx))) return 0;
        DXGI_ADAPTER_DESC1 desc{};
        if(FAILED(dx->GetDesc1(&desc)) || desc.AdapterLuid.HighPart!=a->luid.HighPart || desc.AdapterLuid.LowPart!=a->luid.LowPart) continue;
        for(auto level:{D3D_FEATURE_LEVEL_12_2,D3D_FEATURE_LEVEL_12_1,D3D_FEATURE_LEVEL_12_0,D3D_FEATURE_LEVEL_11_1,D3D_FEATURE_LEVEL_11_0})
            if(SUCCEEDED(createDevice(dx.Get(),level,__uuidof(ID3D12Device),nullptr))) return level;
        return 0;
    }
}
API int ReadEngines(Adapter* a,double* result) {
    std::fill(result,result+5,NAN);
    if(!a) return 0;
    int sampled=0;
    LARGE_INTEGER now; QueryPerformanceCounter(&now);
    double delta=double(now.QuadPart-a->previous.QuadPart)/a->frequency.QuadPart;
    for(auto& node:a->nodes){
        int slot=-1;
        switch(node.type){case DXGK_ENGINE_TYPE_3D:slot=0;break;case DXGK_ENGINE_TYPE_COPY:slot=1;break;case DXGK_ENGINE_TYPE_VIDEO_ENCODE:slot=2;break;case DXGK_ENGINE_TYPE_VIDEO_DECODE:slot=3;break;default:break;}
        D3DKMT_QUERYSTATISTICS q{};q.Type=D3DKMT_QUERYSTATISTICS_NODE;q.AdapterLuid=a->luid;q.QueryNode.NodeId=node.id;
        if(D3DKMTQueryStatistics(&q)<0){node.last=-1;continue;}
        ++sampled;
        long long ticks=q.QueryResult.NodeInformation.GlobalInformation.RunningTime.QuadPart;
        if(node.last>=0 && ticks>=node.last && delta>0 && delta<10){
            double percent=std::min(100.,(ticks-node.last)/(delta*100000.));
            if(slot>=0 && (std::isnan(result[slot]) || percent>result[slot])) result[slot]=percent;
            if(std::isnan(result[4]) || percent>result[4]) result[4]=percent;
        }
        node.last=ticks;
    }
    a->previous=now;
    return sampled;
}
API void CloseGraphics(Adapter* a){delete a;}

struct AdapterSensors { double temperature, fanRpm, memoryGHz; };
API void ReadAdapterSensors(Adapter* a,AdapterSensors* result) {
    *result={NAN,NAN,NAN};
    D3DKMT_ADAPTER_PERFDATA perf{};
    if(!a || !a->info(KMTQAITYPE_ADAPTERPERFDATA,perf)) return;
    if(perf.Temperature>0 && perf.Temperature<1500) result->temperature=perf.Temperature/10.0;
    if(perf.FanRPM>0 && perf.FanRPM<100000) result->fanRpm=perf.FanRPM;
    if(perf.MemoryFrequency>0 && perf.MemoryFrequency<100000000000ULL) result->memoryGHz=perf.MemoryFrequency/1e9;
}
