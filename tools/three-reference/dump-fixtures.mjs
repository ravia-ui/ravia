// Dev-only: dumps three.js r186 reference data for Ravia.Three tests (plan m10a A17).
// Usage: npm ci && npm run fixtures   (writes tests/Ravia.Three.Tests/Fixtures/three-r186/*.json)
// three.js is MIT-licensed (see node_modules/three/LICENSE); the generated numbers are test data.

import { createHash } from 'node:crypto';
import { HDRLoader } from 'three/addons/loaders/HDRLoader.js';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import * as THREE from 'three';
import { SRGBToLinear, LinearToSRGB } from 'three/src/math/ColorManagement.js';
import RenderList from 'three/src/renderers/common/RenderList.js';

const here = dirname( fileURLToPath( import.meta.url ) );
const outDir = join( here, '..', '..', 'tests', 'Ravia.Three.Tests', 'Fixtures', 'three-r186' );
const sharedFixturesDir = join( here, '..', '..', 'assets', 'fixtures' );
mkdirSync( outDir, { recursive: true } );
mkdirSync( join( sharedFixturesDir, 'three-r186' ), { recursive: true } );

if ( THREE.REVISION !== '186' ) throw new Error( `expected three r186, got r${THREE.REVISION}` );

// mulberry32, fixed seed: identical inputs on every run.
let seed = 0x5eed1234;
function rand() {

	seed |= 0; seed = seed + 0x6D2B79F5 | 0;
	let t = Math.imul( seed ^ seed >>> 15, 1 | seed );
	t = t + Math.imul( t ^ t >>> 7, 61 | t ) ^ t;
	return ( ( t ^ t >>> 14 ) >>> 0 ) / 4294967296;

}

const r = ( lo = - 5, hi = 5 ) => lo + ( hi - lo ) * rand();
const f32 = ( x ) => Math.fround( x );
const ORDERS = [ 'XYZ', 'YXZ', 'ZXY', 'ZYX', 'YZX', 'XZY' ];
const N = 24;

// Inputs are rounded to float32 so the C# side receives exactly the same values.
const vec3 = () => new THREE.Vector3( f32( r() ), f32( r() ), f32( r() ) );
const unitQuat = () => new THREE.Quaternion( f32( r( - 1, 1 ) ), f32( r( - 1, 1 ) ), f32( r( - 1, 1 ) ), f32( r( - 1, 1 ) ) ).normalize();
const euler = ( order ) => new THREE.Euler( f32( r( - Math.PI, Math.PI ) ), f32( r( - Math.PI, Math.PI ) ), f32( r( - Math.PI, Math.PI ) ), order );
const v3 = ( v ) => [ v.x, v.y, v.z ];
const q4 = ( q ) => [ q.x, q.y, q.z, q.w ];
const e4 = ( e ) => [ e.x, e.y, e.z, e.order ];
const m16 = ( m ) => Array.from( m.elements );
const m9 = ( m ) => Array.from( m.elements );
const f32q = ( q ) => new THREE.Quaternion( f32( q.x ), f32( q.y ), f32( q.z ), f32( q.w ) );
const randMatrix = () => new THREE.Matrix4().compose( vec3(), f32q( unitQuat() ), new THREE.Vector3( f32( r( 0.2, 3 ) ), f32( r( 0.2, 3 ) ), f32( r( 0.2, 3 ) ) ) );

function write( name, data ) {

	writeFileSync( join( outDir, `${name}.json` ), JSON.stringify( { three: THREE.REVISION, ...data } ) + '\n' );

}

