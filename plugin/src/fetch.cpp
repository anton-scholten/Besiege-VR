// HTTPS GET for the mod's updater (VrUpdate.cs). Unity 5.4's UnityWebRequest cannot complete a
// TLS handshake with GitHub ("Unable to complete SSL connection"), so the plugin fetches
// through the system's libcurl, opened at run time: without one, updates are simply not found.
// One request at a time, on a thread of its own; the mod polls.

#ifndef _GNU_SOURCE
#define _GNU_SOURCE
#endif
#include <dlfcn.h>
#include <stdint.h>
#include <string.h>

#include <atomic>
#include <cstdio>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace {

typedef void CURL;
typedef CURL* (*easy_init_t)();
typedef int (*easy_setopt_t)(CURL*, int, ...);
typedef int (*easy_perform_t)(CURL*);
typedef int (*easy_getinfo_t)(CURL*, int, ...);
typedef void (*easy_cleanup_t)(CURL*);
typedef const char* (*easy_strerror_t)(int);

// From curl.h (stable ABI numbers).
const int kOptUrl = 10002, kOptWriteFunction = 20011, kOptWriteData = 10001, kOptFollow = 52,
          kOptUserAgent = 10018, kOptTimeout = 13, kOptNoSignal = 99, kOptMaxRedirs = 68;
const int kInfoResponseCode = 0x200000 + 2;

std::mutex g_mutex;
std::atomic<int> g_status{0};  // 0 running or idle, > 0 HTTP status, < 0 failed
std::vector<uint8_t> g_body;
std::string g_error;
bool g_busy = false;

size_t onData(char* data, size_t size, size_t count, void* user) {
    std::vector<uint8_t>* body = static_cast<std::vector<uint8_t>*>(user);
    body->insert(body->end(), data, data + size * count);
    return size * count;
}

void* openCurl() {
    const char* names[] = {"libcurl.so.4", "libcurl-gnutls.so.4", "libcurl.so", "libcurl-nss.so.4"};
    for (const char* n : names)
        // DEEPBIND: the game exports Unity's own built-in libcurl (Curl_cmalloc and the rest);
        // bound to those, the system's libcurl crashed the game on its first request.
        if (void* h = dlopen(n, RTLD_NOW | RTLD_LOCAL | RTLD_DEEPBIND)) return h;
    return nullptr;
}

void run(std::string url) {
    std::vector<uint8_t> body;
    std::string error;
    int status = -1;
    void* lib = openCurl();
    if (!lib) {
        error = "no libcurl";
    } else {
        easy_init_t init = (easy_init_t)dlsym(lib, "curl_easy_init");
        easy_setopt_t setopt = (easy_setopt_t)dlsym(lib, "curl_easy_setopt");
        easy_perform_t perform = (easy_perform_t)dlsym(lib, "curl_easy_perform");
        easy_getinfo_t getinfo = (easy_getinfo_t)dlsym(lib, "curl_easy_getinfo");
        easy_cleanup_t cleanup = (easy_cleanup_t)dlsym(lib, "curl_easy_cleanup");
        easy_strerror_t strerror_ = (easy_strerror_t)dlsym(lib, "curl_easy_strerror");
        CURL* c = init && setopt && perform && getinfo && cleanup ? init() : nullptr;
        if (!c) {
            error = "libcurl unusable";
        } else {
            setopt(c, kOptUrl, url.c_str());
            setopt(c, kOptWriteFunction, &onData);
            setopt(c, kOptWriteData, &body);
            setopt(c, kOptFollow, 1L);
            setopt(c, kOptMaxRedirs, 10L);
            setopt(c, kOptUserAgent, "BesiegeVR-updater");
            setopt(c, kOptTimeout, 120L);
            setopt(c, kOptNoSignal, 1L);
            int rc = perform(c);
            if (rc == 0) {
                long code = 0;
                getinfo(c, kInfoResponseCode, &code);
                status = code > 0 ? int(code) : -1;
            } else {
                error = strerror_ ? strerror_(rc) : "transfer failed";
            }
            cleanup(c);
        }
        // Left open: libcurl's TLS libraries do not all survive being unloaded.
    }
    std::lock_guard<std::mutex> lock(g_mutex);
    g_body.swap(body);
    g_error = error;
    g_status = status;
    if (status < 0) fprintf(stderr, "[vr] fetch %s: %s\n", url.c_str(), error.c_str());
}

}  // namespace

extern "C" {

// Starts fetching `url` (GET, redirects followed). 0 if one is still running.
__attribute__((visibility("default"))) int bvr_fetch(const char* url) {
    std::lock_guard<std::mutex> lock(g_mutex);
    if (g_busy && g_status == 0) return 0;
    g_busy = true;
    g_status = 0;
    g_body.clear();
    // Detached: a joinable std::thread left in a global calls std::terminate when the game
    // exits (Besiege aborted on every quit after an update check).
    std::thread(run, std::string(url ? url : "")).detach();
    return 1;
}

// 0 while running; then the HTTP status, or -1 if it failed. `length`: the body's size.
__attribute__((visibility("default"))) int bvr_fetch_status(int* length) {
    std::lock_guard<std::mutex> lock(g_mutex);
    if (length) *length = int(g_body.size());
    return g_status;
}

// Copies the body out; returns how much was copied.
__attribute__((visibility("default"))) int bvr_fetch_read(uint8_t* buffer, int capacity) {
    std::lock_guard<std::mutex> lock(g_mutex);
    int n = int(g_body.size()) < capacity ? int(g_body.size()) : capacity;
    if (n > 0) memcpy(buffer, g_body.data(), size_t(n));
    return n;
}

// What went wrong, if the last fetch failed.
__attribute__((visibility("default"))) int bvr_fetch_error(char* buffer, int capacity) {
    std::lock_guard<std::mutex> lock(g_mutex);
    int n = int(g_error.size()) < capacity - 1 ? int(g_error.size()) : capacity - 1;
    if (n < 0) return 0;
    memcpy(buffer, g_error.data(), size_t(n));
    buffer[n] = 0;
    return n;
}
}
