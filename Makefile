.DEFAULT_GOAL := help

COVERAGE_MIN := 90
DOTNET_SLN := $(firstword $(wildcard *.slnx *.sln))
RUST_MANIFEST := $(firstword $(wildcard Cargo.toml native/Cargo.toml))
AOT_PROJECTS := samples/Ravia.Samples.M0/Ravia.Samples.M0.csproj

.PHONY: help build build-release check fmt fmt-check lint test coverage aot-check pack bench ci clean

help: ## Show available targets
	@awk 'BEGIN {FS = ":.*## "} /^[a-zA-Z0-9_-]+:.*## / {printf "  \033[36m%-15s\033[0m %s\n", $$1, $$2}' $(MAKEFILE_LIST)

build: ## Build C# solution (and Rust native workspace if present) in Debug
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		env -u CARGO_TARGET_DIR cargo build --manifest-path $(RUST_MANIFEST) --workspace; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

build-release: ## Build C# solution (and Rust native workspace if present) in Release
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		env -u CARGO_TARGET_DIR cargo build --manifest-path $(RUST_MANIFEST) --workspace --release; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN) -c Release; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

check: ## Type-check C# and Rust targets without full packaging
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo check --manifest-path $(RUST_MANIFEST) --workspace --all-targets; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN) --no-restore; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

fmt: ## Format C# (dotnet format) and Rust (rustfmt) source files
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo fmt --manifest-path $(RUST_MANIFEST) --all; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet format $(DOTNET_SLN); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

fmt-check: ## Verify C# and Rust formatting without modifying files
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo fmt --manifest-path $(RUST_MANIFEST) --all -- --check; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet format $(DOTNET_SLN) --verify-no-changes; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

lint: ## Run strict analyzers / clippy (warnings are errors)
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo clippy --manifest-path $(RUST_MANIFEST) --workspace --all-targets -- -D warnings; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet build $(DOTNET_SLN) --no-incremental -p:TreatWarningsAsErrors=true; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

test: ## Run all C# and Rust unit/integration tests
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo test --manifest-path $(RUST_MANIFEST) --workspace; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet test $(DOTNET_SLN); \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

coverage: ## Run tests with line coverage gate (>= $(COVERAGE_MIN)%)
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		command -v cargo-llvm-cov >/dev/null 2>&1 || { echo "error: cargo-llvm-cov not installed (run: cargo install cargo-llvm-cov --locked)"; exit 1; }; \
		cargo llvm-cov --manifest-path $(RUST_MANIFEST) --workspace --summary-only --fail-under-lines $(COVERAGE_MIN); \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		rm -rf tests/*/TestResults TestResults; \
		dotnet test $(DOTNET_SLN) --collect:"XPlat Code Coverage"; \
		python3 -c 'import glob, sys, xml.etree.ElementTree as ET; files = glob.glob("tests/*/TestResults/*/coverage.cobertura.xml"); assert files, "No Cobertura XML generated"; covered = 0; valid = 0; [ (covered := covered + int(ET.parse(f).getroot().attrib["lines-covered"]), valid := valid + int(ET.parse(f).getroot().attrib["lines-valid"])) for f in files ]; pct = (100.0 * covered / valid) if valid else 0.0; print(f"C# Line Coverage: {pct:.2f}% ({covered}/{valid} lines, min $(COVERAGE_MIN)%)"); sys.exit(0 if pct >= $(COVERAGE_MIN) else 1)'; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

aot-check: ## Verify Release NativeAOT publish and run --smoke-check gate
	@if [ -n "$(AOT_PROJECTS)" ]; then \
		for proj in $(AOT_PROJECTS); do \
			dotnet publish $$proj -c Release -p:PublishAot=true; \
		done; \
		PUB_DIR=$$(dirname $$(ls -1 samples/Ravia.Samples.M0/bin/Release/net11.0/*/publish/Ravia.Samples.M0 | head -n 1)); \
		if [ -e "$$PUB_DIR/libravia_native.dylib" ] || [ -e "$$PUB_DIR/libravia_native.so" ]; then \
			echo "error: NativeAOT publish directory must not ship sidecar libravia_native dynamic library"; \
			exit 1; \
		fi; \
		"$$PUB_DIR/Ravia.Samples.M0" --warmup-shader-cache; \
		"$$PUB_DIR/Ravia.Samples.M0" --smoke-check; \
	else \
		echo "No AOT_PROJECTS configured in Makefile yet (wire M0 host/sample here)."; \
	fi

pack: ## Pack NuGet packages into artifacts/nuget/
	dotnet pack $(DOTNET_SLN) -c Release -o artifacts/nuget

bench: ## Run benchmarks
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		cargo bench --manifest-path $(RUST_MANIFEST) --workspace; \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		echo "Configure BenchmarkDotNet project in Makefile once benchmarks are added."; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

ci: fmt-check lint coverage ## Run full local CI quality gates (fmt, analyzers/clippy, coverage)

clean: ## Remove .NET, Rust, and coverage build artifacts
	@if [ -n "$(RUST_MANIFEST)" ]; then \
		env -u CARGO_TARGET_DIR cargo clean --manifest-path $(RUST_MANIFEST); \
	fi
	@if [ -n "$(DOTNET_SLN)" ]; then \
		dotnet clean $(DOTNET_SLN); \
	fi
	rm -rf target TestResults tests/*/TestResults BenchmarkDotNet.Artifacts *.profraw *.profdata
