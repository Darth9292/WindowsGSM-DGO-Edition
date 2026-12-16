#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>

/* Arma 2 creates its DirectX device after "Connected to Steam servers" and writes nothing if that call never returns. */

#define D3D_SDK_VERSION 32
#define D3DDEVTYPE_HAL 1
#define D3DDEVTYPE_NULLREF 4
#define D3DCREATE_SOFTWARE_VERTEXPROCESSING 0x00000020
#define D3DCREATE_HARDWARE_VERTEXPROCESSING 0x00000040
#define D3DCREATE_MIXED_VERTEXPROCESSING 0x00000080
#define D3DCREATE_PUREDEVICE 0x00000010
#define D3DFMT_UNKNOWN 0
#define D3DFMT_X8R8G8B8 22
#define D3DFMT_D24S8 75
#define D3DFMT_D16 80
#define D3DSWAPEFFECT_DISCARD 1
#define D3DPRESENT_INTERVAL_IMMEDIATE 0x80000000

typedef struct PresentParams
{
    UINT BackBufferWidth;
    UINT BackBufferHeight;
    UINT BackBufferFormat;
    UINT BackBufferCount;
    UINT MultiSampleType;
    DWORD MultiSampleQuality;
    UINT SwapEffect;
    HWND hDeviceWindow;
    BOOL Windowed;
    BOOL EnableAutoDepthStencil;
    UINT AutoDepthStencilFormat;
    DWORD Flags;
    UINT FullScreen_RefreshRateInHz;
    UINT PresentationInterval;
} PresentParams;

typedef void* (WINAPI *Create9Fn)(UINT sdk);
typedef HRESULT (WINAPI *Create9ExFn)(UINT sdk, void** out);
typedef HRESULT (WINAPI *CreateDeviceFn)(void* self, UINT adapter, UINT type, HWND focus, DWORD flags, PresentParams* present, void** device);
typedef HRESULT (WINAPI *CreateDeviceExFn)(void* self, UINT adapter, UINT type, HWND focus, DWORD flags, PresentParams* present, void* mode, void** device);
typedef HRESULT (WINAPI *GetIdentifierFn)(void* self, UINT adapter, DWORD flags, void* id);

static CreateDeviceFn g_origCreate = NULL;
static CreateDeviceExFn g_origCreateEx = NULL;

#define THUNK(name) static FARPROC thunk_##name = NULL; __declspec(naked) void name(void) { __asm { jmp dword ptr [thunk_##name] } }
THUNK(D3DPERF_BeginEvent)
THUNK(D3DPERF_EndEvent)
THUNK(D3DPERF_GetStatus)
THUNK(D3DPERF_QueryRepeatFrame)
THUNK(D3DPERF_SetMarker)
THUNK(D3DPERF_SetOptions)
THUNK(D3DPERF_SetRegion)
THUNK(DebugSetLevel)
THUNK(DebugSetMute)
THUNK(Direct3D9EnableMaximizedWindowedModeShim)
THUNK(Direct3DCreate9On12)
THUNK(Direct3DCreate9On12Ex)
THUNK(Direct3DShaderValidatorCreate9)
THUNK(PSGPError)
THUNK(PSGPSampleTexture)

static void BindThunks(HMODULE module)
{
    if (module == NULL)
    {
        return;
    }

#define BIND(name) thunk_##name = GetProcAddress(module, #name)
    BIND(D3DPERF_BeginEvent);
    BIND(D3DPERF_EndEvent);
    BIND(D3DPERF_GetStatus);
    BIND(D3DPERF_QueryRepeatFrame);
    BIND(D3DPERF_SetMarker);
    BIND(D3DPERF_SetOptions);
    BIND(D3DPERF_SetRegion);
    BIND(DebugSetLevel);
    BIND(DebugSetMute);
    BIND(Direct3D9EnableMaximizedWindowedModeShim);
    BIND(Direct3DCreate9On12);
    BIND(Direct3DCreate9On12Ex);
    BIND(Direct3DShaderValidatorCreate9);
    BIND(PSGPError);
    BIND(PSGPSampleTexture);
#undef BIND
}

