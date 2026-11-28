.DEFAULT_GOAL := help

COVERAGE_MIN := 90
DOTNET_SLN := $(firstword $(wildcard *.slnx *.sln))
RUST_MANIFEST := $(firstword $(wildcard Cargo.toml native/Cargo.toml))
AOT_PROJECTS :=

.PHONY: help build build-release check fmt fmt-check lint test coverage aot-check bench ci clean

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
		dotnet test $(DOTNET_SLN) --collect:"XPlat Code Coverage"; \
	elif [ -z "$(RUST_MANIFEST)" ]; then \
		echo "No .sln/.slnx or Cargo.toml found yet (scaffold M0 first)."; \
	fi

aot-check: ## Verify Release NativeAOT publish for configured AOT_PROJECTS
	@if [ -n "$(AOT_PROJECTS)" ]; then \
		for proj in $(AOT_PROJECTS); do \
			dotnet publish $$proj -c Release -p:PublishAot=true; \
		done; \
	else \
		echo "No AOT_PROJECTS configured in Makefile yet (wire M0 host/sample here)."; \
	fi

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
	rm -rf target TestResults BenchmarkDotNet.Artifacts *.profraw *.profdata
