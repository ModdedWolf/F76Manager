/**
 * Posing helpers for Animation Studio: forward kinematics, drag-to-pose (IK),
 * natural joint limits, pose problem checks/fixes, the pose library and hand presets.
 *
 * A "pose" is a Map<boneIndex, {rx, ry, rz, tx, ty, tz}> of deltas (degrees / game units)
 * layered on top of a base pose (10 floats per bone: t xyz, q xyzw, s xyz).
 */

// =============================================================================
// Quaternion / vector math
// =============================================================================

export function normQuat(qx, qy, qz, qw) {
    const m = Math.hypot(qx, qy, qz, qw);
    if (m < 1e-10) return [0, 0, 0, 1];
    return [qx / m, qy / m, qz / m, qw / m];
}

export function mulQuat(a, b) {
    return normQuat(
        a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
        a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
        a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3],
        a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]
    );
}

export function conjQuat(q) {
    return [-q[0], -q[1], -q[2], q[3]];
}

export function axisAngle(ax, ay, az, rad) {
    const h = rad * 0.5;
    const s = Math.sin(h);
    return normQuat(ax * s, ay * s, az * s, Math.cos(h));
}

export function eulerDegToQuat(rxDeg, ryDeg, rzDeg) {
    const d2r = Math.PI / 180;
    const qz = axisAngle(0, 0, 1, (rzDeg || 0) * d2r);
    const qy = axisAngle(0, 1, 0, (ryDeg || 0) * d2r);
    const qx = axisAngle(1, 0, 0, (rxDeg || 0) * d2r);
    return mulQuat(mulQuat(qz, qy), qx);
}

function wrapDeg(d) {
    let v = d % 360;
    if (v > 180) v -= 360;
    if (v < -180) v += 360;
    return v;
}

/** Inverse of eulerDegToQuat (q = Rz * Ry * Rx). Picks the equivalent angle set closest to `prev`. */
export function quatToEulerDeg(q, prev = null) {
    const [x, y, z, w] = q;
    const r00 = 1 - 2 * (y * y + z * z);
    const r10 = 2 * (x * y + z * w);
    const r20 = 2 * (x * z - y * w);
    const r21 = 2 * (y * z + x * w);
    const r22 = 1 - 2 * (x * x + y * y);
    const r2d = 180 / Math.PI;
    const b = Math.asin(Math.max(-1, Math.min(1, -r20))) * r2d;
    let a, c;
    if (Math.abs(r20) > 0.99999) {
        // Gimbal lock: with Z fixed at 0, R = Ry(b) * Rx(a).
        const r12 = 2 * (y * z - x * w);
        const r11 = 1 - 2 * (x * x + z * z);
        a = Math.atan2(-r12, r11) * r2d;
        c = 0;
    } else {
        a = Math.atan2(r21, r22) * r2d;
        c = Math.atan2(r10, r00) * r2d;
    }
    const c1 = [a, b, c];
    const c2 = [wrapDeg(a + 180), wrapDeg(180 - b), wrapDeg(c + 180)];
    if (!prev) return c1;
    const cost = (e) => Math.abs(e[0] - (prev.rx || 0)) + Math.abs(e[1] - (prev.ry || 0)) + Math.abs(e[2] - (prev.rz || 0));
    return cost(c2) < cost(c1) ? c2 : c1;
}

export function slerpQuat(a, b, t) {
    let bx = b[0], by = b[1], bz = b[2], bw = b[3];
    let dot = a[0] * bx + a[1] * by + a[2] * bz + a[3] * bw;
    if (dot < 0) { dot = -dot; bx = -bx; by = -by; bz = -bz; bw = -bw; }
    if (dot > 0.9995) {
        return normQuat(
            a[0] + (bx - a[0]) * t,
            a[1] + (by - a[1]) * t,
            a[2] + (bz - a[2]) * t,
            a[3] + (bw - a[3]) * t
        );
    }
    const theta0 = Math.acos(Math.max(-1, Math.min(1, dot)));
    const theta = theta0 * t;
    const sinTheta = Math.sin(theta);
    const sinTheta0 = Math.sin(theta0);
    const s0 = Math.cos(theta) - dot * sinTheta / sinTheta0;
    const s1 = sinTheta / sinTheta0;
    return normQuat(
        s0 * a[0] + s1 * bx,
        s0 * a[1] + s1 * by,
        s0 * a[2] + s1 * bz,
        s0 * a[3] + s1 * bw
    );
}

export function rotateVec(q, x, y, z) {
    const qx = q[0], qy = q[1], qz = q[2], qw = q[3];
    const ix = qw * x + qy * z - qz * y;
    const iy = qw * y + qz * x - qx * z;
    const iz = qw * z + qx * y - qy * x;
    const iw = -qx * x - qy * y - qz * z;
    return [
        ix * qw + iw * -qx + iy * -qz - iz * -qy,
        iy * qw + iw * -qy + iz * -qx - ix * -qz,
        iz * qw + iw * -qz + ix * -qy - iy * -qx
    ];
}

export function writeMat3x4(out, off, tx, ty, tz, q, sx, sy, sz) {
    const c0 = rotateVec(q, 1, 0, 0);
    const c1 = rotateVec(q, 0, 1, 0);
    const c2 = rotateVec(q, 0, 0, 1);
    out[off] = c0[0] * sx; out[off + 1] = c1[0] * sy; out[off + 2] = c2[0] * sz; out[off + 3] = tx;
    out[off + 4] = c0[1] * sx; out[off + 5] = c1[1] * sy; out[off + 6] = c2[1] * sz; out[off + 7] = ty;
    out[off + 8] = c0[2] * sx; out[off + 9] = c1[2] * sy; out[off + 10] = c2[2] * sz; out[off + 11] = tz;
}

const add = (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const scl = (a, s) => [a[0] * s, a[1] * s, a[2] * s];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const len = (a) => Math.hypot(a[0], a[1], a[2]);
const norm = (a) => { const l = len(a); return l > 1e-9 ? [a[0] / l, a[1] / l, a[2] / l] : [0, 0, 0]; };
/** Component of a perpendicular to unit vector n. */
const perp = (a, n) => sub(a, scl(n, dot(a, n)));
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));

function anyPerpendicular(n) {
    const c = Math.abs(n[0]) < 0.9 ? [1, 0, 0] : [0, 1, 0];
    return norm(cross(n, c));
}

