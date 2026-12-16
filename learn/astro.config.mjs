import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import { remarkBaseLinks } from './plugins/remark-base-links.mjs';
import { remarkRaviaSnippets } from './plugins/remark-ravia-snippets.mjs';

const SITE_BASE = '/ravia';

export default defineConfig({
  site: 'https://ravia-ui.github.io',
  base: SITE_BASE,
  outDir: './_site',
  markdown: {
    remarkPlugins: [remarkRaviaSnippets, [remarkBaseLinks, SITE_BASE]],
  },
  integrations: [
    starlight({
      title: 'Ravia UI',
      description: 'GPU-accelerated declarative .ravia (Razor-based) UI for C# 15 / .NET 11+ NativeAOT.',
      favicon: '/favicon.svg',
      logo: {
        light: './src/assets/ravia-lockup-horizontal-light.svg',
        dark: './src/assets/ravia-lockup-horizontal-dark.svg',
        replacesTitle: true,
      },
      customCss: ['./src/styles/ravia.css'],
      expressiveCode: {
        themes: ['github-dark-default', 'github-light-default'],
        styleOverrides: {
          borderRadius: '0.6rem',
        },
      },
      social: [
        { icon: 'github', label: 'GitHub', href: 'https://github.com/ravia-ui/ravia' },
      ],
      sidebar: [
        {
          label: 'Overview',
          items: [
            { label: 'Overview of Ravia UI', slug: 'overview' },
            { label: 'Architecture & Rendering', slug: 'overview/architecture' },
            { label: "What's New & Roadmap", slug: 'overview/whats-new' },
          ],
        },
        {
          label: 'Tutorials',
          items: [
            { label: 'Build your first app', slug: 'tutorials/first-app' },
            { label: 'Searchable 5,000-row list', slug: 'tutorials/interactive-list' },
            { label: 'Bounded image gallery & IME', slug: 'tutorials/image-gallery' },
          ],
        },
        {
          label: 'Components & Controls',
          items: [
            { label: 'Components (.ravia / .razor)', slug: 'components' },
            { label: 'Lifecycle, state & @key', slug: 'components/lifecycle-and-state' },
            { label: 'Generics, Directives & Logical RTL', slug: 'guides/generics-directives-and-rtl-tokens' },
            { label: 'Events, focus & keyboard', slug: 'components/events-and-focus' },
            { label: 'ErrorBoundary & Text Editing (Undo/UAX #29)', slug: 'components/error-boundary-and-text-editing' },
            { label: 'Fluent FrameBuilder API', slug: 'components/fluent-builder' },
            {
              label: 'Built-in Controls',
              items: [
                { label: 'Layout, Text & Bare Markup', slug: 'components/controls/layout-primitives' },
                { label: 'Button', slug: 'components/controls/button' },
                { label: 'ScrollView', slug: 'components/controls/scroll-view' },
                { label: 'Virtualize', slug: 'components/controls/virtualize' },
                { label: 'TextInput & macOS IME', slug: 'components/controls/text-input' },
                { label: 'Popover & Tooltip', slug: 'components/controls/overlays' },
                { label: 'Navigation, Shells & Adaptive Overlays', slug: 'components/controls/navigation-and-overlays' },
                { label: 'Compile-Time @page Typed Routing', slug: 'guides/typed-page-routing' },
                { label: 'Declarative <Link>/<NavLink> & Universal Links', slug: 'guides/links-and-universal-links' },
                { label: 'Form, Picker, Media & Validation Controls', slug: 'components/controls/form-and-media-controls' },
                { label: 'Slivers & Core Form/Tab Controls', slug: 'guides/slivers-and-core-controls' },
                { label: 'Pickers, Chips, Accordion, TreeView, Drawer & Submenus', slug: 'guides/pickers-trees-and-menus' },
                { label: 'Interactive Lists, Viewers & Grid', slug: 'guides/interactive-lists-viewers-and-grid' },
                { label: 'Image & GPU Cache', slug: 'components/controls/image' },
                { label: 'Image Placeholders (ThumbHash/BlurHash) & Cross-Fade', slug: 'guides/image-placeholders-and-transitions' },
                { label: 'Canvas, Gestures, DnD, Cursors & Shortcuts', slug: 'components/controls/canvas-gestures-shortcuts' },
                { label: 'DataGrid (2D Virtualized Grid)', slug: 'components/controls/datagrid' },
                { label: 'Maps (2D Slippy Map & GPX)', slug: 'components/controls/maps' },
                { label: 'MapLibre (Vector & 3D Globe Maps)', slug: 'components/controls/maplibre' },
                { label: 'GpuViewport & Custom WGSL', slug: 'components/controls/gpu-viewport' },
                { label: 'Video & NativeHost', slug: 'components/controls/video-and-native-host' },
                { label: 'WebView & Native Overlays', slug: 'guides/webview-and-native-overlays' },
                { label: 'WebView Local Bundles (ravia-asset://) & Typed JSON RPC', slug: 'guides/webview-local-bundles-and-typed-rpc' },
                { label: 'Camera: Photo, Video & Lenses', slug: 'guides/camera-photo-video-and-lenses' },
                { label: 'Audio: SFX, Streaming & Mic Capture', slug: 'guides/audio-sfx-streaming-and-capture' },
                { label: 'Billing & Push Notifications', slug: 'guides/billing-and-push-notifications' },
                { label: 'A2UI (Generative UI v1.0)', slug: 'components/controls/a2ui' },
              ],
            },
          ],
        },
        {
          label: 'Styling & Motion',
          items: [
            { label: 'Tailwind utility reference', slug: 'styling/tailwind-tokens' },
            { label: 'Typography, RichText & SelectionArea', slug: 'styling/typography-richtext-selection' },
            { label: 'BiDi, RTL Layout & Per-Side Borders', slug: 'guides/bidi-rtl-and-borders' },
            { label: 'Gradients, Crop, Rotation, SvgImage & Offscreen', slug: 'styling/visuals-svg-and-offscreen-export' },
            { label: 'Vector Canvas, Animated Images & Lottie', slug: 'guides/canvas-animated-lottie' },
            { label: 'Theming & O(1) swaps', slug: 'styling/theming' },
            { label: 'Animations & transitions', slug: 'styling/animations' },
          ],
        },
        {
          label: '3D (Ravia.Three)',
          items: [
            { label: 'Ravia.Three overview', slug: 'three' },
            { label: 'Your first scene', slug: 'three/first-scene' },
            { label: 'Lights and materials', slug: 'three/lights-and-materials' },
            { label: 'Textures', slug: 'three/textures' },
            { label: 'Shadows', slug: 'three/shadows' },
            { label: 'Environments and reflections', slug: 'three/environments' },
            { label: 'Canvas and video textures', slug: 'three/dynamic-textures' },
            { label: 'Inspect a glTF document', slug: 'three/gltf-loading' },
            { label: 'Pick a mesh', slug: 'three/interaction-picking' },
            { label: 'Coming from React Three Fiber', slug: 'three/r3f-to-ravia' },
            { label: 'Coming from three.js', slug: 'three/threejs-to-ravia' },
          ],
        },
        {
          label: 'Fundamentals',
          items: [
            { label: 'Startup & hosting', slug: 'fundamentals/startup-and-hosting' },
            { label: 'Mobile hosts (iOS & Android)', slug: 'fundamentals/mobile-hosts' },
            { label: 'State Restoration, Background Tasks & Add-to-App RaviaView', slug: 'guides/state-restoration-background-and-add-to-app' },
            { label: 'Phase-2 Web (Ravia.Web & Ravia.WebGpu)', slug: 'guides/web-and-webgpu' },
            { label: 'Platform bridge (Ravia.Bridge)', slug: 'fundamentals/platform-bridge' },
            { label: 'Core OS Bridges, Multi-Window & A11y v2', slug: 'guides/core-bridges-multiwindow-and-a11y' },
            { label: 'SQLite & Shared App-Group Containers', slug: 'guides/sqlite-and-shared-containers' },
            { label: 'Plugins, App Builder & Host Hooks', slug: 'fundamentals/plugins-and-app-builder' },
            { label: 'Federated Native Plugins, Camera & RichText', slug: 'fundamentals/federated-native-plugins' },
            { label: 'Rust FFI & MSBuild-Cargo (Ravia.Rust)', slug: 'fundamentals/rust-ffi' },
            { label: 'On-demand accessibility', slug: 'fundamentals/accessibility' },
            { label: 'Visual effects, OS accessibility & Hero', slug: 'fundamentals/visual-effects-and-accessibility' },
            { label: 'Live Hot Reload', slug: 'fundamentals/hot-reload' },
            { label: 'NativeAOT & memory budget', slug: 'fundamentals/native-aot' },
            { label: 'Crash Reporting & Sentry NativeAOT Symbolication', slug: 'guides/crash-reporting-sentry-nativeaot' },
            { label: 'Zero-GC authoring guide', slug: 'fundamentals/zero-gc-guide' },
            { label: 'UI Testing (Ravia.Testing)', slug: 'fundamentals/testing' },
            { label: 'Live Diagnostics, Remote E2E & MCP', slug: 'fundamentals/diagnostics-and-live-e2e' },
            { label: 'DevTools Profilers, Mobile HUD & llms.txt', slug: 'guides/devtools-profilers-and-mobile-hud' },
            { label: 'Templates, [RaviaPreview] & ravia CLI', slug: 'fundamentals/templates-preview-cli' },
            { label: 'Zero-Platforms CNG & MSBuild Config Plugins', slug: 'guides/zero-platforms-cng-and-config-plugins' },
            { label: 'App Icons, Launch Splash & Golden Font', slug: 'fundamentals/app-icons-splash-and-golden-font' },
            { label: 'ravia doctor & macOS Packaging', slug: 'guides/doctor-and-macos-packaging' },
            { label: 'ravia run & Live Hot Reload (--watch)', slug: 'guides/run-and-hot-reload' },
            { label: 'ravia add, Mobile Packaging, .well-known & LAN QR Pairing', slug: 'guides/cli-add-mobile-packaging-and-lan-qr' },
            { label: 'Portable Component Libraries (ravialib)', slug: 'fundamentals/component-libraries' },
            { label: 'Custom @theme, Constructor DI & ILocalization', slug: 'fundamentals/theming-di-localization' },
            { label: 'Compile-Time Localization (CLDR l10n)', slug: 'fundamentals/compile-time-localization' },
            { label: 'OS System-Font Fallback', slug: 'fundamentals/os-font-fallback' },
            { label: 'IDE Tooling (.ravia, Rider & VS Code)', slug: 'fundamentals/ide-tooling' },
          ],
        },
        {
          label: 'Authoring Libraries & Plugins',
          items: [
            { label: 'Ecosystem Overview & NuGet', slug: 'authoring' },
            { label: 'Tier-1: Portable Component Libraries', slug: 'authoring/tier1-component-libraries' },
            { label: 'Tier-2: GPU, Canvas & NativeHost Controls', slug: 'authoring/tier2-gpu-canvas-controls' },
            { label: 'Tier-3: Federated Native Plugins (Swift/Kotlin/Rust)', slug: 'authoring/tier3-native-plugins' },
            { label: '[RaviaNativeModule] Swift & Kotlin Codegen', slug: 'guides/native-module-codegen' },
            { label: 'NativeViewAdapter<TProps> (SwiftUI & Compose)', slug: 'guides/native-view-adapters-swiftui-compose' },
          ],
        },
        {
          label: 'Reference',
          items: [
            { label: 'Compiler diagnostics (RAV)', slug: 'reference/compiler-diagnostics' },
            { label: 'Smoke-check telemetry gates', slug: 'reference/smoke-check' },
          ],
        },
        {
          label: 'API Reference',
          collapsed: true,
          autogenerate: { directory: 'api' },
        },
      ],
    }),
  ],
});
