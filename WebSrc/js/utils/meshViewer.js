function b64ToBytes(value) {
    const bin = atob(value || '');
    const bytes = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
    return bytes;
}

function b64ToF32(value) {
    const bytes = b64ToBytes(value);
    return new Float32Array(bytes.buffer, bytes.byteOffset, Math.floor(bytes.byteLength / 4));
}

function b64ToU32(value) {
    const bytes = b64ToBytes(value);
    return new Uint32Array(bytes.buffer, bytes.byteOffset, Math.floor(bytes.byteLength / 4));
}

function b64ToI32(value) {
    const bytes = b64ToBytes(value);
    return new Int32Array(bytes.buffer, bytes.byteOffset, Math.floor(bytes.byteLength / 4));
}

function b64ToU16(value) {
    const bytes = b64ToBytes(value);
    return new Uint16Array(bytes.buffer, bytes.byteOffset, Math.floor(bytes.byteLength / 2));
}

function mulAffine3x4(a, ao, b, bo, out, oo) {
    // out = a * b for 3x4 affine matrices stored as 3 rows of 4 floats.
    const a00 = a[ao], a01 = a[ao + 1], a02 = a[ao + 2], a03 = a[ao + 3];
    const a10 = a[ao + 4], a11 = a[ao + 5], a12 = a[ao + 6], a13 = a[ao + 7];
    const a20 = a[ao + 8], a21 = a[ao + 9], a22 = a[ao + 10], a23 = a[ao + 11];
    const b00 = b[bo], b01 = b[bo + 1], b02 = b[bo + 2], b03 = b[bo + 3];
    const b10 = b[bo + 4], b11 = b[bo + 5], b12 = b[bo + 6], b13 = b[bo + 7];
    const b20 = b[bo + 8], b21 = b[bo + 9], b22 = b[bo + 10], b23 = b[bo + 11];
    out[oo] = a00 * b00 + a01 * b10 + a02 * b20;
    out[oo + 1] = a00 * b01 + a01 * b11 + a02 * b21;
    out[oo + 2] = a00 * b02 + a01 * b12 + a02 * b22;
    out[oo + 3] = a00 * b03 + a01 * b13 + a02 * b23 + a03;
    out[oo + 4] = a10 * b00 + a11 * b10 + a12 * b20;
    out[oo + 5] = a10 * b01 + a11 * b11 + a12 * b21;
    out[oo + 6] = a10 * b02 + a11 * b12 + a12 * b22;
    out[oo + 7] = a10 * b03 + a11 * b13 + a12 * b23 + a13;
    out[oo + 8] = a20 * b00 + a21 * b10 + a22 * b20;
    out[oo + 9] = a20 * b01 + a21 * b11 + a22 * b21;
    out[oo + 10] = a20 * b02 + a21 * b12 + a22 * b22;
    out[oo + 11] = a20 * b03 + a21 * b13 + a22 * b23 + a23;
}

function multiply(a, b) {
    const out = new Float32Array(16);
    for (let c = 0; c < 4; c++) {
        for (let r = 0; r < 4; r++) {
            out[c * 4 + r] =
                a[r] * b[c * 4] +
                a[4 + r] * b[c * 4 + 1] +
                a[8 + r] * b[c * 4 + 2] +
                a[12 + r] * b[c * 4 + 3];
        }
    }
    return out;
}

/** Column-major Z rotation around (px, py). */
/** Column-major turn of `angle` around `axis`, through `pivot`. */
function rotateAround(pivot, axis, angle) {
    const [x, y, z] = normalize(axis);
    const c = Math.cos(angle), s = Math.sin(angle), k = 1 - c;
    const m = [
        [c + x * x * k, x * y * k - z * s, x * z * k + y * s],
        [y * x * k + z * s, c + y * y * k, y * z * k - x * s],
        [z * x * k - y * s, z * y * k + x * s, c + z * z * k]
    ];
    const move = m.map((row, i) => pivot[i] - dot(row, pivot));
    return new Float32Array([
        m[0][0], m[1][0], m[2][0], 0,
        m[0][1], m[1][1], m[2][1], 0,
        m[0][2], m[1][2], m[2][2], 0,
        move[0], move[1], move[2], 1
    ]);
}

/** Imported shapes come without normals; the rim effect needs them. */
function withNormals(shape) {
    const positions = b64ToF32(shape.positions);
    const indices = b64ToU32(shape.indices);
    const normals = new Float32Array(positions.length);
    const at = (i) => [positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]];
    for (let i = 0; i + 2 < indices.length; i += 3) {
        const tri = [indices[i], indices[i + 1], indices[i + 2]];
        const a = at(tri[0]);
        const n = cross(sub(at(tri[1]), a), sub(at(tri[2]), a));
        for (const v of tri) {
            for (let k = 0; k < 3; k++) normals[v * 3 + k] += n[k];
        }
    }
    return { ...shape, normals: floatArrayToB64(normals) };
}

function zRotateAround(px, py, angle) {
    const c = Math.cos(angle);
    const s = Math.sin(angle);
    return new Float32Array([
        c, s, 0, 0,
        -s, c, 0, 0,
        0, 0, 1, 0,
        px - c * px + s * py,
        py - s * px - c * py,
        0, 1
    ]);
}

function perspective(fov, aspect, near, far) {
    const f = 1 / Math.tan(fov / 2);
    const out = new Float32Array(16);
    out[0] = f / Math.max(aspect, 0.01);
    out[5] = f;
    out[10] = (far + near) / (near - far);
    out[11] = -1;
    out[14] = (2 * far * near) / (near - far);
    return out;
}

function lookAt(eye, center, up) {
    const z = normalize(sub(eye, center));
    const x = normalize(cross(up, z));
    const y = cross(z, x);
    return new Float32Array([
        x[0], y[0], z[0], 0,
        x[1], y[1], z[1], 0,
        x[2], y[2], z[2], 0,
        -dot(x, eye), -dot(y, eye), -dot(z, eye), 1
    ]);
}

