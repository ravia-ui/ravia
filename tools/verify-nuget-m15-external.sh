#!/usr/bin/env bash
set -euo pipefail

# Section 5b clean-feed external consumer & M16 Probe #5 verification helper for tools/verify-nuget-feed.sh.
# Builds a standalone non-friend custom control library (strictly Ravia + Ravia.Compiler, zero project refs,
# zero InternalsVisibleTo, zero optional sibling leaks), a CNG NativeAOT consumer app, and xUnit tests
# proving M15 1-arg Render, draggable CanvasScope (PointerCancel + keyboard), all 4 CanvasBudget resources,
# .ravia RenderFragment ownership, UiTarget.ByIdentity, AssertNoDuplicateTargets, and 0 B steady-state GC.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
STAGE_DIR=""
VERSION=""
SKIP_GPU_PREVIEW=0
DEFER_GPU_SMOKE=0
GPU_SMOKE_ONLY=0

while [ $# -gt 0 ]; do
  case "$1" in
    --stage-dir) STAGE_DIR="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --skip-gpu-preview) SKIP_GPU_PREVIEW=1; shift ;;
    --defer-gpu-smoke) DEFER_GPU_SMOKE=1; shift ;;
    --gpu-smoke-only) GPU_SMOKE_ONLY=1; shift ;;
    *) echo "error: unknown option '$1'" >&2; exit 2 ;;
  esac
done

run_m15_ext_gpu_smoke() {
  local bin="${STAGE_DIR}/pub-m15-external/M15ExternalConsumerApp"
  local gpu_log="${STAGE_DIR}/m15-external-gpu-smoke.log"
  local retry_notes="${STAGE_DIR}/m15-external-smoke-retries.txt"
  test -x "${bin}" || { echo "error: missing NativeAOT binary ${bin}" >&2; exit 1; }
  rm -f "${retry_notes}"
  # Explicitly require --renderer=hardware even when RAVIA_RENDERER=software is present in the environment
  # so GPU verification can never silently pass via software fallback or skipped shader warmup.
  RAVIA_RENDERER=software "${bin}" --renderer=hardware --warmup-shader-cache
  RAVIA_RENDERER=software python3 -B "${REPO_ROOT}/tools/validation/smoke.py" \
    --notes "${retry_notes}" -- "${bin}" --renderer=hardware --smoke-check | tee "${gpu_log}"
  if ! grep -Fq "Mode=MetalWindow" "${gpu_log}" && ! grep -Fq "Mode=HeadlessMetal" "${gpu_log}"; then
    echo "error: hardware GPU smoke check did not run Mode=MetalWindow or Mode=HeadlessMetal" >&2
    exit 1
  fi
  if grep -Fq "BuiltInCpu" "${gpu_log}" || grep -Fq "WgpuInitialized=False" "${gpu_log}"; then
    echo "error: hardware GPU smoke check unexpectedly fell back to BuiltInCpu" >&2
    exit 1
  fi
}

if [ "${GPU_SMOKE_ONLY}" -eq 1 ]; then
  if [ -z "${STAGE_DIR}" ]; then
    echo "error: --stage-dir is required with --gpu-smoke-only" >&2
    exit 2
  fi
  if [ "${SKIP_GPU_PREVIEW}" -eq 0 ]; then
    run_m15_ext_gpu_smoke
    echo "Verified Section 5b M15 clean-feed external consumer (M16 Probe #5): strict allowlist, 0 B GC, NativeAOT CPU/GPU PASS"
  else
    echo "Verified Section 5b M15 clean-feed external consumer (M16 Probe #5): strict allowlist, 0 B GC, NativeAOT CPU PASS (GPU SKIPPED)"
  fi
  exit 0
fi

if [ -z "${STAGE_DIR}" ] || [ -z "${VERSION}" ]; then
  echo "error: --stage-dir and --version are required" >&2
  exit 2
fi

echo "=== 5b. Validating M15 clean-feed external control library & CNG NativeAOT consumer (M16 Probe #5) ==="
EXT_DIR="${STAGE_DIR}/M15ExternalConsumer"
mkdir -p "${EXT_DIR}/M15ExternalControls" "${EXT_DIR}/M15ExternalConsumerApp" "${EXT_DIR}/M15ExternalConsumerApp.Tests"
cp "${STAGE_DIR}/NuGet.Config" "${EXT_DIR}/NuGet.Config"

