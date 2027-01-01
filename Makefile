.DEFAULT_GOAL := help

# Goals that build Rust run once more under tools/validation/cleanup.py, which owns native/target.
# Gates get a disposable root, builds a kept one. A baseline snapshot disposes of its own copy.
RUST_GATES := ci lint fmt fmt-check test test-lane test-native-layer test-native-consumers test-macos coverage check check-rust-mobile check-three-flavour check-software-optout check-native-modes check-android-consumers aot-check aot-check-mobile pack verify-nuget verify-web verify-web-parity bench quick affected engine-probe schedule-trial sample-pilot
RUST_KEEPS := build build-release build-three build-ios build-android build-ios-three build-android-three build-mobile clean clean-temp
ifneq ($(OS),Windows_NT)
ifneq ($(RAVIA_RUN_EXTERNAL),$(CURDIR))
# The first word of MAKEFLAGS holds the single-letter flags. Under -n, -q and -t nothing may run.
rust_flags := $(filter-out -%,$(firstword $(MAKEFLAGS)))
ifeq ($(if $(findstring =,$(rust_flags)),,$(findstring n,$(rust_flags))$(findstring q,$(rust_flags))$(findstring t,$(rust_flags))),)
rust_gate := $(filter $(RUST_GATES),$(MAKECMDGOALS))
rust_keep := $(filter $(RUST_KEEPS),$(MAKECMDGOALS))
ifneq ($(rust_gate)$(rust_keep),)
ifneq ($(if $(RAVIA_RUN_ID),$(shell python3 -B tools/validation/cleanup.py inside)),yes)
rust_mode := $(if $(rust_gate),gate,keep)
endif
endif
endif
endif
endif

ifneq ($(rust_mode),)
ifneq ($(if $(rust_gate),$(rust_keep)),)
$(error Run $(rust_keep) and $(rust_gate) separately. They use different Rust output folders)
endif
# A value on the command line reaches every nested Make, where the runner cannot remove it.
$(foreach name,CARGO_TARGET_DIR RAVIA_CARGO_TARGET_DIR CARGO_BUILD_TARGET_DIR CARGO_BUILD_BUILD_DIR,$(if $(findstring command,$(origin $(name))),$(error $(name) cannot be set for this goal. Cleanup would miss that directory)))
.PHONY: $(MAKECMDGOALS)
$(firstword $(MAKECMDGOALS)):
	@exec python3 -B tools/validation/cleanup.py $(rust_mode) -- $(MAKE) $(MAKECMDGOALS)
$(filter-out $(firstword $(MAKECMDGOALS)),$(MAKECMDGOALS)): $(firstword $(MAKECMDGOALS))
	@:
else

# Set only in a baseline snapshot. Normal recipes run directly, without a Python process.
ifneq ($(strip $(RAVIA_TIMINGS)),)
dx_time = python3 -B tools/validation/reporting.py $(1)
dx_trx = --logger trx
endif
# A runner passes its own empty folder, so an old report can never count.
test_reports = $(if $(TEST_RESULTS),--logger trx --results-directory "$(TEST_RESULTS)",$(dx_trx))

COVERAGE_MIN := 90
DOCS_PORT ?= 9099
ifeq ($(shell uname -s),Darwin)
export MACOSX_DEPLOYMENT_TARGET ?= 13.0
# Cargo loads host proc macros during the build, before a post-build repair can run.
# Respect Cargo configuration and explicit overrides, including an empty opt-out.
ifneq ($(filter ci lint coverage test-native-layer test-native-consumers,$(MAKECMDGOALS)),)
ifeq ($(origin CARGO_BUILD_RUSTC_WRAPPER),undefined)
# On macOS Make 3.81, $(shell ...) cannot see command-line home overrides.
ifeq ($(filter command,$(origin CARGO_HOME) $(origin HOME)),)
ifeq ($(shell tools/ravia-macos-rustc.sh --check-config),default)
lint coverage: export RUSTC_WRAPPER ?= $(CURDIR)/tools/ravia-macos-rustc.sh
endif
endif
endif
endif
endif
DOTNET_SLN := RaviaUi.slnx
RUST_MANIFEST := $(firstword $(wildcard Cargo.toml native/Cargo.toml))
M6B_RUST_MANIFEST := samples/Ravia.Samples.M6b/rust/Cargo.toml
# Explicit package × feature sets (keep synchronized with tools/validation/modules.json):
#   default     : --workspace (ravia_frame, ravia_geometry, ravia_layout, ravia_paint, ravia_text, ravia_images, ravia_gpu, ravia_software, ravia_native[software-renderer], ravia_three[basisu])
#   no-software : ravia_frame + ravia_geometry + ravia_layout + ravia_paint + ravia_text + ravia_images + ravia_gpu + ravia_native (--no-default-features)
#   three       : ravia_frame + ravia_geometry + ravia_layout + ravia_paint + ravia_text + ravia_images + ravia_gpu[three] + ravia_software + ravia_native[default,three] + ravia_three[default]
RUST_NOSW_ARGS := -p ravia_frame -p ravia_geometry -p ravia_layout -p ravia_paint -p ravia_text -p ravia_images -p ravia_gpu -p ravia_native --no-default-features
RUST_THREE_ARGS := -p ravia_frame -p ravia_geometry -p ravia_layout -p ravia_paint -p ravia_text -p ravia_images -p ravia_gpu -p ravia_software -p ravia_native -p ravia_three --features ravia_native/three,ravia_gpu/three
# Single-library cdylib/staticlib cross-check (ravia_native links ravia_frame, ravia_geometry, ravia_layout, ravia_paint, ravia_text, ravia_images, ravia_gpu, ravia_software & ravia_three transitively).
RUST_THREE_LIB_ARGS := -p ravia_native --features three
RUST_THREE_TARGET := native/target/three
# Source opt-out software-renderer build (`--no-default-features`), isolated in its own target dir.
RUST_NOSW_TARGET := native/target/no-software
# Approved standalone workspace library crates runnable via `make test-native-layer CRATE=<crate>`.
NATIVE_LAYER_CRATES := ravia_frame ravia_geometry ravia_layout ravia_paint ravia_images ravia_text ravia_software ravia_gpu
native_test_filters = $(foreach t,$(subst |, ,$(FILTER)),"$(t)")
AOT_PROJECTS := samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj samples/Ravia.Samples.M1/Ravia.Samples.M1.csproj samples/Ravia.Samples.M2a/Ravia.Samples.M2a.csproj samples/Ravia.Samples.M2a2/Ravia.Samples.M2a2.csproj samples/Ravia.Samples.M2b/Ravia.Samples.M2b.csproj samples/Ravia.Samples.M2c/Ravia.Samples.M2c.csproj samples/Ravia.Samples.M3a/Ravia.Samples.M3a.csproj samples/Ravia.Samples.M3b/Ravia.Samples.M3b.csproj samples/Ravia.Samples.M4b/Ravia.Samples.M4b.csproj samples/Ravia.Samples.M5c2/Ravia.Samples.M5c2.csproj samples/Ravia.Samples.M6b/Ravia.Samples.M6b.csproj samples/Ravia.Samples.M10/Ravia.Samples.M10.csproj samples/Ravia.Samples.M14/Ravia.Samples.M14.csproj samples/Ravia.Samples.M15/Ravia.Samples.M15.csproj samples/Ravia.Samples.M16/Ravia.Samples.M16.csproj

