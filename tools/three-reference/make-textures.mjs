// Dev-only: writes the eight repo-owned golden textures of plan m10b F2b D13 (Apache-2.0, no third-party art) into
// tests/Ravia.Three.Tests/Goldens/three-r186/textures/. Pure integer/float maths + node:zlib, no npm dependency.
// Usage: node make-textures.mjs           (writes the PNGs)
//        node make-textures.mjs --check   (renders twice in memory, asserts byte equality and equality with the files)
// Every texture is ≤ 256², 8-bit RGBA (PNG colour type 6), opaque: data maps carry their values in the colour channels.

import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';

const here = path.dirname( fileURLToPath( import.meta.url ) );
const outDir = path.resolve( here, '../../tests/Ravia.Three.Tests/Goldens/three-r186/textures' );

// ---- PNG encoding (deterministic: fixed filter 0, zlib level 9, no ancillary chunks) -----------------------------
const crcTable = new Uint32Array( 256 ).map( ( _, n ) => {

	let c = n;
	for ( let k = 0; k < 8; k ++ ) c = c & 1 ? 0xedb88320 ^ ( c >>> 1 ) : c >>> 1;
	return c >>> 0;

} );
const crc32 = ( buf ) => {

	let c = 0xffffffff;
	for ( const b of buf ) c = crcTable[ ( c ^ b ) & 0xff ] ^ ( c >>> 8 );
	return ( c ^ 0xffffffff ) >>> 0;

};
function chunk( type, data ) {

	const len = Buffer.alloc( 4 ); len.writeUInt32BE( data.length );
	const td = Buffer.concat( [ Buffer.from( type, 'ascii' ), data ] );
	const crc = Buffer.alloc( 4 ); crc.writeUInt32BE( crc32( td ) );
	return Buffer.concat( [ len, td, crc ] );

}
function encodePng( w, h, rgba ) {

	const raw = Buffer.alloc( ( w * 4 + 1 ) * h );
	for ( let y = 0; y < h; y ++ ) {

		raw[ y * ( w * 4 + 1 ) ] = 0;
		rgba.copy( raw, y * ( w * 4 + 1 ) + 1, y * w * 4, ( y + 1 ) * w * 4 );

	}

	const ihdr = Buffer.alloc( 13 );
	ihdr.writeUInt32BE( w, 0 ); ihdr.writeUInt32BE( h, 4 ); ihdr[ 8 ] = 8; ihdr[ 9 ] = 6;
	return Buffer.concat( [ Buffer.from( [ 137, 80, 78, 71, 13, 10, 26, 10 ] ), chunk( 'IHDR', ihdr ),
		chunk( 'IDAT', zlib.deflateSync( raw, { level: 9 } ) ), chunk( 'IEND', Buffer.alloc( 0 ) ) ] );

}

// ---- helpers -----------------------------------------------------------------------------------------------------
const clamp01 = ( x ) => ( x < 0 ? 0 : x > 1 ? 1 : x );
const byte = ( x ) => Math.round( clamp01( x ) * 255 );

function image( w, h, fn ) {

	const rgba = Buffer.alloc( w * h * 4 );
	for ( let y = 0; y < h; y ++ ) {

		for ( let x = 0; x < w; x ++ ) {

			const [ r, g, b ] = fn( x, y );
			const i = ( y * w + x ) * 4;
			rgba[ i ] = r; rgba[ i + 1 ] = g; rgba[ i + 2 ] = b; rgba[ i + 3 ] = 255;

		}

	}

	return { w, h, rgba };

}

