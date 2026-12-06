//! Vendor-neutral spatial upscaling owned by VelocityFG.
//! Lanczos-2 reconstruction plus a neighbourhood clamp. Depth and motion
//! vectors are handed to the in-tree MVFG frame interpolator.
use std::ffi::c_void;
use std::sync::atomic::{AtomicU32, Ordering::Relaxed};
use std::sync::OnceLock;
use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use crate::ffx::{self, Header, Resource};
use crate::object::This;

const SHADER: &str = include_str!("velocity_sr.hlsl");
const CONSTANTS: u32 = 8;
const RING_SIZE: u32 = 64;
const DEPTH_INVERTED: u32 = 1 << 3;
const MV_JITTERED: u32 = 1 << 2;
const DISPLAY_RESOLUTION_MV: u32 = 1 << 1;

static PASS: OnceLock<Result<Pass, String>> = OnceLock::new();

#[repr(C)]
#[derive(Clone, Copy)]
struct DispatchUpscale {
    header: Header,
    command_list: *mut c_void,
    resources: [Resource; 7],
    jitter: [f32; 2],
    vectors_scale: [f32; 2],
    render: [u32; 2],
    upscale: [u32; 2],
    sharpen: u8,
    sharpness: f32,
    frame_ms: f32,
    pre_exposure: f32,
    reset: u8,
    planes: [f32; 2],
    fov: f32,
    meters: f32,
    flags: u32,
}
const _: () = {
    assert!(std::mem::size_of::<Resource>() == 0x30);
    assert!(std::mem::offset_of!(DispatchUpscale, jitter) == 0x168);
    assert!(std::mem::offset_of!(DispatchUpscale, reset) == 0x198);
    assert!(std::mem::size_of::<DispatchUpscale>() == 0x1B0);
};

pub(crate) struct Context {
    flags: u32,
    max_render: [u32; 2],
    max_upscale: [u32; 2],
}
impl Context {
    pub(crate) fn new(flags: u32, max_render: [u32; 2], max_upscale: [u32; 2]) -> Self {
        Self { flags, max_render, max_upscale }
    }
}

struct Pass {
    views: ID3D12DescriptorHeap,
    cpu: usize,
    gpu: u64,
    step: u32,
    next: AtomicU32,
    root: ID3D12RootSignature,
    pipeline: ID3D12PipelineState,
}
unsafe impl Send for Pass {}
unsafe impl Sync for Pass {}

fn pass() -> Result<&'static Pass, String> {
    if let Some(cached) = PASS.get() {
        return cached.as_ref().map_err(Clone::clone);
    }
    let host = crate::host::host().ok_or_else(|| "no host D3D12 device".to_owned())?;
    PASS.get_or_init(|| Pass::new(&host.device)).as_ref().map_err(Clone::clone)
}

pub fn prepare() -> Result<String, String> {
    let _ = pass()?;
    Ok("VelocitySR ready: in-house Lanczos-2 D3D12 spatial reconstruction".to_owned())
}
pub fn ready() -> bool {
    PASS.get().is_some_and(Result::is_ok)
}