.PHONY: help build build-release build-three check-three-flavour check-software-optout build-ios-three build-android-three check check-rust-mobile install-rust-tools build-ios build-android build-mobile android-emu android-emu-create fetch-maplibre build-lsp build-rider-plugin build-vscode-extension test-ide fmt fmt-check lint test test-lane test-native-layer test-native-consumers test-portable test-macos test-web-sln check-native-modes check-android-consumers worktree-add worktree-list worktree-remove coverage aot-check aot-check-mobile docs docs-serve model-tool-test pack verify-nuget verify-web verify-web-parity bench ci clean clean-temp disk-usage rust-adopt

help: ## Show available targets
	@awk 'BEGIN {FS = ":.*## "} /^[a-zA-Z0-9_-]+:.*## / {printf "  \033[36m%-15s\033[0m %s\n", $$1, $$2}' $(MAKEFILE_LIST)

HOST_RID := $(shell uname -s | tr '[:upper:]' '[:lower:]' | sed 's/darwin/osx/')-$(shell uname -m | sed 's/x86_64/x64/;s/aarch64/arm64/')
HOST_DYLIB := $(if $(filter Darwin,$(shell uname -s)),libravia_native.dylib,libravia_native.so)
define stamp_desktop_pre
python3 -B tools/ravia-native-stamp.py --manifest $(RUST_MANIFEST) --package ravia_native --lib-name ravia_native --target-os desktop --rid "$(HOST_RID)" --profile "$(1)" --flavor "$(2)" --target-dir "$(3)" $(4)
endef
define stamp_desktop_post
python3 -B tools/ravia-native-stamp.py --post-build --manifest $(RUST_MANIFEST) --package ravia_native --lib-name ravia_native --target-os desktop --rid "$(HOST_RID)" --profile "$(1)" --flavor "$(2)" --target-dir "$(3)" $(4) --extra-output "$(3)/$(1)/$(HOST_DYLIB)" --extra-output "$(3)/$(1)/libravia_native.a"
endef

build: ## Build incrementally in Debug: the solution and Rust workspace, or one project ([PROJECT=src/...])
	@if [ -n "$(RUST_MANIFEST)" ] && [ -z "$(PROJECT)" ]; then \
		$(call stamp_desktop_pre,debug,default,native/target,); \
		env -u CARGO_TARGET_DIR cargo build --manifest-path $(RUST_MANIFEST) --workspace; \
		if [ "$$(uname -s)" = "Darwin" ] && [ -f native/target/debug/libravia_native.dylib ]; then \
			tools/ravia-cargo-build.sh --fix-macos-dylib native/target/debug/libravia_native.dylib; \
		fi; \
		$(call stamp_desktop_post,debug,default,native/target,); \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(or $(PROJECT),$(DOTNET_SLN)); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

build-release: ## Build C# solution (and Rust native workspace if present) in Release
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		$(call stamp_desktop_pre,release,default,native/target,); \
		env -u CARGO_TARGET_DIR cargo build --manifest-path $(RUST_MANIFEST) --workspace --release; \
		if [ "$$(uname -s)" = "Darwin" ] && [ -f native/target/release/libravia_native.dylib ]; then \
			tools/ravia-cargo-build.sh --fix-macos-dylib native/target/release/libravia_native.dylib; \
		fi; \
		$(call stamp_desktop_post,release,default,native/target,); \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN) -c Release; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

build-three: ## Build the three-flavour ravia_native (debug + release, --features three) into native/target/three/
	for profile in debug release; do \
		RAVIA_CARGO_TARGET_DIR=$(RUST_THREE_TARGET) tools/ravia-cargo-build.sh --manifest $(RUST_MANIFEST) --package ravia_native --lib-name ravia_native --target-os desktop --profile $$profile --crate-type both --extra-args "--features three" || exit 1; \
	done
	$(MAKE) check-three-flavour

check-three-flavour: ## Must-fail checks: an unknown RaviaNativeFlavor fails with RAVIA_FLAVOR; the default engine exports no ravia_three_* symbols
	@mkdir -p artifacts
	@if dotnet msbuild tests/Ravia.Three.Tests/Ravia.Three.Tests.csproj -nologo -nr:false -t:_ValidateRaviaNativeFlavor -p:RaviaNativeFlavor=foo > artifacts/check-three-flavour.log 2>&1; then \
		echo "error: RaviaNativeFlavor=foo was accepted"; exit 1; \
	fi
	@grep -q "RAVIA_FLAVOR" artifacts/check-three-flavour.log || { cat artifacts/check-three-flavour.log; exit 1; }
	@echo "Verified RaviaNativeFlavor=foo fails with RAVIA_FLAVOR"
	tools/ravia-cargo-build.sh --manifest $(RUST_MANIFEST) --package ravia_native --lib-name ravia_native --target-os desktop --profile debug --crate-type both
	@test -f native/target/debug/libravia_native.a || { echo "error: no default-flavour library to check"; exit 1; }
	@for lib in native/target/debug/libravia_native.a native/target/release/libravia_native.a; do \
		if [ -f "$$lib" ] && nm -g "$$lib" 2>/dev/null | grep -q "ravia_three_"; then \
			echo "error: default-flavour $$lib exports ravia_three_* symbols"; exit 1; \
		fi; \
	done
	@echo "Verified default-flavour engine exports no ravia_three_* symbols"