/** Shortest rotation taking unit vector `from` onto unit vector `to`. */
export function arcQuat(from, to) {
    const d = dot(from, to);
    if (d < -0.99999) {
        const ax = anyPerpendicular(from);
        return [ax[0], ax[1], ax[2], 0];
    }
    const c = cross(from, to);
    return normQuat(c[0], c[1], c[2], 1 + d);
}

function matToQuat(m00, m01, m02, m10, m11, m12, m20, m21, m22) {
    const tr = m00 + m11 + m22;
    if (tr > 0) {
        const s = Math.sqrt(tr + 1) * 2;
        return normQuat((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25 * s);
    }
    if (m00 > m11 && m00 > m22) {
        const s = Math.sqrt(1 + m00 - m11 - m22) * 2;
        return normQuat(0.25 * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
    }
    if (m11 > m22) {
        const s = Math.sqrt(1 + m11 - m00 - m22) * 2;
        return normQuat((m01 + m10) / s, 0.25 * s, (m12 + m21) / s, (m02 - m20) / s);
    }
    const s = Math.sqrt(1 + m22 - m00 - m11) * 2;
    return normQuat((m02 + m20) / s, (m12 + m21) / s, 0.25 * s, (m10 - m01) / s);
}

/** Rotation taking orthonormal frame (a1, b1, a1×b1) onto (a2, b2, a2×b2). */
function frameToFrame(a1, b1, a2, b2) {
    const c1 = cross(a1, b1);
    const c2 = cross(a2, b2);
    // R = F2 * F1^T, columns of F are the frame axes.
    const m = (r, c) => a2[r] * a1[c] + b2[r] * b1[c] + c2[r] * c1[c];
    return matToQuat(m(0, 0), m(0, 1), m(0, 2), m(1, 0), m(1, 1), m(1, 2), m(2, 0), m(2, 1), m(2, 2));
}

function quatAngleDeg(q) {
    return 2 * Math.acos(Math.min(1, Math.abs(q[3]))) * 180 / Math.PI;
}

// =============================================================================
// Pose maps
// =============================================================================

export function zeroDelta() {
    return { rx: 0, ry: 0, rz: 0, tx: 0, ty: 0, tz: 0 };
}

export function clonePose(map) {
    const out = new Map();
    if (!map) return out;
    map.forEach((v, k) => out.set(k, {
        rx: Number(v.rx) || 0, ry: Number(v.ry) || 0, rz: Number(v.rz) || 0,
        tx: Number(v.tx) || 0, ty: Number(v.ty) || 0, tz: Number(v.tz) || 0
    }));
    return out;
}

function isZeroDelta(d) {
    return Math.abs(d.rx) < 0.05 && Math.abs(d.ry) < 0.05 && Math.abs(d.rz) < 0.05
        && Math.abs(d.tx) < 0.05 && Math.abs(d.ty) < 0.05 && Math.abs(d.tz) < 0.05;
}

/** Blends two pose maps the way playback does (rotations slerped, moves lerped). */
export function blendPoses(m0, m1, u) {
    const out = new Map();
    const bones = new Set([...(m0?.keys() || []), ...(m1?.keys() || [])]);
    bones.forEach((b) => {
        const d0 = m0?.get(b) || zeroDelta();
        const d1 = m1?.get(b) || zeroDelta();
        const lerp = {
            rx: d0.rx + (d1.rx - d0.rx) * u,
            ry: d0.ry + (d1.ry - d0.ry) * u,
            rz: d0.rz + (d1.rz - d0.rz) * u
        };
        const q = slerpQuat(eulerDegToQuat(d0.rx, d0.ry, d0.rz), eulerDegToQuat(d1.rx, d1.ry, d1.rz), u);
        const e = quatToEulerDeg(q, lerp);
        const d = {
            rx: e[0], ry: e[1], rz: e[2],
            tx: d0.tx + (d1.tx - d0.tx) * u,
            ty: d0.ty + (d1.ty - d0.ty) * u,
            tz: d0.tz + (d1.tz - d0.tz) * u
        };
        if (!isZeroDelta(d)) out.set(b, d);
    });
    return out;
}

// =============================================================================
// Forward kinematics
// =============================================================================

/**
 * World pose for a base pose plus deltas. With m1/u the deltas are blended (slerp) the same way
 * playback and the HKX encoder do. Fills outPos (xyz per bone) and optionally outMat (3x4 per bone).
 * Returns per-bone world rotations and scales.
 */
export function computeWorld(base, parents, m0, m1, u, outPos, outMat) {
    const count = parents.length;
    const wq = new Array(count);
    const ws = new Array(count);
    const blend = m1 && m1 !== m0 && u > 0;
    for (let b = 0; b < count; b++) {
        const o = b * 10;
        let tx = base[o], ty = base[o + 1], tz = base[o + 2];
        let rq = [base[o + 3], base[o + 4], base[o + 5], base[o + 6]];
        const sx = base[o + 7], sy = base[o + 8], sz = base[o + 9];

        const d0 = m0?.get(b);
        const d1 = m1 ? m1.get(b) : d0;
        if (d0 || d1) {
            const q0 = eulerDegToQuat(d0?.rx || 0, d0?.ry || 0, d0?.rz || 0);
            const qd = blend ? slerpQuat(q0, eulerDegToQuat(d1?.rx || 0, d1?.ry || 0, d1?.rz || 0), u) : q0;
            rq = mulQuat(rq, qd);
            if (blend) {
                tx += (d0?.tx || 0) + ((d1?.tx || 0) - (d0?.tx || 0)) * u;
                ty += (d0?.ty || 0) + ((d1?.ty || 0) - (d0?.ty || 0)) * u;
                tz += (d0?.tz || 0) + ((d1?.tz || 0) - (d0?.tz || 0)) * u;
            } else {
                tx += d0?.tx || 0;
                ty += d0?.ty || 0;
                tz += d0?.tz || 0;
            }
        }

        const p = parents[b];
        let wx = tx, wy = ty, wz = tz, q = rq, wsx = sx, wsy = sy, wsz = sz;
        if (p >= 0 && p < b && wq[p]) {
            const pq = wq[p];
            const ps = ws[p];
            const rotT = rotateVec(pq, tx * ps[0], ty * ps[1], tz * ps[2]);
            wx = outPos[p * 3] + rotT[0];
            wy = outPos[p * 3 + 1] + rotT[1];
            wz = outPos[p * 3 + 2] + rotT[2];
            q = mulQuat(pq, rq);
            wsx = ps[0] * sx;
            wsy = ps[1] * sy;
            wsz = ps[2] * sz;
        }
        wq[b] = q;
        ws[b] = [wsx, wsy, wsz];
        outPos[b * 3] = wx;
        outPos[b * 3 + 1] = wy;
        outPos[b * 3 + 2] = wz;
        if (outMat) writeMat3x4(outMat, b * 12, wx, wy, wz, q, wsx, wsy, wsz);
    }
    return { q: wq, s: ws };
}

function fk(rig, base, pose) {
    const pos = new Float64Array(rig.count * 3);
    const r = computeWorld(base, rig.parents, pose, pose, 0, pos, null);
    return { pos, q: r.q, s: r.s };
}

const P = (w, b) => [w.pos[b * 3], w.pos[b * 3 + 1], w.pos[b * 3 + 2]];

/** Sets bone b's delta so its world rotation becomes Wq (parents taken from world w). */
function setWorldRot(rig, base, pose, w, b, Wq) {
    const p = rig.parents[b];
    const o = b * 10;
    const baseQ = [base[o + 3], base[o + 4], base[o + 5], base[o + 6]];
    const A = p >= 0 ? mulQuat(w.q[p], baseQ) : normQuat(...baseQ);
    const qd = mulQuat(conjQuat(A), Wq);
    const prev = pose.get(b) || zeroDelta();
    const e = quatToEulerDeg(qd, prev);
    const next = { ...prev, rx: e[0], ry: e[1], rz: e[2] };
    if (isZeroDelta(next)) pose.delete(b);
    else pose.set(b, next);
}

/** Rotates bone b in world space by R (pre-multiplied). */
function rotateBoneWorld(rig, base, pose, b, R) {
    const w = fk(rig, base, pose);
    setWorldRot(rig, base, pose, w, b, mulQuat(R, w.q[b]));
}

// =============================================================================
// Rig description
// =============================================================================

const NON_BODY_RE = /weapon|camera|animobject|aimsource|camtarget|pipboy|ribhelper|twist|ikt|^root$|projectile|magazine/i;

const FINGER_KEYS = [
    { id: 'thumb', re: /thumb|finger1\d/i },
    { id: 'index', re: /index|finger2\d/i },
    { id: 'middle', re: /middle|finger3\d/i },
    { id: 'ring', re: /ring|finger4\d/i },
    { id: 'pinky', re: /pinky|little|finger5\d/i }
];

/** Degrees a part may turn away from the base pose when natural limits are on. */
const PART_LIMITS = {
    head: 80, neck: 55, spine: 50, chest: 40, jaw: 30,
    l_shoulder: 35, r_shoulder: 35,
    l_hand: 85, r_hand: 85,
    l_foot: 75, r_foot: 75,
    l_forearm: 150, r_forearm: 150,
    l_calf: 150, r_calf: 150,
    l_thigh: 140, r_thigh: 140
};

function isAncestor(parents, anc, b) {
    let cur = parents[b];
    let guard = 0;
    while (cur >= 0 && guard++ < 512) {
        if (cur === anc) return true;
        cur = parents[cur];
    }
    return false;
}

/**
 * Builds the posing rig for a loaded target. Uses the ref (bind) pose and the clip's base pose
 * to learn body size, which way the character faces, and which way elbows/knees bend.
 */
export function buildRig(target, baseTrs, refTrs) {
    const names = target.skeleton.names || [];
    const parents = target.skeleton.parents || [];
    const count = parents.length;
    const parts = target.bodyParts || [];
    const partById = new Map(parts.map(p => [p.id, p]));
    const bone = (id) => partById.get(id)?.primaryBone ?? -1;
    const children = Array.from({ length: count }, () => []);
    for (let b = 0; b < count; b++) if (parents[b] >= 0) children[parents[b]].push(b);

    const rig = {
        names, parents, count, parts, partById, children,
        com: bone('body'),
        pelvis: bone('hips'),
        spine: bone('spine'),
        chest: bone('chest') >= 0 ? bone('chest') : bone('spine'),
        neck: bone('neck'),
        head: bone('head'),
        chains: {},
        fingers: { l: [], r: [] },
        feetJoints: [],
        bodyBones: [],
        limits: new Map(),
        partOfBone: new Map()
    };

    parts.forEach(p => {
        (p.bones || [p.primaryBone]).forEach(b => { if (!rig.partOfBone.has(b)) rig.partOfBone.set(b, p); });
        rig.partOfBone.set(p.primaryBone, p);
        if (PART_LIMITS[p.id]) rig.limits.set(p.primaryBone, PART_LIMITS[p.id]);
    });

    for (const side of ['l', 'r']) {
        const arm = { root: bone(`${side}_arm`), mid: bone(`${side}_forearm`), end: bone(`${side}_hand`), kind: 'arm', side };
        const leg = { root: bone(`${side}_thigh`), mid: bone(`${side}_calf`), end: bone(`${side}_foot`), kind: 'leg', side };
        for (const ch of [arm, leg]) {
            if (ch.root >= 0 && ch.mid >= 0 && ch.end >= 0
                && isAncestor(parents, ch.root, ch.mid) && isAncestor(parents, ch.mid, ch.end)) {
                rig.chains[`${side}_${ch.kind}`] = ch;
            }
        }
        const hand = arm.end;
        if (hand >= 0) {
            for (const c of children[hand]) {
                const key = FINGER_KEYS.find(k => k.re.test(names[c] || ''));
                if (!key) continue;
                const chain = [c];
                let cur = c;
                while (chain.length < 4) {
                    const next = children[cur].find(k => key.re.test(names[k] || '') || /finger|thumb|index|middle|ring|pinky/i.test(names[k] || ''));
                    if (next === undefined) break;
                    chain.push(next);
                    cur = next;
                }
                rig.fingers[side].push({ id: key.id, bones: chain });
            }
        }
        const foot = leg.end;
        if (foot >= 0) {
            rig.feetJoints.push(foot);
            children[foot].forEach(c => { if (/toe/i.test(names[c] || '')) rig.feetJoints.push(c); });
        }
    }

    for (let b = 0; b < count; b++) {
        if (!NON_BODY_RE.test(names[b] || '')) rig.bodyBones.push(b);
    }

    // ---- Learn from the ref + base poses ----
    const empty = new Map();
    const wRef = fk(rig, refTrs, empty);
    const wBase = fk(rig, baseTrs, empty);
    let minZ = Infinity, maxZ = -Infinity;
    for (const b of rig.bodyBones) {
        if (b === 0) continue;
        const z = wRef.pos[b * 3 + 2];
        if (z < minZ) minZ = z;
        if (z > maxZ) maxZ = z;
    }
    rig.height = Number.isFinite(maxZ - minZ) && maxZ - minZ > 1e-3 ? maxZ - minZ : 100;

    const la = rig.chains.l_arm?.root ?? rig.chains.l_leg?.root ?? -1;
    const ra = rig.chains.r_arm?.root ?? rig.chains.r_leg?.root ?? -1;
    rig.shoulderWidth = la >= 0 && ra >= 0 ? len(sub(P(wRef, ra), P(wRef, la))) : rig.height * 0.25;

    // Per-joint lowest allowed height, so feet don't sink below where they stand.
    rig.floorTol = rig.height * 0.012;
    rig.floorZ = new Map();
    for (const j of rig.feetJoints) {
        rig.floorZ.set(j, Math.min(wRef.pos[j * 3 + 2], wBase.pos[j * 3 + 2]));
    }

    // Which way elbows/knees bend, in the upper bone's own frame.
    Object.values(rig.chains).forEach(ch => {
        let best = null;
        for (const w of [wBase, wRef]) {
            const u1 = norm(sub(P(w, ch.mid), P(w, ch.root)));
            const u2 = norm(sub(P(w, ch.end), P(w, ch.mid)));
            const bend = Math.acos(clamp(dot(u1, u2), -1, 1));
            if (!best || bend > best.bend) best = { w, u1, u2, bend };
        }
        let hingeW;
        if (best.bend > 0.05) {
            hingeW = norm(cross(best.u1, best.u2));
        } else {
            // Straight limb everywhere: knees bend the foot back, elbows bend the hand forward.
            const fwd = facing(rig, best.w).fwd;
            hingeW = norm(cross(best.u1, ch.kind === 'leg' ? scl(fwd, -1) : fwd));
            if (len(hingeW) < 0.5) hingeW = anyPerpendicular(best.u1);
        }
        ch.hingeLocal = rotateVec(conjQuat(best.w.q[ch.root]), ...hingeW);
    });

    // Finger curl axis per hand (hand frame), learned from the most curled pose.
    for (const side of ['l', 'r']) {
        const hand = rig.chains[`${side}_arm`]?.end ?? bone(`${side}_hand`);
        const list = rig.fingers[side];
        if (hand < 0 || list.length === 0) continue;
        const learn = (fingerFilter) => {
            let bestAxis = null, bestMag = 0;
            for (const w of [wBase, wRef]) {
                let acc = [0, 0, 0];
                for (const f of list.filter(fingerFilter)) {
                    if (f.bones.length < 2) continue;
                    const pts = [P(w, hand), ...f.bones.map(b => P(w, b))];
                    for (let i = 1; i + 1 < pts.length; i++) {
                        const s1 = norm(sub(pts[i], pts[i - 1]));
                        const s2 = norm(sub(pts[i + 1], pts[i]));
                        acc = add(acc, cross(s1, s2));
                    }
                }
                const mag = len(acc);
                if (mag > bestMag) {
                    bestMag = mag;
                    bestAxis = rotateVec(conjQuat(w.q[hand]), ...norm(acc));
                }
            }
            return bestMag > 0.02 ? bestAxis : null;
        };
        const fingerAxis = learn(f => f.id !== 'thumb');
        const thumbAxis = learn(f => f.id === 'thumb') || fingerAxis;
        rig.fingers[`${side}Axis`] = fingerAxis;
        rig.fingers[`${side}ThumbAxis`] = thumbAxis;
    }
    return rig;
}

/** Character's right/forward/up directions (Z is up). */
function facing(rig, w) {
    const la = rig.chains.l_arm?.root ?? rig.chains.l_leg?.root ?? -1;
    const ra = rig.chains.r_arm?.root ?? rig.chains.r_leg?.root ?? -1;
    const up = [0, 0, 1];
    let right = la >= 0 && ra >= 0 ? sub(P(w, ra), P(w, la)) : [1, 0, 0];
    right = norm([right[0], right[1], 0]);
    if (len(right) < 0.5) right = [1, 0, 0];
    return { right, up, fwd: cross(up, right) };
}

// =============================================================================
// Limb IK (drag-to-pose)
// =============================================================================

function bendIsNatural(rig, w, ch) {
    const u1 = sub(P(w, ch.mid), P(w, ch.root));
    const u2 = sub(P(w, ch.end), P(w, ch.mid));
    const n1 = norm(u1), n2 = norm(u2);
    if (Math.acos(clamp(dot(n1, n2), -1, 1)) < 0.14) return true; // basically straight
    const hLocal = rotateVec(conjQuat(w.q[ch.root]), ...norm(cross(n1, n2)));
    return dot(hLocal, ch.hingeLocal) > -0.1;
}

/**
 * Moves the end of a two-bone limb (hand/foot) to `target`, bending the elbow/knee the natural way.
 * opts.pole: world point the elbow/knee should point toward. opts.keepEndRotation: hand/foot keeps its
 * world angle. opts.anatomicalPole: ignore the current elbow side (used to fix backwards bends).
 */
export function solveLimb(rig, base, pose, ch, target, opts = {}) {
    let w = fk(rig, base, pose);
    const S = P(w, ch.root), M = P(w, ch.mid), E = P(w, ch.end);
    const endRotBefore = w.q[ch.end];
    const a = len(sub(M, S)), b = len(sub(E, M));
    if (a < 1e-5 || b < 1e-5) return;
    let toT = sub(target, S);
    let d = len(toT);
    if (d < 1e-5) { toT = sub(E, S); d = len(toT); }
    const u = norm(toT);
    d = clamp(d, Math.max(Math.abs(a - b) * 1.05, (a + b) * 0.25), (a + b) * 0.999);
    const T = add(S, scl(u, d));

    const u1 = norm(sub(M, S));
    let h0 = norm(perp(rotateVec(w.q[ch.root], ...ch.hingeLocal), u1));
    if (len(h0) < 0.5) h0 = anyPerpendicular(u1);
    const anatomicalSide = cross(u1, h0); // where the elbow sticks out when bending naturally

    let pole;
    if (opts.pole) {
        pole = sub(opts.pole, S);
    } else {
        // Keep the elbow/knee pointing the same way relative to the limb, swung along with it.
        const uE = norm(sub(E, S));
        const side = perp(sub(M, S), uE);
        const useCurrent = !opts.anatomicalPole && len(side) > 0.08 * a && bendIsNatural(rig, w, ch);
        pole = rotateVec(arcQuat(uE, u), ...(useCurrent ? side : anatomicalSide));
    }
    let v = perp(pole, u);
    if (len(v) < 1e-6) v = perp(anatomicalSide, u);
    if (len(v) < 1e-6) v = anyPerpendicular(u);
    v = norm(v);

    const cosA = clamp((a * a + d * d - b * b) / (2 * a * d), -1, 1);
    const sinA = Math.sqrt(Math.max(0, 1 - cosA * cosA));
    const M2 = add(S, add(scl(u, a * cosA), scl(v, a * sinA)));
    const u1n = norm(sub(M2, S));
    let hN = cross(u1n, norm(sub(T, M2)));
    hN = len(hN) > 1e-6 ? norm(hN) : norm(perp(h0, u1n));
    if (len(hN) < 0.5) hN = anyPerpendicular(u1n);

    // Upper bone: aim at the new elbow and line its hinge up with the bend plane.
    const R1 = frameToFrame(u1, h0, u1n, hN);
    setWorldRot(rig, base, pose, w, ch.root, mulQuat(R1, w.q[ch.root]));

    // Lower bone: aim the hand/foot at the target.
    for (let pass = 0; pass < 2; pass++) {
        w = fk(rig, base, pose);
        const Mi = P(w, ch.mid), Ei = P(w, ch.end);
        const R2 = arcQuat(norm(sub(Ei, Mi)), norm(sub(T, Mi)));
        setWorldRot(rig, base, pose, w, ch.mid, mulQuat(R2, w.q[ch.mid]));
    }

    if (opts.keepEndRotation) {
        w = fk(rig, base, pose);
        setWorldRot(rig, base, pose, w, ch.end, endRotBefore);
        if (opts.limits) limitBone(rig, pose, ch.end);
    }
}

/** Moves the whole body (COM) by a world offset, optionally keeping the feet planted. */
export function moveBody(rig, base, pose, worldDelta, { lockFeet = true } = {}) {
    if (rig.com < 0) return;
    const w = fk(rig, base, pose);
    const feet = [];
    if (lockFeet) {
        for (const key of ['l_leg', 'r_leg']) {
            const ch = rig.chains[key];
            if (ch) feet.push({ ch, target: P(w, ch.end) });
        }
    }
    const p = rig.parents[rig.com];
    let local = worldDelta;
    if (p >= 0) {
        local = rotateVec(conjQuat(w.q[p]), ...worldDelta);
        const s = w.s[p];
        local = [local[0] / (s[0] || 1), local[1] / (s[1] || 1), local[2] / (s[2] || 1)];
    }
    const d = { ...(pose.get(rig.com) || zeroDelta()) };
    d.tx = clamp(d.tx + local[0], -80, 80);
    d.ty = clamp(d.ty + local[1], -80, 80);
    d.tz = clamp(d.tz + local[2], -80, 80);
    pose.set(rig.com, d);
    feet.forEach(f => solveLimb(rig, base, pose, f.ch, f.target, { keepEndRotation: true }));
}

/** Rotates the parent of `grabbed` so `grabbed` swings toward target. */
function pullBone(rig, base, pose, grabbed, target) {
    const j = rig.parents[grabbed];
    if (j < 0) return;
    const w = fk(rig, base, pose);
    const J = P(w, j);
    const from = norm(sub(P(w, grabbed), J));
    const to = norm(sub(target, J));
    if (len(from) < 0.5 || len(to) < 0.5) return;
    setWorldRot(rig, base, pose, w, j, mulQuat(arcQuat(from, to), w.q[j]));
}

/**
 * Decides what dragging a joint does. Returns null when the joint can't be dragged
 * (weapon nodes, cameras, etc.); otherwise { kind, ... } for applyDrag.
 */
export function describeDrag(rig, boneIdx) {
    if (boneIdx < 0 || boneIdx >= rig.count) return null;
    const name = rig.names[boneIdx] || '';
    if (NON_BODY_RE.test(name) && !Object.values(rig.chains).some(c => c.root === boneIdx || c.mid === boneIdx || c.end === boneIdx)) return null;
    for (const ch of Object.values(rig.chains)) {
        if (boneIdx === ch.end) return { kind: 'limb', chain: ch, bone: boneIdx };
        if (boneIdx === ch.mid || (isAncestor(rig.parents, ch.mid, boneIdx) && isAncestor(rig.parents, boneIdx, ch.end))) {
            return { kind: 'swivel', chain: ch, bone: boneIdx };
        }
    }
    const p = rig.parents[boneIdx];
    if (boneIdx === rig.com || boneIdx === rig.pelvis || p < 0 || p === rig.com || p === rig.pelvis || p === 0) {
        return { kind: 'body', bone: boneIdx };
    }
    if (boneIdx === rig.chest && rig.spine >= 0 && rig.spine !== boneIdx) {
        return { kind: 'pull', bone: boneIdx, pivot: rig.spine };
    }
    return { kind: 'pull', bone: boneIdx };
}

/**
 * Applies a drag from a start pose. `target` is where the grabbed joint should end up (world).
 * Always starts from startPose so long drags don't drift.
 */
export function applyDrag(rig, base, startPose, drag, target, { lockFeet = true, limits = true } = {}) {
    const pose = clonePose(startPose);
    if (drag.kind === 'limb') {
        solveLimb(rig, base, pose, drag.chain, target, { keepEndRotation: true, limits });
    } else if (drag.kind === 'swivel') {
        const w = fk(rig, base, pose);
        solveLimb(rig, base, pose, drag.chain, P(w, drag.chain.end), { pole: target, keepEndRotation: true, limits });
    } else if (drag.kind === 'body') {
        const w = fk(rig, base, pose);
        moveBody(rig, base, pose, sub(target, P(w, drag.bone)), { lockFeet });
    } else if (drag.kind === 'pull') {
        if (drag.pivot >= 0 && drag.pivot !== undefined) {
            const w = fk(rig, base, pose);
            const J = P(w, drag.pivot);
            const from = norm(sub(P(w, drag.bone), J));
            const to = norm(sub(target, J));
            if (len(from) > 0.5 && len(to) > 0.5) setWorldRot(rig, base, pose, w, drag.pivot, mulQuat(arcQuat(from, to), w.q[drag.pivot]));
            if (limits) limitBone(rig, pose, drag.pivot);
        } else {
            pullBone(rig, base, pose, drag.bone, target);
            if (limits) limitBone(rig, pose, rig.parents[drag.bone]);
        }
        if (lockFeet) keepFeetAbove(rig, base, pose);
    }
    return pose;
}

/** World position of a bone for a pose. */
export function boneWorldPos(rig, base, pose, b) {
    return P(fk(rig, base, pose), b);
}

// =============================================================================
// Natural limits & pose problems
// =============================================================================

/** Scales a bone's rotation back to its natural limit. Returns true if it changed. */
export function limitBone(rig, pose, b) {
    const limit = rig.limits.get(b);
    const d = pose.get(b);
    if (!limit || !d) return false;
    const q = eulerDegToQuat(d.rx, d.ry, d.rz);
    const ang = quatAngleDeg(q);
    if (ang <= limit + 0.5) return false;
    const qc = slerpQuat([0, 0, 0, 1], q, limit / ang);
    const e = quatToEulerDeg(qc, d);
    pose.set(b, { ...d, rx: e[0], ry: e[1], rz: e[2] });
    return true;
}

function feetPenetration(rig, w) {
    let worst = 0;
    for (const j of rig.feetJoints) {
        const floor = rig.floorZ.get(j);
        if (floor === undefined) continue;
        const pen = floor - rig.floorTol - w.pos[j * 3 + 2];
        if (pen > worst) worst = pen;
    }
    return worst;
}

function keepFeetAbove(rig, base, pose) {
    const pen = feetPenetration(rig, fk(rig, base, pose));
    if (pen > 0) moveBody(rig, base, pose, [0, 0, pen + rig.floorTol * 0.5], { lockFeet: false });
}

function partLabel(rig, b) {
    return rig.partOfBone.get(b)?.label || rig.names[b] || `Bone ${b}`;
}

/**
 * Lists things that look wrong in a pose:
 *  - backwardBend: elbow/knee bent the wrong way
 *  - floor: feet sunk into the floor
 *  - insideBody: hand inside the chest/belly
 *  - overTurned: a joint turned further than a body can
 */
export function findPoseProblems(rig, base, pose) {
    const out = [];
    const w = fk(rig, base, pose);
    Object.values(rig.chains).forEach(ch => {
        if (!bendIsNatural(rig, w, ch)) out.push({ type: 'backwardBend', bone: ch.mid, label: partLabel(rig, ch.mid) });
    });
    const pen = feetPenetration(rig, w);
    if (pen > 0) out.push({ type: 'floor', bone: rig.chains.l_leg?.end ?? rig.feetJoints[0], label: '', amount: pen });

    const torsoTop = rig.neck >= 0 ? rig.neck : rig.chest;
    const torsoBottom = rig.pelvis >= 0 ? rig.pelvis : rig.com;
    if (torsoTop >= 0 && torsoBottom >= 0) {
        const wBase = fk(rig, base, new Map());
        const A = P(w, torsoBottom), B = P(w, torsoTop);
        const minR = rig.shoulderWidth * 0.24;
        for (const key of ['l_arm', 'r_arm']) {
            const ch = rig.chains[key];
            if (!ch) continue;
            const dNow = distToSegment(P(w, ch.end), A, B);
            const dBase = distToSegment(P(wBase, ch.end), P(wBase, torsoBottom), P(wBase, torsoTop));
            if (dNow < Math.min(minR, dBase * 0.8)) out.push({ type: 'insideBody', bone: ch.end, label: partLabel(rig, ch.end) });
        }
    }

    rig.limits.forEach((limit, b) => {
        const d = pose.get(b);
        if (!d) return;
        if (quatAngleDeg(eulerDegToQuat(d.rx, d.ry, d.rz)) > limit + 1) {
            out.push({ type: 'overTurned', bone: b, label: partLabel(rig, b) });
        }
    });
    return out;
}

function distToSegment(p, a, b) {
    const ab = sub(b, a);
    const t = clamp(dot(sub(p, a), ab) / Math.max(dot(ab, ab), 1e-9), 0, 1);
    return len(sub(p, add(a, scl(ab, t))));
}

/** Fixes everything findPoseProblems reports. Returns a new pose. */
export function fixPoseProblems(rig, base, pose) {
    const out = clonePose(pose);
    rig.limits.forEach((_, b) => limitBone(rig, out, b));

    let w = fk(rig, base, out);
    Object.values(rig.chains).forEach(ch => {
        if (!bendIsNatural(rig, w, ch)) {
            solveLimb(rig, base, out, ch, P(w, ch.end), { anatomicalPole: true, keepEndRotation: true, limits: true });
            w = fk(rig, base, out);
        }
    });

    const torsoTop = rig.neck >= 0 ? rig.neck : rig.chest;
    const torsoBottom = rig.pelvis >= 0 ? rig.pelvis : rig.com;
    if (torsoTop >= 0 && torsoBottom >= 0) {
        const minR = rig.shoulderWidth * 0.24;
        for (const key of ['l_arm', 'r_arm']) {
            const ch = rig.chains[key];
            if (!ch) continue;
            if (!findPoseProblems(rig, base, out).some(p => p.type === 'insideBody' && p.bone === ch.end)) continue;
            w = fk(rig, base, out);
            const A = P(w, torsoBottom), B = P(w, torsoTop);
            const hand = P(w, ch.end);
            const ab = sub(B, A);
            const t = clamp(dot(sub(hand, A), ab) / Math.max(dot(ab, ab), 1e-9), 0, 1);
            const axisPt = add(A, scl(ab, t));
            let outward = perp(sub(hand, axisPt), norm(ab));
            if (len(outward) < 1e-3) outward = facing(rig, w).fwd;
            solveLimb(rig, base, out, ch, add(axisPt, scl(norm(outward), minR * 1.6)), { keepEndRotation: true, limits: true });
        }
    }

    keepFeetAbove(rig, base, out);
    return out;
}

// =============================================================================
// Pose library
// =============================================================================

/**
 * Hand targets are written in a body frame: r = character's right, f = forward, u = up,
 * measured from the shoulder in arm lengths (L), or from head/chest/pelvis in half shoulder widths (w).
 */
export const POSE_LIBRARY = [
    { id: 'relaxed', icon: 'user', label: 'Arms Down', arms: { l: { from: 'shoulder', r: -0.12, u: -0.96, f: 0.05 }, r: { from: 'shoulder', r: 0.12, u: -0.96, f: 0.05 } } },
    { id: 'tpose', icon: 'move-horizontal', label: 'T-Pose', arms: { l: { from: 'shoulder', r: -0.99 }, r: { from: 'shoulder', r: 0.99 } } },
    { id: 'hips', icon: 'triangle', label: 'Hands on Hips', arms: { l: { from: 'pelvis', r: -1.15, u: 0.3, f: 0.1 }, r: { from: 'pelvis', r: 1.15, u: 0.3, f: 0.1 } }, poles: { l: { r: -1, f: -0.6 }, r: { r: 1, f: -0.6 } } },
    { id: 'crossed', icon: 'x', label: 'Arms Crossed', arms: { l: { from: 'chest', r: 0.55, f: 1.25, u: -0.55 }, r: { from: 'chest', r: -0.55, f: 1.1, u: -0.4 } }, poles: { l: { r: -1, u: -1 }, r: { r: 1, u: -1 } } },
    { id: 'point', icon: 'arrow-up-right', label: 'Point', arms: { r: { from: 'shoulder', f: 0.95, u: 0.08 } }, hands: { r: 'point' } },
    { id: 'wave', icon: 'hand', label: 'Wave', arms: { r: { from: 'shoulder', r: 0.45, u: 0.55, f: 0.2 } }, poles: { r: { r: 1, u: -1 } }, hands: { r: 'open' } },
    { id: 'salute', icon: 'shield', label: 'Salute', arms: { r: { from: 'head', r: 0.45, f: 0.55, u: 0.25 } }, poles: { r: { r: 1, u: 0.3 } }, hands: { r: 'open' } },
    { id: 'thumbsup', icon: 'thumbs-up', label: 'Thumbs Up', arms: { r: { from: 'shoulder', f: 0.6, u: -0.2, r: 0.05 } }, poles: { r: { r: 1, u: -1 } }, hands: { r: 'thumbsup' } },
    { id: 'hooray', icon: 'party-popper', label: 'Hooray', arms: { l: { from: 'shoulder', r: -0.35, u: 0.9 }, r: { from: 'shoulder', r: 0.35, u: 0.9 } }, hands: { l: 'fist', r: 'fist' } },
    { id: 'handsup', icon: 'hand-metal', label: 'Hands Up', arms: { l: { from: 'shoulder', r: -0.45, u: 0.5, f: 0.1 }, r: { from: 'shoulder', r: 0.45, u: 0.5, f: 0.1 } }, poles: { l: { r: -1, u: -1 }, r: { r: 1, u: -1 } }, hands: { l: 'open', r: 'open' } },
    { id: 'flex', icon: 'biceps-flexed', label: 'Flex', arms: { l: { from: 'shoulder', r: -0.5, u: 0.4, f: 0.05 }, r: { from: 'shoulder', r: 0.5, u: 0.4, f: 0.05 } }, poles: { l: { r: -1, u: -0.3 }, r: { r: 1, u: -0.3 } }, hands: { l: 'fist', r: 'fist' } },
    { id: 'shrug', icon: 'circle-help', label: 'Shrug', arms: { l: { from: 'shoulder', r: -0.5, u: -0.45, f: 0.4 }, r: { from: 'shoulder', r: 0.5, u: -0.45, f: 0.4 } }, poles: { l: { u: -1, f: -0.5 }, r: { u: -1, f: -0.5 } }, hands: { l: 'open', r: 'open' } },
    { id: 'think', icon: 'brain', label: 'Thinking', arms: { r: { from: 'head', f: 0.7, u: -0.45, r: 0.05 }, l: { from: 'chest', f: 0.9, u: -0.9, r: 0.2 } }, poles: { r: { u: -1 }, l: { r: -1, u: -1 } } },
    { id: 'facepalm', icon: 'frown', label: 'Facepalm', arms: { r: { from: 'head', f: 0.55, u: 0.05 } }, poles: { r: { u: -1, r: 0.5 } }, hands: { r: 'open' } },
    { id: 'pray', icon: 'heart-handshake', label: 'Pray', arms: { l: { from: 'chest', f: 1.15, u: -0.1, r: -0.06 }, r: { from: 'chest', f: 1.15, u: -0.1, r: 0.06 } }, poles: { l: { u: -1, r: -1 }, r: { u: -1, r: 1 } }, hands: { l: 'open', r: 'open' } },
    { id: 'bow', icon: 'arrow-down-right', label: 'Bow', spine: { bend: 32 }, neck: { bend: 12 } },
    { id: 'lookup', icon: 'arrow-up', label: 'Look Up', neck: { bend: -25 }, head: { bend: -15 } },
    { id: 'crouch', icon: 'arrow-down-to-line', label: 'Crouch', body: { drop: 0.22 } },
    { id: 'wide', icon: 'move-diagonal', label: 'Wide Stance', legs: { l: { r: -0.32 }, r: { r: 0.32 } }, body: { drop: 0.07 } },
    { id: 'kick', icon: 'footprints', label: 'Kick', legs: { r: { f: 0.75, u: 0.35 } } }
];

/** Library poses this skeleton can do. */
export function availableLibraryPoses(rig) {
    return POSE_LIBRARY.filter(p => {
        if (p.arms && Object.keys(p.arms).some(s => !rig.chains[`${s}_arm`])) return false;
        if (p.legs && Object.keys(p.legs).some(s => !rig.chains[`${s}_leg`])) return false;
        if (p.spine && rig.spine < 0) return false;
        if ((p.neck || p.head) && rig.neck < 0 && rig.head < 0) return false;
        if (p.body && rig.com < 0) return false;
        return true;
    });
}

function frameVec(fr, spec, unit) {
    return add(add(scl(fr.right, (spec.r || 0) * unit), scl(fr.fwd, (spec.f || 0) * unit)), scl(fr.up, (spec.u || 0) * unit));
}

/** Applies a library pose on top of the given pose. Returns a new pose. */
export function applyLibraryPose(rig, base, pose, id) {
    const def = POSE_LIBRARY.find(p => p.id === id);
    if (!def) return clonePose(pose);
    const out = clonePose(pose);

    const bendBone = (b, deg) => {
        if (b < 0) return;
        const fr = facing(rig, fk(rig, base, out));
        // Positive bend tips the top of the bone forward (toward the character's front).
        rotateBoneWorld(rig, base, out, b, axisAngle(...fr.right, -deg * Math.PI / 180));
    };
    if (def.spine) {
        const spineBones = [rig.spine, rig.chest !== rig.spine ? rig.chest : -1].filter(b => b >= 0);
        spineBones.forEach(b => bendBone(b, def.spine.bend / spineBones.length));
    }
    if (def.neck) bendBone(rig.neck >= 0 ? rig.neck : rig.head, def.neck.bend);
    if (def.head) bendBone(rig.head, def.head.bend);
    if (def.body) moveBody(rig, base, out, [0, 0, -def.body.drop * rig.height], { lockFeet: true });

    if (def.legs) {
        const w = fk(rig, base, out);
        const fr = facing(rig, w);
        for (const [side, spec] of Object.entries(def.legs)) {
            const ch = rig.chains[`${side}_leg`];
            const legLen = len(sub(P(w, ch.mid), P(w, ch.root))) + len(sub(P(w, ch.end), P(w, ch.mid)));
            const foot = P(w, ch.end);
            const target = add(foot, frameVec(fr, spec, legLen));
            solveLimb(rig, base, out, ch, target, { keepEndRotation: true });
        }
    }

    if (def.arms) {
        const w = fk(rig, base, out);
        const fr = facing(rig, w);
        const halfW = rig.shoulderWidth * 0.5;
        for (const [side, spec] of Object.entries(def.arms)) {
            const ch = rig.chains[`${side}_arm`];
            const S = P(w, ch.root);
            const L = len(sub(P(w, ch.mid), S)) + len(sub(P(w, ch.end), P(w, ch.mid)));
            let origin, unit;
            if (spec.from === 'head' && rig.head >= 0) { origin = P(w, rig.head); unit = halfW; }
            else if (spec.from === 'chest' && rig.chest >= 0) { origin = P(w, rig.chest); unit = halfW; }
            else if (spec.from === 'pelvis' && (rig.pelvis >= 0 || rig.com >= 0)) { origin = P(w, rig.pelvis >= 0 ? rig.pelvis : rig.com); unit = halfW; }
            else { origin = S; unit = L; }
            const target = add(origin, frameVec(fr, spec, unit));
            const poleSpec = def.poles?.[side];
            const pole = poleSpec ? add(P(w, ch.mid), frameVec(fr, poleSpec, L)) : add(S, add(scl(fr.up, -L), scl(fr.fwd, -0.3 * L)));
            solveLimb(rig, base, out, ch, target, { pole, keepEndRotation: false });
            limitBone(rig, out, ch.end);
        }
    }

    if (def.hands) {
        for (const [side, preset] of Object.entries(def.hands)) applyHandPresetInPlace(rig, base, out, side, preset);
    }
    keepFeetAbove(rig, base, out);
    return out;
}

// =============================================================================
// Hand presets
// =============================================================================

/** Curl per joint (knuckle, middle, tip) in degrees, per finger. Negative = straighter than relaxed. */
const HAND_PRESETS = {
    relax: null,
    open: { thumb: [-10, -10, -5], index: [-12, -12, -8], middle: [-12, -12, -8], ring: [-12, -12, -8], pinky: [-12, -12, -8] },
    fist: { thumb: [30, 35, 30], index: [80, 95, 60], middle: [80, 95, 60], ring: [80, 95, 60], pinky: [80, 95, 60] },
    point: { thumb: [30, 35, 30], index: [-12, -12, -8], middle: [80, 95, 60], ring: [80, 95, 60], pinky: [80, 95, 60] },
    peace: { thumb: [30, 35, 30], index: [-12, -12, -8], middle: [-12, -12, -8], ring: [80, 95, 60], pinky: [80, 95, 60] },
    thumbsup: { thumb: [-20, -15, -10], index: [80, 95, 60], middle: [80, 95, 60], ring: [80, 95, 60], pinky: [80, 95, 60] }
};

export const HAND_PRESET_IDS = ['relax', 'open', 'fist', 'point', 'peace', 'thumbsup'];

export function hasFingers(rig, side) {
    return (rig.fingers[side] || []).length > 0 && Boolean(rig.fingers[`${side}Axis`]);
}

function applyHandPresetInPlace(rig, base, pose, side, presetId) {
    if (!hasFingers(rig, side)) return;
    const hand = rig.chains[`${side}_arm`]?.end ?? rig.partById.get(`${side}_hand`)?.primaryBone ?? -1;
    if (hand < 0) return;
    const list = rig.fingers[side];
    list.forEach(f => f.bones.forEach(b => pose.delete(b)));
    const preset = HAND_PRESETS[presetId];
    if (!preset) return;
    for (const f of list) {
        const curls = preset[f.id];
        if (!curls) continue;
        const axisLocal = f.id === 'thumb' ? rig.fingers[`${side}ThumbAxis`] : rig.fingers[`${side}Axis`];
        if (!axisLocal) continue;
        f.bones.forEach((b, i) => {
            const deg = curls[Math.min(i, curls.length - 1)];
            if (!deg) return;
            const w = fk(rig, base, pose);
            const axis = norm(rotateVec(w.q[hand], ...axisLocal));
            setWorldRot(rig, base, pose, w, b, mulQuat(axisAngle(...axis, deg * Math.PI / 180), w.q[b]));
        });
    }
}

/** side: 'l' | 'r' | 'both'. Returns a new pose. */
export function applyHandPreset(rig, base, pose, side, presetId) {
    const out = clonePose(pose);
    const sides = side === 'both' ? ['l', 'r'] : [side];
    sides.forEach(s => applyHandPresetInPlace(rig, base, out, s, presetId));
    return out;
}

/** Bones worth drawing (thumbnails) and grabbing (handles). */
export function handleBones(rig) {
    const out = [];
    Object.values(rig.chains).forEach(ch => out.push(ch.end));
    if (rig.head >= 0) out.push(rig.head);
    if (rig.com >= 0) out.push(rig.com);
    return out;
}