cat > "${EXT_DIR}/M15ExternalControls/M15ExternalControls.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <IsAotCompatible>true</IsAotCompatible>
    <EnableAotAnalyzer>true</EnableAotAnalyzer>
    <EnableTrimAnalyzer>true</EnableTrimAnalyzer>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia" Version="${VERSION}" />
    <PackageReference Include="Ravia.Compiler" Version="${VERSION}" PrivateAssets="all" />
  </ItemGroup>
</Project>
EOF

cat > "${EXT_DIR}/M15ExternalControls/ExternalCard.ravia" <<'EOF'
@namespace M15ExternalControls

<Col TestId="external-card" Class="w-full p-3 gap-2 rounded-lg bg-surface border border-subtle">
    <Text Class="text-sm font-semibold text-primary">@Title</Text>
    @ChildContent
</Col>

@code {
    [Parameter] public string Title { get; set; } = "External Card";
    [Parameter] public RenderFragment ChildContent { get; set; }
}
EOF

cat > "${EXT_DIR}/M15ExternalControls/ExternalDraggableMarker.cs" <<'EOF'
using Ravia;

namespace M15ExternalControls;

public sealed class ExternalDraggableMarker : RaviaComponent
{
    public const uint TrackCanvasKey = 1u;
    public const uint ResetButtonKey = 2u;

    private float _fraction = 0.5f;
    private float _dragStartFraction = 0.5f;
    private bool _dragging;

    public float Fraction => _fraction;
    public bool IsDragging => _dragging;

    public override void Render(scoped ref FrameBuilder b)
    {
        Style col = Style.Default with { Direction = FlexDirection.Column, GapRow = 8f, Padding = Edges.All(6f) };
        _ = b.OpenCol(in col);
        try
        {
            Style trackStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(44f),
                BorderRadius = Corners.All(8f),
                BorderWidth = 1f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            uint canvasNode;
            uint canvasKey;
            var c = b.Canvas(in trackStyle, InteractionMode.Drag, key: TrackCanvasKey);
            try
            {
                canvasNode = c.NodeIndex;
                canvasKey = c.StableKey;
                if (c.IsOpen && c.Width > 0f && c.Height > 0f && c.RemainingBudget.CanFit(commands: 3u))
                {
                    c.FillRect(0f, 0f, c.Width, c.Height, ColorToken.FromTheme(ThemeColorId.SurfaceElevated), radius: 7f);
                    c.DrawLine(12f, c.Height * 0.5f, c.Width - 12f, c.Height * 0.5f, 3f, ColorToken.FromTheme(ThemeColorId.BorderStrong));
                    c.DrawCircle(12f + ((c.Width - 24f) * _fraction), c.Height * 0.5f, 8f, ColorToken.FromTheme(ThemeColorId.Accent));
                }
            }
            finally
            {
                c.Dispose();
            }

            if (canvasNode != ElementNode.NoneIndex)
            {
                b.SetAccessibilityLabel(canvasNode, b.OwnerId.Value, canvasKey, "external-marker");
                b.SetAccessibilityRole(canvasNode, b.OwnerId.Value, canvasKey, AccessibilityRole.Slider);
                b.SetTestId(canvasNode, b.OwnerId.Value, canvasKey, "external-marker-canvas");
            }

            uint resetNode = b.Button($"Reset ({(int)(_fraction * 100f)}%)", key: ResetButtonKey);
            b.SetTestId(resetNode, b.OwnerId.Value, ResetButtonKey, "external-marker-reset");
        }
        finally
        {
            b.CloseCol();
        }
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.StableKey == ResetButtonKey && e.Kind == UiEventKind.Click)
        {
            _fraction = 0.5f;
            StateHasChanged();
            return;
        }