check: ## Type-check C# and Rust targets without full packaging
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo check --manifest-path $(RUST_MANIFEST) --workspace --all-targets; \
		env CARGO_TARGET_DIR=$(RUST_NOSW_TARGET) cargo check --manifest-path $(RUST_MANIFEST) $(RUST_NOSW_ARGS) --all-targets; \
		env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo check --manifest-path $(RUST_MANIFEST) $(RUST_THREE_ARGS) --all-targets; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN) --no-restore; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

check-rust-mobile: ## Cross-check ravia_native & M6b Rust crates for iOS, iOS Simulator, and Android
	env -u CARGO_TARGET_DIR cargo check --manifest-path $(RUST_MANIFEST) -p ravia_native --lib --target aarch64-apple-ios
	env -u CARGO_TARGET_DIR cargo check --manifest-path $(RUST_MANIFEST) -p ravia_native --lib --target aarch64-apple-ios-sim
	env -u CARGO_TARGET_DIR tools/ravia-cargo-build.sh --android-env cargo check --manifest-path $(RUST_MANIFEST) -p ravia_native --lib --target aarch64-linux-android
	env -u CARGO_TARGET_DIR cargo check --manifest-path $(RUST_MANIFEST) -p ravia_native --lib --no-default-features --features mobile-software-renderer --target aarch64-apple-ios
	env -u CARGO_TARGET_DIR tools/ravia-cargo-build.sh --android-env cargo check --manifest-path $(RUST_MANIFEST) -p ravia_native --lib --no-default-features --features mobile-software-renderer --target aarch64-linux-android
	env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo check --manifest-path $(RUST_MANIFEST) $(RUST_THREE_LIB_ARGS) --lib --target aarch64-apple-ios
	env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo check --manifest-path $(RUST_MANIFEST) $(RUST_THREE_LIB_ARGS) --lib --target aarch64-apple-ios-sim
	env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) tools/ravia-cargo-build.sh --android-env cargo check --manifest-path $(RUST_MANIFEST) $(RUST_THREE_LIB_ARGS) --lib --target aarch64-linux-android
	@if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		set -e; \
		env -u CARGO_TARGET_DIR cargo check --manifest-path $(M6B_RUST_MANIFEST) -p ravia_m6b_fixture --lib --target aarch64-apple-ios; \
		env -u CARGO_TARGET_DIR cargo check --manifest-path $(M6B_RUST_MANIFEST) -p ravia_m6b_fixture --lib --target aarch64-apple-ios-sim; \
		env -u CARGO_TARGET_DIR tools/ravia-cargo-build.sh --android-env cargo check --manifest-path $(M6B_RUST_MANIFEST) -p ravia_m6b_fixture --lib --target aarch64-linux-android; \
		rm -rf samples/Ravia.Samples.M6b/rust/target/aarch64-apple-ios samples/Ravia.Samples.M6b/rust/target/aarch64-apple-ios-sim samples/Ravia.Samples.M6b/rust/target/aarch64-linux-android; \
	fi

install-rust-tools: ## Install pinned uniffi-bindgen-cs CLI into ~/.ravia/tools/
	tools/install-uniffi-bindgen-cs.sh

build-ios: ## Build net11.0-ios host, MauiEssentials bridge, and M2c iOS sample (requires maui-mobile workload)
	dotnet build samples/Ravia.Samples.M2c.iOS/Ravia.Samples.M2c.iOS.csproj -c Release

build-android: ## Build net11.0-android host, MauiEssentials bridge, and M2c Android sample (requires maui-mobile workload + NDK)
	dotnet build samples/Ravia.Samples.M2c.Android/Ravia.Samples.M2c.Android.csproj -c Release -p:RaviaBuildAndroidNativeRust=true

build-ios-three: ## Build the M10 iOS head with the three-flavour engine (requires maui-mobile workload)
	dotnet build samples/Ravia.Samples.M10.iOS/Ravia.Samples.M10.iOS.csproj -c Release

build-android-three: ## Build the M10 Android head with the three-flavour engine (requires maui-mobile workload + NDK)
	dotnet build samples/Ravia.Samples.M10.Android/Ravia.Samples.M10.Android.csproj -c Release -p:RaviaBuildAndroidNativeRust=true

build-mobile: build-ios build-android ## Build iOS and Android M2c mobile heads (requires maui-mobile workload)

android-emu: ## Start (or reuse) a hardware-accelerated Android emulator for Ravia
	tools/android-emu.sh start

android-emu-create: ## Create a tuned, Play-Store-free Ravia_Fast_API35 Android AVD
	tools/android-emu.sh create

fetch-maplibre: ## Download & SHA-256-verify pinned maplibre-native-c binary for host RID (optional)
	tools/fetch-maplibre-native.sh $(MAPLIBRE_RID)

build-lsp: ## Publish Ravia.LanguageServer in Release mode
	dotnet publish src/Ravia.LanguageServer/Ravia.LanguageServer.csproj -c Release -o src/Ravia.LanguageServer/bin/Release/net11.0/publish

build-rider-plugin: build-lsp ## Build installable JetBrains Rider plugin ZIP (bundles Ravia.LanguageServer)
	@java_home="$${JAVA_HOME:-}"; \
	if [ -z "$$java_home" ] && [ -d "/Applications/Rider.app/Contents/jbr/Contents/Home" ]; then \
		java_home="/Applications/Rider.app/Contents/jbr/Contents/Home"; \
	fi; \
	if [ -n "$$java_home" ]; then \
		JAVA_HOME="$$java_home" PATH="$$java_home/bin:$$PATH" tools/rider-plugin/gradlew -p tools/rider-plugin buildPlugin; \
	else \
		tools/rider-plugin/gradlew -p tools/rider-plugin buildPlugin; \
	fi

build-vscode-extension: build-lsp ## Build installable VS Code extension VSIX (bundles Ravia.LanguageServer)
	@if [ ! -d tools/vscode-extension/node_modules ]; then pnpm --dir tools/vscode-extension install; fi
	NO_UPDATE_NOTIFIER=1 pnpm --dir tools/vscode-extension run package

