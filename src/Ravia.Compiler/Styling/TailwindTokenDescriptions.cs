namespace Ravia.Compiler.Styling;

internal readonly struct RaviaPrimitiveMetadata
{
    public readonly string Name;
    public readonly string Summary;
    public readonly string[] Attributes;

    public RaviaPrimitiveMetadata(string name, string summary, string[] attributes)
    {
        Name = name;
        Summary = summary;
        Attributes = attributes;
    }
}

internal static class TailwindTokenDescriptions
{
    private static readonly string[] CommonAttrs =
    {
        "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "AriaLabel", "Selectable", "GestureEager", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave",
        "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnWheel", "OnFocus", "OnBlur", "OnKeyDown", "OnKeyUp",
        "OnPinchStart", "OnPinchUpdate", "OnPinchEnd", "OnPanStart", "OnPanUpdate", "OnPanEnd", "OnDoubleTap", "OnLongPress",
        "OnSecondaryPanStart", "OnSecondaryPanUpdate", "OnSecondaryPanEnd",
    };

    public static readonly RaviaPrimitiveMetadata[] Primitives =
    {
        new("Row", "Horizontal Flexbox container (`FlexDirection.Row`, honors `flex-row-reverse`).", CommonAttrs),
        new("Col", "Vertical Flexbox container (`FlexDirection.Column`, honors `flex-col-reverse`).", CommonAttrs),
        new("Column", "Alias for `<Col>` — vertical Flexbox container (`FlexDirection.Column`).", CommonAttrs),
        new("Box", "Generic Flexbox/visual primitive for cards, dividers, badges, and spacers.", CommonAttrs),
        new("Text", "OS-shaped UTF-8 text leaf with zero-GC interpolation, custom variable fonts, color emoji, and single-line `truncate`/`text-fade` support.", CommonAttrs),
        new("RichText", "Inline attributed multi-span text container wrapping mixed `<Span>` fonts, weights, colors, decorations, color emoji, and clickable links with 0 B GC.", CommonAttrs),
        new("Span", "Inline attributed text run inside `<RichText>` supporting typography tokens and clickable `OnClick` links.", new[] { "Class", "OnClick" }),
        new("SelectionArea", "Non-focusable read-only multi-node text selection container painting native selection quads behind glyphs with `Cmd/Ctrl+A` and `Cmd/Ctrl+C` clipboard copy.", new[] { "Class", "Style", "@key", "TestId", "AriaLabel" }),
        new("SelectionOptOut", "Container opting its entire descendant subtree out of enclosing `<SelectionArea>` selection and clipboard copy.", new[] { "Class", "Style", "@key", "TestId", "AriaLabel" }),
        new("Button", "Interactive focusable button with automatic focus ring and centered label defaults.", CommonAttrs),
        new("ScrollView", "Hardware-clipped scroll viewport with Apple rubber-band / Android fling physics, imperative `RaviaScrollController`, pull-to-refresh, `OnEndReached` paging, and native `flex-col-reverse` bottom anchoring.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "AriaLabel", "Direction", "ShowScrollbar", "ScrollbarVisibility", "ScrollToEndKey", "Controller", "IsRefreshing", "PullToRefreshThreshold", "EndReachedThreshold", "OnScroll", "OnRefresh", "OnEndReached", "OnContextMenu" }),
        new("Virtualize", "Variable-extent windowed list (`O(visible)` nodes, `Orientation=\"Vertical\"` or `\"Horizontal\"`) inside `<ScrollView>` with optional `EnsureVisibleIndex` scroll-into-view.",
            new[] { "Items", "Context", "Orientation", "ItemSize", "Overscan", "ResetKey", "EnsureVisibleIndex", "EnsureVisibleMargin", "EnsureVisibleKey", "@key" }),
        new("TextInput", "Single-line UTF-8 text input (desktop IME + pooled mobile `UITextField`/`EditText` overlay).",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "AriaLabel", "Value", "@bind-Value", "@bind-Value:event", "@bind-Value:after", "Placeholder", "IsPassword", "ReadOnly", "Autofill", "OnInput", "OnChange", "OnSubmit", "OnFocus", "OnBlur", "OnContextMenu" }),
        new("TextArea", "Multi-line wrapped UTF-8 text area with vertical scrolling, multi-line selection, wrapped IME preedit, and `Cmd/Ctrl+Enter` submit.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "AriaLabel", "Value", "@bind-Value", "@bind-Value:event", "@bind-Value:after", "Placeholder", "Rows", "ReadOnly", "OnInput", "OnChange", "OnSubmit", "OnFocus", "OnBlur", "OnKeyDown", "OnScroll", "OnContextMenu" }),
        new("Icon", "Monochrome vector icon (`Name=\"RaviaIcon\"`, custom SVG `Path`, or embedded `Src=\"asset://{PackageId}/...\"`) rasterized into the GPU glyph atlas with `O(1)` theme color tinting.",
            new[] { "Name", "Path", "Src", "ViewBox", "StrokeWidth", "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "AriaLabel", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnFocus", "OnBlur", "OnKeyDown" }),
        new("Popover", "Single-pass anchored overlay escaping `<ScrollView>` clips with auto-flip and optional focus trap.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "AriaLabel", "IsOpen", "Placement", "Offset", "DismissOnOutsideClick", "TrapFocus", "OnClose" }),
        new("Tooltip", "Single-pass hover/focus tooltip anchored to its parent element.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "AriaLabel", "Placement", "Offset" }),
        new("Image", "Zero-LOH async decoded image (`object-cover`/`contain`/`fill`/`none`) with instant `ThumbHash`/`BlurHash` placeholders, first-load GPU cross-fade (`TransitionMs`), gapless source swaps (`Gapless`), focal/zoom UV crop (`FocalX`/`FocalY`/`Zoom`/`Crop`), physical decode ceilings (`DecodeWidth`/`DecodeHeight`/`MaxDecodeEdge`), and bounded LRU GPU cache.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "Alt", "AriaLabel", "Src", "Asset", "Fit", "Placeholder", "ThumbHash", "BlurHash", "TransitionMs", "Gapless", "DecodeWidth", "DecodeHeight", "MaxDecodeEdge", "FocalX", "FocalY", "Zoom", "Crop", "OnLoad", "OnError", "OnContextMenu" }),
        new("SvgImage", "Multi-color vector SVG image rasterized via pure-Rust `resvg` at physical HiDPI pixel size into the bounded GPU image cache (`Src` or inline `Svg` + `CacheKey`) with optional decode ceilings (`DecodeWidth`/`DecodeHeight`/`MaxDecodeEdge`).",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "Alt", "AriaLabel", "Src", "Svg", "CacheKey", "Fit", "Placeholder", "DecodeWidth", "DecodeHeight", "MaxDecodeEdge", "FocalX", "FocalY", "Zoom", "Crop", "OnLoad", "OnError", "OnContextMenu" }),
        new("GpuViewport", "Zero-copy offscreen `wgpu` texture & custom WGSL render-pass container (`IGpuViewport`) supporting direct `.ravia` HUD overlays at 120 Hz.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "Viewport", "AriaLabel", "GestureEager", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnWheel", "OnFocus", "OnBlur", "OnKeyDown", "OnPinchStart", "OnPinchUpdate", "OnPinchEnd", "OnPanStart", "OnPanUpdate", "OnPanEnd", "OnSecondaryPanStart", "OnSecondaryPanUpdate", "OnSecondaryPanEnd", "OnDoubleTap", "OnLongPress" }),
        new("VideoSurface", "Low-level zero-copy single-pass hardware YUV (`NV12`/`P010`) video surface with automatic `<NativeHost>` DRM underlay fallback (`DrmProtected=\"true\"`). For batteries-included playback with aspect-fit and transport controls, use `<Video>` from `Ravia.Video`.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "Source", "Controller", "Playing", "Muted", "Loop", "Volume", "PlaybackRate", "DrmProtected", "AriaLabel", "OnStateChanged", "OnTimeUpdated", "OnEnded", "OnError", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnFocus", "OnBlur", "OnKeyDown" }),
        new("NativeHost", "Underlay escape hatch punching an anti-aliased transparent hole (`alpha = 0`) for OS-restricted surfaces (e.g., hardware DRM video) while keeping `.ravia` controls cleanly on top.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "TestId", "Host", "AriaLabel", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnScroll", "OnFocus", "OnBlur", "OnKeyDown" }),
        new("SystemMaterial", "Behind-window OS vibrancy material container (`NSGlassEffectView` / `NSVisualEffectView` on macOS, Mica/Wayland seam, progressive CSS fallback on `Ravia.Web`) degrading to an opaque fallback surface when unavailable or under reduced transparency.",
            new[] { "Material", "FallbackColor", "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "AriaLabel", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnFocus", "OnBlur", "OnKeyDown", "OnKeyUp" }),
        new("CascadingValue", "Zero-GC ambient context provider cascading a typed value (`Value`, optional `TValue`, `Name`, `IsFixed`) to descendant `[CascadingParameter]` properties.",
            new[] { "Value", "TValue", "Name", "IsFixed", "@key" }),
        new("StyleScope", "Lexical zero-GC M16 design-system style scope pushing a named `@scope` onto the active render scope chain without introducing a layout wrapper node.",
            new[] { "Name", "ScopeId", "@key" }),
        new("LayoutBox", "Measured-bounds container exposing its settled `Ravia.LayoutBox` via `Context` (default `bounds`) for container-adaptive layouts with 0 B GC.",
            new[] { "Class", "Style", "Variant", "Unstyled", "Context", "@key", "TestId", "AriaLabel" }),
        new("Canvas", "Hardware-accelerated 2D vector drawing primitive (`OnPaint=\"Method(ref CanvasDrawContext[, float, float])\"`) with zero-GC `FrameArena` draw-lists, rotated nested rounded clips, and optional `.ravia` overlay children.",
            new[] { "Class", "Style", "Variant", "Unstyled", "@key", "HeroKey", "TestId", "AriaLabel", "OnPaint", "GestureEager", "OnClick", "OnContextMenu", "OnPointerEnter", "OnPointerLeave", "OnPointerDown", "OnPointerMove", "OnPointerUp", "OnWheel", "OnPinchStart", "OnPinchUpdate", "OnPinchEnd", "OnPanStart", "OnPanUpdate", "OnPanEnd", "OnSecondaryPanStart", "OnSecondaryPanUpdate", "OnSecondaryPanEnd", "OnDoubleTap", "OnLongPress", "OnFocus", "OnBlur", "OnKeyDown", "OnKeyUp" }),
        new("Draggable", "Zero-GC, zero-boxing in-app drag source staging a typed `Payload` with optional inline `<Feedback>` `OverlayPortal`.",
            new[] { "Class", "Style", "@key", "TestId", "AriaLabel", "Payload", "Trigger", "OnDragStart", "OnDragEnd", "OnClick", "OnContextMenu" }),
        new("DropTarget", "Zero-GC, zero-boxing in-app drop zone receiving typed `TPayload` drags with `CanAccept`, `OnDragEnter`, `OnDragOver`, `OnDragLeave`, and `OnDrop` (`DropEventArgs` inverse-transformed local coordinates).",
            new[] { "Class", "Style", "@key", "TestId", "AriaLabel", "TPayload", "CanAccept", "OnDragEnter", "OnDragOver", "OnDragLeave", "OnDrop" }),
        new("Feedback", "Inline dragged ghost visual child slot inside `<Draggable>` rendered into a non-occluding `OverlayPortal` while actively dragging.",
            Array.Empty<string>()),
        new("ShortcutScope", "Window/route-scoped keyboard shortcut container dispatching chords in LIFO order with modal focus-trap scoping and `<TextInput>` deferral.",
            new[] { "Class", "Style", "@key", "TestId", "AriaLabel", "Bindings", "Active" }),
    };

