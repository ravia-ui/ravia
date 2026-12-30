//! Image codecs, SVG rasterization and CPU staging over the shared frame ABI.
//!
//! The caller owns context lifetime, mirrors successful custom font registrations
//! and passes staged images to a renderer. Texture residency stays with the renderer.

mod dimensions;
pub mod image_animated;
pub mod image_cache;
pub mod image_compressed;
pub mod image_decode;
pub mod image_encode;
mod platform;
pub mod svg_raster;

#[cfg(test)]
mod tests_animated;
#[cfg(test)]
mod tests_cache;
#[cfg(test)]
mod tests_compressed;
#[cfg(test)]
mod tests_decode;
#[cfg(test)]
mod tests_svg;
