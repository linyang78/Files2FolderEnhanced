#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <algorithm>
#include <shobjidl.h>
#include <shlwapi.h>
#include <wrl.h>
#include <string>
#include <vector>
#include <memory>
#include <atomic>

using namespace Microsoft::WRL;

static HMODULE module;
static std::atomic<long> active;
static const CLSID commandId = {0x89431c81,0x7c4e,0x4160,{0x95,0x33,0xf8,0x15,0x60,0xc0,0x63,0x92}};
static const CLSID extractId = {0x629ffef1,0x021e,0x44ee,{0x8d,0x4e,0x11,0x16,0x58,0x29,0xa8,0x70}};

BOOL WINAPI DllMain(HINSTANCE handle, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) module = handle;
    return TRUE;
}

using Handle = std::unique_ptr<void, decltype(&CloseHandle)>;

static void Check(BOOL ok)
{
    if (!ok) throw HRESULT_FROM_WIN32(GetLastError());
}

static void Require(HRESULT hr)
{
    if (FAILED(hr)) throw hr;
}

static bool ChineseUI()
{
    DWORD language = 0;
    DWORD size = sizeof(language);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Files2FolderEnhanced.Portable", L"Language",
        RRF_RT_REG_DWORD, nullptr, &language, &size) == ERROR_SUCCESS && (language == 1 || language == 2))
        return language == 1;
    return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_CHINESE;
}

static std::wstring AppPath()
{
    std::wstring exe(32768, L'\0');
    DWORD length = GetModuleFileNameW(module, exe.data(), static_cast<DWORD>(exe.size()));
    Check(length && length < exe.size());
    exe.resize(exe.rfind(L'\\') + 1);
    return exe + L"Files2Folder.exe";
}

static void Send(IShellItemArray* items, bool folders)
{
    DWORD count = 0;
    Require(items->GetCount(&count));
    if (!count || count > 100000) throw E_INVALIDARG;
    // Finish reading the selection before launching the app, then send the same wire format in blocks.
    std::vector<BYTE> payload;
    constexpr size_t maxBytes = 64 * 1024 * 1024;
    payload.reserve(std::min<size_t>(count * MAX_PATH * sizeof(wchar_t), 1024 * 1024));
    auto append = [&payload](const void* value, size_t size) {
        auto data = static_cast<const BYTE*>(value);
        payload.insert(payload.end(), data, data + size);
    };
    append(&count, sizeof(count));
    for (DWORD i = 0; i < count; ++i)
    {
        ComPtr<IShellItem> item;
        Require(items->GetItemAt(i, &item));
        PWSTR text = nullptr;
        Require(item->GetDisplayName(SIGDN_FILESYSPATH, &text));
        std::unique_ptr<wchar_t, decltype(&CoTaskMemFree)> owned(text, CoTaskMemFree);
        size_t length = text ? wcslen(text) : 0;
        if (!length || length > 32767) throw E_INVALIDARG;
        if (payload.size() + sizeof(DWORD) + length * sizeof(wchar_t) > maxBytes)
            throw HRESULT_FROM_WIN32(ERROR_FILE_TOO_LARGE);
        DWORD chars = static_cast<DWORD>(length);
        append(&chars, sizeof(chars));
        append(text, length * sizeof(wchar_t));
    }

    const auto exe = AppPath();

    HANDLE read, write;
    Check(CreatePipe(&read, &write, nullptr, 0));
    Handle reader(read, CloseHandle), writer(write, CloseHandle);
    Check(SetHandleInformation(read, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT));
    STARTUPINFOEXW start{};
    start.StartupInfo.cb = sizeof(start);
    SIZE_T bytes = 0;
    InitializeProcThreadAttributeList(nullptr, 1, 0, &bytes);
    std::vector<BYTE> storage(bytes);
    start.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(storage.data());
    Check(InitializeProcThreadAttributeList(start.lpAttributeList, 1, 0, &bytes));
    std::unique_ptr<std::remove_pointer_t<LPPROC_THREAD_ATTRIBUTE_LIST>, decltype(&DeleteProcThreadAttributeList)>
        cleanup(start.lpAttributeList, DeleteProcThreadAttributeList);
    Check(UpdateProcThreadAttribute(start.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
        &read, sizeof(read), nullptr, nullptr));
    std::wstring args = L"\"" + exe + (folders ? L"\" --folder-selection " : L"\" --selection ") +
        std::to_wstring(reinterpret_cast<UINT_PTR>(read));
    PROCESS_INFORMATION process{};
    Check(CreateProcessW(exe.c_str(), args.data(), nullptr, nullptr, TRUE,
        EXTENDED_STARTUPINFO_PRESENT | CREATE_NO_WINDOW, nullptr, nullptr, &start.StartupInfo, &process));
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    reader.reset();
    for (size_t sent = 0; sent < payload.size(); )
    {
        DWORD size = static_cast<DWORD>(std::min<size_t>(payload.size() - sent, 64 * 1024));
        DWORD written;
        Check(WriteFile(write, payload.data() + sent, size, &written, nullptr));
        if (written != size) throw E_FAIL;
        sent += written;
    }
}