impl Pass {
    fn new(device: &ID3D12Device) -> Result<Self, String> {
        let range = |kind, offset| D3D12_DESCRIPTOR_RANGE {
            RangeType: kind, NumDescriptors: 1, BaseShaderRegister: 0,
            RegisterSpace: 0, OffsetInDescriptorsFromTableStart: offset,
        };
        let ranges = [
            range(D3D12_DESCRIPTOR_RANGE_TYPE_SRV, 0),
            range(D3D12_DESCRIPTOR_RANGE_TYPE_UAV, 1),
        ];
        let params = [
            crate::host::root_param_constants(0, CONSTANTS),
            D3D12_ROOT_PARAMETER {
                ParameterType: D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE,
                Anonymous: D3D12_ROOT_PARAMETER_0 {
                    DescriptorTable: D3D12_ROOT_DESCRIPTOR_TABLE {
                        NumDescriptorRanges: ranges.len() as u32,
                        pDescriptorRanges: ranges.as_ptr(),
                    },
                },
                ShaderVisibility: D3D12_SHADER_VISIBILITY_ALL,
            },
        ];
        let desc = D3D12_ROOT_SIGNATURE_DESC {
            NumParameters: params.len() as u32,
            pParameters: params.as_ptr(),
            NumStaticSamplers: 0,
            pStaticSamplers: std::ptr::null(),
            Flags: D3D12_ROOT_SIGNATURE_FLAG_NONE,
        };
        let kind = D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV;
        let (root, views) = unsafe {
            let mut blob: Option<windows::Win32::Graphics::Direct3D::ID3DBlob> = None;
            D3D12SerializeRootSignature(&desc, D3D_ROOT_SIGNATURE_VERSION_1, &mut blob, None)
                .map_err(|e| format!("VelocitySR root signature ({e})"))?;
            let blob = blob.ok_or_else(|| "VelocitySR root signature returned no blob".to_owned())?;
            let bytes = std::slice::from_raw_parts(blob.GetBufferPointer().cast::<u8>(), blob.GetBufferSize());
            let root = device.CreateRootSignature(0, bytes)
                .map_err(|e| format!("VelocitySR root signature creation ({e})"))?;
            let views: ID3D12DescriptorHeap = device.CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                Type: kind, NumDescriptors: RING_SIZE * 2,
                Flags: D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE, NodeMask: 0,
            }).map_err(|e| format!("VelocitySR descriptor heap creation ({e})"))?;
            (root, views)
        };
        let code = crate::host::compile(SHADER, windows::core::s!("main"), windows::core::s!("cs_5_1"))
            .map_err(|e| format!("VelocitySR shader compilation ({e})"))?;
        let pipeline = unsafe {
            device.CreateComputePipelineState(&D3D12_COMPUTE_PIPELINE_STATE_DESC {
                pRootSignature: std::mem::transmute_copy(&root),
                CS: D3D12_SHADER_BYTECODE { pShaderBytecode: code.as_ptr().cast(), BytecodeLength: code.len() },
                ..Default::default()
            })
        }.map_err(|e| format!("VelocitySR pipeline creation ({e})"))?;
        Ok(Self {
            cpu: unsafe { views.GetCPUDescriptorHandleForHeapStart().ptr },
            gpu: unsafe { views.GetGPUDescriptorHandleForHeapStart().ptr },
            step: unsafe { device.GetDescriptorHandleIncrementSize(kind) },
            views, next: AtomicU32::new(0), root, pipeline,
        })
    }
}