    private static readonly Dictionary<string, string> ExactDescriptions = new(StringComparer.Ordinal)
    {
        ["hidden"] = "Removes element and subtree from layout, painting, hit-testing, focus, and accessibility (`StyleFlags.DisplayNone`).",
        ["flex"] = "Restores visible Flexbox display (clears `StyleFlags.DisplayNone` and CSS Grid flags).",
        ["block"] = "Restores visible layout display (clears `StyleFlags.DisplayNone` and CSS Grid flags).",
        ["grid"] = "Enables CSS Grid container layout (`StyleFlags.DisplayGrid`) powered by `taffy`.",
        ["grid-auto-fit-xs"] = "Responsive CSS Grid `repeat(auto-fit, minmax(120px, 1fr))` column tracks.",
        ["grid-auto-fit-sm"] = "Responsive CSS Grid `repeat(auto-fit, minmax(160px, 1fr))` column tracks.",
        ["grid-auto-fit-md"] = "Responsive CSS Grid `repeat(auto-fit, minmax(220px, 1fr))` column tracks.",
        ["grid-auto-fit-lg"] = "Responsive CSS Grid `repeat(auto-fit, minmax(280px, 1fr))` column tracks.",
        ["grid-auto-fit-xl"] = "Responsive CSS Grid `repeat(auto-fit, minmax(340px, 1fr))` column tracks.",
        ["col-span-full"] = "Spans a CSS Grid item across all columns (`grid-column: 1 / -1`).",
        ["ripple"] = "Enables single-pass GPU SDF tap ripple tinted with `ThemeColorId.TextPrimary` (`0` relayouts, `0 B` GC).",
        ["ripple-accent"] = "Enables single-pass GPU SDF tap ripple tinted with `ThemeColorId.Accent` (`0` relayouts, `0 B` GC).",
        ["ripple-none"] = "Disables GPU SDF tap ripple on this element.",
        ["cursor-auto"] = "Inherits desktop mouse cursor from nearest explicit ancestor or control default (`CursorStyle.Auto`).",
        ["cursor-default"] = "Standard system arrow cursor (`CursorStyle.Default`).",
        ["cursor-pointer"] = "Pointing hand cursor (`CursorStyle.Pointer`).",
        ["cursor-text"] = "I-beam text cursor (`CursorStyle.Text`).",
        ["cursor-grab"] = "Open-hand grab cursor (`CursorStyle.Grab`).",
        ["cursor-grabbing"] = "Closed-hand dragging cursor (`CursorStyle.Grabbing`).",
        ["cursor-move"] = "Omnidirectional move cursor (`CursorStyle.Move`).",
        ["cursor-crosshair"] = "Precision studio/canvas crosshair cursor (`CursorStyle.Crosshair`).",
        ["cursor-not-allowed"] = "Prohibited / drop-rejected cursor (`CursorStyle.NotAllowed`).",
        ["cursor-ew-resize"] = "Horizontal east-west resize cursor (`CursorStyle.ResizeEw`).",
        ["cursor-ns-resize"] = "Vertical north-south resize cursor (`CursorStyle.ResizeNs`).",
        ["cursor-nwse-resize"] = "Diagonal NW-SE resize cursor (`CursorStyle.ResizeNwse`).",
        ["cursor-nesw-resize"] = "Diagonal NE-SW resize cursor (`CursorStyle.ResizeNesw`).",
        ["flex-row"] = "Horizontal Flexbox direction (`FlexDirection.Row`).",
        ["flex-col"] = "Vertical Flexbox direction (`FlexDirection.Column`).",
        ["flex-row-reverse"] = "Reversed horizontal Flexbox direction (`FlexDirection.RowReverse`).",
        ["flex-col-reverse"] = "Reversed vertical Flexbox direction (`FlexDirection.ColumnReverse`); enables native bottom-anchored scroll physics on `<ScrollView>`.",
        ["flex-1"] = "Grow and shrink equally from `0px` basis (`flex: 1 1 0px`).",
        ["flex-auto"] = "Grow and shrink from automatic basis (`flex: 1 1 auto`).",
        ["flex-none"] = "Fixed natural size (`flex: 0 0 auto`).",
        ["grow"] = "Allow item to grow to fill remaining space (`FlexGrow = 1`).",
        ["grow-0"] = "Prevent item from growing (`FlexGrow = 0`).",
        ["shrink"] = "Allow item to shrink when container is tight (`FlexShrink = 1`).",
        ["shrink-0"] = "Prevent item from shrinking (`FlexShrink = 0`).",
        ["flex-wrap"] = "Wrap flex items onto multiple lines (`FlexWrap.Wrap`).",
        ["flex-nowrap"] = "Keep flex items on a single line (`FlexWrap.NoWrap`).",
        ["flex-wrap-reverse"] = "Wrap flex items in reverse cross-axis order (`FlexWrap.WrapReverse`).",
        ["overflow-hidden"] = "Clip overflowing children and glyphs to the inner padding-box (`OverflowMode.Clip`).",
        ["overflow-clip"] = "Clip overflowing children and glyphs to the inner padding-box (`OverflowMode.Clip`).",
        ["overflow-visible"] = "Allow children to paint outside container bounds (`OverflowMode.Visible`).",
        ["overflow-scroll"] = "Clip and enable scrolling (`OverflowMode.Scroll`).",
        ["whitespace-normal"] = "Allow normal word/glyph wrapping (`Wrap::WordOrGlyph`).",
        ["whitespace-nowrap"] = "Disable line wrapping (`StyleFlags.TextNoWrap` / `Wrap::None`).",
        ["text-ellipsis"] = "Truncate overflowing single-line text with `…` when combined with `whitespace-nowrap` (`StyleFlags.TextEllipsis`).",
        ["text-clip"] = "Disable ellipsis truncation (`StyleFlags.TextEllipsis` cleared).",
        ["truncate"] = "Shorthand for `overflow-hidden whitespace-nowrap text-ellipsis` (clips and appends `…`).",
        ["text-fade"] = "Smooth right/bottom local-space alpha fade-out when text overflows its bounds (`TextOverflow.Fade`).",
        ["text-scale-none"] = "Opts this text node out of `OsTextScale` accessibility scaling (`NodeExtFlags.IgnoreTextScale`).",
        ["text-left"] = "Aligns each visual text line to the physical left edge regardless of RTL (`TextAlign.Start` + `NodeLayoutFlags.TextAlignPhysical`).",
        ["text-start"] = "Aligns each visual text line logically to the inline-start edge (`TextAlign.Start`, flips in RTL).",
        ["text-center"] = "Centers each visual text line horizontally (`TextAlign.Center`).",
        ["text-right"] = "Aligns each visual text line to the physical right edge regardless of RTL (`TextAlign.End` + `NodeLayoutFlags.TextAlignPhysical`).",
        ["text-end"] = "Aligns each visual text line logically to the inline-end edge (`TextAlign.End`, flips in RTL).",
        ["dir-ltr"] = "Forces Left-to-Right reading and Flexbox layout direction (`TextDirection.Ltr`) for this element and its subtree (`b.PushDirection`).",
        ["dir-rtl"] = "Forces Right-to-Left reading and Flexbox layout direction (`TextDirection.Rtl`) for this element and its subtree (`b.PushDirection`).",
        ["dir-auto"] = "Applies UAX #9 first-strong BiDi paragraph direction heuristic (`TextDirection.Auto`) for `<Text>`/`<RichText>`.",
        ["ps-safe"] = "Additive inline-start OS safe-area padding (`Left` in LTR, `Right` in RTL).",
        ["pe-safe"] = "Additive inline-end OS safe-area padding (`Right` in LTR, `Left` in RTL).",
        ["border-8"] = "Uniform `8px` SDF border stroke width (`Style.BorderWidth = 8f`).",
        ["italic"] = "Applies italic font styling (`NodeExtFlags.Italic`).",
        ["not-italic"] = "Clears italic font styling.",
        ["underline"] = "Renders a snapped underline decoration bar beneath text (`NodeExtFlags.Underline`).",
        ["no-underline"] = "Clears underline text decoration.",
        ["line-through"] = "Renders a snapped strikethrough decoration bar across text (`NodeExtFlags.Strikethrough`).",
        ["no-line-through"] = "Clears strikethrough text decoration.",
        ["tabular-nums"] = "Enables uniform-width tabular digits (`tnum`) pre-wrap (`NodeExtFlags.TabularNums`).",
        ["normal-nums"] = "Disables tabular figures (`tnum`).",
        ["font-sans"] = "Resets custom font family override back to the default OS sans-serif family.",
        ["font-thin"] = "Sets variable/static font weight to `100` (Thin).",
        ["font-extralight"] = "Sets variable/static font weight to `200` (Extra Light).",
        ["font-light"] = "Sets variable/static font weight to `300` (Light).",
        ["font-extrabold"] = "Sets variable/static font weight to `800` (Extra Bold).",
        ["font-black"] = "Sets variable/static font weight to `900` (Black).",
        ["tracking-tighter"] = "Sets extra letter spacing to `-0.8px` pre-wrap (`NodeExt.LetterSpacingPx`).",
        ["tracking-tight"] = "Sets extra letter spacing to `-0.4px` pre-wrap (`NodeExt.LetterSpacingPx`).",
        ["tracking-normal"] = "Resets extra letter spacing to `0px` (`NodeExt.LetterSpacingPx`).",
        ["tracking-wide"] = "Sets extra letter spacing to `+0.4px` pre-wrap (`NodeExt.LetterSpacingPx`).",
        ["tracking-wider"] = "Sets extra letter spacing to `+0.8px` pre-wrap (`NodeExt.LetterSpacingPx`).",
        ["tracking-widest"] = "Sets extra letter spacing to `+1.6px` pre-wrap (`NodeExt.LetterSpacingPx`).",
        ["pt-safe"] = "Additive top OS safe-area inset (`SafeAreaInsets.Top`, e.g. Dynamic Island / status bar).",
        ["pr-safe"] = "Additive right OS safe-area inset (`SafeAreaInsets.Right`).",
        ["pb-safe"] = "Additive bottom OS safe-area inset (`SafeAreaInsets.Bottom`, home indicator).",
        ["pl-safe"] = "Additive left OS safe-area inset (`SafeAreaInsets.Left`).",
        ["p-safe"] = "Additive OS safe-area padding on all four edges.",
        ["px-safe"] = "Additive horizontal OS safe-area padding (`Left` + `Right`).",
        ["py-safe"] = "Additive vertical OS safe-area padding (`Top` + `Bottom`).",
        ["pb-keyboard"] = "Additive bottom padding matching `max(SafeAreaInsets.Bottom, KeyboardBottom)` for mobile IME avoidance.",
        ["aspect-auto"] = "Unconstrained Flexbox aspect ratio (`AspectRatioPreset.None`).",
        ["aspect-square"] = "Fixed `1:1` square Flexbox aspect ratio (`AspectRatioPreset.Square`).",
        ["aspect-video"] = "Fixed `16:9` widescreen video Flexbox aspect ratio (`AspectRatioPreset.Video`).",
        ["bg-none"] = "Clears any analytical GPU gradient fill on this element.",
        ["bg-radial"] = "Enables an analytical GPU radial gradient fill composited source-over `Style.Background`.",
        ["bg-gradient-to-t"] = "Analytical GPU linear gradient directed upward (`0deg`).",
        ["bg-gradient-to-tr"] = "Analytical GPU linear gradient directed to top-right (`45deg`).",
        ["bg-gradient-to-r"] = "Analytical GPU linear gradient directed rightward (`90deg`).",
        ["bg-gradient-to-br"] = "Analytical GPU linear gradient directed to bottom-right (`135deg`).",
        ["bg-gradient-to-b"] = "Analytical GPU linear gradient directed downward (`180deg`).",
        ["bg-gradient-to-bl"] = "Analytical GPU linear gradient directed to bottom-left (`225deg`).",
        ["bg-gradient-to-l"] = "Analytical GPU linear gradient directed leftward (`270deg`).",
        ["bg-gradient-to-tl"] = "Analytical GPU linear gradient directed to top-left (`315deg`).",
        ["aspect-4/3"] = "Fixed `4:3` photo Flexbox aspect ratio (`AspectRatioPreset.Photo`).",
        ["aspect-9/16"] = "Fixed `9:16` vertical portrait Flexbox aspect ratio (`AspectRatioPreset.Portrait`).",
        ["transition"] = "Smoothly transitions colors, opacity, shadow, and transform at 120 Hz with 0 Flexbox relayouts (`TransitionProperty.Default`).",
        ["transition-none"] = "Disables declarative Tailwind transitions (`TransitionProperty.None`).",
        ["transition-all"] = "Smoothly transitions colors, opacity, shadow, transform, and border-radius with 0 Flexbox relayouts (`TransitionProperty.All`).",
        ["transition-colors"] = "Smoothly interpolates background, border, text, and shadow colors, restoring `ThemeColorId` upon settling (`TransitionProperty.Colors`).",
        ["transition-opacity"] = "Smoothly interpolates post-layout GPU opacity (`TransitionProperty.Opacity`).",
        ["transition-shadow"] = "Smoothly interpolates analytic SDF shadow offset, blur, spread, and color (`TransitionProperty.Shadow`).",
        ["transition-transform"] = "Smoothly interpolates post-layout GPU translation and scale (`TransitionProperty.Transform`).",
        ["transition-layout"] = "Automatic same-frame 0-flicker FLIP layout/position gliding via post-layout GPU translates (`TransitionProperty.Layout`, spring default; honors explicit `duration-*`/`ease-*`/`ease-spring`; 0 extra Flexbox relayouts).",
        ["ease-linear"] = "Linear transition timing curve (`EasingCurve.Linear`).",
        ["ease-in"] = "CSS ease-in cubic-Bézier timing curve (`EasingCurve.EaseIn`).",
        ["ease-out"] = "CSS ease-out cubic-Bézier timing curve (`EasingCurve.EaseOut`).",
        ["ease-in-out"] = "CSS ease-in-out cubic-Bézier timing curve (`EasingCurve.EaseInOut`).",
        ["ease-spring"] = "Damped harmonic spring timing for scalar/transform/opacity transition channels (`SpringConfig.Default`).",
        ["animate-none"] = "Disables built-in looping preset animation (`PresetAnimation.None`).",
        ["animate-spin"] = "Continuous 360° clockwise GPU vertex rotation (`PresetAnimation.Spin`, 1.0 s period; auto-prunes when hidden and pauses in background).",
        ["animate-pulse"] = "Smooth opacity pulse `1.0 ↔ 0.5` (`PresetAnimation.Pulse`, 2.0 s full cycle; 0 B GC).",
        ["animate-bounce"] = "Smooth vertical GPU bounce `0 ↔ -6 pt` (`PresetAnimation.Bounce`, 1.0 s full cycle; 0 B GC).",
        ["animate-ping"] = "Expanding scale + fade ripple (`PresetAnimation.Ping`, 1.0 s period; 0 B GC).",
        ["animate-shimmer-none"] = "Clears any instanced specular shimmer overlay (`NodeFxPatchMask.ClearShimmer`).",
        ["animate-shimmer-slow"] = "Slow sweeping specular shimmer overlay (`speed = 0.5`; freezes deterministically under `PrefersReducedMotion` / Low Power Mode).",
        ["animate-shimmer"] = "Instanced specular shimmer highlight overlay (`speed = 1.0`, `angle = 0.45 rad`; freezes deterministically under `PrefersReducedMotion` / Low Power Mode).",
        ["animate-shimmer-fast"] = "Fast sweeping specular shimmer overlay (`speed = 2.0`; freezes deterministically under `PrefersReducedMotion` / Low Power Mode).",
        ["bg-dither"] = "Enables 8-bit anti-banding Interleaved Gradient Noise (IGN) dither (`NodeFxPatchMask.Dither`, 0 animation ticks).",
        ["bg-dither-none"] = "Clears 8-bit anti-banding IGN dither (`NodeFxPatchMask.ClearDither`).",
        ["bg-grain-none"] = "Clears procedural film grain overlay (`NodeFxPatchMask.ClearGrain`).",
        ["bg-grain-sm"] = "Subtle procedural film grain overlay (`intensity = 0.03`, 0 animation ticks).",
        ["bg-grain"] = "Procedural film grain overlay (`intensity = 0.06`, 0 animation ticks).",
        ["bg-grain-md"] = "Medium procedural film grain overlay (`intensity = 0.08`, 0 animation ticks).",
        ["bg-grain-lg"] = "Strong procedural film grain overlay (`intensity = 0.14`, 0 animation ticks).",
        ["backdrop-glass-none"] = "Clears Liquid or Fluted Glass backdrop refraction (`NodeFxPatchMask.ClearBackdropGlass`).",
        ["backdrop-glass-sm"] = "Subtle Liquid Glass SDF backdrop refraction (`bevel = 10px`, dispersion + Fresnel rim; auto-degrades under `PrefersReducedTransparency`).",
        ["backdrop-glass"] = "Liquid Glass SDF backdrop refraction (`bevel = 14px`, dispersion + Fresnel bevel rim; auto-degrades under `PrefersReducedTransparency`).",
        ["backdrop-glass-md"] = "Medium Liquid Glass SDF backdrop refraction (`bevel = 14px`, dispersion + Fresnel bevel rim).",
        ["backdrop-glass-lg"] = "Prominent Liquid Glass SDF backdrop refraction (`bevel = 20px`, dispersion + Fresnel bevel rim).",
        ["backdrop-glass-xl"] = "Deep Liquid Glass SDF backdrop refraction (`bevel = 28px`, dispersion + Fresnel bevel rim).",
        ["backdrop-fluted-none"] = "Clears Fluted or Liquid Glass backdrop refraction (`NodeFxPatchMask.ClearBackdropGlass`).",
        ["backdrop-fluted-sm"] = "Subtle vertical 1D sinusoidal Fluted Glass backdrop displacement (`frequency = 16`, Fresnel rim).",
        ["backdrop-fluted"] = "Vertical 1D sinusoidal Fluted Glass backdrop displacement (`frequency = 24`, Fresnel rim).",
        ["backdrop-fluted-md"] = "Medium vertical 1D sinusoidal Fluted Glass backdrop displacement (`frequency = 24`, Fresnel rim).",
        ["backdrop-fluted-lg"] = "Fine-ribbed vertical 1D sinusoidal Fluted Glass backdrop displacement (`frequency = 36`, Fresnel rim).",
        ["backdrop-fluted-h"] = "Horizontal 1D sinusoidal Fluted Glass backdrop displacement (`frequency = 24`, `angle = 90°`, Fresnel rim).",
        ["shadow-inner-none"] = "Clears analytic Gaussian inner shadows (`NodeFxPatchMask.ClearInnerShadow`).",
        ["shadow-inner-sm"] = "Subtle analytic Gaussian inner shadow (`offsetY = 1px`, `blur = 3px`).",
        ["shadow-inner"] = "Analytic Gaussian inner shadow (`offsetY = 2px`, `blur = 6px`).",
        ["shadow-inner-md"] = "Medium analytic Gaussian inner shadow (`offsetY = 3px`, `blur = 10px`).",
        ["shadow-inner-lg"] = "Deep analytic Gaussian inner shadow (`offsetY = 5px`, `blur = 16px`, `spread = 1px`).",
        ["ring-glow-none"] = "Clears outer SDF ring glow (`NodeFxPatchMask.ClearRingGlow`).",
        ["ring-glow-sm"] = "Subtle outer SDF ring glow (`radius = 4px`, `intensity = 0.75`).",
        ["ring-glow"] = "Outer SDF ring glow highlight (`radius = 8px`, `intensity = 1.0`, defaults to `ThemeColorId.FocusRing`).",
        ["ring-glow-md"] = "Medium outer SDF ring glow (`radius = 8px`, `intensity = 1.0`).",
        ["ring-glow-lg"] = "Prominent outer SDF ring glow (`radius = 14px`, `intensity = 1.35`).",
        ["ring-glow-xl"] = "Wide outer SDF ring glow (`radius = 20px`, `intensity = 1.75`).",
        ["origin-center"] = "Post-layout GPU transform pivot at center `(0.5, 0.5)`.",
        ["origin-top"] = "Post-layout GPU transform pivot at top center `(0.5, 0.0)`.",
        ["origin-top-right"] = "Post-layout GPU transform pivot at top-right `(1.0, 0.0)`.",
        ["origin-right"] = "Post-layout GPU transform pivot at center-right `(1.0, 0.5)`.",
        ["origin-bottom-right"] = "Post-layout GPU transform pivot at bottom-right `(1.0, 1.0)`.",
        ["origin-bottom"] = "Post-layout GPU transform pivot at bottom center `(0.5, 1.0)`.",
        ["origin-bottom-left"] = "Post-layout GPU transform pivot at bottom-left `(0.0, 1.0)`.",
        ["origin-left"] = "Post-layout GPU transform pivot at center-left `(0.0, 0.5)`.",
        ["origin-top-left"] = "Post-layout GPU transform pivot at top-left `(0.0, 0.0)`.",
    };

