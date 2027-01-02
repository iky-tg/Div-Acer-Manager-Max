// FPS limiter: an implicit Vulkan layer.
// It waits for the right moment before each frame is shown (vkQueuePresentKHR).
// Settings: ~/.config/battery-fps-limiter.conf, read again every half second.
#define _GNU_SOURCE
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <sys/stat.h>
#include <time.h>
#include <unistd.h>
#include <vulkan/vk_layer.h>

#define NS 1000000000LL
#define EXPORT __attribute__((visibility("default")))
#define KEY(h) (*(void **)(h))   // dispatch pointer, shared by a device and its queues

typedef struct Inst { void *key; VkInstance h; PFN_vkGetInstanceProcAddr gipa; struct Inst *next_; } Inst;
typedef struct Dev { void *key; PFN_vkGetDeviceProcAddr gdpa; PFN_vkQueuePresentKHR present; struct Dev *next_; } Dev;
typedef struct { VkSwapchainKHR sc; int64_t next_time, seen, start; int frames; } Chain;

static pthread_mutex_t lock_ = PTHREAD_MUTEX_INITIALIZER;
static Inst *insts; static Dev *devs;
static Chain chains[16];
static char name[128], conf_path[512], status_path[700];
static int limit; static int64_t last_read;

static int64_t now(void) {
    struct timespec t; clock_gettime(CLOCK_MONOTONIC, &t);
    return t.tv_sec * NS + t.tv_nsec;
}

#include "auto.h"

static const char *base(const char *s) {
    const char *b = s;
    for (; *s; s++) if (*s == '/' || *s == '\\') b = s + 1;
    return b;
}

static void find_name(void) {
    char buf[4096]; const char *pick = NULL;
    int fd = open("/proc/self/cmdline", O_RDONLY | O_CLOEXEC);
    ssize_t n = fd < 0 ? 0 : read(fd, buf, sizeof buf - 1);
    if (fd >= 0) close(fd);
    if (n < 0) n = 0;
    buf[n] = 0;
    for (char *p = buf; p < buf + n; p += strlen(p) + 1) {   // Windows game
        size_t l = strlen(p);
        if (l > 4 && !strcasecmp(p + l - 4, ".exe")) { p[l - 4] = 0; pick = base(p); break; }
    }
    if (!pick) {                                            // Linux game
        n = readlink("/proc/self/exe", buf, sizeof buf - 1);
        buf[n > 0 ? n : 0] = 0; pick = base(buf);
    }
    snprintf(name, sizeof name, "%s", *pick ? pick : "unknown");
    for (char *c = name; *c; c++) if ((unsigned char)*c < 32 || *c == '=') *c = '_';
    if (name[0] == '.') name[0] = '_';
    const char *home = getenv("HOME");
    if (home) {
        snprintf(conf_path, sizeof conf_path, "%s/.config/battery-fps-limiter.conf", home);
        snprintf(status_path, sizeof status_path, "%s/.local/share/battery-fps-limiter/games/%s", home, name);
        snprintf(memory_path, sizeof memory_path, "%s/.local/share/battery-fps-limiter/auto/%s", home, name);
    }
}

#define AUTO 100000
static int number(const char *s) {
    if (!strncmp(s, "auto", 4)) return AUTO;
    int v = 0;
    while (*s >= '0' && *s <= '9' && v < 10000) v = v * 10 + (*s++ - '0');
    return v;
}

static void reread(int64_t t) {       // lock held
    if (last_read && t - last_read < NS / 2) return;
    if (!last_read) find_name();
    last_read = t;
    FILE *f = fopen(conf_path, "re");
    if (!f) { limit = auto_on = 0; return; }
    char l[256]; int global = 0, game = -1, low = 30, high = 60, loss = 0; size_t n = strlen(name);
    while (fgets(l, sizeof l, f)) {
        if (!strncmp(l, "global=", 7)) global = number(l + 7);
        else if (!strncmp(l, "auto-min=", 9)) low = number(l + 9);
        else if (!strncmp(l, "auto-max=", 9)) high = number(l + 9);
        else if (!strncmp(l, "auto-loss=", 10)) loss = number(l + 10);
        else if (!strncmp(l, "game:", 5) && !strncmp(l + 5, name, n) && l[5 + n] == '=') game = number(l + 6 + n);
    }
    fclose(f);
    limit = game >= 0 ? game : global;
    auto_on = limit == AUTO;
    if (auto_on) {
        auto_loss = loss < 100 ? loss : 0;
        auto_min = low > 0 ? low : 1;
        auto_max = high > auto_min ? high : auto_min;
        limit = auto_target ? auto_target : auto_max;
        start_auto();
    }
}