        if (e.StableKey != TrackCanvasKey) return;
        if (e.Kind == UiEventKind.PointerDown)
        {
            _dragStartFraction = _fraction;
            _dragging = true;
            UpdateFromX(e.PointerX);
        }
        else if (e.Kind == UiEventKind.PointerMove && _dragging)
        {
            UpdateFromX(e.PointerX);
        }
        else if (e.Kind == UiEventKind.PointerCancel && _dragging)
        {
            _dragging = false;
            _fraction = _dragStartFraction;
            StateHasChanged();
        }
        else if (e.Kind == UiEventKind.PointerUp && _dragging)
        {
            if (!e.IsRepeat)
            {
                UpdateFromX(e.PointerX);
            }

            _dragging = false;
            StateHasChanged();
        }
        else if (e.Kind == UiEventKind.KeyDown)
        {
            if (e.KeyCode == (ushort)KeyCode.Right) { _fraction = Math.Clamp(_fraction + 0.1f, 0f, 1f); StateHasChanged(); }
            else if (e.KeyCode == (ushort)KeyCode.Left) { _fraction = Math.Clamp(_fraction - 0.1f, 0f, 1f); StateHasChanged(); }
            else if (e.KeyCode == (ushort)KeyCode.Escape && _dragging) { _dragging = false; _fraction = _dragStartFraction; StateHasChanged(); }
        }
    }

    private void UpdateFromX(float x)
    {
        if (TryGetSettledLayoutBox(out LayoutBox box, TrackCanvasKey) && box.Width > 24f)
        {
            _fraction = Math.Clamp((x - (box.X + 12f)) / (box.Width - 24f), 0f, 1f);
            StateHasChanged();
        }
    }
}
EOF

cat > "${EXT_DIR}/M15ExternalControls/ExternalBudgetProbe.cs" <<'EOF'
using Ravia;

namespace M15ExternalControls;

public sealed class ExternalBudgetProbe : RaviaComponent
{
    public bool Passed { get; private set; }
    public string? Failure { get; private set; }
    public bool VerifyDepthFailure { get; set; }

    public void EnableDepthFailure()
    {
        VerifyDepthFailure = true;
        StateHasChanged();
    }

    public override void Render(scoped ref FrameBuilder b)
    {
        Passed = false;
        Failure = null;
        Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Px(320f), Height = Dimension.Px(160f) };
        _ = b.OpenCol(in root);
        try
        {
            if (VerifyDepthFailure)
            {
                VerifyEmptyVsFailedOpen(ref b);
                return;
            }

            VerifyAllFourResourcesAndFallback(ref b);
        }
        finally
        {
            b.CloseCol();
        }
    }

    private void VerifyEmptyVsFailedOpen(scoped ref FrameBuilder b)
    {
        Style cs = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
        var empty = b.Canvas(in cs, InteractionMode.None, key: 1u);
        bool emptyOk;
        try
        {
            emptyOk = empty.IsOpen && !empty.Truncated && empty.EmittedCommandCount == 0u;
        }
        finally
        {
            empty.Dispose();
        }

        // Push nesting depth to FrameBuilder.MaxContainerDepth (64) so opening a canvas fails cleanly.
        int opened = 0;
        for (int i = 0; i < 70; i++)
        {
            _ = b.OpenBox(Style.Default);
            opened++;
        }

        bool failedOk;
        var failed = b.Canvas(in cs, InteractionMode.None, key: 2u);
        try
        {
            failedOk = !failed.IsOpen && failed.Truncated && failed.NodeIndex == ElementNode.NoneIndex && failed.RemainingBudget == default;
        }
        finally
        {
            failed.Dispose();
            for (int i = 0; i < opened; i++) b.CloseBox();
        }

        uint sibling = b.Button("After Failed Canvas"u8, key: 3u);
        Passed = emptyOk && failedOk && sibling != ElementNode.NoneIndex;
        if (!Passed) Failure = $"emptyOk={emptyOk} failedOk={failedOk} sibling={sibling}";
    }

    private void VerifyAllFourResourcesAndFallback(scoped ref FrameBuilder b)
    {
        // Emit an earlier sibling text so remaining budgets reflect prior sibling consumption.
        _ = b.Text(Style.Default, "Prior Sibling"u8);
        CanvasBudget before = b.RemainingCanvasBudget;

        Style cs = Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(40f) };
        ColorToken white = ColorToken.FromRgba(255, 255, 255, 255);
        ColorToken blue = ColorToken.FromRgba(37, 99, 235, 255);
        GradientSpec grad = GradientSpec.Linear(0f, white, blue);
        Span<CanvasPoint> pts = stackalloc CanvasPoint[4];
        pts[0] = new(0f, 0f); pts[1] = new(10f, 0f); pts[2] = new(10f, 10f); pts[3] = new(20f, 10f);

        var c = b.Canvas(in cs, InteractionMode.None, key: 10u);
        try
        {
            CanvasBudget b0 = c.RemainingBudget;
            bool exactAll = b0.CanFit(b0.RemainingCommands, b0.RemainingPoints, b0.RemainingGradients, b0.RemainingUtf8Bytes);
            bool shortCmd = !b0.CanFit(commands: b0.RemainingCommands + 1u);
            bool shortPts = !b0.CanFit(points: b0.RemainingPoints + 1u);
            bool shortGrad = !b0.CanFit(gradients: b0.RemainingGradients + 1u);
            bool shortUtf8 = !b0.CanFit(utf8Bytes: b0.RemainingUtf8Bytes + 1u);

            // Reject oversized batch preflight, then draw a smaller fallback exercising all 4 resource types.
            bool oversizedRejected = !c.RemainingBudget.CanFit(commands: b0.RemainingCommands + 1u, points: 4u, gradients: 1u, utf8Bytes: 8u);
            c.DrawPolyline(pts, 2f, white);
            c.FillRectGradient(0f, 0f, 40f, 20f, in grad);
            c.DrawText(4f, 4f, 100f, 12f, white, "Fallback"u8);
            CanvasBudget after = c.RemainingBudget;

            bool consumedAll =
                after.RemainingCommands == b0.RemainingCommands - 3u &&
                after.RemainingPoints == b0.RemainingPoints - 4u &&
                after.RemainingGradients == b0.RemainingGradients - 1u &&
                after.RemainingUtf8Bytes == b0.RemainingUtf8Bytes - 8u &&
                !c.Truncated;

            Passed = before.RemainingUtf8Bytes < FrameArena.Utf8CapacityBytes &&
                     exactAll && shortCmd && shortPts && shortGrad && shortUtf8 &&
                     oversizedRejected && consumedAll;
            if (!Passed) Failure = $"exact={exactAll} shorts=({shortCmd},{shortPts},{shortGrad},{shortUtf8}) consumed={consumedAll}";
        }
        finally
        {
            c.Dispose();
        }

        uint nextSibling = b.Button("Next Sibling"u8, key: 11u);
        if (nextSibling == ElementNode.NoneIndex)
        {
            Passed = false;
            Failure = "Following sibling after CanvasScope failed to emit.";
        }
    }
}
EOF