static HMODULE SystemD3D(void);

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved)
{
    (void)instance;
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        BindThunks(SystemD3D());
    }

    return TRUE;
}

static HMODULE SystemD3D(void)
{
    wchar_t path[MAX_PATH];
    UINT length = GetSystemDirectoryW(path, MAX_PATH);
    if (length == 0 || length >= MAX_PATH - 12)
    {
        return NULL;
    }

    lstrcatW(path, L"\\d3d9.dll");
    return LoadLibraryW(path);
}

static int ReadMode(void)
{
    wchar_t path[MAX_PATH];
    HMODULE self = NULL;
    HANDLE file;
    char text[32];
    DWORD read = 0;

    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)ReadMode, &self))
    {
        return 0;
    }

    if (GetModuleFileNameW(self, path, MAX_PATH) == 0)
    {
        return 0;
    }

    {
        wchar_t* slash = wcsrchr(path, L'\\');
        if (slash == NULL || slash - path > MAX_PATH - 16)
        {
            return 0;
        }

        lstrcpyW(slash + 1, L"wgsm-d3d.txt");
    }

    file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (file == INVALID_HANDLE_VALUE)
    {
        return 0;
    }

    ZeroMemory(text, sizeof(text));
    ReadFile(file, text, sizeof(text) - 1, &read, NULL);
    CloseHandle(file);
    if (strncmp(text, "nullref", 7) == 0)
    {
        return 2;
    }

    if (strncmp(text, "safe", 4) == 0)
    {
        return 1;
    }

    return 0;
}

static DWORD SoftFlags(DWORD flags)
{
    flags &= ~(D3DCREATE_HARDWARE_VERTEXPROCESSING | D3DCREATE_MIXED_VERTEXPROCESSING | D3DCREATE_PUREDEVICE);
    flags |= D3DCREATE_SOFTWARE_VERTEXPROCESSING;
    return flags;
}

static void SafePresent(PresentParams* copy, PresentParams* source)
{
    *copy = *source;
    copy->Windowed = TRUE;
    copy->BackBufferFormat = D3DFMT_X8R8G8B8;
    copy->SwapEffect = D3DSWAPEFFECT_DISCARD;
    copy->EnableAutoDepthStencil = TRUE;
    copy->AutoDepthStencilFormat = D3DFMT_D16;
    copy->PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;
    if (copy->BackBufferWidth < 64)
    {
        copy->BackBufferWidth = 800;
    }

    if (copy->BackBufferHeight < 64)
    {
        copy->BackBufferHeight = 600;
    }
}

static HRESULT STDMETHODCALLTYPE HookCreateDevice(void* self, UINT adapter, UINT type, HWND focus, DWORD flags, PresentParams* present, void** device)
{
    int mode = ReadMode();
    PresentParams safe;
    HRESULT hr;

    if (g_origCreate == NULL)
    {
        return E_FAIL;
    }

    if (mode == 2)
    {
        return g_origCreate(self, adapter, D3DDEVTYPE_NULLREF, focus, SoftFlags(flags), present, device);
    }

    if (mode == 1 && present != NULL)
    {
        SafePresent(&safe, present);
        hr = g_origCreate(self, adapter, D3DDEVTYPE_HAL, focus, SoftFlags(flags), &safe, device);
        if (FAILED(hr))
        {
            hr = g_origCreate(self, adapter, D3DDEVTYPE_NULLREF, focus, SoftFlags(flags), &safe, device);
        }

        return hr;
    }

    return g_origCreate(self, adapter, type, focus, flags, present, device);
}

static HRESULT STDMETHODCALLTYPE HookCreateDeviceEx(void* self, UINT adapter, UINT type, HWND focus, DWORD flags, PresentParams* present, void* modeEx, void** device)
{
    int mode = ReadMode();
    PresentParams safe;
    HRESULT hr;

    if (g_origCreateEx == NULL)
    {
        return E_FAIL;
    }

    if (mode == 2)
    {
        return g_origCreateEx(self, adapter, D3DDEVTYPE_NULLREF, focus, SoftFlags(flags), present, NULL, device);
    }

    if (mode == 1 && present != NULL)
    {
        SafePresent(&safe, present);
        hr = g_origCreateEx(self, adapter, D3DDEVTYPE_HAL, focus, SoftFlags(flags), &safe, NULL, device);
        if (FAILED(hr))
        {
            hr = g_origCreateEx(self, adapter, D3DDEVTYPE_NULLREF, focus, SoftFlags(flags), &safe, NULL, device);
        }

        return hr;
    }

    return g_origCreateEx(self, adapter, type, focus, flags, present, modeEx, device);
}

