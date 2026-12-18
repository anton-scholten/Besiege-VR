#include "steamvr.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#ifdef _WIN32
#include <windows.h>
#include <tlhelp32.h>
#else
#include <dirent.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

namespace bvr {

bool steamVrRunning() { return steamVrServerPid() != 0; }

#ifdef _WIN32

int steamVrServerPid() {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return 0;
    PROCESSENTRY32 e;
    e.dwSize = sizeof e;
    int found = 0;
    for (BOOL ok = Process32First(snap, &e); ok; ok = Process32Next(snap, &e))
        if (_stricmp(e.szExeFile, "vrserver.exe") == 0) {
            found = int(e.th32ProcessID);
            break;
        }
    CloseHandle(snap);
    return found;
}

// Windows has no preload and no glibc: only doorstop's own variables, which the game keeps (read
// once at start), are taken out of what started programs inherit.
void scrubLaunchEnvironment() {
    std::vector<std::string> doorstop;
    char* block = GetEnvironmentStringsA();
    if (!block) return;
    for (const char* e = block; *e; e += strlen(e) + 1)
        if (_strnicmp(e, "DOORSTOP_", 9) == 0) doorstop.push_back(std::string(e, strcspn(e, "=")));
    FreeEnvironmentStringsA(block);
    for (const std::string& name : doorstop) {
        SetEnvironmentVariableA(name.c_str(), nullptr);
        _putenv((name + "=").c_str());
    }
}

// %APPDATA%\besiege-vr, as the mod's VrPaths.
std::string configFile(const std::string& name) {
    const char* appData = getenv("APPDATA");
    std::string dir = std::string(appData && *appData ? appData : ".") + "\\besiege-vr";
    CreateDirectoryA(dir.c_str(), nullptr);
    return dir + "\\" + name;
}

#else

int steamVrServerPid() {
    DIR* proc = opendir("/proc");
    if (!proc) return 0;
    int found = 0;
    while (dirent* e = readdir(proc)) {
        if (e->d_name[0] < '0' || e->d_name[0] > '9') continue;
        char path[300];
        snprintf(path, sizeof path, "/proc/%s/comm", e->d_name);
        FILE* f = fopen(path, "r");
        if (!f) continue;
        char comm[32] = {};
        bool got = fgets(comm, sizeof comm, f) != nullptr;
        fclose(f);
        if (got && strcmp(comm, "vrserver\n") == 0) {
            found = atoi(e->d_name);
            break;
        }
    }
    closedir(proc);
    return found;
}

namespace {

// `list` split at any of `seps`, without the items `drop` refuses, joined by `sep`.
template <typename Drop>
std::string filtered(const char* list, const char* seps, char sep, Drop drop) {
    std::string out, item;
    for (const char* p = list;; ++p) {
        if (*p && !strchr(seps, *p)) {
            item += *p;
            continue;
        }
        if (!drop(item)) {
            if (!out.empty()) out += sep;
            out += item;
        }
        item.clear();
        if (!*p) break;
    }
    return out;
}

void setOrUnset(const char* name, const std::string& value) {
    if (value.empty())
        unsetenv(name);
    else
        setenv(name, value.c_str(), 1);
}

std::string withoutSlash(std::string s) {
    while (s.size() > 1 && s.back() == '/') s.pop_back();
    return s;
}

}  // namespace

void scrubLaunchEnvironment() {
    if (const char* preload = getenv("LD_PRELOAD")) {
        setOrUnset("LD_PRELOAD", filtered(preload, ": ", ':', [](const std::string& item) {
                       if (item.empty()) return true;
                       size_t slash = item.rfind('/');
                       return item.compare(slash == std::string::npos ? 0 : slash + 1, std::string::npos,
                                           "libdoorstop.so") == 0;
                   }));
    }
    if (const char* tunables = getenv("GLIBC_TUNABLES")) {
        setOrUnset("GLIBC_TUNABLES", filtered(tunables, ":", ':', [](const std::string& item) {
                       return item.empty() || item == "glibc.malloc.mmap_max=0" ||
                              item == "glibc.malloc.arena_max=1";
                   }));
    }
    // run_besiegevr.sh puts the game folder (and an empty entry: the working directory) first.
    const char* exe = getenv("DOORSTOP_PROCESS_PATH");
    std::string gameDir = exe ? std::string(exe) : std::string();
    size_t slash = gameDir.rfind('/');
    gameDir = slash == std::string::npos ? std::string() : withoutSlash(gameDir.substr(0, slash));
    if (const char* libs = getenv("LD_LIBRARY_PATH")) {
        setOrUnset("LD_LIBRARY_PATH", filtered(libs, ":", ':', [&](const std::string& item) {
                       return item.empty() || (!gameDir.empty() && withoutSlash(item) == gameDir);
                   }));
    }
    std::vector<std::string> doorstop;
    for (char** e = environ; e && *e; ++e)
        if (strncmp(*e, "DOORSTOP_", 9) == 0) doorstop.push_back(std::string(*e, strcspn(*e, "=")));
    for (const std::string& name : doorstop) unsetenv(name.c_str());
}

std::string configFile(const std::string& name) {
    std::string dir;
    const char* xdg = getenv("XDG_CONFIG_HOME");
    if (xdg && *xdg) {
        dir = xdg;
    } else {
        const char* home = getenv("HOME");
        dir = std::string(home ? home : ".") + "/.config";
        mkdir(dir.c_str(), 0755);
    }
    dir += "/besiege-vr";
    mkdir(dir.c_str(), 0755);
    return dir + "/" + name;
}

#endif

}  // namespace bvr