fn srv_format(format: DXGI_FORMAT) -> DXGI_FORMAT {
    match format {
        DXGI_FORMAT_R8G8B8A8_TYPELESS => DXGI_FORMAT_R8G8B8A8_UNORM,
        DXGI_FORMAT_B8G8R8A8_TYPELESS => DXGI_FORMAT_B8G8R8A8_UNORM,
        DXGI_FORMAT_R16G16B16A16_TYPELESS => DXGI_FORMAT_R16G16B16A16_FLOAT,
        DXGI_FORMAT_R16G16_TYPELESS => DXGI_FORMAT_R16G16_FLOAT,
        DXGI_FORMAT_R32_TYPELESS | DXGI_FORMAT_D32_FLOAT => DXGI_FORMAT_R32_FLOAT,
        DXGI_FORMAT_R32G32_TYPELESS => DXGI_FORMAT_R32G32_FLOAT,
        DXGI_FORMAT_R32G32B32A32_TYPELESS => DXGI_FORMAT_R32G32B32A32_FLOAT,
        DXGI_FORMAT_R10G10B10A2_TYPELESS => DXGI_FORMAT_R10G10B10A2_UNORM,
        other => other,
    }
}
fn uav_format(format: DXGI_FORMAT) -> DXGI_FORMAT {
    match format {
        DXGI_FORMAT_R8G8B8A8_UNORM_SRGB => DXGI_FORMAT_R8G8B8A8_UNORM,
        DXGI_FORMAT_B8G8R8A8_UNORM_SRGB => DXGI_FORMAT_B8G8R8A8_UNORM,
        DXGI_FORMAT_R8G8B8A8_TYPELESS => DXGI_FORMAT_R8G8B8A8_UNORM,
        DXGI_FORMAT_B8G8R8A8_TYPELESS => DXGI_FORMAT_B8G8R8A8_UNORM,
        DXGI_FORMAT_R16G16B16A16_TYPELESS => DXGI_FORMAT_R16G16B16A16_FLOAT,
        DXGI_FORMAT_R10G10B10A2_TYPELESS => DXGI_FORMAT_R10G10B10A2_UNORM,
        other => other,
    }
}
fn supported(device: &ID3D12Device, format: DXGI_FORMAT, store: bool) -> bool {
    let mut support = D3D12_FEATURE_DATA_FORMAT_SUPPORT { Format: format, ..Default::default() };
    if unsafe {
        device.CheckFeatureSupport(
            D3D12_FEATURE_FORMAT_SUPPORT,
            (&raw mut support).cast(),
            std::mem::size_of_val(&support) as u32,
        )
    }.is_err() { return false; }
    let sample = support.Support1.0 & D3D12_FORMAT_SUPPORT1_SHADER_SAMPLE.0 != 0;
    if !store { return sample; }
    sample
        && support.Support1.0 & D3D12_FORMAT_SUPPORT1_TYPED_UNORDERED_ACCESS_VIEW.0 != 0
        && support.Support2.0 & D3D12_FORMAT_SUPPORT2_UAV_TYPED_STORE.0 != 0
}