static void report(int fps, int target) {          // shown in the settings window
    int fd = open(status_path, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return;
    char b[40]; int n = snprintf(b, sizeof b, target ? "%d %d\n" : "%d\n", fps, target);
    if (write(fd, b, n) < 0) {}
    close(fd);
}

static void pace(VkSwapchainKHR sc) {
    int fps = -1, auto_seen = 0; int64_t target = 0;
    pthread_mutex_lock(&lock_);
    int64_t t = now();
    reread(t);
    last_present = t;
    Chain *c = &chains[0];
    for (int i = 0; i < 16; i++) {
        if (chains[i].sc == sc && chains[i].seen) { c = &chains[i]; break; }
        if (chains[i].seen < c->seen) c = &chains[i];
    }
    if (c->sc != sc || !c->seen) *c = (Chain){ .sc = sc, .start = t };
    c->seen = t; c->frames++;
    if (t - c->start >= 2 * NS) {
        fps = (int)((c->frames * NS + (t - c->start) / 2) / (t - c->start));
        c->frames = 0; c->start = t;
        measured_fps = fps;
        // second number: rate chosen by the auto mode, -1 if the battery can't be read
        if (auto_on) auto_seen = auto_readable ? limit : -1;
    }
    if (limit > 0) {
        int64_t period = NS / limit;
        // Steady pace; after a slowdown, start again from now.
        target = c->next_time + period;
        if (target < t || target > t + period) target = target < t ? t : t + period;
        c->next_time = target;
    } else c->next_time = 0;
    pthread_mutex_unlock(&lock_);
    if (fps >= 0) report(fps, auto_seen);
    if (target > t) {
        struct timespec ts = { target / NS, target % NS };
        while (clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &ts, NULL) == EINTR) {}
    }
}

static VKAPI_ATTR VkResult VKAPI_CALL l_Present(VkQueue q, const VkPresentInfoKHR *info) {
    PFN_vkQueuePresentKHR next = NULL;
    pthread_mutex_lock(&lock_);
    for (Dev *d = devs; d; d = d->next_) if (d->key == KEY(q)) { next = d->present; break; }
    pthread_mutex_unlock(&lock_);
    if (!next) return VK_ERROR_DEVICE_LOST;
    if (info->swapchainCount) pace(info->pSwapchains[0]);
    return next(q, info);
}

static VKAPI_ATTR VkResult VKAPI_CALL l_CreateInstance(const VkInstanceCreateInfo *ci, const VkAllocationCallbacks *a, VkInstance *out) {
    VkLayerInstanceCreateInfo *li = (void *)ci->pNext;
    while (li && !(li->sType == VK_STRUCTURE_TYPE_LOADER_INSTANCE_CREATE_INFO && li->function == VK_LAYER_LINK_INFO)) li = (void *)li->pNext;
    if (!li) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr gipa = li->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    li->u.pLayerInfo = li->u.pLayerInfo->pNext;
    PFN_vkCreateInstance create = (PFN_vkCreateInstance)gipa(NULL, "vkCreateInstance");
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    Inst *i = malloc(sizeof *i);
    if (!i) return VK_ERROR_OUT_OF_HOST_MEMORY;
    VkResult r = create(ci, a, out);
    if (r != VK_SUCCESS) { free(i); return r; }
    pthread_mutex_lock(&lock_);
    *i = (Inst){ KEY(*out), *out, gipa, insts }; insts = i;
    pthread_mutex_unlock(&lock_);
    return r;
}

static Inst *inst(void *key) {
    pthread_mutex_lock(&lock_);
    Inst *i = insts; while (i && i->key != key) i = i->next_;
    pthread_mutex_unlock(&lock_);
    return i;
}

static VKAPI_ATTR void VKAPI_CALL l_DestroyInstance(VkInstance h, const VkAllocationCallbacks *a) {
    if (!h) return;
    Inst *i = NULL; void *key = KEY(h);
    pthread_mutex_lock(&lock_);
    for (Inst **p = &insts; *p; p = &(*p)->next_) if ((*p)->key == key) { i = *p; *p = i->next_; break; }
    pthread_mutex_unlock(&lock_);
    if (!i) return;
    PFN_vkDestroyInstance f = (PFN_vkDestroyInstance)i->gipa(h, "vkDestroyInstance");
    if (f) f(h, a);
    free(i);
}

