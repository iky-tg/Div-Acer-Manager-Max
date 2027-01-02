// Auto mode: finds the highest frame rate that does not drain the battery while plugged in.
// Runs in its own thread: reading the battery can take a few milliseconds.
// Compares the real charge (charge_now): the "Charging" status is not reliable.
static const char *base(const char *s);
#include <dirent.h>
#include <signal.h>
#ifndef SUPPLY
#define SUPPLY "/sys/class/power_supply"
#endif
#ifndef PROFILES
#define PROFILES "/sys/class/platform-profile"
#endif
#ifndef TICK_MS
#define TICK_MS 500          // one adjustment step (1 FPS) per tick
#endif
#define WINDOW 120         // ticks between two measurements: 1 minute
#define RETRY 600         // ticks before retrying a rate that drained: 5 minutes
#if defined(__x86_64__)
__asm__(".symver pthread_create,pthread_create@GLIBC_2.2.5");
#elif defined(__i386__)
__asm__(".symver pthread_create,pthread_create@GLIBC_2.1");
#endif

static char memory_path[700], profile[64];
static int auto_on, auto_min = 30, auto_max = 60, auto_loss;   // settings (under lock)
static int auto_target, auto_readable = 1, measured_fps;  // state (under lock)
static int64_t last_present;

static long read_field(const char *dir, const char *supply, const char *field, char *txt, size_t size) {
    char c[512], b[64];
    snprintf(c, sizeof c, "%s/%s/%s", dir, supply, field);
    int fd = open(c, O_RDONLY | O_CLOEXEC);
    if (fd < 0) return -1;
    ssize_t n = read(fd, b, sizeof b - 1); close(fd);
    if (n <= 0) return -1;
    b[n] = 0; b[strcspn(b, "\n")] = 0;
    if (txt) snprintf(txt, size, "%s", b);
    long v = 0;                     // no strtol: stay compatible with old glibc versions
    for (char *p = b; *p >= '0' && *p <= '9'; p++) v = v * 10 + (*p - '0');
    return v;
}

#define read_supply(a, field, t, n) read_field(SUPPLY, a, field, t, n)

// Thermal profile (quiet, balanced...), Acer's own one first; "none" if there is none.
static void read_profile(char *p, size_t size) {
    snprintf(p, size, "none");
    DIR *d = opendir(PROFILES);
    if (d) {
        for (struct dirent *e; (e = readdir(d));) {
            char n[64] = "";
            if (e->d_name[0] == '.' || read_field(PROFILES, e->d_name, "name", n, sizeof n) < 0 || !strstr(n, "acer")) continue;
            read_field(PROFILES, e->d_name, "profile", p, size);
            break;
        }
        closedir(d);
    }
    if (!strcmp(p, "none")) read_field("/sys/firmware", "acpi", "platform_profile", p, size);
    for (char *c = p; *c; c++) if (*c == '/') *c = '_';
}

// Charge in uAh (-1 if unreadable); *ac: 1 plugged in, 0 unplugged.
static long read_battery(int *ac, long *full) {
    long charge = -1; int chargers = 0, plugged = 0;
    DIR *d = opendir(SUPPLY);
    if (!d) return -1;
    for (struct dirent *e; (e = readdir(d));) {
        char type[64], scope[64] = "";
        if (e->d_name[0] == '.' || read_supply(e->d_name, "type", type, sizeof type) < 0) continue;
        read_supply(e->d_name, "scope", scope, sizeof scope);
        if (!strcmp(scope, "Device")) continue;           // mouse, gamepad...
        if (!strcmp(type, "Mains")) { chargers++; plugged |= read_supply(e->d_name, "online", NULL, 0) == 1; }
        else if (full && charge < 0 && !strcmp(type, "Battery")) {
            charge = read_supply(e->d_name, "charge_now", NULL, 0);
            *full = read_supply(e->d_name, "charge_full", NULL, 0);
            if (charge < 0) {                               // some laptops count in Wh
                charge = read_supply(e->d_name, "energy_now", NULL, 0);
                if (charge >= 0) charge /= 15;
                *full = read_supply(e->d_name, "energy_full", NULL, 0) / 15;
            }
        }
    }
    closedir(d);
    *ac = !chargers || plugged;
    return charge;
}

// Last stable rate of this game for each profile: starting point for the next time.
static int load_memory(void) {
    char f[800], b[8]; snprintf(f, sizeof f, "%s@%s", memory_path, profile);
    int v = 0, fd = open(f, O_RDONLY | O_CLOEXEC);
    ssize_t n = fd < 0 ? 0 : read(fd, b, sizeof b);
    if (fd >= 0) close(fd);
    for (ssize_t i = 0; i < n && b[i] >= '0' && b[i] <= '9' && i < 4; i++) v = v * 10 + (b[i] - '0');
    return v;
}

