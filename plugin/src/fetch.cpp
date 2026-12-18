// HTTPS GET for the mod's updater (VrUpdate.cs). Unity 5.4's UnityWebRequest cannot complete a
// TLS handshake with GitHub ("Unable to complete SSL connection"), so the plugin fetches
// through the system's libcurl, opened at run time: without one, updates are simply not found.
// One request at a time, on a thread of its own; the mod polls.

// On Windows the system's WinHTTP does the same.

#include "export.h"

#ifdef _WIN32
#include <windows.h>
#include <winhttp.h>
#else
#ifndef _GNU_SOURCE
#define _GNU_SOURCE
#endif
#include <dlfcn.h>
#endif
#include <stdint.h>
#include <string.h>

#include <atomic>
#include <cstdio>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace {

std::mutex g_mutex;
std::atomic<int> g_status{0};  // 0 running or idle, > 0 HTTP status, < 0 failed
std::vector<uint8_t> g_body;
std::string g_error;
bool g_busy = false;

void finish(const std::string& url, std::vector<uint8_t>& body, const std::string& error, int status) {
    std::lock_guard<std::mutex> lock(g_mutex);
    g_body.swap(body);
    g_error = error;
    g_status = status;
    if (status < 0) fprintf(stderr, "[vr] fetch %s: %s\n", url.c_str(), error.c_str());
}

#ifdef _WIN32

std::wstring widen(const std::string& s) {
    int n = MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, nullptr, 0);
    std::wstring w(n > 0 ? size_t(n) : 1, L'\0');
    if (n > 0) MultiByteToWideChar(CP_UTF8, 0, s.c_str(), -1, &w[0], n);
    w.resize(wcslen(w.c_str()));
    return w;
}

// WinHTTP follows redirects itself (GitHub's release assets redirect to their storage).
void run(std::string url) {
    std::vector<uint8_t> body;
    std::string error;
    int status = -1;
    std::wstring wurl = widen(url);
    URL_COMPONENTS parts{};
    parts.dwStructSize = sizeof parts;
    wchar_t host[256] = {}, path[2048] = {};
    parts.lpszHostName = host;
    parts.dwHostNameLength = 256;
    parts.lpszUrlPath = path;
    parts.dwUrlPathLength = 2048;
    HINTERNET session = nullptr, connection = nullptr, request = nullptr;
    if (!WinHttpCrackUrl(wurl.c_str(), 0, 0, &parts)) {
        error = "bad url";
    } else if (!(session = WinHttpOpen(L"BesiegeVR-updater", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, WINHTTP_NO_PROXY_NAME,
                                       WINHTTP_NO_PROXY_BYPASS, 0))) {
        error = "WinHttpOpen failed";
    } else {
        WinHttpSetTimeouts(session, 30000, 30000, 30000, 120000);
        connection = WinHttpConnect(session, host, parts.nPort, 0);
        DWORD flags = parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0;
        request = connection ? WinHttpOpenRequest(connection, L"GET", path, nullptr, WINHTTP_NO_REFERER,
                                                  WINHTTP_DEFAULT_ACCEPT_TYPES, flags)
                             : nullptr;
        if (!request || !WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) ||
            !WinHttpReceiveResponse(request, nullptr)) {
            error = "request failed (error " + std::to_string(GetLastError()) + ")";
        } else {
            DWORD code = 0, size = sizeof code;
            WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX,
                                &code, &size, WINHTTP_NO_HEADER_INDEX);
            for (;;) {
                DWORD available = 0;
                if (!WinHttpQueryDataAvailable(request, &available) || available == 0) break;
                size_t at = body.size();
                body.resize(at + available);
                DWORD read = 0;
                if (!WinHttpReadData(request, body.data() + at, available, &read)) break;
                body.resize(at + read);
            }
            status = code > 0 ? int(code) : -1;
        }
    }
    if (request) WinHttpCloseHandle(request);
    if (connection) WinHttpCloseHandle(connection);
    if (session) WinHttpCloseHandle(session);
    finish(url, body, error, status);
}

#else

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
    finish(url, body, error, status);
}

#endif

}  // namespace

extern "C" {

// Starts fetching `url` (GET, redirects followed). 0 if one is still running.
BVR_EXPORT int bvr_fetch(const char* url) {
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
BVR_EXPORT int bvr_fetch_status(int* length) {
    std::lock_guard<std::mutex> lock(g_mutex);
    if (length) *length = int(g_body.size());
    return g_status;
}

// Copies the body out; returns how much was copied.
BVR_EXPORT int bvr_fetch_read(uint8_t* buffer, int capacity) {
    std::lock_guard<std::mutex> lock(g_mutex);
    int n = int(g_body.size()) < capacity ? int(g_body.size()) : capacity;
    if (n > 0) memcpy(buffer, g_body.data(), size_t(n));
    return n;
}

// What went wrong, if the last fetch failed.
BVR_EXPORT int bvr_fetch_error(char* buffer, int capacity) {
    std::lock_guard<std::mutex> lock(g_mutex);
    int n = int(g_error.size()) < capacity - 1 ? int(g_error.size()) : capacity - 1;
    if (n < 0) return 0;
    memcpy(buffer, g_error.data(), size_t(n));
    buffer[n] = 0;
    return n;
}
}