// ---- Math operation vectors -------------------------------------------------------------------
function mathFixtures() {

	const cases = {};
	const push = ( op, input, output ) => ( cases[ op ] ??= [] ).push( { in: input, out: output } );

	for ( let i = 0; i < N; i ++ ) {

		const a = vec3(), b = vec3(), m = randMatrix(), q = f32q( unitQuat() );
		push( 'Vector3.applyMatrix4', { v: v3( a ), m: m16( m ) }, v3( a.clone().applyMatrix4( m ) ) );
		push( 'Vector3.applyQuaternion', { v: v3( a ), q: q4( q ) }, v3( a.clone().applyQuaternion( q ) ) );
		push( 'Vector3.cross', { a: v3( a ), b: v3( b ) }, v3( a.clone().cross( b ) ) );
		push( 'Vector3.angleTo', { a: v3( a ), b: v3( b ) }, a.angleTo( b ) );
		push( 'Vector3.transformDirection', { v: v3( a ), m: m16( m ) }, v3( a.clone().transformDirection( m ) ) );
		for ( const order of ORDERS ) {

			const e = euler( order );
			push( 'Vector3.applyEuler', { v: v3( a ), e: e4( e ) }, v3( a.clone().applyEuler( e ) ) );
			push( 'Matrix4.makeRotationFromEuler', { e: e4( e ) }, m16( new THREE.Matrix4().makeRotationFromEuler( e ) ) );
			push( 'Quaternion.setFromEuler', { e: e4( e ) }, q4( new THREE.Quaternion().setFromEuler( e ) ) );
			push( 'Euler.setFromQuaternion', { q: q4( q ), order }, e4( new THREE.Euler().setFromQuaternion( q, order ) ) );
			push( 'Euler.setFromRotationMatrix', { m: m16( m ), order }, e4( new THREE.Euler().setFromRotationMatrix( m, order ) ) );

		}

		const m2 = randMatrix();
		push( 'Matrix4.multiply', { a: m16( m ), b: m16( m2 ) }, m16( m.clone().multiply( m2 ) ) );
		push( 'Matrix4.invert', { m: m16( m ) }, m16( m.clone().invert() ) );
		push( 'Matrix4.determinant', { m: m16( m ) }, m.determinant() );
		const pos = new THREE.Vector3(), quat = new THREE.Quaternion(), scl = new THREE.Vector3();
		m.decompose( pos, quat, scl );
		push( 'Matrix4.decompose', { m: m16( m ) }, { position: v3( pos ), quaternion: q4( quat ), scale: v3( scl ) } );
		push( 'Matrix4.compose', { position: v3( a ), quaternion: q4( q ), scale: v3( b ) }, m16( new THREE.Matrix4().compose( a, q, b ) ) );
		push( 'Matrix4.lookAt', { eye: v3( a ), target: v3( b ), up: [ 0, 1, 0 ] }, m16( new THREE.Matrix4().lookAt( a, b, new THREE.Vector3( 0, 1, 0 ) ) ) );
		push( 'Matrix3.getNormalMatrix', { m: m16( m ) }, m9( new THREE.Matrix3().getNormalMatrix( m ) ) );
		const q2 = f32q( unitQuat() ), t = f32( r( 0, 1 ) );
		push( 'Quaternion.slerp', { a: q4( q ), b: q4( q2 ), t }, q4( q.clone().slerp( q2, t ) ) );
		push( 'Quaternion.setFromRotationMatrix', { m: m16( m ) }, q4( new THREE.Quaternion().setFromRotationMatrix( m ) ) );
		const ua = a.clone().normalize(), ub = b.clone().normalize();
		push( 'Quaternion.setFromUnitVectors', { a: v3( ua ), b: v3( ub ) }, q4( new THREE.Quaternion().setFromUnitVectors( ua, ub ) ) );
		push( 'Quaternion.angleTo', { a: q4( q ), b: q4( q2 ) }, q.angleTo( q2 ) );

		// Bounds
		const pts = [ vec3(), vec3(), vec3(), vec3() ];
		const box = new THREE.Box3().setFromPoints( pts );
		push( 'Box3.setFromPoints', { points: pts.map( v3 ) }, { min: v3( box.min ), max: v3( box.max ) } );
		push( 'Box3.applyMatrix4', { min: v3( box.min ), max: v3( box.max ), m: m16( m ) }, ( ( bx ) => ( { min: v3( bx.min ), max: v3( bx.max ) } ) )( box.clone().applyMatrix4( m ) ) );
		const sphere = new THREE.Sphere().setFromPoints( pts );
		push( 'Sphere.setFromPoints', { points: pts.map( v3 ) }, { center: v3( sphere.center ), radius: sphere.radius } );
		push( 'Sphere.applyMatrix4', { center: v3( sphere.center ), radius: sphere.radius, m: m16( m ) }, ( ( s ) => ( { center: v3( s.center ), radius: s.radius } ) )( sphere.clone().applyMatrix4( m ) ) );
		const ray = new THREE.Ray( a, b.clone().normalize() );
		const hit = new THREE.Vector3();
		push( 'Ray.intersectBox', { origin: v3( ray.origin ), direction: v3( ray.direction ), min: v3( box.min ), max: v3( box.max ) }, ray.intersectBox( box, hit ) ? v3( hit ) : null );
		push( 'Ray.intersectSphere', { origin: v3( ray.origin ), direction: v3( ray.direction ), center: v3( sphere.center ), radius: sphere.radius }, ray.intersectSphere( sphere, hit ) ? v3( hit ) : null );
		push( 'Ray.distanceToPoint', { origin: v3( ray.origin ), direction: v3( ray.direction ), point: v3( pts[ 0 ] ) }, ray.distanceToPoint( pts[ 0 ] ) );
		const tri = new THREE.Triangle( pts[ 0 ], pts[ 1 ], pts[ 2 ] );
		push( 'Ray.intersectTriangle', { origin: v3( ray.origin ), direction: v3( ray.direction ), a: v3( tri.a ), b: v3( tri.b ), c: v3( tri.c ), backfaceCulling: false }, ray.intersectTriangle( tri.a, tri.b, tri.c, false, hit ) ? v3( hit ) : null );
		const plane = new THREE.Plane().setFromCoplanarPoints( pts[ 0 ], pts[ 1 ], pts[ 2 ] );
		push( 'Plane.setFromCoplanarPoints', { a: v3( pts[ 0 ] ), b: v3( pts[ 1 ] ), c: v3( pts[ 2 ] ) }, { normal: v3( plane.normal ), constant: plane.constant } );
		const pm = plane.clone().applyMatrix4( m );
		push( 'Plane.applyMatrix4', { normal: v3( plane.normal ), constant: plane.constant, m: m16( m ) }, { normal: v3( pm.normal ), constant: pm.constant } );
		push( 'Ray.intersectPlane', { origin: v3( ray.origin ), direction: v3( ray.direction ), normal: v3( plane.normal ), constant: plane.constant }, ray.intersectPlane( plane, hit ) ? v3( hit ) : null );
		push( 'Triangle.getNormal', { a: v3( tri.a ), b: v3( tri.b ), c: v3( tri.c ) }, v3( tri.getNormal( new THREE.Vector3() ) ) );
		push( 'Triangle.closestPointToPoint', { a: v3( tri.a ), b: v3( tri.b ), c: v3( tri.c ), p: v3( pts[ 3 ] ) }, v3( tri.closestPointToPoint( pts[ 3 ], new THREE.Vector3() ) ) );
		const bc = new THREE.Vector3();
		push( 'Triangle.getBarycoord', { a: v3( tri.a ), b: v3( tri.b ), c: v3( tri.c ), p: v3( pts[ 3 ] ) }, THREE.Triangle.getBarycoord( pts[ 3 ], tri.a, tri.b, tri.c, bc ) ? v3( bc ) : null );
		const sph = new THREE.Spherical().setFromVector3( a );
		push( 'Spherical.setFromVector3', { v: v3( a ) }, [ sph.radius, sph.phi, sph.theta ] );
		push( 'Vector3.setFromSpherical', { radius: sph.radius, phi: sph.phi, theta: sph.theta }, v3( new THREE.Vector3().setFromSpherical( sph ) ) );

	}

	write( 'math', { cases } );

}