pub(crate) fn dispatch(context: &Context, desc: *const u8, title_list: This) -> u32 {
    let pass = match pass() {
        Ok(p) => p,
        Err(why) => { tracing::error!("VelocitySR not ready: {why}"); return ffx::ERROR; }
    };
    let title = unsafe { desc.cast::<DispatchUpscale>().read_unaligned() };
    let color = title.resources[0].resource as This;
    let depth = title.resources[1].resource as This;
    let vectors = title.resources[2].resource as This;
    let output = title.resources[6].resource as This;
    let render = title.render;
    let upscale = title.upscale;
    if color.is_null() || depth.is_null() || vectors.is_null() || output.is_null()
        || render.contains(&0) || upscale.contains(&0) { return ffx::ERROR; }
    if (context.max_render[0] != 0 && render[0] > context.max_render[0])
        || (context.max_render[1] != 0 && render[1] > context.max_render[1])
        || (context.max_upscale[0] != 0 && upscale[0] > context.max_upscale[0])
        || (context.max_upscale[1] != 0 && upscale[1] > context.max_upscale[1]) {
        tracing::warn!("VelocitySR dispatch exceeded the context's size limits");
        return ffx::ERROR;
    }

    let mut result = ffx::ERROR;
    let mut found_list = false;
    crate::list::with_state(title_list, |list, state| {
        found_list = true;
        let Some(source) = crate::dlss::input_resource(list, color) else { return; };
        let Some(_depth_resource) = crate::dlss::input_resource(list, depth) else { return; };
        let Some(_vectors_resource) = crate::dlss::input_resource(list, vectors) else { return; };
        let Some(target) = crate::dlss::output_resource(list, output) else { return; };
        let Some(host) = crate::host::host() else { return; };
        let (sd, td) = unsafe { (source.GetDesc(), target.GetDesc()) };
        if sd.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D
            || td.Dimension != D3D12_RESOURCE_DIMENSION_TEXTURE2D
            || sd.SampleDesc.Count != 1 || td.SampleDesc.Count != 1
            || sd.Width < u64::from(render[0]) || sd.Height < render[1]
            || td.Width != u64::from(upscale[0]) || td.Height != upscale[1] {
            tracing::warn!("VelocitySR received an unsupported texture dimension or size");
            return;
        }
        let source_format = srv_format(sd.Format);
        let target_format = uav_format(td.Format);
        if !supported(&host.device, source_format, false)
            || !supported(&host.device, target_format, true)
            || td.Flags.0 & D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS.0 == 0 {
            tracing::warn!(
                input_format = sd.Format.0, output_format = td.Format.0,
                "VelocitySR texture format lacks the required shader read/write support"
            );
            return;
        }
        let slot = pass.next.fetch_add(1, Relaxed) % RING_SIZE;
        let base = slot * 2;
        let cpu = |n: u32| D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: pass.cpu + ((base + n) * pass.step) as usize,
        };
        let read = D3D12_SHADER_RESOURCE_VIEW_DESC {
            Format: source_format, ViewDimension: D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping: D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
            Anonymous: D3D12_SHADER_RESOURCE_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_SRV { MostDetailedMip: 0, MipLevels: 1, ..Default::default() },
            },
        };
        let write = D3D12_UNORDERED_ACCESS_VIEW_DESC {
            Format: target_format, ViewDimension: D3D12_UAV_DIMENSION_TEXTURE2D,
            Anonymous: D3D12_UNORDERED_ACCESS_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_UAV { MipSlice: 0, PlaneSlice: 0 },
            },
        };
        let constants = [
            render[0], render[1], upscale[0], upscale[1],
            title.jitter[0].to_bits(), title.jitter[1].to_bits(),
            u32::from(matches!(td.Format, DXGI_FORMAT_R8G8B8A8_UNORM_SRGB | DXGI_FORMAT_B8G8R8A8_UNORM_SRGB)),
            0,
        ];
        unsafe {
            host.device.CreateShaderResourceView(source, Some(&read), cpu(0));
            host.device.CreateUnorderedAccessView(target, None::<&ID3D12Resource>, Some(&write), cpu(1));
            list.list.SetDescriptorHeaps(&[Some(pass.views.clone())]);
            list.list.SetComputeRootSignature(&pass.root);
            list.list.SetPipelineState(&pass.pipeline);
            list.list.SetComputeRoot32BitConstants(0, CONSTANTS, constants.as_ptr().cast(), 0);
            list.list.SetComputeRootDescriptorTable(1, D3D12_GPU_DESCRIPTOR_HANDLE {
                ptr: pass.gpu + u64::from(base * pass.step),
            });
            list.list.Dispatch(upscale[0].div_ceil(8), upscale[1].div_ceil(8), 1);
        }
        state.after_foreign(list);
        crate::dlssfg::dispatched(
            list, title_list,
            &crate::dlssfg::Dispatched {
                depth, vectors, render, upscale,
                vectors_scale: title.vectors_scale,
                jitter: title.jitter,
                reset: title.reset != 0,
                planes: title.planes,
                fov: title.fov,
                depth_inverted: context.flags & DEPTH_INVERTED != 0,
                vectors_jittered: context.flags & MV_JITTERED != 0,
                vectors_at_output: context.flags & DISPLAY_RESOLUTION_MV != 0,
            },
        );
        result = ffx::OK;
    });
    if !found_list { tracing::warn!("VelocitySR could not resolve the title's command list"); }
    result
}


#[cfg(test)]
mod tests {
    #[test]
    fn shader_compiles_with_the_windows_d3d_compiler() {
        let bytecode = crate::host::compile(
            super::SHADER,
            windows::core::s!("main"),
            windows::core::s!("cs_5_1"),
        );
        assert!(bytecode.is_ok(), "VelocitySR HLSL did not compile: {bytecode:?}");
    }
}
