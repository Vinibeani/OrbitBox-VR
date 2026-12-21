#ifndef ORBITBOX_UTILS_H
#define ORBITBOX_UTILS_H

#include "alvr_client_core.h"
#include <GLES3/gl3.h>
#include <cstdarg>
#include <cstdio>

#define error(...) pvrLog(ALVR_LOG_LEVEL_ERROR, __func__, __VA_ARGS__)
#define info(...)  pvrLog(ALVR_LOG_LEVEL_INFO, __func__, __VA_ARGS__)

__attribute__((format(printf, 3, 4))) inline void
pvrLog(AlvrLogLevel level, const char *function, const char *format, ...) {
    char buf[1024];
    int used = snprintf(buf, sizeof(buf), "%s(): ", function);
    va_list args;
    va_start(args, format);
    vsnprintf(buf + used, sizeof(buf) - used, format, args);
    va_end(args);

    // Goes to logcat and, while streaming, to the PC panel.
    alvr_log(level, buf);
}

// Logs instead of aborting: a GL error on one frame is not worth killing the session for.
inline void logGlErrors(const char *file, int line) {
    GLenum e;
    for (int n = 0; n < 16 && (e = glGetError()) != GL_NO_ERROR; n++)
        error("GL error 0x%x at %s:%d", e, file, line);
}

#define GL(func)                                                                                   \
    func;                                                                                          \
    logGlErrors(__FILE_NAME__, __LINE__)

#endif   // ORBITBOX_UTILS_H
