// LD_PRELOAD shim: emulate AF_INET6 sockets on kernels without IPv6 by
// creating AF_INET sockets and translating v4-mapped sockaddr_in6 <-> sockaddr_in.
#define _GNU_SOURCE
#include <dlfcn.h>
#include <errno.h>
#include <netinet/in.h>
#include <string.h>
#include <sys/socket.h>
#include <sys/uio.h>

#define MAXFD 65536
static unsigned char conv[MAXFD];
#define IS(fd) ((fd) >= 0 && (fd) < MAXFD && conv[fd])
#define REAL(name) static __typeof__(name) *real_##name; if (!real_##name) real_##name = dlsym(RTLD_NEXT, #name)

static int to4(const struct sockaddr *in, socklen_t len, struct sockaddr_in *out) {
    if (!in || in->sa_family != AF_INET6 || len < sizeof(struct sockaddr_in6)) return 0;
    const struct sockaddr_in6 *s6 = (const void *)in;
    const unsigned char *a = s6->sin6_addr.s6_addr;
    memset(out, 0, sizeof *out);
    out->sin_family = AF_INET;
    out->sin_port = s6->sin6_port;
    static const unsigned char pre[12] = {0,0,0,0,0,0,0,0,0,0,0xff,0xff};
    static const unsigned char zero[16] = {0};
    if (!memcmp(a, pre, 12)) memcpy(&out->sin_addr, a + 12, 4);
    else if (!memcmp(a, zero, 16)) out->sin_addr.s_addr = htonl(INADDR_ANY);
    else if (!memcmp(a, zero, 15) && a[15] == 1) out->sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    else return -1;
    return 1;
}

static void to6(struct sockaddr *buf, socklen_t *len, const struct sockaddr_in *s4) {
    struct sockaddr_in6 s6; memset(&s6, 0, sizeof s6);
    s6.sin6_family = AF_INET6;
    s6.sin6_port = s4->sin_port;
    s6.sin6_addr.s6_addr[10] = s6.sin6_addr.s6_addr[11] = 0xff;
    memcpy(&s6.sin6_addr.s6_addr[12], &s4->sin_addr, 4);
    socklen_t cap = *len;
    memcpy(buf, &s6, cap < sizeof s6 ? cap : sizeof s6);
    *len = sizeof s6;
}

int socket(int d, int t, int p) {
    REAL(socket);
    if (d == AF_INET6) {
        int fd = real_socket(AF_INET, t, p);
        if (fd >= 0 && fd < MAXFD) conv[fd] = 1;
        return fd;
    }
    int fd = real_socket(d, t, p);
    if (fd >= 0 && fd < MAXFD) conv[fd] = 0;
    return fd;
}

int close(int fd) { REAL(close); if (fd >= 0 && fd < MAXFD) conv[fd] = 0; return real_close(fd); }

#define ADDR_IN(fn, ...) \
    if (IS(fd)) { struct sockaddr_in s4; int r = to4(a, l, &s4); \
        if (r < 0) { errno = ENETUNREACH; return -1; } \
        if (r > 0) { a = (const struct sockaddr *)&s4; l = sizeof s4; } } \
    return real_##fn(__VA_ARGS__)

int bind(int fd, const struct sockaddr *a, socklen_t l) { REAL(bind); ADDR_IN(bind, fd, a, l); }
int connect(int fd, const struct sockaddr *a, socklen_t l) { REAL(connect); ADDR_IN(connect, fd, a, l); }
ssize_t sendto(int fd, const void *b, size_t n, int f, const struct sockaddr *a, socklen_t l) {
    REAL(sendto); ADDR_IN(sendto, fd, b, n, f, a, l);
}

ssize_t sendmsg(int fd, const struct msghdr *m, int f) {
    REAL(sendmsg);
    if (IS(fd) && m && m->msg_name) {
        struct sockaddr_in s4; int r = to4(m->msg_name, m->msg_namelen, &s4);
        if (r < 0) { errno = ENETUNREACH; return -1; }
        if (r > 0) { struct msghdr c = *m; c.msg_name = &s4; c.msg_namelen = sizeof s4;
            c.msg_control = NULL; c.msg_controllen = 0; return real_sendmsg(fd, &c, f); }
    }
    return real_sendmsg(fd, m, f);
}

#define ADDR_OUT(call) \
    if (!IS(fd) || !a || !l) return call; \
    struct sockaddr_in s4; socklen_t sl = sizeof s4; struct sockaddr *oa = a; socklen_t *ol = l; \
    a = (struct sockaddr *)&s4; l = &sl; \
    __typeof__(call) r = call; \
    if (r >= 0 && s4.sin_family == AF_INET) to6(oa, ol, &s4); \
    return r

ssize_t recvfrom(int fd, void *b, size_t n, int f, struct sockaddr *a, socklen_t *l) {
    REAL(recvfrom); ADDR_OUT(real_recvfrom(fd, b, n, f, a, l));
}
int getsockname(int fd, struct sockaddr *a, socklen_t *l) { REAL(getsockname); ADDR_OUT(real_getsockname(fd, a, l)); }
int getpeername(int fd, struct sockaddr *a, socklen_t *l) { REAL(getpeername); ADDR_OUT(real_getpeername(fd, a, l)); }
int accept(int fd, struct sockaddr *a, socklen_t *l) {
    REAL(accept);
    if (!IS(fd)) return real_accept(fd, a, l);
    struct sockaddr_in s4; socklen_t sl = sizeof s4;
    int r = real_accept(fd, (struct sockaddr *)&s4, &sl);
    if (r >= 0) { if (r < MAXFD) conv[r] = 1; if (a && l) to6(a, l, &s4); }
    return r;
}
int accept4(int fd, struct sockaddr *a, socklen_t *l, int fl) {
    REAL(accept4);
    if (!IS(fd)) return real_accept4(fd, a, l, fl);
    struct sockaddr_in s4; socklen_t sl = sizeof s4;
    int r = real_accept4(fd, (struct sockaddr *)&s4, &sl, fl);
    if (r >= 0) { if (r < MAXFD) conv[r] = 1; if (a && l) to6(a, l, &s4); }
    return r;
}

ssize_t recvmsg(int fd, struct msghdr *m, int f) {
    REAL(recvmsg);
    if (!IS(fd) || !m || !m->msg_name) return real_recvmsg(fd, m, f);
    struct sockaddr_in s4; void *on = m->msg_name; socklen_t ol = m->msg_namelen;
    m->msg_name = &s4; m->msg_namelen = sizeof s4;
    ssize_t r = real_recvmsg(fd, m, f);
    m->msg_name = on;
    if (r >= 0 && s4.sin_family == AF_INET) { m->msg_namelen = ol; to6(on, &m->msg_namelen, &s4); }
    else m->msg_namelen = ol;
    return r;
}

int setsockopt(int fd, int lv, int o, const void *v, socklen_t l) {
    REAL(setsockopt);
    if (IS(fd) && lv == IPPROTO_IPV6) return 0;
    return real_setsockopt(fd, lv, o, v, l);
}
int getsockopt(int fd, int lv, int o, void *v, socklen_t *l) {
    REAL(getsockopt);
    if (IS(fd) && lv == IPPROTO_IPV6) { if (v && l && *l >= sizeof(int)) { *(int *)v = 0; *l = sizeof(int); } return 0; }
    int r = real_getsockopt(fd, lv, o, v, l);
    if (r == 0 && IS(fd) && lv == SOL_SOCKET && o == SO_DOMAIN && v) *(int *)v = AF_INET6;
    return r;
}