function sub(a, b) { return [a[0] - b[0], a[1] - b[1], a[2] - b[2]]; }
function dot(a, b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
function cross(a, b) {
    return [
        a[1] * b[2] - a[2] * b[1],
        a[2] * b[0] - a[0] * b[2],
        a[0] * b[1] - a[1] * b[0]
    ];
}
function normalize(v) {
    const len = Math.hypot(v[0], v[1], v[2]) || 1;
    return [v[0] / len, v[1] / len, v[2] / len];
}

const VERT = `#version 300 es
precision highp float;
precision highp int;
layout(location=0) in vec3 aPos;
layout(location=1) in vec3 aNrm;
layout(location=2) in vec2 aUv;
layout(location=3) in vec4 aJoints;
layout(location=4) in vec4 aWeights;
uniform mat4 uMvp;
uniform float uPointSize;
uniform int uSkinned;
uniform highp sampler2D uBones;
uniform int uBoneCount;
out vec3 vNrm;
out vec3 vPos;
out vec2 vUv;

void fetchBone(int index, out vec4 r0, out vec4 r1, out vec4 r2) {
    int i = clamp(index, 0, max(uBoneCount - 1, 0));
    r0 = texelFetch(uBones, ivec2(i * 3, 0), 0);
    r1 = texelFetch(uBones, ivec2(i * 3 + 1, 0), 0);
    r2 = texelFetch(uBones, ivec2(i * 3 + 2, 0), 0);
}

void main() {
    vec3 pos = aPos;
    vec3 nrm = aNrm;
    if (uSkinned == 1 && uBoneCount > 0) {
        float wsum = aWeights.x + aWeights.y + aWeights.z + aWeights.w;
        if (wsum > 1e-5) {
            vec4 r0, r1, r2, s0 = vec4(0.0), s1 = vec4(0.0), s2 = vec4(0.0);
            fetchBone(int(aJoints.x + 0.5), r0, r1, r2); s0 += r0 * aWeights.x; s1 += r1 * aWeights.x; s2 += r2 * aWeights.x;
            fetchBone(int(aJoints.y + 0.5), r0, r1, r2); s0 += r0 * aWeights.y; s1 += r1 * aWeights.y; s2 += r2 * aWeights.y;
            fetchBone(int(aJoints.z + 0.5), r0, r1, r2); s0 += r0 * aWeights.z; s1 += r1 * aWeights.z; s2 += r2 * aWeights.z;
            fetchBone(int(aJoints.w + 0.5), r0, r1, r2); s0 += r0 * aWeights.w; s1 += r1 * aWeights.w; s2 += r2 * aWeights.w;
            vec4 hp = vec4(aPos, 1.0);
            pos = vec3(dot(s0, hp), dot(s1, hp), dot(s2, hp));
            nrm = vec3(dot(s0.xyz, aNrm), dot(s1.xyz, aNrm), dot(s2.xyz, aNrm));
        }
    }
    vNrm = nrm;
    vPos = pos;
    vUv = aUv;
    gl_Position = uMvp * vec4(pos, 1.0);
    gl_PointSize = uPointSize;
}`;

const FRAG = `#version 300 es
precision mediump float;
in vec3 vNrm;
in vec3 vPos;
in vec2 vUv;
uniform sampler2D uTex;
uniform int uHasTex;
uniform float uAlphaRef;
uniform int uAlphaBlend;
uniform int uWire;
uniform int uLookMode;
uniform vec3 uLookColor;
uniform float uLookAlpha;
uniform float uLookStrength;
uniform float uRimFacing;
uniform vec3 uEye;
uniform int uMarkerPass;
uniform highp vec3 uHolo; // top of the item, texture distance per unit, animation frame
out vec4 oColor;
void main() {
    vec3 n = normalize(vNrm);
    vec3 light = normalize(vec3(0.35, 0.55, 0.76));
    float lambert = max(dot(n, light), 0.0);
    vec4 texel = uHasTex == 1 ? texture(uTex, vUv) : vec4(0.62, 0.64, 0.60, 1.0);
    // Fur, hair and feather cards are alpha-tested cutouts in the game.
    if (uHasTex == 1 && uWire == 0 && (texel.a < uAlphaRef || (uAlphaBlend == 1 && texel.a < 0.02))) discard;
    vec3 base = uWire == 1 ? vec3(0.75, 0.82, 0.72) : texel.rgb;
    vec3 shaded = base * (0.28 + 0.72 * lambert);
    // Marker glyphs: flat selected color (matches FlatColor marker BGEM).
    if (uMarkerPass == 1) {
        oColor = vec4(uLookColor, 1.0);
        return;
    }
    // Solid: body replaced by the flat color.
    if (uLookMode == 1) {
        oColor = vec4(uLookColor, clamp(uLookAlpha, 0.05, 1.0));
        return;
    }
    // Outline hard-edge strips: flat color at full alpha (through walls).
    if (uLookMode == 2) {
        oColor = vec4(uLookColor, 1.0);
        return;
    }
    // Bright: lit body pushed hard toward the color (no fresnel).
    if (uLookMode == 3) {
        float t = clamp(0.45 + uLookStrength / 5.0, 0.5, 0.95);
        vec3 lit = mix(shaded, uLookColor, t) * (1.0 + t * 0.55);
        oColor = vec4(lit, 1.0);
        return;
    }
    // Rim: additive fresnel overlay (Player Vendors / All Enemies style).
    if (uLookMode == 4) {
        vec3 viewDir = normalize(uEye - vPos);
        float ndotv = abs(dot(n, viewDir));
        float fres = clamp(1.0 - ndotv, 0.0, 1.0);
        fres = max(pow(fres, 1.15), uRimFacing);
        float a = clamp(uLookAlpha, 0.3, 1.0) * fres;
        oColor = vec4(uLookColor * (1.0 + 1.2 * uLookStrength) * fres, a);
        return;
    }
    // Hologram: the scan lines, rolling dark band and flicker of the game's scanlines_4x4.dds.
    if (uLookMode == 8) {
        highp float px = (uHolo.x - vPos.z) * uHolo.y * 1024.0;
        highp float row = px / 6.0;
        float blur = clamp(fwidth(row) * 1.5, 0.12, 1.0);
        float line = mix(smoothstep(0.5 - blur * 0.5 - 0.15, 0.5 + blur * 0.5 - 0.15, abs(fract(row) - 0.5)), 0.3, smoothstep(0.5, 1.0, blur));
        float band = 1.0 - smoothstep(0.03, 0.08, abs(fract(px / 256.0 - floor(uHolo.z) / 16.0) - 0.5));
        float scan = mix(0.62, 1.0, line) * (1.0 - 0.3 * band);
        float flicker = mix(1.0, 0.82, 1.0 - abs(mod(uHolo.z, 4.0) - 2.0) / 2.0);
        float facing = dot(n, normalize(uEye - vPos));
        float fade = mix(0.35, 1.0, clamp((0.574 - facing) / 1.574, 0.0, 1.0));
        oColor = vec4(min(uLookColor * 1.7 * uLookStrength * flicker * scan, vec3(1.0)),
            clamp(uLookAlpha, 0.05, 1.0) * mix(0.73, 1.0, line) * (1.0 - 0.25 * band) * fade);
        return;
    }
    oColor = vec4(shaded, uAlphaBlend == 1 && uHasTex == 1 ? texel.a : 1.0);
}`;

export function mountMeshViewer(container, mesh, options = {}) {
    const canvas = document.createElement('canvas');
    canvas.tabIndex = 0;
    container.appendChild(canvas);
    const gl = canvas.getContext('webgl2', { antialias: true, alpha: false });
    if (!gl) {
        container.textContent = typeof window._t === 'function' ? window._t('preview_webgl_unavailable') : 'WebGL2 is not available.';
        return { dispose() {}, setWireframe() {}, reset() {}, setLook() {} };
    }

    const program = createProgram(gl, VERT, FRAG);
    const uMvp = gl.getUniformLocation(program, 'uMvp');
    const uHasTex = gl.getUniformLocation(program, 'uHasTex');
    const uAlphaRef = gl.getUniformLocation(program, 'uAlphaRef');
    const uAlphaBlend = gl.getUniformLocation(program, 'uAlphaBlend');
    const uWire = gl.getUniformLocation(program, 'uWire');
    const uPointSize = gl.getUniformLocation(program, 'uPointSize');
    const uSkinned = gl.getUniformLocation(program, 'uSkinned');
    const uBones = gl.getUniformLocation(program, 'uBones');
    const uBoneCount = gl.getUniformLocation(program, 'uBoneCount');
    const uTex = gl.getUniformLocation(program, 'uTex');
    const uLookMode = gl.getUniformLocation(program, 'uLookMode');
    const uLookColor = gl.getUniformLocation(program, 'uLookColor');
    const uLookAlpha = gl.getUniformLocation(program, 'uLookAlpha');
    const uLookStrength = gl.getUniformLocation(program, 'uLookStrength');
    const uRimFacing = gl.getUniformLocation(program, 'uRimFacing');
    const uEye = gl.getUniformLocation(program, 'uEye');
    const uMarkerPass = gl.getUniformLocation(program, 'uMarkerPass');
    const uHolo = gl.getUniformLocation(program, 'uHolo');
    const clearRgb = Array.isArray(options.background) && options.background.length >= 3
        ? options.background.map((v) => Math.max(0, Math.min(1, Number(v) || 0)))
        : [0.08, 0.075, 0.07];

    const textures = (mesh.textures || []).map(url => ({ url, tex: null, ready: false }));
    const allShapes = (mesh.shapes || []).map(shape => buildShape(gl, shape));
    // Written outline BA2s already carry esp_outline shapes — keep them off the body pass.
    const writtenOutlineShapes = allShapes.filter(s => isEspOutlineShapeName(s.name));
    const shapes = allShapes.filter(s => !isEspOutlineShapeName(s.name));
    const drawOrder = shapes.filter(s => !s.alphaBlend).concat(shapes.filter(s => s.alphaBlend));
    let markerShapes = [];
    let outlineShapes = [];
    // Glow another mod laid over the item, kept exactly as it was.
    const importedGlow = (mesh.glow?.shapes || []).map(shape => buildShape(gl, withNormals(shape)));
    let lookMode = 0;
    let lookColor = [0.15, 1, 0.35];
    let lookAlpha = 0.55;
    let lookStrength = 1;
    let holoLines = null;
    let holoTime = 0;
    let holoSpeed = 1;
    let lookMarker = 'none';
    let lookMarkerColor = null;
    let lookMarkerHeight = 1.5;
    let lookMarkerGap = MARKER_GAP_DEFAULT;
    let lookMarkerText = '';
    let lookMarkerSpin = true;
    let lookMarkerFaceCamera = false;
    let lookMarkerCenter = false;
    let lookMarkerFont = 'block';
    let lookOffsetX = 0;
    let lookOffsetY = 0;
    let lookOffsetZ = 0;
    let lookRotPitch = 0;
    let lookRotRoll = 0;
    let lookRotYaw = 0;
    let markerSpinAngle = 0;
    let markerSpinTime = 0;
    let markerPivot = [0, 0, 0];
    let markerCameraFramed = false;
    let serverMarkers = normalizeServerMarkers(mesh.markers, mesh.marker);
    let editTool = 'move'; // move | updown | rotate (only when onMarkerEdit is set)
    let onMarkerEdit = typeof options.onMarkerEdit === 'function' ? options.onMarkerEdit : null;
    let dragMarker = null;
    let lastMvp = new Float32Array(16);
    lastMvp[0] = lastMvp[5] = lastMvp[10] = lastMvp[15] = 1;
    // MVP used when drawing markers (includes spin). Hit-tests must use this.
    let lastMarkerMvp = new Float32Array(16);
    lastMarkerMvp[0] = lastMarkerMvp[5] = lastMarkerMvp[10] = lastMarkerMvp[15] = 1;
    const hasSkin = shapes.some(shape => shape.skinned);
    let animation = mesh.animation && mesh.animation.positions
        ? {
            duration: Math.max(0, Number(mesh.animation.duration) || 0),
            frameCount: Math.max(0, Number(mesh.animation.frameCount) || 0),
            trimmed: Boolean(mesh.animation.trimmed),
            frames: b64ToF32(mesh.animation.positions),
            matrices: mesh.animation.matrices ? b64ToF32(mesh.animation.matrices) : null,
            inverseBind: mesh.animation.inverseBind ? b64ToF32(mesh.animation.inverseBind) : null
        }
        : null;
    const bones = mesh.bones && mesh.bones.positions
        ? buildBones(gl, mesh.bones, { dynamic: Boolean(animation || options.dynamicBones) })
        : null;
    let showModel = options.showModel !== false;
    let showSkeleton = options.showSkeleton !== false;
    let skeletonXray = Boolean(options.skeletonXray);
    let selectedBone = -1;
    const onBoneClick = typeof options.onBoneClick === 'function' ? options.onBoneClick : null;
    const onBoneDragStart = typeof options.onBoneDragStart === 'function' ? options.onBoneDragStart : null;
    const onBoneDrag = typeof options.onBoneDrag === 'function' ? options.onBoneDrag : null;
    const onBoneDragEnd = typeof options.onBoneDragEnd === 'function' ? options.onBoneDragEnd : null;
    // When this returns true, pressing on any joint grabs it (drag-to-pose) instead of only the selected one.
    const dragAnyBone = typeof options.dragAnyBone === 'function' ? options.dragAnyBone : () => Boolean(options.dragAnyBone);
    let handleBones = [];
    let warningBones = [];
    let ghostPrevPos = null;
    let ghostNextPos = null;
    let ghostBuffer = null;
    let ghostVao = null;
    if (bones) {
        ghostBuffer = gl.createBuffer();
        gl.bindBuffer(gl.ARRAY_BUFFER, ghostBuffer);
        gl.bufferData(gl.ARRAY_BUFFER, bones.count * 3 * 4, gl.DYNAMIC_DRAW);
        ghostVao = gl.createVertexArray();
        gl.bindVertexArray(ghostVao);
        gl.bindBuffer(gl.ARRAY_BUFFER, ghostBuffer);
        gl.enableVertexAttribArray(0);
        gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
        gl.bindBuffer(gl.ARRAY_BUFFER, bones.normals);
        gl.enableVertexAttribArray(1);
        gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 0, 0);
        gl.bindBuffer(gl.ARRAY_BUFFER, bones.uvs);
        gl.enableVertexAttribArray(2);
        gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 0, 0);
        gl.bindVertexArray(null);
    }
    textures.forEach(item => loadTexture(gl, item, () => draw()));

    const boneCount = bones ? bones.count : (animation?.inverseBind ? Math.floor(animation.inverseBind.length / 12) : 0);
    const skinEnabled = Boolean(hasSkin && animation?.matrices && animation?.inverseBind && boneCount > 0);
    let boneTex = null;
    const skinMats = skinEnabled ? new Float32Array(boneCount * 12) : null;
    const skinTexels = skinEnabled ? new Float32Array(boneCount * 3 * 4) : null;
    if (skinEnabled) {
        boneTex = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, boneTex);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA32F, boneCount * 3, 1, 0, gl.RGBA, gl.FLOAT, null);
    }

    const bounds = resolveMeshBounds(mesh);
    const center0 = [
        (bounds.min[0] + bounds.max[0]) / 2,
        (bounds.min[1] + bounds.max[1]) / 2,
        (bounds.min[2] + bounds.max[2]) / 2
    ];
    // One-bone / collapsed skeletons report zero extent — keep a usable camera radius.
    const boneOnly = Boolean(bones) && shapes.length === 0;
    const radius = Math.max(
        bounds.max[0] - bounds.min[0],
        bounds.max[1] - bounds.min[1],
        bounds.max[2] - bounds.min[2],
        boneOnly ? 1 : 0.001
    ) * 0.5;
    const initial = {
        yaw: options.view?.yaw ?? 0.7,
        pitch: options.view?.pitch ?? 0.45,
        distance: radius / Math.tan(Math.PI / 8) * 1.15 / (options.view?.zoom ?? 1),
        center: center0.slice()
    };
    const camera = {
        yaw: initial.yaw,
        pitch: initial.pitch,
        distance: initial.distance,
        center: initial.center.slice()
    };
    let wireframe = false;
    let disposed = false;
    let playing = Boolean(animation && animation.frameCount > 1 && animation.duration > 0);
    let looping = true;
    let animTime = 0;
    let lastTs = 0;
    let rafId = 0;
    const scratch = bones ? new Float32Array(boneCount * 3) : null;
    const matScratch = skinEnabled ? new Float32Array(boneCount * 12) : null;

    function uploadSkinMatrices(worldMats) {
        if (!skinEnabled || !worldMats || !animation?.inverseBind || !skinMats || !skinTexels || !boneTex) return;
        for (let b = 0; b < boneCount; b++) {
            mulAffine3x4(worldMats, b * 12, animation.inverseBind, b * 12, skinMats, b * 12);
            const src = b * 12;
            const dst = b * 12;
            skinTexels[dst] = skinMats[src];
            skinTexels[dst + 1] = skinMats[src + 1];
            skinTexels[dst + 2] = skinMats[src + 2];
            skinTexels[dst + 3] = skinMats[src + 3];
            skinTexels[dst + 4] = skinMats[src + 4];
            skinTexels[dst + 5] = skinMats[src + 5];
            skinTexels[dst + 6] = skinMats[src + 6];
            skinTexels[dst + 7] = skinMats[src + 7];
            skinTexels[dst + 8] = skinMats[src + 8];
            skinTexels[dst + 9] = skinMats[src + 9];
            skinTexels[dst + 10] = skinMats[src + 10];
            skinTexels[dst + 11] = skinMats[src + 11];
        }
        gl.activeTexture(gl.TEXTURE1);
        gl.bindTexture(gl.TEXTURE_2D, boneTex);
        gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, boneCount * 3, 1, gl.RGBA, gl.FLOAT, skinTexels);
    }

    function setLivePose(worldPositions, worldMatrices) {
        if (bones && scratch && worldPositions && worldPositions.length >= boneCount * 3) {
            scratch.set(worldPositions.subarray(0, boneCount * 3));
            gl.bindBuffer(gl.ARRAY_BUFFER, bones.positions);
            gl.bufferSubData(gl.ARRAY_BUFFER, 0, scratch);
        }
        if (worldMatrices && worldMatrices.length >= boneCount * 12) {
            uploadSkinMatrices(worldMatrices);
        }
        draw();
    }

    function pickBoneAt(clientX, clientY) {
        if (!bones || !scratch || !boneCount) return -1;
        const rect = canvas.getBoundingClientRect();
        let bestIdx = -1;
        let bestDist = 18;
        const m = lastMvp;
        for (let b = 0; b < boneCount; b++) {
            const x = scratch[b * 3], y = scratch[b * 3 + 1], z = scratch[b * 3 + 2];
            const cw = m[3] * x + m[7] * y + m[11] * z + m[15];
            if (cw <= 1e-4) continue;
            const cx = (m[0] * x + m[4] * y + m[8] * z + m[12]) / cw;
            const cy = (m[1] * x + m[5] * y + m[9] * z + m[13]) / cw;
            const sx = (cx * 0.5 + 0.5) * rect.width + rect.left;
            const sy = (0.5 - cy * 0.5) * rect.height + rect.top;
            const d = Math.hypot(sx - clientX, sy - clientY);
            if (d < bestDist) {
                bestDist = d;
                bestIdx = b;
            }
        }
        return bestIdx;
    }

    function sampleAnimation(time) {
        if (!animation || animation.frameCount <= 0 || boneCount <= 0) return;
        const duration = Math.max(animation.duration, 1e-6);
        const frameCount = animation.frameCount;
        let t = time;
        if (looping) {
            t = ((t % duration) + duration) % duration;
        } else {
            t = Math.min(Math.max(t, 0), duration);
        }
        const span = Math.max(frameCount - 1, 1);
        const exact = frameCount <= 1 ? 0 : (t / duration) * span;
        const i0 = Math.min(frameCount - 1, Math.max(0, Math.floor(exact)));
        const i1 = Math.min(frameCount - 1, i0 + 1);
        const frac = exact - i0;

        if (bones && scratch && animation.frames) {
            const stride = boneCount * 3;
            const base0 = i0 * stride;
            const base1 = i1 * stride;
            for (let i = 0; i < scratch.length; i++) {
                const a = animation.frames[base0 + i] || 0;
                const b = animation.frames[base1 + i] || a;
                scratch[i] = a + (b - a) * frac;
            }
            gl.bindBuffer(gl.ARRAY_BUFFER, bones.positions);
            gl.bufferSubData(gl.ARRAY_BUFFER, 0, scratch);
        }

        if (skinEnabled && animation.matrices && animation.inverseBind && matScratch && skinMats && skinTexels && boneTex) {
            const mStride = boneCount * 12;
            const m0 = i0 * mStride;
            const m1 = i1 * mStride;
            for (let i = 0; i < matScratch.length; i++) {
                const a = animation.matrices[m0 + i] || 0;
                const b = animation.matrices[m1 + i] || a;
                matScratch[i] = a + (b - a) * frac;
            }
            for (let b = 0; b < boneCount; b++) {
                mulAffine3x4(matScratch, b * 12, animation.inverseBind, b * 12, skinMats, b * 12);
                const src = b * 12;
                const dst = b * 12;
                skinTexels[dst] = skinMats[src];
                skinTexels[dst + 1] = skinMats[src + 1];
                skinTexels[dst + 2] = skinMats[src + 2];
                skinTexels[dst + 3] = skinMats[src + 3];
                skinTexels[dst + 4] = skinMats[src + 4];
                skinTexels[dst + 5] = skinMats[src + 5];
                skinTexels[dst + 6] = skinMats[src + 6];
                skinTexels[dst + 7] = skinMats[src + 7];
                skinTexels[dst + 8] = skinMats[src + 8];
                skinTexels[dst + 9] = skinMats[src + 9];
                skinTexels[dst + 10] = skinMats[src + 10];
                skinTexels[dst + 11] = skinMats[src + 11];
            }
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(gl.TEXTURE_2D, boneTex);
            gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, boneCount * 3, 1, gl.RGBA, gl.FLOAT, skinTexels);
        }
    }

    function hologramMoves() {
        return lookMode === 8 && !wireframe && !window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    }

    function markerWantsSpin() {
        return lookMarkerSpin
            && !lookMarkerFaceCamera
            && lookMarker !== 'none'
            && lookMarker !== 'arrow'
            && markerShapes.length > 0
            && !wireframe;
    }

    function markerWantsBillboard() {
        return lookMarkerFaceCamera
            && lookMarker === 'letter'
            && markerShapes.length > 0
            && !wireframe;
    }

    /** Camera-facing matrix around letter center: local +X→right, +Y→forward, +Z→up. */
    function letterBillboardMatrix(eye) {
        const letterH = 34 * normalizeMarkerScale(lookMarkerHeight);
        const cx = markerPivot[0];
        const cy = markerPivot[1];
        const cz = markerPivot[2] + letterH * 0.5;
        let forward = normalize(sub(camera.center, eye));
        let right = normalize(cross(forward, [0, 0, 1]));
        if (!Number.isFinite(right[0])) right = [1, 0, 0];
        const up = normalize(cross(right, forward));
        // Column-major: columns are right, forward, up; T(c)*R*T(-c).
        return new Float32Array([
            right[0], right[1], right[2], 0,
            forward[0], forward[1], forward[2], 0,
            up[0], up[1], up[2], 0,
            cx - (right[0] * cx + forward[0] * cy + up[0] * cz),
            cy - (right[1] * cx + forward[1] * cy + up[1] * cz),
            cz - (right[2] * cx + forward[2] * cy + up[2] * cz),
            1
        ]);
    }

    function tick(ts) {
        if (disposed) return;
        if (!lastTs) lastTs = ts;
        const dt = Math.min(0.1, (ts - lastTs) / 1000);
        lastTs = ts;
        let redraw = false;
        if (playing && animation) {
            animTime += dt;
            if (!looping && animTime >= animation.duration) {
                animTime = animation.duration;
                playing = false;
            }
            sampleAnimation(animTime);
            redraw = true;
        }
        if (markerWantsSpin() && !dragMarker) {
            // Match in-game NiTransformData: full turn every 4 seconds.
            // Hold still while the user is dragging so grab/hit stays aligned.
            markerSpinAngle = (markerSpinAngle + dt * (Math.PI * 2 / 4)) % (Math.PI * 2);
            markerSpinTime += dt; // imported markers turn at their own speed
            redraw = true;
        }
        if (hologramMoves()) {
            holoTime = (holoTime + dt * holoSpeed) % (16 / 30);
            redraw = true;
        }
        if (redraw) draw();
        if (playing || markerWantsSpin() || hologramMoves()) rafId = requestAnimationFrame(tick);
        else rafId = 0;
    }

    function ensureTick() {
        if (disposed || rafId) return;
        if (!playing && !markerWantsSpin() && !hologramMoves()) return;
        lastTs = 0;
        rafId = requestAnimationFrame(tick);
    }

    function resize() {
        const rect = container.getBoundingClientRect();
        const dpr = Math.min(window.devicePixelRatio || 1, 2);
        const width = Math.max(1, Math.floor(rect.width * dpr));
        const height = Math.max(1, Math.floor(rect.height * dpr));
        if (canvas.width !== width || canvas.height !== height) {
            canvas.width = width;
            canvas.height = height;
        }
        draw();
    }

    function disposeGpuShapes(list) {
        for (const shape of list) {
            gl.deleteBuffer(shape.positions);
            gl.deleteBuffer(shape.normals);
            gl.deleteBuffer(shape.uvs);
            if (shape.joints) gl.deleteBuffer(shape.joints);
            if (shape.weights) gl.deleteBuffer(shape.weights);
            gl.deleteBuffer(shape.indices);
            gl.deleteBuffer(shape.lines);
            gl.deleteVertexArray(shape.vao);
        }
        list.length = 0;
    }

    function disposeMarkerShapes() {
        disposeGpuShapes(markerShapes);
        markerShapes = [];
    }

    function disposeOutlineShapes() {
        // Written esp_outline shapes stay owned by the mesh; only free generated strips.
        const generated = outlineShapes.filter(s => !writtenOutlineShapes.includes(s));
        disposeGpuShapes(generated);
        outlineShapes = [];
    }

    function resolveServerMarker(kind) {
        const key = String(kind || '').toLowerCase();
        // Centered letters use the dedicated lettercenter placement from the host.
        if (key === 'letter' && lookMarkerCenter && serverMarkers && serverMarkers.lettercenter) {
            return serverMarkers.lettercenter;
        }
        if (serverMarkers && serverMarkers[key]) return serverMarkers[key];
        return null;
    }

    function placementPivot(kind) {
        const base = resolveServerMarker(kind);
        const gapDelta = (kind === 'arrow' || kind === 'icon' || kind === 'letter' || kind === 'original')
            ? (lookMarkerGap - (base && Number.isFinite(Number(base.gap)) ? Number(base.gap) : MARKER_GAP_DEFAULT))
            : 0;
        if (base && Number.isFinite(Number(base.tx))) {
            return [
                Number(base.tx) + lookOffsetX,
                Number(base.ty) + lookOffsetY,
                Number(base.tz) + lookOffsetZ + gapDelta
            ];
        }
        const cx = (bounds.min[0] + bounds.max[0]) * 0.5;
        const cy = (bounds.min[1] + bounds.max[1]) * 0.5;
        if (kind === 'beam') {
            return [cx + lookOffsetX, cy + lookOffsetY, bounds.min[2] + lookOffsetZ];
        }
        if (kind === 'letter') {
            const letterH = 34 * normalizeMarkerScale(lookMarkerHeight);
            const midZ = (bounds.min[2] + bounds.max[2]) * 0.5;
            // Letter bottom at mid - h/2 (+ gap). Preview geometry grows up from the pivot;
            // Face Player pivots around pivot + h/2 so the text stays centered on the item.
            const tz = midZ - letterH * 0.5;
            return [cx + lookOffsetX, cy + lookOffsetY, tz + lookOffsetZ + gapDelta];
        }
        return [cx + lookOffsetX, cy + lookOffsetY, bounds.max[2] + lookMarkerGap + lookOffsetZ];
    }

    function rebuildMarkers(kind) {
        disposeMarkerShapes();
        const key = String(kind || 'none').toLowerCase();
        if (key === 'original') {
            rebuildImportedMarkers();
            return;
        }
        if (key !== 'beam' && key !== 'arrow' && key !== 'icon' && key !== 'letter') return;
        const geos = buildEspMarkerGeometry(key, bounds, {
            markerHeight: lookMarkerHeight,
            markerGap: lookMarkerGap,
            markerText: lookMarkerText,
            markerFont: lookMarkerFont,
            markerCenter: lookMarkerCenter,
            markerFaceCamera: lookMarkerFaceCamera,
            markerOffsetX: lookOffsetX,
            markerOffsetY: lookOffsetY,
            markerOffsetZ: lookOffsetZ,
            markerRotPitch: lookRotPitch,
            markerRotRoll: lookRotRoll,
            markerRotYaw: lookRotYaw,
            shapes,
            serverMarker: resolveServerMarker(key)
        });
        markerShapes = geos.map((geo) => buildShape(gl, {
            positions: floatArrayToB64(geo.positions),
            normals: floatArrayToB64(geo.normals),
            indices: uintArrayToB64(geo.indices)
        }));
        markerPivot = placementPivot(key);
        // Frame the marker once; Height rescale must not shove the camera away.
        if (!markerCameraFramed) {
            const meshH = Math.max(1, bounds.max[2] - bounds.min[2]);
            const scale = normalizeMarkerScale(lookMarkerHeight);
            const markerPad = Math.max(meshH * 0.35 + ARROW_BASE_HEIGHT * scale, radius * 0.25);
            const want = radius / Math.tan(Math.PI / 8) * 1.15 + markerPad;
            if (camera.distance < want) camera.distance = want;
            markerCameraFramed = true;
        }
    }

    /** Markers from another mod: own shapes and colors, each turning around its own pivot. */
    function rebuildImportedMarkers() {
        const source = resolveServerMarker('original');
        if (!source?.shapes?.length) return;
        markerPivot = placementPivot('original');
        const scale = normalizeMarkerScale(lookMarkerHeight);
        const rot = fromEulerDegrees(lookRotPitch, lookRotRoll, lookRotYaw);
        const place = (v, size, at) => {
            const out = new Float32Array(v.length);
            for (let i = 0; i < v.length; i++) out[i] = v[i] * size;
            applyMarkerPose(out, null, rot, at[0], at[1], at[2]);
            return out;
        };
        markerShapes = source.shapes.map((item) => {
            const built = buildShape(gl, withNormals({
                positions: floatArrayToB64(place(b64ToF32(item.positions), scale, markerPivot)),
                indices: item.indices
            }));
            built.color = item.color;
            built.spin = Boolean(item.spin);
            built.spinSeconds = Number(item.spinSeconds) || 4;
            built.spinPivot = place(item.pivot, scale, markerPivot);
            built.spinAxis = place(item.axis, 1, [0, 0, 0]);
            return built;
        });
        if (!markerCameraFramed) {
            frameImportedMarkers();
            markerCameraFramed = true;
        }
    }

    /** These can float far above the item, so pull the camera back until they show. */
    function frameImportedMarkers() {
        const min = bounds.min.slice();
        const max = bounds.max.slice();
        for (const shape of markerShapes) {
            const lo = [Infinity, Infinity, Infinity];
            const hi = [-Infinity, -Infinity, -Infinity];
            for (let i = 0; i < shape.rawPositions.length; i++) {
                lo[i % 3] = Math.min(lo[i % 3], shape.rawPositions[i]);
                hi[i % 3] = Math.max(hi[i % 3], shape.rawPositions[i]);
            }
            // A light beam has no end worth showing; keep the item in view instead.
            if (lo[2] < bounds.max[2] + radius && hi[2] - lo[2] > radius * 8) continue;
            for (let a = 0; a < 3; a++) {
                min[a] = Math.min(min[a], lo[a]);
                max[a] = Math.max(max[a], hi[a]);
            }
        }
        const extent = Math.max(max[0] - min[0], max[1] - min[1], max[2] - min[2]) * 0.5;
        if (extent <= radius) return;
        initial.center = [0, 1, 2].map(a => (min[a] + max[a]) / 2);
        initial.distance = extent / Math.tan(Math.PI / 8) * 1.25;
        camera.center = initial.center.slice();
        camera.distance = initial.distance;
    }

    /** Height and spacing of the scan lines. Same numbers as HologramDensity in EspNifWriter.Hologram.cs. */
    function hologramLines() {
        if (holoLines) return holoLines;
        const lo = [Infinity, Infinity, Infinity];
        const hi = [-Infinity, -Infinity, -Infinity];
        for (const shape of shapes) {
            const pos = shape.rawPositions || [];
            for (let i = 0; i < pos.length; i++) {
                lo[i % 3] = Math.min(lo[i % 3], pos[i]);
                hi[i % 3] = Math.max(hi[i % 3], pos[i]);
            }
        }
        const extent = Math.max(hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]);
        holoLines = Number.isFinite(extent) && extent > 0
            ? { top: hi[2], density: Math.min(0.00572 * Math.max(0.35, Math.min(2.5, Math.sqrt(30 / extent))), 2 / extent) }
            : { top: 0, density: 0.00572 };
        return holoLines;
    }

    /** Outline: body stays lit; preview builds thin hard-edge strips through walls. */
    function rebuildEffectClones() {
        disposeOutlineShapes();
        // Built outline archives already include esp_outline geometry — reuse it.
        if (writtenOutlineShapes.length) {
            outlineShapes = writtenOutlineShapes.slice();
            return;
        }
        if (lookMode !== 2) {
            outlineShapes = [];
            return;
        }
        let maxExtent = 0;
        for (const shape of shapes) {
            if (!shape.rawPositions) continue;
            const ext = meshExtentOf(shape.rawPositions);
            if (ext > maxExtent) maxExtent = ext;
        }
        const minShapeExtent = maxExtent > 0 ? maxExtent * 0.15 : 0;
        const built = [];
        for (const shape of shapes) {
            if (!shape.rawPositions || !shape.rawIndices) continue;
            if (minShapeExtent > 0 && meshExtentOf(shape.rawPositions) < minShapeExtent) continue;
            const geo = buildHardEdgeStripGeometry(shape.rawPositions, shape.rawIndices, maxExtent);
            if (!geo) continue;
            built.push(buildShape(gl, {
                name: 'esp_outline',
                positions: floatArrayToB64(geo.positions),
                normals: floatArrayToB64(geo.normals),
                indices: uintArrayToB64(geo.indices)
            }));
        }
        outlineShapes = built;
    }

    function setLook(next) {
        if (!next) {
            lookMode = 0;
            lookMarker = 'none';
            lookMarkerColor = null;
            lookMarkerHeight = 1.5;
            lookMarkerGap = MARKER_GAP_DEFAULT;
            lookMarkerText = '';
            lookMarkerSpin = true;
            lookMarkerFaceCamera = false;
            lookMarkerCenter = false;
            lookMarkerFont = 'block';
            lookOffsetX = lookOffsetY = lookOffsetZ = 0;
            lookRotPitch = lookRotRoll = lookRotYaw = 0;
            markerCameraFramed = false;
            disposeMarkerShapes();
            // BA2 Studio: still show written outline edge strips as flat color.
            if (writtenOutlineShapes.length) {
                lookColor = [1, 0.55, 0.12];
                lookAlpha = 0.9;
                rebuildEffectClones();
            } else {
                disposeOutlineShapes();
            }
            draw();
            return;
        }
        const mode = String(next.mode || 'fill').toLowerCase();
        lookMode = mode === 'fill' ? 1 : mode === 'outline' ? 2 : mode === 'bright' ? 3 : mode === 'rim' ? 4 : mode === 'hologram' ? 8 : 0;
        // An imported glow only exists on meshes the mod changed; the rest are built as Solid.
        if (mode === 'original') lookMode = importedGlow.length ? 7 : 1;
        lookColor = [
            Math.max(0, Math.min(1, Number(next.r) || 0)),
            Math.max(0, Math.min(1, Number(next.g) || 0)),
            Math.max(0, Math.min(1, Number(next.b) || 0))
        ];
        lookAlpha = Math.max(0.05, Math.min(1, Number(next.alpha) || 0.55));
        lookStrength = Math.max(0.15, Math.min(8, Number(next.strength) || 1));
        holoSpeed = Math.max(0.1, Math.min(2, Number(next.hologramSpeed) || 0.5));
        lookMarkerColor = [next.markerR, next.markerG, next.markerB].every(v => v != null && Number.isFinite(Number(v)))
            ? [next.markerR, next.markerG, next.markerB].map(v => Math.max(0, Math.min(1, Number(v))))
            : null;
        const nextHeight = normalizeMarkerScale(next.markerHeight);
        const nextGap = normalizeMarkerGap(next.markerGap);
        const nextText = String(next.markerText || '')
            .toUpperCase()
            .replace(/[^A-Z0-9 ]/g, '')
            .slice(0, 16);
        const marker = String(next.marker || 'none').toLowerCase();
        const nextOx = Number(next.markerOffsetX);
        const nextOy = Number(next.markerOffsetY);
        const nextOz = Number(next.markerOffsetZ);
        const nextPitch = Number(next.markerRotPitch);
        const nextRoll = Number(next.markerRotRoll);
        const nextYaw = Number(next.markerRotYaw);
        const ox = Number.isFinite(nextOx) ? nextOx : 0;
        const oy = Number.isFinite(nextOy) ? nextOy : 0;
        const oz = Number.isFinite(nextOz) ? nextOz : 0;
        const pitch = Number.isFinite(nextPitch) ? nextPitch : 0;
        const roll = Number.isFinite(nextRoll) ? nextRoll : 0;
        const yaw = Number.isFinite(nextYaw) ? nextYaw : 0;
        const heightChanged = nextHeight !== lookMarkerHeight;
        const gapChanged = nextGap !== lookMarkerGap;
        const textChanged = nextText !== lookMarkerText;
        const markerChanged = marker !== lookMarker;
        const offsetChanged = ox !== lookOffsetX || oy !== lookOffsetY || oz !== lookOffsetZ
            || pitch !== lookRotPitch || roll !== lookRotRoll || yaw !== lookRotYaw;
        lookMarkerHeight = nextHeight;
        lookMarkerGap = nextGap;
        lookMarkerText = nextText;
        lookMarkerSpin = next.markerSpin !== false;
        const nextFace = !!next.markerFaceCamera;
        const faceChanged = nextFace !== lookMarkerFaceCamera;
        lookMarkerFaceCamera = nextFace;
        if (lookMarkerFaceCamera) lookMarkerSpin = false;
        const nextCenter = !!next.markerCenter;
        const nextFont = normalizeLetterFont(next.markerFont);
        const centerChanged = nextCenter !== lookMarkerCenter;
        const fontChanged = nextFont !== lookMarkerFont;
        lookMarkerCenter = nextCenter;
        lookMarkerFont = nextFont;
        lookOffsetX = ox;
        lookOffsetY = oy;
        lookOffsetZ = oz;
        lookRotPitch = pitch;
        lookRotRoll = roll;
        lookRotYaw = yaw;
        if (lookMode === 2 || writtenOutlineShapes.length) rebuildEffectClones();
        else disposeOutlineShapes();
        lookMarker = marker;
        if (lookMarker !== 'none') {
            if (markerChanged || heightChanged || gapChanged || textChanged || offsetChanged
                || centerChanged || fontChanged || faceChanged || markerShapes.length === 0) {
                rebuildMarkers(lookMarker);
            }
        } else {
            markerCameraFramed = false;
            disposeMarkerShapes();
        }
        if (!lookMarkerSpin || lookMarkerFaceCamera || lookMarker === 'arrow') markerSpinAngle = 0;
        draw();
        ensureTick();
    }

    function setTool(tool) {
        const next = String(tool || 'move').toLowerCase();
        editTool = (next === 'updown' || next === 'rotate') ? next : 'move';
        if (!onMarkerEdit) dragMarker = null;
    }

    function setServerMarker(next) {
        serverMarkers = normalizeServerMarkers(null, next);
        if (lookMarker !== 'none') rebuildMarkers(lookMarker);
        draw();
    }

    function getCenterOffset(kind) {
        const key = String(kind || lookMarker || '').toLowerCase();
        if (key === 'original') {
            const base = resolveServerMarker('original');
            if (base && Number.isFinite(Number(base.tx)) && Number.isFinite(Number(base.ty))) {
                const cx = (bounds.min[0] + bounds.max[0]) * 0.5;
                const cy = (bounds.min[1] + bounds.max[1]) * 0.5;
                return {
                    markerOffsetX: cx - Number(base.tx),
                    markerOffsetY: cy - Number(base.ty)
                };
            }
        }
        return { markerOffsetX: 0, markerOffsetY: 0 };
    }

    function setServerMarkers(next) {
        serverMarkers = normalizeServerMarkers(next, null);
        if (lookMarker !== 'none') rebuildMarkers(lookMarker);
        draw();
    }

    function projectWorldToScreen(x, y, z, mvp = lastMvp) {
        const m = mvp;
        const cx = m[0] * x + m[4] * y + m[8] * z + m[12];
        const cy = m[1] * x + m[5] * y + m[9] * z + m[13];
        const cw = m[3] * x + m[7] * y + m[11] * z + m[15];
        if (!Number.isFinite(cw) || Math.abs(cw) < 1e-8) return null;
        const ndcX = cx / cw;
        const ndcY = cy / cw;
        const rect = canvas.getBoundingClientRect();
        return {
            x: (ndcX * 0.5 + 0.5) * rect.width + rect.left,
            y: (0.5 - ndcY * 0.5) * rect.height + rect.top
        };
    }

    function hitMarker(clientX, clientY) {
        if (!onMarkerEdit || lookMarker === 'none' || !markerShapes.length) return false;
        // Use the same MVP the marker was drawn with (includes spin).
        const hitMvp = lastMarkerMvp;
        let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        let any = false;
        for (const shape of markerShapes) {
            const pos = shape.rawPositions;
            if (!pos) continue;
            for (let i = 0; i + 2 < pos.length; i += 3) {
                const p = projectWorldToScreen(pos[i], pos[i + 1], pos[i + 2], hitMvp);
                if (!p) continue;
                any = true;
                if (p.x < minX) minX = p.x;
                if (p.y < minY) minY = p.y;
                if (p.x > maxX) maxX = p.x;
                if (p.y > maxY) maxY = p.y;
            }
        }
        if (!any) {
            const pivot = projectWorldToScreen(markerPivot[0], markerPivot[1], markerPivot[2], hitMvp);
            if (!pivot) return false;
            const pad = 28;
            return Math.abs(clientX - pivot.x) <= pad && Math.abs(clientY - pivot.y) <= pad;
        }
        // Flat letters can collapse to a thin strip when edge-on — keep a usable grab box.
        const pad = 14;
        const minHit = 32;
        let w = maxX - minX;
        let h = maxY - minY;
        if (w < minHit) {
            const mid = (minX + maxX) * 0.5;
            minX = mid - minHit * 0.5;
            maxX = mid + minHit * 0.5;
        }
        if (h < minHit) {
            const mid = (minY + maxY) * 0.5;
            minY = mid - minHit * 0.5;
            maxY = mid + minHit * 0.5;
        }
        return clientX >= minX - pad && clientX <= maxX + pad
            && clientY >= minY - pad && clientY <= maxY + pad;
    }

    function updateHoverCursor(clientX, clientY) {
        if (!onMarkerEdit || lookMarker === 'none') {
            canvas.style.cursor = onBoneDrag && showSkeleton && dragAnyBone() && pickBoneAt(clientX, clientY) >= 0 ? 'grab' : '';
            return;
        }
        if (dragMarker) {
            canvas.style.cursor = 'grabbing';
            return;
        }
        canvas.style.cursor = hitMarker(clientX, clientY) ? 'grab' : '';
    }

    function draw() {
        if (disposed) return;
        gl.viewport(0, 0, canvas.width, canvas.height);
        gl.clearColor(clearRgb[0], clearRgb[1], clearRgb[2], 1);
        gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
        gl.enable(gl.DEPTH_TEST);
        gl.depthMask(true);
        gl.depthFunc(gl.LESS);
        if (lookMode === 1 || lookMode === 4 || lookMode === 7 || lookMode === 8 || markerShapes.length || outlineShapes.length) {
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        } else {
            gl.disable(gl.BLEND);
        }
        gl.useProgram(program);
        const eye = eyePosition(camera);
        const view = lookAt(eye, camera.center, [0, 0, 1]);
        const proj = perspective(Math.PI / 4, canvas.width / Math.max(canvas.height, 1), Math.max(radius * 0.01, 0.01), camera.distance + Math.max(radius * 8, initial.distance));
        const mvp = multiply(proj, view);
        lastMvp.set(mvp);
        gl.uniformMatrix4fv(uMvp, false, mvp);
        gl.uniform1f(uPointSize, 1);
        gl.uniform1i(uWire, wireframe ? 1 : 0);
        gl.uniform1i(uBoneCount, boneCount);
        gl.uniform3fv(uLookColor, lookColor);
        gl.uniform1f(uLookAlpha, lookAlpha);
        gl.uniform1f(uLookStrength, lookStrength);
        if (lookMode === 8) {
            const lines = hologramLines();
            gl.uniform3f(uHolo, lines.top, lines.density, holoTime * 30);
        }
        gl.uniform3fv(uEye, eye);
        gl.uniform1i(uMarkerPass, 0);
        if (uTex) gl.uniform1i(uTex, 0);
        if (uBones) gl.uniform1i(uBones, 1);
        if (skinEnabled && boneTex) {
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(gl.TEXTURE_2D, boneTex);
        }

        // Solid paints the body in place (including skinned). Outline/Rim body stays lit.
        if (showModel) {
        for (const shape of drawOrder) {
            gl.bindVertexArray(shape.vao);
            gl.uniform1i(uSkinned, skinEnabled && shape.skinned ? 1 : 0);
            const bodyMode = (lookMode === 2 || lookMode === 4 || lookMode === 7) ? 0
                : lookMode === 8 && wireframe ? 1 : lookMode;
            gl.uniform1i(uLookMode, bodyMode);
            // A hologram shows its far side through the near one.
            gl.depthMask(bodyMode !== 8);
            gl.depthFunc(gl.LESS);
            const image = shape.texture >= 0 ? textures[shape.texture] : null;
            const textured = !wireframe && image?.ready && bodyMode !== 1 && bodyMode !== 8;
            if (textured) {
                gl.activeTexture(gl.TEXTURE0);
                gl.bindTexture(gl.TEXTURE_2D, image.tex);
                gl.uniform1i(uHasTex, 1);
            } else {
                gl.uniform1i(uHasTex, 0);
            }
            // Wings, glass and drool blend over the body; drawn last without writing depth.
            const blended = textured && bodyMode === 0 && shape.alphaBlend;
            gl.uniform1f(uAlphaRef, textured ? shape.alphaTest : 0);
            gl.uniform1i(uAlphaBlend, blended ? 1 : 0);
            if (blended) {
                gl.enable(gl.BLEND);
                gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
                gl.depthMask(false);
            }
            if (wireframe) {
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, shape.lines);
                gl.drawElements(gl.LINES, shape.lineCount, gl.UNSIGNED_INT, 0);
            } else {
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, shape.indices);
                gl.drawElements(gl.TRIANGLES, shape.indexCount, gl.UNSIGNED_INT, 0);
            }
            if (blended) {
                gl.disable(gl.BLEND);
                gl.depthMask(bodyMode !== 8);
            }
        }
        gl.uniform1f(uAlphaRef, 0);
        gl.uniform1i(uAlphaBlend, 0);
        }

        // Through-wall hard-edge strips after the body (flat color, normal blend).
        if (outlineShapes.length && !wireframe && (lookMode === 2 || writtenOutlineShapes.length)) {
            gl.disable(gl.CULL_FACE);
            gl.disable(gl.DEPTH_TEST);
            gl.depthMask(false);
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
            gl.uniform1i(uLookMode, 2);
            gl.uniform1i(uMarkerPass, 0);
            gl.uniform1i(uSkinned, 0);
            gl.uniform1i(uHasTex, 0);
            for (const shape of outlineShapes) {
                gl.bindVertexArray(shape.vao);
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, shape.indices);
                gl.drawElements(gl.TRIANGLES, shape.indexCount, gl.UNSIGNED_INT, 0);
            }
            gl.enable(gl.DEPTH_TEST);
            gl.depthMask(true);
            gl.depthFunc(gl.LESS);
        }

        // Rim fresnel overlay: same body meshes, additive, depth off.
        // An imported glow brings its own meshes, with or without the fresnel.
        if ((lookMode === 4 || lookMode === 7) && !wireframe) {
            const fresnel = lookMode === 4 || Boolean(mesh.glow?.falloff);
            gl.disable(gl.CULL_FACE);
            gl.disable(gl.DEPTH_TEST);
            gl.depthMask(false);
            gl.enable(gl.BLEND);
            // A flat copy covers the item in its own color; only the rim adds light.
            gl.blendFunc(gl.SRC_ALPHA, fresnel ? gl.ONE : gl.ONE_MINUS_SRC_ALPHA);
            gl.uniform1i(uLookMode, fresnel ? 4 : 1);
            gl.uniform1f(uRimFacing, lookMode === 4 ? Number(options.rimFacing) || 0 : 0);
            gl.uniform1i(uMarkerPass, 0);
            gl.uniform1i(uHasTex, 0);
            for (const shape of lookMode === 7 ? importedGlow : shapes) {
                gl.bindVertexArray(shape.vao);
                gl.uniform1i(uSkinned, skinEnabled && shape.skinned ? 1 : 0);
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, shape.indices);
                gl.drawElements(gl.TRIANGLES, shape.indexCount, gl.UNSIGNED_INT, 0);
            }
            gl.enable(gl.DEPTH_TEST);
            gl.depthMask(true);
            gl.depthFunc(gl.LESS);
            gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        }

        if (markerShapes.length && !wireframe) {
            gl.disable(gl.CULL_FACE);
            gl.disable(gl.DEPTH_TEST);
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
            gl.uniform1i(uMarkerPass, 1);
            gl.uniform1i(uSkinned, 0);
            gl.uniform1i(uHasTex, 0);
            // Billboard letters face the camera; otherwise spin icon/letter/beam around Z.
            let markerMvp = mvp;
            if (markerWantsBillboard()) {
                markerMvp = multiply(mvp, letterBillboardMatrix(eye));
            } else if (lookMarker !== 'original' && markerWantsSpin() && markerSpinAngle !== 0) {
                const spin = zRotateAround(markerPivot[0], markerPivot[1], markerSpinAngle);
                markerMvp = multiply(mvp, spin);
            }
            lastMarkerMvp.set(markerMvp);
            gl.uniformMatrix4fv(uMvp, false, markerMvp);
            for (const shape of markerShapes) {
                gl.uniform3fv(uLookColor, lookMarkerColor || shape.color || lookColor);
                if (shape.spinAxis) {
                    const turn = shape.spin && markerWantsSpin()
                        ? multiply(mvp, rotateAround(shape.spinPivot, shape.spinAxis, (markerSpinTime / shape.spinSeconds) * Math.PI * 2))
                        : mvp;
                    gl.uniformMatrix4fv(uMvp, false, turn);
                }
                gl.bindVertexArray(shape.vao);
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, shape.indices);
                gl.drawElements(gl.TRIANGLES, shape.indexCount, gl.UNSIGNED_INT, 0);
            }
            gl.uniformMatrix4fv(uMvp, false, mvp);
            gl.uniform3fv(uLookColor, lookColor);
            gl.uniform1i(uMarkerPass, 0);
            gl.enable(gl.DEPTH_TEST);
            gl.depthMask(true);
            gl.depthFunc(gl.LESS);
        } else {
            lastMarkerMvp.set(mvp);
        }
        if (bones && (showSkeleton || !showModel || shapes.length === 0)) {
            if (skeletonXray && showModel && shapes.length > 0) gl.disable(gl.DEPTH_TEST);
            // Optional onion-skin ghost poses (previous keyframe in warm amber, next keyframe in cool cyan)
            if (ghostVao && ghostBuffer && (ghostPrevPos || ghostNextPos)) {
                gl.disable(gl.DEPTH_TEST);
                gl.bindVertexArray(ghostVao);
                gl.uniform1i(uSkinned, 0);
                gl.uniform1i(uHasTex, 0);
                gl.uniform1i(uWire, 1);
                gl.uniform1i(uLookMode, 0);
                gl.uniform1i(uMarkerPass, 1);
                gl.uniform1f(uPointSize, 4);
                gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bones.lines);
                if (ghostPrevPos && ghostPrevPos.length >= bones.count * 3) {
                    gl.bindBuffer(gl.ARRAY_BUFFER, ghostBuffer);
                    gl.bufferSubData(gl.ARRAY_BUFFER, 0, ghostPrevPos.subarray(0, bones.count * 3));
                    gl.uniform3fv(uLookColor, [0.98, 0.62, 0.22]);
                    gl.drawElements(gl.LINES, bones.lineCount, gl.UNSIGNED_INT, 0);
                }
                if (ghostNextPos && ghostNextPos.length >= bones.count * 3) {
                    gl.bindBuffer(gl.ARRAY_BUFFER, ghostBuffer);
                    gl.bufferSubData(gl.ARRAY_BUFFER, 0, ghostNextPos.subarray(0, bones.count * 3));
                    gl.uniform3fv(uLookColor, [0.24, 0.78, 0.98]);
                    gl.drawElements(gl.LINES, bones.lineCount, gl.UNSIGNED_INT, 0);
                }
                gl.uniform1i(uMarkerPass, 0);
                if (!(skeletonXray && showModel && shapes.length > 0)) gl.enable(gl.DEPTH_TEST);
            }
            gl.bindVertexArray(bones.vao);
            gl.uniform1i(uSkinned, 0);
            gl.uniform1i(uHasTex, 0);
            gl.uniform1i(uWire, 1);
            gl.uniform1i(uLookMode, 0);
            gl.uniform1f(uPointSize, 1);
            gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, bones.lines);
            gl.drawElements(gl.LINES, bones.lineCount, gl.UNSIGNED_INT, 0);
            gl.uniform1f(uPointSize, (!showModel || boneOnly) ? 10 : 6);
            gl.drawArrays(gl.POINTS, 0, bones.count);
            if (handleBones.length || warningBones.length) {
                gl.disable(gl.DEPTH_TEST);
                gl.uniform1i(uMarkerPass, 1);
                gl.uniform3fv(uLookColor, [1.0, 0.78, 0.22]);
                gl.uniform1f(uPointSize, 11);
                for (const b of handleBones) if (b >= 0 && b < bones.count) gl.drawArrays(gl.POINTS, b, 1);
                gl.uniform3fv(uLookColor, [1.0, 0.28, 0.25]);
                gl.uniform1f(uPointSize, 15);
                for (const b of warningBones) if (b >= 0 && b < bones.count) gl.drawArrays(gl.POINTS, b, 1);
                gl.uniform1i(uMarkerPass, 0);
            }
            if (selectedBone >= 0 && selectedBone < bones.count) {
                gl.disable(gl.DEPTH_TEST);
                gl.uniform1i(uMarkerPass, 1);
                gl.uniform3fv(uLookColor, [0.22, 1.0, 0.45]);
                gl.uniform1f(uPointSize, 14);
                gl.drawArrays(gl.POINTS, selectedBone, 1);
                gl.uniform1i(uMarkerPass, 0);
            }
            gl.enable(gl.DEPTH_TEST);
        }
        gl.bindVertexArray(null);
    }

    if (options.look) setLook(options.look);
    else if (writtenOutlineShapes.length) setLook(null);

    const observer = new ResizeObserver(resize);
    observer.observe(container);

    let dragging = false;
    let panning = false;
    let draggingBone = false;
    let grabBone = -1;
    let grabMoved = false;
    let startX = 0;
    let startY = 0;
    let downX = 0;
    let downY = 0;
    let lastX = 0;
    let lastY = 0;

    function viewAxes() {
        const eye = eyePosition(camera);
        const forward = normalize(sub(camera.center, eye));
        const right = normalize(cross(forward, [0, 0, 1]));
        const up = cross(right, forward);
        return { right, up };
    }

    function panBy(dx, dy) {
        const { right, up } = viewAxes();
        const scale = camera.distance * 0.002;
        camera.center[0] += (-dx * right[0] + dy * up[0]) * scale;
        camera.center[1] += (-dx * right[1] + dy * up[1]) * scale;
        camera.center[2] += (-dx * right[2] + dy * up[2]) * scale;
    }

    function zoomBy(factor, clientX, clientY) {
        const next = Math.max(radius * 0.05, Math.min(Math.max(radius * 40, initial.distance * 4), camera.distance * factor));
        const applied = next / camera.distance;
        if (clientX != null && clientY != null) {
            const rect = canvas.getBoundingClientRect();
            const ndcX = ((clientX - rect.left) / Math.max(rect.width, 1)) * 2 - 1;
            const ndcY = 1 - ((clientY - rect.top) / Math.max(rect.height, 1)) * 2;
            const { right, up } = viewAxes();
            const halfH = camera.distance * Math.tan(Math.PI / 8);
            const aspect = canvas.width / Math.max(canvas.height, 1);
            const shift = 1 - applied;
            camera.center[0] += (right[0] * ndcX * halfH * aspect + up[0] * ndcY * halfH) * shift;
            camera.center[1] += (right[1] * ndcX * halfH * aspect + up[1] * ndcY * halfH) * shift;
            camera.center[2] += (right[2] * ndcX * halfH * aspect + up[2] * ndcY * halfH) * shift;
        }
        camera.distance = next;
    }

    const onDown = (event) => {
        event.preventDefault();
        event.stopPropagation();
        dragging = true;
        panning = event.button === 1 || event.button === 2;
        dragMarker = null;
        draggingBone = false;
        if (event.button === 0 && onMarkerEdit && lookMarker !== 'none' && hitMarker(event.clientX, event.clientY)) {
            dragMarker = { tool: editTool, shift: !!event.shiftKey };
            canvas.style.cursor = 'grabbing';
        } else if (event.button === 0 && onBoneDrag && showSkeleton && dragAnyBone() && pickBoneAt(event.clientX, event.clientY) >= 0) {
            grabBone = pickBoneAt(event.clientX, event.clientY);
            grabMoved = false;
            draggingBone = true;
            canvas.style.cursor = 'grabbing';
        } else if (event.button === 0 && onBoneDrag && selectedBone >= 0 && showSkeleton) {
            const hit = pickBoneAt(event.clientX, event.clientY);
            if (hit === selectedBone || event.altKey) {
                draggingBone = true;
                canvas.style.cursor = 'grabbing';
                if (onBoneDragStart) onBoneDragStart(selectedBone);
            } else if (event.shiftKey) {
                panning = true;
            }
        } else if (event.button === 0 && event.shiftKey) {
            panning = true;
        }
        startX = event.clientX;
        startY = event.clientY;
        downX = event.clientX;
        downY = event.clientY;
        lastX = event.clientX;
        lastY = event.clientY;
        canvas.focus();
        if (canvas.setPointerCapture) canvas.setPointerCapture(event.pointerId);
    };
    const onMove = (event) => {
        if (!dragging) {
            updateHoverCursor(event.clientX, event.clientY);
            return;
        }
        const dx = event.clientX - lastX;
        const dy = event.clientY - lastY;
        downX = event.clientX;
        downY = event.clientY;
        lastX = event.clientX;
        lastY = event.clientY;
        if (draggingBone && onBoneDrag) {
            if (grabBone >= 0) {
                // Drag-to-pose: wait for a few pixels so a plain click still selects.
                if (!grabMoved) {
                    if (Math.hypot(event.clientX - startX, event.clientY - startY) < 4) return;
                    grabMoved = true;
                    if (onBoneDragStart) onBoneDragStart(grabBone, { clientX: startX, clientY: startY, grab: true });
                }
                onBoneDrag(dx, dy, Boolean(event.shiftKey), { clientX: event.clientX, clientY: event.clientY, bone: grabBone, grab: true });
                return;
            }
            onBoneDrag(dx, dy, Boolean(event.shiftKey));
            return;
        }
        if (dragMarker && onMarkerEdit && lookMarker !== 'none') {
            const eye = eyePosition(camera);
            const forward = normalize(sub(camera.center, eye));
            const toPivot = sub(markerPivot, eye);
            const dist = Math.max(dot(toPivot, forward), 1);
            // Pointer deltas are CSS pixels — use CSS height, not device-pixel canvas.height.
            const cssH = canvas.getBoundingClientRect().height || canvas.height;
            const unitsPerPixel = (2 * dist * Math.tan(Math.PI / 8)) / Math.max(cssH, 1);
            const shift = !!event.shiftKey;
            if (dragMarker.tool === 'updown') {
                onMarkerEdit({ markerGapDelta: -dy * unitsPerPixel });
            } else if (dragMarker.tool === 'rotate') {
                if (shift) {
                    onMarkerEdit({ markerRotRollDelta: dx * 0.5 });
                } else {
                    onMarkerEdit({
                        markerRotYawDelta: dx * 0.5,
                        markerRotPitchDelta: -dy * 0.5
                    });
                }
            } else if (shift) {
                // Shift: lock Move to the ground plane (XY only).
                let right = normalize(cross(forward, [0, 0, 1]));
                let flatFwd = normalize([forward[0], forward[1], 0]);
                if (!Number.isFinite(right[0])) right = [1, 0, 0];
                if (!Number.isFinite(flatFwd[0])) flatFwd = [0, 1, 0];
                onMarkerEdit({
                    markerOffsetXDelta: (dx * right[0] - dy * flatFwd[0]) * unitsPerPixel,
                    markerOffsetYDelta: (dx * right[1] - dy * flatFwd[1]) * unitsPerPixel
                });
            } else {
                // Move in the view plane so the marker follows the cursor in 3D.
                const { right, up } = viewAxes();
                onMarkerEdit({
                    markerOffsetXDelta: (dx * right[0] - dy * up[0]) * unitsPerPixel,
                    markerOffsetYDelta: (dx * right[1] - dy * up[1]) * unitsPerPixel,
                    markerOffsetZDelta: (dx * right[2] - dy * up[2]) * unitsPerPixel
                });
            }
            return;
        }
        if (panning) {
            panBy(dx, dy);
        } else {
            camera.yaw += dx * 0.01;
            camera.pitch = Math.max(-1.2, Math.min(1.2, camera.pitch + dy * 0.01));
        }
        draw();
    };
    const onUp = (event) => {
        const wasGrab = grabBone;
        const grabWasClick = wasGrab >= 0 && !grabMoved;
        grabBone = -1;
        grabMoved = false;
        const wasBoneDrag = draggingBone && !grabWasClick;
        const wasClick = dragging && event && event.button === 0 && !dragMarker && !wasBoneDrag
            && (grabWasClick || Math.hypot(event.clientX - startX, event.clientY - startY) < 5);
        dragging = false;
        panning = false;
        dragMarker = null;
        draggingBone = false;
        if (wasBoneDrag && onBoneDragEnd) {
            onBoneDragEnd();
        }
        if (grabWasClick && onBoneClick) {
            onBoneClick(wasGrab);
            canvas.style.cursor = '';
            return;
        }
        if (wasClick && onBoneClick) {
            const hit = pickBoneAt(event.clientX, event.clientY);
            if (hit >= 0) onBoneClick(hit);
        }
        if (event && Number.isFinite(event.clientX)) {
            updateHoverCursor(event.clientX, event.clientY);
        } else {
            canvas.style.cursor = onMarkerEdit && lookMarker !== 'none' ? 'grab' : '';
        }
    };
    const onWheel = (event) => {
        event.preventDefault();
        event.stopPropagation();
        zoomBy(event.deltaY > 0 ? 1.1 : 0.9, event.clientX, event.clientY);
        draw();
    };
    const onContext = (event) => {
        event.preventDefault();
        event.stopPropagation();
    };
    const onKey = (event) => {
        const step = 24;
        if (event.key === 'ArrowLeft') panBy(-step, 0);
        else if (event.key === 'ArrowRight') panBy(step, 0);
        else if (event.key === 'ArrowUp') panBy(0, -step);
        else if (event.key === 'ArrowDown') panBy(0, step);
        else if (event.key === '+' || event.key === '=') zoomBy(0.9);
        else if (event.key === '-' || event.key === '_') zoomBy(1.1);
        else return;
        event.preventDefault();
        draw();
    };
    const onDbl = (event) => {
        if (typeof options.onDoubleClick === 'function') {
            options.onDoubleClick(event);
            return;
        }
        camera.yaw = initial.yaw;
        camera.pitch = initial.pitch;
        camera.distance = initial.distance;
        camera.center = initial.center.slice();
        draw();
    };
    const onHover = (event) => {
        if (!dragging) updateHoverCursor(event.clientX, event.clientY);
    };
    canvas.addEventListener('pointerdown', onDown);
    window.addEventListener('pointermove', onMove);
    window.addEventListener('pointerup', onUp);
    canvas.addEventListener('pointermove', onHover);
    canvas.addEventListener('wheel', onWheel, { passive: false });
    canvas.addEventListener('contextmenu', onContext);
    canvas.addEventListener('keydown', onKey);
    canvas.addEventListener('dblclick', onDbl);
    if (animation) sampleAnimation(0);
    resize();
    ensureTick();

    return {
        setWireframe(next) {
            wireframe = Boolean(next);
            draw();
            ensureTick();
        },
        setShowModel(next) {
            showModel = Boolean(next);
            draw();
        },
        setShowSkeleton(next, xray = false) {
            showSkeleton = Boolean(next);
            skeletonXray = Boolean(xray);
            draw();
        },
        setSelectedBone(idx) {
            selectedBone = Number.isInteger(idx) ? idx : -1;
            draw();
        },
        /** Grab handles (gold) and problem joints (red) drawn over the skeleton. */
        setBoneMarkers(handles, warnings) {
            handleBones = Array.isArray(handles) ? handles.slice() : [];
            warningBones = Array.isArray(warnings) ? warnings.slice() : [];
            draw();
        },
        /** Camera right/up/forward in world space. */
        getViewBasis() {
            const eye = eyePosition(camera);
            const forward = normalize(sub(camera.center, eye));
            const { right, up } = viewAxes();
            return { right, up, forward };
        },
        /** World point under the cursor on the camera-facing plane through `anchor`. */
        screenToWorldOnPlane(clientX, clientY, anchor) {
            const rect = canvas.getBoundingClientRect();
            const ndcX = ((clientX - rect.left) / Math.max(rect.width, 1)) * 2 - 1;
            const ndcY = 1 - ((clientY - rect.top) / Math.max(rect.height, 1)) * 2;
            const eye = eyePosition(camera);
            const forward = normalize(sub(camera.center, eye));
            const { right, up } = viewAxes();
            const tanHalf = Math.tan(Math.PI / 8);
            const aspect = rect.width / Math.max(rect.height, 1);
            const dir = normalize([
                forward[0] + (right[0] * ndcX * aspect + up[0] * ndcY) * tanHalf,
                forward[1] + (right[1] * ndcX * aspect + up[1] * ndcY) * tanHalf,
                forward[2] + (right[2] * ndcX * aspect + up[2] * ndcY) * tanHalf
            ]);
            const denom = dot(dir, forward);
            if (Math.abs(denom) < 1e-6) return null;
            const t = dot(sub(anchor, eye), forward) / denom;
            return [eye[0] + dir[0] * t, eye[1] + dir[1] * t, eye[2] + dir[2] * t];
        },
        setGhostPoses(prevPositions, nextPositions) {
            ghostPrevPos = prevPositions instanceof Float32Array ? prevPositions : null;
            ghostNextPos = nextPositions instanceof Float32Array ? nextPositions : null;
            draw();
        },
        setCameraPreset(preset) {
            if (preset === 'front') {
                camera.yaw = Math.PI;
                camera.pitch = 0.08;
            } else if (preset === 'back') {
                camera.yaw = 0;
                camera.pitch = 0.08;
            } else if (preset === 'side' || preset === 'right') {
                camera.yaw = Math.PI * 0.5;
                camera.pitch = 0.08;
            } else if (preset === 'left') {
                camera.yaw = -Math.PI * 0.5;
                camera.pitch = 0.08;
            } else if (preset === 'top') {
                camera.yaw = Math.PI;
                camera.pitch = 1.15;
            } else {
                camera.yaw = initial.yaw;
                camera.pitch = initial.pitch;
                camera.distance = initial.distance;
                camera.center = initial.center.slice();
            }
            draw();
        },
        setLivePose,
        setAnimationData(nextAnim) {
            if (!nextAnim || !nextAnim.positions) return;
            const prevInvBind = animation?.inverseBind || null;
            animation = {
                duration: Math.max(0, Number(nextAnim.duration) || 0),
                frameCount: Math.max(0, Number(nextAnim.frameCount) || 0),
                trimmed: Boolean(nextAnim.trimmed),
                frames: nextAnim.positions instanceof Float32Array ? nextAnim.positions : b64ToF32(nextAnim.positions),
                matrices: nextAnim.matrices
                    ? (nextAnim.matrices instanceof Float32Array ? nextAnim.matrices : b64ToF32(nextAnim.matrices))
                    : null,
                inverseBind: nextAnim.inverseBind
                    ? (nextAnim.inverseBind instanceof Float32Array ? nextAnim.inverseBind : b64ToF32(nextAnim.inverseBind))
                    : prevInvBind
            };
            animTime = 0;
            sampleAnimation(0);
            draw();
            if (playing) ensureTick();
        },
        setLook,
        setTool,
        getCenterOffset,
        hitMarker,
        setServerMarker,
        setServerMarkers,
        reset: onDbl,
        hasAnimation: Boolean(animation),
        getDuration() { return animation ? animation.duration : 0; },
        getTime() {
            if (!animation || animation.duration <= 0) return 0;
            return looping
                ? ((animTime % animation.duration) + animation.duration) % animation.duration
                : Math.min(Math.max(animTime, 0), animation.duration);
        },
        isPlaying() { return playing; },
        isLooping() { return looping; },
        isTrimmed() { return Boolean(animation?.trimmed); },
        play() {
            if (!animation) return;
            if (!looping && animTime >= animation.duration) animTime = 0;
            playing = true;
            ensureTick();
        },
        pause() {
            playing = false;
        },
        toggle() {
            if (!animation) return false;
            if (playing) this.pause();
            else this.play();
            return playing;
        },
        setLoop(next) {
            looping = Boolean(next);
        },
        seek(seconds) {
            if (!animation) return;
            const duration = Math.max(animation.duration, 0);
            animTime = Math.min(Math.max(Number(seconds) || 0, 0), duration);
            sampleAnimation(animTime);
            draw();
        },
        dispose() {
            if (disposed) return;
            disposed = true;
            playing = false;
            if (rafId) cancelAnimationFrame(rafId);
            rafId = 0;
            observer.disconnect();
            canvas.removeEventListener('pointerdown', onDown);
            window.removeEventListener('pointermove', onMove);
            window.removeEventListener('pointerup', onUp);
            canvas.removeEventListener('pointermove', onHover);
            canvas.removeEventListener('wheel', onWheel);
            canvas.removeEventListener('contextmenu', onContext);
            canvas.removeEventListener('keydown', onKey);
            canvas.removeEventListener('dblclick', onDbl);
            disposeMarkerShapes();
            disposeGpuShapes(importedGlow);
            disposeOutlineShapes();
            disposeGpuShapes(writtenOutlineShapes);
            for (const shape of shapes) {
                gl.deleteBuffer(shape.positions);
                gl.deleteBuffer(shape.normals);
                gl.deleteBuffer(shape.uvs);
                if (shape.joints) gl.deleteBuffer(shape.joints);
                if (shape.weights) gl.deleteBuffer(shape.weights);
                gl.deleteBuffer(shape.indices);
                gl.deleteBuffer(shape.lines);
                gl.deleteVertexArray(shape.vao);
            }
            if (bones) {
                gl.deleteBuffer(bones.positions);
                gl.deleteBuffer(bones.normals);
                gl.deleteBuffer(bones.uvs);
                gl.deleteBuffer(bones.lines);
                gl.deleteVertexArray(bones.vao);
            }
            if (ghostBuffer) gl.deleteBuffer(ghostBuffer);
            if (ghostVao) gl.deleteVertexArray(ghostVao);
            for (const item of textures) {
                if (item.tex) gl.deleteTexture(item.tex);
            }
            if (boneTex) gl.deleteTexture(boneTex);
            gl.deleteProgram(program);
            const lose = gl.getExtension('WEBGL_lose_context');
            if (lose) lose.loseContext();
            canvas.remove();
        }
    };
}