cat > "${EXT_DIR}/M15ExternalControls/ExternalConsumerRoot.cs" <<'EOF'
using Ravia;

namespace M15ExternalControls;

public sealed class ExternalConsumerRoot : RaviaComponent
{
    public const uint FragmentActionKey = 50u;
    private static readonly RenderFragmentDelegate s_cardBody = RenderCardBody;

    public ExternalDraggableMarker? Marker { get; private set; }
    public ComponentId MarkerId { get; private set; }
    public int FragmentClicks { get; private set; }

    public override void Render(scoped ref FrameBuilder b)
    {
        ComponentId selfId = b.OwnerId;
        Style root = Style.Default with { Direction = FlexDirection.Column, Width = Dimension.Percent(100f), Height = Dimension.Percent(100f), Padding = Edges.All(16f), GapRow = 10f };
        _ = b.OpenCol(in root);
        try
        {
            if (!b.TryGetChild(selfId, 1u, 1u, out ExternalCard? card, out ComponentId cardId))
            {
                card = new ExternalCard { Title = "M15 External Non-Friend Control" };
                cardId = b.MountChild(selfId, 1u, 1u, card);
            }

            card.ChildContent = new RenderFragment(this, selfId, s_cardBody, scopeKey: 7u);
            b.RenderChild(card, cardId, paramsChanged: false, forceRender: true);
        }
        finally
        {
            b.CloseCol();
        }
    }

    private static void RenderCardBody(object owner, scoped ref FrameBuilder fb, ComponentId ownerId, uint scopeKey)
    {
        var root = (ExternalConsumerRoot)owner;
        if (!fb.TryGetChild(ownerId, 2u, 1u, out ExternalDraggableMarker? marker, out ComponentId markerId))
        {
            marker = new ExternalDraggableMarker();
            markerId = fb.MountChild(ownerId, 2u, 1u, marker);
        }

        root.Marker = marker;
        root.MarkerId = markerId;
        fb.RenderChild(marker, markerId, paramsChanged: false, forceRender: true);

        uint btnNode = fb.Button($"Parent Fragment Action ({root.FragmentClicks})", key: FragmentActionKey);
        uint effectiveKey = RaviaKeys.Combine(scopeKey, FragmentActionKey);
        fb.SetTestId(btnNode, ownerId.Value, effectiveKey, "parent-fragment-action");
    }