// Dome lattice shared by height_bumps and normal_bumps: 4 × 4 cosine domes per tile (tileable), height in [0, 1].
// (u, v) are texture coordinates with v up (image row 0 is v = 1, as three.js flipY uploads it).
const DOMES = 4;
const DOME_RADIUS = 0.4; // in cell units (cell = 1 / DOMES)
function domeHeight( u, v ) {

	const cu = u * DOMES - Math.floor( u * DOMES ) - 0.5;
	const cv = v * DOMES - Math.floor( v * DOMES ) - 0.5;
	const d = Math.sqrt( cu * cu + cv * cv ) / DOME_RADIUS;
	return d < 1 ? 0.5 + 0.5 * Math.cos( Math.PI * d ) : 0;

}
// Analytic gradient (dh/du, dh/dv) of domeHeight.
function domeGradient( u, v ) {

	const cu = u * DOMES - Math.floor( u * DOMES ) - 0.5;
	const cv = v * DOMES - Math.floor( v * DOMES ) - 0.5;
	const r = Math.sqrt( cu * cu + cv * cv );
	const d = r / DOME_RADIUS;
	if ( d >= 1 || r === 0 ) return [ 0, 0 ];
	const dhdr = - 0.5 * Math.PI * Math.sin( Math.PI * d ) / DOME_RADIUS; // per cell unit
	return [ dhdr * ( cu / r ) * DOMES, dhdr * ( cv / r ) * DOMES ];

}