function resolveMeshBounds(mesh) {
    const b = mesh?.bounds;
    if (b?.min && b?.max && Number.isFinite(b.min[0]) && Number.isFinite(b.max[0])) {
        return { min: b.min.slice(0, 3), max: b.max.slice(0, 3) };
    }
    let min = [Infinity, Infinity, Infinity];
    let max = [-Infinity, -Infinity, -Infinity];
    let any = false;
    for (const shape of mesh?.shapes || []) {
        const positions = shape._decoded?.positions || (shape.positions ? b64ToF32(shape.positions) : null);
        if (!positions || positions.length < 3) continue;
        for (let i = 0; i + 2 < positions.length; i += 3) {
            any = true;
            min[0] = Math.min(min[0], positions[i]);
            min[1] = Math.min(min[1], positions[i + 1]);
            min[2] = Math.min(min[2], positions[i + 2]);
            max[0] = Math.max(max[0], positions[i]);
            max[1] = Math.max(max[1], positions[i + 1]);
            max[2] = Math.max(max[2], positions[i + 2]);
        }
    }
    if (!any) return { min: [0, 0, 0], max: [1, 1, 1] };
    return { min, max };
}

function floatArrayToB64(arr) {
    const bytes = new Uint8Array(arr.buffer, arr.byteOffset, arr.byteLength);
    let bin = '';
    for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
}