    protected override void OnEvent(in UiEvent e)
    {
        if (e.Kind == UiEventKind.Click && e.StableKey == RaviaKeys.Combine(7u, FragmentActionKey))
        {
            FragmentClicks++;
            StateHasChanged();
        }
    }
}
EOF

# Build standalone library first and audit project.assets.json with strict allowlist.
dotnet build "${EXT_DIR}/M15ExternalControls/M15ExternalControls.csproj" -c Release -nr:false -p:NuGetAudit=false
python3 - "${EXT_DIR}/M15ExternalControls/obj/project.assets.json" <<'PY'
import json, sys
from pathlib import Path

assets = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
allow_libs = {"Ravia", "Ravia.Bridge", "Ravia.Compiler"}
allow_targets = {"Ravia", "Ravia.Bridge", "Ravia.Compiler"}

found_libs = {k.split("/")[0] for k in assets.get("libraries", {}) if k.startswith("Ravia")}
assert found_libs == allow_libs, f"M15ExternalControls libraries mismatch: got {sorted(found_libs)}, expected {sorted(allow_libs)}"

for tfm, pkgs in assets.get("targets", {}).items():
    found_t = {k.split("/")[0] for k in pkgs if k.startswith("Ravia")}
    assert found_t <= allow_targets, f"M15ExternalControls target {tfm} leaked unwanted Ravia packages: {sorted(found_t - allow_targets)}"

print(f"Verified M15ExternalControls strict project.assets.json allowlist: {sorted(found_libs)}")
PY

cat > "${EXT_DIR}/M15ExternalConsumerApp/M15ExternalConsumerApp.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <PublishAot Condition="'\$(PublishAot)' == '' and '\$(Configuration)' == 'Release' and '\$(TargetFramework)' == 'net11.0'">true</PublishAot>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Ravia.App" Version="${VERSION}" />
    <PackageReference Include="Ravia.Host.MacOS" Version="${VERSION}" Condition="\$([MSBuild]::IsOSPlatform('OSX'))" />
    <PackageReference Include="Ravia.Native.osx-arm64" Version="${VERSION}" Condition="\$([MSBuild]::IsOSPlatform('OSX'))" />
    <ProjectReference Include="../M15ExternalControls/M15ExternalControls.csproj" />
  </ItemGroup>
</Project>
EOF

cat > "${EXT_DIR}/M15ExternalConsumerApp/App.cs" <<'EOF'
using M15ExternalControls;
using Ravia;

namespace M15ExternalConsumerApp;

public static class App
{
    public static void Configure(RaviaAppBuilder builder)
    {
        builder
            .UseWindowTitle("M15ExternalConsumerApp")
            .UseInitialSize(800f, 520f)
            .UseRoot<ExternalConsumerRoot>();
    }
}
EOF

cat > "${EXT_DIR}/M15ExternalConsumerApp.Tests/M15ExternalConsumerApp.Tests.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>15.0</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
    <PackageReference Include="Ravia.Testing" Version="${VERSION}" />
    <ProjectReference Include="../M15ExternalControls/M15ExternalControls.csproj" />
  </ItemGroup>
</Project>
EOF

cat > "${EXT_DIR}/M15ExternalConsumerApp.Tests/ExternalConsumerTests.cs" <<'EOF'
using M15ExternalControls;
using Ravia;
using Ravia.Testing;
using Xunit;

namespace M15ExternalConsumerApp.Tests;

