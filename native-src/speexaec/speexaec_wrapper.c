#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "speex/speex_echo.h"
#include "speex/speex_preprocess.h"

#define API __declspec(dllexport)

typedef struct {
    SpeexEchoState *echo;
    SpeexPreprocessState *prep;
    int frame_size;
    spx_int16_t *mic_i16;
    spx_int16_t *ref_i16;
    spx_int16_t *out_i16;
} SpeexAecCtx;

static spx_int16_t clamp_to_i16(float x) {
    if (!isfinite(x)) return 0;
    float v = x * 32767.0f;
    if (v > 32767.0f) return 32767;
    if (v < -32768.0f) return -32768;
    return (spx_int16_t)lrintf(v);
}

API void *speexaec_create(int frame_size, int filter_length, int sample_rate) {
    if (frame_size <= 0 || filter_length <= 0 || sample_rate <= 0) return NULL;
    SpeexAecCtx *ctx = (SpeexAecCtx *)calloc(1, sizeof(SpeexAecCtx));
    if (!ctx) return NULL;
    ctx->frame_size = frame_size;
    ctx->mic_i16 = (spx_int16_t *)calloc((size_t)frame_size, sizeof(spx_int16_t));
    ctx->ref_i16 = (spx_int16_t *)calloc((size_t)frame_size, sizeof(spx_int16_t));
    ctx->out_i16 = (spx_int16_t *)calloc((size_t)frame_size, sizeof(spx_int16_t));
    ctx->echo = speex_echo_state_init(frame_size, filter_length);
    ctx->prep = speex_preprocess_state_init(frame_size, sample_rate);
    if (!ctx->mic_i16 || !ctx->ref_i16 || !ctx->out_i16 || !ctx->echo || !ctx->prep) {
        if (ctx->echo) speex_echo_state_destroy(ctx->echo);
        if (ctx->prep) speex_preprocess_state_destroy(ctx->prep);
        free(ctx->mic_i16); free(ctx->ref_i16); free(ctx->out_i16);
        free(ctx);
        return NULL;
    }
    int sr = sample_rate;
    speex_echo_ctl(ctx->echo, SPEEX_ECHO_SET_SAMPLING_RATE, &sr);
    int zero = 0;
    int eco_sup = -40;
    int eco_sup_active = -20;
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_DENOISE, &zero);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_AGC, &zero);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_VAD, &zero);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_DEREVERB, &zero);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_ECHO_STATE, ctx->echo);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_ECHO_SUPPRESS, &eco_sup);
    speex_preprocess_ctl(ctx->prep, SPEEX_PREPROCESS_SET_ECHO_SUPPRESS_ACTIVE, &eco_sup_active);
    return ctx;
}

API void speexaec_destroy(void *handle) {
    SpeexAecCtx *ctx = (SpeexAecCtx *)handle;
    if (!ctx) return;
    if (ctx->prep) speex_preprocess_state_destroy(ctx->prep);
    if (ctx->echo) speex_echo_state_destroy(ctx->echo);
    free(ctx->mic_i16);
    free(ctx->ref_i16);
    free(ctx->out_i16);
    free(ctx);
}

API void speexaec_reset(void *handle) {
    SpeexAecCtx *ctx = (SpeexAecCtx *)handle;
    if (!ctx || !ctx->echo) return;
    speex_echo_state_reset(ctx->echo);
}

API int speexaec_process(void *handle, const float *mic, const float *ref, float *out) {
    SpeexAecCtx *ctx = (SpeexAecCtx *)handle;
    if (!ctx || !mic || !ref || !out) return -1;
    int n = ctx->frame_size;
    for (int i = 0; i < n; i++) {
        ctx->mic_i16[i] = clamp_to_i16(mic[i]);
        ctx->ref_i16[i] = clamp_to_i16(ref[i]);
    }
    speex_echo_cancellation(ctx->echo, ctx->mic_i16, ctx->ref_i16, ctx->out_i16);
    speex_preprocess_run(ctx->prep, ctx->out_i16);
    const float inv = 1.0f / 32768.0f;
    for (int i = 0; i < n; i++) {
        out[i] = (float)ctx->out_i16[i] * inv;
    }
    return 0;
}