function uintArrayToB64(arr) {
    const bytes = new Uint8Array(arr.buffer, arr.byteOffset, arr.byteLength);
    let bin = '';
    for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]);
    return btoa(bin);
}

const MARKER_SCALE_MIN = 0.5;
const MARKER_SCALE_MAX = 4;
const MARKER_SCALE_DEFAULT = 1.5;
/** Shaft length tip→tail (matches EspMarkerFactory tip-down chevron). */
const ARROW_BASE_HEIGHT = 127;
const ARROW_BASE_WIDTH = 38;
const ARROW_BASE_THICKNESS = 12;
const MARKER_GAP_DEFAULT = 32;

/** Marker size scale. Legacy gap fractions under 0.5 become the default 1.5. */
function normalizeMarkerScale(value) {
    const n = Number(value);
    if (!Number.isFinite(n) || n < MARKER_SCALE_MIN) return MARKER_SCALE_DEFAULT;
    return Math.max(MARKER_SCALE_MIN, Math.min(MARKER_SCALE_MAX, n));
}

function normalizeMarkerGap(value) {
    const n = Number(value);
    if (!Number.isFinite(n)) return MARKER_GAP_DEFAULT;
    return Math.max(0, Math.min(512, n));
}

function normalizeServerMarkers(markers, legacy) {
    const out = {};
    if (markers && typeof markers === 'object') {
        for (const [k, v] of Object.entries(markers)) {
            if (!v || typeof v !== 'object') continue;
            out[String(k).toLowerCase()] = v;
        }
    }
    if (legacy && typeof legacy === 'object' && Number.isFinite(Number(legacy.tx))) {
        const kind = String(legacy.kind || 'arrow').toLowerCase();
        if (!out[kind]) out[kind] = legacy;
    }
    return out;
}