test-ide: ## Run Rider plugin Gradle unit tests and VS Code extension typecheck/tests
	@java_home="$${JAVA_HOME:-}"; \
	if [ -z "$$java_home" ] && [ -d "/Applications/Rider.app/Contents/jbr/Contents/Home" ]; then \
		java_home="/Applications/Rider.app/Contents/jbr/Contents/Home"; \
	fi; \
	if [ -n "$$java_home" ]; then \
		JAVA_HOME="$$java_home" PATH="$$java_home/bin:$$PATH" tools/rider-plugin/gradlew -p tools/rider-plugin test; \
	else \
		tools/rider-plugin/gradlew -p tools/rider-plugin test; \
	fi
	@if [ ! -d tools/vscode-extension/node_modules ]; then pnpm --dir tools/vscode-extension install; fi
	pnpm --dir tools/vscode-extension run typecheck
	pnpm --dir tools/vscode-extension test

fmt: ## Format C# (dotnet format) and Rust (rustfmt) source files
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo fmt --manifest-path $(RUST_MANIFEST) --all; \
	fi
	@if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		cargo fmt --manifest-path $(M6B_RUST_MANIFEST) --all; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		if [ ! -f samples/Ravia.Samples.M6b/obj/Debug/net11.0/ravia-rust/ravia_m6b_fixture.Uniffi.g.cs ]; then \
			dotnet build samples/Ravia.Samples.M6b/Ravia.Samples.M6b.csproj -t:_RaviaRustGenerateBindings --no-dependencies; \
		fi; \
		if [ ! -f tests/Ravia.Rust.Tests/obj/Debug/net11.0/ravia-rust/ravia_m6b_fixture.Uniffi.g.cs ]; then \
			dotnet build tests/Ravia.Rust.Tests/Ravia.Rust.Tests.csproj -t:_RaviaRustGenerateBindings --no-dependencies; \
		fi; \
		dotnet format $(DOTNET_SLN); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

fmt-check: ## Verify C# and Rust formatting without modifying files
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		$(call dx_time,fmt.rust) cargo fmt --manifest-path $(RUST_MANIFEST) --all -- --check; \
	fi
	@if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		$(call dx_time,fmt.m6b) cargo fmt --manifest-path $(M6B_RUST_MANIFEST) --all -- --check; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		if [ ! -f samples/Ravia.Samples.M6b/obj/Debug/net11.0/ravia-rust/ravia_m6b_fixture.Uniffi.g.cs ]; then \
			$(call dx_time,fmt.sample-bindgen) dotnet build samples/Ravia.Samples.M6b/Ravia.Samples.M6b.csproj -t:_RaviaRustGenerateBindings --no-dependencies; \
		fi; \
		if [ ! -f tests/Ravia.Rust.Tests/obj/Debug/net11.0/ravia-rust/ravia_m6b_fixture.Uniffi.g.cs ]; then \
			$(call dx_time,fmt.test-bindgen) dotnet build tests/Ravia.Rust.Tests/Ravia.Rust.Tests.csproj -t:_RaviaRustGenerateBindings --no-dependencies; \
		fi; \
		$(call dx_time,fmt.compiler) dotnet build src/Ravia.Compiler/Ravia.Compiler.csproj -nr:false; \
		$(call dx_time,fmt.managed) dotnet format $(DOTNET_SLN) --verify-no-changes; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

lint: ## Run strict analyzers / clippy (warnings are errors)
	@set -e; if [ -n "$(RUST_MANIFEST)" ]; then \
		$(call dx_time,lint.rust) cargo clippy --manifest-path $(RUST_MANIFEST) --workspace --all-targets -- -D warnings; \
		$(call dx_time,lint.no-software) env CARGO_TARGET_DIR=$(RUST_NOSW_TARGET) cargo clippy --manifest-path $(RUST_MANIFEST) $(RUST_NOSW_ARGS) --all-targets -- -D warnings; \
		$(call dx_time,lint.three) env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo clippy --manifest-path $(RUST_MANIFEST) $(RUST_THREE_ARGS) --all-targets -- -D warnings; \
	fi
	@if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		$(call dx_time,lint.m6b) env -u CARGO_TARGET_DIR cargo clippy --manifest-path $(M6B_RUST_MANIFEST) --all-targets -- -D warnings; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		$(call dx_time,lint.managed) dotnet build $(DOTNET_SLN) --no-incremental -p:TreatWarningsAsErrors=true; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

test: ## Run all C# and Rust unit/integration tests
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo test --manifest-path $(RUST_MANIFEST) --workspace; \
		env CARGO_TARGET_DIR=$(RUST_NOSW_TARGET) cargo test --manifest-path $(RUST_MANIFEST) $(RUST_NOSW_ARGS); \
		env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo test --manifest-path $(RUST_MANIFEST) $(RUST_THREE_ARGS); \
	fi
	@if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		env -u CARGO_TARGET_DIR cargo test --manifest-path $(M6B_RUST_MANIFEST); \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet test $(DOTNET_SLN); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

MANAGED_ONLY_TEST_PROJECTS := tests/Ravia.Runtime.Tests/Ravia.Runtime.Tests.csproj tests/Ravia.Runtime.Tests tests/Ravia.Controls.Tests/Ravia.Controls.Tests.csproj tests/Ravia.Controls.Tests tests/Ravia.Maps.Tests/Ravia.Maps.Tests.csproj tests/Ravia.Maps.Tests tests/Ravia.MapLibre.Tests/Ravia.MapLibre.Tests.csproj tests/Ravia.MapLibre.Tests tests/Ravia.Portable.Tests/Ravia.Portable.Tests.csproj tests/Ravia.Portable.Tests tests/Ravia.Rust.Tests/Ravia.Rust.Tests.csproj tests/Ravia.Rust.Tests tests/Ravia.Sqlite.Tests/Ravia.Sqlite.Tests.csproj tests/Ravia.Sqlite.Tests tests/Ravia.Web.Tests/Ravia.Web.Tests.csproj tests/Ravia.Web.Tests
norm_project = $(patsubst ./%,%,$(patsubst %/,%,$(PROJECT)))
test_lane_native_args = $(if $(filter $(MANAGED_ONLY_TEST_PROJECTS),$(norm_project)),-p:RaviaNativeMode=ManagedOnly,)

