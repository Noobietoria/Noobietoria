// Cầu nối tối giản giữa C# và Luau (https://github.com/luau-lang/luau, MIT).
// Toàn bộ API kiểu Roblox viết bằng Luau (prelude); C# và Luau chỉ trao đổi chuỗi.
#include "lua.h"
#include "lualib.h"
#include "luacode.h"
#include <chrono>
#include <cstdlib>
#include <cstring>
#include <string>

#ifdef _WIN32
#define API extern "C" __declspec(dllexport)
#else
#define API extern "C" __attribute__((visibility("default")))
#endif

typedef void (*HostFn)(const char* message, int length);

struct Vm
{
    lua_State* L = nullptr;
    HostFn host = nullptr;
    size_t used = 0, limit = 0;
    std::chrono::steady_clock::time_point deadline;
    int dispatch = LUA_NOREF, spawn = LUA_NOREF;
    int dispatchDepth = 0;
    std::string error;
};

static constexpr int MaxDispatchDepth = 16;

static void* alloc(void* ud, void* ptr, size_t osize, size_t nsize)
{
    Vm* vm = static_cast<Vm*>(ud);
    if (nsize == 0)
    {
        vm->used -= osize;
        free(ptr);
        return nullptr;
    }
    if (nsize > osize && vm->used + (nsize - osize) > vm->limit)
        return nullptr;
    void* next = realloc(ptr, nsize);
    if (next)
        vm->used += nsize - osize;
    return next;
}

static void interrupt(lua_State* L, int gc)
{
    if (gc >= 0)
        return;
    Vm* vm = static_cast<Vm*>(lua_callbacks(L)->userdata);
    if (std::chrono::steady_clock::now() > vm->deadline)
    {
        lua_rawcheckstack(L, 1);
        luaL_error(L, "script chạy quá lâu (thiếu task.wait trong vòng lặp?)");
    }
}

static int hostCall(lua_State* L)
{
    Vm* vm = static_cast<Vm*>(lua_callbacks(L)->userdata);
    size_t length = 0;
    const char* text = luaL_checklstring(L, 1, &length);
    vm->host(text, int(length));
    return 0;
}

static void budget(Vm* vm, int ms)
{
    vm->deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(ms);
}

static bool fail(Vm* vm, lua_State* L)
{
    const char* message = lua_tostring(L, -1);
    vm->error = message ? message : "lỗi không rõ";
    lua_pop(L, 1);
    return false;
}

static bool load(Vm* vm, lua_State* L, const char* name, const char* source, int length)
{
    size_t size = 0;
    char* code = luau_compile(source, size_t(length), nullptr, &size);
    int status = luau_load(L, name, code, size, 0);
    free(code);
    return status == 0 || fail(vm, L);
}

// prelude nhận hàm host qua tham số và trả về (dispatch, spawn).
API Vm* nl_new(const char* prelude, int length, HostFn host, int memoryLimit)
{
    Vm* vm = new Vm();
    vm->host = host;
    vm->limit = size_t(memoryLimit);
    vm->L = lua_newstate(alloc, vm);
    if (!vm->L)
        return vm;
    lua_State* L = vm->L;
    lua_callbacks(L)->userdata = vm;
    lua_callbacks(L)->interrupt = interrupt;
    luaL_openlibs(L);
    budget(vm, 500);
    if (!load(vm, L, "=prelude", prelude, length))
        return vm;
    lua_pushcfunction(L, hostCall, "host");
    if (lua_pcall(L, 1, 2, 0) != 0)
    {
        fail(vm, L);
        return vm;
    }
    vm->spawn = lua_ref(L, -1);
    lua_pop(L, 1);
    vm->dispatch = lua_ref(L, -1);
    lua_pop(L, 1);
    luaL_sandbox(L);
    return vm;
}

API const char* nl_error(Vm* vm)
{
    return vm->error.c_str();
}

API int nl_ready(Vm* vm)
{
    return vm->dispatch != LUA_NOREF;
}

// Mỗi script có bảng global riêng; "script.Parent" được prelude dựng từ parent.
API int nl_run(Vm* vm, const char* name, const char* source, int length, const char* parent, int ms)
{
    lua_State* L = vm->L;
    try
    {
    lua_State* T = lua_newthread(L);
    luaL_sandboxthread(T);
    if (!load(vm, T, name, source, length))
    {
        lua_pop(L, 1);
        return 0;
    }
    lua_getref(L, vm->spawn);
    lua_xmove(T, L, 1);
    lua_pushstring(L, parent);
    budget(vm, ms);
    bool ok = lua_pcall(L, 2, 0, 0) == 0 || fail(vm, L);
    lua_pop(L, 1);
    return ok;
    }
    catch (...) // hết bộ nhớ ngoài pcall: không để ngoại lệ vượt qua ranh giới C#
    {
        vm->error = "script dùng quá nhiều bộ nhớ";
        return 0;
    }
}

API int nl_dispatch(Vm* vm, const char* message, int length, int ms)
{
    if (vm->dispatchDepth >= MaxDispatchDepth)
    {
        vm->error = "dispatch Luau lồng nhau vượt giới hạn";
        return 0;
    }

    lua_State* L = vm->L;
    lua_getref(L, vm->dispatch);
    lua_pushlstring(L, message, size_t(length));
    if (vm->dispatchDepth == 0)
        budget(vm, ms);
    ++vm->dispatchDepth;
    const bool ok = lua_pcall(L, 1, 0, 0) == 0 || fail(vm, L);
    --vm->dispatchDepth;
    return ok;
}

API void nl_close(Vm* vm)
{
    if (vm->L)
        lua_close(vm->L);
    delete vm;
}