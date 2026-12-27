use core::ffi::c_int;
use core::ptr;
use core::slice;
use sonora::config::{EchoCanceller, HighPassFilter};
use sonora::{AudioProcessing, Config, StreamConfig};

pub struct Aec3Handle {
    apm: AudioProcessing,
    sample_rate: i32,
    frame_len: usize,
    render_out: Vec<f32>,
}

fn build_apm(sample_rate: i32) -> AudioProcessing {
    let stream_cfg = StreamConfig::new(sample_rate as u32, 1);
    let config = Config {
        echo_canceller: Some(EchoCanceller::default()),
        high_pass_filter: Some(HighPassFilter::default()),
        ..Default::default()
    };
    AudioProcessing::builder()
        .config(config)
        .capture_config(stream_cfg)
        .render_config(stream_cfg)
        .build()
}

#[unsafe(no_mangle)]
pub extern "C" fn aec3_create(sample_rate: c_int) -> *mut Aec3Handle {
    if sample_rate != 8000 && sample_rate != 16000 && sample_rate != 32000 && sample_rate != 48000 {
        return ptr::null_mut();
    }
    let frame_len = (sample_rate / 100) as usize;
    let handle = Box::new(Aec3Handle {
        apm: build_apm(sample_rate),
        sample_rate,
        frame_len,
        render_out: vec![0.0f32; frame_len],
    });
    Box::into_raw(handle)
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn aec3_destroy(handle: *mut Aec3Handle) {
    if !handle.is_null() {
        unsafe {
            drop(Box::from_raw(handle));
        }
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn aec3_reset(handle: *mut Aec3Handle) {
    if handle.is_null() {
        return;
    }
    let h = unsafe { &mut *handle };
    h.apm = build_apm(h.sample_rate);
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn aec3_process_16k(
    handle: *mut Aec3Handle,
    mic: *const f32,
    ref_sig: *const f32,
    out: *mut f32,
) -> c_int {
    if handle.is_null() || mic.is_null() || ref_sig.is_null() || out.is_null() {
        return -1;
    }
    let h = unsafe { &mut *handle };
    let n = h.frame_len;
    let mic_s = unsafe { slice::from_raw_parts(mic, n) };
    let ref_s = unsafe { slice::from_raw_parts(ref_sig, n) };
    let out_s = unsafe { slice::from_raw_parts_mut(out, n) };

    let r_out = &mut h.render_out[..n];
    if h.apm.process_render_f32(&[ref_s], &mut [r_out]).is_err() {
        return -2;
    }
    if h.apm.process_capture_f32(&[mic_s], &mut [out_s]).is_err() {
        return -3;
    }
    0
}