test-lane: ## Run focused single-project tests without lingering MSBuild nodes (PROJECT=tests/... [FILTER=...]; local feedback only)
	@if [ -z "$(PROJECT)" ]; then \
		echo "usage: make test-lane PROJECT=tests/Ravia.Tests/Ravia.Tests.csproj [FILTER=FullyQualifiedName~Lane]"; \
		exit 2; \
	fi
	@if [ -n "$(FILTER)" ]; then \
		$(call dx_time,test.lane) dotnet test $(test_reports) -nr:false $(test_lane_native_args) "$(PROJECT)" --filter "$(FILTER)"; \
	else \
		$(call dx_time,test.lane) dotnet test $(test_reports) -nr:false $(test_lane_native_args) "$(PROJECT)"; \
	fi

test-native-consumers: ## Run filtered façade consumers of a private native service edit (FILTER=...)
test-native-consumers: override CRATE := ravia_native
test-native-layer: ## Run isolated unit tests for one approved native crate in a disposable Cargo root (CRATE=ravia_geometry [FILTER=...]; local feedback only)
test-native-layer test-native-consumers:
ifeq ($(OS),Windows_NT)
	@echo "error: $@ is not yet supported on Windows (managed cleanup/isolation wrapper is Unix-only); run the full native validation path instead." >&2
	@exit 2
else
	@case "$@/$(CRATE)" in \
		test-native-consumers/ravia_native) \
			[ -n "$(strip $(FILTER))" ] || { echo "error: test-native-consumers requires FILTER" >&2; exit 2; } ;; \
		test-native-layer/) \
			echo "usage: make test-native-layer CRATE=<crate> (approved: $(NATIVE_LAYER_CRATES))" >&2; exit 2 ;; \
		test-native-layer/ravia_frame|test-native-layer/ravia_geometry|test-native-layer/ravia_layout|test-native-layer/ravia_paint|test-native-layer/ravia_images|test-native-layer/ravia_text|test-native-layer/ravia_software|test-native-layer/ravia_gpu) ;; \
		*) echo "error: CRATE='$(CRATE)' is not in approved NATIVE_LAYER_CRATES ($(NATIVE_LAYER_CRATES))" >&2; exit 2 ;; \
	esac
	@set -eu; \
	set --; feat_label="default"; \
	no_def=$$(printf '%s' "$(NO_DEFAULT_FEATURES)" | tr '[:upper:]' '[:lower:]' | tr -d '[:space:]'); \
	raw_f=$$(printf '%s' "$(FEATURES)" | tr -s '[:space:],' ',' | sed 's/^,//; s/,$$//'); \
	if [ -n "$$raw_f" ]; then \
		case "$$raw_f" in \
			-*|*[!A-Za-z0-9_/,+-]*) \
				echo "error: invalid FEATURES='$(FEATURES)'" >&2; exit 2 ;; \
		esac; \
	fi; \
	if [ "$$no_def" = "1" ] || [ "$$no_def" = "true" ] || [ "$$no_def" = "yes" ]; then \
		set -- "$$@" --no-default-features; \
		feat_label="no-default-features"; \
	fi; \
	if [ -n "$$raw_f" ]; then \
		set -- "$$@" --features "$$raw_f"; \
		if [ "$$feat_label" = "default" ]; then feat_label="$$raw_f"; else feat_label="$$feat_label,$$raw_f"; fi; \
	fi; \
	echo "[native-layer] crate=$(CRATE) features=$$feat_label target=lib"; \
	discovered=$$(cargo test --quiet --locked --manifest-path $(RUST_MANIFEST) -p "$(CRATE)" "$$@" --lib -- --list $(native_test_filters)) || exit $$?; \
	printf '%s\n' "$$discovered" | awk '/: test$$/ {sub(/: test$$/, ""); print "[native-layer-discovered] " $$0; count++} END {exit !count}'; \
	$(call dx_time,test.native-layer.$(CRATE)) cargo test --locked --manifest-path $(RUST_MANIFEST) -p "$(CRATE)" "$$@" --lib -- $(native_test_filters)
endif

test-portable: ## Run isolated portable ManagedOnly test solution (zero Cargo, zero desktop/mobile hosts)
	dotnet test $(test_reports) solutions/Ravia.Core.slnx -nr:false -p:RaviaNativeMode=ManagedOnly

test-macos: ## Run isolated macOS desktop host test solution (Ravia.MacOS.slnx)
	dotnet test solutions/Ravia.MacOS.slnx -nr:false

test-web-sln: ## Run isolated Web test solution (solutions/Ravia.Web.slnx) in ManagedOnly mode
	dotnet test $(test_reports) solutions/Ravia.Web.slnx -nr:false -p:RaviaNativeMode=ManagedOnly

check-android-consumers: ## Publish lean source and legacy package probes (after make pack, PREVIOUS_FEED=<original packages>, optional PRE_DX3_FEED=<pre-DX3 optional feed>, optional PRE_DX3_MANIFEST=<sha256 manifest>, LEGACY_ONLY=1 to reuse shared android.source-and-pack)
	@test -n "$(PREVIOUS_FEED)" || { echo "PREVIOUS_FEED must name the previous local NuGet feed" >&2; exit 2; }
	@if [ "$(LEGACY_ONLY)" != "1" ]; then \
		python3 -B tests/AndroidHostConsumers/verify.py source-and-pack; \
	fi
	python3 -B tests/AndroidHostConsumers/verify.py legacy --previous-feed "$(PREVIOUS_FEED)" --feed "$(CURDIR)/artifacts/nuget"
	@if [ -n "$(PRE_DX3_FEED)" ]; then \
		python3 -B tests/AndroidHostConsumers/verify.py adapters-legacy --pre-dx3-feed "$(PRE_DX3_FEED)" --feed "$(CURDIR)/artifacts/nuget" --manifest "$(if $(PRE_DX3_MANIFEST),$(PRE_DX3_MANIFEST),$(CURDIR)/artifacts/dx3/w1/nuget-pre-dx3.sha256)"; \
	fi

check-native-modes: ## Verify isolated M9.1E native modes, RaviaTargets, Prebuilt, ManagedOnly, and per-OS split heads against local NuGet feed
	tools/verify-nuget-m9-modes.sh

