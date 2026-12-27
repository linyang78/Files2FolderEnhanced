#include <windows.h>
#include <shlobj.h>
#include <wrl.h>
#include <vector>
#include <string>
#include <cstdio>

using namespace Microsoft::WRL;

#define CHECK(call) do { HRESULT code = (call); if (FAILED(code)) { \
    printf("%s: %08X\n", #call, static_cast<unsigned>(code)); return 1; } } while (0)

int wmain(int argc, wchar_t** argv)
{
    if (argc != 3) return 1;
    CHECK(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED));
    CLSID id{};
    CHECK(CLSIDFromString(L"{89431C81-7C4E-4160-9533-F81560C06392}", &id));
    ComPtr<IExplorerCommand> verb;
    if (GetEnvironmentVariableW(L"F2F_REGISTERED", nullptr, 0))
    {
        CHECK(CoCreateInstance(id, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&verb)));
    }
    else
    {
        HMODULE dll = LoadLibraryW(L"Shell.dll");
        if (!dll) return 2;
        auto entry = GetProcAddress(dll, "DllGetClassObject");
        if (!entry) return 3;
        decltype(&DllGetClassObject) get;
        memcpy(&get, &entry, sizeof(get));
        ComPtr<IClassFactory> factory;
        CHECK(get(id, IID_PPV_ARGS(&factory)));
        CHECK(factory->CreateInstance(nullptr, IID_PPV_ARGS(&verb)));
    }
    int count = _wtoi(argv[2]);
    std::vector<PCIDLIST_ABSOLUTE> paths;
    for (int i = 0; i < count; i++)
    {
        PIDLIST_ABSOLUTE pidl{};
        auto path = std::wstring(argv[1]) + L"\\中文 [file] " + std::to_wstring(i) + L".txt";
        CHECK(SHParseDisplayName(path.c_str(), nullptr, &pidl, 0, nullptr));
        paths.push_back(pidl);
    }
    ComPtr<IShellItemArray> items;
    CHECK(SHCreateShellItemArrayFromIDLists(count, paths.data(), &items));
    for (auto path : paths) CoTaskMemFree(const_cast<PIDLIST_ABSOLUTE>(path));
    CHECK(verb->Invoke(items.Get(), nullptr));
    std::wstring done = std::wstring(argv[1]) + L"\\received";
    for (int i = 0; i < 1500; ++i)
    {
        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&msg);
        if (GetFileAttributesW(done.c_str()) != INVALID_FILE_ATTRIBUTES) return 0;
        Sleep(10);
    }
    return 4;
}