// ---- Color --------------------------------------------------------------------------------------
function colorFixtures() {

	const toRec = ( c ) => ( { r: c.r, g: c.g, b: c.b, hex: c.getHex(), hexString: c.getHexString() } );
	const names = Object.keys( THREE.Color.NAMES ).map( ( name ) => ( { name, ...toRec( new THREE.Color( name ) ) } ) );
	const hexes = [ 0x000000, 0xffffff, 0xff0000, 0x00ff00, 0x0000ff, 0x123456, 0x808080, 0xff69b4, 0x7f7f7f, 0x010203 ].map( ( hex ) => ( { hex, ...toRec( new THREE.Color( hex ) ) } ) );
	const styles = [ '#f00', '#ff8800', '#FF8800', 'rgb(255,0,0)', 'rgb( 0, 128, 255 )', 'rgba(255, 0, 0, 0.5)', 'rgb(100%, 50%, 0%)', 'hsl(120, 50%, 50%)', 'hsl( 200, 100%, 25% )', 'hsla(0, 100%, 50%, 0.3)', 'hotpink', 'HotPink', 'transparent' ]
		.map( ( style ) => {

			const c = new THREE.Color( 0x123456 );
			c.setStyle( style );
			return { style, ...toRec( c ) };

		} );
	const hsl = [];
	for ( let i = 0; i < N; i ++ ) {

		const h = f32( r( 0, 1 ) ), s = f32( r( 0, 1 ) ), l = f32( r( 0, 1 ) );
		const c = new THREE.Color().setHSL( h, s, l );
		const back = c.getHSL( { h: 0, s: 0, l: 0 } );
		hsl.push( { h, s, l, ...toRec( c ), back: [ back.h, back.s, back.l ] } );

	}

	const transfer = [];
	for ( let i = 0; i <= 20; i ++ ) {

		const v = i / 20;
		transfer.push( { v, srgbToLinear: SRGBToLinear( v ), linearToSrgb: LinearToSRGB( v ) } );

	}

	write( 'color', { names, hexes, styles, hsl, transfer } );

}

// ---- Cameras & frustum -------------------------------------------------------------------------
function cameraFixtures() {

	const out = [];
	const systems = [ [ 'WebGL', THREE.WebGLCoordinateSystem ], [ 'WebGPU', THREE.WebGPUCoordinateSystem ] ];
	for ( const [ sysName, sys ] of systems ) {

		const variants = [
			{ name: 'perspective-default', make: () => new THREE.PerspectiveCamera() },
			{ name: 'perspective-75', make: () => new THREE.PerspectiveCamera( 75, 16 / 9, 0.1, 1000 ) },
			{ name: 'perspective-zoom', make: () => {

				const c = new THREE.PerspectiveCamera( 60, 1.5, 0.5, 200 ); c.zoom = 2; return c;

			} },
			{ name: 'perspective-viewoffset', make: () => {

				const c = new THREE.PerspectiveCamera( 50, 2, 0.1, 100 ); c.setViewOffset( 1920, 1080, 480, 270, 960, 540 ); return c;

			} },
			{ name: 'orthographic-default', make: () => new THREE.OrthographicCamera() },
			{ name: 'orthographic-box', make: () => {

				const c = new THREE.OrthographicCamera( - 4, 4, 3, - 3, 0.1, 50 ); c.zoom = 1.5; return c;

			} },
			{ name: 'orthographic-viewoffset', make: () => {

				const c = new THREE.OrthographicCamera( - 2, 2, 1, - 1, 1, 10 ); c.setViewOffset( 800, 400, 100, 50, 400, 200 ); return c;

			} },
		];
		for ( const v of variants ) {

			const cam = v.make();
			cam.coordinateSystem = sys;
			cam.position.set( 1, 2, 5 );
			cam.lookAt( 0, 0.5, 0 );
			cam.updateProjectionMatrix();
			cam.updateMatrixWorld();
			const pv = new THREE.Matrix4().multiplyMatrices( cam.projectionMatrix, cam.matrixWorldInverse );
			const frustum = new THREE.Frustum().setFromProjectionMatrix( pv, sys );
			const spheres = [];
			for ( let i = 0; i < N; i ++ ) {

				const s = new THREE.Sphere( new THREE.Vector3( f32( r( - 8, 8 ) ), f32( r( - 8, 8 ) ), f32( r( - 20, 8 ) ) ), f32( r( 0.1, 2 ) ) );
				spheres.push( { center: v3( s.center ), radius: s.radius, intersects: frustum.intersectsSphere( s ) } );

			}

			const points = [];
			for ( let i = 0; i < N; i ++ ) {

				const p = new THREE.Vector3( f32( r( - 6, 6 ) ), f32( r( - 6, 6 ) ), f32( r( - 20, 6 ) ) );
				const ndc = p.clone().project( cam );
				points.push( { p: v3( p ), contains: frustum.containsPoint( p ), ndc: v3( ndc ) } );

			}

			out.push( {
				name: v.name, system: sysName,
				projection: m16( cam.projectionMatrix ), projectionInverse: m16( cam.projectionMatrixInverse ),
				matrixWorld: m16( cam.matrixWorld ), matrixWorldInverse: m16( cam.matrixWorldInverse ),
				planes: frustum.planes.map( ( p ) => ( { normal: v3( p.normal ), constant: p.constant } ) ),
				spheres, points,
				effectiveFov: cam.isPerspectiveCamera ? cam.getEffectiveFOV() : null,
				focalLength: cam.isPerspectiveCamera ? cam.getFocalLength() : null,
			} );

		}

	}

	write( 'cameras', { cameras: out } );

}