worktree-add: ## Create an isolated parallel agent worktree under .worktrees/lane-<LANE> (LANE=a..e [BRANCH=lane/a-w1])
	@if [ -z "$(LANE)" ]; then \
		echo "usage: make worktree-add LANE=a [BRANCH=lane/a-w1]"; \
		exit 2; \
	fi
	@mkdir -p .worktrees
	@branch="$${BRANCH:-lane/$(LANE)}"; \
	git worktree add ".worktrees/lane-$(LANE)" -b "$$branch" main
	@# Link native/target from the start, so that a raw cargo or dotnet build does not create a real folder.
	@runner=".worktrees/lane-$(LANE)/tools/validation/cleanup.py"; [ ! -f "$$runner" ] || python3 -B "$$runner" adopt

worktree-list: ## List active git worktrees on this machine
	git worktree list

worktree-remove: ## Remove a completed parallel agent worktree (LANE=a..e)
	@if [ -z "$(LANE)" ]; then \
		echo "usage: make worktree-remove LANE=a"; \
		exit 2; \
	fi
	@# A crashed run keeps its scratch outside the worktree. Only this worktree's records can find it.
	@runner=".worktrees/lane-$(LANE)/tools/validation/cleanup.py"; [ ! -f "$$runner" ] || python3 -B "$$runner" recover
	git worktree remove ".worktrees/lane-$(LANE)"

# Record that a line ran, not how often. Counting made one test take 211 s instead of 9 s, with the same covered lines.
COVERAGE_ONCE := DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.SingleHit=true
# Integration builds repository projects in place. Ravia.Tests and LanguageServer.Tests read Ravia.Compiler.dll from src,
# so both run in the second group, after Integration. Three starts no builds and takes longest, so it runs beside them.
TEST_GROUPS := tools/validation/tests-first.slnf tools/validation/tests-second.slnf