/** Match EspAttachFrame.FromEulerDegrees — intrinsic ZYX (yaw, pitch, roll). */
function fromEulerDegrees(pitch, roll, yaw) {
    const px = (Number(pitch) || 0) * Math.PI / 180;
    const ry = (Number(roll) || 0) * Math.PI / 180;
    const yz = (Number(yaw) || 0) * Math.PI / 180;
    const cy = Math.cos(yz), sy = Math.sin(yz);
    const cp = Math.cos(px), sp = Math.sin(px);
    const cr = Math.cos(ry), sr = Math.sin(ry);
    return {
        R0: cy * cp,
        R1: cy * sp * sr - sy * cr,
        R2: cy * sp * cr + sy * sr,
        R3: sy * cp,
        R4: sy * sp * sr + cy * cr,
        R5: sy * sp * cr - cy * sr,
        R6: -sp,
        R7: cp * sr,
        R8: cp * cr
    };
}

function applyMarkerPose(positions, normals, rot, tx, ty, tz) {
    const { R0, R1, R2, R3, R4, R5, R6, R7, R8 } = rot;
    for (let i = 0; i + 2 < positions.length; i += 3) {
        const x = positions[i], y = positions[i + 1], z = positions[i + 2];
        positions[i] = R0 * x + R1 * y + R2 * z + tx;
        positions[i + 1] = R3 * x + R4 * y + R5 * z + ty;
        positions[i + 2] = R6 * x + R7 * y + R8 * z + tz;
        if (normals && i + 2 < normals.length) {
            const nx = normals[i], ny = normals[i + 1], nz = normals[i + 2];
            normals[i] = R0 * nx + R1 * ny + R2 * nz;
            normals[i + 1] = R3 * nx + R4 * ny + R5 * nz;
            normals[i + 2] = R6 * nx + R7 * ny + R8 * nz;
        }
    }
}