// ---- Object3D hierarchy & rotation sync ---------------------------------------------------------
function objectFixtures() {

	const objRec = ( o ) => ( { position: v3( o.position ), rotation: e4( o.rotation ), quaternion: q4( o.quaternion ), scale: v3( o.scale ), matrix: m16( o.matrix ), matrixWorld: m16( o.matrixWorld ) } );

	// Hierarchy: root -> a -> b -> c, rotated/scaled at each level.
	const root = new THREE.Group(), a = new THREE.Object3D(), b = new THREE.Object3D(), c = new THREE.Object3D();
	root.add( a ); a.add( b ); b.add( c );
	a.position.set( 1, 2, 3 ); a.rotation.set( 0.3, - 0.2, 0.1 ); a.scale.set( 2, 2, 2 );
	b.position.set( - 1, 0, 0.5 ); b.quaternion.setFromAxisAngle( new THREE.Vector3( 0, 1, 0 ), 0.7 );
	c.position.set( 0, 1, 0 ); c.rotation.set( 0.1, 0.2, 0.3, 'ZYX' ); c.scale.set( 1, 0.5, 2 );
	root.updateMatrixWorld();
	const worldPos = c.getWorldPosition( new THREE.Vector3() );
	const worldQuat = c.getWorldQuaternion( new THREE.Quaternion() );
	const worldScale = c.getWorldScale( new THREE.Vector3() );
	const localOf = c.worldToLocal( new THREE.Vector3( 1, 1, 1 ) );
	const worldOf = c.localToWorld( new THREE.Vector3( 1, 1, 1 ) );
	const hierarchy = { a: objRec( a ), b: objRec( b ), c: objRec( c ), cWorldPosition: v3( worldPos ), cWorldQuaternion: q4( worldQuat ), cWorldScale: v3( worldScale ), cWorldToLocal111: v3( localOf ), cLocalToWorld111: v3( worldOf ) };

	// attach(): move c under root keeping its world transform.
	root.attach( c );
	root.updateMatrixWorld();
	hierarchy.cAfterAttach = objRec( c );

	// lookAt for a non-camera object and for a camera (opposite facing).
	const looker = new THREE.Object3D(); looker.position.set( 1, 2, 3 ); looker.lookAt( - 2, 0, 1 );
	const cam = new THREE.PerspectiveCamera(); cam.position.set( 1, 2, 3 ); cam.lookAt( - 2, 0, 1 );
	hierarchy.objectLookAt = q4( looker.quaternion ); hierarchy.cameraLookAt = q4( cam.quaternion );

	// Rotation sync sequences (three.js keeps rotation/quaternion in sync through onChange).
	const seq = [];
	const run = ( name, fn ) => {

		const o = new THREE.Object3D(); fn( o ); o.updateMatrix(); seq.push( { name, ...objRec( o ) } );

	};

	run( 'quaternion-then-euler', ( o ) => {

		o.quaternion.setFromAxisAngle( new THREE.Vector3( 1, 1, 0 ).normalize(), 0.8 ); o.rotation.x += 0.3;

	} );
	run( 'euler-then-quaternion', ( o ) => {

		o.rotation.set( 0.4, 0.5, 0.6 ); o.quaternion.multiply( new THREE.Quaternion().setFromAxisAngle( new THREE.Vector3( 0, 0, 1 ), 0.25 ) );

	} );
	run( 'lookat-then-euler', ( o ) => {

		o.position.set( 0, 1, 2 ); o.lookAt( 3, - 1, - 2 ); o.rotation.y += 0.1;

	} );
	run( 'order-change', ( o ) => {

		o.rotation.set( 0.4, 0.5, 0.6, 'XYZ' ); o.rotation.reorder( 'ZXY' );

	} );
	run( 'rotate-on-axis', ( o ) => {

		o.rotation.set( 0.2, 0, 0 ); o.rotateOnAxis( new THREE.Vector3( 0, 1, 0 ), 0.5 ); o.rotateZ( 0.3 );

	} );
	run( 'rotate-on-world-axis', ( o ) => {

		o.rotation.set( 0.2, 0.3, 0 ); o.rotateOnWorldAxis( new THREE.Vector3( 1, 0, 0 ), 0.4 ); o.translateZ( 2 );

	} );
	run( 'apply-matrix4', ( o ) => {

		o.position.set( 1, 0, 0 ); o.applyMatrix4( new THREE.Matrix4().makeRotationY( 0.9 ).setPosition( 0, 2, 0 ) );

	} );

	write( 'object3d', { hierarchy, sequences: seq } );

}

// ---- Geometries ------------------------------------------------------------------------------
function geometryFixtures() {

	const g = THREE;
	const variants = [
		[ 'BoxGeometry', [], [ 2, 3, 4, 2, 3, 1 ] ],
		[ 'PlaneGeometry', [], [ 4, 2, 3, 2 ] ],
		[ 'SphereGeometry', [], [ 2, 8, 6, 0.5, Math.PI, 0.2, 2 ] ],
		[ 'CylinderGeometry', [], [ 0.5, 1, 2, 7, 2, true, 0.3, 4 ] ],
		[ 'ConeGeometry', [], [ 1.5, 3, 9, 2, false, 0.1, 5 ] ],
		[ 'CircleGeometry', [], [ 2, 7, 0.4, 4 ] ],
		[ 'RingGeometry', [], [ 0.3, 1.2, 9, 2, 0.5, 5 ] ],
		[ 'TorusGeometry', [], [ 2, 0.5, 6, 12, 5, 0.2, 5.5 ] ],
		[ 'TorusKnotGeometry', [], [ 1.5, 0.3, 32, 6, 3, 5 ] ],
		[ 'CapsuleGeometry', [], [ 0.5, 2, 3, 6, 2 ] ],
		[ 'IcosahedronGeometry', [], [ 2, 2 ] ],
		[ 'OctahedronGeometry', [], [ 1.5, 1 ] ],
		[ 'TetrahedronGeometry', [], [ 1, 3 ] ],
		[ 'DodecahedronGeometry', [], [ 2, 1 ] ],
	];
	const geoms = [];
	const attr = ( geo, name ) => geo.getAttribute( name ) ? Array.from( geo.getAttribute( name ).array ) : null;
	for ( const [ type, def, alt ] of variants ) {

		for ( const [ label, args ] of [ [ 'default', def ], [ 'custom', alt ] ] ) {

			const geo = new g[ type ]( ...args );
			geo.computeBoundingSphere();
			geo.computeBoundingBox();
			geoms.push( {
				type, label, args, parameters: geo.parameters,
				index: geo.index ? Array.from( geo.index.array ) : null,
				position: attr( geo, 'position' ), normal: attr( geo, 'normal' ), uv: attr( geo, 'uv' ),
				groups: geo.groups,
				boundingSphere: { center: v3( geo.boundingSphere.center ), radius: geo.boundingSphere.radius },
				boundingBox: { min: v3( geo.boundingBox.min ), max: v3( geo.boundingBox.max ) },
			} );

		}

	}

	// Polyhedron with explicit data (a triangular prism-like custom set).
	const verts = [ 1, 1, 1, - 1, - 1, 1, - 1, 1, - 1, 1, - 1, - 1 ];
	const idx = [ 2, 1, 0, 0, 3, 2, 1, 3, 0, 2, 3, 1 ];
	const poly = new THREE.PolyhedronGeometry( verts, idx, 1.5, 1 );
	poly.computeBoundingSphere();
	poly.computeBoundingBox();
	geoms.push( { type: 'PolyhedronGeometry', label: 'custom', args: [ verts, idx, 1.5, 1 ], parameters: poly.parameters, index: null, position: attr( poly, 'position' ), normal: attr( poly, 'normal' ), uv: attr( poly, 'uv' ), groups: poly.groups, boundingSphere: { center: v3( poly.boundingSphere.center ), radius: poly.boundingSphere.radius }, boundingBox: { min: v3( poly.boundingBox.min ), max: v3( poly.boundingBox.max ) } } );

	// BufferGeometry operations on a box.
	const box = new THREE.BoxGeometry( 1, 2, 3, 2, 1, 1 );
	const nonIndexed = box.toNonIndexed();
	const recomputed = new THREE.BoxGeometry( 1, 2, 3, 2, 1, 1 ); recomputed.deleteAttribute( 'normal' ); recomputed.computeVertexNormals();
	const centered = new THREE.SphereGeometry( 1, 6, 4 ).translate( 1, 2, 3 ).center();
	const ops = {
		toNonIndexedPosition: attr( nonIndexed, 'position' ),
		computeVertexNormals: attr( recomputed, 'normal' ),
		centeredPosition: attr( centered, 'position' ),
	};

	write( 'geometries', { geometries: geoms, ops } );

}