coverage: ## Run tests with line coverage gate (>= $(COVERAGE_MIN)%)
	@set -e; if [ -n "$(RUST_MANIFEST)" ]; then \
		command -v cargo-llvm-cov >/dev/null 2>&1 || { echo "error: cargo-llvm-cov not installed (run: cargo install cargo-llvm-cov --locked)"; exit 1; }; \
		$(call dx_time,coverage.rust) cargo llvm-cov --manifest-path $(RUST_MANIFEST) --workspace --summary-only --fail-under-lines $(COVERAGE_MIN); \
		$(call dx_time,coverage.three) env CARGO_TARGET_DIR=$(RUST_THREE_TARGET) cargo llvm-cov --manifest-path $(RUST_MANIFEST) $(RUST_THREE_ARGS) --summary-only --fail-under-lines $(COVERAGE_MIN); \
	fi
	@set -e; if [ -f "$(M6B_RUST_MANIFEST)" ]; then \
		$(call dx_time,coverage.m6b) env -u CARGO_TARGET_DIR cargo llvm-cov --manifest-path $(M6B_RUST_MANIFEST) --summary-only --fail-under-lines $(COVERAGE_MIN); \
		rm -rf samples/Ravia.Samples.M6b/rust/target/llvm-cov-target; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		set -e; \
		rm -rf tests/*/TestResults TestResults artifacts/coverage.json artifacts/coverage-lines.json; \
		cov_start=$$(python3 -B -c "import time; print(int(time.time()))"); \
		$(call dx_time,coverage.restore) dotnet restore $(DOTNET_SLN); \
		$(call dx_time,coverage.build) dotnet msbuild tools/validation/build-tests.proj; \
		failed=0; for group in $(TEST_GROUPS); do \
			$(call dx_time,coverage.managed) dotnet test $(dx_trx) $$group --no-build --collect:"XPlat Code Coverage" -- $(COVERAGE_ONCE) || failed=1; \
		done; [ $$failed = 0 ] || exit 1; \
		$(call dx_time,coverage.merge) python3 -B tools/validation/coverage.py $(DOTNET_SLN) --minimum $(COVERAGE_MIN) --since "$$cov_start" --configuration Debug --run-id "$${RAVIA_RUN_ID:-local}" --manifest tools/validation/modules.json --report artifacts/coverage.json --lines-report artifacts/coverage-lines.json; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

aot-check: ## Verify Release NativeAOT publish and run --smoke-check gate
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		$(call stamp_desktop_pre,release,default,native/target,); \
		$(call dx_time,aot.rust) env -u CARGO_TARGET_DIR cargo build --manifest-path $(RUST_MANIFEST) --workspace --release; \
		if [ "$$(uname -s)" = "Darwin" ] && [ -f native/target/release/libravia_native.dylib ]; then \
			tools/ravia-cargo-build.sh --fix-macos-dylib native/target/release/libravia_native.dylib; \
		fi; \
		$(call stamp_desktop_post,release,default,native/target,); \
	fi
	@if [ -n "$(AOT_PROJECTS)" ]; then \
		set -eu; \
		rm -f artifacts/aot-retries.txt; \
		for proj in $(AOT_PROJECTS); do \
			name=$$(basename "$$proj" .csproj); \
			dir=$$(dirname "$$proj"); \
			pub_dir="$$dir/bin/Release/aot-publish"; \
			rm -rf "$$pub_dir"; \
			$(call dx_time,aot.publish.$$name) dotnet publish "$$proj" -c Release -o "$$pub_dir"; \
			bin="$$pub_dir/$$name"; \
			if [ ! -x "$$bin" ]; then \
				echo "error: expected NativeAOT executable $$bin was not produced"; \
				exit 1; \
			fi; \
			if [ -e "$$pub_dir/$$name.dll" ]; then \
				echo "error: $$pub_dir contains managed $$name.dll; project did not publish with PublishAot=true"; \
				exit 1; \
			fi; \
			if [ -e "$$pub_dir/libravia_native.dylib" ] || [ -e "$$pub_dir/libravia_native.so" ] || [ -e "$$pub_dir/ravia_native.dll" ]; then \
				echo "error: NativeAOT publish directory $$pub_dir must not ship sidecar libravia_native dynamic library"; \
				exit 1; \
			fi; \
			$(call dx_time,aot.warmup.$$name) "$$bin" --warmup-shader-cache; \
			$(call dx_time,aot.smoke.$$name) python3 -B tools/validation/smoke.py "$$bin" --smoke-check; \
			if [ "$$name" = "Ravia.Samples.M14" ] || [ "$$name" = "Ravia.Samples.M16" ]; then \
				RAVIA_NO_ERROR_DIALOG=1 $(call dx_time,aot.software.$$name) "$$bin" --renderer=software --tab=shared --smoke-check; \
			fi; \
			if [ "$${KEEP_AOT_PUBLISH:-0}" != "1" ]; then \
				rm -rf "$$pub_dir" "$$dir/bin/Release/net11.0/osx-arm64" "$$dir/obj/Release/net11.0/osx-arm64"; \
				if [ "$$name" = "Ravia.Samples.M6b" ]; then rm -rf samples/Ravia.Samples.M6b/rust/target/release; fi; \
			fi; \
		done; \
		if [ -s artifacts/aot-retries.txt ]; then echo "Samples that needed a second attempt:"; cat artifacts/aot-retries.txt; fi; \
	else \
		echo "No AOT_PROJECTS configured in Makefile yet (wire M0 host/sample here)."; \
	fi

aot-check-mobile: ## Publish the phone samples and verify that they are NativeAOT (Android + iPhone, unsigned; needs Xcode and the Android NDK)
	$(call dx_time,aot.mobile) tools/aot-check-mobile.sh

check-software-optout: ## Verify SW4 source opt-out (-p:RaviaEnableSoftwareRenderer=false): NativeAOT link, 0 software:: symbols, fast-fail & size delta
	@set -eu; \
	$(call stamp_desktop_pre,release,no-software,$(RUST_NOSW_TARGET),--no-default-features); \
	RAVIA_CARGO_TARGET_DIR=$(RUST_NOSW_TARGET) tools/ravia-cargo-build.sh \
		--manifest $(RUST_MANIFEST) --package ravia_native --lib-name ravia_native \
		--target-os desktop --profile release --crate-type both --extra-args "--no-default-features"; \
	$(call stamp_desktop_post,release,no-software,$(RUST_NOSW_TARGET),--no-default-features); \
	nosw_a="$(RUST_NOSW_TARGET)/release/libravia_native.a"; \
	test -f "$$nosw_a"; \
	nm -g "$$nosw_a" 2>/dev/null | grep -q "ravia_software_create" || { echo "error: opt-out $$nosw_a missing exported ravia_software_create stub"; exit 1; }; \
	if nm "$$nosw_a" 2>/dev/null | grep -qE "14ravia_software|ravia_software::|12ravia_native8software|ravia_native::software::"; then \
		echo "error: opt-out $$nosw_a unexpectedly contains ravia_software symbols"; exit 1; \
	fi; \
	pub_nosw="samples/Ravia.Samples.M14/bin/Release/aot-publish-nosw"; \
	rm -rf "$$pub_nosw"; \
	dotnet publish samples/Ravia.Samples.M14/Ravia.Samples.M14.csproj -c Release -p:RaviaEnableSoftwareRenderer=false -o "$$pub_nosw"; \
	bin="$$pub_nosw/Ravia.Samples.M14"; \
	test -x "$$bin"; \
	nosw_log=$$(mktemp "$${TMPDIR:-/tmp}/ravia-nosw-smoke-XXXXXX"); \
	trap 'rm -f "$$nosw_log"' EXIT; \
	rc=0; \
	RAVIA_NO_ERROR_DIALOG=1 "$$bin" --renderer=software --smoke-check > "$$nosw_log" 2>&1 || rc=$$?; \
	if [ "$$rc" -ne 1 ]; then \
		echo "error: opt-out M14 --renderer=software expected exit code 1, got $$rc"; cat "$$nosw_log"; exit 1; \
	fi; \
	if ! grep -q "UnsupportedMode" "$$nosw_log" || ! grep -q "not compiled into this build" "$$nosw_log"; then \
		echo "error: opt-out M14 --renderer=software log missing expected UnsupportedMode / IsSoftwareCompiled==false diagnostic"; cat "$$nosw_log"; exit 1; \
	fi; \
	rm -f "$$nosw_log"; \
	"$$bin" --warmup-shader-cache; \
	"$$bin" --smoke-check; \
	nosw_lib_bytes=$$(stat -f%z "$$nosw_a" 2>/dev/null || stat -c%s "$$nosw_a"); \
	nosw_bin_bytes=$$(stat -f%z "$$bin" 2>/dev/null || stat -c%s "$$bin"); \
	delta_msg=""; \
	def_a="native/target/release/libravia_native.a"; \
	def_bin="samples/Ravia.Samples.M14/bin/Release/aot-publish/Ravia.Samples.M14"; \
	if [ -f "$$def_a" ]; then \
		def_lib_bytes=$$(stat -f%z "$$def_a" 2>/dev/null || stat -c%s "$$def_a"); \
		delta_msg=", lib_delta=$$((def_lib_bytes - nosw_lib_bytes)) B"; \
	fi; \
	if [ -f "$$def_bin" ]; then \
		def_bin_bytes=$$(stat -f%z "$$def_bin" 2>/dev/null || stat -c%s "$$def_bin"); \
		delta_msg="$${delta_msg}, bin_delta=$$((def_bin_bytes - nosw_bin_bytes)) B"; \
	fi; \
	echo "Verified SW4 opt-out: libravia_native.a=$${nosw_lib_bytes} B, Ravia.Samples.M14=$${nosw_bin_bytes} B$${delta_msg} (0 software:: symbols, --renderer=software exit 1 UnsupportedMode, GPU smoke PASS)"; \
	if [ "$${KEEP_AOT_PUBLISH:-0}" != "1" ]; then rm -rf "$$pub_nosw" "samples/Ravia.Samples.M14/bin/Release/net11.0/osx-arm64" "samples/Ravia.Samples.M14/obj/Release/net11.0/osx-arm64"; fi

docs: ## Build Ravia UI Learn site and API reference (DocFX metadata + Astro Starlight)
	$(call dx_time,docs.restore) dotnet tool restore
	$(call dx_time,docs.metadata) dotnet docfx metadata learn/docfx.json --warningsAsErrors
	@if [ ! -d learn/node_modules ]; then $(call dx_time,docs.deps) pnpm --dir learn install --frozen-lockfile; fi
	$(call dx_time,docs.site) pnpm --dir learn run build

docs-serve: ## Build and serve Ravia UI Learn locally at http://localhost:$(DOCS_PORT)/ravia/
	dotnet tool restore
	dotnet docfx metadata learn/docfx.json --warningsAsErrors
	@if [ ! -d learn/node_modules ]; then pnpm --dir learn install --frozen-lockfile; fi
	pnpm --dir learn run api:gen
	ASTRO_TELEMETRY_DISABLED=1 pnpm --dir learn exec astro dev --port $(DOCS_PORT) --host 127.0.0.1

pack: ## Build multi-RID native libraries and pack NuGet packages into artifacts/nuget/
	tools/pack-nuget.sh

verify-nuget: ## Verify packed NuGet packages end to end from an isolated local feed
	tools/verify-nuget-feed.sh

verify-web: ## Run live Chromium Playwright E2E gate for Ravia.Web + Ravia.WebGpu + packaged --web app ([SUITE=all|showcase|packaged])
	SUITE="$(SUITE)" tools/verify-web.sh

verify-web-parity: ## Run on-demand M12p Tier 1 (taffy diff) + Tier 2 (live Chromium HTML <-> WebGPU) parity suite ([SCENARIO=<name>])
	SCENARIO="$(SCENARIO)" tools/verify-web-parity.sh

bench: ## Run benchmarks
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo bench --manifest-path $(RUST_MANIFEST) --workspace; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		echo "Configure BenchmarkDotNet project in Makefile once benchmarks are added."; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

model-tool-test: ## Test the glTF optimizer (tools/ravia-model); skipped without its Node packages (npm ci && npm run fetch)
	@if [ -d tools/ravia-model/node_modules ] && [ -f tools/ravia-model/vendor/basis_encoder.wasm ]; then \
		$(call dx_time,model.test) npm --prefix tools/ravia-model test; \
	else \
		echo "model-tool-test: SKIPPED, run 'npm ci && npm run fetch' in tools/ravia-model first"; \
	fi

.PHONY: baseline baseline-test
BASELINE_GATE ?= language
baseline: ## Measure in disposable scratch (BASELINE_GATE=language|ci|aot-check|aot-check-mobile|docs)
	python3 -B tools/validation/baseline.py "$(BASELINE_GATE)" --report "artifacts/dx1/$(BASELINE_GATE)-$$$$.json"

baseline-test: ## Run validation tooling self-tests (required after editing tools/validation/; not included in make ci)
	python3 -B -m unittest discover -s tools/validation/tests

.PHONY: affected-plan keep-results
affected-plan: ## Explain which checks current changes need and outstanding integration work (BASE=<commit>; defaults to refs/ravia/verified-integration on main)
	@python3 -B tools/validation/planner.py $(if $(BASE),--base "$(BASE)")

keep-results: ## Record tree hashes, list kept results after a fix, and run remaining checks (KEEP_ARGS="plan --ledger ...")
	@python3 -B tools/validation/keep_results.py $(KEEP_ARGS)

.PHONY: quick affected engine-probe schedule-trial sample-pilot
quick: ## Focused per-edit feedback (BASE=<commit>); current full gates remain active until W7 V3 confirms activation
	@python3 -B tools/validation/runner.py quick $(if $(BASE),--base "$(BASE)")

affected: ## Affected task checks + outstanding integration obligations (BASE=<commit>); current full gates remain active until W7 V3 confirms activation
	@python3 -B tools/validation/runner.py affected $(if $(BASE),--base "$(BASE)")

engine-probe: ## Run the Step 2.4 dedicated native engine probe under the worktree lock (PROBE_ARGS=...)
	@python3 -B tools/validation/engine_probe.py $(PROBE_ARGS)

schedule-trial: ## Run an opt-in Step 1.5 live-scheduler command under the worktree lock (TRIAL_ARGS=...)
	@python3 -B tools/validation/live_schedule.py $(TRIAL_ARGS)

sample-pilot: ## Run an opt-in Step 1.6 sample-pilot command under the worktree lock (PILOT_ARGS=...)
	@python3 -B tools/validation/sample_pilot.py $(PILOT_ARGS)

.PHONY: check-boundaries
check-boundaries: ## Enforce DX2 manifest ownership, forbidden dependency closures (B1), private consumers, and independence fixtures (B8)
	python3 -B tools/validation/boundaries.py --check

ci: check-boundaries fmt-check lint model-tool-test coverage ## Run full integration CI quality gates (boundaries, fmt-check, lint, model tests, >= 90% coverage)

clean: ## Remove .NET, Rust, and coverage build artifacts
	@# Not `cargo clean`: it would remove only the link and leave the kept build behind.
	rm -rf native/target/* native/target/.[!.]* samples/Ravia.Samples.M6b/rust/target/* samples/Ravia.Samples.M6b/rust/target/.[!.]*
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet clean $(DOTNET_SLN); \
	fi
	rm -rf target TestResults tests/*/TestResults BenchmarkDotNet.Artifacts artifacts/nuget *.profraw *.profdata learn/_site learn/.astro learn/api/*.yml learn/api/.manifest learn/src/content/docs/api learn/obj

clean-temp: ## Remove disposable test results, AOT/mobile caches, llvm-cov/no-software/M6b Cargo caches, Learn build outputs, and packed artifacts (keeps desktop debug/release and three caches warm)
	rm -rf TestResults tests/*/TestResults samples/*/bin/Release/aot-publish samples/*/bin/Release/aot-publish-nosw samples/*/bin/Release/net11.0/osx-arm64 samples/*/obj/Release/net11.0/osx-arm64 native/target/llvm-cov-target native/target/no-software native/target/aarch64-apple-ios native/target/aarch64-apple-ios-sim native/target/aarch64-linux-android native/target/xcframework samples/Ravia.Samples.M6b/rust/target/* learn/_site learn/.astro learn/api learn/src/content/docs/api learn/obj tools/rider-plugin/build artifacts/nuget artifacts/coverage artifacts/previews artifacts/web-e2e artifacts/web-parity *.profraw *.profdata BenchmarkDotNet.Artifacts

disk-usage: ## Show top workspace, Rust target, and /tmp/ravia-* disk consumers
	@echo "=== Workspace ==="
	@du -sh . * 2>/dev/null | sort -hr | head -n 12
	@echo "=== native/target ==="
	@du -sh native/target/* 2>/dev/null | sort -hr || true
	@echo "=== /tmp/ravia-* ==="
	@du -shc /tmp/ravia-* 2>/dev/null | sort -hr | head -n 10 || echo "none"

rust-adopt: ## Move an existing native/target directory into the kept build root (deletes nothing)
	python3 -B tools/validation/cleanup.py adopt

endif