    public static string DescribeToken(string fullToken)
    {
        string prefix = string.Empty;
        string token = fullToken;
        int colonIdx = fullToken.LastIndexOf(':');
        if (colonIdx > 0)
        {
            prefix = $"[{fullToken.Substring(0, colonIdx)} variant] ";
            token = fullToken.Substring(colonIdx + 1);
        }

        if (ExactDescriptions.TryGetValue(token, out string? desc))
        {
            return prefix + desc;
        }

        if (TailwindTokenTables.FontSizes.TryGetValue(token, out float size))
        {
            return $"{prefix}Font size `{size}px`.";
        }

        if (TailwindTokenTables.FontWeights.TryGetValue(token, out ushort weight))
        {
            return $"{prefix}Font weight `{weight}`.";
        }

        if (token.StartsWith("grid-cols-", StringComparison.Ordinal))
        {
            return $"{prefix}CSS Grid fixed equal-width columns (`{token}`, powered by `taffy`).";
        }

        if (token.StartsWith("grid-auto-fit-", StringComparison.Ordinal))
        {
            return $"{prefix}CSS Grid responsive `repeat(auto-fit, minmax(..., 1fr))` column tracks (`{token}`).";
        }

        if (token.StartsWith("col-span-", StringComparison.Ordinal))
        {
            return $"{prefix}CSS Grid item column span (`{token}`).";
        }

        if (token.StartsWith("row-span-", StringComparison.Ordinal))
        {
            return $"{prefix}CSS Grid item row span (`{token}`).";
        }

        if (token.StartsWith("backdrop-glass", StringComparison.Ordinal))
        {
            return $"{prefix}Liquid Glass SDF backdrop refraction utility `{token}` (bevel refraction, dispersion & Fresnel rim; degrades under `PrefersReducedTransparency`).";
        }

        if (token.StartsWith("backdrop-fluted", StringComparison.Ordinal))
        {
            return $"{prefix}1D sinusoidal Fluted Glass backdrop displacement utility `{token}` (degrades under `PrefersReducedTransparency`).";
        }

        if (token.StartsWith("bg-grain", StringComparison.Ordinal))
        {
            return $"{prefix}Procedural film grain overlay utility `{token}` (`NodeFxPatchMask.Grain`, 0 animation ticks).";
        }

        if (token.StartsWith("bg-dither", StringComparison.Ordinal))
        {
            return $"{prefix}8-bit anti-banding IGN dither utility `{token}` (`NodeFxPatchMask.Dither`).";
        }

        if (token.StartsWith("animate-shimmer", StringComparison.Ordinal))
        {
            return $"{prefix}Instanced specular shimmer highlight utility `{token}` (freezes under `PrefersReducedMotion` / Low Power Mode).";
        }

        if (token.StartsWith("shimmer-", StringComparison.Ordinal))
        {
            return $"{prefix}Shimmer highlight color token `{token}` (`NodeFxPatch.ShimmerColor`).";
        }

        if (token.StartsWith("shadow-inner", StringComparison.Ordinal))
        {
            return $"{prefix}Analytic Gaussian inner shadow utility `{token}` (`NodeFxPatch.InnerShadow`).";
        }

        if (token.StartsWith("ring-glow", StringComparison.Ordinal))
        {
            return $"{prefix}Outer SDF ring glow utility `{token}` (`NodeFxPatchMask.RingGlow`).";
        }

        if (token.StartsWith("bg-gradient-", StringComparison.Ordinal))
        {
            return $"{prefix}Analytical GPU linear gradient direction `{token}` (zero relayouts, `O(1)` theme swap).";
        }

        if (token.StartsWith("from-", StringComparison.Ordinal) ||
            token.StartsWith("via-", StringComparison.Ordinal) ||
            token.StartsWith("to-", StringComparison.Ordinal))
        {
            return $"{prefix}Analytical GPU gradient color/position stop `{token}` (premultiplied-alpha interpolation).";
        }

        if (token.StartsWith("bg-", StringComparison.Ordinal))
        {
            return $"{prefix}Background color token `{token}` (`O(1)` GPU palette-indexed for theme tokens).";
        }

        if (token.StartsWith("text-", StringComparison.Ordinal))
        {
            return $"{prefix}Text color token `{token}`.";
        }

        if (IsPerSideBorderWidthToken(token))
        {
            return $"{prefix}Per-side Q12.4 GPU border width utility `{token}` (`NodeLayoutExt` per-side borders; `s`/`e` flip in RTL).";
        }

        if (token.StartsWith("border-", StringComparison.Ordinal))
        {
            return $"{prefix}Border color/width token `{token}`.";
        }

        if (token.StartsWith("ps-", StringComparison.Ordinal) || token.StartsWith("pe-", StringComparison.Ordinal))
        {
            return $"{prefix}Logical inline padding utility `{token}` (`ps-*` = Left in LTR / Right in RTL; `pe-*` = Right in LTR / Left in RTL).";
        }

        if (token.StartsWith("ms-", StringComparison.Ordinal) || token.StartsWith("me-", StringComparison.Ordinal) ||
            token.StartsWith("-ms-", StringComparison.Ordinal) || token.StartsWith("-me-", StringComparison.Ordinal))
        {
            return $"{prefix}Logical inline margin utility `{token}` (flips automatically in RTL; supports `-auto`).";
        }

        if (token.StartsWith("start-", StringComparison.Ordinal) || token.StartsWith("end-", StringComparison.Ordinal) ||
            token.StartsWith("-start-", StringComparison.Ordinal) || token.StartsWith("-end-", StringComparison.Ordinal))
        {
            return $"{prefix}Logical inline inset utility `{token}` (flips automatically in RTL; supports `-auto`).";
        }

        if (token is "m-auto" or "mx-auto" or "my-auto" or "mt-auto" or "mr-auto" or "mb-auto" or "ml-auto")
        {
            return $"{prefix}Flexbox auto margin utility `{token}` (expands available free space along the specified edge).";
        }

        if (token is "inset-auto" or "inset-x-auto" or "inset-y-auto" or "top-auto" or "right-auto" or "bottom-auto" or "left-auto")
        {
            return $"{prefix}CSS `auto` inset utility `{token}` (clears fixed offset along the specified edge).";
        }

        if (token.StartsWith("rounded-s", StringComparison.Ordinal) || token.StartsWith("rounded-e", StringComparison.Ordinal))
        {
            return $"{prefix}Logical RTL-aware SDF border radius utility `{token}` (flips inline start/end corners in RTL).";
        }

        if (token.StartsWith("rounded", StringComparison.Ordinal))
        {
            return $"{prefix}Analytic SDF border radius utility `{token}`.";
        }

        if (token.StartsWith("shadow", StringComparison.Ordinal) || token.StartsWith("ring", StringComparison.Ordinal))
        {
            return $"{prefix}Analytic SDF shadow / focus-ring utility `{token}`.";
        }

        if (token.StartsWith("backdrop-blur", StringComparison.Ordinal))
        {
            return $"{prefix}Dual-Kawase GPU backdrop frosted-glass blur utility `{token}` (auto-degrades on `PrefersReducedTransparency` / `PrefersHighContrast`).";
        }

        if (token.StartsWith("backdrop-saturate", StringComparison.Ordinal))
        {
            return $"{prefix}Rec. 709 GPU backdrop color saturation utility `{token}`.";
        }

        if (token.StartsWith("blur", StringComparison.Ordinal))
        {
            return $"{prefix}Dual-Kawase GPU foreground full-subtree blur utility `{token}` (0 Flexbox relayouts).";
        }

        if (token.StartsWith("opacity-", StringComparison.Ordinal))
        {
            return $"{prefix}Post-layout hierarchical GPU opacity utility `{token}` (0 Flexbox relayouts).";
        }

        if (token.StartsWith("scale-", StringComparison.Ordinal) || token.StartsWith("-scale-", StringComparison.Ordinal))
        {
            return $"{prefix}Post-layout GPU scale / reflection transform utility `{token}` (0 Flexbox relayouts).";
        }

        if (token.StartsWith("rotate-", StringComparison.Ordinal) || token.StartsWith("-rotate-", StringComparison.Ordinal))
        {
            return $"{prefix}Post-layout GPU 2D rotation transform utility `{token}` (0 Flexbox relayouts, animates smoothly via `transition-transform`).";
        }

        if (token.StartsWith("aspect-[", StringComparison.Ordinal))
        {
            return $"{prefix}Arbitrary float Flexbox aspect ratio `{token}` (`NodeExt.CustomAspectRatio`).";
        }

        if (token.StartsWith("translate-", StringComparison.Ordinal) || token.StartsWith("-translate-", StringComparison.Ordinal))
        {
            return $"{prefix}Post-layout GPU translation transform utility `{token}` (0 Flexbox relayouts).";
        }

        if (token.StartsWith("font-[", StringComparison.Ordinal) && token.EndsWith("]", StringComparison.Ordinal))
        {
            string family = token.Substring(6, token.Length - 7).Replace('_', ' ');
            return $"{prefix}Custom registered font family `{family}` (resolved via `RaviaFontRegistry` / `<RaviaFont>`).";
        }

        if (token.StartsWith("duration-", StringComparison.Ordinal))
        {
            return $"{prefix}Declarative transition duration utility `{token}`.";
        }

        return $"{prefix}Ravia compile-time Tailwind utility `{token}`.";
    }