// ---- Render-list sorting (r186 RenderList painterSortStable / reversePainterSortStable) --------
// Items: [ id, groupOrder, renderOrder, z, transparent ]. Pushed in array order, then `.sort()`.
function sortingFixtures() {

	const fakeLighting = { getNode: () => ( { setLights() {} } ) };
	const camera = { reversedDepth: false };
	const run = ( items ) => {

		const list = new RenderList( fakeLighting, {}, camera );
		list.begin();
		for ( const [ id, groupOrder, renderOrder, z, transparent ] of items ) {

			list.push( { id, renderOrder, occlusionTest: false }, {}, { transparent, transmission: 0 }, groupOrder, z, null, null );

		}

		list.sort();
		return { opaque: list.opaque.map( ( i ) => i.id ), transparent: list.transparent.map( ( i ) => i.id ) };

	};

	const cases = [];
	const add = ( name, items ) => cases.push( { name, items, ...run( items ) } );

	add( 'z_only', [ [ 1, 0, 0, 3.5, false ], [ 2, 0, 0, 1.25, false ], [ 3, 0, 0, 2, false ], [ 4, 0, 0, 3.5, true ], [ 5, 0, 0, 1.25, true ], [ 6, 0, 0, 2, true ] ] );
	add( 'render_order_beats_z', [ [ 10, 0, 2, 0.5, false ], [ 11, 0, 1, 9, false ], [ 12, 0, - 1, 4, false ], [ 13, 0, 2, 0.5, true ], [ 14, 0, 1, 9, true ], [ 15, 0, - 1, 4, true ] ] );
	add( 'group_order_beats_render_order', [ [ 20, 1, - 5, 0, false ], [ 21, 0, 5, 0, false ], [ 22, - 1, 0, 0, false ], [ 23, 1, - 5, 0, true ], [ 24, 0, 5, 0, true ], [ 25, - 1, 0, 0, true ] ] );
	add( 'equal_z_ties_by_id', [ [ 33, 0, 0, 1, false ], [ 31, 0, 0, 1, false ], [ 32, 0, 0, 1, false ], [ 43, 0, 0, 1, true ], [ 41, 0, 0, 1, true ], [ 42, 0, 0, 1, true ] ] );
	add( 'full_ties_keep_push_order', [ [ 50, 0, 0, 2, false ], [ 50, 0, 0, 2, false ], [ 51, 0, 0, 2, true ], [ 51, 0, 0, 2, true ], [ 49, 0, 0, 2, true ] ] );
	add( 'negative_and_signed_zero_z', [ [ 60, 0, 0, - 0.5, false ], [ 61, 0, 0, 0, false ], [ 62, 0, 0, - 0, false ], [ 63, 0, 0, - 2.75, false ], [ 64, 0, 0, - 0.5, true ], [ 65, 0, 0, 0, true ], [ 66, 0, 0, - 0, true ], [ 67, 0, 0, - 2.75, true ] ] );

	// Seeded mix: small integer orders and float32 z values with deliberate collisions.
	const mixed = [];
	for ( let i = 0; i < 40; i ++ ) {

		const z = f32( Math.floor( r( 0, 8 ) ) * 0.375 - 1 );
		mixed.push( [ 100 + Math.floor( r( 0, 30 ) ), Math.floor( r( - 1, 2 ) ), Math.floor( r( - 2, 2 ) ), z, rand() < 0.5 ] );

	}

	add( 'seeded_mix', mixed );

	writeFileSync( join( sharedFixturesDir, 'three-r186', 'sorting.json' ), JSON.stringify( { three: THREE.REVISION, cases } ) + '\n' );

}

