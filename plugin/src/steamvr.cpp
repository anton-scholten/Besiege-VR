#include "steamvr.h"

#include <dirent.h>
#include <sys/stat.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

namespace bvr {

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

}  // namespace bvr