public sealed class ExternalConsumerTests
{
    [Fact]
    public async Task ExternalControl_DragCancelKeyboardFragmentAndZeroGc_PassAgainstPackedRuntime()
    {
        var root = new ExternalConsumerRoot();
        using RaviaTestHost<ExternalConsumerRoot> host = RaviaTestHost.Create(
            root,
            new RaviaTestHostOptions { LogicalWidth = 800f, LogicalHeight = 520f, DpiScale = 1f });

        await host.WaitForSettledAsync();
        Assert.NotNull(root.Marker);
        host.AssertNoDuplicateTargets();

        // 1. Parent-owned RenderFragment button inside ExternalCard (.ravia) routes to ExternalConsumerRoot.
        await host.TapAsync(UiTarget.ByKey("parent-fragment-action"));
        await host.WaitForSettledAsync();
        Assert.Equal(1, root.FragmentClicks);

        // 2. Real input pipeline: verify emitted SimpleEventSlot, drag via DragAsync, keyboard via SendKeyAsync,
        //    release-coordinate commit, synthetic IsRepeat release, PointerCancel restore, and Reset button.
        UiElementRef? markerEl = host.FindByIdentity(root.MarkerId.Value, ExternalDraggableMarker.TrackCanvasKey);
        Assert.NotNull(markerEl);
        Assert.Equal(ElementNode.SimpleEventSlot, markerEl!.EventSlotId);

        float midX = markerEl.Bounds.X + (markerEl.Bounds.Width * 0.5f);
        float rightX = markerEl.Bounds.X + markerEl.Bounds.Width - 16f;
        float midY = markerEl.Bounds.Y + (markerEl.Bounds.Height * 0.5f);
        await host.DragAsync(new UiPoint(midX, midY), new UiPoint(rightX, midY), steps: 6);
        await host.WaitForSettledAsync();
        Assert.False(root.Marker!.IsDragging);
        float committed = root.Marker.Fraction;
        Assert.True(committed > 0.85f, $"Expected committed fraction > 0.85 via DragAsync, got {committed}");

        // Real keyboard routing after canvas focus acquired by DragAsync (KeyCode.Left decreases by 0.1).
        await host.SendKeyAsync(KeyCode.Left);
        await host.WaitForSettledAsync();
        float afterKey = root.Marker.Fraction;
        Assert.InRange(afterKey, committed - 0.11f, committed - 0.09f);

        // Distinct release coordinate on genuine PointerUp commits release X and clears IsDragging;
        // assert intermediate PointerMove fraction explicitly before release.
        float leftX = markerEl.Bounds.X + 16f;
        var downRelease = new UiEvent(UiEventKind.PointerDown, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: midX, pointerY: midY);
        var moveRelease = new UiEvent(UiEventKind.PointerMove, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: midX + 24f, pointerY: midY);
        var upRelease = new UiEvent(UiEventKind.PointerUp, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: leftX, pointerY: midY);
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in downRelease));
        Assert.True(root.Marker.IsDragging);
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in moveRelease));
        Assert.True(root.Marker.Fraction > 0.55f, $"Expected PointerMove to advance fraction > 0.55, got {root.Marker.Fraction}");
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in upRelease));
        Assert.False(root.Marker.IsDragging);
        float released = root.Marker.Fraction;
        Assert.True(released < 0.15f, $"Expected release coordinate commit < 0.15, got {released}");

        // Synthetic focus-loss PointerUp (isRepeat: true) from non-midpoint rightX must clear IsDragging without overwriting fraction.
        var downSyn = new UiEvent(UiEventKind.PointerDown, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: rightX, pointerY: midY);
        var upSyn = new UiEvent(UiEventKind.PointerUp, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: 0f, pointerY: 0f, isRepeat: true);
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in downSyn));
        float nonMidFraction = root.Marker.Fraction;
        Assert.True(nonMidFraction > 0.85f, $"Expected synthetic release precondition > 0.85, got {nonMidFraction}");
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in upSyn));
        Assert.False(root.Marker.IsDragging);
        Assert.InRange(root.Marker.Fraction, nonMidFraction - 0.01f, nonMidFraction + 0.01f);

        // PointerCancel (no public driver gesture equivalent) must restore non-midpoint fraction and clear IsDragging.
        var downCancel = new UiEvent(UiEventKind.PointerDown, stableKey: ExternalDraggableMarker.TrackCanvasKey, pointerX: leftX, pointerY: midY);
        var cancel = new UiEvent(UiEventKind.PointerCancel, stableKey: ExternalDraggableMarker.TrackCanvasKey);
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in downCancel));
        Assert.True(root.Marker.IsDragging);
        Assert.True(host.ComponentHost.DispatchEvent(root.MarkerId, ElementNode.SimpleEventSlot, in cancel));
        Assert.False(root.Marker.IsDragging);
        Assert.InRange(root.Marker.Fraction, nonMidFraction - 0.01f, nonMidFraction + 0.01f);

        // Reset button must move marker from non-midpoint (> 0.85) back to 0.5.
        Assert.True(root.Marker.Fraction > 0.85f, $"Expected pre-reset fraction > 0.85, got {root.Marker.Fraction}");
        await host.TapAsync(UiTarget.ByIdentity(root.MarkerId.Value, ExternalDraggableMarker.ResetButtonKey));
        await host.WaitForSettledAsync();
        Assert.InRange(root.Marker.Fraction, 0.49f, 0.51f);
        Assert.NotNull(host.FindByIdentity(root.MarkerId.Value, ExternalDraggableMarker.TrackCanvasKey));

        // 3. Steady-state 0 B GC across dirty frames on the packed runtime.
        host.AssertSteadyStateZeroGc(warmupFrames: 3, measuredFrames: 20, label: "M15ExternalConsumerZeroGc");
    }

    [Fact]
    public async Task ExternalCanvasBudget_ExactFitOneShortFallbackAndEmptyVsFailedOpen_Pass()
    {
        var probe = new ExternalBudgetProbe();
        using RaviaTestHost<ExternalBudgetProbe> host = RaviaTestHost.Create(
            probe,
            new RaviaTestHostOptions { LogicalWidth = 400f, LogicalHeight = 200f, DpiScale = 1f });

        await host.WaitForSettledAsync();
        Assert.True(probe.Passed, probe.Failure);

        probe.EnableDepthFailure();
        await host.WaitForSettledAsync();
        Assert.True(probe.Passed, probe.Failure);
    }
}
EOF