static void* HookObject(void* object, int ex)
{
    void** old;
    void** copy;
    int count = ex ? 22 : 17;

    if (object == NULL)
    {
        return NULL;
    }

    old = *(void***)object;
    copy = (void**)HeapAlloc(GetProcessHeap(), 0, count * sizeof(void*));
    if (copy == NULL)
    {
        return object;
    }

    CopyMemory(copy, old, count * sizeof(void*));
    if (g_origCreate == NULL)
    {
        g_origCreate = (CreateDeviceFn)old[16];
    }

    copy[16] = (void*)HookCreateDevice;
    if (ex)
    {
        if (g_origCreateEx == NULL)
        {
            g_origCreateEx = (CreateDeviceExFn)old[20];
        }

        copy[20] = (void*)HookCreateDeviceEx;
    }

    *(void***)object = copy;
    return object;
}

__declspec(dllexport) void* WINAPI Direct3DCreate9(UINT sdk)
{
    HMODULE module = SystemD3D();
    Create9Fn create;
    void* object;

    if (module == NULL)
    {
        return NULL;
    }

    create = (Create9Fn)GetProcAddress(module, "Direct3DCreate9");
    if (create == NULL)
    {
        return NULL;
    }

    object = create(sdk);
    return HookObject(object, 0);
}

__declspec(dllexport) HRESULT WINAPI Direct3DCreate9Ex(UINT sdk, void** out)
{
    HMODULE module = SystemD3D();
    Create9ExFn create;
    HRESULT hr;

    if (out == NULL)
    {
        return E_POINTER;
    }

    *out = NULL;
    if (module == NULL)
    {
        return E_FAIL;
    }

    create = (Create9ExFn)GetProcAddress(module, "Direct3DCreate9Ex");
    if (create == NULL)
    {
        return E_FAIL;
    }

    hr = create(sdk, out);
    if (SUCCEEDED(hr))
    {
        *out = HookObject(*out, 1);
    }

    return hr;
}

static void FillPresent(PresentParams* present, HWND window, UINT format, UINT depth)
{
    ZeroMemory(present, sizeof(*present));
    present->BackBufferWidth = 800;
    present->BackBufferHeight = 600;
    present->BackBufferFormat = format;
    present->BackBufferCount = 1;
    present->SwapEffect = D3DSWAPEFFECT_DISCARD;
    present->hDeviceWindow = window;
    present->Windowed = TRUE;
    present->EnableAutoDepthStencil = TRUE;
    present->AutoDepthStencilFormat = depth;
    present->PresentationInterval = D3DPRESENT_INTERVAL_IMMEDIATE;
}

static void AdapterName(void* object, char* name, int nameSize)
{
    unsigned char raw[2048];
    void** vtbl;
    GetIdentifierFn getId;
    char* description;

    name[0] = 0;
    if (object == NULL || nameSize < 2)
    {
        return;
    }

    ZeroMemory(raw, sizeof(raw));
    vtbl = *(void***)object;
    getId = (GetIdentifierFn)vtbl[5];
    if (FAILED(getId(object, 0, 0, raw)))
    {
        return;
    }

    description = (char*)raw + 512;
    lstrcpynA(name, description, nameSize);
}

static HANDLE g_done = NULL;
static volatile LONG g_code = 0;
static HRESULT g_hr = E_FAIL;