// ---- the eight textures ------------------------------------------------------------------------------------------
const textures = {

	// sRGB colour grid, 8 × 8 cells: R by column, G by row, B checkered; 2-px black grid lines; a white triangle in
	// the top-left cell and a yellow dot in the top-right cell (orientation marks for flipY / wrap / rotation errors).
	uv_grid: () => image( 256, 256, ( x, y ) => {

		const i = x >> 5, j = y >> 5, lx = x & 31, ly = y & 31;
		if ( lx < 2 || ly < 2 ) return [ 0, 0, 0 ];
		if ( i === 0 && j === 0 && lx >= 6 && ly >= 6 && lx + ly <= 34 ) return [ 255, 255, 255 ];
		if ( i === 7 && j === 0 && ( lx - 17 ) ** 2 + ( ly - 17 ) ** 2 <= 64 ) return [ 255, 230, 0 ];
		return [ 16 + i * 32, 16 + ( 7 - j ) * 32, ( i + j ) & 1 ? 224 : 96 ];

	} ),

	// 8 × 8 checker of grey levels for alphaMap / alphaTest. R = level, G = 255 − level, B = level: R ≠ G, so sampling
	// the wrong channel (WebGL .g vs WebGPU .x) fails row 4.
	checker_alpha: () => image( 128, 128, ( x, y ) => {

		const level = Math.round( ( ( ( x >> 4 ) * 3 + ( y >> 4 ) * 5 ) % 8 ) * 255 / 7 );
		return [ level, 255 - level, level ];

	} ),

	// Tangent-space (OpenGL convention, +Y = +v) normal map of the dome lattice, strength 1.5.
	normal_bumps: () => image( 256, 256, ( x, y ) => {

		const u = ( x + 0.5 ) / 256, v = 1 - ( y + 0.5 ) / 256;
		const [ du, dv ] = domeGradient( u, v );
		const s = 1.5 / 16;
		let nx = - du * s, ny = - dv * s, nz = 1;
		const len = Math.sqrt( nx * nx + ny * ny + nz * nz );
		nx /= len; ny /= len; nz /= len;
		return [ byte( nx * 0.5 + 0.5 ), byte( ny * 0.5 + 0.5 ), byte( nz * 0.5 + 0.5 ) ];

	} ),

	// The height field the normal map was derived from (grey, R = G = B).
	height_bumps: () => image( 256, 256, ( x, y ) => {

		const h = byte( domeHeight( ( x + 0.5 ) / 256, 1 - ( y + 0.5 ) / 256 ) );
		return [ h, h, h ];

	} ),

	// Concentric ambient-occlusion rings around the centre, 0.35 … 1.
	ao_rings: () => image( 256, 256, ( x, y ) => {

		const dx = ( x + 0.5 ) / 256 - 0.5, dy = ( y + 0.5 ) / 256 - 0.5;
		const d = Math.sqrt( dx * dx + dy * dy );
		const ao = byte( 0.675 + 0.325 * Math.cos( d * Math.PI * 2 * 5 ) );
		return [ ao, ao, ao ];

	} ),

	// Packed ORM: R = occlusion (horizontal ramp 0.4 … 1), G = roughness (vertical ramp, 0 at the top row = v 1 …
	// 1 at the bottom), B = metalness (four diagonal bands 0, 1/3, 2/3, 1). Distinct per channel.
	orm: () => image( 256, 256, ( x, y ) => [
		byte( 0.4 + 0.6 * x / 255 ),
		byte( y / 255 ),
		byte( Math.min( 3, ( ( x + ( 255 - y ) ) >> 7 ) ) / 3 ),
	] ),

	// Lit clay sphere for MeshMatcapMaterial (view-space normal lookup), dark rim outside the disc.
	matcap_clay: () => image( 256, 256, ( x, y ) => {

		const nx = ( x + 0.5 ) / 128 - 1, ny = 1 - ( y + 0.5 ) / 128;
		const r2 = nx * nx + ny * ny;
		if ( r2 >= 1 ) return [ 40, 28, 24 ];
		const nz = Math.sqrt( 1 - r2 );
		const l = [ - 0.4, 0.6, 0.7 ], ll = Math.hypot( ...l );
		const ndl = Math.max( 0, ( nx * l[ 0 ] + ny * l[ 1 ] + nz * l[ 2 ] ) / ll );
		// Blinn half vector with the view along +z.
		const hx = l[ 0 ] / ll, hy = l[ 1 ] / ll, hz = l[ 2 ] / ll + 1, hl = Math.hypot( hx, hy, hz );
		const spec = Math.pow( Math.max( 0, ( nx * hx + ny * hy + nz * hz ) / hl ), 40 ) * 0.35;
		const k = 0.18 + 0.82 * ndl;
		return [ byte( 0.80 * k + spec ), byte( 0.55 * k + spec ), byte( 0.45 * k + spec ) ];

	} ),

	// 8 × 8 coloured dots on black (emissive map), anti-aliased edge over one pixel.
	emissive_dots: () => image( 256, 256, ( x, y ) => {

		const i = x >> 5, j = y >> 5;
		const dx = ( x & 31 ) + 0.5 - 16, dy = ( y & 31 ) + 0.5 - 16;
		const cover = clamp01( 9.5 - Math.sqrt( dx * dx + dy * dy ) );
		if ( cover === 0 ) return [ 0, 0, 0 ];
		const palette = [ [ 1, 0.2, 0.1 ], [ 1, 0.8, 0.1 ], [ 0.2, 1, 0.3 ], [ 0.1, 0.6, 1 ] ];
		const c = palette[ ( i + j * 3 ) & 3 ];
		return [ byte( c[ 0 ] * cover ), byte( c[ 1 ] * cover ), byte( c[ 2 ] * cover ) ];

	} ),

};

function renderAll() {

	const out = {};
	for ( const [ name, fn ] of Object.entries( textures ) ) {

		const { w, h, rgba } = fn();
		if ( w > 256 || h > 256 ) throw new Error( `${name}: ${w}x${h} exceeds 256²` );
		out[ name ] = encodePng( w, h, rgba );

	}

	return out;

}

if ( process.argv.includes( '--check' ) ) {

	const a = renderAll(), b = renderAll();
	let ok = true;
	for ( const name of Object.keys( a ) ) {

		const file = path.join( outDir, `${name}.png` );
		const same = a[ name ].equals( b[ name ] );
		const onDisk = fs.existsSync( file ) && fs.readFileSync( file ).equals( a[ name ] );
		if ( ! same || ! onDisk ) ok = false;
		console.log( `${same && onDisk ? 'ok  ' : 'FAIL'} ${name}.png (two runs equal: ${same}, equals file: ${onDisk})` );

	}

	process.exit( ok ? 0 : 1 );

}

fs.mkdirSync( outDir, { recursive: true } );
for ( const [ name, png ] of Object.entries( renderAll() ) ) {

	fs.writeFileSync( path.join( outDir, `${name}.png` ), png );
	console.log( `wrote ${name}.png (${png.length} B)` );

}
