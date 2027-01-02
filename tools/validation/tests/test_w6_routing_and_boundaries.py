"""Unit and fixture-graph tests for DX2 Wave 6 (Step 3.2 & 3.4) routing, feature parsing, and boundaries."""

import copy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import acceptance
import boundaries
import changes
import choice
import graph
import planner
import results
import runner

ROOT = Path(__file__).resolve().parents[3]


def _mem_tree(files):
    encoded = {p: c.encode("utf-8") if isinstance(c, str) else c for p, c in files.items()}
    return graph.Tree(frozenset(encoded), lambda ps: {p: encoded[p] for p in ps})


def _w6_fixture_world():
    """Minimal self-contained W6 workspace + managed solution exercising all Step 3.2 & 3.4 routes."""
    csproj = lambda *refs: (
        '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>'
        + "".join(f'<ProjectReference Include="{r}" />' for r in refs)
        + "</ItemGroup></Project>\n"
    )
    csproj_tfm = lambda tfm, *refs: (
        f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{tfm}</TargetFramework></PropertyGroup>'
        "<ItemGroup>" + "".join(f'<ProjectReference Include="{r}" />' for r in refs) + "</ItemGroup></Project>\n"
    )
    files = {
        "App.slnx": (
            "<Solution>"
            '<Project Path="src/Ravia/Ravia.csproj" />'
            '<Project Path="src/Ravia.Gpu/Ravia.Gpu.csproj" />'
            '<Project Path="src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj" />'
            '<Project Path="src/Ravia.Host.iOS/Ravia.Host.iOS.csproj" />'
            '<Project Path="src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj" />'
            '<Project Path="src/Ravia.Maps/Ravia.Maps.csproj" />'
            '<Project Path="src/Ravia.MapLibre/Ravia.MapLibre.csproj" />'
            '<Project Path="src/Ravia.Web/Ravia.Web.csproj" />'
            '<Project Path="src/Ravia.WebGpu/Ravia.WebGpu.csproj" />'
            '<Project Path="src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj" />'
            '<Project Path="src/Ravia.Three/Ravia.Three.csproj" />'
            '<Project Path="tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj" />'
            '<Project Path="tests/Ravia.Tests/Ravia.Tests.csproj" />'
            '<Project Path="tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj" />'
            '<Project Path="tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj" />'
            '<Project Path="tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj" />'
            '<Project Path="tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj" />'
            '<Project Path="tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj" />'
            '<Project Path="tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj" />'
            "</Solution>\n"
        ),
        "Makefile": (
            "NATIVE_LAYER_CRATES := ravia_frame ravia_geometry ravia_layout ravia_paint ravia_images ravia_text ravia_gpu ravia_three ravia_software\n"
            "test-native-layer/ravia_frame|test-native-layer/ravia_geometry|test-native-layer/ravia_layout|"
            "test-native-layer/ravia_paint|test-native-layer/ravia_images|test-native-layer/ravia_text|"
            "test-native-layer/ravia_gpu|test-native-layer/ravia_three|test-native-layer/ravia_software) ;;\n"
        ),
        "native/Cargo.toml": (
            '[workspace]\nmembers = ["ravia_frame", "ravia_geometry", "ravia_gpu", "ravia_images", '
            '"ravia_layout", "ravia_native", "ravia_paint", "ravia_software", "ravia_text", "ravia_three"]\n'
        ),
        "native/ravia_geometry/Cargo.toml": '[package]\nname = "ravia_geometry"\nversion = "0.1.0"\n',
        "native/ravia_geometry/src/lib.rs": "pub mod overlay;\npub mod snap;\npub struct LayoutBox;\n",
        "native/ravia_geometry/src/overlay.rs": (
            "pub const PLACEMENT_BOTTOM_START: u8 = 1;\n"
            "pub fn place_overlay_box(x: f32) -> f32 { let y = x + 1.0; y }\n"
        ),
        "native/ravia_geometry/src/snap.rs": (
            "pub struct PhysicalRect { pub x: f32 }\n"
            "pub fn snap_edge(c: f32, s: f32) -> f32 { (c * s).round() }\n"
            "pub fn snap_rect(x: f32, s: f32) -> PhysicalRect { PhysicalRect { x: snap_edge(x, s) } }\n"
        ),
        "native/ravia_frame/Cargo.toml": (
            '[package]\nname = "ravia_frame"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_geometry = { path = "../ravia_geometry" }\n'
        ),
        "native/ravia_frame/src/lib.rs": "pub mod abi;\npub mod abi_validate;\npub mod direction;\n",
        "native/ravia_frame/src/abi.rs": "pub const MAX_NODES: usize = 4096;\n",
        "native/ravia_frame/src/abi_validate.rs": "pub fn validate(n: usize) -> bool { n <= 4096 }\n",
        "native/ravia_frame/src/direction.rs": "pub fn resolve_node_rtl(parent_rtl: bool) -> bool { let r = parent_rtl; r }\n",
        "native/ravia_layout/Cargo.toml": (
            '[package]\nname = "ravia_layout"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
        ),
        "native/ravia_layout/src/lib.rs": "pub fn solve() {}\n",
        "native/ravia_paint/Cargo.toml": (
            '[package]\nname = "ravia_paint"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
            'tiny-skia = "0.12"\n'
        ),
        "native/ravia_paint/src/lib.rs": "pub mod paint_common;\npub mod transform;\n",
        "native/ravia_paint/src/paint_common.rs": "pub fn resolve_border(w: f32) -> f32 { let v = w.max(0.0); v }\n",
        "native/ravia_paint/src/transform.rs": (
            "pub struct Transform2D { pub a: f32 }\n"
            "impl Transform2D {\n"
            "    pub fn scale_x(self) -> f32 { let s = self.a.abs(); s }\n"
            "}\n"
        ),
        "native/ravia_images/Cargo.toml": (
            '[package]\nname = "ravia_images"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
        ),
        "native/ravia_images/src/lib.rs": "pub fn decode() {}\n",
        "native/ravia_text/Cargo.toml": (
            '[package]\nname = "ravia_text"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
        ),
        "native/ravia_text/src/lib.rs": "pub fn shape() {}\n",
        "native/ravia_three/Cargo.toml": (
            '[package]\nname = "ravia_three"\nversion = "0.1.0"\n'
            '[features]\ndefault = ["basisu"]\nbasisu = []\n'
        ),
        "native/ravia_three/src/lib.rs": "pub mod scene;\npub fn render_3d() {}\n",
        "native/ravia_three/src/scene.rs": "pub fn sort_scene(n: usize) -> usize { let k = n; k }\n",
        "native/ravia_software/Cargo.toml": (
            '[package]\nname = "ravia_software"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
            'ravia_paint = { path = "../ravia_paint" }\nravia_images = { path = "../ravia_images" }\n'
            'ravia_text = { path = "../ravia_text" }\ntiny-skia = "0.12"\n'
        ),
        "native/ravia_software/src/lib.rs": "pub mod damage;\n",
        "native/ravia_software/src/damage.rs": (
            "pub struct DamageTracker { valid: bool }\n"
            "impl DamageTracker {\n"
            "    pub fn compute(&mut self) -> bool { let ok = self.valid; ok }\n"
            "}\n"
        ),
        "native/ravia_gpu/Cargo.toml": (
            '[package]\nname = "ravia_gpu"\nversion = "0.1.0"\n'
            '[dependencies]\nravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
            'ravia_paint = { path = "../ravia_paint" }\nravia_images = { path = "../ravia_images" }\n'
            'ravia_text = { path = "../ravia_text" }\n'
            'wgpu = "24"\n'
        ),
        "native/ravia_gpu/src/lib.rs": "pub mod dynamic_convert;\npub mod headless;\npub mod platform;\n",
        "native/ravia_gpu/src/headless.rs": "pub fn submit() -> bool { let ok = true; ok }\n",
        "native/ravia_gpu/src/dynamic_convert.rs": "pub fn convert_rgba(id: u64) -> u64 { let out = id; out }\n",
        "native/ravia_gpu/src/platform/mod.rs": (
            "pub mod apple;\npub mod android;\npub mod linux;\npub mod windows;\n"
            "pub fn supported() -> bool { windows::surface::IS_SUPPORTED }\n"
        ),
        "native/ravia_gpu/src/platform/apple/mod.rs": "pub mod surface;\npub mod macos;\n",
        "native/ravia_gpu/src/platform/apple/surface.rs": (
            '#[cfg(any(target_os = "macos", target_os = "ios"))]\n'
            "pub fn create_surface(ptr: usize) -> bool { let ok = ptr != 0; ok }\n"
        ),
        "native/ravia_gpu/src/platform/apple/macos.rs": (
            '#[cfg(target_os = "macos")]\n'
            "pub unsafe fn configure_surface_edr(ptr: usize) { let _live = ptr != 0; }\n"
        ),
        "native/ravia_gpu/src/platform/android/surface.rs": "pub fn open_vk() -> bool { let ok = true; ok }\n",
        "native/ravia_gpu/src/platform/linux/surface.rs": "pub fn open_linux() -> bool { let ok = true; ok }\n",
        "native/ravia_gpu/src/platform/windows/surface.rs": "pub const IS_SUPPORTED: bool = true;\n",
        "native/ravia_native/Cargo.toml": (
            '[package]\nname = "ravia_native"\nversion = "0.1.0"\n'
            '[dependencies]\ncosmic-text = "0.13"\nminiz_oxide = "0.8"\n'
            'ravia_frame = { path = "../ravia_frame" }\nravia_geometry = { path = "../ravia_geometry" }\n'
            'ravia_layout = { path = "../ravia_layout" }\nravia_paint = { path = "../ravia_paint" }\n'
            'ravia_images = { path = "../ravia_images" }\nravia_text = { path = "../ravia_text" }\n'
            'ravia_gpu = { path = "../ravia_gpu" }\n'
            'ravia_software = { path = "../ravia_software" }\n'
            'ravia_three = { path = "../ravia_three" }\n'
        ),
        "native/ravia_native/src/lib.rs": "pub mod three_producer;\npub fn facade() {}\n",
        "native/ravia_native/src/three_producer.rs": "pub fn make_producer(id: u64) -> u64 { let claimed = id; claimed }\n",
        "src/Ravia/Ravia.csproj": csproj(),
        "src/Ravia/Core.cs": "public class Core {}\n",
        "src/Ravia.Gpu/Ravia.Gpu.csproj": csproj("../Ravia/Ravia.csproj"),
        "src/Ravia.Gpu/Gpu.cs": "public class Gpu {}\n",
        "src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj": csproj("../Ravia.Gpu/Ravia.Gpu.csproj"),
        "src/Ravia.Host.MacOS/Mac.cs": "public class Mac {}\n",
        "src/Ravia.Host.iOS/Ravia.Host.iOS.csproj": csproj_tfm("net11.0-ios", "../Ravia.Gpu/Ravia.Gpu.csproj"),
        "src/Ravia.Host.iOS/Ios.cs": "public class Ios {}\n",
        "src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj": csproj_tfm("net11.0-android", "../Ravia.Gpu/Ravia.Gpu.csproj"),
        "src/Ravia.Host.Android.Core/Android.cs": "public class Android {}\n",
        "src/Ravia.Maps/Ravia.Maps.csproj": csproj("../Ravia/Ravia.csproj"),
        "src/Ravia.Maps/Maps.cs": "public class Maps {}\n",
        "src/Ravia.MapLibre/Ravia.MapLibre.csproj": csproj("../Ravia.Maps/Ravia.Maps.csproj"),
        "src/Ravia.MapLibre/Ml.cs": "public class Ml {}\n",
        "src/Ravia.Web/Ravia.Web.csproj": csproj("../Ravia/Ravia.csproj"),
        "src/Ravia.Web/Web.cs": "public class Web {}\n",
        "src/Ravia.WebGpu/Ravia.WebGpu.csproj": csproj("../Ravia.Web/Ravia.Web.csproj"),
        "src/Ravia.WebGpu/WebGpu.cs": "public class WebGpu {}\n",
        "src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj": csproj(
            "../Ravia/Ravia.csproj", "../Ravia.Maps/Ravia.Maps.csproj",
            "../Ravia.MapLibre/Ravia.MapLibre.csproj", "../Ravia.Web/Ravia.Web.csproj",
        ),
        "src/Ravia.MapLibre.Web/WebMapsAdapterRegistry.cs": (
            "public sealed class WebMapsAdapterRegistry { public int Sync(int x) { int n = x; return n; } }\n"
        ),
        "src/Ravia.Three/Ravia.Three.csproj": csproj("../Ravia.Gpu/Ravia.Gpu.csproj"),
        "src/Ravia.Three/Three.cs": "public class Three {}\n",
        "tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj": csproj("../../src/Ravia.Gpu/Ravia.Gpu.csproj"),
        "tests/Ravia.Tests/Ravia.Tests.csproj": csproj("../../src/Ravia.Gpu/Ravia.Gpu.csproj", "../../src/Ravia.MapLibre/Ravia.MapLibre.csproj"),
        "tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj": csproj("../../src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj"),
        "tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj": csproj("../../src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj"),
        "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj": csproj("../../src/Ravia.Maps/Ravia.Maps.csproj"),
        "tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj": csproj("../../src/Ravia.MapLibre/Ravia.MapLibre.csproj"),
        "tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj": csproj("../../src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj"),
        "tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj": csproj("../../src/Ravia.Three/Ravia.Three.csproj"),
    }

    manifest_data = {
        "schema_version": 1,
        "solution": "App.slnx",
        "full": ["ci.full"],
        "templates": {"format": "fmt.managed", "build": "build.strict"},
        "quick_suites": {
            "native/ravia_geometry/Cargo.toml": "test.native.geometry",
            "native/ravia_frame/Cargo.toml": "test.native.frame",
            "native/ravia_layout/Cargo.toml": "test.native.layout",
            "native/ravia_paint/Cargo.toml": "test.native.paint",
            "native/ravia_images/Cargo.toml": "test.native.images",
            "native/ravia_text/Cargo.toml": "test.native.text",
            "native/ravia_gpu/Cargo.toml": "test.native.gpu",
            "native/ravia_three/Cargo.toml": "test.native.three",
            "native/ravia_software/Cargo.toml": "test.native.software",
            "src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj": "test.web",
        },
        "package_feature_inventory": {
            "default": {
                "manifest": "native/Cargo.toml",
                "features": ["default"],
                "enabled_packages": ["ravia_frame", "ravia_geometry", "ravia_gpu", "ravia_images",
                                     "ravia_layout", "ravia_native", "ravia_paint", "ravia_software",
                                     "ravia_text", "ravia_three"],
                "lint_check": "rust.lint.default",
                "coverage_check": "rust.coverage.default",
            },
        },
        "checks": [
            {"id": "ci.full", "stage": "full", "command": ["make", "ci"]},
            {"id": "fmt.managed", "command": ["dotnet", "format", "{subject}", "--include", "{files}"]},
            {"id": "fmt.rust", "command": ["cargo", "fmt", "--manifest-path", "native/Cargo.toml", "--all", "--", "--check"]},
            {"id": "build.strict", "command": ["dotnet", "build", "{subject}"]},
            {"id": "test.native.geometry", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_geometry"], "projects": ["native/ravia_geometry/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.frame", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_frame"], "projects": ["native/ravia_frame/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.layout", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_layout"], "projects": ["native/ravia_layout/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.paint", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_paint"], "projects": ["native/ravia_paint/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.images", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_images"], "projects": ["native/ravia_images/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.text", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_text"], "projects": ["native/ravia_text/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.gpu", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_gpu"], "projects": ["native/ravia_gpu/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.three", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_three"], "projects": ["native/ravia_three/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.software", "suite": True, "command": ["make", "test-native-layer", "CRATE=ravia_software"], "projects": ["native/ravia_software/Cargo.toml"], "features": ["default"]},
            {"id": "test.native.consumers", "suite": True, "command": ["make", "test-native-consumers"], "projects": ["native/ravia_native/Cargo.toml"], "on": "groups", "within": "rust.coverage.default", "features": ["default"]},
            {"id": "rust.lint.default", "command": ["cargo", "clippy", "--workspace"], "projects": ["native/ravia_geometry/Cargo.toml", "native/ravia_frame/Cargo.toml", "native/ravia_layout/Cargo.toml", "native/ravia_paint/Cargo.toml", "native/ravia_images/Cargo.toml", "native/ravia_text/Cargo.toml", "native/ravia_gpu/Cargo.toml", "native/ravia_software/Cargo.toml", "native/ravia_native/Cargo.toml", "native/ravia_three/Cargo.toml"]},
            {"id": "rust.coverage.default", "command": ["cargo", "llvm-cov", "--workspace"], "projects": ["native/ravia_geometry/Cargo.toml", "native/ravia_frame/Cargo.toml", "native/ravia_layout/Cargo.toml", "native/ravia_paint/Cargo.toml", "native/ravia_images/Cargo.toml", "native/ravia_text/Cargo.toml", "native/ravia_gpu/Cargo.toml", "native/ravia_software/Cargo.toml", "native/ravia_native/Cargo.toml", "native/ravia_three/Cargo.toml"]},
            {"id": "test.engine", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj"], "projects": ["tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj"]},
            {"id": "test.ravia", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj"], "projects": ["tests/Ravia.Tests/Ravia.Tests.csproj"]},
            {"id": "test.integration", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj"], "projects": ["tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj"]},
            {"id": "test.macos", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj"], "projects": ["tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj"], "rid": "osx-arm64"},
            {"id": "test.maps", "suite": True, "command": ["dotnet", "test", "tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"], "projects": ["tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"], "native_mode": "ManagedOnly"},
            {"id": "test.maplibre", "suite": True, "command": ["dotnet", "test", "tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj"], "projects": ["tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj"], "native_mode": "ManagedOnly"},
            {"id": "test.web", "suite": True, "command": ["dotnet", "test", "tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj"], "filtered_command": ["dotnet", "test", "tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj", "--filter", "{filter}"], "projects": ["tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj"], "native_mode": "ManagedOnly"},
            {"id": "test.three", "suite": True, "command": ["make", "test-lane", "PROJECT=tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj"], "projects": ["tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj"]},
            {"id": "test.windows.dx12", "stage": "integration", "command": ["make", "test-win-dx12"], "projects": ["native/ravia_gpu/Cargo.toml"], "platforms": ["windows"]},
            {"id": "test.linux.vulkan", "stage": "integration", "command": ["make", "test-linux-vk"], "projects": ["native/ravia_gpu/Cargo.toml"], "platforms": ["linux"]},
            {"id": "build.ios", "stage": "integration", "command": ["make", "build-ios"], "projects": ["src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"], "framework": "net11.0-ios"},
            {"id": "build.ios-three", "stage": "integration", "command": ["make", "build-ios-three"], "projects": ["src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"], "framework": "net11.0-ios"},
            {"id": "aot.mobile-ios", "stage": "integration", "command": ["tools/aot-check-mobile.sh", "--ios"], "projects": ["src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"], "framework": "net11.0-ios", "rid": "ios-arm64"},
            {"id": "compile.timeout-ios-Window", "stage": "integration", "command": ["dotnet", "build", "ios"], "projects": ["src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"], "framework": "net11.0-ios", "rid": "iossimulator-arm64"},
            {"id": "build.android", "stage": "integration", "command": ["make", "build-android"], "projects": ["src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"], "framework": "net11.0-android", "rid": "android-arm64"},
            {"id": "aot.mobile-android", "stage": "integration", "command": ["tools/aot-check-mobile.sh", "--android"], "projects": ["src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"], "framework": "net11.0-android", "rid": "android-arm64"},
            {"id": "rust.mobile", "stage": "integration", "command": ["make", "check-rust-mobile"], "projects": ["native/ravia_native/Cargo.toml"], "rid": "ios-arm64, iossimulator-arm64, android-arm64"},
            {"id": "native.modes", "stage": "integration", "command": ["make", "check-native-modes"]},
            {"id": "package.verify", "stage": "integration", "command": ["make", "verify-nuget"]},
            {"id": "package.verify-three", "stage": "integration", "command": ["tools/verify-nuget-feed.sh", "--include-three"]},
            {"id": "web.e2e", "stage": "integration", "command": ["make", "verify-web"]},
            {"id": "web.parity", "stage": "integration", "command": ["make", "verify-web-parity"]},
            {"id": "aot.desktop", "stage": "integration", "command": ["make", "aot-check"], "rid": "host"},
            {"id": "aot.M0", "stage": "integration", "command": ["make", "aot-check", "AOT_PROJECTS=M0"], "rid": "host"},
            {"id": "aot.M10", "stage": "integration", "command": ["make", "aot-check", "AOT_PROJECTS=M10"], "rid": "host"},
            {"id": "aot.M14", "stage": "integration", "command": ["make", "aot-check", "AOT_PROJECTS=M14"], "rid": "host"},
            {"id": "aot.M16", "stage": "integration", "command": ["make", "aot-check", "AOT_PROJECTS=M16"], "rid": "host"},
        ],
        "modules": [
            {"id": "root-cfg", "layer": "Tooling & Verification", "owner": "Coordinator", "inputs": ["App.slnx", "Makefile"]},
            {"id": "native-geometry", "layer": "L0-geometry", "owner": "A",
             "inputs": ["native/ravia_geometry/**"], "projects": ["native/ravia_geometry/Cargo.toml"],
             "allowed_dependencies": [],
             "contract_inputs": ["native/ravia_geometry/src/lib.rs"],
             "private_inputs": ["native/ravia_geometry/src/overlay.rs", "native/ravia_geometry/src/snap.rs"],
             "private_checks": ["test.native.geometry"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "native.modes"],
             "file_routes": [
                 {"id": "geometry-snap", "inputs": ["native/ravia_geometry/src/snap.rs"],
                  "checks": ["test.native.paint", "test.native.gpu", "test.native.software", "test.native.layout"],
                  "integration": ["rust.coverage.default", "native.modes", "aot.M0", "aot.M14", "aot.M16"],
                  "defer_checks": ["rust.coverage.default"]},
             ],
             "test_groups": [
                 {"id": "geometry-overlay", "check": "test.native.geometry", "filter": "overlay", "inputs": ["native/ravia_geometry/src/overlay.rs"]},
                 {"id": "geometry-overlay-users", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~OverlayPortalTests", "inputs": ["native/ravia_geometry/src/overlay.rs"]},
                 {"id": "geometry-snap-focus", "check": "test.native.geometry", "filter": "snap", "inputs": ["native/ravia_geometry/src/snap.rs"]},
                 {"id": "geometry-snap-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests::hidpi_global_edge_snapping_eliminates_seams_and_clamps_hairlines|tests_software::software_gradients_asymmetric_borders_and_fractional_dpi_zero_phantom_hairline|tests_software_w7b::w7b_damage_tracker_", "inputs": ["native/ravia_geometry/src/snap.rs"]},
                 {"id": "geometry-snap-engine", "kind": "consumer", "check": "test.engine", "filter": "FullyQualifiedName~EnginePacketAndLayoutTests", "inputs": ["native/ravia_geometry/src/snap.rs"]},
                 {"id": "geometry-snap-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~LaneAW7aSoftwareRendererTests|FullyQualifiedName~LaneCW7aControlsSoftwareParityTests", "inputs": ["native/ravia_geometry/src/snap.rs"]},
             ]},
            {"id": "native-frame", "layer": "Rendering Contracts", "owner": "A",
             "inputs": ["native/ravia_frame/**"], "projects": ["native/ravia_frame/Cargo.toml"],
             "allowed_dependencies": ["native-geometry"],
             "contract_inputs": ["native/ravia_frame/Cargo.toml", "native/ravia_frame/src/lib.rs", "native/ravia_frame/src/abi.rs"],
             "private_inputs": ["native/ravia_frame/src/abi_validate.rs", "native/ravia_frame/src/direction.rs"],
             "private_checks": ["test.native.frame"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "native.modes"],
             "file_routes": [
                 {"id": "frame-direction", "inputs": ["native/ravia_frame/src/direction.rs"],
                  "checks": ["test.native.layout", "test.native.gpu", "test.native.software"],
                  "defer_checks": ["rust.coverage.default"]},
             ],
             "test_groups": [
                 {"id": "frame-validation-consumers", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~AbiLayoutParityTests", "inputs": ["native/ravia_frame/src/abi_validate.rs"]},
                 {"id": "frame-direction-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests_m7a2::bidi_|tests_software_w7b::w7b_damage_tracker_", "inputs": ["native/ravia_frame/src/direction.rs"]},
                 {"id": "frame-direction-engine", "kind": "consumer", "check": "test.engine", "filter": "FullyQualifiedName~EnginePacketAndLayoutTests", "inputs": ["native/ravia_frame/src/direction.rs"]},
                 {"id": "frame-direction-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~LaneAW2BidiRtlBordersTests|FullyQualifiedName~LaneCW7aControlsSoftwareParityTests", "inputs": ["native/ravia_frame/src/direction.rs"]},
                 {"id": "frame-direction-integration", "kind": "consumer", "check": "test.integration", "filter": "FullyQualifiedName~LaneAW2BidiRtlBordersTests", "inputs": ["native/ravia_frame/src/direction.rs"]},
             ]},
            {"id": "native-layout", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_layout/**"], "projects": ["native/ravia_layout/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry"], "checks": ["fmt.rust"]},
            {"id": "native-paint", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_paint/**"], "projects": ["native/ravia_paint/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry"],
             "contract_inputs": ["native/ravia_paint/Cargo.toml", "native/ravia_paint/src/lib.rs"],
             "private_inputs": ["native/ravia_paint/src/paint_common.rs", "native/ravia_paint/src/transform.rs"],
             "private_checks": ["test.native.paint"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "native.modes", "aot.M14", "aot.M16"],
             "file_routes": [
                 {"id": "paint-private", "inputs": ["native/ravia_paint/src/paint_common.rs", "native/ravia_paint/src/transform.rs"],
                  "checks": ["test.native.gpu", "test.native.software"]},
             ],
             "test_groups": [
                 {"id": "paint-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests_software::|tests_motion::", "inputs": ["native/ravia_paint/src/paint_common.rs", "native/ravia_paint/src/transform.rs"]},
                 {"id": "paint-engine", "kind": "consumer", "check": "test.engine", "filter": "FullyQualifiedName~EnginePacketAndLayoutTests", "inputs": ["native/ravia_paint/src/paint_common.rs", "native/ravia_paint/src/transform.rs"]},
                 {"id": "paint-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~LaneAW7aSoftwareRendererTests", "inputs": ["native/ravia_paint/src/paint_common.rs", "native/ravia_paint/src/transform.rs"]},
             ]},
            {"id": "native-images", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_images/**"], "projects": ["native/ravia_images/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry"], "checks": ["fmt.rust"]},
            {"id": "native-text", "layer": "Layout, Typography, Images, GPU & Software", "owner": "B",
             "inputs": ["native/ravia_text/**"], "projects": ["native/ravia_text/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry"], "checks": ["fmt.rust"]},
            {"id": "native-software", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_software/**"], "projects": ["native/ravia_software/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry", "native-paint", "native-images", "native-text"],
             "contract_inputs": ["native/ravia_software/Cargo.toml", "native/ravia_software/src/lib.rs"],
             "private_inputs": ["native/ravia_software/src/damage.rs"],
             "private_checks": ["test.native.software"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "native.modes", "aot.M14", "aot.M16"],
             "test_groups": [
                 {"id": "software-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests_software::|tests_software_w7b::", "inputs": ["native/ravia_software/src/damage.rs"]},
                 {"id": "software-engine", "kind": "consumer", "check": "test.engine", "filter": "FullyQualifiedName~EnginePacketAndLayoutTests", "inputs": ["native/ravia_software/src/damage.rs"]},
                 {"id": "software-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~LaneAW7aSoftwareRendererTests|FullyQualifiedName~LaneAW7bSoftwareCoverageAndAdaptersTests", "inputs": ["native/ravia_software/src/damage.rs"]},
             ]},
            {"id": "native-gpu", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_gpu/**"], "projects": ["native/ravia_gpu/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry", "native-paint", "native-images", "native-text"],
             "contract_inputs": ["native/ravia_gpu/Cargo.toml", "native/ravia_gpu/src/lib.rs", "native/ravia_gpu/src/platform/mod.rs"],
             "private_inputs": [
                 "native/ravia_gpu/src/headless.rs", "native/ravia_gpu/src/dynamic_convert.rs",
                 "native/ravia_gpu/src/platform/apple/macos.rs", "native/ravia_gpu/src/platform/apple/surface.rs",
                 "native/ravia_gpu/src/platform/android/surface.rs",
             ],
             "private_checks": ["test.native.gpu"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "native.modes", "aot.desktop", "aot.mobile-android", "aot.mobile-ios"],
             "file_routes": [
                 {"id": "gpu-platform-macos", "inputs": ["native/ravia_gpu/src/platform/apple/macos.rs"],
                  "platforms": ["macos"], "checks": ["test.macos"],
                  "integration": ["aot.desktop", "native.modes"]},
                 {"id": "gpu-platform-apple-shared", "inputs": ["native/ravia_gpu/src/platform/apple/surface.rs"],
                  "platforms": ["macos", "ios"], "checks": ["test.macos"],
                  "integration": ["aot.desktop", "build.ios", "aot.mobile-ios", "rust.mobile", "native.modes"]},
                 {"id": "gpu-platform-android", "inputs": ["native/ravia_gpu/src/platform/android/surface.rs"],
                  "platforms": ["android"],
                  "integration": ["build.android", "aot.mobile-android", "rust.mobile"]},
                 {"id": "gpu-dynamic-convert", "inputs": ["native/ravia_gpu/src/dynamic_convert.rs"],
                  "checks": ["test.native.gpu"],
                  "integration": ["rust.coverage.default", "aot.M10", "package.verify-three"],
                  "defer_checks": ["rust.coverage.default"]},
             ],
             "test_groups": [
                 {"id": "gpu-private-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests::headless_", "inputs": ["native/ravia_gpu/src/headless.rs"]},
                 {"id": "gpu-apple-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests_m9_abi::", "inputs": ["native/ravia_gpu/src/platform/apple/macos.rs", "native/ravia_gpu/src/platform/apple/surface.rs"]},
                 {"id": "gpu-apple-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~LaneAM9SurfaceAbiAndPlatformTests", "inputs": ["native/ravia_gpu/src/platform/apple/macos.rs", "native/ravia_gpu/src/platform/apple/surface.rs"]},
                 {"id": "gpu-apple-integration", "kind": "consumer", "check": "test.integration", "filter": "FullyQualifiedName~M9MacOsBaselineTests", "inputs": ["native/ravia_gpu/src/platform/apple/macos.rs", "native/ravia_gpu/src/platform/apple/surface.rs"]},
                 {"id": "gpu-dynamic-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "ffi_three::tests_dynamic::", "inputs": ["native/ravia_gpu/src/dynamic_convert.rs"]},
             ]},
            {"id": "native-three", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/ravia_three/**"], "projects": ["native/ravia_three/Cargo.toml"],
             "allowed_dependencies": [],
             "private_inputs": ["native/ravia_three/src/scene.rs"],
             "private_checks": ["test.native.three"], "checks": ["fmt.rust"],
             "integration": ["rust.coverage.default", "aot.M10", "package.verify-three"],
             "file_routes": [
                 {"id": "three-scene-private", "inputs": ["native/ravia_three/src/scene.rs"],
                  "checks": ["test.three"],
                  "defer_checks": ["rust.coverage.default"]},
             ],
             "test_groups": [
                 {"id": "three-scene-consumers", "kind": "consumer", "check": "test.native.consumers", "filter": "tests_three_producer::", "inputs": ["native/ravia_three/src/scene.rs"]},
             ]},
            {"id": "native-engine", "layer": "Layout, Typography, Images, GPU & Software", "owner": "A",
             "inputs": ["native/Cargo.toml", "native/ravia_native/**"],
             "projects": ["native/Cargo.toml", "native/ravia_native/Cargo.toml"],
             "allowed_dependencies": ["native-frame", "native-geometry", "native-layout", "native-paint", "native-images", "native-text", "native-gpu", "native-software", "native-three"],
             "private_inputs": ["native/ravia_native/src/three_producer.rs"],
             "private_checks": ["test.native.consumers"],
             "checks": ["fmt.rust"],
             "file_routes": [
                 {"id": "facade-three-producer", "inputs": ["native/ravia_native/src/three_producer.rs"],
                  "quick_checks": ["test.native.consumers"],
                  "checks": ["test.three"],
                  "integration": ["rust.coverage.default", "aot.M10", "aot.mobile-android", "aot.mobile-ios", "package.verify-three"],
                  "defer_checks": ["rust.coverage.default"]},
             ],
             "test_groups": [
                 {"id": "facade-three-unit", "check": "test.native.consumers", "filter": "tests_three_producer::", "inputs": ["native/ravia_native/src/three_producer.rs"]},
                 {"id": "facade-three-ravia", "kind": "consumer", "check": "test.ravia", "filter": "FullyQualifiedName~ViewportProducerTests", "inputs": ["native/ravia_native/src/three_producer.rs"]},
             ],
             "consumers": [{"from": "native/ravia_native/Cargo.toml", "node": "src/Ravia.Gpu/Ravia.Gpu.csproj", "reason": "engine"}]},
            {"id": "engine", "layer": "Ravia UI Runtime", "owner": "B/C", "inputs": ["src/Ravia/**"], "projects": ["src/Ravia/Ravia.csproj"]},
            {"id": "gpu", "layer": "Rendering Contracts", "owner": "A", "inputs": ["src/Ravia.Gpu/**"], "projects": ["src/Ravia.Gpu/Ravia.Gpu.csproj"]},
            {"id": "host-desktop", "layer": "OS & Graphics Implementations", "owner": "A", "inputs": ["src/Ravia.Host.MacOS/**"], "projects": ["src/Ravia.Host.MacOS/Ravia.Host.MacOS.csproj"]},
            {"id": "host-ios", "layer": "OS & Graphics Implementations", "owner": "A", "inputs": ["src/Ravia.Host.iOS/**"], "projects": ["src/Ravia.Host.iOS/Ravia.Host.iOS.csproj"], "integration": ["build.ios", "aot.mobile-ios"]},
            {"id": "host-android-core", "layer": "OS & Graphics Implementations", "owner": "C", "inputs": ["src/Ravia.Host.Android.Core/**"], "projects": ["src/Ravia.Host.Android.Core/Ravia.Host.Android.Core.csproj"], "integration": ["build.android", "aot.mobile-android"]},
            {"id": "maps", "layer": "Plugins & Features", "owner": "C",
             "inputs": ["src/Ravia.Maps/**", "src/Ravia.MapLibre/**"],
             "projects": ["src/Ravia.Maps/Ravia.Maps.csproj", "src/Ravia.MapLibre/Ravia.MapLibre.csproj"]},
            {"id": "web", "layer": "Plugins & Features", "owner": "C",
             "inputs": ["src/Ravia.Web/**", "src/Ravia.WebGpu/**"],
             "projects": ["src/Ravia.Web/Ravia.Web.csproj", "src/Ravia.WebGpu/Ravia.WebGpu.csproj"],
             "integration": ["web.e2e", "web.parity"]},
            {"id": "maps-web", "layer": "Plugins & Features", "owner": "C",
             "inputs": ["src/Ravia.MapLibre.Web/**"], "projects": ["src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj"],
             "allowed_dependencies": ["engine", "maps", "web"],
             "private_inputs": ["src/Ravia.MapLibre.Web/*.cs"],
             "private_checks": ["fmt.managed"],
             "integration": ["web.e2e", "web.parity", "package.verify"],
             "test_groups": [
                 {"id": "maps-web-adapter", "kind": "linked", "check": "test.web",
                  "filter": "FullyQualifiedName~LaneDW5bMapLibreAndMapsTests|FullyQualifiedName~LaneEW5bWebRegressionTests|FullyQualifiedName~MapLibreWebGpuLayoutTests|FullyQualifiedName~Step34MapsWebBoundaryTests",
                  "inputs": ["src/Ravia.MapLibre.Web/*.cs"]},
                 {"id": "maps-web-adapter-consumers", "kind": "consumer", "check": "test.web",
                  "filter": "FullyQualifiedName~LaneDW5bTrimZeroGcAndJsHygieneTests|FullyQualifiedName~Wave5CWebMediaCoverageTests",
                  "inputs": ["src/Ravia.MapLibre.Web/*.cs"]},
             ]},
            {"id": "three", "layer": "Plugins & Features", "owner": "C", "inputs": ["src/Ravia.Three/**"], "projects": ["src/Ravia.Three/Ravia.Three.csproj"]},
            {"id": "tests-engine", "layer": "Tests & Verification", "owner": "A", "inputs": ["tests/Ravia.Engine.Tests/**"], "projects": ["tests/Ravia.Engine.Tests/Ravia.Engine.Tests.csproj"]},
            {"id": "tests-ravia", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Tests/**"], "projects": ["tests/Ravia.Tests/Ravia.Tests.csproj"]},
            {"id": "tests-integration", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Integration.Tests/**"], "projects": ["tests/Ravia.Integration.Tests/Ravia.Integration.Tests.csproj"]},
            {"id": "tests-macos", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Host.MacOS.Tests/**"], "projects": ["tests/Ravia.Host.MacOS.Tests/Ravia.Host.MacOS.Tests.csproj"]},
            {"id": "tests-maps", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Maps.Tests/**"], "projects": ["tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj"]},
            {"id": "tests-maplibre", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.MapLibre.Tests/**"], "projects": ["tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj"]},
            {"id": "tests-web", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Web.Tests/**"], "projects": ["tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj"]},
            {"id": "tests-three", "layer": "Tests & Verification", "owner": "C", "inputs": ["tests/Ravia.Three.Tests/**"], "projects": ["tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj"]},
        ],
    }
    return files, manifest_data


class W6RoutingAndPlatformTests(unittest.TestCase):
    """Per-file split-surface routing, platform-scoped routing, and Three feature routing (DX2 W6)."""

    def _plan(self, files, manifest_data, edits):
        tree = _mem_tree(files)
        manifest = planner.normalize(manifest_data, ROOT)
        g = graph.build(tree, manifest)
        self.assertEqual([], g.unresolved)
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="w6", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        for path in edits:
            snap.add(path, "unstaged: modified")
        plan = planner.compose(snap, g, g, manifest, file_diffs=edits)
        picked = choice.quick(plan, manifest, ROOT)
        return plan, picked, manifest, tree, g

    def test_geometry_snapping_vs_overlay_split_routing(self):
        files, manifest_data = _w6_fixture_world()
        snap_path = "native/ravia_geometry/src/snap.rs"
        overlay_path = "native/ravia_geometry/src/overlay.rs"

        # 1. Shared snapping edit (B6) reaches paint, gpu, software, layout, consumers, engine, ravia.
        snap_edit = (files[snap_path], files[snap_path].replace(".round()", ".floor()"))
        plan_s, quick_s, _, _, _ = self._plan(files, manifest_data, {snap_path: snap_edit})
        self.assertEqual("affected", plan_s["mode"])
        affected_ids = {c["check"] for c in plan_s["checks"]}
        extras_ids = {c["check"] for c in plan_s["integration_extras"]}
        quick_ids = {c["check"] for c in quick_s.chosen.values()}
        self.assertLessEqual(
            {"fmt.rust", "test.native.geometry", "test.native.paint", "test.native.gpu",
             "test.native.software", "test.native.layout", "test.native.consumers", "test.engine", "test.ravia"},
            affected_ids,
        )
        self.assertNotIn("rust.coverage.default", affected_ids)
        self.assertLessEqual({"rust.coverage.default", "aot.M0", "aot.M14", "aot.M16"}, extras_ids)
        self.assertEqual({"fmt.rust", "test.native.geometry"}, quick_ids)
        self.assertEqual("snap", quick_s.chosen["test.native.geometry"]["filter"])
        self.assertFalse(affected_ids & {"test.maps", "test.maplibre", "test.web", "test.three"})

        # 2. Overlay-only private edit (B8) MUST NOT select paint, gpu, software, layout, or frame!
        ov_edit = (files[overlay_path], files[overlay_path].replace("let y = x + 1.0; y", "let r = x + 1.0; r"))
        plan_o, quick_o, _, _, _ = self._plan(files, manifest_data, {overlay_path: ov_edit})
        affected_o = {c["check"] for c in plan_o["checks"]}
        quick_o_ids = {c["check"] for c in quick_o.chosen.values()}
        self.assertLessEqual({"fmt.rust", "test.native.geometry", "rust.coverage.default", "test.ravia"}, affected_o)
        self.assertFalse(
            affected_o & {"test.native.paint", "test.native.gpu", "test.native.software",
                          "test.native.layout", "test.native.frame", "test.maps", "test.web"},
            affected_o,
        )
        self.assertEqual({"fmt.rust", "test.native.geometry"}, quick_o_ids)
        self.assertEqual("overlay", quick_o.chosen["test.native.geometry"]["filter"])

        # 3. Mixed edit (overlay + snap) takes exact union (keeps rust.coverage.default required AND paint/gpu/software).
        plan_m, _, _, _, _ = self._plan(files, manifest_data, {snap_path: snap_edit, overlay_path: ov_edit})
        affected_m = {c["check"] for c in plan_m["checks"]}
        self.assertLessEqual(
            {"test.native.geometry", "test.native.paint", "test.native.gpu", "test.native.software",
             "test.native.layout", "rust.coverage.default", "test.ravia"},
            affected_m,
        )

    def test_frame_direction_vs_abi_validate_split_routing(self):
        files, manifest_data = _w6_fixture_world()
        dir_path = "native/ravia_frame/src/direction.rs"
        val_path = "native/ravia_frame/src/abi_validate.rs"

        plan_d, quick_d, _, _, _ = self._plan(
            files, manifest_data,
            {dir_path: (files[dir_path], files[dir_path].replace("let r = parent_rtl; r", "let out = parent_rtl; out"))},
        )
        aff_d = {c["check"] for c in plan_d["checks"]}
        self.assertLessEqual(
            {"fmt.rust", "test.native.frame", "test.native.layout", "test.native.gpu", "test.native.software",
             "test.native.consumers", "test.engine", "test.ravia", "test.integration"},
            aff_d,
        )
        self.assertFalse(aff_d & {"test.native.geometry", "test.native.paint", "test.native.images", "test.native.text"})
        self.assertEqual({"fmt.rust", "test.native.frame"}, {c["check"] for c in quick_d.chosen.values()})

        plan_v, _, _, _, _ = self._plan(
            files, manifest_data,
            {val_path: (files[val_path], files[val_path].replace("n <= 4096", "n < 4097"))},
        )
        aff_v = {c["check"] for c in plan_v["checks"]}
        self.assertFalse(aff_v & {"test.native.layout", "test.native.gpu", "test.native.software"})

    def test_private_macos_vs_shared_apple_platform_routing(self):
        files, manifest_data = _w6_fixture_world()
        macos_path = "native/ravia_gpu/src/platform/apple/macos.rs"
        shared_path = "native/ravia_gpu/src/platform/apple/surface.rs"
        android_path = "native/ravia_gpu/src/platform/android/surface.rs"

        # 1. Private macOS edit forbids iOS, Android, Windows DX12, Linux Vulkan in BOTH checks and integration_extras.
        mac_edit = (files[macos_path], files[macos_path].replace("_live", "_ready"))
        plan_mac, quick_mac, _, _, _ = self._plan(files, manifest_data, {macos_path: mac_edit})
        aff_mac = {c["check"] for c in plan_mac["checks"]}
        ext_mac = {c["check"] for c in plan_mac["integration_extras"]}
        all_mac = aff_mac | ext_mac
        self.assertLessEqual({"fmt.rust", "test.native.gpu", "test.native.consumers", "test.macos", "test.ravia", "test.integration"}, aff_mac)
        self.assertLessEqual({"aot.desktop", "native.modes"}, ext_mac)
        forbidden_os = {"build.ios", "build.ios-three", "aot.mobile-ios", "compile.timeout-ios-Window",
                        "rust.mobile", "build.android", "aot.mobile-android", "test.windows.dx12", "test.linux.vulkan",
                        "test.native.software", "test.maps", "test.web", "test.three"}
        self.assertEqual(set(), all_mac & forbidden_os, f"Leaked OS/sibling checks on private macOS: {all_mac & forbidden_os}")
        self.assertEqual({"fmt.rust", "test.native.gpu"}, {c["check"] for c in quick_mac.chosen.values()})
        mac_fx = acceptance.AcceptanceFixture(
            id="gpu-macos-private-check", description="private macOS forbids iOS extras", paths=(macos_path,),
            required_affected_checks=frozenset({"fmt.rust", "test.native.gpu", "test.macos"}),
            required_integration_extras=frozenset({"aot.desktop", "native.modes"}),
            forbidden_integration_extras=frozenset({"build.ios", "aot.mobile-ios", "rust.mobile"}),
        )
        self.assertEqual([], acceptance.evaluate_fixture(mac_fx, plan_mac, quick_mac))
        leaked_ios = copy.deepcopy(plan_mac)
        leaked_ios["integration_extras"].append({"check": "aot.mobile-ios", "subject": "", "command": ["make"]})
        self.assertTrue(any("Unjustified deferred integration extra" in p and "aot.mobile-ios" in p
                            for p in acceptance.evaluate_fixture(mac_fx, leaked_ios, quick_mac)))

        # 2. Shared Apple edit selects BOTH macOS and iOS, still forbids Android/Windows/Linux.
        sh_edit = (files[shared_path], files[shared_path].replace("let ok = ptr != 0; ok", "let v = ptr != 0; v"))
        plan_sh, _, _, _, _ = self._plan(files, manifest_data, {shared_path: sh_edit})
        aff_sh = {c["check"] for c in plan_sh["checks"]}
        ext_sh = {c["check"] for c in plan_sh["integration_extras"]}
        self.assertIn("test.macos", aff_sh)
        self.assertLessEqual({"build.ios", "aot.mobile-ios", "rust.mobile", "aot.desktop"}, ext_sh)
        self.assertEqual(set(), (aff_sh | ext_sh) & {"build.android", "aot.mobile-android", "test.windows.dx12", "test.linux.vulkan"})

        # 3. Mixed macOS + Android private edit takes union of platforms (macOS + Android), still excludes iOS/Win/Linux.
        and_edit = (files[android_path], files[android_path].replace("let ok = true; ok", "let ready = true; ready"))
        plan_mix, _, _, _, _ = self._plan(files, manifest_data, {macos_path: mac_edit, android_path: and_edit})
        all_mix = {c["check"] for c in plan_mix["checks"]} | {c["check"] for c in plan_mix["integration_extras"]}
        self.assertIn("test.macos", all_mix)
        self.assertIn("aot.mobile-android", all_mix)
        self.assertNotIn("aot.mobile-ios", all_mix)
        self.assertNotIn("test.windows.dx12", all_mix)

    def test_three_producer_feature_routing_and_web_map_private_route(self):
        files, manifest_data = _w6_fixture_world()
        three_path = "native/ravia_native/src/three_producer.rs"
        plan_3, quick_3, _, _, _ = self._plan(
            files, manifest_data,
            {three_path: (files[three_path], files[three_path].replace("claimed", "owned"))},
        )
        aff_3 = {c["check"] for c in plan_3["checks"]}
        ext_3 = {c["check"] for c in plan_3["integration_extras"]}
        q_3 = {c["check"] for c in quick_3.chosen.values()}
        self.assertEqual({"fmt.rust", "test.native.consumers"}, q_3)
        self.assertLessEqual({"fmt.rust", "test.native.consumers", "test.three", "test.ravia"}, aff_3)
        self.assertNotIn("test.native.software", aff_3)
        self.assertLessEqual({"rust.coverage.default", "aot.M10", "package.verify-three"}, ext_3)

        # Independent ravia_three private scene edit runs standalone ravia_three in quick without ravia_gpu/ravia_software.
        scene_path = "native/ravia_three/src/scene.rs"
        plan_s, quick_s, _, _, _ = self._plan(
            files, manifest_data,
            {scene_path: (files[scene_path], files[scene_path].replace("let k = n; k", "let v = n; v"))},
        )
        self.assertEqual({"fmt.rust", "test.native.three"}, {c["check"] for c in quick_s.chosen.values()})
        self.assertNotIn("test.native.gpu", {c["check"] for c in plan_s["checks"]})
        self.assertNotIn("test.native.software", {c["check"] for c in plan_s["checks"]})

        # Stage 3.4: private Ravia.MapLibre.Web edit selects filtered test.web only, forbids Maps/MapLibre/Ravia/native.
        web_map_path = "src/Ravia.MapLibre.Web/WebMapsAdapterRegistry.cs"
        plan_w, quick_w, _, _, _ = self._plan(
            files, manifest_data,
            {web_map_path: (files[web_map_path], files[web_map_path].replace("int n = x; return n;", "int v = x; return v;"))},
        )
        aff_w = {c["check"] for c in plan_w["checks"]}
        q_w = {c["check"] for c in quick_w.chosen.values()}
        self.assertEqual({"fmt.managed", "build.strict", "test.web"}, aff_w)
        self.assertEqual({"fmt.managed", "test.web"}, q_w)
        build_web, = [c for c in plan_w["checks"] if c["check"] == "build.strict"]
        self.assertEqual("src/Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj", build_web["subject"])
        aff_web_entry, = [c for c in plan_w["checks"] if c["check"] == "test.web"]
        self.assertIsNotNone(aff_web_entry["filter"])
        self.assertIn("Step34MapsWebBoundaryTests", aff_web_entry["filter"])
        self.assertIn("Wave5CWebMediaCoverageTests", aff_web_entry["filter"])
        self.assertIn("Step34MapsWebBoundaryTests", quick_w.chosen["test.web"]["filter"])
        self.assertNotIn("Wave5CWebMediaCoverageTests", quick_w.chosen["test.web"]["filter"])
        self.assertFalse(aff_w & {"test.maps", "test.maplibre", "test.ravia", "test.native.gpu", "test.native.software"})


class W6BoundaryEnforcementTests(unittest.TestCase):
    """Stage 3.2 & 3.4 boundary checks: Cargo deps, no-software, platform abstractions, Web map, inventory sync."""

    def _check(self, files, manifest_data):
        tree = _mem_tree(files)
        manifest = planner.normalize(manifest_data, ROOT)
        g = graph.build(tree, manifest)
        own_probs = boundaries.check_manifest_and_ownership(manifest, tree, g)
        dep_probs, _ = boundaries.check_forbidden_dependencies(None, manifest, tree, g)
        return own_probs, dep_probs

    def test_clean_w6_world_passes_all_ownership_and_dependency_checks(self):
        files, manifest_data = _w6_fixture_world()
        own_probs, dep_probs = self._check(files, manifest_data)
        self.assertEqual([], own_probs)
        self.assertEqual([], dep_probs)

    def test_b1_paint_software_gpu_three_and_unified_facade_boundaries_fail(self):
        cases = [
            ("native/ravia_paint/Cargo.toml", 'ravia_text = { path = "../ravia_text" }\n', "ravia_paint", "ravia_text"),
            ("native/ravia_paint/Cargo.toml", 'ravia_images = { path = "../ravia_images" }\n', "ravia_paint", "ravia_images"),
            ("native/ravia_paint/Cargo.toml", 'ravia_gpu = { path = "../ravia_gpu" }\n', "ravia_paint", "ravia_gpu"),
            ("native/ravia_paint/Cargo.toml", 'wgpu = "24"\n', "ravia_paint", "wgpu"),
            ("native/ravia_software/Cargo.toml", 'ravia_gpu = { path = "../ravia_gpu" }\n', "ravia_software", "ravia_gpu"),
            ("native/ravia_software/Cargo.toml", 'wgpu = "24"\n', "ravia_software", "wgpu"),
            ("native/ravia_software/Cargo.toml", 'wgpu-hal = "24"\n', "ravia_software", "wgpu-hal"),
            ("native/ravia_software/Cargo.toml", 'ravia_three = { path = "../ravia_three" }\n', "ravia_software", "ravia_three"),
            ("native/ravia_gpu/Cargo.toml", 'ravia_native = { path = "../ravia_native" }\n', "ravia_gpu", "ravia_native"),
            ("native/ravia_gpu/Cargo.toml", 'ravia_software = { path = "../ravia_software" }\n', "ravia_gpu", "ravia_software"),
            ("native/ravia_gpu/Cargo.toml", 'ravia_three = { path = "../ravia_three" }\n', "ravia_gpu", "ravia_three"),
            ("native/ravia_three/Cargo.toml", '\n[dependencies]\nravia_gpu = { path = "../ravia_gpu" }\n', "ravia_three", "ravia_gpu"),
            ("native/ravia_three/Cargo.toml", '\n[dependencies]\nravia_software = { path = "../ravia_software" }\n', "ravia_three", "ravia_software"),
            ("native/ravia_three/Cargo.toml", '\n[dependencies]\nravia_native = { path = "../ravia_native" }\n', "ravia_three", "ravia_native"),
            ("native/ravia_three/Cargo.toml", '\n[dev-dependencies]\nravia_gpu = { path = "../ravia_gpu" }\n', "ravia_three", "ravia_gpu"),
            ("native/ravia_three/Cargo.toml", '\n[dev-dependencies]\nravia_native = { path = "../ravia_native" }\n', "ravia_three", "ravia_native"),
        ]
        for path, extra_dep, src_crate, bad_dep in cases:
            with self.subTest(src=src_crate, bad=bad_dep, dev="[dev-dependencies]" in extra_dep):
                files, manifest_data = _w6_fixture_world()
                files[path] = files[path] + extra_dep
                _, dep_probs = self._check(files, manifest_data)
                self.assertTrue(any(src_crate in p and bad_dep in p for p in dep_probs), dep_probs)

        # Marking ravia_software optional or declaring retired features in ravia_native fails unified W5.1 rules.
        files, manifest_data = _w6_fixture_world()
        files["native/ravia_native/Cargo.toml"] = files["native/ravia_native/Cargo.toml"].replace(
            'ravia_software = { path = "../ravia_software" }',
            'ravia_software = { path = "../ravia_software", optional = true }',
        ) + '\n[features]\nsoftware-renderer = ["dep:ravia_software"]\n'
        _, dep_probs = self._check(files, manifest_data)
        self.assertTrue(any("must not mark 'ravia_software' as optional = true" in p for p in dep_probs), dep_probs)
        self.assertTrue(any("retired feature 'software-renderer'" in p for p in dep_probs), dep_probs)

        # Declaring retired 'three' feature in ravia_gpu or dropping 'basisu' from ravia_three default fails.
        files_gpu, md_gpu = _w6_fixture_world()
        files_gpu["native/ravia_gpu/Cargo.toml"] += '\n[features]\nthree = []\n'
        _, dep_probs_gpu = self._check(files_gpu, md_gpu)
        self.assertTrue(any("retired feature 'three'" in p for p in dep_probs_gpu), dep_probs_gpu)

        files_th, md_th = _w6_fixture_world()
        files_th["native/ravia_three/Cargo.toml"] = files_th["native/ravia_three/Cargo.toml"].replace('default = ["basisu"]', "default = []")
        _, dep_probs_th = self._check(files_th, md_th)
        self.assertTrue(any("basisu" in p for p in dep_probs_th), dep_probs_th)

    def test_portable_platform_mod_rejects_os_sdk_imports_and_link_directives(self):
        for snippet, expected in (
            ("use metal::MetalLayerRef;\n", "metal"),
            ("use objc::runtime::Object;\n", "objc"),
            ("use core_foundation_sys::base::CFTypeRef;\n", "core_foundation_sys"),
            ("use ash::vk;\n", "ash"),
            ("use windows::Win32::Foundation::HWND;\n", "windows"),
            ('#[link(name = "Metal", kind = "framework")]\nextern "C" {}\n', "#[link"),
        ):
            with self.subTest(expected=expected):
                files, manifest_data = _w6_fixture_world()
                files["native/ravia_gpu/src/platform/mod.rs"] += snippet
                _, dep_probs = self._check(files, manifest_data)
                self.assertTrue(any("platform/mod.rs" in p and expected in p for p in dep_probs), dep_probs)

        # Comments mentioning OS SDK names must NOT false-positive.
        files, manifest_data = _w6_fixture_world()
        files["native/ravia_gpu/src/platform/mod.rs"] += "// Apple uses metal, objc, core_foundation; Android uses ash.\n"
        _, dep_probs = self._check(files, manifest_data)
        self.assertEqual([], dep_probs)

        # Cross-OS SDK import in a leaf OS file must fail.
        files, manifest_data = _w6_fixture_world()
        files["native/ravia_gpu/src/platform/apple/macos.rs"] += "use ash::vk;\n"
        _, dep_probs = self._check(files, manifest_data)
        self.assertTrue(any("cross-OS" in p and "ash" in p for p in dep_probs), dep_probs)

    def test_web_map_boundary_rejects_direct_and_transitive_web_to_maplibre_web(self):
        # 1. Direct Ravia.Web -> Ravia.MapLibre.Web.
        files, manifest_data = _w6_fixture_world()
        files["src/Ravia.Web/Ravia.Web.csproj"] = files["src/Ravia.Web/Ravia.Web.csproj"].replace(
            "</ItemGroup>", '<ProjectReference Include="../Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj" /></ItemGroup>',
        )
        _, dep_probs = self._check(files, manifest_data)
        self.assertTrue(any("Ravia.Web.csproj" in p and "Ravia.MapLibre.Web.csproj" in p for p in dep_probs), dep_probs)

        # 2. Transitive Ravia.Web -> imported .targets -> Ravia.MapLibre.Web.
        files, manifest_data = _w6_fixture_world()
        files["src/Ravia.Web/Leak.targets"] = (
            '<Project><ItemGroup><ProjectReference Include="../Ravia.MapLibre.Web/Ravia.MapLibre.Web.csproj" /></ItemGroup></Project>\n'
        )
        files["src/Ravia.Web/Ravia.Web.csproj"] = files["src/Ravia.Web/Ravia.Web.csproj"].replace(
            "</Project>", '<Import Project="Leak.targets" /></Project>',
        )
        _, dep_probs = self._check(files, manifest_data)
        self.assertTrue(any("Ravia.Web.csproj" in p and "Leak.targets" in p and "Ravia.MapLibre.Web.csproj" in p for p in dep_probs), dep_probs)

    def test_package_feature_inventory_catches_makefile_and_cargo_feature_drift(self):
        # 1. Reintroducing retired dual-flavor variant in package_feature_inventory fails.
        files, manifest_data = _w6_fixture_world()
        manifest_data = copy.deepcopy(manifest_data)
        manifest_data["package_feature_inventory"]["three"] = dict(manifest_data["package_feature_inventory"]["default"])
        own_probs, _ = self._check(files, manifest_data)
        self.assertTrue(any("obsolete dual-flavor variant 'three'" in p for p in own_probs), own_probs)

        # 2. Reintroducing retired RUST_NOSW_ARGS in Makefile fails.
        files, manifest_data = _w6_fixture_world()
        files["Makefile"] = "RUST_NOSW_ARGS := -p ravia_native --no-default-features\n" + files["Makefile"]
        own_probs, _ = self._check(files, manifest_data)
        self.assertTrue(any("RUST_NOSW_ARGS" in p for p in own_probs), own_probs)

        # 3. NATIVE_LAYER_CRATES drift against case allowlist.
        files, manifest_data = _w6_fixture_world()
        files["Makefile"] = files["Makefile"].replace("|test-native-layer/ravia_software", "")
        own_probs, _ = self._check(files, manifest_data)
        self.assertTrue(any("case allowlist" in p for p in own_probs), own_probs)

        # 4. Undeclared FEATURES=bogus on a test.native.* check.
        files, manifest_data = _w6_fixture_world()
        manifest_data = copy.deepcopy(manifest_data)
        for ck in manifest_data["checks"]:
            if ck["id"] == "test.native.gpu":
                ck["command"] = ["make", "test-native-layer", "CRATE=ravia_gpu", "FEATURES=bogus"]
                ck["features"] = ["bogus"]
        own_probs, _ = self._check(files, manifest_data)
        self.assertTrue(any("undeclared feature 'bogus'" in p for p in own_probs), own_probs)


class W6FeatureParserAndRustSurfaceTests(unittest.TestCase):
    """Feature-aware `test-native-layer` parser and safe Rust `impl` / `#[cfg]` surface classification."""

    def test_feature_aware_native_layer_parser_passes_and_rejects_faults(self):
        cmd = ["make", "test-native-layer", "CRATE=ravia_gpu", "FEATURES=three"]
        self.assertEqual("cargo-package", results.kind(cmd))
        self.assertEqual(("ravia_gpu", ("three",), "lib"), results.extract_cargo_expectation(cmd))
        self.assertEqual(
            ("ravia_native", ("no-default-features",), "lib"),
            results.extract_cargo_expectation(["make", "test-native-layer", "CRATE=ravia_native", "NO_DEFAULT_FEATURES=1"]),
        )

        good_log = (
            "[native-layer] crate=ravia_gpu features=three target=lib\n"
            "[native-layer-discovered] three_producer::tests::attach_exclusive\n"
            "[native-layer-discovered] three_producer::tests::detach_releases\n"
            "     Running unittests src/lib.rs (target/debug/deps/ravia_gpu-0123456789abcdef)\n\n"
            "running 2 tests\n"
            "test three_producer::tests::attach_exclusive ... ok\n"
            "test three_producer::tests::detach_releases ... ok\n\n"
            "test result: ok. 2 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.01s\n"
        )
        ev = results.read_cargo_package(
            good_log, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib",
            require_metadata=True,
        )
        self.assertEqual([], results.judge(ev))
        self.assertEqual(["three"], ev.report()["features"])

        # Wrong feature, wrong crate, conflicting metadata, zero cases, skipped, truncated all fail.
        wrong_feat = good_log.replace("features=three", "features=default")
        self.assertTrue(any("Feature set mismatch" in p for p in results.judge(results.read_cargo_package(
            wrong_feat, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib", require_metadata=True))))

        wrong_crate = good_log.replace("ravia_gpu", "ravia_software")
        self.assertTrue(any("Wrong crate" in p for p in results.judge(results.read_cargo_package(
            wrong_crate, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib", require_metadata=True))))

        conflicting = "[native-layer] crate=ravia_gpu features=default target=lib\n" + good_log
        self.assertTrue(any("Conflicting [native-layer] metadata" in p for p in results.judge(results.read_cargo_package(
            conflicting, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib", require_metadata=True))))

        skipped = good_log.replace("detach_releases ... ok", "detach_releases ... ignored").replace("2 passed; 0 failed; 0 ignored", "1 passed; 0 failed; 1 ignored")
        self.assertTrue(any("Skipped without a listed reason" in p for p in results.judge(results.read_cargo_package(
            skipped, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib", require_metadata=True))))

        truncated = good_log.split("test result:")[0]
        self.assertTrue(any("Truncated" in p for p in results.judge(results.read_cargo_package(
            truncated, expected_crate="ravia_gpu", expected_features=("three",), expected_target="lib", require_metadata=True))))

    def test_rust_surface_safe_impl_and_cfg_rules(self):
        mod = {"id": "native-paint", "contract_inputs": [], "private_inputs": ["native/ravia_paint/src/transform.rs"]}
        path = "native/ravia_paint/src/transform.rs"
        base = (
            "pub struct Transform2D { pub a: f32 }\n"
            "impl Transform2D {\n"
            "    pub const IDENTITY: Self = Self { a: 1.0 };\n"
            "    pub fn scale_x(self) -> f32 { let s = self.a.abs(); s }\n"
            "    pub const fn raw(self) -> f32 { self.a }\n"
            "}\n"
            '#[cfg(target_os = "macos")]\n'
            "pub unsafe fn edr(p: usize) { let _ok = p != 0; }\n"
        )
        # Body-only edit in inherent impl method and in #[cfg(...)] fn stays private.
        self.assertEqual("private", choice.classify_csharp_edit(
            path, base, base.replace("let s = self.a.abs(); s", "let v = self.a.abs(); v"), mod)["scope"])
        self.assertEqual("private", choice.classify_csharp_edit(
            path, base, base.replace("_ok", "_live"), mod)["scope"])
        # Public method rename, const value edit, const fn body edit, or #[cfg] predicate change widens to public_surface.
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, base, base.replace("a: 1.0", "a: 2.0"), mod)["scope"])
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, base, base.replace("pub fn scale_x", "pub fn axis_x"), mod)["scope"])
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, base, base.replace("pub const fn raw(self) -> f32 { self.a }", "pub const fn raw(self) -> f32 { 0.0 }"), mod)["scope"])
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, base, base.replace('target_os = "macos"', 'target_os = "ios"'), mod)["scope"])
        # Macro inside impl fails closed to unreviewed.
        with_macro = base.replace("    pub const fn raw", "    my_macro!();\n    pub const fn raw")
        self.assertEqual("unreviewed", choice.classify_csharp_edit(path, base, with_macro, mod)["scope"])

        # Associated-type `=` in private impl method must not swallow subsequent `pub const`!
        assoc_base = (
            "pub struct Foo;\n"
            "impl Foo {\n"
            "    fn helper<I: Iterator<Item = u8>>(_: I) { let _x = 1; }\n"
            "    pub const API_VERSION: u32 = 1;\n"
            "}\n"
        )
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, assoc_base, assoc_base.replace("API_VERSION: u32 = 1", "API_VERSION: u32 = 2"), mod)["scope"])
        self.assertEqual("private", choice.classify_csharp_edit(
            path, assoc_base, assoc_base.replace("_x = 1", "_y = 1"), mod)["scope"])

        # Mutating #[cfg(...)] on a private top-level fn or private impl method widens to public_surface.
        priv_cfg_base = (
            '#[cfg(target_os = "macos")]\n'
            "fn priv_os() { let _a = 1; }\n"
            "pub struct Bar;\n"
            "impl Bar {\n"
            '    #[cfg(feature = "three")]\n'
            "    fn priv_m() { let _b = 1; }\n"
            "}\n"
        )
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, priv_cfg_base, priv_cfg_base.replace('target_os = "macos"', 'target_os = "ios"'), mod)["scope"])
        self.assertEqual("public_surface", choice.classify_csharp_edit(
            path, priv_cfg_base, priv_cfg_base.replace('feature = "three"', 'feature = "other"'), mod)["scope"])

    def test_mixed_and_public_three_producer_edits_keep_consumers_in_quick(self):
        files, manifest_data = _w6_fixture_world()
        headless = "native/ravia_gpu/src/headless.rs"
        three = "native/ravia_native/src/three_producer.rs"
        # Mixed private edit (headless + façade three_producer) takes exact union in quick.
        tree = _mem_tree(files)
        manifest = planner.normalize(manifest_data, ROOT)
        g = graph.build(tree, manifest)
        diffs_mixed = {
            headless: (files[headless], files[headless].replace("let ok = true; ok", "let v = true; v")),
            three: (files[three], files[three].replace("claimed", "owned")),
        }
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="w6", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        for p in sorted(diffs_mixed):
            snap.add(p, "unstaged: modified")
        plan_m = planner.compose(snap, g, g, manifest, file_diffs=diffs_mixed)
        quick_m = choice.quick(plan_m, manifest, ROOT)
        self.assertEqual({"fmt.rust", "test.native.gpu", "test.native.consumers"},
                         {c["check"] for c in quick_m.chosen.values()})

        # Public surface edit on three_producer widens to rust.coverage.default (which subsumes test.native.consumers).
        after_pub = files[three].replace("pub fn make_producer", "pub fn make_producer_v2")
        self.assertNotEqual(files[three], after_pub)
        diffs_pub = {three: (files[three], after_pub)}
        snap_p = changes.Snapshot(base, fingerprint="f" * 64)
        snap_p.add(three, "unstaged: modified")
        plan_p = planner.compose(snap_p, g, g, manifest, file_diffs=diffs_pub)
        self.assertEqual("public_surface", plan_p["edit_classifications"][three]["scope"])
        quick_p = choice.quick(plan_p, manifest, ROOT)
        self.assertIn("rust.coverage.default", {c["check"] for c in quick_p.chosen.values()})

    def test_transitive_forbidden_external_crate_and_duplicate_local_aliases(self):
        # 1. Transitive wgpu via an intermediate crate in ravia_software fails check_native_crate_boundaries.
        files, manifest_data = _w6_fixture_world()
        files["native/ravia_paint/Cargo.toml"] += 'wgpu = "24"\n'
        tree = _mem_tree(files)
        manifest = planner.normalize(manifest_data, ROOT)
        g = graph.build(tree, manifest)
        dep_probs, _ = boundaries.check_forbidden_dependencies(None, manifest, tree, g)
        self.assertTrue(any("ravia_software" in p and "wgpu" in p for p in dep_probs), dep_probs)

        # 2. Missing unconditional ravia_three or ravia_software in ravia_native/Cargo.toml fails boundary check.
        files2, manifest_data2 = _w6_fixture_world()
        files2["native/ravia_native/Cargo.toml"] = files2["native/ravia_native/Cargo.toml"].replace(
            'ravia_three = { path = "../ravia_three" }\n', "",
        )
        tree2 = _mem_tree(files2)
        manifest2 = planner.normalize(manifest_data2, ROOT)
        g2 = graph.build(tree2, manifest2)
        dep_probs2, _ = boundaries.check_forbidden_dependencies(None, manifest2, tree2, g2)
        self.assertTrue(any("unconditional dependency 'ravia_three'" in p for p in dep_probs2), dep_probs2)

        # 3. H1 regression: duplicate local package aliases (ravia_software + ravia_software_mobile) fail.
        files3, manifest_data3 = _w6_fixture_world()
        files3["native/ravia_native/Cargo.toml"] += (
            '\n[target.\'cfg(target_os = "ios")\'.dependencies]\n'
            'ravia_software_mobile = { package = "ravia_software", path = "../ravia_software" }\n'
        )
        tree3 = _mem_tree(files3)
        manifest3 = planner.normalize(manifest_data3, ROOT)
        g3 = graph.build(tree3, manifest3)
        dep_probs3, _ = boundaries.check_forbidden_dependencies(None, manifest3, tree3, g3)
        self.assertTrue(any("Duplicate local dependency names" in p and "ravia_software" in p for p in dep_probs3), dep_probs3)

        # 4. L1 regression: native-software allowlist rejects unauthorized external crate (metal) & build.rs.
        files4, manifest_data4 = _w6_fixture_world()
        files4["native/ravia_software/Cargo.toml"] += 'metal = "0.31"\n'
        files4["native/ravia_software/build.rs"] = "fn main() {}\n"
        tree4 = _mem_tree(files4)
        manifest4 = planner.normalize(manifest_data4, ROOT)
        g4 = graph.build(tree4, manifest4)
        dep_probs4, _ = boundaries.check_forbidden_dependencies(None, manifest4, tree4, g4)
        self.assertTrue(any("native-software" in p and "metal" in p for p in dep_probs4), dep_probs4)
        self.assertTrue(any("Forbidden build script for native-software" in p for p in dep_probs4), dep_probs4)

    def test_portable_platform_strips_char_and_raw_strings_and_checks_sibling_portable_files(self):
        # L5: '"' char literal and r#"..."# raw string with embedded quote must not hide OS SDK imports.
        files, manifest_data = _w6_fixture_world()
        files["native/ravia_gpu/src/platform/mod.rs"] = (
            'pub fn quote() -> char { \'"\' }\n'
            'use metal::Device;\n'
        )
        files["native/ravia_gpu/src/platform/common.rs"] = (
            'pub const RAW: &str = r#"contains " quote"#;\n'
            'use ash::vk;\n'
        )
        tree = _mem_tree(files)
        probs = boundaries.check_portable_platform_abstractions(tree)
        self.assertTrue(any("platform/mod.rs" in p and "metal" in p for p in probs), probs)
        self.assertTrue(any("platform/common.rs" in p and "ash" in p for p in probs), probs)

    def test_widened_choice_does_not_drop_uncovered_path_when_closest_is_none(self):
        # L4: if route_covered is non-empty and closest(node) is None, uncovered widened path stays unchecked.
        files, manifest_data = _w6_fixture_world()
        tree = _mem_tree(files)
        manifest = planner.normalize(manifest_data, ROOT)
        g = graph.build(tree, manifest)
        headless = "native/ravia_gpu/src/headless.rs"
        scene = "native/ravia_three/src/scene.rs"
        base = changes.Baseline(sha="a" * 40, head="b" * 40, branch="w6", source="fixture")
        snap = changes.Snapshot(base, fingerprint="f" * 64)
        snap.add(headless, "unstaged: modified")
        snap.add(scene, "unstaged: modified")
        after_headless = files[headless].replace("pub fn submit", "pub fn submit_v2")
        self.assertNotEqual(files[headless], after_headless)
        diffs = {
            headless: (files[headless], after_headless),
            scene: (files[scene], files[scene].replace("let k = n; k", "let v = n; v")),
        }
        plan = planner.compose(snap, g, g, manifest, file_diffs=diffs)
        self.assertEqual("public_surface", plan["edit_classifications"][headless]["scope"])
        # Keep only fmt.rust and test.native.three (with empty builds & non-headless reasons) so closest(node) is None.
        plan["checks"] = [
            (
                {**c, "builds": [], "reasons": [r for r in c["reasons"] if not r.startswith(headless)]}
                if c["check"] == "test.native.three"
                else c
            )
            for c in plan["checks"]
            if c["check"] in ("fmt.rust", "test.native.three")
        ]
        quick = choice.quick(plan, manifest, ROOT)
        self.assertIn("test.native.three", {c["check"] for c in quick.chosen.values()})
        self.assertTrue(
            any(headless in str(u) for u in quick.unchecked),
            f"headless.rs silently dropped: chosen={quick.chosen} unchecked={quick.unchecked}",
        )


if __name__ == "__main__":
    unittest.main()