static void save_memory(int v) {
    char f[800], b[16]; snprintf(f, sizeof f, "%s@%s", memory_path, profile);
    int fd = open(f, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return;
    if (write(fd, b, snprintf(b, sizeof b, "%d\n", v)) < 0) {}
    close(fd);
}

// Decision log, one line per minute (starts over above 200 KB).
static void log_line(int goal, int fps, long charge, long d, int next) {
    char f[800], b[300]; struct tm h; time_t t = time(NULL);
    const char *end = strrchr(memory_path, '/');
    if (!end) return;
    snprintf(f, sizeof f, "%.*s/../auto.log", (int)(end - memory_path), memory_path);
    int fd = open(f, O_WRONLY | O_CREAT | O_APPEND | O_CLOEXEC, 0644);
    if (fd < 0) return;
    if (lseek(fd, 0, SEEK_END) > 200000 && ftruncate(fd, 0) < 0) {}
    localtime_r(&t, &h);
    int n = snprintf(b, sizeof b, "%02d:%02d:%02d %s %s limit=%d fps=%d charge=%ld change=%ld next=%d\n",
                     h.tm_hour, h.tm_min, h.tm_sec, base(memory_path), profile, goal, fps, charge, d, next);
    if (write(fd, b, n) < 0) {}
    close(fd);
}

static void *auto_thread(void *unused) {
    (void)unused;
    int goal = 0, before = 0, plugged = 1, k = 0, n = 0, ceiling = 10000, saved = 0, slow = 0;
    long ref = -1, tick = 0, blocked_until = 0, total = 0, sum = 0;
    for (;; tick++) {
        struct timespec ts = { TICK_MS / 1000, TICK_MS % 1000 * 1000000L };
        nanosleep(&ts, NULL);
        pthread_mutex_lock(&lock_);
        int active = auto_on && now() - last_present < 3 * NS;
        int low = auto_min, high = auto_max, fps = measured_fps, loss = auto_loss, target = auto_target;
        if (!auto_on) auto_target = goal = 0;               // start afresh when auto comes back
        pthread_mutex_unlock(&lock_);
        if (!active) { ref = -1; continue; }
        if (!goal) {
            read_profile(profile, sizeof profile);
            goal = load_memory(); if (!goal || goal > high) goal = high;
            if (goal < low) goal = low;
            target = goal; saved = load_memory(); ceiling = 10000; before = 0; plugged = 1; ref = -1;
        }

        if (tick % 10 == 0) {
            int s = 1; read_battery(&s, NULL);
            if (!s && plugged) { before = goal; goal = low; }  // unplugged: save energy
            if (s && !plugged && before) goal = before;
            plugged = s;
            char p[64]; read_profile(p, sizeof p);
            if (s && strcmp(p, profile)) {                    // other profile: its own rate
                snprintf(profile, sizeof profile, "%s", p);
                saved = load_memory();
                if (saved) goal = saved;
                ceiling = 10000; ref = -1;
            }
        }
        if (goal > high) goal = high;
        if (goal < low) goal = low;
        // Smooth change: 1 FPS per tick.
        int moving = target != goal;
        if (moving) target += target < goal ? 1 : -1;
        pthread_mutex_lock(&lock_);
        if (auto_on) auto_target = target;
        pthread_mutex_unlock(&lock_);
        if (moving || !plugged) { ref = -1; continue; }

        sum += fps;
        if (ref >= 0 && ++n < WINDOW) continue;
        int average = ref >= 0 ? (int)(sum / n) : fps;    // average rate over the minute
        sum = 0;
        int s; long full = 0, c = read_battery(&s, &full);
        pthread_mutex_lock(&lock_); auto_readable = c >= 0; pthread_mutex_unlock(&lock_);
        n = 0;
        if (c < 0) { ref = -1; goal = high; struct timespec p = { 5, 0 }; nanosleep(&p, NULL); continue; }
        if (ref < 0) { ref = c; k = 0; total = 0; continue; }
        long real = (c - ref) / 1000;                       // mAh gained or lost in 1 minute
        // Accepted loss, in % per hour; none below 40% of battery.
        long allowed = full > 0 && c > full / 10 * 4 ? full / 6000 * loss : 0;
        long gap = c - ref + allowed, d = gap / 1000;
        total += gap; ref = c; k++;
        if (k >= 2 && total >= -1000 && goal != saved) save_memory(saved = goal);
        int limited = average >= goal - 3;                     // is the limit what holds the game back?
        slow = limited ? 0 : slow + 1;
        int goal0 = goal;
        if (d <= -2 || total <= -2000) {                    // the battery drains
            long step = -d / 3; if (step < 1) step = 1; if (step > 5) step = 5;
            if (limited) { ceiling = goal; blocked_until = tick + RETRY; goal -= (int)step; }
            // Game slower than the limit: a loading screen passes, a heavy game lasts.
            else if (slow >= 3 && average >= low) goal = average - (int)step;
            if (goal < low) goal = low;
            if (goal == goal0) { k = 0; total = 0; }
        } else if (goal < high && limited && (d >= 4 || (k >= 3 && total >= -1000))) {
            int next = goal + (d >= 15 ? 5 : 2);            // some margin: go up a little
            if (tick < blocked_until && next >= ceiling) next = ceiling - 1;
            if (next > goal) goal = next;
        }
        log_line(goal0, average, c / 1000, real, goal);
    }
    return NULL;
}

static void start_auto(void) {       // lock held
    static int started;
    if (started) return;
    started = 1;
    sigset_t all, before; pthread_t f; pthread_attr_t a;
    sigfillset(&all); sigprocmask(SIG_SETMASK, &all, &before);
    pthread_attr_init(&a); pthread_attr_setdetachstate(&a, PTHREAD_CREATE_DETACHED);
    pthread_create(&f, &a, auto_thread, NULL);
    pthread_attr_destroy(&a); sigprocmask(SIG_SETMASK, &before, NULL);
}