template<bool folders>
static void CALLBACK Dispatch(PTP_CALLBACK_INSTANCE callback, void* context)
{
    FreeLibraryWhenCallbackReturns(callback, module);
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (SUCCEEDED(hr))
    {
        try
        {
            ComPtr<IShellItemArray> items;
            Require(CoGetInterfaceAndReleaseStream(static_cast<IStream*>(context), IID_PPV_ARGS(&items)));
            Send(items.Get(), folders);
        }
        catch (HRESULT error) { hr = error; }
        catch (...) { hr = E_FAIL; }
        CoUninitialize();
    }
    else static_cast<IStream*>(context)->Release();
    if (FAILED(hr))
    {
        wchar_t msg[160];
        if (hr == HRESULT_FROM_WIN32(ERROR_FILE_TOO_LARGE))
            wcscpy_s(msg, L"选区路径超过 64 MiB，请分批选择。 / Paths exceed 64 MiB. Select fewer items.");
        else
            swprintf_s(msg, L"无法传递完整选区 / Cannot deliver selection (0x%08X)", static_cast<unsigned>(hr));
        MessageBoxW(nullptr, msg, L"Files2Folder", MB_ICONERROR);
    }
    --active;
}

struct Lifetime
{
    Lifetime() { ++active; }
    ~Lifetime() { --active; }
};

class Command final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand>, Lifetime
{
    const bool folders;
public:
    explicit Command(bool extract) : folders(extract) {}
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*, PWSTR* title) override
    {
        const bool zh = ChineseUI();
        if (folders) return SHStrDupW(zh ? L"提取文件至上一级目录" : L"Move Files to Parent Folder", title);
        return SHStrDupW(zh ? L"分别归入同名文件夹" : L"Move Each File to Its Own Folder", title);
    }
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*, PWSTR* icon) override
    {
        *icon = nullptr;
        try { return SHStrDupW((AppPath() + L",0").c_str(), icon); }
        catch (...) { return E_NOTIMPL; }
    }
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*, PWSTR* tip) override { *tip = nullptr; return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* id) override { *id = folders ? extractId : commandId; return S_OK; }
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray*, BOOL, EXPCMDSTATE* state) override
    {
        *state = ECS_ENABLED;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* selection, IBindCtx*) override
    {
        if (!selection) return E_INVALIDARG;
        ComPtr<IStream> stream;
        HRESULT hr = CoMarshalInterThreadInterfaceInStream(IID_IShellItemArray, selection, &stream);
        if (FAILED(hr)) return hr;
        HMODULE pin;
        if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
            reinterpret_cast<LPCWSTR>(module), &pin)) return HRESULT_FROM_WIN32(GetLastError());
        ++active;
        if (TrySubmitThreadpoolCallback(folders ? Dispatch<true> : Dispatch<false>, stream.Get(), nullptr))
        {
            stream.Detach();
            return S_OK;
        }
        hr = HRESULT_FROM_WIN32(GetLastError());
        --active;
        FreeLibrary(pin);
        CoReleaseMarshalData(stream.Get());
        return hr;
    }
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override { *flags = ECF_DEFAULT; return S_OK; }
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** commands) override
    {
        *commands = nullptr;
        return E_NOTIMPL;
    }
};

class Factory final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IClassFactory>, Lifetime
{
    const bool folders;
public:
    explicit Factory(bool extract) : folders(extract) {}
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID iid, void** result) override
    {
        if (outer) return CLASS_E_NOAGGREGATION;
        auto command = Make<Command>(folders);
        return command ? command.CopyTo(iid, result) : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override { active += lock ? 1 : -1; return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID id, REFIID iid, void** result)
{
    if (id != commandId && id != extractId) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = Make<Factory>(id == extractId);
    return factory ? factory.CopyTo(iid, result) : E_OUTOFMEMORY;
}

STDAPI DllCanUnloadNow()
{
    return active == 0 ? S_OK : S_FALSE;
}