const BEAM_HEIGHT = 30000;

function buildEspMarkerGeometry(kind, bounds, opts = {}) {
    // Build at a local origin, then apply Euler + base placement + user offset.
    // Viewer camera treats Z as up. Prefer the C# actor-space marker block when present.
    const server = opts.serverMarker;
    const meshW = Math.max(1, bounds.max[0] - bounds.min[0], bounds.max[1] - bounds.min[1]);
    const meshH = Math.max(1, bounds.max[2] - bounds.min[2]);
    const scale = normalizeMarkerScale(opts.markerHeight);
    const gap = normalizeMarkerGap(opts.markerGap);
    const baseGap = server && Number.isFinite(Number(server.gap))
        ? Number(server.gap)
        : MARKER_GAP_DEFAULT;
    const gapDelta = (kind === 'arrow' || kind === 'icon' || kind === 'letter')
        ? (gap - baseGap)
        : 0;
    const top = server && Number.isFinite(Number(server.topZ))
        ? Number(server.topZ)
        : bounds.max[2];
    const midX = (bounds.min[0] + bounds.max[0]) * 0.5;
    const midY = (bounds.min[1] + bounds.max[1]) * 0.5;

    let positions;
    let indices;
    if (kind === 'beam') {
        const s = Math.max(2, 4 * scale);
        const h = BEAM_HEIGHT;
        positions = new Float32Array([
            -s, -s, 0, s, -s, 0, s, s, 0, -s, s, 0,
            -s, -s, h, s, -s, h, s, s, h, -s, s, h
        ]);
        indices = new Uint32Array([
            0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6,
            0, 4, 5, 0, 5, 1, 1, 5, 6, 1, 6, 2,
            2, 6, 7, 2, 7, 3, 3, 7, 4, 3, 4, 0
        ]);
    } else if (kind === 'arrow') {
        const geo = buildArrow3dGeometry(0, 0, 0, scale);
        positions = geo.positions;
        indices = geo.indices;
    } else if (kind === 'letter') {
        // Letter bottom sits at the local origin (matches C# node translation).
        const letterGeo = buildLetterTextGeometry(
            opts.markerText || '', 0, 0, 0, meshW, meshH, scale, opts.markerFont);
        positions = letterGeo.positions;
        indices = letterGeo.indices;
    } else {
        // Icon — scaled copy of the item mesh (~1/3), sitting on the local origin.
        const icon = buildIconFromShapes(opts.shapes || [], 0, 0, 0);
        if (icon) {
            positions = icon.positions;
            indices = icon.indices;
        } else {
            const halfW = 16 * scale;
            const iconH = 24 * scale;
            positions = new Float32Array([
                -halfW, 0, 0, halfW, 0, 0,
                halfW, 0, iconH, -halfW, 0, iconH
            ]);
            indices = new Uint32Array([0, 1, 2, 0, 2, 3]);
        }
    }

    const normals = flatNormals(positions, indices);
    const ox = Number(opts.markerOffsetX) || 0;
    const oy = Number(opts.markerOffsetY) || 0;
    const oz = Number(opts.markerOffsetZ) || 0;
    let bx; let by; let bz;
    if (server && Number.isFinite(Number(server.tx))) {
        bx = Number(server.tx);
        by = Number(server.ty);
        bz = Number(server.tz) + gapDelta;
    } else if (kind === 'beam') {
        bx = midX; by = midY; bz = bounds.min[2];
    } else if (kind === 'letter') {
        const letterH = 34 * scale;
        const midZ = (bounds.min[2] + bounds.max[2]) * 0.5;
        bx = midX; by = midY;
        // Letter bottom at mid - h/2 whether or not Face Player is on (preview verts grow +Z).
        bz = midZ - letterH * 0.5 + gapDelta;
    } else {
        // Arrow / icon fallback: tip or seat at top + gap.
        bx = midX; by = midY; bz = top + gap;
    }
    const rot = fromEulerDegrees(opts.markerRotPitch, opts.markerRotRoll, opts.markerRotYaw);
    applyMarkerPose(positions, normals, rot, bx + ox, by + oy, bz + oz);
    return [{ positions, normals, indices }];
}

function buildIconFromShapes(shapes, cx, cy, anchorZ) {
    const pos = [];
    const idx = [];
    for (const shape of shapes) {
        if (shape.skinned || !shape.rawPositions || !shape.rawIndices) continue;
        const base = pos.length / 3;
        const src = shape.rawPositions;
        for (let i = 0; i < src.length; i++) pos.push(src[i]);
        for (let i = 0; i < shape.rawIndices.length; i++) idx.push(base + shape.rawIndices[i]);
    }
    if (pos.length < 9 || idx.length < 3) return null;
    let minX = Infinity, minY = Infinity, minZ = Infinity;
    let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
    for (let i = 0; i + 2 < pos.length; i += 3) {
        minX = Math.min(minX, pos[i]); maxX = Math.max(maxX, pos[i]);
        minY = Math.min(minY, pos[i + 1]); maxY = Math.max(maxY, pos[i + 1]);
        minZ = Math.min(minZ, pos[i + 2]); maxZ = Math.max(maxZ, pos[i + 2]);
    }
    const srcCx = (minX + maxX) * 0.5;
    const srcCy = (minY + maxY) * 0.5;
    const srcCz = (minZ + maxZ) * 0.5;
    const scale = 1 / 3;
    const halfH = (maxZ - minZ) * 0.5 * scale;
    const positions = new Float32Array(pos.length);
    for (let i = 0; i + 2 < pos.length; i += 3) {
        positions[i] = (pos[i] - srcCx) * scale + cx;
        positions[i + 1] = (pos[i + 1] - srcCy) * scale + cy;
        positions[i + 2] = (pos[i + 2] - srcCz) * scale + halfH + anchorZ;
    }
    return { positions, indices: new Uint32Array(idx) };
}

const LETTER_STROKES = {
    // 0: beveled oval + diagonal slash (distinct from O).
    '0': [
        [0.28, 0.9, 0.72, 0.9], [0.28, 0.9, 0.16, 0.78], [0.72, 0.9, 0.84, 0.78],
        [0.16, 0.78, 0.16, 0.22], [0.84, 0.78, 0.84, 0.22],
        [0.16, 0.22, 0.28, 0.1], [0.84, 0.22, 0.72, 0.1], [0.28, 0.1, 0.72, 0.1],
        [0.32, 0.22, 0.68, 0.78]
    ],
    '1': [[0.5, 0.1, 0.5, 0.9], [0.3, 0.75, 0.5, 0.9], [0.3, 0.1, 0.7, 0.1]],
    '2': [
        [0.2, 0.78, 0.32, 0.9], [0.32, 0.9, 0.68, 0.9], [0.68, 0.9, 0.8, 0.78],
        [0.8, 0.78, 0.8, 0.62], [0.8, 0.62, 0.2, 0.1], [0.2, 0.1, 0.84, 0.1]
    ],
    '3': [
        [0.22, 0.9, 0.68, 0.9], [0.68, 0.9, 0.8, 0.78], [0.8, 0.78, 0.8, 0.62],
        [0.8, 0.62, 0.58, 0.5], [0.4, 0.5, 0.58, 0.5],
        [0.58, 0.5, 0.82, 0.38], [0.82, 0.38, 0.82, 0.22],
        [0.82, 0.22, 0.68, 0.1], [0.22, 0.1, 0.68, 0.1]
    ],
    '4': [[0.15, 0.9, 0.15, 0.5], [0.15, 0.5, 0.85, 0.5], [0.7, 0.9, 0.7, 0.1]],
    '5': [
        [0.8, 0.9, 0.22, 0.9], [0.22, 0.9, 0.22, 0.55], [0.22, 0.55, 0.62, 0.55],
        [0.62, 0.55, 0.82, 0.42], [0.82, 0.42, 0.82, 0.22],
        [0.82, 0.22, 0.68, 0.1], [0.22, 0.1, 0.68, 0.1]
    ],
    '6': [
        [0.78, 0.9, 0.32, 0.9], [0.32, 0.9, 0.18, 0.76], [0.18, 0.76, 0.18, 0.22],
        [0.18, 0.22, 0.3, 0.1], [0.3, 0.1, 0.7, 0.1], [0.7, 0.1, 0.84, 0.24],
        [0.84, 0.24, 0.84, 0.42], [0.84, 0.42, 0.7, 0.52], [0.18, 0.52, 0.7, 0.52]
    ],
    '7': [[0.15, 0.9, 0.85, 0.9], [0.85, 0.9, 0.4, 0.1]],
    // 8: two symmetric beveled loops, pinched on both sides at the waist.
    '8': [
        [0.28, 0.9, 0.72, 0.9], [0.28, 0.9, 0.16, 0.78], [0.72, 0.9, 0.84, 0.78],
        [0.16, 0.78, 0.16, 0.62], [0.84, 0.78, 0.84, 0.62],
        [0.16, 0.62, 0.32, 0.5], [0.84, 0.62, 0.68, 0.5], [0.32, 0.5, 0.68, 0.5],
        [0.32, 0.5, 0.16, 0.38], [0.68, 0.5, 0.84, 0.38],
        [0.16, 0.38, 0.16, 0.22], [0.84, 0.38, 0.84, 0.22],
        [0.16, 0.22, 0.28, 0.1], [0.84, 0.22, 0.72, 0.1], [0.28, 0.1, 0.72, 0.1]
    ],
    '9': [
        [0.22, 0.1, 0.68, 0.1], [0.68, 0.1, 0.82, 0.24], [0.82, 0.24, 0.82, 0.78],
        [0.82, 0.78, 0.68, 0.9], [0.32, 0.9, 0.68, 0.9], [0.32, 0.9, 0.18, 0.76],
        [0.18, 0.76, 0.18, 0.58], [0.18, 0.58, 0.32, 0.48], [0.32, 0.48, 0.82, 0.48]
    ],
    A: [[0.15, 0.1, 0.5, 0.9], [0.85, 0.1, 0.5, 0.9], [0.3, 0.4, 0.7, 0.4]],
    // B: straight left spine, sharp corners, pinched waist, beveled bowls (≠ 8).
    B: [
        [0.16, 0.1, 0.16, 0.9],
        [0.16, 0.9, 0.62, 0.9], [0.62, 0.9, 0.76, 0.78], [0.76, 0.78, 0.76, 0.62],
        [0.76, 0.62, 0.58, 0.5], [0.16, 0.5, 0.58, 0.5],
        [0.58, 0.5, 0.84, 0.38], [0.84, 0.38, 0.84, 0.22],
        [0.84, 0.22, 0.68, 0.1], [0.16, 0.1, 0.68, 0.1]
    ],
    C: [
        [0.82, 0.78, 0.68, 0.9], [0.32, 0.9, 0.68, 0.9], [0.32, 0.9, 0.18, 0.76],
        [0.18, 0.76, 0.18, 0.24], [0.18, 0.24, 0.32, 0.1],
        [0.32, 0.1, 0.68, 0.1], [0.68, 0.1, 0.82, 0.22]
    ],
    D: [
        [0.16, 0.1, 0.16, 0.9], [0.16, 0.9, 0.58, 0.9], [0.58, 0.9, 0.82, 0.72],
        [0.82, 0.72, 0.82, 0.28], [0.82, 0.28, 0.58, 0.1], [0.16, 0.1, 0.58, 0.1]
    ],
    E: [[0.2, 0.1, 0.2, 0.9], [0.2, 0.9, 0.85, 0.9], [0.2, 0.5, 0.7, 0.5], [0.2, 0.1, 0.85, 0.1]],
    F: [[0.2, 0.1, 0.2, 0.9], [0.2, 0.9, 0.85, 0.9], [0.2, 0.5, 0.7, 0.5]],
    G: [
        [0.82, 0.78, 0.68, 0.9], [0.32, 0.9, 0.68, 0.9], [0.32, 0.9, 0.18, 0.76],
        [0.18, 0.76, 0.18, 0.24], [0.18, 0.24, 0.32, 0.1],
        [0.32, 0.1, 0.72, 0.1], [0.72, 0.1, 0.84, 0.24],
        [0.84, 0.24, 0.84, 0.48], [0.55, 0.48, 0.84, 0.48]
    ],
    H: [[0.2, 0.1, 0.2, 0.9], [0.8, 0.1, 0.8, 0.9], [0.2, 0.5, 0.8, 0.5]],
    I: [[0.5, 0.1, 0.5, 0.9], [0.25, 0.9, 0.75, 0.9], [0.25, 0.1, 0.75, 0.1]],
    J: [
        [0.4, 0.9, 0.78, 0.9], [0.78, 0.9, 0.78, 0.28],
        [0.78, 0.28, 0.62, 0.1], [0.38, 0.1, 0.62, 0.1], [0.38, 0.1, 0.22, 0.26]
    ],
    K: [[0.2, 0.1, 0.2, 0.9], [0.2, 0.5, 0.85, 0.9], [0.2, 0.5, 0.85, 0.1]],
    L: [[0.2, 0.1, 0.2, 0.9], [0.2, 0.1, 0.85, 0.1]],
    M: [[0.15, 0.1, 0.15, 0.9], [0.15, 0.9, 0.5, 0.5], [0.5, 0.5, 0.85, 0.9], [0.85, 0.9, 0.85, 0.1]],
    N: [[0.2, 0.1, 0.2, 0.9], [0.2, 0.9, 0.8, 0.1], [0.8, 0.1, 0.8, 0.9]],
    // O: beveled oval, no slash (distinct from 0).
    O: [
        [0.28, 0.9, 0.72, 0.9], [0.28, 0.9, 0.16, 0.78], [0.72, 0.9, 0.84, 0.78],
        [0.16, 0.78, 0.16, 0.22], [0.84, 0.78, 0.84, 0.22],
        [0.16, 0.22, 0.28, 0.1], [0.84, 0.22, 0.72, 0.1], [0.28, 0.1, 0.72, 0.1]
    ],
    P: [
        [0.16, 0.1, 0.16, 0.9], [0.16, 0.9, 0.62, 0.9], [0.62, 0.9, 0.78, 0.78],
        [0.78, 0.78, 0.78, 0.6], [0.78, 0.6, 0.62, 0.5], [0.16, 0.5, 0.62, 0.5]
    ],
    Q: [
        [0.28, 0.9, 0.72, 0.9], [0.28, 0.9, 0.16, 0.78], [0.72, 0.9, 0.84, 0.78],
        [0.16, 0.78, 0.16, 0.24], [0.84, 0.78, 0.84, 0.24],
        [0.16, 0.24, 0.28, 0.12], [0.84, 0.24, 0.72, 0.12], [0.28, 0.12, 0.72, 0.12],
        [0.55, 0.32, 0.86, 0.04]
    ],
    R: [
        [0.16, 0.1, 0.16, 0.9], [0.16, 0.9, 0.62, 0.9], [0.62, 0.9, 0.78, 0.78],
        [0.78, 0.78, 0.78, 0.6], [0.78, 0.6, 0.62, 0.5], [0.16, 0.5, 0.62, 0.5],
        [0.45, 0.5, 0.84, 0.1]
    ],
    S: [
        [0.8, 0.78, 0.66, 0.9], [0.34, 0.9, 0.66, 0.9], [0.34, 0.9, 0.2, 0.78],
        [0.2, 0.78, 0.2, 0.62], [0.2, 0.62, 0.34, 0.52], [0.34, 0.52, 0.66, 0.52],
        [0.66, 0.52, 0.8, 0.4], [0.8, 0.4, 0.8, 0.22],
        [0.8, 0.22, 0.66, 0.1], [0.2, 0.1, 0.66, 0.1]
    ],
    T: [[0.15, 0.9, 0.85, 0.9], [0.5, 0.9, 0.5, 0.1]],
    U: [
        [0.18, 0.9, 0.18, 0.28], [0.18, 0.28, 0.32, 0.1],
        [0.32, 0.1, 0.68, 0.1], [0.68, 0.1, 0.82, 0.28], [0.82, 0.28, 0.82, 0.9]
    ],
    V: [[0.15, 0.9, 0.5, 0.1], [0.85, 0.9, 0.5, 0.1]],
    W: [[0.1, 0.9, 0.3, 0.1], [0.3, 0.1, 0.5, 0.5], [0.5, 0.5, 0.7, 0.1], [0.7, 0.1, 0.9, 0.9]],
    X: [[0.15, 0.1, 0.85, 0.9], [0.15, 0.9, 0.85, 0.1]],
    Y: [[0.15, 0.9, 0.5, 0.5], [0.85, 0.9, 0.5, 0.5], [0.5, 0.5, 0.5, 0.1]],
    Z: [[0.15, 0.9, 0.85, 0.9], [0.85, 0.9, 0.15, 0.1], [0.15, 0.1, 0.85, 0.1]]
};