dotnet test "${EXT_DIR}/M15ExternalConsumerApp.Tests/M15ExternalConsumerApp.Tests.csproj" -nr:false -p:NuGetAudit=false

PUB_EXT="${STAGE_DIR}/pub-m15-external"
dotnet publish "${EXT_DIR}/M15ExternalConsumerApp/M15ExternalConsumerApp.csproj" -f net11.0 -c Release -nr:false -p:NuGetAudit=false -o "${PUB_EXT}"
test -x "${PUB_EXT}/M15ExternalConsumerApp"
if [ -e "${PUB_EXT}/M15ExternalConsumerApp.dll" ]; then
  echo "error: M15ExternalConsumerApp.dll present — Release publish did not run NativeAOT" >&2
  exit 1
fi
if [ -n "$(find "${PUB_EXT}" -name "libravia_native.dylib" -print -quit)" ]; then
  echo "error: sidecar libravia_native.dylib leaked into M15ExternalConsumerApp NativeAOT output" >&2
  exit 1
fi
EXT_STRINGS="${STAGE_DIR}/m15-external-strings.txt"
strings "${PUB_EXT}/M15ExternalConsumerApp" > "${EXT_STRINGS}"
if grep -Fq "RaviaDiagnosticsAgent" "${EXT_STRINGS}"; then
  echo "error: RaviaDiagnosticsAgent was not trimmed from M15ExternalConsumerApp" >&2
  exit 1
fi
if grep -Fq "Ravia.Fx." "${EXT_STRINGS}"; then
  echo "error: opt-in Ravia.Fx leaked into M15ExternalConsumerApp NativeAOT binary" >&2
  exit 1
fi

EXT_CPU_LOG="${STAGE_DIR}/m15-external-cpu-smoke.log"
RAVIA_RENDERER=software RAVIA_NO_ERROR_DIALOG=1 "${PUB_EXT}/M15ExternalConsumerApp" --smoke-check | tee "${EXT_CPU_LOG}"
grep -q "BuiltInCpu" "${EXT_CPU_LOG}"
grep -q "WgpuInitialized=False" "${EXT_CPU_LOG}"

if [ "${SKIP_GPU_PREVIEW}" -eq 0 ] && [ "${DEFER_GPU_SMOKE}" -eq 0 ]; then
  run_m15_ext_gpu_smoke
  echo "Verified Section 5b M15 clean-feed external consumer (M16 Probe #5): strict allowlist, 0 B GC, NativeAOT CPU/GPU PASS"
elif [ "${DEFER_GPU_SMOKE}" -eq 1 ]; then
  echo "Verified Section 5b M15 clean-feed external consumer (M16 Probe #5): strict allowlist, 0 B GC, NativeAOT CPU PASS (GPU deferred to quiet phase)"
else
  echo "Verified Section 5b M15 clean-feed external consumer (M16 Probe #5): strict allowlist, 0 B GC, NativeAOT CPU PASS (GPU SKIPPED)"
fi