// F2a (plan m10b A1/A2/§6.3): light defaults, power and the world-space values a light record carries.
function lightFixtures() {

	const rgb = ( c ) => [ c.r, c.g, c.b ];
	const defaults = {
		ambient: new THREE.AmbientLight(),
		hemisphere: new THREE.HemisphereLight(),
		directional: new THREE.DirectionalLight(),
		point: new THREE.PointLight(),
		spot: new THREE.SpotLight(),
	};
	const defaultsOut = {};
	for ( const [ k, l ] of Object.entries( defaults ) ) {

		defaultsOut[ k ] = {
			type: l.type, color: rgb( l.color ), intensity: l.intensity, position: v3( l.position ),
			groundColor: l.groundColor ? rgb( l.groundColor ) : null,
			distance: l.distance ?? null, decay: l.decay ?? null, angle: l.angle ?? null, penumbra: l.penumbra ?? null,
			power: l.power ?? null, castShadow: l.castShadow,
		};

	}

	const cases = [];
	const kinds = [ 'Ambient', 'Hemisphere', 'Directional', 'Point', 'Spot' ];
	for ( let i = 0; i < 40; i ++ ) {

		const kind = kinds[ i % kinds.length ];
		const hex = Math.floor( rand() * 0xffffff );
		const intensity = f32( r( 0.1, 10 ) );
		const ground = Math.floor( rand() * 0xffffff );
		const distance = rand() < 0.5 ? 0 : f32( r( 1, 20 ) );
		const decay = f32( r( 0, 3 ) );
		const angle = f32( r( 0.05, 1.5 ) );
		const penumbra = f32( r( 0, 1 ) );
		let light;
		switch ( kind ) {

			case 'Ambient': light = new THREE.AmbientLight( hex, intensity ); break;
			case 'Hemisphere': light = new THREE.HemisphereLight( hex, ground, intensity ); break;
			case 'Directional': light = new THREE.DirectionalLight( hex, intensity ); break;
			case 'Point': light = new THREE.PointLight( hex, intensity, distance, decay ); break;
			default: light = new THREE.SpotLight( hex, intensity, distance, angle, penumbra, decay );

		}

		const parentPosition = vec3();
		const parentRotation = euler( 'XYZ' );
		const position = vec3();
		const target = vec3();
		const targetInScene = i % 4 !== 3;
		const scene = new THREE.Scene();
		const parent = new THREE.Group();
		parent.position.copy( parentPosition );
		parent.rotation.copy( parentRotation );
		scene.add( parent );
		light.position.copy( position );
		parent.add( light );
		if ( light.target ) {

			light.target.position.copy( target );
			if ( targetInScene ) scene.add( light.target );

		}

		scene.updateMatrixWorld();
		const world = new THREE.Vector3().setFromMatrixPosition( light.matrixWorld );
		const targetWorld = light.target ? new THREE.Vector3().setFromMatrixPosition( light.target.matrixWorld ) : null;
		const scaled = light.color.clone().multiplyScalar( light.intensity );
		const direction = kind === 'Hemisphere' ? world.clone().normalize()
			: targetWorld ? world.clone().sub( targetWorld ).normalize() : null;
		cases.push( {
			kind, hex, intensity, ground, distance, decay, angle, penumbra,
			parentPosition: v3( parentPosition ), parentRotation: e4( parentRotation ), position: v3( position ),
			target: v3( target ), targetInScene,
			expected: {
				color: rgb( scaled ),
				ground: kind === 'Hemisphere' ? rgb( light.groundColor.clone().multiplyScalar( light.intensity ) ) : null,
				world: v3( world ),
				direction: direction ? v3( direction ) : null,
				coneCos: kind === 'Spot' ? Math.cos( light.angle ) : null,
				penumbraCos: kind === 'Spot' ? Math.cos( light.angle * ( 1 - light.penumbra ) ) : null,
				power: light.power ?? null,
			},
		} );

	}

	write( 'lights', { defaults: defaultsOut, cases } );

}

// F2a (plan m10b A2): defaults of the six lit materials, reflectivity <-> ior.
function materialFixtures() {

	const rgb = ( c ) => c ? [ c.r, c.g, c.b ] : null;
	const pick = ( m ) => ( {
		type: m.type, color: rgb( m.color ), emissive: rgb( m.emissive ), emissiveIntensity: m.emissiveIntensity ?? null,
		specular: rgb( m.specular ), shininess: m.shininess ?? null, roughness: m.roughness ?? null, metalness: m.metalness ?? null,
		envMapIntensity: m.envMapIntensity ?? null, clearcoat: m.clearcoat ?? null, clearcoatRoughness: m.clearcoatRoughness ?? null,
		sheen: m.sheen ?? null, sheenRoughness: m.sheenRoughness ?? null, sheenColor: rgb( m.sheenColor ),
		specularIntensity: m.specularIntensity ?? null, specularColor: rgb( m.specularColor ), ior: m.ior ?? null,
		reflectivity: m.reflectivity ?? null, transmission: m.transmission ?? null, fog: m.fog ?? null,
		flatShading: m.flatShading ?? null, wireframe: m.wireframe ?? null, lights: m.lights ?? null,
	} );
	const defaults = {};
	for ( const C of [ THREE.MeshLambertMaterial, THREE.MeshPhongMaterial, THREE.MeshStandardMaterial, THREE.MeshPhysicalMaterial, THREE.MeshToonMaterial, THREE.MeshMatcapMaterial, THREE.MeshBasicMaterial, THREE.MeshNormalMaterial ] ) {

		const m = new C();
		defaults[ m.type ] = pick( m );

	}

	const ior = [];
	for ( let i = 0; i < 16; i ++ ) {

		const m = new THREE.MeshPhysicalMaterial();
		const value = f32( r( 1, 2.333 ) );
		m.ior = value;
		const fromIor = m.reflectivity;
		const refl = f32( r( 0, 1 ) );
		m.reflectivity = refl;
		ior.push( { ior: value, reflectivity: fromIor, setReflectivity: refl, iorFromReflectivity: m.ior } );

	}

	write( 'materials', { defaults, ior } );

}