function normalizeLetterFont(value) {
    const f = String(value || '').trim().toLowerCase();
    return f === 'rounded' || f === 'thin' ? f : 'block';
}

function letterStrokeThickness(font, cell) {
    if (font === 'thin') return Math.max(0.8, cell * 0.07);
    if (font === 'rounded') return Math.max(1.6, cell * 0.15);
    return Math.max(1.4, cell * 0.13);
}

function addRoundCap(pos, idx, cx, cy, cz, radius) {
    if (radius < 1e-4) return;
    const segments = 8;
    const center = pos.length / 3;
    pos.push(cx, cy, cz);
    const first = pos.length / 3;
    for (let i = 0; i < segments; i++) {
        const a = (i * Math.PI * 2) / segments;
        pos.push(cx + Math.cos(a) * radius, cy, cz + Math.sin(a) * radius);
    }
    for (let i = 0; i < segments; i++) {
        idx.push(center, first + i, first + ((i + 1) % segments));
    }
}

function buildLetterTextGeometry(text, cx, cy, baseZ, meshW, meshH, markerScale = MARKER_SCALE_DEFAULT, font = 'block') {
    const scale = normalizeMarkerScale(markerScale);
    const style = normalizeLetterFont(font);
    const chars = String(text || '')
        .toUpperCase()
        .replace(/[^A-Z0-9 ]/g, '')
        .slice(0, 16)
        .split('');
    if (!chars.length) {
        const halfW = 18 * scale;
        const h = 36 * scale;
        const positions = new Float32Array([
            cx - halfW, cy, baseZ, cx + halfW, cy, baseZ,
            cx + halfW, cy, baseZ + h, cx - halfW, cy, baseZ + h
        ]);
        return { positions, indices: new Uint32Array([0, 1, 2, 0, 2, 3]) };
    }
    const cell = 20 * scale;
    const gap = cell * 0.22;
    const h = 34 * scale;
    const thick = letterStrokeThickness(style, cell);
    const totalW = chars.length * cell + Math.max(0, chars.length - 1) * gap;
    const x0 = cx - totalW * 0.5;
    const pos = [];
    const idx = [];
    const addStroke = (xA, zA, xB, zB) => {
        const dx = xB - xA;
        const dz = zB - zA;
        const len = Math.hypot(dx, dz) || 1;
        // Extend ends slightly so corner / curve joins close without notches.
        const cap = thick * 0.35;
        const ux = dx / len;
        const uz = dz / len;
        const ex0 = xA - ux * cap;
        const ez0 = zA - uz * cap;
        const ex1 = xB + ux * cap;
        const ez1 = zB + uz * cap;
        const hx = (-uz) * (thick * 0.5);
        const hz = ux * (thick * 0.5);
        const b = pos.length / 3;
        pos.push(ex0 - hx, cy, ez0 - hz, ex0 + hx, cy, ez0 + hz, ex1 + hx, cy, ez1 + hz, ex1 - hx, cy, ez1 - hz);
        idx.push(b, b + 1, b + 2, b, b + 2, b + 3);
        if (style === 'rounded') {
            const r = thick * 0.5;
            addRoundCap(pos, idx, xA, cy, zA, r);
            addRoundCap(pos, idx, xB, cy, zB, r);
        }
    };
    for (let i = 0; i < chars.length; i++) {
        const ch = chars[i];
        if (ch === ' ') continue;
        const strokes = LETTER_STROKES[ch] || [];
        const ox = x0 + i * (cell + gap);
        for (const s of strokes) {
            addStroke(ox + s[0] * cell, baseZ + s[1] * h, ox + s[2] * cell, baseZ + s[3] * h);
        }
    }
    if (pos.length < 9) {
        const halfW = Math.max(12, meshW * 0.14);
        const hh = Math.max(28, meshH * 0.28);
        const positions = new Float32Array([
            cx - halfW, cy, baseZ, cx + halfW, cy, baseZ,
            cx + halfW, cy, baseZ + hh, cx - halfW, cy, baseZ + hh
        ]);
        return { positions, indices: new Uint32Array([0, 1, 2, 0, 2, 3]) };
    }
    return { positions: new Float32Array(pos), indices: new Uint32Array(idx) };
}

function flatNormals(positions, indices) {
    const normals = new Float32Array((positions.length / 3) * 3);
    for (let t = 0; t + 2 < indices.length; t += 3) {
        const i0 = indices[t];
        const i1 = indices[t + 1];
        const i2 = indices[t + 2];
        const ax = positions[i1 * 3] - positions[i0 * 3];
        const ay = positions[i1 * 3 + 1] - positions[i0 * 3 + 1];
        const az = positions[i1 * 3 + 2] - positions[i0 * 3 + 2];
        const bx = positions[i2 * 3] - positions[i0 * 3];
        const by = positions[i2 * 3 + 1] - positions[i0 * 3 + 1];
        const bz = positions[i2 * 3 + 2] - positions[i0 * 3 + 2];
        const nx = ay * bz - az * by;
        const ny = az * bx - ax * bz;
        const nz = ax * by - ay * bx;
        for (const i of [i0, i1, i2]) {
            normals[i * 3] += nx;
            normals[i * 3 + 1] += ny;
            normals[i * 3 + 2] += nz;
        }
    }
    for (let v = 0; v < normals.length; v += 3) {
        const len = Math.hypot(normals[v], normals[v + 1], normals[v + 2]);
        if (len < 1e-6) {
            normals[v] = 0;
            normals[v + 1] = 0;
            normals[v + 2] = 1;
        } else {
            normals[v] /= len;
            normals[v + 1] /= len;
            normals[v + 2] /= len;
        }
    }
    return normals;
}

function eyePosition(camera) {
    const cp = Math.cos(camera.pitch);
    const sp = Math.sin(camera.pitch);
    return [
        camera.center[0] + camera.distance * cp * Math.sin(camera.yaw),
        camera.center[1] + camera.distance * cp * Math.cos(camera.yaw),
        camera.center[2] + camera.distance * sp
    ];
}

function getDecodedShape(shape) {
    if (shape._decoded) return shape._decoded;
    const positions = b64ToF32(shape.positions);
    const count = Math.floor(positions.length / 3);
    let normals = shape.normals ? b64ToF32(shape.normals) : null;
    if (!normals || normals.length < count * 3) {
        normals = new Float32Array(count * 3);
        for (let i = 0; i < count; i++) normals[i * 3 + 2] = 1;
    }
    let uvs = shape.uvs ? b64ToF32(shape.uvs) : null;
    if (!uvs || uvs.length < count * 2) uvs = new Float32Array(count * 2);
    const indices = b64ToU32(shape.indices);
    const lines = lineIndices(indices);
    const jointSrc = shape.joints ? b64ToU16(shape.joints) : null;
    const weightSrc = shape.weights ? b64ToF32(shape.weights) : null;
    const skinned = Boolean(jointSrc && weightSrc && jointSrc.length >= count * 4 && weightSrc.length >= count * 4);
    const joints = new Float32Array(count * 4);
    const weights = new Float32Array(count * 4);
    if (skinned) {
        for (let i = 0; i < count * 4; i++) {
            joints[i] = jointSrc[i];
            weights[i] = weightSrc[i];
        }
    }
    shape._decoded = { positions, normals, uvs, indices, lines, joints, weights, skinned };
    return shape._decoded;
}

function buildShape(gl, shape) {
    const { positions, normals, uvs, indices, lines, joints, weights, skinned } = getDecodedShape(shape);

    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    const posBuf = buffer(gl, gl.ARRAY_BUFFER, positions);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
    const nrmBuf = buffer(gl, gl.ARRAY_BUFFER, normals);
    gl.enableVertexAttribArray(1);
    gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 0, 0);
    const uvBuf = buffer(gl, gl.ARRAY_BUFFER, uvs);
    gl.enableVertexAttribArray(2);
    gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 0, 0);
    const jointBuf = buffer(gl, gl.ARRAY_BUFFER, joints);
    gl.enableVertexAttribArray(3);
    gl.vertexAttribPointer(3, 4, gl.FLOAT, false, 0, 0);
    const weightBuf = buffer(gl, gl.ARRAY_BUFFER, weights);
    gl.enableVertexAttribArray(4);
    gl.vertexAttribPointer(4, 4, gl.FLOAT, false, 0, 0);
    const indexBuf = buffer(gl, gl.ELEMENT_ARRAY_BUFFER, indices);
    const lineBuf = buffer(gl, gl.ELEMENT_ARRAY_BUFFER, lines);
    gl.bindVertexArray(null);

    return {
        name: String(shape.name || ''),
        vao,
        positions: posBuf,
        normals: nrmBuf,
        uvs: uvBuf,
        joints: jointBuf,
        weights: weightBuf,
        indices: indexBuf,
        lines: lineBuf,
        indexCount: indices.length,
        lineCount: lines.length,
        texture: Number.isInteger(shape.texture) ? shape.texture : -1,
        alphaTest: Number(shape.alphaTest) > 0 ? Number(shape.alphaTest) : 0,
        alphaBlend: shape.alphaBlend === true,
        skinned,
        rawPositions: positions,
        rawNormals: normals,
        rawIndices: indices,
        rawJoints: skinned && shape.joints ? shape.joints : null,
        rawWeights: skinned && shape.weights ? shape.weights : null
    };
}

function isEspOutlineShapeName(name) {
    const n = String(name || '').trim().toLowerCase();
    return n === 'esp_outline' || n === 'esp_rim';
}

function meshExtentOf(positions) {
    if (!positions || positions.length < 3) return 0;
    let minX = Infinity, minY = Infinity, minZ = Infinity;
    let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
    const vertCount = Math.floor(positions.length / 3);
    for (let v = 0; v < vertCount; v++) {
        const x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
        if (x < minX) minX = x; if (y < minY) minY = y; if (z < minZ) minZ = z;
        if (x > maxX) maxX = x; if (y > maxY) maxY = y; if (z > maxZ) maxZ = z;
    }
    return Math.max(maxX - minX, maxY - minY, maxZ - minZ, 0);
}

/** PintSize-style flat chevron (tip down at tipZ, shaft +Z), matching EspMarkerFactory. */
function buildArrow3dGeometry(cx, cy, tipZ, markerScale = MARKER_SCALE_DEFAULT) {
    const s = normalizeMarkerScale(markerScale);
    const headZ = tipZ + 35 * s;
    const neckZ = tipZ + 47 * s;
    const tailZ = tipZ + ARROW_BASE_HEIGHT * s;
    const headHalfX = (ARROW_BASE_WIDTH * 0.5) * s;
    const shaftHalfX = 9 * s;
    const halfY = (ARROW_BASE_THICKNESS * 0.5) * s;
    const pos = [
        // +Y face
        cx, cy + halfY, tipZ,
        cx + headHalfX, cy + halfY, headZ,
        cx + shaftHalfX, cy + halfY, neckZ,
        cx + shaftHalfX, cy + halfY, tailZ,
        cx - shaftHalfX, cy + halfY, tailZ,
        cx - shaftHalfX, cy + halfY, neckZ,
        cx - headHalfX, cy + halfY, headZ,
        // -Y face
        cx, cy - halfY, tipZ,
        cx + headHalfX, cy - halfY, headZ,
        cx + shaftHalfX, cy - halfY, neckZ,
        cx + shaftHalfX, cy - halfY, tailZ,
        cx - shaftHalfX, cy - halfY, tailZ,
        cx - shaftHalfX, cy - halfY, neckZ,
        cx - headHalfX, cy - halfY, headZ
    ];
    const idx = [
        0, 1, 6,
        2, 3, 4, 2, 4, 5,
        1, 2, 5, 1, 5, 6,
        7, 13, 8,
        9, 11, 10, 9, 12, 11,
        8, 12, 9, 8, 13, 12,
        0, 7, 8, 0, 8, 1,
        1, 8, 9, 1, 9, 2,
        2, 9, 10, 2, 10, 3,
        3, 10, 11, 3, 11, 4,
        4, 11, 12, 4, 12, 5,
        5, 12, 13, 5, 13, 6,
        6, 13, 7, 6, 7, 0
    ];
    return { positions: new Float32Array(pos), indices: new Uint32Array(idx) };
}