    private static bool IsPerSideBorderWidthToken(string token)
    {
        if (!token.StartsWith("border-", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = token.Substring("border-".Length);
        int dash = rest.IndexOf('-');
        string head = dash >= 0 ? rest.Substring(0, dash) : rest;
        if (head is not ("t" or "r" or "b" or "l" or "x" or "y" or "s" or "e"))
        {
            return false;
        }

        if (dash < 0)
        {
            return true;
        }

        string tail = rest.Substring(dash + 1);
        return tail is "0" or "2" or "4" or "8" ||
            (tail.StartsWith("[", StringComparison.Ordinal) && tail.EndsWith("px]", StringComparison.Ordinal));
    }

    public static string DescribeToken(string fullToken, CustomThemeModel customTheme)
    {
        string baseDesc = DescribeToken(fullToken);
        if (!customTheme.HasColors)
        {
            return baseDesc;
        }

        string token = fullToken;
        int lastColon = token.LastIndexOf(':');
        string variantPrefix = lastColon >= 0 ? token.Substring(0, lastColon + 1) : string.Empty;
        if (lastColon >= 0)
        {
            token = token.Substring(lastColon + 1);
        }

        string? colorPart = null;
        string? channelName = null;
        if (token.StartsWith("shadow-inner-", StringComparison.Ordinal)) { colorPart = token.Substring(13); channelName = "Inner shadow"; }
        else if (token.StartsWith("ring-glow-", StringComparison.Ordinal)) { colorPart = token.Substring(10); channelName = "Ring glow"; }
        else if (token.StartsWith("shimmer-", StringComparison.Ordinal)) { colorPart = token.Substring(8); channelName = "Shimmer highlight"; }
        else if (token.StartsWith("bg-", StringComparison.Ordinal)) { colorPart = token.Substring(3); channelName = "Background"; }
        else if (token.StartsWith("text-", StringComparison.Ordinal)) { colorPart = token.Substring(5); channelName = "Text"; }
        else if (token.StartsWith("border-", StringComparison.Ordinal)) { colorPart = token.Substring(7); channelName = "Border"; }
        else if (token.StartsWith("ring-", StringComparison.Ordinal)) { colorPart = token.Substring(5); channelName = "Focus ring"; }
        else if (token.StartsWith("shadow-", StringComparison.Ordinal)) { colorPart = token.Substring(7); channelName = "Shadow"; }
        else if (token.StartsWith("from-", StringComparison.Ordinal)) { colorPart = token.Substring(5); channelName = "Gradient start"; }
        else if (token.StartsWith("via-", StringComparison.Ordinal)) { colorPart = token.Substring(4); channelName = "Gradient midpoint"; }
        else if (token.StartsWith("to-", StringComparison.Ordinal)) { colorPart = token.Substring(3); channelName = "Gradient end"; }

        if (colorPart is not null && channelName is not null)
        {
            int slash = colorPart.IndexOf('/');
            string colorName = slash >= 0 ? colorPart.Substring(0, slash) : colorPart;
            string opacitySuffix = slash >= 0 ? $" at `{colorPart.Substring(slash + 1)}%` opacity" : string.Empty;
            if (customTheme.TryGetCustomColor(colorName, out CustomThemeColorEntry entry))
            {
                string prefix = variantPrefix.Length > 0 ? $"Under `{variantPrefix}`: " : string.Empty;
                return $"{prefix}{channelName} custom `@theme` color `{entry.TokenName}`{opacitySuffix} (GPU slot `{entry.SlotIndex}`, Light `#{entry.LightRgba8:X8}`, Dark `#{entry.DarkRgba8:X8}`, `O(1)` theme swap).";
            }
        }

        return baseDesc;
    }

    public static IReadOnlyDictionary<string, string> GetExactTokenDescriptions() => ExactDescriptions;

    public static bool TryGetPrimitive(string tagName, out RaviaPrimitiveMetadata metadata)
    {
        for (int i = 0; i < Primitives.Length; i++)
        {
            if (string.Equals(Primitives[i].Name, tagName, StringComparison.Ordinal))
            {
                metadata = Primitives[i];
                return true;
            }
        }

        metadata = default;
        return false;
    }
}