// F2b (plan m10b D7): Texture / DataTexture defaults, updateMatrix, transformUv per wrap mode, copy/clone and the
// material map properties. Runs last so the earlier fixtures keep their random sequence.
function textureFixtures() {

	const cs = ( c ) => ( { '': 0, srgb: 1, 'srgb-linear': 2 } )[ c ];
	const v2 = ( v ) => [ v.x, v.y ];
	const state = ( t ) => ( {
		mapping: t.mapping, channel: t.channel, wrapS: t.wrapS, wrapT: t.wrapT, magFilter: t.magFilter, minFilter: t.minFilter,
		anisotropy: t.anisotropy, format: t.format, internalFormat: t.internalFormat, type: t.type, offset: v2( t.offset ),
		repeat: v2( t.repeat ), center: v2( t.center ), rotation: t.rotation, matrixAutoUpdate: t.matrixAutoUpdate,
		matrix: m9( t.matrix ), generateMipmaps: t.generateMipmaps, premultiplyAlpha: t.premultiplyAlpha, flipY: t.flipY,
		unpackAlignment: t.unpackAlignment, colorSpace: cs( t.colorSpace ), version: t.version, sourceVersion: t.source.version,
		width: t.width, height: t.height, mipmaps: t.mipmaps.length, name: t.name,
	} );

	const defaults = {
		Texture: state( new THREE.Texture() ),
		DataTexture: state( new THREE.DataTexture( new Uint8Array( 4 * 3 * 2 ), 3, 2 ) ),
		DataTextureRed: state( new THREE.DataTexture( new Uint8Array( 3 ), 3, 1, THREE.RedFormat ) ),
		DataTextureNoData: state( new THREE.DataTexture() ),
		constants: {
			UVMapping: THREE.UVMapping, RepeatWrapping: THREE.RepeatWrapping, ClampToEdgeWrapping: THREE.ClampToEdgeWrapping,
			MirroredRepeatWrapping: THREE.MirroredRepeatWrapping, NearestFilter: THREE.NearestFilter,
			NearestMipmapNearestFilter: THREE.NearestMipmapNearestFilter, NearestMipmapLinearFilter: THREE.NearestMipmapLinearFilter,
			LinearFilter: THREE.LinearFilter, LinearMipmapNearestFilter: THREE.LinearMipmapNearestFilter,
			LinearMipmapLinearFilter: THREE.LinearMipmapLinearFilter, UnsignedByteType: THREE.UnsignedByteType,
			FloatType: THREE.FloatType, HalfFloatType: THREE.HalfFloatType, RGBAFormat: THREE.RGBAFormat,
			RedFormat: THREE.RedFormat, RGFormat: THREE.RGFormat, TangentSpaceNormalMap: THREE.TangentSpaceNormalMap,
			ObjectSpaceNormalMap: THREE.ObjectSpaceNormalMap,
		},
	};

	// updateMatrix: hand-picked combinations, then random ones.
	const transforms = [
		{ offset: [ 0, 0 ], repeat: [ 1, 1 ], rotation: 0, center: [ 0, 0 ] },
		{ offset: [ 0.25, - 0.5 ], repeat: [ 1, 1 ], rotation: 0, center: [ 0, 0 ] },
		{ offset: [ 0, 0 ], repeat: [ 2, 3 ], rotation: 0, center: [ 0, 0 ] },
		{ offset: [ 0, 0 ], repeat: [ 1, 1 ], rotation: f32( Math.PI / 4 ), center: [ 0, 0 ] },
		{ offset: [ 0, 0 ], repeat: [ 1, 1 ], rotation: f32( Math.PI / 4 ), center: [ 0.5, 0.5 ] },
		{ offset: [ 0.1, 0.2 ], repeat: [ 2, 2 ], rotation: f32( 0.3 ), center: [ 0.5, 0.5 ] },
		{ offset: [ - 0.3, 0.7 ], repeat: [ - 1, 2.5 ], rotation: f32( - 1.2 ), center: [ 0.25, 0.75 ] },
	];
	for ( let i = 0; i < 12; i ++ ) {

		transforms.push( {
			offset: [ f32( r( - 2, 2 ) ), f32( r( - 2, 2 ) ) ], repeat: [ f32( r( - 4, 4 ) ), f32( r( - 4, 4 ) ) ],
			rotation: f32( r( - Math.PI, Math.PI ) ), center: [ f32( r( 0, 1 ) ), f32( r( 0, 1 ) ) ],
		} );

	}

	const matrices = transforms.map( ( c ) => {

		const t = new THREE.Texture();
		t.offset.fromArray( c.offset ); t.repeat.fromArray( c.repeat ); t.rotation = c.rotation; t.center.fromArray( c.center );
		t.updateMatrix();
		return { ...c, matrix: m9( t.matrix ) };

	} );

	// transformUv for every wrap mode × flipY, a non-identity transform and uvs inside and outside [0, 1].
	const uvs = [ [ 0.25, 0.75 ], [ 0, 1 ], [ 1.25, - 0.5 ], [ - 1.75, 2.25 ], [ - 0.5, - 1.5 ], [ 3.3, 2.6 ] ];
	for ( let i = 0; i < 6; i ++ ) uvs.push( [ f32( r( - 3, 3 ) ), f32( r( - 3, 3 ) ) ] );
	const transformUv = [];
	for ( const wrap of [ THREE.RepeatWrapping, THREE.ClampToEdgeWrapping, THREE.MirroredRepeatWrapping ] ) {

		for ( const flipY of [ true, false ] ) {

			for ( const c of [ transforms[ 0 ], transforms[ 5 ], transforms[ 6 ] ] ) {

				const t = new THREE.Texture();
				t.wrapS = t.wrapT = wrap; t.flipY = flipY;
				t.offset.fromArray( c.offset ); t.repeat.fromArray( c.repeat ); t.rotation = c.rotation; t.center.fromArray( c.center );
				t.updateMatrix();
				transformUv.push( { wrapS: wrap, wrapT: wrap, flipY, ...c, mapping: t.mapping, uvs: uvs.map( ( u ) => v2( t.transformUv( new THREE.Vector2( ...u ) ) ) ) } );

			}

		}

	}

	{

		// Mixed wraps, and a non-UV mapping (returns the uv unchanged).
		const t = new THREE.Texture();
		t.wrapS = THREE.MirroredRepeatWrapping; t.wrapT = THREE.RepeatWrapping;
		transformUv.push( { wrapS: t.wrapS, wrapT: t.wrapT, flipY: true, ...transforms[ 0 ], mapping: t.mapping, uvs: uvs.map( ( u ) => v2( t.transformUv( new THREE.Vector2( ...u ) ) ) ) } );
		const e = new THREE.Texture( null, THREE.EquirectangularReflectionMapping );
		e.wrapS = e.wrapT = THREE.RepeatWrapping;
		transformUv.push( { wrapS: e.wrapS, wrapT: e.wrapT, flipY: true, ...transforms[ 0 ], mapping: e.mapping, uvs: uvs.map( ( u ) => v2( e.transformUv( new THREE.Vector2( ...u ) ) ) ) } );

	}

	// copy / clone: every copied property, the shared source, version bumps.
	const src = new THREE.Texture();
	src.name = 'src'; src.channel = 1; src.wrapS = THREE.RepeatWrapping; src.wrapT = THREE.MirroredRepeatWrapping;
	src.magFilter = THREE.NearestFilter; src.minFilter = THREE.LinearFilter; src.anisotropy = 8; src.format = THREE.RedFormat;
	src.type = THREE.HalfFloatType; src.offset.set( 0.25, 0.5 ); src.repeat.set( 2, 3 ); src.center.set( 0.5, 0.5 ); src.rotation = f32( 0.5 );
	src.matrixAutoUpdate = false; src.updateMatrix(); src.generateMipmaps = false; src.premultiplyAlpha = true; src.flipY = false;
	src.unpackAlignment = 2; src.colorSpace = THREE.SRGBColorSpace; src.needsUpdate = true; src.needsUpdate = true;
	const before = state( src );
	const clone = src.clone();
	const copyTarget = new THREE.Texture();
	copyTarget.needsUpdate = true;
	copyTarget.copy( src );
	const copy = {
		source: before, clone: state( clone ), copied: state( copyTarget ), sourceAfter: state( src ),
		cloneSharesSource: clone.source === src.source, copySharesSource: copyTarget.source === src.source,
		cloneSameId: clone.id === src.id, cloneSameUuid: clone.uuid === src.uuid,
	};

	// needsUpdate: version and source.version.
	const nu = new THREE.Texture();
	nu.needsUpdate = true; nu.needsUpdate = false; nu.needsUpdate = true;
	const needsUpdate = { version: nu.version, sourceVersion: nu.source.version };

	// Material map properties (name → null default) and map scalars per material type.
	const mapKeys = ( m ) => Object.keys( m ).filter( ( k ) => k === 'map' || k === 'matcap' || /Map$/.test( k ) ).sort();
	const scalar = ( m, k ) => ( m[ k ] === undefined ? undefined : ( m[ k ]?.isVector2 ? v2( m[ k ] ) : m[ k ] ) );
	const materialMaps = {};
	for ( const C of [ THREE.MeshBasicMaterial, THREE.MeshLambertMaterial, THREE.MeshPhongMaterial, THREE.MeshToonMaterial, THREE.MeshMatcapMaterial, THREE.MeshStandardMaterial, THREE.MeshPhysicalMaterial, THREE.MeshDepthMaterial, THREE.MeshNormalMaterial ] ) {

		const m = new C();
		const entry = { maps: mapKeys( m ), nonNull: mapKeys( m ).filter( ( k ) => m[ k ] !== null ) };
		for ( const k of [ 'normalScale', 'clearcoatNormalScale', 'bumpScale', 'displacementScale', 'displacementBias', 'aoMapIntensity', 'lightMapIntensity', 'normalMapType' ] ) {

			const v = scalar( m, k );
			if ( v !== undefined ) entry[ k ] = v;

		}

		// copy shares textures by reference.
		const tex = new THREE.Texture();
		const a = new C();
		for ( const k of entry.maps ) a[ k ] = tex;
		const b = new C().copy( a );
		entry.copySharesTextures = entry.maps.every( ( k ) => b[ k ] === tex );
		// dispose does not dispose textures.
		let disposed = 0;
		tex.addEventListener( 'dispose', () => disposed ++ );
		a.dispose();
		entry.disposeDisposesTextures = disposed > 0;
		materialMaps[ m.type ] = entry;

	}

	write( 'textures', { defaults, matrices, uvInputs: uvs, transformUv, copy, needsUpdate, materialMaps } );

}

