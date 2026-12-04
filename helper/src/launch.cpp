#include "launch.h"

#include <cerrno>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

#ifdef _WIN32
#include <direct.h>
#include <windows.h>
#include <shellapi.h>
#include <tlhelp32.h>
#else
#include <dirent.h>
#include <signal.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

namespace bvr {

#ifdef _WIN32

bool steamVrRunning() {
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snap == INVALID_HANDLE_VALUE) return false;
    PROCESSENTRY32W entry;
    entry.dwSize = sizeof entry;
    bool found = false;
    for (BOOL ok = Process32FirstW(snap, &entry); ok && !found; ok = Process32NextW(snap, &entry))
        found = _wcsicmp(entry.szExeFile, L"vrserver.exe") == 0;
    CloseHandle(snap);
    return found;
}

std::string configFile(const std::string& name) {
    const char* base = getenv("APPDATA");
    if (!base) return "besiege-vr-" + name;
    std::string dir = std::string(base) + "\\besiege-vr";
    _mkdir(dir.c_str());
    return dir + "\\" + name;
}

namespace {

// One argument quoted the way CommandLineToArgvW will split it again.
void appendQuoted(std::wstring& out, const std::wstring& arg) {
    if (!out.empty()) out += L' ';
    if (!arg.empty() && arg.find_first_of(L" \t\n\v\"") == std::wstring::npos) {
        out += arg;
        return;
    }
    out += L'"';
    for (size_t i = 0;; i++) {
        size_t slashes = 0;
        while (i < arg.size() && arg[i] == L'\\') i++, slashes++;
        if (i == arg.size()) {
            out.append(slashes * 2, L'\\');
            break;
        }
        if (arg[i] == L'"') {
            out.append(slashes * 2 + 1, L'\\');
        } else {
            out.append(slashes, L'\\');
        }
        out += arg[i];
    }
    out += L'"';
}

}  // namespace

GameProcess::~GameProcess() {
    if (process_) CloseHandle(process_);
}

bool GameProcess::start(int, char**, int first) {
    // The wide command line, so a game path outside the ANSI code page survives.
    int n = 0;
    LPWSTR* wargv = CommandLineToArgvW(GetCommandLineW(), &n);
    if (!wargv || first >= n) {
        if (wargv) LocalFree(wargv);
        return false;
    }
    std::wstring line;
    for (int i = first; i < n; i++) appendQuoted(line, wargv[i]);
    LocalFree(wargv);

    STARTUPINFOW si;
    memset(&si, 0, sizeof si);
    si.cb = sizeof si;
    PROCESS_INFORMATION pi;
    if (!CreateProcessW(nullptr, &line[0], nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) {
        fprintf(stderr, "[helper] could not start the game (error %lu)\n", GetLastError());
        return false;
    }
    CloseHandle(pi.hThread);
    process_ = pi.hProcess;
    running_ = true;
    return true;
}

bool GameProcess::running() {
    if (!running_) return false;
    if (WaitForSingleObject(process_, 0) != WAIT_OBJECT_0) return true;
    DWORD code = 0;
    GetExitCodeProcess(process_, &code);
    exitCode_ = int(code);
    running_ = false;
    return false;
}

// The game shares the helper's console, so Ctrl+C reaches it already; nothing else asks.
void GameProcess::terminate() {}

#else

bool steamVrRunning() {
    DIR* proc = opendir("/proc");
    if (!proc) return false;
    bool found = false;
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
            found = true;
            break;
        }
    }
    closedir(proc);
    return found;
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

GameProcess::~GameProcess() {}

namespace {

// Besiege VR is started by UnityDoorstop's script beside the game (tools/install.sh puts it
// there), not by Besiege's mod loader. Steam's command line names the game somewhere after
// its own wrappers; the script, put in front of it all, moves itself to just before the
// game, inside the Steam Linux Runtime container. Empty when it is not installed.
std::string loaderScript(int argc, char** argv, int first) {
    for (int i = first; i < argc; i++) {
        std::string arg = argv[i];
        size_t slash = arg.rfind('/');
        std::string base = slash == std::string::npos ? arg : arg.substr(slash + 1);
        if (base != "Besiege.x86_64" && base != "Besiege.x86") continue;
        std::string script = (slash == std::string::npos ? std::string(".") : arg.substr(0, slash)) + "/run_besiegevr.sh";
        if (access(script.c_str(), X_OK) == 0) return script;
    }
    return "";
}

}  // namespace

bool GameProcess::start(int argc, char** argv, int first) {
    if (first >= argc) return false;
    std::vector<char*> args;
    std::string script = loaderScript(argc, argv, first);
    if (!script.empty()) {
        fprintf(stderr, "[helper] starting the game through %s\n", script.c_str());
        args.push_back(&script[0]);
    } else {
        fprintf(stderr, "[helper] no run_besiegevr.sh beside the game: Besiege VR is not installed (tools/install.sh)\n");
    }
    for (int i = first; i < argc; i++) args.push_back(argv[i]);
    args.push_back(nullptr);
    pid_t pid = fork();
    if (pid < 0) {
        perror("[helper] fork");
        return false;
    }
    if (pid == 0) {
        execvp(args[0], args.data());
        fprintf(stderr, "[helper] could not start the game: %s: %s\n", args[0], strerror(errno));
        _exit(127);
    }
    pid_ = pid;
    running_ = true;
    return true;
}

bool GameProcess::running() {
    if (!running_) return false;
    int status = 0;
    if (waitpid(pid_, &status, WNOHANG) != pid_) return true;
    exitCode_ = WIFEXITED(status) ? WEXITSTATUS(status) : WIFSIGNALED(status) ? 128 + WTERMSIG(status) : 1;
    running_ = false;
    return false;
}

void GameProcess::terminate() {
    if (running_) kill(pid_, SIGTERM);
}

#endif

}  // namespace bvr
