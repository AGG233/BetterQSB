use std::sync::Arc;
use purevox_denoise_rust::{Denoiser, StreamCache};
use realfft::{ComplexToReal, RealFftPlanner, RealToComplex};
use rustfft::num_complex::Complex32;

const N_FFT: usize = 960;
const HOP: usize = 480;
const BINS: usize = N_FFT / 2 + 1;

static META_JSON: &str = include_str!("../../purevox_denoise_rust/models/purevox_denoise_202611f/meta.json");
static WEIGHTS_BYTES: &[u8] = include_bytes!("../../purevox_denoise_rust/models/purevox_denoise_202611f/weights.safetensors");

pub struct PureVoxState {
    model: Denoiser,
    cache: StreamCache,
    r2c: Arc<dyn RealToComplex<f32>>,
    c2r: Arc<dyn ComplexToReal<f32>>,
    win: [f32; N_FFT],
    wsum: [f32; HOP],
    in_buf: [f32; N_FFT],
    ola_prev: [f32; HOP],
    fft_time: [f32; N_FFT],
    fft_freq: [Complex32; BINS],
    spec_in: [f32; 2 * BINS],
    scratch_r2c: Vec<Complex32>,
    scratch_c2r: Vec<Complex32>,
}

impl PureVoxState {
    fn new() -> Option<Self> {
        let model = Denoiser::from_bytes(META_JSON, WEIGHTS_BYTES).ok()?;
        let cache = StreamCache::zeros(&model.meta);
        let mut planner = RealFftPlanner::<f32>::new();
        let r2c = planner.plan_fft_forward(N_FFT);
        let c2r = planner.plan_fft_inverse(N_FFT);
        let scratch_r2c = r2c.make_scratch_vec();
        let scratch_c2r = c2r.make_scratch_vec();

        let mut win = [0.0f32; N_FFT];
        for i in 0..N_FFT {
            win[i] = 0.5 - 0.5 * (2.0 * std::f32::consts::PI * i as f32 / N_FFT as f32).cos();
        }
        let mut wsum = [0.0f32; HOP];
        for i in 0..HOP {
            let s = win[i] * win[i] + win[i + HOP] * win[i + HOP];
            wsum[i] = if s > 1e-8 { 1.0 / s } else { 1.0 };
        }

        Some(Self {
            model,
            cache,
            r2c,
            c2r,
            win,
            wsum,
            in_buf: [0.0; N_FFT],
            ola_prev: [0.0; HOP],
            fft_time: [0.0; N_FFT],
            fft_freq: [Complex32::new(0.0, 0.0); BINS],
            spec_in: [0.0; 2 * BINS],
            scratch_r2c,
            scratch_c2r,
        })
    }

    fn reset(&mut self) {
        self.cache = StreamCache::zeros(&self.model.meta);
        self.in_buf.fill(0.0);
        self.ola_prev.fill(0.0);
    }

    fn process(&mut self, input: &[f32; HOP], output: &mut [f32; HOP]) {
        self.in_buf.copy_within(HOP..N_FFT, 0);
        self.in_buf[HOP..N_FFT].copy_from_slice(input);

        for i in 0..N_FFT {
            self.fft_time[i] = self.in_buf[i] * self.win[i];
        }

        if self.r2c.process_with_scratch(&mut self.fft_time, &mut self.fft_freq, &mut self.scratch_r2c).is_err() {
            output.copy_from_slice(input);
            return;
        }

        for b in 0..BINS {
            self.spec_in[b] = self.fft_freq[b].re;
            self.spec_in[BINS + b] = self.fft_freq[b].im;
        }

        let spec_out = self.model.stream_hop(&self.spec_in, &mut self.cache, None);

        for b in 0..BINS {
            self.fft_freq[b] = Complex32::new(spec_out[b], spec_out[BINS + b]);
        }
        self.fft_freq[0].im = 0.0;
        self.fft_freq[BINS - 1].im = 0.0;

        if self.c2r.process_with_scratch(&mut self.fft_freq, &mut self.fft_time, &mut self.scratch_c2r).is_err() {
            output.copy_from_slice(input);
            return;
        }

        let inv_n = 1.0 / (N_FFT as f32);
        for i in 0..HOP {
            let cur = self.fft_time[i] * inv_n * self.win[i];
            let sample = (self.ola_prev[i] + cur) * self.wsum[i];
            output[i] = if sample.is_finite() { sample } else { 0.0 };
            self.ola_prev[i] = self.fft_time[i + HOP] * inv_n * self.win[i + HOP];
        }
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn purevox_get_frame_size() -> i32 {
    HOP as i32
}

#[unsafe(no_mangle)]
pub extern "C" fn purevox_create() -> *mut PureVoxState {
    match PureVoxState::new() {
        Some(st) => Box::into_raw(Box::new(st)),
        None => std::ptr::null_mut(),
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn purevox_reset(st: *mut PureVoxState) {
    if !st.is_null() {
        unsafe { (*st).reset(); }
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn purevox_process_frame(
    st: *mut PureVoxState,
    out_ptr: *mut f32,
    in_ptr: *const f32,
) -> i32 {
    if st.is_null() || out_ptr.is_null() || in_ptr.is_null() {
        return -1;
    }
    unsafe {
        let state = &mut *st;
        let inp = &*(in_ptr as *const [f32; HOP]);
        let out = &mut *(out_ptr as *mut [f32; HOP]);
        state.process(inp, out);
    }
    0
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn purevox_destroy(st: *mut PureVoxState) {
    if !st.is_null() {
        unsafe { drop(Box::from_raw(st)); }
    }
}