// F2d sources, PMREM parameters and image hashes. Run after generating the reference PNGs.
function environmentFixtures() {

	const directory = join( outDir, '..', '..', 'Goldens', 'three-r186' );
	const { scenes } = JSON.parse( readFileSync( join( directory, 'scenes.json' ), 'utf8' ) );
	const files = [ 'studio', 'px', 'nx', 'py', 'ny', 'pz', 'nz' ].map( name => 'textures/' + name + '.hdr' );
	for ( const scene of scenes ) if ( scene.environmentSetup ) files.push( scene.name + '.png' );
	const hashes = Object.fromEntries( files.map( file => [
		file, createHash( 'sha256' ).update( readFileSync(
			file === 'textures/studio.hdr'
				? join( sharedFixturesDir, 'environments', 'studio.hdr' )
				: join( directory, file )
		) ).digest( 'hex' )
	] ) );
	const cube = new THREE.CubeTexture();
	const scene = new THREE.Scene();
	const basic = new THREE.MeshBasicMaterial();
	write( 'environments', {
		hashes,
		cubeMapping: cube.mapping,
		cubeFlipY: cube.flipY,
		hdrType: new HDRLoader().type,
		backgroundIntensity: scene.backgroundIntensity,
		backgroundBlurriness: scene.backgroundBlurriness,
		environmentIntensity: scene.environmentIntensity,
		combine: basic.combine,
		reflectivity: basic.reflectivity,
		refractionRatio: basic.refractionRatio,
		envMapIntensity: new THREE.MeshStandardMaterial().envMapIntensity,
	} );

}

environmentFixtures();
if ( process.argv.includes( '--environments-only' ) ) process.exit( 0 );
mathFixtures();
colorFixtures();
cameraFixtures();
objectFixtures();
geometryFixtures();
sortingFixtures();
lightFixtures();
materialFixtures();
textureFixtures();
console.log( `wrote fixtures to ${outDir}` );

// r186 LightShadow, SpotLightShadow and PointShadowNode (WebGPU face order).
const faces = [ [ 1, 0, 0 ], [ -1, 0, 0 ], [ 0, -1, 0 ], [ 0, 1, 0 ], [ 0, 0, 1 ], [ 0, 0, -1 ] ];
const matrices = [];
for ( const light of [ new THREE.DirectionalLight(), new THREE.SpotLight(), new THREE.PointLight() ] ) {

	light.position.set( 2, 4, 3 );
	light.updateMatrixWorld();
	const shadow = light.shadow;
	const camera = shadow.camera;
	camera.coordinateSystem = THREE.WebGPUCoordinateSystem;
	camera.updateProjectionMatrix();
	for ( const face of light.isPointLight ? faces : [ null ] ) {

		if ( face ) {

			camera.position.copy( light.position );
			camera.up.fromArray( face[ 1 ] ? [ 0, 0, face[ 1 ] ] : [ 0, -1, 0 ] );
			camera.lookAt( light.position.clone().add( new THREE.Vector3( ...face ) ) );
			camera.updateMatrixWorld();

		} else {

			shadow.updateMatrices( light );

		}
		matrices.push( new THREE.Matrix4().multiplyMatrices( camera.projectionMatrix, camera.matrixWorldInverse ).toArray() );

	}

}
write( 'shadows', { matrices } );