static DWORD WINAPI ProbeThread(LPVOID unused)
{
    HMODULE module;
    Create9Fn create;
    void* object;
    PresentParams present;
    void* device = NULL;
    HWND window = GetDesktopWindow();
    CreateDeviceFn createDevice;
    HRESULT hr;
    (void)unused;

    module = SystemD3D();
    if (module == NULL)
    {
        g_code = 2;
        g_hr = E_FAIL;
        SetEvent(g_done);
        return 0;
    }

    create = (Create9Fn)GetProcAddress(module, "Direct3DCreate9");
    object = create == NULL ? NULL : create(D3D_SDK_VERSION);
    if (object == NULL)
    {
        g_code = 2;
        g_hr = E_FAIL;
        SetEvent(g_done);
        return 0;
    }

    createDevice = (CreateDeviceFn)(*(void***)object)[16];
    FillPresent(&present, window, D3DFMT_UNKNOWN, D3DFMT_D24S8);
    hr = createDevice(object, 0, D3DDEVTYPE_HAL, window, D3DCREATE_HARDWARE_VERTEXPROCESSING, &present, &device);
    if (SUCCEEDED(hr))
    {
        g_code = 1;
        g_hr = hr;
        SetEvent(g_done);
        return 0;
    }

    g_hr = hr;
    device = NULL;
    FillPresent(&present, window, D3DFMT_X8R8G8B8, D3DFMT_D16);
    hr = createDevice(object, 0, D3DDEVTYPE_HAL, window, D3DCREATE_SOFTWARE_VERTEXPROCESSING, &present, &device);
    if (SUCCEEDED(hr))
    {
        g_code = 3;
        g_hr = hr;
        SetEvent(g_done);
        return 0;
    }

    g_code = 2;
    g_hr = hr;
    SetEvent(g_done);
    return 0;
}

static void WriteResult(const char* path, const char* status, HRESULT hr, const char* adapter)
{
    FILE* file;
    char clean[MAX_PATH];
    const char* start = path == NULL ? "" : path;
    int length;

    while (*start == ' ' || *start == '\t')
    {
        start++;
    }

    if (*start == '"')
    {
        start++;
    }

    lstrcpynA(clean, start, MAX_PATH);
    length = lstrlenA(clean);
    while (length > 0 && (clean[length - 1] == ' ' || clean[length - 1] == '\r' || clean[length - 1] == '\n' || clean[length - 1] == '"'))
    {
        clean[length - 1] = 0;
        length--;
    }

    if (clean[0] == 0)
    {
        wchar_t selfPath[MAX_PATH];
        HMODULE self = NULL;
        if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)WriteResult, &self)
            && GetModuleFileNameW(self, selfPath, MAX_PATH) > 0)
        {
            wchar_t* slash = wcsrchr(selfPath, L'\\');
            if (slash != NULL)
            {
                lstrcpyW(slash + 1, L"result.txt");
                file = _wfopen(selfPath, L"wb");
            }
            else
            {
                file = NULL;
            }
        }
        else
        {
            file = NULL;
        }
    }
    else
    {
        file = fopen(clean, "wb");
    }

    if (file == NULL)
    {
        return;
    }

    fprintf(file, "%s 0x%08lX %s", status, (unsigned long)hr, adapter == NULL ? "" : adapter);
    fclose(file);
}

__declspec(dllexport) void CALLBACK WgsmProbe(HWND hwnd, HINSTANCE instance, LPSTR command, int show)
{
    HMODULE module;
    Create9Fn create;
    void* object;
    char adapter[512];
    (void)hwnd;
    (void)instance;
    (void)show;

    adapter[0] = 0;
    module = SystemD3D();
    create = module == NULL ? NULL : (Create9Fn)GetProcAddress(module, "Direct3DCreate9");
    object = create == NULL ? NULL : create(D3D_SDK_VERSION);
    AdapterName(object, adapter, sizeof(adapter));

    g_done = CreateEventW(NULL, TRUE, FALSE, NULL);
    if (g_done != NULL && CreateThread(NULL, 0, ProbeThread, NULL, 0, NULL) != NULL)
    {
        if (WaitForSingleObject(g_done, 6000) != WAIT_OBJECT_0)
        {
            WriteResult(command, "timeout", g_hr, adapter);
            ExitProcess(3);
        }
    }

    if (g_code == 1)
    {
        WriteResult(command, "ok", g_hr, adapter);
        return;
    }

    if (g_code == 3)
    {
        WriteResult(command, "safe", g_hr, adapter);
        return;
    }

    WriteResult(command, "fail", g_hr, adapter);
}