const STROKE_JOIN_DOT = 0.8192; // cos(35°) — gentle curves stay one stroke
const STROKE_MIN_PART_FRAC = 0.12;
const STROKE_MIN_VENDOR_FRAC = 0.05;
const STROKE_OUTER_FRAC = 0.08;
const STROKE_ALWAYS_KEEP_FRAC = 0.35;

function weldPositions(positions, weldEps) {
    const vertCount = Math.floor(positions.length / 3);
    const weld = new Int32Array(vertCount);
    const buckets = new Map();
    for (let v = 0; v < vertCount; v++) {
        const x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
        const bx = Math.floor(x / weldEps);
        const by = Math.floor(y / weldEps);
        const bz = Math.floor(z / weldEps);
        let found = -1;
        outer:
        for (let ox = -1; ox <= 1; ox++)
        for (let oy = -1; oy <= 1; oy++)
        for (let oz = -1; oz <= 1; oz++) {
            const list = buckets.get(`${bx + ox},${by + oy},${bz + oz}`);
            if (!list) continue;
            for (let i = 0; i < list.length; i++) {
                const o = list[i];
                const dx = positions[o * 3] - x;
                const dy = positions[o * 3 + 1] - y;
                const dz = positions[o * 3 + 2] - z;
                if (dx * dx + dy * dy + dz * dz <= weldEps * weldEps) {
                    found = o;
                    break outer;
                }
            }
        }
        if (found < 0) {
            found = v;
            const key = `${bx},${by},${bz}`;
            if (!buckets.has(key)) buckets.set(key, []);
            buckets.get(key).push(v);
        }
        weld[v] = found;
    }
    return weld;
}

function filterMainLineEdges(positions, raw, weld, partExtent, vendorExtent) {
    const n = raw.length;
    if (!n) return raw;
    const wa = new Int32Array(n);
    const wb = new Int32Array(n);
    const len = new Float32Array(n);
    const dx = new Float32Array(n);
    const dy = new Float32Array(n);
    const dz = new Float32Array(n);
    for (let i = 0; i < n; i++) {
        const oa = raw[i].origA, ob = raw[i].origB;
        wa[i] = weld[oa];
        wb[i] = weld[ob];
        const ax = positions[oa * 3], ay = positions[oa * 3 + 1], az = positions[oa * 3 + 2];
        const bx = positions[ob * 3], by = positions[ob * 3 + 1], bz = positions[ob * 3 + 2];
        const ex = bx - ax, ey = by - ay, ez = bz - az;
        const el = Math.hypot(ex, ey, ez);
        len[i] = el;
        if (el > 1e-8) { dx[i] = ex / el; dy[i] = ey / el; dz[i] = ez / el; }
    }
    const adj = new Map();
    const link = (v, ei) => {
        if (!adj.has(v)) adj.set(v, []);
        adj.get(v).push(ei);
    };
    for (let i = 0; i < n; i++) { link(wa[i], i); link(wb[i], i); }

    const used = new Array(n).fill(false);
    const growFrom = (prevEi, atVert, outSegs) => {
        let curEi = prevEi;
        let curVert = atVert;
        let idx, idy, idz;
        if (wa[curEi] === curVert) { idx = -dx[curEi]; idy = -dy[curEi]; idz = -dz[curEi]; }
        else { idx = dx[curEi]; idy = dy[curEi]; idz = dz[curEi]; }
        while (true) {
            const neighbors = adj.get(curVert);
            if (!neighbors) break;
            let best = -1, bestDot = STROKE_JOIN_DOT;
            for (const ei of neighbors) {
                if (used[ei] || ei === curEi) continue;
                let odx, ody, odz;
                if (wa[ei] === curVert) { odx = dx[ei]; ody = dy[ei]; odz = dz[ei]; }
                else if (wb[ei] === curVert) { odx = -dx[ei]; ody = -dy[ei]; odz = -dz[ei]; }
                else continue;
                const dot = idx * odx + idy * ody + idz * odz;
                if (dot >= bestDot) { bestDot = dot; best = ei; }
            }
            if (best < 0) break;
            used[best] = true;
            outSegs.push(best);
            const nextVert = wa[best] === curVert ? wb[best] : wa[best];
            if (wa[best] === curVert) { idx = dx[best]; idy = dy[best]; idz = dz[best]; }
            else { idx = -dx[best]; idy = -dy[best]; idz = -dz[best]; }
            curEi = best;
            curVert = nextVert;
        }
    };

    const chains = [];
    for (let start = 0; start < n; start++) {
        if (used[start]) continue;
        const segs = [];
        used[start] = true;
        segs.push(start);
        growFrom(start, wb[start], segs);
        segs.reverse();
        growFrom(start, wa[start], segs);
        let total = 0;
        for (const ei of segs) total += len[ei];
        chains.push({ segs, length: total });
    }

    const vendorRef = vendorExtent > 1e-3 ? vendorExtent : partExtent;
    const minLen = Math.max(
        Math.max(partExtent * STROKE_MIN_PART_FRAC, vendorRef * STROKE_MIN_VENDOR_FRAC),
        1.5);
    const alwaysKeep = Math.max(partExtent * STROKE_ALWAYS_KEEP_FRAC, minLen);
    const tol = Math.max(partExtent * STROKE_OUTER_FRAC, 1);
    let minX = Infinity, minY = Infinity, minZ = Infinity;
    let maxX = -Infinity, maxY = -Infinity, maxZ = -Infinity;
    for (let v = 0; v < positions.length / 3; v++) {
        const x = positions[v * 3], y = positions[v * 3 + 1], z = positions[v * 3 + 2];
        if (x < minX) minX = x; if (x > maxX) maxX = x;
        if (y < minY) minY = y; if (y > maxY) maxY = y;
        if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
    }
    const nearOuter = (tip) => {
        const x = positions[tip * 3], y = positions[tip * 3 + 1], z = positions[tip * 3 + 2];
        return x <= minX + tol || x >= maxX - tol
            || y <= minY + tol || y >= maxY - tol
            || z <= minZ + tol || z >= maxZ - tol;
    };
    const result = [];
    for (const c of chains) {
        if (c.length < minLen) continue;
        if (c.length < alwaysKeep) {
            const first = c.segs[0], last = c.segs[c.segs.length - 1];
            const tips = [raw[first].origA, raw[first].origB, raw[last].origA, raw[last].origB];
            if (!tips.some(nearOuter)) continue;
        }
        for (const ei of c.segs) result.push(raw[ei]);
    }
    return result;
}

/**
 * Thin hard-edge strips on real mesh corners (box → 12, pyramid → 8).
 * Matches EspNifWriter outline geometry.
 */
function buildHardEdgeStripGeometry(positions, indices, vendorExtent) {
    const vertCount = Math.floor(positions.length / 3);
    const triCount = Math.floor(indices.length / 3);
    if (vertCount < 3 || triCount < 1) return null;

    const extent = Math.max(meshExtentOf(positions), 1e-6);
    const vendorRef = vendorExtent > 1e-3 ? vendorExtent : extent;
    const halfWidth = Math.min(0.6, Math.max(0.25, extent * 0.002));
    const outward = halfWidth * 0.25;
    const weldEps = Math.max(extent * 1e-5, 1e-4);
    const weld = weldPositions(positions, weldEps);

    const faceNormals = new Float32Array(triCount * 3);
    const edgeMap = new Map();
    for (let t = 0; t < triCount; t++) {
        const i0 = indices[t * 3] | 0;
        const i1 = indices[t * 3 + 1] | 0;
        const i2 = indices[t * 3 + 2] | 0;
        if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= vertCount || i1 >= vertCount || i2 >= vertCount) continue;
        const ax = positions[i0 * 3], ay = positions[i0 * 3 + 1], az = positions[i0 * 3 + 2];
        const bx = positions[i1 * 3], by = positions[i1 * 3 + 1], bz = positions[i1 * 3 + 2];
        const cx = positions[i2 * 3], cy = positions[i2 * 3 + 1], cz = positions[i2 * 3 + 2];
        let nx = (by - ay) * (cz - az) - (bz - az) * (cy - ay);
        let ny = (bz - az) * (cx - ax) - (bx - ax) * (cz - az);
        let nz = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        const nLen = Math.hypot(nx, ny, nz);
        if (nLen > 1e-12) { nx /= nLen; ny /= nLen; nz /= nLen; }
        faceNormals[t * 3] = nx;
        faceNormals[t * 3 + 1] = ny;
        faceNormals[t * 3 + 2] = nz;
        const addEdge = (w0, w1, oa, ob) => {
            if (w0 === w1) return;
            const a = w0 < w1 ? w0 : w1;
            const b = w0 < w1 ? w1 : w0;
            const key = `${a},${b}`;
            const cur = edgeMap.get(key);
            if (!cur) {
                edgeMap.set(key, {
                    face0: t, face1: -1,
                    origA: w0 < w1 ? oa : ob,
                    origB: w0 < w1 ? ob : oa
                });
            } else if (cur.face1 < 0) {
                cur.face1 = t;
            }
        };
        addEdge(weld[i0], weld[i1], i0, i1);
        addEdge(weld[i1], weld[i2], i1, i2);
        addEdge(weld[i2], weld[i0], i2, i0);
    }

    const raw = [];
    for (const edge of edgeMap.values()) {
        if (edge.face0 < 0) continue;
        if (edge.face1 < 0) { raw.push(edge); continue; }
        const d =
            faceNormals[edge.face0 * 3] * faceNormals[edge.face1 * 3] +
            faceNormals[edge.face0 * 3 + 1] * faceNormals[edge.face1 * 3 + 1] +
            faceNormals[edge.face0 * 3 + 2] * faceNormals[edge.face1 * 3 + 2];
        if (Math.abs(d) < 0.5) raw.push(edge);
    }
    const edges = filterMainLineEdges(positions, raw, weld, extent, vendorRef);
    if (!edges.length) return null;

    const outPos = [];
    const outNrm = [];
    const outIdx = [];
    for (const edge of edges) {
        for (const face of [edge.face0, edge.face1]) {
            if (face < 0) continue;
            const nx = faceNormals[face * 3];
            const ny = faceNormals[face * 3 + 1];
            const nz = faceNormals[face * 3 + 2];
            const ax = positions[edge.origA * 3];
            const ay = positions[edge.origA * 3 + 1];
            const az = positions[edge.origA * 3 + 2];
            const bx = positions[edge.origB * 3];
            const by = positions[edge.origB * 3 + 1];
            const bz = positions[edge.origB * 3 + 2];
            let dx = bx - ax, dy = by - ay, dz = bz - az;
            const dLen = Math.hypot(dx, dy, dz);
            if (dLen < 1e-8) continue;
            dx /= dLen; dy /= dLen; dz /= dLen;
            let sx = ny * dz - nz * dy;
            let sy = nz * dx - nx * dz;
            let sz = nx * dy - ny * dx;
            const sLen = Math.hypot(sx, sy, sz);
            if (sLen < 1e-8) continue;
            sx = sx / sLen * halfWidth;
            sy = sy / sLen * halfWidth;
            sz = sz / sLen * halfWidth;
            const ox = nx * outward, oy = ny * outward, oz = nz * outward;
            const base = outPos.length / 3;
            const corners = [
                [ax - sx + ox, ay - sy + oy, az - sz + oz],
                [ax + sx + ox, ay + sy + oy, az + sz + oz],
                [bx + sx + ox, by + sy + oy, bz + sz + oz],
                [bx - sx + ox, by - sy + oy, bz - sz + oz]
            ];
            for (const c of corners) {
                outPos.push(c[0], c[1], c[2]);
                outNrm.push(nx, ny, nz);
            }
            outIdx.push(base, base + 1, base + 2, base, base + 2, base + 3);
        }
    }
    if (outIdx.length < 6) return null;
    return {
        positions: new Float32Array(outPos),
        normals: new Float32Array(outNrm),
        indices: new Uint32Array(outIdx)
    };
}

function buildBones(gl, bones, { dynamic = false } = {}) {
    const src = b64ToF32(bones.positions);
    const parents = b64ToI32(bones.parents);
    const count = Math.floor(src.length / 3);
    const lines = [];
    for (let i = 0; i < count && i < parents.length; i++) {
        const parent = parents[i];
        if (parent >= 0 && parent < count && parent !== i) {
            lines.push(i, parent);
        }
    }

    // Bones with no parent line (common for single-bone skeletons) get a short axis marker.
    let extent = 0;
    for (let i = 0; i < count; i++) {
        extent = Math.max(
            extent,
            Math.abs(src[i * 3]),
            Math.abs(src[i * 3 + 1]),
            Math.abs(src[i * 3 + 2])
        );
    }
    const markerLen = Math.max(0.25, extent * 0.15);
    const orphanTips = [];
    let next = count;
    for (let i = 0; i < count; i++) {
        const parent = i < parents.length ? parents[i] : -1;
        if (parent >= 0 && parent < count && parent !== i) continue;
        const x = src[i * 3];
        const y = src[i * 3 + 1];
        const z = src[i * 3 + 2];
        orphanTips.push(x + markerLen, y, z);
        lines.push(i, next++);
        orphanTips.push(x, y + markerLen, z);
        lines.push(i, next++);
        orphanTips.push(x, y, z + markerLen);
        lines.push(i, next++);
    }

    const total = count + orphanTips.length / 3;
    const positions = new Float32Array(total * 3);
    positions.set(src);
    if (orphanTips.length) positions.set(orphanTips, count * 3);

    const normals = new Float32Array(total * 3);
    for (let i = 0; i < total; i++) normals[i * 3 + 2] = 1;
    const lineData = new Uint32Array(lines);
    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    const posBuf = buffer(gl, gl.ARRAY_BUFFER, positions, dynamic ? gl.DYNAMIC_DRAW : gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 0, 0);
    const nrmBuf = buffer(gl, gl.ARRAY_BUFFER, normals);
    gl.enableVertexAttribArray(1);
    gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 0, 0);
    const uvBuf = buffer(gl, gl.ARRAY_BUFFER, new Float32Array(total * 2));
    gl.enableVertexAttribArray(2);
    gl.vertexAttribPointer(2, 2, gl.FLOAT, false, 0, 0);
    const lineBuf = buffer(gl, gl.ELEMENT_ARRAY_BUFFER, lineData);
    gl.bindVertexArray(null);
    return { vao, positions: posBuf, normals: nrmBuf, uvs: uvBuf, lines: lineBuf, lineCount: lineData.length, count };
}

function lineIndices(indices) {
    const lines = new Uint32Array(indices.length * 2);
    let o = 0;
    for (let i = 0; i + 2 < indices.length; i += 3) {
        const a = indices[i];
        const b = indices[i + 1];
        const c = indices[i + 2];
        lines[o++] = a; lines[o++] = b;
        lines[o++] = b; lines[o++] = c;
        lines[o++] = c; lines[o++] = a;
    }
    return lines;
}

function buffer(gl, target, data, usage = gl.STATIC_DRAW) {
    const buf = gl.createBuffer();
    gl.bindBuffer(target, buf);
    gl.bufferData(target, data, usage);
    return buf;
}

function loadTexture(gl, item, onReady) {
    const image = new Image();
    image.onload = () => {
        const tex = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, tex);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, 0);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT);
        gl.generateMipmap(gl.TEXTURE_2D);
        item.tex = tex;
        item.ready = true;
        onReady();
    };
    image.src = item.url;
}

function createProgram(gl, vertSrc, fragSrc) {
    const program = gl.createProgram();
    const vert = compile(gl, gl.VERTEX_SHADER, vertSrc);
    const frag = compile(gl, gl.FRAGMENT_SHADER, fragSrc);
    gl.attachShader(program, vert);
    gl.attachShader(program, frag);
    gl.linkProgram(program);
    gl.deleteShader(vert);
    gl.deleteShader(frag);
    return program;
}

function compile(gl, type, source) {
    const shader = gl.createShader(type);
    gl.shaderSource(shader, source);
    gl.compileShader(shader);
    return shader;
}
