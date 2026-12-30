// Unit test module declarations included at crate root by `lib.rs`.

#[cfg(test)]
mod tests;
#[cfg(test)]
mod tests_font_fallback;
#[cfg(test)]
mod tests_layout_parity;
#[cfg(test)]
mod tests_motion;
#[cfg(all(
    test,
    any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    )
))]
mod tests_software;
#[cfg(all(
    test,
    any(
        all(
            feature = "software-renderer",
            not(any(target_os = "ios", target_os = "android"))
        ),
        feature = "mobile-software-renderer"
    )
))]
mod tests_software_w7b;
#[cfg(test)]
mod tests_gpu_alloc;
#[cfg(test)]
mod tests_m13;
#[cfg(test)]
mod tests_m13_gpu;
#[cfg(test)]
mod tests_m14;
#[cfg(test)]
mod tests_m4b;
#[cfg(test)]
mod tests_m5a;
#[cfg(test)]
mod tests_m5a2;
#[cfg(test)]
mod tests_m5b1;
#[cfg(test)]
mod tests_m6c;
#[cfg(test)]
mod tests_m7a2;
#[cfg(test)]
mod tests_m8b;
#[cfg(test)]
mod tests_m9_abi;
#[cfg(test)]
mod tests_video;
#[cfg(test)]
mod tests_viewport;
#[cfg(test)]
mod tests_viewport_external;
#[cfg(test)]
mod tests_viewport_msaa;
#[cfg(test)]
mod tests_viewport_producer;