static VKAPI_ATTR VkResult VKAPI_CALL l_CreateDevice(VkPhysicalDevice pd, const VkDeviceCreateInfo *ci, const VkAllocationCallbacks *a, VkDevice *out) {
    VkLayerDeviceCreateInfo *li = (void *)ci->pNext;
    while (li && !(li->sType == VK_STRUCTURE_TYPE_LOADER_DEVICE_CREATE_INFO && li->function == VK_LAYER_LINK_INFO)) li = (void *)li->pNext;
    Inst *i = inst(KEY(pd));
    if (!li || !i) return VK_ERROR_INITIALIZATION_FAILED;
    PFN_vkGetInstanceProcAddr gipa = li->u.pLayerInfo->pfnNextGetInstanceProcAddr;
    PFN_vkGetDeviceProcAddr gdpa = li->u.pLayerInfo->pfnNextGetDeviceProcAddr;
    li->u.pLayerInfo = li->u.pLayerInfo->pNext;
    PFN_vkCreateDevice create = (PFN_vkCreateDevice)gipa(i->h, "vkCreateDevice");
    if (!create) return VK_ERROR_INITIALIZATION_FAILED;
    Dev *d = malloc(sizeof *d);
    if (!d) return VK_ERROR_OUT_OF_HOST_MEMORY;
    VkResult r = create(pd, ci, a, out);
    if (r != VK_SUCCESS) { free(d); return r; }
    *d = (Dev){ KEY(*out), gdpa, (PFN_vkQueuePresentKHR)gdpa(*out, "vkQueuePresentKHR"), NULL };
    pthread_mutex_lock(&lock_);
    d->next_ = devs; devs = d;
    pthread_mutex_unlock(&lock_);
    return r;
}

static VKAPI_ATTR void VKAPI_CALL l_DestroyDevice(VkDevice h, const VkAllocationCallbacks *a) {
    if (!h) return;
    Dev *d = NULL; void *key = KEY(h);
    pthread_mutex_lock(&lock_);
    for (Dev **p = &devs; *p; p = &(*p)->next_) if ((*p)->key == key) { d = *p; *p = d->next_; break; }
    pthread_mutex_unlock(&lock_);
    if (!d) return;
    PFN_vkDestroyDevice f = (PFN_vkDestroyDevice)d->gdpa(h, "vkDestroyDevice");
    if (f) f(h, a);
    free(d);
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL l_GDPA(VkDevice h, const char *n) {
    Dev *d;
    if (!strcmp(n, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)l_GDPA;
    if (!strcmp(n, "vkDestroyDevice")) return (PFN_vkVoidFunction)l_DestroyDevice;
    pthread_mutex_lock(&lock_);
    for (d = devs; d && d->key != KEY(h); d = d->next_) {}
    pthread_mutex_unlock(&lock_);
    if (!d) return NULL;
    if (!strcmp(n, "vkQueuePresentKHR")) return d->present ? (PFN_vkVoidFunction)l_Present : NULL;
    return d->gdpa(h, n);
}

static VKAPI_ATTR PFN_vkVoidFunction VKAPI_CALL l_GIPA(VkInstance h, const char *n) {
    if (!strcmp(n, "vkGetInstanceProcAddr")) return (PFN_vkVoidFunction)l_GIPA;
    if (!strcmp(n, "vkCreateInstance")) return (PFN_vkVoidFunction)l_CreateInstance;
    if (!h) return NULL;
    if (!strcmp(n, "vkDestroyInstance")) return (PFN_vkVoidFunction)l_DestroyInstance;
    if (!strcmp(n, "vkCreateDevice")) return (PFN_vkVoidFunction)l_CreateDevice;
    if (!strcmp(n, "vkGetDeviceProcAddr")) return (PFN_vkVoidFunction)l_GDPA;
    if (!strcmp(n, "vkDestroyDevice")) return (PFN_vkVoidFunction)l_DestroyDevice;
    Inst *i = inst(KEY(h));
    PFN_vkVoidFunction f = i ? i->gipa(h, n) : NULL;
    if (f && !strcmp(n, "vkQueuePresentKHR")) return (PFN_vkVoidFunction)l_Present;
    return f;
}

EXPORT VKAPI_ATTR VkResult VKAPI_CALL vkNegotiateLoaderLayerInterfaceVersion(VkNegotiateLayerInterface *v) {
    if (v->loaderLayerInterfaceVersion < 2) return VK_ERROR_INITIALIZATION_FAILED;
    v->loaderLayerInterfaceVersion = 2;
    v->pfnGetInstanceProcAddr = l_GIPA;
    v->pfnGetDeviceProcAddr = l_GDPA;
    v->pfnGetPhysicalDeviceProcAddr = NULL;
    return VK_SUCCESS;
}
